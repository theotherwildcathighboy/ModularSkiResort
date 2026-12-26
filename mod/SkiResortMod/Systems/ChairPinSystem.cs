// Pins every lift-chair sub-object on its edge's cable-lane curve and moves the chairs along their loop.
// The visible cable lane is the anchored, sagging one. LaneSystem moves its endpoints onto anchor stubs and droops it by
// UtilityLaneData.m_Hanging. It is not the edge bezier that SubObjectSystem spawns chairs on. The system re-seats each chair so that its
// rope point (LiftMoverMath.CarrierDrop below the grip top) lies on the cable lane.
// Runs at Modification4B: after SubObjectSystem (2B) and LaneSystem (4), before Game.Objects.SearchSystem and PreCulling (5).
// It never throws into the game loop. The system leaves a chair with no matching cable sublane untouched.
// LOG DISCIPLINE: silence must be impossible. Every way this system can fail or idle has a distinct log signature, once per load or per
// change. There are no per-frame lines (see "Observability" below). An exception writes its "!!!" line through ErrorLatch (once per load).
// Engine notes: EngineNotes/ChairPinSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem : GameSystemBase
    {
        // The carrier names live in SkiCatalog (Lifts[*].CarrierPrefabs). A new chair generation gets a new name (PIPELINE section 0).
        // SkiPrefabCatalogSystem resolves the names per load into CarrierGripTops. The system tolerates a missing name. The catalog's ARM
        // line lists it MISSING and LogPrefabState WARNs per load.

        // true = chairs ride the cable loop (see EngineNotes/ChairPinSystem.md). false = the static flow, wholesale. The field is not
        // readonly. The Ski Resort developer-menu tab flips it at runtime for A/B checks. A flip requests a full pass.
        private static bool MovingChairs = true;
        // Catalog constant (HubRules aliases the same const).
        private const float ChairSpeedMetersPerSecond = SkiCatalog.FixedGrip.SpeedMps;

        /// <summary>The moving-chairs kill switch (MovingChairs above). The developer tab flips it.</summary>
        internal static bool MovingChairsOn => MovingChairs;
        /// <summary>Chair speed along the loop, meters per second of the render clock.</summary>
        internal const float ChairSpeedMps = ChairSpeedMetersPerSecond;
        /// <summary>Moves when a rebuild changed what TryGetLoop answers (a loop's station pair, chair count or length), and at every load.
        /// An identity rebuild (watchdog self-heal, reconnect no-op) leaves it alone (a move costs the hub a stats rebuild).</summary>
        internal int LoopGeneration { get; private set; }

        // The loop fingerprint of the last rebuild (LoopFingerprint); 0 after a load, so the first rebuild always moves the generation.
        private ulong m_LoopFingerprint;

        /// <summary>FNV-1a over every loop's station pair, chair count and length (cm). What TryGetLoop answers, nothing else.</summary>
        private ulong LoopFingerprint()
        {
            ulong h = 14695981039346656037UL;
            void Mix(long v) { h = (h ^ (ulong)v) * 1099511628211UL; }
            Mix(m_LoopCache.m_Loops.Count);
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                Mix(loop.m_BaseStation.Index); Mix(loop.m_BaseStation.Version);
                Mix(loop.m_TopStation.Index); Mix(loop.m_TopStation.Version);
                Mix(loop.m_Chairs.Count);
                Mix((long)System.Math.Round(loop.m_Length * 100.0));
                Mix((long)System.Math.Round(loop.m_NominalMps * 1000.0));
            }
            return h == 0 ? 1 : h;
        }

        /// <summary>ADDITIVE: the fixed-grip line (SkiChairliftHV) prefab entity. It is Entity.Null when MISSING or before the first game /
        /// editor load.</summary>
        internal Entity ChairliftPrefab => m_PrefabCatalog.LineEntity(SkiCatalog.Lifts[0]);

        /// <summary>The closed loop between two stations, in either order: the chairs riding and the CIRCUIT length (chain A + top turn +
        /// chain B + base turn). Returns false in static mode, for an open lift, or before the first rebuild.</summary>
        internal bool TryGetLoop(Entity stationA, Entity stationB, out int chairsRiding, out double loopM) =>
            TryGetLoop(stationA, stationB, out chairsRiding, out loopM, out _);

        /// <summary>TryGetLoop with the loop's own speed (m/s). It is the lift type's, or a little beside it at a mid station
        /// (ChairPinSystem.Seam.cs). 0 = the loop does not move.</summary>
        internal bool TryGetLoop(Entity stationA, Entity stationB, out int chairsRiding, out double loopM, out float speedMps)
        {
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                if ((loop.m_BaseStation == stationA && loop.m_TopStation == stationB) ||
                    (loop.m_BaseStation == stationB && loop.m_TopStation == stationA))
                {
                    chairsRiding = loop.m_Chairs.Count;
                    loopM = loop.m_Length;
                    speedMps = (float)loop.m_NominalMps;
                    return true;
                }
            }
            chairsRiding = 0;
            loopM = 0.0;
            speedMps = 0f;
            return false;
        }

        /// <summary>Marks the loop cache dirty and bypasses RebuildCooldownFrames once. LiftCensusSystem calls it when the lift topology
        /// changed or a park was just re-seated. It takes effect in the same frame when called before Modification4B's ChairPinSystem
        /// update (the census is anchored before it). Static mode keeps no loop cache. The flag is harmless there.</summary>
        internal void RequestImmediateRebuild(string why)
        {
            m_LoopCacheDirty = true;
            m_ImmediateRebuild = true;
            m_ImmediateWhy = why;
            m_DiagImmediateRequests++;
        }

        private bool m_ImmediateRebuild;           // bypass the cooldown once (RequestImmediateRebuild)
        private string m_ImmediateWhy = "-";       // reason of the last request (dev tab)
        private int m_DiagImmediateRequests;       // requests this load
        private int m_DiagImmediateRebuilds;       // rebuilds that bypassed the cooldown this load
        private int m_DiagSeededLoops;             // loops seeded from where the chairs stood (restart seeding)
        private int m_DiagSeededChairs;
        private int m_DiagGridLoops;               // non-identity loops given the entity-index grid
        private int m_DiagEvenLoops;               // loops whose count changed with every chair carried, re-spaced in order
        private readonly List<double> m_EvenScratch = new List<double>();

        // Rebuild cooldown: the system debounces cache rebuild requests (lift edits, reconnect poke storms) to at most one rebuild per
        // window. (The bounds refresh distance is LiftMoverMath.BoundsRefreshMeters.)
        private const int RebuildCooldownFrames = 30;
        private const int EmptyRosterRetryLimit = 10;

        // On the final edge (last tower -> station) the cable lane is not the edge curve. LaneSystem moves its endpoints onto the anchor
        // stubs (several meters past the edge node, inside the station). It rebuilds the bezier as straight-line-plus-droop, so the lane
        // can diverge from the chair row's spawn line near the station. Two guards, both inert on normal spans:
        //   * MaxPinDistanceMargin: a best lane farther than drop + margin means degenerate geometry or a wrong-side match (the far lane
        //     is >= ~4.3 m away). The guard then leaves the chair at its vanilla spawn placement.
        //   * EndClampMeters: keep the pin parameter this far from the lane's extreme ends (no chair on an anchor stub / bullwheel point).
        // Details: EngineNotes/ChairPinSystem.md, "Near MaxPinDistanceMargin".
        private const float MaxPinDistanceMargin = 1.5f;
        private const float EndClampMeters = 1.0f;

        // Chairs ride the rope on every span (position and yaw from the lane curve, even near stations). Approach differences:
        //   * ApproachPinDistanceCeiling: on approach edges a large divergence from the row line is expected, so the plausibility
        //     ceiling is the wrong-side floor (~4.3 m), not drop+margin. The mid-span guard never fires there.
        //   * StationEndClampMeters: the anchored lane continues past the edge node onto the station's bullwheel stub inside the
        //     building. The station-side end clamp is raised so that the last chair holds just outside the station face. The system finds
        //     the station side geometrically (nearest curve end to the station node). It assumes nothing about the lane t-direction versus
        //     the edge node order.
        private const float StationEndClampMeters = 4.0f;
        // The lift type's absolute ceiling (the static pin derives it per carrier). Uses: TryPinChair, TrySeedFromPositions, NoteSeedRefusal.
        private const float ApproachPinDistanceCeiling = SkiCatalog.FixedGrip.ApproachPinCeilingM;

        // Reconnect full passes can run in the frame gap where vanilla has deleted the old chairs but has not yet respawned replacements
        // (zero chairs matched, silent pass). Keep the pass armed until chairs appear or the retry window closes.
        private const int FullPassRetryFrames = 30;

        // The prefab catalog resolves carriers (CarrierGripTops, carrier -> bounds.max.y) and the lift lines.
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private LiftRespaceSystem m_Respace;   // the spacing WARN waits for the load's re-space (LiftRespaceSystem.Settling)

        private EntityQuery m_UpdatedChairQuery; // chairs changed this frame (creation + reposition)
        private EntityQuery m_AllChairQuery;     // every live chair (load pass, watchdog, moving mode)
        private EntityQuery m_TempChairQuery;    // tool-preview chairs (pinned silently)
        private EntityQuery m_LaneQuery;         // moving mode: every live net lane (cache harvest)
        private EntityQuery m_StationQuery;      // moving mode: every live building (station scan)

        private Game.Rendering.RenderingSystem m_RenderingSystem;
        private readonly LiftLoopCache m_LoopCache = new LiftLoopCache();
        private bool m_LoopCacheDirty = true;
        // Once-per-load cost lines (silence impossible, spam impossible).
        private bool m_LaneScanLogged;
        private bool m_BoundsCostLogged;
        private long m_BoundsCostTicks, m_MoverCostTicks;
        private int m_BoundsCostPasses, m_MoverCostPasses;
        private const int MoverCostPassesToLog = 600;   // ~10 s of moving frames at 60 fps
        private int m_RebuildCooldown;
        private int m_EmptyRosterRetries;
        // The render clock in seconds: each loop's phase is its speed x this clock.
        private double m_LastMoveTimeS = -1.0;     // seconds. -1 forces the first mover pass
        // Per load: lift types whose spacing WARN fired (once per type), station pairs whose up lane was logged (once per loop), the last
        // mixed-loop WARN signature, the carriers riding a loop of another type (dump).
        private readonly HashSet<int> m_SpacingWarned = new HashSet<int>();
        private readonly HashSet<long> m_UpLaneLogged = new HashSet<long>();
        private string m_MixedLoopSignature;
        private int m_DiagTypeMismatch;
        private int m_DiagMixedLoops;
        private int m_DiagShuttleCarriers;
        private bool m_MovingAliveLogged;          // one-time "[moving] pass alive" per load
        private bool m_LoopWarnLogged;             // one-time unclosed-chain warning per load
        private int m_StaticFallbackChairs;        // chairs static-pinned by the last rebuild
        private bool m_LastBuildHadLanes;          // last rebuild found chairlift cable lanes
        private string m_LastBuildSignature;       // count fingerprint, which gates the rebuild log

        // Developer-tab diagnostics: plain fields that the dev tab reads at 10 Hz (ChairPinSystem.Debug.cs). The code writes them only
        // where the work already happens. The mover itself never reads them. All are transient and reset per load.
        private int m_DiagUpdateCalls;             // OnUpdate entries this load
        private long m_DiagLastUpdateFrame = -1;   // RenderingSystem.frameIndex at the last entry
        private string m_DiagLastExit = "never ran"; // which branch the last OnUpdate took. null = the moving pass ran
        /// <summary>The last-exit text for the dev tab / dump. The per-frame moving pass stores null and leaves the numbers in the
        /// m_DiagLast* counters. The code formats the string only here, when read.</summary>
        private string LastExitText()
        {
            if (m_DiagLastExit != null)
                return m_DiagLastExit;
            return m_DiagLastRiding == 0
                ? "moving: empty roster (no closed loop has chairs)"
                : $"moving: {m_DiagLastMoved} moved / {m_DiagLastInPlace} in place / {m_DiagLastMissing} missing of {m_DiagLastRiding}{m_HeldExitSuffix}";
        }
        private string m_LastError;                // message + stack of the tripping exception
        private int m_DiagProbeUpdatedChairs;      // chairs matched by the change probe, last pass
        private double m_DiagLastTimeS;            // derived clock, last mover pass (seconds)
        private int m_DiagLastMoved, m_DiagLastInPlace, m_DiagLastMissing, m_DiagLastRiding;
        private int m_DiagPassesWithMoves;         // mover passes that wrote ≥1 Transform
        private int m_DiagPausedSkips;             // mover passes skipped (phase unchanged)
        private int m_DiagRebuilds;                // loop-cache rebuilds this load
        private long m_DiagLastRebuildFrame = -1;
        private int m_DiagLanesMatched;            // lanes owned by the chairlift net, HV
        private int m_DiagStations;                // station buildings found
        private int m_DiagChairsMatched;           // chair-prefab entities found by the rebuild
        private int m_DiagEnrolled;                // InterpolatedTransform enrollments, last rebuild
        // The rebuild's newly enrolled riders (chairs and grips): always bounds-tagged, in the one batched call
        private readonly List<Entity> m_RebuildFresh = new List<Entity>();
        private readonly List<string> m_DiagStationLines = new List<string>(); // per-station census, last rebuild

        // The bullwheel centers are SkiCatalog.Stations[*].WheelLocal (base (0, 3.55, 0.2), top (0, 3.75, 0)). BuildLoopCache reads them
        // through the catalog's StationDefs view. Provenance: assets/blender/lift_terminal.py: build_terminal_pali (drive): wheel_x,
        // wheel_z = 0.2, 3.5 "bullwheel centre - loading height (INVARIANT)". build_return_simple (return): wheel_z = 3.7 at the origin.
        // The rope over the wheel is wheel_z + 0.05. The wheel radius 1.8 = half the 3.6 m rope gauge. Authoring frame (+X travel, Y
        // lateral, Z up) -> prefab-local (X lateral, Y up, Z travel) (cs2_asset.py rotate-then-bake). So authoring (x, y, z) lands at (-y,
        // z, x) in the game frame. The game negates FBX x on import. The wheel centers here have y = 0, so they do not move. A new terminal
        // generation adds a StationDef. A non-finite WheelLocal falls back to the plain terminal semicircle
        // (LiftLoopCache.AppendTerminalTurn).

        // Observability: silence must be impossible. Every way this system can fail or idle has a distinct, unmissable log signature:
        //   * first update pass that matches chairs: one-time "[update] pass alive" line
        //   * update event with zero prefab matches: one-time diagnostic line
        //   * exception: "!!!" error with stack, once per load. The system disables for the current load only. It keeps the prefab
        //     table. OnGameLoadingComplete re-arms.
        //   * watchdog: every WatchdogIntervalFrames frames, a full idempotent pass. If it pins anything the event path missed, that is
        //     a WARNING with counts.
        private bool m_FullPassPending;    // set on load or by RequestFullPass, consumed next update
        private int m_FullPassRetries;     // frames a non-load pass stays armed while zero chairs match
        private string m_PendingPassLabel = "load pass"; // log label of the pending full pass
        private bool m_Disabled;           // tripped by the catch; re-armed per load
        private ErrorLatch m_Error;        // one error with stack per load
        private bool m_UpdateAliveLogged;  // one-time "[update] pass alive"
        private bool m_ZeroMatchLogged;    // one-time zero-prefab-match diagnostic
        private int m_WatchdogCountdown = WatchdogIntervalFrames;
        private const int WatchdogIntervalFrames = 4096; // ~68 s of frames at 60 fps

        // All transient (cleared per load, never saved). The pair key is the two stations ordered by (Index, Version), the tram's idiom
        // (TramShuttleSystem m_RunsByPair). A loop's own order is geometry and is kept for the logs.
        /// <summary>Render frames between two hold polls (= TramShuttleSystem.PowerPollFrames).</summary>
        internal const int HoldPollFrames = 64;
        /// <summary>The census window before the "not armed" WARN (= TramShuttleSystem.CensusGateFrames).</summary>
        private const int HoldCensusGateFrames = 120;

        private sealed class LoopHold
        {
            public Entity Base, Top;                       // the loop's stations, geometry order (logs, dump)
            public bool Held;
            public bool ForPower;                          // held for no power (else closed): the resume line's reason
            public bool Idle;                              // Closed only as idle (night, or no open trail at its top): the hold line's reason
            public double FrozenTimeS;                     // the render clock the held chairs stand at (TimeS, seconds)
            public double HeldSinceS;                      // the clock of the hold's entry (the resume line's "after N s held")
            public LiftPower Power = LiftPower.Unknown;    // the last power read for this pair (Unknown = not read)
            public bool PoseDirty;                         // write the frozen pose on the next move pass
            public bool TagBounds;                         // one Updated per chair after that write (bounds refresh)
            public bool Swayed;                            // the job wrote a swinging held pose: a stop of the swing rewrites the plain pose
            public bool RowKnown;                          // a census row of this pair at the last poll
            public LiftCensus.State RowState;
            public Entity RowBase;                         // that row's Base (the Base-ROLE station: the one read)
            public bool Seen;                              // in the cache at the last poll
        }

        private struct HoldRow
        {
            public LiftCensus.State State;
            public Entity Base;
        }

        private readonly Dictionary<(Entity, Entity), LoopHold> m_Holds = new Dictionary<(Entity, Entity), LoopHold>();
        private readonly List<LoopHold> m_HoldByLoop = new List<LoopHold>();   // aligned with m_LoopCache.m_Loops (set per poll)
        private readonly Dictionary<(Entity, Entity), HoldRow> m_HoldRows = new Dictionary<(Entity, Entity), HoldRow>();
        private readonly List<LiftCensus.Row> m_HoldRowScratch = new List<LiftCensus.Row>();
        private readonly List<(Entity, Entity)> m_HoldDropScratch = new List<(Entity, Entity)>();
        // BuildLoopCache's record (record only): pairs whose offsets the last rebuild did not carry. true = seeded from where the chairs
        // stood, false = the entity-index grid.
        private readonly Dictionary<(Entity, Entity), bool> m_RebuildUncarried = new Dictionary<(Entity, Entity), bool>();
        private readonly HashSet<(Entity, Entity)> m_HoldFailOpenLogged = new HashSet<(Entity, Entity)>();   // per load
        // the [state] lines (slot 0 to held, 1 to running, 2 re-frozen)
        private readonly FoldedLog m_HoldLog = new FoldedLog("ChairPinSystem [state] ", "change(s)", 10f,
            w => HoldInv($"{w.Sum(0):F0} to held, {w.Sum(1):F0} to running") + (w.Sum(2) > 0.0 ? HoldInv($", {w.Sum(2):F0} re-frozen") : string.Empty));
        private LiftCensusSystem m_HoldCensus;                       // resolved lazily (GetExistingSystemManaged, never created)
        private int m_HoldRowsRevision = int.MinValue;
        private uint m_HoldPollFrame = uint.MaxValue;
        private int m_HoldCensusWait;
        private bool m_HoldInGame, m_HoldInEditor;                   // set per Game / Editor load, cleared at every preload
        private bool m_HoldArmLogged, m_HoldCensusWarned, m_HoldEditorLogged;
        private int m_HeldLoopCount, m_HeldChairCount;               // as of the last poll
        private int m_HeldChairsForPower;                            // of m_HeldChairCount, held for no power (rest: closed)
        private string m_HeldExitSuffix = string.Empty;              // "; n held (no power)" for m_DiagLastExit. "" at 0 held
        private int m_DiagHoldPolls, m_DiagHoldPowerReads, m_DiagHoldChanges, m_DiagHeldWrites, m_DiagHoldDropped;
        private double m_DiagHoldPollMs;
        private string m_HoldLastChange = "-";

        // The watchdog counts sim frames (PerfScaleRules.SimFramesAdvanced): about 68 s at 1x at any frame rate. Paused, it neither
        // rebuilds nor piles up a rebuild for the first frame after the unpause. Edits made while paused still mark the cache dirty
        // through the probes.
        private Game.Simulation.SimulationSystem m_WatchdogSim;
        private uint m_WatchdogSimFrame;

        private bool WatchdogDue()
        {
            m_WatchdogCountdown -= (int)PerfScaleRules.SimFramesAdvanced(m_WatchdogSim.frameIndex, ref m_WatchdogSimFrame);
            return m_WatchdogCountdown <= 0;
        }

        // The bounds tags (Updated) and the mover enrollments (InterpolatedTransform) go through ModificationBarrier4B. It plays back
        // at the end of this Modification4B (SystemOrder.cs:83, :91): the same frame, before Modification5's UpdateCollect / SearchSystem and
        // PreCulling, the tags' readers. The 4B systems between this one and the barrier do not read chairs: vanilla SecondaryObjectSystem and
        // SecondaryLaneSystem need SubObject / SubLane (chairs have neither), and our TramShuttle / PlacedSign / TowerNumberTile queries keep
        // their own prefabs. The mover job writes Transform only; a managed write that finds no InterpolatedTransform yet skips it, and the
        // render copy (ObjectInterpolateSystem) refreshes it from Transform the same frame. The barrier's playback still waits for the jobs
        // in flight then; this system no longer stalls on them in the middle of its pass.
        private ModificationBarrier4B m_TagBarrier;
        private EntityCommandBuffer m_TagBuffer;
        private bool m_TagBufferMade;   // reset at the top of every update: a buffer lives for one Modification4B only

        /// <summary>This update's ModificationBarrier4B buffer, made at its first use. Only OnUpdateBody's flow calls it.</summary>
        private EntityCommandBuffer TagBuffer()
        {
            if (!m_TagBufferMade)
            {
                m_TagBuffer = m_TagBarrier.CreateCommandBuffer();
                m_TagBufferMade = true;
            }
            return m_TagBuffer;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_WatchdogSim = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();
            m_TagBarrier = World.GetOrCreateSystemManaged<ModificationBarrier4B>();
            // The prefab catalog (disabled system, load hooks only). Creating it here is safe whatever Mod.cs's order.
            // UpdateSystem.cs:158-160 uses GetOrCreateSystemManaged too.
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Respace = World.GetOrCreateSystemManaged<LiftRespaceSystem>();

            // Any{Created, Updated} (the vanilla EBGS idiom) instead of All{Updated}: chairs spawned from the prefab archetype carry both
            // tags. Any{} also catches any hypothetical Created-without-Updated path at no cost. No Secondary term (chairs never carry it,
            // see the EngineNotes/ChairPinSystem.md). Game.Objects.Static is the chunk-level narrowing instead. Chairs keep Static:
            // SubObjectSystem strips it only from Relative sub-objects, decompile :2898. Without it, these queries would also match every
            // vehicle and cim on the map. The chair-prefab filter inside the pass loop is the real selector.
            m_UpdatedChairQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Objects.Static>(),
                    ComponentType.ReadOnly<Owner>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadWrite<Transform>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<Created>(),
                    ComponentType.ReadOnly<Updated>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });

            m_AllChairQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Objects.Static>(),
                ComponentType.ReadOnly<Owner>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadWrite<Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            // Tool-preview chairs. The system pins them silently every frame they appear (the tool rebuilds them with fresh Updated tags),
            // so the drag preview shows the same pinned chairs the applied lift will have. This is safe. The tool regenerates Temp
            // sub-objects from scratch every tool tick. Their original-matching (SubObjectSystem's FindOriginalSubObject) runs at 2B before
            // we touch them. Applied lifts spawn real chairs that the normal pass pins.
            m_TempChairQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Objects.Static>(),
                ComponentType.ReadOnly<Owner>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadWrite<Transform>(),
                ComponentType.ReadOnly<Updated>(),
                ComponentType.ReadOnly<Temp>(),
                ComponentType.Exclude<Deleted>());


            // Moving mode: cable-lane harvest and station scan. For the harvest, the Owner filter to the chairlift net happens in the build
            // pass (lanes hang off both edges and nodes of the drawn line). For the station scan, the prefab filter happens in the pass
            // (the prefab catalog's StationDefs, the same station set PowerBridge serves). UtilityLane narrows the query to power/pipe/comm
            // lanes. Without it, the query matches every road/path/parking lane on the map.
            m_LaneQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Net.Lane>(),
                ComponentType.ReadOnly<Game.Net.UtilityLane>(),
                ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<Owner>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            m_StationQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Buildings.Building>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            m_RenderingSystem = World.GetOrCreateSystemManaged<Game.Rendering.RenderingSystem>();
            m_StationTransformRO = GetComponentLookup<Transform>(isReadOnly: true);   // the scoped station read (ChairPinSystem.Harvest.cs)
            MoverOnCreate();   // the Burst mover's lookups, flat arrays and the camera (ChairPinSystem.Mover.cs)

            Mod.Log.Info($"{nameof(ChairPinSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game && mode != GameMode.Editor)
                return;

            // Saved chairs carry no Updated tag, and prefab-side constants may have changed since the save was written. Re-pin everything
            // once per load. LogPrefabState() writes this system's per-load prefab lines at the end of this method, after the re-arm, so a
            // throw there cannot skip it.
            m_FullPassPending = true;
            m_PendingPassLabel = "load pass";

            // Re-arm per load. A tripped error does not kill the whole app run, and the one-time diagnostics fire again for each load.
            m_Disabled = false;
            m_UpdateAliveLogged = false;
            m_ZeroMatchLogged = false;
            m_WatchdogCountdown = WatchdogIntervalFrames;

            // Moving mode: the loop cache is world-state, rebuilt per load. The phase itself needs no reseeding (RenderingSystem resnaps
            // its clock to the serialized SimulationSystem.frameIndex). The loops of the previous session carry that session's chair
            // entities and offsets. Clear them so no reader sees them between this load and the first rebuild. LoopGeneration moves so that
            // generation-keyed readers (hub stats) drop what they derived from them. The HV-lane prefab cache is hygiene.
            MoverReset();      // the last job completed, flat arrays dirty, cost window and lane-harvest diagnostics reset
            m_LoopCache.Clear();
            LoopGeneration++;
            m_LoopFingerprint = 0;
            ResetRideView();   // The rider revision (ChairPinSystem.Riders.cs)
            ResetSeams();
            CableLanePrefabs.Clear();
            m_LoopCacheDirty = true;
            m_RebuildCooldown = 0;
            m_EmptyRosterRetries = 0;
            m_LastMoveTimeS = -1.0;
            m_SpacingWarned.Clear();       // per-load WARN / log latches
            m_UpLaneLogged.Clear();
            m_MixedLoopSignature = null;
            m_DiagTypeMismatch = m_DiagMixedLoops = m_DiagShuttleCarriers = 0;
            m_MovingAliveLogged = false;
            m_LoopWarnLogged = false;
            m_LaneScanLogged = false;
            m_BoundsCostLogged = false;
            m_BoundsCostTicks = 0;
            m_BoundsCostPasses = 0;
            m_MoverCostTicks = 0;
            m_MoverCostPasses = 0;
            m_LastBuildHadLanes = true;  // assume lanes until the first rebuild proves otherwise
            m_LastBuildSignature = null; // first rebuild per load always logs

            // Developer-tab counters are per load.
            m_DiagUpdateCalls = 0;
            m_DiagLastUpdateFrame = -1;
            m_DiagLastExit = "load complete, no update yet";
            m_LastError = null;
            m_DiagProbeUpdatedChairs = 0;
            m_DiagLastTimeS = 0.0;
            m_DiagLastMoved = m_DiagLastInPlace = m_DiagLastMissing = m_DiagLastRiding = 0;
            m_DiagPassesWithMoves = 0;
            m_DiagPausedSkips = 0;
            m_DiagRebuilds = 0;
            m_DiagLastRebuildFrame = -1;
            m_DiagLanesMatched = m_DiagStations = m_DiagChairsMatched = m_DiagEnrolled = 0;

            // the immediate-rebuild latch and its counters are per load.
            m_ImmediateRebuild = false;
            m_ImmediateWhy = "-";
            m_DiagImmediateRequests = m_DiagImmediateRebuilds = 0;
            m_DiagSeededLoops = m_DiagSeededChairs = m_DiagGridLoops = m_DiagEvenLoops = 0;
            m_SeedLoadPass = true;   // the refusal line of the first rebuild says "expected"

            // The hold is transient: every pair re-derives at this load's first rebuild (its poll reads the saved ElectricityConsumer through the
            // census). The fold was flushed in OnGamePreload.
            m_Holds.Clear();
            m_HoldByLoop.Clear();
            m_HoldRows.Clear();
            m_RebuildUncarried.Clear();
            m_HoldFailOpenLogged.Clear();
            m_HoldLog.Reset();
            m_HoldRowsRevision = int.MinValue;
            m_HoldPollFrame = uint.MaxValue;
            m_HoldCensusWait = 0;
            m_HoldInGame = mode == GameMode.Game;     // the census arms in game mode only
            m_HoldInEditor = mode == GameMode.Editor;
            m_HoldArmLogged = m_HoldCensusWarned = m_HoldEditorLogged = false;
            m_HeldLoopCount = m_HeldChairCount = m_HeldChairsForPower = 0;
            m_HeldExitSuffix = string.Empty;
            m_DiagHoldPolls = m_DiagHoldPowerReads = m_DiagHoldChanges = m_DiagHeldWrites = m_DiagHoldDropped = 0;
            m_DiagHoldPollMs = 0.0;
            m_HoldLastChange = "-";

            LogPrefabState();
        }

        /// <summary>A load (or leaving to the menu) writes the folded "[state]" lines of the city being left. It never throws.
        /// GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (Game/GameSystemBase.cs:85-96), the census's precedent
        /// (LiftCensusSystem.OnGamePreload).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            MoverCompleteJob();   // never leave the mover job running into a load (it never throws)
            try
            {
                m_HoldLog.Flush();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"{nameof(ChairPinSystem)}: folded [state] lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
            // The city is being left: nothing is held any more. OnGameLoadingComplete sets the mode again for a Game / Editor load. A
            // MainMenu load leaves both false (no gate, no hold line, no census WARN in the menu, where the census is not armed:
            // LiftCensusSystem.OnGameLoadingComplete).
            m_HoldInGame = m_HoldInEditor = false;
            m_Holds.Clear();
            m_HoldByLoop.Clear();
            m_HeldLoopCount = m_HeldChairCount = m_HeldChairsForPower = 0;
            m_HeldExitSuffix = string.Empty;
        }

        /// <summary>Quit to desktop raises no OnGamePreload, but the world's systems are destroyed while the logger still lives
        /// (LogWindow.cs engine notes). The folded "[state]" lines are written here. Teardown never throws.</summary>
        protected override void OnDestroy()
        {
            try
            {
                m_HoldLog.Flush();
            }
            catch (Exception)
            {
                // nothing left to report to
            }
            MoverDispose();   // completes the mover job, frees the persistent flat arrays (never throws)
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ChairPinSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            m_DiagUpdateCalls++;
            m_DiagLastUpdateFrame = m_RenderingSystem.frameIndex;
            m_TagBufferMade = false;
            try
            {
                // The code completes last frame's mover job before anything below reads or writes the flat arrays or a chair's Transform on
                // the main thread (ChairPinSystem.Mover.cs). Its result counts become the "last pass" numbers.
                MoverCompleteJob();

                // The end of a "[state]" burst is written at most 10 s after the last line, whatever path this update takes (the census's
                // precedent). Per frame: one int compare while nothing is folded.
                m_HoldLog.Tick();

                // The catalog's views, validated by the first catalog call of the frame. Before the first game / editor load both are empty: the
                // startup main menu exits here.
                if (m_Disabled || m_PrefabCatalog.CarrierGripTops.Count == 0)
                {
                    // Either an error tripped the system this load, or the chair prefab is missing. Both were logged already.
                    m_DiagLastExit = m_Disabled ? "disabled by exception" : "no chair prefab resolved";
                    return;
                }

                if (MovingChairs && m_PrefabCatalog.LiftLinePrefabSet.Count > 0)
                {
                    UpdateMovingChairs();
                    return;
                }
                // (The chairlift net prefab is unresolved. The static flow below still pins.)
                m_DiagLastExit = MovingChairs
                    ? "static flow (chairlift net prefab unresolved)"
                    : "static flow (moving mode off)";

                if (m_FullPassPending)
                {
                    // A reconnect-requested pass can land in the deletion gap (old chairs gone, replacements not yet spawned). Stay armed
                    // until chairs appear or the retry window closes. The retry does not re-scan the map every armed frame. It waits for
                    // the cheap change probe to see a chair spawn, then runs. The final window frame scans regardless as a belt. The load
                    // pass keeps consume-immediately semantics (it must log its summary exactly once, even on lift-free maps).
                    bool isLoadPass = m_PendingPassLabel == "load pass";
                    bool lastAttempt = --m_FullPassRetries <= 0;
                    bool chairsAppeared = !m_UpdatedChairQuery.IsEmptyIgnoreFilter &&
                                          CountMatchingChairs(m_UpdatedChairQuery) > 0;
                    if (isLoadPass || chairsAppeared || lastAttempt)
                    {
                        int processed = PinChairs(m_AllChairQuery, 0f, tagUpdated: true,
                            logLabel: m_PendingPassLabel, out _);
                        if (processed > 0 || isLoadPass || lastAttempt)
                        {
                            m_FullPassPending = false;
                            if (processed == 0 && !isLoadPass)
                                Mod.Log.Info($"{nameof(ChairPinSystem)} [{m_PendingPassLabel}]: no chairs " +
                                             "appeared within the retry window — nothing to re-pin");
                        }
                    }
                }
                else if (!m_UpdatedChairQuery.IsEmptyIgnoreFilter)
                {
                    // Chairs created/re-seated this frame already carry Updated. Culling and the search tree handle the write downstream of
                    // this phase without help.
                    int processed = PinChairs(m_UpdatedChairQuery, 0f, tagUpdated: false,
                        logLabel: "update", out _);

                    // Prove the event path is alive the first time it matches, and expose the otherwise silent zero-prefab-match case.
                    if (processed > 0 && !m_UpdateAliveLogged)
                    {
                        m_UpdateAliveLogged = true;
                        Mod.Log.Info($"{nameof(ChairPinSystem)} [update] pass alive — " +
                                     $"first event pass matched {processed} chair(s) this load");
                    }
                    else if (processed == 0 && !m_ZeroMatchLogged)
                    {
                        m_ZeroMatchLogged = true;
                        Mod.Log.Info($"{nameof(ChairPinSystem)} [update] diagnostic: change event fired but " +
                                     $"0 of {m_UpdatedChairQuery.CalculateEntityCount()} updated owned " +
                                     "object(s) matched a chair prefab (logged once per load)");
                    }
                }

                // Pin tool-preview chairs every frame they exist, silently, so the drag preview shows exactly what the applied lift will look like.
                if (!m_TempChairQuery.IsEmptyIgnoreFilter)
                    PinChairs(m_TempChairQuery, 0f, tagUpdated: false, logLabel: null, out _);

                // Watchdog, silence-proofing of last resort: a full idempotent pass on a slow cadence. The event path missed anything it
                // pins, so self-heal and say so loudly. In steady state it pins nothing and logs nothing.
                if (WatchdogDue())
                {
                    m_WatchdogCountdown = WatchdogIntervalFrames;
                    int processed = PinChairs(m_AllChairQuery, 0f, tagUpdated: true,
                        logLabel: null, out int pinnedByWatchdog);
                    if (pinnedByWatchdog > 0)
                    {
                        Mod.Log.Warn($"{nameof(ChairPinSystem)} [watchdog]: pinned {pinnedByWatchdog} of " +
                                     $"{processed} chair(s) that the change-event pass missed — " +
                                     "self-healed, but please report this log line");
                    }
                }
            }
            catch (Exception e)
            {
                // Never throw into the game loop. Log the error unmissably, with the full stack, once per load. The prefab table is kept so
                // the next load re-arms automatically.
                m_Disabled = true;
                m_LastError = e.ToString();
                m_DiagLastExit = "exception (see Last error)";
                m_Error.Fail(nameof(ChairPinSystem), " — chair pinning disabled until the next game load. Please report this stack", e);
            }
        }

        // Core pass: collect matching chairs from the query and pin each onto its cable lane. It runs on the main thread with
        // EntityManager. Chair counts are tiny (a 1 km lift is ~250 chairs) and passes are event-driven, so a Burst job would be complexity
        // without a measurable win. Chunk iteration keeps the prefab filter cheap on the full pass, where the query also matches every
        // other Static object on the map.
        /// <summary>Runs one pinning pass. Returns the number of prefab-matched chairs processed. <paramref name="pinnedCount"/> reports
        /// how many were actually moved.</summary>
        private int PinChairs(EntityQuery query, float advanceDistance, bool tagUpdated,
            string logLabel, out int pinnedCount)
        {
            int pinned = 0, alreadyPinned = 0, skippedNoLane = 0, skippedFar = 0;
            int processed;

            // The carrier view is fetched once before the chunk loop, with the carrier -> type view (also once). Shuttle carriers (the
            // tram's) are never pinned, and each carrier's approach ceiling is its type's.
            IReadOnlyDictionary<Entity, float> drops = m_PrefabCatalog.CarrierDrops;
            IReadOnlyDictionary<Entity, LiftTypeDef> carrierTypes = m_PrefabCatalog.CarrierTypes;
            GripIndexClear();   // the grip pairing index is per pass (ChairPinSystem.Grips.cs)
            var chairs = new NativeList<Entity>(64, Allocator.Temp);
            var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (IsPinnable(drops, carrierTypes, prefabRefs[i].m_Prefab))
                            chairs.Add(entities[i]);
                    }
                }

                processed = chairs.Length;
                for (int i = 0; i < chairs.Length; i++)
                {
                    var chair = chairs[i];
                    // Use TryGetValue, never the indexer. It is always true here: the same view filtered above.
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(chair).m_Prefab;
                    if (!drops.TryGetValue(prefab, out float drop))
                        continue;
                    carrierTypes.TryGetValue(prefab, out LiftTypeDef pinDef);
                    switch (TryPinChair(chair, drop, CeilingOf(carrierTypes, prefab), advanceDistance, tagUpdated, pinDef))
                    {
                        case PinResult.Pinned: pinned++; break;
                        case PinResult.AlreadyPinned: alreadyPinned++; break;
                        case PinResult.NoCableLane: skippedNoLane++; break;
                        case PinResult.LaneTooFar: skippedFar++; break;
                    }
                }
            }
            finally
            {
                chunks.Dispose();
                chairs.Dispose();
            }

            // One-line verifiable summary (mod log). The system always emits it on load. On changes, it emits it only when chairs were
            // actually touched. Moving mode stays silent.
            if (logLabel != null && (pinned + alreadyPinned + skippedNoLane + skippedFar > 0 || logLabel == "load pass"))
            {
                Mod.Log.Info(
                    $"{nameof(ChairPinSystem)} [{logLabel}]: {pinned} chair(s) pinned to cable lanes, " +
                    $"{alreadyPinned} already in place, {skippedNoLane} left untouched (no cable sublane), " +
                    $"{skippedFar} left at spawn placement (cable too far — station approach)");
            }

            pinnedCount = pinned;
            return processed;
        }

        private enum PinResult
        {
            Pinned,
            AlreadyPinned,
            NoCableLane,
            LaneTooFar
        }

        /// <summary>A carrier prefab this system pins or moves. It is in the CarrierGripTops view (usable bounds) and not of a Shuttle lift
        /// type (a tram cabin keeps its hosted pose).</summary>
        private static bool IsPinnable(IReadOnlyDictionary<Entity, float> grips, IReadOnlyDictionary<Entity, LiftTypeDef> types,
            Entity prefab)
        {
            if (!grips.ContainsKey(prefab))
                return false;
            return !(types.TryGetValue(prefab, out LiftTypeDef def) && def != null && def.Mover == MoverKind.Shuttle);
        }

        /// <summary>The carrier's approach-pin ceiling, its type's ApproachPinCeilingM = max(4.0, HangM + 1.5). It is the fixed-grip 4.0
        /// when the type is unknown.</summary>
        private static float CeilingOf(IReadOnlyDictionary<Entity, LiftTypeDef> types, Entity prefab)
        {
            return types.TryGetValue(prefab, out LiftTypeDef def) && def != null && def.ApproachPinCeilingM > 0f
                ? def.ApproachPinCeilingM
                : ApproachPinDistanceCeiling;
        }

        /// <summary>A loop's approach-pin ceiling (its type's, or fixed-grip 4.0 when the loop has no single type).</summary>
        private static float CeilingOf(LiftLoopCache.Loop loop)
        {
            LiftTypeDef def = SkiCatalog.LiftByIndex(loop.m_TypeIndex);
            return def != null && def.ApproachPinCeilingM > 0f ? def.ApproachPinCeilingM : ApproachPinDistanceCeiling;
        }

        /// <summary><paramref name="def"/> = the carrier's lift type (null = unknown): a split type also pins the chair's grip (PinGripOf).</summary>
        private PinResult TryPinChair(Entity chair, float drop, float approachCeiling, float advanceDistance, bool tagUpdated, LiftTypeDef def)
        {
            // Owner must be a live edge carrying sublanes. For anything else (mid-demolition, station oddities), leave the chair exactly as
            // vanilla placed it.
            Entity owner = EntityManager.GetComponentData<Owner>(chair).m_Owner;
            if (owner == Entity.Null || !EntityManager.Exists(owner))
                return PinResult.NoCableLane;
            // The carrier grip: a carrier left where vanilla placed it (the returns below) gets its grip assembled on it
            // (ParkGripOnBody). It never gets a grip at its own spawn under a body that stands elsewhere.
            if (!EntityManager.TryGetBuffer(owner, isReadOnly: true, out DynamicBuffer<Game.Net.SubLane> subLanes))
            {
                ParkGripOnBody(chair, def, tagUpdated);
                return PinResult.NoCableLane;
            }

            var transform = EntityManager.GetComponentData<Transform>(chair);

            // Side guard: hanging cable lanes are straight XZ chords (LaneSystem rebuilds b/c as lerp(a,d) for hanging lanes). So on a
            // curved span whose sagitta exceeds half the cable gauge (1.8 m), the 3D-nearest lane can be the opposite side's chord.
            // Nearest-distance alone would merge both rows onto one rope. Resolve side by sign against the owner edge curve. A candidate
            // whose lateral sign disagrees with the chair's is never a valid pin target. For degenerate signs (point ~on the edge curve),
            // use distance instead.
            float chairSide = 0f;
            bool hasEdgeCurve = EntityManager.TryGetComponent<Curve>(owner, out var edgeCurve);
            if (hasEdgeCurve)
                chairSide = SideSign(edgeCurve.m_Bezier, transform.m_Position);

            // Nearest same-side HV cable lane = the chair's own-side lane (EngineNotes/ChairPinSystem.md, "How a chair is pinned" 3).
            bool found = false;
            float bestDistance = float.MaxValue;
            float bestT = 0f;
            Curve bestCurve = default;
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!EntityManager.TryGetComponent<Curve>(lane, out var curve) ||
                    !EntityManager.TryGetComponent<PrefabRef>(lane, out var lanePrefabRef) ||
                    !EntityManager.TryGetComponent<UtilityLaneData>(lanePrefabRef.m_Prefab, out var laneData) ||
                    (laneData.m_UtilityTypes & UtilityTypes.HighVoltageLine) == 0)
                    continue;

                if (hasEdgeCurve && chairSide != 0f)
                {
                    float laneSide = SideSign(edgeCurve.m_Bezier,
                        MathUtils.Position(curve.m_Bezier, 0.5f));
                    if (laneSide != 0f && laneSide != chairSide)
                        continue; // wrong-side chord
                }

                float distance = MathUtils.Distance(curve.m_Bezier, transform.m_Position, out float t);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestT = t;
                    bestCurve = curve;
                    found = true;
                }
            }

            if (!found)
            {
                ParkGripOnBody(chair, def, tagUpdated);
                return PinResult.NoCableLane;
            }

            // Is this a station-approach edge, and which end is the station? Detection covers both build orders (see IsStationConnectionNode): an
            // owned node (stations-first) or an unowned node carrying the station's owned stub edge (line-first).
            bool stationAtStart = false, stationAtEnd = false;
            if (EntityManager.TryGetComponent<Game.Net.Edge>(owner, out var edgeTopology))
            {
                stationAtStart = IsStationConnectionNode(edgeTopology.m_Start);
                stationAtEnd = IsStationConnectionNode(edgeTopology.m_End);
            }
            bool isApproach = stationAtStart || stationAtEnd;

            // Plausibility guard: on normal spans, farther than drop+margin means a wrong-side match or degenerate geometry. In that case,
            // leave the chair at spawn placement. On approach edges divergence from the row line is expected (the anchored lane dives into
            // the station), so the ceiling is the wrong-side floor instead (the carrier type's). The mid-span guard does not fire, and
            // there is no pinned/spawn zigzag.
            float distanceCeiling = isApproach ? approachCeiling
                                               : drop + MaxPinDistanceMargin;
            if (bestDistance > distanceCeiling)
            {
                ParkGripOnBody(chair, def, tagUpdated);
                return PinResult.LaneTooFar;
            }

            // Advance along the lane by arc length: t-space advance scaled by the lane's total length is a uniform-speed approximation. The
            // end clamp below also bounds the advance. This code does not loop across edges.
            float pinT = bestT;
            if (advanceDistance > 0f)
                pinT += advanceDistance / math.max(bestCurve.m_Length, 0.01f);

            // End clamps, per side: the station side of the lane curve gets the big clamp so the last chair holds just outside the station
            // face (the anchored lane continues onto the bullwheel stub inside the building). The code decides geometrically which lane end
            // is the station side (nearest curve end to the station node), because lane t-direction versus edge node order is not
            // guaranteed. Tower/normal ends keep the 1 m anchor-stub clamp. The clamps are inert for interior chairs: EvenSpacing never
            // places a chair within a spacing-length of an edge end.
            float clampT0 = EndClampMeters, clampT1 = EndClampMeters;
            if (isApproach)
            {
                float3 curveStart = MathUtils.Position(bestCurve.m_Bezier, 0f);
                float3 curveEnd = MathUtils.Position(bestCurve.m_Bezier, 1f);
                if (stationAtStart &&
                    EntityManager.TryGetComponent<Game.Net.Node>(edgeTopology.m_Start, out var startNode))
                {
                    if (math.distancesq(curveStart, startNode.m_Position) <=
                        math.distancesq(curveEnd, startNode.m_Position))
                        clampT0 = StationEndClampMeters;
                    else
                        clampT1 = StationEndClampMeters;
                }
                if (stationAtEnd &&
                    EntityManager.TryGetComponent<Game.Net.Node>(edgeTopology.m_End, out var endNode))
                {
                    if (math.distancesq(curveEnd, endNode.m_Position) <=
                        math.distancesq(curveStart, endNode.m_Position))
                        clampT1 = StationEndClampMeters;
                    else
                        clampT0 = StationEndClampMeters;
                }
            }
            float laneLength = math.max(bestCurve.m_Length, 0.01f);
            pinT = math.clamp(pinT,
                math.min(clampT0 / laneLength, 0.5f),
                1f - math.min(clampT1 / laneLength, 0.5f));

            float3 lanePoint = MathUtils.Position(bestCurve.m_Bezier, pinT);
            float3 tangent = MathUtils.Tangent(bestCurve.m_Bezier, pinT);

            // Plumb hang: yaw-only rotation from the tangent (GetNodeRotation zeroes tangent.y). The code chooses the sign to preserve the
            // authored facing of this row (up-side vs down-side).
            quaternion newRotation = NetUtils.GetNodeRotation(tangent, transform.m_Rotation);
            float3 newForward = math.mul(newRotation, new float3(0f, 0f, 1f));
            float3 oldForward = math.mul(transform.m_Rotation, new float3(0f, 0f, 1f));
            if (math.dot(newForward.xz, oldForward.xz) < 0f)
                newRotation = NetUtils.GetNodeRotation(-tangent, transform.m_Rotation);

            // Rope point onto the curve: drop the pivot by LiftMoverMath.CarrierDrop (grip top minus the jaw's rope point). No approach
            // blend: chairs ride the rope on every span.
            float3 newPosition = lanePoint;
            newPosition.y -= drop;

            // The carrier grip: a split carrier's grip pitches with the lane at the same rope point and yaw. It has its own
            // idempotence, so a grip spawned after its chair is pinned even when the chair is already in place. The body takes the pose of
            // the SAME CarrierPose.Pose call at zero swing: plumb and still, hung from the pitched grip's pin. The rigid pose above would
            // leave the body's pin off the grip's by |GripPin - GripRope| x sin(pitch) (CP-15: 10 cm on a 30 deg span, and more with the
            // tram's 0.38 m arm). Toggle off or no grip: the rigid pose, unchanged (CP-1). The idempotence below compares this pose as
            // before.
            if (PinGripOf(chair, def, lanePoint, tangent, newRotation, tagUpdated, out float3 splitPosition, out quaternion splitRotation))
            {
                newPosition = splitPosition;
                newRotation = splitRotation;
            }

            // Idempotence short-circuit: the code does not rewrite or re-tag a chair that is already on target (repeat load pass, second
            // event in one frame).
            if (math.distancesq(newPosition, transform.m_Position) < 1e-6f &&
                math.abs(math.dot(newRotation, transform.m_Rotation)) > 0.99999f)
                return PinResult.AlreadyPinned;

            float deltaY = newPosition.y - transform.m_Position.y;
            transform.m_Position = newPosition;
            transform.m_Rotation = newRotation;
            EntityManager.SetComponentData(chair, transform);

            // Keep height-above-ground bookkeeping consistent with the vertical shift.
            if (EntityManager.TryGetComponent<Game.Objects.Elevation>(chair, out var elevation))
            {
                elevation.m_Elevation += deltaY;
                EntityManager.SetComponentData(chair, elevation);
            }

            // Static chairs have no InterpolatedTransform. The code handles it anyway for chairs enrolled as movers.
            if (EntityManager.TryGetComponent<InterpolatedTransform>(chair, out var interpolated))
            {
                interpolated.m_Position = transform.m_Position;
                interpolated.m_Rotation = transform.m_Rotation;
                EntityManager.SetComponentData(chair, interpolated);
            }

            // Load-pass (and moving-mode) chairs carry no Updated tag. Add it so PreCulling and SearchSystem refresh this entity.
            // CleanUpSystem removes it at end of frame.
            if (tagUpdated && !EntityManager.HasComponent<Updated>(chair))
                TagBuffer().AddComponent<Updated>(chair);   // ModificationBarrier4B, this frame (m_TagBarrier)

            return PinResult.Pinned;
        }

        /// <summary>True in game mode when the city holds no lift: no loop, no cable lane at the last rebuild, and a census built this load
        /// with no row. False whenever unsure (Editor, census not armed or not built yet).</summary>
        private bool NoLiftInCity()
        {
            if (!m_HoldInGame || m_LoopCache.m_Loops.Count > 0 || m_LastBuildHadLanes)
                return false;
            if (m_HoldCensus == null)
                m_HoldCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            LiftCensusSystem census = m_HoldCensus;
            return census != null && census.IsArmed && census.Builds > 0 && census.CensusRows.Count == 0;
        }

        // The moving-chairs pass (every Unity frame). Design: EngineNotes/ChairPinSystem.md. Runs only when the chairlift net prefab
        // resolved.
        private void UpdateMovingChairs()
        {
            // Change detection: any created/updated real chair this frame means vanilla touched the fleet (lift edit, respawn after
            // reconnect). In that case, rebuild the cache. Our own bounds-refresh Updated tags can never re-enter here: CleanUpSystem
            // strips tags added at Modification4B at the end of the same frame.
            // A city without a lift skips the probe: no loop, the last rebuild found no cable lane and the census
            // (built this load) holds no lift line. The first lift line moves the census, whose "lift topology" call rebuilds at once.
            // The Editor keeps the probe (no census there).
            m_DiagProbeUpdatedChairs = NoLiftInCity() || m_UpdatedChairQuery.IsEmptyIgnoreFilter
                ? 0
                : CountMatchingChairs(m_UpdatedChairQuery);
            if (m_DiagProbeUpdatedChairs > 0)
            {
                m_LoopCacheDirty = true;
                m_EmptyRosterRetries = 0; // real chair activity re-arms the roster retry
            }

            // Watchdog (silence-proofing of last resort): a slow-cadence forced rebuild that self-heals missed invalidation (e.g. a
            // lane-curve rebuild that never reseated chairs). It fires only when the last rebuild actually saw lift infrastructure. On
            // lift-free maps the mod does zero steady-state work, and the rebuild log is drift-gated besides.
            if (WatchdogDue())
            {
                m_WatchdogCountdown = WatchdogIntervalFrames;
                if (m_LastBuildHadLanes || m_LoopCache.m_Loops.Count > 0)
                    m_LoopCacheDirty = true;
            }

            if (m_RebuildCooldown > 0)
                m_RebuildCooldown--;
            bool rebuilt = false;
            if (m_LoopCacheDirty && (m_RebuildCooldown <= 0 || m_ImmediateRebuild))
            {
                // Debounce guards the reconnect poke storms: at most one rebuild per window. The triggers set the dirty flag again if
                // needed. RequestImmediateRebuild bypasses the window once (lift topology changed / parked chairs re-seated). Then the
                // window restarts as usual.
                if (m_ImmediateRebuild && m_RebuildCooldown > 0)
                    m_DiagImmediateRebuilds++;
                m_ImmediateRebuild = false;
                m_RebuildCooldown = RebuildCooldownFrames;
                long rebuild0 = System.Diagnostics.Stopwatch.GetTimestamp();
                BuildLoopCache();
                NoteRideView();   // RiderRebuilds moves only when the ride view changed (a watchdog pass with nothing to repair moves nothing)
                m_DiagLastRebuildMs = SkiFrameCost.Ms(rebuild0);   // the rebuild and its ride-view hash
                SkiPerfMeter.Pass(PerfPass.ChairRebuild, m_DiagLastRebuildMs);
                ulong fingerprint = LoopFingerprint();
                if (fingerprint != m_LoopFingerprint)
                {
                    m_LoopFingerprint = fingerprint;
                    LoopGeneration++;
                }
                rebuilt = true;
            }

            // Tool-preview chairs keep static pinning so the drag preview matches the applied lift (Temp chairs are never in the moving roster).
            if (!m_TempChairQuery.IsEmptyIgnoreFilter)
                PinChairs(m_TempChairQuery, 0f, tagUpdated: false, logLabel: null, out _);

            // The derived clock: frozen on pause (RenderingSystem holds frameIndex/frameTime when selectedSpeed ~ 0), smooth at any sim
            // speed, save-continuous. Double is mandatory: frameIndex reaches 1e7+ in mature saves and float32 would quantize speed * time
            // at meter scale. The clock is in seconds and each loop's phase is its own speed x this clock (PhaseOf). The pause test
            // compares the clock.
            double timeS = TimeS();

            // The power hold per station pair, polled every HoldPollFrames render frames and at each rebuild. A census read, not a pure
            // one: ReadLiftPower updates the flicker-guard state, may write a Lift [power] line; it reads the census power prefetch (LiftPowerReadBurst),
            // a sync point only for a station the prefetch has not read yet. A transition re-bases or freezes the loop's offsets.
            bool holdChanged = PollHolds(timeS, rebuilt);

            // A hold change is never skipped (it can only happen while paused through a rebuild, which passes anyway). Nor is new snow under a
            // T-bar's riders.
            if (timeS == m_LastMoveTimeS && !rebuilt && !holdChanged && !TBarSnowMoved())
            {
                // paused. The derived positions are identical. Write nothing.
                m_DiagPausedSkips++;
                m_DiagLastExit = "moving: phase unchanged (paused)";
                return;
            }
            // The render-clock advance of this pass (sim speed and fps both in it) sizes a far loop's stride. A value <= 0 (the first pass
            // of a load, a clock step back) means stride 1 for every loop.
            double passDtS = m_LastMoveTimeS >= 0.0 ? timeS - m_LastMoveTimeS : 0.0;
            m_LastMoveTimeS = timeS;
            m_DiagLastTimeS = timeS;

            // Before the move pass: a cabin and its guests cross a mid station in the same frame
            SeamStep(timeS, passDtS);

            // The move pass, the far-loop pace and the bounds refresh live in ChairPinSystem.Mover.cs (RunMovePass): a Burst job writes the
            // running loops' Transforms on worker threads.
            RunMovePass(timeS, passDtS, rebuilt);
        }

        /// <summary>the loop's chairs that can take an Updated tag now (alive, not Deleted / Updated / Created).</summary>
        private void CollectChairsToTag(LiftLoopCache.Loop loop, NativeList<Entity> into)
        {
            for (int i = 0; i < loop.m_Chairs.Count; i++)
            {
                Entity chair = loop.m_Chairs[i];
                if (EntityManager.Exists(chair) &&
                    !EntityManager.HasComponent<Deleted>(chair) &&
                    !EntityManager.HasComponent<Updated>(chair) &&
                    !EntityManager.HasComponent<Created>(chair))
                {
                    into.Add(chair);
                }
            }
        }

        /// <summary>The derived clock in seconds (see EngineNotes/ChairPinSystem.md): (frameIndex + frameTime) / 60 in double.</summary>
        private double TimeS()
        {
            return ((double)m_RenderingSystem.frameIndex + m_RenderingSystem.frameTime) / 60.0;
        }

        /// <summary>A loop's phase in meters: its speed x the clock, one formula for the mover and the restart seeding, so a seeded chair lands
        /// exactly where it stood. For a fixed-grip loop (m_SpeedMps = (double)2.5f) it is the same double product of the same operands as a
        /// single global phase.</summary>
        private static double PhaseOf(LiftLoopCache.Loop loop, double timeS)
        {
            return loop.m_SpeedMps * timeS;
        }

        private enum MoveResult
        {
            Moved,
            InPlace,
            Missing
        }

        private MoveResult MoveChair(Entity chair, float drop, LiftLoopCache.Loop loop, double s)
        {
            if (!EntityManager.Exists(chair) ||
                EntityManager.HasComponent<Deleted>(chair) ||
                !EntityManager.TryGetComponent<Transform>(chair, out var transform))
                return MoveResult.Missing;

            LiftLoopCache.Sample(loop, s, out float3 position, out float3 travelTangent);
            position.y -= drop; // the rope point rides on the cable (LiftMoverMath.CarrierDrop)

            // Travel-facing yaw: GetNodeRotation zeroes tangent.y (plumb hang). Its second argument is only the degenerate-tangent
            // fallback. Facing the travel direction naturally reverses heading on the return side and through the bullwheel arcs. There is
            // no per-side sign logic.
            quaternion rotation = NetUtils.GetNodeRotation(travelTangent, transform.m_Rotation);

            // Idempotence short-circuit (paused frames after a forced pass, arc endpoints).
            if (math.distancesq(position, transform.m_Position) < 1e-6f &&
                math.abs(math.dot(rotation, transform.m_Rotation)) > 0.99999f)
                return MoveResult.InPlace;

            transform.m_Position = position;
            transform.m_Rotation = rotation;
            EntityManager.SetComponentData(chair, transform);

            // Elevation is deliberately not touched. Per-frame delta-accumulation makes m_Elevation wrong by exactly the terrain rise along
            // the lift (it is height-above-ground, serialized into saves). The enrollment-time value stays approximately right. Nothing
            // consumes it for non-OnGround objects (GroundHeightSystem skips them).

            // InterpolatedTransform is deliberately NOT written: vanilla's UpdateStaticAnimations copies Transform into it every rendered
            // frame for NearCamera chairs. That copy IS the render path (see EngineNotes/ChairPinSystem.md).
            return MoveResult.Moved;
        }

        /// <summary>Counts entities in the query whose prefab is a known chair prefab. This is the cheap change-detection probe for moving
        /// mode.</summary>
        private int CountMatchingChairs(EntityQuery query)
        {
            int count = 0;
            IReadOnlyDictionary<Entity, float> grips = m_PrefabCatalog.CarrierGripTops;
            IReadOnlyDictionary<Entity, LiftTypeDef> carrierTypes = m_PrefabCatalog.CarrierTypes;   // Shuttle carriers are filtered out
            var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    for (int i = 0; i < prefabRefs.Length; i++)
                    {
                        if (IsPinnable(grips, carrierTypes, prefabRefs[i].m_Prefab))
                            count++;
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
            return count;
        }

        /// <summary>Collects one rider for the rebuild's batched bounds tag (skips a gone, Created or already-Updated entity).</summary>
        private void AddBoundsTag(ref NativeList<Entity> tags, Entity e)
        {
            if (e == Entity.Null || !EntityManager.Exists(e) || EntityManager.HasComponent<Updated>(e) || EntityManager.HasComponent<Created>(e))
                return;
            tags.Add(e);
        }

        // Loop-cache rebuild: harvest stations + cable lanes, chain into loops, roster the chairs, enroll them for per-frame rendering,
        // assign even loop offsets. Main-thread EntityManager on small counts. It runs only on load / lift edits / watchdog cadence.
        private struct PrevSlot
        {
            public double m_Offset;
            public LiftLoopCache.Loop m_Loop;   // the loop it rode, as that was
        }

        private void BuildLoopCache()
        {
            m_LoopCacheDirty = false;
            WheelBuilds++;   // BullwheelSpinSystem re-reads its wheels (ChairPinSystem.Wheels.cs)
            long rebuildT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_RebuildFresh.Clear();

            // Carry-forward snapshot: identity rebuilds (watchdog self-heal, reconnect no-ops) keep every surviving chair's offset when its
            // loop length is unchanged. Zero jump by construction. Keyed by entity.
            var previousSlots = new Dictionary<Entity, PrevSlot>();
            var previousBounds = new Dictionary<(Entity, Entity), double>();   // a carried loop keeps its bounds clock (no tag at rebuild)
            var previousCounts = new Dictionary<(Entity, Entity), int>();      // the chairs each station pair's loop had (LiftMoverMath.PlanSlots)
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop old = m_LoopCache.m_Loops[l];
                previousBounds[(old.m_BaseStation, old.m_TopStation)] = old.m_Pace.LastBoundsTimeS;
                previousCounts[(old.m_BaseStation, old.m_TopStation)] = old.m_Chairs.Count;
                for (int i = 0; i < old.m_Chairs.Count; i++)
                {
                    previousSlots[old.m_Chairs[i]] = new PrevSlot
                    {
                        m_Offset = old.m_Offsets[i],
                        m_Loop = old,
                    };
                }
            }

            // 1. Station entities: the catalog's StationDefs view is the same station set PowerBridge serves (one source of truth for
            //    what counts as a station). It carries each station's wheel center. The code fetches it once before the chunk loop.
            //    With the census built, its station list is the live set (LiftCensusSystem.CopyStations): no walk over every building of the
            //    city. Without it (the Editor, census off) the city walk. Both list the stations in entity order (one result either way).
            IReadOnlyDictionary<Entity, StationDef> stationDefs = m_PrefabCatalog.StationDefs;
            var stations = new List<Entity>();
            var stationPositions = new List<float3>();
            var stationWheels = new List<float3>();
            var stationRoles = new List<sbyte>();
            m_DiagStationLines.Clear();
            CollectStations(stationDefs);
            for (int s = 0; s < m_StationScratch.Count; s++)
            {
                Entity station = m_StationScratch[s].Entity;
                StationDef stationDef = m_StationScratch[s].Def;
                Transform transform = m_StationScratch[s].Transform;
                stations.Add(station);
                stationPositions.Add(transform.m_Position);
                stationRoles.Add((sbyte)stationDef.Role);

                // Bullwheel center: rope height over the wheel, in station-local space, from the terminal generator's invariant
                // wheel placement (lift_terminal.py: drive wheel_x/z 0.2/3.5, return 0/3.7, rope = wheel + 0.05. Authoring +X =
                // travel maps to prefab +Z). This is the catalog row's WheelLocal. Non-finite = unknown, which gives a plain
                // semicircle.
                float3 wheel = math.all(math.isfinite(stationDef.WheelLocal))
                    ? ObjectUtils.LocalToWorld(transform, stationDef.WheelLocal)
                    : new float3(float.NaN);
                stationWheels.Add(wheel);
                m_DiagStationLines.Add(
                    $"station {stations.Count - 1}: {stationDef.Prefab} {station.Index}:{station.Version} " +
                    $"at ({transform.m_Position.x:F1},{transform.m_Position.y:F1},{transform.m_Position.z:F1}) " +
                    $"wheel {(math.all(math.isfinite(wheel)) ? $"({wheel.x:F1},{wheel.y:F1},{wheel.z:F1})" : "unknown")}");
            }
            m_StationScratch.Clear();

            // 2. HV cable lanes owned by the chairlift net: edges and nodes both carry PrefabRef to the net prefab, so one owner-prefab
            //    check covers both. The UtilityLaneData HV flag skips the LV comm lane (same structural test as the static pin).
            //    Station/tower stub lanes are excluded automatically: their owners are building/object entities with different prefabs. The
            //    catalog's lift-line set is an explicit whitelist, fetched once before the chunk loop. The line -> type view makes a lane
            //    count when its owner's line type moves as a Loop (Shuttle lines, the tram, are not harvested). The lanes come from the
            //    census's line edges and their end nodes (HarvestCableLanes, ChairPinSystem.Harvest.cs), not from every utility lane of the
            //    city. The city-wide scan stays as the fallback while the census is not armed (the Editor).
            List<LiftLoopCache.CableLane> lanes = HarvestCableLanes();
            m_LastBuildHadLanes = lanes.Count > 0;

            // Station ownership map for the loop walk. PathNode owners are entity indices. A station's anchors may be stamped with the
            // station itself or one of its children (sub-objects, sub-net nodes/edges). Collect them all so terminals classify and the walk
            // still stops at shared stations.
            var stationByOwnerIndex = new Dictionary<int, int>();
            for (int i = 0; i < stations.Count; i++)
            {
                Entity station = stations[i];
                stationByOwnerIndex[station.Index] = i;
                if (EntityManager.TryGetBuffer<Game.Objects.SubObject>(station, isReadOnly: true, out var subObjects))
                    for (int k = 0; k < subObjects.Length; k++)
                        stationByOwnerIndex[subObjects[k].m_SubObject.Index] = i;
                if (EntityManager.TryGetBuffer<Game.Net.SubNet>(station, isReadOnly: true, out var subNets))
                    for (int k = 0; k < subNets.Length; k++)
                        stationByOwnerIndex[subNets[k].m_SubNet.Index] = i;
            }
            m_LoopCache.Build(lanes, stations, stationPositions, stationByOwnerIndex, stationWheels, stationRoles);

            // Each loop's speed comes from its lift type. A loop whose lanes span several types moves nothing (no roster below, its chairs
            // static-pin), with one WARN per rebuild signature. The up-lane line is written once per loop per load.
            int mixedLoops = 0;
            System.Text.StringBuilder mixedText = null;
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                LiftTypeDef def = SkiCatalog.LiftByIndex(loop.m_TypeIndex);
                loop.m_SpeedMps = loop.m_NominalMps = def != null && def.Mover == MoverKind.Loop && def.SpeedMps > 0f ? def.SpeedMps : 0.0;
                if (def == null)
                {
                    mixedLoops++;
                    mixedText ??= new System.Text.StringBuilder(64);
                    if (mixedText.Length > 0)
                        mixedText.Append(", ");
                    mixedText.Append(loop.m_BaseStation.Index).Append(':').Append(loop.m_BaseStation.Version).Append(" ↔ ")
                             .Append(loop.m_TopStation.Index).Append(':').Append(loop.m_TopStation.Version);
                }
                long pairKey = PairKey(loop.m_BaseStation, loop.m_TopStation);
                if (m_UpLaneLogged.Add(pairKey))
                {
                    Mod.Log.Info($"{nameof(ChairPinSystem)} [loop] up lane = right looking uphill: base " +
                                 $"{loop.m_BaseStation.Index}:{loop.m_BaseStation.Version} → top {loop.m_TopStation.Index}:" +
                                 $"{loop.m_TopStation.Version} ({(def != null ? def.Id : "mixed lift types")}, {loop.m_Length:F0} m loop; " +
                                 $"{(loop.m_UpLaneDecided ? loop.m_UpLaneSwapped ? "chain order swapped" : "chain order kept" : "chains side by side undecided — order kept")})");
                }
            }
            m_DiagMixedLoops = mixedLoops;
            string mixedSignature = mixedLoops > 0 ? mixedText.ToString() : null;
            if (mixedSignature != null && mixedSignature != m_MixedLoopSignature)
            {
                Mod.Log.Warn($"{nameof(ChairPinSystem)} [moving]: {mixedLoops} loop(s) mix lift types ({mixedSignature}) — " +
                             "not moving: their chairs are static-pinned until the line and its stations are one kind of lift " +
                             "(the census reads them Unfinished, 'mixes lift types')");
            }
            m_MixedLoopSignature = mixedSignature;

            m_DiagRebuilds++;
            m_DiagLastRebuildFrame = m_RenderingSystem.frameIndex;
            m_DiagStations = stations.Count;
            m_DiagLanesMatched = lanes.Count;

            // 3. Roster: every live chair joins its loop (by owner edge) or is static-pinned instead. Riding chairs are enrolled once
            //    with vanilla InterpolatedTransform (+ one Updated so batches/culling re-evaluate).
            m_StaticFallbackChairs = 0;
            int riding = 0, enrolled = 0;

            // The carrier view is fetched once before the chunk loop, with the carrier -> type view (also once). Shuttle carriers (the
            // tram's cabins, hosted on the base station) are neither rostered nor static-pinned (counted for the dump).
            IReadOnlyDictionary<Entity, float> drops = m_PrefabCatalog.CarrierDrops;
            IReadOnlyDictionary<Entity, LiftTypeDef> carrierTypes = m_PrefabCatalog.CarrierTypes;
            int shuttleCarriers = 0, typeMismatch = 0;
            IReadOnlyDictionary<Entity, LiftTypeDef> gripTypes = m_PrefabCatalog.GripTypes;
            GripIndexClear();
            m_DiagGripsPaired = m_DiagGripsUnpaired = m_DiagGripEnrolled = 0;
            var chairs = new NativeList<Entity>(64, Allocator.Temp);
            try
            {
                // The carriers: the sub-objects of the census's lift edges, nodes and stations (LiftCensusSystem.CopyLiftSubObjects), or,
                // without the census, the walk over every static object of the city. Entity order either way.
                CollectCarriers(drops, carrierTypes, chairs, ref shuttleCarriers);

                m_DiagChairsMatched = chairs.Length;
                for (int i = 0; i < chairs.Length; i++)
                {
                    Entity chair = chairs[i];
                    // Use TryGetValue, never the indexer. It is always true here: the same view filtered above.
                    Entity chairPrefab = EntityManager.GetComponentData<PrefabRef>(chair).m_Prefab;
                    if (!drops.TryGetValue(chairPrefab, out float drop))
                        continue;
                    Entity owner = EntityManager.GetComponentData<Owner>(chair).m_Owner;

                    LiftLoopCache.Loop home = null;
                    for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                    {
                        if (m_LoopCache.m_Loops[l].m_MemberOwners.Contains(owner))
                        {
                            home = m_LoopCache.m_Loops[l];
                            break;
                        }
                    }

                    // A loop that mixes lift types gets no roster: its chairs static-pin.
                    if (home != null && home.m_TypeIndex < 0)
                        home = null;

                    if (home == null)
                    {
                        // Unclosed lift (or mid-edit state): static pin.
                        carrierTypes.TryGetValue(chairPrefab, out LiftTypeDef staticDef);
                        TryPinChair(chair, drop, CeilingOf(carrierTypes, chairPrefab), 0f, tagUpdated: true, staticDef);
                        m_StaticFallbackChairs++;
                        continue;
                    }

                    // A carrier of another type than its loop rides anyway (this needs a mixed net to happen, and the dump counts it).
                    if (carrierTypes.TryGetValue(chairPrefab, out LiftTypeDef chairDef) && chairDef != null &&
                        chairDef.Index != home.m_TypeIndex)
                        typeMismatch++;

                    home.m_Chairs.Add(chair);
                    home.m_Drops.Add(drop);
                    riding++;
                    // The carrier grip: its grip (paired by edge, slot and side) rides along, enrolled like the chair.
                    RosterGrip(home, chair, chairDef ?? SkiCatalog.LiftByIndex(home.m_TypeIndex), gripTypes);

                    if (!EntityManager.HasComponent<InterpolatedTransform>(chair))
                    {
                        var transform = EntityManager.GetComponentData<Transform>(chair);
                        TagBuffer().AddComponent(chair, new InterpolatedTransform(transform));   // ModificationBarrier4B (m_TagBarrier)
                        enrolled++;
                        m_RebuildFresh.Add(chair);
                    }
                    // The bounds tag waits for the slot pass below: one batched call, and none for a carried loop
                }
            }
            finally
            {
                chairs.Dispose();
            }
            m_DiagEnrolled = enrolled;
            m_DiagShuttleCarriers = shuttleCarriers;
            // The carrier grip: each loop with paired grips takes its base station's wind state (kept across rebuilds). One INFO line
            // is written when the pairing counts change (silence must be impossible: an unpaired split carrier rides rigid, and that shows
            // here).
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                loop.m_Wind = loop.m_GripCount > 0 ? WindOf(loop.m_BaseStation) : null;
            }
            if (m_DiagGripsPaired != m_LoggedGripsPaired || m_DiagGripsUnpaired != m_LoggedGripsUnpaired)
            {
                m_LoggedGripsPaired = m_DiagGripsPaired;
                m_LoggedGripsUnpaired = m_DiagGripsUnpaired;
                Mod.Log.Info($"{nameof(ChairPinSystem)} [grips]: {m_DiagGripsPaired} grip(s) paired with their carrier, " +
                             $"{m_DiagGripsUnpaired} split carrier(s) without a grip (rigid pose), {m_DiagGripEnrolled} grip(s) enrolled; " +
                             $"animated {(AnimatedOn ? "on" : "off")}");
            }
            m_DiagTypeMismatch = typeMismatch;

            // With the line prefab's m_Spacing = SkiCatalog SpacingM, a loop can never carry more than floor(loop / SpacingM) - 1 carriers
            // (EvenSpacing n = (int)(L / s - 0.5) per edge and row, SubObjectSystem.cs:1743). The loop adds the bullwheel arcs and terminal
            // runs. More means the prefab drifted below the catalog. All of them ride, evenly and denser than designed, with one WARN per
            // type per load. Fewer is the normal case and logs nothing.
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                LiftTypeDef def = SkiCatalog.LiftByIndex(loop.m_TypeIndex);
                if (def == null || !(def.SpacingM > 0f) || !(loop.m_Length > 0.0) || m_SpacingWarned.Contains(def.Index))
                    continue;
                long holds = (long)Math.Floor(loop.m_Length / def.SpacingM);
                // An old save carries its old, denser count until the load's re-space has trimmed it: no warning before that (the latch
                // stays open, so a loop still over after the re-space warns at its next rebuild)
                if (!LiftPitchRules.SpacingWarnDue(m_Respace.Settling, loop.m_Chairs.Count, holds))
                    continue;
                m_SpacingWarned.Add(def.Index);
                Mod.Log.Warn($"{nameof(ChairPinSystem)}: a {def.Id} loop (base {loop.m_BaseStation.Index}:{loop.m_BaseStation.Version} " +
                             $"→ top {loop.m_TopStation.Index}:{loop.m_TopStation.Version}) carries {loop.m_Chairs.Count} carriers, " +
                             $"more than its {loop.m_Length:F0} m loop holds at SkiCatalog SpacingM {def.SpacingM:0.##} m ({holds}) — " +
                             $"after the load's re-space (LiftRespaceSystem, {m_Respace.SectionsRespaced} section(s) re-placed): the line prefab " +
                             $"'{def.LinePrefab}' m_Spacing is below the catalog's; riding them all, denser than designed (logged once " +
                             "per lift type per load)");
            }

            // 4. Slot assignment: even spacing. An identity rebuild carries every offset, keyed by entity. With the same chairs and an
            //    unchanged loop length, the slots stay the same and there is zero jump. The same chairs minus some (the load's re-space,
            //    LiftRespaceSystem, deletes each section's extra carriers; a foreign delete) close up in order to the even pitch
            //    (LiftMoverMath.PlanSlots / EvenInOrder): carried, they kept the old pitch with a hole per section. Anything else redistributes on a deterministic entity-index grid. This is a one-time visual redistribution, accepted
            //    (a rank-by-projection scheme keyed off spawn-edge geometry stops meaning anything once a chair has traveled). A loop where
            //    no chair rode before (the lift has just closed, first time or again after a redrawn section) starts every chair from where
            //    it stands. Parked chairs keep their place (EngineNotes/ChairPinSystem.md, restart seeding). Mixed and length-changed loops
            //    keep the grid.
            MakeSeams();   // the loops of a mid station get their turn and their speed there. It needs the chair counts.
            double seedTimeS = TimeS();   // each loop seeds with its own phase
            int seededChairs = 0;
            int evenLoops = 0;                          // loops re-spaced in order (LiftMoverMath.SlotPlan.EvenInOrder)
            double evenMovedM = 0.0;                    // their largest chair move along the loop
            double seedMovedM = 0.0;                    // the seeded loops' largest close-up move (LiftMoverMath.EvenSeeded)
            var evenText = new System.Text.StringBuilder();   // "old -> new" chair counts of those loops (log only)
            int seedRefusals = 0;                       // loops refused this rebuild (log only)
            bool seedLoadPass = m_SeedLoadPass;         // the first rebuild of this load (a new city's has no loop)
            m_SeedLoadPass = false;
            m_SeedRefusalText?.Clear();
            m_RebuildUncarried.Clear();   // this rebuild's record only
            var carriedLoops = new HashSet<int>();      // loops whose every chair kept its slot: nothing moved, no bounds tag
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                int n = loop.m_Chairs.Count;
                if (n == 0)
                    continue;

                int carriedChairs = 0;
                bool lengthSame = true, turnSame = true;   // turnSame: no mid station came or went at this loop
                for (int i = 0; i < n; i++)
                {
                    if (!previousSlots.TryGetValue(loop.m_Chairs[i], out PrevSlot prev))
                        continue;
                    carriedChairs++;
                    if (math.abs(LiftLoopCache.PlainLength(prev.m_Loop) - LiftLoopCache.PlainLength(loop)) > 1e-3)
                        lengthSame = false;
                    if (math.abs(prev.m_Loop.m_Length - loop.m_Length) > 1e-3)
                        turnSame = false;
                }
                bool anyPrevious = carriedChairs > 0;
                int previousCount = previousCounts.TryGetValue((loop.m_BaseStation, loop.m_TopStation), out int pc) ? pc : -1;
                LiftMoverMath.SlotPlan plan = LiftMoverMath.PlanSlots(n, carriedChairs, lengthSame, previousCount);
                double clock = ClockOf(loop, seedTimeS);
                if (plan == LiftMoverMath.SlotPlan.Carry && turnSame)
                {
                    for (int i = 0; i < n; i++)
                        loop.m_Offsets.Add(Carried(previousSlots[loop.m_Chairs[i]], loop, clock, clock));
                    carriedLoops.Add(l);
                    continue;
                }
                if (plan == LiftMoverMath.SlotPlan.EvenInOrder || plan == LiftMoverMath.SlotPlan.Carry)
                {
                    // the same chairs minus some (the load's re-space, a foreign delete), or a mid station that came or went: they keep
                    // their order and close up evenly
                    m_EvenScratch.Clear();
                    for (int i = 0; i < n; i++)
                        m_EvenScratch.Add(Carried(previousSlots[loop.m_Chairs[i]], loop, clock, seedTimeS));
                    var even = new double[n];
                    double moved = LiftMoverMath.EvenInOrder(m_EvenScratch, loop.m_Length, even);
                    loop.m_Offsets.AddRange(even);
                    m_DiagEvenLoops++;
                    evenLoops++;
                    evenMovedM = math.max(evenMovedM, moved);
                    evenText.Append(evenText.Length > 0 ? ", " : string.Empty).Append(previousCount).Append(" -> ").Append(n);
                    // Record only: re-spaced at seedTimeS (the grid's record). A held pair re-freezes here.
                    m_RebuildUncarried[HoldKey(loop.m_BaseStation, loop.m_TopStation)] = false;
                    continue;
                }

                if (!anyPrevious)
                {
                    if (TrySeedFromPositions(loop, PhaseOf(loop, seedTimeS), out SeedRefusal refusal))
                    {
                        // The chairs close up in their order to the even pitch (LiftMoverMath.EvenSeeded). Seeded as they stood, a
                        // new lift kept the line's per-edge spawn layout for good, with one hole of about two pitches per side at the turns.
                        double seedMoved = LiftMoverMath.EvenSeeded(loop.m_Offsets, loop.m_Length, m_SeedEven);
                        seedMovedM = math.max(seedMovedM, seedMoved);
                        m_DiagSeededLoops++;
                        m_DiagSeededChairs += n;
                        seededChairs += n;
                        // Record only: seeded at seedTimeS. A held pair re-freezes here.
                        m_RebuildUncarried[HoldKey(loop.m_BaseStation, loop.m_TopStation)] = true;
                        continue;
                    }
                    NoteSeedRefusal(loop, refusal, seedRefusals++);   // log only
                }
                m_DiagGridLoops++;
                // Record only: gridded at seedTimeS. A held pair re-freezes here.
                m_RebuildUncarried[HoldKey(loop.m_BaseStation, loop.m_TopStation)] = false;

                double spacing = loop.m_Length / n;
                var order = new List<int>(n);
                for (int i = 0; i < n; i++)
                    order.Add(i);
                order.Sort((a, b) => loop.m_Chairs[a].Index.CompareTo(loop.m_Chairs[b].Index));
                for (int i = 0; i < n; i++)
                    loop.m_Offsets.Add(0.0);
                for (int rank = 0; rank < n; rank++)
                    loop.m_Offsets[order[rank]] = rank * spacing;
            }
            SettleSeams(seedTimeS, carriedLoops);

            // The bounds tags: ONE structural change for the riders of every loop that did not carry its slots, plus every newly enrolled
            // rider. A carried loop (identity rebuild: watchdog self-heal, reconnect no-op) moved nothing and gets no tag.
            int boundsTagged = 0;
            var tags = new NativeList<Entity>(Allocator.Temp);
            try
            {
                for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                {
                    if (carriedLoops.Contains(l))
                        continue;
                    LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                    for (int i = 0; i < loop.m_Chairs.Count; i++)
                        AddBoundsTag(ref tags, loop.m_Chairs[i]);
                    for (int i = 0; i < loop.m_Grips.Count; i++)
                        AddBoundsTag(ref tags, loop.m_Grips[i]);
                }
                for (int i = 0; i < m_RebuildFresh.Count; i++)
                    AddBoundsTag(ref tags, m_RebuildFresh[i]);
                if (tags.Length > 0)
                    TagBuffer().AddComponent<Updated>(tags.AsArray());   // ModificationBarrier4B, this frame (m_TagBarrier)
                boundsTagged = tags.Length;
            }
            finally
            {
                tags.Dispose();
                m_RebuildFresh.Clear();
            }

            // Every loop's far-loop pace starts fresh (staggered). Bounds clock: now for a tagged loop, the old loop's clock for a carried one.
            // The Burst job's flat arrays are rebuilt before the next move pass (ChairPinSystem.Mover.cs).
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                loop.m_Pace = LiftMoverMath.Seed(l, s_Pace.MaxStride, seedTimeS);
                if (carriedLoops.Contains(l) && previousBounds.TryGetValue((loop.m_BaseStation, loop.m_TopStation), out double lastBounds))
                    loop.m_Pace.LastBoundsTimeS = lastBounds;
            }
            m_MoverArraysDirty = true;

            // 5. Deletion-gap retry (reconnect rebuilds can land between vanilla deleting old chairs and spawning replacements): loops
            //    without riders stay dirty for a bounded number of windows. Latched: once the limit is hit, the burst ends for good. Only
            //    real chair activity (the probe in UpdateMovingChairs) or a successful roster re-arms the counter.
            if (riding == 0 && m_LoopCache.m_Loops.Count > 0 && m_EmptyRosterRetries < EmptyRosterRetryLimit)
            {
                m_EmptyRosterRetries++;
                m_LoopCacheDirty = true;
            }
            else if (riding > 0)
            {
                m_EmptyRosterRetries = 0;
            }

            // The moving-mode load/observability signature: log on the first rebuild per load and whenever the counts drift. Stay silent
            // when a rebuild changes nothing (watchdog self-heals, Move It drag storms), per the log-discipline contract.
            m_FullPassPending = false; // moving mode's load signature is the line below
            double totalLength = 0.0;
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                totalLength += m_LoopCache.m_Loops[l].m_Length;
            // ", h held (why)" is appended only when h > 0. Here h = the loops of this rebuild whose pair is held as of the last poll (this
            // frame's poll, right after the rebuild, writes its own [state] lines). So a powered city's signature is unchanged. The held
            // part names its reason (LiftLoopHold.HeldSuffix).
            int heldAtRebuild = CountHeldLoops(out int heldForPowerAtRebuild);
            string signature =
                $"{m_LoopCache.m_Loops.Count} loop(s) ({totalLength:F0} m total), {riding} chair(s) riding, " +
                $"{m_StaticFallbackChairs} static-fallback, " +
                $"{m_LoopCache.m_ChainCount} chain(s)/{m_LoopCache.m_UnclosedChainCount} unclosed" +
                LiftLoopHold.HeldSuffix(heldForPowerAtRebuild, heldAtRebuild - heldForPowerAtRebuild);
            if (signature != m_LastBuildSignature)
            {
                m_LastBuildSignature = signature;
                double rebuildMs = SkiFrameCost.Ms(rebuildT0);
                Mod.Log.Info($"{nameof(ChairPinSystem)} [moving] cache rebuilt: {signature}" +
                             (enrolled > 0 ? $" ({enrolled} newly enrolled)" : string.Empty) +
                             $"; {rebuildMs:F1} ms, {boundsTagged} bounds tag(s), {carriedLoops.Count} loop(s) carried" +
                             (seededChairs > 0 ? $"; {seededChairs} chair(s) start from where they stood, closed up to the even pitch (the largest move {seedMovedM:F1} m)" : string.Empty) +
                             (evenLoops > 0 ? $"; {evenLoops} loop(s) re-spaced in order ({evenText} carriers; the largest move {evenMovedM:F1} m)" : string.Empty));
            }
            else if (evenLoops > 0)
            {
                // a re-space with an unchanged signature (never expected: the count moved) still says so
                Mod.Log.Info($"{nameof(ChairPinSystem)} [moving] {evenLoops} loop(s) re-spaced in order ({evenText} carriers; the largest move {evenMovedM:F1} m)");
            }

            // One line per rebuild that refused a loop's restart seeding. A refusal happens only for a loop none of whose chairs rode before (a
            // fresh closure or a load), so this is once per event, never per frame. Log only: the grid fallback above is unchanged.
            if (seedRefusals > 0)
            {
                Mod.Log.Info($"{nameof(ChairPinSystem)} [moving] {seedRefusals} loop(s) could not restart from " +
                             "where their chairs stood and use the even spacing instead (each chair jumps once): " +
                             m_SeedRefusalText +
                             (seedRefusals > SeedRefusalLoopsLogged ? $"; … and {seedRefusals - SeedRefusalLoopsLogged} more loop(s)" : string.Empty) +
                             (seedLoadPass ? " (first rebuild after loading: saved chairs stand wherever they rode, so " +
                                             "'from its own lane' failures are expected here)" : string.Empty));
            }

            if (m_LoopCache.m_UnclosedChainCount > 0 && !m_LoopWarnLogged)
            {
                // The census's own lines (`Lift [line opened]` / `Lift [new line]`) explain an open or unfinished lift. So this warning is
                // kept only for loops that fail geometrically: a census-Complete lift with no closed loop. The census builds before this
                // system at Modification4B, so its rows are this frame's. Without a running census, the warning stays as it was.
                var census = World.GetExistingSystemManaged<LiftCensusSystem>();
                if (census == null || !census.IsArmed)
                {
                    m_LoopWarnLogged = true;
                    Mod.Log.Warn($"{nameof(ChairPinSystem)} [moving]: {m_LoopCache.m_UnclosedChainCount} cable " +
                                 "chain(s) did not close into a station-to-station loop — chairs on those " +
                                 "lifts are static-pinned (unfinished line, missing station, or unexpected " +
                                 "anchor topology; logged once per load)");
                }
                else
                {
                    string failed = CompleteLiftsWithoutLoop(census, out int count);
                    if (count > 0)
                    {
                        m_LoopWarnLogged = true;
                        Mod.Log.Warn($"{nameof(ChairPinSystem)} [moving]: {count} complete lift(s) did not close into a " +
                                     $"station-to-station loop ({failed}) — their chairs are static-pinned (unexpected anchor " +
                                     "topology; see the developer tab dump; logged once per load)");
                    }
                }
            }
        }

        private readonly List<LiftCensus.Row> m_CensusScratch = new List<LiftCensus.Row>();

        /// <summary>Census-Complete lifts with no closed loop in the cache just built ("base:v → top:v" list, log only). It is called at
        /// most until the once-per-load warning fires.</summary>
        private string CompleteLiftsWithoutLoop(LiftCensusSystem census, out int count)
        {
            count = 0;
            census.CopyRows(m_CensusScratch);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < m_CensusScratch.Count; i++)
            {
                LiftCensus.Row row = m_CensusScratch[i];
                if (row.State != LiftCensus.State.Complete)
                    continue;
                // A Shuttle lift (the tram) has no ChairPin loop by design (TramShuttleSystem moves it), so it is not a failed closure.
                if (!LiftLoopHold.ExpectsLoop(SkiCatalog.LiftByIndex(row.Type)))
                    continue;
                Entity b = LiftCensusSystem.Ent(row.Base), t = LiftCensusSystem.Ent(row.Top);
                if (TryGetLoop(b, t, out _, out _))
                    continue;
                count++;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(b.Index).Append(':').Append(b.Version).Append(" → ").Append(t.Index).Append(':').Append(t.Version);
            }
            m_CensusScratch.Clear();
            return sb.ToString();
        }

        /// <summary>Offsets so that each chair of a freshly closed loop continues to ride from where it stands: s = ProjectOnOwner(its
        /// owner's lane segments, its grip point), offset = (s - phase) mod L. Returns false (the caller uses the grid instead, nothing
        /// written) if a chair is gone, its owner has no lane segment in the loop, or its grip point is farther than
        /// ApproachPinDistanceCeiling from its own lane. That gate is load-bearing. After a game load, saved chairs stand wherever the
        /// mover left them on the loop, mostly far from their own section. Projecting those onto their owner would pile them onto its lane
        /// ends. Parked and freshly spawned chairs pass the gate. <paramref name="why"/> names the first failing chair and its cause. After
        /// a too-far chair, the scan continues for the count over the limit and the farthest one (offsets are added only on success). On
        /// the other causes, the scan stops at once.</summary>
        private bool TrySeedFromPositions(LiftLoopCache.Loop loop, double phase, out SeedRefusal why)
        {
            why = default;
            int n = loop.m_Chairs.Count;
            double length = loop.m_Length;
            why.Scanned = n;
            // The loop type's ceiling.
            float ceiling = CeilingOf(loop);
            why.CeilingM = ceiling;
            if (!(length > 1.0))
            {
                why.Cause = SeedRefusalCause.LoopTooShort;
                return false;
            }
            m_SeedScratch.Clear();
            for (int i = 0; i < n; i++)
            {
                Entity chair = loop.m_Chairs[i];
                if (!EntityManager.TryGetComponent<Transform>(chair, out var transform) ||
                    !EntityManager.TryGetComponent<Owner>(chair, out var owner))
                {
                    if (why.Cause == SeedRefusalCause.None)
                    {
                        why.Cause = SeedRefusalCause.NoTransformOrOwner;
                        why.Chair = chair;
                    }
                    why.Scanned = i + 1;
                    return false;
                }
                float3 grip = transform.m_Position;
                grip.y += loop.m_Drops[i];   // the rope point rides on the cable
                // A split carrier (the grip round): the grip's jaw IS the rope point, whatever the body's swing (CarrierPose CP-3).
                if (RopePointOfGrip(loop, i, out float3 jaw))
                    grip = jaw;
                double s = LiftLoopCache.ProjectOnOwner(loop, owner.m_Owner, grip, out float distance);
                if (s < 0.0)
                {
                    if (why.Cause == SeedRefusalCause.None)
                    {
                        why.Cause = SeedRefusalCause.NoLaneSegment;
                        why.Chair = chair;
                        why.Owner = owner.m_Owner;
                    }
                    why.Scanned = i + 1;
                    return false;
                }
                if (distance > ceiling)
                {
                    // Not standing on its own section: a rider (e.g. a loaded save). Refused. Continue the scan for the count only.
                    if (why.Cause == SeedRefusalCause.None)
                    {
                        why.Cause = SeedRefusalCause.TooFar;
                        why.Chair = chair;
                        why.Owner = owner.m_Owner;
                        why.DistanceM = distance;
                    }
                    why.OverLimit++;
                    why.FarthestM = math.max(why.FarthestM, distance);
                    continue;
                }
                if (why.Cause != SeedRefusalCause.None)
                    continue;   // already refused: no offset to compute
                double offset = (s - phase) % length;
                if (offset < 0.0)
                    offset += length;
                m_SeedScratch.Add(offset);
            }
            if (why.Cause != SeedRefusalCause.None)
                return false;
            loop.m_Offsets.AddRange(m_SeedScratch);
            return true;
        }

        private readonly List<double> m_SeedScratch = new List<double>();
        private readonly List<double> m_SeedEven = new List<double>();   // EvenSeeded's scratch

        private enum SeedRefusalCause : byte { None, LoopTooShort, NoTransformOrOwner, NoLaneSegment, TooFar }

        private struct SeedRefusal
        {
            public SeedRefusalCause Cause;
            public Entity Chair, Owner;   // the first failing chair and its owner (section)
            public float DistanceM;       // TooFar: that chair's distance from its own lane
            public int OverLimit;         // TooFar: chairs over the loop type's approach ceiling (whole loop)
            public float FarthestM;
            public float CeilingM;        // the loop type's ApproachPinCeilingM used (refusal text)
            public int Scanned;           // chairs looked at (all of them unless a non-distance cause stopped the scan)
        }

        /// <summary>At most this many loops are described in one refusal line. The rest are counted.</summary>
        private const int SeedRefusalLoopsLogged = 4;
        private System.Text.StringBuilder m_SeedRefusalText;   // reused. Built only when a loop is refused
        private bool m_SeedLoadPass;                            // the next rebuild is the first of this load

        /// <summary>Appends one refused loop to this rebuild's refusal line. This is log only. It allocates strings and is called only on a
        /// refusal.</summary>
        private void NoteSeedRefusal(LiftLoopCache.Loop loop, in SeedRefusal why, int index)
        {
            if (index >= SeedRefusalLoopsLogged)
                return;
            var sb = m_SeedRefusalText ??= new System.Text.StringBuilder(256);
            if (index > 0)
                sb.Append(" | ");
            sb.Append("base ").Append(loop.m_BaseStation.Index).Append(':').Append(loop.m_BaseStation.Version)
              .Append(" → top ").Append(loop.m_TopStation.Index).Append(':').Append(loop.m_TopStation.Version)
              .Append(", ").Append(loop.m_Chairs.Count).Append(" chair(s), ").Append(loop.m_Length.ToString("F0")).Append(" m: ");
            string chair = $"chair {why.Chair.Index}:{why.Chair.Version}";
            string section = $"section {why.Owner.Index}:{why.Owner.Version}";
            switch (why.Cause)
            {
                case SeedRefusalCause.TooFar:
                    sb.Append($"{chair} on {section} is {why.DistanceM:F1} m from its own lane (limit " +
                              $"{why.CeilingM:F1} m); {why.OverLimit} of {why.Scanned} chair(s) over the limit, " +
                              $"farthest {why.FarthestM:F1} m");
                    break;
                case SeedRefusalCause.NoLaneSegment:
                    sb.Append($"{chair}'s {section} has no lane segment in the loop");
                    break;
                case SeedRefusalCause.NoTransformOrOwner:
                    sb.Append($"{chair} has no Transform or Owner");
                    break;
                case SeedRefusalCause.LoopTooShort:
                    sb.Append("the loop is too short to seed (≤ 1 m)");
                    break;
                default:
                    sb.Append("refused for an unknown reason");
                    break;
            }
        }

        /// <summary>Cross-system request (LiftReconnectSystem uses it after it rebuilds lanes): re-pin every chair, and
        /// in moving mode rebuild the loop cache, on the next update. Chairs never carry Secondary (SubObjectSystem.cs:2824-2827 adds only Owner + PrefabRef +
        /// Transform). They are in their owner edge's SubObject buffer (SubObjectReferencesSystem.cs:122-138 queries Object + Owner, None
        /// Secondary). This system uses the full idempotent pass because LaneSystem rebuilds the poked lanes later in Modification4 and a
        /// pass over every chair is the simplest way to re-pin onto the new curves. The reason is not that chairs are unreachable. The
        /// pass runs in the same frame when requested before Modification4B (our phase).</summary>
        internal void RequestFullPass(string label)
        {
            m_FullPassPending = true;
            m_PendingPassLabel = label;
            m_FullPassRetries = FullPassRetryFrames; // survive the chair deletion gap
            m_LoopCacheDirty = true;                 // moving mode: lanes changed under the loop
        }

        /// <summary>Which side of a curve a point lies on in XZ: -1/+1, or 0 when degenerate (point ~on the curve, or no usable tangent). Keeps
        /// chairs on their own row's cable chord.</summary>
        private static float SideSign(Bezier4x3 curveBezier, float3 position)
        {
            MathUtils.Distance(curveBezier, position, out float t);
            float3 point = MathUtils.Position(curveBezier, t);
            float3 tangent = MathUtils.Tangent(curveBezier, t);
            float cross = tangent.x * (position.z - point.z) - tangent.z * (position.x - point.x);
            if (math.abs(cross) < 0.01f)
                return 0f;
            return cross > 0f ? 1f : -1f;
        }

        /// <summary>Is this edge end node a station connection? Stations-first: the line reuses the owned stub node (Owner present).
        /// Line-first: the stub course reuses the line's unowned node (GenerateEdgesSystem.TryGetNode). So ownership never appears on the node
        /// itself, but the station's connection stub edge (which is building-owned) sits in the node's ConnectedEdge buffer. Both shapes
        /// count.</summary>
        private bool IsStationConnectionNode(Entity node)
        {
            if (node == Entity.Null)
                return false;
            if (EntityManager.HasComponent<Owner>(node))
                return true;
            if (EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> connectedEdges))
            {
                for (int i = 0; i < connectedEdges.Length; i++)
                {
                    Entity edge = connectedEdges[i].m_Edge;
                    if (edge != Entity.Null && EntityManager.HasComponent<Owner>(edge))
                        return true;
                }
            }
            return false;
        }

        // Prefab state, per load. SkiPrefabCatalogSystem resolves the names with one typed resolver per load. Its "PrefabCatalog [arm]"
        // line names every prefab found or missing. It also reads the carrier's grip-top from its geometry bounds. The WARN for a carrier
        // without usable bounds lives there. This method keeps this system's own lines: a WARN per chair prefab not found, the two
        // "inactive this load" WARNs behind OnUpdate's exits, and one Info line. This is per lift type. The per-carrier and per-line WARNs
        // fire for expected names only (CarrierDef.Expected / LiftTypeDef.LineExpected). The Info line lists a pending missing name
        // ("pending (not imported yet): ..."). A Shuttle type (the tram) writes one Info.
        private void LogPrefabState()
        {
            IReadOnlyDictionary<Entity, float> grips = m_PrefabCatalog.CarrierGripTops;
            HashSet<Entity> lineSet = m_PrefabCatalog.LiftLinePrefabSet;
            var chairsFound = new System.Text.StringBuilder();
            var netsFound = new System.Text.StringBuilder();
            var netsMissing = new System.Text.StringBuilder();   // EXPECTED lines MISSING (WARN)
            var pending = new System.Text.StringBuilder();       // pending names MISSING (Info)
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            for (int l = 0; l < lifts.Count; l++)
            {
                LiftTypeDef def = lifts[l];
                bool shuttle = def.Mover == MoverKind.Shuttle;
                int shuttleFound = 0;
                for (int c = 0; c < def.Carriers.Count; c++)
                {
                    CarrierDef carrierDef = def.Carriers[c];
                    string name = carrierDef.Prefab;
                    Entity carrier = m_PrefabCatalog.EntityOf(name);
                    if (carrier == Entity.Null)
                    {
                        if (carrierDef.Expected)
                            Mod.Log.Warn($"{nameof(ChairPinSystem)}: chair prefab '{name}' not found — " +
                                         "chairs of this type will not be pinned (asset pack missing or renamed?)");
                        else
                            Append(pending, $"'{name}' ({def.Id} carrier)");
                        continue;
                    }
                    // FOUND without usable bounds: not in the view. The catalog WARNed ("PrefabCatalog: carrier prefab '…' has no usable
                    // ObjectGeometryData bounds — skipped …").
                    if (!grips.TryGetValue(carrier, out float gripTop))
                        continue;
                    if (shuttle)
                        shuttleFound++;
                    float drop = m_PrefabCatalog.CarrierDrops.TryGetValue(carrier, out float d) ? d : 0f;
                    Append(chairsFound, $"'{name}' ({def.Id}{(shuttle ? ", shuttle: not pinned" : "")}, grip-top " +
                                        $"{gripTop.ToString("F3")} m, drop {drop.ToString("F3")} m)");
                }
                Entity line = m_PrefabCatalog.LineEntity(def);
                if (line != Entity.Null)
                    Append(netsFound, $"'{def.LinePrefab}' ({def.Id}{(shuttle ? ", shuttle: lanes not harvested" : "")})");
                else if (def.LineExpected)
                    Append(netsMissing, $"'{def.LinePrefab}'");
                else
                    Append(pending, $"'{def.LinePrefab}' ({def.Id} line)");

                if (shuttle)
                {
                    // The hand-off to TramShuttleSystem.
                    bool anyFound = line != Entity.Null || shuttleFound > 0;
                    Mod.Log.Info($"{nameof(ChairPinSystem)}: lift type '{def.Id}' moves as a Shuttle: TramShuttleSystem moves its " +
                                 $"{(anyFound ? shuttleFound.ToString() : "0")} carrier(s); ChairPin neither harvests its lanes nor " +
                                 $"pins them{(anyFound ? "" : " (pending, not imported)")}");
                }
            }

            if (grips.Count == 0)
                Mod.Log.Warn($"{nameof(ChairPinSystem)}: no chair prefabs resolved — pinning inactive this load");
            if (lineSet.Count == 0)
                Mod.Log.Warn($"{nameof(ChairPinSystem)}: net prefab(s) {(netsMissing.Length > 0 ? netsMissing.ToString() : "(every lift line)")} " +
                             "not found — moving chairs inactive this load (static pinning still runs)");
            else if (netsMissing.Length > 0)
                Mod.Log.Warn($"{nameof(ChairPinSystem)}: net prefab(s) {netsMissing} not found — chairs of those lift " +
                             "types have no line to ride this load");
            if (grips.Count > 0 || lineSet.Count > 0 || pending.Length > 0)
                Mod.Log.Info($"{nameof(ChairPinSystem)}: chair prefab(s) {(chairsFound.Length > 0 ? chairsFound.ToString() : "none")} " +
                             $"and line prefab(s) {(netsFound.Length > 0 ? netsFound.ToString() : "none")} from the prefab catalog; " +
                             $"pending (not imported yet): {(pending.Length > 0 ? pending.ToString() : "none")}");
        }

        private static void Append(System.Text.StringBuilder sb, string item)
        {
            if (sb.Length > 0)
                sb.Append(", ");
            sb.Append(item);
        }

        /// <summary>A station pair's key for the once-per-loop up-lane line.</summary>
        private static long PairKey(Entity a, Entity b)
        {
            return ((long)a.Index << 32) ^ (uint)b.Index ^ ((long)b.Version << 20) ^ a.Version;
        }

        // The power hold. Main thread. Every frame does only a frame compare and (while a loop is held) a list index per loop. The work
        // runs every HoldPollFrames and at rebuilds.

        /// <summary>The poll. It runs every HoldPollFrames render frames (none while paused: the render clock is frozen,
        /// RenderingSystem.cs:187-190) and at each rebuild. Per loop, it reads the census row (either order). For a Complete row with
        /// chairs, it also reads the guarded power of the row's Base (LiftCensusSystem.ReadLiftPower, never a top station). The gate is
        /// LiftLoopHold.GateOf(rowKnown, complete, power, IsLoopClosed). Run -> Hold freezes the loop at this frame's clock. Hold -> Run
        /// re-bases every offset (LiftLoopHold.Rebase: no jump). A held loop whose offsets this rebuild did not carry re-freezes at this
        /// clock first. Aligns m_HoldByLoop with the cache. Returns true when a hold began, ended or re-froze. Allocation: one LoopHold per
        /// pair first seen, and strings only when a line is written.</summary>
        private bool PollHolds(double timeS, bool rebuilt)
        {
            if (m_HoldCensus == null)
                m_HoldCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            LiftCensusSystem census = m_HoldCensus;
            // The census not armed (or not built yet this load): every loop runs (fail open). The census arms in game mode only
            // (LiftCensusSystem.OnGameLoadingComplete): in the Editor the gate is off.
            bool ready = m_HoldInGame && census != null && census.IsArmed && census.Builds > 0;
            if (!m_HoldInGame)
            {
                if (m_HoldInEditor && !m_HoldEditorLogged)
                {
                    m_HoldEditorLogged = true;
                    Mod.Log.Info($"{nameof(ChairPinSystem)} [hold]: Editor — the power gate is off (the lift census runs in " +
                                 "game mode only); chairs move as before");
                }
            }
            else if (!ready)
            {
                if (m_HoldCensusWait < HoldCensusGateFrames)
                {
                    m_HoldCensusWait++;
                }
                else if (!m_HoldCensusWarned)
                {
                    m_HoldCensusWarned = true;
                    Mod.Log.Warn($"{nameof(ChairPinSystem)} [hold]: lift census not armed — chairs ignore power this load " +
                                 "(fail open)" + (census == null ? " (LiftCensusSystem is not registered)" : string.Empty));
                }
            }

            // The tram's cadence (TramShuttleSystem.PollPower) plus every rebuild.
            uint frame = m_RenderingSystem.frameIndex;
            if (!rebuilt && m_HoldPollFrame != uint.MaxValue && frame >= m_HoldPollFrame && frame - m_HoldPollFrame < HoldPollFrames)
                return false;
            m_HoldPollFrame = frame;
            SeamsBeforePoll();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_DiagHoldPolls++;

            if (ready && !m_HoldArmLogged)
            {
                m_HoldArmLogged = true;
                SkiLog.Armed("ChairPinSystem [hold]", $"{nameof(ChairPinSystem)} [hold] power gate armed: a complete lift without power stops its chairs " +
                             $"where they stand and resumes from there (poll every {HoldPollFrames} frames and at each rebuild; " +
                             $"LiftServedRule.Carries; PowerGatesService={(LiftServedRule.PowerGatesService ? "true" : "false")}; " +
                             "closed: its ski area has no open run, held one game hour)");
            }

            // The census rows by station pair (either order), rebuilt on a census Revision change. A row's Base is the Base-role station
            // (LiftCensus.Row.Base), the one that carries the ElectricityConsumer. A pair named twice keeps its Complete row.
            if (ready && census.Revision != m_HoldRowsRevision)
            {
                m_HoldRowsRevision = census.Revision;
                census.CopyRows(m_HoldRowScratch);
                m_HoldRows.Clear();
                for (int r = 0; r < m_HoldRowScratch.Count; r++)
                {
                    LiftCensus.Row row = m_HoldRowScratch[r];
                    if (row.Base.IsNull || row.Top.IsNull)
                        continue;
                    Entity b = LiftCensusSystem.Ent(row.Base), t = LiftCensusSystem.Ent(row.Top);
                    (Entity, Entity) rowKey = HoldKey(b, t);
                    if (m_HoldRows.TryGetValue(rowKey, out HoldRow existing) && existing.State == LiftCensus.State.Complete)
                        continue;
                    m_HoldRows[rowKey] = new HoldRow { State = row.State, Base = b };
                }
                m_HoldRowScratch.Clear();
            }

            foreach (LoopHold seen in m_Holds.Values)
                seen.Seen = false;
            m_HoldByLoop.Clear();
            bool changed = false;
            int heldLoops = 0, heldChairs = 0, heldChairsForPower = 0;
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                (Entity, Entity) key = HoldKey(loop.m_BaseStation, loop.m_TopStation);
                bool isNew = !m_Holds.TryGetValue(key, out LoopHold hold);
                if (isNew)
                {
                    hold = new LoopHold();
                    m_Holds.Add(key, hold);
                }
                hold.Base = loop.m_BaseStation;
                hold.Top = loop.m_TopStation;
                hold.Seen = true;
                m_HoldByLoop.Add(hold);

                // A held loop whose offsets this rebuild did not carry (restart seed or grid, BuildLoopCache's record) re-freezes at this
                // frame's clock. This clock = the rebuild's seedTimeS (both TimeS() of this update). A seeded loop stays exactly where its
                // chairs stood. A gridded one stands on its grid places.
                if (rebuilt && hold.Held && m_RebuildUncarried.TryGetValue(key, out bool seeded))
                {
                    hold.FrozenTimeS = timeS;   // the swing clocks run on through a re-freeze (CarrierWind.SetHeld below: no change)
                    hold.PoseDirty = true;
                    hold.TagBounds = true;
                    changed = true;
                    OfferHoldLine(loop, timeS, HoldInv($"Held, re-frozen after a rebuild ") +
                                               (seeded ? "(from where they stood)" : "(on the even spacing)") +
                                               HoldInv($" — chairs stand at phase {FrozenPlace(loop, hold.FrozenTimeS):F1} m"), 2);
                }

                // The census row and, for a Complete row with chairs or a held loop, the power of its base station (the top station needs none and is
                // never read).
                bool rowKnown = false, complete = false;
                LiftPower power = LiftPower.Unknown;
                if (ready && m_HoldRows.TryGetValue(key, out HoldRow row))
                {
                    rowKnown = true;
                    complete = row.State == LiftCensus.State.Complete;
                    hold.RowState = row.State;
                    hold.RowBase = row.Base;
                    // A held loop is read whatever its chair count. BuildLoopCache keeps a loop with 0 chairs (a deletion gap after a Move
                    // It or tower edit, or a re-seat). Reading Unknown there let GateOf return Run and log "Held -> Running (power back)"
                    // with no power back. A running loop with no chairs is still not read (nothing to stop), so a powered city makes the
                    // minimum of reads.
                    if (complete && (loop.m_Chairs.Count > 0 || hold.Held))
                    {
                        power = census.ReadLiftPower(row.Base);
                        m_DiagHoldPowerReads++;
                    }
                }
                else
                {
                    hold.RowBase = Entity.Null;
                }
                hold.RowKnown = rowKnown;
                hold.Power = power;
                bool closed = IsLoopClosed(hold);
                LoopGate gate = ready ? LiftLoopHold.GateOf(rowKnown, complete, power, closed) : LoopGate.Run;
                gate = SeamGate(loop, gate);

                // A loop with chairs that the gate cannot judge (no census row of its pair, or a row that is not Complete) runs (fail
                // open). The code says this once per lift per load.
                if (ready && !complete && loop.m_Chairs.Count > 0 && m_HoldFailOpenLogged.Add(key))
                {
                    Mod.Log.Info($"{nameof(ChairPinSystem)} [hold] {DescribeHoldLoop(loop)}: " +
                                 (rowKnown ? $"its census row is {hold.RowState}" : "no census row for this station pair") +
                                 " — its chairs ignore power (fail open; logged once per lift per load)");
                }

                if (gate == LoopGate.Hold && !hold.Held)
                {
                    // Run → Hold: this frame's move pass writes the pose of THIS clock (what a running pass would write) and tags the
                    // chairs once. Later frames write nothing.
                    hold.Held = true;
                    hold.ForPower = !LiftServedRule.IsPowered(power);
                    hold.FrozenTimeS = timeS;
                    hold.HeldSinceS = timeS;
                    hold.PoseDirty = true;
                    hold.TagBounds = true;
                    changed = true;
                    string why = !hold.ForPower ? (hold.Idle ? "idle: outside the lift hours or no open trail at its top" : "closed")
                        : power == LiftPower.Pending ? "power pending: the first electricity dispatch has not judged the station yet"
                        : "no power";
                    OfferHoldLine(loop, timeS, (isNew ? "(new loop)" : "Running") + " → Held (" + why + ")" +
                                               HoldInv($" — chairs stop at phase {FrozenPlace(loop, hold.FrozenTimeS):F1} m"), 0);
                }
                else if (gate == LoopGate.Run && hold.Held)
                {
                    // Hold -> Run: re-base every offset so (offset' + speed x now) % L = the frozen place (~1e-9 m). The move pass below
                    // then finds every chair in place, and the next frame advances by speed x dt.
                    for (int i = 0; i < loop.m_Offsets.Count; i++)
                        loop.m_Offsets[i] = LiftLoopHold.Rebase(loop.m_Offsets[i], loop.m_SpeedMps, hold.FrozenTimeS, timeS,
                                                                loop.m_Length);
                    m_MoverArraysDirty = true;   // the Burst job reads the offsets from its own flat copy
                    double place = FrozenPlace(loop, hold.FrozenTimeS);
                    hold.Held = false;
                    hold.PoseDirty = false;
                    hold.TagBounds = false;
                    hold.Swayed = false;
                    changed = true;
                    string why = !ready ? "lift census not armed: fail open"
                        : !rowKnown ? "no census row: fail open"
                        : !complete ? "census " + hold.RowState + ": fail open"
                        : hold.ForPower ? "power back"
                        : "open again";
                    OfferHoldLine(loop, timeS, "Held → Running (" + why + ")" +
                                               HoldInv($" — chairs resume from phase {place:F1} m after {timeS - hold.HeldSinceS:F0} s held"), 1);
                }
                if (hold.Held)
                {
                    // the reason follows the gate while the loop stays held (power back on a still-closed lift reads "closed", and the
                    // resume line then says "open again"). Only a read value moves it.
                    if (gate == LoopGate.Hold && power != LiftPower.Unknown)
                        hold.ForPower = !LiftServedRule.IsPowered(power);
                    heldLoops++;
                    heldChairs += loop.m_Chairs.Count;
                    if (hold.ForPower)
                        heldChairsForPower += loop.m_Chairs.Count;
                }
                // The swing state follows the gate at this clock (a no-op without a change; it also heals a swing state left held by a
                // dropped pair whose base station now runs a new loop). Entry starts the sway clock and the settle, release keeps the held
                // time and grows the sway back: no step either way (CarrierWind.SetHeld, CP-20). A re-freeze at a rebuild is no change.
                loop.m_Wind?.SetHeld(hold.Held, timeS);
            }

            SeamsAfterPoll();

            // Pairs with no loop in the cache any more: dropped (the census lines and the static pin explain the lift).
            if (m_Holds.Count > m_HoldByLoop.Count)
            {
                m_HoldDropScratch.Clear();
                foreach (KeyValuePair<(Entity, Entity), LoopHold> kv in m_Holds)
                {
                    if (!kv.Value.Seen)
                        m_HoldDropScratch.Add(kv.Key);
                }
                for (int d = 0; d < m_HoldDropScratch.Count; d++)
                {
                    if (m_Holds.TryGetValue(m_HoldDropScratch[d], out LoopHold gone) && gone.Held)
                        m_HoldLastChange = HoldInv($"base {SkiLog.Ent(gone.Base)} → top {SkiLog.Ent(gone.Top)}: Held → dropped (no loop) at clock {timeS:F1} s");
                    m_Holds.Remove(m_HoldDropScratch[d]);
                    m_DiagHoldDropped++;
                }
                m_HoldDropScratch.Clear();
            }

            m_HeldLoopCount = heldLoops;
            // The suffix names the reason (LiftLoopHold.HeldSuffix).
            if (heldChairs != m_HeldChairCount || heldChairsForPower != m_HeldChairsForPower)
                m_HeldExitSuffix = heldChairs > 0
                    ? "; " + LiftLoopHold.HeldSuffix(heldChairsForPower, heldChairs - heldChairsForPower).Substring(2)
                    : string.Empty;
            m_HeldChairCount = heldChairs;
            m_HeldChairsForPower = heldChairsForPower;
            m_DiagHoldPollMs = SkiFrameCost.Ms(t0);
            if (changed)
                m_DiagHoldChanges++;
            return changed;
        }

        /// <summary>The loop's lift is closed when its ski area has no open run (SkiLiftChargeSystem.IsLiftClosed, LiftClosedRule: the
        /// state the 25 % billing reads, held one game hour before it flips) or the player closed it (SkiLiftService bit 0), and
        /// no rider of ours is on its carriers: it runs until empty, then holds (LiftLoopHold.ClosedForGate). A loop with no census row is
        /// never closed (fail open, like GateOf). Neither is a lift with no ski area. LiftLoopHold.GateOf and the [state] lines take it
        /// from here.</summary>
        private bool IsLoopClosed(LoopHold hold)
        {
            if (!hold.RowKnown)
                return false;
            if (m_HoldCharge == null)
                m_HoldCharge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            HoldRiders();
            bool area = m_HoldCharge != null && m_HoldCharge.IsLiftClosed(hold.Base, hold.Top);
            bool player = m_HoldRiders != null && m_HoldRiders.IsLiftClosedForLoop(hold.Base, hold.Top);   // The player's Close only
            bool occupied = m_HoldRiders != null && m_HoldRiders.OccupiedLift(hold.Base);   // on a carrier, or at the top for the ride down
            // Idle (outside the carriers' hours with an empty line, or no open trail at its top) runs until empty, then holds too
            bool rests = m_HoldCharge != null && m_HoldCharge.RestsOutOfHours(hold.Base, hold.Top);
            bool idle = m_HoldRiders != null && m_HoldRiders.IdleForLoop(hold.RowBase, rests);   // the census Base role (a loop's Base is geometry order)
            hold.Idle = idle && !area && !player;   // the hold line's reason ("idle": night or no open trail at the top)
            return LiftLoopHold.ClosedForGate(area, player, occupied, idle);
        }

        private SkiRiderSystem m_HoldRiders;   // resolved lazily (GetExistingSystemManaged, never created here)

        private SkiRiderSystem HoldRiders() => m_HoldRiders ?? (m_HoldRiders = World.GetExistingSystemManaged<SkiRiderSystem>());

        private SkiLiftChargeSystem m_HoldCharge;   // resolved lazily (GetExistingSystemManaged, never created here)

        /// <summary>A station pair's key, the two stations ordered by (Index, Version): the same key either way round (a loop's order is
        /// geometry and a census row's order is role).</summary>
        private static (Entity, Entity) HoldKey(Entity a, Entity b)
        {
            bool aFirst = a.Index < b.Index || (a.Index == b.Index && a.Version <= b.Version);
            return aFirst ? (a, b) : (b, a);
        }

        /// <summary>Loops of the cache just built whose pair is held as of the last poll (the rebuild signature).</summary>
        private int CountHeldLoops(out int heldForPower)
        {
            heldForPower = 0;
            if (m_HeldLoopCount == 0)
                return 0;
            int held = 0;
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                if (m_Holds.TryGetValue(HoldKey(loop.m_BaseStation, loop.m_TopStation), out LoopHold hold) && hold.Held)
                {
                    held++;
                    if (hold.ForPower)
                        heldForPower++;   // the rest are held closed (no open run)
                }
            }
            return held;
        }

        /// <summary>Where a frozen loop's offset 0 stands, in [0, L): FrozenPhase(speed, frozen) mod L (the [state] lines' "phase", equal
        /// in the hold and the resume line of one episode).</summary>
        private static double FrozenPlace(LiftLoopCache.Loop loop, double frozenTimeS)
        {
            if (!(loop.m_Length > 0.0))
                return 0.0;
            double p = LiftLoopHold.FrozenPhase(loop.m_SpeedMps, frozenTimeS) % loop.m_Length;
            return p < 0.0 ? p + loop.m_Length : p;
        }

        /// <summary>"base 119459:77 -> top 119398:67 (fixedGrip, 812 m loop, 40 chair(s))" (invariant culture).</summary>
        private static string DescribeHoldLoop(LiftLoopCache.Loop loop)
        {
            LiftTypeDef def = SkiCatalog.LiftByIndex(loop.m_TypeIndex);
            return HoldInv($"base {SkiLog.Ent(loop.m_BaseStation)} → top {SkiLog.Ent(loop.m_TopStation)} ({(def != null ? def.Id : "mixed lift types")}, ") +
                   HoldInv($"{loop.m_Length:F0} m loop, {loop.m_Chairs.Count} chair(s))");
        }

        /// <summary>One "[state]" transition through m_HoldLog (LogWindow 10 s): Plain -> the line now. Summary -> the fold line. Fold ->
        /// counted (slot 0 = to held, 1 = to running, 2 = re-frozen).</summary>
        private void OfferHoldLine(LiftLoopCache.Loop loop, double timeS, string change, int slot)
        {
            string text = DescribeHoldLoop(loop) + ": " + change;
            m_HoldLastChange = text + HoldInv($" (clock {timeS:F1} s)");
            m_HoldLog.Offer(text, false, slot == 0 ? 1.0 : 0.0, slot == 1 ? 1.0 : 0.0, slot == 2 ? 1.0 : 0.0);
        }

        private static string HoldInv(FormattableString text) => FormattableString.Invariant(text);
    }
}
