// The lift day (1.1 L2, docs/research/1.1/PLAN-1.1.md "L2 The lift day", L2-REPORT.md). The pure rules are SkiLiftDayRules.cs; this
// partial applies them on top of the L1 custody core (SkiRiderSystem.cs: seat, hand, release, anchors).
//   intercept  every InterceptEvery frames: each claimed skier (SkiDaySystem.CopyClaimedCitizens) whose creature walks (no vehicle, not
//              hidden) within SkiLiftDayRules.InterceptRadiusM of its lodge (the creature's Target, = its Leisure target) is seated on the
//              line anchor of the nearest base station in reach whose lift takes riders, hidden (Unspawned, the vanilla passenger
//              precedent), ReadyAt = now + the walk to the load point. Custody starts at the lodge's door: the ticket counts there
//              (SkiGuestCounterSystem reads CopyDayCustody as "on site"). r62: the lodge feeds its nearest open lift AND every open lift
//              whose base lies at most SkiLiftSpreadRules.EntryExtraM (150 m) farther, one seeded draw per arrival (a family: per party) by
//              the extra walk and the line (EntryLift); a farther lift that fails MayBoard falls back to the nearest.
//   line       every DayEvery frames each line is laid out again: ready riders in SkiLiftDayRules.LineOrder on the corral slots
//              (SkiLiftDayRules.CorralSlot, terrain height per slot), visible up to VisibleSlots, the rest hidden. Standing idle (the
//              spike: WaitingAccess has no clip). Budgeted (critic 2026-12-04 item 7): at most LinePassReleases releases and
//              LinePassVisibility hide / show changes per pass; the rest carries over and the pass runs again the next frame.
//   top        a day rider who reached the top (DECISIONS 722: the ski-down IS the lap's way down): the lap bookkeeping first
//              (SkiLiftDayRules.DayTop: only the deadline or the lodge gone send it home; a closed lift does not). A lap: TopHandoff (S1a) puts it on a
//              ski carrier (its day kept in m_OnCarrier, SkiRiderSystem.Carriers.cs, until TakeIntoLine brings it back), else it runs down
//              hidden on the line anchor; both count as a lap. Otherwise the way home, never a carrier (hidden for the run down and the
//              walk to the lodge, then released at the lodge's walk lanes and its Leisure ends).
//   closing    a day rider in line past its deadline + the grace leaves; the carriers run until empty (LiftLoopHold.ClosedForGate in
//              ChairPinSystem / TramShuttleSystem reads CarrierRiders).
//   Close lift RequestClose / RequestOpen queue -> SkiLiftService bit 0 on the lift's base station (the only saved bit); boarding stops,
//              line and holding riders are rerouted to another lift in reach (SkiCustodyRules.Decide: Reroute) or leave.
// Every touch of a rider goes through RiderLive (Exists, not Deleted, still on our vehicle) first; every exit is ReleaseRider (removes
// EngagedInActivity). Nothing here deletes a creature.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private const int DayEvery = 16;          // render frames between line passes (re-slot, leave, reroute)
        private const int InterceptEvery = 64;    // render frames between arrival intercepts
        private const int InterceptCap = 256;     // intercepts per pass at most (a burst of arrivals spreads over passes)

        private TimeSystem m_Time;
        private SkiLiftChargeSystem m_Charge;
        private SkiDaySystem m_SkiDays;
        private NativeParallelHashSet<Entity> m_Claimed;
        private readonly HashSet<Entity> m_DirtyLines = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> m_CarrierCount = new Dictionary<Entity, int>();   // station (base and top) -> riders on carriers
        private readonly Dictionary<Entity, Entity> m_LodgeLift = new Dictionary<Entity, Entity>(); // per intercept pass: lodge -> base (Null = none)
        private readonly List<Entity> m_OpenLiftScratch = new List<Entity>();   // NearestOpenLift scratch (named apart from L1's m_Bases at the wave-1 merge)
        private readonly List<Rider> m_DayScratch = new List<Rider>();
        private readonly Dictionary<Entity, bool> m_ClosedMemo = new Dictionary<Entity, bool>();   // r12: per line pass: base -> closed for riders
        private readonly Dictionary<Entity, uint> m_RideSeen = new Dictionary<Entity, uint>();   // base -> the last ride observed (frames)
        private int m_LateRideRefused;   // day riders sent home from a line because their ride would end past deadline + grace

        /// <summary>Bumped on every Close lift / Open lift applied (SkiDaySystem re-reads the lift term).</summary>
        public int ServiceRevision { get; private set; }

        // Counters this load (bridge read, report).
        private int m_Intercepted, m_Boarded, m_Laps, m_Leaving, m_LeftDay, m_VisitsEnded, m_Rerouted, m_CloseApplied, m_OpenApplied;
        private int m_SkiLaps;   // of m_Laps: the laps run down on a ski carrier (DECISIONS 722)
        private int m_SkiHome;   // of m_Leaving / m_LeftDay: day skiers released at a run's end (ReleaseFromCarrier)

        private void ForgetDay()
        {
            m_DirtyLines.Clear();
            m_CarrierCount.Clear();
            m_LodgeLift.Clear();
            m_PassOpen = false;   // r86: a pass under way belongs to the city being left
            m_PassClaims.Clear();
            m_PassRows.Clear();
            ForgetEntry();   // r62
            m_RideSeen.Clear();
            m_LateRideRefused = 0;
            m_TopBlocked.Clear();   // 1.1 T354b: entity indices are reused across loads (the graph publishes again after the load)
            m_TopWaits.Clear();
            m_TopBlockedSince.Clear();   // r15
            m_Downloaded = 0;
            m_Intercepted =m_Boarded = m_Laps = m_Leaving = m_LeftDay = m_VisitsEnded = m_Rerouted = m_CloseApplied = m_OpenApplied = 0;
            m_SkiLaps = m_SkiHome = 0;
            ForgetOutings();   // r69
            m_LineBacklog = false;
            m_BacklogPasses = 0;
            m_ReleaseBudget = m_VisBudget = int.MaxValue;
            m_OnCarrier.Clear();
            m_LastDayLog = 0;
            ForgetGroups();
            ForgetParties();
            ForgetBootWalk();
        }

        protected override void OnDestroy()
        {
            if (m_Claimed.IsCreated)
                m_Claimed.Dispose();
            base.OnDestroy();
        }

        // ================================================================ public API for L3 (contract: L2-REPORT.md)

        /// <summary>The player's Close lift is on for this station (SkiLiftService bit 0). False for a station without the component.</summary>
        public bool IsPlayerClosed(Entity station)
        {
            EntityManager em = EntityManager;
            return station != Entity.Null && em.Exists(station) && em.TryGetComponent(station, out SkiLiftService s) && s.CloseRequested;
        }

        /// <summary>1.1 T354a: no new riders at this lift (HazardRules.IsClosedForRiders): the player's Close at either station, its top
        /// blocked (every run from the top closed, no top transfer: SkiCarrierSystem's graph, SetTopBlocked), a destroyed base or top
        /// station (DestroyedRules, call 1 = B), or (T354b) a slide's debris close on the base (HazardRules.LiftDebrisClosed). BOARDING
        /// readers only (the proximity pass, the reroute, the board lamp); the loop gate reads IsLiftClosedForLoop, the ski day's capacity
        /// CountsForSkiDay and the hub's Close button keeps IsPlayerClosed (critique M4). <paramref name="top"/> may be Null. The Destroyed
        /// reads run only while the city has a destroyed building (critique L9).</summary>
        public bool IsLiftClosedForRiders(Entity baseStation, Entity top)
        {
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HazardRules.IsClosedForRiders(player, m_TopBlocked.Contains(baseStation), baseDestroyed, topDestroyed, debris || storm);
        }

        /// <summary>1.1 T354a (critique M4): the loop gate's close input (ChairPinSystem, TramShuttleSystem: LiftLoopHold.ClosedForGate):
        /// the player's Close at either station (HazardRules.IsClosedForLoop), as before T354a, and (T354b) a slide's debris close: both
        /// run until empty, then hold. A top-blocked lift keeps its carriers moving, empty; a destroyed station stops them through the power
        /// read (DestroyedRules.LiftPowerOf).</summary>
        public bool IsLiftClosedForLoop(Entity baseStation, Entity top)
        {
            bool player = IsPlayerClosed(baseStation) || IsPlayerClosed(top);
            return HazardRules.IsClosedForLoop(player, m_TopBlocked.Contains(baseStation),
                DebrisClosed(baseStation) || DebrisClosed(top) || SkiHazardSystem.StormHeld(baseStation));   // 1.1 T354e: + a storm hold
        }

        /// <summary>1.1 T354b (fix-check N1): the lift is closed for riders ONLY because every run at its top is in a timed morning Control
        /// (HazardRules.WaitsForOpening): its line waits for the opening (no reroute, no leaving for the day) and the ski day counts it.</summary>
        public bool WaitsForOpening(Entity baseStation, Entity top)
        {
            bool topWaits = m_TopWaits.Contains(baseStation);
            if (!topWaits && !SkiHazardSystem.StormHeld(baseStation))
                return false;   // neither a timed top block nor a storm hold: nothing to wait for
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HazardRules.WaitsForOpening(player, m_TopBlocked.Contains(baseStation), topWaits, baseDestroyed, topDestroyed, debris, storm);
        }

        /// <summary>1.1 T354b (fix-check N1): the ski day's lift capacity counts this lift (SkiDaySystem's lift term): open for riders, or
        /// only waiting for a timed opening. A real close (the player's, a real top block, a ruin, debris) counts 0, as T354a.</summary>
        public bool CountsForSkiDay(Entity baseStation, Entity top) =>
            HazardRules.CountsForDay(IsLiftClosedForRiders(baseStation, top), WaitsForOpening(baseStation, top));

        /// <summary>The close inputs of one lift, read once: the player's Close at either station, the debris close on the base (T354b)
        /// and a storm hold (T354e: SkiHazardSystem.StormHeld, memory only, its own output),
        /// the destroyed stations (only while the city has a destroyed building, critique L9).</summary>
        private void ReadClose(Entity baseStation, Entity top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed)
        {
            baseDestroyed = topDestroyed = false;
            if (!m_DestroyedBuildings.IsEmptyIgnoreFilter)
            {
                EntityManager em = EntityManager;
                baseDestroyed = baseStation != Entity.Null && em.Exists(baseStation) && em.HasComponent<Destroyed>(baseStation);
                topDestroyed = top != Entity.Null && em.Exists(top) && em.HasComponent<Destroyed>(top);
            }
            player = IsPlayerClosed(baseStation) || IsPlayerClosed(top);
            debris = DebrisClosed(baseStation) || DebrisClosed(top);   // critique L5: either end, as the player's Close
            storm = SkiHazardSystem.StormHeld(baseStation);   // 1.1 T354e: a timed wait (H1): it stops boarding and the loop, the line waits
        }

        /// <summary>1.1 T354b: a slide's debris closed this lift (SkiLiftService bit 1 + m_Spare0 on the base station) and the close holds
        /// now, with "Mountain hazards" live (HZ-OFF: off reads the player's Close only).</summary>
        private bool DebrisClosed(Entity baseStation)
        {
            EntityManager em = EntityManager;
            return baseStation != Entity.Null && em.Exists(baseStation) && em.TryGetComponent(baseStation, out SkiLiftService s) &&
                   HazardRules.LiftDebrisClosed(s.m_Flags, s.m_Spare0, m_Simulation.frameIndex, SkiHazardSystem.Live);
        }

        /// <summary>1.1 T354a: the base stations whose top offers runs but none open and no top transfer (HazardRules.TopBlocksBoarding),
        /// from each carrier graph build; an empty set when the skiers are off or the graph is gone. Memory only. Logs a change. T354b
        /// (fix-check N1): <paramref name="waits"/> = the blocked ones whose closed runs are all timed Control closures; (N5) a change bumps
        /// ServiceRevision, so the hub word and the ski day's lift term follow at once, as for the player's Close.</summary>
        internal void SetTopBlocked(HashSet<Entity> bases, HashSet<Entity> waits)
        {
            bool sameBlocked = bases == null ? m_TopBlocked.Count == 0 : m_TopBlocked.SetEquals(bases);
            bool sameWaits = waits == null ? m_TopWaits.Count == 0 : m_TopWaits.SetEquals(waits);
            if (sameBlocked && sameWaits)
                return;
            int was = m_TopBlocked.Count, wasWaits = m_TopWaits.Count;
            m_TopBlocked.Clear();
            if (bases != null)
                m_TopBlocked.UnionWith(bases);
            m_TopWaits.Clear();
            if (waits != null)
                m_TopWaits.UnionWith(waits);
            // r15 (FAIL 6): the frame each block began, for the download (HazardRules.DownloadsRiders, TopBlockPass)
            uint now = m_Simulation.frameIndex;
            m_TopBlockGone.Clear();
            foreach (Entity b in m_TopBlockedSince.Keys)
                if (!m_TopBlocked.Contains(b))
                    m_TopBlockGone.Add(b);
            foreach (Entity b in m_TopBlockGone)
                m_TopBlockedSince.Remove(b);
            foreach (Entity b in m_TopBlocked)
                if (!m_TopBlockedSince.ContainsKey(b))
                    m_TopBlockedSince[b] = now;
            ServiceRevision++;   // fix-check N5
            foreach (Entity b in m_TopBlocked)
                m_DirtyLines.Add(b);
            Mod.Log.Info($"Riders [top] {m_TopBlocked.Count} lift(s) take no riders: every run from the top is closed and no top transfer " +
                         $"leads on (was {was}); {m_TopWaits.Count} of them wait for a timed avalanche control opening (was {wasWaits})");
        }

        private readonly HashSet<Entity> m_TopBlocked = new HashSet<Entity>();
        private readonly HashSet<Entity> m_TopWaits = new HashSet<Entity>();   // 1.1 T354b (N1): blocked only by timed Control closures
        private readonly Dictionary<Entity, uint> m_TopBlockedSince = new Dictionary<Entity, uint>();   // r15: block start frame (memory only)
        private readonly List<Entity> m_TopBlockGone = new List<Entity>();

        /// <summary>1.1 T354b: the hazard system wrote a lift's debris close (or ended it): the hub word and the ski day's lift term follow at
        /// once (ServiceRevision), its line is laid out again (the line pass reroutes it: the Close lift path). No custody call here.</summary>
        internal void NoteLiftService(Entity baseStation, string why)
        {
            ServiceRevision++;
            if (baseStation != Entity.Null)
                m_DirtyLines.Add(baseStation);
            Mod.Log.Info($"Riders [service]: {why} at station {baseStation.Index}:{baseStation.Version}: {CarrierRiders(baseStation)} riders on its " +
                         $"carriers, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>1.1 T354b: riders of ours in custody at or bound to <paramref name="building"/> now: in its line or holding spot, on its
        /// lunch seat or walking to it, on the carriers of a lift whose base or top it is, skiing with it as their lodge, or whose lunch
        /// started from it. The slide destroys a building only when this is 0 (HazardSlideRules.FateOf, the order: custody first). Read only.</summary>
        internal int RidersAt(Entity building)
        {
            if (building == Entity.Null)
                return 0;
            int n = CarrierRiders(building);
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Host == building || r.Lodge == building || r.LunchBase == building || r.LunchStation == building)
                    n++;
                else if (r.State == CustodyState.Chair && m_VehicleLoop.TryGetValue(r.Vehicle, out int l) && m_Loops[l].Top == building)
                    n++;   // critique L7: a chair rider of a lift whose TOP is this building, read now (CarrierRiders is the update's start)
            }
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Lodge == building || kv.Value.Base == building)
                    n++;
            return n;
        }

        /// <summary>1.1 T354b (critique M1): riders of ours on the carriers of the lift at this base station now (the update's count or a
        /// fresh one from the rider table, the larger). A slide closes a lift with its debris close only when this is 0. Read only.</summary>
        internal int RidersOnCarriers(Entity baseStation)
        {
            if (baseStation == Entity.Null)
                return 0;
            int now = 0;
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.Chair && r.Host == baseStation)
                    now++;
            return Math.Max(now, CarrierRiders(baseStation));
        }

        /// <summary>The lift's service for the hub and the junction sign: Open, Closing (closed to new riders, riders still on the carriers)
        /// or Closed. 1.1 T354a (critique M4): it reads the boarding state (IsLiftClosedForRiders: the player's Close, a top with no open
        /// trail, a destroyed station), so a top-blocked lift shows Closing / Closed while its Close check box stays off (the true state with
        /// no hub contract change; the words "no open trail at the top" are T354c's).</summary>
        public LiftServiceState ServiceOf(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            return SkiLiftDayRules.ServiceOf(IsLiftClosedForRiders(baseStation, top), CarrierRiders(baseStation));
        }

        /// <summary>1.1 T354c (contract 88): why the lift takes no new riders, for the hub's word next to Closing / Closed (LiftClosedWhy, bindings
        /// LIFT_CLOSED_WHY). None while it takes riders. The order, a ruin first (HubRules.LiftClosedWhyOf): destroyed station, a slide's
        /// debris close, a storm hold (T354e, ReadClose's storm: SkiHazardSystem.StormHeld; r13 batch 5), the player's Close, a timed morning control (the line waits), every trail at the top closed. Read only.</summary>
        public LiftClosedWhy ClosedWhyOf(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HubRules.LiftClosedWhyOf(player, m_TopBlocked.Contains(baseStation), m_TopWaits.Contains(baseStation), baseDestroyed || topDestroyed, debris, storm);
        }

        /// <summary>Riders of ours on the carriers of the lift(s) at this station (base or top). Last frame's count.</summary>
        public int CarrierRiders(Entity station) => m_CarrierCount.TryGetValue(station, out int n) ? n : 0;

        /// <summary>The day at this base station's lift: in line (standing in the corral), on the carriers, on the way (walking to the
        /// line or running down for the next lap, hidden) and skiing (on a ski carrier down a run after this lift, visible; DECISIONS 722).
        /// A skier already on a run when a save loads counts again from its next lap (m_OnCarrier is memory only).</summary>
        public void DayCounts(Entity baseStation, out int line, out int carriers, out int onTheWay, out int skiing)
        {
            line = carriers = 0;
            onTheWay = WalkingTo(baseStation);   // r18: the boot walkers (SkiRiderSystem.BootWalk.cs)
            skiing = SkiingFrom(baseStation);
            uint now = m_Simulation.frameIndex;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Host != baseStation)
                    continue;
                if (r.State == CustodyState.Chair)
                    carriers++;
                else if (r.State == CustodyState.Line && !r.Leaving)
                {
                    if (SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                        line++;
                    else
                        onTheWay++;
                }
            }
        }

        /// <summary>Day skiers in our custody: citizen -> its lodge (SkiDaySystem's ResolveJob and SkiGuestCounterSystem read them as on
        /// site at that lodge, so a skier pays one ticket a day and a save / load never charges another). The table's day riders AND the
        /// day riders on a ski carrier (m_OnCarrier, critic item 3: SkiLiftDayRules.CountsOnSite). Main thread.</summary>
        internal void CopyDayCustody(NativeParallelHashMap<Entity, Entity> into)
        {
            into.Clear();
            foreach (Rider r in m_Riders.Values)
                if (SkiLiftDayRules.CountsOnSite(r.Day, r.Citizen != Entity.Null, r.Lodge != Entity.Null, false, true, true))
                    into.TryAdd(r.Citizen, r.Lodge);
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
            {
                CarrierDay d = kv.Value;
                if (SkiLiftDayRules.CountsOnSite(d.Day, d.Citizen != Entity.Null, d.Lodge != Entity.Null, true, StillOnCarrier(kv.Key) && !m_Riders.ContainsKey(kv.Key), LodgeStands(d.Lodge)))
                    into.TryAdd(d.Citizen, d.Lodge);
            }
        }

        // ================================================================ the update

        private void DayUpdate()
        {
            if (m_Time == null)
            {
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
                m_Charge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
                m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            }
            ApplyCloseRequests();
            CountCarrierRiders();
            if ((m_Frame % DayEvery == 0 || m_LineBacklog) && m_Riders.Count > 0 && (m_DevDayOff & DayOffLinePass) == 0)
                LinePass();
            else if (m_Riders.Count == 0)
                m_LineBacklog = false;
            bool passFrame = m_Frame % InterceptEvery == 0;
            if ((passFrame || m_PassOpen) && (m_DevDayOff & DayOffIntercept) == 0)   // r86: a pass under way goes on in every frame
            {
                m_Sections.Lap(SecDay);   // r84: the intercept is its own [cost] section (the r82 check: day 11.71 ms on the first intercept)
                Intercept(passFrame);
                m_Sections.Lap(SecIntercept);
            }
        }

        // Dev bisect (wave-1 silent exit, WAVE1-MERGE 5.8): parts of the day switched off by the bridge (rider dayparts mask).
        internal const int DayOffHideShow = 1, DayOffIntercept = 2, DayOffLinePass = 4, DayOffRelease = 8, DayLogRelease = 16, DayAssertEveryFrame = 32;
        private int m_DevDayOff;

        public int DevDayParts(int offMask)
        {
            m_DevDayOff = offMask;
            Mod.Log.Info($"Riders [dev]: day parts off mask {offMask} (1 hide/show, 2 intercept, 4 line pass, 8 day release)");
            return offMask;
        }

        private void CountCarrierRiders()
        {
            m_CarrierCount.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.State != CustodyState.Chair || !m_VehicleLoop.TryGetValue(r.Vehicle, out int l))
                    continue;
                RideLoop loop = m_Loops[l];
                m_CarrierCount[loop.Base] = (m_CarrierCount.TryGetValue(loop.Base, out int b) ? b : 0) + 1;
                if (loop.Top != Entity.Null)
                    m_CarrierCount[loop.Top] = (m_CarrierCount.TryGetValue(loop.Top, out int t) ? t : 0) + 1;
            }
        }

        // ================================================================ Close lift

        private void ApplyCloseRequests()
        {
            if (m_CloseRequests.Count == 0)
                return;
            EntityManager em = EntityManager;
            foreach ((Entity station, bool close) in m_CloseRequests)
            {
                Entity baseStation = BaseOf(station);
                if (!Live(baseStation))
                {
                    LogAfterFrame($"Riders [service]: {(close ? "Close" : "Open")} lift for station {station.Index}:{station.Version} ignored (no lift station)");
                    continue;
                }
                if (em.TryGetComponent(baseStation, out SkiLiftService s))
                    em.SetComponentData(baseStation, s.WithCloseRequested(close));   // read-modify-write (spare rule)
                else if (close)
                    em.AddComponentData(baseStation, new SkiLiftService(SkiLiftDayRules.FlagCloseRequested));   // SPARE-OK: a station that has none
                // the other station of the pair never carries the bit (one owner: the base)
                if (!close && TopOf(baseStation, out Entity top) && em.TryGetComponent(top, out SkiLiftService ts))
                    em.SetComponentData(top, ts.WithCloseRequested(false));
                if (close) m_CloseApplied++; else m_OpenApplied++;
                ServiceRevision++;
                m_DirtyLines.Add(baseStation);
                LogAfterFrame($"Riders [service]: {(close ? "Close" : "Open")} lift at station {baseStation.Index}:{baseStation.Version} — " +
                             $"{CarrierRiders(baseStation)} riders on its carriers{(close ? " (it runs until empty, then holds)" : "")}, at frame {m_Simulation.frameIndex}");
            }
            m_CloseRequests.Clear();
        }

        /// <summary>The base station of the lift this station belongs to (the station itself when it is a known base, the loop's base when
        /// it is a top, else the station as passed).</summary>
        private Entity BaseOf(Entity station)
        {
            if (m_BaseLoop.ContainsKey(station))
                return station;
            foreach (RideLoop loop in m_Loops)
                if (loop.Top == station)
                    return loop.Base;
            return station;
        }

        private bool TopOf(Entity baseStation, out Entity top)
        {
            top = m_BaseLoop.TryGetValue(baseStation, out int l) ? m_Loops[l].Top : Entity.Null;
            return top != Entity.Null;
        }

        private bool AreaClosed(in RideLoop loop) => m_Charge != null && m_Charge.IsLiftClosed(loop.Base, loop.Top);

        /// <summary>A day skier boards here now: the area has a run open and the lift hours have begun (held and Close lift are read by
        /// Proximity for every rider).</summary>
        private bool DayBoardingOpen(in RideLoop loop) =>
            m_Time != null && SkiLiftDayRules.BoardingOpen(false, false, AreaClosed(loop),
                                                            SkiDayRules.HourOf(m_Time.normalizedTime) >= SkiDayRules.LiftsOpenHour);

        /// <summary>1.1 T354b (fix-check N1): the lift at this base waits for a timed Control opening (its line stays, nobody is rerouted
        /// or sent home for it; the deadline still sends a rider home), and its area is open.</summary>
        private bool WaitsAt(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            return WaitsForOpening(baseStation, top) && !(m_BaseLoop.TryGetValue(baseStation, out int l) && AreaClosed(m_Loops[l]));
        }

        private bool ClosedForRiders(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            if (IsLiftClosedForRiders(baseStation, top))   // 1.1 T354a: player, top blocked, a destroyed station
                return true;
            return m_BaseLoop.TryGetValue(baseStation, out int l) && AreaClosed(m_Loops[l]);
        }

        // ================================================================ the line pass

        /// <summary>Critic item 7: the line pass's structural work is budgeted (SkiLiftDayRules.LinePassReleases / LinePassVisibility).
        /// m_ReleaseBudget and m_VisBudget are what is left in this pass; outside a line pass they are unlimited (int.MaxValue: the top,
        /// the intercept and the custody events keep their own rules). A pass that ran out sets m_LineBacklog: the next frame runs the pass
        /// again. Memory only: a load rebuilds the table, and a leaving rider's release re-derives from its deadline.</summary>
        private int m_ReleaseBudget = int.MaxValue, m_VisBudget = int.MaxValue;
        private bool m_LineBacklog;
        private int m_BacklogPasses;   // passes that ran out of budget this load (the day log)

        private void LinePass()
        {
            uint now = m_Simulation.frameIndex;
            m_LineBacklog = false;
            m_ReleaseBudget = SkiLiftDayRules.LinePassReleases;
            m_VisBudget = SkiLiftDayRules.LinePassVisibility;
            try
            {
                LinePassBudgeted(now);
            }
            finally
            {
                m_ReleaseBudget = m_VisBudget = int.MaxValue;
                if (m_LineBacklog)
                    m_BacklogPasses++;
            }
        }

        private void LinePassBudgeted(uint now)
        {
            m_RerouteMemo.Clear();
            LunchPass(now);   // T351a: lunch ends, the hide check, the Off drain (SkiRiderSystem.Lunch.cs), in this pass's budgets
            m_DayScratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.Line || r.State == CustodyState.Holding)
                    m_DayScratch.Add(r);
            m_ClosedMemo.Clear();   // r12: one dictionary for the system, cleared per pass (was a new one every pass)
            Dictionary<Entity, bool> closedMemo = m_ClosedMemo;
            foreach (Rider r in m_DayScratch)
            {
                if (!m_Riders.ContainsKey(r.Body) || !RiderLive(r))
                    continue;
                if (r.State == CustodyState.DeckSeat)
                    continue;   // T351a: a party member went to lunch earlier in this pass (TryLunch); LunchPass ends it
                if (r.State == CustodyState.Line)
                    m_DirtyLines.Add(r.Host);
                if (r.HomeWait)
                {
                    // T335: a family member waiting to go home (PartyHomePass releases the party); alone (its party gone) it goes now
                    if (PartyOfRider(r.Body) == null)
                    {
                        if (m_ReleaseBudget <= 0)
                        {
                            m_LineBacklog = true;
                            continue;
                        }
                        HomeFromBase(r, now, HomeExit.Party);   // takes one unit of the release budget (r22: walks home when it can)
                    }
                    continue;
                }
                if (r.Leaving)
                {
                    if (r.WalkHome && TryPlannedHomeWalk(r, now))
                        continue;   // r22: walking home from the base (SkiRiderSystem.BootWalk.cs), or released at the base
                    if (SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                    {
                        if (!SkiLiftDayRules.Take(ref m_ReleaseBudget))
                        {
                            m_LineBacklog = true;   // still leaving, ReadyAt passed: released by a later pass
                            continue;
                        }
                        LeaveNow(r, now);
                    }
                    continue;
                }
                if (r.Day && PartyLeaving(r.Body))
                {
                    // T335: its party went home from a line (one decision per party): it follows in this pass
                    if (m_VisBudget <= 0)
                    {
                        m_LineBacklog = true;
                        continue;
                    }
                    StartLeaving(r, now, r.Host);
                    continue;
                }
                if (r.WalkPlanned && TryBootWalk(r, now))
                    continue;   // r18: out of the lodge door on a walk carrier (SkiRiderSystem.BootWalk.cs)
                if (!SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                    continue;   // still walking or skiing down
                // T351a: a day rider's arrival in a base's line (a run's end, a hidden lap, a reroute) is a lunch decision point, once per
                // arrival (ReadyAt). The hide takes one unit of the visibility budget: with none left, the next pass asks.
                if (r.Day && r.State == CustodyState.Line && m_VisBudget > 0 && (!r.LunchAsked || r.LunchAskedAt != r.ReadyAt))
                {
                    r.LunchAsked = true;
                    r.LunchAskedAt = r.ReadyAt;
                    if (TryLunch(r, r.Host, false, r.Host))
                        continue;
                }
                if (!closedMemo.TryGetValue(r.Host, out bool closed))
                    closedMemo[r.Host] = closed = ClosedForRiders(r.Host) && !WaitsAt(r.Host);
                if (closed)
                {
                    CustodyOutcome o = SkiCustodyRules.Decide(r.State, CustodyEvent.CloseLift, true, false);
                    if (o == CustodyOutcome.Reroute)
                    {
                        // a reroute hides (or releases): it starts whole or not at all in this pass
                        if (m_VisBudget <= 0 || m_ReleaseBudget <= 0)
                        {
                            m_LineBacklog = true;
                            continue;
                        }
                        m_ReleaseBudget--;
                        Reroute(r, now);
                    }
                    continue;
                }
                if (r.Day && r.State == CustodyState.Line &&
                    SkiLiftDayRules.InLine(now, r.Deadline, r.ReadyAt, RideFramesAt(r.Host)) == LineExit.Leave)
                {
                    if (m_VisBudget <= 0)
                    {
                        m_LineBacklog = true;   // still in line: InLine says Leave again next pass
                        continue;
                    }
                    if (!SkiLiftDayRules.RideEndsInTime(now, r.Deadline, RideFramesAt(r.Host)))
                        m_LateRideRefused++;
                    StartLeaving(r, now, r.Host);
                    PartyFollowsHome(r, now);   // T335: the whole party leaves (PT-7)
                }
            }
            PartyHomePass(now);   // T335 step 4: families going home leave the base together
            foreach (Entity b in m_DirtyLines)
                LayOutLine(b, now);
            m_DirtyLines.Clear();
            // one summary line per game hour while the day runs (log discipline: silence must be impossible)
            if (m_Intercepted > 0 && (m_LastDayLog == 0 || now - m_LastDayLog >= SkiCustodyRules.HoldWindowFrames))
            {
                m_LastDayLog = now;
                PruneOnCarrier();
                int outingNow = CountOuting();
                // The head stays verbatim (field-check scripts parse it). Without Measurement diagnostics the other clauses only when nonzero.
                string head = $"Riders [day]: {CountDay()} day skiers in custody ({CountDay() - outingNow} on a ski day, {outingNow} on a sightseeing outing), " +
                              $"{m_OnCarrier.Count} skiing ({OutingSkiing()} on an outing); this load {m_Intercepted} taken in " +
                              $"({m_Intercepted - m_OutingIntercepted} on a ski day, {m_OutingIntercepted} on a sightseeing outing; {m_OutingReleased} outing skiers released), " +
                              $"{m_Boarded} boardings, {m_Laps} laps ({m_SkiLaps} skied down), {m_Leaving} leaving, {m_LeftDay} released at the end of their day " +
                              $"({m_SkiHome} at a run's end, {m_VisitsEnded} visits ended at the deadline)";
                if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    LogAfterFrame(head + $", {m_Rerouted} rerouted, " +
                                 $"{m_LateRideRefused} sent home from a line whose ride would end past closing + grace, {m_OffAtBase} off at the base (coming down); latest deadline " +
                                 $"{LatestDeadlineText(now)}; walking groups: {m_GroupSkipped} passed over at the intercept (per pass; census: {CensusText()}), {m_GroupReleased} released " +
                                 $"from custody; {m_DisembarkHealed} riders healed of Disembarking, {m_AssertBreaches} custody breaches; " +
                                 $"{m_BacklogPasses} line passes over budget (carried to the next frame); {PartyText()}; {BootWalkText()}{LunchText()} at frame {now}");
                else
                    LogAfterFrame(DayLineShort(head, now));
            }
        }

        /// <summary>The hourly line without Measurement diagnostics: the head, the latest deadline, and each other clause only when nonzero (the
        /// families, boot walks and lunch in short; the full phrases and timings with diagnostics on).</summary>
        private string DayLineShort(string head, uint now)
        {
            var sb = new System.Text.StringBuilder(head, 512);
            if (m_Rerouted > 0)
                sb.Append(", ").Append(m_Rerouted).Append(" rerouted");
            if (m_LateRideRefused > 0)
                sb.Append(", ").Append(m_LateRideRefused).Append(" sent home from a line whose ride would end past closing + grace");
            if (m_OffAtBase > 0)
                sb.Append(", ").Append(m_OffAtBase).Append(" off at the base (coming down)");
            sb.Append("; latest deadline ").Append(LatestDeadlineText(now));
            if (m_GroupSkipped > 0 || m_GroupReleased > 0)
                sb.Append("; walking groups: ").Append(m_GroupSkipped).Append(" passed over at the intercept, ").Append(m_GroupReleased).Append(" released from custody");
            if (m_DisembarkHealed > 0)
                sb.Append("; ").Append(m_DisembarkHealed).Append(" riders healed of Disembarking");
            if (m_AssertBreaches > 0)
                sb.Append("; ").Append(m_AssertBreaches).Append(" custody breaches");
            if (m_BacklogPasses > 0)
                sb.Append("; ").Append(m_BacklogPasses).Append(" line passes over budget (carried to the next frame)");
            if (m_PartiesTaken > 0 || m_Parties.Count > 0)
            {
                sb.Append("; families: ").Append(m_PartiesTaken).Append(" taken (").Append(m_PartyMembersTaken).Append(" members), ")
                  .Append(m_Parties.Count).Append(" in custody");
                Nonzero(sb, m_Regroups, "boardings after regroup waits");
                Nonzero(sb, m_RegroupTimeouts, "regroup waits timed out");
                Nonzero(sb, m_RegroupUnreachable, "members dropped that could not reach the line");
                Nonzero(sb, m_PartyApart, "apart");
                Nonzero(sb, m_PartyHomes, "went home together");
                Nonzero(sb, m_PartiesRebuilt, "rebuilt at the load");
            }
            if (m_WalkPlanned > 0 || m_WalkHomeStarted > 0)
            {
                sb.Append("; boot walks: ").Append(m_WalkStarted).Append(" to a line of ").Append(m_WalkPlanned).Append(" planned, ")
                  .Append(m_WalkArrived).Append(" arrived");
                Nonzero(sb, m_WalkNoRoute, "without a route");
                Nonzero(sb, m_WalkHomeStarted, "home");
                Nonzero(sb, m_WalkHomeDone, "home done");
                Nonzero(sb, m_HomeWalkFallback, "released at the base instead of a walk home");
            }
            if (m_LunchFailed || m_LunchStarted > 0 || AtLunchAll() > 0)
            {
                DeckCounts(out int deckSeated, out int deckInside, out _);   // r102: seated on decks / inside
                sb.Append("; lunch ").Append(LunchOn ? "on" : "off").Append(m_LunchFailed ? " (failed)" : "").Append(": ").Append(AtLunchAll())
                  .Append(" at lunch (").Append(deckSeated).Append(" seated on decks / ").Append(deckInside).Append(" inside), ").Append(LunchesTodayAll()).Append(" lunches today; this load ").Append(m_LunchStarted).Append(" started, ")
                  .Append(m_LunchEnded).Append(" ended");
                Nonzero(sb, m_LunchMissed.Count, "takers missed lunch today");
                Nonzero(sb, m_LunchAfter.Count, "arrived after lunch");   // r102: never asked inside the window (not missed)
                Nonzero(sb, m_LunchStuck, "left to the heal");
            }
            return sb.Append(" at frame ").Append(now).ToString();
        }

        private static void Nonzero(System.Text.StringBuilder sb, int value, string what)
        {
            if (value > 0)
                sb.Append(", ").Append(value).Append(' ').Append(what);
        }

        private uint m_LastDayLog;

        // r96 (the r95 check: one "Riders [cost] spike 6.97 ms ... day 6.16" on the frame of the hourly Riders [day] line; PIPELINE: a log
        // line costs ~0.5 ms and more when the write stalls): the day pass and the intercept only queue their lines; OnUpdate writes them
        // after the frame's timer, so the [cost] line times our work, not the log write.
        private readonly System.Collections.Generic.List<string> m_FrameLines = new System.Collections.Generic.List<string>();

        private void LogAfterFrame(string line) => m_FrameLines.Add(line);

        private void FlushFrameLines()
        {
            if (m_FrameLines.Count == 0)
                return;
            foreach (string line in m_FrameLines)
                Mod.Log.Info(line);
            m_FrameLines.Clear();
        }

        /// <summary>The latest day deadline in custody as a clock time ("none" without day riders): the closing check (T-L2) reads that
        /// every deadline is the area's closing (16:30, 21:00 with an open night run) or earlier, and that custody drains past it.</summary>
        private string LatestDeadlineText(uint now)
        {
            uint latest = now;
            bool any = false;
            foreach (Rider r in m_Riders.Values)
                if (r.Day && (!any || SkiLiftDayRules.AtOrAfter(r.Deadline, latest)))
                {
                    latest = r.Deadline;
                    any = true;
                }
            if (!any || m_Time == null)
                return "none";
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime) + (int)(latest - now) / SkiDayRules.FramesPerHour;
            hour = ((hour % 24.0) + 24.0) % 24.0;
            return $"{(int)hour:D2}:{(int)((hour - (int)hour) * 60.0):D2}";
        }

        /// <summary>The line at this base laid out: ready riders in line order on the corral slots, visible up to VisibleSlots.</summary>
        private void LayOutLine(Entity baseStation, uint now)
        {
            if (!m_LineAnchors.TryGetValue(baseStation, out Anchor a) || !Live(a.Entity))
                return;
            EntityManager em = EntityManager;
            m_DayScratch.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Vehicle != a.Entity || r.State != CustodyState.Line)
                    continue;
                if (r.Leaving || !SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                {
                    Hide(r);
                    continue;
                }
                m_DayScratch.Add(r);
            }
            PartyLineKeys(m_DayScratch);   // T335: a family stands together in the corral
            m_DayScratch.Sort((x, y) => CompareLine(x, y, false));
            Transform pose = em.GetComponentData<Transform>(a.Entity);
            float depth = 0f;
            if (m_BaseLoop.TryGetValue(baseStation, out int l))
            {
                int ti = m_Loops[l].TypeIndex;
                if (ti >= 0 && ti < SkiCatalog.Lifts.Count)
                    depth = SkiLiftDayRules.TerminalDepthM(SkiCatalog.Lifts[ti].Id);
            }
            TerrainHeightData heights = m_Terrain.GetHeightData();
            for (int i = 0; i < m_DayScratch.Count; i++)
            {
                Rider r = m_DayScratch[i];
                if (!RiderLive(r))
                    continue;
                if (i >= SkiLiftDayRules.VisibleSlots)
                {
                    Hide(r);
                    continue;
                }
                float2 xz = SkiLiftDayRules.CorralSlot(i, depth, out float2 face);
                float3 local = new float3(xz.x, 0f, xz.y);
                if (heights.isCreated)
                {
                    float3 world = pose.m_Position + math.mul(pose.m_Rotation, local);
                    local.y = TerrainUtils.SampleHeight(ref heights, world) - pose.m_Position.y;
                }
                quaternion look = quaternion.LookRotationSafe(new float3(face.x, 0f, face.y), math.up());
                em.SetComponentData(r.Body, new Relative { m_Position = local, m_Rotation = look, m_BoneIndex = new int3(0, -1, -1) });
                if (em.HasComponent<RidePassengerAnimation>(r.Body))
                    em.SetComponentData(r.Body, new RidePassengerAnimation { m_Activity = (byte)ActivityType.Standing });
                Show(r);
            }
        }

        // ================================================================ top, leave, reroute

        /// <summary>The lap bookkeeping at the top, before any ski carrier (DECISIONS 722, SkiLiftDayRules.DayTop).</summary>
        private TopExit DayExitAtTop(in RideLoop loop, Rider r) =>
            SkiLiftDayRules.DayTop(m_Simulation.frameIndex, r.Deadline, SkiLiftDayRules.RunDownFrames(LengthOf(loop)), LodgeStands(r.Lodge));   // 1.1 T354a

        /// <summary>A day rider at the top that no ski carrier took: <paramref name="exit"/> (DayExitAtTop) is a lap (hidden on its lift's
        /// line anchor for the run down) or the way home. False when the line anchor cannot be made (the caller releases at the top as L1).</summary>
        private bool DayAtTop(in RideLoop loop, Rider r, TopExit exit)
        {
            uint now = m_Simulation.frameIndex;
            Anchor line = AnchorAt(loop.Base, SkiCustodyRules.KindLineAnchor);
            if (line == null)
                return false;
            uint run = SkiLiftDayRules.RunDownFrames(LengthOf(loop));
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = loop.Base;
            r.HeldSince = now;
            Hide(r);
            if (exit == TopExit.Lap)
            {
                r.ReadyAt = now + run;
                m_Laps++;
            }
            else
            {
                r.Leaving = true;
                // T339: the way home after closing is capped (HomeReadyAt), so the lift empties within the closing's grace
                r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, run + SkiLiftDayRules.WalkFrames(DistanceTo(loop.Base, r.Lodge)), r.Deadline);
                m_Leaving++;
                // r22 (test slot 14: 0 home walks; about 84 of 182 leavers took this exit): at the base after the hidden run down, the
                // visible way home (TryPlannedHomeWalk); refused, the hidden way home as before
                PlanHomeWalk(r, SkiLiftDayRules.AtOrAfter(now + run, r.ReadyAt) ? r.ReadyAt : now + run, HomeExit.Top);
            }
            m_DirtyLines.Add(loop.Base);
            return true;
        }

        /// <summary>The way home from the line: hidden, released at the lodge after the walk. r18: a rider standing visible in its own
        /// corral walks the way to its lodge door visibly when the route allows (TryHomeWalk, SkiRiderSystem.BootWalk.cs).</summary>
        private void StartLeaving(Rider r, uint now, Entity from)
        {
            bool standing = r.State == CustodyState.Line && !r.Leaving && from == r.Host && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt);
            r.Leaving = true;
            r.WalkPlanned = false;
            r.WalkHome = false;
            r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, SkiLiftDayRules.WalkFrames(DistanceTo(from, r.Lodge)), r.Deadline);   // T339
            if (standing && TryHomeWalk(r, now))
            {
                m_Leaving++;
                NoteExit(HomeExit.Line, true);
                return;   // on a walk carrier, out of the table
            }
            NoteExit(HomeExit.Line, false);
            if (!standing)
                NoteHomeNotStanding(r);   // r20: counted, so the home walk's refusals add up (TryHomeWalk counts the rest)
            Hide(r);
            m_Leaving++;
            m_DirtyLines.Add(r.Host);
        }

        /// <summary>Released at its lodge's walk lanes (the station's when the lodge is gone); a day past its deadline ends the visit.</summary>
        private void LeaveNow(Rider r, uint now)
        {
            if ((m_DevDayOff & DayOffRelease) != 0)
                return;
            bool endVisit = r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline);
            Entity spot = r.Day && Live(r.Lodge) ? r.Lodge : Entity.Null;
            ReleaseRider(r, null, spotHost: spot, endVisit: endVisit);
            m_LeftDay++;
        }

        /// <summary>Close lift on a line or holding rider: to the line of another lift in reach of its lodge (its station when it has no
        /// lodge) that takes riders, after the walk there; with none, a day skier leaves for its lodge and any other rider is released at
        /// its station.</summary>
        private void Reroute(Rider r, uint now)
        {
            Entity from = r.Host;
            Entity to = RerouteTarget(r, from);   // T335: one lift per party (members at one station go together)
            Anchor line = to != Entity.Null ? AnchorAt(to, SkiCustodyRules.KindLineAnchor) : null;
            if (line != null)
            {
                Hand(r, line.Entity, float3.zero, ActivityType.Standing);
                r.State = CustodyState.Line;
                r.Host = to;
                r.HeldSince = now;
                uint walk = SkiLiftDayRules.WalkFrames(DistanceTo(from, to));
                r.ReadyAt = now + walk;
                NoteReroute(r, from, to, walk, now);   // r10: the party's hold runs from the arrival at the new line
                Hide(r);
                m_Rerouted++;
                m_DirtyLines.Add(from);
                m_DirtyLines.Add(to);
                return;
            }
            if (r.Day)
            {
                if (r.State == CustodyState.Holding)
                {
                    Anchor own = AnchorAt(from, SkiCustodyRules.KindLineAnchor);
                    if (own == null)
                    {
                        LeaveNow(r, now);
                        return;
                    }
                    Hand(r, own.Entity, float3.zero, ActivityType.Standing);
                    r.State = CustodyState.Line;
                }
                StartLeaving(r, now, from);
                return;
            }
            ReleaseRider(r, null);
            m_ReleasedEvent++;
        }

        /// <summary>The base station nearest <paramref name="near"/> within LiftReachM whose lift takes riders now (running, not closed by
        /// the player, its area open), other than <paramref name="except"/>. Null when none. 1.1 T354b (fix-check N1): with no such lift, the
        /// nearest one that waits for a timed avalanche control opening (its line waits; better than the way home on a control morning).</summary>
        private Entity NearestOpenLift(Entity near, Entity except)
        {
            Entity open = NearestLift(near, except, false);
            return open != Entity.Null ? open : NearestLift(near, except, true);
        }

        // ================================================================ r62: the entry spread (SkiLiftSpreadRules)

        /// <summary>The open lifts a lodge feeds this intercept pass: its nearest open lift first, then every open lift whose base lies at
        /// most SkiLiftSpreadRules.EntryExtraM farther (and within LiftReachM), with that extra walk (m).</summary>
        private sealed class EntrySet
        {
            public readonly List<Entity> Bases = new List<Entity>();
            public readonly List<float> Extra = new List<float>();
        }

        private const uint SaltEntry = 0x45u;
        private readonly Dictionary<Entity, EntrySet> m_EntrySets = new Dictionary<Entity, EntrySet>();   // per pass: lodge -> its entry lifts
        private readonly List<EntrySet> m_EntryPool = new List<EntrySet>();
        private int m_EntryPoolUsed;
        private readonly Dictionary<Entity, int> m_EntryLine = new Dictionary<Entity, int>();   // per pass: base -> line count (+ this pass's picks)
        private readonly List<float> m_EntryWeights = new List<float>();
        private readonly HashSet<Entity> m_LodgeFedBases = new HashSet<Entity>();               // this load: the bases a lodge fed
        private readonly Dictionary<Entity, float2> m_LodgeSpots = new Dictionary<Entity, float2>();   // this load: the lodges seen, plan
        private readonly Dictionary<Entity, int> m_EntryToday = new Dictionary<Entity, int>();   // base -> skiers taken into its line today
        private uint m_EntryDay = uint.MaxValue;
        private int m_EntrySpread;   // this load: skiers sent to a lodge's lift other than its nearest

        /// <summary>r62: bumped when a lodge or a lodge-fed base is seen for the first time this load (SkiCarrierSystem's "Skiers [lifts]").</summary>
        internal int LodgeFeedRevision { get; private set; }

        /// <summary>r62: a lodge fed this base this load (one of its entry lifts).</summary>
        internal bool LodgeFeeds(Entity baseStation) => m_LodgeFedBases.Contains(baseStation);

        /// <summary>r62: the plan spots of the lodges seen this load.</summary>
        internal void CopyLodgeSpots(List<float2> into)
        {
            into.Clear();
            foreach (float2 p in m_LodgeSpots.Values)
                into.Add(p);
        }

        /// <summary>r62: skiers a lodge sent into this base's line today (the intercept and the family intercept), 0 for none.</summary>
        internal int EntriesToday(Entity baseStation) => EntriesOn(baseStation, EntryDayNow());

        /// <summary>r65: skiers a lodge sent into this base's line on a game day (a SkiLiftSpreadRules.DayStamp): today or the day before,
        /// so the day-ended line still reads the day that ended after the next day's first entry rolled the count.</summary>
        internal int EntriesOn(Entity baseStation, uint day)
        {
            if (m_EntryDay == day)
                return m_EntryToday.TryGetValue(baseStation, out int n) ? n : 0;
            return m_EntryPrevDay == day && m_EntryPrev.TryGetValue(baseStation, out int p) ? p : 0;
        }

        private readonly Dictionary<Entity, int> m_EntryPrev = new Dictionary<Entity, int>();   // the day before m_EntryDay
        private uint m_EntryPrevDay = uint.MaxValue;

        /// <summary>The game calendar day stamp (the frame day until the TimeSystem is there).</summary>
        private uint EntryDayNow() =>
            m_Time != null ? SkiLiftSpreadRules.DayStamp(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear)
                           : SkiLiftSpreadRules.DayOf(m_Simulation.frameIndex);

        /// <summary>r62: this load's skiers sent to a lodge's lift other than its nearest.</summary>
        internal int EntrySpreadCount => m_EntrySpread;

        private void ForgetEntry()
        {
            m_EntrySets.Clear();
            m_EntryPoolUsed = 0;
            m_EntryLine.Clear();
            m_LodgeFedBases.Clear();
            m_LodgeSpots.Clear();
            m_EntryToday.Clear();
            m_EntryDay = uint.MaxValue;
            m_EntryPrev.Clear();
            m_EntryPrevDay = uint.MaxValue;
            m_EntrySpread = 0;
            LodgeFeedRevision++;
        }

        /// <summary>Starts an intercept pass's entry memo (the sets and the line counts are per pass).</summary>
        private void BeginEntryPass()
        {
            m_EntrySets.Clear();
            m_EntryPoolUsed = 0;
            m_EntryLine.Clear();
        }

        /// <summary>The lodge's entry set this pass (built once per lodge and pass). A nearest lift that only waits for an opening (closed for
        /// riders) is the only entry: no spread on a control morning.</summary>
        private EntrySet EntrySetOf(Entity lodge, Entity nearest)
        {
            if (m_EntrySets.TryGetValue(lodge, out EntrySet set))
                return set;
            if (m_EntryPoolUsed == m_EntryPool.Count)
                m_EntryPool.Add(new EntrySet());
            set = m_EntryPool[m_EntryPoolUsed++];
            set.Bases.Clear();
            set.Extra.Clear();
            m_EntrySets[lodge] = set;
            set.Bases.Add(nearest);
            set.Extra.Add(0f);
            EntityManager em = EntityManager;
            float2 p = em.GetComponentData<Transform>(lodge).m_Position.xz;
            if (!m_LodgeSpots.ContainsKey(lodge))
            {
                m_LodgeSpots[lodge] = p;
                LodgeFeedRevision++;
            }
            if (m_LodgeFedBases.Add(nearest))
                LodgeFeedRevision++;
            if (ClosedForRiders(nearest))
                return set;
            float dn = math.distance(em.GetComponentData<Transform>(nearest).m_Position.xz, p);
            m_OpenLiftScratch.Clear();
            foreach (KeyValuePair<Entity, int> kv in m_BaseLoop)
                m_OpenLiftScratch.Add(kv.Key);
            foreach (Entity b in m_OpenLiftScratch)
            {
                if (b == nearest || !Live(b) || !AcceptsRiders(b) || ClosedForRiders(b))
                    continue;
                float d = math.distance(em.GetComponentData<Transform>(b).m_Position.xz, p);
                if (d > SkiLiftDayRules.LiftReachM || d - dn > SkiLiftSpreadRules.EntryExtraM)
                    continue;
                set.Bases.Add(b);
                set.Extra.Add(math.max(0f, d - dn));
                if (m_LodgeFedBases.Add(b))
                    LodgeFeedRevision++;
            }
            return set;
        }

        /// <summary>The line wait (s) at a base for the entry pick: its line now (LineCountAt, once per pass) plus this pass's picks.</summary>
        private float EntryWaitS(Entity baseStation)
        {
            if (!m_EntryLine.TryGetValue(baseStation, out int n))
                m_EntryLine[baseStation] = n = LineCountAt(baseStation);
            int seats = 4;
            float speed = 5f, spacing = 12f;
            if (m_BaseLoop.TryGetValue(baseStation, out int l))
            {
                int ti = m_Loops[l].TypeIndex;
                if (ti >= 0 && ti < SkiCatalog.Lifts.Count)
                {
                    seats = SkiCatalog.Lifts[ti].SeatsPerCarrier;
                    speed = SkiCatalog.Lifts[ti].SpeedMps;
                    spacing = SkiCatalog.Lifts[ti].DesignSpacingM;
                }
            }
            return SkiCarrierRules.LineWaitS(n, seats, speed, spacing);
        }

        /// <summary>r62: the lift this arrival walks to: one seeded draw over the lodge's entry set by SkiLiftSpreadRules.EntryWeight (the
        /// extra walk and the line). <paramref name="nearest"/> when the set holds only it. Counts the pick in the pass's line memo.</summary>
        private Entity EntryLift(Entity lodge, Entity nearest, uint skierHash, uint now)
        {
            if (nearest == Entity.Null || !Live(lodge) || !EntityManager.HasComponent<Transform>(lodge))
                return nearest;
            EntrySet set = EntrySetOf(lodge, nearest);
            if (set.Bases.Count < 2)
                return nearest;
            m_EntryWeights.Clear();
            for (int i = 0; i < set.Bases.Count; i++)
                m_EntryWeights.Add(SkiLiftSpreadRules.EntryWeight(set.Extra[i], EntryWaitS(set.Bases[i])));
            int k = SkiLiftSpreadRules.Pick(m_EntryWeights, m_EntryWeights.Count, SkiAbilityRules.PickSeed(skierHash, now, SaltEntry));
            Entity pick = k >= 0 ? set.Bases[k] : nearest;
            m_EntryLine[pick] = (m_EntryLine.TryGetValue(pick, out int n) ? n : 0) + 1;
            return pick;
        }

        /// <summary>r62: an arrival taken into a base's line (the day's entries per lift; a spread when it is not the lodge's nearest).</summary>
        private void NoteEntry(Entity baseStation, Entity nearest)
        {
            uint day = EntryDayNow();
            if (day != m_EntryDay)
            {
                m_EntryPrev.Clear();
                foreach (KeyValuePair<Entity, int> kv in m_EntryToday)
                    m_EntryPrev[kv.Key] = kv.Value;
                m_EntryPrevDay = m_EntryDay;
                m_EntryDay = day;
                m_EntryToday.Clear();
            }
            m_EntryToday[baseStation] = (m_EntryToday.TryGetValue(baseStation, out int n) ? n : 0) + 1;
            if (baseStation != nearest)
                m_EntrySpread++;
        }

        /// <summary>The skier hash of a citizen (SkiCarrierRules.SkierHash over saved vanilla fields; the entity as a fallback).</summary>
        private uint CitizenHash(Entity citizen)
        {
            EntityManager em = EntityManager;
            if (citizen != Entity.Null && em.Exists(citizen) && em.TryGetComponent(citizen, out Citizen c))
                return SkiCarrierRules.SkierHash(c.m_PseudoRandom, c.m_BirthDay);
            return math.hash(new int2(citizen.Index, citizen.Version));
        }

        private Entity NearestLift(Entity near, Entity except, bool waiting)
        {
            EntityManager em = EntityManager;
            if (!Live(near) || !em.HasComponent<Transform>(near))
                return Entity.Null;
            float3 p = em.GetComponentData<Transform>(near).m_Position;
            Entity best = Entity.Null;
            float bestD = SkiLiftDayRules.LiftReachM;
            m_OpenLiftScratch.Clear();
            foreach (KeyValuePair<Entity, int> kv in m_BaseLoop)
                m_OpenLiftScratch.Add(kv.Key);
            foreach (Entity b in m_OpenLiftScratch)
            {
                if (b == except || !AcceptsRiders(b) || (waiting ? !(ClosedForRiders(b) && WaitsAt(b)) : ClosedForRiders(b)))
                    continue;
                float d = math.distance(em.GetComponentData<Transform>(b).m_Position.xz, p.xz);
                if (d <= bestD)
                {
                    bestD = d;
                    best = b;
                }
            }
            return best;
        }

        // ================================================================ the arrival intercept

        // r86 (the r85 check: the first intercept pass of the process took 9.38 ms, of it 1.73 ms the boot route; later passes 0.1-2.1 ms,
        // a reload's first pass no spike). The pass runs under a frame budget (SkiLiftDayRules.InterceptBudgetMs, InterceptGoesOn): before
        // each take it checks the frame's time and the last measured cost of that kind of take, and past the budget it stops and goes on
        // in the next frame from the same walker. The walkers are the pass's snapshot (the claimed citizens and the outing rows at its
        // start), in the same order as one frame took them; each is judged by the same rules when its turn comes. A new pass starts only
        // when the last one ended. The take itself writes less: Board moves a walker in two archetype changes, not nine.
        private readonly List<Entity> m_PassClaims = new List<Entity>(256);
        private readonly List<OutingMeetingRow> m_PassRows = new List<OutingMeetingRow>(64);
        private int m_PassNextClaim, m_PassNextRow, m_PassTaken, m_PassOutingsBefore, m_PassFrames;
        private bool m_PassOpen, m_PassClaimsLogged;

        // the last measured take of each kind (NaN: none yet). Kept across loads: the system lives as long as the process, and so do the
        // entity archetypes a first take makes (the r85 reloads showed no first-pass spike)
        private double m_SoloTakeMs = double.NaN, m_GroupTakeMs = double.NaN;

        /// <summary>The arrival intercept: at a pass frame (every InterceptEvery) a new pass starts when none is under way; in any frame the
        /// pass under way goes on (r86).</summary>
        private void Intercept(bool passFrame)
        {
            if (m_Time == null)
                return;
            uint now = m_Simulation.frameIndex;
            if (passFrame)
                OutingTick(now);   // r69: the outing day measure rolls and the release watch runs at any hour (SkiRiderSystem.Outings.cs)
            if (m_SkiDays == null || m_BaseLoop.Count == 0)
            {
                m_PassOpen = false;
                return;
            }
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            bool hours = hour >= SkiDayRules.ClaimStartHour && hour < SkiDayRules.NightCloseHour;
            if (!hours)
            {
                m_PassOpen = false;   // the rest of a pass under way waits for no one after the hours
                return;
            }
            if (!m_PassOpen && (!passFrame || !BeginInterceptPass(now)))
                return;
            RunInterceptPass(now);
        }

        /// <summary>(r86) The pass's start: the claimed citizens and the outing rows heading to our lodges as they are now (the snapshot the
        /// pass works through), the per-pass memos cleared. False when nobody is claimed and no outing heads here.</summary>
        private bool BeginInterceptPass(uint now)
        {
            if (!m_Claimed.IsCreated)
                m_Claimed = new NativeParallelHashSet<Entity>(256, Allocator.Persistent);
            bool claims = m_SkiDays.CopyClaimedCitizens(m_Claimed) > 0;
            bool outings = OutingScanDue();   // r69: any sightseeing outing on its way to one of our lodges (a cheap query check)
            if (!claims && !outings)
                return false;
            NoteDayWarmAtIntercept();   // r84: was the call tree compiled (SkiRiderSystem.DayWarm.cs)
            m_LodgeLift.Clear();
            m_OutingLodgeMemo.Clear();   // r69: per pass (IsOutingLodge, OutingTurnedAway)
            m_OutingAttractionMemo.Clear();   // r90: per pass (IsAttractionTarget)
            m_OutingPriceMemo.Clear();
            BeginEntryPass();   // r62
            m_GroupPass.Clear();
            m_OutingPassOn = SkiResortMod.Settings.SkiResortSettings.SightseeingSkiOn;   // r69: read once per pass (ClassifyGroup's outing members)
            m_PassClaims.Clear();
            if (claims)
                using (NativeArray<Entity> citizens = m_Claimed.ToNativeArray(Allocator.Temp))
                    foreach (Entity citizen in citizens)
                        m_PassClaims.Add(citizen);
            m_PassRows.Clear();
            if (outings)
            {
                NativeList<OutingMeetingRow> heading = OutingSnap.Heading;
                for (int k = 0; k < heading.Length; k++)
                    m_PassRows.Add(heading[k]);
            }
            m_PassNextClaim = m_PassNextRow = m_PassTaken = m_PassFrames = 0;
            m_PassOutingsBefore = m_OutingIntercepted;
            m_PassClaimsLogged = false;
            m_PassOpen = true;
            return true;
        }

        /// <summary>(r86) The last measured cost of a take of that kind (ms; NaN: never measured in this process).</summary>
        private double TakeEstimate(bool group) => group ? m_GroupTakeMs : m_SoloTakeMs;

        /// <summary>(r86) A take's cost, kept for the next estimate of its kind and summed into the frame's [cost] probe.</summary>
        private void NoteTake(bool group, double ms)
        {
            if (group)
            {
                m_GroupTakeMs = ms;
                SkiWaitProbe.InterceptGroups++;
                SkiWaitProbe.InterceptGroupMs += ms;
                SkiWaitProbe.InterceptGroupMaxMs = Math.Max(SkiWaitProbe.InterceptGroupMaxMs, ms);
            }
            else
            {
                m_SoloTakeMs = ms;
                SkiWaitProbe.InterceptSolos++;
                SkiWaitProbe.InterceptSoloMs += ms;
                SkiWaitProbe.InterceptSoloMaxMs = Math.Max(SkiWaitProbe.InterceptSoloMaxMs, ms);
            }
        }

        /// <summary>(r86) The pass under way in this frame: the claimed walkers from the cursor on, then the outing rows, until the end or
        /// the frame's budget (SkiLiftDayRules.InterceptGoesOn; the frame's first step always runs).</summary>
        private void RunInterceptPass(uint now)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool moved = false;
            m_PassFrames++;
            EntityManager em = EntityManager;
            int taken = m_PassTaken;
            try
            {
                while (m_PassNextClaim < m_PassClaims.Count)
                {
                    if (taken >= InterceptCap)
                    {
                        m_PassNextClaim = m_PassClaims.Count;   // the next pass (a burst of arrivals spreads over passes)
                        break;
                    }
                    if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiWaitProbe.Ms(t0), 0.0))
                    {
                        CarryPass();
                        return;
                    }
                    Entity citizen = m_PassClaims[m_PassNextClaim];
                    SkiWaitProbe.InterceptCandidates++;
                    if (!em.Exists(citizen) || !em.TryGetComponent(citizen, out CurrentTransport ct) || !em.TryGetComponent(citizen, out Leisure leisure))
                    {
                        m_PassNextClaim++;
                        moved = true;
                        continue;
                    }
                    Entity creature = ct.m_CurrentTransport;
                    if (!Live(creature) || !em.HasComponent<Game.Creatures.Resident>(creature) || !em.HasComponent<HumanCurrentLane>(creature) ||
                        em.HasComponent<CurrentVehicle>(creature) || em.HasComponent<Unspawned>(creature) || em.HasComponent<Temp>(creature) ||
                        !em.TryGetComponent(creature, out Target target) || m_Riders.ContainsKey(creature))
                    {
                        m_PassNextClaim++;
                        moved = true;
                        continue;
                    }
                    if (m_GroupGuard && InWalkingGroup(em, creature))
                    {
                        if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiWaitProbe.Ms(t0), TakeEstimate(true)))
                        {
                            CarryPass();
                            return;
                        }
                        // T335: a family that passes every intercept rule is dissolved and taken as a party; any other group walks on to the
                        // lodge as vanilla does (custody never holds a group member, SkiRiderSystem.Group.cs)
                        long g0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        int before = taken;
                        m_PassNextClaim++;
                        moved = true;
                        InterceptGroup(creature, target.m_Target, now, ref taken);   // T335: once per group and pass (SkiRiderSystem.Party.cs)
                        if (taken > before)
                            NoteTake(true, SkiWaitProbe.Ms(g0));
                        continue;
                    }
                    Entity lodge = target.m_Target;
                    if (lodge == Entity.Null || lodge != leisure.m_TargetAgent || !Live(lodge) || !em.HasComponent<Transform>(lodge))
                    {
                        m_PassNextClaim++;
                        moved = true;
                        continue;
                    }
                    float3 at = em.GetComponentData<Transform>(creature).m_Position;
                    float3 lodgePos = em.GetComponentData<Transform>(lodge).m_Position;
                    float toLodge = math.distance(at.xz, lodgePos.xz);
                    if (toLodge > SkiLiftDayRules.InterceptRadiusM)
                    {
                        m_PassNextClaim++;
                        moved = true;
                        continue;
                    }
                    if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiWaitProbe.Ms(t0), TakeEstimate(false)))
                    {
                        CarryPass();
                        return;
                    }
                    long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    m_PassNextClaim++;
                    moved = true;
                    if (TakeSolo(creature, citizen, lodge, at, toLodge, DayDeadline(leisure.m_LastPossibleFrame), false, now) == OutingSkip.None)
                    {
                        taken++;
                        NoteTake(false, SkiWaitProbe.Ms(s0));
                    }
                }
                if (!m_PassClaimsLogged)
                {
                    m_PassClaimsLogged = true;
                    if (taken > 0 && m_Intercepted == taken)
                        LogAfterFrame($"Riders [day]: first arrivals taken into the lift lines ({taken} skiers this pass, over {m_PassFrames} frame(s)) at frame {now}");
                }
                if (m_PassNextRow < m_PassRows.Count && !OutingScan(now, ref taken, t0, ref moved))
                {
                    CarryPass();
                    return;
                }
                EndPass(now);
            }
            finally
            {
                m_PassTaken = taken;
            }
        }

        /// <summary>(r86) The frame's budget is spent: the pass goes on in the next frame.</summary>
        private void CarryPass()
        {
            SkiWaitProbe.InterceptCarried = 1;
        }

        /// <summary>(r86) The pass ended: the first outing line (as OutingScan wrote it before r86, with the frames the pass took).</summary>
        private void EndPass(uint now)
        {
            m_PassOpen = false;
            if (m_PassOutingsBefore == 0 && m_OutingIntercepted > 0)
                LogAfterFrame($"Riders [outings]: first sightseeing tourists taken into the lift lines ({m_OutingIntercepted} this pass, over {m_PassFrames} frame(s)) at frame {now}");
        }

        /// <summary>The solo intercept of a walker <paramref name="toLodge"/> meters from its lodge (inside InterceptRadiusM): to the lodge's
        /// entry lift's line as a day rider with <paramref name="deadline"/>, hidden while it walks there. A claimed ski day and (r69) a
        /// sightseeing tourist (<paramref name="outing"/>) take the same way. OutingSkip.None = taken; else the reason it walks on.</summary>
        private OutingSkip TakeSolo(Entity creature, Entity citizen, Entity lodge, float3 at, float toLodge, uint deadline, bool outing, uint now)
        {
            EntityManager em = EntityManager;
            if (!m_LodgeLift.TryGetValue(lodge, out Entity nearest))
                m_LodgeLift[lodge] = nearest = NearestOpenLift(lodge, Entity.Null);
            if (!SkiLiftDayRules.Intercept(toLodge, nearest != Entity.Null, true, now, deadline))
                return SkiOutingRules.SoloSkip(true, nearest != Entity.Null, false, true, false);
            // r62: the lodge feeds its nearest lift and the open lifts a short walk farther (SkiLiftSpreadRules.EntryWeight)
            Entity lift = EntryLift(lodge, nearest, CitizenHash(citizen), now);
            // T-L2 on long lifts: no walk to a line where the rider could not board in time (MayBoard: by the deadline, the ride
            // ending within deadline + grace; vanilla keeps the visit). r62: a farther entry lift that fails it falls back to the nearest.
            uint walk = SkiLiftDayRules.WalkFrames(math.distance(at.xz, LoadPointOf(lift).xz));
            if (lift != nearest && !SkiLiftDayRules.MayBoard(now + walk, deadline, RideFramesAt(lift)))
            {
                lift = nearest;
                walk = SkiLiftDayRules.WalkFrames(math.distance(at.xz, LoadPointOf(lift).xz));
            }
            if (!SkiLiftDayRules.MayBoard(now + walk, deadline, RideFramesAt(lift)))
                return SkiOutingRules.SoloSkip(true, true, true, false, false);
            Anchor a = AnchorAt(lift, SkiCustodyRules.KindLineAnchor);
            if (a == null || !CanSeat(creature))
                return SkiOutingRules.SoloSkip(true, true, true, true, false);
            var r = new Rider
            {
                Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = lift, HeldSince = now, Day = true,
                Deadline = deadline,
                ReadyAt = now + walk,
                Outing = outing,
            };
            if (!m_GroupGuard && InWalkingGroup(em, creature))
                LogGroupIntercept(creature, a.Entity);
            Board(r, a.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            PlanBootWalk(r, lodge, now, r.ReadyAt - now, -1, false);   // r18: the visible part of the walk (SkiRiderSystem.BootWalk.cs)
            m_DirtyLines.Add(lift);
            m_Intercepted++;
            if (outing)
                NoteOutingTaken(citizen, false);   // r69
            NoteEntry(lift, nearest);   // r62
            CensusSolo(creature);
            return OutingSkip.None;
        }

        /// <summary>Adoption at load (L1's rebuild): a rider whose citizen's Leisure aims at its lodge is a day skier again; its deadline is
        /// the Leisure's; else (r69) one whose outing meeting still heads to its lodge is an outing skier again (AdoptsOuting, a fresh
        /// stay); a hidden rider stays hidden until the next line pass lays it out (claims are memory-only: the guest counter's first scan
        /// after the load takes these riders as its baseline, so nobody pays twice).</summary>
        private void AdoptDay(Rider r)
        {
            EntityManager em = EntityManager;
            if (r.Citizen == Entity.Null || !em.Exists(r.Citizen) || r.Lodge == Entity.Null)
                return;
            if (em.TryGetComponent(r.Citizen, out Leisure l) && l.m_TargetAgent == r.Lodge)
            {
                r.Day = true;
                r.Deadline = DayDeadline(l.m_LastPossibleFrame);
                return;
            }
            // r69: a sightseeing tourist whose outing still heads to its lodge (nothing saved: the meeting tells), a fresh stay from now
            // that never passes the area's closing (SkiOutingRules.Deadline)
            if (!AdoptsOuting(r.Citizen, r.Lodge))
                return;
            r.Day = true;
            r.Outing = true;
            r.Deadline = OutingDeadline(r.Citizen, r.Lodge);
            NoteOutingAdopted(r.Citizen);   // r75: and taken today (never taken again at the door that day)
        }

        /// <summary>A day note (CarrierDay) back on a rider: its day, lodge, deadline and (r69) outing.</summary>
        private static void TakeDayNote(Rider r, CarrierDay d)
        {
            r.Day = true;
            r.Lodge = d.Lodge;
            r.Deadline = d.Deadline;
            r.Outing = d.Outing;
        }

        /// <summary>SkiLiftDayRules.DayDeadline at the current frame: the Leisure deadline, never past today's 21:00 closing.</summary>
        private uint DayDeadline(uint leisureDeadline)
        {
            uint now = m_Simulation.frameIndex;
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            bool inHours = SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, true, out uint closing);
            return SkiLiftDayRules.DayDeadline(leisureDeadline, inHours, closing, now);
        }

        // ================================================================ helpers

        /// <summary>Hidden (Unspawned): walking, skiing down or past the drawn slots. Vanilla hides passengers the same way
        /// (FinishEnterVehicle).</summary>
        private void Hide(Rider r)
        {
            EntityManager em = EntityManager;
            if ((m_DevDayOff & DayOffHideShow) != 0 || em.HasComponent<Unspawned>(r.Body))
                return;
            if (!SkiLiftDayRules.Take(ref m_VisBudget))
            {
                m_LineBacklog = true;   // a line pass ran out (critic item 7): its line is laid out again next frame
                return;
            }
            em.AddComponent<Unspawned>(r.Body);
            em.AddComponent<BatchesUpdated>(r.Body);
        }

        private void Show(Rider r)
        {
            EntityManager em = EntityManager;
            if ((m_DevDayOff & DayOffHideShow) != 0 || !em.HasComponent<Unspawned>(r.Body))
                return;
            if (!SkiLiftDayRules.Take(ref m_VisBudget))
            {
                m_LineBacklog = true;
                return;
            }
            em.RemoveComponent<Unspawned>(r.Body);
            em.AddComponent<BatchesUpdated>(r.Body);
        }

        private float DistanceTo(Entity a, Entity b)
        {
            EntityManager em = EntityManager;
            if (!Live(a) || !Live(b) || !em.HasComponent<Transform>(a) || !em.HasComponent<Transform>(b))
                return 0f;
            return math.distance(em.GetComponentData<Transform>(a).m_Position.xz, em.GetComponentData<Transform>(b).m_Position.xz);
        }

        private float LengthOf(in RideLoop loop) => loop.LengthM > 0f ? loop.LengthM : DistanceTo(loop.Base, loop.Top);

        /// <summary>The ride up this lift in simulation frames: its length at the catalog rope speed (SkiLiftDayRules.RideFrames, the mover's
        /// clock), or the last ride observed when that took longer (a power hold, the tram's shuttle).</summary>
        private uint RideFramesOf(in RideLoop loop)
        {
            int ti = loop.TypeIndex;
            float speed = ti >= 0 && ti < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[ti].SpeedMps : 0f;
            uint est = SkiLiftDayRules.RideFrames(LengthOf(loop), speed);
            return m_RideSeen.TryGetValue(loop.Base, out uint seen) && seen > est ? seen : est;
        }

        /// <summary>RideFramesOf the lift at this base station; 0 for an unknown base (the line rules then read the deadline alone).</summary>
        private uint RideFramesAt(Entity baseStation) =>
            m_BaseLoop.TryGetValue(baseStation, out int l) ? RideFramesOf(m_Loops[l]) : 0u;

        /// <summary>1.1 T6: RideFramesAt for the hub's "Last ride" line (the same ride the boarding rule reads). Main thread.</summary>
        internal uint RideFramesAtBase(Entity baseStation) => RideFramesAt(baseStation);

        /// <summary>Records a finished ride (boarded at <paramref name="boardedAt"/>) as this lift's observed ride.</summary>
        private void NoteRide(Entity baseStation, uint boardedAt)
        {
            if (boardedAt == 0)
                return;
            uint ride = m_Simulation.frameIndex - boardedAt;
            if (ride < SkiCustodyRules.HoldWindowFrames * 24u)   // one game day: never a wrapped or stale stamp
                m_RideSeen[baseStation] = ride;
        }

        private float3 LoadPointOf(Entity baseStation)
        {
            if (m_BaseLoop.TryGetValue(baseStation, out int l) && m_Loops[l].LoadKnown)
                return m_Loops[l].LoadPoint;
            return EntityManager.GetComponentData<Transform>(baseStation).m_Position;
        }

        /// <summary>The line anchor's pose: at the lift's load point on the terrain, facing the carriers' travel (CorralSlot's frame).</summary>
        private bool LinePose(Entity station, out Transform pose)
        {
            pose = default;
            if (!m_BaseLoop.TryGetValue(station, out int l) || !m_Loops[l].LoadKnown)
                return false;
            RideLoop loop = m_Loops[l];
            float3 p = loop.LoadPoint;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            float3 dir = math.normalizesafe(new float3(loop.LoadDir.x, 0f, loop.LoadDir.z), new float3(0f, 0f, 1f));
            pose = new Transform(p, quaternion.LookRotationSafe(dir, math.up()));
            return true;
        }

        private string DevDayJson() =>
            $"\"intercepted\":{m_Intercepted},\"boarded\":{m_Boarded},\"laps\":{m_Laps},\"leaving\":{m_Leaving},\"leftDay\":{m_LeftDay}," +
            $"\"visitsEnded\":{m_VisitsEnded},\"rerouted\":{m_Rerouted},\"lateRideRefused\":{m_LateRideRefused}," +
            $"\"closeApplied\":{m_CloseApplied},\"openApplied\":{m_OpenApplied}," +
            $"\"dayRiders\":{CountDay()},\"skiLaps\":{m_SkiLaps},\"skiing\":{m_OnCarrier.Count},\"skiHome\":{m_SkiHome},\"groupSkipped\":{m_GroupSkipped}," +
            $"\"groupReleased\":{m_GroupReleased},\"disembarkHealed\":{m_DisembarkHealed},\"custodyBreaches\":{m_AssertBreaches}," +
            BootWalkJson() + CensusJson() + PartyJson() + LunchJson() + OutingJson();

        private int CountDay()
        {
            int n = 0;
            foreach (Rider r in m_Riders.Values)
                if (r.Day)
                    n++;
            return n;
        }

        /// <summary>Dev (bridge op rider "day"): per base station of a known lift, its service and the day counts.</summary>
        public string DevDay()
        {
            var parts = new List<string>();
            foreach (KeyValuePair<Entity, int> kv in m_BaseLoop)
            {
                Entity b = kv.Key;
                if (!Live(b))
                    continue;
                DayCounts(b, out int line, out int carriers, out int way, out int skiing);
                RideLoop loop = m_Loops[kv.Value];
                parts.Add($"{{\"base\":\"{b.Index}:{b.Version}\",\"service\":\"{ServiceOf(b)}\",\"line\":{line},\"carriers\":{carriers}," +
                          $"\"onTheWay\":{way},\"skiing\":{skiing},\"loadKnown\":{(loop.LoadKnown ? "true" : "false")},\"areaClosed\":{(AreaClosed(loop) ? "true" : "false")}}}");
            }
            return "[" + string.Join(",", parts) + "]";
        }
    }
}
