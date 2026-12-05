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
// and the skiers as the job counts them (claimed and kept, SkiDayRules.LunchKeep). It never raises the fullest moment (only a job pass
// does). DevRead (bridge op lodgeSeats) gives the numbers' age: frames since they were read, and since the hub fold last copied them.
// Logs: ARMED once per load; "SkiDays [lunch] first pass" once per load; "SkiDays [lunch] day N" per game day with Diagnostics on.

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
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
        private NativeList<int4> m_Stats;       // per lodge after the last job: x buffer length (-1 no buffer), y claimed kept, z removed, w claimed seen
        private readonly List<int> m_Seats = new List<int>(8);
        private readonly List<string> m_Names = new List<string>(8);
        private JobHandle m_Handle;
        private bool m_InFlight, m_HasRefresh, m_ArmedLogged, m_FirstLogged, m_ErrorLogged;
        private int m_KeepPermille, m_EmptyRefreshes;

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

        /// <summary>One lodge's seats at the last pass (the hub's `lodgeSeats` row). -1 = not known.</summary>
        internal struct SeatStat
        {
            public int Seats, Inside, Skiers, Fullest, FullestMin, PerMonth, Pass;

            public bool SameAs(in SeatStat o) => Seats == o.Seats && Inside == o.Inside && Skiers == o.Skiers && Fullest == o.Fullest &&
                                                 FullestMin == o.FullestMin && PerMonth == o.PerMonth;
        }

        /// <summary>Moves when any lodge's seat numbers, the set of lodges listed or the ledger day's "since load" flag changed.</summary>
        internal int SeatRevision { get; private set; }

        /// <summary>The ledger day of the fullest-today peaks began before the load (those peaks are "since load").</summary>
        internal bool SeatsSinceLoad => m_SeatDay.SinceLoad;

        /// <summary>The seat numbers of a lodge at the last pass. False before its first pass (a lodge just built, a load, ski days blocked).</summary>
        internal bool TryGetSeat(Entity lodge, out SeatStat stat) => m_Seat.TryGetValue(lodge, out stat);

        private uint m_FreshFrame = uint.MaxValue;
        private readonly List<Entity> m_FreshLodges = new List<Entity>(8);

        /// <summary>r9 (test slot 3 H: Grand 86 in the fold, 84 in the info panel, sim paused). The job's count is the buffer at its pass; vanilla
        /// adds arrivals and removes departures between passes, and the fold showed a pass up to two intervals before the pause. While the
        /// simulation is paused (SeatRules.ReadFresh) the hub calls this once per frame it observes the fold: once per paused frame it reads
        /// every listed lodge with vanilla's own call (LeisureUtils.GetProviderVisitors, the info panel's Visitors row,
        /// ParkVisitorsSection.OnProcess) and the skiers as the job counts them (claimed and kept: LunchKeep), on the main thread. Paused,
        /// no job writes the buffers, so the read waits for nothing. Running: nothing (no sync point; the fold keeps the job's value).
        /// Nothing saved. True when it read now; <paramref name="moved"/> when a number moved (the hub then rebuilds the fold at once, not
        /// after its 60-frame limit).</summary>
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
                            if (m_Claimed.Contains(v) && SkiDayRules.LunchKeep(v.Index, v.Version, m_KeepPermille))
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
              .Append(",\"lodges\":[");
            bool first = true;
            foreach (KeyValuePair<Entity, SeatStat> pair in m_Seat)
            {
                SeatStat s = pair.Value;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"lodge\":").Append(pair.Key.Index).Append(",\"seats\":").Append(s.Seats).Append(",\"inside\":").Append(s.Inside)
                  .Append(",\"skiers\":").Append(s.Skiers).Append(",\"fullest\":").Append(s.Fullest).Append(",\"fullestMin\":").Append(s.FullestMin)
                  .Append(",\"perMonth\":").Append(s.PerMonth).Append('}');
            }
            return sb.Append("]}").ToString();
        }

        private sealed class LodgeDay
        {
            public string Name;
            public int Seats, Passes, PeakLength, PeakKept, PeakTown, PeakClaimedSeen;
            public long SumLength, SumKept, SumTown, Removed;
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
            m_Stats = new NativeList<int4>(16, Allocator.Persistent);
            m_SeatReads = new NativeList<int4>(16, Allocator.Persistent);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_TimeDataQuery = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
            m_PrefabLookup = GetComponentLookup<PrefabRef>(true);
            m_UpgradeLookup = GetBufferLookup<InstalledUpgrade>(true);
            m_VisitLocationLookup = GetComponentLookup<VisitLocationData>(true);
            m_RideDataLookup = GetComponentLookup<AmusementRideData>(true);
            m_CounterLookup = GetComponentLookup<ParkVisitorCounter>(true);
            m_KeepPermille = SkiDayRules.LunchKeepPermille(SkiCatalog.LunchSeatRatio);
            Mod.Log.Info($"{nameof(SkiDayLunchShareSystem)} created (1.0.5: keeps {m_KeepPermille / 10.0:0.0} % of the claimed skiers in a lodge's " +
                         "LocationVisitor buffer, the lunch crowd)");
        }

        protected override void OnDestroy()
        {
            m_Handle.Complete();
            if (m_Claimed.IsCreated) m_Claimed.Dispose();
            if (m_LodgeEntities.IsCreated) m_LodgeEntities.Dispose();
            if (m_Stats.IsCreated) m_Stats.Dispose();
            if (m_SeatReads.IsCreated) m_SeatReads.Dispose();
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
        }

        /// <summary>A lodge (not a depot) with its seats (LodgeDef.Seats; 0 = unknown tier) and its catalog id for the day line.</summary>
        internal void AddLodge(Entity lodge, int seats, string name)
        {
            m_LodgeEntities.Add(lodge);
            m_Seats.Add(seats);
            m_Names.Add(name);
        }

        /// <summary>A claimed citizen (on the way or on site).</summary>
        internal void AddClaimed(Entity citizen) => m_Claimed.Add(citizen);

        internal void EndRefresh() => m_HasRefresh = true;

        protected override void OnUpdate()
        {
            if (!m_HasRefresh)
                return;
            try
            {
                m_Handle.Complete();
                if (m_InFlight)
                    Fold();
                // ARMED waits for the first hand-over with lodges (SkiDaySystem's first passes come before its lodge list is built); a load
                // without any still logs it, with 0, after 64 empty hand-overs, so the line is never silent.
                if (!m_ArmedLogged && (m_LodgeEntities.Length > 0 || ++m_EmptyRefreshes >= 64))
                {
                    m_ArmedLogged = true;
                    Mod.Log.Info($"SkiDays [lunch]: ARMED - {m_LodgeEntities.Length} lodge(s); {m_KeepPermille / 10.0:0.0} % of the claimed skiers present " +
                                 "stay in the lodge's LocationVisitor buffer (stable by citizen hash), the rest are removed each pass, so vanilla occupancy = " +
                                 "(town visitors + lunch skiers) / seats; in memory only");
                }
                if (m_LodgeEntities.Length == 0)
                {
                    if (m_Seat.Count > 0)
                    {
                        m_Seat.Clear();   // every lodge is gone: no stale seat rows
                        SeatRevision++;
                    }
                    return;
                }
                m_Stats.ResizeUninitialized(m_LodgeEntities.Length);
                m_SeatReads.ResizeUninitialized(m_LodgeEntities.Length);
                m_VisitorLookup.Update(this);
                m_PrefabLookup.Update(this);
                m_UpgradeLookup.Update(this);
                m_VisitLocationLookup.Update(this);
                m_RideDataLookup.Update(this);
                m_CounterLookup.Update(this);
                var job = new LunchJob
                {
                    Lodges = m_LodgeEntities.AsArray(),
                    Claimed = m_Claimed,
                    Visitors = m_VisitorLookup,
                    Stats = m_Stats.AsArray(),
                    SeatReads = m_SeatReads.AsArray(),
                    Prefabs = m_PrefabLookup,
                    Upgrades = m_UpgradeLookup,
                    VisitLocations = m_VisitLocationLookup,
                    RideDatas = m_RideDataLookup,
                    Counters = m_CounterLookup,
                    KeepPermille = m_KeepPermille,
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

        /// <summary>Reads the last job's per-lodge stats into the game day's tallies (main thread, job completed).</summary>
        private void Fold()
        {
            m_InFlight = false;
            m_SeatReadFrame = m_ScheduledFrame;
            m_SeatFresh = false;
            m_SeatRead = true;
            int n = math.min(m_Stats.Length, m_LodgeEntities.Length);
            long removed = 0;
            int lodgesWithBuffer = 0, kept = 0, town = 0;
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
                int4 s = m_Stats[i];
                if (s.x < 0)
                    continue;
                lodgesWithBuffer++;
                removed += s.z;
                kept += s.y;
                town += s.x - s.y;
                Entity lodge = m_LodgeEntities[i];
                if (i < m_SeatReads.Length)
                {
                    int4 r = m_SeatReads[i];
                    m_Seat.TryGetValue(lodge, out SeatStat prev);
                    var st = new SeatStat
                    {
                        Seats = r.x,
                        Inside = s.x,
                        Skiers = s.y,
                        Fullest = clearPeaks ? -1 : prev.Pass == 0 ? -1 : prev.Fullest,
                        FullestMin = clearPeaks ? -1 : prev.Pass == 0 ? -1 : prev.FullestMin,
                        PerMonth = haveMonths && r.y >= 0 ? SeatRules.VisitorsPerMonth(r.y, r.z, r.w, months) : -1,
                        Pass = pass,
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
                d.SumLength += s.x;
                d.SumKept += s.y;
                d.SumTown += s.x - s.y;
                d.Removed += s.z;
                d.PeakLength = math.max(d.PeakLength, s.x);
                d.PeakKept = math.max(d.PeakKept, s.y);
                d.PeakTown = math.max(d.PeakTown, s.x - s.y);
                d.PeakClaimedSeen = math.max(d.PeakClaimedSeen, s.w);
                if (d.Seats > 0 && s.x > d.Seats)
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
            if (!m_FirstLogged && (removed > 0 || kept > 0))
            {
                m_FirstLogged = true;
                Mod.Log.Info($"SkiDays [lunch] first pass with skiers: {lodgesWithBuffer} lodge buffer(s), {removed} claimed skier(s) removed, {kept} kept " +
                             $"(the lunch share), {town} town visitor(s) listed");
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
                    .Append(" (lunch skiers peak ").Append(d.PeakKept).Append(" mean ").Append((d.SumKept / p).ToString("0.0"))
                    .Append(", town peak ").Append(d.PeakTown).Append(" mean ").Append((d.SumTown / p).ToString("0.0"))
                    .Append("), occupancy peak ").Append(d.Seats > 0 ? (d.PeakLength / (double)d.Seats).ToString("0.00") : "?")
                    .Append(", over full in ").Append(d.OverFull).Append(" of ").Append(d.Passes).Append(" passes, claimed seen in the buffer peak ")
                    .Append(d.PeakClaimedSeen).Append(", removed ").Append(d.Removed).Append(';');
            }
            Mod.Log.Info($"SkiDays [lunch] day {m_DayKey}: per lodge, the LocationVisitor buffer after each pass (listed = town visitors + lunch skiers; " +
                         $"occupancy = listed / seats; Diagnostics only):{line} removed this load {m_RemovedThisLoad}");
        }

        /// <summary>Per lodge: claimed entries not in the stable lunch share are removed (swap-back, from the end). Town visitors stay.</summary>
        [BurstCompile]
        private struct LunchJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Lodges;
            [ReadOnly] public NativeParallelHashSet<Entity> Claimed;
            public BufferLookup<LocationVisitor> Visitors;
            public NativeArray<int4> Stats;
            public NativeArray<int4> SeatReads;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public BufferLookup<InstalledUpgrade> Upgrades;
            [ReadOnly] public ComponentLookup<VisitLocationData> VisitLocations;
            [ReadOnly] public ComponentLookup<AmusementRideData> RideDatas;
            [ReadOnly] public ComponentLookup<ParkVisitorCounter> Counters;
            public int KeepPermille;

            public void Execute()
            {
                for (int i = 0; i < Lodges.Length; i++)
                {
                    Entity lodge = Lodges[i];
                    // T345b: vanilla's capacity (the info panel's call) and the park visitor counter. -1 = none.
                    int seats = -1, thisMonth = -1, lastMonth = 0, counterMonth = 0;
                    if (Prefabs.TryGetComponent(lodge, out PrefabRef prefabRef) &&
                        LeisureUtils.TryGetProviderCapacity(lodge, prefabRef.m_Prefab, ref Prefabs, ref Upgrades, ref VisitLocations, ref RideDatas, out int capacity))
                        seats = capacity;
                    if (Counters.TryGetComponent(lodge, out ParkVisitorCounter counter))
                    {
                        thisMonth = counter.m_CurrentMonthVisitors;
                        lastMonth = counter.m_LastMonthVisitors;
                        counterMonth = counter.m_CurrentMonth;
                    }
                    SeatReads[i] = new int4(seats, thisMonth, lastMonth, counterMonth);
                    if (!Visitors.HasBuffer(lodge))
                    {
                        Stats[i] = new int4(-1, 0, 0, 0);
                        continue;
                    }
                    DynamicBuffer<LocationVisitor> buf = Visitors[lodge];
                    int kept = 0, removed = 0, seen = 0;
                    for (int j = buf.Length - 1; j >= 0; j--)
                    {
                        Entity v = buf[j].m_Visitor;
                        if (!Claimed.Contains(v))
                            continue;
                        seen++;
                        if (SkiDayRules.LunchKeep(v.Index, v.Version, KeepPermille))
                            kept++;
                        else
                        {
                            buf.RemoveAtSwapBack(j);
                            removed++;
                        }
                    }
                    Stats[i] = new int4(buf.Length, kept, removed, seen);
                }
            }
        }
    }
}
