// Mountain hazards, the core. One pass every game
// hour (and on a coverage change), main thread, no per-frame work:
//   0. Ready gate: nothing runs until the attraction model has published its patrol lists this load and the run catalog has
//      rebuilt its rows once (HazardRules.ReadyToPass). An inactive attraction model reads every run uncovered (logged once).
//   1. Trail facts on TrailSystem.Version or the catalog's rating revision (a terrain edit re-rates the runs): per trail the
//      start zone (the steepest 30 m window of the profile), its mean height StartY and the terrain term T (AvalancheRules.Terrain).
//      Cat tracks and unknown kinds get T = 0. 1.0.x run areas have no start zone. Per trail the storm scale
//      (AvalancheRules.StormScaleAt of the year's storms at StartY) on a facts change or a new climate table.
//   2. Coverage on change (the catalog's run Version, the attraction recompute count, the trail facts): per ski area the active patrol huts
//      and HQs with their cached xz (SkiResortAttractivenessSystem.CopyActivePatrols: live, on, not destroyed; no Transform read here)
//      and the member runs (catalog rows, bound, kind counts, cat tracks out). A signature of every input skips
//      PatrolCoverageRules.Assign when nothing moved. A trail is covered when half its area is assigned.
//   3. Danger per trail from SkiDaySystem's hourly climate table (TryHazardClimate: no second sampling), only snow after the trail's arm
//      frame (AvalancheRules.Weather / ArmedHours), scaled by the trail's storm scale, x the "Hazard frequency" option
//      (AvalancheRules.DangerOf). AvalancheRules.Step decides control, risk closure and reopening; the saved part goes into SkiTrailHazard
//      (added at the first pass with the arm = that frame: old saves and new trails start at 0; the only structural change here).
//   4. The reason a trail takes no skiers (AvalancheRules.ReasonOf) per trail in memory. Version moves when any reason changes or the
//      switch flips. Readers: TrailRunSource (the catalog row's Open -> the carrier graph -> TopBlocksBoarding) and the catalog's rebuild
//      signature. Nothing else: the score, the off-season, the staff and the billing never read a closure (gate HZ-SEASON), so
//      no recompute is ever requested here. A patrol closed off-season opens on the danger word (DangerWordOf).
//   Between hourly passes a cheap check reopens a controlled trail at its until frame (minute resolution: "open at about 09:20").
//   5. Slides (SkiHazardSystem.Slide.cs): the roll window 05:00-07:00, the gates, the occupancy wait, debris on the runout, the
//      lift debris close, vanilla Destruction of the buildings in the path (Natural disasters on, "Avalanches" on), the clear times.
//   Load: the reasons are seeded from the saved components at the first update (before the ready gate), so a saved closure
//   reads closed from the load and the first pass logs no "closed (was None)".
// Switch off ("Mountain hazards"): no pass runs, no component is added, ReasonOf reads None for every reader: today's behavior (HZ-OFF).
// Never a custody API here (gate HAZARDCUSTODY, tools/check-custody.js): closures are entry-only, the carrier and rider systems apply them.
// Logs: "Hazard [armed]" once per load, "Hazard [replay]" per area at the arm and on a new climate table (the city's own year through the
// rules: closure days per terrain band, uncovered and patrolled), "Hazard [coverage]" per area on change, "Hazard [trail]" per reason
// change, "Hazard [event]" for the ledger events (hub ledger kinds in SkiDayEventKind), "Hazard [cost]"
// once per load after CostReportPasses passes, "!!!" once on an exception (the system is off until the next load).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Colossal.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem : GameSystemBase
    {
        private const int CostReportPasses = 48;
        /// <summary>Frames between coverage-signature checks and until-expiry checks (the update interval).</summary>
        private const int Interval = 256;
        /// <summary>The terrain bands of the "Hazard [replay]" line (T 0.5: a steep groomed run or a 32 degree natural one; 0.8 and 1.0: the
        /// tuning target band).</summary>
        private static readonly float[] ReplayBands = { 0.5f, 0.8f, 1.0f };

        /// <summary>The live instance (static readers: TrailRunSource, the catalog). Null before OnCreate / after OnDestroy.</summary>
        internal static SkiHazardSystem Current { get; private set; }

        /// <summary>The "Mountain hazards" switch (null-tolerant).</summary>
        internal static bool On => SkiResortSettings.MountainHazardsOn;

        /// <summary>The switch is on and the system runs (not off after an exception): the lift debris close reads it.</summary>
        internal static bool Live => On && Current != null && !Current.m_Disabled;

        /// <summary>Moves when any trail's hazard reason changes or the switch flips (readers compare it like TrailSystem.Version).</summary>
        internal static int Version => Current != null ? Current.m_Version : 0;

        /// <summary>Why <paramref name="trail"/> takes no skiers for a hazard now; None with the switch off, for an unknown trail, or before
        /// the first pass. O(1).</summary>
        internal static HazardReason ReasonOf(Entity trail)
        {
            SkiHazardSystem s = Current;
            if (s == null || !s.m_SeenOn || trail == Entity.Null)
                return HazardReason.None;
            return s.m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
        }

        /// <summary>The ski areas with a trail that would be open now without avalanche danger or a slide's snow (HazardRules.ShutByAvalanche).
        /// <paramref name="dark"/>: only lit trails are open now. Clears <paramref name="into"/>.</summary>
        internal static void ShutAreas(HashSet<Entity> into, bool dark)
        {
            into.Clear();
            SkiHazardSystem s = Current;
            if (s == null || !s.m_SeenOn)
                return;
            foreach (KeyValuePair<Entity, HazardReason> kv in s.m_Reason)
                if ((kv.Value == HazardReason.Danger || kv.Value == HazardReason.Debris) && s.m_Memo.TryGetValue(kv.Key, out TrailMemo m) && !into.Contains(m.Gate) &&
                    s.OpenButFor(kv.Key, kv.Value, dark))
                    into.Add(m.Gate);
        }

        private SkiSnowInjectionSystem m_BowlSnow;   // lazily: the bowls' measured state

        private bool OpenButFor(Entity trail, HazardReason reason, bool dark)
        {
            if (!m_Attraction.TryGetRunScore(trail, out SkiResortAttractivenessSystem.RunScoreView view) || !EntityManager.TryGetComponent(trail, out SkiTrail t))
                return false;
            m_BowlSnow ??= World.GetExistingSystemManaged<SkiSnowInjectionSystem>();
            return HazardRules.ShutByAvalanche(reason, view.Input.Served, dark, (t.m_Flags & TrailRules.FlagLights) != 0, t.m_Kind, t.m_Flags, m_BowlSnow == null || m_BowlSnow.BowlRoutes(trail));
        }

        /// <summary>The trails of this ski area with an avalanche start zone. 0 on a flat map and with the hazards or the avalanches off.</summary>
        internal static int TrailsWithZone(Entity sign)
        {
            SkiHazardSystem s = Current;
            if (s == null || !s.m_SeenOn || !SkiResortSettings.AvalanchesOn)
                return 0;
            int n = 0;
            foreach (TrailMemo m in s.m_Memo.Values)
                n += m.Gate == sign && CanSlide(m) ? 1 : 0;
            return n;
        }

        private struct TrailMemo
        {
            public Entity Gate;
            public byte Kind;
            public float Terrain, StartY, Grade, AreaM2;
            public float2 Top;
            public double H, PrevH, StormScale;
            public float LoadM;        // the snow load of the start zone (SkiHazardSystem.Load.cs)
            public bool Covered;       // by the patrol or by a cannon
            public Entity Cannon;      // the nearest working one that reaches the start zone (SkiHazardSystem.Cannon.cs)
            public bool CannonOnly;    // covered, and not by the patrol
            // The slide this memo was aimed for (SkiHazardSystem.Path.cs Aimed; empty in the facts): its path down the slope, the
            // runout's line and the most it reaches beside it, the debris span on this trail's spine (cm), the other trails it reaches, its record
            public float2[] Path, Runout;
            public int DebrisFromCm, DebrisToCm;
            public List<CrossedTrail> Crossed;
            public SkiTrailSlide Slide;
            public int TopXCm, TopZCm;    // the top in cm (the dice seed)
            public float TopM, BottomM;   // The trail's highest and lowest height (the storm holds' area vertical)
            public float HalfWidthM;   // what is hit within it, Snow says
            public SlideSnow Snow;
            public float2 Release;     // The start zone's first end on the spine (SteepFromM); the slide starts at the higher end
            public bool HasRelease;
            // The start zone's lower end on the spine (SteepToM) and its height (the skier trigger), the forest anchor zone's
            // half width, and the anchor factor on the terrain term (SkiHazardSystem.Forest.cs; memory only, 1 = no anchor)
            public float2 ZoneEnd;
            public float ZoneBottomY, ZoneTopY, ZoneHalfWidthM, Anchor;   // ZoneTopY: the height of the zone's upper end (a cannon stands above it)
        }

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private SkiResortAttractivenessSystem m_Attraction;
        private SkiDaySystem m_SkiDays;
        private CityConfigurationSystem m_CityConfig;
        private PrefabSystem m_Prefabs;

        private bool m_Armed, m_Disabled, m_SeenOn, m_ArmLogged, m_InactiveLogged, m_WaitLogged, m_Seeded, m_ReplayEmpty;
        private int m_Version;
        private int m_FactsVersion = int.MinValue, m_FactsCatalog = int.MinValue, m_SeenCatalog = int.MinValue,
            m_SeenRecomputes = int.MinValue, m_SeenFrequency, m_SeenClimate = int.MinValue, m_ReplayClimate = int.MinValue;
        private ulong m_CoverSig;
        private bool m_CoverSigValid;
        private int m_LastHour = int.MinValue;
        private int m_NextExpiry;   // the earliest until frame of any trail (0 = none)
        private readonly Dictionary<Entity, TrailMemo> m_Memo = new Dictionary<Entity, TrailMemo>();
        private readonly Dictionary<Entity, HazardReason> m_Reason = new Dictionary<Entity, HazardReason>();
        private readonly Dictionary<Entity, double> m_AreaDanger = new Dictionary<Entity, double>();
        private readonly Dictionary<Entity, DangerCause> m_AreaCause = new Dictionary<Entity, DangerCause>();   // of the trail that sets m_AreaDanger
        private readonly List<KeyValuePair<Entity, double>> m_PassTrails = new List<KeyValuePair<Entity, double>>();   // Pass: each trail's danger
        private int m_ExpertsHeld;   // Experts-only trails held past the others' control time (AvalancheRules.ExpertsHeld), this load
        private readonly Dictionary<Entity, double> m_AreaCoverage = new Dictionary<Entity, double>();
        private readonly Dictionary<Entity, int> m_ControlsByGate = new Dictionary<Entity, int>();   // Trails put on morning control this pass, per ski area
        private readonly Dictionary<Entity, string> m_CoverageLine = new Dictionary<Entity, string>();
        private readonly Dictionary<Entity, bool> m_HqOf = new Dictionary<Entity, bool>();   // per patrol building: an HQ (prefab, cached)
        private readonly HashSet<Entity> m_Covered = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<Entity> m_PatrolScratch = new List<Entity>(4);
        private readonly List<float2> m_PatrolXzScratch = new List<float2>(4);
        private readonly List<PatrolCoverageRules.Run> m_CoverRuns = new List<PatrolCoverageRules.Run>(64);
        private readonly List<Entity> m_CoverRunEntities = new List<Entity>(64);
        private readonly Dictionary<Entity, List<int>> m_GateRuns = new Dictionary<Entity, List<int>>();
        private readonly Dictionary<Entity, List<PatrolCoverageRules.Patrol>> m_GatePatrols = new Dictionary<Entity, List<PatrolCoverageRules.Patrol>>();
        private double[] m_Assigned = new double[64], m_PatrolUsed = new double[8];
        private readonly Dictionary<int, double> m_UsedM2Of = new Dictionary<int, double>();   // per working patrol (entity index): the area it covers
        private readonly Dictionary<Entity, int> m_OpenSteep = new Dictionary<Entity, int>();   // per ski area: trails with a start zone that no patrol covers
        private bool[] m_CoveredScratch = new bool[64];

        // counters and cost (this load)
        private int m_Passes, m_CoverageChecks, m_CoverageBuilds, m_CoverageSkips, m_ScaleRefreshes, m_Added, m_Controls, m_RiskCloses,
            m_Reopens, m_Published;
        private double m_PassMaxMs, m_CoverMaxMs, m_ScaleMaxMs, m_ReplayMaxMs;
        private readonly List<double> m_PassMs = new List<double>(CostReportPasses);
        private bool m_CostLogged, m_ClockPending;
        private HazardRules.Owed m_Owed;   // the steps that the last facts rebuild made due and that have not run since
        private int m_Slices;              // the updates of this load's first pass that stopped early (HazardRules.SliceFirstPass)
        // the [clock] line's times, summed over those updates
        private double m_PreMs, m_FactsMs, m_HeightsWaitMs, m_ForestMs, m_ScalesMs, m_ReplayMs, m_CoverMs, m_FirstPassMs, m_StormMs, m_SizesMs, m_WorstSliceMs;
        private int m_ClockDefers;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => Interval;

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeTracksTypes();   // FIRSTSYNC: SkiHazardSystem.Tracks.cs
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Attraction = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_CityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Cannons = World.GetOrCreateSystemManaged<SkiAvalancheCannonSystem>();
            m_TreeTransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);   // RefreshAnchors (SkiHazardSystem.Forest.cs)
            m_TreeRO = GetComponentLookup<Game.Objects.Tree>(isReadOnly: true);
            m_PieceDataRO = GetComponentLookup<NetPieceData>(isReadOnly: true);   // StripOf (SkiHazardSystem.Deck.cs)
            CreateSlides();
            Current = this;
            MapSlideHost.Current = this;
            Mod.Log.Info($"{nameof(SkiHazardSystem)} created — mountain hazards: avalanche danger, patrol coverage, morning control and " +
                         "risk closures, one pass per game hour");
        }

        protected override void OnDestroy()
        {
            DisposeSweepJob();   // SkiHazardSystem.Tracks.cs
            if (ReferenceEquals(Current, this))
                Current = null;
            if (ReferenceEquals(MapSlideHost.Current, this))
                MapSlideHost.Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            // Entity indices are reused across loads: no reason of the old city may reach a reader before Reset
            m_SeenOn = false;
            m_Reason.Clear();
            m_Seeded = false;
            m_StormHeld.Clear();   // Entity indices are reused across loads
            m_Version++;
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Reset();
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                s_GameLoads++;
        }

        // The game loads of this process (the [clock] line): Mono compiles a method at its first call, once per process. A step that is
        // slow on load 1 and fast on load 2 of the same session paid compilation, not a wait.
        private static int s_GameLoads;

        private void Reset()
        {
            m_Disabled = m_SeenOn = m_ArmLogged = m_CostLogged = m_ClockPending = m_InactiveLogged = m_WaitLogged = m_Seeded = m_ReplayEmpty = false;
            ResetSlides();
            ResetLook();   // the visible controlled release (SkiHazardSystem.Look.cs)
            ResetMorning();   // the avalanche morning (SkiHazardSystem.Morning.cs)
            ResetCannons();
            ResetLoads();   // the snow load (SkiHazardSystem.Load.cs)
            ResetStorm();
            m_FactsVersion = m_FactsCatalog = m_SeenCatalog = m_SeenRecomputes = m_SeenClimate = m_ReplayClimate = int.MinValue;
            m_SeenFrequency = 0;
            m_CoverSig = 0;
            m_CoverSigValid = false;
            m_LastHour = int.MinValue;
            m_NextExpiry = 0;
            m_Memo.Clear();
            m_Reason.Clear();
            m_AreaDanger.Clear();
            m_AreaCause.Clear();
            m_AreaCoverage.Clear();
            m_UsedM2Of.Clear();
            m_OpenSteep.Clear();
            m_CoverageLine.Clear();
            m_HqOf.Clear();
            m_Covered.Clear();
            m_Passes = m_CoverageChecks = m_CoverageBuilds = m_CoverageSkips = m_ScaleRefreshes = m_Added = m_Controls = m_RiskCloses =
                m_Reopens = m_Published = m_ExpertsHeld = 0;
            m_PassMaxMs = m_CoverMaxMs = m_ScaleMaxMs = m_ReplayMaxMs = 0.0;
            m_PassMs.Clear();
            m_Owed = HazardRules.Owed.None;
            m_Slices = m_ClockDefers = 0;
            m_PreMs = m_FactsMs = m_ForestMs = m_ScalesMs = m_ReplayMs = m_CoverMs = m_FirstPassMs = m_StormMs = m_SizesMs = m_WorstSliceMs = 0.0;
            m_HeightsWaitMs = -1.0;
            m_Version++;
        }

        /// <summary>The first pass of a load stops after this step and goes on at the next update (HazardRules.SliceFirstPass). Every step's own
        /// "due" test still holds then. Until the pass has run, the saved closures expire as in the ready wait.</summary>
        private bool StopsHere(bool firstPass, long tStart, uint now)
        {
            double spent = SkiFrameCost.Ms(tStart);
            if (!HazardRules.SliceFirstPass(firstPass, spent, m_Slices))
                return false;
            m_Slices++;
            m_WorstSliceMs = Math.Max(m_WorstSliceMs, spent);
            if (m_Passes == 0)
                ExpireSeeded(now);
            return true;
        }

        // ------------------------------------------------------------------------------------------------ hub reads

        /// <summary>The city's Natural disasters setting (vanilla CityConfigurationSystem.naturalDisasters, saved with the city). The
        /// slide gate reads it; the arm logs it.</summary>
        internal bool NaturalDisastersOn => m_CityConfig != null && m_CityConfig.naturalDisasters;

        // ------------------------------------------------------------------------------------------------ the pass

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiHazardSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            long tStart = Stopwatch.GetTimestamp();   // the [clock] line's step times: a few timestamps per update
            try
            {
                if (!m_TrackSwept)
                    SweepTracks();   // TrackLane is saved; lanes left at half speed by a save mid-debris go back to full (hazards on or off)
                bool on = On;
                if (on != m_SeenOn)
                {
                    m_SeenOn = on;
                    m_Version++;
                    m_LastHour = int.MinValue;   // a pass at once when it comes on
                    if (!on)
                        m_Reason.Clear();        // no stale reason when it comes back on before the next pass
                    Mod.Log.Info($"Hazard [switch] mountain hazards {(on ? "on" : "off (every trail reads the player's Close only)")}");
                    NoteDebrisLifts(on ? "debris close back (Mountain hazards on)" : "debris close off (Mountain hazards off)");
                    if (!on)
                    {
                        ClearDecks();   // no slide shows with the hazards off
                        ClearMornings();
                        ClearLoads();
                    }
                    if (!on && m_StormHeld.Count > 0)
                        DropStormHolds("Mountain hazards off");
                }
                if (!on)
                    return;
                if (s_TestAvalancheRequested)
                    ServeTestAvalanche();   // the developer button (Options > Diagnostics)
                if (!m_Seeded)
                    SeedReasons(m_Simulation.frameIndex);   // saved closures read closed from the load
                bool active = m_Attraction.IsActive;
                if (!HazardRules.ReadyToPass(active, m_Attraction.RecomputeCount, m_Catalog.IsArmed && m_Catalog.Rebuilds > 0))
                {
                    ExpireSeeded(m_Simulation.frameIndex);   // a stalled pass never holds a saved Control closure shut
                    if (!m_WaitLogged)
                    {
                        m_WaitLogged = true;
                        Mod.Log.Info("Hazard [armed] waiting for the patrol lists and the run catalog (no pass before them: saved control " +
                                     "times and closures stay as saved)");
                    }
                    return;
                }
                if (!active && !m_InactiveLogged)
                {
                    m_InactiveLogged = true;
                    Mod.Log.Info("Hazard [coverage] the attraction model is inactive (no lodge yet): every run reads not covered by patrol");
                }
                if (!m_SkiDays.TryHazardClimate(out float[] precip, out float[] ambient, out int hourNow, out float baseH, out float lapse,
                        out float freezing))
                {
                    ExpireSeeded(m_Simulation.frameIndex);
                    return;
                }
                uint now = m_Simulation.frameIndex;
                int frequency = SkiResortSettings.HazardFrequencyPctOf(Mod.Settings);
                if (!m_ArmLogged)
                {
                    m_ArmLogged = true;
                    SkiLog.Armed("Hazard [armed]", $"Hazard [armed] frequency {frequency} %, the city's Natural disasters {(NaturalDisastersOn ? "on" : "off")} " +
                                 $"(slides included), climate table {precip.Length} hours, danger from {AvalancheRules.LoadFromCm:F0} cm " +
                                 $"of settled 24 h new snow, closing at {AvalancheRules.CloseCm:F0} cm");
                    m_ClockPending = true;   // the "Hazard [clock]" line, written after the first facts and anchors with their times
                }
                bool firstPass = m_Passes == 0;
                m_PreMs += SkiFrameCost.Ms(tStart);   // the sweep, the seed, the ready test and the climate read
                if (StopsHere(firstPass && m_Slices == 0, tStart, now))
                    return;
                int catalog = ((IRunSource)m_Catalog).Version;
                bool facts = m_Trails.Version != m_FactsVersion || catalog != m_FactsCatalog;
                bool anchorsDue = facts || (m_Owed & HazardRules.Owed.Forest) != 0 || hourNow / 24 != m_AnchorDay;
                // No main-thread wait for the static search tree's writer. While its job runs, this update is skipped (the facts,
                // the anchors and the pass go together), at most TreeDeferCap times in a row. Measurement diagnostics keep the old waits
                // and time them (the clock line).
                bool measure = m_ClockPending && SkiResortSettings.DiagnosticsOn;
                if (anchorsDue && !measure && HazardRules.DeferForTree(StaticTreeReady(), m_TreeDeferred))
                {
                    m_TreeDeferred++;
                    m_TreeDefersTotal++;
                    if (m_Passes == 0)
                        ExpireSeeded(now);   // no pass yet this load: the saved closures expire as in the ready wait
                    else if (m_NextExpiry != 0 && !AvalancheRules.FrameAfter(m_NextExpiry, now))
                        Expire(now);
                    return;
                }
                if (m_ClockPending)
                    m_ClockDefers += m_TreeDeferred;
                m_TreeDeferred = 0;
                if (facts)
                {
                    if (measure)
                    {
                        long tw = Stopwatch.GetTimestamp();
                        m_Terrain.GetHeightData(true);   // perf-sync-ok: Measurement diagnostics only, the first pass: the old wait, timed
                        m_HeightsWaitMs = SkiFrameCost.Ms(tw);
                    }
                    long tf = Stopwatch.GetTimestamp();
                    RebuildFacts(catalog);
                    m_Owed = HazardRules.Owed.All;
                    m_FactsMs += SkiFrameCost.Ms(tf);
                }
                // Storm holds (SkiHazardSystem.Storm.cs) read the facts and the climate only. So a hold is back at the first facts of a load, not
                // after the last slice.
                long tst = Stopwatch.GetTimestamp();
                StormTick(hourNow, frequency, precip);
                m_StormMs += SkiFrameCost.Ms(tst);
                if (facts && StopsHere(firstPass, tStart, now))
                    return;
                if (anchorsDue)
                {
                    m_AnchorDay = hourNow / 24;
                    long ta = Stopwatch.GetTimestamp();
                    RefreshAnchors();   // The forest anchor, at a trail edit and once a game day (SkiHazardSystem.Forest.cs)
                    HazardRules.Take(ref m_Owed, HazardRules.Owed.Forest);
                    m_ForestMs += SkiFrameCost.Ms(ta);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                long ts = Stopwatch.GetTimestamp();
                int climate = m_SkiDays.HazardClimateGeneration;
                bool scales = HazardRules.Take(ref m_Owed, HazardRules.Owed.Scales) || climate != m_SeenClimate;
                if (scales)
                {
                    m_SeenClimate = climate;
                    RefreshStormScales(precip, ambient, baseH, lapse, freezing);
                    m_ScalesMs += SkiFrameCost.Ms(ts);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                long tc = Stopwatch.GetTimestamp();
                int recomputes = m_Attraction.RecomputeCount;
                bool coverage = false;
                int cannons = m_Cannons.Read();
                if (HazardRules.Take(ref m_Owed, HazardRules.Owed.Coverage) || catalog != m_SeenCatalog || recomputes != m_SeenRecomputes || cannons != m_SeenCannons)
                {
                    m_SeenCannons = cannons;
                    m_SeenCatalog = catalog;
                    m_SeenRecomputes = recomputes;
                    coverage = RebuildCoverage();
                    coverage |= TakeCannons();   // after it: a cannon works beside the patrol
                    NoteHubFacts();   // A coverage percent can move with no trail changing its cover
                    m_CoverMs += SkiFrameCost.Ms(tc);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                if (firstPass)
                {
                    // the largest slides of all trails with deep snow, which the pass would read at once
                    long tz = Stopwatch.GetTimestamp();
                    while (LargeOn && SkiFrameCost.Ms(tStart) < HazardRules.SliceMs && WarmSize())
                    {
                    }
                    m_SizesMs += SkiFrameCost.Ms(tz);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                long tp = Stopwatch.GetTimestamp();
                bool hourStep = hourNow != m_LastHour || frequency != m_SeenFrequency;
                if (hourStep || coverage || scales)
                {
                    m_LastHour = hourNow;
                    m_SeenFrequency = frequency;
                    Pass(now, precip, ambient, hourNow, baseH, lapse, freezing, frequency);
                    if (firstPass)
                        m_FirstPassMs = SkiFrameCost.Ms(tp);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                else if (m_NextExpiry != 0 && !AvalancheRules.FrameAfter(m_NextExpiry, now))
                {
                    Expire(now);
                }
                long tr = Stopwatch.GetTimestamp();
                if ((HazardRules.Take(ref m_Owed, HazardRules.Owed.Replay) && m_ReplayEmpty) || climate != m_ReplayClimate)
                {
                    // After the pass, because it only writes the log: a dangerous trail closes one slice earlier.
                    // A city with no trail at the arm logs its replay on the first facts rebuild that has terrain.
                    bool first = climate != m_ReplayClimate;
                    m_ReplayClimate = climate;
                    m_ReplayEmpty = !LogReplay(precip, ambient, baseH, lapse, freezing, frequency, first);
                    m_ReplayMs += SkiFrameCost.Ms(tr);
                    if (StopsHere(firstPass, tStart, now))
                        return;
                }
                DeckTick(now);   // the snow on hit bridge decks (SkiHazardSystem.Deck.cs)
                MorningTick(now);   // the avalanche morning (SkiHazardSystem.Morning.cs)
                LoadTick(now);      // the large blasts of a high snow load (SkiHazardSystem.Load.cs)
                // The [clock] line: written when the first pass has ended, with every step's time, so a wait or a first-call compile shows where it is
                if (m_ClockPending)
                {
                    m_ClockPending = false;
                    m_WorstSliceMs = Math.Max(m_WorstSliceMs, SkiFrameCost.Ms(tStart));
                    double all = m_PreMs + m_FactsMs + m_ForestMs + m_ScalesMs + m_ReplayMs + m_CoverMs + m_FirstPassMs + m_StormMs + m_SizesMs;
                    Mod.Log.Info($"Hazard [clock]: the first pass of this load at climate hour {hourNow} (game load {s_GameLoads} of this " +
                                 $"process: a step much faster on a later load paid first-call compilation, not a wait); {all:F2} ms in " +
                                 $"all over {m_Slices + 1} update(s), at most {m_WorstSliceMs:F2} ms in one: before the facts {m_PreMs:F2}, facts {m_FactsMs:F2} " +
                                 $"(heights read without a wait), forest {m_ForestMs:F2} (static tree " +
                                 (m_LastTreeReady ? (m_ClockDefers == 0 ? "ready at the first look" : $"ready after {m_ClockDefers} skipped update(s) of {Interval} frames")
                                                  : $"not ready after {m_ClockDefers} skipped update(s): waited {m_LastTreeWaitMs:F2} ms") + "), " +
                                 $"storm scales {m_ScalesMs:F2}, largest slides {m_SizesMs:F2}, replay {m_ReplayMs:F2}, coverage {m_CoverMs:F2}, pass {m_FirstPassMs:F2}, " +
                                 $"storm {m_StormMs:F2} ms" +
                                 (measure ? $"; Measurement diagnostics, the old waits timed: heights {m_HeightsWaitMs:F2} ms, static tree {m_LastTreeWaitMs:F2} ms" : ""));
                }
            }
            catch (Exception e)
            {
                TurnOff(e);
            }
        }

        /// <summary>After a fault in the pass or in a count (CountTick): no hazards until the next load.</summary>
        private void TurnOff(Exception e)
        {
            m_Disabled = true;
            m_Run = null;
            m_Reason.Clear();
            ClearMornings();
            ClearLoads();
            m_Version++;
            Mod.Log.Error($"!!! Hazard: {e.GetType().Name}: {e.Message} — mountain hazards are off until the next load (every trail " +
                          $"reads the player's Close only)\n{e.StackTrace}");
        }

        /// <summary>Per trail: kind, gate, plan area, top, the start zone's height and the terrain term (the profile on today's terrain).
        /// Runs on a trail edit and on the catalog's rating revision (terraforming re-rates the runs).
        /// The heights are read without a wait: GetHeightData(true) waited for a pending GPU readback and every job that reads the
        /// heights (TerrainSystem.cs:2733-2747, 1.7.0f1), part of a 38-78 ms first pass on the 1M city. The pass runs only after the catalog
        /// rebuilt (HazardRules.ReadyToPass), and the catalog rates with a waited read (TrailRunSource), so these CPU heights are at least as
        /// new as the ratings the facts follow. What can differ is a lot or terrain change still in its readback, as for every vanilla job.</summary>
        private void RebuildFacts(int catalog)
        {
            m_FactsVersion = m_Trails.Version;
            m_FactsCatalog = catalog;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var live = new HashSet<Entity>();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                live.Add(e.Entity);
                TrailProfile p = m_Trails.ProfileOf(e.Shape, waitForPending: false);   // no wait: see the summary of RebuildFacts
                float startY = p.TopM;
                float2 release = default, zoneEnd = default;
                float zoneBottomY = p.TopM, zoneTopY = p.TopM;
                bool hasRelease = false;
                if (p.SteepToM > p.SteepFromM)
                {
                    float[] arc = TrailRules.Arc(e.Shape.Pos);
                    release = TrailRules.PointAt(e.Shape.Pos, arc, p.SteepFromM);
                    zoneEnd = TrailRules.PointAt(e.Shape.Pos, arc, p.SteepToM);
                    hasRelease = true;
                    float[] y = m_Trails.HeightsAt(new[] { release, zoneEnd }, waitForPending: false);
                    startY = 0.5f * (y[0] + y[1]);
                    zoneBottomY = math.min(y[0], y[1]);
                    zoneTopY = math.max(y[0], y[1]);
                }
                bool known = m_Memo.TryGetValue(e.Entity, out TrailMemo old);
                m_Memo[e.Entity] = new TrailMemo
                {
                    Gate = e.Gate,
                    Kind = e.Trail.m_Kind,
                    Terrain = AvalancheRules.Terrain(p.MaxGrade, e.Trail.m_Kind),
                    StartY = startY,
                    Grade = p.MaxGrade,
                    AreaM2 = p.AreaM2,
                    TopM = p.TopM,
                    BottomM = p.BottomM,
                    Top = e.Shape.Pos[0],
                    H = old.H,
                    PrevH = known ? old.PrevH : double.NaN,
                    StormScale = old.StormScale,
                    LoadM = old.LoadM,
                    Covered = old.Covered,
                    Cannon = old.Cannon,
                    CannonOnly = old.CannonOnly,
                    TopXCm = (int)math.round(e.Shape.Pos[0].x * 100f),
                    TopZCm = (int)math.round(e.Shape.Pos[0].y * 100f),
                    Release = release,
                    HasRelease = hasRelease,
                    ZoneEnd = zoneEnd,
                    ZoneBottomY = zoneBottomY,
                    ZoneTopY = zoneTopY,
                    ZoneHalfWidthM = 0.5f * p.MaxWidthM + HazardWorldRules.AnchorEdgeM,
                    Anchor = known ? old.Anchor : 1f,   // Recounted right after the rebuild (RefreshAnchors)
                };
            }
            m_Gone.Clear();
            foreach (Entity t in m_Memo.Keys)
                if (!live.Contains(t))
                    m_Gone.Add(t);
            foreach (Entity t in m_Gone)
            {
                m_Memo.Remove(t);
                m_High.Remove(t);
                if (m_Reason.Remove(t))
                    m_Version++;
            }
        }

        /// <summary>Per trail: the storm scale of its start zone (the year's second storm capped just under the closing new snow;
        /// AvalancheRules.StormScaleAt: a few walks over the year table per trail).</summary>
        private void RefreshStormScales(float[] precip, float[] ambient, float baseH, float lapse, float freezing)
        {
            long t0 = Stopwatch.GetTimestamp();
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                TrailMemo m = kv.Value;
                m.StormScale = AvalancheRules.StormScaleAt(precip, ambient, m.StartY, baseH, lapse, freezing, out _, out _);
                m_Memo[kv.Key] = m;
            }
            m_ScaleRefreshes++;
            m_ScaleMaxMs = Math.Max(m_ScaleMaxMs, SkiFrameCost.Ms(t0));
        }

        /// <summary>"Hazard [replay]": per ski area, at its highest trail start zone, the city's own year table through the rules
        /// (AvalancheRules.ReplaySeason): risk-closure days of an uncovered trail and control days of a patrolled one per terrain band. The
        /// live check of the tuning target (an uncovered T 0.8 trail closes on about one day a season at most).</summary>
        private bool LogReplay(float[] precip, float[] ambient, float baseH, float lapse, float freezing, int frequency, bool logEmpty)
        {
            long t0 = Stopwatch.GetTimestamp();
            var top = new Dictionary<Entity, float>();
            foreach (TrailMemo m in m_Memo.Values)
            {
                if (m.Gate == Entity.Null || m.Terrain <= 0f)
                    continue;
                top[m.Gate] = top.TryGetValue(m.Gate, out float y) ? Math.Max(y, m.StartY) : m.StartY;
            }
            if (top.Count == 0)
            {
                if (logEmpty)
                    Mod.Log.Info($"Hazard [replay] no avalanche terrain yet (no trail with a start zone); climate table {precip.Length} hours; " +
                                 "the replay follows with the first steep trail");
                return false;
            }
            var sb = new StringBuilder(256);
            foreach (KeyValuePair<Entity, float> a in top)
            {
                sb.Clear();
                AvalancheRules.ReplayResult first = default, last = default;
                for (int b = 0; b < ReplayBands.Length; b++)
                {
                    AvalancheRules.ReplayResult u = AvalancheRules.ReplaySeason(ambient, precip, a.Value, baseH, lapse, freezing, ReplayBands[b],
                        frequency, false);
                    AvalancheRules.ReplayResult c = AvalancheRules.ReplaySeason(ambient, precip, a.Value, baseH, lapse, freezing, ReplayBands[b],
                        frequency, true);
                    if (b == 0)
                        first = u;
                    last = u;
                    sb.Append(b == 0 ? "" : "; ").Append($"T {ReplayBands[b]:F1}: uncovered closed {u.ClosedDays} d ({u.Episodes} episode(s), " +
                                                         $"{u.ClosedLiftHours:F1} lift h, days {u.ClosedDayList}), patrolled control " +
                                                         $"{c.ControlDays} d ({c.ControlLiftHours:F1} lift h)");
                }
                Mod.Log.Info($"Hazard [replay] ski area {a.Key.Index}:{a.Key.Version} start zone {a.Value:F0} m over {precip.Length} h (settled 24 h " +
                             $"new snow: storms {first.Peak1:F0} and {first.Peak2:F0} cm, storm cap {AvalancheRules.SecondStormCm:F1} cm: storm scale " +
                             $"{first.StormScale:F3}, scaled {first.Peak1 * first.StormScale:F1} and {first.Peak2 * first.StormScale:F1} cm against the closing " +
                             $"{AvalancheRules.CloseCm:F0} cm; T 1.0 words {last.Low} Low, {last.Moderate} Moderate, {last.Considerable} Considerable, " +
                             $"{last.High} High, {last.Extreme} Extreme days), " +
                             $"{first.SnowHours} snow-hours, frequency {frequency} %: {sb}");
            }
            m_ReplayMaxMs = Math.Max(m_ReplayMaxMs, SkiFrameCost.Ms(t0));
            return true;
        }

        /// <summary>Per ski area: its member runs (catalog rows, cat tracks out) against its active patrol buildings. Skips the assignment
        /// when the signature of every input is unchanged. True when a trail's covered flag changed (or the first build).</summary>
        private bool RebuildCoverage()
        {
            long t0 = Stopwatch.GetTimestamp();
            m_CoverageChecks++;
            foreach (List<int> l in m_GateRuns.Values)
                l.Clear();
            m_CoverRuns.Clear();
            m_CoverRunEntities.Clear();
            ulong sig = SkiRunRatingRules.FnvOffset;
            IRunSource runs = m_Catalog;
            int n = runs.Count;
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = runs.Get(i);
                if (!v.Bound || v.Gate == Entity.Null || v.Kind < 0 || !RunKindRules.CountsTowardResort(v.Kind) ||
                    RunFeatures.FromKind(v.Kind).IsCatTrack)
                    continue;
                m_Memo.TryGetValue(v.Run, out TrailMemo m);
                if (!m_GateRuns.TryGetValue(v.Gate, out List<int> list))
                    m_GateRuns[v.Gate] = list = new List<int>();
                list.Add(m_CoverRuns.Count);
                var run = new PatrolCoverageRules.Run
                {
                    Id = v.Run.Index, TopXz = v.Top, AreaM2 = v.AreaM2, Terrain = m.Terrain, Exposure = 0f, Grade = m.Grade,
                };
                m_CoverRuns.Add(run);
                m_CoverRunEntities.Add(v.Run);
                sig = MixEntity(sig, v.Gate);
                sig = MixEntity(sig, v.Run);
                sig = MixRun(sig, run);
            }
            foreach (KeyValuePair<Entity, List<int>> pair in m_GateRuns)
            {
                if (!m_GatePatrols.TryGetValue(pair.Key, out List<PatrolCoverageRules.Patrol> patrols))
                    m_GatePatrols[pair.Key] = patrols = new List<PatrolCoverageRules.Patrol>(4);
                patrols.Clear();
                if (pair.Value.Count == 0)
                    continue;
                m_Attraction.CopyActivePatrols(pair.Key, m_PatrolScratch, m_PatrolXzScratch);
                sig = MixEntity(sig, pair.Key);
                for (int k = 0; k < m_PatrolScratch.Count; k++)
                {
                    Entity b = m_PatrolScratch[k];
                    float2 xz = m_PatrolXzScratch[k];
                    if (!m_HqOf.TryGetValue(b, out bool hq))
                    {
                        // The prefab never changes for a live entity (a rebuilt building is a new entity): read once
                        hq = EntityManager.TryGetComponent(b, out PrefabRef pr) && m_Prefabs.GetPrefabName(pr.m_Prefab) == SkiCatalog.Names.PatrolHQ;
                        m_HqOf[b] = hq;
                    }
                    patrols.Add(new PatrolCoverageRules.Patrol { Id = b.Index, Xz = xz, Hq = hq });
                    sig = MixEntity(sig, b);
                    sig = SkiRunRatingRules.Mix(sig, math.asuint(xz.x));
                    sig = SkiRunRatingRules.Mix(sig, math.asuint(xz.y));
                    sig = SkiRunRatingRules.Mix(sig, hq ? 1u : 0u);
                }
            }
            sig = SkiRunRatingRules.Mix(sig, (uint)m_CoverRuns.Count);
            if (m_CoverSigValid && sig == m_CoverSig)
            {
                m_CoverageSkips++;
                return false;
            }
            m_CoverSig = sig;
            m_CoverSigValid = true;

            var wasCovered = new HashSet<Entity>(m_Covered);
            m_Covered.Clear();
            m_UsedM2Of.Clear();
            m_OpenSteep.Clear();
            var areaRuns = new List<PatrolCoverageRules.Run>();
            var areaIdx = new List<int>();
            foreach (KeyValuePair<Entity, List<int>> pair in m_GateRuns)
            {
                if (pair.Value.Count == 0)
                {
                    m_AreaCoverage.Remove(pair.Key);
                    continue;
                }
                areaRuns.Clear();
                areaIdx.Clear();
                foreach (int k in pair.Value)
                {
                    areaRuns.Add(m_CoverRuns[k]);
                    areaIdx.Add(k);
                }
                List<PatrolCoverageRules.Patrol> patrols = m_GatePatrols[pair.Key];
                int huts = 0, hqs = 0;
                foreach (PatrolCoverageRules.Patrol p in patrols)
                {
                    if (p.Hq) hqs++; else huts++;
                }
                if (m_Assigned.Length < areaRuns.Count)
                {
                    m_Assigned = new double[areaRuns.Count * 2];
                    m_CoveredScratch = new bool[areaRuns.Count * 2];
                }
                if (m_PatrolUsed.Length < patrols.Count)
                    m_PatrolUsed = new double[patrols.Count * 2];
                double share = PatrolCoverageRules.Assign(areaRuns, patrols, m_Assigned, m_CoveredScratch, m_PatrolUsed);
                m_AreaCoverage[pair.Key] = share;
                for (int p = 0; p < patrols.Count; p++)
                    m_UsedM2Of[patrols[p].Id] = m_PatrolUsed[p];
                int coveredRuns = 0, openSteep = 0;
                for (int i = 0; i < areaRuns.Count; i++)
                {
                    if (!m_CoveredScratch[i])
                    {
                        openSteep += areaRuns[i].Terrain > 0f ? 1 : 0;
                        continue;
                    }
                    coveredRuns++;
                    m_Covered.Add(m_CoverRunEntities[areaIdx[i]]);
                }
                m_OpenSteep[pair.Key] = openSteep;
                string line = $"{PatrolCoverageRules.Pct(share)} % ({coveredRuns} of {areaRuns.Count} runs covered; {huts} hut(s), {hqs} HQ(s) active)";
                if (!m_CoverageLine.TryGetValue(pair.Key, out string was) || was != line)
                {
                    m_CoverageLine[pair.Key] = line;
                    Mod.Log.Info($"Hazard [coverage] ski area {pair.Key.Index}:{pair.Key.Version}: {line}");
                }
            }
            bool changed = m_CoverageBuilds == 0 || !wasCovered.SetEquals(m_Covered);
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                TrailMemo m = kv.Value;
                m.Covered = m_Covered.Contains(kv.Key);
                m_Memo[kv.Key] = m;
            }
            m_CoverageBuilds++;
            m_CoverMaxMs = Math.Max(m_CoverMaxMs, SkiFrameCost.Ms(t0));
            return changed;
        }

        private static ulong MixEntity(ulong h, Entity e) => SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(h, (uint)e.Index), (uint)e.Version);

        private static ulong MixRun(ulong h, in PatrolCoverageRules.Run r)
        {
            h = SkiRunRatingRules.Mix(h, math.asuint(r.TopXz.x));
            h = SkiRunRatingRules.Mix(h, math.asuint(r.TopXz.y));
            h = SkiRunRatingRules.Mix(h, math.asuint((float)r.AreaM2));
            h = SkiRunRatingRules.Mix(h, math.asuint(r.Terrain));
            return SkiRunRatingRules.Mix(h, math.asuint(r.Grade));
        }

        private void Pass(uint now, float[] precip, float[] ambient, int hourNow, float baseH, float lapse, float freezing, int frequency)
        {
            long t0 = Stopwatch.GetTimestamp();
            double hourOfDay = SkiDayRules.HourOf(m_Time.normalizedTime);
            int dayKey = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            bool changed = false;
            int controlsNow = 0;
            m_NextExpiry = 0;
            m_ControlledNow.Clear();
            bool dawn = CannonsCanFire(hourOfDay);
            m_AreaDanger.Clear();
            m_AreaCause.Clear();
            // First every trail's danger and the areas' (the experts' hold reads the area's danger at the morning decision), then the steps
            m_PassTrails.Clear();
            foreach (KeyValuePair<Entity, TrailMemo> kv in m_Memo)
            {
                Entity trail = kv.Key;
                TrailMemo m = kv.Value;
                if (!EntityManager.Exists(trail) || EntityManager.HasComponent<Deleted>(trail))
                    continue;
                int armedFrame = EntityManager.TryGetComponent(trail, out SkiTrailHazard had) ? had.m_ArmFrame : (int)now;   // a new one arms now
                int armed = AvalancheRules.ArmedHours(now, armedFrame);
                AvalancheRules.Weather(precip, ambient, hourNow, armed, m.StartY, baseH, lapse, freezing, out double newCm, out int warm);
                double hNow = AvalancheRules.DangerOf(m.Terrain * m.Anchor, newCm, warm, m.StormScale, frequency);   // X the forest anchor
                m_PassTrails.Add(new KeyValuePair<Entity, double>(trail, hNow));
                // Only an area with a trail that can slide has a danger word
                if (m.Gate != Entity.Null && m.Terrain > 0f && (!m_AreaDanger.TryGetValue(m.Gate, out double d) || hNow > d))
                {
                    m_AreaDanger[m.Gate] = hNow;
                    m_AreaNewCm[m.Gate] = newCm;
                    m_AreaCause[m.Gate] = AvalancheRules.CauseOf(hNow, newCm, warm, m.StormScale);
                }
            }
            m_PatrolRests.Clear();
            m_HoldsMoved = false;
            foreach (KeyValuePair<Entity, double> pt in m_PassTrails)
            {
                Entity trail = pt.Key;
                double h = pt.Value;
                if (!m_Memo.TryGetValue(trail, out TrailMemo m))
                    continue;
                SkiTrailHazard hz;
                if (!EntityManager.TryGetComponent(trail, out hz))
                {
                    // A structural change (the other: a slide's record, WriteSlide): the first pass of a load on an old save and a new trail (PIPELINE)
                    hz = SkiTrailHazard.New((int)now); // SPARE-OK: New() only when the trail has no hazard yet
                    EntityManager.AddComponentData(trail, hz);
                    m_Added++;
                }
                HazardState before = hz.State;
                m.LoadM = LoadStep(trail, m, TrailHazardEditRules.Lies(hz, now), precip, ambient, hourNow, baseH, lapse, freezing);   // SkiHazardSystem.Load.cs
                bool held = HoldStep(trail, m, hz, now, dayKey);
                double areaH = m.Gate != Entity.Null && m_AreaDanger.TryGetValue(m.Gate, out double ad) ? ad : double.NaN;
                bool experts = m.Covered && !m.CannonOnly && m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Band == (sbyte)SlopeBand.DoubleBlack;
                HazardState after = held ? SlopeLoadRules.Held(before, now, dayKey)
                    : m.CannonOnly ? CannonDayRules.Step(before, h, dawn && CannonFiresFor(trail, m), now, hourOfDay, dayKey, m.LoadM >= SlopeLoadRules.RoutineM)
                    : AvalancheRules.Step(before, h, m.PrevH, m.Covered, now, hourOfDay, dayKey, areaH, experts);
                if (experts && AvalancheRules.ExpertsHeld(true, areaH) && (after.Flags & AvalancheRules.FlagControlToday) != 0 && before.DayKey != after.DayKey)
                    m_ExpertsHeld++;
                if (after.Flags != before.Flags || after.UntilFrame != before.UntilFrame || after.DayKey != before.DayKey)
                    EntityManager.SetComponentData(trail, hz.WithState(after));
                if (!held && (after.Flags & AvalancheRules.FlagControlToday) != 0 && before.DayKey != after.DayKey)
                {
                    m_ControlledNow.Add(trail);
                    controlsNow++;
                    m_Controls++;
                    if (m.Gate != Entity.Null && m.Terrain > 0f && !m.CannonOnly)   // Only an area with a trail that can slide has a danger word
                        m_ControlsByGate[m.Gate] = m_ControlsByGate.TryGetValue(m.Gate, out int perArea) ? perArea + 1 : 1;
                }
                bool riskWas = (before.Flags & AvalancheRules.FlagRiskClosed) != 0, riskNow = (after.Flags & AvalancheRules.FlagRiskClosed) != 0;
                if (riskNow && !riskWas)
                    m_RiskCloses++;
                else if (riskWas && !riskNow)
                    m_Reopens++;
                changed |= SetReason(trail, AvalancheRules.ReasonOf(after, now), h, m.Covered);
                if (AvalancheRules.FrameAfter(after.UntilFrame, now) &&
                    (m_NextExpiry == 0 || (int)((uint)after.UntilFrame - (uint)m_NextExpiry) < 0))
                    m_NextExpiry = after.UntilFrame;
                m.PrevH = h;
                m.H = h;
                m_Memo[trail] = m;
                changed |= SlideStep(trail, m, now, hourOfDay, dayKey, frequency);   // SkiHazardSystem.Slide.cs
                changed |= DaySlideStep(trail, m, now, hourOfDay, dayKey);           // daytime slides (SkiHazardSystem.Daytime.cs)
                ControlStep(trail, m, now, hourOfDay, dayKey);                       // the visible controlled release, a look only (SkiHazardSystem.Look.cs)
                ClearRoutine(trail, m, hourOfDay);                                   // the patrol on a morning without a closure (SkiHazardSystem.Load.cs)
                NoteDebrisExpiry(trail, now);
            }
            changed |= m_HoldsMoved;
            changed |= ExpireLifts(now);
            RoadTick(now);   // roads cleared by a crew or the fallback (SkiHazardSystem.Roads.cs)
            ForecastRises(precip, ambient, hourNow, baseH, lapse, freezing, frequency, hourOfDay, now);
            m_CannonOnTime.Clear();
            changed |= CannonStep(now, dayKey, m_CannonOnTime);
            if (controlsNow > 0)
                Mod.Log.Info($"Hazard [event] Avalanche control: {controlsNow} trail(s) open late (day {dayKey}, {hourOfDay:F1} h); " +
                             $"Experts-only trails held past the others {m_ExpertsHeld} time(s) this load (area danger Considerable: " +
                             $"+{AvalancheRules.ExpertsHoldHours:F0} h, High or above: closed until {SkiDayRules.NightCloseHour:F0}:00)");
            foreach (KeyValuePair<Entity, int> area in m_ControlsByGate)   // The ledger kind 11, one event per ski area
            {
                int late = area.Value - (m_CannonOnTime.TryGetValue(area.Key, out int onTime) ? onTime : 0);
                if (late > 0)
                    SkiResortDaySystem.Current?.NoteHazardEvent(area.Key, SkiDayEventKind.AvalancheControl, area.Key, late);
            }
            m_ControlsByGate.Clear();
            if (changed)
                Published();
            NoteHubFacts();
            m_MorningDue = true;
            m_Passes++;
            double ms = SkiFrameCost.Ms(t0);
            m_PassMaxMs = Math.Max(m_PassMaxMs, ms);
            if (m_PassMs.Count < CostReportPasses)
                m_PassMs.Add(ms);
            if (!m_CostLogged && m_PassMs.Count >= CostReportPasses)
            {
                m_CostLogged = true;
                var sorted = new List<double>(m_PassMs);
                sorted.Sort();
                Mod.Log.Info($"Hazard [cost] {m_Passes} passes over {m_Memo.Count} trails: pass p50 {sorted[sorted.Count / 2]:F3} ms, max " +
                             $"{m_PassMaxMs:F3} ms; coverage checks {m_CoverageChecks} (assignments {m_CoverageBuilds}, signature skips " +
                             $"{m_CoverageSkips}), max {m_CoverMaxMs:F3} ms, no Transform read; storm scales {m_ScaleRefreshes}, max " +
                             $"{m_ScaleMaxMs:F3} ms; replay max {m_ReplayMaxMs:F3} ms; closure changes published {m_Published}, recomputes " +
                             $"requested 0 (the score never reads a hazard); no per-frame work; components added {m_Added}, controls " +
                             $"{m_Controls}, risk closures {m_RiskCloses}, reopenings {m_Reopens}; {SlideCounters()}; {StormCounters()}; {LoadCounters()}");
            }
        }

        /// <summary>Between hourly passes: a control or rise closure whose until frame passed reopens (no danger recomputed).</summary>
        private void Expire(uint now)
        {
            bool changed = false;
            m_NextExpiry = 0;
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                if (!EntityManager.TryGetComponent(kv.Key, out SkiTrailHazard hz))
                    continue;
                changed |= ClearDebrisIfDone(kv.Key, ref hz, now);
                HazardState s = hz.State;
                changed |= SetReason(kv.Key, AvalancheRules.ReasonOf(s, now), kv.Value.H, kv.Value.Covered);
                if (AvalancheRules.FrameAfter(s.UntilFrame, now) && (m_NextExpiry == 0 || (int)((uint)s.UntilFrame - (uint)m_NextExpiry) < 0))
                    m_NextExpiry = s.UntilFrame;
                NoteDebrisExpiry(kv.Key, now);
            }
            changed |= ExpireLifts(now);
            RoadTick(now);
            if (changed)
                Published();
        }

        private bool SetReason(Entity trail, HazardReason reason, double h, bool covered)
        {
            HazardReason was = m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
            if (was == reason)
                return false;
            if (reason == HazardReason.None)
                m_Reason.Remove(trail);
            else
                m_Reason[trail] = reason;
            if (m_Memo.TryGetValue(trail, out TrailMemo ledgerMemo))   // Closed for danger / open again reach the day ledger
                SkiResortDaySystem.Current?.NoteTrailHazard(ledgerMemo.Gate, trail, was, reason);
            string name = m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Name != null ? row.Name : $"trail {trail.Index}";
            string what = reason == HazardReason.Control ? "closed: avalanche control"
                : reason == HazardReason.Danger ? "closed: avalanche danger"
                : reason == HazardReason.Debris ? "closed: avalanche debris" : "open again";
            Mod.Log.Info($"Hazard [trail] \"{name}\" {what} (danger {h:F2} {AvalancheRules.LevelOf(h)}, {(covered ? "covered" : "not covered")}, " +
                         $"was {was})");
            return true;
        }

        /// <summary>One version bump per pass (every closure change of the pass at once: one catalog rebuild, one graph build).
        /// No recompute: the score never reads a hazard.</summary>
        private void Published()
        {
            m_Version++;
            m_Published++;
        }

        // ------------------------------------------------------------------------------------------------ the hub

        /// <summary>The seam for the storm ledger events: the two "Hazard [event]" log sites (SkiHazardSystem.Storm.cs, "stopped: storm" and
        /// "open again") also call this with the lift's base station and held = true / false. <paramref name="levelLeft"/> = the storm level
        /// at an opening (0: the storm is over; above 0 it still holds the lifts of a weaker class: the hub reads "storm easing").
        /// No-op without the ledger.</summary>
        internal static void NoteStormEvent(Entity baseStation, bool held, int levelLeft = 0) =>
            SkiResortDaySystem.Current?.NoteHazardEvent(Entity.Null, held ? SkiDayEventKind.StormStop : SkiDayEventKind.StormOver, baseStation,
                                                        held ? 0 : Math.Max(0, levelLeft));

        /// <summary>Moves when anything the hub shows about hazards moves: a trail's reason (Version), an area's danger word or its coverage
        /// percent, the switch. The hub's stats rebuild reads it, like the catalog's Revision.</summary>
        internal static int HubVersion => Current != null ? Current.m_HubVersion + Current.m_Version : 0;

        private int m_HubVersion;
        private ulong m_HubSig;

        /// <summary>Hashes the per-area danger word, its cause and the coverage percent (order-free sums) and bumps HubVersion on a change.
        /// Cheap: a few areas. Called after a pass and after a coverage assignment.</summary>
        private void NoteHubFacts()
        {
            ulong h = 1469598103934665603UL;
            foreach (KeyValuePair<Entity, double> kv in m_AreaCoverage)
                h += SkiRunRatingRules.Mix(MixEntity(7UL, kv.Key), (uint)PatrolCoverageRules.Pct(kv.Value));
            foreach (KeyValuePair<Entity, double> kv in m_AreaDanger)
                h += SkiRunRatingRules.Mix(MixEntity(11UL, kv.Key), (uint)AvalancheRules.LevelOf(kv.Value));
            foreach (KeyValuePair<Entity, DangerCause> kv in m_AreaCause)
                h += SkiRunRatingRules.Mix(MixEntity(13UL, kv.Key), (uint)kv.Value);
            if (h == m_HubSig)
                return;
            m_HubSig = h;
            m_HubVersion++;
        }

        /// <summary>The hub's read of one area: the danger word 0..4 (-1 with the switch off, a trail-less area or before the first pass),
        /// what makes it and the coverage percent 0..100 (-1 off or not computed). One lookup each.</summary>
        internal void AreaHub(Entity sign, out int dangerLevel, out DangerCause dangerCause, out int coveragePct)
        {
            dangerLevel = -1;
            dangerCause = DangerCause.None;
            coveragePct = -1;
            if (!m_SeenOn || m_Disabled)
                return;
            if (m_AreaDanger.TryGetValue(sign, out double h))
                dangerLevel = (int)AvalancheRules.LevelOf(h);
            if (m_AreaCause.TryGetValue(sign, out DangerCause cause))
                dangerCause = cause;
            if (m_AreaCoverage.TryGetValue(sign, out double c))
                coveragePct = PatrolCoverageRules.Pct(c);
        }

        /// <summary>What a working patrol building covers (ha), and the ski area's trails with an avalanche start zone that neither the patrol nor a cannon covers. False while
        /// it is not known: hazards off, or the building does not work.</summary>
        internal static bool PatrolUse(Entity patrol, Entity sign, out double usedHa, out int openSteep)
        {
            usedHa = 0.0;
            openSteep = 0;
            if (!Live || !Current.m_SeenOn || !Current.m_UsedM2Of.TryGetValue(patrol.Index, out double m2))
                return false;
            usedHa = m2 / PatrolCoverageRules.M2PerHa;
            Current.m_OpenSteep.TryGetValue(sign, out openSteep);
            Current.m_CannonOnly.TryGetValue(sign, out int cannon);
            openSteep = Math.Max(0, openSteep - cannon);
            return true;
        }

        /// <summary>The area's danger word (DangerLevel) at the last hourly pass, -1 as AreaHub gives it. A ski patrol that the resort closed
        /// off-season opens on it (OffSeasonRules.PatrolWork): the danger is known whether a patrol is there or not.</summary>
        internal static int DangerWordOf(Entity sign)
        {
            int word = -1;
            Current?.AreaHub(sign, out word, out _, out _);
            return word;
        }

        /// <summary>The trails that avalanche danger keeps closed now, per ski area (SkiNewsSystem). Clears <paramref name="into"/>.</summary>
        internal void CountDanger(Dictionary<Entity, int> into)
        {
            into.Clear();
            if (!On)
                return;
            foreach (KeyValuePair<Entity, HazardReason> kv in m_Reason)
                if (kv.Value == HazardReason.Danger && m_Memo.TryGetValue(kv.Key, out TrailMemo m) && m.Gate != Entity.Null)
                    into[m.Gate] = (into.TryGetValue(m.Gate, out int n) ? n : 0) + 1;
        }

        /// <summary>DangerWordOf tells the truth: the first pass of this load has run, or no pass comes (hazards off, or an error).</summary>
        internal static bool DangerKnown => !Live || !Current.m_Armed || Current.m_Passes > 0;

        /// <summary>The hub's read of one trail: its reason, the clock minute (0..1439) the closure ends (-1 none or unknown) and the danger
        /// word 0..4 (-1 unknown: a cat track, a 1.0.x area, a trail with no start zone). <paramref name="nowFrame"/> and
        /// <paramref name="nowMinute"/> place the until frame on the clock.</summary>
        internal HazardReason TrailHub(Entity trail, uint nowFrame, double nowMinute, out int untilMinute, out int dangerLevel)
        {
            untilMinute = -1;
            dangerLevel = -1;
            if (!m_SeenOn || m_Disabled || trail == Entity.Null)
                return HazardReason.None;
            HazardReason reason = m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
            if (m_Passes > 0 && m_Memo.TryGetValue(trail, out TrailMemo m) && m.Terrain > 0f)   // before the first pass no danger is known
                dangerLevel = (int)AvalancheRules.LevelOf(m.H);
            if (reason != HazardReason.None && !(reason == HazardReason.Control && IsHeld(trail)) && EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
            {
                int until = reason == HazardReason.Debris ? hz.m_DebrisUntilFrame : hz.m_UntilFrame;
                untilMinute = AvalancheRules.MinuteOfFrame(until, nowFrame, nowMinute);
            }
            return reason;
        }
    }
}
