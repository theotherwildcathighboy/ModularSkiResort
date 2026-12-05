// The skier lunch break (1.1 T351a, docs/research/1.1/T351-DESIGN.md sections 2-6, owner calls 1-8). The pure rules are SkiLunchRules.cs
// (LiftBatch LU-1..LU-8); this partial applies them on top of the custody core (SkiRiderSystem.cs) and the lift day (SkiRiderSystem.Day.cs).
//   links    RefreshLunchLinks: the lodges of SkiDayLunchShareSystem's list x the stations of the known lifts (SkiLunchRules.Links), per ski
//            area (the lodge's top-level link, the lift views' signs). Rebuilt when the lift list or the lodge list changed, and every
//            LunchLinkRebuildFrames (a sign moved). Main thread, lodges x stations distance checks; never per frame.
//   decide   TryLunch at two decision points: a day rider's top unload with a lap ahead (UnloadAtTop), and a day rider's arrival in a base's
//            line (the line pass, once per arrival). Hungry by the hash of the citizen or its party, not lunched today, a linked lodge with
//            room for the whole party (SkiLunchRules.PickLodge over the seats the lunch job read), the day guard (MayLunch).
//   seat     Hand (one Set) onto the lodge's lunch seat: a SkiSkierCarrierA anchor marked SkiCustodyVehicle kind 7 (KindDeckSeat), m_Host = the
//            lodge, made on first use like the line anchors (AnchorAt). Hidden. State DeckSeat, Host = the lodge.
//   present  from ArriveAt (the end of the hidden walk) CopyLunching hands the citizen to the lunch job, which lists it in the lodge's
//            LocationVisitor buffer once per stay and removes the entry after the lunch (SkiDayLunchShareSystem, the only writer).
//   end      LunchPass (in the line pass, budgeted like a reroute) at LunchEnd: SkiLunchRules.EndRoute. A top lodge: the ski-out point, then
//            TopHandoff (a ski carrier) or the hidden lap; a base lodge: that base's line after the walk back; its lift gone or closed: the
//            line of the nearest open lift; past the deadline or the party going home: the way home; not a day rider: released at the lift
//            base's walk lanes. A forced end (the seat or the lodge gone, an adoption, the watchdog) never skis off.
//   party    one decision per party (its key's hash). The memo holds MemoFrames: members in the same base line go along in the same pass,
//            members that reach a station linked to the party's lodge later join with the same end (SkiLunchRules.JoinMemo).
//   off      the Options switch Lunch break (read every line pass) or an exception here: every lunch ends in the next passes, no memo, no new
//            decision, empty lunch seats retire (SkiLunchRules.MayDecide / MustEnd / KeepMemo; the T350-OFF pattern).
//   events   the seat deleted (OnCarriersDeleted), the lodge removed (LunchHostCheck every frame while a seat exists, so before the heal's
//            pass sees the seat), the watchdog (Sweep): SkiCustodyRules.Decide's DeckSeat row (LunchEvent).
// Memory only: a load adopts a rider on a lunch seat with its lunch over (AdoptLunch); empty seats are adopted too (no new seat per load).
// Log discipline: no line in a decision or an end (they run inside timed sections); the hourly "Riders [day]" line carries the lunch phrase;
// an exception logs one "!!!" line and turns the lunch break off for the load.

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
        private const uint LunchLinkRebuildFrames = 4096u;

        /// <summary>A party's lunch decision (memory only, held MemoFrames).</summary>
        private sealed class LunchMemo
        {
            public Entity Lodge, Station, Base;
            public bool Top;
            public uint End, DecidedAt;
            public int Reserved;   // seats the party still holds at the lodge (members not seated yet)
        }

        private struct LunchLinkTo
        {
            public Entity Lodge;
            public float DistM;
        }

        private readonly Dictionary<Entity, Anchor> m_LunchSeats = new Dictionary<Entity, Anchor>();   // lodge -> its lunch seat
        private readonly Dictionary<Entity, List<LunchLinkTo>> m_LunchLinks = new Dictionary<Entity, List<LunchLinkTo>>();   // station -> lodges
        private readonly HashSet<Entity> m_LinkedLodges = new HashSet<Entity>();
        private readonly HashSet<Entity> m_LunchedToday = new HashSet<Entity>();                  // citizens that started a lunch today
        private readonly Dictionary<Entity, int> m_LunchesToday = new Dictionary<Entity, int>();  // lodge -> lunches started today
        private readonly Dictionary<int, LunchMemo> m_LunchMemo = new Dictionary<int, LunchMemo>();   // party id -> its decision
        private readonly List<LunchCandidate> m_LunchCands = new List<LunchCandidate>();
        private readonly List<Entity> m_LunchCandLodges = new List<Entity>();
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
        private readonly List<Entity> m_LunchMembers = new List<Entity>();
        private readonly List<Anchor> m_LunchSeatScratch = new List<Anchor>();
        private readonly List<int> m_MemoScratch = new List<int>();
        private SkiDayLunchShareSystem m_LunchShare;
        private SkiResortAttractivenessSystem m_LunchAttract;
        private int m_LinkLiftsRev = int.MinValue, m_LinkLodgeRev = int.MinValue, m_LunchDay = int.MinValue;
        private uint m_LinkBuiltAt;
        private bool m_LinksBuilt, m_LunchFailed;
        private int m_LunchTallyRev, m_LunchLinkRev;   // T351b: move when a lunch started / the links were rebuilt (the hub's seat rows)
        private int m_DevLunch;   // bridge rider lunch: 0 = the Option, 1 = on, 2 = off (a session seam, kept across loads)
        private int m_LunchStarted, m_LunchJoined, m_LunchEnded, m_LunchSkipNoSeat, m_LunchSkipGuard, m_LunchSkipNoLink, m_LunchEndSkiOff,
            m_LunchEndBase, m_LunchEndOther, m_LunchEndHome, m_LunchEndRelease, m_LunchForced, m_LunchAdopted, m_LunchWatchdogs, m_LunchDrained;

        private void ForgetLunch()
        {
            m_LunchSeats.Clear();
            m_LunchLinks.Clear();
            m_LinkedLodges.Clear();
            m_LunchedToday.Clear();
            m_LunchesToday.Clear();
            m_LunchTallyRev++;
            m_LunchMemo.Clear();
            m_LinkLiftsRev = m_LinkLodgeRev = m_LunchDay = int.MinValue;
            m_LinkBuiltAt = 0;
            m_LinksBuilt = m_LunchFailed = false;
            m_LunchStarted = m_LunchJoined = m_LunchEnded = m_LunchSkipNoSeat = m_LunchSkipGuard = m_LunchSkipNoLink = 0;
            m_LunchEndSkiOff = m_LunchEndBase = m_LunchEndOther = m_LunchEndHome = m_LunchEndRelease = 0;
            m_LunchForced = m_LunchAdopted = m_LunchWatchdogs = m_LunchDrained = 0;
        }

        // ================================================================ the switch and the clock

        /// <summary>The Options switch Lunch break, or the bridge's override.</summary>
        private bool LunchOption() => m_DevLunch == 1 || (m_DevLunch == 0 && SkiResortMod.Settings.SkiResortSettings.LunchBreakOn);

        /// <summary>New lunches start and lunch entries are kept (the lunch job reads it each pass): the Option, custody running, no
        /// exception in the lunch code this load.</summary>
        internal bool LunchOn => m_InGame && !m_Disabled && SkiLunchRules.MayDecide(LunchOption(), m_LunchFailed);

        /// <summary>T351b: the Options switch itself (or the bridge's override), whatever custody is doing: the hub's "off in Options" line.</summary>
        internal bool LunchSwitchOn => LunchOption();

        /// <summary>The hash day (SkiDayRules.DayKey) and the minute of the day; rolls the once-a-day set. False before the clock is known.</summary>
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
                m_LunchesToday.Clear();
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
            Mod.Log.Error($"!!! Riders [lunch] EXCEPTION - the lunch break is off until the next load; every lunch ends in the next line passes:\n{e}");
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
            for (int i = 0; i < m_LinkLodges.Count; i++)
            {
                Entity lodge = m_LinkLodges[i];
                float3 pos = default;
                int area = -1;
                bool eligible = m_LinkEligible[i] && Live(lodge) && em.TryGetComponent(lodge, out Transform lt) && SetPos(lt, out pos) &&
                                m_LunchAttract.TryGetTopLevelLink(lodge, out Entity sign) && sign != Entity.Null && SetArea(sign, out area);
                m_LinkLodgeIn.Add(new LunchLodgeIn(pos, area, eligible, lodge.Index));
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
            if (!r.Day || r.Leaving || r.HomeWait || r.Citizen == Entity.Null || !LunchOn)
                return false;
            try
            {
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
                return links != null && JoinLunch(r, memo, links, station, top, baseStation, now);
            // one decision per party: its key's hash (the party's hungry minute and stay), else the citizen's
            int key = p != null ? p.Key : r.Citizen.Index, version = p != null ? -1 : r.Citizen.Version;
            if (!SkiLunchRules.IsTaker(key, version, day))
                return false;
            int hungry = SkiLunchRules.HungryMinute(key, version, day);
            if (minute < hungry || minute > SkiLunchRules.LastStartMinute)
                return false;
            if (links == null || links.Count == 0)
            {
                m_LunchSkipNoLink++;
                return false;
            }
            int party = p != null ? math.max(1, p.Members.Count) : 1;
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
            int pick = SkiLunchRules.PickLodge(m_LunchCands, party);
            if (pick < 0)
            {
                m_LunchSkipNoSeat++;
                return false;
            }
            Entity lodge = m_LunchCandLodges[pick];
            uint walk = SkiLunchRules.WalkFrames(m_LunchCands[pick].DistM);
            uint stay = SkiLunchRules.StayFrames(SkiLunchRules.StayMinutes(key, version, day));
            if (!SkiLunchRules.MayLunch(now, minute, hungry, false, walk, stay, RideFramesAt(baseStation), r.Deadline))
            {
                m_LunchSkipGuard++;
                return false;
            }
            uint end = now + walk + stay;
            if (!SeatLunch(r, lodge, station, baseStation, top, now, walk, end))
                return false;
            if (p != null && m_Parties.ContainsKey(p.Id))
            {
                var made = new LunchMemo
                {
                    Lodge = lodge, Station = station, Base = baseStation, Top = top, End = end, DecidedAt = now, Reserved = math.max(0, party - 1),
                };
                m_LunchMemo[p.Id] = made;
                if (!top)
                    PartyLunchFromLine(p, r, made, links, now);
            }
            return true;
        }

        /// <summary>The seats the party memos still hold at <paramref name="lodge"/>.</summary>
        private int ReservedAt(Entity lodge, uint now)
        {
            int n = 0;
            foreach (LunchMemo m in m_LunchMemo.Values)
                if (m.Lodge == lodge && SkiLunchRules.MemoHolds(m.DecidedAt, now))
                    n += m.Reserved;
            return n;
        }

        /// <summary>The members of <paramref name="p"/> in the same base's line go to lunch with <paramref name="first"/> in this pass. One
        /// the pass's visibility budget cannot take asks again in the next pass (the memo holds).</summary>
        private void PartyLunchFromLine(Party p, Rider first, LunchMemo memo, List<LunchLinkTo> links, uint now)
        {
            m_LunchMembers.Clear();
            m_LunchMembers.AddRange(p.Members);
            foreach (Entity m in m_LunchMembers)
            {
                if (m == first.Body || !m_Riders.TryGetValue(m, out Rider mr) || !mr.Day || mr.Leaving || mr.HomeWait ||
                    mr.State != CustodyState.Line || mr.Host != memo.Station)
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

        /// <summary>A member joins its party's lunch (the memo): the party's lodge must be linked to its station, and it sits at least
        /// MinJoinFrames before the party's end. It keeps its own station, top flag and base (review: a member that came from the base must
        /// not ski off a top it never rode up to); the memo gives the lodge and the end.</summary>
        private bool JoinLunch(Rider r, LunchMemo memo, List<LunchLinkTo> links, Entity station, bool top, Entity baseStation, uint now)
        {
            if (m_LunchedToday.Contains(r.Citizen) || !Live(memo.Lodge))
                return false;
            float dist = -1f;
            foreach (LunchLinkTo k in links)
                if (k.Lodge == memo.Lodge)
                {
                    dist = k.DistM;
                    break;
                }
            if (dist < 0f)
                return false;   // its station is not linked to the party's lodge: it rides on (the regroup gate)
            uint walk = SkiLunchRules.WalkFrames(dist);
            if (!SkiLunchRules.JoinMemo(now + walk, memo.End))
                return false;
            if (!SeatLunch(r, memo.Lodge, station, baseStation, top, now, walk, memo.End))
                return false;
            memo.Reserved = math.max(0, memo.Reserved - 1);
            m_LunchJoined++;
            return true;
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
            r.ArriveAt = now + walk;
            r.LunchEnd = end;
            r.LunchSeatedAt = now == 0u ? 1u : now;
            // the regroup gate's estimate (PlaceAt): a base lunch is back in that base's line after the walk back
            r.ReadyAt = end + (top ? 0u : SkiLunchRules.WalkFrames(DistanceTo(lodge, baseStation)));
            Hide(r);
            m_LunchedToday.Add(r.Citizen);
            m_LunchesToday[lodge] = (m_LunchesToday.TryGetValue(lodge, out int n) ? n : 0) + 1;
            m_LunchStarted++;
            m_LunchTallyRev++;
            SkiResortDaySystem.Current?.NoteLunch(lodge, station, LoadOf(seat.Entity));   // T351b: the day ledger (fields only)
            if (from != Entity.Null)
                m_DirtyLines.Add(from);
            return true;
        }

        // ================================================================ the pass, the end

        /// <summary>In the line pass (its budgets): the memo prune, the hide check, the ends due (SkiLunchRules.MustEnd), the Off drain.</summary>
        private void LunchPass(uint now)
        {
            try
            {
                LunchPassCore(now);
            }
            catch (Exception e)
            {
                LunchFail(e);
            }
        }

        private void LunchPassCore(uint now)
        {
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
                    m_LunchMemo.Remove(id);
            }
            m_LunchScratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.DeckSeat)
                    m_LunchScratch.Add(r);
            EntityManager em = EntityManager;
            foreach (Rider r in m_LunchScratch)
            {
                if (!m_Riders.ContainsKey(r.Body) || r.State != CustodyState.DeckSeat || !RiderLive(r))
                    continue;
                if (!em.HasComponent<Unspawned>(r.Body))
                    Hide(r);   // a hide the budget refused when it sat down
                if (!SkiLunchRules.MustEnd(on, m_LunchFailed, r.LunchAdopted, now, r.LunchEnd, r.LunchSeatedAt))
                    continue;
                if (m_ReleaseBudget <= 0 || m_VisBudget < (r.LunchTop ? 2 : 1))
                {
                    m_LineBacklog = true;   // an end hands and hides (or shows, or releases): whole or not at all in this pass
                    continue;
                }
                m_ReleaseBudget--;
                if (!on)
                    m_LunchDrained++;
                bool forced = m_LunchFailed || r.LunchAdopted || (int)(now - r.LunchSeatedAt) >= (int)SkiLunchRules.LunchMaxFrames;
                EndLunchSafe(r, now, forced);
            }
            if (!on)
                RetireIdleLunchSeats();
        }

        /// <summary>Off: every lunch seat with nobody on it retires (RetireAnchors deletes it). Sweep calls it too (no line pass runs without
        /// riders).</summary>
        private void RetireIdleLunchSeats()
        {
            foreach (Anchor seat in m_LunchSeats.Values)
                if (LoadOf(seat.Entity) == 0 && !m_Retire.Contains(seat.Entity))
                    m_Retire.Add(seat.Entity);
        }

        /// <summary>EndLunch that never throws out of the lunch code (review: an exception at a custody event reached OnUpdate's catch and
        /// switched off all custody). An exception turns the lunch break off (LunchFail) and releases the rider when it still sits on its
        /// lunch seat (at its lift base's walk lanes).</summary>
        private void EndLunchSafe(Rider r, uint now, bool forced)
        {
            try
            {
                EndLunch(r, now, forced);
            }
            catch (Exception e)
            {
                LunchFail(e);
                if (m_Riders.ContainsKey(r.Body) && r.State == CustodyState.DeckSeat && RiderLive(r))
                    ReleaseRider(r, null);
            }
        }

        /// <summary>The end of a lunch (SkiLunchRules.EndRoute). <paramref name="forced"/>: the seat or the lodge gone, an adoption, the
        /// watchdog: never the ski-off (a forced top lunch goes to its lift's base line after the run down).</summary>
        private void EndLunch(Rider r, uint now, bool forced)
        {
            EntityManager em = EntityManager;
            Entity lodge = r.Host;
            bool lodgeLive = Live(lodge) && em.HasComponent<Transform>(lodge);
            Entity baseStation = r.LunchBase;
            bool baseKnown = Live(baseStation) && m_BaseLoop.ContainsKey(baseStation);
            int l = baseKnown ? m_BaseLoop[baseStation] : -1;
            bool top = r.LunchTop && !forced && !r.LunchAdopted && baseKnown && Live(r.LunchStation) && m_Loops[l].Top == r.LunchStation;
            bool usable = top || (baseKnown && AcceptsRiders(baseStation) && !ClosedForRiders(baseStation));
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

        /// <summary>The lunch seat's pose: the lodge's position on the terrain (hidden riders only; S4's visible deck seats are an idea).</summary>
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
        /// (Delete all), anything else ends the lunch now (forced). True when released.</summary>
        private bool LunchEvent(Rider r, CustodyOutcome o)
        {
            if (o == CustodyOutcome.Release)
            {
                ReleaseRider(r, null);
                m_LunchEnded++;
                m_LunchForced++;
                m_LunchEndRelease++;
                return true;
            }
            EndLunchSafe(r, m_Simulation.frameIndex, true);
            return false;
        }

        /// <summary>Every frame while a lunch seat exists: a seat whose lodge is gone (bulldozed, Delete all) ends its lunches in this frame
        /// and retires. The heal releases riders of an anchor whose host is gone at its own pass: this comes first.</summary>
        private void LunchHostCheck()
        {
            m_LunchSeatScratch.Clear();
            foreach (KeyValuePair<Entity, Anchor> kv in m_LunchSeats)
                if (!Live(kv.Key))
                    m_LunchSeatScratch.Add(kv.Value);
            if (m_LunchSeatScratch.Count == 0)
                return;
            bool deleteAll = SkiDeleteAllSystem.RanThisFrame;
            var riders = new List<Rider>();
            foreach (Anchor seat in m_LunchSeatScratch)
            {
                riders.Clear();
                foreach (Rider r in m_Riders.Values)
                    if (r.Vehicle == seat.Entity && r.State == CustodyState.DeckSeat)
                        riders.Add(r);
                foreach (Rider r in riders)
                    if (m_Riders.ContainsKey(r.Body) && RiderLive(r))
                        LunchEvent(r, SkiCustodyRules.Decide(CustodyState.DeckSeat, CustodyEvent.HostRemoved, false, deleteAll));
                DropAnchor(seat);
                if (!m_Retire.Contains(seat.Entity))
                    m_Retire.Add(seat.Entity);
            }
        }

        /// <summary>Sweep's watchdog: a lunch seated LunchMaxFrames ago takes its end path now. True when it ended.</summary>
        private bool LunchWatchdog(Rider r, uint now)
        {
            if ((int)(now - r.LunchSeatedAt) < (int)SkiLunchRules.LunchMaxFrames)
                return false;
            m_LunchWatchdogs++;
            EndLunchSafe(r, now, true);
            return true;
        }

        /// <summary>A rider adopted on a lunch seat (a save made at lunch): its lunch is over (the first line pass ends it). The station it
        /// came from is not saved: the end takes the nearest open lift's line, else the way home.</summary>
        private void AdoptLunch(Rider r)
        {
            uint now = m_Simulation.frameIndex;
            r.LunchAdopted = true;
            r.LunchStation = r.LunchBase = Entity.Null;
            r.LunchTop = false;
            r.ArriveAt = r.LunchEnd = now;
            r.LunchSeatedAt = now == 0u ? 1u : now;
            m_LunchAdopted++;
            if (r.Citizen != Entity.Null && LunchClock(out _, out _))
                m_LunchedToday.Add(r.Citizen);
        }

        // ================================================================ reads (the lunch job, T351b, the bridge)

        /// <summary>The lunch skiers present now (the hidden walk in is over), citizen -> lodge and stay, for the lunch job. Empty while the
        /// lunch break is off (the job then removes every lunch entry). Main thread, O(riders) every 64 frames.</summary>
        internal void CopyLunching(NativeParallelHashMap<Entity, LunchPresent> into)
        {
            into.Clear();
            if (!LunchOn)
                return;
            uint now = m_Simulation.frameIndex;
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.DeckSeat && !r.LunchAdopted && r.Citizen != Entity.Null && SkiLunchRules.AtOrAfter(now, r.ArriveAt))
                    into.TryAdd(r.Citizen, new LunchPresent { Lodge = r.Host, Stay = r.LunchSeatedAt });
        }

        /// <summary>The lodges that hold a lunch seat (adopted from a save too): the lunch job sweeps their buffers even when SkiDaySystem does
        /// not hand them over (review: a save's lunch entries outlived the load). Appended to <paramref name="into"/>. Main thread.</summary>
        internal void CopyLunchSeatLodges(List<Entity> into)
        {
            foreach (Entity lodge in m_LunchSeats.Keys)
                into.Add(lodge);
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

        /// <summary>The lunch phrase of the hourly "Riders [day]" line.</summary>
        private string LunchText() =>
            $"lunch {(LunchOn ? "on" : "off")}{(m_LunchFailed ? " (failed)" : "")}: {AtLunchAll()} at lunch, {LunchesTodayAll()} lunches today; this load " +
            $"{m_LunchStarted} started ({m_LunchJoined} joined a family's), skipped {m_LunchSkipNoSeat} for no seat, {m_LunchSkipNoLink} for no " +
            $"linked lodge, {m_LunchSkipGuard} for the day's end; ended {m_LunchEnded}: {m_LunchEndSkiOff} skied off, {m_LunchEndBase} to the " +
            $"base line, {m_LunchEndOther} to another lift, {m_LunchEndHome} home, {m_LunchEndRelease} released ({m_LunchForced} forced, " +
            $"{m_LunchWatchdogs} by the watchdog, {m_LunchDrained} by the switch, {m_LunchAdopted} adopted at the load)";

        private string LunchJson() =>
            $"\"lunchOn\":{(LunchOn ? "true" : "false")},\"lunchFailed\":{(m_LunchFailed ? "true" : "false")},\"atLunch\":{AtLunchAll()}," +
            $"\"lunchesToday\":{LunchesTodayAll()},\"lunchSeats\":{m_LunchSeats.Count},\"lunchStarted\":{m_LunchStarted},\"lunchJoined\":{m_LunchJoined}," +
            $"\"lunchSkipNoSeat\":{m_LunchSkipNoSeat},\"lunchSkipNoLink\":{m_LunchSkipNoLink},\"lunchSkipGuard\":{m_LunchSkipGuard}," +
            $"\"lunchEnded\":{m_LunchEnded},\"lunchEndSkiOff\":{m_LunchEndSkiOff},\"lunchEndBase\":{m_LunchEndBase},\"lunchEndOther\":{m_LunchEndOther}," +
            $"\"lunchEndHome\":{m_LunchEndHome},\"lunchEndRelease\":{m_LunchEndRelease},\"lunchForced\":{m_LunchForced}," +
            $"\"lunchWatchdogs\":{m_LunchWatchdogs},\"lunchDrained\":{m_LunchDrained},\"lunchAdopted\":{m_LunchAdopted},";

        /// <summary>Dev seam (bridge rider lunch): 0 = the Option, 1 = forced on, 2 = forced off. Returns the read.</summary>
        public string DevLunch(int mode)
        {
            m_DevLunch = mode < 0 || mode > 2 ? 0 : mode;
            Mod.Log.Info($"Riders [dev]: lunch break {(m_DevLunch == 0 ? "follows the Option" : m_DevLunch == 1 ? "forced ON" : "forced OFF")}");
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
            foreach (KeyValuePair<Entity, List<LunchLinkTo>> kv in m_LunchLinks)
                foreach (LunchLinkTo k in kv.Value)
                    stations[k.Lodge] = (stations.TryGetValue(k.Lodge, out int n) ? n : 0) + 1;
            var present = new Dictionary<Entity, int>();
            int due = 0;
            bool on = LunchOn;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.State != CustodyState.DeckSeat)
                    continue;
                if (SkiLiftDayRules.AtOrAfter(now, r.ArriveAt))
                    present[r.Host] = (present.TryGetValue(r.Host, out int n) ? n : 0) + 1;
                if (SkiLunchRules.MustEnd(on, m_LunchFailed, r.LunchAdopted, now, r.LunchEnd, r.LunchSeatedAt))
                    due++;
            }
            var sb = new StringBuilder(512);
            sb.Append("{\"frame\":").Append(now).Append(",\"option\":").Append(LunchOption() ? "true" : "false").Append(",\"dev\":").Append(m_DevLunch)
              .Append(",\"memos\":").Append(m_LunchMemo.Count).Append(",\"endsDue\":").Append(due).Append(",\"stationsLinked\":").Append(m_LunchLinks.Count)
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
                  .Append(",\"ours\":").Append(AtLunch(l)).Append(",\"present\":").Append(present.TryGetValue(l, out int pr) ? pr : 0)
                  .Append(",\"lunchesToday\":").Append(LunchesToday(l)).Append(",\"seats\":").Append(seats).Append(",\"others\":").Append(others).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
