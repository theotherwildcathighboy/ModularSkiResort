// The ski areas' vanilla chirps (vanilla Chirper
// only, no chirper mod). The day ledger (SkiResortDaySystem) raises the ledger events and offers each one here (OfferFromLedger). This system
// applies the Options toggle and the rate rules (SkiChirpRules / SkiChirpBook: at most 3 a ledger day, 2 in-game hours apart, a priority
// queue, each event's own limit), picks the prefab (the bucket) and the sender at the send, and enqueues one ChirpCreationData into
// CreateChirpSystem's queue on the main thread (GetQueue, then Complete the queue's job; CreateChirpSystem.cs:456-466, 1.7.0f1). The
// chirp prefab sits in m_TriggerPrefab, so the sender is exactly the one we pass and there is no dedupe (cs:146-157, :217-230). m_Target
// becomes {LINK_1}. A chirp sent by a citizen also lands in that citizen's life path (cs:206-213: LifePathEntry).
//   Senders  Mountain Report (openings, records, powder, new lifts) and Ski Patrol (a stop with no rider) are our ChirperAccounts
//            (SkiChirpCatalog). A stopped lift's rider (SkiRiderSystem.HubRiders: held, then on a chair, then in line) sends NoPowerRider.
//            A kid's household adult sends LocalUpKid; otherwise the skier sends LocalUp.
//   Prefabs  registered in OnGamePreload (SkiChirpCatalog), every session, also with the toggle off: saved chirps need them.
//   Saved    nothing of ours. The chirp entities are vanilla's (Chirp, ChirpEntity, PrefabRef to our prefab by name).
// Logs: "created"; "Chirp [catalog]" once per session; "Chirp [armed]" per Game load; "Chirp [offer]" / "[sent]" / "[dropped]" (capped per
// load, LogLinesMax); one "Chirp [day]" summary per ledger day; "!!!" once on an exception (then off until the next load).
// Dev (tools/testbridge `chirp`): DevFire fires one chirp of a kind or of all 16 at once, past the toggle and the rate rules; DevRead.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Triggers;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiChirpSystem : GameSystemBase
    {
        private const int LogLinesMax = 48;

        /// <summary>The live instance for the ledger's offers. Null before OnCreate and after OnDestroy.</summary>
        internal static SkiChirpSystem Current { get; private set; }

        /// <summary>Options > Chirps from ski areas.</summary>
        internal static bool On => Mod.Settings?.SkiAreaChirps ?? SkiResortSettings.DefaultSkiAreaChirps;

        private PrefabSystem m_Prefabs;
        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private ClimateSystem m_Climate;
        private CreateChirpSystem m_Create;
        private SkiResortStatsSystem m_Stats;
        private SkiDaySystem m_SkiDays;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiRiderSystem m_Riders;
        private EntityQuery m_CitizenQuery;

        private readonly SkiChirpBook m_Book = new SkiChirpBook();
        private readonly Entity[] m_KindPrefab = new Entity[SkiChirpRules.Kinds.Length];
        private Entity m_Mountain, m_Patrol;
        private int m_KindsReady;
        private string m_CatalogReport = "not tried";
        private bool m_Armed, m_Disabled, m_WasOn = true;
        private ErrorLatch m_Error;
        private int m_LogLines;
        private long m_SentLoad, m_OffersLoad;
        private readonly List<Entity> m_Chair = new List<Entity>(16), m_Held = new List<Entity>(16), m_Standing = new List<Entity>(32);
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_Views = new List<SkiResortAttractivenessSystem.LiftScoreView>(16);

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 256;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Create = World.GetOrCreateSystemManaged<CreateChirpSystem>();
            m_Stats = World.GetOrCreateSystemManaged<SkiResortStatsSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_CitizenQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Current = this;
            Mod.Log.Info($"{nameof(SkiChirpSystem)} created — the ski areas' chirps in the game's Chirper (at most {SkiChirpRules.DayCap} a day, " +
                         $"{SkiChirpRules.SpacingHours:F0} in-game hours apart; Options > Chirps from ski areas; nothing of ours is saved)");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            if (m_KindsReady >= SkiChirpRules.Kinds.Length)
                return;
            try
            {
                SkiChirpCatalog.Register(m_Prefabs, EntityManager, out m_CatalogReport);
                ResolvePrefabs();
                if (m_KindsReady == SkiChirpRules.Kinds.Length)
                    Mod.Log.Info($"Chirp [catalog] {m_CatalogReport}");
                else
                    Mod.Log.Error($"!!! Chirp [catalog] {m_CatalogReport} — only the kinds that are ready can be sent this session");
            }
            catch (Exception e)
            {
                m_CatalogReport = "threw " + e.GetType().Name;
                Mod.Log.Error($"!!! Chirp [catalog] registration threw — no chirps from ski areas this session (saved ones may show empty):\n{e}");
            }
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Book.Reset();
            m_Disabled = false;
            m_LogLines = 0;
            m_SentLoad = m_OffersLoad = 0;
            m_WasOn = true;
            m_Armed = mode == GameMode.Game;
            if (!m_Armed)
                return;
            ResolvePrefabs();
            SkiLog.Armed("Chirp [armed]", $"Chirp [armed] {m_KindsReady} of {SkiChirpRules.Kinds.Length} chirp kinds, accounts " +
                         $"{(m_Mountain != Entity.Null ? "Mountain Report" : "-")} / {(m_Patrol != Entity.Null ? "Ski Patrol" : "-")}; " +
                         $"chirps {(On ? "on" : "off (Options)")}; the rate memory starts empty (opening days are guarded by the saved history)");
        }

        private void ResolvePrefabs()
        {
            m_KindsReady = 0;
            for (int i = 0; i < SkiChirpRules.Kinds.Length; i++)
            {
                m_KindPrefab[i] = SkiChirpCatalog.FindChirp(m_Prefabs, SkiChirpRules.Kinds[i]);
                if (m_KindPrefab[i] != Entity.Null)
                    m_KindsReady++;
            }
            m_Mountain = SkiChirpCatalog.FindAccount(m_Prefabs, SkiChirpAccount.Mountain);
            m_Patrol = SkiChirpCatalog.FindAccount(m_Prefabs, SkiChirpAccount.Patrol);
        }

        // ================================================================ offers (from the ledger)

        /// <summary>SkiResortDaySystem.AddEvent: a ledger event. Never throws into the ledger. <paramref name="count"/> is the event's
        /// number, <paramref name="slide"/> the trail of a road event, <paramref name="flag"/> cut off (a road event) or every patroller home
        /// (the sweep): SkiChirpRules.EventOf(kind, count, flag).</summary>
        internal void OfferFromLedger(Entity sign, SkiDayEventKind kind, long subject, int count = 0, long slide = 0L, int flag = 0)
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                if (kind == SkiDayEventKind.PowerBack)
                {
                    if (m_Book.Cancel(SkiChirpEvent.NoPower, subject) == SkiChirpOffer.Cancelled)
                        Line($"Chirp [offer] the power is back at {SkiLog.Ent(SkiResortDaySystem.EntityOf(subject))}: its queued stop chirp is not sent");
                    return;
                }
                SkiChirpEvent e = SkiChirpRules.EventOf(kind, count, flag);
                if (e == SkiChirpEvent.None || !On || (kind == SkiDayEventKind.RoadDebris && slide == 0L))
                    return;   // no slide: OfferMapSlide speaks for it
                if (e == SkiChirpEvent.Slide && kind == SkiDayEventKind.RoadDebris)
                    subject = slide;   // the book keys a slide by its trail (the Avalanche event's own subject)
                uint frame = m_Simulation.frameIndex;
                EnsureDay(frame);
                var c = new SkiChirpCandidate
                {
                    Event = e, Sign = KeyOf(sign), Subject = subject, Frame = frame, Season = SeasonNow(),
                };
                if (e == SkiChirpEvent.SeasonOpen)
                    c.Detail = SeasonHintOf(sign) == (int)SeasonHint.SnowGunsOnly ? 1 : 0;
                else if (e == SkiChirpEvent.Powder)
                    c.Detail = m_SkiDays.TryGetArea(sign, out SkiDayAreaView view) ? SkiChirpRules.PowderDetail(view.Powder) : 0;
                else if (e == SkiChirpEvent.Slide)
                    c.Detail = SkiChirpRules.SlideDetailOf(kind, count, flag);
                else if (e == SkiChirpEvent.AllClear)
                    c.Detail = flag == SkiChirpRules.SweepPartial ? SkiChirpRules.AllClearPartial : 0;
                SkiChirpOffer r = m_Book.Offer(c);
                m_OffersLoad++;
                // An AllClear offer
                // names the kind its detail sends
                Line($"Chirp [offer] {e}" + (e == SkiChirpEvent.AllClear ? $" ({SkiChirpRules.KindOf(e, false, c.Detail, false, false)})" : "") +
                     $" at ski area {SkiLog.Ent(sign)}, subject {SkiLog.Ent(SkiResortDaySystem.EntityOf(subject))}" +
                     (c.Detail != 0 ? $", detail {c.Detail}" : "") + $": {r} (queue {m_Book.Queue.Count}, sent today {m_Book.SentToday} of {SkiChirpRules.DayCap})");
            }
            catch (Exception ex)
            {
                Fail(ex, nameof(OfferFromLedger));
            }
        }

        /// <summary>SkiHazardSystem: an avalanche outside the ski areas (<paramref name="slide"/>, a key of its own) hit buildings or a road at
        /// <paramref name="place"/>, which the chirp links. The slide rules of the book apply: one chirp per slide, SlidesPerDay.</summary>
        internal void OfferMapSlide(Entity slide, Entity place, int detail)
        {
            if (!m_Armed || m_Disabled || !On || place == Entity.Null)
                return;
            try
            {
                uint frame = m_Simulation.frameIndex;
                EnsureDay(frame);
                SkiChirpOffer r = m_Book.Offer(new SkiChirpCandidate
                {
                    Event = SkiChirpEvent.Slide, Sign = KeyOf(place), Subject = KeyOf(slide), Detail = detail, Frame = frame, Season = SeasonNow(),
                });
                m_OffersLoad++;
                Line($"Chirp [offer] map slide {-1 - slide.Index} at {SkiLog.Ent(place)}, detail {detail}: {r} (queue {m_Book.Queue.Count}, sent today {m_Book.SentToday} of {SkiChirpRules.DayCap})");
            }
            catch (Exception ex)
            {
                Fail(ex, nameof(OfferMapSlide));
            }
        }

        /// <summary>ResortStarSystem: the area has <paramref name="stars"/> stars now, more than before.</summary>
        internal void OfferStar(Entity sign, int stars) => OfferPraise(sign, stars);

        /// <summary>SeasonGoalSystem: the area reached all three goals of the season that ended.</summary>
        internal void OfferGoals(Entity sign) => OfferPraise(sign, SkiChirpRules.GoalsDetail);

        private void OfferPraise(Entity sign, int detail)
        {
            if (!m_Armed || m_Disabled || !On)
                return;
            try
            {
                uint frame = m_Simulation.frameIndex;
                EnsureDay(frame);
                SkiChirpOffer r = m_Book.Offer(new SkiChirpCandidate
                {
                    Event = SkiChirpEvent.Star, Sign = KeyOf(sign), Subject = KeyOf(sign), Detail = detail, Frame = frame, Season = SeasonNow(),
                });
                m_OffersLoad++;
                Line($"Chirp [offer] {(detail == SkiChirpRules.GoalsDetail ? "season goals" : "star " + detail)} at ski area {SkiLog.Ent(sign)}: {r} (queue {m_Book.Queue.Count}, sent today {m_Book.SentToday} of {SkiChirpRules.DayCap})");
            }
            catch (Exception ex)
            {
                Fail(ex, nameof(OfferPraise));
            }
        }

        // ================================================================ the pass

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiChirpSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                uint frame = m_Simulation.frameIndex;
                EnsureDay(frame);
                bool on = On;
                if (!on)
                {
                    if (m_WasOn)
                    {
                        int n = m_Book.ClearQueue();
                        Mod.Log.Info($"Chirp [off] chirps from ski areas switched off in Options: {n} queued chirp(s) dropped, nothing new is queued");
                    }
                    m_WasOn = false;
                    return;
                }
                m_WasOn = true;
                if (!m_Create.Enabled || !m_Book.TryPick(frame, out SkiChirpCandidate c))
                    return;
                if (!Send(c, frame, out string what))
                {
                    m_Book.Discard();
                    Line($"Chirp [dropped] {c.Event} at ski area {SkiLog.Ent(SkiResortDaySystem.EntityOf(c.Sign))}: {what}");
                }
            }
            catch (Exception e)
            {
                Fail(e, nameof(OnUpdate));
            }
        }

        /// <summary>The rate book follows the ledger day (05:00 to 05:00). A roll writes the day's summary line.</summary>
        private void EnsureDay(uint frame)
        {
            long start = SkiResortDayRules.DayStartFrame(frame, m_Time.normalizedTime);
            if (m_Book.DayStart != long.MinValue && SkiResortDayRules.RollOf(m_Book.DayStart, start) == SkiDayRoll.Same)
                return;
            bool first = m_Book.DayStart == long.MinValue;
            if (!first)
                LogDay();
            m_Book.Roll(start);
        }

        private void LogDay()
        {
            var kinds = new StringBuilder();
            foreach (SkiChirpKind k in m_Book.SentKinds)
                kinds.Append(kinds.Length > 0 ? ", " : "").Append(k);
            Mod.Log.Info($"Chirp [day] the day ended: sent {m_Book.SentToday} of {SkiChirpRules.DayCap}" + (kinds.Length > 0 ? $" ({kinds})" : "") +
                         $"; dropped {m_Book.DroppedCap + m_Book.DroppedLimit + m_Book.DroppedExpired + m_Book.DroppedGone + m_Book.Queue.Count} " +
                         $"(cap {m_Book.DroppedCap}, limits {m_Book.DroppedLimit}, waited too long {m_Book.DroppedExpired}, subject gone {m_Book.DroppedGone}, " +
                         $"still queued at the roll {m_Book.Queue.Count}); chirps {(On ? "on" : "off")}");
        }

        // ================================================================ sending

        /// <summary>Picks the bucket and the sender, enqueues the chirp and books it. False (with why) when a subject, sender or prefab is gone.</summary>
        private bool Send(in SkiChirpCandidate c, uint frame, out string what)
        {
            if (!Resolve(c, out SkiChirpKind kind, out Entity sender, out Entity target, out what))
                return false;
            if (!Enqueue(kind, sender, target, out what))
                return false;
            m_Book.Commit(c, kind, frame);
            m_SentLoad++;
            what = $"Chirp [sent] {kind} from {SenderText(sender)} to {SkiLog.Ent(target)} ({m_Book.SentToday} of {SkiChirpRules.DayCap} today, " +
                   $"{m_Book.Queue.Count} queued)";
            Line(what);
            return true;
        }

        private bool Resolve(in SkiChirpCandidate c, out SkiChirpKind kind, out Entity sender, out Entity target, out string why)
        {
            Entity sign = SkiResortDaySystem.EntityOf(c.Sign), subject = SkiResortDaySystem.EntityOf(c.Subject);
            kind = default;
            sender = target = Entity.Null;
            why = null;
            switch (c.Event)
            {
                case SkiChirpEvent.NoPower:
                {
                    target = subject;
                    Entity rider = FindRider(subject);
                    kind = SkiChirpRules.KindOf(c.Event, false, c.Detail, rider != Entity.Null, false);
                    sender = rider != Entity.Null ? rider : m_Patrol;
                    break;
                }
                case SkiChirpEvent.LocalUp:
                {
                    Entity adult = Entity.Null;
                    if (Alive(subject) && EntityManager.HasComponent<Citizen>(subject) &&
                        SkiChirpRules.IsKid((int)EntityManager.GetComponentData<Citizen>(subject).GetAge()))
                        adult = HouseholdAdult(subject);
                    kind = SkiChirpRules.KindOf(c.Event, false, c.Detail, false, adult != Entity.Null);
                    sender = adult != Entity.Null ? adult : subject;
                    target = adult != Entity.Null ? subject : sign;
                    break;
                }
                case SkiChirpEvent.NewLift:
                    kind = SkiChirpRules.KindOf(c.Event, c.Merged, c.Detail, false, false);
                    sender = m_Mountain;
                    target = c.Merged ? sign : subject;
                    break;
                default:
                    // SeasonOpen, Record, Powder, Star, Slide and AllClear (the Ski Patrol sends the injuries and the all clear)
                    kind = SkiChirpRules.KindOf(c.Event, c.Merged, c.Detail, false, false);
                    sender = SkiChirpRules.AccountOf(kind) == SkiChirpAccount.Patrol ? m_Patrol : m_Mountain;
                    target = sign;
                    break;
            }
            if (!Alive(target))
                why = "its subject is gone";
            else if (sender == Entity.Null)
                why = SkiChirpRules.AccountOf(kind) != SkiChirpAccount.None ? "its account is not registered" : "no sender";
            else if (!Alive(sender))
                why = "its sender is gone";
            return why == null;
        }

        private bool Enqueue(SkiChirpKind kind, Entity sender, Entity target, out string why)
        {
            Entity prefab = m_KindPrefab[(int)kind];
            if (prefab == Entity.Null)
            {
                why = $"the {SkiChirpRules.PrefabName(kind)} prefab is not registered";
                return false;
            }
            if (!m_Create.Enabled)
            {
                why = "CreateChirpSystem is not running (not a game)";
                return false;
            }
            NativeQueue<ChirpCreationData> queue = m_Create.GetQueue(out JobHandle deps);
            deps.Complete();   // the queue's reader job of the last frame; then the main thread may write
            queue.Enqueue(new ChirpCreationData { m_TriggerPrefab = prefab, m_Sender = sender, m_Target = target });
            why = null;
            return true;
        }

        /// <summary>A citizen riding the lift at this base station: held after a stop first, then on a chair, then standing in its line.</summary>
        private Entity FindRider(Entity baseStation)
        {
            if (baseStation == Entity.Null)
                return Entity.Null;
            if (m_Riders == null)
                m_Riders = World.GetExistingSystemManaged<SkiRiderSystem>();
            if (m_Riders == null)
                return Entity.Null;
            m_Chair.Clear();
            m_Held.Clear();
            m_Standing.Clear();
            m_Riders.HubRiders(baseStation, m_Chair, m_Held, m_Standing);
            Entity c = FirstCitizen(m_Held);
            if (c == Entity.Null)
                c = FirstCitizen(m_Chair);
            if (c == Entity.Null)
                c = FirstCitizen(m_Standing);
            return c;
        }

        private Entity FirstCitizen(List<Entity> bodies)
        {
            foreach (Entity body in bodies)
            {
                if (!Alive(body) || !EntityManager.HasComponent<Game.Creatures.Resident>(body))
                    continue;
                Entity citizen = EntityManager.GetComponentData<Game.Creatures.Resident>(body).m_Citizen;
                if (Alive(citizen) && EntityManager.HasComponent<Citizen>(citizen))
                    return citizen;
            }
            return Entity.Null;
        }

        /// <summary>An adult of the citizen's household (an adult first, else an elderly member), not the citizen. Null when none.</summary>
        private Entity HouseholdAdult(Entity citizen)
        {
            if (!EntityManager.HasComponent<HouseholdMember>(citizen))
                return Entity.Null;
            Entity household = EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household;
            if (!Alive(household) || !EntityManager.HasBuffer<HouseholdCitizen>(household))
                return Entity.Null;
            DynamicBuffer<HouseholdCitizen> members = EntityManager.GetBuffer<HouseholdCitizen>(household, true);
            Entity elderly = Entity.Null;
            for (int i = 0; i < members.Length; i++)
            {
                Entity m = members[i].m_Citizen;
                if (m == citizen || !Alive(m) || !EntityManager.HasComponent<Citizen>(m))
                    continue;
                CitizenAge age = EntityManager.GetComponentData<Citizen>(m).GetAge();
                if (age == CitizenAge.Adult)
                    return m;
                if (age == CitizenAge.Elderly && elderly == Entity.Null)
                    elderly = m;
            }
            return elderly;
        }

        private bool Alive(Entity e) => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);

        private int SeasonHintOf(Entity sign)
        {
            for (int i = 0; i < m_Stats.ResortLiveCount; i++)
            {
                ResortLiveStats live = m_Stats.GetResortLive(i);
                if (live.Sign == sign)
                    return live.SeasonHint;
            }
            return (int)SeasonHint.None;
        }

        private int SeasonNow() =>
            SkiMoneyRules.SeasonKeyOfDate(m_Time.year, m_Time.normalizedDate, SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs));

        // ================================================================ helpers, logs

        private static long KeyOf(Entity e) => e == Entity.Null ? 0L : SkiResortDayRules.Key(e.Index, e.Version);

        /// <summary>An entity in the bridge JSON: "index:version", the null entity as "0:0" (the log lines use SkiLog.Ent).</summary>
        private static string JsonEnt(Entity e) => $"{e.Index}:{e.Version}";

        /// <summary>The sender for a log line. A citizen with a LifePathEntry buffer also gets the chirp in its life path (CreateChirpSystem.cs:206-213).</summary>
        private string SenderText(Entity sender)
        {
            if (sender == m_Mountain)
                return "Mountain Report";
            if (sender == m_Patrol)
                return "Ski Patrol";
            bool lifePath = EntityManager.HasBuffer<LifePathEntry>(sender);
            return "citizen " + SkiLog.Ent(sender) + (lifePath ? " (life path)" : "");
        }

        private void Line(string text)
        {
            if (m_LogLines < LogLinesMax)
                Mod.Log.Info(text);
            else if (m_LogLines == LogLinesMax)
                Mod.Log.Info($"Chirp [log] {LogLinesMax} chirp lines this load: further offer / send lines are not logged (the day summaries are)");
            m_LogLines++;
        }

        private void Fail(Exception e, string where)
        {
            if (m_Disabled)
                return;
            m_Disabled = true;
            m_Error.Fail(nameof(SkiChirpSystem), $" in {where} — no chirps from ski areas until the next load (the day ledger, the hub " +
                                                 "and saves are not affected)", e);
        }

        // ================================================================ dev (tools/testbridge `chirp`)

        /// <summary>Dev: fires one chirp of <paramref name="what"/> (a SkiChirpKind name) or of all 17 ("all") at once, past the Options toggle and
        /// the rate rules, with the real senders where the city has them (a rider of a lift, a kid with a household adult; a resident adult
        /// stands in for a rider when no lift has one). Returns JSON: fired and skipped kinds.</summary>
        public string DevFire(string what)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"catalog\":").Append(Json(m_CatalogReport)).Append(",\"fired\":[");
            var skipped = new List<string>();
            int fired = 0;
            if (!m_Armed)
                skipped.Add("{\"kind\":\"all\",\"why\":\"not armed (no game loaded)\"}");
            else
            {
                ResolvePrefabs();
                Entity sign = Entity.Null, lift = Entity.Null;
                for (int i = 0; i < m_Stats.ResortLiveCount && sign == Entity.Null; i++)
                    sign = m_Stats.GetResortLive(i).Sign;
                m_Attractiveness.CopyLiftViews(m_Views);
                Entity rider = Entity.Null;
                foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_Views)
                {
                    if (v.Base == Entity.Null || !Alive(v.Base))
                        continue;
                    if (lift == Entity.Null)
                        lift = v.Base;
                    Entity r = FindRider(v.Base);
                    if (r != Entity.Null)
                    {
                        lift = v.Base;
                        rider = r;
                        break;
                    }
                }
                FindDevCitizens(out Entity adult, out Entity kid, out Entity kidAdult);
                bool riderStandIn = rider == Entity.Null;
                if (riderStandIn)
                    rider = adult;
                foreach (SkiChirpKind k in SkiChirpRules.Kinds)
                {
                    if (what != "all" && !string.Equals(what, k.ToString(), StringComparison.OrdinalIgnoreCase))
                        continue;
                    Entity sender, target;
                    switch (k)
                    {
                        case SkiChirpKind.NoPowerRider: sender = rider; target = lift; break;
                        case SkiChirpKind.NoPowerPatrol: sender = m_Patrol; target = lift; break;
                        case SkiChirpKind.NewLift: sender = m_Mountain; target = lift; break;
                        case SkiChirpKind.LocalUpKid: sender = kidAdult; target = kid; break;
                        case SkiChirpKind.LocalUp: sender = adult; target = sign; break;
                        case SkiChirpKind.AvalancheHurt:
                        case SkiChirpKind.AvalancheLarge:
                        case SkiChirpKind.PatrolAllClear:
                        case SkiChirpKind.PatrolSweepPartial: sender = m_Patrol; target = sign; break;
                        default: sender = m_Mountain; target = sign; break;
                    }
                    string why = sender == Entity.Null ? "no sender (an account is not registered, or no fitting citizen)"
                        : target == Entity.Null ? "no target (no ski area, lift or kid in this city)"
                        : null;
                    if (why == null && !Enqueue(k, sender, target, out why))
                        why = why ?? "not enqueued";
                    if (why != null)
                    {
                        skipped.Add($"{{\"kind\":\"{k}\",\"why\":{Json(why)}}}");
                        continue;
                    }
                    if (fired++ > 0)
                        sb.Append(',');
                    sb.Append("{\"kind\":\"").Append(k).Append("\",\"prefab\":\"").Append(SkiChirpRules.PrefabName(k))
                      .Append("\",\"sender\":").Append(Json(SenderText(sender))).Append(",\"target\":\"").Append(JsonEnt(target)).Append('"')
                      .Append(k == SkiChirpKind.NoPowerRider && riderStandIn ? ",\"note\":\"no lift has a rider: a resident adult sends\"" : "")
                      .Append('}');
                    Mod.Log.Info($"Chirp [dev] fired {k} from {SenderText(sender)} to {SkiLog.Ent(target)} (bridge; toggle and rate rules not applied)");
                }
            }
            sb.Append("],\"skipped\":[").Append(string.Join(",", skipped.ToArray())).Append("],\"count\":").Append(fired).Append('}');
            return sb.ToString();
        }

        /// <summary>Dev: a resident adult, and a kid (child or teen) with a household adult. Scans the citizens (dev only).</summary>
        private void FindDevCitizens(out Entity adult, out Entity kid, out Entity kidAdult)
        {
            adult = kid = kidAdult = Entity.Null;
            using (NativeArray<Entity> citizens = m_CitizenQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < citizens.Length && (adult == Entity.Null || kid == Entity.Null); i++)
                {
                    Citizen c = EntityManager.GetComponentData<Citizen>(citizens[i]);
                    if ((c.m_State & CitizenFlags.Tourist) != 0 || EntityManager.HasComponent<HealthProblem>(citizens[i]))
                        continue;
                    CitizenAge age = c.GetAge();
                    if (adult == Entity.Null && age == CitizenAge.Adult)
                        adult = citizens[i];
                    else if (kid == Entity.Null && SkiChirpRules.IsKid((int)age))
                    {
                        Entity a = HouseholdAdult(citizens[i]);
                        if (a != Entity.Null)
                        {
                            kid = citizens[i];
                            kidAdult = a;
                        }
                    }
                }
            }
        }

        /// <summary>Dev: the rate book and the catalog as JSON.</summary>
        public string DevRead()
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"armed\":").Append(m_Armed ? "true" : "false").Append(",\"disabled\":").Append(m_Disabled ? "true" : "false")
              .Append(",\"on\":").Append(On ? "true" : "false").Append(",\"kindsReady\":").Append(m_KindsReady)
              .Append(",\"mountain\":\"").Append(JsonEnt(m_Mountain)).Append("\",\"patrol\":\"").Append(JsonEnt(m_Patrol)).Append('"')
              .Append(",\"catalog\":").Append(Json(m_CatalogReport))
              .Append(",\"sentToday\":").Append(m_Book.SentToday).Append(",\"queue\":[");
            for (int i = 0; i < m_Book.Queue.Count; i++)
            {
                SkiChirpCandidate c = m_Book.Queue[i];
                sb.Append(i > 0 ? "," : "").Append("{\"event\":\"").Append(c.Event).Append("\",\"sign\":\"").Append(JsonEnt(SkiResortDaySystem.EntityOf(c.Sign)))
                  .Append("\",\"subject\":\"").Append(JsonEnt(SkiResortDaySystem.EntityOf(c.Subject))).Append("\",\"detail\":").Append(c.Detail)
                  .Append(",\"merged\":").Append(c.Merged ? "true" : "false").Append(",\"ageFrames\":").Append(m_Simulation.frameIndex - c.Frame).Append('}');
            }
            sb.Append("],\"sentKinds\":[");
            for (int i = 0; i < m_Book.SentKinds.Count; i++)
                sb.Append(i > 0 ? "," : "").Append('"').Append(m_Book.SentKinds[i]).Append('"');
            sb.Append("],\"dropped\":{\"cap\":").Append(m_Book.DroppedCap).Append(",\"limit\":").Append(m_Book.DroppedLimit)
              .Append(",\"expired\":").Append(m_Book.DroppedExpired).Append(",\"gone\":").Append(m_Book.DroppedGone).Append('}')
              .Append(",\"lastSentFrame\":").Append(m_Book.LastSentFrame == long.MinValue ? "null" : m_Book.LastSentFrame.ToString(CultureInfo.InvariantCulture))
              .Append(",\"offersLoad\":").Append(m_OffersLoad).Append(",\"sentLoad\":").Append(m_SentLoad).Append('}');
            return sb.ToString();
        }

        private static string Json(string s)
        {
            if (s == null)
                return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char ch in s)
            {
                if (ch == '"' || ch == '\\')
                    sb.Append('\\').Append(ch);
                else if (ch < ' ')
                    sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                else
                    sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }
    }
}
