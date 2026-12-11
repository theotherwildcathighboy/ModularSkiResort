// The skier lunch break (1.1 T351a, docs/research/1.1/T351-DESIGN.md sections 2-6, owner calls 1-8). The pure rules are SkiLunchRules.cs
// (LiftBatch LU-1..LU-11); this partial applies them on top of the custody core (SkiRiderSystem.cs) and the lift day (SkiRiderSystem.Day.cs).
//   links    RefreshLunchLinks: the lodges of SkiDayLunchShareSystem's list x the stations of the known lifts (SkiLunchRules.Links), per ski
//            area (the lodge's top-level link, the lift views' signs). Rebuilt when the lift list or the lodge list changed, and every
//            LunchLinkRebuildFrames (a sign moved); sooner (LunchLinkRetryFrames, a few times) while a lodge or a station has no area yet.
//            Main thread, lodges x stations distance checks; never per frame.
//   decide   TryLunch at two decision points: a day rider's top unload with a lap ahead (UnloadAtTop), and a day rider's arrival in a base's
//            line (the line pass, once per arrival). Hungry by the hash of the citizen or its party, not lunched today, a linked lodge with
//            room for the members that come (SkiLunchRules.PartySeats, PickLodgeBySeats on the lunch job's seats), the day guard (MayLunch).
//            r12: "hungry" at the decision point nearest the hungry minute (HungryAt with LeadMinutes of the ride up or the run down to
//            the next point, LunchGapFrames): a big lift's ride takes game hours, so "the first point after it" started lunches late.
//            r12/lunch2: the board pass holds a ready taker in a base's line until the line pass asked it (HoldForLunchAsk,
//            SkiLunchRules.HoldForAsk): the board pass ran first and boarded it before the ask, so base lodges got no lunch (test slot 7).
//   seat     Hand (one Set) onto the lodge's lunch seat: a SkiSkierCarrierA anchor marked SkiCustodyVehicle kind 7 (KindDeckSeat), m_Host = the
//            lodge, made on first use like the line anchors (AnchorAt). Hidden. State DeckSeat, Host = the lodge. m_LunchBodies holds them.
//            r102: at ArriveAt the luncher sits visibly on a free seat of the lodge's own seat props (SkiRiderSystem.DeckSeats.cs); a full
//            deck, a lodge with no seats or a creature with no sitting clip stays hidden inside. LunchEnd hides it again (EndLunch).
//   present  from ArriveAt (the end of the hidden walk) CopyLunching hands the citizen to the lunch job, which lists it in the lodge's
//            LocationVisitor buffer once per stay and removes the entry after the lunch (SkiDayLunchShareSystem, the only writer). An ended
//            lunch is handed over as "ended" for LunchEndedFrames, so the job removes the mod's own entry (also after a load or with the
//            switch off).
//   end      LunchPass (in the line pass, its own end budget) at LunchEnd: SkiLunchRules.EndRoute. A top lodge: the ski-out point, then
//            TopHandoff (a ski carrier) or the hidden lap; a base lodge: that base's line after the walk back; its lift gone or closed: the
//            line of the nearest open lift; past the deadline or the party going home: the way home; not a day rider: released at the lift
//            base's walk lanes. A forced end (the seat or the lodge gone, an adoption, the watchdog) never skis off.
//   party    one decision per party (its key's hash), only when every member that needs lunch can come (critique M1: a family lunches as
//            one). The memo holds MemoFrames and the seats of the members still to come (Pending): members in the same base line go along
//            in the same pass, members that unload at the top or reach a linked station join with the same end (JoinMemo, JoinGuard). A
//            pending member that does not come (refused, or the memo ran out) leaves its party at that point (LunchSplit: lunchSplits),
//            so the lunchers' return gate never drops it as regroupUnreachable. A pending member that can no longer come for a reason
//            that is not lunch (going home, its top exit is not a lap, out of custody) leaves Pending in the next pass, with no split
//            (lunchPendingGone): its seat is free at once (fix check item 1).
//   off      the Options switch Lunch break (read every line pass) or an exception here: every lunch ends in the next passes, no memo, no new
//            decision, empty lunch seats retire (SkiLunchRules.MayDecide / MustEnd / KeepMemo; the T350-OFF pattern).
//   events   the seat deleted (OnCarriersDeleted), the lodge removed (LunchHostCheck every frame while a seat exists, so before the heal's
//            pass sees the seat), the watchdog (Sweep): SkiCustodyRules.Decide's DeckSeat row (LunchEvent).
//   guard    critique H2: every entry point from the custody core catches its own exception (LunchFail: the lunch break off for the load,
//            all custody stays on). A rider whose fallback release throws too is left to the heal (SkiCustodyHeal.NoteLunchOff). The bridge
//            seam DevLunchThrow throws once at a named site.
// Memory only: a load adopts a rider on a lunch seat with its lunch over (AdoptLunch); empty seats are adopted too (no new seat per load).
// Log discipline: no line in a decision or an end (they run inside timed sections); the hourly "Riders [day]" line carries the lunch phrase;
// an exception logs one "!!!" line and turns the lunch break off for the load. r12: a lodge removed with lunchers on its seat gives one
// "Riders [lunch]: N lunches ended: lodge gone" line after the frame's timer (FlushLunchLines). Warm: the rider system's WarmWalk
// (SkiRiderSystem.cs; the first lunch end of a game process paid Mono's first-use compile, 4.0 ms).

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    /// <summary>A lunch skier present at a lodge: the lodge and its stay key (SkiRiderSystem.CopyLunching to SkiDayLunchShareSystem's job).</summary>
    internal struct LunchPresent
    {
        public Entity Lodge;
        public uint Stay;
    }

    public sealed partial class SkiRiderSystem
    {
        private const uint LunchLinkRebuildFrames = 4096u, LunchLinkRetryFrames = 256u;
        private const int LunchLinkRetries = 8;
        private const uint LunchEndedFrames = 512u;   // an ended lunch is handed to the job as "ended" this long (8 job passes)
        private const int LunchEndsPerPass = 8;       // critique M5: lunch ends have their own budget (they never starve LeaveNow)
        private const int LunchCheckEvery = 4;        // critique M5: the hide and RiderLive check of a seated luncher every 4th pass

        /// <summary>A party's lunch decision (memory only, held MemoFrames).</summary>
        private sealed class LunchMemo
        {
            public Entity Lodge, Station, Base;
            public bool Top;
            public uint End, DecidedAt;
            public readonly HashSet<Entity> Pending = new HashSet<Entity>();   // members counted at the decision, not seated yet (their seats)
        }

        private struct LunchLinkTo
        {
            public Entity Lodge;
            public float DistM;
        }

        private struct LunchEndNote
        {
            public Entity Lodge;
            public uint At;
        }

        private readonly Dictionary<Entity, Anchor> m_LunchSeats = new Dictionary<Entity, Anchor>();   // lodge -> its lunch seat
        private readonly Dictionary<Entity, List<LunchLinkTo>> m_LunchLinks = new Dictionary<Entity, List<LunchLinkTo>>();   // station -> lodges
        private readonly HashSet<Entity> m_LinkedLodges = new HashSet<Entity>();
        private readonly HashSet<Entity> m_LunchBodies = new HashSet<Entity>();                  // riders on a lunch seat (checked lazily)
        private readonly HashSet<Entity> m_LunchedToday = new HashSet<Entity>();                  // citizens that started a lunch today
        private readonly HashSet<Entity> m_LunchedBodies = new HashSet<Entity>();                 // their creatures (members on a ski carrier)
        private readonly Dictionary<Entity, int> m_LunchesToday = new Dictionary<Entity, int>();  // lodge -> lunches started today
        private readonly HashSet<int> m_LunchMissed = new HashSet<int>();                         // r12: taker keys at a point after 13:45, unlunched (today)
        private readonly HashSet<int> m_LunchLate = new HashSet<int>();                           // r14: taker keys at a point too late after the hungry minute (today)
        private readonly Dictionary<int, LunchMemo> m_LunchMemo = new Dictionary<int, LunchMemo>();   // party id -> its decision
        private readonly Dictionary<Entity, LunchEndNote> m_LunchEndedAt = new Dictionary<Entity, LunchEndNote>();   // citizen -> its ended lunch
        private readonly List<LunchCandidate> m_LunchCands = new List<LunchCandidate>();
        private readonly List<Entity> m_LunchCandLodges = new List<Entity>();
        private readonly List<LunchMemberIn> m_LunchMemberIn = new List<LunchMemberIn>();
        private readonly List<Entity> m_LunchComing = new List<Entity>();
        private readonly List<LunchLodgeIn> m_LinkLodgeIn = new List<LunchLodgeIn>();
        private readonly List<LunchStationIn> m_LinkStationIn = new List<LunchStationIn>();
        private readonly List<LunchLink> m_LinkOut = new List<LunchLink>();
        private readonly List<Entity> m_LinkLodges = new List<Entity>();
        private readonly List<bool> m_LinkEligible = new List<bool>();
        private readonly List<Entity> m_LinkStations = new List<Entity>();
        private readonly HashSet<Entity> m_LinkStationSet = new HashSet<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_LinkViews = new List<SkiResortAttractivenessSystem.LiftScoreView>();
        private readonly Dictionary<Entity, int> m_AreaKey = new Dictionary<Entity, int>();      // sign -> area key (this build)
        private readonly Dictionary<Entity, int> m_StationArea = new Dictionary<Entity, int>();  // station -> area key
        private readonly List<Rider> m_LunchScratch = new List<Rider>();
        private readonly List<Entity> m_LunchBodyScratch = new List<Entity>();
        private readonly List<Entity> m_LunchMembers = new List<Entity>();
        private readonly List<Anchor> m_LunchSeatScratch = new List<Anchor>();
        private readonly List<int> m_MemoScratch = new List<int>();
        private readonly List<Entity> m_EndScratch = new List<Entity>();
        private SkiDayLunchShareSystem m_LunchShare;
        private SkiResortAttractivenessSystem m_LunchAttract;
        private int m_LinkLiftsRev = int.MinValue, m_LinkLodgeRev = int.MinValue, m_LunchDay = int.MinValue, m_LinkRetry;
        private uint m_LinkBuiltAt;
        private bool m_LinksBuilt, m_LunchFailed;
        private int m_LunchTallyRev, m_LunchLinkRev;   // T351b: move when a lunch started / the links were rebuilt (the hub's seat rows)
        private int m_DevLunch;        // bridge rider lunch: 0 = the Option, 1 = on, 2 = off (a session seam, kept across loads)
        private string m_DevThrow;     // bridge rider lunchthrow: the site that throws once (critique H2), null = none
        // the lunch entry points with a guard; "release" = the double fault (the end throws, then its fallback release: the heal backstop)
        private static readonly string[] DevThrowSites = { "decide", "end", "release", "event", "hostcheck", "retire", "adopt", "hold" };
        private int m_LunchPassN;
        private bool m_SweepArmed;     // fix check item 3: the rider table held riders since the load (the off sweep window starts)
        private uint m_SweepFrom;
        private long m_LunchPassTicks, m_LunchPassMaxTicks, m_LunchPasses;
        // r12 (slot 6 finding 2): what the slowest pass did, the first pass of the load, passes over 1 ms, the slowest end, and the first
        // end of the game process (-1: none in this load). Memory only, reset per load.
        private long m_LunchPassFirstTicks, m_LunchEndMaxTicks, m_LunchFirstEndTicks = -1;
        private int m_PassEnds, m_LunchPassMaxEnds, m_LunchPassOver1, m_LunchEarly;
        private int m_LunchStarted, m_LunchJoined, m_LunchEnded, m_LunchSkipNoSeat, m_LunchSkipGuard, m_LunchSkipNoLink, m_LunchSkipApart,
            m_LunchEndSkiOff, m_LunchEndBase, m_LunchEndOther, m_LunchEndHome, m_LunchEndRelease, m_LunchForced, m_LunchAdopted,
            m_LunchWatchdogs, m_LunchDrained, m_LunchSplits, m_LunchJoinRefused, m_LunchStuck, m_LunchPendingGone;
        // r12/lunch2 (slot 7): the decisions asked and the lunches started at a base line arrival and at a top unload, and the board
        // passes that held a ready rider for its ask (one rider can be held in two passes). Memory only, reset per load.
        private int m_LunchAskBase, m_LunchAskTop, m_LunchStartBase, m_LunchStartTop, m_LunchAskHolds;
        // r52: the day skiers in custody while lunch could start today (the lunch rate's denominator). Memory only, reset per load.
        private LunchWindowTally m_LunchWindow = LunchWindowTally.None;

        /// <summary>r12 (slot 6 finding 3): a lodge with lunchers was removed; its Info line is written after the frame's timer.</summary>
        private struct LunchGoneNote
        {
            public Entity Lodge;
            public int Ended, Released;
            public bool DeleteAll;
            public uint Frame;
        }

        private readonly List<LunchGoneNote> m_LunchGoneNotes = new List<LunchGoneNote>();

        private void ForgetLunch()
        {
            m_LunchSeats.Clear();
            m_LunchLinks.Clear();
            m_LinkedLodges.Clear();
            m_LunchBodies.Clear();
            m_LunchedToday.Clear();
            m_LunchedBodies.Clear();
            m_LunchesToday.Clear();
            m_LunchMissed.Clear();
            m_LunchLate.Clear();
            m_LunchTallyRev++;
            m_LunchMemo.Clear();
            m_LunchEndedAt.Clear();
            m_LinkLiftsRev = m_LinkLodgeRev = m_LunchDay = int.MinValue;
            m_LinkBuiltAt = 0;
            m_LinkRetry = 0;
            m_LinksBuilt = m_LunchFailed = false;
            m_LunchPassN = 0;
            m_SweepArmed = false;
            m_SweepFrom = 0;
            m_LunchPassTicks = m_LunchPassMaxTicks = m_LunchPasses = 0;
            m_LunchPassFirstTicks = m_LunchEndMaxTicks = 0;
            m_LunchFirstEndTicks = -1;
            m_PassEnds = m_LunchPassMaxEnds = m_LunchPassOver1 = m_LunchEarly = 0;
            m_LunchGoneNotes.Clear();
            m_LunchStarted = m_LunchJoined = m_LunchEnded = m_LunchSkipNoSeat = m_LunchSkipGuard = m_LunchSkipNoLink = m_LunchSkipApart = 0;
            m_LunchEndSkiOff = m_LunchEndBase = m_LunchEndOther = m_LunchEndHome = m_LunchEndRelease = 0;
            m_LunchForced = m_LunchAdopted = m_LunchWatchdogs = m_LunchDrained = m_LunchSplits = m_LunchJoinRefused = m_LunchStuck = 0;
            m_LunchPendingGone = 0;
            m_LunchAskBase = m_LunchAskTop = m_LunchStartBase = m_LunchStartTop = m_LunchAskHolds = 0;
            m_LunchWindow = LunchWindowTally.None;
            ForgetDeck();   // r102: the deck seats and the r102 counters (SkiRiderSystem.DeckSeats.cs)
        }

        // ================================================================ the switch, the clock, the guard

        /// <summary>The Options switch Lunch break, or the bridge's override.</summary>
        private bool LunchOption() => m_DevLunch == 1 || (m_DevLunch == 0 && SkiResortMod.Settings.SkiResortSettings.LunchBreakOn);

        /// <summary>New lunches start and lunch entries are kept (the lunch job reads it each pass): the Option, custody running, no
        /// exception in the lunch code this load.</summary>
        internal bool LunchOn => m_InGame && !m_Disabled && SkiLunchRules.MayDecide(LunchOption(), m_LunchFailed);

        /// <summary>T351b: the Options switch itself (or the bridge's override), whatever custody is doing: the hub's "off in Options" line.</summary>
        internal bool LunchSwitchOn => LunchOption();

        /// <summary>The bridge's lunch mode (0 = the Option, 1 = forced on, 2 = forced off), for the lunch job's ARMED line (critique L7).</summary>
        internal int DevLunchMode => m_DevLunch;

        /// <summary>The hash day (SkiDayRules.DayKey) and the minute of the day; rolls the once-a-day sets. False before the clock is known.
        /// The line pass calls it too (critique L2: "lunches today" rolls at the day change, not at the first decision).</summary>
        private bool LunchClock(out int day, out int minute)
        {
            day = minute = 0;
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            if (m_Time == null)
                return false;
            day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            minute = SkiResortDayRules.MinuteOf(m_Time.normalizedTime);
            if (day != m_LunchDay)
            {
                m_LunchDay = day;
                m_LunchedToday.Clear();
                m_LunchedBodies.Clear();
                m_LunchesToday.Clear();
                m_LunchMissed.Clear();
                m_LunchLate.Clear();
                m_LunchAskedIn.Clear();
                m_LunchAfter.Clear();
                m_LunchTallyRev++;
            }
            return true;
        }

        private void LunchFail(Exception e)
        {
            m_LunchMemo.Clear();
            if (m_LunchFailed)
                return;
            m_LunchFailed = true;
            Mod.Log.Error($"!!! Riders [lunch] EXCEPTION - the lunch break is off until the next load (custody stays on); every lunch ends in the " +
                          $"next line passes:\n{e}");
        }

        /// <summary>The bridge seam (critique H2): throws once at <paramref name="site"/> when DevLunchThrow named it.</summary>
        private void LunchThrowAt(string site)
        {
            if (m_DevThrow == null)
                return;
            if (m_DevThrow == "release" && site == "end")
            {
                m_DevThrow = "releasenow";   // the double fault: the end throws, then its fallback release throws (the heal backstop)
                throw new InvalidOperationException("bridge rider lunchthrow: a test exception at 'end' (then 'release')");
            }
            if (m_DevThrow != site && !(m_DevThrow == "releasenow" && site == "release"))
                return;
            m_DevThrow = null;
            throw new InvalidOperationException($"bridge rider lunchthrow: a test exception at '{site}'");
        }

        // ================================================================ links

        /// <summary>Rebuilds the station -> linked lodges map when the lifts or the lodge list changed, or every LunchLinkRebuildFrames.</summary>
        private void RefreshLunchLinks(uint now)
        {
            if (m_LunchShare == null)
                m_LunchShare = World.GetExistingSystemManaged<SkiDayLunchShareSystem>();
            if (m_LunchAttract == null)
                m_LunchAttract = World.GetExistingSystemManaged<SkiResortAttractivenessSystem>();
            if (m_LunchShare == null || m_LunchAttract == null)
                return;
            int lodgeRev = m_LunchShare.LunchLodgeRevision, liftRev = LiftsRevision;
            int age = (int)(now - m_LinkBuiltAt);
            if (m_LinksBuilt && lodgeRev == m_LinkLodgeRev && liftRev == m_LinkLiftsRev && age >= 0 && age < (int)LunchLinkRebuildFrames)
                return;
            m_LinksBuilt = true;
            m_LinkLodgeRev = lodgeRev;
            m_LinkLiftsRev = liftRev;
            m_LinkBuiltAt = now;
            m_LunchLinks.Clear();
            m_LinkedLodges.Clear();
            m_AreaKey.Clear();
            m_StationArea.Clear();
            EntityManager em = EntityManager;
            m_LunchAttract.CopyLiftViews(m_LinkViews);
            foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_LinkViews)
            {
                if (v.Sign == Entity.Null)
                    continue;
                int area = AreaKeyOf(v.Sign);
                if (v.Base != Entity.Null)
                    m_StationArea[v.Base] = area;
                if (v.Top != Entity.Null)
                    m_StationArea[v.Top] = area;
            }
            m_LinkStations.Clear();
            m_LinkStationSet.Clear();
            m_LinkStationIn.Clear();
            foreach (RideLoop loop in m_Loops)
            {
                AddLinkStation(loop.Base);
                AddLinkStation(loop.Top);
            }
            m_LunchShare.CopyLunchLodges(m_LinkLodges, m_LinkEligible);
            m_LinkLodgeIn.Clear();
            int unknown = 0;
            for (int i = 0; i < m_LinkLodges.Count; i++)
            {
                Entity lodge = m_LinkLodges[i];
                float3 pos = default;
                int area = -1;
                bool eligible = m_LinkEligible[i] && Live(lodge) && em.TryGetComponent(lodge, out Transform lt) && SetPos(lt, out pos) &&
                                m_LunchAttract.TryGetTopLevelLink(lodge, out Entity sign) && sign != Entity.Null && SetArea(sign, out area);
                if (m_LinkEligible[i] && !eligible)
                    unknown++;
                m_LinkLodgeIn.Add(new LunchLodgeIn(pos, area, eligible, lodge.Index));
            }
            foreach (LunchStationIn st in m_LinkStationIn)
                if (st.Area < 0)
                    unknown++;
            // critique L3: a lodge or a station without its area yet (a load: the lift views or the top-level link not ready) is asked again
            // soon, a few times, not after LunchLinkRebuildFrames
            if (unknown > 0 && m_LinkRetry < LunchLinkRetries)
            {
                m_LinkRetry++;
                m_LinkBuiltAt = now - (LunchLinkRebuildFrames - LunchLinkRetryFrames);
            }
            SkiLunchRules.Links(m_LinkLodgeIn, m_LinkStationIn, m_LinkOut);
            foreach (LunchLink k in m_LinkOut)
            {
                Entity station = m_LinkStations[k.Station], lodge = m_LinkLodges[k.Lodge];
                if (!m_LunchLinks.TryGetValue(station, out List<LunchLinkTo> list))
                    m_LunchLinks[station] = list = new List<LunchLinkTo>(2);
                list.Add(new LunchLinkTo { Lodge = lodge, DistM = k.DistM });
                m_LinkedLodges.Add(lodge);
            }
            m_LunchLinkRev++;
            try
            {
                RebuildDeckSeats(m_LinkLodges, m_LinkEligible);   // r102: the lodges' deck seats, with the links (SkiRiderSystem.DeckSeats.cs)
            }
            catch (Exception e)
            {
                LunchFail(e);   // every caller (the lunch pass, the hub's LunchLinked, the bridge read): the lunch break turns off, custody stays on
            }
        }

        private static bool SetPos(in Transform t, out float3 pos)
        {
            pos = t.m_Position;
            return true;
        }

        private bool SetArea(Entity sign, out int area)
        {
            area = AreaKeyOf(sign);
            return true;
        }

        private int AreaKeyOf(Entity sign)
        {
            if (!m_AreaKey.TryGetValue(sign, out int key))
                m_AreaKey[sign] = key = m_AreaKey.Count;
            return key;
        }

        private void AddLinkStation(Entity station)
        {
            if (!Live(station) || !m_LinkStationSet.Add(station) || !EntityManager.TryGetComponent(station, out Transform t))
                return;
            m_LinkStations.Add(station);
            m_LinkStationIn.Add(new LunchStationIn(t.m_Position, m_StationArea.TryGetValue(station, out int area) ? area : -1));
        }

        // ================================================================ the decision

        /// <summary>A decision point (the top unload, a base line arrival): day rider <paramref name="r"/> at <paramref name="station"/> (a
        /// top when <paramref name="top"/>) of the lift at <paramref name="baseStation"/> goes to lunch at a linked lodge now. True when it was
        /// seated on the lodge's lunch seat (the caller is done with it). Never throws (an exception turns the lunch break off).</summary>
        private bool TryLunch(Rider r, Entity station, bool top, Entity baseStation)
        {
            if (!SkiOutingRules.MayLunch(r.Day, r.Outing) || r.Leaving || r.HomeWait || r.Citizen == Entity.Null || !LunchOn)   // r69: no outing lunch
                return false;
            try
            {
                LunchThrowAt("decide");
                return TryLunchCore(r, station, top, baseStation);
            }
            catch (Exception e)
            {
                LunchFail(e);
                return false;
            }
        }

        private bool TryLunchCore(Rider r, Entity station, bool top, Entity baseStation)
        {
            uint now = m_Simulation.frameIndex;
            if (top)
                m_LunchAskTop++;
            else
                m_LunchAskBase++;
            if (!LunchClock(out int day, out int minute) || m_LunchedToday.Contains(r.Citizen))
                return false;
            Party p = PartyOfRider(r.Body);
            if (p != null && (p.Leaving || p.HomeWait))
                return false;
            RefreshLunchLinks(now);
            if (m_LunchShare == null)
                return false;
            m_LunchLinks.TryGetValue(station, out List<LunchLinkTo> links);
            if (p != null && m_LunchMemo.TryGetValue(p.Id, out LunchMemo memo) && SkiLunchRules.MemoHolds(memo.DecidedAt, now))
                return links != null ? JoinLunch(r, memo, links, station, top, baseStation, now) : RefuseJoin(r, memo, now);   // fix check 1: no link
            // one decision per party: its key's hash (the party's hungry minute and stay), else the citizen's
            int key = p != null ? p.Key : r.Citizen.Index, version = p != null ? -1 : r.Citizen.Version;
            if (!SkiLunchRules.IsTaker(key, version, day))
                return false;
            int hungry = SkiLunchRules.HungryMinute(key, version, day);
            if (minute > SkiLunchRules.LastStartMinute)
            {
                // r12: a taker that found no lunch by 13:45 (one per citizen or party a day). r102: "missed" only when it was asked inside
                // the window and not too late; a taker first asked after 13:45 arrived after lunch (r44: it pays lunch at its arrival lodge)
                LunchMissKind miss = SkiLunchRules.MissKindAfterWindow(m_LunchAskedIn.Contains(key), m_LunchLate.Contains(key));
                if (miss == LunchMissKind.Missed)
                    m_LunchMissed.Add(key);
                else if (miss == LunchMissKind.AfterLunch)
                    m_LunchAfter.Add(key);
                return false;
            }
            if (SkiLunchRules.InAskWindow(minute))
                m_LunchAskedIn.Add(key);   // r102: a taker asked inside the window today
            // r12 (slot 6 finding 1): the decision point nearest the hungry minute, not the first one after it. The next point is the ride
            // up away (a base arrival) or the run down (a top unload): on a big mountain that is game hours (LiftBatch LT-1..LT-4).
            int lead = SkiLunchRules.LeadMinutes(LunchGapFrames(top, baseStation));
            if (!SkiLunchRules.HungryAt(minute, hungry, lead))
                return false;
            // r14/lunch3 (slot 8: the busiest hour 13:30-14:30): no lunch that starts over LateMinutes after the hungry minute
            if (!SkiLunchRules.NotTooLate(minute, hungry))
            {
                m_LunchLate.Add(key);
                return false;
            }
            if (links == null || links.Count == 0)
            {
                m_LunchSkipNoLink++;
                return false;
            }
            // critique H1 / M1: the seats of the members that need lunch and can come; a family that is apart asks again at its next point
            int party = 1;
            m_LunchComing.Clear();
            if (p != null)
            {
                party = PartyLunchSeats(p, r, station, top, baseStation, now, out bool together);
                if (!together)
                {
                    m_LunchSkipApart++;
                    return false;
                }
            }
            m_LunchCands.Clear();
            m_LunchCandLodges.Clear();
            foreach (LunchLinkTo k in links)
            {
                if (!Live(k.Lodge) || !m_LunchShare.TryGetLunchRoom(k.Lodge, out int seats, out int others))
                    continue;
                int ours = m_LunchSeats.TryGetValue(k.Lodge, out Anchor seat) ? LoadOf(seat.Entity) : 0;
                m_LunchCands.Add(new LunchCandidate(k.Lodge.Index, k.DistM, seats, others, ours, ReservedAt(k.Lodge, now)));
                m_LunchCandLodges.Add(k.Lodge);
            }
            // r12: a draw weighted by free seats among the lodges in reach (a big lodge next to a nearer small one gets its share)
            int pick = SkiLunchRules.PickLodgeBySeats(m_LunchCands, party, SkiLunchRules.PickDraw(key, version, day));
            if (pick < 0)
            {
                m_LunchSkipNoSeat++;
                return false;
            }
            Entity lodge = m_LunchCandLodges[pick];
            uint walk = SkiLunchRules.WalkFrames(m_LunchCands[pick].DistM);
            // r14/lunch3: a late lunch ends with its own slot (the hungry minute + the stay), at least LateStayMinMinutes
            uint stay = SkiLunchRules.StayFrames(SkiLunchRules.LateStayMinutes(minute, hungry, SkiLunchRules.StayMinutes(key, version, day)));
            if (!SkiLunchRules.MayLunch(now, minute, hungry, false, walk, stay, RideFramesAt(baseStation), r.Deadline, lead))
            {
                m_LunchSkipGuard++;
                return false;
            }
            uint end = now + walk + stay;
            if (!SeatLunch(r, lodge, station, baseStation, top, now, walk, end))
                return false;
            if (minute < hungry)
                m_LunchEarly++;   // r12: started before the hungry minute (the lead), read by the slot
            if (p != null && m_Parties.ContainsKey(p.Id) && m_LunchComing.Count > 0)
            {
                var made = new LunchMemo { Lodge = lodge, Station = station, Base = baseStation, Top = top, End = end, DecidedAt = now };
                foreach (Entity m in m_LunchComing)
                    made.Pending.Add(m);
                m_LunchMemo[p.Id] = made;
                if (!top)
                    PartyLunchFromLine(p, r, made, links, now);
            }
            return true;
        }

        /// <summary>r12/lunch2: once per board pass of a lift: the line pass asks lunch decisions now (the lunch break on, the line pass
        /// running, the clock in 11:15-13:45). Never throws (an exception turns the lunch break off; the board pass boards as before).</summary>
        private bool LunchAskOpen(out int day, out int minute)
        {
            day = minute = 0;
            if (!LunchOn || (m_DevDayOff & DayOffLinePass) != 0)
                return false;
            try
            {
                return LunchClock(out day, out minute) && minute >= SkiLunchRules.HungryFromMinute && minute <= SkiLunchRules.LastStartMinute;
            }
            catch (Exception e)
            {
                LunchFail(e);
                return false;
            }
        }

        /// <summary>r12/lunch2 (SkiLunchRules.HoldForAsk): the board pass leaves day rider <paramref name="r"/>, ready in a base's line, in
        /// the line until the line pass asked its lunch decision for this arrival (a taker by its party's or its own hash, not lunched today).
        /// Never throws (an exception turns the lunch break off and the rider boards).</summary>
        private bool HoldForLunchAsk(Rider r, int day, int minute, uint now)
        {
            if (!r.Day || r.State != CustodyState.Line || r.Citizen == Entity.Null)
                return false;
            try
            {
                LunchThrowAt("hold");
                Party p = PartyOfRider(r.Body);
                int key = p != null ? p.Key : r.Citizen.Index, version = p != null ? -1 : r.Citizen.Version;
                bool hold = SkiLunchRules.HoldForAsk(true, minute, r.LunchAsked && r.LunchAskedAt == r.ReadyAt, m_LunchedToday.Contains(r.Citizen),
                                                     SkiLunchRules.IsTaker(key, version, day), now, r.ReadyAt);
                if (hold)
                    m_LunchAskHolds++;
                return hold;
            }
            catch (Exception e)
            {
                LunchFail(e);
                return false;
            }
        }

        /// <summary>r12: the frames until this rider's next decision point (SkiLunchRules.LeadMinutes): at a top unload the run down of this
        /// lift (then a base line arrival), at a base line arrival the ride up (then the top unload). 0 for an unknown lift (no lead).</summary>
        private uint LunchGapFrames(bool top, Entity baseStation)
        {
            if (!m_BaseLoop.TryGetValue(baseStation, out int l))
                return 0u;
            return top ? SkiLiftDayRules.RunDownFrames(LengthOf(m_Loops[l])) : RideFramesOf(m_Loops[l]);
        }

        /// <summary>The seats a party decision needs (SkiLunchRules.PartySeats, critique H1): the decider and every member that still needs
        /// lunch (in custody, not lunched today, not going home) and can come. At the top: on this lift's carriers (they unload here soon)
        /// or unloaded here already. At a base: in this line, skiing near, or near by the regroup gate's rule (SkiPartyRules.CanReach).
        /// The members that come (not the decider) go into m_LunchComing (the memo's Pending seats).</summary>
        private int PartyLunchSeats(Party p, Rider decider, Entity station, bool top, Entity baseStation, uint now, out bool together)
        {
            m_LunchMemberIn.Clear();
            m_GateKnown = false;   // PlaceAt measures from baseStation
            foreach (Entity m in p.Members)
            {
                if (m == decider.Body)
                {
                    m_LunchMemberIn.Add(new LunchMemberIn(true, false, false, true));
                    continue;
                }
                bool inTable = m_Riders.TryGetValue(m, out Rider mr);
                bool onSki = !inTable && OnCustodyVehicle(m);
                if (!inTable && !onSki)
                {
                    m_LunchMemberIn.Add(new LunchMemberIn(false, false, false, false));   // out of custody: no seat, holds nobody up
                    continue;
                }
                bool lunched = m_LunchedBodies.Contains(m) || (inTable && (mr.State == CustodyState.DeckSeat || m_LunchedToday.Contains(mr.Citizen)));
                bool home = inTable && (mr.Leaving || mr.HomeWait);
                bool comes;
                if (top)
                    comes = inTable && mr.State == CustodyState.Chair && mr.Host == baseStation;   // on this lift: it unloads here next
                else
                {
                    MemberPlace at = PlaceAt(m, baseStation, false, now);
                    // fix check item 1: a Holding member is never asked (only Line is a decision point), so it cannot come: the family waits
                    comes = !(inTable && mr.State == CustodyState.Holding) &&
                            (at == MemberPlace.HereNotReady || at == MemberPlace.HereLate || SkiPartyRules.CanReach(at) ||
                             (inTable && mr.Host == baseStation && mr.State == CustodyState.Line));
                }
                m_LunchMemberIn.Add(new LunchMemberIn(true, lunched, home, comes));
                if (comes && !lunched && !home)
                    m_LunchComing.Add(m);
            }
            m_GateKnown = false;
            return SkiLunchRules.PartySeats(m_LunchMemberIn, out together);
        }

        /// <summary>The seats the party memos still hold at <paramref name="lodge"/>: their members still to come (critique H1).</summary>
        private int ReservedAt(Entity lodge, uint now)
        {
            int n = 0;
            foreach (LunchMemo m in m_LunchMemo.Values)
                if (m.Lodge == lodge && SkiLunchRules.MemoHolds(m.DecidedAt, now))
                    n += m.Pending.Count;
            return n;
        }

        /// <summary>The members of <paramref name="p"/> ready in the same base's line go to lunch with <paramref name="first"/> in this pass.
        /// One the pass's visibility budget cannot take asks again in the next pass (the memo holds). One still on its way into the line
        /// (not ready) joins at its arrival (critique L1).</summary>
        private void PartyLunchFromLine(Party p, Rider first, LunchMemo memo, List<LunchLinkTo> links, uint now)
        {
            m_LunchMembers.Clear();
            m_LunchMembers.AddRange(p.Members);
            foreach (Entity m in m_LunchMembers)
            {
                if (m == first.Body || !m_Riders.TryGetValue(m, out Rider mr) || !mr.Day || mr.Leaving || mr.HomeWait ||
                    mr.State != CustodyState.Line || mr.Host != memo.Station || !SkiLiftDayRules.AtOrAfter(now, mr.ReadyAt))
                    continue;
                if (m_VisBudget <= 0)
                {
                    mr.LunchAsked = false;
                    m_LineBacklog = true;
                    continue;
                }
                JoinLunch(mr, memo, links, memo.Station, memo.Top, memo.Base, now);
            }
        }

        /// <summary>A member joins its party's lunch (the memo): the party's lodge must be linked to its station, it sits at least
        /// MinJoinFrames before the party's end, and the end, its walk back and one ride fit its own deadline (critique M4, JoinGuard). It
        /// keeps its own station, top flag and base; the memo gives the lodge and the end. A pending member that is refused is a lunch split
        /// (its seat is freed at once, critique H1).</summary>
        private bool JoinLunch(Rider r, LunchMemo memo, List<LunchLinkTo> links, Entity station, bool top, Entity baseStation, uint now)
        {
            if (m_LunchedToday.Contains(r.Citizen) || !Live(memo.Lodge))
                return RefuseJoin(r, memo, now);
            float dist = -1f;
            foreach (LunchLinkTo k in links)
                if (k.Lodge == memo.Lodge)
                {
                    dist = k.DistM;
                    break;
                }
            if (dist < 0f)
                return RefuseJoin(r, memo, now);   // its station is not linked to the party's lodge: it rides on
            uint walk = SkiLunchRules.WalkFrames(dist);
            uint back = top ? walk : SkiLunchRules.WalkFrames(DistanceTo(memo.Lodge, baseStation));
            if (!SkiLunchRules.JoinMemo(now + walk, memo.End) || !SkiLunchRules.JoinGuard(memo.End, back, RideFramesAt(baseStation), r.Deadline))
                return RefuseJoin(r, memo, now);
            if (!SeatLunch(r, memo.Lodge, station, baseStation, top, now, walk, memo.End))
                return RefuseJoin(r, memo, now);
            memo.Pending.Remove(r.Body);
            m_LunchJoined++;
            return true;
        }

        private bool RefuseJoin(Rider r, LunchMemo memo, uint now)
        {
            m_LunchJoinRefused++;
            if (memo.Pending.Remove(r.Body))
                LunchSplit(PartyOfRider(r.Body), r.Body, now);
            return false;
        }

        /// <summary>Fix check item 1: a pending member that can no longer reach a decision point for a reason that is not lunch leaves
        /// Pending now, with no lunch split (lunchPendingGone), so its seat is free at once: it goes home (Leaving, HomeWait: also a top
        /// exit that is not a lap), it is no day rider any more, or it left custody. A member seated on a lunch seat by another path leaves
        /// Pending silently. Pending sets are small (a family), so the scan is cheap.</summary>
        private void PrunePending()
        {
            foreach (LunchMemo memo in m_LunchMemo.Values)
            {
                if (memo.Pending.Count == 0)
                    continue;
                m_EndScratch.Clear();
                foreach (Entity m in memo.Pending)
                {
                    if (m_Riders.TryGetValue(m, out Rider mr))
                    {
                        if (mr.State == CustodyState.DeckSeat)
                            m_EndScratch.Add(m);
                        else if (mr.Leaving || mr.HomeWait || !mr.Day)
                        {
                            m_EndScratch.Add(m);
                            m_LunchPendingGone++;
                        }
                    }
                    else if (!OnCustodyVehicle(m))
                    {
                        m_EndScratch.Add(m);
                        m_LunchPendingGone++;
                    }
                }
                foreach (Entity m in m_EndScratch)
                    memo.Pending.Remove(m);
            }
            m_EndScratch.Clear();
        }

        /// <summary>Critique item 3 (the family deviation): a member the family lunch counted on that does not come (a refused join, or the
        /// memo ran out before it came) leaves its party here, as a lunch split (lunchSplits, also a party split). The split is then made at
        /// one defined point with its own reason. Without it, the lunchers' return gate would find this member a lap away and drop it as
        /// regroupUnreachable, which reads like a lift problem in the slot and gives no lunch reason.</summary>
        private void LunchSplit(Party p, Entity m, uint now)
        {
            m_LunchSplits++;
            if (p == null || !p.Members.Remove(m))
                return;
            m_PartyOf.Remove(m);
            m_PartySplits++;
            if (p.Members.Count < 2)
            {
                EndWait(p, now);
                EndParty(p);
            }
        }

        /// <summary>Hands the rider (one Set) onto the lodge's lunch seat, hidden: the DeckSeat state with its lunch fields.</summary>
        private bool SeatLunch(Rider r, Entity lodge, Entity station, Entity baseStation, bool top, uint now, uint walk, uint end)
        {
            if (!RiderLive(r))
                return false;
            Anchor seat = AnchorAt(lodge, SkiCustodyRules.KindDeckSeat);
            if (seat == null)
                return false;
            Entity from = r.State == CustodyState.Line || r.State == CustodyState.Holding ? r.Host : Entity.Null;
            Hand(r, seat.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.DeckSeat;
            r.Host = lodge;
            r.BoardedAt = 0;
            r.HeldSince = now;
            r.LunchStation = station;
            r.LunchBase = baseStation;
            r.LunchTop = top;
            r.LunchAdopted = false;
            r.LunchStuck = false;
            r.DeckSlot = -1;          // r102: hidden on the walk in; at ArriveAt the lunch pass asks for a deck seat (DeckPass)
            r.DeckTried = false;
            r.ArriveAt = now + walk;
            r.LunchEnd = end;
            r.LunchSeatedAt = now == 0u ? 1u : now;
            // the regroup gate's estimate: a base lunch is back in that base's line after the walk back
            r.ReadyAt = end + (top ? 0u : SkiLunchRules.WalkFrames(DistanceTo(lodge, baseStation)));
            Hide(r);
            m_LunchBodies.Add(r.Body);
            m_LunchedToday.Add(r.Citizen);
            m_LunchedBodies.Add(r.Body);
            m_LunchEndedAt.Remove(r.Citizen);
            m_LunchesToday[lodge] = (m_LunchesToday.TryGetValue(lodge, out int n) ? n : 0) + 1;
            m_LunchStarted++;
            if (top)
                m_LunchStartTop++;
            else
                m_LunchStartBase++;
            m_LunchTallyRev++;
            SkiResortDaySystem.Current?.NoteLunch(lodge, station, LoadOf(seat.Entity));   // T351b: the day ledger (fields only)
            SkiLiftTicketSystem.Current?.NoteLunch(r.Citizen, lodge);   // r44: the lunch part of the lodge spend books at this lodge (queued)
            if (from != Entity.Null)
                m_DirtyLines.Add(from);
            return true;
        }

        // ================================================================ the pass, the end

        /// <summary>In the line pass (its visibility budget, its own end budget): the day roll, the memo prune, the hide check, the ends due
        /// (SkiLunchRules.MustEnd), the Off drain. Timed (critique M5: lunchPassMeanMs / lunchPassMaxMs in rider read).</summary>
        private void LunchPass(uint now)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_PassEnds = 0;
            s_Warm.Note("lunch pass");
            try
            {
                LunchPassCore(now);
            }
            catch (Exception e)
            {
                LunchFail(e);
            }
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            m_LunchPassTicks += dt;
            m_LunchPasses++;
            if (m_LunchPasses == 1)
                m_LunchPassFirstTicks = dt;
            if (dt > m_LunchPassMaxTicks)
            {
                m_LunchPassMaxTicks = dt;
                m_LunchPassMaxEnds = m_PassEnds;   // r12: what the slowest pass did (ends), so a slot can tell an end from the rest
            }
            if (dt * 1000L > System.Diagnostics.Stopwatch.Frequency)
                m_LunchPassOver1++;   // r12: the slot 7 bar: no lunch pass over 1 ms
        }

        private void LunchPassCore(uint now)
        {
            // critique L2: the day roll of "lunches today"; r52: the lunch window's skiers (one CountDay a day)
            // r69: the lunch rate's denominator counts the claimed day skiers only (outing skiers never lunch): as before r69 with it off
            // r102: the day skiers on runs and boot walks count too (they are in custody, on a ski carrier, in no table)
            if (LunchClock(out int day, out int minute) && m_LunchWindow.Tick(day, minute, ClaimedIntercepted))
                m_LunchWindow.Open(LunchWindowTally.CustodyDaySkiers(CountDay(), CountOuting(), ClaimedOnCarriers(), 0), ClaimedIntercepted);
            bool option = LunchOption();
            bool on = SkiLunchRules.MayDecide(option, m_LunchFailed);
            if (!SkiLunchRules.KeepMemo(option, m_LunchFailed))
                m_LunchMemo.Clear();
            else if (m_LunchMemo.Count > 0)
            {
                m_MemoScratch.Clear();
                foreach (KeyValuePair<int, LunchMemo> kv in m_LunchMemo)
                    if (!SkiLunchRules.MemoHolds(kv.Value.DecidedAt, now) || !m_Parties.ContainsKey(kv.Key))
                        m_MemoScratch.Add(kv.Key);
                foreach (int id in m_MemoScratch)
                {
                    // members that never came to the family's lunch: split here (critique item 3), before the lunchers come back
                    LunchMemo gone = m_LunchMemo[id];
                    m_LunchMemo.Remove(id);
                    m_Parties.TryGetValue(id, out Party gp);
                    foreach (Entity m in gone.Pending)
                        LunchSplit(gp, m, now);
                }
                PrunePending();
            }
            if (m_LunchEndedAt.Count > 0)
            {
                m_EndScratch.Clear();
                foreach (KeyValuePair<Entity, LunchEndNote> kv in m_LunchEndedAt)
                    if ((int)(now - kv.Value.At) >= (int)LunchEndedFrames || (int)(now - kv.Value.At) < 0)
                        m_EndScratch.Add(kv.Key);
                foreach (Entity c in m_EndScratch)
                    m_LunchEndedAt.Remove(c);
            }
            bool check = ++m_LunchPassN % LunchCheckEvery == 0;
            int ends = 0;
            m_LunchScratch.Clear();
            m_LunchBodyScratch.Clear();
            foreach (Entity b in m_LunchBodies)
            {
                if (m_Riders.TryGetValue(b, out Rider r) && r.State == CustodyState.DeckSeat)
                    m_LunchScratch.Add(r);
                else
                    m_LunchBodyScratch.Add(b);
            }
            foreach (Entity b in m_LunchBodyScratch)
                m_LunchBodies.Remove(b);   // left the seat (ended, released, dropped): the set is checked lazily
            EntityManager em = EntityManager;
            foreach (Rider r in m_LunchScratch)
            {
                if (r.LunchStuck || !m_Riders.ContainsKey(r.Body) || r.State != CustodyState.DeckSeat)
                    continue;
                bool due = SkiLunchRules.MustEnd(on, m_LunchFailed, r.LunchAdopted, now, r.LunchEnd, r.LunchSeatedAt,
                                                 r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline));
                bool arrive = !due && DeckArrival(r, now, on);   // r102: the walk in is over: a deck seat is asked once (DeckPass)
                if (!due && !check && !arrive)
                    continue;   // critique M5: a seated luncher is looked at every LunchCheckEvery passes, an end at once
                if (!RiderLive(r))
                    continue;
                if (r.DeckSlot < 0 && !em.HasComponent<Unspawned>(r.Body))
                    Hide(r);   // a hide the budget refused when it sat down (r102: a luncher seated on the deck stays visible)
                if (!due)
                {
                    DeckPass(r, now, arrive);   // r102: an arrival takes a free deck seat (else inside); a seated one is checked
                    continue;
                }
                // r102: a seated luncher's end hides it first (DeckStand): one more unit of the visibility budget
                if (ends >= LunchEndsPerPass || m_VisBudget < (r.LunchTop ? 2 : 1) + (r.DeckSlot >= 0 ? 1 : 0))
                {
                    m_LineBacklog = true;   // an end hands and hides (or shows, or releases): whole or not at all in this pass
                    continue;
                }
                ends++;
                if (!on)
                    m_LunchDrained++;
                bool forced = m_LunchFailed || r.LunchAdopted || (int)(now - r.LunchSeatedAt) >= (int)SkiLunchRules.LunchMaxFrames;
                long e0 = System.Diagnostics.Stopwatch.GetTimestamp();
                EndLunchSafe(r, now, forced);
                NoteEndCost(System.Diagnostics.Stopwatch.GetTimestamp() - e0);
            }
            if (!on)
                RetireIdleLunchSeats();
        }

        /// <summary>Off: every lunch seat with nobody on it retires (RetireAnchors deletes it). Sweep calls it too (no line pass runs without
        /// riders). Never throws (critique H2).</summary>
        private void RetireIdleLunchSeats()
        {
            try
            {
                LunchThrowAt("retire");
                foreach (Anchor seat in m_LunchSeats.Values)
                    if (LoadOf(seat.Entity) == 0 && !m_Retire.Contains(seat.Entity))
                        m_Retire.Add(seat.Entity);
            }
            catch (Exception e)
            {
                LunchFail(e);
            }
        }

        /// <summary>EndLunch that never throws out of the lunch code (review: an exception at a custody event reached OnUpdate's catch and
        /// switched off all custody). An exception turns the lunch break off (LunchFail) and releases the rider when it still sits on its
        /// lunch seat (ReleaseLunchRider: at its lift base's walk lanes; if that throws too, the heal takes it).</summary>
        private void EndLunchSafe(Rider r, uint now, bool forced)
        {
            try
            {
                EndLunch(r, now, forced);
            }
            catch (Exception e)
            {
                LunchFail(e);
                if (m_Riders.ContainsKey(r.Body) && r.State == CustodyState.DeckSeat)
                    ReleaseLunchRider(r, "release");
            }
        }

        /// <summary>A lunch rider's release that never throws out of the lunch code (critique H2). If the release throws, the rider stays in
        /// the table (its seat keeps a load, so the seat is never deleted under it), is marked LunchStuck (no lunch code touches it again)
        /// and the heal no longer keeps this rider (SkiCustodyHeal.NoteLunchOff, only this one): its next pass releases it, then RiderLive
        /// drops it from the table. True when released here.</summary>
        private bool ReleaseLunchRider(Rider r, string site)
        {
            try
            {
                NoteLunchEnded(r);
                DeckStand(r, false);   // r102: the seat is free (the release shows the rider at its release spot)
                LunchThrowAt(site);
                if (RiderLive(r))
                    ReleaseRider(r, null);   // the lift base's walk lanes (LunchReleaseBase)
                return true;
            }
            catch (Exception e)
            {
                LunchFail(e);
                if (m_Riders.ContainsKey(r.Body) && !r.LunchStuck)
                {
                    r.LunchStuck = true;
                    m_LunchStuck++;
                    World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteLunchOff(r.Body);
                }
                return false;
            }
        }

        /// <summary>The lunch job removes the mod's entry of this lunch (handed over as "ended" for LunchEndedFrames).</summary>
        private void NoteLunchEnded(Rider r)
        {
            if (r.Citizen != Entity.Null && r.Host != Entity.Null)
                m_LunchEndedAt[r.Citizen] = new LunchEndNote { Lodge = r.Host, At = m_Simulation.frameIndex };
        }

        /// <summary>The end of a lunch (SkiLunchRules.EndRoute). <paramref name="forced"/>: the seat or the lodge gone, an adoption, the
        /// watchdog: never the ski-off (a forced top lunch goes to its lift's base line after the run down).</summary>
        private void EndLunch(Rider r, uint now, bool forced)
        {
            LunchThrowAt("end");
            NoteLunchEnded(r);
            DeckStand(r, true);   // r102: off the deck seat and hidden, before the ski-out or walk-back set
            EntityManager em = EntityManager;
            Entity lodge = r.Host;
            bool lodgeLive = Live(lodge) && em.HasComponent<Transform>(lodge);
            Entity baseStation = r.LunchBase;
            bool baseKnown = Live(baseStation) && m_BaseLoop.ContainsKey(baseStation);
            int l = baseKnown ? m_BaseLoop[baseStation] : -1;
            bool top = r.LunchTop && !forced && !r.LunchAdopted && baseKnown && Live(r.LunchStation) && m_Loops[l].Top == r.LunchStation;
            bool usable = top || (baseKnown && AcceptsRiders(baseStation) && (!ClosedForRiders(baseStation) || WaitsAt(baseStation)));   // T354b critique L4
            Party p = PartyOfRider(r.Body);
            bool past = SkiLiftDayRules.AtOrAfter(now, r.Deadline) || (p != null && (p.Leaving || p.HomeWait));
            if (top && !past && DayExitAtTop(m_Loops[l], r) != TopExit.Lap)
                past = true;
            Entity other = r.Day && !past && !usable ? NearestOpenLift(lodgeLive ? lodge : baseStation, baseStation) : Entity.Null;
            LunchEndRoute route = SkiLunchRules.EndRoute(r.Day, top, usable, past, other != Entity.Null);
            if (forced)
                m_LunchForced++;
            m_LunchEnded++;
            switch (route)
            {
                case LunchEndRoute.SkiOff:
                {
                    RideLoop loop = m_Loops[l];
                    PlaceAtSkiOut(r, loop.Top, lodge);
                    Show(r);   // the skier glides out visible (a chair rider is visible at the top)
                    Func<Entity, Entity, bool> handoff = TopHandoff;
                    if (handoff != null && handoff(r.Body, loop.Top))
                    {
                        NoteOnCarrier(r, loop.Base);   // HandOff removed it from the table: keep its day for TakeIntoLine
                        m_LunchEndSkiOff++;
                        return;
                    }
                    if (!m_Riders.ContainsKey(r.Body) || !RiderLive(r))
                        return;
                    if (DayAtTop(loop, r, TopExit.Lap))   // no run there: the hidden lap (the line anchor of its base)
                    {
                        m_LunchEndSkiOff++;
                        return;
                    }
                    ReleaseRider(r, null, loop.Top);
                    m_LunchEndRelease++;
                    return;
                }
                case LunchEndRoute.BaseLine:
                case LunchEndRoute.OtherLine:
                {
                    Entity to = route == LunchEndRoute.BaseLine ? baseStation : other;
                    uint hidden;
                    if (route == LunchEndRoute.BaseLine && r.LunchTop && baseKnown)
                        hidden = SkiLunchRules.WalkFrames(lodgeLive ? DistanceTo(lodge, m_Loops[l].Top) : 0f) +
                                 SkiLiftDayRules.RunDownFrames(LengthOf(m_Loops[l]));   // a top lunch skis down to its base
                    else
                        hidden = HiddenFrames(lodgeLive ? PosOf(lodge) : PosOf(r.Vehicle), to);
                    if (LunchToLine(r, to, now, hidden))
                    {
                        // r18: from a lodge within a walk of the line (HiddenFramesOf's walk), the walk back is visible (BootWalk.cs)
                        if (lodgeLive && !(route == LunchEndRoute.BaseLine && r.LunchTop && baseKnown) &&
                            math.distance(PosOf(lodge).xz, LoadPointOf(to).xz) <= 2f * SkiLunchRules.LinkM)
                            PlanBootWalk(r, lodge, now, hidden, PartyIndexOf(r.Body), true);
                        if (route == LunchEndRoute.BaseLine)
                            m_LunchEndBase++;
                        else
                            m_LunchEndOther++;
                        return;
                    }
                    break;   // no line anchor: the way home
                }
                case LunchEndRoute.Release:
                    ReleaseRider(r, null);   // not a day rider: the lift base's walk lanes (LunchReleaseBase)
                    m_LunchEndRelease++;
                    return;
            }
            LunchHome(r, now, lodgeLive, baseStation);
        }

        /// <summary>The way home from lunch: on a base's line anchor as a leaving rider (the line pass releases it at its home lodge after the
        /// hidden way there, LeaveNow), else released now at the lift base (its home lodge's walk lanes when it stands).</summary>
        private void LunchHome(Rider r, uint now, bool lodgeLive, Entity baseStation)
        {
            float3 from = lodgeLive ? PosOf(r.Host) : Live(baseStation) || m_StationPos.ContainsKey(baseStation) ? PosOf(baseStation) : PosOf(r.Vehicle);
            Entity anchorBase = Live(baseStation) && m_BaseLoop.ContainsKey(baseStation) ? baseStation : NearestBase(from);
            Anchor line = Live(anchorBase) ? AnchorAt(anchorBase, SkiCustodyRules.KindLineAnchor) : null;
            m_LunchEndHome++;
            if (r.Day)
                NoteExit(HomeExit.Lunch, false);   // r22: from a lunch seat (hidden way home or released here)
            if (line == null || !r.Day)
            {
                bool endVisit = r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline);
                ReleaseRider(r, null, spotHost: r.Day && Live(r.Lodge) ? r.Lodge : Entity.Null, endVisit: endVisit);
                if (r.Day)
                    m_LeftDay++;
                return;
            }
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = anchorBase;
            r.HeldSince = now;
            r.Leaving = true;
            float d = Live(r.Lodge) && EntityManager.HasComponent<Transform>(r.Lodge) ? math.distance(from.xz, PosOf(r.Lodge).xz) : 0f;
            r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, HiddenFramesOf(d), r.Deadline);
            r.LunchAsked = true;
            r.LunchAskedAt = r.ReadyAt;
            Hide(r);
            m_Leaving++;
            m_DirtyLines.Add(anchorBase);
        }

        /// <summary>Into the line of <paramref name="baseStation"/> after <paramref name="hidden"/> frames (hidden, laid out by the line pass).
        /// False when the line anchor cannot be made.</summary>
        private bool LunchToLine(Rider r, Entity baseStation, uint now, uint hidden)
        {
            Anchor a = Live(baseStation) ? AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor) : null;
            if (a == null)
                return false;
            Hand(r, a.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = baseStation;
            r.HeldSince = now;
            r.ReadyAt = now + hidden;
            r.LunchAsked = true;      // this arrival is no decision point: it lunched today
            r.LunchAskedAt = r.ReadyAt;
            Hide(r);
            m_DirtyLines.Add(baseStation);
            return true;
        }

        /// <summary>The hidden way from <paramref name="from"/> to the load point of <paramref name="baseStation"/>.</summary>
        private uint HiddenFrames(float3 from, Entity baseStation) =>
            HiddenFramesOf(Live(baseStation) ? math.distance(from.xz, LoadPointOf(baseStation).xz) : 0f);

        /// <summary>A walk within two link distances, else the hidden ski down (SkiLiftDayRules.RunDownFrames).</summary>
        private static uint HiddenFramesOf(float distanceM) =>
            distanceM <= 2f * SkiLunchRules.LinkM ? SkiLunchRules.WalkFrames(distanceM) : SkiLiftDayRules.RunDownFrames(distanceM);

        private float3 PosOf(Entity e) =>
            Live(e) && EntityManager.TryGetComponent(e, out Transform t) ? t.m_Position : (m_StationPos.TryGetValue(e, out float3 p) ? p : default);

        /// <summary>The ski-out point (SkiLunchRules.SkiOutPoint, on the terrain) as the rider's pose on its seat (one Relative Set), so the
        /// top handoff's glide starts next to the station, not at a lodge up to 200 m away (design risk R4).</summary>
        private void PlaceAtSkiOut(Rider r, Entity top, Entity lodge)
        {
            EntityManager em = EntityManager;
            if (!Live(top) || !em.TryGetComponent(top, out Transform tt) || !em.TryGetComponent(r.Vehicle, out Transform seat))
                return;
            float3 lodgePos = Live(lodge) && em.TryGetComponent(lodge, out Transform lt) ? lt.m_Position : seat.m_Position;
            float3 p = SkiLunchRules.SkiOutPoint(tt.m_Position, lodgePos);
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            float3 local = math.mul(math.inverse(seat.m_Rotation), p - seat.m_Position);
            em.SetComponentData(r.Body, new Relative { m_Position = local, m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
        }

        /// <summary>The lunch seat's pose: the lodge's position on the terrain. r102: a seated luncher's Relative is its deck seat in this
        /// frame (SkiRiderSystem.DeckSeats.cs, TrySeatOnDeck reads the anchor's own Transform).</summary>
        private Transform LunchSeatPose(Entity lodge)
        {
            float3 p = EntityManager.GetComponentData<Transform>(lodge).m_Position;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            return new Transform(p, quaternion.identity);
        }

        /// <summary>A lunch rider's release base: its lift's base (standing or remembered), else Null (PickSpot then takes the nearest base).
        /// Never the lodge: a roadless lodge has no walk lanes (PIPELINE: a released rider away from the walk network despawns).</summary>
        private Entity LunchReleaseBase(Rider r) =>
            r.LunchBase != Entity.Null && (Live(r.LunchBase) || m_StationPos.ContainsKey(r.LunchBase)) ? r.LunchBase : Entity.Null;

        // ================================================================ events, adoption

        /// <summary>A custody event on a lunch rider (SkiCustodyRules.Decide's DeckSeat row): Release = the vanilla release at the lift base
        /// (Delete all), anything else ends the lunch now (forced). True when released. Never throws (critique H2).</summary>
        private bool LunchEvent(Rider r, CustodyOutcome o)
        {
            if (r.LunchStuck)
                return false;
            if (o == CustodyOutcome.Release)
            {
                m_LunchEnded++;
                m_LunchForced++;
                m_LunchEndRelease++;
                return ReleaseLunchRider(r, "event");
            }
            EndLunchSafe(r, m_Simulation.frameIndex, true);
            return false;
        }

        /// <summary>Every frame while a lunch seat exists: a seat whose lodge is gone (bulldozed, Delete all) ends its lunches in this frame
        /// and retires. The heal releases riders of an anchor whose host is gone at its own pass: this comes first. Never throws (critique
        /// H2): an exception turns the lunch break off, and the heal then releases what is left on the seat.</summary>
        private void LunchHostCheck()
        {
            try
            {
                LunchThrowAt("hostcheck");
                LunchHostCheckCore();
            }
            catch (Exception e)
            {
                LunchFail(e);
            }
        }

        private void LunchHostCheckCore()
        {
            m_LunchSeatScratch.Clear();
            foreach (KeyValuePair<Entity, Anchor> kv in m_LunchSeats)
                if (!LodgeStands(kv.Key))   // 1.1 T354a: a destroyed lodge ends its lunches like a removed one
                    m_LunchSeatScratch.Add(kv.Value);
            if (m_LunchSeatScratch.Count == 0)
                return;
            bool deleteAll = SkiDeleteAllSystem.RanThisFrame;
            foreach (Anchor seat in m_LunchSeatScratch)
            {
                m_LunchScratch.Clear();
                foreach (Entity b in m_LunchBodies)
                    if (m_Riders.TryGetValue(b, out Rider r) && r.Vehicle == seat.Entity && r.State == CustodyState.DeckSeat)
                        m_LunchScratch.Add(r);
                int ended = 0, released = 0;
                foreach (Rider r in m_LunchScratch)
                    if (m_Riders.ContainsKey(r.Body) && RiderLive(r) && !r.LunchStuck)
                    {
                        ended++;   // r12: every lunch on the seat ends here (the line's N); "released" counts the Delete all releases
                        if (LunchEvent(r, SkiCustodyRules.Decide(CustodyState.DeckSeat, CustodyEvent.HostRemoved, false, deleteAll)))
                            released++;
                    }
                if (ended > 0)
                    m_LunchGoneNotes.Add(new LunchGoneNote { Lodge = seat.Host, Ended = ended, Released = released, DeleteAll = deleteAll,
                                                             Frame = m_Simulation.frameIndex });   // r12: one Info line after the frame's timer
                if (LoadOf(seat.Entity) > 0)
                    continue;   // a stuck rider still sits on it: the heal releases it, the seat retires after (never deleted under a rider)
                DropAnchor(seat);
                if (!m_Retire.Contains(seat.Entity))
                    m_Retire.Add(seat.Entity);
            }
        }

        /// <summary>Sweep's watchdog: a lunch seated LunchMaxFrames ago takes its end path now. True when it ended.</summary>
        private bool LunchWatchdog(Rider r, uint now)
        {
            if (r.LunchStuck || (int)(now - r.LunchSeatedAt) < (int)SkiLunchRules.LunchMaxFrames)
                return false;
            m_LunchWatchdogs++;
            EndLunchSafe(r, now, true);
            return true;
        }

        /// <summary>A rider adopted on a lunch seat (a save made at lunch): its lunch is over (the first line pass ends it). The station it
        /// came from is not saved: the end takes the nearest open lift's line, else the way home. Never throws (critique H2).</summary>
        private void AdoptLunch(Rider r)
        {
            m_LunchBodies.Add(r.Body);
            uint now = m_Simulation.frameIndex;
            r.LunchAdopted = true;
            r.LunchStation = r.LunchBase = Entity.Null;
            r.LunchTop = false;
            r.ArriveAt = r.LunchEnd = now;
            r.LunchSeatedAt = now == 0u ? 1u : now;
            m_LunchAdopted++;
            // r102: a luncher saved while seated on a deck loads visible (Unspawned is saved, and it had none): hidden now, so no seated
            // pose outlives the load; the first line pass ends the lunch (its lunch is over)
            if (Live(r.Body) && !EntityManager.HasComponent<Unspawned>(r.Body))
                Hide(r);
            try
            {
                LunchThrowAt("adopt");
                if (r.Citizen != Entity.Null && LunchClock(out _, out _))
                {
                    m_LunchedToday.Add(r.Citizen);
                    m_LunchedBodies.Add(r.Body);
                }
            }
            catch (Exception e)
            {
                LunchFail(e);
            }
        }

        // ================================================================ reads (the lunch job, T351b, the bridge)

        /// <summary>For the lunch job: <paramref name="present"/> the lunch skiers present now (the hidden walk in is over), citizen -> lodge
        /// and stay, only while the lunch break is on; <paramref name="ended"/> the lunches that ended in the last LunchEndedFrames (and the
        /// adopted ones), citizen -> lodge, in both modes: the job removes the mod's own entries. Plus the custody sweep (fix check item 3):
        /// custody riders off a lunch seat with lodge Null. Main thread, O(riders) every 64 frames while the sweep runs, else O(lunchers).</summary>
        internal void CopyLunching(NativeParallelHashMap<Entity, LunchPresent> present, NativeParallelHashMap<Entity, Entity> ended)
        {
            present.Clear();
            ended.Clear();
            bool on = LunchOn;
            uint now = m_Simulation.frameIndex;
            foreach (Entity b in m_LunchBodies)
            {
                if (!m_Riders.TryGetValue(b, out Rider r) || r.State != CustodyState.DeckSeat || r.Citizen == Entity.Null)
                    continue;
                if (r.LunchAdopted || r.LunchStuck)
                    ended.TryAdd(r.Citizen, r.Host);
                else if (on && SkiLunchRules.AtOrAfter(now, r.ArriveAt))
                    present.TryAdd(r.Citizen, new LunchPresent { Lodge = r.Host, Stay = r.LunchSeatedAt });
            }
            foreach (KeyValuePair<Entity, LunchEndNote> kv in m_LunchEndedAt)
                if (!present.ContainsKey(kv.Key))
                    ended.TryAdd(kv.Key, kv.Value.Lodge);
            // fix check item 3: the custody sweep. Every custody rider off a lunch seat, lodge Null (any lodge): the job removes its entry
            // when its citizen has no CurrentBuilding (LunchBufferRule.Ours). On always; off only in the window after the riders came back.
            if (!m_SweepArmed && m_Riders.Count > 0)
            {
                m_SweepArmed = true;
                m_SweepFrom = now;
            }
            if (!LunchBufferRule.Sweeps(on, m_SweepArmed, m_SweepFrom, now))
                return;
            foreach (Rider r in m_Riders.Values)
                if (r.State != CustodyState.DeckSeat && r.Citizen != Entity.Null && !present.ContainsKey(r.Citizen))
                    ended.TryAdd(r.Citizen, Entity.Null);
        }

        /// <summary>The lodges that hold a lunch seat (adopted from a save too): the lunch job sweeps their buffers even when SkiDaySystem does
        /// not hand them over (review: a save's lunch entries outlived the load). Appended to <paramref name="into"/>. Main thread.</summary>
        internal void CopyLunchSeatLodges(List<Entity> into)
        {
            foreach (Entity lodge in m_LunchSeats.Keys)
                into.Add(lodge);
            foreach (LunchEndNote n in m_LunchEndedAt.Values)
                into.Add(n.Lodge);   // a seat retired with its last lunch: its ended entries still go
        }

        /// <summary>T351b: the lodge has a lift station within reach (SkiLunchRules.Links). Main thread.</summary>
        internal bool LunchLinked(Entity lodge)
        {
            if (m_InGame)
                RefreshLunchLinks(m_Simulation.frameIndex);
            return m_LinkedLodges.Contains(lodge);
        }

        /// <summary>T351b: moves when a lunch started, the lunch day rolled or the links were rebuilt (the hub's lodge seat rows rebuild on it).</summary>
        internal int LunchViewRevision => unchecked(m_LunchTallyRev * 31 + m_LunchLinkRev);

        /// <summary>T351b: lunches started at this lodge today (memory only: since the load on the load's day).</summary>
        internal int LunchesToday(Entity lodge) => m_LunchesToday.TryGetValue(lodge, out int n) ? n : 0;

        /// <summary>T351b: our lunch skiers at this lodge now (walking in or eating).</summary>
        internal int AtLunch(Entity lodge) => m_LunchSeats.TryGetValue(lodge, out Anchor s) ? LoadOf(s.Entity) : 0;

        private int AtLunchAll()
        {
            int n = 0;
            foreach (Anchor s in m_LunchSeats.Values)
                n += LoadOf(s.Entity);
            return n;
        }

        private int LunchesTodayAll()
        {
            int n = 0;
            foreach (int v in m_LunchesToday.Values)
                n += v;
            return n;
        }

        private double LunchPassMeanMs() =>
            m_LunchPasses > 0 ? m_LunchPassTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / m_LunchPasses : 0.0;

        private double LunchPassMaxMs() => TicksMs(m_LunchPassMaxTicks);

        private static double TicksMs(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private static string Ms4(double ms) => ms.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);

        private static bool s_LunchEndSeen;   // the game process's first lunch end was timed

        /// <summary>r12: one lunch end's cost (EndLunchSafe): the slowest of the load, and the first end of the game process.</summary>
        private void NoteEndCost(long ticks)
        {
            m_PassEnds++;
            if (ticks > m_LunchEndMaxTicks)
                m_LunchEndMaxTicks = ticks;
            if (!s_LunchEndSeen)
            {
                s_LunchEndSeen = true;
                m_LunchFirstEndTicks = ticks;
            }
        }

        /// <summary>r12: after the frame's timer (OnUpdate): one Info line per lodge removed with lunchers on its seat (slot 6 finding 3;
        /// T351A section 6 step 5 reads "lunches ended").</summary>
        private void FlushLunchLines()
        {
            if (m_LunchGoneNotes.Count == 0)
                return;
            foreach (LunchGoneNote n in m_LunchGoneNotes)
                Mod.Log.Info($"Riders [lunch]: {n.Ended} lunches ended: lodge gone ({n.Lodge.Index}:{n.Lodge.Version}" +
                             $"{(n.DeleteAll ? ", Delete all" : "")}); {n.Released} of them released at their lift base; the seat retires when empty; " +
                             $"at frame {n.Frame}");
            m_LunchGoneNotes.Clear();
        }

        /// <summary>The lunch phrase of the hourly "Riders [day]" line.</summary>
        private string LunchText() =>
            $"lunch {(LunchOn ? "on" : "off")}{(m_LunchFailed ? " (failed)" : "")}{(m_DevLunch != 0 ? $" (bridge mode {m_DevLunch})" : "")}: " +
            $"{AtLunchAll()} at lunch ({DeckText()}), {LunchesTodayAll()} lunches today of {m_LunchWindow.Skiers} day skiers in custody while lunch could start " +
            $"({m_LunchWindow.AtOpen} at the first pass after 11:15, on runs included, {m_LunchWindow.Taken} taken in by 13:45); this load {m_LunchStarted} started ({m_LunchJoined} joined a family's, " +
            $"{m_LunchJoinRefused} joins refused, {m_LunchSplits} family members left out, {m_LunchPendingGone} went home first), skipped {m_LunchSkipNoSeat} for no seat, " +
            $"{m_LunchSkipNoLink} for no linked lodge, {m_LunchSkipGuard} for the day's end, {m_LunchSkipApart} for a family apart; ended " +
            $"{m_LunchEnded}: {m_LunchEndSkiOff} skied off, {m_LunchEndBase} to the base line, {m_LunchEndOther} to another lift, " +
            $"{m_LunchEndHome} home, {m_LunchEndRelease} released ({m_LunchForced} forced, {m_LunchWatchdogs} by the watchdog, {m_LunchDrained} " +
            $"by the switch, {m_LunchAdopted} adopted at the load, {m_LunchStuck} left to the heal); {m_LunchEarly} started before the hungry " +
            $"minute, {m_LunchMissed.Count} takers missed lunch today (asked by 13:45), {m_LunchAfter.Count} arrived after lunch, {m_LunchLate.Count} skipped it as too late; started at a base {m_LunchStartBase}, at a top {m_LunchStartTop}; asked at a base " +
            $"{m_LunchAskBase}, at a top {m_LunchAskTop}, {m_LunchAskHolds} board holds for the ask; lunch pass mean " +
            $"{LunchPassMeanMs():0.000} ms, max {LunchPassMaxMs():0.000} ms ({m_LunchPassMaxEnds} ends in it) over {m_LunchPasses} passes, " +
            $"{m_LunchPassOver1} over 1 ms, first {TicksMs(m_LunchPassFirstTicks):0.000} ms; slowest end {TicksMs(m_LunchEndMaxTicks):0.000} ms" +
            (m_LunchFirstEndTicks >= 0 ? $", the game's first end {TicksMs(m_LunchFirstEndTicks):0.000} ms" : "");

        private string LunchJson() =>
            $"\"lunchOn\":{(LunchOn ? "true" : "false")},\"lunchFailed\":{(m_LunchFailed ? "true" : "false")},\"disabled\":{(m_Disabled ? "true" : "false")}," +
            $"\"atLunch\":{AtLunchAll()},\"lunchesToday\":{LunchesTodayAll()},\"lunchSeats\":{m_LunchSeats.Count},\"lunchStarted\":{m_LunchStarted}," +
            $"\"lunchJoined\":{m_LunchJoined},\"lunchJoinRefused\":{m_LunchJoinRefused},\"lunchSplits\":{m_LunchSplits},\"lunchPendingGone\":{m_LunchPendingGone}," +
            $"\"lunchSkipNoSeat\":{m_LunchSkipNoSeat},\"lunchSkipNoLink\":{m_LunchSkipNoLink},\"lunchSkipGuard\":{m_LunchSkipGuard}," +
            $"\"lunchSkipApart\":{m_LunchSkipApart},\"lunchEnded\":{m_LunchEnded},\"lunchEndSkiOff\":{m_LunchEndSkiOff},\"lunchEndBase\":{m_LunchEndBase}," +
            $"\"lunchEndOther\":{m_LunchEndOther},\"lunchEndHome\":{m_LunchEndHome},\"lunchEndRelease\":{m_LunchEndRelease},\"lunchForced\":{m_LunchForced}," +
            $"\"lunchWatchdogs\":{m_LunchWatchdogs},\"lunchDrained\":{m_LunchDrained},\"lunchAdopted\":{m_LunchAdopted},\"lunchStuck\":{m_LunchStuck}," +
            $"\"lunchPassMeanMs\":{LunchPassMeanMs().ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)}," +
            $"\"lunchPassMaxMs\":{LunchPassMaxMs().ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)},\"lunchPasses\":{m_LunchPasses}," +
            $"\"lunchPassMaxEnds\":{m_LunchPassMaxEnds},\"lunchPassOver1Ms\":{m_LunchPassOver1},\"lunchPassFirstMs\":{Ms4(TicksMs(m_LunchPassFirstTicks))}," +
            $"\"lunchEndMaxMs\":{Ms4(TicksMs(m_LunchEndMaxTicks))},\"lunchFirstEndMs\":{(m_LunchFirstEndTicks >= 0 ? Ms4(TicksMs(m_LunchFirstEndTicks)) : "-1")}," +
            $"\"lunchWarm\":\"{s_Warm.State}\",\"lunchEarly\":{m_LunchEarly},\"lunchMissed\":{m_LunchMissed.Count}," +
            $"\"lunchStartBase\":{m_LunchStartBase},\"lunchStartTop\":{m_LunchStartTop},\"lunchAskBase\":{m_LunchAskBase},\"lunchAskTop\":{m_LunchAskTop}," +
            $"\"lunchAskHolds\":{m_LunchAskHolds},\"lunchLate\":{m_LunchLate.Count},\"lunchWindowSkiers\":{m_LunchWindow.Skiers}," +
            $"\"lunchWindowAtOpen\":{m_LunchWindow.AtOpen},\"lunchWindowTaken\":{m_LunchWindow.Taken}," + DeckJson();

        /// <summary>Dev seam (bridge rider lunch): 0 = the Option, 1 = forced on, 2 = forced off. Returns the read.</summary>
        public string DevLunch(int mode)
        {
            m_DevLunch = mode < 0 || mode > 2 ? 0 : mode;
            Mod.Log.Info($"Riders [dev]: lunch break {(m_DevLunch == 0 ? "follows the Option" : m_DevLunch == 1 ? "forced ON" : "forced OFF")}");
            return DevLunchRead();
        }

        /// <summary>Dev seam (bridge rider lunchthrow, critique H2): the next pass through <paramref name="site"/> throws once. Sites: decide,
        /// end, release (the fallback release after an end threw: use with end), event (a Delete all release), hostcheck, retire, adopt,
        /// hold (r12/lunch2: the board pass's hold for the ask, in 11:15-13:45 with a taker ready in a base's line).
        /// The slot then reads disabled:false (custody on) and lunchFailed:true. Returns the read.</summary>
        public string DevLunchThrow(string site)
        {
            if (!string.IsNullOrEmpty(site) && Array.IndexOf(DevThrowSites, site) < 0)
                throw new ArgumentException($"lunchthrow: unknown site '{site}' ({string.Join(", ", DevThrowSites)})");
            m_DevThrow = string.IsNullOrEmpty(site) ? null : site;
            Mod.Log.Info($"Riders [dev]: lunch throw armed at '{m_DevThrow ?? "none"}'");
            return DevLunchRead();
        }

        /// <summary>Dev read (bridge rider lunchread): the switch, the counters, the memos, the ends due, and per lodge (linked or with a
        /// seat): its stations, our lunchers (present / walking in), lunches today, and the seats the lunch job read. Main thread.</summary>
        public string DevLunchRead()
        {
            uint now = m_Simulation.frameIndex;
            if (m_InGame)
                RefreshLunchLinks(now);
            var lodges = new HashSet<Entity>(m_LinkedLodges);
            foreach (Entity l in m_LunchSeats.Keys)
                lodges.Add(l);
            var stations = new Dictionary<Entity, int>();
            var nearestOf = new Dictionary<Entity, int>();   // r12: stations where this lodge is the nearest link (PickLodge's first choice)
            var inReachOf = new Dictionary<Entity, int>();   // r12: stations where this lodge is in reach (PickLodgeBySeats)
            foreach (KeyValuePair<Entity, List<LunchLinkTo>> kv in m_LunchLinks)
            {
                Entity best = Entity.Null;
                float bestM = float.MaxValue;
                foreach (LunchLinkTo k in kv.Value)
                {
                    stations[k.Lodge] = (stations.TryGetValue(k.Lodge, out int n) ? n : 0) + 1;
                    if (k.DistM < bestM || (k.DistM == bestM && k.Lodge.Index < best.Index))
                    {
                        bestM = k.DistM;
                        best = k.Lodge;
                    }
                }
                if (best != Entity.Null)
                    nearestOf[best] = (nearestOf.TryGetValue(best, out int b) ? b : 0) + 1;
                foreach (LunchLinkTo k in kv.Value)   // r12: in reach of this station (PickLodgeBySeats, seats aside)
                    if (k.DistM <= bestM + SkiLunchRules.ReachExtraM)
                        inReachOf[k.Lodge] = (inReachOf.TryGetValue(k.Lodge, out int ir) ? ir : 0) + 1;
            }
            var present = new Dictionary<Entity, int>();
            int due = 0, pending = 0;
            bool on = LunchOn;
            foreach (Entity b in m_LunchBodies)
            {
                if (!m_Riders.TryGetValue(b, out Rider r) || r.State != CustodyState.DeckSeat)
                    continue;
                if (SkiLiftDayRules.AtOrAfter(now, r.ArriveAt))
                    present[r.Host] = (present.TryGetValue(r.Host, out int n) ? n : 0) + 1;
                if (SkiLunchRules.MustEnd(on, m_LunchFailed, r.LunchAdopted, now, r.LunchEnd, r.LunchSeatedAt, r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline)))
                    due++;
            }
            foreach (LunchMemo m in m_LunchMemo.Values)
                pending += m.Pending.Count;
            var sb = new StringBuilder(512);
            sb.Append("{\"frame\":").Append(now).Append(",\"option\":").Append(LunchOption() ? "true" : "false").Append(",\"dev\":").Append(m_DevLunch)
              .Append(",\"devThrow\":\"").Append(m_DevThrow ?? "").Append('"')
              .Append(",\"memos\":").Append(m_LunchMemo.Count).Append(",\"memoPending\":").Append(pending).Append(",\"endsDue\":").Append(due)
              .Append(",\"endedNotes\":").Append(m_LunchEndedAt.Count).Append(",\"stationsLinked\":").Append(m_LunchLinks.Count)
              .Append(',').Append(LunchJson()).Append("\"lodges\":[");
            bool first = true;
            foreach (Entity l in lodges)
            {
                int seats = -1, others = -1;
                if (m_LunchShare != null && m_LunchShare.TryGetLunchRoom(l, out int s, out int o))
                {
                    seats = s;
                    others = o;
                }
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"lodge\":\"").Append(l.Index).Append(':').Append(l.Version).Append("\",\"linked\":").Append(m_LinkedLodges.Contains(l) ? "true" : "false")
                  .Append(",\"stations\":").Append(stations.TryGetValue(l, out int st) ? st : 0)
                  .Append(",\"nearestOf\":").Append(nearestOf.TryGetValue(l, out int no) ? no : 0)
                  .Append(",\"inReachOf\":").Append(inReachOf.TryGetValue(l, out int iro) ? iro : 0)
                  .Append(",\"ours\":").Append(AtLunch(l)).Append(",\"present\":").Append(present.TryGetValue(l, out int pr) ? pr : 0)
                  .Append(",\"reserved\":").Append(ReservedAt(l, now))
                  .Append(",\"lunchesToday\":").Append(LunchesToday(l)).Append(",\"seats\":").Append(seats).Append(",\"others\":").Append(others).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
