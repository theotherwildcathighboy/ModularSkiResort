// Ski days on game 1.7: the lunch share (1.0.5 capacity round, DECISIONS 704, CAPACITY-1.0.5.md section 10.1).
// Lodges now carry a real capacity, their lunch seats (ResortParkRulesSystem: VisitLocationData = LodgeDef.Seats). In the simulation a
// claimed skier sits in the lodge all day (CurrentBuilding = the lodge, an entry in its LocationVisitor buffer: CitizenTravelPurposeSystem
// ArriveJob.SetPresentVisitor, 1.7.0f1). Really most of them are on the hill. So each pass this system keeps a stable share
// (SkiCatalog.LunchSeatRatio, about 28 %) of the claimed skiers present in a lodge's LocationVisitor buffer and removes the rest. Stable =
// SkiDayRules.LunchKeep, a hash of the citizen entity: the same skiers stay listed pass after pass. A removed skier is never re-added
// (vanilla adds only on arrival). Town visitors are never touched. Vanilla occupancy is then (town visitors + lunch skiers) / seats: the
// lodge panel reads like a real lodge, town seekers avoid a lodge busy at lunch (capacity penalty, 2x hard cap,
// CitizenPathfindSetup.cs:408-419), and our skiers do not crowd their own venue value (LeisureSystem.cs:754-763).
// Safety (1.7.0f1): the stay is matched by Leisure target == CurrentBuilding (LeisureSystem.cs:419-424), not by the buffer, so a removed
// skier still runs its stay. When it leaves, LocationVisitorSystem.ProcessVisitorLeftJob finds no entry and only disables CurrentVisit
// (LocationVisitorSystem.cs:41-55; no history entry). LocationVisitorMismatchSystem is [DebugWatchOnly]. ParkVisitorCounter was bumped
// on arrival. The buffer is saved: a save holds fewer entries, a vanilla type (no new data). After a load the claims are gone (memory only),
// so skiers present at the save count as town visitors until they leave.
// Own system and own job handle (not SkiDaySystem's chain), so vanilla readers of LocationVisitor never wait on the claim chain. SkiDaySystem
// hands over the claimed citizens and its lodge list after each completed pass (Refresh, main thread). The job writes only the buffers of our
// lodge entities.
// Lodge seats (1.1 T345b, contract 80, docs/research/1.1/T345-DESIGN.md): the same job also reads, per lodge, vanilla's own numbers for the
// hub's "Lodge seats" fold: the capacity (LeisureUtils.TryGetProviderCapacity, the call behind the info panel's Park visitors row), the people
// inside (the buffer length after the trim: our lodges carry no ride queue, so it is LeisureUtils.CountPresent) and the park visitor
// counter (ParkVisitorCounter, saved by the game). Fold keeps them per lodge with the fullest moment of the ledger day (SeatRules, memory
// only). Read-only lookups in the existing job: no new hook, no sync point, nothing saved.
// r9 (test slot 3 H): the job's count is the buffer at its pass, so the fold lagged the info panel by vanilla's arrivals and departures since
// (Grand 86 vs 84, paused). While paused, FreshenWhilePaused reads each lodge with the panel's own call (LeisureUtils.GetProviderVisitors)
// and the skiers as the job counts them. It never raises the fullest moment (only a job pass does). DevRead (bridge op lodgeSeats) gives
// the numbers' age: frames since they were read, and since the hub fold last copied them.
// The lunch break (1.1 T351a, docs/research/1.1/T351-DESIGN.md section 5.1): this job is the ONLY writer of our lodges' LocationVisitor
// buffers (gate LUNCHWRITE in tools/check-custody.js). Two more inputs from SkiRiderSystem.CopyLunching: the lunching map (citizen -> lodge
// and stay: the custody skiers on a lodge's hidden lunch seat after their walk in) and the ended map (citizen -> lodge: lunches that just
// ended, or adopted from a save; lodge Null: the custody sweep, every custody rider off a lunch seat).
// One rule per entry, LunchBufferRule.Classify (pure, ResortBatch LB-1..LB-8), the critique M2 rule:
//   - a lunch skier here is kept (on only);
//   - the mod's own entry is removed in both modes (LunchBufferRule.Ours: added this load, handed over as ended or adopted, or a custody
//     rider with no CurrentBuilding: a lunch that ended in the last job interval before a save, fix check item 3), counted as Ended;
//   - a foreign entry goes only by vanilla's own rule and only while on: its citizen is gone, or it is inside another building (Stale).
//     An entry with no CurrentBuilding stays (vanilla's load cleanup keeps it too);
//   - a claimed skier is kept while its lunch clock says "at lunch" (SkiLunchRules.ClockAtLunch, the custody draw) when on, by the 1.0.5
//     flat share when off; a town visitor is kept. Off, every foreign entry gets exactly the 1.0.5 rule (LB-3, LB-8).
// Then the adds (on only): each lunch skier of the lodge not listed is added once per stay with vanilla's ParkVisitorCounter bump (owner
// call 5). The add-backs (on, and once in the first off pass after an on pass: LunchBufferRule.AddsBack): a claimed skier inside that its
// rule keeps is listed again while the lodge has a free seat (no bump). Off all along, nothing is added: off is the 1.0.5 job. A mod-made
// entry is removed by the mod: vanilla removes only entries of the citizen's CurrentBuilding (PIPELINE). The sweep lodges: a lodge that left the hand-over with a lunch entry still listed,
// and every lodge with a lunch seat (adopted from a save too), stay in the job; it runs for them even before (or without) a hand-over,
// so a save's lunch entries go at the first pass after the load. Nothing saved.
// Logs: ARMED once per load (with the mode); a mode line when the lunch break is switched; "SkiDays [lunch] first pass" once per load;
// "SkiDays [lunch] day N" per game day with Diagnostics on.

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Citizen = Game.Citizens.Citizen;
using CurrentBuilding = Game.Citizens.CurrentBuilding;
using LeisureUtils = Game.Citizens.LeisureUtils;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDayLunchShareSystem : GameSystemBase
    {
        private TimeSystem m_TimeSystem;
        private BufferLookup<LocationVisitor> m_VisitorLookup;
        private NativeParallelHashSet<Entity> m_Claimed;
        private NativeList<Entity> m_LodgeEntities;
        private NativeList<LunchStat> m_Stats;  // per lodge after the last job (LunchStat)
        private readonly List<int> m_Seats = new List<int>(8);
        private readonly List<string> m_Names = new List<string>(8);
        private JobHandle m_Handle;
        private bool m_InFlight, m_HasRefresh, m_ArmedLogged, m_FirstLogged, m_ErrorLogged;
        private int m_KeepPermille, m_EmptyRefreshes;

        // ---- the lunch break (T351a) ----
        private SkiRiderSystem m_Riders;
        private NativeParallelHashMap<Entity, LunchPresent> m_Lunching;   // citizen -> lodge and stay, copied before each schedule
        private NativeParallelHashMap<Entity, Entity> m_LunchEnded;       // citizen -> lodge: ended or adopted lunches (the mod's entries to remove)
        private NativeParallelHashMap<Entity, LunchPresent> m_AddedStay;  // citizen -> lodge and the stay it was added for, kept until the entry is gone (job-owned)
        private ComponentLookup<CurrentBuilding> m_CurrentBuildingLookup;
        private ComponentLookup<Citizen> m_CitizenLookup;
        private int m_Handed, m_JobHanded;   // lodges of the hand-over; the job's list holds the sweep lodges after them
        private readonly HashSet<Entity> m_LunchTouched = new HashSet<Entity>();   // lodges with a lunch entry listed at the last pass
        private readonly HashSet<Entity> m_HandedSet = new HashSet<Entity>();
        private readonly List<Entity> m_SeatLodges = new List<Entity>(8);   // lodges with a lunch seat (SkiRiderSystem.CopyLunchSeatLodges)
        private readonly List<Entity> m_LinkLodges = new List<Entity>(8), m_NewLinkLodges = new List<Entity>(8);
        private readonly List<bool> m_LinkEligible = new List<bool>(8), m_NewLinkEligible = new List<bool>(8);
        private int m_ModeLogged = -1;   // the lunch break mode last logged (0 off, 1 on)
        private bool m_JobOn;            // the mode of the job in flight
        private int m_ClaimedCount;      // critique L8: the claimed citizens handed over (the day line)
        private long m_StaleThisLoad, m_LunchAddsThisLoad, m_EndedThisLoad;

        /// <summary>Moves when the lodge list handed over changed (a lodge, or its eligibility for lunch links).</summary>
        internal int LunchLodgeRevision { get; private set; }

        /// <summary>One lodge's buffer after a pass. Listed -1 = no buffer.</summary>
        internal struct LunchStat
        {
            public int Listed;     // the buffer length after the pass
            public int Lunch;      // lunch skiers listed (kept and added)
            public int Kept;       // claimed skiers kept: their lunch clock (on) or the 1.0.5 share (off); added back ones included
            public int Removed;    // claimed skiers removed (not at lunch)
            public int Stale;      // foreign entries removed by vanilla's own rule (citizen gone, or inside another building; on only)
            public int Ended;      // the mod's own entries removed (a lunch over: ended, adopted, or the switch off)
            public int Seen;       // claimed skiers seen in the buffer
            public int Added;      // lunch skiers added (one ParkVisitorCounter bump each)
            public int AddedBack;  // claimed skiers inside listed again at their clock lunch (no bump)
        }

        // ---- lodge seats (T345b) ----
        private SimulationSystem m_Simulation;
        private EntityQuery m_TimeDataQuery;
        private ComponentLookup<PrefabRef> m_PrefabLookup;
        private BufferLookup<InstalledUpgrade> m_UpgradeLookup;
        private ComponentLookup<VisitLocationData> m_VisitLocationLookup;
        private ComponentLookup<AmusementRideData> m_RideDataLookup;
        private ComponentLookup<ParkVisitorCounter> m_CounterLookup;
        private NativeList<int4> m_SeatReads;   // per lodge after the last job: x seats (-1 = none), y visitors this month (-1 = no counter), z last month, w the counter's month
        private readonly Dictionary<Entity, SeatStat> m_Seat = new Dictionary<Entity, SeatStat>();
        private readonly List<Entity> m_SeatGone = new List<Entity>(4);
        private SeatDay m_SeatDay;
        private int m_FoldPass;
        private uint m_ScheduledFrame, m_SeatReadFrame, m_ShownReadFrame, m_ShownAt;   // r9: the frame the seat numbers were read (DevRead age)
        private bool m_SeatFresh, m_SeatRead, m_Shown;

        /// <summary>One lodge's seats at the last pass (the hub's `lodgeSeats` row). -1 = not known. Lunch (T351a): the lunch skiers listed
        /// at the last job pass (part of Skiers; not compared: the hub shows Skiers).</summary>
        internal struct SeatStat
        {
            public int Seats, Inside, Skiers, Fullest, FullestMin, PerMonth, Pass, Lunch;

            public bool SameAs(in SeatStat o) => Seats == o.Seats && Inside == o.Inside && Skiers == o.Skiers && Fullest == o.Fullest &&
                                                 FullestMin == o.FullestMin && PerMonth == o.PerMonth;
        }

        /// <summary>Moves when any lodge's seat numbers, the set of lodges listed or the ledger day's "since load" flag changed.</summary>
        internal int SeatRevision { get; private set; }

        /// <summary>The ledger day of the fullest-today peaks began before the load (those peaks are "since load").</summary>
        internal bool SeatsSinceLoad => m_SeatDay.SinceLoad;

        /// <summary>The seat numbers of a lodge at the last pass. False before its first pass (a lodge just built, a load, ski days blocked).</summary>
        internal bool TryGetSeat(Entity lodge, out SeatStat stat) => m_Seat.TryGetValue(lodge, out stat);

        /// <summary>T351a: a lodge's room for lunch (SkiLunchRules.HasRoom): its seats (vanilla's capacity) and the people inside that are not
        /// our lunch skiers, at the last pass. False before its first pass or with unknown seats: no lunch there.</summary>
        internal bool TryGetLunchRoom(Entity lodge, out int seats, out int others)
        {
            seats = others = 0;
            if (!m_Seat.TryGetValue(lodge, out SeatStat s) || s.Seats <= 0 || s.Inside < 0)
                return false;
            seats = s.Seats;
            others = math.max(0, s.Inside - s.Lunch);
            return true;
        }

        /// <summary>T351a: the lodges of the last hand-over and whether each may link for lunch (a known tier, not merged; depots are never
        /// handed over). Both lists are cleared first. Main thread.</summary>
        internal void CopyLunchLodges(List<Entity> lodges, List<bool> eligible)
        {
            lodges.Clear();
            eligible.Clear();
            lodges.AddRange(m_LinkLodges);
            eligible.AddRange(m_LinkEligible);
        }

        private uint m_FreshFrame = uint.MaxValue;
        private readonly List<Entity> m_FreshLodges = new List<Entity>(8);

        /// <summary>r9 (test slot 3 H: Grand 86 in the fold, 84 in the info panel, sim paused). The job's count is the buffer at its pass; vanilla
        /// adds arrivals and removes departures between passes, and the fold showed a pass up to two intervals before the pause. While the
        /// simulation is paused (SeatRules.ReadFresh) the hub calls this once per frame it observes the fold: once per paused frame it reads
        /// every listed lodge with vanilla's own call (LeisureUtils.GetProviderVisitors, the info panel's Visitors row,
        /// ParkVisitorsSection.OnProcess) and the skiers as the job counts them (T351a: the lunch skiers there, and the claimed skiers on their
        /// lunch clock; the 1.0.5 share when the lunch break is off), on the main thread. Paused, no job writes the buffers, so the read waits
        /// for nothing. Running: nothing (no sync point; the fold keeps the job's value). Nothing saved. True when it read now;
        /// <paramref name="moved"/> when a number moved (the hub then rebuilds the fold at once, not after its 60-frame limit).</summary>
        internal bool FreshenWhilePaused(out bool moved)
        {
            moved = false;
            if (m_Simulation == null || m_Seat.Count == 0 || !SeatRules.ReadFresh(m_Simulation.selectedSpeed))
            {
                m_FreshFrame = uint.MaxValue;
                return false;
            }
            uint frame = m_Simulation.frameIndex;
            if (frame == m_FreshFrame)
                return false;   // this paused frame is read already
            m_FreshFrame = frame;
            bool read = false;
            try
            {
                m_Handle.Complete();
                if (m_InFlight)
                    Fold();   // the last job's numbers first (its day tallies and peaks), then the buffer as it stands
                EntityManager em = EntityManager;
                bool on = m_JobOn;
                int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
                int minute = SkiResortDayRules.MinuteOf(m_TimeSystem.normalizedTime);
                m_FreshLodges.Clear();
                m_FreshLodges.AddRange(m_Seat.Keys);
                foreach (Entity lodge in m_FreshLodges)
                {
                    if (!em.Exists(lodge) || !em.HasComponent<PrefabRef>(lodge))
                        continue;
                    Entity prefab = em.GetComponentData<PrefabRef>(lodge).m_Prefab;
                    // main-thread ok: paused only (SeatRules.ReadFresh), no job writes LocationVisitor; the info panel makes the same call
                    LeisureUtils.GetProviderVisitors(em, lodge, prefab, 1f, out int inside, out _);
                    int skiers = 0;
                    if (em.HasBuffer<LocationVisitor>(lodge))
                    {
                        DynamicBuffer<LocationVisitor> buf = em.GetBuffer<LocationVisitor>(lodge, true);   // main-thread ok: paused only
                        for (int j = 0; j < buf.Length; j++)
                        {
                            Entity v = buf[j].m_Visitor;
                            if (on && m_Lunching.TryGetValue(v, out LunchPresent lp) && lp.Lodge == lodge)
                                skiers++;   // a lunch skier here
                            else if (m_Claimed.Contains(v) && (on ? SkiLunchRules.ClockAtLunch(v.Index, v.Version, day, minute)
                                                                  : SkiDayRules.LunchKeep(v.Index, v.Version, m_KeepPermille)))
                                skiers++;   // the job's "kept": a claimed arrival since the pass that it trims next is in inside, not here
                        }
                    }
                    SeatStat st = m_Seat[lodge];
                    if (SeatRules.Freshen(ref st.Inside, ref st.Skiers, inside, skiers))
                    {
                        m_Seat[lodge] = st;
                        moved = true;
                    }
                }
                m_SeatReadFrame = frame;
                m_SeatFresh = m_SeatRead = read = true;
                if (moved)
                    SeatRevision++;
            }
            catch (Exception e)
            {
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiDayLunchShareSystem)} EXCEPTION - paused seat read skipped (logged once per load): {e}");
                }
            }
            return read;
        }

        /// <summary>r9: the hub fold copied the seat numbers now (its rows were rebuilt). DevRead reports their age from here.</summary>
        internal void NoteShown()
        {
            m_Shown = m_SeatRead;
            m_ShownReadFrame = m_SeatReadFrame;
            m_ShownAt = m_Simulation != null ? m_Simulation.frameIndex : 0u;
        }

        /// <summary>Dev read (bridge op lodgeSeats, r9 slot 3 H): per listed lodge the fold's numbers, and their age. seatAgeFrames: sim frames
        /// since this system read them (a job pass, or the paused read when fresh). shownAgeFrames: sim frames since the numbers the hub
        /// fold shows were read (-1 before the fold was built). Main thread, reads only this system's memory.</summary>
        internal string DevRead()
        {
            uint now = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            var sb = new StringBuilder(256);
            sb.Append("{\"frame\":").Append(now)
              .Append(",\"paused\":").Append(m_Simulation != null && SeatRules.ReadFresh(m_Simulation.selectedSpeed) ? "true" : "false")
              .Append(",\"fresh\":").Append(m_SeatFresh ? "true" : "false")
              .Append(",\"readFrame\":").Append(m_SeatRead ? (long)m_SeatReadFrame : -1L)
              .Append(",\"seatAgeFrames\":").Append(m_SeatRead ? (long)(int)(now - m_SeatReadFrame) : -1L)
              .Append(",\"shownAt\":").Append(m_Shown ? (long)m_ShownAt : -1L)
              .Append(",\"shownAgeFrames\":").Append(m_Shown ? (long)(int)(now - m_ShownReadFrame) : -1L)
              .Append(",\"revision\":").Append(SeatRevision)
              .Append(",\"lunchOn\":").Append(m_JobOn ? "true" : "false")
              .Append(",\"staleThisLoad\":").Append(m_StaleThisLoad)
              .Append(",\"lunchEndedThisLoad\":").Append(m_EndedThisLoad)
              .Append(",\"claimed\":").Append(m_ClaimedCount)
              .Append(",\"lunchAddsThisLoad\":").Append(m_LunchAddsThisLoad)
              .Append(",\"sweepLodges\":").Append(math.max(0, m_LodgeEntities.IsCreated ? m_LodgeEntities.Length - m_JobHanded : 0))
              .Append(",\"lodges\":[");
            bool first = true;
            foreach (KeyValuePair<Entity, SeatStat> pair in m_Seat)
            {
                SeatStat s = pair.Value;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"lodge\":").Append(pair.Key.Index).Append(",\"seats\":").Append(s.Seats).Append(",\"inside\":").Append(s.Inside)
                  .Append(",\"skiers\":").Append(s.Skiers).Append(",\"lunch\":").Append(s.Lunch).Append(",\"fullest\":").Append(s.Fullest)
                  .Append(",\"fullestMin\":").Append(s.FullestMin).Append(",\"perMonth\":").Append(s.PerMonth).Append('}');
            }
            return sb.Append("]}").ToString();
        }

        private sealed class LodgeDay
        {
            public string Name;
            public int Seats, Passes, PeakLength, PeakKept, PeakTown, PeakClaimedSeen, PeakLunch;
            public long SumLength, SumKept, SumTown, Removed, Stale, Lunches, AddedBack, Ended;
            public int OverFull;                // passes with occupancy (length / seats) above 1.0
        }
        private readonly Dictionary<Entity, LodgeDay> m_Day = new Dictionary<Entity, LodgeDay>();
        private int m_DayKey = int.MinValue;
        private long m_RemovedThisLoad;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 64;   // SkiDaySystem's pass interval (its refresh cadence)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_VisitorLookup = GetBufferLookup<LocationVisitor>(false);
            m_Claimed = new NativeParallelHashSet<Entity>(256, Allocator.Persistent);
            m_LodgeEntities = new NativeList<Entity>(16, Allocator.Persistent);
            m_Stats = new NativeList<LunchStat>(16, Allocator.Persistent);
            m_SeatReads = new NativeList<int4>(16, Allocator.Persistent);
            m_Lunching = new NativeParallelHashMap<Entity, LunchPresent>(64, Allocator.Persistent);
            m_AddedStay = new NativeParallelHashMap<Entity, LunchPresent>(64, Allocator.Persistent);
            m_LunchEnded = new NativeParallelHashMap<Entity, Entity>(64, Allocator.Persistent);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_TimeDataQuery = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
            m_PrefabLookup = GetComponentLookup<PrefabRef>(true);
            m_UpgradeLookup = GetBufferLookup<InstalledUpgrade>(true);
            m_VisitLocationLookup = GetComponentLookup<VisitLocationData>(true);
            m_RideDataLookup = GetComponentLookup<AmusementRideData>(true);
            m_CounterLookup = GetComponentLookup<ParkVisitorCounter>(false);   // T351a: a lunch arrival bumps it as vanilla's arrival does
            m_CurrentBuildingLookup = GetComponentLookup<CurrentBuilding>(true);
            m_CitizenLookup = GetComponentLookup<Citizen>(true);
            m_KeepPermille = SkiDayRules.LunchKeepPermille(SkiCatalog.LunchSeatRatio);
            Mod.Log.Info($"{nameof(SkiDayLunchShareSystem)} created (1.0.5: keeps {m_KeepPermille / 10.0:0.0} % of the claimed skiers in a lodge's " +
                         "LocationVisitor buffer, the lunch crowd; 1.1 T351a: the lunch break lists the skiers at lunch instead)");
        }

        protected override void OnDestroy()
        {
            m_Handle.Complete();
            if (m_Claimed.IsCreated) m_Claimed.Dispose();
            if (m_LodgeEntities.IsCreated) m_LodgeEntities.Dispose();
            if (m_Stats.IsCreated) m_Stats.Dispose();
            if (m_SeatReads.IsCreated) m_SeatReads.Dispose();
            if (m_Lunching.IsCreated) m_Lunching.Dispose();
            if (m_AddedStay.IsCreated) m_AddedStay.Dispose();
            if (m_LunchEnded.IsCreated) m_LunchEnded.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Handle.Complete();
            m_InFlight = m_HasRefresh = m_ArmedLogged = m_FirstLogged = false;
            m_Claimed.Clear();
            m_LodgeEntities.Clear();
            m_Stats.Clear();
            m_SeatReads.Clear();
            m_Seat.Clear();
            m_SeatDay = default;
            m_SeatFresh = m_SeatRead = m_Shown = false;
            SeatRevision++;
            m_Seats.Clear();
            m_Names.Clear();
            m_Day.Clear();
            m_DayKey = int.MinValue;
            m_RemovedThisLoad = 0;
            m_EmptyRefreshes = 0;
            m_Lunching.Clear();
            m_AddedStay.Clear();
            m_LunchEnded.Clear();
            m_Handed = m_JobHanded = 0;
            m_LunchTouched.Clear();
            m_LinkLodges.Clear();
            m_LinkEligible.Clear();
            LunchLodgeRevision++;
            m_ModeLogged = -1;
            m_JobOn = false;
            m_StaleThisLoad = m_LunchAddsThisLoad = m_EndedThisLoad = 0;
        }

        // ---- SkiDaySystem's hand-over (main thread, after its pass completed) ----

        /// <summary>Starts a hand-over: completes this system's job (scheduled at least one frame ago) and clears the inputs.</summary>
        internal void BeginRefresh()
        {
            m_Handle.Complete();
            if (m_InFlight)
                Fold();
            m_Claimed.Clear();
            m_LodgeEntities.Clear();
            m_Seats.Clear();
            m_Names.Clear();
            m_NewLinkLodges.Clear();
            m_NewLinkEligible.Clear();
        }

        /// <summary>A lodge (not a depot) with its seats (LodgeDef.Seats; 0 = unknown tier) and its catalog id for the day line.
        /// <paramref name="lunchEligible"/> (T351a): a known tier and not a merged building (T345 call 5), so it may link for lunch.</summary>
        internal void AddLodge(Entity lodge, int seats, string name, bool lunchEligible)
        {
            m_LodgeEntities.Add(lodge);
            m_Seats.Add(seats);
            m_Names.Add(name);
            m_NewLinkLodges.Add(lodge);
            m_NewLinkEligible.Add(lunchEligible);
        }

        /// <summary>A claimed citizen (on the way or on site).</summary>
        internal void AddClaimed(Entity citizen) => m_Claimed.Add(citizen);

        internal void EndRefresh()
        {
            m_HasRefresh = true;
            m_Handed = m_LodgeEntities.Length;
            bool same = m_NewLinkLodges.Count == m_LinkLodges.Count;
            for (int i = 0; same && i < m_LinkLodges.Count; i++)
                same = m_NewLinkLodges[i] == m_LinkLodges[i] && m_NewLinkEligible[i] == m_LinkEligible[i];
            if (same)
                return;
            m_LinkLodges.Clear();
            m_LinkLodges.AddRange(m_NewLinkLodges);
            m_LinkEligible.Clear();
            m_LinkEligible.AddRange(m_NewLinkEligible);
            LunchLodgeRevision++;
        }

        protected override void OnUpdate()
        {
            if (m_Riders == null)
                m_Riders = World.GetExistingSystemManaged<SkiRiderSystem>();
            m_SeatLodges.Clear();
            m_Riders?.CopyLunchSeatLodges(m_SeatLodges);
            if (!m_HasRefresh && m_SeatLodges.Count == 0 && m_LunchTouched.Count == 0)
                return;
            try
            {
                m_Handle.Complete();
                if (m_InFlight)
                    Fold();
                if (!m_HasRefresh)
                    m_Handed = 0;   // no hand-over yet (or ski days stopped): the sweep lodges only
                bool on = m_Riders != null && m_Riders.LunchOn;
                // ARMED waits for the first hand-over with lodges (SkiDaySystem's first passes come before its lodge list is built); a load
                // without any still logs it, with 0, after 64 empty hand-overs, so the line is never silent.
                if (!m_ArmedLogged && m_HasRefresh && (m_Handed > 0 || ++m_EmptyRefreshes >= 64))
                {
                    m_ArmedLogged = true;
                    m_ModeLogged = on ? 1 : 0;
                    int dev = m_Riders != null ? m_Riders.DevLunchMode : 0;
                    SkiLog.Armed("SkiDays [lunch]", $"SkiDays [lunch]: ARMED - {m_Handed} lodge(s); {ModeText(on)}{(dev != 0 ? $" (bridge mode {dev})" : "")}; the mod removes " +
                                 "its own lunch entries; in memory only");
                }
                else if (m_ArmedLogged && m_ModeLogged != (on ? 1 : 0))
                {
                    m_ModeLogged = on ? 1 : 0;
                    Mod.Log.Info($"SkiDays [lunch]: mode now {ModeText(on)}");
                }
                // the job's lodges: the hand-over's, then (T351a) the sweep lodges: not handed over but holding a lunch entry, or a lunch seat
                if (m_LodgeEntities.Length > m_Handed)
                    m_LodgeEntities.ResizeUninitialized(m_Handed);
                if (m_LunchTouched.Count > 0 || m_SeatLodges.Count > 0)
                {
                    m_HandedSet.Clear();
                    for (int i = 0; i < m_Handed; i++)
                        m_HandedSet.Add(m_LodgeEntities[i]);
                    foreach (Entity lodge in m_LunchTouched)
                        if (EntityManager.Exists(lodge) && m_HandedSet.Add(lodge))
                            m_LodgeEntities.Add(lodge);
                    foreach (Entity lodge in m_SeatLodges)
                        if (EntityManager.Exists(lodge) && m_HandedSet.Add(lodge))
                            m_LodgeEntities.Add(lodge);
                }
                if (m_LodgeEntities.Length == 0)
                {
                    m_LunchTouched.Clear();
                    if (m_Seat.Count > 0)
                    {
                        m_Seat.Clear();   // every lodge is gone: no stale seat rows
                        SeatRevision++;
                    }
                    return;
                }
                m_JobHanded = m_Handed;
                bool restore = LunchBufferRule.AddsBack(on, m_JobOn) && !on;   // the first off pass after an on pass: the 1.0.5 share back once
                m_JobOn = on;
                m_ClaimedCount = m_Claimed.Count();
                if (m_Riders != null)
                    m_Riders.CopyLunching(m_Lunching, m_LunchEnded);   // present only while on; ended in both modes
                else
                {
                    m_Lunching.Clear();
                    m_LunchEnded.Clear();
                }
                m_Stats.ResizeUninitialized(m_LodgeEntities.Length);
                m_SeatReads.ResizeUninitialized(m_LodgeEntities.Length);
                m_VisitorLookup.Update(this);
                m_PrefabLookup.Update(this);
                m_UpgradeLookup.Update(this);
                m_VisitLocationLookup.Update(this);
                m_RideDataLookup.Update(this);
                m_CounterLookup.Update(this);
                m_CurrentBuildingLookup.Update(this);
                m_CitizenLookup.Update(this);
                var job = new LunchJob
                {
                    Lodges = m_LodgeEntities.AsArray(),
                    Claimed = m_Claimed,
                    Lunching = m_Lunching,
                    Ended = m_LunchEnded,
                    AddedStay = m_AddedStay,
                    Visitors = m_VisitorLookup,
                    Stats = m_Stats.AsArray(),
                    SeatReads = m_SeatReads.AsArray(),
                    Prefabs = m_PrefabLookup,
                    Upgrades = m_UpgradeLookup,
                    VisitLocations = m_VisitLocationLookup,
                    RideDatas = m_RideDataLookup,
                    Counters = m_CounterLookup,
                    CurrentBuildings = m_CurrentBuildingLookup,
                    Citizens = m_CitizenLookup,
                    KeepPermille = m_KeepPermille,
                    On = on,
                    Restore = restore,
                    Day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear),
                    Minute = SkiResortDayRules.MinuteOf(m_TimeSystem.normalizedTime),
                    Frame = m_Simulation.frameIndex,
                };
                m_ScheduledFrame = m_Simulation.frameIndex;   // r9: the frame of the buffer this job reads (DevRead age)
                m_Handle = job.Schedule(Dependency);
                Dependency = m_Handle;
                m_InFlight = true;
            }
            catch (Exception e)
            {
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiDayLunchShareSystem)} EXCEPTION - lunch share paused this pass (logged once per load): {e}");
                }
            }
        }

        private string ModeText(bool on) => on
            ? "lunch break on: the skiers at lunch in custody are listed while they eat (one visitor count each), claimed skiers inside a lodge " +
              "follow the same lunch clock"
            : $"lunch break off: the 1.0.5 share, {m_KeepPermille / 10.0:0.0} % of the claimed skiers present stay listed (stable by citizen hash), " +
              "every lunch entry is removed";

        /// <summary>Reads the last job's per-lodge stats into the game day's tallies (main thread, job completed).</summary>
        private void Fold()
        {
            m_InFlight = false;
            m_SeatReadFrame = m_ScheduledFrame;
            m_SeatFresh = false;
            m_SeatRead = true;
            int n = math.min(m_Stats.Length, m_LodgeEntities.Length);
            long removed = 0, stale = 0, adds = 0, ended = 0;
            int lodgesWithBuffer = 0, kept = 0, town = 0, lunch = 0;
            int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            // T345b: the ledger day (05:00 roll) of the fullest-today peaks, the minute stamp and the visitors-per-month clock.
            uint frame = m_Simulation.frameIndex;
            float tod = m_TimeSystem.normalizedTime;
            bool clearPeaks = m_SeatDay.Step(SkiResortDayRules.DayStartFrame(frame, tod), SkiResortDayRules.HoursIntoDay(tod));
            int minute = SkiResortDayRules.MinuteOf(tod);
            bool haveMonths = m_TimeDataQuery.TryGetSingleton(out TimeData timeData);
            double months = haveMonths ? SeatRules.MonthsSinceStart(frame, timeData.m_FirstFrame, timeData.TimeOffset) : 0.0;
            bool seatsMoved = clearPeaks;
            int pass = ++m_FoldPass;
            int listed = 0;
            if (day != m_DayKey)
            {
                LogDay();
                m_Day.Clear();
                m_DayKey = day;
            }
            for (int i = 0; i < n; i++)
            {
                LunchStat s = m_Stats[i];
                Entity lodge = m_LodgeEntities[i];
                // T351a: a lodge with a lunch entry still listed is swept next pass even when it leaves the hand-over
                if (s.Listed >= 0 && s.Lunch > 0)
                    m_LunchTouched.Add(lodge);
                else
                    m_LunchTouched.Remove(lodge);
                if (s.Listed < 0)
                    continue;
                removed += s.Removed;
                stale += s.Stale;
                ended += s.Ended;
                adds += s.Added;
                if (i >= m_JobHanded)
                    continue;   // a sweep lodge: no seat row, no day line
                lodgesWithBuffer++;
                int skiers = s.Lunch + s.Kept;
                kept += s.Kept;
                lunch += s.Lunch;
                town += s.Listed - skiers;
                if (i < m_SeatReads.Length)
                {
                    int4 r = m_SeatReads[i];
                    m_Seat.TryGetValue(lodge, out SeatStat prev);
                    var st = new SeatStat
                    {
                        Seats = r.x,
                        Inside = s.Listed,
                        Skiers = skiers,
                        Fullest = clearPeaks ? -1 : prev.Pass == 0 ? -1 : prev.Fullest,
                        FullestMin = clearPeaks ? -1 : prev.Pass == 0 ? -1 : prev.FullestMin,
                        PerMonth = haveMonths && r.y >= 0 ? SeatRules.VisitorsPerMonth(r.y, r.z, r.w, months) : -1,
                        Pass = pass,
                        Lunch = s.Lunch,
                    };
                    SeatRules.PeakUpdate(ref st.Fullest, ref st.FullestMin, st.Inside, minute);
                    if (prev.Pass == 0 || !st.SameAs(prev))
                        seatsMoved = true;
                    m_Seat[lodge] = st;
                    listed++;
                }
                if (!m_Day.TryGetValue(lodge, out LodgeDay d))
                {
                    d = new LodgeDay { Name = i < m_Names.Count ? m_Names[i] : "?", Seats = i < m_Seats.Count ? m_Seats[i] : 0 };
                    m_Day[lodge] = d;
                }
                d.Passes++;
                d.SumLength += s.Listed;
                d.SumKept += skiers;
                d.SumTown += s.Listed - skiers;
                d.Removed += s.Removed;
                d.Stale += s.Stale;
                d.Ended += s.Ended;
                d.Lunches += s.Added;
                d.AddedBack += s.AddedBack;
                d.PeakLength = math.max(d.PeakLength, s.Listed);
                d.PeakKept = math.max(d.PeakKept, skiers);
                d.PeakLunch = math.max(d.PeakLunch, s.Lunch);
                d.PeakTown = math.max(d.PeakTown, s.Listed - skiers);
                d.PeakClaimedSeen = math.max(d.PeakClaimedSeen, s.Seen);
                if (d.Seats > 0 && s.Listed > d.Seats)
                    d.OverFull++;
            }
            if (m_Seat.Count > listed)
            {
                m_SeatGone.Clear();
                foreach (KeyValuePair<Entity, SeatStat> pair in m_Seat)
                {
                    if (pair.Value.Pass != pass)
                        m_SeatGone.Add(pair.Key);
                }
                for (int g = 0; g < m_SeatGone.Count; g++)
                    m_Seat.Remove(m_SeatGone[g]);
                seatsMoved = true;
            }
            if (seatsMoved)
                SeatRevision++;
            m_RemovedThisLoad += removed;
            m_StaleThisLoad += stale;
            m_EndedThisLoad += ended;
            m_LunchAddsThisLoad += adds;
            if (!m_FirstLogged && (removed > 0 || kept > 0 || lunch > 0))
            {
                m_FirstLogged = true;
                Mod.Log.Info($"SkiDays [lunch] first pass with skiers: {lodgesWithBuffer} lodge buffer(s), {removed} claimed skier(s) removed, {kept} kept " +
                             $"(their lunch clock, or the 1.0.5 share when the lunch break is off), {lunch} lunch skier(s) listed ({adds} added), " +
                             $"{stale} entries not inside removed, {town} town visitor(s) listed");
            }
        }

        private void LogDay()
        {
            if (m_Day.Count == 0 || !SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return;
            var line = new StringBuilder();
            foreach (var pair in m_Day)
            {
                LodgeDay d = pair.Value;
                if (d.Passes == 0)
                    continue;
                double p = d.Passes;
                line.Append(' ').Append(d.Name).Append(' ').Append(pair.Key.Index).Append(':').Append(pair.Key.Version)
                    .Append(": seats ").Append(d.Seats)
                    .Append(", listed peak ").Append(d.PeakLength).Append(" mean ").Append((d.SumLength / p).ToString("0.0"))
                    .Append(" (skiers peak ").Append(d.PeakKept).Append(" mean ").Append((d.SumKept / p).ToString("0.0"))
                    .Append(", lunch peak ").Append(d.PeakLunch)
                    .Append(", town peak ").Append(d.PeakTown).Append(" mean ").Append((d.SumTown / p).ToString("0.0"))
                    .Append("), occupancy peak ").Append(d.Seats > 0 ? (d.PeakLength / (double)d.Seats).ToString("0.00") : "?")
                    .Append(", over full in ").Append(d.OverFull).Append(" of ").Append(d.Passes).Append(" passes, claimed seen in the buffer peak ")
                    .Append(d.PeakClaimedSeen).Append(", removed ").Append(d.Removed).Append(", lunches listed ").Append(d.Lunches)
                    .Append(", added back ").Append(d.AddedBack).Append(", lunch entries ended ").Append(d.Ended)
                    .Append(", stale removed ").Append(d.Stale).Append(';');
            }
            Mod.Log.Info($"SkiDays [lunch] day {m_DayKey}: per lodge, the LocationVisitor buffer after each pass (listed = town visitors + skiers; " +
                         $"skiers = lunch skiers + claimed skiers kept; occupancy = listed / seats; Diagnostics only):{line} removed this load " +
                         $"{m_RemovedThisLoad}, stale removed this load {m_StaleThisLoad}, lunch entries ended this load {m_EndedThisLoad}, " +
                         $"{m_ClaimedCount} claimed citizens handed over");
        }

        /// <summary>Per lodge, one LunchBufferRule.Classify per entry (removes swap-back, from the end), then the lunch adds and the clock
        /// add-backs (T351a). Town visitors stay. The only writer of our lodges' LocationVisitor buffers (LUNCHWRITE).</summary>
        [BurstCompile]
        private struct LunchJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Lodges;
            [ReadOnly] public NativeParallelHashSet<Entity> Claimed;
            [ReadOnly] public NativeParallelHashMap<Entity, LunchPresent> Lunching;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> Ended;
            public NativeParallelHashMap<Entity, LunchPresent> AddedStay;
            public BufferLookup<LocationVisitor> Visitors;
            public NativeArray<LunchStat> Stats;
            public NativeArray<int4> SeatReads;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public BufferLookup<InstalledUpgrade> Upgrades;
            [ReadOnly] public ComponentLookup<VisitLocationData> VisitLocations;
            [ReadOnly] public ComponentLookup<AmusementRideData> RideDatas;
            public ComponentLookup<ParkVisitorCounter> Counters;
            [ReadOnly] public ComponentLookup<CurrentBuilding> CurrentBuildings;
            [ReadOnly] public ComponentLookup<Citizen> Citizens;
            public int KeepPermille, Day, Minute;
            public bool On, Restore;
            public uint Frame;

            public void Execute()
            {
                var listed = new NativeParallelHashSet<Entity>(64, Allocator.Temp);
                var lodgeIndex = new NativeParallelHashMap<Entity, int>(math.max(1, Lodges.Length), Allocator.Temp);
                var insideByLodge = new NativeParallelMultiHashMap<int, Entity>(64, Allocator.Temp);
                NativeArray<Entity> lunchCitizens = default;
                NativeArray<LunchPresent> lunchAt = default;
                for (int i = 0; i < Lodges.Length; i++)
                    lodgeIndex.TryAdd(Lodges[i], i);
                // claimed skiers inside one of our lodges that their rule keeps (the add-back candidates): the clock when on, the 1.0.5 flat
                // share in the restore pass (the first off pass after an on pass brings the share back once; off all along, none: 1.0.5)
                NativeArray<Entity> claimedAll = On || Restore ? Claimed.ToNativeArray(Allocator.Temp) : new NativeArray<Entity>(0, Allocator.Temp);
                for (int c = 0; c < claimedAll.Length; c++)
                {
                    Entity v = claimedAll[c];
                    if (CurrentBuildings.TryGetComponent(v, out CurrentBuilding cb) && lodgeIndex.TryGetValue(cb.m_CurrentBuilding, out int li) &&
                        (On ? SkiLunchRules.ClockAtLunch(v.Index, v.Version, Day, Minute) : SkiDayRules.LunchKeep(v.Index, v.Version, KeepPermille)))
                        insideByLodge.Add(li, v);
                }
                claimedAll.Dispose();
                if (On)
                {
                    NativeKeyValueArrays<Entity, LunchPresent> kv = Lunching.GetKeyValueArrays(Allocator.Temp);
                    lunchCitizens = kv.Keys;
                    lunchAt = kv.Values;
                }
                for (int i = 0; i < Lodges.Length; i++)
                {
                    Entity lodge = Lodges[i];
                    // T345b: vanilla's capacity (the info panel's call). -1 = none.
                    int seats = -1;
                    if (Prefabs.TryGetComponent(lodge, out PrefabRef prefabRef) &&
                        LeisureUtils.TryGetProviderCapacity(lodge, prefabRef.m_Prefab, ref Prefabs, ref Upgrades, ref VisitLocations, ref RideDatas, out int capacity))
                        seats = capacity;
                    if (!Visitors.HasBuffer(lodge))
                    {
                        Stats[i] = new LunchStat { Listed = -1 };
                        SeatReads[i] = ReadCounter(lodge, seats);
                        continue;
                    }
                    DynamicBuffer<LocationVisitor> buf = Visitors[lodge];
                    var st = new LunchStat();
                    listed.Clear();
                    for (int j = buf.Length - 1; j >= 0; j--)
                    {
                        Entity v = buf[j].m_Visitor;
                        bool claimed = Claimed.Contains(v);
                        if (claimed)
                            st.Seen++;
                        bool lunchingHere = On && Lunching.TryGetValue(v, out LunchPresent lp) && lp.Lodge == lodge;
                        bool hasCb = CurrentBuildings.TryGetComponent(v, out CurrentBuilding cb);
                        bool endedAny = Ended.TryGetValue(v, out Entity el);
                        bool ours = LunchBufferRule.Ours(lunchingHere, AddedStay.TryGetValue(v, out LunchPresent a0) && a0.Lodge == lodge,
                                                         endedAny && el == lodge, endedAny && el == Entity.Null && !hasCb);
                        bool inside = hasCb && cb.m_CurrentBuilding == lodge;
                        bool clock = On && claimed && SkiLunchRules.ClockAtLunch(v.Index, v.Version, Day, Minute);
                        bool flat = !On && claimed && SkiDayRules.LunchKeep(v.Index, v.Version, KeepPermille);
                        switch (LunchBufferRule.Classify(On, lunchingHere, ours, Citizens.HasComponent(v), hasCb, inside, claimed, clock, flat))
                        {
                            case LunchBufferAct.RemoveEnded:
                                buf.RemoveAtSwapBack(j);
                                AddedStay.Remove(v);
                                st.Ended++;
                                break;
                            case LunchBufferAct.KeepLunch:
                                st.Lunch++;
                                listed.Add(v);
                                break;
                            case LunchBufferAct.KeepSkier:
                                st.Kept++;
                                listed.Add(v);
                                break;
                            case LunchBufferAct.KeepTown:
                                listed.Add(v);
                                break;
                            case LunchBufferAct.RemoveSkier:
                                buf.RemoveAtSwapBack(j);
                                st.Removed++;
                                break;
                            default:
                                buf.RemoveAtSwapBack(j);
                                st.Stale++;
                                break;
                        }
                    }
                    if (On)
                    {
                        // the lunch skiers of this lodge not listed: added once per stay, with vanilla's visitor count (owner call 5)
                        for (int k = 0; k < lunchCitizens.Length; k++)
                        {
                            if (lunchAt[k].Lodge != lodge)
                                continue;
                            Entity c = lunchCitizens[k];
                            uint addedFor = AddedStay.TryGetValue(c, out LunchPresent a) && a.Lodge == lodge ? a.Stay : 0u;
                            if (!LunchBufferRule.AddLunch(true, listed.Contains(c), addedFor, lunchAt[k].Stay))
                                continue;
                            buf.Add(new LocationVisitor { m_Visitor = c });
                            listed.Add(c);
                            AddedStay.Remove(c);
                            AddedStay.TryAdd(c, lunchAt[k]);
                            CountVisit(lodge);
                            st.Added++;
                            st.Lunch++;
                        }
                    }
                    // claimed skiers really inside that their rule keeps and that are not listed: listed again while a seat is free (no count:
                    // vanilla counted their arrival)
                    if ((On || Restore) && insideByLodge.TryGetFirstValue(i, out Entity back, out NativeParallelMultiHashMapIterator<int> it))
                    {
                        do
                        {
                            if (!LunchBufferRule.AddBack(true, listed.Contains(back), On && Lunching.ContainsKey(back), true, buf.Length, seats))
                                continue;
                            buf.Add(new LocationVisitor { m_Visitor = back });
                            listed.Add(back);
                            st.Kept++;
                            st.AddedBack++;
                        }
                        while (insideByLodge.TryGetNextValue(out back, ref it));
                    }
                    st.Listed = buf.Length;
                    Stats[i] = st;
                    SeatReads[i] = ReadCounter(lodge, seats);
                }
                // a stay key goes with its entry (critique M2: the key marks the mod's own entry until it is gone): a lunch not present any
                // more whose lodge was swept now (its entry, if any, was removed above) or has no buffer
                NativeArray<Entity> keys = AddedStay.GetKeyArray(Allocator.Temp);
                for (int k = 0; k < keys.Length; k++)
                {
                    if (On && Lunching.ContainsKey(keys[k]))
                        continue;
                    Entity at = AddedStay[keys[k]].Lodge;
                    if (lodgeIndex.ContainsKey(at) || !Visitors.HasBuffer(at))
                        AddedStay.Remove(keys[k]);
                }
                keys.Dispose();
                if (On)
                {
                    lunchCitizens.Dispose();
                    lunchAt.Dispose();
                }
                listed.Dispose();
                lodgeIndex.Dispose();
                insideByLodge.Dispose();
            }

            /// <summary>T345b: the seats and the park visitor counter (x seats, y this month (-1 = no counter), z last month, w its month).</summary>
            private int4 ReadCounter(Entity lodge, int seats)
            {
                if (!Counters.TryGetComponent(lodge, out ParkVisitorCounter counter))
                    return new int4(seats, -1, 0, 0);
                return new int4(seats, counter.m_CurrentMonthVisitors, counter.m_LastMonthVisitors, counter.m_CurrentMonth);
            }

            /// <summary>Vanilla's arrival count (CitizenTravelPurposeSystem.SetPresentVisitor, :368-405 1.7.0f1) for a lunch arrival.</summary>
            private void CountVisit(Entity lodge)
            {
                if (!Counters.TryGetComponent(lodge, out ParkVisitorCounter c))
                    return;
                c.m_CurrentMonthVisitors = math.min(c.m_CurrentMonthVisitors + 1, 2147483646);
                c.m_CurrentYearVisitors = math.min(c.m_CurrentYearVisitors + 1, 2147483646);
                if (c.m_FirstVisitFrame == 0)
                    c.m_FirstVisitFrame = Frame;
                Counters[lodge] = c;
            }
        }
    }
}
