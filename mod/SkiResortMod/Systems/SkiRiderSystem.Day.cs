// The lift day: this partial applies SkiLiftDayRules.cs on top of the custody core (SkiRiderSystem.cs: seat, hand, release, anchors).
// Passes: intercept (a claimed skier at its lodge's door, SkiRiderSystem.Door.cs, is seated, hidden, on a base station's line anchor), line (ready riders on the corral
// slots, budgeted per pass), top (a lap on a ski carrier or a hidden run down, else the way home), closing, and Close lift.
// Custody starts at the lodge's door: the ticket counts there (SkiGuestCounterSystem reads CopyDayCustody as "on site").
// The only saved state here is SkiLiftService bit 0 on a lift's base station (Close lift).
// Every touch of a rider goes through RiderLive (Exists, not Deleted, still on our vehicle) first; every exit is ReleaseRider (removes
// EngagedInActivity). Nothing here deletes a creature.
// Engine notes: EngineNotes/SkiRiderSystem.Day.md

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
        private SkiSeasonSystem m_Seasons;   // the ski area's season: a station's before its closed state is known
        private SkiDaySystem m_SkiDays;
        private NativeParallelHashSet<Entity> m_Claimed;
        private readonly HashSet<Entity> m_DirtyLines = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> m_CarrierCount = new Dictionary<Entity, int>();   // station (base and top) -> riders on carriers
        private readonly Dictionary<Entity, Entity> m_LodgeLift = new Dictionary<Entity, Entity>(); // per intercept pass: lodge -> base (Null = none)
        private readonly List<Entity> m_OpenLiftScratch = new List<Entity>();   // NearestOpenLift scratch (named apart from m_Bases)
        private readonly List<Rider> m_DayScratch = new List<Rider>();
        private readonly Dictionary<Entity, bool> m_ClosedMemo = new Dictionary<Entity, bool>();   // per line pass: base -> closed for riders
        private readonly Dictionary<Entity, uint> m_RideSeen = new Dictionary<Entity, uint>();   // base -> the last ride observed (frames)
        private int m_LateRideRefused;   // day riders sent home from a line because their ride would end past deadline + grace

        /// <summary>Bumped on every Close lift / Open lift applied (SkiDaySystem re-reads the lift term).</summary>
        public int ServiceRevision { get; private set; }

        // Counters this load (bridge read, report).
        private int m_Intercepted, m_Boarded, m_Laps, m_Leaving, m_LeftDay, m_VisitsEnded, m_Rerouted, m_CloseApplied, m_OpenApplied;
        private int m_SkiLaps;   // of m_Laps: the laps run down on a ski carrier
        private int m_LastRuns;   // of m_SkiLaps: guests whose day was over at the top (LastRun)
        private int m_SkiHome;   // of m_Leaving / m_LeftDay: day skiers released at a run's end (ReleaseFromCarrier)

        private void ForgetDay()
        {
            m_DirtyLines.Clear();
            m_CarrierCount.Clear();
            m_LodgeLift.Clear();
            m_PassOpen = false;   // a pass under way belongs to the city being left
            m_PassClaims.Clear();
            m_PassRows.Clear();
            ForgetEntry();
            ForgetDoor();
            m_RideSeen.Clear();
            m_LateRideRefused = 0;
            ForgetDark();
            ForgetDown();
            m_TopBlocked.Clear();   // entity indices are reused across loads (the graph publishes again after the load)
            m_TopWaits.Clear();
            m_TopBlockedSince.Clear();
            ForgetWaits();   // SkiRiderSystem.WaitOut.cs
            m_OutageSince.Clear();
            m_Downloaded = 0;
            m_Intercepted =m_Boarded = m_Laps = m_Leaving = m_LeftDay = m_VisitsEnded = m_Rerouted = m_CloseApplied = m_OpenApplied = 0;
            m_SkiLaps = m_SkiHome = m_LastRuns = 0;
            ForgetOutings();
            m_LineBacklog = false;
            m_BacklogPasses = 0;
            m_ReleaseBudget = m_VisBudget = int.MaxValue;
            m_OnCarrier.Clear();
            m_LastDayLog = 0;
            ForgetGroups();
            ForgetParties();
            ForgetBootWalk();
            m_CardBook.Clear();
        }

        protected override void OnDestroy()
        {
            if (m_Claimed.IsCreated)
                m_Claimed.Dispose();
            DisposeSeatScan();
            base.OnDestroy();
        }

        // ================================================================ public API for the hub

        /// <summary>The player's Close lift is on for this station (SkiLiftService bit 0). False for a station without the component.</summary>
        public bool IsPlayerClosed(Entity station)
        {
            EntityManager em = EntityManager;
            return station != Entity.Null && em.Exists(station) && em.TryGetComponent(station, out SkiLiftService s) && s.CloseRequested;
        }

        /// <summary>The lift stands still until the player acts: closed by the player at either station, or without power past the debounce.
        /// Guests walk past it to the next lift (SkiLiftSpreadRules.LodgeFedByLayout). Snow, night and season closures are not in it.</summary>
        internal bool IsOutOfService(Entity baseStation, Entity top) =>
            IsPlayerClosed(baseStation) || IsPlayerClosed(top) || (m_Charge != null && top != Entity.Null && m_Charge.IsNoPowerHeld(baseStation, top));

        /// <summary>No new riders at this lift (HazardRules.IsClosedForRiders): the player's Close at either station, its top
        /// blocked (every run in the top's reach closed: SkiCarrierSystem's graph, SetTopBlocked), a destroyed base or top
        /// station (DestroyedRules, call 1 = B), or a slide's debris close on the base (HazardRules.LiftDebrisClosed). BOARDING readers
        /// only (the proximity pass, the reroute, the board lamp); the loop gate reads IsLiftClosedForLoop, the ski day's capacity
        /// CountsForSkiDay and the hub's Close button keeps IsPlayerClosed. <paramref name="top"/> may be Null. The Destroyed reads run
        /// only while the city has a destroyed building.</summary>
        public bool IsLiftClosedForRiders(Entity baseStation, Entity top)
        {
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HazardRules.IsClosedForRiders(player, m_TopBlocked.Contains(baseStation), baseDestroyed, topDestroyed, debris || storm);
        }

        /// <summary>The loop gate's close input (ChairPinSystem, TramShuttleSystem: LiftLoopHold.ClosedForGate): the player's
        /// Close at either station (HazardRules.IsClosedForLoop), and a slide's debris close: both run until empty, then
        /// hold. A top-blocked lift keeps its carriers moving, empty; a destroyed station stops them through the power read
        /// (DestroyedRules.LiftPowerOf).</summary>
        public bool IsLiftClosedForLoop(Entity baseStation, Entity top)
        {
            bool player = IsPlayerClosed(baseStation) || IsPlayerClosed(top);
            return HazardRules.IsClosedForLoop(player, m_TopBlocked.Contains(baseStation),
                DebrisClosed(baseStation) || DebrisClosed(top) || SkiHazardSystem.StormHeld(baseStation));   // + a storm hold
        }

        /// <summary>The loop gate's idle input (LiftLoopHold.IdleForGate, read by ChairPinSystem and TramShuttleSystem with
        /// ClosedForGate: an idle lift runs until empty, then holds). <paramref name="restsOutOfHours"/> = SkiLiftChargeSystem.RestsOutOfHours
        /// (outside 08:30 to the closing); a ready rider in its line (LineWaitingAt) starts it again. A top with no open trail idles too,
        /// unless it only waits for a timed morning control. A tram is never top-blocked (SkiCarrierSystem.PublishTopBlocked).</summary>
        public bool IdleForLoop(Entity baseStation, bool restsOutOfHours)
        {
            bool dark = IsDarkClosed(baseStation);   // unlit trails after sunset: it rests, and runs again for a patroller in its line
            return LiftLoopHold.IdleForGate(restsOutOfHours, (restsOutOfHours || dark) && LineWaitingAt(baseStation),
                m_TopBlocked.Contains(baseStation), m_TopWaits.Contains(baseStation), dark);
        }

        private readonly HashSet<Entity> m_ReadyLineBases = new HashSet<Entity>();
        private uint m_ReadyLineFrame = uint.MaxValue;

        /// <summary>A rider stands in this base station's line ready to board now (in line, not leaving, its walk done: ReadyAt
        /// reached). Hidden riders still walking or on a hidden run down do not count, nor a day guest too late to board: no lift starts for
        /// one the line pass sends home. One walk over the table per sim frame (the
        /// set is cached for the frame). Main thread.</summary>
        internal bool LineWaitingAt(Entity baseStation)
        {
            uint now = m_Simulation.frameIndex;
            if (now != m_ReadyLineFrame)
            {
                m_ReadyLineFrame = now;
                m_ReadyLineBases.Clear();
                foreach (Rider r in m_Riders.Values)
                    if (r.State == CustodyState.Line && !r.Leaving && !r.Down && r.Host != Entity.Null && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) &&
                        !m_ReadyLineBases.Contains(r.Host) && (!r.Day || SkiLiftDayRules.MayBoard(now, LiftDeadlineOf(r), RideFramesAt(r.Host))))
                        m_ReadyLineBases.Add(r.Host);
            }
            return m_ReadyLineBases.Contains(baseStation);
        }

        /// <summary>The lift is closed for riders ONLY because every run at its top is in a timed morning Control
        /// (HazardRules.WaitsForOpening): its line waits for the opening (no reroute, no leaving for the day) and the ski day counts it.</summary>
        public bool WaitsForOpening(Entity baseStation, Entity top)
        {
            bool topWaits = m_TopWaits.Contains(baseStation);
            if (!topWaits && !SkiHazardSystem.StormHeld(baseStation))
                return false;   // neither a timed top block nor a storm hold: nothing to wait for
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HazardRules.WaitsForOpening(player, m_TopBlocked.Contains(baseStation), topWaits, baseDestroyed, topDestroyed, debris, storm);
        }

        /// <summary>The ski day's lift capacity counts this lift (SkiDaySystem's lift term): open for riders, or
        /// only waiting for a timed opening. A real close (the player's, a real top block, a ruin, debris) counts 0.</summary>
        public bool CountsForSkiDay(Entity baseStation, Entity top) =>
            HazardRules.CountsForDay(IsLiftClosedForRiders(baseStation, top), WaitsForOpening(baseStation, top)) &&
            !(IsDarkClosed(baseStation) && !(m_Charge != null && m_Charge.IsOutOfHours(baseStation, top)));   // the night counts what opens tomorrow

        /// <summary>The close inputs of one lift, read once: the player's Close at either station, the debris close on the base and a storm
        /// hold,
        /// the destroyed stations (only while the city has a destroyed building).</summary>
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
            debris = DebrisClosed(baseStation) || DebrisClosed(top);   // either end, as the player's Close
            storm = SkiHazardSystem.StormHeld(baseStation);   // a timed wait (H1): it stops boarding and the loop; the line leaves (WaitsAt)
        }

        /// <summary>The lift takes the skiers a top transfer brings, for the reach of the lifts below it (HazardRules.LeadsOn). A storm hold
        /// or a power cut counts after a game hour, from the first call that sees it (memory only). Main thread.</summary>
        internal bool LeadsOn(Entity baseStation, Entity top)
        {
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            bool outage = storm || (m_Charge != null && top != Entity.Null && m_Charge.IsNoPowerHeld(baseStation, top));
            uint now = m_Simulation.frameIndex, since = now;
            if (!outage)
                m_OutageSince.Remove((baseStation, top));
            else if (!m_OutageSince.TryGetValue((baseStation, top), out since))
                m_OutageSince[(baseStation, top)] = since = now;
            return HazardRules.LeadsOn(player, debris, baseDestroyed || topDestroyed, outage, since, now);
        }

        // Per lift (base, top): the frame its storm hold or power cut began
        private readonly Dictionary<(Entity, Entity), uint> m_OutageSince = new Dictionary<(Entity, Entity), uint>();

        /// <summary>A slide's debris closed this lift (SkiLiftService bit 1 + m_Spare0 on the base station) and the close holds
        /// now, with "Mountain hazards" live (HZ-OFF: off reads the player's Close only).</summary>
        private bool DebrisClosed(Entity baseStation)
        {
            EntityManager em = EntityManager;
            return baseStation != Entity.Null && em.Exists(baseStation) && em.TryGetComponent(baseStation, out SkiLiftService s) &&
                   HazardRules.LiftDebrisClosed(s.m_Flags, s.m_Spare0, m_Simulation.frameIndex, SkiHazardSystem.Live);
        }

        /// <summary>The base stations whose top reaches runs, over top transfers too, but no open one (HazardRules.TopBlocksBoarding),
        /// from each carrier graph build; an empty set when the skiers are off or the graph is gone. Memory only. Logs a change.
        /// <paramref name="waits"/> = the blocked ones whose closed runs are all timed Control closures. A change bumps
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
            // (FAIL 6): the frame each block began, for the download (HazardRules.DownloadsRiders, TopBlockPass)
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
            ServiceRevision++;
            foreach (Entity b in m_TopBlocked)
                m_DirtyLines.Add(b);
            Mod.Log.Info($"Riders [top] {m_TopBlocked.Count} lift(s) take no riders: every run in reach of the top is closed, over top transfers " +
                         $"too (was {was}); {m_TopWaits.Count} of them wait for a timed avalanche control opening (was {wasWaits})");
        }

        private readonly HashSet<Entity> m_TopBlocked = new HashSet<Entity>();
        private readonly HashSet<Entity> m_TopWaits = new HashSet<Entity>();   // blocked only by timed Control closures
        private readonly Dictionary<Entity, uint> m_TopBlockedSince = new Dictionary<Entity, uint>();   // block start frame (memory only)
        private readonly List<Entity> m_TopBlockGone = new List<Entity>();

        /// <summary>The hazard system wrote a lift's debris close (or ended it): the hub word and the ski day's lift term follow at
        /// once (ServiceRevision), its line is laid out again (the line pass reroutes it: the Close lift path). No custody call here.</summary>
        internal void NoteLiftService(Entity baseStation, string why)
        {
            ServiceRevision++;
            if (baseStation != Entity.Null)
                m_DirtyLines.Add(baseStation);
            Mod.Log.Info($"Riders [service]: {why} at station {baseStation.Index}:{baseStation.Version}: {CarrierRiders(baseStation)} riders on its " +
                         $"carriers, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>Riders of ours in custody at or bound to <paramref name="building"/> now: in its line or holding spot, on its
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
                    n++;   // a chair rider of a lift whose TOP is this building, read now (CarrierRiders is the update's start)
                else if (r.Down && m_Anchors.TryGetValue(r.Vehicle, out Anchor a) && a.Host == building)
                    n++;   // in the line at this top (SkiRiderSystem.Down.cs)
            }
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Lodge == building || kv.Value.Base == building || (kv.Value.Lunch && kv.Value.LunchLodge == building))
                    n++;
            return n;
        }

        /// <summary>Riders of ours on the carriers of the lift at this base station now (the update's count or a fresh one from
        /// the rider table, the larger). A slide closes a lift with its debris close only when this is 0. Read only.</summary>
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

        /// <summary>The lift's service for the hub and the junction sign: Open, Closing (closed to new riders, riders still on the
        /// carriers or waiting at the top for the ride down) or Closed. It reads the boarding state (IsLiftClosedForRiders: the player's Close, a top with no open
        /// trail, a destroyed station), so a top-blocked lift shows Closing / Closed while its Close check box stays off (the true state
        /// with no hub contract change).</summary>
        public LiftServiceState ServiceOf(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            return SkiLiftDayRules.ServiceOf(IsLiftClosedForRiders(baseStation, top) || IsDarkClosed(baseStation), CarrierRiders(baseStation) + TopWaiting(baseStation));
        }

        /// <summary>Why the lift takes no new riders, for the hub's word next to Closing / Closed (LiftClosedWhy,
        /// bindings LIFT_CLOSED_WHY). None while it takes riders. The order, a ruin first (HubRules.LiftClosedWhyOf): destroyed station, a
        /// slide's debris close, a storm hold, the player's Close, a timed morning control (the line waits), every trail at the top closed.
        /// A control that ends while the trails are closed for the night reads as the night (OpeningWhyOf). Read only.</summary>
        public LiftClosedWhy ClosedWhyOf(Entity baseStation)
        {
            LiftClosedWhy why = ClosedNowWhy(baseStation);
            return why == LiftClosedWhy.Opening ? OpeningWhyOf(baseStation) : why;
        }

        private LiftClosedWhy ClosedNowWhy(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            // Outside the lift hours the hub reads the lift closed for the night (lowest precedence: display only, boarding unchanged)
            bool night = m_Charge != null && m_Charge.IsOutOfHours(baseStation, top);
            ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed);
            return HubRules.LiftClosedWhyOf(player, m_TopBlocked.Contains(baseStation), m_TopWaits.Contains(baseStation), baseDestroyed || topDestroyed, debris, storm,
                night, DarkNow(baseStation));
        }

        /// <summary>Riders of ours on the carriers of the lift(s) at this station (base or top). Last frame's count.</summary>
        public int CarrierRiders(Entity station) => m_CarrierCount.TryGetValue(station, out int n) ? n : 0;

        /// <summary>The day at this base station's lift: in line (standing in the corral), on the carriers, on the way (walking to the
        /// line or running down for the next lap, hidden) and skiing (on a ski carrier down a run after this lift, visible).
        /// A skier already on a run when a save loads counts again from its next lap (m_OnCarrier is memory only).</summary>
        public void DayCounts(Entity baseStation, out int line, out int carriers, out int onTheWay, out int skiing)
        {
            line = carriers = 0;
            onTheWay = WalkingTo(baseStation);   // the boot walkers (SkiRiderSystem.BootWalk.cs)
            skiing = SkiingFrom(baseStation);
            uint now = m_Simulation.frameIndex;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Host != baseStation)
                    continue;
                if (r.State == CustodyState.Chair)
                    carriers++;
                else if (r.State == CustodyState.Line && !r.Leaving && !r.DownHome)
                {
                    if (SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) && !r.Down)   // the line at the top is on its way down
                        line++;
                    else
                        onTheWay++;
                }
            }
        }

        /// <summary>Day skiers in our custody: citizen -> its lodge (SkiDaySystem's ResolveJob and SkiGuestCounterSystem read them as on
        /// site at that lodge, so a skier pays one ticket a day and a save / load never charges another). The table's day riders AND the
        /// day riders on a ski carrier (m_OnCarrier: SkiLiftDayRules.CountsOnSite). Main thread.</summary>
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
            DarkStep();
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ApplyCloseRequests();
            CountCarrierRiders();
            SkiWaitProbe.DayCloseMs += SkiFrameCost.Ms(c0);
            if ((m_Frame % DayEvery == 0 || m_LineBacklog) && m_Riders.Count > 0 && (m_DevDayOff & DayOffLinePass) == 0)
                LinePass();
            else if (m_Riders.Count == 0)
                m_LineBacklog = false;
            // the walkers under way to their lodge's door, on Proximity's frames (its Transform sync), ahead of the intercept (one budget)
            if (((m_Frame % ProximityEvery == 0 && m_DoorWalkers.Count > 0) || m_DoorPassOpen) && (m_DevDayOff & DayOffIntercept) == 0)
            {
                m_Sections.Lap(SecDay);
                DoorPass();
                m_Sections.Lap(SecIntercept);
            }
            bool passFrame = m_Frame % InterceptEvery == 0;
            if ((passFrame || m_PassOpen) && (m_DevDayOff & DayOffIntercept) == 0)   // a pass under way goes on in every frame
            {
                m_Sections.Lap(SecDay);   // the intercept is its own [cost] section
                Intercept(passFrame);
                m_Sections.Lap(SecIntercept);
            }
        }

        // Dev bisect (a silent exit once): parts of the day switched off by the bridge (rider dayparts mask).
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
            m_TopWaiting.Clear();
            m_DownAboard = 0;
            m_DownCabins.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Down)
                    CountDown(r);
                if (r.State != CustodyState.Chair || !m_VehicleLoop.TryGetValue(r.Vehicle, out int l))
                    continue;
                RideLoop loop = m_Loops[l];
                m_CarrierCount[loop.Base] = (m_CarrierCount.TryGetValue(loop.Base, out int b) ? b : 0) + 1;
                if (loop.Top != Entity.Null)
                    m_CarrierCount[loop.Top] = (m_CarrierCount.TryGetValue(loop.Top, out int t) ? t : 0) + 1;
            }
        }

        // ================================================================ Close lift

        private readonly List<(Entity, bool)> m_CloseScratch = new List<(Entity, bool)>();   // taken off the list first: no request can fail twice

        private void ApplyCloseRequests()
        {
            if (m_CloseRequests.Count == 0)
                return;
            EntityManager em = EntityManager;
            m_CloseScratch.Clear();
            m_CloseScratch.AddRange(m_CloseRequests);
            m_CloseRequests.Clear();
            foreach ((Entity station, bool close) in m_CloseScratch)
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
            m_Time != null && !DarkNow(loop.Base) && SkiLiftDayRules.BoardingOpen(false, false, AreaClosed(loop),
                                                            SkiDayRules.HourOf(m_Time.normalizedTime) >= SkiDayRules.LiftsOpenHour);

        /// <summary>The lift at this base waits for a timed Control opening, and its area is open. Its line stays: the close sends nobody
        /// away. A guest leaves at its deadline, or after a long wait (LeavesTheWait). A storm hold is no line wait: the lift stops
        /// with nobody knowing for how long, so its line goes to another lift or home like at any close (HazardRules.LineWaitsOut; the
        /// ski day still counts the lift through WaitsForOpening).</summary>
        private bool WaitsAt(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            return HazardRules.LineWaitsOut(WaitsForOpening(baseStation, top), SkiHazardSystem.StormHeld(baseStation)) &&
                   !(m_BaseLoop.TryGetValue(baseStation, out int l) && AreaClosed(m_Loops[l]));
        }

        /// <summary>No new rider for this lift, and its line goes elsewhere or home: the player, a blocked top, a ruin, debris, a storm, its
        /// area closed for the season, no power past the debounce (SkiLiftChargeSystem.IsNoPowerHeld: a lift that cannot run), or the dark.</summary>
        private bool ClosedForRiders(Entity baseStation) => IsDarkClosed(baseStation) || ClosedByDay(baseStation);

        /// <summary>ClosedForRiders without the dark: what stops a patroller too.</summary>
        private bool ClosedByDay(Entity baseStation)
        {
            TopOf(baseStation, out Entity top);
            if (IsLiftClosedForRiders(baseStation, top))   // player, top blocked, a destroyed station
                return true;
            if (m_Charge != null && top != Entity.Null && m_Charge.IsNoPowerHeld(baseStation, top))
                return true;
            return m_BaseLoop.TryGetValue(baseStation, out int l) && AreaClosed(m_Loops[l]);
        }

        // ================================================================ the line pass

        /// <summary>The line pass's structural work is budgeted (SkiLiftDayRules.LinePassReleases / LinePassVisibility).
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

        private readonly List<Entity> m_LayOutScratch = new List<Entity>();   // the lines of this pass: a layout may make a line dirty again

        private void LinePassBudgeted(uint now)
        {
            SkiWaitProbe.DayPasses++;
            long lap = System.Diagnostics.Stopwatch.GetTimestamp();
            m_RerouteMemo.Clear();
            LunchPass(now);   // lunch ends, the hide check, the Off drain (SkiRiderSystem.Lunch.cs), in this pass's budgets
            DownPass();       // the lines at the tops: laid out, or sent home the hidden way (SkiRiderSystem.Down.cs)
            SkiWaitProbe.DayLunchMs += LapMs(ref lap);
            m_DayScratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if ((r.State == CustodyState.Line || r.State == CustodyState.Holding) && !r.Down)
                    m_DayScratch.Add(r);
            m_ClosedMemo.Clear();   // one dictionary for the system, cleared per pass (was a new one every pass)
            Dictionary<Entity, bool> closedMemo = m_ClosedMemo;
            foreach (Rider r in m_DayScratch)
            {
                try
                {
                    FaultAt("line");
                    if (!m_Riders.ContainsKey(r.Body) || !RiderLive(r))
                        continue;
                    if (r.State == CustodyState.DeckSeat)
                        continue;   // a party member went to lunch earlier in this pass (TryLunch); LunchPass ends it
                    if (r.State == CustodyState.Line)
                        m_DirtyLines.Add(r.Host);
                    if (r.HomeWait)
                    {
                        // a family member waiting to go home (PartyHomePass releases the party); alone (its party gone) it goes now
                        if (PartyOfRider(r.Body) == null)
                        {
                            if (m_ReleaseBudget <= 0)
                            {
                                m_LineBacklog = true;
                                continue;
                            }
                            HomeFromBase(r, now, HomeExit.Party);   // takes one unit of the release budget (it walks home when it can)
                        }
                        continue;
                    }
                    if (r.Leaving)
                    {
                        if (r.WalkHome && TryPlannedHomeWalk(r, now))
                            continue;   // walking home from the base (SkiRiderSystem.BootWalk.cs), or released at the base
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
                        // its party went home from a line (one decision per party): it follows in this pass
                        if (m_VisBudget <= 0)
                        {
                            m_LineBacklog = true;
                            continue;
                        }
                        StartLeaving(r, now, r.Host);
                        continue;
                    }
                    if (r.WalkRetry)
                        TryWalkRetry(r, now);   // the route was still being built at the plan (SkiRiderSystem.BootWalk.cs)
                    // still inside its lodge with a walk planned to a lift that closed: no walk out to it (BootWalkRules.TurnsBackInLodge);
                    // the close below turns it to another lift or home now
                    bool ready = SkiLiftDayRules.AtOrAfter(now, r.ReadyAt);
                    bool turnsBack = false;
                    if (r.WalkPlanned && !ready)
                    {
                        if (!closedMemo.TryGetValue(r.Host, out bool shut))
                            closedMemo[r.Host] = shut = ClosedForRiders(r.Host) && !WaitsAt(r.Host);
                        turnsBack = BootWalkRules.TurnsBackInLodge(r.WalkPlanned, ready, shut);
                        if (turnsBack)
                        {
                            r.WalkPlanned = false;
                            m_WalkTurnedBack++;
                        }
                    }
                    if (!turnsBack && r.WalkPlanned && TryBootWalk(r, now))
                        continue;   // out of the lodge door on a walk carrier (SkiRiderSystem.BootWalk.cs)
                    if (!turnsBack && !ready)
                        continue;   // still walking or skiing down
                    // a day rider's arrival in a base's line (a run's end, a hidden lap, a reroute) is a lunch decision point, once per
                    // arrival (ReadyAt). The hide takes one unit of the visibility budget: with none left, the next pass asks.
                    if (!turnsBack && r.Day && r.State == CustodyState.Line && m_VisBudget > 0 && (!r.LunchAsked || r.LunchAskedAt != r.ReadyAt))
                    {
                        r.LunchAsked = true;
                        r.LunchAskedAt = r.ReadyAt;
                        if (TryLunch(r, r.Host, false, r.Host))
                            continue;
                    }
                    if (!closedMemo.TryGetValue(r.Host, out bool closed))
                        closedMemo[r.Host] = closed = ClosedForRiders(r.Host) && !WaitsAt(r.Host);
                    if (closed && !(IsDarkClosed(r.Host) && OnPatrolDuty(r) && !ClosedByDay(r.Host)))   // a patroller rides a lift that only the dark closed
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
                    if (!closed && m_TopBlocked.Contains(r.Host) && LeavesTheWait(r, now))
                        continue;   // a long wait for avalanche control (SkiRiderSystem.WaitOut.cs)
                    if (r.Day && r.State == CustodyState.Line &&
                        SkiLiftDayRules.InLine(now, LiftDeadlineOf(r), r.ReadyAt, RideFramesAt(r.Host)) == LineExit.Leave)
                    {
                        if (m_VisBudget <= 0)
                        {
                            m_LineBacklog = true;   // still in line: InLine says Leave again next pass
                            continue;
                        }
                        if (!SkiLiftDayRules.RideEndsInTime(now, LiftDeadlineOf(r), RideFramesAt(r.Host)))
                            m_LateRideRefused++;
                        StartLeaving(r, now, r.Host);
                        PartyFollowsHome(r, now);   // the whole party leaves (PT-7)
                    }
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "line", e))
                        throw;
                }
            }
            SkiWaitProbe.DayRidersMs += LapMs(ref lap);
            PartyHomePass(now);   // families going home leave the base together
            DueRelays(now);       // a line whose next stand ended moves up to its load gate (SkiRiderSystem.Gate.cs)
            SkiWaitProbe.DayPartyMs += LapMs(ref lap);
            m_LayOutScratch.Clear();
            m_LayOutScratch.AddRange(m_DirtyLines);
            m_DirtyLines.Clear();
            foreach (Entity b in m_LayOutScratch)
            {
                try
                {
                    LayOutLine(b, now);
                }
                catch (Exception e)
                {
                    if (!PutLiftOut(BaseOf(b), "line layout", e))
                        throw;
                }
            }
            SkiWaitProbe.DayLayoutMs += LapMs(ref lap);
            // one summary line per game hour while the day runs (log discipline: silence must be impossible)
            if (m_Intercepted > 0 && (m_LastDayLog == 0 || now - m_LastDayLog >= SkiCustodyRules.HoldWindowFrames))
            {
                m_LastDayLog = now;
                PruneOnCarrier();
                int outingNow = CountOuting();
                int walking = WalkingOnCarrier(out int outingWalking);   // boot walkers ride a carrier too: they walk, never ski
                // The head stays verbatim (field-check scripts parse it); the other clauses only when nonzero. Without Measurement diagnostics
                // the short phrases (DayLineShort), with them the full ones (SkiLogLine.Compact drops their zero clauses).
                string head = $"Riders [day]: {CountDay()} day skiers in custody ({CountDay() - outingNow} on a ski day, {outingNow} on a sightseeing outing), " +
                              $"{m_OnCarrier.Count - walking} skiing ({OutingSkiing() - outingWalking} on an outing), {walking} walking; this load {m_Intercepted} taken in " +
                              $"({m_Intercepted - m_OutingIntercepted} on a ski day, {m_OutingIntercepted} on a sightseeing outing; {m_OutingReleased} outing skiers released), " +
                              $"{m_Boarded} boardings, {m_Laps} laps ({m_SkiLaps} skied down), {m_Leaving} leaving, {m_LeftDay} released at the end of their day " +
                              $"({m_SkiHome} at a run's end, {m_VisitsEnded} visits ended at the deadline)";
                if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    LogAfterFrame(SkiLogLine.Compact(head, $", {m_Rerouted} rerouted{WaitText()}, " +
                                 $"{m_LateRideRefused} sent home from a line whose ride would end past closing + grace, {m_LastRuns} skied a last run after their day, {m_RodeDown} rode down, {m_MidDown} changed down and {m_MidUp} up at a mid station, {m_DownEnded} at a top sent home the hidden way, {m_OffAtBase} off at the base (coming down), {m_CloseOffAtBase} off a closed tram at its base; latest deadline " +
                                 $"{LatestDeadlineText(now)}; walking groups: {m_GroupSkipped} passed over at the intercept (per pass; census: {CensusText()}), {m_GroupReleased} released " +
                                 $"from custody; {m_DisembarkHealed} riders healed of Disembarking, {m_AssertBreaches} custody breaches; " +
                                 $"{m_BacklogPasses} line passes over budget (carried to the next frame); {PartyText()}; {BootWalkText()}{LunchText()}; " +
                                 $"{DoorText()}; load gate: {m_GateMoves} skated up, {m_GateFallbacks} boarded without reaching the gate; {LinesNowText(now)} at frame {now}"));
                else
                    LogAfterFrame(DayLineShort(head, now));
            }
            SkiWaitProbe.DayLogMs += LapMs(ref lap);
        }

        /// <summary>Milliseconds since <paramref name="lap"/>, which moves to now.</summary>
        private static double LapMs(ref long lap)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double ms = SkiFrameCost.TicksMs(now - lap);
            lap = now;
            return ms;
        }

        /// <summary>The hourly line without Measurement diagnostics: the head, the latest deadline, and each other clause only when nonzero (the
        /// families, boot walks and lunch in short; the full phrases and timings with diagnostics on).</summary>
        private string DayLineShort(string head, uint now)
        {
            var sb = new System.Text.StringBuilder(head, 512);
            if (m_Rerouted > 0)
                sb.Append(", ").Append(m_Rerouted).Append(" rerouted");
            sb.Append(WaitText());
            if (m_LateRideRefused > 0)
                sb.Append(", ").Append(m_LateRideRefused).Append(" sent home from a line whose ride would end past closing + grace");
            if (m_OffAtBase > 0)
                sb.Append(", ").Append(m_OffAtBase).Append(" off at the base (coming down)");
            if (m_CloseOffAtBase > 0)
                sb.Append(", ").Append(m_CloseOffAtBase).Append(" off a closed tram at its base");
            Nonzero(sb, m_LastRuns, "skied a last run after their day");
            Nonzero(sb, m_RodeDown, "rode down");
            Nonzero(sb, m_MidDown, "changed down at a mid station");
            Nonzero(sb, m_MidUp, "changed up at a mid station");
            Nonzero(sb, m_DownEnded, "at a top sent home the hidden way");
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
                Nonzero(sb, m_WalkRefused, "hidden at the start (the camera too far away, or a cap)");
                Nonzero(sb, m_WalkNoRoute, "without a route");
                Nonzero(sb, m_WalkRetries, "asked again for a route under way");
                Nonzero(sb, m_WalkHomeStarted, "home");
                Nonzero(sb, m_WalkHomeDone, "home done");
                Nonzero(sb, m_HomeWalkFallback, "released at the base instead of a walk home");
                sb.Append("; ").Append(HomeWaysText());
            }
            if (m_DoorSeen > 0)
                sb.Append("; ").Append(DoorText());
            // the load gate (SkiRiderSystem.Gate.cs): always named once riders boarded, so a gate that never fills is a visible 0
            if (m_Boarded > 0)
            {
                sb.Append("; load gate: ").Append(m_GateMoves).Append(" skated up");
                Nonzero(sb, m_GateFallbacks, "boarded without reaching the gate");
                Nonzero(sb, m_LoadPointMisses, "board passes off the load point (no carrier passed it)");
            }
            if (m_LunchFailed || m_LunchStarted > 0 || AtLunchAll() > 0 || m_LunchWalks.Asked > 0)
            {
                DeckCounts(out int deckSeated, out int deckInside, out _);   // seated on decks / inside
                sb.Append("; lunch ").Append(LunchOn ? "on" : "off").Append(m_LunchFailed ? " (failed)" : "").Append(": ").Append(AtLunchAll())
                  .Append(" at lunch (").Append(deckSeated).Append(" seated on decks / ").Append(deckInside).Append(" inside), ").Append(LunchesTodayAll()).Append(" lunches today; this load ").Append(m_LunchStarted).Append(" started, ")
                  .Append(m_LunchEnded).Append(" ended");
                Nonzero(sb, m_LunchMissed.Count, "takers missed lunch today");
                Nonzero(sb, m_LunchAfter.Count, "arrived after lunch");   // never asked inside the window (not missed)
                if (m_LunchWalks.Asked > 0)
                    sb.Append("; ").Append(m_LunchWalks.Text());
            }
            return sb.Append(" at frame ").Append(now).ToString();
        }

        /// <summary>Where the riders of every line are now (diagnostics on, hourly): ready in a corral (drawn, or hidden past the drawn
        /// slots or at the gate budget), not ready yet (a hidden run down or walk, the line's "on the way"), on the carriers. Corrals can
        /// stand empty at peak while chairs carry 13-23 riders: a lift loaded to a few percent of its capacity queues nobody
        /// (the chairs take each rider within seconds), so this line separates "nobody waits" from "riders wait unseen".</summary>
        private string LinesNowText(uint now)
        {
            int ready = 0, drawn = 0, waiting = 0, chairs = 0;
            EntityManager em = EntityManager;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.State == CustodyState.Chair)
                    chairs++;
                else if (r.State == CustodyState.Line && !r.Leaving)
                {
                    if (!SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                    {
                        waiting++;
                        continue;
                    }
                    ready++;
                    if (RiderLive(r) && !em.HasComponent<Unspawned>(r.Body))
                        drawn++;
                }
            }
            return $"lines now: {ready} ready in line ({drawn} drawn, {ready - drawn} hidden), {waiting} not ready yet (on the way), {chairs} on the carriers";
        }

        private static void Nonzero(System.Text.StringBuilder sb, int value, string what)
        {
            if (value > 0)
                sb.Append(", ").Append(value).Append(' ').Append(what);
        }

        private uint m_LastDayLog;

        // the day pass and the intercept only queue their lines; OnUpdate writes them after the frame's timer, so the [cost] line times our
        // work, not the log write.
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

        /// <summary>The latest day deadline in custody as a clock time ("none" without day riders): the closing check reads that
        /// every deadline is the area's closing (sunset, 22:00 with an open night run) or earlier, and that custody drains past it.</summary>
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

        /// <summary>The line at this base (or at a top: the ride down, no load gate there) laid out: ready riders in line order on the corral slots, visible up to VisibleSlots.</summary>
        private void LayOutLine(Entity baseStation, uint now)
        {
            if (!m_LineAnchors.TryGetValue(baseStation, out Anchor a) || !Live(a.Entity))
                return;
            EntityManager em = EntityManager;
            SkiWaitProbe.DayLayouts++;
            m_DayScratch.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Vehicle != a.Entity || r.State != CustodyState.Line)
                    continue;
                if (r.Leaving || !SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                {
                    Hide(r);
                    ClearGate(r);
                    continue;
                }
                m_DayScratch.Add(r);
            }
            PartyLineKeys(m_DayScratch);   // a family stands together in the corral
            m_DayScratch.Sort((x, y) => CompareLine(x, y, false));
            long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Transform pose = em.GetComponentData<Transform>(a.Entity);
            SkiWaitProbe.DayPoseMs += SkiFrameCost.Ms(p0);
            float sideM = SkiLiftDayRules.LineSideM(null);
            if (LoopOfLine(baseStation, out int l))
            {
                int ti = m_Loops[l].TypeIndex;
                if (ti >= 0 && ti < SkiCatalog.Lifts.Count)
                    sideM = SkiLiftDayRules.LineSideM(SkiCatalog.Lifts[ti].Id);
            }
            TerrainHeightData heights = m_Terrain.GetHeightData();
            // the load gate (SkiRiderSystem.Gate.cs): the riders at it keep their places (their skate writes their pose); the head of
            // the rest moves up once it stood LineStandFrames, as many as the gate has free places; the others take the corral slots
            int gateSeats = GateSeatsAt(baseStation), gatePlaces = SkiLiftDayRules.GatePlaces(gateSeats);
            ulong gateTaken = 0UL;
            for (int i = 0; i < m_DayScratch.Count; i++)
            {
                Rider r = m_DayScratch[i];
                if (r.GateAt != 0u && r.GatePlace >= 0 && r.GatePlace < gatePlaces && (gateTaken & (1UL << r.GatePlace)) == 0UL)
                    gateTaken = SkiCustodyRules.Take(gateTaken, r.GatePlace);
                else
                {
                    r.GateAt = 0u;
                    r.GatePlace = -1;
                }
            }
            // the back row steps up to a free front place (the front row boarded)
            for (int i = 0; i < m_DayScratch.Count; i++)
            {
                Rider r = m_DayScratch[i];
                int up = r.GateAt != 0u && SkiLiftDayRules.AtOrAfter(now, r.GateAt) ? SkiLiftDayRules.GateStepUp(r.GatePlace, gateSeats) : -1;
                if (up < 0 || (gateTaken & (1UL << up)) != 0UL || !RiderLive(r))
                    continue;
                gateTaken = (gateTaken & ~(1UL << r.GatePlace)) | (1UL << up);
                StartShuffle(r, a, pose, up, gateSeats, now, ref heights);
            }
            int gateFree = gatePlaces - math.countbits(gateTaken), rank = 0, slot = 0;
            uint relayAt = 0u;
            for (int i = 0; i < m_DayScratch.Count; i++)
            {
                Rider r = m_DayScratch[i];
                if (!RiderLive(r))
                    continue;
                if (r.GateAt != 0u)
                {
                    Show(r);   // at the gate or on its way there
                    continue;
                }
                if (gateFree > 0 && !r.HomeWait && SkiLiftDayRules.ToGate(r.LaidOutAt, now, rank, gateFree))
                {
                    int place = SkiCustodyRules.FreeSeat(gateTaken, gatePlaces);
                    if (place >= 0)
                    {
                        gateTaken = SkiCustodyRules.Take(gateTaken, place);
                        gateFree--;
                        StartShuffle(r, a, pose, place, gateSeats, now, ref heights);
                        if (em.HasComponent<RidePassengerAnimation>(r.Body))
                            em.SetComponentData(r.Body, new RidePassengerAnimation { m_Activity = (byte)ActivityType.Standing });
                        Show(r);
                        continue;
                    }
                }
                rank++;
                if (slot >= SkiLiftDayRules.VisibleSlots)
                {
                    Hide(r);
                    // not seen: a chair rider's stand starts when a slot draws it; a tram's hidden line stands in its hall (it boards
                    // after its stand, as the drawn ones)
                    r.LaidOutAt = gateSeats > 0 ? 0u : (r.LaidOutAt != 0u ? r.LaidOutAt : now);
                    slot++;
                    continue;
                }
                if (r.LaidOutAt == 0u)
                    r.LaidOutAt = now;
                uint standEnd = r.LaidOutAt + SkiLiftDayRules.LineStandFrames;
                if (gateSeats > 0 && !SkiLiftDayRules.AtOrAfter(now, standEnd) && (relayAt == 0u || SkiLiftDayRules.AtOrAfter(relayAt, standEnd)))
                    relayAt = standEnd;   // the line pass lays this line out again when its next stand ends
                float2 xz = SkiLiftDayRules.CorralSlot(slot++, sideM, out float2 face);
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
            a.RelayAt = relayAt;
        }

        // ================================================================ top, leave, reroute

        /// <summary>The lift's ski area is closed for the season (SkiLiftChargeSystem.IsSeasonClosedAt, the tram included): no ski
        /// carrier at its top, no gear on its riders. Before its season is known, the calendar (RiderGearRules.SeasonClosed). Main thread.</summary>
        internal bool SeasonClosedAt(in RideLoop loop) =>
            RiderGearRules.SeasonClosed(m_Charge != null && m_Charge.IsSeasonKnownStation(loop.Base),
                                        m_Charge != null && m_Charge.IsSeasonClosedAt(loop.Base, loop.Top), OpenSeasonNow(loop.Base));

        /// <summary><paramref name="station"/> belongs to a lift closed for the season (SkiLiftChargeSystem.IsSeasonClosedStation; before
        /// its season is known, the calendar: RiderGearRules.SeasonClosed): SkiCarrierSystem gives its walkers no skis, and the outfits stay
        /// street clothes. Main thread.</summary>
        internal bool SeasonClosedStation(Entity station) =>
            RiderGearRules.SeasonClosed(m_Charge != null && m_Charge.IsSeasonKnownStation(station),
                                        m_Charge != null && m_Charge.IsSeasonClosedStation(station), OpenSeasonNow(station));

        /// <summary>The open season of the station's ski area by its dates (SkiSeasonSystem); the automatic dates while its area is not
        /// known; true without that system.</summary>
        private bool OpenSeasonNow(Entity station)
        {
            if (m_Seasons == null)
                m_Seasons = World.GetExistingSystemManaged<SkiSeasonSystem>();
            return m_Seasons == null || m_Seasons.IsOpen(m_Charge != null ? m_Charge.AreaOfStation(station) : Entity.Null);
        }

        /// <summary>The lap bookkeeping at the top, before any ski carrier (SkiPaceRules.AtTop): the run estimated at the skier's own
        /// level, as it would be seen (SkiPaceRules.VisibleRunFrames); a last run that starts before the deadline may end half an hour past it.</summary>
        private TopExit DayExitAtTop(in RideLoop loop, Rider r) =>
            SkiPaceRules.AtTop(m_Simulation.frameIndex, r.Deadline, SkiPaceRules.VisibleRunFrames(LengthOf(loop), TierOfCitizen(r.Citizen)),
                               LodgeStands(r.Lodge));   // the last run after the last chair is skied where it can be seen

        /// <summary>A day rider whose day ends at this top skis down once more, where it can be seen, and goes home from the run's end
        /// (RideDownRules.SkisLastRun). Asked once per rider at the unload.</summary>
        private bool LastRun(in RideLoop loop, Rider r) =>
            RideDownRules.SkisLastRun(SkiPaceRules.LastRunFits(m_Simulation.frameIndex, LiftDeadlineAt(loop.Base, r.Deadline),
                                                               SkiPaceRules.VisibleRunFrames(LengthOf(loop), TierOfCitizen(r.Citizen)), LodgeStands(r.Lodge)),
                                      PartyOfRider(r.Body) == null, RidesDown(loop), OpenWayAt(loop));

        /// <summary>A day rider at the top that no ski carrier took: <paramref name="exit"/> (DayExitAtTop) is a lap (hidden on its lift's
        /// line anchor for the run down) or the way home. False when the line anchor cannot be made (the caller releases at the top as the rider system).</summary>
        private bool DayAtTop(in RideLoop loop, Rider r, TopExit exit)
        {
            uint now = m_Simulation.frameIndex;
            Anchor line = AnchorAt(loop.Base, SkiCustodyRules.KindLineAnchor);
            if (line == null)
                return false;
            uint run = SkiPaceRules.HiddenRunFrames(LengthOf(loop), TierOfCitizen(r.Citizen));   // nobody sees it: the game clock
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            r.State = CustodyState.Line;
            r.Host = loop.Base;
            r.HeldSince = now;
            Hide(r);
            if (exit == TopExit.Lap)
            {
                r.ReadyAt = r.RunDownTo = now + run;
                m_Laps++;
            }
            else
            {
                r.Leaving = true;
                // the way home after closing is capped (HomeReadyAt), so the lift empties within the closing's grace
                r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, run + SkiLiftDayRules.WalkFrames(DistanceTo(loop.Base, r.Lodge)), LiftDeadlineOf(r));
                m_Leaving++;
                // at the base after the hidden run down, the visible way home (TryPlannedHomeWalk); refused, the hidden way home as before
                PlanHomeWalk(r, SkiLiftDayRules.AtOrAfter(now + run, r.ReadyAt) ? r.ReadyAt : now + run, HomeExit.Top);
            }
            m_DirtyLines.Add(loop.Base);
            return true;
        }

        /// <summary>The way home from the line: hidden, released at the lodge after the walk. a rider standing visible in its own corral
        /// walks the way to its lodge door visibly when the route allows (TryHomeWalk, SkiRiderSystem.BootWalk.cs).</summary>
        private void StartLeaving(Rider r, uint now, Entity from)
        {
            bool standing = r.State == CustodyState.Line && !r.Leaving && from == r.Host && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt);
            r.WalkPlanned = false;
            r.WalkHome = false;
            if (standing && RideOnDown(r, from, true))
                return;   // from a mid station the way home is the lower lift
            r.Leaving = true;
            r.ReadyAt = SkiLiftDayRules.HomeReadyAt(now, SkiLiftDayRules.WalkFrames(DistanceTo(from, r.Lodge)), LiftDeadlineOf(r));
            if (standing && TryHomeWalk(r, now))
            {
                m_Leaving++;
                NoteExit(HomeExit.Line, true);
                return;   // on a walk carrier, out of the table
            }
            NoteExit(HomeExit.Line, false);
            if (!standing)
                NoteHomeNotStanding(r);   // counted, so the home walk's refusals add up (TryHomeWalk counts the rest)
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
        private void Reroute(Rider r, uint now) =>
            RerouteTo(r, RerouteTarget(r, r.Host, false), now);   // one lift per party (members at one station go together)

        private void RerouteTo(Rider r, Entity to, uint now)
        {
            Entity from = r.Host;
            if (ToLowerBase(r, from, to, now))
            {
                m_Rerouted++;
                return;   // from a mid station to the lift below: a ride down, not a walk
            }
            Anchor line = to != Entity.Null ? AnchorAt(to, SkiCustodyRules.KindLineAnchor) : null;
            if (line != null)
            {
                Hand(r, line.Entity, float3.zero, ActivityType.Standing);
                r.State = CustodyState.Line;
                r.Host = to;
                r.HeldSince = now;
                uint walk = SkiLiftDayRules.WalkFrames(DistanceTo(from, to));
                r.ReadyAt = now + walk;
                NoteReroute(r, from, to, walk, now);   // the party's hold runs from the arrival at the new line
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
        /// the player, its area open), other than <paramref name="except"/>. Null when none. 1.1: with no such lift, the
        /// nearest one that waits for a timed avalanche control opening (its line waits; better than the way home on a control morning).</summary>
        private Entity NearestOpenLift(Entity near, Entity except)
        {
            Entity open = NearestLift(near, except, false);
            return open != Entity.Null ? open : NearestLift(near, except, true);
        }

        // ================================================================ the entry spread (SkiLiftSpreadRules)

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
        private readonly Dictionary<Entity, int> m_EntryToday = new Dictionary<Entity, int>();   // base -> skiers taken into its line today
        private uint m_EntryDay = uint.MaxValue;
        private int m_EntrySpread;   // this load: skiers sent to a lodge's lift other than its nearest

        /// <summary>Bumped when a lodge-fed base is seen for the first time this load (SkiCarrierSystem's "Skiers
        /// [lifts]").</summary>
        internal int LodgeFeedRevision { get; private set; }

        /// <summary>A lodge fed this base this load (one of its entry lifts).</summary>
        internal bool LodgeFeeds(Entity baseStation) => m_LodgeFedBases.Contains(baseStation);

        /// <summary>Skiers a lodge sent into this base's line on a game day (a SkiLiftSpreadRules.DayStamp): today or the day before, so
        /// the day-ended line still reads the day that ended after the next day's first entry rolled the count.</summary>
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

        /// <summary>This load's skiers sent to a lodge's lift other than its nearest.</summary>
        internal int EntrySpreadCount => m_EntrySpread;

        private void ForgetEntry()
        {
            m_EntrySets.Clear();
            m_EntryPoolUsed = 0;
            m_EntryLine.Clear();
            m_LodgeFedBases.Clear();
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
                if (d > SkiLiftDayRules.LiftReachM || !SkiLiftSpreadRules.FeedsEntry(d, dn, IsTramBase(b)))
                    continue;   // a tram feeds from farther (TramReachM): guests walk across the base to it
                set.Bases.Add(b);
                set.Extra.Add(math.max(0f, d - dn));
                if (m_LodgeFedBases.Add(b))
                    LodgeFeedRevision++;
            }
            return set;
        }

        /// <summary>The base station of a lift that carries sightseers now (RunsForSights).</summary>
        private bool IsTramBase(Entity baseStation) => m_BaseLoop.TryGetValue(baseStation, out int l) && RunsForSights(m_Loops[l]);

        /// <summary>A lift that sells rides and needs no open trail: a tram, and off-season a gondola with a mid station that has guests
        /// (SkiLiftChargeSystem.CarriesSights).</summary>
        internal bool RunsForSights(in RideLoop loop) => loop.Shuttle || (m_Charge != null && m_Charge.CarriesSights(loop.Base, loop.Top));

        /// <summary>Moves whenever RunsForSights may answer otherwise.</summary>
        internal int SightsRevision => m_Charge?.SightsRevision ?? 0;

        /// <summary>The line wait (s) at a base for the entry pick: its line now (LineCountAt, once per pass) plus this pass's picks.</summary>
        private float EntryWaitS(Entity baseStation)
        {
            if (!m_EntryLine.TryGetValue(baseStation, out int n))
                m_EntryLine[baseStation] = n = LineCountAt(baseStation);
            // At the lift's live ride pitch (SkiRiderSystem.Pitch.cs); an unknown lift keeps the old defaults
            return m_BaseLoop.TryGetValue(baseStation, out int l) ? LineWaitAtS(m_Loops[l], n)
                                                                    : LiftPitchRules.LineWaitS(n, null, 0.0, 0.0);
        }

        /// <summary>The lift this arrival walks to: one seeded draw over the lodge's entry set by SkiLiftSpreadRules.EntryWeight (the extra
        /// walk and the line). <paramref name="nearest"/> when the set holds only it. Counts the pick in the pass's line memo.</summary>
        private Entity EntryLift(Entity lodge, Entity nearest, uint skierHash, uint now)
        {
            if (nearest == Entity.Null || !Live(lodge) || !EntityManager.HasComponent<Transform>(lodge))
                return nearest;
            EntrySet set = EntrySetOf(lodge, nearest);
            if (set.Bases.Count < 2)
                return nearest;
            m_EntryWeights.Clear();
            for (int i = 0; i < set.Bases.Count; i++)
                m_EntryWeights.Add(SkiLiftSpreadRules.EntryWeight(set.Extra[i], EntryWaitS(set.Bases[i]), IsTramBase(set.Bases[i])));
            int k = SkiLiftSpreadRules.Pick(m_EntryWeights, m_EntryWeights.Count, SkiAbilityRules.PickSeed(skierHash, now, SaltEntry));
            Entity pick = k >= 0 ? set.Bases[k] : nearest;
            m_EntryLine[pick] = (m_EntryLine.TryGetValue(pick, out int n) ? n : 0) + 1;
            return pick;
        }

        /// <summary>An arrival taken into a base's line (the day's entries per lift; a spread when it is not the lodge's
        /// nearest).</summary>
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

        /// <summary>The skier's level (SkiCarrierRules.Tier*) by the ability rules, as the ski carrier reads it at a top handoff: the start
        /// from the hash, the age group and the origin, plus a resident's lesson progress (SkiAbility). Blue for no citizen. A few component
        /// reads, main thread.</summary>
        internal byte TierOfCitizen(Entity citizen)
        {
            EntityManager em = EntityManager;
            if (citizen == Entity.Null || !em.Exists(citizen) || !em.TryGetComponent(citizen, out Citizen c))
                return SkiCarrierRules.TierBlue;
            bool tourist = (c.m_State & CitizenFlags.Tourist) != 0;
            int progress = 0;
            bool local = false;
            if (em.TryGetComponent(citizen, out SkiAbility a))
            {
                progress = a.m_Skill;
                local = a.Local;
            }
            uint hash = SkiCarrierRules.SkierHash(c.m_PseudoRandom, c.m_BirthDay);
            return SkiAbilityRules.TierOf(SkiAbilityRules.SkillOf(hash, (byte)c.GetAge(), SkiAbilityRules.OriginOf(tourist, local), progress));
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

        // The pass runs under a frame budget (SkiLiftDayRules.InterceptBudgetMs, InterceptGoesOn): before each take it checks the
        // frame's time and the last measured cost of that kind of take, and past the budget it stops and goes on in the next frame from the
        // same walker. The walkers are the pass's snapshot (the claimed citizens and the outing rows at its start), in the same order as
        // one frame took them; each is judged by the same rules when its turn comes. A new pass starts only when the last one ended. The
        // take itself writes less: Board moves a walker in two archetype changes, not nine.
        private readonly List<Entity> m_PassClaims = new List<Entity>(256);
        private readonly List<OutingMeetingRow> m_PassRows = new List<OutingMeetingRow>(64);
        private int m_PassNextClaim, m_PassNextRow, m_PassTaken, m_PassOutingsBefore, m_PassFrames;
        private bool m_PassOpen, m_PassClaimsLogged;

        // the last measured take of each kind (NaN: none yet). Kept across loads: the system lives as long as the process, and so do the
        // entity archetypes a first take makes
        private double m_SoloTakeMs = double.NaN, m_GroupTakeMs = double.NaN;

        /// <summary>The arrival intercept: at a pass frame (every InterceptEvery) a new pass starts when none is under way; in any frame
        /// the pass under way goes on.</summary>
        private void Intercept(bool passFrame)
        {
            if (m_Time == null)
                return;
            uint now = m_Simulation.frameIndex;
            if (passFrame)
                OutingTick(now);   // the outing day measure rolls and the release watch runs at any hour (SkiRiderSystem.Outings.cs)
            if (m_SkiDays == null || m_BaseLoop.Count == 0)
            {
                m_PassOpen = false;
                return;
            }
            if (!IntakeHours())
            {
                m_PassOpen = false;   // the rest of a pass under way waits for no one after the hours
                return;
            }
            if (!m_PassOpen && (!passFrame || !BeginInterceptPass(now)))
                return;
            RunInterceptPass(now);
        }

        /// <summary>The hours guests are taken in: the first claims to the latest closing.</summary>
        private bool IntakeHours()
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            return hour >= SkiDayRules.ClaimStartHour && hour < SkiDayRules.NightCloseHour;
        }

        /// <summary>The pass's start: the claimed citizens and the outing rows heading to our lodges as they are now (the snapshot the pass
        /// works through), the per-pass memos cleared. False when nobody is claimed and no outing heads here.</summary>
        private bool BeginInterceptPass(uint now)
        {
            if (!m_Claimed.IsCreated)
                m_Claimed = new NativeParallelHashSet<Entity>(256, Allocator.Persistent);
            bool claims = m_SkiDays.CopyClaimedCitizens(m_Claimed) > 0;
            bool outings = OutingScanDue();   // any sightseeing outing on its way to one of our lodges (a cheap query check)
            if (!claims && !outings)
                return false;
            s_Warm.Note("intercept pass");
            m_LodgeLift.Clear();
            m_DoorPoints.Clear();
            m_OutingLodgeMemo.Clear();   // per pass (IsOutingLodge, OutingTurnedAway)
            m_OutingAttractionMemo.Clear();   // per pass (IsAttractionTarget)
            m_OutingPriceMemo.Clear();
            BeginEntryPass();
            m_GroupPass.Clear();
            m_OutingPassOn = SkiResortMod.Settings.SkiResortSettings.SightseeingSkiOn;   // read once per pass (ClassifyGroup's outing members)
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

        /// <summary>The last measured cost of a take of that kind (ms; NaN: never measured in this process).</summary>
        private double TakeEstimate(bool group) => group ? m_GroupTakeMs : m_SoloTakeMs;

        /// <summary>A take's cost, kept for the next estimate of its kind and summed into the frame's [cost] probe.</summary>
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

        /// <summary>The pass under way in this frame: the claimed walkers from the cursor on, then the outing rows, until the end or the
        /// frame's budget (SkiLiftDayRules.InterceptGoesOn; the frame's first step always runs).</summary>
        private void RunInterceptPass(uint now)
        {
            long t0 = TakeBudgetStart(out bool moved);   // what the door pass left of this frame's budget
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
                    if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiFrameCost.Ms(t0), 0.0))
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
                        if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiFrameCost.Ms(t0), TakeEstimate(true)))
                        {
                            CarryPass();
                            return;
                        }
                        // a family that passes every intercept rule is dissolved and taken as a party; any other group walks on to the
                        // lodge as vanilla does (custody never holds a group member, SkiRiderSystem.Group.cs)
                        long g0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        int before = taken;
                        m_PassNextClaim++;
                        moved = true;
                        InterceptGroup(creature, target.m_Target, now, ref taken);   // once per group and pass (SkiRiderSystem.Party.cs)
                        if (taken > before)
                            NoteTake(true, SkiFrameCost.Ms(g0));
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
                    if (WatchToDoor(creature, citizen, lodge, at, toLodge, DayDeadline(leisure.m_LastPossibleFrame), false, false, now))
                    {
                        m_PassNextClaim++;
                        moved = true;   // it walks on to the door (SkiRiderSystem.Door.cs)
                        continue;
                    }
                    if (!SkiLiftDayRules.InterceptGoesOn(moved, SkiFrameCost.Ms(t0), TakeEstimate(false)))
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
                        NoteTake(false, SkiFrameCost.Ms(s0));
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

        /// <summary>The frame's budget is spent: the pass goes on in the next frame.</summary>
        private void CarryPass()
        {
            SkiWaitProbe.InterceptCarried = 1;
        }

        /// <summary>The pass ended: the first outing line, written here with the frames the pass took.</summary>
        private void EndPass(uint now)
        {
            m_PassOpen = false;
            if (m_PassOutingsBefore == 0 && m_OutingIntercepted > 0)
                LogAfterFrame($"Riders [outings]: first sightseeing tourists taken into the lift lines ({m_OutingIntercepted} this pass, over {m_PassFrames} frame(s)) at frame {now}");
        }

        /// <summary>The solo intercept of a walker <paramref name="toLodge"/> meters from its lodge (inside InterceptRadiusM): to the
        /// lodge's entry lift's line as a day rider with <paramref name="deadline"/>, hidden while it walks there. A claimed ski day and a
        /// sightseeing tourist (<paramref name="outing"/>) take the same way. OutingSkip.None = taken; else the reason it walks
        /// on.</summary>
        private OutingSkip TakeSolo(Entity creature, Entity citizen, Entity lodge, float3 at, float toLodge, uint deadline, bool outing, uint now)
        {
            try
            {
                FaultAt("intake");
                return TakeSoloNow(creature, citizen, lodge, at, toLodge, deadline, outing, now);
            }
            catch (Exception e)
            {
                if (!PutOut(creature, "intake", e))
                    throw;
                return OutingSkip.Other;
            }
        }

        private OutingSkip TakeSoloNow(Entity creature, Entity citizen, Entity lodge, float3 at, float toLodge, uint deadline, bool outing, uint now)
        {
            EntityManager em = EntityManager;
            Entity nearest = EntryLiftOf(lodge, citizen);
            if (!SkiLiftDayRules.Intercept(toLodge, nearest != Entity.Null, true, now, deadline))
                return SkiOutingRules.SoloSkip(true, nearest != Entity.Null, false, true, false);
            // the lodge feeds its nearest lift and the open lifts a short walk farther (SkiLiftSpreadRules.EntryWeight)
            Entity lift = EntryLift(lodge, nearest, CitizenHash(citizen), now);
            // On long lifts: no walk to a line where the rider could not board in time (MayBoard: by the deadline, the ride ending
            // within deadline + grace; vanilla keeps the visit). a farther entry lift that fails it falls back to the nearest.
            // Never in the line before the intake hour (08:30): an early guest waits inside the lodge (IntakeReadyAt)
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            uint walk = EntryWalkFrames(lodge, lift, SkiLiftDayRules.WalkFrames(math.distance(at.xz, LoadPointOf(lift).xz)));
            if (lift != nearest && !SkiLiftDayRules.MayBoard(SkiLiftDayRules.IntakeReadyAt(now, walk, hour), deadline, RideFramesAt(lift)))
            {
                lift = nearest;
                walk = EntryWalkFrames(lodge, lift, SkiLiftDayRules.WalkFrames(math.distance(at.xz, LoadPointOf(lift).xz)));
            }
            uint readyAt = SkiLiftDayRules.IntakeReadyAt(now, walk, hour);
            if (outing)
            {
                // taken in before the first chair: a start spread over the morning, the stay from then (SkiOutingRules.StartAt)
                readyAt = OutingStartAt(citizen, readyAt);
                deadline = OutingDeadline(citizen, lodge, readyAt);
            }
            if (!SkiLiftDayRules.MayBoard(readyAt, deadline, RideFramesAt(lift)))
                return SkiOutingRules.SoloSkip(true, true, true, false, false);
            Anchor a = AnchorAt(lift, SkiCustodyRules.KindLineAnchor);
            if (a == null || !CanSeat(creature))
                return SkiOutingRules.SoloSkip(true, true, true, true, false);
            var r = new Rider
            {
                Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = lift, HeldSince = now, Day = true,
                Deadline = deadline,
                ReadyAt = readyAt,
                Outing = outing,
            };
            if (!m_GroupGuard && InWalkingGroup(em, creature))
                LogGroupIntercept(creature, a.Entity);
            Board(r, a.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            PlanBootWalk(r, lodge, now, r.ReadyAt - now, -1, false);   // the visible part of the walk (SkiRiderSystem.BootWalk.cs)
            m_DirtyLines.Add(lift);
            m_Intercepted++;
            BookGuest(citizen, lodge, lift);
            if (outing)
                NoteOutingTaken(citizen, false);
            NoteEntry(lift, nearest);
            CensusSolo(creature);
            return OutingSkip.None;
        }

        /// <summary>Adoption at load (the rider system's rebuild): a rider whose citizen's Leisure aims at its lodge is a day skier again; its deadline
        /// is the Leisure's; else one whose outing meeting still heads to its lodge is an outing skier again (AdoptsOuting, a fresh stay);
        /// a hidden rider stays hidden until the next line pass lays it out (claims are memory-only: the guest counter's first scan after
        /// the load takes these riders as its baseline, so nobody pays twice).</summary>
        private void AdoptDay(Rider r)
        {
            EntityManager em = EntityManager;
            if (r.Citizen == Entity.Null || !em.Exists(r.Citizen) || r.Lodge == Entity.Null)
                return;
            if (em.TryGetComponent(r.Citizen, out Leisure l) && l.m_TargetAgent == r.Lodge)
            {
                r.Day = true;
                r.Deadline = DayDeadline(l.m_LastPossibleFrame);
                m_CardBook.Adopt(EntryDayNow(), r.Citizen, r.Lodge);
                return;
            }
            // a sightseeing tourist whose outing still heads to its lodge, or that arrived there (nothing saved: the meeting or its
            // building tells), a fresh stay from now that never passes the area's closing (SkiOutingRules.Deadline)
            if (!AdoptsOuting(r.Citizen, r.Lodge))
                return;
            r.Day = true;
            r.Outing = true;
            r.Deadline = OutingDeadline(r.Citizen, r.Lodge);
            NoteOutingAdopted(r.Citizen);   // and taken today (never taken again at the door that day)
            m_CardBook.Adopt(EntryDayNow(), r.Citizen, r.Lodge);
        }

        /// <summary>A day note (CarrierDay) back on a rider: its day, lodge, deadline and outing.</summary>
        private static void TakeDayNote(Rider r, CarrierDay d)
        {
            r.Day = true;
            r.Lodge = d.Lodge;
            r.Deadline = d.Deadline;
            r.Outing = d.Outing;
        }

        /// <summary>SkiLiftDayRules.DayDeadline at the current frame: the Leisure deadline, never past today's 22:00 closing.</summary>
        private uint DayDeadline(uint leisureDeadline)
        {
            uint now = m_Simulation.frameIndex;
            if (m_Time == null)
                m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            bool inHours = SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, true, out uint closing, DaylightSystem.DayClose);
            return SkiLiftDayRules.DayDeadline(leisureDeadline, inHours, closing, now);
        }

        private readonly Dictionary<Entity, uint?> m_LiftClosing = new Dictionary<Entity, uint?>();   // base station -> LiftClosingAt, one frame
        private uint m_LiftClosingFrame = uint.MaxValue;

        /// <summary>The deadline this rider boards by at the lift of its line (SkiLiftDayRules.LiftDeadline). Its way home is capped by it too
        /// (HomeReadyAt): after the lifts closed nobody stays in custody for a later deadline of its own.</summary>
        private uint LiftDeadlineOf(Rider r) => LiftDeadlineAt(r.Host, r.Deadline);

        private uint LiftDeadlineAt(Entity baseStation, uint deadline)
        {
            uint now = m_Simulation.frameIndex;
            if (now != m_LiftClosingFrame)
            {
                m_LiftClosingFrame = now;
                m_LiftClosing.Clear();
            }
            if (!m_LiftClosing.TryGetValue(baseStation, out uint? closing))
                m_LiftClosing[baseStation] = closing = LiftClosingAt(baseStation, now);
            return closing.HasValue ? SkiLiftDayRules.LiftDeadline(deadline, closing.Value) : deadline;
        }

        /// <summary>A rerouted day guest reaches the line of <paramref name="to"/> while it may still board there. The walk is hidden and at a
        /// real walking pace: 1 km is over three game hours.</summary>
        private bool ReachesInTime(Rider r, Entity from, Entity to) =>
            !r.Day || SkiLiftDayRules.MayBoard(m_Simulation.frameIndex + SkiLiftDayRules.WalkFrames(DistanceTo(from, to)), LiftDeadlineAt(to, r.Deadline), RideFramesAt(to));

        /// <summary>Today's closing frame of the lift at this base station, by its area as the hub's "Last ride" reads it; the frame before
        /// <paramref name="now"/> outside the lift day. Null (no cap) for a lift in no area, and until the area's night run is known: after
        /// a load nobody is sent home for a night run that only waits for its score.</summary>
        private uint? LiftClosingAt(Entity baseStation, uint now)
        {
            m_Time ??= World.GetOrCreateSystemManaged<TimeSystem>();
            m_SkiDays ??= World.GetExistingSystemManaged<SkiDaySystem>();
            if (m_Charge == null || m_SkiDays == null || !TopOf(baseStation, out Entity top) ||
                !m_Charge.TryGetLift(baseStation, top, out SkiLiftChargeSystem.LiftCharge lift) || lift.Sign == Entity.Null ||
                !m_SkiDays.TryNightRunKnown(lift.Sign, out bool night) && !lift.NightElsewhere)
                return null;
            night |= lift.NightElsewhere;
            return SkiDayRules.TryClosingFrame(now, m_Time.normalizedTime, night, out uint closing, DaylightSystem.DayClose) ? closing : now - 1u;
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
                m_LineBacklog = true;   // a line pass ran out: its line is laid out again next frame
                return;
            }
            long v0 = System.Diagnostics.Stopwatch.GetTimestamp();
            em.AddComponent<Unspawned>(r.Body);
            em.AddComponent<BatchesUpdated>(r.Body);
            NoteVis(v0);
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
            long v0 = System.Diagnostics.Stopwatch.GetTimestamp();
            em.RemoveComponent<Unspawned>(r.Body);
            em.AddComponent<BatchesUpdated>(r.Body);
            NoteVis(v0);
        }

        /// <summary>One hide or show's structural writes for the [cost] spike line (SkiWaitProbe.Vis).</summary>
        private static void NoteVis(long v0)
        {
            double ms = SkiFrameCost.Ms(v0);
            if (SkiWaitProbe.Vis++ == 0)
                SkiWaitProbe.VisFirstMs = ms;
            SkiWaitProbe.VisMs += ms;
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

        /// <summary>RideFramesAt for the hub's "Last ride" line (the same ride the boarding rule reads). Main thread.</summary>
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
            if (!m_BaseLoop.TryGetValue(station, out int l))
                return TopLinePose(station, out pose);   // a gondola's top (SkiRiderSystem.Down.cs)
            if (!m_Loops[l].LoadKnown)
                return false;
            pose = PoseAt(m_Loops[l].LoadPoint, m_Loops[l].LoadDir);
            return true;
        }

        /// <summary>A load point on the terrain, facing the carriers' travel there.</summary>
        private Transform PoseAt(float3 p, float3 travel)
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            float3 dir = math.normalizesafe(new float3(travel.x, 0f, travel.z), new float3(0f, 0f, 1f));
            return new Transform(p, quaternion.LookRotationSafe(dir, math.up()));
        }

        private string DevDayJson() =>
            $"\"intercepted\":{m_Intercepted},\"boarded\":{m_Boarded},\"laps\":{m_Laps},\"leaving\":{m_Leaving},\"leftDay\":{m_LeftDay}," +
            $"\"visitsEnded\":{m_VisitsEnded},\"rerouted\":{m_Rerouted},\"waitToLift\":{m_WaitToLift},\"waitToLunch\":{m_WaitToLunch},\"waitHome\":{m_WaitHome},\"lateRideRefused\":{m_LateRideRefused}," +
            $"\"closeApplied\":{m_CloseApplied},\"openApplied\":{m_OpenApplied}," +
            $"\"dayRiders\":{CountDay()},\"skiLaps\":{m_SkiLaps},\"lastRuns\":{m_LastRuns},\"skiing\":{m_OnCarrier.Count},\"skiHome\":{m_SkiHome},\"groupSkipped\":{m_GroupSkipped}," +
            $"\"groupReleased\":{m_GroupReleased},\"disembarkHealed\":{m_DisembarkHealed},\"custodyBreaches\":{m_AssertBreaches}," +
            BootWalkJson() + DoorJson() + CensusJson() + PartyJson() + LunchJson() + OutingJson();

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
