// Attraction model v2: ONE attraction score per ski area (one Welcome Sign). The pure SkiResortScore computes it from the area's
// own runs, lifts, active lodges and the sign's efficiency. The system writes it onto the area's active lodges so the game's tourism sum sees it.
// Write path: vanilla AttractionSystem (interval 16, GameSimulation) rewrites AttractivenessProvider every tick. This system is
// UpdateAfter<..., AttractionSystem>(GameSimulation) with the same interval (anchored systems inherit the offset). So our write
// lands in the same tick, right after, and wins. Nothing is serialized.
// The system requests recomputes structurally (watcher, bindings, census, settings) or softly (ratings, snow, state poll), never per
// frame. Transform reads (sign / station positions) happen only when due, through a read-only lookup (ReadTransform): no job sync point.
// Engine notes: EngineNotes/SkiResortAttractivenessSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static System.FormattableString;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem : GameSystemBase
    {
        // Tuning: cadence and logging only (the model's constants live in SkiResortScore)
        private static class Tuning
        {
            public const int PeriodicRefreshTicks = 256;   // backstop: 256 × 16 = 4,096 frames
            public const int StatePollTicks = 16;  // 256 frames
            public const int MinSoftGapTicks = 16;         // a soft request runs at most every 256 frames
            public const int RatingHoldMaxTicks = 1024;  // 16,384 frames ≈ 4.6 min at 1×
            public const float AreaLogWindowS = 10f;  // per-area LogWindow
            public const int CostReportRecomputes = 32;    // the [cost] line, once per load
            public const double CostWarnMs = 2.0;          // one WARN per load above this
            public const int DampedTicksToLog = 16;        // TO damping: consecutive ticks before the line
            // An efficiency-only change writes its area line only when A moves
            // by this much, or when the area wrote no line for EfficiencyLineQuietS of wall clock.
            public const int EfficiencyLineMinDeltaA = 2;
            public const float EfficiencyLineQuietS = 60f;
            // The score uses the sign's efficiency averaged over about one game day (262,144 frames / 16 = 16,384 ticks). Each sample is capped
            // at 1.0. The result is held to [0.25, 1.0]. Capped because a factor above 1 is a bonus the game gives for something else, not a
            // reason to amplify an attraction score. UNVERIFIED which factor gave the 1.16 seen in the field: EmployeeHappiness
            // (WorkProviderSystem.cs:269-270) or the ServiceBudget curve (CityServiceEfficiencySystem.cs:59).
            // The 0.25 floor: a sign swinging down to 44 % must not take the score to nothing in one sample.
            // Efficiency 0 (a Destroyed / Disabled sign: A = 0) is NOT smoothed or floored.
            // Engine notes: EngineNotes/SkiResortAttractivenessSystem.md (Near Tuning)
            public const double StaffingTauTicks = 16384.0;
            public const double StaffingFloor = 0.25;
            public const double StaffingCap = 1.0;
        }

        // Recompute reasons (exact texts). The watcher's three live in the watch system.
        internal const string ReasonLoad = "game load";
        internal const string ReasonTimer = "periodic refresh";
        internal const string ReasonBinding = "run binding changed";
        internal const string ReasonCensus = "lift census changed";
        internal const string ReasonBases = "base areas changed";
        internal const string ReasonSettings = "settings changed";
        internal const string ReasonHold = "rating hold expired";
        internal const string ReasonRating = "run rating changed";
        internal const string ReasonSnow = "run open state changed";
        internal const string ReasonSnowSettled = "snow settled";
        internal const string ReasonState = "sign efficiency, lodge on/off or lift power changed";

        // Prefab set — tolerant resolution (not yet imported ⇒ system stays inert). The run prefab sets are
        // the ownership system's (one registry, natural included). The lodges are SkiCatalog.Lodges, the stations
        // SkiCatalog.Stations. SkiPrefabCatalogSystem resolves both per load (a lodge imported mid-session or a prefab
        // replaced is followed at the next load / frame).
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiRunOwnershipSystem m_Ownership;       // sign set, run kinds, BindGeneration
        private SkiRunPropSystem m_RunProps;             // FeaturesOf: a run's score kind
        private SkiRunCatalogSystem m_Catalog;           // ratings, run tops, rating service; the run union (IRunSource)
        private TrailSystem m_Trails;                    // the shadowed-area test
        private LiftCensusSystem m_Census;               // rows, serve lifts, power
        private SkiLiftChargeSystem m_LiftCharge;        // the season hold of each lift (SeasonHeld)
        private SkiRiderSystem m_RiderService;           // resolved lazily (never created here): its ServiceRevision moves on a Close / Open lift

        /// <summary>The player's Close lift is on at this station (SkiLiftService bit 0, SkiRiderSystem.IsPlayerClosed's read).</summary>
        private bool PlayerClosed(Entity station) =>
            station != Entity.Null && EntityManager.Exists(station) && EntityManager.TryGetComponent(station, out SkiLiftService s) && s.CloseRequested;
        private SkiSnowInjectionSystem m_Injection;      // run open state, SnowSettled
        private SnowLineSystem m_SnowLine;               // the one snow gating read
        private Game.Simulation.TimeSystem m_Time;  // the [cost] WARN's midday re-arm and clocks
        private Game.Simulation.ClimateSystem m_Climate;   // the calendar season of a closed resort's lodge base (SkiResortScore.CalendarSeasonOf)
        private Game.Prefabs.PrefabSystem m_ClimatePrefabs;
        private Game.Simulation.SimulationSystem m_Simulation;  // the supply hold's clock (frames stop while paused)

        private EntityQuery m_ParkQuery;       // signs, lodges (and other parks)
        private EntityQuery m_RunQuery;        // our bound runs
        private EntityQuery m_MergedQuery;     // merged buildings (SkiMergedLodge), any kind

        private bool m_Disabled;
        private ErrorLatch m_Error;

        // The snapshot (double-buffered, Engine notes: Snapshot)

        /// <summary>One ski area as one recompute built it.</summary>
        private sealed class AreaSlot
        {
            public Entity Sign;
            public readonly List<SkiResortScore.RunInput> Runs = new List<SkiResortScore.RunInput>(16);
            public readonly List<Entity> RunEntities = new List<Entity>(16);
            public readonly List<Entity> ServedVia = new List<Entity>(16);  // parallel to Runs. The run this one is served through (Entity.Null = directly served, or unserved)
            public readonly List<SkiResortScore.RunPart> Parts = new List<SkiResortScore.RunPart>(16);
            public readonly List<SkiResortScore.LiftInput> Lifts = new List<SkiResortScore.LiftInput>(8);
            public readonly List<int> LiftServe = new List<int>(8);   // parallel to Lifts: the row's m_ServeLifts index, -1 when not aligned (what-if)
            public readonly List<Entity> Active = new List<Entity>(4);
            public readonly List<Entity> Inactive = new List<Entity>(2);
            public readonly List<Efficiency> Factors = new List<Efficiency>(8);   // < 1, worst first
            public float EfficiencyValue;   // the sign's live efficiency (raw, the problem row and the DUMP read it)
            public int EfficiencyPct;
            public double StaffingUsed;  // the smoothed factor the score used (Result.Efficiency)
            public int StaffingUsedPct;
            public int OpenUnknown;
            public SkiResortScore.Result Result;
            public bool Held;
            public Entity DrawLodge;   // the active lodge that carries the area's attraction (DrawLodgeOf), Entity.Null = none
            // ActiveInfo is parallel to Active (same order). Lodges is the
            // score's AreaInput.Lodges built from it. ServeLifts = indices into m_ServeLifts of this area's lifts.
            public readonly List<LodgeInfo> ActiveInfo = new List<LodgeInfo>(4);
            public readonly List<SkiResortScore.LodgeInput> Lodges = new List<SkiResortScore.LodgeInput>(4);
            // The inactive lodges by tier (SummitServed false), for PresaleResult only.
            public readonly List<SkiResortScore.LodgeInput> InactiveLodges = new List<SkiResortScore.LodgeInput>(2);
            // The inactive lodges (not merged) as LodgeInfo, for the pre-season pass sale's targets only (CopyInactiveLodgeInfo).
            public readonly List<LodgeInfo> InactiveInfo = new List<LodgeInfo>(2);
            // The pre-season pass sale's view of the area: the score as if fully open (every run open, every installed lodge and the school
            // active, full efficiency). Never written to a lodge, never shown as the attraction.
            public SkiResortScore.Result PresaleResult, BuiltResult;
            // What the as-if-open score needs beside the live lists: whether a run is served and patrolled with every lift powered and every
            // hut open (per run), the lodges with their summit share on powered lifts, and the closed huts.
            public readonly List<bool> ServedFull = new List<bool>(16), PatrolledFull = new List<bool>(16);
            public readonly List<bool> ServedBuilt = new List<bool>(16);   // per run: ... and with the lifts that the player keeps closed (RunScoreView.ServedBuilt)
            public readonly List<SkiResortScore.LodgeInput> LodgesFull = new List<SkiResortScore.LodgeInput>(4);
            public readonly List<Entity> PatrolClosed = new List<Entity>(2);
            public readonly List<float2> PatrolFullXz = new List<float2>(2);
            public int PresaleTolerance;   // the best price tolerance of the lodges near the runs, open or closed
            public readonly List<Entity> PatrolEntities = new List<Entity>(2);
            public readonly List<Entity> DepotActive = new List<Entity>(1);   // bus depots: never in Active / ActiveInfo, no score, no capacity
            public readonly List<bool> DepotRoad = new List<bool>(1);   // per entry of DepotActive: it has a road
            public readonly List<Entity> DepotRest = new List<Entity>(1);   // with a road, but closed for the season or switched off
            public readonly List<Entity> BusStations = new List<Entity>(1);   // the Ski Bus Stations of both lists
            public readonly List<float2> PatrolXz = new List<float2>(2);
            public readonly List<int> ServeLifts = new List<int>(8);
            public bool SchoolActive;
            public int Schools;   // school entries listed (active or not, DUMP)
            // (Engine notes: Top-level buildings) Σ tier weight × efficiency and Σ tier weight over the area's ACTIVE
            // top-level lodges (SchoolLinkRules.AreaEfficiency). 0 / 0 = no top-level lodge (the sign's efficiency alone).
            public double LodgeEffSum, LodgeWeightSum;
            public int SignEfficiencyPct;  // the sign's own efficiency (before the top-level lodges fold in), DUMP
            // (MountainJobsRules header EFFICIENCY) three values:
            // - the sign's staffing product (NotEnoughEmployees x SickEmployees x EmployeeHappiness, WorkProviderSystem.cs:279-281),
            // - the sign's efficiency without it,
            // - whether a mountain lodge took it into the top-level lodge mean.
            // The mountain buildings' jobs ride on the sign unless a road lodge carries them.
            public float SignStaffing, SignNoStaffValue;
            public bool MountainInMean;
            // The job carrier (MountainJobsRules): the nearest active road lodge to the sign, Entity.Null = the sign itself. The slices of the
            // lodges whose jobs ride on it fold into the mean after the walk, when the carrier and its staffing are known.
            public Entity Carrier;
            public EntityRef CarrierRef;
            public float CarrierDistance;
            public readonly List<float> CarriedOwn = new List<float>(2);
            public readonly List<double> CarriedWeight = new List<double>(2);
            // Merged buildings (SkiMergedLodge) linked to this sign, placed once the area's runs and lift stations are known (PlaceMerged).
            public readonly List<MergedCandidate> MergedPending = new List<MergedCandidate>(1);
            public readonly List<float2> StationXz = new List<float2>(8);   // this area's lift stations (base, and top when known)

            public void Reset(Entity sign)
            {
                Sign = sign;
                Runs.Clear();
                RunEntities.Clear();
                ServedVia.Clear();
                Parts.Clear();
                Lifts.Clear();
                LiftServe.Clear();
                Active.Clear();
                Inactive.Clear();
                Factors.Clear();
                EfficiencyValue = 1f;
                EfficiencyPct = 100;
                StaffingUsed = 1.0;
                StaffingUsedPct = 100;
                OpenUnknown = 0;
                Result = default;
                Held = false;
                ActiveInfo.Clear();
                Lodges.Clear();
                InactiveLodges.Clear();
                InactiveInfo.Clear();
                PresaleResult = BuiltResult = default;
                PresaleTolerance = 0;
                ServedFull.Clear();
                ServedBuilt.Clear();
                PatrolledFull.Clear();
                LodgesFull.Clear();
                PatrolClosed.Clear();
                PatrolFullXz.Clear();
                PatrolEntities.Clear();
                DepotActive.Clear();
                DepotRoad.Clear();
                DepotRest.Clear();
                BusStations.Clear();
                PatrolXz.Clear();
                ServeLifts.Clear();
                SchoolActive = false;
                Schools = 0;
                LodgeEffSum = LodgeWeightSum = 0.0;
                SignEfficiencyPct = 100;
                SignStaffing = SignNoStaffValue = 1f;
                MountainInMean = false;
                Carrier = Entity.Null;
                CarrierRef = EntityRef.Null;
                CarrierDistance = float.PositiveInfinity;
                CarriedOwn.Clear();
                CarriedWeight.Clear();
                MergedPending.Clear();
                StationXz.Clear();
            }
        }

        private struct LiftKey : IEquatable<LiftKey>
        {
            public Entity Id, Top;

            public LiftKey(Entity id, Entity top)
            {
                Id = id;
                Top = top;
            }

            public bool Equals(LiftKey other)
            {
                return Id == other.Id && Top == other.Top;
            }

            public override bool Equals(object obj)
            {
                return obj is LiftKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return unchecked(Id.GetHashCode() * 397 ^ Top.GetHashCode());
            }
        }

        /// <summary>Everything one recompute publishes. m_Cur is read. m_Next is filled, then swapped.</summary>
        private sealed class Snapshot
        {
            public readonly List<AreaSlot> Slots = new List<AreaSlot>(4);
            public int SlotCount;
            public readonly Dictionary<Entity, int> SlotOfSign = new Dictionary<Entity, int>();
            public readonly Dictionary<Entity, RunScoreView> Runs = new Dictionary<Entity, RunScoreView>();
            public readonly Dictionary<LiftKey, LiftScoreView> Lifts = new Dictionary<LiftKey, LiftScoreView>();
            public readonly Dictionary<LiftKey, ElsewhereRuns> Elsewhere = new Dictionary<LiftKey, ElsewhereRuns>();   // lifts that serve runs of another area
            public readonly Dictionary<Entity, int> WriteValues = new Dictionary<Entity, int>();   // lodge → value written every tick
            public readonly Dictionary<Entity, Entity> LodgeArea = new Dictionary<Entity, Entity>(); // written lodge → its sign
            public int LiveLodges, Chords, LiftCount;

            public void Clear()
            {
                SlotCount = 0;
                SlotOfSign.Clear();
                Runs.Clear();
                Lifts.Clear();
                Elsewhere.Clear();
                WriteValues.Clear();
                LodgeArea.Clear();
                LiveLodges = Chords = LiftCount = 0;
            }

            public AreaSlot AddSlot(Entity sign)
            {
                if (SlotCount == Slots.Count)
                    Slots.Add(new AreaSlot());
                AreaSlot slot = Slots[SlotCount];
                slot.Reset(sign);
                SlotOfSign[sign] = SlotCount;
                SlotCount++;
                return slot;
            }

            public bool TryGetSlot(Entity sign, out AreaSlot slot)
            {
                if (SlotOfSign.TryGetValue(sign, out int index))
                {
                    slot = Slots[index];
                    return true;
                }
                slot = null;
                return false;
            }
        }

        private Snapshot m_Cur = new Snapshot();
        private Snapshot m_Next = new Snapshot();
        private int m_Generation;

        // Per-load state

        /// <summary>First-write bookkeeping per area, kept across recomputes for one load.</summary>
        private sealed class AreaState
        {
            public bool FirstWriteDone;
            public int HoldTicks;
            public bool HoldWarned;

            // The smoothed staffing factor of this sign. Not serialized: a missing state (a load, a new sign) starts
            // from the live value, so the first score after a load is the unsmoothed one. The dictionary is cleared per load.
            private bool m_StaffingValid;
            private double m_StaffingEma, m_StaffingLastSample;
            private int m_StaffingLastTick;

            /// <summary>Advances the average over the ticks since the last call (the previous sample held over that
            /// time). The efficiency only changes between two recomputes, so this is exact for a step signal. Then it
            /// returns the factor for the score: the EMA held to [floor, cap] and rounded to 0.01. That is the game's own
            /// precision, so the score does not move on noise. raw ≤ 0 returns 0 and forgets the average.</summary>
            public double StaffingFactor(float raw, int tick)
            {
                if (!(raw > 0f))
                {
                    m_StaffingValid = false;
                    return 0.0;
                }
                double sample = Math.Min((double)raw, Tuning.StaffingCap);
                if (!m_StaffingValid)
                {
                    m_StaffingEma = sample;
                    m_StaffingValid = true;
                }
                else if (tick > m_StaffingLastTick)
                {
                    double a = 1.0 - Math.Exp(-(tick - m_StaffingLastTick) / Tuning.StaffingTauTicks);
                    m_StaffingEma += a * (m_StaffingLastSample - m_StaffingEma);
                }
                m_StaffingLastTick = tick;
                m_StaffingLastSample = sample;
                double used = Math.Max(Tuning.StaffingFloor, Math.Min(Tuning.StaffingCap, m_StaffingEma));
                return Math.Round(used * 100.0) / 100.0;
            }
        }

        private struct LastRating
        {
            public byte State;
            public sbyte Band;
            public float TopM, BottomM;
        }

        private struct DropEntry
        {
            public Entity Lodge;
            public bool SwitchedOff;   // else: on no live Welcome Sign
        }

        private struct RunRef
        {
            public int Slot, Index;
        }

        /// <summary>Per area: the last logged key (A, counts, flags, held) and the fold window. Also the logged key without A
        /// (StructKey), the logged A / runs value / efficiency percent, and the last skipped key. A skip is counted once
        /// per change, not per recompute.</summary>
        private sealed class AreaLog
        {
            public readonly LogWindow Window = new LogWindow(Tuning.AreaLogWindowS);
            public bool HasKey;
            public ulong Key;
            public ulong StructKey;
            public ulong SkippedKey;
            public int LoggedA;
            public double LoggedRunsValue;
            public int LoggedEffPct;
        }

        private readonly Dictionary<Entity, AreaState> m_AreaStates = new Dictionary<Entity, AreaState>();
        private readonly Dictionary<Entity, int> m_HeldValues = new Dictionary<Entity, int>();  // lodge → provider value at load
        private readonly Dictionary<Entity, LastRating> m_LastRatings = new Dictionary<Entity, LastRating>();  // run → rating seen this load
        private readonly RunAliases m_RunAliases = new RunAliases();   // re-emitted runs (SkiRunReemitSystem)
        private Action<Entity, Entity> m_MoveRunState;
        private readonly List<DropEntry> m_DropProvider = new List<DropEntry>();                     // consumed once by WriteProviders
        // WriteProviders' structural changes on a simulation tick: the provider add / remove and the merged V cache go into an
        // EndFrameBarrier buffer (open in GameSimulation, BARRIERPHASE). A main-thread add was a structural change that completed every job
        // of the city: 30 ms at the first recompute after a load on a 1M-population city. The buffer plays back at the start of the next
        // frame; the next tick (16 frames) sees the component. The paused path (ModificationEnd, EndFrameBarrier closed, no simulation jobs)
        // keeps the EntityManager.
        private EndFrameBarrier m_EndFrameBarrier;
        private EntityCommandBuffer m_TickBuffer;   // made in OnUpdate (GameSimulation) for the tick, valid only while m_OnTick
        private bool m_OnTick;
        private readonly List<Entity> m_ZeroSigns = new List<Entity>();                              // signs carrying a provider: held at 0
        private readonly Dictionary<Entity, AreaLog> m_AreaLogs = new Dictionary<Entity, AreaLog>();
        private readonly HashSet<Entity> m_ProviderAddedLogged = new HashSet<Entity>();
        private readonly HashSet<Entity> m_ZeroSignLogged = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> m_DampedTicks = new Dictionary<Entity, int>();
        private readonly HashSet<Entity> m_DampedLogged = new HashSet<Entity>();
        private bool m_CensusOpenLogged;
        private int m_HeldCount;   // areas held at the last recompute
        private long m_EfficiencyLinesSkipped;  // efficiency-only area lines not written this load (DUMP)

        // Recompute scratch (reused, no allocation once grown)
        // m_SignIndex and m_BaseXz are CACHES (Engine notes: Sync points): filled when positions
        // are due (a structural recompute, the backstop), reused by soft recomputes.
        private readonly SkiResortIndex m_SignIndex = new SkiResortIndex();
        private readonly Dictionary<Entity, float2> m_BaseXz = new Dictionary<Entity, float2>();
        // The same cache rule for the summit-served lodges and the patrol huts.
        private readonly Dictionary<Entity, float2> m_LodgeXz = new Dictionary<Entity, float2>();
        private readonly Dictionary<Entity, float2> m_PatrolXz = new Dictionary<Entity, float2>();
        // (Engine notes: Top-level buildings) the park walk's top-level resort buildings (no Owner: lodges, the school, patrol huts), with:
        // - their kind (parallel list),
        // - their cached xz (same rule as m_PatrolXz),
        // - the published links (building -> sign or Null) and this recompute's,
        // - each building's kind for the log (kept until its Removed line),
        // - the log diff scratch,
        // - one lodge's efficiency factors (reused).
        private readonly List<Entity> m_TopLevel = new List<Entity>(8);
        private readonly List<byte> m_TopKind = new List<byte>(8);
        private readonly Dictionary<Entity, float2> m_TopXz = new Dictionary<Entity, float2>();
        private Dictionary<EntityRef, SchoolLinkRules.Link> m_TopLinks = new Dictionary<EntityRef, SchoolLinkRules.Link>();
        private Dictionary<EntityRef, SchoolLinkRules.Link> m_TopLinksNext = new Dictionary<EntityRef, SchoolLinkRules.Link>();
        private readonly Dictionary<EntityRef, byte> m_TopKindOf = new Dictionary<EntityRef, byte>();
        private readonly List<SchoolLinkRules.Change> m_TopLinkChanges = new List<SchoolLinkRules.Change>(4);
        internal int TopLinksRevision { get; private set; }   // CopyTopLevelLinks changed: a building came, went or changed its sign (never reset)
        private int m_TopLinkLines;   // this load (DUMP)
        private float[] m_LodgeFactorValues = new float[16];
        private readonly List<LiftServedRule.Lift> m_AreaServeLifts = new List<LiftServedRule.Lift>(8);   // one area's lifts (SummitServed)
        private bool m_PositionsReadThisRecompute;   // CollectAreas' verdict, for the lodge / patrol reads after it
        private bool m_PositionsDue = true;      // the backstop asks for a position read (Engine notes: Sync points)
        private int m_PositionReads, m_PositionFallbacks;   // this load (DUMP)
        private readonly HashSet<Entity> m_LiveLodges = new HashSet<Entity>();
        private readonly HashSet<Entity> m_LodgeClaimed = new HashSet<Entity>();
        private readonly List<float3> m_RunTops = new List<float3>(32);
        // (LiftServedRule.AssignLinked) per run: the outline xz and node heights (the catalog row's arrays, by reference), its area
        // slot, and the link graph. The link graph is self-validating: rebuilt only when an outline or height array, a slot or the run set changed.
        // ServedRoot / ServedVia: the directly served run a run is served through, and the neighbor it was reached through (-1 none).
        private readonly List<float2[]> m_RunOutlines = new List<float2[]>(32);
        private readonly List<float[]> m_RunHeights = new List<float[]>(32);
        private readonly List<int> m_RunAreas = new List<int>(32);
        private readonly LiftServedRule.RunLinks m_RunLinks = new LiftServedRule.RunLinks();

        /// <summary>The score's run-link graph: the hub's Stats rebuild takes it as its graph's Peer (one pair test serves both).</summary>
        internal LiftServedRule.RunLinks RunLinks => m_RunLinks;
        private readonly List<int> m_ServedRoot = new List<int>(32);
        private readonly List<int> m_ServedVia = new List<int>(32);
        private readonly List<bool> m_ServedFull = new List<bool>(32);                              // served with every lift powered, empty = as live
        private readonly List<bool> m_ServedBuilt = new List<bool>(32);                             // ... and none closed by the player, empty = as m_ServedFull
        private readonly List<LiftServedRule.Lift> m_FullLifts = new List<LiftServedRule.Lift>(16);  // m_ServeLifts, every one powered
        private readonly List<LiftServedRule.Lift> m_AreaFullLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<RunRef> m_RunRefs = new List<RunRef>(32);
        private readonly List<ElsewhereRuns> m_RunsElsewhere = new List<ElsewhereRuns>(32);   // per run ref: what it is to another area's lift (FindRunsElsewhere)
        private readonly List<bool> m_TrackRuns = new List<bool>(32);  // per run ref, RunKindRules.IsCatTrackLink (the cat track mask)
        // LodgeSupplyRule state:
        // - the road-optional lodges (the switch's watch list),
        // - this recompute's chain roots and off-road lodges,
        // - their lot rings (cached like m_TopXz),
        // - the raw answers (walked only when the inputs changed),
        // - the published answers with their holds.
        private readonly List<Entity> m_SupplyWatch = new List<Entity>(4);
        private readonly List<Entity> m_SupplyWatchNext = new List<Entity>(4);
        private int m_SupplyWatchRevision;
        private readonly List<float2[]> m_RootRings = new List<float2[]>(4);
        private readonly List<int> m_RootAreas = new List<int>(4);
        private readonly List<Entity> m_RootEntities = new List<Entity>(4);
        private readonly List<Entity> m_SupplyLodges = new List<Entity>(4);
        private readonly List<float2[]> m_SupplyRings = new List<float2[]>(4);
        private readonly List<int> m_SupplyAreas = new List<int>(4);
        // The base areas (SkiBaseAreaSystem): each root's and each off-road lodge's base as the lists above, and the bases a linked cat track enters
        private SkiBaseAreaSystem m_Bases;
        private int m_LastBaseRevision;
        private readonly List<BasePlace> m_RootPlaces = new List<BasePlace>(4), m_SupplyPlaces = new List<BasePlace>(4), m_SuppliedPlaces = new List<BasePlace>(4);
        private readonly List<bool> m_TopInBase = new List<bool>(8);
        private readonly Dictionary<Entity, float2[]> m_RingCache = new Dictionary<Entity, float2[]>();
        private List<float2[]> m_BuildingLots = new List<float2[]>(8), m_BuildingLotsNext = new List<float2[]>(8);
        private bool m_BuildingLotsKnown;

        /// <summary>The lots of the lodges, schools, patrol buildings and bus depots of the last recompute (shared arrays, read only), null
        /// before the first one of a load. BuildingLotsRevision moves when they change. A cat track end at one is not a loose end
        /// (TrailEndRules.Held).</summary>
        internal IReadOnlyList<float2[]> BuildingLots => m_BuildingLotsKnown ? m_BuildingLots : null;
        internal int BuildingLotsRevision { get; private set; }
        private readonly Dictionary<Entity, bool> m_SupplyRaw = new Dictionary<Entity, bool>();
        private readonly Dictionary<Entity, LodgeSupplyState> m_SupplyStates = new Dictionary<Entity, LodgeSupplyState>();
        private readonly List<bool> m_SupplyReached = new List<bool>(32);
        private readonly List<bool> m_SupplyOwn = new List<bool>(32);
        private readonly Dictionary<Entity, (int Meters, Entity Target)> m_SupplyGaps = new Dictionary<Entity, (int, Entity)>();
        private readonly List<int> m_SupplyStack = new List<int>(32);
        private readonly List<Entity> m_SupplyGone = new List<Entity>(2);
        private ulong m_SupplySignature;
        private bool m_SupplyRawKnown;
        private int m_SupplyWalks;   // this load (DUMP)
        private readonly List<LiftServedRule.Lift> m_ServeLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<bool> m_ServeClosed = new List<bool>(8);   // parallel to m_ServeLifts: a park lift the player closed
        private readonly List<LiftServedRule.Chord> m_Chords = new List<LiftServedRule.Chord>(64);
        private readonly List<int> m_ServingLift = new List<int>(32);
        private readonly List<float> m_ServingDistance = new List<float>(32);
        private readonly List<int> m_ServedCount = new List<int>(8);
        private readonly List<LiftCensus.Row> m_CensusRows = new List<LiftCensus.Row>(8);
        private readonly List<Entity> m_ScratchEntities = new List<Entity>(8);
        private float[] m_FactorValues = new float[32];
        private float[] m_NoStaffValues = new float[32];  // the sign's factors without its staffing three

        // Triggers (Engine notes: Cadence)
        private bool m_StructuralPending;
        private bool m_SoftPending;
        private string m_PendingReason;
        private int m_Tick;
        private int m_LastRecomputeTick;
        private int m_TicksUntilRefresh = Tuning.PeriodicRefreshTicks;
        private bool m_CountersPrimed;
        private int m_LastBindGeneration, m_LastCensusRevision, m_LastRatingRevision, m_LastSnowGeneration;
        private int m_LastK, m_LastBackcountry;
        private bool m_LastGating;
        private float m_LastRadiusM;   // the ski area radius option (TetherMeters): a change re-links lifts and buildings at once
        private bool m_LastSnowSettled;
        private ulong m_StateHash;

        // Counts and cost (DUMP, [cost])
        private string m_LastReason = "-";
        private int m_Recomputes, m_Requests;
        private int m_PausedRecomputes;  // structural recomputes run by the watcher while the game was paused (DUMP)
        private readonly Dictionary<string, int> m_RecomputesByReason = new Dictionary<string, int>();
        private readonly Dictionary<string, int> m_RequestsByReason = new Dictionary<string, int>();
        private int m_CostCount, m_PollCount;
        private double m_CostSumMs, m_CostMaxMs, m_PollSumMs;
        private double m_FirstRecomputeMs = -1.0;   // the load's first recompute, kept out of mean / max / WARN (−1 = none yet)
        private string m_FirstPairsText = "-";      // its run-link pairs: tested, from a memo, from the hub's graph
        private bool m_CostWarned;
        // The WARN's day (SkiDayRules.DoneDayOf: today when it fired at or after 12:00, else none, so it
        // re-arms today at noon). The clock of the cost max (month key SkiDayRules.NoMonth / minute −1 before any).
        private int m_CostWarnDay = int.MinValue;
        private int m_CostMaxMonth = SkiDayRules.NoMonth, m_CostMaxMinute = -1;


        /// <summary>++ per load, per recompute that changed any view, factor list or written value, and when
        /// WriteProviders drops a deleted lodge (Engine notes: Generation). Plain field read. Never reset (readers
        /// compare for equality).</summary>
        public int Generation => m_Generation;

        /// <summary>True for a lodge BuildingPrefab entity (every SkiCatalog.Lodges row): the prefab catalog's answer.</summary>
        internal bool IsLodgePrefab(Entity prefab)
        {
            return m_PrefabCatalog.IsLodge(prefab);
        }

        /// <summary>The prefab catalog's live lodge-prefab view, for a caller
        /// that tests many buildings in one scan (SkiGuestCounterSystem.RebuildMap fetches it once instead of calling
        /// IsLodgePrefab per building). Main thread. Do not keep it across frames (the catalog revalidates per frame).</summary>
        internal HashSet<Entity> LodgePrefabSet => m_PrefabCatalog.LodgePrefabSet;

        /// <summary>The catalog's bus depot prefabs (same caveat as LodgePrefabSet).</summary>
        internal HashSet<Entity> DepotPrefabSet => m_PrefabCatalog.DepotPrefabSet;

        /// <summary>Scoring runs this load: not error-disabled, a lodge prefab resolved (catalog) and the ownership
        /// system's prefab sets ready (sign set and run sets, Game mode).</summary>
        internal bool IsActive => !m_Disabled && m_PrefabCatalog.LodgeCount > 0 && m_Ownership.PrefabSetsReady;

        /// <summary>A STRUCTURAL recompute is already waiting for the next 16-frame tick (a pending soft one
        /// does not count, so a placement is never delayed behind it).</summary>
        internal bool RecomputePending => m_StructuralPending;

        /// <summary>A building prefab whose placement, move or removal changes a ski area:
        /// - a lodge, the ski school, a patrol hut, a bus depot,
        /// - a lift station (the prefab catalog's),
        /// - a Welcome Sign (the sign stays the ownership registry's).</summary>
        internal bool IsWatchedBuildingPrefab(Entity prefab)
        {
            // Lodge ∪ school ∪ patrol hut ∪ bus depot.
            return m_PrefabCatalog.IsUpgradeBuilding(prefab) ||
                   m_PrefabCatalog.IsStation(prefab) ||
                   m_Ownership.IsGatePrefab(prefab);
        }

        /// <summary>One of our run surface prefabs (all four kinds) — the ownership registry.</summary>
        internal bool IsWatchedAreaPrefab(Entity prefab)
        {
            return m_Ownership.IsRunPrefab(prefab);
        }

        /// <summary>STRUCTURAL request: the recompute runs on the next tick (it upgrades a pending soft one, and
        /// the first structural reason is kept). Counted per reason. The first of each reason per load is
        /// logged. Main thread (the watcher at ModificationEnd, and this system's tick).</summary>
        internal void RequestRecompute(string reason)
        {
            CountRequest(reason);
            if (m_StructuralPending)
                return;
            m_StructuralPending = true;
            m_SoftPending = false;
            m_PendingReason = reason;
        }

        /// <summary>The watcher's placement request run NOW, for a paused game. GameSimulation does not run while paused
        /// (SimulationSystem.cs:221-224: selectedSpeed 0 → no frame). So a lodge, school or patrol hut placed while paused
        /// stayed Not linked until the game ran. Called only by SkiResortAttractivenessWatchSystem at ModificationEnd (main
        /// thread, runs paused) right after RequestRecompute. It does the same three steps as one OnUpdate tick:
        /// - the pending structural Recompute,
        /// - WriteProviders,
        /// - FlushAreaLogs.
        /// So the published links, the provider writes and the logs stay in step. While the game runs the watcher leaves the request to the next 16-frame tick.</summary>
        internal void RecomputeWhilePaused()
        {
            try
            {
                if (m_Disabled || !IsActive || !m_StructuralPending)
                    return;
                string reason = m_PendingReason ?? ReasonTimer;
                m_StructuralPending = m_SoftPending = false;
                m_PendingReason = null;
                if (m_PausedRecomputes++ == 0)
                    Mod.Log.Info($"Attractiveness [watch]: recompute while paused ({reason}) — first this load; links and " +
                                 "scores follow a placement without unpausing; later ones are counted (hub DUMP)");
                m_PrefabRO.Update(this);
                Recompute(reason, true);
                WriteProviders();
                FlushAreaLogs();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiResortAttractivenessSystem), " (paused recompute) — attractiveness disabled until the next game " +
                                                                    "load. Please report this stack", e);
            }
        }

        /// <summary>SOFT request: runs once MinSoftGapTicks passed since the last recompute.</summary>
        private void RequestSoftRecompute(string reason)
        {
            CountRequest(reason);
            if (m_StructuralPending || m_SoftPending)
                return;
            m_SoftPending = true;
            m_PendingReason = reason;
        }

        private void CountRequest(string reason)
        {
            m_Requests++;
            m_RequestsByReason.TryGetValue(reason, out int n);
            m_RequestsByReason[reason] = n + 1;
            if (n == 0)
                Mod.Log.Info($"Attractiveness [watch]: trigger ({reason}) — first this load; later triggers are counted (hub DUMP)");
        }

        // Snapshot: plain reads of the last recompute (frozen while paused). Main thread only.

        /// <summary>One ski area's last result (the hub reads this, never recomputes).</summary>
        internal struct AreaScoreView
        {
            public Entity Sign;
            public SkiResortScore.Result Result;
            public bool WriteHeld;  // the first write after a load still waits for run ratings
            public SkiResortScore.Result PresaleResult;  // the score as if fully open (ComputePresale), for the pre-season pass sale
            public SkiResortScore.Result BuiltResult;    // the same with the lifts that the player keeps closed: what stands (stars, goals, known for)
            public int PresaleTolerance;    // the best price tolerance of its lodges near the runs, open or closed (PresaleToleranceOf)
            public int HoldTicks;           // ticks held so far (0 once written)
            public int EfficiencyPct;       // the sign's live efficiency, round(100 × raw): the problem row reads this
            public int EfficiencyUsedPct;  // round(100 × Result.Efficiency), the smoothed factor the score used (the receipt and tile read this)
            public int OpenUnknown;         // member runs the snow chapter had no open state for (RunSnow.Source == None)
        }

        /// <summary>One member run's inputs and part of the last recompute.</summary>
        internal struct RunScoreView
        {
            public Entity Run, Sign;
            public SkiResortScore.RunInput Input;
            public SkiResortScore.RunPart Part;
            /// <summary>A lift of the area can serve it, with power and open: what stands, not what runs today.</summary>
            public bool ServedBuilt;
        }

        /// <summary>One census lift as the last recompute counted it. Powered = lift.Power != LiftPower.NoPower
        /// (what the game shows). Counted = Complete && LiftServedRule.IsPowered(lift.Power).</summary>
        internal struct LiftScoreView { public Entity Id, Base, Top, Sign; public bool Complete, Powered, Counted; public float LengthM; }

        /// <summary>The last recompute's result for <paramref name="sign"/> (false: not a live sign at the
        /// last recompute). HoldTicks is the live count while held.</summary>
        internal bool TryGetAreaScore(Entity sign, out AreaScoreView view)
        {
            if (!m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                view = default;
                return false;
            }
            view = new AreaScoreView
            {
                Sign = slot.Sign,
                Result = slot.Result,
                WriteHeld = slot.Held,
                PresaleResult = slot.PresaleResult,
                BuiltResult = slot.BuiltResult,
                PresaleTolerance = slot.PresaleTolerance,
                HoldTicks = slot.Held && m_AreaStates.TryGetValue(slot.Sign, out AreaState state) ? state.HoldTicks : 0,
                EfficiencyPct = slot.EfficiencyPct,
                EfficiencyUsedPct = slot.StaffingUsedPct,
                OpenUnknown = slot.OpenUnknown,
            };
            return true;
        }

        /// <summary>A run was re-emitted (SkiRunReemitSystem): its score view (the hub's open state) and its last rating follow the new
        /// entity. Main thread.</summary>
        internal void RekeyRun(Entity from, Entity to)
        {
            if (m_MoveRunState == null)
                m_MoveRunState = MoveRunState;
            m_RunAliases.Add(from, to);
            m_RunAliases.Apply(m_MoveRunState);
        }

        private void MoveRunState(Entity from, Entity to)
        {
            RunAliases.Move(m_Cur.Runs, from, to);
            RunAliases.Move(m_LastRatings, from, to);
        }

        /// <summary>The last recompute's view of member run <paramref name="run"/> (false: not a member —
        /// unbound, a paid orphan, or bound to a sign that was not live).</summary>
        internal bool TryGetRunScore(Entity run, out RunScoreView view)
        {
            return m_Cur.Runs.TryGetValue(run, out view);
        }

        /// <summary>The last recompute's view of the census row (<paramref name="id"/>, <paramref name="top"/>)
        /// (two lifts can share one base station). Only lifts that belong to a ski area (both
        /// stations live, base within the tether of a live sign) have a view.</summary>
        internal bool TryGetLiftScore(Entity id, Entity top, out LiftScoreView view)
        {
            return m_Cur.Lifts.TryGetValue(new LiftKey(id, top), out view);
        }

        /// <summary>Every lift view of the last recompute (SkiResortDaySystem's station -> area map and its power / new-lift
        /// detectors). Clears <paramref name="into"/>. Main thread, plain copy.</summary>
        internal void CopyLiftViews(List<LiftScoreView> into)
        {
            into.Clear();
            foreach (var pair in m_Cur.Lifts)
                into.Add(pair.Value);
        }

        /// <summary>Moves at every recompute (0 again at a load): SkiResortDaySystem re-copies the lift views when it moved.</summary>
        internal int RecomputeCount => m_Recomputes;

        /// <summary>The sign's efficiency factors below 100 % from the last recompute, worst first,
        /// appended to <paramref name="into"/> after clearing it. Returns the count.</summary>
        internal int CopyEfficiencyFactors(Entity sign, List<Efficiency> into)
        {
            into.Clear();
            if (m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                for (int i = 0; i < slot.Factors.Count; i++)
                    into.Add(slot.Factors[i]);
            }
            return into.Count;
        }

        // The lodge list and the site inputs of the last recompute, for SkiDaySystem, SkiLodgeParkingSystem and
        // SkiLiftTicketSystem's gate watch. Main thread only. Plain copies (no AddRange), allocation-free once the caller's
        // lists have grown. Same recompute as TryGetAreaScore, so the lodge list and the gate inputs agree. The guest counter's
        // target map uses the same lodge rule, so a lodge from this list is a counted target.

        private int m_LodgeSetRevision;

        /// <summary>++ when the published (sign, active lodges) lists change, at every load, and when WriteProviders
        /// drops a deleted lodge (consumers re-copy).</summary>
        internal int LodgeSetRevision => m_LodgeSetRevision;

        /// <summary>False only between a load and the first recompute of an active model: the snapshot is empty
        /// then, not "no ski area". While inactive (no lodge prefab, prefab sets not ready, error-disabled) it is
        /// true. CopySigns' 0 is then the truth (the parking census and SkiDaySystem wait on it).</summary>
        internal bool HasSnapshot => !IsActive || m_Recomputes > 0;

        /// <summary>Live Welcome Signs of the last recompute, slot order. Clears <paramref name="into"/>. Returns
        /// the count (0 while inactive).</summary>
        internal int CopySigns(List<Entity> into)
        {
            into.Clear();
            if (!IsActive)
                return 0;
            for (int s = 0; s < m_Cur.SlotCount; s++)
                into.Add(m_Cur.Slots[s].Sign);
            return into.Count;
        }

        /// <summary>One ACTIVE lodge of the last recompute with its tier. LodgeIndex = SkiCatalog.Lodges index (the lodge's
        /// PrefabRef is its tier). SummitServed = within Ladder.SummitServedRadiusM of a complete, powered lift's top stub tip of
        /// its ski area. It is evaluated for rows with μ summit &gt; μ and false for the others. Every active lodge counts.
        /// HasRoad = Building.m_RoadEdge set at that recompute. Supplied = the published chain answer (LodgeSupplyRule), for a
        /// road-optional row with no road. Both are per building: the catalog row alone no longer says whether a lodge takes arrivals.</summary>
        internal struct LodgeInfo
        {
            public Entity Lodge;
            public short LodgeIndex;
            public bool SummitServed;
            public bool HasRoad;
            public bool Supplied;
            public bool Merged;   // a SkiMergedLodge building: holds skiers, takes no arrivals, needs no parking, carries no jobs
        }

        /// <summary>++ when the list of live road-optional lodges changes, and at every load (LodgeSupplySystem re-copies, ids remap at a load).</summary>
        internal int SupplyWatchRevision => m_SupplyWatchRevision;

        /// <summary>The live road-optional lodges of the last recompute, linked to a sign or not. Clears <paramref name="into"/>.</summary>
        internal void CopySupplyWatch(List<Entity> into)
        {
            into.Clear();
            for (int i = 0; i < m_SupplyWatch.Count; i++)
                into.Add(m_SupplyWatch[i]);
        }

        /// <summary>The published chain answer with its hold (false for a lodge at a road, for any other row, for an unknown lodge). A plain
        /// dictionary read: the switch asks every frame, the walk behind it runs only when its inputs change.</summary>
        internal bool IsSupplied(Entity lodge)
        {
            return m_SupplyStates.TryGetValue(lodge, out LodgeSupplyState s) && s.Supplied;
        }

        /// <summary>This lodge has no road edge now and its chain holds: its own jobs ride on the carrier (LodgeSupplyRule.JobsLeave).</summary>
        internal bool IsOffRoadSupplied(Entity lodge)
        {
            return IsSupplied(lodge) && ReadBuilding(lodge, out Building data) && data.m_RoadEdge == Entity.Null;
        }

        /// <summary>Who carries the area's mountain jobs: the nearest active road lodge to the sign, else <paramref name="sign"/>.</summary>
        internal Entity CarrierOf(Entity sign)
        {
            return m_Cur.TryGetSlot(sign, out AreaSlot slot) && slot.Carrier != Entity.Null ? slot.Carrier : sign;
        }

        /// <summary>The LodgeInfo of every active lodge of <paramref name="sign"/> (AreaSlot.Active order: lodge prefab, in the park
        /// walk, not Inactive, first sign wins, base and mountain lodges, NOT filtered for Destroyed). Clears <paramref name="into"/>.
        /// Returns the count (0 for an unknown sign). Main thread, plain copy (allocation-free once the caller's list has grown).</summary>
        internal int CopyActiveLodgeInfo(Entity sign, List<LodgeInfo> into)
        {
            into.Clear();
            if (m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                for (int i = 0; i < slot.ActiveInfo.Count; i++)
                    into.Add(slot.ActiveInfo[i]);
            }
            return into.Count;
        }

        /// <summary>Every building WriteProviders writes now (our active lodges and the counted merged buildings), the value it writes (a
        /// merged building: the share P) and whether it is merged. Clears the three lists. Main thread, plain copy (SkiOutingSnapSystem's read
        /// back, the `Riders [outings] targets HH` line).</summary>
        internal void CopyWrites(List<Entity> buildings, List<int> values, List<bool> merged)
        {
            buildings.Clear();
            values.Clear();
            merged.Clear();
            foreach (KeyValuePair<Entity, int> pair in m_Cur.WriteValues)
            {
                buildings.Add(pair.Key);
                values.Add(pair.Value);
                merged.Add(m_MergedTier.ContainsKey(pair.Key));
            }
        }

        /// <summary>The LodgeInfo of every inactive lodge of <paramref name="sign"/> (closed off-season or switched off; merged buildings not
        /// included), for the pre-season pass sale only: the ski days never see them. Clears <paramref name="into"/>. Returns the count.</summary>
        internal int CopyInactiveLodgeInfo(Entity sign, List<LodgeInfo> into)
        {
            into.Clear();
            if (m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                for (int i = 0; i < slot.InactiveInfo.Count; i++)
                    into.Add(slot.InactiveInfo[i]);
            }
            return into.Count;
        }

        /// <summary>The plan spots of the lodges of every ski area that take arrivals (SkiLiftSpreadRules.TakesArrivals), from the
        /// recompute's own positions, runs and stations: no Transform read here. Clears <paramref name="into"/>. Main thread.</summary>
        internal void CopyArrivalSpots(OffSeasonStaffSystem offSeason, List<float2> into)
        {
            into.Clear();
            for (int s = 0; s < m_Cur.SlotCount; s++)
            {
                AreaSlot slot = m_Cur.Slots[s];
                for (int i = 0; i < slot.ActiveInfo.Count + slot.InactiveInfo.Count; i++)
                {
                    bool open = i < slot.ActiveInfo.Count;
                    LodgeInfo info = open ? slot.ActiveInfo[i] : slot.InactiveInfo[i - slot.ActiveInfo.Count];
                    if (m_TopXz.TryGetValue(info.Lodge, out float2 xz) && EntityManager.Exists(info.Lodge) &&
                        SkiLiftSpreadRules.TakesArrivals(info.HasRoad, info.Merged, EntityManager.HasComponent<Destroyed>(info.Lodge), Slopeside(info.Lodge, slot), open,
                                                         !open && offSeason != null && offSeason.IsClosedByResort(info.Lodge)))
                        into.Add(xz);
                }
            }
        }

        /// <summary>The active patrol huts and HQs of <paramref name="sign"/> (live, not Inactive, not Destroyed: the same list
        /// PatrolRule reads) with their cached xz (the recompute's own position cache, read when positions are due: no Transform read here).
        /// A building without a cached position is skipped (it patrols nothing, as in ReadPatrolPositions). Clears both lists.
        /// Returns the count. Main thread, plain copy.</summary>
        internal int CopyActivePatrols(Entity sign, List<Entity> into, List<float2> xzInto)
        {
            into.Clear();
            xzInto.Clear();
            if (m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                for (int i = 0; i < slot.PatrolEntities.Count; i++)
                {
                    Entity b = slot.PatrolEntities[i];
                    if (!m_PatrolXz.TryGetValue(b, out float2 xz) && !m_TopXz.TryGetValue(b, out xz))
                        continue;
                    into.Add(b);
                    xzInto.Add(xz);
                }
            }
            return into.Count;
        }

        /// <summary>The patrol huts and HQs of <paramref name="sign"/>, the ones closed for the season or switched off too. Main thread.</summary>
        internal int PatrolsBuilt(Entity sign) => m_Cur.TryGetSlot(sign, out AreaSlot slot) ? slot.PatrolEntities.Count + slot.PatrolClosed.Count : 0;

        /// <summary>A patrol building of <paramref name="sign"/> is closed for the season by the resort: it works again when the season opens.</summary>
        internal bool PatrolRests(Entity sign, OffSeasonStaffSystem offSeason) =>
            offSeason != null && m_Cur.TryGetSlot(sign, out AreaSlot slot) && slot.PatrolClosed.Exists(offSeason.IsClosedByResort);

        /// <summary>The active bus depots linked to <paramref name="sign"/> (the nearest live sign at any distance, not Inactive, NOT filtered
        /// for Destroyed: CheckDepot does). Clears <paramref name="into"/> and <paramref name="roads"/> (per depot: it has a road). Returns the count
        /// (0 for an unknown sign). Main thread, plain copy.</summary>
        internal int CopyActiveDepots(Entity sign, List<Entity> into, List<bool> roads = null)
        {
            into.Clear();
            roads?.Clear();
            if (m_Cur.TryGetSlot(sign, out AreaSlot slot))
            {
                for (int i = 0; i < slot.DepotActive.Count; i++)
                {
                    into.Add(slot.DepotActive[i]);
                    roads?.Add(slot.DepotRoad[i]);
                }
            }
            return into.Count;
        }

        /// <summary>The Ski Bus Stops and Stations of <paramref name="sign"/> from which a bus runs in the season (SkiCoachSystem.CanRun). One that the resort
        /// closed for the season counts when a bus brought guests in the last months (<paramref name="ran"/>) or the area has a lodge by a road; one that the
        /// player switched off does not. A station at a lodge on the hill is none: nobody gets on there in the morning (SkiBusStationPlan.IsDropOff).
        /// Main thread.</summary>
        internal int BusStopsThatRun(Entity sign, OffSeasonStaffSystem offSeason, bool ran)
        {
            if (!m_Cur.TryGetSlot(sign, out AreaSlot slot) || slot.DepotActive.Count + slot.DepotRest.Count == 0)
                return 0;
            ran |= ByRoad(slot.ActiveInfo) || ByRoad(slot.InactiveInfo);
            m_Coaches ??= World.GetExistingSystemManaged<SkiCoachSystem>();
            int n = 0;
            for (int i = 0; i < slot.DepotActive.Count; i++)
                n += slot.DepotRoad[i] && !AtHill(slot, slot.DepotActive[i]) && (m_Coaches == null || m_Coaches.CanRun(slot.DepotActive[i])) ? 1 : 0;
            foreach (Entity rests in slot.DepotRest)
                n += ran && offSeason.IsClosedByResort(rests) && !AtHill(slot, rests) ? 1 : 0;
            return n;
        }

        private SkiCoachSystem m_Coaches;   // lazily: the Ski Bus

        private static bool ByRoad(List<LodgeInfo> lodges) => lodges.Exists(l => l.HasRoad && !l.Merged);

        private bool AtHill(AreaSlot slot, Entity depot)
        {
            if (!slot.BusStations.Contains(depot) || !m_TopXz.TryGetValue(depot, out float2 at))
                return false;
            bool Near(List<LodgeInfo> lodges)
            {
                foreach (LodgeInfo lodge in lodges)
                    if (!lodge.Merged && m_TopXz.TryGetValue(lodge.Lodge, out float2 hill) && SkiBusStationPlan.IsDropOff(true, math.distance(hill, at)))
                        return true;
                return false;
            }
            return Near(slot.ActiveInfo) || Near(slot.InactiveInfo);
        }

        /// <summary>Site inputs for SkiDaySystem's SiteJob. Clears both. runs = slot.RunEntities
        /// of <paramref name="sign"/>. stations = the non-Null Base / Top of every m_Cur.Lifts value with Sign ==
        /// sign, deduplicated. Returns runs.Count + liftStations.Count, 0 for an unknown sign.</summary>
        internal int CopySiteMembers(Entity sign, List<Entity> runs, List<Entity> liftStations)
        {
            runs.Clear();
            liftStations.Clear();
            if (!m_Cur.TryGetSlot(sign, out AreaSlot slot))
                return 0;
            for (int i = 0; i < slot.RunEntities.Count; i++)
                runs.Add(slot.RunEntities[i]);
            foreach (var pair in m_Cur.Lifts)
            {
                LiftScoreView lift = pair.Value;
                if (lift.Sign != sign)
                    continue;
                AddStation(liftStations, lift.Base);
                AddStation(liftStations, lift.Top);
            }
            return runs.Count + liftStations.Count;
        }

        /// <summary>Appends a non-Null station once (a handful per area: a linear Contains is cheaper than a set).</summary>
        private static void AddStation(List<Entity> into, Entity station)
        {
            if (station != Entity.Null && !into.Contains(station))
                into.Add(station);
        }


        /// <summary>Mirror vanilla AttractionSystem's cadence so the anchored write lands
        /// right after vanilla's each tick (see Engine notes: Write path).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 16;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentTypeHandle<Owner>(isReadOnly: true);
            GetComponentLookup<AttractivenessProvider>(isReadOnly: false);
            GetComponentLookup<SkiMergedVanillaAttraction>(isReadOnly: false);
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            // PowerBridgeSystem is still CREATED here: this system is registered first (Mod.cs, before PowerBridge),
            // and creation order is load-hook subscription order (GameSystemBase.cs:27-29). The order is kept identical.
            World.GetOrCreateSystemManaged<PowerBridgeSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_RunProps = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Time = World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>();
            m_Climate = World.GetOrCreateSystemManaged<Game.Simulation.ClimateSystem>();
            m_ClimatePrefabs = World.GetOrCreateSystemManaged<Game.Prefabs.PrefabSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();

            // The park-building query (signs and lodges carry Game.Buildings.Park, Park.cs:26-41). No
            // Transform (Engine notes: Sync points): the walk reads Entity and PrefabRef only. Sign and
            // base-station positions are read through EntityManager when they are due (ReadPositions).
            m_ParkQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Buildings.Park>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });
            m_MergedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<SkiMergedLodge>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });
            // The bound-run query (only our runs carry SkiRunBinding).
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);   // ReadTransform
            CreatePrefetch();
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_RunQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Geometry>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<SkiRunBinding>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });

            Mod.Log.Info($"{nameof(SkiResortAttractivenessSystem)} created");
        }

        /// <summary>The first recompute of a process pays the first-use compile of the recompute's call tree (31.9 ms where the next ones
        /// take 1 to 2 ms): it is compiled on a worker (SkiWarmUp) at the first Game-mode preload. The [warm] line needs diagnostics.</summary>
        private static readonly WarmWalk s_Warm = new WarmWalk("Attractiveness [warm]: the recompute's call tree",
            typeof(SkiResortAttractivenessSystem), typeof(SkiResortScore), typeof(LiftServedRule), typeof(SkiBaseAreaSystem), typeof(BaseAreaRules), typeof(BaseLinkRules));

        /// <summary>A load (or leaving to the menu) writes the folded area lines of the city being left.
        /// Never throws: GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws
        /// (Game/GameSystemBase.cs:85-96, same in 1.6.2).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (mode == GameMode.Game)
                s_Warm.Start();
            try
            {
                FlushAllAreaLogs();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Attractiveness: folded area lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload, but the world's systems are destroyed while the
        /// logger still lives (LogWindow.cs header): the folded area lines are written here. Never throws.</summary>
        protected override void OnDestroy()
        {
            try
            {
                FlushAllAreaLogs();
            }
            catch (Exception)
            {
                // nothing left to report to
            }
            DisposePrefetch();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            // Every per-load map starts empty, whatever the mode (nothing of the previous city survives).
            ResetPrefetch();
            m_Disabled = false;
            m_Cur.Clear();
            m_Next.Clear();
            m_Generation++;
            m_LodgeSetRevision++;  // the lists were emptied (consumers re-copy)
            m_EfficiencyLinesSkipped = 0;
            m_AreaStates.Clear();
            m_PlacedSigns.Clear();
            m_RunsComing.Clear();
            m_HeldValues.Clear();
            m_LastRatings.Clear();
            m_RunAliases.Clear();
            m_DropProvider.Clear();
            m_ZeroSigns.Clear();
            m_AreaLogs.Clear();   // flushed in OnGamePreload
            m_ProviderAddedLogged.Clear();
            m_ZeroSignLogged.Clear();
            m_DampedTicks.Clear();
            m_DampedLogged.Clear();
            ResetMerged();
            ResetWhatIf();   // the what-if cache and its cost counters are per load
            m_CensusOpenLogged = false;
            m_HeldCount = 0;
            m_StructuralPending = m_SoftPending = false;
            m_PendingReason = null;
            m_Tick = 0;
            m_LastRecomputeTick = -Tuning.MinSoftGapTicks;
            m_TicksUntilRefresh = Tuning.PeriodicRefreshTicks;
            m_CountersPrimed = false;
            m_LastSnowSettled = false;  // the SnowSettled edge starts from false each load
            m_StateHash = 0UL;
            m_LastReason = "-";
            m_Recomputes = m_Requests = 0;
            m_RecomputesByReason.Clear();
            m_RequestsByReason.Clear();
            m_CostCount = m_PollCount = 0;
            m_CostSumMs = m_CostMaxMs = m_PollSumMs = 0.0;
            m_FirstRecomputeMs = -1.0;
            m_FirstPairsText = "-";
            m_CostWarned = false;
            m_CostWarnDay = int.MinValue;
            m_CostMaxMonth = SkiDayRules.NoMonth;
            m_CostMaxMinute = -1;
            m_SignIndex.Clear();
            m_BaseXz.Clear();
            m_LodgeXz.Clear();
            m_PatrolXz.Clear();
            m_TopLevel.Clear();  // links are re-logged once per load (the first recompute links every building)
            m_ParkScope.Clear();   // the load's first recompute walks the city (ParkScope.cs)
            m_ParkLodges.Clear();
            m_ParkReplayed = false;
            m_ParkWalkTicks = 0;
            m_ParkWalkSumMs = m_ParkWalkMaxMs = m_CostMaxParkMs = 0.0;
            m_CostMaxReplayed = false;
            m_ClockLines = m_ParkChecks = m_ParkCheckFails = 0;
            m_TopKind.Clear();
            m_TopXz.Clear();
            m_TopLinks.Clear();
            m_TopLinksNext.Clear();
            m_PausedRecomputes = 0;
            m_TopKindOf.Clear();
            m_TopLinkLines = 0;
            m_SupplyWatch.Clear();
            m_SupplyWatchNext.Clear();
            m_SupplyWatchRevision++;
            m_RingCache.Clear();
            m_BuildingLots.Clear();
            m_BuildingLotsKnown = false;
            BuildingLotsRevision++;
            m_SupplyRaw.Clear();
            m_SupplyStates.Clear();
            m_SupplySignature = 0UL;
            m_SupplyRawKnown = false;
            m_SupplyGaps.Clear();
            m_SupplyWalks = 0;
            m_PositionsDue = true;   // the load's recompute is structural anyway
            m_PositionReads = m_PositionFallbacks = 0;

            if (mode != GameMode.Game && mode != GameMode.Editor)
                return;
            LogLodgePrefabs();
            if (mode != GameMode.Game)
                return;

            Mod.RefreshTourismOverhaulDetection(); // fixes the OnLoad-time load-order race
            ReadHeldValues();
            ReadSettings(out int k, out int backcountry, out bool gating);
            // Integers and fixed text only, or invariant culture (ArmModelText): the ladder, the per-type
            // lift values, the school and the patrol, every number from SkiCatalog.
            SkiLog.Armed("Attractiveness [arm]",
                "Attractiveness [arm]: one score per ski area: A = clamp(round((lodge applied + K × sqrt(S)) × staffing factor), 0, 300), staffing factor = sign efficiency averaged over one game day, 25-100 %, " +
                "S = (runs + lifts (summer: × each type's share) + school) × variety × vertical; " + ArmModelText() + "; band 0/6/12/20/28, unrateable 3; " +
                "size 1 + 0.3 ln(area / 20000 m²) in [0.25, 2] from 10000 m², proportional below (0.792 per ha); night ×1.25; natural ×0.5/0.75/1/1; " +
                "variety ×1.15; vertical / 600 m (max ×2); summer = no run worth more than 0; " +
                $"K {k}, backcountry {backcountry} %, snow gating {(gating ? "on" : "off")}; one lodge per area carries the whole A (a road lodge first, then the biggest), the others 0; " +
                $"held saved values {m_HeldValues.Count} lodge(s); first write waits for ratings and snow (max {Tuning.RatingHoldMaxTicks} ticks); " +
                $"poll every {Tuning.StatePollTicks} ticks, backstop every {Tuning.PeriodicRefreshTicks} ticks");
            if (Mod.TourismOverhaulDetected)
                Mod.Log.Info("Attractiveness: Tourism Overhaul present — its crowding and park gate can damp the values we write " +
                             "(each damped lodge is logged once, §7.6); nothing to fold in");
            RequestRecompute(ReasonLoad);
        }

        /// <summary>Every lodge building's AttractivenessProvider as the save left it (the
        /// component is ISerializable, so it is deserialized before any tick).</summary>
        private void ReadHeldValues()
        {
            // The catalog's live lodge view, fetched once before the chunk loop.
            HashSet<Entity> lodgePrefabs = m_PrefabCatalog.LodgePrefabSet;
            if (lodgePrefabs.Count == 0 || m_ParkQuery.IsEmptyIgnoreFilter)
                return;
            m_ParkQuery.CompleteDependency();
            var entityHandle = GetEntityTypeHandle();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            m_ScratchEntities.Clear();
            using (var chunks = m_ParkQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (lodgePrefabs.Contains(prefabRefs[i].m_Prefab))
                            m_ScratchEntities.Add(entities[i]);
                    }
                }
            }
            for (int i = 0; i < m_ScratchEntities.Count; i++)
            {
                if (EntityManager.TryGetComponent(m_ScratchEntities[i], out AttractivenessProvider provider))
                    m_HeldValues[m_ScratchEntities[i]] = provider.m_Attractiveness;
            }
            m_ScratchEntities.Clear();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiResortAttractivenessSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !IsActive)
                    return; // lodge prefab not imported, or the ownership sets not ready — inert by design
                if (m_RunAliases.Any)
                    m_RunAliases.Apply(m_MoveRunState);

                m_Tick++;
                m_PrefabRO.Update(this);
                StepPrefetch();   // last tick's reads become the copy; this tick's job is scheduled before WriteProvidersJob
                CompareCounters();
                if (m_Tick % Tuning.StatePollTicks == 0)
                    PollState();
                if (--m_TicksUntilRefresh <= 0)
                {
                    m_TicksUntilRefresh = Tuning.PeriodicRefreshTicks;
                    m_PositionsDue = true;  // the backstop re-reads the positions too (Engine notes: Sync points)
                    RequestSoftRecompute(ReasonTimer);
                }
                AdvanceHolds();

                if (m_StructuralPending || (m_SoftPending && m_Tick - m_LastRecomputeTick >= Tuning.MinSoftGapTicks))
                {
                    string reason = m_PendingReason ?? ReasonTimer;
                    bool structural = m_StructuralPending;
                    m_StructuralPending = m_SoftPending = false;
                    m_PendingReason = null;
                    Recompute(reason, structural);
                }

                m_SimTick = true;   // vanilla AttractionSystem ran this frame: a merged building on its own slice reads V now
                // The structural changes of this tick go into an EndFrameBarrier buffer (no main-thread sync). Made here, in the
                // GameSimulation update, never in WriteProviders: the paused path reaches that from ModificationEnd (BARRIERPHASE).
                m_TickBuffer = m_EndFrameBarrier.CreateCommandBuffer();
                m_OnTick = true;
                try
                {
                    WriteProviders();
                }
                finally
                {
                    m_OnTick = false;
                    m_SimTick = false;
                }
                FlushAreaLogs();
                if (SkiResortSettings.DiagnosticsOn)
                    s_Warm.Flush();   // once per process, after the recompute's timer
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiResortAttractivenessSystem), " — attractiveness disabled until the next game load. Please report " +
                                                                    "this stack", e);
            }
        }


        /// <summary>K, backcountry (Mod.Settings with the Default* fallback, clamped as the model clamps) and
        /// gating through SnowLineSystem (one read per setting).</summary>
        private void ReadSettings(out int k, out int backcountry, out bool gating)
        {
            k = Mod.Settings?.AttractivenessScaleK ?? SkiResortSettings.DefaultAttractivenessScaleK;
            k = k < SkiResortScore.MinK ? SkiResortScore.MinK : (k > SkiResortScore.MaxK ? SkiResortScore.MaxK : k);
            backcountry = Mod.Settings?.BackcountryValuePercent ?? SkiResortSettings.DefaultBackcountryValuePercent;
            backcountry = backcountry < 0 ? 0 : (backcountry > 100 ? 100 : backcountry);
            gating = m_SnowLine.IsSnowGatingEnabled();
        }

        /// <summary>Four int counters, the settings, the SnowSettled edge. The first
        /// tick of a load only records them (the load's own structural recompute covers that tick).</summary>
        private void CompareCounters()
        {
            int bind = m_Ownership.BindGeneration;
            int census = m_Census.Revision;
            int bases = m_Bases != null ? m_Bases.Revision : 0;
            int rating = m_Catalog.RatingRevision;
            int snow = m_Injection.RunSnowGeneration;
            ReadSettings(out int k, out int backcountry, out bool gating);
            float radius = SkiRunOwnershipSystem.TetherMeters;
            bool settled = m_Injection.SnowSettled;

            if (!m_CountersPrimed)
            {
                m_CountersPrimed = true;
                m_LastBindGeneration = bind;
                m_LastCensusRevision = census;
                m_LastBaseRevision = bases;
                m_LastRatingRevision = rating;
                m_LastSnowGeneration = snow;
                m_LastK = k;
                m_LastBackcountry = backcountry;
                m_LastGating = gating;
                m_LastRadiusM = radius;
            }
            else
            {
                if (bind != m_LastBindGeneration)
                {
                    m_LastBindGeneration = bind;
                    RequestRecompute(ReasonBinding);
                }
                if (census != m_LastCensusRevision)
                {
                    m_LastCensusRevision = census;
                    RequestRecompute(ReasonCensus);
                }
                if (bases != m_LastBaseRevision)
                {
                    m_LastBaseRevision = bases;   // a member moved outside a recompute (RefreshBases notes the changes a recompute finds)
                    RequestRecompute(ReasonBases);
                }
                if (k != m_LastK || backcountry != m_LastBackcountry || gating != m_LastGating)
                {
                    Mod.Log.Info($"Attractiveness [settings]: K {m_LastK} → {k}, backcountry {m_LastBackcountry} % → {backcountry} %, " +
                                 $"snow gating {(m_LastGating ? "on" : "off")} → {(gating ? "on" : "off")} — recompute");
                    m_LastK = k;
                    m_LastBackcountry = backcountry;
                    m_LastGating = gating;
                    RequestRecompute(ReasonSettings);
                }
                if (radius != m_LastRadiusM)
                {
                    // Without this the links would follow only at the next backstop (PeriodicRefreshTicks, ~4,096 frames).
                    Mod.Log.Info(Invariant($"Attractiveness [settings]: ski area radius {m_LastRadiusM:F0} m → {radius:F0} m — recompute (lifts and buildings re-link; bound runs keep their sign)"));
                    m_LastRadiusM = radius;
                    m_PositionsDue = true;
                    RequestRecompute(ReasonSettings);
                }
                if (rating != m_LastRatingRevision)
                {
                    m_LastRatingRevision = rating;
                    RequestSoftRecompute(ReasonRating);
                }
                if (snow != m_LastSnowGeneration)
                {
                    m_LastSnowGeneration = snow;
                    RequestSoftRecompute(ReasonSnow);
                }
            }
            // The SnowSettled false → true edge while an area is held.
            if (settled && !m_LastSnowSettled && m_HeldCount > 0)
                RequestSoftRecompute(ReasonSnowSettled);
            m_LastSnowSettled = settled;
        }

        /// <summary>Every StatePollTicks, one hash of each area's efficiency percent and lodge on/off
        /// bits (ReadSign, the same reads as the recompute) and the census power signature. A change asks for
        /// a soft recompute.</summary>
        private void PollState()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ulong hash = SkiRunRatingRules.FnvOffset;
            for (int s = 0; s < m_Cur.SlotCount; s++)
                ReadSign(m_Cur.Slots[s].Sign, null, ref hash);
            StepSupply();  // a hold that ran out between recomputes shows in the hash below
            LinkTopLevel(null, ref hash);  // the top-level buildings' on/off bits and lodge efficiency (the last walk's list)
            hash = SkiRunRatingRules.Mix(hash, unchecked((uint)m_Census.ComputePowerSignature()));
            MixPollTail(ref hash);
            m_PollCount++;
            m_PollSumMs += SkiFrameCost.Ms(t0);
            if (hash != m_StateHash)
            {
                m_StateHash = hash;
                RequestSoftRecompute(ReasonState);
            }
        }

        /// <summary>The words PollState mixes in after the power signature. The recompute stores its hash with the same tail, so a
        /// poll right after a recompute reads the same hash and asks for none.</summary>
        private void MixPollTail(ref ulong hash)
        {
            hash = SkiRunRatingRules.Mix(hash, unchecked((uint)m_LiftCharge.ClosedSignature));
            m_RiderService ??= World.GetExistingSystemManaged<SkiRiderSystem>();
            hash = SkiRunRatingRules.Mix(hash, unchecked((uint)(m_RiderService?.ServiceRevision ?? 0)));   // a Close lift / Open lift applied
            hash = SkiRunRatingRules.Mix(hash, CalendarSignature());   // the calendar season turns: a closed resort's lodge base follows; a season hold that starts or ends
        }

        /// <summary>HoldTicks + 1 per tick for every held area. Reaching the cap asks for a
        /// structural recompute (which then writes anyway).</summary>
        private void AdvanceHolds()
        {
            if (m_HeldCount == 0)
                return;
            for (int s = 0; s < m_Cur.SlotCount; s++)
            {
                AreaSlot slot = m_Cur.Slots[s];
                if (!slot.Held || !m_AreaStates.TryGetValue(slot.Sign, out AreaState state) || state.FirstWriteDone)
                    continue;
                state.HoldTicks++;
                if (state.HoldTicks == Tuning.RatingHoldMaxTicks)
                    RequestRecompute(ReasonHold);
            }
        }


        private void Recompute(string reason, bool structural)
        {
            s_Warm.Note("recompute");
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Recomputes++;
            m_LastReason = reason;
            m_RecomputesByReason.TryGetValue(reason, out int byReason);
            m_RecomputesByReason[reason] = byReason + 1;
            m_LastRecomputeTick = m_Tick;

            ReadSettings(out int k, out int backcountry, out bool gating);
            m_WhatIfReady = false;   // the served-rule inputs below are rebuilt; the what-if waits for the swap
            Snapshot next = m_Next;
            next.Clear();
            m_DropProvider.Clear();
            m_ZeroSigns.Clear();

            // 1. Signs and lodge buildings (one park walk), then each sign's efficiency and lodges. Positions
            // (the Transform sync) only when due: a structural recompute or the backstop (Engine notes: Sync points).
            bool readPositions = structural || m_PositionsDue;
            m_PositionsDue = false;
            readPositions = CollectAreas(next, readPositions);
            m_PositionsReadThisRecompute = readPositions;
            if (readPositions)
            {
                m_LodgeXz.Clear();  // re-read when due, like m_BaseXz
                m_PatrolXz.Clear();
                m_TopXz.Clear();
                m_RingCache.Clear();
            }
            ulong stateHash = SkiRunRatingRules.FnvOffset;
            m_LodgeClaimed.Clear();
            for (int s = 0; s < next.SlotCount; s++)
                ReadSign(next.Slots[s].Sign, next.Slots[s], ref stateHash);
            LinkTopLevel(next, ref stateHash);  // top-level buildings by distance (after the signs)
            RefreshBases();                     // the base areas of these links, for the supply and the summit lodges below
            ReadPatrolPositions(next);  // each area's active patrol huts' xz

            // 2. Member runs (bound-run walk): rating, snow, top node.
            CollectRuns(next);

            // 3. The served rule, once for every member run against every lift of the city.
            bool censusArmed = m_Census.IsArmed;
            m_ServeLifts.Clear();
            m_ServeClosed.Clear();
            m_Chords.Clear();
            if (censusArmed)
            {
                m_Census.CopyServeLifts(m_ServeLifts, m_Chords);
                m_LiftCharge.MarkClosedForDay(m_ServeLifts);   // a lift the player keeps closed serves nothing, in both passes below
                for (int i = 0; i < m_ServeLifts.Count; i++)
                    m_ServeClosed.Add(m_ServeLifts[i].ParkLift && (PlayerClosed(LiftCensusSystem.Ent(m_ServeLifts[i].Base)) ||
                                                                    PlayerClosed(LiftCensusSystem.Ent(m_ServeLifts[i].Top))));
                // THE served rule with downhill run links (a run skiers get onto downhill from a served run is served). Links are
                // rebuilt only when an outline or height array, a slot or the run set changed (RunLinks.Build keeps its graph
                // otherwise). So the pair pass does not run on every soft recompute. The lift part (Assign) is the same cost as before.
                m_RunLinks.Build(m_RunOutlines, m_RunHeights, m_RunAreas);
                // Cat tracks carry service level or downhill along themselves (the track mask): the same rule as
                // SkiResortStatsSystem.AssignServedLifts.
                m_TrackRuns.Clear();
                bool anyTrack = false;
                for (int i = 0; i < m_RunRefs.Count; i++)
                {
                    RunRef lr = m_RunRefs[i];
                    bool track = RunKindRules.IsCatTrackLink(next.Slots[lr.Slot].Runs[lr.Index].Kind);
                    m_TrackRuns.Add(track);
                    anyTrack |= track;
                }
                // The same rule with every finished lift powered, for the as-if-open score (ComputePresale). Only while a lift has no power:
                // the answer is the live one otherwise. It runs first, because the live pass below leaves its answer in the shared lists.
                m_ServedFull.Clear();
                if (LiftServedRule.AllPowered(m_ServeLifts, m_FullLifts))
                {
                    LiftServedRule.AssignLinked(m_RunTops, m_RunLinks, m_FullLifts, m_Chords, m_ServingLift, m_ServingDistance,
                                                m_ServedCount, m_ServedRoot, m_ServedVia, anyTrack ? m_TrackRuns : null);
                    for (int i = 0; i < m_ServedRoot.Count; i++)
                        m_ServedFull.Add(m_ServedRoot[i] >= 0);
                }
                // Once more with the lifts that the player keeps closed: the stars and the goals count what stands. Only while there is one.
                m_ServedBuilt.Clear();
                if (LiftServedRule.AsBuilt(m_ServeLifts, m_FullLifts))
                {
                    LiftServedRule.AssignLinked(m_RunTops, m_RunLinks, m_FullLifts, m_Chords, m_ServingLift, m_ServingDistance,
                                                m_ServedCount, m_ServedRoot, m_ServedVia, anyTrack ? m_TrackRuns : null);
                    for (int i = 0; i < m_ServedRoot.Count; i++)
                        m_ServedBuilt.Add(m_ServedRoot[i] >= 0);
                }
                LiftServedRule.AssignLinked(m_RunTops, m_RunLinks, m_ServeLifts, m_Chords, m_ServingLift, m_ServingDistance,
                                            m_ServedCount, m_ServedRoot, m_ServedVia, anyTrack ? m_TrackRuns : null);
            }
            else if (!m_CensusOpenLogged && m_RunRefs.Count > 0)
            {
                m_CensusOpenLogged = true;
                Mod.Log.Info("Attractiveness: lift census not armed — every member run counts as lift-served until it is " +
                             "(fail open, e1-spec R2); once per load");
            }
            for (int i = 0; i < m_RunRefs.Count; i++)
            {
                RunRef rr = m_RunRefs[i];
                AreaSlot slot = next.Slots[rr.Slot];
                SkiResortScore.RunInput input = slot.Runs[rr.Index];
                input.Served = !censusArmed || m_ServedRoot[i] >= 0;  // directly served OR reached downhill from a served run
                input.ParkLift = input.ParkLiftBuilt = false;
                if (censusArmed && input.ParkSize > 0)
                    input.ParkLift = LiftServedRule.ParkLiftReaches(m_RunTops[i], m_ServeLifts, m_Chords, m_ServeClosed, out input.ParkLiftBuilt);
                if (censusArmed && m_ServedVia[i] >= 0)
                {
                    RunRef via = m_RunRefs[m_ServedVia[i]];   // same slot by construction (links never cross areas)
                    slot.ServedVia[rr.Index] = next.Slots[via.Slot].RunEntities[via.Index];
                }
                // Patrolled = the run's top node within PatrolRule.RadiusM of an active patrol
                // hut of its own area (the served rule's test point, NaN without facts → not patrolled).
                if (slot.PatrolXz.Count > 0)
                {
                    float3 top = m_RunTops[i];
                    input.Patrolled = PatrolRule.Patrolled(new float2(top.x, top.z), slot.PatrolXz);
                }
                slot.Runs[rr.Index] = input;
                while (slot.ServedFull.Count <= rr.Index)
                {
                    slot.ServedFull.Add(false);
                    slot.ServedBuilt.Add(false);
                    slot.PatrolledFull.Add(false);
                }
                slot.ServedFull[rr.Index] = input.Served || (censusArmed && i < m_ServedFull.Count && m_ServedFull[i]);
                slot.ServedBuilt[rr.Index] = slot.ServedFull[rr.Index] || (censusArmed && i < m_ServedBuilt.Count && m_ServedBuilt[i]);
                slot.PatrolledFull[rr.Index] = PatrolRule.Patrolled(new float2(m_RunTops[i].x, m_RunTops[i].z), slot.PatrolFullXz);
            }
            next.Chords = m_Chords.Count;
            UpdateSupply(next, censusArmed);

            // 4. Lifts (census rows with both stations live), resolved to an area.
            CollectLifts(next, readPositions);
            PlaceMerged(next);
            FoldLodgeEfficiency(next);
            stateHash = SkiRunRatingRules.Mix(stateHash, unchecked((uint)m_Census.ComputePowerSignature()));
            MixPollTail(ref stateHash);   // the same words as PollState, so the next poll matches

            // 5. Score each area, holds, write lists, views, area logs.
            ScoreAreas(next, k, backcountry, gating, reason);
            FindRunsElsewhere(next, censusArmed);

            // 6. Orphan lodges (listed by no live sign) carry no provider.
            foreach (Entity lodge in m_LiveLodges)
            {
                if (!m_LodgeClaimed.Contains(lodge) && !m_MergedTier.ContainsKey(lodge) && EntityManager.HasComponent<AttractivenessProvider>(lodge))
                    m_DropProvider.Add(new DropEntry { Lodge = lodge, SwitchedOff = false });
            }

            // 7. Publish: compare, swap, prune.
            bool changed = SnapshotChanged(m_Cur, next);
            // A free lodge (near no sign) moves no slot: the park-lodge list is the only trace, and the hub reads it (CopyParkLodges)
            ulong parkLodgeSig = ParkLodgeSig();
            if (parkLodgeSig != m_ParkLodgeSig)
            {
                m_ParkLodgeSig = parkLodgeSig;
                changed = true;
            }
            if (LodgeSetChanged(m_Cur, next))
                m_LodgeSetRevision++;
            m_Next = m_Cur;
            m_Cur = next;
            if (changed)
                m_Generation++;
            Prune();
            m_StateHash = stateHash;
            m_WhatIfCensusArmed = censusArmed;
            m_WhatIfReady = true;   // m_RunRefs / m_RunTops / m_ServeLifts now describe m_Cur
            if (m_PlacedSigns.Count > 0 && censusArmed)
                MoveRunsToPlacedSigns();

            // 8. Cost. The first recompute of a load pays one-off costs (Mono JIT of this call tree on the
            // session's first load, the first sync on the park query after the load, the first-call log lines
            // written inside the timed span). So it is kept apart. It is not in the mean or max, and not tested for the
            // WARN. The [cost] line and the DUMP print it on its own.
            double ms = SkiFrameCost.Ms(t0);
            double parkMs = SkiFrameCost.TicksMs(m_ParkWalkTicks);   // the park walk or its replay (CollectAreas), the [clock] split
            SkiPerfMeter.Pass(PerfPass.AttractivenessRecompute, ms);
            if (m_Recomputes == 1)
            {
                m_FirstRecomputeMs = ms;
                m_FirstPairsText = Invariant($"run-link pairs {m_RunLinks.PairsTested} tested, {m_RunLinks.PairsReused} by a memo ({m_RunLinks.PairsFromPeer} from the hub's graph)") +
                                   ParkSplitText(parkMs, m_ParkReplayed, ms);
                return;
            }
            CheckParkReplay();   // diagnostics only, after the timed span
            // Only recomputes with at least one area count toward the [cost] line and its WARN (an empty city's are trivial).
            if (m_Cur.SlotCount == 0)
                return;
            m_CostCount++;
            m_CostSumMs += ms;
            m_ParkWalkSumMs += parkMs;
            if (parkMs > m_ParkWalkMaxMs)
                m_ParkWalkMaxMs = parkMs;
            // The game clock of this recompute (TimeSystem: normalizedTime, year, normalizedDate,
            // daysPerYear, as SkiLiftTicketSystem's midday re-arm reads them).
            float t = m_Time.normalizedTime;
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            int monthKey = SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate);
            int minute = SkiDayTiming.MinuteOfDay(t);
            if (ms > m_CostMaxMs)
            {
                m_CostMaxMs = ms;
                m_CostMaxMonth = monthKey;
                m_CostMaxMinute = minute;
                m_CostMaxParkMs = parkMs;
                m_CostMaxReplayed = m_ParkReplayed;
                // Diagnostics on: each new slowest recompute of the load names its split (a few lines per load, after the timed span)
                if (SkiResortSettings.DiagnosticsOn && m_ClockLines < ClockLinesMax)
                {
                    m_ClockLines++;
                    Mod.Log.Info(Invariant($"Attractiveness [clock]: slowest recompute so far this load (recompute {m_Recomputes}, reason '{reason}'): {ms:F2} ms") +
                                 ParkSplitText(parkMs, m_ParkReplayed, ms) +
                                 Invariant($"; park scope {m_ParkScope.Count} building(s) of ours, {m_ParkScope.Walks} full walk(s), {m_ParkScope.Replays} replay(s) this load") +
                                 (m_ClockLines == ClockLinesMax ? " (last [clock] line this load)" : ""));
                }
            }
            int runs = m_Cur.Runs.Count;
            if (SkiDayRules.MiddayRearmDue(m_CostWarned, t, day, m_CostWarnDay))
                m_CostWarned = false;  // once per game day, re-armed at midday
            if (ms > Tuning.CostWarnMs && !m_CostWarned)
            {
                m_CostWarned = true;
                m_CostWarnDay = SkiDayRules.DoneDayOf(t, day);
                Mod.Log.Warn(Invariant($"Attractiveness [cost]: one recompute took {ms:F2} ms (> 2 ms) — ") +
                             $"{m_Cur.SlotCount} area(s), {runs} run(s), {m_Cur.LiftCount} lift(s); reason '{reason}' at " +
                             $"{MonthClockText(monthKey, minute)} (once per game day, re-armed at midday; the load's first " +
                             "recompute is not tested)" + ParkSplitText(parkMs, m_ParkReplayed, ms));
            }
            if (m_CostCount == Tuning.CostReportRecomputes)
            {
                double pollMean = m_PollCount > 0 ? m_PollSumMs / m_PollCount : 0.0;
                Mod.Log.Info(Invariant($"Attractiveness [cost]: {Tuning.CostReportRecomputes} recomputes with an area, mean {m_CostSumMs / m_CostCount:F3} ms, ") +
                             Invariant($"max {m_CostMaxMs:F3} ms (last: {m_Cur.SlotCount} area(s), {runs} run(s), {m_Cur.LiftCount} lift(s), ") +
                             Invariant($"{m_Cur.LiveLodges} lodge(s), {m_Cur.Chords} chord(s)); state poll mean {pollMean:F3} ms over {m_PollCount} poll(s); ") +
                             Invariant($"first recompute after the load {m_FirstRecomputeMs:F3} ms (one-off costs, not in mean or max; {m_FirstPairsText}); ") +
                             Invariant($"park walk mean {m_ParkWalkSumMs / m_CostCount:F3} ms, max {m_ParkWalkMaxMs:F3} ms; the max recompute's park walk {m_CostMaxParkMs:F3} ms ") +
                             Invariant($"({(m_CostMaxReplayed ? "replay" : "full walk")}); {m_ParkScope.Walks} full walk(s), {m_ParkScope.Replays} replay(s) of the park scope this load"));
            }
        }

        /// <summary>The park walk: one slot per live Welcome Sign, every lodge building into m_LiveLodges. A full walk (WalkPark) at the
        /// load's first recompute and whenever a Park building was created, removed or retagged since the last one; else the replay of the last
        /// walk's hits in O(ours), with no sync (ParkScope.cs, Engine notes: Park scope). Then the sign index for the lift
        /// rule (Engine notes: Sync points). It is re-read from the signs' Transforms when
        /// <paramref name="readPositions"/>, else kept from the last read. It is read anyway, and counted, when it no longer holds exactly
        /// this walk's signs (a missed tag). Returns whether positions were read.</summary>
        private bool CollectAreas(Snapshot next, bool readPositions)
        {
            m_LiveLodges.Clear();
            m_TopLevel.Clear();
            m_TopKind.Clear();
            m_ParkLodges.Clear();
            // The park walk, or its replay while no Park building changed since (ParkScope.cs): the same hits in the same order.
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            uint parkOrder = (uint)EntityManager.GetComponentOrderVersion<Game.Buildings.Park>();
            int catalogGeneration = m_PrefabCatalog.Generation;
            m_ParkReplayed = m_ParkScope.CanReplay(parkOrder, catalogGeneration) && ScopeAlive();
            if (m_ParkReplayed)
                m_ParkScope.Replays++;
            else
            {
                m_ParkScope.BeginWalk(parkOrder, catalogGeneration);
                WalkPark(m_ParkScope);
                m_ParkScope.EndWalk();
            }
            ApplyParkScope(next);
            m_ParkWalkTicks = System.Diagnostics.Stopwatch.GetTimestamp() - w0;
            CollectMerged();
            next.LiveLodges = m_LiveLodges.Count;

            if (!readPositions && !SignIndexMatches(next))
            {
                readPositions = true;
                m_PositionFallbacks++;
            }
            if (readPositions)
            {
                // Through the read-only lookup (ReadTransform): EntityManager.GetComponentData would complete every job that writes
                // Transform (the move systems), a wait that grows with the city.
                m_SignIndex.Clear();
                for (int s = 0; s < next.SlotCount; s++)
                {
                    Entity sign = next.Slots[s].Sign;
                    float2 xz = ReadTransform(sign, out Game.Objects.Transform t)
                        ? t.m_Position.xz
                        : new float2(float.NaN, float.NaN);   // never resolves (SkiResortIndex: non-finite)
                    m_SignIndex.Add(LiftCensusSystem.Ref(sign), xz);
                }
                m_PositionReads++;
            }
            return readPositions;
        }

        // The park walk's scope (ParkScope.cs): our Park buildings of the last full walk in walk order, replayed while Park's order version and
        // the catalog generation stand still. m_ParkLodges: the lodge buildings of this recompute's walk or replay, in walk order (merged buildings
        // not included), for SkiResortStatsSystem (CopyParkLodges). The ticks and counts feed the [cost] line, the WARN and the [clock] line.
        private readonly ParkScope<Entity> m_ParkScope = new ParkScope<Entity>();
        private readonly ParkScope<Entity> m_ParkCheck = new ParkScope<Entity>();   // the diagnostics check's fresh walk
        private readonly List<Entity> m_ParkLodges = new List<Entity>(8);
        private bool m_ParkReplayed;
        private ulong m_ParkLodgeSig;   // ParkLodgeSig() at the last publish

        /// <summary>An order-sensitive hash of m_ParkLodges (count, index, version). It moves Generation when the list changes.</summary>
        private ulong ParkLodgeSig()
        {
            ulong h = 1469598103934665603UL ^ (ulong)m_ParkLodges.Count;
            for (int i = 0; i < m_ParkLodges.Count; i++)
            {
                Entity e = m_ParkLodges[i];
                h = (h ^ (uint)e.Index) * 1099511628211UL;
                h = (h ^ (uint)e.Version) * 1099511628211UL;
            }
            return h;
        }
        private long m_ParkWalkTicks;
        private double m_ParkWalkSumMs, m_ParkWalkMaxMs, m_CostMaxParkMs;
        private bool m_CostMaxReplayed;
        private int m_ClockLines, m_ParkChecks, m_ParkCheckFails;
        private const int ClockLinesMax = 8;          // [clock] lines per load (diagnostics on): one per new slowest recompute
        private const int ParkCheckEvery = 64;        // diagnostics on: the 1st replay of a load and every 64th is compared with a fresh walk

        /// <summary>The full park walk into <paramref name="into"/>: every Game.Buildings.Park building's PrefabRef (syncs PrefabRef's writers only,
        /// chunk reads do not wait on running jobs: the ownership engine notes' rule, ParkedVehiclesSystem.cs:1732) against the sign set and the
        /// catalog's lodge, school, patrol hut and depot sets. Owner presence is an archetype fact (chunk.Has reads no component data, no sync).
        /// A lodge, school or patrol hut without Owner is TOP-LEVEL (Engine notes: Top-level buildings). One with an Owner is counted for no area.</summary>
        private void WalkPark(ParkScope<Entity> into)
        {
            if (m_ParkQuery.IsEmptyIgnoreFilter)
                return;
            // The live lodge view, once before the chunk loop.
            HashSet<Entity> lodgePrefabs = m_PrefabCatalog.LodgePrefabSet;
            HashSet<Entity> schoolPrefabs = m_PrefabCatalog.SchoolPrefabSet;
            HashSet<Entity> patrolPrefabs = m_PrefabCatalog.PatrolPrefabSet;
            HashSet<Entity> depotPrefabs = m_PrefabCatalog.DepotPrefabSet;
            EntityManager.CompleteDependencyBeforeRO<PrefabRef>();
            var entityHandle = GetEntityTypeHandle();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            var ownerHandle = GetComponentTypeHandle<Owner>(isReadOnly: true);
            using (var chunks = m_ParkQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    bool owned = chunks[c].Has(ref ownerHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity prefab = prefabRefs[i].m_Prefab;
                        into.Add(entities[i], ParkScopeRules.Classify(m_Ownership.IsGatePrefab(prefab), lodgePrefabs.Contains(prefab),
                            schoolPrefabs.Contains(prefab), patrolPrefabs.Contains(prefab), depotPrefabs.Contains(prefab), owned));
                    }
                }
            }
        }

        /// <summary>A replay's guard on top of the order version: every recorded building still exists and is neither Deleted nor Temp (archetype
        /// checks, no sync). False forgets the record, so this recompute walks.</summary>
        private bool ScopeAlive()
        {
            for (int i = 0; i < m_ParkScope.Count; i++)
            {
                Entity e = m_ParkScope.BuildingAt(i);
                if (!EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e))
                {
                    m_ParkScope.Invalidate();
                    return false;
                }
            }
            return true;
        }

        /// <summary>The scope into this recompute: a slot per sign, the live lodges (m_LiveLodges, m_ParkLodges) and the top-level list, in walk
        /// order (what the chunk loop did before the scope).</summary>
        private void ApplyParkScope(Snapshot next)
        {
            for (int i = 0; i < m_ParkScope.Count; i++)
            {
                Entity e = m_ParkScope.BuildingAt(i);
                switch (m_ParkScope.RoleAt(i))
                {
                    case ParkScopeRules.Role.Sign:
                        next.AddSlot(e);
                        break;
                    case ParkScopeRules.Role.Lodge:
                        m_LiveLodges.Add(e);
                        m_ParkLodges.Add(e);
                        AddTopLevel(e, SchoolLinkRules.KindLodge);
                        break;
                    case ParkScopeRules.Role.LodgeOwned:
                        m_LiveLodges.Add(e);
                        m_ParkLodges.Add(e);
                        break;
                    case ParkScopeRules.Role.School:
                        AddTopLevel(e, SchoolLinkRules.KindSchool);
                        break;
                    case ParkScopeRules.Role.Patrol:
                        AddTopLevel(e, SchoolLinkRules.KindPatrol);
                        break;
                    case ParkScopeRules.Role.Depot:
                        AddTopLevel(e, SchoolLinkRules.KindDepot);
                        break;
                }
            }
        }

        /// <summary>A recompute of this load holds the park scope's lodge list (CopyParkLodges answers).</summary>
        internal bool ParkLodgesReady => !m_Disabled && IsActive && m_Recomputes > 0;

        /// <summary>The lodge buildings of the last recompute's park walk (owned ones too, merged buildings not), in walk order, minus any
        /// removed since (Exists / Deleted: archetype checks, no sync). False (list empty) when there is no recompute of this load to read
        /// (inactive, disabled, none yet): the caller walks the city itself. A lodge placed since the last recompute is missing until the
        /// next one (the watch asks for it at once; paused it runs at once). SkiResortStatsSystem's lodge list.</summary>
        internal bool CopyParkLodges(List<Entity> into)
        {
            into.Clear();
            if (!ParkLodgesReady)
                return false;
            for (int i = 0; i < m_ParkLodges.Count; i++)
            {
                Entity e = m_ParkLodges[i];
                if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e))
                    into.Add(e);
            }
            return true;
        }

        /// <summary>Diagnostics on, after the timed span: the first replay of a load and every ParkCheckEvery-th one are compared with a fresh
        /// full walk (same order and roles). A mismatch WARNs once per load, forgets the record and counts (DUMP); the next recompute walks.</summary>
        private void CheckParkReplay()
        {
            if (!m_ParkReplayed || !SkiResortSettings.DiagnosticsOn || (m_ParkScope.Replays - 1) % ParkCheckEvery != 0)
                return;
            uint order = (uint)EntityManager.GetComponentOrderVersion<Game.Buildings.Park>();
            m_ParkCheck.BeginWalk(order, m_PrefabCatalog.Generation);
            WalkPark(m_ParkCheck);
            m_ParkChecks++;
            int diff = -1;
            int n = Math.Max(m_ParkScope.Count, m_ParkCheck.Count);
            for (int i = 0; i < n && diff < 0; i++)
            {
                if (i >= m_ParkScope.Count || i >= m_ParkCheck.Count || m_ParkScope.BuildingAt(i) != m_ParkCheck.BuildingAt(i) ||
                    m_ParkScope.RoleAt(i) != m_ParkCheck.RoleAt(i))
                    diff = i;
            }
            if (diff < 0)
            {
                if (m_ParkChecks == 1)
                    Mod.Log.Info(Invariant($"Attractiveness [scope] check: the replay equals a fresh park walk ({m_ParkScope.Count} building(s) of ours, same order and roles); checked every {ParkCheckEvery} replays with diagnostics on"));
                return;
            }
            m_ParkScope.Invalidate();
            if (m_ParkCheckFails++ == 0)
                Mod.Log.Warn(Invariant($"Attractiveness [scope] check: the replay differs from a fresh park walk at entry {diff} ({m_ParkScope.Count} recorded, {m_ParkCheck.Count} walked); the next recompute walks (once per load, counted in the DUMP)"));
        }

        /// <summary>"; park walk 0.42 ms (full walk), the rest 1.10 ms" for the WARN and the [clock] line.</summary>
        private static string ParkSplitText(double parkMs, bool replayed, double totalMs) =>
            Invariant($"; park walk {parkMs:F2} ms ({(replayed ? "replay" : "full walk")}), the rest {Math.Max(0.0, totalMs - parkMs):F2} ms");

        /// <summary>The cached sign index holds exactly the signs of this walk (count and membership).</summary>
        private bool SignIndexMatches(Snapshot next)
        {
            if (m_SignIndex.Count != next.SlotCount)
                return false;
            for (int s = 0; s < next.SlotCount; s++)
            {
                if (m_SignIndex.IndexOf(LiftCensusSystem.Ref(next.Slots[s].Sign)) < 0)
                    return false;
            }
            return true;
        }

        /// <summary>One sign's efficiency, mixed into <paramref name="hash"/> — the state poll's input. With a slot (the recompute)
        /// it also fills the slot: efficiency, percent and the factors below 1 worst first. The lodges, the school and the patrol huts
        /// are top-level and counted by LinkTopLevel. Without a slot (the poll) it only hashes.</summary>
        private void ReadSign(Entity sign, AreaSlot slot, ref ulong hash)
        {
            hash = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(hash, unchecked((uint)sign.Index)), unchecked((uint)sign.Version));
            if (!EntityManager.Exists(sign))
            {
                hash = SkiRunRatingRules.Mix(hash, 0xFFFFFFFFu);
                return;
            }

            int count = 0, noStaffCount = 0;
            float staffing = 1f;
            List<Efficiency> factors = m_FactorScratch;
            if (ReadFactors(sign, factors))   // the prefetch copy (no wait on the Efficiency writers)
            {
                count = factors.Count;
                if (m_FactorValues.Length < count)
                    m_FactorValues = new float[count];
                if (m_NoStaffValues.Length < count)
                    m_NoStaffValues = new float[count];
                for (int i = 0; i < count; i++)
                {
                    Efficiency factor = factors[i];
                    // Game 1.7 ParkMaintenance is not part of the resort score (1.0.4 on 1.6.4 had no such factor; ResortParkRulesSystem).
                    if (ParkRules.IgnoredInScore(factor.m_Factor))
                        factor.m_Efficiency = 1f;
                    m_FactorValues[i] = factor.m_Efficiency;
                    // The three factors WorkProviderSystem writes (:279-281) split off for the top-level lodge slice.
                    if (factor.m_Factor == EfficiencyFactor.NotEnoughEmployees || factor.m_Factor == EfficiencyFactor.SickEmployees ||
                        factor.m_Factor == EfficiencyFactor.EmployeeHappiness)
                        staffing *= factor.m_Efficiency > 0f ? factor.m_Efficiency : 0f;
                    else
                        m_NoStaffValues[noStaffCount++] = factor.m_Efficiency;
                    if (slot != null && factor.m_Efficiency < 1f)
                        slot.Factors.Add(factor);
                }
            }
            float efficiency = SkiResortScore.SignEfficiency(m_FactorValues, count);
            int pct = (int)Math.Round(100.0 * efficiency);
            hash = SkiRunRatingRules.Mix(hash, unchecked((uint)pct));
            if (slot != null)
            {
                slot.EfficiencyValue = efficiency;
                slot.EfficiencyPct = pct;
                slot.SignEfficiencyPct = pct;  // LinkTopLevel may fold the area's top-level lodges in
                slot.SignStaffing = staffing;
                slot.SignNoStaffValue = noStaffCount == 0 ? 1f : SkiResortScore.SignEfficiency(m_NoStaffValues, noStaffCount);
                // Efficiency.CompareTo orders the highest value first (Efficiency.cs:36-43): reversed = worst first.
                slot.Factors.Sort();
                slot.Factors.Reverse();
            }

        }

        /// <summary>A school or patrol hut entry counts while its building exists and is neither Deleted
        /// nor Temp. They are not in the park walk: m_LiveLodges holds lodges only.</summary>
        private bool IsLiveUpgrade(Entity building)
        {
            return building != Entity.Null && EntityManager.Exists(building) && !EntityManager.HasComponent<Deleted>(building) &&
                   !EntityManager.HasComponent<Temp>(building);
        }

        /// <summary>One park-walk building without Owner into the top-level list, with its kind (SchoolLinkRules.Kind*).</summary>
        private void AddTopLevel(Entity building, byte kind)
        {
            m_TopLevel.Add(building);
            m_TopKind.Add(kind);
        }

        /// <summary>(Engine notes, Top-level buildings) Each top-level building of the last park walk mixes (entity, active) into
        /// <paramref name="hash"/> (three words, so the poll and the recompute agree). A top-level lodge also mixes in its efficiency
        /// percent. With <paramref name="next"/> (the recompute) the walk also:
        /// - resolves the building's sign (SchoolLinkRules.Resolve over this recompute's sign index, TetherMeters),
        /// - counts it into that area's slot,
        /// - folds the lodges into the area's efficiency,
        /// - logs link changes (SchoolLinkRules.Diff),
        /// - publishes the links.
        /// Active = the building's own Building.m_OptionMask not Inactive (BuildingUtils.cs:351-354). Reading Building syncs its writers
        /// (BuildingPoliciesSystem, RoadConnectionSystem), once per poll / recompute and only while a top-level building exists.</summary>
        private void LinkTopLevel(Snapshot next, ref ulong hash)
        {
            if (next != null)
            {
                m_TopLinksNext.Clear();
                m_SupplyWatchNext.Clear();
                m_BuildingLotsNext.Clear();
                m_RootRings.Clear();
                m_RootAreas.Clear();
                m_RootEntities.Clear();
                m_SupplyLodges.Clear();
                m_SupplyRings.Clear();
                m_SupplyAreas.Clear();
            }
            IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs = m_PrefabCatalog.LodgeDefs;
            for (int i = 0; i < m_TopLevel.Count; i++)
            {
                Entity building = m_TopLevel[i];
                byte kind = m_TopKind[i];
                bool live = IsLiveUpgrade(building);   // the poll walks the last recompute's list: a removed building reads not live
                Building data = default;
                bool hasData = live && ReadBuilding(building, out data);
                bool switchedOn = hasData && !BuildingUtils.CheckOption(data, BuildingOption.Inactive);
                // A destroyed patrol hut, school, depot or lodge is not active (DestroyedRules.Active). A merged
                // lodge keeps its own Destroyed state (MergedCandidate.Destroyed, MergeRules.State.Destroyed), so it reads switchedOn below.
                bool destroyed = live && EntityManager.HasComponent<Destroyed>(building);
                bool active = DestroyedRules.Active(hasData, switchedOn, destroyed);
                bool hasRoad = hasData && data.m_RoadEdge != Entity.Null;
                hash = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(hash,
                    unchecked((uint)building.Index)), unchecked((uint)building.Version)), active ? 1u : 0u);
                // A lodge's or depot's road edge and a road-optional lodge's supply: a change asks for a recompute. So ski-day targets, the
                // parking census and the carrier follow them.
                LodgeDef topDef = null;
                bool optional = false, supplied = false, merged = false;
                if (kind == SchoolLinkRules.KindDepot)
                    hash = SkiRunRatingRules.Mix(hash, hasRoad ? 1u : 0u);
                else if (kind == SchoolLinkRules.KindLodge)
                {
                    if (live && m_PrefabRO.TryGetComponent(building, out PrefabRef topRef))
                        lodgeDefs.TryGetValue(topRef.m_Prefab, out topDef);
                    if (topDef == null && live)
                    {
                        topDef = MergedDefOf(building);
                        merged = topDef != null;
                    }
                    optional = !merged && topDef != null && topDef.RoadRule == LodgeRoadRule.RoadOptional;
                    supplied = optional && SuppliedNow(building);
                    hash = SkiRunRatingRules.Mix(hash, (hasRoad ? 1u : 0u) | (supplied ? 2u : 0u));
                }
                float efficiency = 1f;
                if (kind == SchoolLinkRules.KindLodge && active)
                {
                    efficiency = ReadLodgeEfficiency(building, null, merged);
                    hash = SkiRunRatingRules.Mix(hash, unchecked((uint)(int)Math.Round(100.0 * efficiency)));
                }
                if (next == null)
                    continue;
                EntityRef id = LiftCensusSystem.Ref(building);
                m_TopKindOf[id] = kind;
                float2[] lot = live ? RingOf(building) : null;
                if (lot != null)
                    m_BuildingLotsNext.Add(lot);
                SchoolLinkRules.Link link = new SchoolLinkRules.Link { Sign = EntityRef.Null, Distance = float.PositiveInfinity };
                if (TryCachedXz(m_TopXz, building, out float2 xz))
                    link = SchoolLinkRules.Resolve(m_SignIndex, xz, kind == SchoolLinkRules.KindDepot ? SchoolLinkRules.DepotMaxDistance : SkiRunOwnershipSystem.TetherMeters);
                m_TopLinksNext[id] = link;
                if (optional && live)
                    m_SupplyWatchNext.Add(building);
                if (!link.Linked || !next.TryGetSlot(LiftCensusSystem.Ent(link.Sign), out AreaSlot slot))
                    continue;
                if (live && !merged && (kind == SchoolLinkRules.KindDepot || topDef != null))
                    AddSupplyInputs(next, slot, building, id, link.Distance, kind == SchoolLinkRules.KindDepot, topDef, hasRoad, active);
                if (kind == SchoolLinkRules.KindSchool)
                {
                    SchoolLinkRules.Count(ref slot.Schools, ref slot.SchoolActive, active, live);
                }
                else if (kind == SchoolLinkRules.KindPatrol)
                {
                    if (active)
                        slot.PatrolEntities.Add(building);
                    else if (live && !destroyed)
                        slot.PatrolClosed.Add(building);   // the as-if-open score counts it
                }
                else if (kind == SchoolLinkRules.KindDepot)
                {
                    if (live && m_PrefabRO.TryGetComponent(building, out PrefabRef depotRef) && depotRef.m_Prefab == m_PrefabCatalog.EntityOf(SkiCatalog.Names.BusStation))
                        slot.BusStations.Add(building);
                    if (active)
                    {
                        slot.DepotActive.Add(building);
                        slot.DepotRoad.Add(hasRoad);
                    }
                    else if (live && !destroyed && hasRoad)
                        slot.DepotRest.Add(building);
                }
                else if (merged)
                {
                    // Placed after the runs and lifts are known (PlaceMerged): counted only within SlopesideMaxM of them.
                    if (m_LodgeClaimed.Add(building))
                        slot.MergedPending.Add(new MergedCandidate
                        {
                            Lodge = building,
                            Def = topDef,
                            Active = switchedOn,
                            HasRoad = hasRoad,
                            Destroyed = destroyed,
                            Own = switchedOn ? ReadLodgeEfficiency(building, null, true) : 1f,
                        });
                }
                else if (m_LiveLodges.Contains(building) && m_LodgeClaimed.Add(building))
                {
                    Entity prefab = m_PrefabRO.TryGetComponent(building, out PrefabRef prefabRef) ? prefabRef.m_Prefab : Entity.Null;
                    LodgeDef def = null;
                    bool known = prefab != Entity.Null && lodgeDefs.TryGetValue(prefab, out def);
                    if (!active)
                    {
                        slot.Inactive.Add(building);
                        slot.InactiveLodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = known ? def.Index : 0 });
                        slot.InactiveInfo.Add(new LodgeInfo
                        {
                            Lodge = building,
                            LodgeIndex = (short)(known ? def.Index : 0),
                            HasRoad = hasRoad,
                            Supplied = supplied,
                        });
                        continue;
                    }
                    slot.Active.Add(building);
                    slot.ActiveInfo.Add(new LodgeInfo
                    {
                        Lodge = building,
                        LodgeIndex = (short)(known ? def.Index : 0),
                        SummitServed = false,
                        HasRoad = hasRoad,
                        Supplied = supplied,
                    });
                    // The tier base is the weight (SkiCatalog.Lodges B, the school and patrol huts weigh 0).
                    double weight = known ? def.B : 0.0;
                    efficiency = ReadLodgeEfficiency(building, slot, false);
                    // A lodge whose jobs ride on the carrier takes the carrier's staffing for its slice, folded in below once the carrier
                    // is known (MountainJobsRules). The fold then takes the sign term without it, so it counts once.
                    if (known && weight > 0.0 && (def.SignJobs > 0 || LodgeSupplyRule.JobsLeave(def.RoadRule, hasRoad, supplied)))
                    {
                        slot.CarriedOwn.Add(efficiency);
                        slot.CarriedWeight.Add(weight);
                        slot.MountainInMean = true;
                        continue;
                    }
                    slot.LodgeEffSum += weight * efficiency;
                    slot.LodgeWeightSum += weight;
                }
            }
            if (next == null)
                return;
            SchoolLinkRules.Diff(m_TopLinks, m_TopLinksNext, m_TopLinkChanges);
            if (m_TopLinkChanges.Count > 0)
                TopLinksRevision++;
            for (int i = 0; i < m_TopLinkChanges.Count; i++)
                LogTopLink(m_TopLinkChanges[i]);
            Dictionary<EntityRef, SchoolLinkRules.Link> swap = m_TopLinks;
            m_TopLinks = m_TopLinksNext;
            m_TopLinksNext = swap;
            PublishBuildingLots();
        }

        /// <summary>BuildingLots of this recompute. The revision moves only when a lot came, went or moved (two opposite corners say it).</summary>
        private void PublishBuildingLots()
        {
            bool same = m_BuildingLotsKnown && m_BuildingLots.Count == m_BuildingLotsNext.Count;
            for (int i = 0; same && i < m_BuildingLots.Count; i++)
                same = m_BuildingLots[i][0].Equals(m_BuildingLotsNext[i][0]) && m_BuildingLots[i][2].Equals(m_BuildingLotsNext[i][2]);
            if (same)
                return;
            List<float2[]> swap = m_BuildingLots;
            m_BuildingLots = m_BuildingLotsNext;
            m_BuildingLotsNext = swap;
            m_BuildingLotsKnown = true;
            BuildingLotsRevision++;
        }

        /// <summary>Each area's efficiency with its active top-level lodges folded in (SchoolLinkRules.AreaEfficiency). The lodges whose jobs
        /// ride on the carrier take the carrier's staffing. Runs after PlaceMerged, so an area's merged lodges fold in like the others.</summary>
        private void FoldLodgeEfficiency(Snapshot next)
        {
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot slot = next.Slots[s];
                if (slot.CarriedOwn.Count > 0)
                {
                    float staffing = slot.Carrier != Entity.Null ? StaffingOf(slot.Carrier) : slot.SignStaffing;
                    for (int c = 0; c < slot.CarriedOwn.Count; c++)
                    {
                        slot.LodgeEffSum += slot.CarriedWeight[c] * MountainJobsRules.MountainEfficiency(slot.CarriedOwn[c], staffing);
                        slot.LodgeWeightSum += slot.CarriedWeight[c];
                    }
                }
                if (!(slot.LodgeWeightSum > 0.0))
                    continue;
                float signTerm = MountainJobsRules.SignTerm(slot.EfficiencyValue, slot.SignNoStaffValue, slot.MountainInMean);
                float area = SchoolLinkRules.AreaEfficiency(signTerm, slot.LodgeEffSum, slot.LodgeWeightSum);
                slot.EfficiencyValue = area;
                slot.EfficiencyPct = (int)Math.Round(100.0 * area);
                slot.Factors.Sort();      // worst first again after the lodge merge (Efficiency.CompareTo: highest first)
                slot.Factors.Reverse();
            }
        }

        /// <summary>One lodge or depot of an area into this recompute's supply inputs and the carrier pick. A building that is destroyed or
        /// abandoned neither roots a chain nor carries jobs. A closed (Inactive) road lodge still roots a chain: it still has its road. It
        /// carries no jobs.</summary>
        private void AddSupplyInputs(Snapshot next, AreaSlot slot, Entity building, EntityRef id, float distance, bool depot, LodgeDef def, bool hasRoad, bool active)
        {
            if (EntityManager.HasComponent<Destroyed>(building) || EntityManager.HasComponent<Abandoned>(building))
                return;
            bool roadLodge = !depot && LodgeSupplyRule.IsRoadLodge(def.RoadRule, hasRoad);
            if (roadLodge && active && MountainJobsRules.BetterCarrier(distance, id, slot.CarrierDistance, slot.CarrierRef))
            {
                slot.Carrier = building;
                slot.CarrierRef = id;
                slot.CarrierDistance = distance;
            }
            bool root = roadLodge || (depot && hasRoad);
            bool offRoad = !depot && !hasRoad && def.RoadRule == LodgeRoadRule.RoadOptional;
            if (!root && !offRoad)
                return;
            float2[] ring = RingOf(building);
            if (ring == null || !next.SlotOfSign.TryGetValue(slot.Sign, out int area))
                return;
            if (root)
            {
                m_RootRings.Add(ring);
                m_RootAreas.Add(area);
                m_RootEntities.Add(building);
            }
            else
            {
                m_SupplyLodges.Add(building);
                m_SupplyRings.Add(ring);
                m_SupplyAreas.Add(area);
            }
        }

        /// <summary>A building's Transform (a sign, a lodge, a station) through the read-only lookup: no wait on the jobs that write
        /// Transform (the vehicle and citizen move systems). Our buildings are not written by those jobs. Tool applies write them on the main
        /// thread, and GroundHeightSystem (Modification2) writes object Transforms from a job that is complete at ModificationBarrier2's
        /// playback, before Modification4B (census, ChairPin, tram) and before the simulation. So the read has no race. The chunk reads of
        /// the census's and the chair system's station walks had the same exposure. False without one.</summary>
        private bool ReadTransform(Entity building, out Game.Objects.Transform transform)
        {
            m_TransformRO.Update(this);
            return m_TransformRO.TryGetComponent(building, out transform);
        }

        private ComponentLookup<Game.Objects.Transform> m_TransformRO;

        /// <summary>A building's lot rectangle in xz (BuildingUtils.CalculateCorners). A Grand lot is 80 x 72 m, so the 25 m rule measures from
        /// the lot, not the center. Cached like m_TopXz. Null without a Transform or BuildingData.</summary>
        private float2[] RingOf(Entity building)
        {
            if (m_RingCache.TryGetValue(building, out float2[] ring))
                return ring;
            if (!ReadTransform(building, out Game.Objects.Transform transform) ||
                !m_PrefabRO.TryGetComponent(building, out PrefabRef prefabRef) ||
                !EntityManager.TryGetComponent(prefabRef.m_Prefab, out BuildingData buildingData))
                return null;
            Colossal.Mathematics.Quad3 corners = BuildingUtils.CalculateCorners(transform, buildingData.m_LotSize);
            ring = new[] { corners.a.xz, corners.b.xz, corners.c.xz, corners.d.xz };
            m_RingCache[building] = ring;
            return ring;
        }

        /// <summary>A lodge being placed (<paramref name="ghost"/>, a Temp building) would be supplied by a cat track whose
        /// chain reaches a road lodge or bus depot (the last walk's answer, LodgeSupplyRule.NearReached). Not cached: the ghost moves. A new lodge joins the nearest sign's area, whose tracks these are in all but a border case. False before the first
        /// walk. Main thread, called per frame only while such a lodge is placed off-road.</summary>
        internal bool NearSuppliedTrack(Entity ghost)
        {
            if (!m_SupplyRawKnown || m_SupplyReached.Count != m_RunOutlines.Count || m_SupplyReached.Count != m_RunAreas.Count ||
                !EntityManager.TryGetComponent(ghost, out Game.Objects.Transform transform) ||   // perf-sync-ok: only while a lodge is placed off-road
                !EntityManager.TryGetComponent(ghost, out PrefabRef prefabRef) ||   // perf-sync-ok: only while a lodge is placed off-road
                !EntityManager.TryGetComponent(prefabRef.m_Prefab, out BuildingData buildingData))
                return false;
            Colossal.Mathematics.Quad3 corners = BuildingUtils.CalculateCorners(transform, buildingData.m_LotSize);
            m_GhostRing[0] = corners.a.xz;
            m_GhostRing[1] = corners.b.xz;
            m_GhostRing[2] = corners.c.xz;
            m_GhostRing[3] = corners.d.xz;
            return LodgeSupplyRule.NearReached(m_GhostRing, m_RunOutlines, m_SupplyReached, transform.m_Position.xz, m_Bases != null && m_Bases.Places.Count > 0, m_SuppliedPlaces);
        }

        private readonly float2[] m_GhostRing = new float2[4];

        /// <summary>The published answer of a road-optional lodge. First sight (a load, a new lodge): the shape it stands in, so a load changes
        /// nothing until the walk gives its answer. A save's off-grid lodge has no WaterConsumer (it may keep its ElectricityConsumer).</summary>
        private bool SuppliedNow(Entity lodge)
        {
            if (m_SupplyStates.TryGetValue(lodge, out LodgeSupplyState s))
                return s.Supplied;
            LodgeSupplyRule.Seed(ref s, !EntityManager.HasComponent<WaterConsumer>(lodge));
            m_SupplyStates[lodge] = s;
            return s.Supplied;
        }

        /// <summary>After the run links of this recompute:
        /// - publish the watch list,
        /// - walk the chains if an input changed (the links rebuilt, a track flag, a root, a lodge's lot or area, a base area),
        /// - step every hold.</summary>
        private void UpdateSupply(Snapshot next, bool linksReady)
        {
            if (!SameEntities(m_SupplyWatch, m_SupplyWatchNext))
            {
                m_SupplyWatch.Clear();
                m_SupplyWatch.AddRange(m_SupplyWatchNext);
                m_SupplyWatchRevision++;
                m_SupplyGone.Clear();
                foreach (KeyValuePair<Entity, LodgeSupplyState> pair in m_SupplyStates)
                {
                    if (!m_SupplyWatch.Contains(pair.Key))
                        m_SupplyGone.Add(pair.Key);
                }
                for (int i = 0; i < m_SupplyGone.Count; i++)
                    m_SupplyStates.Remove(m_SupplyGone[i]);
            }
            if (linksReady)
            {
                ulong signature = SkiRunRatingRules.Mix(SkiRunRatingRules.FnvOffset, unchecked((uint)m_RunLinks.Rebuilds));
                for (int i = 0; i < m_TrackRuns.Count; i++)
                    signature = SkiRunRatingRules.Mix(signature, m_TrackRuns[i] ? 1u : 0u);
                signature = MixRings(signature, m_RootRings, m_RootAreas);
                signature = MixRings(signature, m_SupplyRings, m_SupplyAreas);
                signature = SkiRunRatingRules.Mix(signature, unchecked((uint)m_LastBaseRevision));
                if (signature != m_SupplySignature || !m_SupplyRawKnown)
                {
                    m_SupplySignature = signature;
                    m_SupplyWalks++;
                    PlaceSupply(next);
                    LodgeSupplyRule.Reach(m_RunOutlines, m_RunAreas, m_TrackRuns, m_RunLinks, m_RootRings, m_RootAreas, m_SupplyReached, m_SupplyStack, m_RootPlaces);
                    FindSuppliedPlaces(next);
                    m_SupplyRaw.Clear();
                    m_SupplyGaps.Clear();
                    for (int i = 0; i < m_SupplyLodges.Count; i++)
                    {
                        Entity lodge = m_SupplyLodges[i];
                        bool raw = LodgeSupplyRule.Supplied(m_SupplyRings[i], m_SupplyAreas[i], m_RunOutlines, m_RunAreas, m_SupplyReached, m_SupplyPlaces[i]);
                        m_SupplyRaw[lodge] = raw;
                        if (raw)
                            continue;
                        LodgeSupplyGap gap = LodgeSupplyRule.Gap(m_SupplyRings[i], m_SupplyAreas[i], m_RunOutlines, m_RunAreas, m_TrackRuns, m_RunLinks,
                                                                 m_RootRings, m_RootAreas, m_SupplyReached, m_SupplyOwn, m_SupplyStack, m_RootPlaces, m_SupplyPlaces[i]);
                        if (gap.Kind != LodgeSupplyGapKind.None)
                            m_SupplyGaps[lodge] = ((int)Math.Ceiling(gap.Meters),
                                gap.Kind == LodgeSupplyGapKind.ToRoot ? m_RootEntities[gap.Root] : gap.Kind == LodgeSupplyGapKind.ToLodge ? lodge : Entity.Null);
                    }
                }
                m_SupplyRawKnown = true;
            }
            StepSupply();
        }

        /// <summary>The base areas of this recompute's links, right after LinkTopLevel. A change found here asks for no second recompute.</summary>
        private void RefreshBases()
        {
            m_Bases ??= World.GetExistingSystemManaged<SkiBaseAreaSystem>();
            if (m_Bases == null)
                return;
            m_Bases.Refresh();
            m_LastBaseRevision = m_Bases.Revision;
        }

        /// <summary>Each root's and each off-road lodge's base (null = none). A bus depot is no member: it takes the base whose outline holds the
        /// middle of its lot.</summary>
        private void PlaceSupply(Snapshot next)
        {
            m_RootPlaces.Clear();
            m_SupplyPlaces.Clear();
            for (int i = 0; i < m_RootEntities.Count; i++)
            {
                BasePlace place = m_Bases?.PlaceOf(m_RootEntities[i]);
                if (place == null && m_Bases != null)
                    place = m_Bases.PlaceAt(next.Slots[m_RootAreas[i]].Sign, 0.5f * (m_RootRings[i][0] + m_RootRings[i][2]));
                m_RootPlaces.Add(place);
            }
            for (int i = 0; i < m_SupplyLodges.Count; i++)
                m_SupplyPlaces.Add(m_Bases?.PlaceOf(m_SupplyLodges[i]));
        }

        /// <summary>The bases a linked cat track of their ski area enters: a lodge placed next to a member is supplied (NearSuppliedTrack).</summary>
        private void FindSuppliedPlaces(Snapshot next)
        {
            m_SuppliedPlaces.Clear();
            for (int b = 0; m_Bases != null && b < m_Bases.Places.Count; b++)
            {
                if (!next.SlotOfSign.TryGetValue(m_Bases.PlaceSigns[b], out int area))
                    continue;
                for (int i = 0; i < m_SupplyReached.Count; i++)
                {
                    if (!m_SupplyReached[i] || m_RunAreas[i] != area || !BaseLinkRules.Enters(m_Bases.Places[b], m_RunOutlines[i]))
                        continue;
                    m_SuppliedPlaces.Add(m_Bases.Places[b]);
                    break;
                }
            }
        }

        private static ulong MixRings(ulong hash, List<float2[]> rings, List<int> areas)
        {
            hash = SkiRunRatingRules.Mix(hash, unchecked((uint)rings.Count));
            for (int i = 0; i < rings.Count; i++)
            {
                hash = SkiRunRatingRules.Mix(hash, unchecked((uint)areas[i]));
                hash = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(hash, math.asuint(rings[i][0].x)), math.asuint(rings[i][0].y));
                hash = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(hash, math.asuint(rings[i][2].x)), math.asuint(rings[i][2].y));
            }
            return hash;
        }

        /// <summary>One read per watched lodge: at a road it reads not supplied with no hold. Off-road the raw answer goes through the hold. Before
        /// the links are known (census not armed yet) only the first sight is seeded. Runs at every recompute and state poll.</summary>
        private void StepSupply()
        {
            uint now = m_Simulation.frameIndex;
            for (int i = 0; i < m_SupplyWatch.Count; i++)
            {
                Entity lodge = m_SupplyWatch[i];
                if (!EntityManager.Exists(lodge))
                    continue;
                bool hasRoad = ReadBuilding(lodge, out Building data) && data.m_RoadEdge != Entity.Null;
                bool saved = !EntityManager.HasComponent<WaterConsumer>(lodge);   // the power consumer may stay off-grid, water never does
                m_SupplyStates.TryGetValue(lodge, out LodgeSupplyState s);
                if (hasRoad)
                    LodgeSupplyRule.AtRoad(ref s);
                else if (m_SupplyRawKnown)
                {
                    m_SupplyRaw.TryGetValue(lodge, out bool raw);
                    LodgeSupplyRule.Step(ref s, raw, now, saved);
                }
                else if (!s.Known)
                    LodgeSupplyRule.Seed(ref s, saved);
                m_SupplyStates[lodge] = s;
            }
        }

        /// <summary>A building's staffing product (the three factors WorkProviderSystem writes, :279-281). No buffer reads 1.</summary>
        private float StaffingOf(Entity building)
        {
            float staffing = 1f;
            List<Efficiency> factors = m_FactorScratch;
            if (!ReadFactors(building, factors))
                return staffing;
            for (int i = 0; i < factors.Count; i++)
            {
                Efficiency factor = factors[i];
                if (factor.m_Factor == EfficiencyFactor.NotEnoughEmployees || factor.m_Factor == EfficiencyFactor.SickEmployees ||
                    factor.m_Factor == EfficiencyFactor.EmployeeHappiness)
                    staffing *= factor.m_Efficiency > 0f ? factor.m_Efficiency : 0f;
            }
            return staffing;
        }

        /// <summary>An off-road lodge whose cat track stops short: what it lacks in whole meters (0 = no such track) and what it stops short of: the
        /// road lodge or depot, the lodge itself, or Null for another linked cat track.</summary>
        internal int SupplyGapOf(Entity lodge, out Entity target)
        {
            bool known = m_SupplyGaps.TryGetValue(lodge, out (int Meters, Entity Target) gap);
            target = known ? gap.Target : Entity.Null;
            return known ? gap.Meters : 0;
        }

        /// <summary>The DUMP's words for one lodge's supply.</summary>
        internal string SupplyDumpOf(Entity lodge)
        {
            bool known = m_SupplyStates.TryGetValue(lodge, out LodgeSupplyState s);
            m_SupplyRaw.TryGetValue(lodge, out bool raw);
            int gap = SupplyGapOf(lodge, out Entity target);
            return known ? Invariant($"raw {raw}, supplied {s.Supplied}, holding {s.Losing}") + (gap > 0 ? Invariant($", cat track {gap} m short of {SkiLog.Ent(target)}") : "") : "not seen";
        }

        /// <summary>How often the chains were walked this load (DUMP): it moves only when an input changed.</summary>
        internal int SupplyWalks => m_SupplyWalks;

        /// <summary>A top-level lodge's efficiency (SkiResortScore.SignEfficiency over its own Efficiency buffer: a
        /// top-level CityServiceBuilding has one, Park.cs:27-37, none → 1). With <paramref name="slot"/> its factors below 1 are
        /// merged into the area's list, keeping the worst value per factor (the hub's Efficiency rows). A <paramref name="merged"/>
        /// building's LackResources reads as 1 (MergeRules.OwnFactor: the off-season 0 % / 99 % flap).</summary>
        private float ReadLodgeEfficiency(Entity lodge, AreaSlot slot, bool merged)
        {
            List<Efficiency> factors = m_FactorScratch;
            if (!ReadFactors(lodge, factors))
                return 1f;
            int count = factors.Count;
            if (m_LodgeFactorValues.Length < count)
                m_LodgeFactorValues = new float[count];
            for (int i = 0; i < count; i++)
            {
                Efficiency factor = factors[i];
                if (ParkRules.IgnoredInScore(factor.m_Factor))
                    factor.m_Efficiency = 1f;   // game 1.7 ParkMaintenance: not in the score (merged vanilla parks too)
                if (merged)
                    factor.m_Efficiency = MergeRules.OwnFactor(factor.m_Factor == EfficiencyFactor.LackResources, factor.m_Efficiency);
                m_LodgeFactorValues[i] = factor.m_Efficiency;
                if (slot == null || !(factor.m_Efficiency < 1f))
                    continue;
                int at = -1;
                for (int k = 0; k < slot.Factors.Count; k++)
                {
                    if (slot.Factors[k].m_Factor == factor.m_Factor)
                    {
                        at = k;
                        break;
                    }
                }
                if (at < 0)
                    slot.Factors.Add(factor);
                else if (factor.m_Efficiency < slot.Factors[at].m_Efficiency)
                    slot.Factors[at] = factor;
            }
            return SkiResortScore.SignEfficiency(m_LodgeFactorValues, count);
        }

        /// <summary>The one line per link change (Engine notes: Logs, SchoolLinkRules header LOG DISCIPLINE). The school says
        /// "School [link] ski school …". Lodges and patrol huts say "Lodge [link] lodge …" / "Patrol [link] patrol
        /// hut …".</summary>
        private void LogTopLink(SchoolLinkRules.Change c)
        {
            m_TopLinkLines++;
            m_TopKindOf.TryGetValue(c.School, out byte kind);
            if (c.Kind == SchoolLinkRules.ChangeKind.Removed)
                m_TopKindOf.Remove(c.School);
            bool depot = kind == SchoolLinkRules.KindDepot;
            string tag = kind == SchoolLinkRules.KindSchool ? "School" : kind == SchoolLinkRules.KindPatrol ? "Patrol" : depot ? "Depot" : "Lodge";
            string what = (kind == SchoolLinkRules.KindSchool ? "ski school " : kind == SchoolLinkRules.KindPatrol ? "patrol hut " : depot ? "bus depot " : "lodge ") +
                          SkiLog.Ent(LiftCensusSystem.Ent(c.School));
            string role = kind == SchoolLinkRules.KindSchool ? "the school" : kind == SchoolLinkRules.KindPatrol ? "the patrol hut" : depot ? "the bus depot" : "the lodge";
            string rule = depot ? "nearest sign at any distance" : Invariant($"nearest sign within {SkiRunOwnershipSystem.TetherMeters:F0} m");
            string at = float.IsInfinity(c.After.Distance) ? "no position or no sign"
                : Invariant($"nearest sign {c.After.Distance:F0} m");
            switch (c.Kind)
            {
                case SchoolLinkRules.ChangeKind.Linked:
                    Mod.Log.Info($"{tag} [link] {what} -> Welcome Sign {SkiLog.Ent(LiftCensusSystem.Ent(c.After.Sign))} ({at}; top-level, " +
                                 rule + ")");
                    break;
                case SchoolLinkRules.ChangeKind.Relinked:
                    Mod.Log.Info($"{tag} [link] {what} -> Welcome Sign {SkiLog.Ent(LiftCensusSystem.Ent(c.After.Sign))} ({at}; was " +
                                 $"{SkiLog.Ent(LiftCensusSystem.Ent(c.Before.Sign))}: a nearer sign takes {role})");
                    break;
                case SchoolLinkRules.ChangeKind.Unlinked:
                    Mod.Log.Info($"{tag} [link] {what} NOT LINKED ({at}; no Welcome Sign{(depot ? "" : Invariant($" within {SkiRunOwnershipSystem.TetherMeters:F0} m"))}" +
                                 (c.Before.Linked ? $", was {SkiLog.Ent(LiftCensusSystem.Ent(c.Before.Sign))}" : "") +
                                 "): it counts for no ski area");
                    break;
                default:
                    Mod.Log.Info($"{tag} [link] {what} removed" +
                                 (c.Before.Linked ? $" (was linked to {SkiLog.Ent(LiftCensusSystem.Ent(c.Before.Sign))})" : " (was not linked)"));
                    break;
            }
        }

        /// <summary>The published link of a TOP-LEVEL resort building (lodge, school, patrol hut, bus depot, main thread, the
        /// last recompute): true when <paramref name="building"/> is one. <paramref name="sign"/> is its Welcome Sign, Entity.Null
        /// = Not linked. False for a ServiceUpgrade child (its sign is its Owner) or anything else. For the hub (world selection,
        /// the Not linked view) and the stats system.</summary>
        internal bool TryGetTopLevelLink(Entity building, out Entity sign)
        {
            sign = Entity.Null;
            if (!m_TopLinks.TryGetValue(LiftCensusSystem.Ref(building), out SchoolLinkRules.Link link))
                return false;
            if (link.Linked)
                sign = LiftCensusSystem.Ent(link.Sign);
            return true;
        }

        /// <summary>Every top-level resort building of the last recompute (lodges, the school, patrol huts, bus depots) with its
        /// sign (Entity.Null = Not linked), in the published order. Both lists are cleared first. Used for the stats system's membership, jobs
        /// and cost sums, and the hub's locks and Not linked count. Callers filter by PrefabRef when they need one kind.</summary>
        internal void CopyTopLevelLinks(List<Entity> buildings, List<Entity> signs)
        {
            buildings.Clear();
            signs.Clear();
            foreach (KeyValuePair<EntityRef, SchoolLinkRules.Link> pair in m_TopLinks)
            {
                buildings.Add(LiftCensusSystem.Ent(pair.Key));
                signs.Add(pair.Value.Linked ? LiftCensusSystem.Ent(pair.Value.Sign) : Entity.Null);
            }
        }

        /// <summary>Each area's active patrol huts' xz into slot.PatrolXz, from m_PatrolXz (read
        /// when due: a structural recompute or the backstop. A miss on a soft recompute reads it and is counted as a
        /// fallback, Engine notes: Sync points). A hut without a Transform is skipped (it patrols nothing).</summary>
        private void ReadPatrolPositions(Snapshot next)
        {
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot slot = next.Slots[s];
                for (int i = 0; i < slot.PatrolEntities.Count; i++)
                {
                    if (TryCachedXz(m_PatrolXz, slot.PatrolEntities[i], out float2 xz))
                        slot.PatrolXz.Add(xz);
                }
                slot.PatrolFullXz.AddRange(slot.PatrolXz);
                for (int i = 0; i < slot.PatrolClosed.Count; i++)
                {
                    if (TryCachedXz(m_PatrolXz, slot.PatrolClosed[i], out float2 xz))
                        slot.PatrolFullXz.Add(xz);
                }
            }
        }

        /// <summary>One building's xz through a per-load cache (cleared when positions are due, Engine notes:
        /// Sync points). A miss reads the Transform (counted as a fallback on a soft recompute). False without one.</summary>
        private bool TryCachedXz(Dictionary<Entity, float2> cache, Entity building, out float2 xz)
        {
            if (cache.TryGetValue(building, out xz))
                return true;
            if (!ReadTransform(building, out Game.Objects.Transform transform))
                return false;
            xz = transform.m_Position.xz;
            cache[building] = xz;
            if (!m_PositionsReadThisRecompute)
                m_PositionFallbacks++;
            return true;
        }

        /// <summary>The bound-run walk: each member run's RunInput (Served filled later), its entity, its
        /// top node for the served rule (NaN without facts: served by nothing).</summary>
        private void CollectRuns(Snapshot next)
        {
            m_RunTops.Clear();
            m_RunOutlines.Clear();
            m_RunHeights.Clear();
            m_RunAreas.Clear();
            m_RunRefs.Clear();
            if (next.SlotCount == 0)
                return;
            CollectAreaRuns(next);
            CollectTrailRuns(next);
        }

        /// <summary>The trail half of the member runs (T2c): the catalog's trail rows (IRunSource), bound to a live slot's sign, a kind that
        /// counts. Area and heights come from the row (spine x width area; rated heights, else the ring's), so AddRun scores a trail
        /// exactly as an area run with the same facts.</summary>
        private void CollectTrailRuns(Snapshot next)
        {
            IRunSource runs = m_Catalog;
            int n = runs.Count;
            m_NetworkRuns.Clear();
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = runs.Get(i);
                if (!v.IsTrail || v.Gate == Entity.Null || !v.Bound || !next.SlotOfSign.TryGetValue(v.Gate, out int slotIndex))
                    continue;
                if (v.Kind < 0 || !RunKindRules.CountsTowardResort(v.Kind))
                    continue;
                float bottomY = v.OutlineY != null ? MinOf(v.OutlineY) : v.BottomM;
                float topY = v.OutlineY != null ? MaxOf(v.OutlineY) : v.TopM;
                // The trails of one converted network (same m_Source, or m_Link after Keep trails; band still pinned) score as the one run they were: one
                // log factor over the summed area, so a Y-run does not count twice. The first trail stands for the group (its rating is
                // the pinned band, its snow and links are the group's main ones). The first geometry edit clears the pin and splits it.
                Entity group = Entity.Null;
                if (EntityManager.TryGetComponent(v.Run, out SkiTrail t) && (t.m_Flags & TrailRules.FlagBandPinned) != 0)
                    group = t.m_Source != Entity.Null ? t.m_Source : t.m_Link;   // m_Link after Keep trails
                if (group != Entity.Null)
                {
                    if (m_NetworkRuns.TryGetValue(group, out NetworkRun g))
                    {
                        g.AreaM2 += v.AreaM2;
                        g.BottomY = math.min(g.BottomY, bottomY);
                        g.TopY = math.max(g.TopY, topY);
                        g.Trails++;
                        m_NetworkRuns[group] = g;
                    }
                    else
                    {
                        m_NetworkRuns.Add(group, new NetworkRun
                        {
                            Run = v.Run, Slot = slotIndex, Kind = v.Kind, Features = v.Features, AreaM2 = v.AreaM2, BottomY = bottomY, TopY = topY,
                            Trails = 1,
                        });
                    }
                    continue;
                }
                AddRun(next.Slots[slotIndex], slotIndex, v.Run, v.Kind, v.Features, v.AreaM2, bottomY, topY);
            }
            foreach (NetworkRun g in m_NetworkRuns.Values)
                AddRun(next.Slots[g.Slot], g.Slot, g.Run, g.Kind, g.Features, g.AreaM2, g.BottomY, g.TopY);
        }

        /// <summary>One converted network's trails summed.</summary>
        private struct NetworkRun
        {
            public Entity Run;
            public int Slot, Kind, Trails;
            public RunFeatures Features;
            public float AreaM2, BottomY, TopY;
        }

        private readonly Dictionary<Entity, NetworkRun> m_NetworkRuns = new Dictionary<Entity, NetworkRun>();

        private static float MinOf(float[] a)
        {
            float m = float.PositiveInfinity;
            for (int i = 0; i < a.Length; i++)
                m = math.min(m, a[i]);
            return m;
        }

        private static float MaxOf(float[] a)
        {
            float m = float.NegativeInfinity;
            for (int i = 0; i < a.Length; i++)
                m = math.max(m, a[i]);
            return m;
        }

        /// <summary>The 1.0.x half: our bound run areas (chunk walk, unchanged for an unconverted save), shadowed areas left out (T2c).</summary>
        private void CollectAreaRuns(Snapshot next)
        {
            if (m_RunQuery.IsEmptyIgnoreFilter)
                return;
            m_RunQuery.CompleteDependency();
            var entityHandle = GetEntityTypeHandle();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            var geometryHandle = GetComponentTypeHandle<Geometry>(isReadOnly: true);
            var bindingHandle = GetComponentTypeHandle<SkiRunBinding>(isReadOnly: true);
            using (var chunks = m_RunQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    var geometries = chunks[c].GetNativeArray(ref geometryHandle);
                    var bindings = chunks[c].GetNativeArray(ref bindingHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity sign = bindings[i].m_Gate;
                        if (sign == Entity.Null || !next.SlotOfSign.TryGetValue(sign, out int slotIndex))
                            continue;  // unbound, paid orphan, or a sign that is not live: not a member
                        int kind = m_Ownership.KindOf(prefabRefs[i].m_Prefab);
                        if (kind < 0)
                            continue;
                        // Every run kind is a member (the cat track too, at its reduced weight: SkiResortScore.CatTrackFactor).
                        // The whitelist keeps an unknown kind out.
                        if (!RunKindRules.CountsTowardResort(kind))
                            continue;
                        if (m_Trails.IsOutOfService(entities[i]))
                            continue;   // converted: its trails are the members (T2c); or frozen while the conversion waits for the player (T5)
                        Geometry g = geometries[i];
                        // node heights (GeometrySystem.cs:499-576)
                        AddRun(next.Slots[slotIndex], slotIndex, entities[i], kind, m_RunProps.FeaturesOf(entities[i], kind),
                            g.m_SurfaceArea, g.m_Bounds.min.y, g.m_Bounds.max.y);
                    }
                }
            }
        }

        private void AddRun(AreaSlot slot, int slotIndex, Entity run, int kind, RunFeatures features, float areaM2, float bottomY, float topY)
        {
            var input = new SkiResortScore.RunInput
            {
                // The score reads the base, Groomed and Lights (RunFeatures.ScoreKind): a lit groomed run scores as a night run.
                Kind = features.ScoreKind,
                AreaM2 = areaM2,
                TopM = topY,
                BottomM = bottomY,
                ParkSize = ParkFeatureSystem.Current?.StandingSize(run) ?? 0,   // 0 for an old run area (never a park)
            };

            // Rating: a current rating, else the last one seen this load, else pending.
            if (m_Catalog.TryGetRating(run, out byte state, out sbyte band, out float topM, out float bottomM))
            {
                m_LastRatings[run] = new LastRating { State = state, Band = band, TopM = topM, BottomM = bottomM };
                ApplyRating(ref input, state, band, topM, bottomM);
            }
            else if (m_LastRatings.TryGetValue(run, out LastRating last))
            {
                ApplyRating(ref input, last.State, last.Band, last.TopM, last.BottomM);
            }
            else
            {
                input.State = SkiResortScore.BandState.Pending;
            }

            // Open state: the snow chapter's multiplier. No climate yet → 0, estimated, "open unknown".
            RunSnow snow = m_Injection.GetRunSnow(run, (RunKind)kind, bottomY, topY);
            if (snow.Source == RunSnowSource.None)
            {
                input.OpenFactor = 0.0;
                input.OpenEstimated = true;
                slot.OpenUnknown++;
            }
            else
            {
                input.OpenFactor = snow.Multiplier;
                input.OpenEstimated = snow.Source == RunSnowSource.Estimated;
            }
            // A hazard closure never reaches the score. The open factor is snow only, so an area whose every run a
            // hazard closes never reads summer, "no open run" or off-season (staff and lodges stay): only snow and the season do that. A
            // hazard-closed day is a ski day with idle lifts (boarding stops at a top with no open trail). Gate: ResortBatch HZ-SEASON.

            // The served-rule test point: the highest outline node.
            float3 top = new float3(float.NaN);
            float2[] outline = null;  // the run's outline xz for the run links (null without facts: never linked)
            float[] heights = null;   // its node heights, same order (the downhill rule)
            if (m_Catalog.TryGetRunFacts(run, out SkiRunCatalogSystem.RunFacts facts))
            {
                top = facts.TopNode;
                outline = facts.OutlineXZ;
                heights = facts.OutlineY;
            }

            slot.Runs.Add(input);
            slot.RunEntities.Add(run);
            slot.ServedVia.Add(Entity.Null);
            m_RunTops.Add(top);
            m_RunOutlines.Add(outline);
            m_RunHeights.Add(heights);
            m_RunAreas.Add(slotIndex);
            m_RunRefs.Add(new RunRef { Slot = slotIndex, Index = slot.Runs.Count - 1 });
        }

        /// <summary>The catalog's (state, band, heights) → BandState / Band / heights.
        /// Rated with a SlopeBand 0..4 → Rated (rating heights when finite, else the node heights already set).
        /// States 2-4 → Unrateable (node heights). Anything else → Pending.</summary>
        private static void ApplyRating(ref SkiResortScore.RunInput input, byte state, sbyte band, float topM, float bottomM)
        {
            if (state == SkiRunRatingRules.RateRated && band >= 0 && band <= SkiResortScore.BandDoubleBlack)
            {
                input.State = SkiResortScore.BandState.Rated;
                input.Band = (byte)band;
                if (SkiMath.IsFinite(topM) && SkiMath.IsFinite(bottomM))
                {
                    input.TopM = topM;
                    input.BottomM = bottomM;
                }
            }
            else if (state == SkiRunRatingRules.RateNoTerrain || state == SkiRunRatingRules.RateTooLarge ||
                     state == SkiRunRatingRules.RateFailed)
            {
                input.State = SkiResortScore.BandState.Unrateable;
            }
            else
            {
                input.State = SkiResortScore.BandState.Pending;
            }
        }

        /// <summary>The lift rule: census rows whose two stations are live, Complete or Open. The area comes from the
        /// base station's xz. Power comes from the CopyServeLifts row of the same index. The base xz comes from
        /// m_BaseXz (Engine notes: Sync points): cleared and re-read when <paramref name="readPositions"/>,
        /// else reused. A station missing from it is read (a sync, counted when it happens on a soft
        /// recompute: a new row moves the census Revision, so it should not).</summary>
        private void CollectLifts(Snapshot next, bool readPositions)
        {
            if (readPositions)
                m_BaseXz.Clear();
            m_CensusRows.Clear();
            m_Census.CopyRows(m_CensusRows);
            bool aligned = m_ServeLifts.Count == m_CensusRows.Count;
            for (int k = 0; k < m_CensusRows.Count; k++)
            {
                LiftCensus.Row row = m_CensusRows[k];
                if (row.State != LiftCensus.State.Complete && row.State != LiftCensus.State.Open)
                    continue;
                if (row.Base.IsNull || row.Top.IsNull)
                    continue;
                Entity baseStation = LiftCensusSystem.Ent(row.Base);
                Entity topStation = LiftCensusSystem.Ent(row.Top);
                if (!IsLiveBuilding(baseStation) || !IsLiveBuilding(topStation))
                    continue;
                if (!m_BaseXz.TryGetValue(baseStation, out float2 baseXz))
                {
                    if (!ReadTransform(baseStation, out Game.Objects.Transform transform))
                        continue;
                    baseXz = transform.m_Position.xz;
                    m_BaseXz[baseStation] = baseXz;
                    if (!readPositions)
                        m_PositionFallbacks++;
                }
                if (!m_SignIndex.TryResolve(baseXz, SkiRunOwnershipSystem.TetherMeters, out EntityRef signRef, out float _))
                    continue;   // Not linked: no area, no value
                Entity sign = LiftCensusSystem.Ent(signRef);
                if (!next.TryGetSlot(sign, out AreaSlot slot))
                    continue;

                slot.StationXz.Add(baseXz);   // the merged buildings' slopeside test
                LiftPower power = LiftPower.Unknown;
                if (aligned && m_ServeLifts[k].Id == row.Id && m_ServeLifts[k].Top == row.Top)
                {
                    power = m_ServeLifts[k].Power;
                    slot.ServeLifts.Add(k);  // this area's lifts for SummitServed
                    float2 topXz = m_ServeLifts[k].TopXZ;
                    if (math.all(math.isfinite(topXz)))
                        slot.StationXz.Add(topXz);
                }
                bool complete = row.State == LiftCensus.State.Complete;
                bool powered = LiftServedRule.IsPowered(power);
                // The row's lift type (SkiCatalog.Lifts index). Mixed rows
                // are Unfinished and skipped above. A NoType 255 reads the fixed-grip row in the score.
                // held for the season (its area has no open run; a tram with a lodge in reach never is): no value in summer mode
                bool seasonHeld = complete && m_LiftCharge.IsLiftClosed(baseStation, topStation);
                // the player's Close at either station: no sightseer rides it (summer mode: no value, no sightseeing season)
                bool playerClosed = complete && (PlayerClosed(baseStation) || PlayerClosed(topStation));
                bool closedForDay = complete && m_LiftCharge.IsClosedForDay(baseStation, topStation);   // no value in any season
                slot.Lifts.Add(new SkiResortScore.LiftInput
                {
                    Complete = complete, Powered = powered, TypeIndex = row.Type, SeasonHeld = seasonHeld, PlayerClosed = playerClosed,
                    ClosedForDay = closedForDay,
                });
                slot.LiftServe.Add(aligned && m_ServeLifts[k].Id == row.Id && m_ServeLifts[k].Top == row.Top ? k : -1);
                Entity id = LiftCensusSystem.Ent(row.Id);
                next.Lifts[new LiftKey(id, topStation)] = new LiftScoreView
                {
                    Id = id,
                    Base = baseStation,
                    Top = topStation,
                    Sign = sign,
                    Complete = complete,
                    Powered = power != LiftPower.NoPower,
                    Counted = complete && powered && !closedForDay,
                    LengthM = row.LengthM,
                };
                next.LiftCount++;
            }
        }

        private bool IsLiveBuilding(Entity entity)
        {
            return entity != Entity.Null && EntityManager.Exists(entity) && !EntityManager.HasComponent<Deleted>(entity);
        }

        /// <summary>Compute per area, holds, write lists, views, area lines.</summary>
        private void ScoreAreas(Snapshot next, int k, int backcountry, bool gating, string reason)
        {
            var settings = new SkiResortScore.ScoreSettings { K = k, BackcountryPercent = backcountry, SnowGating = gating };
            SkiResortScore.CalendarSeason calendar = CalendarNow();
            m_WhatIfSettings = settings;   // the what-if re-runs Compute with the same settings
            bool ratingFailed = m_Catalog.ServiceState == SkiRunCatalogSystem.RatingServiceState.Failed;
            bool snowSettled = m_Injection.SnowSettled;
            m_HeldCount = 0;
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot slot = next.Slots[s];
                BuildLodgeInputs(s, slot);  // tiers + SummitServed
                if (!m_AreaStates.TryGetValue(slot.Sign, out AreaState state))
                {
                    state = new AreaState();
                    m_AreaStates[slot.Sign] = state;
                }
                // The score takes the smoothed staffing factor. slot.EfficiencyValue / EfficiencyPct stay the live value.
                slot.StaffingUsed = state.StaffingFactor(slot.EfficiencyValue, m_Tick);
                slot.StaffingUsedPct = (int)Math.Round(100.0 * slot.StaffingUsed);
                var input = new SkiResortScore.AreaInput
                {
                    ActiveLodges = slot.Active.Count,
                    InactiveLodges = slot.Inactive.Count,
                    Efficiency = slot.StaffingUsed,
                    Settings = settings,
                    Lodges = slot.Lodges,  // the ladder (Count == ActiveLodges)
                    SchoolActive = slot.SchoolActive,
                    Calendar = calendar,   // a closed resort's lodge base by the season (spring, summer, autumn)
                };
                slot.Result = SkiResortScore.Compute(input, slot.Runs, slot.Lifts, slot.Parts);
                slot.PresaleResult = ComputePresale(slot, settings, slot.ServedFull, false);
                slot.BuiltResult = slot.PresaleResult.LiftsClosedForDay > 0 ? ComputePresale(slot, settings, slot.ServedBuilt, true) : slot.PresaleResult;
                slot.PresaleTolerance = PresaleToleranceOf(slot);

                // The first write of this load waits for ratings and snow, at most 1,024 ticks.
                bool firstWrite = false, expired = false;
                if (!state.FirstWriteDone)
                {
                    if ((slot.Result.RunsPending == 0 || ratingFailed) && snowSettled)
                        firstWrite = true;
                    else if (state.HoldTicks < Tuning.RatingHoldMaxTicks)
                        slot.Held = true;
                    else
                        firstWrite = expired = true;
                    if (firstWrite)
                        state.FirstWriteDone = true;
                }
                if (slot.Held)
                    m_HeldCount++;

                // One active lodge carries the area's attraction, the others 0 (SkiWorthRules.CarriesBefore) — or, while held, each keeps the
                // value saved in the city.
                slot.DrawLodge = DrawLodgeOf(slot);
                for (int i = 0; i < slot.Active.Count; i++)
                {
                    Entity lodge = slot.Active[i];
                    if (!slot.Held)
                    {
                        next.WriteValues[lodge] = lodge == slot.DrawLodge ? slot.Result.Attraction : 0;
                        next.LodgeArea[lodge] = slot.Sign;
                    }
                    else if (m_HeldValues.TryGetValue(lodge, out int held))
                    {
                        next.WriteValues[lodge] = held;
                        next.LodgeArea[lodge] = slot.Sign;
                    }
                }
                // A switched-off lodge carries no provider.
                for (int i = 0; i < slot.Inactive.Count; i++)
                {
                    // Never a merged building's: vanilla cannot add a prefab's own provider back (MergeRules header).
                    if (!m_MergedTier.ContainsKey(slot.Inactive[i]) && EntityManager.HasComponent<AttractivenessProvider>(slot.Inactive[i]))
                        m_DropProvider.Add(new DropEntry { Lodge = slot.Inactive[i], SwitchedOff = true });
                }
                // A sign carrying a provider is held at 0 (not removed).
                if (EntityManager.HasComponent<AttractivenessProvider>(slot.Sign))
                {
                    m_ZeroSigns.Add(slot.Sign);
                    if (m_ZeroSignLogged.Add(slot.Sign))
                        Mod.Log.Info($"Attractiveness: Welcome Sign {SkiLog.Ent(slot.Sign)} carries a game AttractivenessProvider (a city saved " +
                                     "before E1, or another mod) — held at 0 after the game's write each tick; the ski area's score " +
                                     "lives on its lodges");
                }

                // Run views.
                for (int i = 0; i < slot.RunEntities.Count; i++)
                {
                    next.Runs[slot.RunEntities[i]] = new RunScoreView
                    {
                        Run = slot.RunEntities[i],
                        Sign = slot.Sign,
                        Input = slot.Runs[i],
                        Part = slot.Parts[i],
                        ServedBuilt = i < slot.ServedBuilt.Count && slot.ServedBuilt[i],
                    };
                }

                // Logs.
                if (firstWrite)
                    LogFirstWrite(slot, state, expired);
                LogArea(slot, reason, ratingFailed);
            }
        }

        /// <summary>The active lodge that carries the area's attraction (SkiWorthRules.CarriesBefore). Entity.Null without an active lodge.</summary>
        private Entity DrawLodgeOf(AreaSlot slot)
        {
            Entity best = Entity.Null;
            SkiWorthRules.Carrier bestAs = default;
            for (int i = 0; i < slot.ActiveInfo.Count; i++)
            {
                LodgeInfo info = slot.ActiveInfo[i];
                LodgeDef def = info.LodgeIndex >= 0 && info.LodgeIndex < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[info.LodgeIndex] : null;
                var c = new SkiWorthRules.Carrier
                {
                    // The ski days' test of a target (CheckLodge): a lodge that takes arrivals by road, near the runs. A merged building takes
                    // visitors of the game by its own road, whatever its tier's road rule says.
                    Reachable = info.HasRoad && (info.Merged || def == null || !LodgeSupplyRule.NoRoadNeeded(def.RoadRule, info.HasRoad, info.Supplied)) &&
                                Slopeside(info.Lodge, slot),
                    Merged = info.Merged,
                    Capacity = def != null ? def.Capacity : 0,
                    Index = info.Lodge.Index,
                };
                if (best != Entity.Null && !SkiWorthRules.CarriesBefore(c, bestAs))
                    continue;
                best = info.Lodge;
                bestAs = c;
            }
            return best;
        }

        /// <summary>slot.Lodges (the score's AreaInput.Lodges) from slot.ActiveInfo. SummitServed is evaluated for the rows whose
        /// summer share rises when served (μ summit &gt; μ). It is true when the lodge's xz (m_LodgeXz, read when due) is:
        /// - within Ladder.SummitServedRadiusM of the top stub tip of a complete, powered lift of this area (LiftServedRule.SummitServed
        ///   over the area's m_ServeLifts rows), or that top station stands in the lodge's base area, or
        /// - within Ladder.SummitRunRadiusM of a served run of this area (LiftServedRule.OutlineWithin).
        /// Allocation-free once grown.</summary>
        /// <summary>The area's score as if fully open, for the pre-season pass sale (a household buys a pass for the coming season, not for
        /// today's snow): snow gating off (every run fully open), every installed lodge active (the inactive ones by tier, not summit-served),
        /// the school active when one is listed, every patrol hut open, every finished lift with power and not closed, efficiency 1. Pure on the slot's lists.</summary>
        /// <summary>The climate's season now for the lodge base of a closed resort (SkiResortScore.CalendarSeasonOf over the climate's own
        /// winter, SkiClimateCalendar.WinterWindow). Unknown without a clock or a climate.</summary>
        private SkiResortScore.CalendarSeason CalendarNow()
        {
            if (m_Time == null || m_Climate == null || m_ClimatePrefabs == null)
                return SkiResortScore.CalendarSeason.Unknown;
            SkiClimateCalendar.WinterWindow(m_Climate, m_ClimatePrefabs, out float ws, out float we);
            return SkiResortScore.CalendarSeasonOf(m_Climate.currentSeasonName, m_Time.normalizedDate, ws, we);
        }

        /// <summary>The calendar season as the poll's hash mixes it: a season that turns recomputes (a closed resort's lodge base).</summary>
        private uint CalendarSignature() => (uint)CalendarNow();

        private SkiResortScore.Result ComputePresale(AreaSlot slot, SkiResortScore.ScoreSettings settings, List<bool> served, bool built)
        {
            m_PresaleLodges.Clear();
            m_PresaleLodges.AddRange(slot.LodgesFull);
            m_PresaleLodges.AddRange(slot.InactiveLodges);
            var open = settings;
            open.SnowGating = false;
            var input = new SkiResortScore.AreaInput
            {
                ActiveLodges = m_PresaleLodges.Count,
                InactiveLodges = 0,
                Efficiency = 1.0,
                Settings = open,
                Lodges = m_PresaleLodges,
                SchoolActive = slot.SchoolActive || slot.Schools > 0,
            };
            m_PresaleRuns.Clear();
            for (int i = 0; i < slot.Runs.Count; i++)
                m_PresaleRuns.Add(SkiResortScore.AsIfOpen(slot.Runs[i], i < served.Count && served[i], i < slot.PatrolledFull.Count && slot.PatrolledFull[i]));
            m_PresaleLifts.Clear();
            for (int i = 0; i < slot.Lifts.Count; i++)
                m_PresaleLifts.Add(built ? SkiResortScore.AsBuilt(slot.Lifts[i]) : SkiResortScore.AsIfOpen(slot.Lifts[i]));
            return SkiResortScore.Compute(input, m_PresaleRuns, m_PresaleLifts, null);
        }

        /// <summary>The best price tolerance of the area's lodges near its runs, open or closed: the ski days' tolerance with every lodge open.
        /// The pass is judged with it (SkiWorthRules.PassTicket), so a lodge closed for the summer moves no pass demand.</summary>
        private int PresaleToleranceOf(AreaSlot slot)
        {
            int best = 0;
            for (int k = 0; k < slot.ActiveInfo.Count + slot.InactiveInfo.Count; k++)
            {
                LodgeInfo info = k < slot.ActiveInfo.Count ? slot.ActiveInfo[k] : slot.InactiveInfo[k - slot.ActiveInfo.Count];
                LodgeDef def = info.LodgeIndex >= 0 && info.LodgeIndex < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[info.LodgeIndex] : null;
                if (def != null && def.PriceTolerance > best && Slopeside(info.Lodge, slot))
                    best = def.PriceTolerance;
            }
            return best;
        }

        private readonly List<SkiResortScore.LodgeInput> m_PresaleLodges = new List<SkiResortScore.LodgeInput>(6);
        private readonly List<SkiResortScore.RunInput> m_PresaleRuns = new List<SkiResortScore.RunInput>(32);
        private readonly List<SkiResortScore.LiftInput> m_PresaleLifts = new List<SkiResortScore.LiftInput>(8);

        /// <summary>Per lift, whether its top stands in the lodge's base area. Null without bases.</summary>
        private List<bool> TopsInBaseOf(Entity lodge, List<LiftServedRule.Lift> lifts)
        {
            if (m_Bases == null)
                return null;
            m_Bases.TopsInBaseOf(lodge, lifts, m_TopInBase);
            return m_TopInBase;
        }

        private void BuildLodgeInputs(int slotIndex, AreaSlot slot)
        {
            slot.Lodges.Clear();
            slot.LodgesFull.Clear();
            bool liftsCopied = false, cut = false;
            for (int i = 0; i < slot.ActiveInfo.Count; i++)
            {
                LodgeInfo info = slot.ActiveInfo[i];
                bool served = false, servedFull = false;
                if (info.LodgeIndex >= 0 && info.LodgeIndex < SkiCatalog.Lodges.Count)
                {
                    LodgeDef def = SkiCatalog.Lodges[info.LodgeIndex];
                    if (def.MuSummit > def.Mu && TryCachedXz(m_LodgeXz, info.Lodge, out float2 xz))
                    {
                        if (!liftsCopied)
                        {
                            m_AreaServeLifts.Clear();
                            for (int k = 0; k < slot.ServeLifts.Count; k++)
                            {
                                int idx = slot.ServeLifts[k];
                                if (idx >= 0 && idx < m_ServeLifts.Count)
                                    m_AreaServeLifts.Add(m_ServeLifts[idx]);
                            }
                            cut = LiftServedRule.AllPowered(m_AreaServeLifts, m_AreaFullLifts);
                            liftsCopied = true;
                        }
                        served = LiftServedRule.SummitServed(xz, m_AreaServeLifts, SkiCatalog.Ladder.SummitServedRadiusM, TopsInBaseOf(info.Lodge, m_AreaServeLifts));
                        for (int r = 0; !served && r < m_RunRefs.Count && r < m_RunOutlines.Count; r++)
                        {
                            RunRef rr = m_RunRefs[r];
                            served = rr.Slot == slotIndex && slot.Runs[rr.Index].Served &&
                                     LiftServedRule.OutlineWithin(xz, m_RunOutlines[r], SkiCatalog.Ladder.SummitRunRadiusM);
                        }
                        // the as-if-open score: the same test with every lift powered
                        servedFull = served || (cut && LiftServedRule.SummitServed(xz, m_AreaFullLifts, SkiCatalog.Ladder.SummitServedRadiusM, TopsInBaseOf(info.Lodge, m_AreaFullLifts)));
                        for (int r = 0; cut && !servedFull && r < m_RunRefs.Count && r < m_RunOutlines.Count; r++)
                        {
                            RunRef rr = m_RunRefs[r];
                            servedFull = rr.Slot == slotIndex && rr.Index < slot.ServedFull.Count && slot.ServedFull[rr.Index] &&
                                         LiftServedRule.OutlineWithin(xz, m_RunOutlines[r], SkiCatalog.Ladder.SummitRunRadiusM);
                        }
                    }
                }
                info.SummitServed = served;
                slot.ActiveInfo[i] = info;
                slot.Lodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = info.LodgeIndex, SummitServed = served });
                slot.LodgesFull.Add(new SkiResortScore.LodgeInput { LodgeIndex = info.LodgeIndex, SummitServed = servedFull });
            }
        }

        private static string LodgeName(int lodgeIndex)
        {
            return lodgeIndex >= 0 && lodgeIndex < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[lodgeIndex].Prefab : "?";
        }

        private void LogFirstWrite(AreaSlot slot, AreaState state, bool expired)
        {
            if (expired)
            {
                if (state.HoldWarned)
                    return;
                state.HoldWarned = true;
                Mod.Log.Warn($"Attractiveness [first-write] area {SkiLog.Ent(slot.Sign)}: after {Tuning.RatingHoldMaxTicks} ticks " +
                             $"({Tuning.RatingHoldMaxTicks * 16} frames): {slot.Result.RunsPending} run(s) unrated, snow settled " +
                             $"{m_Injection.SnowSettled}, rating service {m_Catalog.ServiceState} — writing now; unrated runs count 0 " +
                             "until rated (look for 'Catalog [rate]' and 'Snow [' lines)");
                return;
            }
            var held = new StringBuilder();
            for (int i = 0; i < slot.Active.Count; i++)
            {
                if (!m_HeldValues.TryGetValue(slot.Active[i], out int value))
                    continue;
                held.Append(held.Length > 0 ? ", " : "").Append(SkiLog.Ent(slot.Active[i])).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));
            }
            // Name both release conditions, not only the ratings.
            string ratings = slot.Result.RunsPending == 0 ? "runs rated" : "rating service failed";
            Mod.Log.Info($"Attractiveness [first-write] area {SkiLog.Ent(slot.Sign)}: released after {state.HoldTicks} tick(s) of 16 frames " +
                         $"({ratings}, snow settled: {SettledText()}) — A {slot.Result.Attraction} on lodge {SkiLog.Ent(slot.DrawLodge)}, the best of {slot.Result.ActiveLodges} active " +
                         $"(held until now: {(held.Length > 0 ? held.ToString() : "nothing")})");
        }

        /// <summary>The run snow at the first write: the run table's runs measured (the rest estimated on the spot) and the
        /// trails and bowls, with their numbers (SkiSnowInjectionSystem.SettleText).</summary>
        private string SettledText() => m_Injection.SettleText();

        /// <summary>Area line: written when A, a count, a flag or WriteHeld changed since the area's last
        /// line. It goes through the area's LogWindow (the first after a quiet window plain, the rest folded). A held
        /// area names its blocker: "ratings pending" while a member run is unrated
        /// and the rating service has not failed, else "snow settling" (the SnowSettled clock).
        /// An efficiency-only change is skipped (counted once per change, DUMP) unless the area wrote no line for EfficiencyLineQuietS.
        /// Efficiency-only means: same counts, flags and held state (StructKey), same runs value, another
        /// efficiency percent, A within EfficiencyLineMinDeltaA of the logged A. Log only: score, Generation and
        /// the hub are unaffected.</summary>
        private void LogArea(AreaSlot slot, string reason, bool ratingFailed)
        {
            SkiResortScore.Result r = slot.Result;
            ulong structKey = SkiRunRatingRules.FnvOffset;
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.ActiveLodges));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.InactiveLodges));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.Runs));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsOpen));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsCounted));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsPending));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsUnrateable));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsFlat));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsUnserved));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsEstimated));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)slot.OpenUnknown));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.Lifts));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LiftsComplete));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LiftsOpenSection));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LiftsUnpowered));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LiftsCounted));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LiftsClosedForDay));
            structKey = SkiRunRatingRules.Mix(structKey, (uint)r.Flags);
            // The ladder's best tier, the school and the patrolled runs.
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.LodgeBestIndex));
            structKey = SkiRunRatingRules.Mix(structKey, (r.SchoolActive ? 1u : 0u) | (r.GreenCounted ? 2u : 0u) | (r.SchoolRunCounted ? 4u : 0u));
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.RunsPatrolled));
            bool heldForRatings = slot.Held && r.RunsPending > 0 && !ratingFailed;
            structKey = SkiRunRatingRules.Mix(structKey, !slot.Held ? 0u : heldForRatings ? 1u : 2u);
            structKey = SkiRunRatingRules.Mix(structKey, unchecked((uint)slot.DrawLodge.Index));
            ulong key = SkiRunRatingRules.Mix(structKey, unchecked((uint)r.Attraction));

            if (!m_AreaLogs.TryGetValue(slot.Sign, out AreaLog log))
            {
                log = new AreaLog();
                m_AreaLogs[slot.Sign] = log;
            }
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (log.HasKey && log.Key == key)
                return;
            // An efficiency-only change (summary above).
            if (log.HasKey && structKey == log.StructKey && r.RunsValue == log.LoggedRunsValue &&
                slot.EfficiencyPct != log.LoggedEffPct && Math.Abs(r.Attraction - log.LoggedA) < Tuning.EfficiencyLineMinDeltaA &&
                !log.Window.QuietFor(now, Tuning.EfficiencyLineQuietS))
            {
                if (key != log.SkippedKey)
                {
                    m_EfficiencyLinesSkipped++;
                    log.SkippedKey = key;
                }
                return;
            }
            log.HasKey = true;
            log.Key = key;
            log.StructKey = structKey;
            log.LoggedA = r.Attraction;
            log.LoggedRunsValue = r.RunsValue;
            log.LoggedEffPct = slot.EfficiencyPct;

            // Each Invariant(...) holds ONE interpolated string (C# 9: a `+` of two of them is a plain string).
            // LodgeBase × LodgeShare = the ladder's applied value (display).
            // The line names the best tier when it is not the A-frame.
            // "lifts n × 6 × λ" stays for fixed-grip-only areas. Other types print their summed value.
            // The line appends the school and patrolled runs only when on / non-zero.
            string lodgeTier = r.LodgeBestIndex > 0 ? ", best " + LodgeName(r.LodgeBestIndex) : "";
            string liftsText = r.LiftsValue == SkiResortScore.LiftValue * r.LiftsCounted
                ? Invariant($"lifts {r.LiftsCounted} × 6 × {r.LiftShare:0.##}")
                : Invariant($"lifts {r.LiftsCounted} = {r.LiftsValue:0.##} pts × {r.LiftShare:0.##}");
            if (r.LiftsClosedForDay > 0)
                liftsText += Invariant($" ({r.LiftsClosedForDay} closed by the player for a day: 0)");
            string extras = (r.SchoolActive ? (r.SchoolRunCounted ? "; school on (+" + r.SchoolValue.ToString("0.##", CultureInfo.InvariantCulture) + ")"
                                                              : "; school on (no counted green run or cat track: +0)") : "") +
                            (r.RunsPatrolled > 0 ? Invariant($"; patrolled {r.RunsPatrolled}") : "");
            string text =
                Invariant($"Attractiveness: area {slot.Sign.Index}:{slot.Sign.Version} A {r.Attraction} = round(({r.LodgeBase:0.##} × {r.LodgeShare:0.##} + ") +
                Invariant($"{r.K} × sqrt({r.S:F1})) × {r.Efficiency:F2} staffing (sign now {slot.EfficiencyPct} %)) — lodges {r.ActiveLodges} active (+{r.InactiveLodges} off), carried by {slot.DrawLodge.Index}:{slot.DrawLodge.Version}") +
                lodgeTier + "; " +
                Invariant($"runs {r.RunsCounted}/{r.Runs} counted = {r.RunsValue:F1} pts ({r.RunsOpen} open, {r.RunsUnserved} without a lift, ") +
                Invariant($"{r.RunsPending} unrated, {slot.OpenUnknown} open unknown") +
                ((r.Flags & SkiResortScore.ScoreFlags.OpenEstimated) != 0 ? ", estimated" : "") + "); " +
                liftsText + Invariant($" ({r.LiftsOpenSection} with a section open, {r.LiftsUnpowered} unpowered); ") +
                Invariant($"variety ×{r.VarietyMultiplier:0.##}; vertical {r.VerticalM:F0} m ×{r.VerticalMultiplier:F2}") + extras +
                ((r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0 ? "; SUMMER" : "") +
                ((r.Flags & SkiResortScore.ScoreFlags.OffSeason) != 0 ? "; OFF-SEASON (" + r.LodgeSeason + ")" : "") +
                ((r.Flags & SkiResortScore.ScoreFlags.NoLodge) != 0 ? "; NO LODGE" : "") +
                (!slot.Held ? "" : heldForRatings ? "; HELD (ratings pending)" : "; HELD (snow settling)") +
                ((r.Flags & SkiResortScore.ScoreFlags.Clamped) != 0 ? "; CLAMPED" : "") + " — " + reason;
            switch (log.Window.Offer(now, false, text, r.Attraction, r.RunsValue, slot.EfficiencyPct))
            {
                case LogWindow.Verdict.Plain:
                    Mod.Log.Info(text);
                    break;
                case LogWindow.Verdict.Summary:
                    WriteAreaSummary(slot.Sign, log.Window, now);
                    break;
            }
        }

        private static void WriteAreaSummary(Entity sign, LogWindow window, float now)
        {
            Mod.Log.Info(Invariant($"Attractiveness: area {sign.Index}:{sign.Version} — {window.Count} change(s) folded over {window.SpanS(now):F0} s ") +
                         $"(A {window.Range(0, "F0")}, runs {window.Range(1, "F1")} pts, efficiency {window.Range(2, "F0")} %)");
            window.Wrote(now);
        }

        /// <summary>Trailing fold summaries, once the window has passed (on the tick: silence impossible).</summary>
        private void FlushAreaLogs()
        {
            if (m_AreaLogs.Count == 0)
                return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            foreach (var pair in m_AreaLogs)
            {
                if (pair.Value.Window.TrailingDue(now))
                    WriteAreaSummary(pair.Key, pair.Value.Window, now);
            }
        }

        /// <summary>Every waiting fold, now (OnGamePreload, OnDestroy, an area that left).</summary>
        private void FlushAllAreaLogs()
        {
            if (m_AreaLogs.Count == 0)
                return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            foreach (var pair in m_AreaLogs)
            {
                if (pair.Value.Window.Count > 0)
                    WriteAreaSummary(pair.Key, pair.Value.Window, now);
            }
        }


        /// <summary>True when any area view, run view, lift view, efficiency factor list or written value
        /// differs (Engine notes: Generation). HoldTicks is not compared (the live count is read through the view).</summary>
        private static bool SnapshotChanged(Snapshot cur, Snapshot next)
        {
            if (cur.SlotCount != next.SlotCount || cur.Runs.Count != next.Runs.Count || cur.Lifts.Count != next.Lifts.Count ||
                cur.WriteValues.Count != next.WriteValues.Count || !SameElsewhere(cur, next))
                return true;
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot a = next.Slots[s];
                if (!cur.TryGetSlot(a.Sign, out AreaSlot b))
                    return true;
                if (!a.Result.Equals(b.Result) || a.Held != b.Held || a.EfficiencyPct != b.EfficiencyPct ||
                    a.OpenUnknown != b.OpenUnknown || a.Factors.Count != b.Factors.Count)
                    return true;
                for (int i = 0; i < a.Factors.Count; i++)
                {
                    if (a.Factors[i].m_Factor != b.Factors[i].m_Factor || a.Factors[i].m_Efficiency != b.Factors[i].m_Efficiency)
                        return true;
                }
                // A published LodgeInfo that changed (tier, SummitServed) moves
                // Generation even when the score did not (e.g. SummitServed flipping in winter).
                if (a.ActiveInfo.Count != b.ActiveInfo.Count || !SameDepots(a, b) || a.Carrier != b.Carrier)
                    return true;
                for (int i = 0; i < a.ActiveInfo.Count; i++)
                {
                    LodgeInfo x = a.ActiveInfo[i], y = b.ActiveInfo[i];
                    if (x.Lodge != y.Lodge || x.LodgeIndex != y.LodgeIndex || x.SummitServed != y.SummitServed ||
                        x.HasRoad != y.HasRoad || x.Supplied != y.Supplied || x.Merged != y.Merged)
                        return true;
                }
            }
            foreach (var pair in next.Runs)
            {
                if (!cur.Runs.TryGetValue(pair.Key, out RunScoreView old) || !SameRun(old, pair.Value))
                    return true;
            }
            foreach (var pair in next.Lifts)
            {
                if (!cur.Lifts.TryGetValue(pair.Key, out LiftScoreView old))
                    return true;
                LiftScoreView v = pair.Value;
                if (old.Base != v.Base || old.Sign != v.Sign || old.Complete != v.Complete || old.Powered != v.Powered ||
                    old.Counted != v.Counted)
                    return true;
            }
            foreach (var pair in next.WriteValues)
            {
                if (!cur.WriteValues.TryGetValue(pair.Key, out int old) || old != pair.Value)
                    return true;
            }
            return false;
        }

        /// <summary>The published (sign, active lodges) lists differ when one of these changes:
        /// - the slot count,
        /// - a sign of <paramref name="next"/> with no slot in <paramref name="cur"/>,
        /// - a sign's Active list in count or element order,
        /// - a sign's bus depots, or the road of one,
        /// - an active lodge's road edge or supply (the ski-day targets and the parking census hang on them).
        /// Compared per sign through SlotOfSign, so a slot reorder (chunk order) is not a change.</summary>
        private static bool LodgeSetChanged(Snapshot cur, Snapshot next)
        {
            if (cur.SlotCount != next.SlotCount)
                return true;
            for (int s = 0; s < next.SlotCount; s++)
            {
                AreaSlot a = next.Slots[s];
                if (!cur.TryGetSlot(a.Sign, out AreaSlot b) || a.Active.Count != b.Active.Count || !SameDepots(a, b))
                    return true;
                for (int i = 0; i < a.Active.Count; i++)
                {
                    if (a.Active[i] != b.Active[i])
                        return true;
                }
                for (int i = 0; i < a.ActiveInfo.Count && i < b.ActiveInfo.Count; i++)
                {
                    if (a.ActiveInfo[i].HasRoad != b.ActiveInfo[i].HasRoad || a.ActiveInfo[i].Supplied != b.ActiveInfo[i].Supplied)
                        return true;
                }
            }
            return false;
        }

        /// <summary>The same bus depots in the same order, each with or without a road as before.</summary>
        private static bool SameDepots(AreaSlot a, AreaSlot b)
        {
            if (!SameEntities(a.DepotActive, b.DepotActive))
                return false;
            for (int i = 0; i < a.DepotRoad.Count; i++)
            {
                if (a.DepotRoad[i] != b.DepotRoad[i])
                    return false;
            }
            return true;
        }

        private static bool SameEntities(List<Entity> a, List<Entity> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        private static bool SameRun(RunScoreView a, RunScoreView b)
        {
            SkiResortScore.RunInput x = a.Input, y = b.Input;
            return a.Run == b.Run && a.Sign == b.Sign && a.Part.Equals(b.Part) &&
                   x.Kind == y.Kind && x.State == y.State && x.Band == y.Band && x.Served == y.Served &&
                   x.Patrolled == y.Patrolled && x.ParkSize == y.ParkSize && x.ParkLift == y.ParkLift && x.ParkLiftBuilt == y.ParkLiftBuilt &&
                   x.OpenEstimated == y.OpenEstimated && Bits(x.AreaM2) == Bits(y.AreaM2) &&
                   Bits(x.OpenFactor) == Bits(y.OpenFactor) && Bits(x.TopM) == Bits(y.TopM) && Bits(x.BottomM) == Bits(y.BottomM);
        }

        private static long Bits(double x)
        {
            return BitConverter.DoubleToInt64Bits(x);
        }

        /// <summary>Per-load maps keep only what the last recompute still knows:
        /// - area states and log windows of signs that left (their folds written first),
        /// - last ratings of runs that left,
        /// - damping counters of lodges no longer written.</summary>
        private void Prune()
        {
            if (m_AreaStates.Count > m_Cur.SlotCount)
            {
                m_ScratchEntities.Clear();
                foreach (var pair in m_AreaStates)
                {
                    if (!m_Cur.SlotOfSign.ContainsKey(pair.Key))
                        m_ScratchEntities.Add(pair.Key);
                }
                for (int i = 0; i < m_ScratchEntities.Count; i++)
                    m_AreaStates.Remove(m_ScratchEntities[i]);
            }
            if (m_AreaLogs.Count > m_Cur.SlotCount)
            {
                m_ScratchEntities.Clear();
                float now = UnityEngine.Time.realtimeSinceStartup;
                foreach (var pair in m_AreaLogs)
                {
                    if (m_Cur.SlotOfSign.ContainsKey(pair.Key))
                        continue;
                    if (pair.Value.Window.Count > 0)
                        WriteAreaSummary(pair.Key, pair.Value.Window, now);
                    m_ScratchEntities.Add(pair.Key);
                }
                for (int i = 0; i < m_ScratchEntities.Count; i++)
                    m_AreaLogs.Remove(m_ScratchEntities[i]);
            }
            if (m_LastRatings.Count > m_Cur.Runs.Count)
            {
                m_ScratchEntities.Clear();
                foreach (var pair in m_LastRatings)
                {
                    if (!m_Cur.Runs.ContainsKey(pair.Key))
                        m_ScratchEntities.Add(pair.Key);
                }
                for (int i = 0; i < m_ScratchEntities.Count; i++)
                    m_LastRatings.Remove(m_ScratchEntities[i]);
            }
            if (m_DampedTicks.Count > m_Cur.WriteValues.Count)
            {
                m_ScratchEntities.Clear();
                foreach (var pair in m_DampedTicks)
                {
                    if (!m_Cur.WriteValues.ContainsKey(pair.Key))
                        m_ScratchEntities.Add(pair.Key);
                }
                for (int i = 0; i < m_ScratchEntities.Count; i++)
                    m_DampedTicks.Remove(m_ScratchEntities[i]);
            }
            m_ScratchEntities.Clear();
        }

        // The anchored write: every tick (interval 16, right after vanilla AttractionSystem).
        private void WriteProviders()
        {
            // The writes go through a job on Dependency. On the main thread, SetComponentData waited for every vanilla job that touches
            // AttractivenessProvider (measured 1.45 ms per tick in a city of 355,000).
            NativeList<ProviderWrite> writes = new NativeList<ProviderWrite>(m_Cur.WriteValues.Count + m_ZeroSigns.Count + m_DropProvider.Count, Allocator.TempJob);
            // Switched-off and orphan lodges lose their provider once (a structural change, once per
            // lodge toggle, never per tick): through the tick's buffer, else (paused) on the main thread.
            if (m_DropProvider.Count > 0)
            {
                for (int i = 0; i < m_DropProvider.Count; i++)
                {
                    DropEntry drop = m_DropProvider[i];
                    if (!EntityManager.Exists(drop.Lodge) || !EntityManager.HasComponent<AttractivenessProvider>(drop.Lodge))
                        continue;
                    // A Deleted lodge is destroyed by CleanUpSystem (Cleanup phase, GameManager.PostUpdateWorld) before the buffer plays
                    // back at the next frame's start: no command for it (the add path skips Deleted lodges the same way).
                    if (EntityManager.HasComponent<Deleted>(drop.Lodge))
                        continue;
                    if (m_OnTick)
                    {
                        m_TickBuffer.RemoveComponent<AttractivenessProvider>(drop.Lodge);
                        // The buffer plays back at the next frame's start. Until then the lodge counts 0: another lodge may get the area's score now.
                        writes.Add(new ProviderWrite { Target = drop.Lodge, Value = 0, OnlyIfNonzero = true });
                    }
                    else
                        EntityManager.RemoveComponent<AttractivenessProvider>(drop.Lodge);   // perf-sync-ok: the paused path (ModificationEnd), a lodge toggle
                    Mod.Log.Info($"Attractiveness: provider removed from lodge {SkiLog.Ent(drop.Lodge)} — " +
                                 $"{(drop.SwitchedOff ? "switched off" : "on no live Welcome Sign")} (no attraction while it is)");
                }
                m_DropProvider.Clear();
            }

            // The written lodges.
            Dictionary<Entity, int> values = m_Cur.WriteValues;
            if (values.Count > 0)
            {
                bool toDetected = Mod.TourismOverhaulDetected;
                m_ScratchEntities.Clear();
                foreach (var pair in values)
                {
                    Entity lodge = pair.Key;
                    if (!EntityManager.LiveObject(lodge))
                    {
                        m_ScratchEntities.Add(lodge);
                        continue;
                    }
                    if (m_MergedTier.ContainsKey(lodge))
                    {
                        if (TryMergedWrite(lodge, pair.Value, out ProviderWrite mergedWrite))
                            writes.Add(mergedWrite);
                        continue;
                    }
                    if (!EntityManager.HasComponent<AttractivenessProvider>(lodge))
                    {
                        // The lodge now matches vanilla AttractionSystem's query. Vanilla rewrites it from the
                        // lodge prefab (Attraction 0) per slice pass and our anchored write restores it. On a tick the add lands at the
                        // start of the next frame with the value (the first recompute after a load adds every lodge's provider).
                        if (m_OnTick)
                            m_TickBuffer.AddComponent(lodge, new AttractivenessProvider { m_Attractiveness = pair.Value });
                        else
                            EntityManager.AddComponentData(lodge, new AttractivenessProvider { m_Attractiveness = pair.Value });   // perf-sync-ok: the paused path (ModificationEnd), a placement while paused
                        if (m_ProviderAddedLogged.Add(lodge))
                            Mod.Log.Info($"Attractiveness: provider added to lodge {SkiLog.Ent(lodge)} of area {SkiLog.Ent(AreaOf(lodge))} (value {pair.Value})");
                        continue;
                    }
                    if (toDetected)
                        CheckDamping(lodge, pair.Value);
                    writes.Add(new ProviderWrite { Target = lodge, Value = pair.Value, OnlyIfNonzero = false });
                }
                if (m_ScratchEntities.Count > 0)
                {
                    for (int i = 0; i < m_ScratchEntities.Count; i++)
                    {
                        values.Remove(m_ScratchEntities[i]);
                        m_Cur.LodgeArea.Remove(m_ScratchEntities[i]);
                    }
                    m_ScratchEntities.Clear();
                    m_Generation++;   // never hand a deleted lodge to the hub
                    // Consumers re-copy. The deleted lodge stays listed until the next
                    // recompute (slot.Active keeps it, their lookups reject it).
                    m_LodgeSetRevision++;
                }
            }

            // A sign carrying a provider is held at 0 after vanilla's write.
            for (int i = 0; i < m_ZeroSigns.Count; i++)
            {
                Entity sign = m_ZeroSigns[i];
                if (EntityManager.Exists(sign) && EntityManager.HasComponent<AttractivenessProvider>(sign))
                    writes.Add(new ProviderWrite { Target = sign, Value = 0, OnlyIfNonzero = true });
            }

            if (writes.Length == 0)
            {
                writes.Dispose();
                return;
            }
            Dependency = new WriteProvidersJob
            {
                Writes = writes,
                Providers = GetComponentLookup<AttractivenessProvider>(isReadOnly: false),
                Vanilla = GetComponentLookup<SkiMergedVanillaAttraction>(isReadOnly: false),
            }.Schedule(Dependency);
            writes.Dispose(Dependency);
        }

        private struct ProviderWrite
        {
            public Entity Target;
            public int Value;
            public bool OnlyIfNonzero;
            // A merged building: Value is the share P. The job writes round(sqrt(V^2 + P^2)). V is its own vanilla value, read from the
            // provider on the tick of its own update slice (vanilla wrote it this frame), else the V cached then (MergeRules.Combine).
            public bool Merged;
            public bool OwnSlice;
            public bool Ruin;   // Destroyed: vanilla writes it no more (MergeRules.TryProvider)
        }

        /// <summary>WriteProviders' values, after this frame's vanilla writes (the system's anchor and Dependency put it there).</summary>
        [BurstCompile]
        private struct WriteProvidersJob : IJob
        {
            [ReadOnly] public NativeList<ProviderWrite> Writes;
            public ComponentLookup<AttractivenessProvider> Providers;
            public ComponentLookup<SkiMergedVanillaAttraction> Vanilla;

            public void Execute()
            {
                for (int i = 0; i < Writes.Length; i++)
                {
                    ProviderWrite write = Writes[i];
                    if (!Providers.HasComponent(write.Target) || (write.OnlyIfNonzero && Providers[write.Target].m_Attractiveness == 0))
                        continue;
                    if (write.Merged)
                    {
                        if (!Vanilla.HasComponent(write.Target))
                            continue;
                        SkiMergedVanillaAttraction v = Vanilla[write.Target];
                        bool known = MergeRules.TryProvider(ref v.m_Value, ref v.m_Known, Providers[write.Target].m_Attractiveness, write.Value,
                                                            write.OwnSlice, write.Ruin, out int value);
                        if (write.OwnSlice)
                            Vanilla[write.Target] = v;
                        if (known)
                            Providers[write.Target] = new AttractivenessProvider { m_Attractiveness = value };
                        continue;
                    }
                    Providers[write.Target] = new AttractivenessProvider { m_Attractiveness = write.Value };
                }
            }
        }

        /// <summary>Tourism Overhaul holding a lodge below what we wrote, on 16 consecutive ticks →
        /// one line per lodge per load. Vanilla's own slice write of 0 hits one tick in 16 and resets the run.</summary>
        private void CheckDamping(Entity lodge, int written)
        {
            if (!ReadProvider(lodge, out int current))   // the value the last tick's prefetch read before our write
                return;
            if (current < written - Math.Max(1, written / 10))
            {
                m_DampedTicks.TryGetValue(lodge, out int ticks);
                ticks++;
                m_DampedTicks[lodge] = ticks;
                if (ticks >= Tuning.DampedTicksToLog && m_DampedLogged.Add(lodge))
                    Mod.Log.Info($"Attractiveness: lodge {SkiLog.Ent(lodge)} of area {SkiLog.Ent(AreaOf(lodge))} — Tourism Overhaul holds its provider at " +
                                 $"{current} of {written} (crowding or its park gate); the game sums the lower value");
            }
            else if (m_DampedTicks.ContainsKey(lodge))
            {
                m_DampedTicks.Remove(lodge);
            }
        }

        private Entity AreaOf(Entity lodge)
        {
            return m_Cur.LodgeArea.TryGetValue(lodge, out Entity sign) ? sign : Entity.Null;
        }

        // DUMP (hub dev tab through SkiResortStatsSystem.AppendDump)

        /// <summary>The hub DUMP's attractiveness block: the system line, one line per area, and
        /// one line per member run with its five factors. Event time only, main thread (the
        /// provider reads complete their writers). Appends only. Never throws.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            try
            {
                double mean = m_CostCount > 0 ? m_CostSumMs / m_CostCount : 0.0;
                double pollMean = m_PollCount > 0 ? m_PollSumMs / m_PollCount : 0.0;
                sb.Append("  attractiveness: active ").Append(IsActive).Append(", disabled ").Append(m_Disabled)
                  .Append(", recomputes ").Append(m_Recomputes).Append(" (").Append(m_PausedRecomputes)
                  .Append(" while paused; by reason: ");
                AppendCounts(sb, m_RecomputesByReason);
                sb.Append("), requests ").Append(m_Requests).Append(" (by reason: ");
                AppendCounts(sb, m_RequestsByReason);
                sb.Append("), last '").Append(m_LastReason).Append("', pending ")
                  .Append(m_StructuralPending ? "structural" : m_SoftPending ? "soft" : "none");
                if (m_StructuralPending || m_SoftPending)
                    sb.Append(" ('").Append(m_PendingReason).Append("')");
                sb.Append(", next backstop in ").Append(m_TicksUntilRefresh).Append(" tick(s), generation ").Append(m_Generation)
                  .Append(", lodge set revision ").Append(m_LodgeSetRevision)
                  .Append(", cost mean ").Append(mean.ToString("F3", CultureInfo.InvariantCulture))
                  .Append(" ms max ").Append(m_CostMaxMs.ToString("F3", CultureInfo.InvariantCulture))
                  .Append(" ms at ").Append(MonthClockText(m_CostMaxMonth, m_CostMaxMinute))   // "-" before any
                  .Append(" (first after load ").Append(m_FirstRecomputeMs < 0.0 ? "-" : m_FirstRecomputeMs.ToString("F3", CultureInfo.InvariantCulture))
                  .Append(" ms, apart), poll mean ").Append(pollMean.ToString("F3", CultureInfo.InvariantCulture))
                  .Append(" ms, positions read ").Append(m_PositionReads).Append(" time(s) (structural or backstop; ")
                  .Append(m_PositionFallbacks).Append(" fallback read(s) on a soft recompute)")
                  .Append(", efficiency-only area lines skipped ").Append(m_EfficiencyLinesSkipped)
                  .Append(", prefetch reads ").Append(PrefetchHits).Append(" from the copy, ").Append(PrefetchMisses).Append(" through EntityManager")
                  .Append(", park scope ").Append(m_ParkScope.Count).Append(" building(s): ").Append(m_ParkScope.Walks).Append(" full walk(s), ")
                  .Append(m_ParkScope.Replays).Append(" replay(s), checks ").Append(m_ParkChecks).Append(" (").Append(m_ParkCheckFails).Append(" differed)").Append('\n');
                sb.Append("  B5b no-power gains: ").Append(WhatIfCostText()).Append('\n');
                // The top-level resort buildings (lodges, the school, patrol huts) and their published links.
                sb.Append("  top-level buildings: ").Append(m_TopLinks.Count);
                foreach (KeyValuePair<EntityRef, SchoolLinkRules.Link> pair in m_TopLinks)
                {
                    m_TopKindOf.TryGetValue(pair.Key, out byte kind);
                    sb.Append("; ").Append(kind == SchoolLinkRules.KindSchool ? "school " : kind == SchoolLinkRules.KindPatrol ? "patrol " : kind == SchoolLinkRules.KindDepot ? "bus depot " : "lodge ")
                      .Append(SkiLog.Ent(LiftCensusSystem.Ent(pair.Key))).Append(" -> ")
                      .Append(pair.Value.Linked ? SkiLog.Ent(LiftCensusSystem.Ent(pair.Value.Sign)) : "NOT LINKED")
                      .Append(float.IsInfinity(pair.Value.Distance) ? "" : " (" + pair.Value.Distance.ToString("F0", CultureInfo.InvariantCulture) + " m)");
                }
                sb.Append("; link lines this load ").Append(m_TopLinkLines).Append('\n');

                for (int s = 0; s < m_Cur.SlotCount; s++)
                {
                    AreaSlot slot = m_Cur.Slots[s];
                    SkiResortScore.Result r = slot.Result;
                    int holdTicks = slot.Held && m_AreaStates.TryGetValue(slot.Sign, out AreaState state) ? state.HoldTicks : 0;
                    sb.Append("    area ").Append(SkiLog.Ent(slot.Sign)).Append(": A ").Append(r.Attraction)
                      .Append(" (full ").Append(r.AttractionFullEfficiency).Append("), held ").Append(slot.Held)
                      .Append(" (").Append(holdTicks).Append(" ticks), efficiency ").Append(slot.EfficiencyPct)
                      .Append(" % now (sign ").Append(slot.SignEfficiencyPct).Append(" %, top-level lodge weight ")
                      .Append(slot.LodgeWeightSum.ToString("0.#", CultureInfo.InvariantCulture))
                      .Append("), staffing factor used ").Append(slot.StaffingUsedPct)
                      .Append(" %, lodges ").Append(r.ActiveLodges).Append('+').Append(r.InactiveLodges).Append(", A carried by ").Append(SkiLog.Ent(slot.DrawLodge))
                      .Append(", runs ").Append(r.RunsCounted).Append('/').Append(r.Runs).Append(" (").Append(r.RunsOpen)
                      .Append(" open, ").Append(r.RunsPending).Append(" unrated), lifts ").Append(r.LiftsCounted).Append('/')
                      .Append(r.Lifts).Append(", flags ").Append(r.Flags).Append(", provider now ");
                    int damped = 0;
                    for (int i = 0; i < slot.Active.Count; i++)
                    {
                        Entity lodge = slot.Active[i];
                        sb.Append(i > 0 ? ", " : "").Append(SkiLog.Ent(lodge)).Append('=');
                        if (EntityManager.Exists(lodge) && EntityManager.TryGetComponent(lodge, out AttractivenessProvider provider))
                            sb.Append(provider.m_Attractiveness);
                        else
                            sb.Append("none");
                        if (m_DampedLogged.Contains(lodge))
                            damped++;
                    }
                    if (slot.Active.Count == 0)
                        sb.Append('-');
                    sb.Append(", TO-damped ").Append(damped).Append(" lodge(s)\n");
                    AppendLadder(sb, slot);

                    for (int i = 0; i < slot.RunEntities.Count && i < slot.Parts.Count; i++)
                        AppendRun(sb, slot.RunEntities[i], slot.Runs[i], slot.Parts[i], ServedViaText(slot, i));
                }
            }
            catch (Exception e)
            {
                sb.Append("  attractiveness: DUMP failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }

        /// <summary>One DUMP line per area. It holds:
        /// - the ladder (best tier, winter base, the season's applied value and extras, price tolerance),
        /// - each active lodge's tier with its SummitServed flag,
        /// - the school, the patrol and the per-type lift sums.</summary>
        private static void AppendLadder(StringBuilder sb, AreaSlot slot)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            SkiResortScore.Result r = slot.Result;
            sb.Append("      ladder: best ").Append(r.LodgeBestIndex >= 0 ? LodgeName(r.LodgeBestIndex) : "-")
              .Append(", base ").Append(r.LodgeBase.ToString("0.##", ic)).Append(" (winter), applied ").Append(r.LodgeApplied.ToString("0.##", ic))
              .Append(" (extras ").Append(r.LodgeExtraApplied.ToString("0.##", ic)).Append(')')
              .Append(", price tolerance ").Append(r.PriceTolerance).Append("; lodges:");
            if (slot.ActiveInfo.Count == 0)
                sb.Append(" -");
            for (int i = 0; i < slot.ActiveInfo.Count; i++)
            {
                LodgeInfo info = slot.ActiveInfo[i];
                sb.Append(i > 0 ? "," : "").Append(' ').Append(SkiLog.Ent(info.Lodge)).Append(' ').Append(LodgeName(info.LodgeIndex));
                if (info.SummitServed)
                    sb.Append(" summit-served");
            }
            sb.Append("; school ").Append(r.SchoolActive ? "on" : "off").Append(" (").Append(slot.Schools).Append(" listed, green counted ")
              .Append(r.GreenCounted ? "y" : "n").Append(", school run counted ").Append(r.SchoolRunCounted ? "y" : "n")
              .Append(", bands when open ").Append(r.BandsWhenOpen).Append(", +").Append(r.SchoolValue.ToString("0.##", ic)).Append("); patrols ")
              .Append(slot.PatrolEntities.Count).Append(" (").Append(slot.PatrolXz.Count).Append(" with a position), bus depots ")
              .Append(slot.DepotActive.Count).Append(", runs patrolled ")
              .Append(r.RunsPatrolled).Append("; lifts value ").Append(r.LiftsValue.ToString("0.##", ic)).Append(", applied ")
              .Append(r.LiftsApplied.ToString("0.##", ic)).Append('\n');
        }

        /// <summary>The DUMP text of the run a run is served through ("Run name" or "run index:version"), or null when the run is served
        /// directly or not at all. The name is the catalog row's (the hub's run name).</summary>
        private string ServedViaText(AreaSlot slot, int i)
        {
            if (i >= slot.ServedVia.Count || slot.ServedVia[i] == Entity.Null)
                return null;
            Entity via = slot.ServedVia[i];
            return m_Catalog.TryGetRow(via, out SkiRunCatalogSystem.RunRow row) && !string.IsNullOrEmpty(row.Name)
                ? row.Name + " (" + via.Index + ":" + via.Version + ")"
                : via.Index + ":" + via.Version;
        }

        private static void AppendRun(StringBuilder sb, Entity run, SkiResortScore.RunInput input, SkiResortScore.RunPart part, string servedVia = null)
        {
            string kind = input.Kind == SkiResortScore.KindSnowmaking ? "snowmaking"
                        : input.Kind == SkiResortScore.KindNight ? "night"
                        : input.Kind == SkiResortScore.KindNatural ? "natural" : "groomed";
            string band = input.State == SkiResortScore.BandState.Pending ? "unrated"
                        : input.State == SkiResortScore.BandState.Unrateable ? "unrateable"
                        : input.Band == SkiResortScore.BandGreen ? "green"
                        : input.Band == SkiResortScore.BandBlue ? "blue"
                        : input.Band == SkiResortScore.BandBlack ? "black"
                        : input.Band == SkiResortScore.BandDoubleBlack ? "double black" : "flat";
            sb.Append(Invariant($"      run {run.Index}:{run.Version} {kind} {band}, {input.AreaM2:F0} m²: band {part.BandValue:0.##} × size {part.SizeFactor:F3} × ") +
                      Invariant($"type {part.TypeFactor:0.##} × served {part.ServedFactor:0.##} × open {part.OpenFactor:F2}") +
                      (input.OpenEstimated ? " (estimated)" : "") +
                      Invariant($" = {part.Value:F3}") + (part.Counted ? "" : " (not counted)") +
                      (input.Patrolled ? " (patrolled)" : "") +
                      (servedVia != null ? " (served via " + servedVia + ")" : "") + "\n");  // served through a linked run
        }

        /// <summary>"YYYY-MM HH:MM" from a SkiMoneyRules month key and a SkiDayTiming.MinuteOfDay
        /// minute (invariant culture). "-" before any (NoMonth or a negative minute).</summary>
        private static string MonthClockText(int monthKey, int minute)
        {
            if (monthKey == SkiDayRules.NoMonth || minute < 0)
                return "-";
            return SkiMoneyRules.YearOfKey(monthKey).ToString(CultureInfo.InvariantCulture) + "-" +
                   SkiMoneyRules.MonthOfKey(monthKey).ToString("D2", CultureInfo.InvariantCulture) + " " +
                   (minute / 60).ToString("D2", CultureInfo.InvariantCulture) + ":" +
                   (minute % 60).ToString("D2", CultureInfo.InvariantCulture);
        }

        private static void AppendCounts(StringBuilder sb, Dictionary<string, int> counts)
        {
            bool any = false;
            foreach (var pair in counts)
            {
                sb.Append(any ? ", " : "").Append(pair.Key).Append(' ').Append(pair.Value);
                any = true;
            }
            if (!any)
                sb.Append('-');
        }

        // Prefab state: SkiPrefabCatalogSystem resolves per load and its "PrefabCatalog [arm]" line names
        // every lodge FOUND / MISSING. This system still says, per load, whether it is inert (tolerated pre-import).
        private void LogLodgePrefabs()
        {
            // A pending name (not imported yet) is listed apart from an expected
            // one that is missing. The school and the patrol huts are listed too (they change the score once imported).
            var found = new List<string>(SkiCatalog.Lodges.Count);
            var missing = new List<string>(SkiCatalog.Lodges.Count);
            var pending = new List<string>(SkiCatalog.Lodges.Count + 3);
            var upgrades = new List<string>(3);
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++)
            {
                string name = SkiCatalog.Lodges[i].Prefab;
                if (m_PrefabCatalog.EntityOf(name) != Entity.Null)
                    found.Add(name);
                else if (SkiCatalog.IsExpected(name))
                    missing.Add(name);
                else
                    pending.Add(name);
            }
            int depotRows = SkiCatalog.Depots.Count, schoolRows = SkiCatalog.Schools.Count;
            for (int i = 0; i < depotRows + schoolRows + SkiCatalog.Patrols.Count; i++)
            {
                string name = i < depotRows ? SkiCatalog.Depots[i].Prefab
                    : i < depotRows + schoolRows ? SkiCatalog.Schools[i - depotRows].Prefab
                    : SkiCatalog.Patrols[i - depotRows - schoolRows].Prefab;
                if (m_PrefabCatalog.EntityOf(name) != Entity.Null)
                    upgrades.Add(name);
                else if (SkiCatalog.IsExpected(name))
                    missing.Add(name);
                else
                    pending.Add(name);
            }
            string pendingText = pending.Count > 0 ? $"; pending (not imported yet): '{string.Join("', '", pending.ToArray())}'" : "";

            if (m_PrefabCatalog.LodgeCount == 0)
            {
                var all = new List<string>(missing);
                all.AddRange(pending);
                Mod.Log.Info("Attractiveness: lodge prefab not present — system inert until " +
                             $"'{string.Join("', '", all.ToArray())}' is imported (expected pre-import)");
                return;
            }
            Mod.Log.Info($"Attractiveness: lodge prefab(s) '{string.Join("', '", found.ToArray())}' from the prefab catalog" +
                         (upgrades.Count > 0 ? $"; school / patrol prefab(s) '{string.Join("', '", upgrades.ToArray())}'" : "") +
                         (missing.Count > 0 ? $"; not found (tolerated): '{string.Join("', '", missing.ToArray())}'" : "") + pendingText);
        }

        /// <summary>The [arm] line's model numbers, every one from SkiCatalog (invariant culture): the
        /// ladder rows, its area rules, the per-type lift values and summer shares, the school and the patrol.</summary>
        private static string ArmModelText()
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(640);
            sb.Append("lodges by tier: lodge base = B(best) + min(sum E(others), ").Append(SkiCatalog.Ladder.ExtraCap.ToString("0", ic)).Append(") (");
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++)
            {
                LodgeDef d = SkiCatalog.Lodges[i];
                sb.Append(i > 0 ? ", " : "").Append(d.Id).Append(' ').Append(d.B.ToString("0.##", ic)).Append('/').Append(d.E.ToString("0.##", ic))
                  .Append(" mu ").Append(d.Mu.ToString("0.##", ic));
                if (d.MuSummit > d.Mu)
                    sb.Append(" (").Append(d.MuSummit.ToString("0.##", ic)).Append(" summit-served)");
                if (d.Luxury)
                    sb.Append(" luxury");
            }
            sb.Append("); lodge applied = the base in winter, in summer best B × mu + the others' E × mu (scaled when sum E > ")
              .Append(SkiCatalog.Ladder.ExtraCap.ToString("0", ic)).Append("); no limit on the number of lodges of any tier; summit-served = within ").Append(SkiCatalog.Ladder.SummitServedRadiusM.ToString("0", ic))
              .Append(" m of a complete, powered lift's top; lifts (complete and powered) value / summer share: ");
            for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
            {
                LiftTypeDef l = SkiCatalog.Lifts[i];
                sb.Append(i > 0 ? ", " : "").Append(l.Id).Append(' ').Append(l.ScoreValue.ToString("0.##", ic)).Append(" / ")
                  .Append(l.SummerShare.ToString("0.##", ic));
            }
            sb.Append("; school +").Append(SchoolRule.ScoreValue.ToString("0.##", ic)).Append(" to S while a green run or a cat track counts; patrol: expert runs within ")
              .Append(PatrolRule.RadiusM.ToString("0", ic)).Append(" m ×").Append(PatrolRule.ExpertFactor.ToString("0.##", ic))
              .Append(", an unserved patrolled run served at least ").Append((PatrolRule.BackcountryServedMin * 100.0).ToString("0", ic)).Append(" %");
            return sb.ToString();
        }
    }
}
