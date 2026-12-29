// ECS side of the lift census: probe, snapshot, census, logs, park. The model itself is the pure LiftCensus. A lift is edited section by
// section. This system never deletes anything. It reads, logs, and asks ChairPinSystem for a loop rebuild. Via LiftParkSystem (same file),
// it also asks the GAME to re-seat the chairs of surviving sections of an opened lift.
// Registration (Mod.cs): UpdateBefore<LiftCensusSystem, ChairPinSystem>(Modification4B), a mod-to-mod anchor in the same phase.
// Frame counts are update counts: Modification phases run every frame, paused included (ModificationSystem.cs:19-26).
// ReadLiftPower is THE only reader of a lift station's ElectricityConsumer. Callers pass a census row's Base-role station.
// A census exception disables the census until the next load (IsArmed false, so ChairPinSystem and the tram fail open).
// Engine notes: EngineNotes/LiftCensusSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Colossal.Entities;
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
    public sealed partial class LiftCensusSystem : GameSystemBase
    {
        /// <summary>Coalesced (Updated-only) triggers build at most once per this many frames, plus a trailing build.</summary>
        internal const int CoalesceFrames = 10;
        /// <summary>A watchdog build runs when this many SIM frames passed since the last build while any lift exists (about 68 s at 1x, none while paused).</summary>
        internal const int WatchdogFrames = 4096;
        /// <summary>Frames after the park events are created when the re-seat is checked.</summary>
        internal const int ParkCheckFrames = 2;
        /// <summary>A park queue older than this many frames means LiftParkSystem is not running.</summary>
        internal const int ParkEmitterTimeoutFrames = 3;


        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private ChairPinSystem m_ChairPin;
        private LiftRespaceSystem m_Respace;   // Carriers its load-time re-place deletes are no removal (Explains)
        private Game.UI.NameSystem m_NameSystem;
        private LiftTowerFitSystem m_TowerFit;     // fits new / changed lines (writes at Modification1 of a later frame)
        private LiftTowerDiagSystem m_TowerDiag;   // read-only tower log, fed after each build and printed on DumpCensus
        private TowerNumberTileSystem m_TowerNumbers;   // per-tower number tiles, fed after each build and reconciled once quiet
        private TrainPitchSystem m_TrainPitch;          // line towers' sheave train pitch, fed after each build
        private LiftClearanceSystem m_Clearance;        // low spans (hub row LiftLowSpan), fed after each build
        private SkiGroomerSystem m_Groomers;            // trail groomers keep off the lift lines along their trail, fed after each build

        private EntityQuery m_EdgeProbe, m_NodeProbe, m_StationProbe, m_DeletedObjectProbe, m_DeletedLaneProbe;
        private EntityQuery m_EdgeQuery, m_StationQuery;


        private readonly LiftCensus m_Census = new LiftCensus();
        private readonly List<LiftCensus.Edge> m_Edges = new List<LiftCensus.Edge>();
        private readonly List<LiftCensus.Node> m_Nodes = new List<LiftCensus.Node>();
        private readonly List<LiftCensus.Station> m_Stations = new List<LiftCensus.Station>();
        private readonly List<Entity> m_StationEntities = new List<Entity>();
        private readonly List<LiftCensus.Event> m_Events = new List<LiftCensus.Event>();
        private readonly Dictionary<Entity, int> m_StationIndex = new Dictionary<Entity, int>();
        private readonly HashSet<Entity> m_NodeSeen = new HashSet<Entity>();

        // The scope (Harvest): the lift edges and stations of the last build, plus the ones the probes saw Created / Updated since. A build
        // re-reads only these unless a Created line edge / station or the load asks for the city walk (m_CityWalkDue, PerfScaleRules).
        private readonly List<Entity> m_ScopeEdges = new List<Entity>();
        private readonly List<Entity> m_ScopeStations = new List<Entity>();
        private readonly HashSet<Entity> m_ScopeEdgeAdds = new HashSet<Entity>();
        private readonly HashSet<Entity> m_ScopeStationAdds = new HashSet<Entity>();
        private readonly HashSet<Entity> m_ScopeSeen = new HashSet<Entity>();
        private readonly List<StationIn> m_StationScratch = new List<StationIn>();
        private readonly List<EdgeIn> m_EdgeScratch = new List<EdgeIn>();
        private bool m_ScopeValid;      // a city walk ran this load
        private bool m_CityWalkDue;     // a Created line edge / station since the last build
        private int m_WatchdogBuilds;   // watchdog builds this load; every PerfScaleRules.CensusAuditEvery-th one walks the city (the audit)
        private readonly HashSet<Entity> m_AuditKnown = new HashSet<Entity>();
        private ComponentLookup<Transform> m_TransformLookup;   // the scope walk: read-only, no main-thread wait
        private ComponentLookup<Curve> m_CurveLookup;
        /// <summary>Builds this load that walked the city / read only the scope (dev tab, [cost] line).</summary>
        public int CityHarvests, ScopedHarvests;

        private struct DeletedEdge
        {
            public Entity Edge, Start, End;
            public float LengthM;
            public float3 StartPos, EndPos;
            public bool StartGone, EndGone;
            public int PrevRow;
        }
        private readonly List<DeletedEdge> m_DeletedEdges = new List<DeletedEdge>();
        private readonly Dictionary<Entity, int> m_GoneChairsByOwner = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, int> m_GoneTowersByOwner = new Dictionary<Entity, int>();
        private readonly HashSet<Entity> m_DeletedMarkerNodes = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> m_RemovedChairs = new Dictionary<Entity, int>();   // owner edge → chairs
        private readonly List<Entity> m_RemovedTowers = new List<Entity>();                        // owner nodes
        private readonly List<Entity> m_RemovedLanes = new List<Entity>();                         // owner edges
        private readonly HashSet<int> m_RowsWithRemoved = new HashSet<int>();

        private long m_Frame;
        private long m_LastBuildFrame;
        private long m_RunFramesSinceBuild;   // sim frames since the last build (the watchdog's clock)
        private uint m_LastSimFrame;
        private bool m_InitialBuild;
        private bool m_CoalescePending;
        private string m_RequestedWhy;   // RequestBuild's reason, for the next coalesced build

        private readonly Dictionary<Entity, Transform> m_StationTransforms = new Dictionary<Entity, Transform>();

        private readonly List<Entity> m_ParkQueue = new List<Entity>();
        private readonly HashSet<Entity> m_Parked = new HashSet<Entity>();
        private readonly List<Entity> m_ParkCheckEdges = new List<Entity>();
        private readonly List<Entity> m_Scratch = new List<Entity>();
        private long m_ParkQueuedFrame = -1, m_ParkFlushedFrame = -1, m_ParkCheckFrame = -1;
        private int m_ParkRiders;
        private int m_ParkChairs;   // log only: every chair on the parked sections (riders or not)
        private bool m_ParkEmitterWarned;

        private struct RowCounts { public int Chairs, Towers; public uint EdgeSig; }
        private readonly Dictionary<long, RowCounts> m_RowCounts = new Dictionary<long, RowCounts>();
        private readonly List<uint> m_RowSig = new List<uint>();

        private readonly List<int> m_ServeCounts = new List<int>();                               // chords per row (reused)
        private readonly Dictionary<Entity, LiftPower> m_LastPower = new Dictionary<Entity, LiftPower>();   // per base station
        private EntityQuery m_DestroyedBuildings;
        private readonly HashSet<Entity> m_DestroyedWarned = new HashSet<Entity>();               // Once per station per load
        private readonly HashSet<Entity> m_NoConsumerWarned = new HashSet<Entity>();              // once per station per load
        private bool m_ServeLogged;                                                               // "LiftCensus [serve]" this load
        private readonly FoldedLog m_PowerLog = new FoldedLog("Lift [power]: ", "power change(s)", 10f,
            w => $"{w.Sum(0):F0} to no power, {w.Sum(1):F0} back to powered");   // "Lift [power]" lines
        // Flicker guard's transient state per base station, cleared per load with m_LastPower. An entry exists only while a Powered
        // streak runs (m_BackSince, m_StreakReadFrame) or while a NoPower episode has absorbed a flicker (m_GuardRecuts).
        private readonly Dictionary<Entity, uint> m_BackSince = new Dictionary<Entity, uint>();       // streak start (sim frame)
        private readonly Dictionary<Entity, uint> m_StreakReadFrame = new Dictionary<Entity, uint>(); // last read in a streak
        private readonly Dictionary<Entity, int> m_GuardRecuts = new Dictionary<Entity, int>();       // flickers this episode
        // The pending window (LiftServedRule.ExpirePending): the sim frame of a station's first Pending read. An entry exists only while
        // Pending
        private readonly Dictionary<Entity, uint> m_PendingSince = new Dictionary<Entity, uint>();
        private Game.Simulation.SimulationSystem m_Simulation;                                      // frameIndex (SimulationSystem.cs:68)

        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;
        private string m_LastError;

        /// <summary>Increases by one whenever the row content changed (LiftCensus.Revision).</summary>
        public int Revision => m_Census.Revision;
        public string LastEvent = "-";
        public float LastBuildMs, MaxBuildMs;
        public int Builds;
        // The harvest walks every net edge in the city, so its cost grows with the city, not the resort. The first build of a load and each
        // new maximum above CostReportMs print one "[cost]" line (at most CostLinesMax per load) for field tests.
        private const float CostReportMs = 1f;
        private const int CostLinesMax = 4;
        private int m_CostLines;

        /// <summary>The station whose Transform last changed, and when (UnityEngine.Time.frameCount). See engine notes, Frames and
        /// time.</summary>
        internal Entity LastMovedStation { get; private set; }
        internal uint LastMovedFrame { get; private set; }
        /// <summary>realtimeSinceStartup of the last move.</summary>
        internal float LastMovedRealtime { get; private set; } = float.NegativeInfinity;

        /// <summary>Resolved per load (Entity.Null until then, or when MISSING): the prefab catalog's fixed-grip line entity.</summary>
        internal Entity ChairliftPrefab => m_PrefabCatalog.LineEntity(SkiCatalog.Lifts[0]);
        internal Entity MarkerPrefab => m_PrefabCatalog.MarkerEntity;
        internal bool IsArmed => m_Armed && !m_Disabled;

        /// <summary>The rows of the last build, read in place (main thread, no copy). ResortLiftBuildSystem's hand-built match reads it.</summary>
        internal IReadOnlyList<LiftCensus.Row> CensusRows => m_Census.Rows;

        /// <summary>Adds the plan positions (base xz, top xz) of every finished lift of the last build.</summary>
        internal void LiftWays(List<float4> into)
        {
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
                if (rows[r].State == LiftCensus.State.Complete && m_StationIndex.TryGetValue(Ent(rows[r].Base), out int b) && m_StationIndex.TryGetValue(Ent(rows[r].Top), out int t) &&
                    b >= 0 && b < m_Stations.Count && t >= 0 && t < m_Stations.Count)
                    into.Add(new float4(m_Stations[b].Position.xz, m_Stations[t].Position.xz));
        }

        /// <summary>Copies every row (row order) into <paramref name="into"/> (cleared first).</summary>
        internal int CopyRows(List<LiftCensus.Row> into)
        {
            into.Clear();
            var rows = m_Census.Rows;
            for (int i = 0; i < rows.Count; i++)
                into.Add(rows[i]);
            return rows.Count;
        }

        /// <summary>The lift-line edges of the last build and their end nodes, each once, edge order (LiftLaneScope.OwnersOf). They are the
        /// entities whose Game.Net.SubLane buffers hold every lift cable lane, for ChairPinSystem's and TramShuttleSystem's lane harvests.
        /// <paramref name="into"/> is cleared first. Returns -1 (nothing copied) when the census is not armed or has not built this load.
        /// The caller then scans the city. Main thread. Allocation-free once the scratch has grown.</summary>
        internal int CopyLineOwners(List<Entity> into)
        {
            into.Clear();
            if (!IsArmed || Builds == 0)
                return -1;
            m_OwnerEdgeScratch.Clear();
            for (int i = 0; i < m_Edges.Count; i++)
            {
                LiftCensus.Edge e = m_Edges[i];
                m_OwnerEdgeScratch.Add(new LiftLaneScope.LineEdge<Entity> { Edge = Ent(e.Id), Start = Ent(e.Start), End = Ent(e.End) });
            }
            return LiftLaneScope.OwnersOf(m_OwnerEdgeScratch, into, m_OwnerSeen);
        }

        /// <summary>Every lift-line edge of the last build as a plan chord (StartPos.xz, EndPos.xz), edge order; the junction signs keep
        /// clear of them. <paramref name="into"/> is cleared first. Returns the count (0 when the census is not armed or has not built).
        /// Main thread, no allocation once grown.</summary>
        internal int CopyLineChords(List<float4> into)
        {
            into.Clear();
            if (!IsArmed || Builds == 0)
                return 0;
            for (int i = 0; i < m_Edges.Count; i++)
            {
                LiftCensus.Edge e = m_Edges[i];
                into.Add(new float4(e.StartPos.x, e.StartPos.z, e.EndPos.x, e.EndPos.z));
            }
            return into.Count;
        }

        /// <summary>Every lift-line edge of the last build (for avalanche slides) with its row's base and top station, as a plan
        /// chord (StartPos.xz, EndPos.xz). An edge whose row is unknown is left out. The three lists are cleared first and stay parallel.
        /// Returns the count (0 when the census is not armed or has not built). Main thread, at a slide only.</summary>
        internal int CopyLiftChords(List<Entity> bases, List<Entity> tops, List<float4> chords)
        {
            bases.Clear();
            tops.Clear();
            chords.Clear();
            if (!IsArmed || Builds == 0)
                return 0;
            var rows = m_Census.Rows;
            for (int i = 0; i < m_Edges.Count; i++)
            {
                LiftCensus.Edge e = m_Edges[i];
                if (!m_Census.TryGetRowOfEdge(e.Id, out int r) || r < 0 || r >= rows.Count || rows[r].Base.IsNull)
                    continue;
                bases.Add(Ent(rows[r].Base));
                tops.Add(rows[r].Top.IsNull ? Entity.Null : Ent(rows[r].Top));
                chords.Add(new float4(e.StartPos.x, e.StartPos.z, e.EndPos.x, e.EndPos.z));
            }
            return chords.Count;
        }

        /// <summary>Every Complete lift row with a base and a top station: the base station, its lift type id
        /// (SkiCatalog LiftTypeDef.Id, "" when unknown), the top station's stub-tip position (x, y, z) and the base's height. The lists are
        /// cleared first and stay parallel. Returns the count (0 when the census is not armed or has not built). Main thread, once per game
        /// hour at most (SkiHazardSystem.Storm.cs).</summary>
        internal int CopyStormLifts(List<Entity> bases, List<string> typeIds, List<float3> tops, List<float> baseYs)
        {
            bases.Clear();
            typeIds.Clear();
            tops.Clear();
            baseYs.Clear();
            if (!IsArmed || Builds == 0)
                return 0;
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                LiftCensus.Row row = rows[r];
                if (row.State != LiftCensus.State.Complete || row.Base.IsNull || row.Top.IsNull || row.Mixed)
                    continue;
                if (!m_StationIndex.TryGetValue(Ent(row.Top), out int ts) || ts < 0 || ts >= m_Stations.Count ||
                    !m_StationIndex.TryGetValue(Ent(row.Base), out int bs) || bs < 0 || bs >= m_Stations.Count)
                    continue;
                LiftTypeDef def = SkiCatalog.LiftByIndex(row.Type);
                bases.Add(Ent(row.Base));
                typeIds.Add(def != null ? def.Id : "");
                tops.Add(m_Stations[ts].StubTip);
                baseYs.Add(m_Stations[bs].StubTip.y);
            }
            return bases.Count;
        }

        private readonly List<LiftLaneScope.LineEdge<Entity>> m_OwnerEdgeScratch = new List<LiftLaneScope.LineEdge<Entity>>();
        private readonly HashSet<Entity> m_OwnerSeen = new HashSet<Entity>();

        /// <summary>The stations of the last build (entity order), for a rebuild that must not walk every building of the city
        /// (ChairPinSystem, the tram). <paramref name="into"/> is cleared first. False (nothing copied) when the census is not armed or has
        /// not built this load: the caller walks the city. A station placed or removed builds the census at once, before those readers
        /// (Mod.cs: both run after the census in Modification4B), so the list is the live set.</summary>
        internal bool CopyStations(List<Entity> into)
        {
            into.Clear();
            if (!IsArmed || Builds == 0)
                return false;
            into.AddRange(m_StationEntities);
            return true;
        }

        /// <summary>Every live static sub-object (not Deleted, not Temp) of the last build's lift edges, their end nodes and the stations, each
        /// once, entity order: the carriers (chairs, cabins, grips, carriages) without a walk over every static object of the city. The
        /// caller filters by prefab. <paramref name="into"/> is cleared first. Returns -1 (nothing copied) when the census is not armed or
        /// has not built this load: the caller walks the city. The SubObject buffers hold every chair (SubObjectReferencesSystem runs at
        /// Modification3, before Modification4B). Exists / HasComponent wait on no job. The read-only SubObject buffer read completes the
        /// writers of SubObject (SubObjectReferencesSystem at Modification3, the apply systems), which are not vehicle or citizen jobs: it
        /// costs O(lifts), not a wait on the city's moving jobs.</summary>
        internal int CopyLiftSubObjects(List<Entity> into)
        {
            into.Clear();
            if (!IsArmed || Builds == 0)
                return -1;
            EntityManager em = EntityManager;
            m_SubSeen.Clear();
            for (int i = 0; i < m_Edges.Count; i++)
            {
                LiftCensus.Edge e = m_Edges[i];
                AddSubObjects(em, Ent(e.Id), into);
                AddSubObjects(em, Ent(e.Start), into);
                AddSubObjects(em, Ent(e.End), into);
            }
            for (int i = 0; i < m_StationEntities.Count; i++)
                AddSubObjects(em, m_StationEntities[i], into);
            into.Sort(s_ByEntity);
            return into.Count;
        }

        private void AddSubObjects(EntityManager em, Entity owner, List<Entity> into)
        {
            if (owner == Entity.Null || !em.Exists(owner) ||
                !em.TryGetBuffer(owner, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return;
            for (int k = 0; k < subs.Length; k++)
            {
                Entity sub = subs[k].m_SubObject;
                if (!m_SubSeen.Add(sub) || !ScopeLive(em, sub) || !em.HasComponent<Game.Objects.Static>(sub))
                    continue;
                into.Add(sub);
            }
        }

        private readonly HashSet<Entity> m_SubSeen = new HashSet<Entity>();
        private static readonly Comparison<Entity> s_ByEntity = CompareEntity;


        /// <summary>Every census row (row order = CopyRows) as a served-rule lift. Its line chords (each lift-line edge's StartPos.xz ->
        /// EndPos.xz of the last build) are appended to <paramref name="chords"/>. Both lists are cleared first. A Complete row's
        /// base-station power is read NOW (ReadLiftPower). Returns the lift count, or 0 when the census is not armed. The first call per
        /// load writes the "LiftCensus [serve]" cost line.</summary>
        internal int CopyServeLifts(List<LiftServedRule.Lift> lifts, List<LiftServedRule.Chord> chords)
        {
            lifts.Clear();
            chords.Clear();
            if (!IsArmed)
                return 0;
            long t0 = Stopwatch.GetTimestamp();
            var rows = m_Census.Rows;

            // 1. Chords per row (an edge whose row is unknown or out of range is skipped).
            m_ServeCounts.Clear();
            for (int r = 0; r < rows.Count; r++)
                m_ServeCounts.Add(0);
            for (int i = 0; i < m_Edges.Count; i++)
            {
                if (m_Census.TryGetRowOfEdge(m_Edges[i].Id, out int r) && r >= 0 && r < rows.Count)
                    m_ServeCounts[r]++;
            }

            // 2. One Lift per row. Its slice of the chord list starts at the running sum.
            int first = 0, reads = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                LiftCensus.Row row = rows[r];
                bool complete = row.State == LiftCensus.State.Complete;
                LiftPower power = LiftPower.Unknown;
                if (complete)
                {
                    power = ReadLiftPower(Ent(row.Base));
                    reads++;
                }
                // The row's lift type's serve rule. A Mixed or untyped row reads AlongLine with radius 0 (it is Unfinished, so Serves is
                // false whatever the radius)
                LiftTypeDef def = row.Mixed ? null : SkiCatalog.LiftByIndex(row.Type);
                lifts.Add(new LiftServedRule.Lift
                {
                    Id = row.Id,
                    Base = row.Base,
                    Top = row.Top,
                    Complete = complete,
                    Power = power,
                    TopY = TopYOf(row.Top),
                    FirstChord = first,
                    ChordCount = 0,
                    Rule = def != null ? (byte)def.ServeRule : (byte)ServeRuleKind.AlongLine,
                    RadiusM = def != null ? def.ServeRadiusM : 0f,
                    TopMarginM = def != null ? def.TopMarginM : 0f,
                    TopXZ = TopXZOf(row.Top),
                    ParkLift = def != null && def.ParkLift,
                });
                first += m_ServeCounts[r];
            }

            // 3. The chords, written into each lift's slice in edge order.
            for (int c = 0; c < first; c++)
                chords.Add(default(LiftServedRule.Chord));
            for (int i = 0; i < m_Edges.Count; i++)
            {
                if (!m_Census.TryGetRowOfEdge(m_Edges[i].Id, out int r) || r < 0 || r >= rows.Count)
                    continue;
                LiftServedRule.Lift lift = lifts[r];
                chords[lift.FirstChord + lift.ChordCount] = new LiftServedRule.Chord
                {
                    A = m_Edges[i].StartPos.xz,
                    B = m_Edges[i].EndPos.xz,
                };
                lift.ChordCount++;
                lifts[r] = lift;
            }

            // Written at the first serve that has a lift row, so the line does not measure an empty city
            if (!m_ServeLogged && lifts.Count > 0)
            {
                m_ServeLogged = true;
                double ms = SkiFrameCost.Ms(t0);
                Mod.Log.Info($"LiftCensus [serve] first CopyServeLifts with lifts this load: {lifts.Count} row(s), {chords.Count} " +
                             $"chord(s), {reads} power read(s), {ms:F2} ms");
            }
            return lifts.Count;
        }

        /// <summary>The power of the lift whose base station is <paramref name="baseStation"/>, read now from its ElectricityConsumer. This
        /// is the ONLY reader of a lift station's consumer in the mod. EntityManager.TryGetComponent is the Colossal.Entities extension
        /// HasComponent + GetComponentData (EntitiesExtensions.cs:76-96 in the Colossal.Core decompile). GetComponentData completes the
        /// component's writing jobs (DispatchElectricitySystem). That is a sync point, taken per Complete row on a caller's recompute or
        /// poll, never per frame. The result is Unknown when the entity is Null, gone, or has no consumer (logged once per station per
        /// load). A value that differs from the last one read for that station is offered to m_PowerLog as a "Lift [power]" line. A first
        /// read that is NoPower is offered too. The value returned and stored is the GUARDED one (LiftServedRule.GuardPower: off at once,
        /// back after PowerBackHoldFrames of power). <paramref name="baseStation"/> is always a census row's Base, never a top
        /// station.</summary>
        internal LiftPower ReadLiftPower(Entity baseStation)
        {
            if (baseStation == Entity.Null || !EntityManager.Exists(baseStation) ||
                EntityManager.HasComponent<Deleted>(baseStation))
                return LiftPower.Unknown;
            // A destroyed base or top station stops the lift. Vanilla strips the ruin's ElectricityConsumer
            // (DestroySystem.cs:200, 1.7.0f1), which read Unknown = powered below: the lift kept running at a ruin.
            if (!m_DestroyedBuildings.IsEmptyIgnoreFilter)
            {
                bool baseDestroyed = EntityManager.HasComponent<Destroyed>(baseStation);
                bool topDestroyed = TryGetOppositeStation(baseStation, out Entity top) && EntityManager.Exists(top) &&
                                    EntityManager.HasComponent<Destroyed>(top);
                if (baseDestroyed || topDestroyed)
                {
                    if (m_DestroyedWarned.Add(baseStation))
                        Mod.Log.Info($"LiftCensus [power] base station {SkiLog.Ent(baseStation)}: {(baseDestroyed ? "the base" : "the top")} station is " +
                                     "destroyed: the lift reads no power (it stops; riders in line take the Close lift reroute)");
                    return DestroyedRules.LiftPowerOf(LiftPower.Unknown, baseDestroyed, topDestroyed);
                }
            }
            if (!TryReadConsumer(baseStation, out Game.Buildings.ElectricityConsumer consumer))   // the prefetch copy, no wait on the dispatch job
            {
                if (m_NoConsumerWarned.Add(baseStation))
                    Mod.Log.Info($"LiftCensus [power] base station {SkiLog.Ent(baseStation)} has no ElectricityConsumer — its lift " +
                                 "is treated as powered");
                return LiftPower.Unknown;
            }
            // The last value read for this station feeds the rule's hysteresis (NoPower under half, back at three quarters). A first read
            // passes Unknown
            bool known = m_LastPower.TryGetValue(baseStation, out LiftPower last);
            // With the cooldown counter: a station the first dispatch has not judged yet reads Pending (held), not Powered
            LiftPower raw = LiftServedRule.PowerOf((byte)consumer.m_Flags, consumer.m_WantedConsumption,
                                                   consumer.m_FulfilledConsumption, consumer.m_CooldownCounter,
                                                   known ? last : LiftPower.Unknown);
            uint pendingSince = m_PendingSince.TryGetValue(baseStation, out uint ps) ? ps : LiftServedRule.NoBackSince;
            uint pendingNow = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            uint pendingStart = pendingSince;
            raw = LiftServedRule.ExpirePending(raw, ref pendingSince, pendingNow, out bool pendingTimedOut);
            if (pendingSince == LiftServedRule.NoBackSince)
                m_PendingSince.Remove(baseStation);
            else
                m_PendingSince[baseStation] = pendingSince;
            LiftPower power = raw;
            int flickers = 0;
            if (known)
            {
                // The flicker guard, with the station's last EFFECTIVE value. The first read of a station this load has no history and is not
                // guarded. A station that is not NoPower and not in a streak touches no dictionary but this one TryGetValue (the identity path).
                uint now = m_Simulation.frameIndex;
                uint since = m_BackSince.TryGetValue(baseStation, out uint started) ? started : LiftServedRule.NoBackSince;
                uint before = since;
                if (since != LiftServedRule.NoBackSince && m_StreakReadFrame.TryGetValue(baseStation, out uint lastRead))
                    since = LiftServedRule.ExpireStreak(since, lastRead, now);
                power = LiftServedRule.GuardPower(raw, last, ref since, now, out bool recut);
                if (since != before)
                {
                    if (since == LiftServedRule.NoBackSince)
                    {
                        m_BackSince.Remove(baseStation);
                        m_StreakReadFrame.Remove(baseStation);
                    }
                    else
                    {
                        m_BackSince[baseStation] = since;
                    }
                }
                if (since != LiftServedRule.NoBackSince)
                    m_StreakReadFrame[baseStation] = now;
                if (recut)
                    m_GuardRecuts[baseStation] = (m_GuardRecuts.TryGetValue(baseStation, out int n) ? n : 0) + 1;
                if (last == LiftPower.NoPower && power != LiftPower.NoPower && m_GuardRecuts.TryGetValue(baseStation, out flickers))
                    m_GuardRecuts.Remove(baseStation);   // the episode ended: its count goes into the power-back line
            }
            m_LastPower[baseStation] = power;
            if (known ? last != power : power == LiftPower.NoPower || power == LiftPower.Pending)
                OfferPowerLine(baseStation, power, consumer, flickers, known ? last : LiftPower.Unknown,
                               pendingTimedOut, pendingStart == LiftServedRule.NoBackSince ? 0u : unchecked(pendingNow - pendingStart));
            return power;
        }

        /// <summary>FNV-1a of (base station Index, Version, LiftPower) over every Complete row, read now (ReadLiftPower, so a poll also
        /// logs a transition), then the row count. Power changes raise no entity event. Callers poll this at their own cadence and compare
        /// for equality. Returns 0 when the census is not armed.</summary>
        internal int ComputePowerSignature()
        {
            if (!IsArmed)
                return 0;
            ulong hash = SkiRunRatingRules.FnvOffset;
            var rows = m_Census.Rows;
            int complete = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].State != LiftCensus.State.Complete)
                    continue;
                complete++;
                LiftPower power = ReadLiftPower(Ent(rows[r].Base));
                hash = SkiRunRatingRules.Mix(hash, (uint)rows[r].Base.Index);
                hash = SkiRunRatingRules.Mix(hash, (uint)rows[r].Base.Version);
                hash = SkiRunRatingRules.Mix(hash, (uint)power);
            }
            hash = SkiRunRatingRules.Mix(hash, (uint)complete);
            return (int)(hash ^ (hash >> 32));
        }

        /// <summary>The top station's stub-tip y in the last build (the served rule's TopY). NaN when the row has no top or the top station
        /// is not in the last build.</summary>
        private float TopYOf(EntityRef top)
        {
            if (top.IsNull || !m_StationIndex.TryGetValue(Ent(top), out int s) || s < 0 || s >= m_Stations.Count)
                return float.NaN;
            return m_Stations[s].StubTip.y;
        }

        /// <summary>The top station's stub-tip xz in the last build (the TerminalsOnly rule's center and SummitServed's). NaN when the row
        /// has no top or it is not in the last build. No new Transform read: the census station's StubTip (per row
        /// StubTipLocalZ).</summary>
        private float2 TopXZOf(EntityRef top)
        {
            if (top.IsNull || !m_StationIndex.TryGetValue(Ent(top), out int s) || s < 0 || s >= m_Stations.Count)
                return new float2(float.NaN, float.NaN);
            return m_Stations[s].StubTip.xz;
        }

        /// <summary>A SkiCatalog index as the census byte. LiftCensus.NoType when out of 0..254.</summary>
        private static byte TypeByte(int liftTypeIndex)
        {
            return liftTypeIndex >= 0 && liftTypeIndex < LiftCensus.NoType ? (byte)liftTypeIndex : LiftCensus.NoType;
        }

        /// <summary>One "Lift [power]" transition through m_PowerLog (LogWindow 10 s). For Plain, the line is written now. For Summary, the
        /// fold line is written. For Fold, the transition is counted (slot 0 = to no power, slot 1 = back). <paramref name="flickers"/> =
        /// raw NoPower reads the guard absorbed this episode (named in the power-back line when &gt; 0).</summary>
        private void OfferPowerLine(Entity baseStation, LiftPower power, Game.Buildings.ElectricityConsumer consumer, int flickers,
                                    LiftPower last, bool pendingTimedOut, uint pendingFrames)
        {
            bool toNoPower = power == LiftPower.NoPower || power == LiftPower.Pending;
            // The warning bracket only while a warning bit is still set
            bool warning = ((byte)consumer.m_Flags &
                            (LiftServedRule.FlagNoElectricityWarning | LiftServedRule.FlagBottleneckWarning)) != 0;
            // The lift stops, and the flicker guard is named in both lines (the effective value is the guarded one)
            string body = power == LiftPower.Pending
                ? $"{DescribeBase(baseStation)} — power pending: no electricity dispatch has judged the station yet (wanted " +
                  $"{consumer.m_WantedConsumption}, fulfilled {consumer.m_FulfilledConsumption}, cooldown {consumer.m_CooldownCounter}, " +
                  $"flags {consumer.m_Flags}); the lift waits for it, at most {LiftServedRule.PendingMaxFrames} sim frames (then it runs)"
                : last == LiftPower.Pending && power == LiftPower.Powered
                ? (pendingTimedOut
                    ? $"{DescribeBase(baseStation)} — no electricity dispatch judged the station in {LiftServedRule.PendingMaxFrames} sim " +
                      $"frames (electricity locked?; wanted {consumer.m_WantedConsumption}, flags {consumer.m_Flags}); it runs (fail open)"
                    : $"{DescribeBase(baseStation)} — powered at its first electricity dispatch after {pendingFrames} sim frame(s) " +
                      $"(wanted {consumer.m_WantedConsumption}, fulfilled {consumer.m_FulfilledConsumption}); it runs")
                : toNoPower
                ? $"{DescribeBase(baseStation)} — no power: under half its power arrives (wanted {consumer.m_WantedConsumption}, " +
                  $"fulfilled {consumer.m_FulfilledConsumption}, flags {consumer.m_Flags}); the lift stops, counts 0 and serves no " +
                  $"run until three quarters arrive or the warning clears, held {LiftServedRule.PowerBackHoldFrames} frames against flicker"
                : $"{DescribeBase(baseStation)} — power back (wanted {consumer.m_WantedConsumption}, fulfilled " +
                  $"{consumer.m_FulfilledConsumption}{(warning ? "; the game still shows its warning" : "")}) after " +
                  $"{LiftServedRule.PowerBackHoldFrames} frames of power{(flickers > 0 ? $"; {flickers} flicker(s) absorbed" : "")}; " +
                  "it runs and serves runs again";
            m_PowerLog.Offer(body, false, toNoPower ? 1 : 0, toNoPower ? 0 : 1);
        }

        /// <summary>Describe of the row whose BASE is <paramref name="baseStation"/> (else any row touching it), for the power lines. The
        /// result is "lift (base i:v)" when no row names it.</summary>
        private string DescribeBase(Entity baseStation)
        {
            EntityRef s = Ref(baseStation);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Base == s)
                    return Describe(rows[r]);
            }
            return TryGetRowOfStation(baseStation, out LiftCensus.Row row)
                ? Describe(row)
                : $"lift (base {SkiLog.Ent(baseStation)})";
        }

        /// <summary>The row whose Id and Top are exactly these (the hub's (entity, top) pair).</summary>
        internal bool TryGetRow(Entity id, Entity top, out LiftCensus.Row row)
        {
            EntityRef i = Ref(id), t = Ref(top);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Id == i && rows[r].Top == t)
                {
                    row = rows[r];
                    return true;
                }
            }
            row = default;
            return false;
        }

        /// <summary>Every section and station of the row (id, top), a line with a gap included: what the hub's Delete lift takes away. A station that
        /// another row uses too is left out. False when no such row exists; <paramref name="pending"/>: a rebuild is due, so ask again in a later
        /// frame.</summary>
        internal bool TryCopyLift(Entity id, Entity top, List<Entity> edges, List<Entity> stations, out bool pending)
        {
            edges.Clear();
            stations.Clear();
            pending = m_CoalescePending || m_RequestedWhy != null;
            if (!IsArmed || Builds == 0 || pending)
                return false;
            EntityRef i = Ref(id), t = Ref(top);
            for (int r = 0; r < m_Census.Rows.Count; r++)
            {
                LiftCensus.Row row = m_Census.Rows[r];
                if (row.Id != i || row.Top != t)
                    continue;
                for (int k = 0; k < m_Edges.Count; k++)
                    if (m_Census.TryGetRowOfEdge(m_Edges[k].Id, out int of) && of == r)
                        edges.Add(Ent(m_Edges[k].Id));
                AddOwnStation(row.Base, stations);
                AddOwnStation(row.Top, stations);
                return true;
            }
            return false;
        }

        private readonly List<int> m_StationRows = new List<int>();

        private void AddOwnStation(EntityRef station, List<Entity> stations)
        {
            m_StationRows.Clear();
            if (m_Census.TryGetRowsOfStation(station, m_StationRows) && m_StationRows.Count == 1)
                stations.Add(Ent(station));
        }

        /// <summary>The first row (row order) whose lowest span is <paramref name="edge"/> (LiftCensus.Row.LowEdge): the hub's LiftLowSpan
        /// row sends that edge to focusLift.</summary>
        internal bool TryGetRowOfLowEdge(Entity edge, out LiftCensus.Row row)
        {
            EntityRef e = Ref(edge);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && !e.IsNull; r++)
            {
                if (rows[r].LowSpan && rows[r].LowEdge == e)
                {
                    row = rows[r];
                    return true;
                }
            }
            row = default;
            return false;
        }

        /// <summary>The node is a station's connection node (the last build's stations). LiftClearanceSystem skips the station
        /// approach.</summary>
        internal bool IsStationNode(Entity node) => node != Entity.Null && StationOfNode(node) >= 0;

        /// <summary>The role of the station whose connection node this is, or null.</summary>
        internal StationRole? RoleOfNode(Entity node)
        {
            int s = node != Entity.Null ? StationOfNode(node) : -1;
            return s < 0 ? (StationRole?)null : m_Stations[s].IsBase ? StationRole.Base : StationRole.Top;
        }

        /// <summary>The first row (row order) whose tower past its train's limits stands on <paramref name="node"/> (LiftCensus.Row.TrainNode):
        /// the hub's LiftTrainLimit row sends that node to focusLift.</summary>
        internal bool TryGetRowOfTrainNode(Entity node, out LiftCensus.Row row)
        {
            EntityRef n = Ref(node);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && !n.IsNull; r++)
            {
                if (rows[r].TrainNode == n)
                {
                    row = rows[r];
                    return true;
                }
            }
            row = default;
            return false;
        }

        /// <summary>The first row (row order) whose sharpest bent tower stands on <paramref name="node"/> (LiftCensus.Row.BendNode): the hub's
        /// LiftBend row sends that node to focusLift.</summary>
        internal bool TryGetRowOfBendNode(Entity node, out LiftCensus.Row row)
        {
            EntityRef n = Ref(node);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && !n.IsNull; r++)
            {
                if (rows[r].BendNode == n)
                {
                    row = rows[r];
                    return true;
                }
            }
            row = default;
            return false;
        }

        /// <summary>The first row (row order) whose Base or Top is this station.</summary>
        internal bool TryGetRowOfStation(Entity station, out LiftCensus.Row row)
        {
            EntityRef s = Ref(station);
            var rows = m_Census.Rows;
            if (!s.IsNull)
            {
                for (int r = 0; r < rows.Count; r++)
                {
                    if (rows[r].Base == s || rows[r].Top == s)
                    {
                        row = rows[r];
                        return true;
                    }
                }
            }
            row = default;
            return false;
        }

        /// <summary>The other station of the first row touching <paramref name="station"/> that has both stations and whose other station
        /// is still in the last build. A row may keep a removed station.</summary>
        internal bool TryGetOppositeStation(Entity station, out Entity other)
        {
            EntityRef s = Ref(station);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && !s.IsNull; r++)
            {
                LiftCensus.Row row = rows[r];
                if (row.Base.IsNull || row.Top.IsNull)
                    continue;
                EntityRef o = row.Base == s ? row.Top : row.Top == s ? row.Base : default;
                if (o.IsNull || !m_StationIndex.ContainsKey(Ent(o)))
                    continue;
                other = Ent(o);
                return true;
            }
            other = Entity.Null;
            return false;
        }

        /// <summary>The station is in the last build's station list (alive then).</summary>
        private bool StationInBuild(EntityRef station)
        {
            return !station.IsNull && m_StationIndex.ContainsKey(Ent(station));
        }

        /// <summary>The station is Base or Top of a Complete row.</summary>
        internal bool IsOnCompleteRow(Entity station)
        {
            EntityRef s = Ref(station);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
                if (rows[r].State == LiftCensus.State.Complete && (rows[r].Base == s || rows[r].Top == s))
                    return true;
            return false;
        }

        /// <summary>A lift line joins this station, finished or not.</summary>
        internal bool CarriesLine(Entity station)
        {
            EntityRef s = Ref(station);
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && !s.IsNull; r++)
                if (rows[r].Sections > 0 && (rows[r].Base == s || rows[r].Top == s))
                    return true;
            return false;
        }

        /// <summary>Stations of the last build (positions may lag a moving station by up to CoalesceFrames). The aid reads live Transforms
        /// for the pair it uses.</summary>
        internal int StationCount => m_StationEntities.Count;

        /// <summary>The station entities and prefabs for a per-pass reader (without it the icon and power-cue passes would scan every
        /// building). From the last build when it is current: armed, built this load, and no build pending (a station placed, moved or
        /// removed sets the pending flag in Modification4B, before the readers run). Otherwise from <paramref name="fallback"/>, the
        /// caller's building query. <paramref name="requireSubNet"/> keeps only stations with a Game.Net.SubNet buffer (the fallback
        /// query's own filter). Both arrays are Allocator.Temp, the caller disposes them. Main thread.</summary>
        internal static void StationArrays(LiftCensusSystem census, EntityManager em, EntityQuery fallback, bool requireSubNet,
                                           out NativeArray<Entity> entities, out NativeArray<PrefabRef> prefabs)
        {
            if (census == null || !census.IsArmed || census.Builds == 0 || census.m_CoalescePending || census.m_RequestedWhy != null)
            {
                entities = fallback.ToEntityArray(Allocator.Temp);
                prefabs = fallback.ToComponentDataArray<PrefabRef>(Allocator.Temp);
                return;
            }
            List<Entity> list = census.m_StationEntities;
            var e = new NativeList<Entity>(list.Count, Allocator.Temp);
            var p = new NativeList<PrefabRef>(list.Count, Allocator.Temp);
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Entity s = list[i];
                    if (!em.Exists(s) || em.HasComponent<Deleted>(s) || !em.HasComponent<PrefabRef>(s) ||
                        (requireSubNet && !em.HasBuffer<Game.Net.SubNet>(s)))
                        continue;
                    e.Add(s);
                    p.Add(em.GetComponentData<PrefabRef>(s));
                }
                entities = e.ToArray(Allocator.Temp);
                prefabs = p.ToArray(Allocator.Temp);
            }
            finally
            {
                e.Dispose();
                p.Dispose();
            }
        }

        /// <summary>The lift-line edges of the last build (edge order; station-owned stubs of a lift-line prefab included, as the build's
        /// edge query has no Owner filter), for a per-pass reader that must not walk every net edge (LiftPowerCueSystem).
        /// <paramref name="into"/> is cleared first. False (nothing copied) when the build is not current, the same rule as StationArrays:
        /// not armed, not built this load, or a build pending. The caller then walks the city. Main thread, no ECS read.</summary>
        internal bool CopyLiftEdges(List<Entity> into)
        {
            into.Clear();
            if (!IsArmed || Builds == 0 || m_CoalescePending || m_RequestedWhy != null)
                return false;
            for (int i = 0; i < m_Edges.Count; i++)
                into.Add(Ent(m_Edges[i].Id));
            return true;
        }

        internal Entity StationEntityAt(int i) => m_StationEntities[i];
        internal LiftCensus.Station StationAt(int i) => m_Stations[i];

        /// <summary>Station prefab to base (true) / top (false), from the catalog row's Role. False for a non-station prefab.</summary>
        internal bool TryGetStationKind(Entity prefab, out bool isBase)
        {
            if (m_PrefabCatalog.TryGetStation(prefab, out StationDef def))
            {
                isBase = def.Role == StationRole.Base;
                return true;
            }
            isBase = false;
            return false;
        }

        /// <summary>Station prefab to its catalog row (role, lift type, stub tip, bullwheel) for the stats system and the alignment aid.
        /// False for a non-station prefab. Main thread. Use it from event-time callers. A loop over every building fetches
        /// SkiPrefabCatalogSystem.StationDefs once instead.</summary>
        internal bool TryGetStationDef(Entity stationPrefab, out StationDef def)
        {
            return m_PrefabCatalog.TryGetStation(stationPrefab, out def) && def != null;
        }

        internal int ParkQueueCount => m_ParkQueue.Count;
        internal Entity ParkQueueAt(int i) => m_ParkQueue[i];

        /// <summary>A build within the coalesce window (TrainPitchSystem: the towers past their train's limits changed after the census
        /// that fed it, so the rows re-measure them).</summary>
        internal void RequestBuild(string why)
        {
            m_CoalescePending = true;
            m_RequestedWhy = why;
        }

        /// <summary>Called by LiftParkSystem (UIUpdate, same frame) after it created the events.</summary>
        internal void OnParkFlushed(int created)
        {
            if (created > 0)
            {
                // Accumulate: a second park before the first check is checked with it.
                m_ParkCheckEdges.AddRange(m_ParkQueue);
                m_ParkFlushedFrame = m_Frame;
                m_ParkCheckFrame = m_Frame + ParkCheckFrames;
            }
            else if (m_ParkCheckFrame < 0)
            {
                m_ParkRiders = m_ParkChairs = 0;   // every queued section was deleted meanwhile and no check is pending
            }
            m_ParkQueue.Clear();
            m_ParkQueuedFrame = -1;
        }


        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Respace = World.GetOrCreateSystemManaged<LiftRespaceSystem>();
            // Any destroyed building in the city (vanilla disasters, avalanche slides). Empty almost always: ReadLiftPower checks
            // its stations only when it is not (IsEmptyIgnoreFilter, no sync).
            m_DestroyedBuildings = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Destroyed>(),
                ComponentType.Exclude<Deleted>());
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            m_TowerDiag = World.GetOrCreateSystemManaged<LiftTowerDiagSystem>();
            m_TowerFit = World.GetOrCreateSystemManaged<LiftTowerFitSystem>();
            m_TowerNumbers = World.GetOrCreateSystemManaged<TowerNumberTileSystem>();
            m_TrainPitch = World.GetOrCreateSystemManaged<TrainPitchSystem>();
            m_Clearance = World.GetOrCreateSystemManaged<LiftClearanceSystem>();
            m_Groomers = World.GetOrCreateSystemManaged<SkiGroomerSystem>();
            // The guard's clock: the simulation frame (SimulationSystem.cs:68)
            m_Simulation = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();

            m_EdgeProbe = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_NodeProbe = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.Node>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_StationProbe = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            // Static keeps moving objects (vehicles, cims) out: they despawn with Deleted every frame.
            m_DeletedObjectProbe = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Objects.Static>(), ComponentType.ReadOnly<Owner>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Deleted>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_DeletedLaneProbe = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Net.Lane>(), ComponentType.ReadOnly<Game.Net.UtilityLane>(),
                    ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Deleted>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_EdgeQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Net.Edge>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Curve>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_StationQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Buildings.Building>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_TransformLookup = GetComponentLookup<Transform>(isReadOnly: true);
            m_CurveLookup = GetComponentLookup<Curve>(isReadOnly: true);
            CreatePowerPrefetch();

            Mod.Log.Info($"{nameof(LiftCensusSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = false;
            m_Disabled = false;
            m_LastError = null;
            m_Census.Reset();
            m_Frame = 0;
            m_LastBuildFrame = 0;
            m_RunFramesSinceBuild = 0;
            m_CoalescePending = false;
            m_InitialBuild = false;
            m_StationTransforms.Clear();
            LastMovedStation = Entity.Null;
            LastMovedFrame = 0;
            LastMovedRealtime = float.NegativeInfinity;
            m_ParkQueue.Clear();
            m_Parked.Clear();
            m_ParkCheckEdges.Clear();
            m_ParkQueuedFrame = m_ParkFlushedFrame = m_ParkCheckFrame = -1;
            m_ParkRiders = m_ParkChairs = 0;
            m_ParkEmitterWarned = false;
            m_RowCounts.Clear();
            m_LastNotes = null;
            LastEvent = "-";
            LastBuildMs = MaxBuildMs = 0f;
            Builds = 0;
            m_CostLines = 0;
            ClearScope();
            ClearSnapshot();
            // No power read of the previous city remains (the fold was flushed in OnGamePreload)
            m_ServeCounts.Clear();
            m_LastPower.Clear();
            ResetPowerPrefetch();
            // The guard's state is transient: nothing survives a load
            m_BackSince.Clear();
            m_StreakReadFrame.Clear();
            m_GuardRecuts.Clear();
            m_PendingSince.Clear();
            m_NoConsumerWarned.Clear();
            m_DestroyedWarned.Clear();
            m_ServeLogged = false;
            m_PowerLog.Reset();
            if (mode != GameMode.Game)
                return;

            // The prefab catalog resolves per load (at the first catalog call after this load's preload). Every use reads its views
            m_Armed = true;
            m_InitialBuild = true;   // the baseline build (and the ARM line) run at the first update
        }

        /// <summary>A load (or leaving to the menu) writes the folded "Lift [power]" changes of the city being left. Never throws:
        /// GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                m_PowerLog.Flush();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"LiftCensus: folded power lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload. The world's systems are destroyed while the logger still lives (LogWindow.cs
        /// engine notes), so the folded power lines are written here. Teardown must never throw: a failed write is dropped.</summary>
        protected override void OnDestroy()
        {
            try
            {
                m_PowerLog.Flush();
            }
            catch (Exception)
            {
                // nothing left to report to
            }
            DisposePowerPrefetch();
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftCensusSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                // The end of a "Lift [power]" burst is written at most LogWindowS after the last line, whoever read the power. Per frame: one int
                // compare while nothing is folded.
                m_PowerLog.Tick();
                if (!m_Armed || m_Disabled)
                    return;
                m_Frame++;
                SettlePowerPrefetch();
                // The watchdog's clock counts sim frames: no paused watchdog builds, and the same real-time pace at any frame rate
                m_RunFramesSinceBuild += PerfScaleRules.SimFramesAdvanced(m_Simulation.frameIndex, ref m_LastSimFrame);
                // No lift line of the catalog resolved this load. The line names SkiCatalog.Lifts[*].LinePrefab
                if (m_PrefabCatalog.LiftLinePrefabSet.Count == 0)
                {
                    if (m_InitialBuild)
                    {
                        m_InitialBuild = false;
                        // The expected line(s) are named. The pending ones are listed (never `!!!` alone)
                        Mod.Log.Error($"!!! LiftCensus [arm]: net prefab '{LineNames()}' not found — the lift census, " +
                                      "section logs, park and the hub's lift rows are inactive this load (pending, not " +
                                      $"imported yet: {PendingLineNames()})");
                    }
                    return;
                }

                ParkFollowUps();

                bool immediate = false, coalesced = false;
                string why = null;
                ProbeNet(m_EdgeProbe, isEdge: true, ref immediate, ref coalesced, ref why);
                ProbeNet(m_NodeProbe, isEdge: false, ref immediate, ref coalesced, ref why);
                ProbeStations(ref immediate, ref coalesced, ref why);
                ProbeDeletedObjects(ref immediate, ref why);
                ProbeDeletedLanes(ref immediate, ref why);

                if (m_InitialBuild)
                {
                    m_InitialBuild = false;
                    BuildCensus("load", baseline: true);
                }
                else if (immediate)
                {
                    BuildCensus(why ?? "lift edited", baseline: false);
                }
                else
                {
                    if (coalesced)
                        m_CoalescePending = true;
                    if (m_CoalescePending && m_Frame - m_LastBuildFrame >= CoalesceFrames)
                        BuildCensus(why ?? m_RequestedWhy ?? "coalesced edits", baseline: false);
                    else if (m_RunFramesSinceBuild >= WatchdogFrames && m_Census.Rows.Count > 0)
                        BuildCensus("watchdog", baseline: false, audit: PerfScaleRules.CensusAuditDue(++m_WatchdogBuilds));
                }
                SchedulePowerPrefetch();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_LastError = e.ToString();
                m_ParkQueue.Clear();
                m_Error.Fail(nameof(LiftCensusSystem), " — lift census, section logs and park disabled until the next game load (chairs " +
                                                       "keep moving: ChairPinSystem is unaffected). Please report this stack", e);
            }
            finally
            {
                ClearSnapshot();
            }
        }


        private void ProbeNet(EntityQuery probe, bool isEdge, ref bool immediate, ref bool coalesced, ref string why)
        {
            if (probe.IsEmptyIgnoreFilter)
                return;
            // The catalog's lift lines and marker, fetched ONCE before the chunk loop
            HashSet<Entity> lines = m_PrefabCatalog.LiftLinePrefabSet;
            Entity marker = m_PrefabCatalog.MarkerEntity;
            var chunks = probe.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                var createdHandle = GetComponentTypeHandle<Created>(isReadOnly: true);
                var deletedHandle = GetComponentTypeHandle<Deleted>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    bool created = chunks[c].Has(ref createdHandle);
                    bool deleted = chunks[c].Has(ref deletedHandle);
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity prefab = prefabs[i].m_Prefab;
                        if (lines.Contains(prefab))
                        {
                            // The scope of the next build (Harvest): a new line entity makes it walk the city once
                            if (created)
                                m_CityWalkDue = true;
                            if (isEdge && !deleted)
                                m_ScopeEdgeAdds.Add(entities[i]);
                            if (created || deleted)
                            {
                                immediate = true;
                                if (why == null)
                                    why = deleted ? "section deleted" : "section drawn";
                                if (deleted && isEdge)
                                    SnapshotDeletedEdge(entities[i]);
                            }
                            else
                            {
                                coalesced = true;
                            }
                        }
                        else if (isEdge && deleted && prefab == marker && marker != Entity.Null &&
                                 EntityManager.TryGetComponent<Game.Net.Edge>(entities[i], out var stub))
                        {
                            m_DeletedMarkerNodes.Add(stub.m_Start);
                            m_DeletedMarkerNodes.Add(stub.m_End);
                        }
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        private void SnapshotDeletedEdge(Entity edge)
        {
            var d = new DeletedEdge { Edge = edge, PrevRow = -1 };
            if (EntityManager.TryGetComponent<Game.Net.Edge>(edge, out var topo))
            {
                d.Start = topo.m_Start;
                d.End = topo.m_End;
                d.StartGone = !EntityManager.Exists(topo.m_Start) || EntityManager.HasComponent<Deleted>(topo.m_Start);
                d.EndGone = !EntityManager.Exists(topo.m_End) || EntityManager.HasComponent<Deleted>(topo.m_End);
                if (EntityManager.TryGetComponent<Game.Net.Node>(topo.m_Start, out var a)) d.StartPos = a.m_Position;
                if (EntityManager.TryGetComponent<Game.Net.Node>(topo.m_End, out var b)) d.EndPos = b.m_Position;
            }
            if (EntityManager.TryGetComponent<Curve>(edge, out var curve))
                d.LengthM = curve.m_Length;
            // Its row in the census as it stands BEFORE this frame's build (= PreviousRows after it).
            if (m_Census.TryGetRowOfEdge(Ref(edge), out int row))
                d.PrevRow = row;
            m_DeletedEdges.Add(d);
        }

        private void ProbeStations(ref bool immediate, ref bool coalesced, ref string why)
        {
            if (m_StationProbe.IsEmptyIgnoreFilter)
                return;
            // The catalog's station set, fetched ONCE before the chunk loop (every updated building passes through it)
            HashSet<Entity> stationPrefabs = m_PrefabCatalog.StationPrefabSet;
            if (stationPrefabs.Count == 0)
                return;
            var chunks = m_StationProbe.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                var transformHandle = GetComponentTypeHandle<Transform>(isReadOnly: true);
                var createdHandle = GetComponentTypeHandle<Created>(isReadOnly: true);
                var deletedHandle = GetComponentTypeHandle<Deleted>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    bool created = chunks[c].Has(ref createdHandle);
                    bool deleted = chunks[c].Has(ref deletedHandle);
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    var transforms = chunks[c].GetNativeArray(ref transformHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (!stationPrefabs.Contains(prefabs[i].m_Prefab))
                            continue;
                        Entity station = entities[i];
                        if (deleted)
                        {
                            m_StationTransforms.Remove(station);
                            immediate = true;
                            if (why == null) why = "station removed";
                            continue;
                        }
                        Transform t = transforms[i];
                        m_ScopeStationAdds.Add(station);   // the scope of the next build (Harvest)
                        if (created)
                        {
                            m_CityWalkDue = true;
                            m_StationTransforms[station] = t;
                            immediate = true;
                            if (why == null) why = "station placed";
                            continue;
                        }
                        if (!m_StationTransforms.TryGetValue(station, out Transform last))
                        {
                            m_StationTransforms[station] = t;   // first sight this load: not a move
                            continue;
                        }
                        if (last.m_Position.Equals(t.m_Position) && last.m_Rotation.Equals(t.m_Rotation))
                            continue;   // Updated without a move (e.g. the reconnect poke's echo)
                        m_StationTransforms[station] = t;
                        LastMovedStation = station;
                        LastMovedFrame = (uint)UnityEngine.Time.frameCount;
                        LastMovedRealtime = UnityEngine.Time.realtimeSinceStartup;
                        coalesced = true;
                        if (why == null) why = "station moved";
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        private void ProbeDeletedObjects(ref bool immediate, ref string why)
        {
            if (m_DeletedObjectProbe.IsEmptyIgnoreFilter)
                return;
            // The catalog's lift lines and carriers, fetched ONCE before the chunk loop
            HashSet<Entity> lines = m_PrefabCatalog.LiftLinePrefabSet;
            IReadOnlyDictionary<Entity, float> carriers = m_PrefabCatalog.CarrierGripTops;
            var chunks = m_DeletedObjectProbe.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var ownerHandle = GetComponentTypeHandle<Owner>(isReadOnly: true);
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var owners = chunks[c].GetNativeArray(ref ownerHandle);
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    for (int i = 0; i < owners.Length; i++)
                    {
                        Entity owner = owners[i].m_Owner;
                        if (owner == Entity.Null || !EntityManager.Exists(owner) ||
                            !EntityManager.TryGetComponent<PrefabRef>(owner, out var ownerPrefab) ||
                            !lines.Contains(ownerPrefab.m_Prefab))
                            continue;   // not a chair / tower of our lift line
                        bool isChair = carriers.ContainsKey(prefabs[i].m_Prefab);
                        if (EntityManager.HasComponent<Deleted>(owner))
                        {
                            // Went WITH its section / node: the snapshot of the section-deleted line.
                            var map = isChair ? m_GoneChairsByOwner : m_GoneTowersByOwner;
                            map.TryGetValue(owner, out int n);
                            map[owner] = n + 1;
                            continue;
                        }
                        if (EntityManager.HasComponent<Created>(owner) || EntityManager.HasComponent<Updated>(owner))
                            continue;   // vanilla re-seat / regeneration of a section being edited
                        if (m_Respace != null && m_Respace.Explains(owner))
                            continue;   // The load-time re-place at the current spacing (LiftRespaceSystem)
                        // Owner alive and untouched this frame: removed by another tool.
                        if (isChair)
                        {
                            m_RemovedChairs.TryGetValue(owner, out int n);
                            m_RemovedChairs[owner] = n + 1;
                        }
                        else
                        {
                            m_RemovedTowers.Add(owner);
                        }
                        immediate = true;
                        if (why == null) why = "removed by another tool";
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        private void ProbeDeletedLanes(ref bool immediate, ref string why)
        {
            if (m_DeletedLaneProbe.IsEmptyIgnoreFilter)
                return;
            // The catalog's lift lines, fetched ONCE
            HashSet<Entity> lines = m_PrefabCatalog.LiftLinePrefabSet;
            var chunks = m_DeletedLaneProbe.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var ownerHandle = GetComponentTypeHandle<Owner>(isReadOnly: true);
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var owners = chunks[c].GetNativeArray(ref ownerHandle);
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    for (int i = 0; i < owners.Length; i++)
                    {
                        Entity owner = owners[i].m_Owner;
                        if (owner == Entity.Null || !EntityManager.Exists(owner) ||
                            EntityManager.HasComponent<Deleted>(owner) ||
                            EntityManager.HasComponent<Created>(owner) || EntityManager.HasComponent<Updated>(owner) ||
                            !EntityManager.HasComponent<Game.Net.Edge>(owner) ||
                            !EntityManager.TryGetComponent<PrefabRef>(owner, out var ownerPrefab) ||
                            !lines.Contains(ownerPrefab.m_Prefab))
                            continue;
                        // The cable = the HV lane (same structural test as ChairPinSystem's pin).
                        if (!EntityManager.TryGetComponent<UtilityLaneData>(prefabs[i].m_Prefab, out var utility) ||
                            (utility.m_UtilityTypes & UtilityTypes.HighVoltageLine) == 0)
                            continue;
                        if (!m_RemovedLanes.Contains(owner))
                            m_RemovedLanes.Add(owner);
                        immediate = true;
                        if (why == null) why = "removed by another tool";
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        private void ClearSnapshot()
        {
            m_DeletedEdges.Clear();
            m_GoneChairsByOwner.Clear();
            m_GoneTowersByOwner.Clear();
            m_DeletedMarkerNodes.Clear();
            m_RemovedChairs.Clear();
            m_RemovedTowers.Clear();
            m_RemovedLanes.Clear();
        }


        /// <summary>Per load: no scope yet (the load's baseline build walks the city).</summary>
        private void ClearScope()
        {
            m_ScopeEdges.Clear();
            m_ScopeStations.Clear();
            m_ScopeEdgeAdds.Clear();
            m_ScopeStationAdds.Clear();
            m_ScopeValid = false;
            m_CityWalkDue = true;
            CityHarvests = ScopedHarvests = 0;
            m_WatchdogBuilds = 0;
        }

        private void BuildCensus(string why, bool baseline, bool audit = false)
        {
            long t0 = Stopwatch.GetTimestamp();
            bool walkCity = PerfScaleRules.CensusWalksCity(baseline, m_CityWalkDue, m_ScopeValid);
            // The audit: a city walk every Nth watchdog build. It finds a lift edge / station that came without a Created tag (another mod
            // that instantiates entities directly). It waits on no job (the chunk reads of HarvestCity take no dependency).
            bool auditWalk = audit && !walkCity;
            m_AuditKnown.Clear();
            if (auditWalk)
            {
                for (int i = 0; i < m_ScopeEdges.Count; i++)
                    m_AuditKnown.Add(m_ScopeEdges[i]);
                for (int i = 0; i < m_ScopeStations.Count; i++)
                    m_AuditKnown.Add(m_ScopeStations[i]);
                m_AuditKnown.UnionWith(m_ScopeEdgeAdds);
                m_AuditKnown.UnionWith(m_ScopeStationAdds);
                walkCity = true;
            }
            Harvest(walkCity);
            if (auditWalk)
            {
                int missed = 0;
                for (int i = 0; i < m_Edges.Count; i++)
                    if (!m_AuditKnown.Contains(Ent(m_Edges[i].Id)))
                        missed++;
                for (int i = 0; i < m_StationEntities.Count; i++)
                    if (!m_AuditKnown.Contains(m_StationEntities[i]))
                        missed++;
                if (missed > 0)
                    Mod.Log.Info($"Census [audit] the periodic city walk found {missed} lift edge(s) / station(s) the Created probes had missed " +
                                 $"(watchdog build {m_WatchdogBuilds}); they are in the census now");
                m_AuditKnown.Clear();
            }
            long t1 = Stopwatch.GetTimestamp();
            m_Census.Build(m_Edges, m_Nodes, m_Stations, m_Events);
            m_LastBuildFrame = m_Frame;
            m_RunFramesSinceBuild = 0;
            m_CoalescePending = false;
            m_RequestedWhy = null;
            Builds++;
            LastBuildMs = (float)SkiFrameCost.Ms(t0);
            SkiPerfMeter.Pass(PerfPass.CensusBuild, LastBuildMs);
            bool newMax = LastBuildMs > MaxBuildMs;
            if (newMax)
                MaxBuildMs = LastBuildMs;
            if (m_CostLines < CostLinesMax && (Builds == 1 || (newMax && LastBuildMs > CostReportMs)))
            {
                m_CostLines++;
                double harvestMs = SkiFrameCost.TicksMs(t1 - t0);
                Mod.Log.Info($"Census [cost] build {Builds} ({why}): {LastBuildMs:F2} ms, of it harvest {harvestMs:F2} ms " +
                             (walkCity ? $"over {m_EdgeQuery.CalculateEntityCount()} city net edge(s)" : "over the lifts only (scope)") +
                             $" for {m_Edges.Count} lift edge(s); {CityHarvests} city walk(s), {ScopedHarvests} scoped this load; max this load " +
                             $"{MaxBuildMs:F2} ms" + (m_CostLines == CostLinesMax ? " (last [cost] line this load)" : ""));
            }

            ComputeRowSignatures();
            if (baseline)
            {
                LogArm();
            }
            else
            {
                AppendRemovedEvents();
                MarkRespacedRows();
                LogEvents(why);
                LogUnexplainedDrops(why);
                if (m_Census.LastBuildChangedTopology)
                    m_ChairPin.RequestImmediateRebuild("lift topology");
            }
            PruneParked();
            StoreRowCounts();
            ResortPresence.SetLifts(m_Census.Rows.Count);   // the resort-present bit (ResortPresence header): lifts of ours
            // Hand LiftTowerDiagSystem (read-only diagnostic) this build's line edges. It queues lines whose signature is new and prints
            // them after the census has been quiet. No ECS read here.
            m_TowerDiag?.OnCensusBuilt(m_Edges);
            // The same edges and nodes to LiftTowerFitSystem. It queues new signatures (station ends included) and fits them once quiet
            m_TowerFit?.OnCensusBuilt(m_Edges, m_Nodes, baseline);
            // The same edges to TowerNumberTileSystem. It renumbers and reconciles the tower number tiles once quiet
            m_TowerNumbers?.OnCensusBuilt(m_Edges);
            // The same edges to TrainPitchSystem. It pitches the rigged towers' trains to their rope lanes
            m_TrainPitch?.OnCensusBuilt(m_Edges);
            // The same edges to LiftClearanceSystem. It measures how high the carriers pass over the ground
            m_Clearance?.OnCensusBuilt(m_Edges);
            // The same edges to SkiGroomerSystem. A trail groomer's drive keeps off the lift lines that run along its trail
            m_Groomers?.OnCensusBuilt(m_Edges);
        }

        /// <summary>The build's input. A load or a build after a Created line edge / station walks the city (HarvestCity: every building and
        /// every net edge). Every other build (Updated-only edits, RequestBuild, removals, the watchdog) re-reads only the scope: the lift
        /// edges and stations of the last build plus those the probes saw Created / Updated since (HarvestScoped, O(lifts)).
        /// PerfScaleRules.CensusWalksCity decides. Both paths list stations and edges in entity order, so they give the same build.</summary>
        private void Harvest(bool walkCity)
        {
            m_Edges.Clear();
            m_Nodes.Clear();
            m_Stations.Clear();
            m_StationEntities.Clear();
            m_StationIndex.Clear();
            m_NodeSeen.Clear();
            m_StationScratch.Clear();
            m_EdgeScratch.Clear();
            if (walkCity)
            {
                HarvestCity();
                CityHarvests++;
            }
            else
            {
                HarvestScoped();
                ScopedHarvests++;
            }
            m_StationScratch.Sort(s_ByStationEntity);
            for (int i = 0; i < m_StationScratch.Count; i++)
                AddStation(m_StationScratch[i]);
            m_EdgeScratch.Sort(s_ByEdgeEntity);
            for (int i = 0; i < m_EdgeScratch.Count; i++)
                AddEdge(m_EdgeScratch[i]);

            // The scope of the next build: what this one found. The probes add to it until then.
            m_ScopeStations.Clear();
            m_ScopeStations.AddRange(m_StationEntities);
            m_ScopeEdges.Clear();
            for (int i = 0; i < m_Edges.Count; i++)
                m_ScopeEdges.Add(Ent(m_Edges[i].Id));
            m_ScopeStationAdds.Clear();
            m_ScopeEdgeAdds.Clear();
            m_ScopeValid = true;
            m_CityWalkDue = false;
        }

        /// <summary>The city-wide walk: the catalog's StationDefs view over every live building, the lift-line view over every net edge.
        /// Each view is fetched ONCE before its chunk loop.</summary>
        private void HarvestCity()
        {
            IReadOnlyDictionary<Entity, StationDef> stationDefs = m_PrefabCatalog.StationDefs;
            IReadOnlyDictionary<Entity, LiftTypeDef> lineTypes = m_PrefabCatalog.LiftLineTypes;
            var chunks = m_StationQuery.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                var transformHandle = GetComponentTypeHandle<Transform>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    var transforms = chunks[c].GetNativeArray(ref transformHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (stationDefs.TryGetValue(prefabs[i].m_Prefab, out StationDef stationDef))
                            m_StationScratch.Add(new StationIn { Entity = entities[i], Def = stationDef, Transform = transforms[i] });
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }

            chunks = m_EdgeQuery.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                var edgeHandle = GetComponentTypeHandle<Game.Net.Edge>(isReadOnly: true);
                var curveHandle = GetComponentTypeHandle<Curve>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    bool any = false;
                    for (int i = 0; i < prefabs.Length && !any; i++)
                        any = lineTypes.ContainsKey(prefabs[i].m_Prefab);
                    if (!any)
                        continue;
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var edges = chunks[c].GetNativeArray(ref edgeHandle);
                    var curves = chunks[c].GetNativeArray(ref curveHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (!lineTypes.TryGetValue(prefabs[i].m_Prefab, out LiftTypeDef lineDef) || lineDef == null)
                            continue;
                        m_EdgeScratch.Add(new EdgeIn { Entity = entities[i], Topo = edges[i], Curve = curves[i], Def = lineDef });
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        /// <summary>The scope walk: the stations and lift edges of the last build plus the probes' adds, each once. A gone, deleted or
        /// Temp entity, or one whose prefab is no longer a station / lift line, drops out. Transform and Curve are read through read-only
        /// lookups, like the city walk's chunk reads: no main-thread wait on the jobs that write them (vehicles, citizens).</summary>
        private void HarvestScoped()
        {
            IReadOnlyDictionary<Entity, StationDef> stationDefs = m_PrefabCatalog.StationDefs;
            IReadOnlyDictionary<Entity, LiftTypeDef> lineTypes = m_PrefabCatalog.LiftLineTypes;
            m_TransformLookup.Update(this);
            m_CurveLookup.Update(this);
            EntityManager em = EntityManager;

            m_ScopeSeen.Clear();
            for (int i = 0; i < m_ScopeStations.Count; i++)
                ScopeStation(m_ScopeStations[i]);
            foreach (Entity added in m_ScopeStationAdds)
                ScopeStation(added);
            m_ScopeSeen.Clear();
            for (int i = 0; i < m_ScopeEdges.Count; i++)
                ScopeEdge(m_ScopeEdges[i]);
            foreach (Entity added in m_ScopeEdgeAdds)
                ScopeEdge(added);

            void ScopeStation(Entity s)
            {
                if (!m_ScopeSeen.Add(s) || !ScopeLive(em, s) || !em.HasComponent<Game.Buildings.Building>(s) ||
                    !em.TryGetComponent(s, out PrefabRef prefab) || !stationDefs.TryGetValue(prefab.m_Prefab, out StationDef def) ||
                    !m_TransformLookup.TryGetComponent(s, out Transform t))
                    return;
                m_StationScratch.Add(new StationIn { Entity = s, Def = def, Transform = t });
            }

            void ScopeEdge(Entity e)
            {
                if (!m_ScopeSeen.Add(e) || !ScopeLive(em, e) ||
                    !em.TryGetComponent(e, out PrefabRef prefab) || !lineTypes.TryGetValue(prefab.m_Prefab, out LiftTypeDef lineDef) ||
                    lineDef == null || !em.TryGetComponent(e, out Game.Net.Edge topo) || !m_CurveLookup.TryGetComponent(e, out Curve curve))
                    return;
                m_EdgeScratch.Add(new EdgeIn { Entity = e, Topo = topo, Curve = curve, Def = lineDef });
            }
        }

        /// <summary>Alive, not Deleted, not a tool preview (the city walk's queries exclude both). Exists / HasComponent wait on no job.</summary>
        private static bool ScopeLive(EntityManager em, Entity e) =>
            e != Entity.Null && em.Exists(e) && !em.HasComponent<Deleted>(e) && !em.HasComponent<Temp>(e);

        private void AddStation(StationIn s)
        {
            Entity entity = s.Entity;
            StationDef stationDef = s.Def;
            Transform t = s.Transform;
            bool isBase = stationDef.Role == StationRole.Base;
            // Seed the move detector, so the FIRST nudge after a load already counts as a move.
            if (!m_StationTransforms.ContainsKey(entity))
                m_StationTransforms[entity] = t;
            m_StationIndex[entity] = m_Stations.Count;
            m_StationEntities.Add(entity);
            m_Stations.Add(new LiftCensus.Station
            {
                Id = Ref(entity),
                IsBase = isBase,
                Position = t.m_Position,
                // The row's own stub tip (-16 on DQ / gondola stations) and type, on its own line axis (StubTipLocalX +4.00 on the tram base's
                // 6 x 3 lot)
                StubTip = StationAlign.StubTip(t.m_Position, t.m_Rotation, stationDef.StubTipLocalZ,
                                               stationDef.StubTipLocalX),
                Axis = StationAlign.Axis(t.m_Rotation),
                Type = TypeByte(stationDef.LiftTypeIndex),
            });
        }

        private void AddEdge(EdgeIn e)
        {
            Game.Net.Edge topo = e.Topo;
            Curve curve = e.Curve;
            float3 a = EntityManager.TryGetComponent<Game.Net.Node>(topo.m_Start, out var na) ? na.m_Position : curve.m_Bezier.a;
            float3 b = EntityManager.TryGetComponent<Game.Net.Node>(topo.m_End, out var nb) ? nb.m_Position : curve.m_Bezier.d;
            LiftClearanceSystem.Low lowSpan = default;
            bool low = m_Clearance != null && m_Clearance.LowEdges.TryGetValue(e.Entity, out lowSpan);
            m_Edges.Add(new LiftCensus.Edge
            {
                Id = Ref(e.Entity),
                Start = Ref(topo.m_Start),
                End = Ref(topo.m_End),
                StartPos = a,
                EndPos = b,
                LengthM = curve.m_Length,
                Chairs = CountChairs(e.Entity),
                Type = TypeByte(e.Def.Index),
                Low = low,
                LowClearM = lowSpan.ClearM,
                LowAt = lowSpan.At,
            });
            AddNode(topo.m_Start, a);
            AddNode(topo.m_End, b);
        }

        private struct StationIn
        {
            public Entity Entity;
            public StationDef Def;
            public Transform Transform;
        }

        private struct EdgeIn
        {
            public Entity Entity;
            public Game.Net.Edge Topo;
            public Curve Curve;
            public LiftTypeDef Def;
        }

        private static int CompareEntity(Entity a, Entity b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version);
        private static readonly Comparison<StationIn> s_ByStationEntity = (a, b) => CompareEntity(a.Entity, b.Entity);
        private static readonly Comparison<EdgeIn> s_ByEdgeEntity = (a, b) => CompareEntity(a.Entity, b.Entity);

        private void AddNode(Entity node, float3 position)
        {
            if (node == Entity.Null || !m_NodeSeen.Add(node))
                return;
            m_Nodes.Add(new LiftCensus.Node
            {
                Id = Ref(node),
                Station = StationOfNode(node),
                HasTower = HasTower(node),
                Position = position,
                TrainOverDeg = m_TrainPitch != null && m_TrainPitch.TrainOver.TryGetValue(node, out float over) ? over : 0f,
            });
        }

        /// <summary>The IsStationConnectionNode rule (ChairPinSystem.cs, v1.2.2) extended to say WHICH station. Stations-first: the line
        /// reuses the station-OWNED stub node (its Owner, or its owner's owner, is a station). Line-first: the stub course reuses the
        /// line's UNOWNED node and the station's owned stub edge sits in the node's ConnectedEdge buffer.</summary>
        private int StationOfNode(Entity node)
        {
            if (EntityManager.TryGetComponent<Owner>(node, out var owner))
            {
                if (m_StationIndex.TryGetValue(owner.m_Owner, out int s))
                    return s;
                if (EntityManager.TryGetComponent<Owner>(owner.m_Owner, out var owner2) &&
                    m_StationIndex.TryGetValue(owner2.m_Owner, out s))
                    return s;
            }
            if (EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> connected))
            {
                for (int i = 0; i < connected.Length; i++)
                {
                    Entity edge = connected[i].m_Edge;
                    if (edge != Entity.Null && EntityManager.TryGetComponent<Owner>(edge, out var edgeOwner) &&
                        m_StationIndex.TryGetValue(edgeOwner.m_Owner, out int s))
                        return s;
                }
            }
            return -1;
        }

        /// <summary>Tower = any live non-chair entry of the node's SubObject buffer (towers are node
        /// sub-objects, SkiChairliftHV.Prefab:35-94, m_Placement 0).</summary>
        private bool HasTower(Entity node)
        {
            if (!EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return false;
            // The carrier view, once
            IReadOnlyDictionary<Entity, float> carriers = m_PrefabCatalog.CarrierGripTops;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity sub = subs[i].m_SubObject;
                if (!EntityManager.HasComponent<Deleted>(sub) &&
                    EntityManager.TryGetComponent<PrefabRef>(sub, out var prefab) &&
                    !carriers.ContainsKey(prefab.m_Prefab))
                    return true;
            }
            return false;
        }

        /// <summary>Chairs = chair-prefab entries of the edge's SubObject buffer (chairs ARE in it: SubObjectReferencesSystem.cs:122-138).</summary>
        private int CountChairs(Entity edge)
        {
            if (!EntityManager.TryGetBuffer(edge, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return 0;
            // The carrier view, once
            IReadOnlyDictionary<Entity, float> carriers = m_PrefabCatalog.CarrierGripTops;
            int n = 0;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity sub = subs[i].m_SubObject;
                if (!EntityManager.HasComponent<Deleted>(sub) &&
                    EntityManager.TryGetComponent<PrefabRef>(sub, out var prefab) &&
                    carriers.ContainsKey(prefab.m_Prefab))
                    n++;
            }
            return n;
        }


        /// <summary>At most this many "removed by another tool" lines per build. The rest are summed in one line (a mass removal must not
        /// flood the log).</summary>
        internal const int RemovedLinesPerBuild = 6;

        private void AppendRemovedEvents()
        {
            m_RowsWithRemoved.Clear();
            int lines = 0, suppressed = 0;
            foreach (var kv in m_RemovedChairs)
            {
                int row = RowOfEdge(kv.Key);
                m_RowsWithRemoved.Add(row);
                m_Events.Add(new LiftCensus.Event { Kind = LiftCensus.EventKind.Removed, Row = row, PrevRow = -1, Count = kv.Value });
                if (lines++ >= RemovedLinesPerBuild) { suppressed += kv.Value; continue; }
                string name = row >= 0 ? Describe(m_Census.Rows[row]) : "an unknown lift";
                LastEvent = "removed by another tool: chairs at update " + m_Frame;
                Mod.Log.Info($"Lift [removed by another tool]: {kv.Value} chair(s) of section {SkiLog.Ent(kv.Key)} on {name} — " +
                             "an honest gap until that section is next edited");
            }
            for (int i = 0; i < m_RemovedTowers.Count; i++)
            {
                Entity node = m_RemovedTowers[i];
                int row = RowOfNode(node);
                m_RowsWithRemoved.Add(row);
                m_Events.Add(new LiftCensus.Event { Kind = LiftCensus.EventKind.Removed, Row = row, PrevRow = -1, Count = 1 });
                if (lines++ >= RemovedLinesPerBuild) { suppressed++; continue; }
                string name = row >= 0 ? Describe(m_Census.Rows[row]) : "an unknown lift";
                LastEvent = "removed by another tool: tower at update " + m_Frame;
                Mod.Log.Info($"Lift [removed by another tool]: 1 tower at node {SkiLog.Ent(node)} on {name} — " +
                             "redraw a section next to it to restore it");
            }
            for (int i = 0; i < m_RemovedLanes.Count; i++)
            {
                Entity edge = m_RemovedLanes[i];
                int row = RowOfEdge(edge);
                m_RowsWithRemoved.Add(row);
                m_Events.Add(new LiftCensus.Event { Kind = LiftCensus.EventKind.Removed, Row = row, PrevRow = -1, Count = 1 });
                if (lines++ >= RemovedLinesPerBuild) { suppressed++; continue; }
                string name = row >= 0 ? Describe(m_Census.Rows[row]) : "an unknown lift";
                LastEvent = "removed by another tool: cable at update " + m_Frame;
                Mod.Log.Info($"Lift [removed by another tool]: the cable of section {SkiLog.Ent(edge)} on {name} — redraw that section");
            }
            if (suppressed > 0)
                Mod.Log.Info($"Lift [removed by another tool]: … and {suppressed} more element(s) in the same frame " +
                             $"(lines capped at {RemovedLinesPerBuild} per census)");
        }

        private void LogEvents(string why)
        {
            var rows = m_Census.Rows;
            var prev = m_Census.PreviousRows;
            for (int e = 0; e < m_Events.Count; e++)
            {
                LiftCensus.Event ev = m_Events[e];
                switch (ev.Kind)
                {
                    case LiftCensus.EventKind.SectionsDeleted:
                    {
                        LiftCensus.Row named = ev.Row >= 0 ? rows[ev.Row] : ev.PrevRow >= 0 ? prev[ev.PrevRow] : default;
                        LogSectionsDeleted(ev, named);
                        break;
                    }
                    case LiftCensus.EventKind.Opened:
                        OnOpened(ev, rows[ev.Row]);
                        break;
                    case LiftCensus.EventKind.Closed:
                    {
                        LiftCensus.Row row = rows[ev.Row];
                        UnparkRow(ev.Row);
                        LastEvent = "line closed " + SkiLog.Ent(row.Id) + " at update " + m_Frame;
                        Mod.Log.Info($"Lift [line closed]: {Describe(row)} complete{(ev.Count > 0 ? " again" : string.Empty)} — " +
                                     $"{row.LengthM:F0} m, rise {row.RiseM:F0} m, {row.Sections} section(s), {row.Chairs} chair(s)");
                        break;
                    }
                    case LiftCensus.EventKind.NewLine:
                    {
                        LiftCensus.Row row = rows[ev.Row];
                        LastEvent = "new line " + SkiLog.Ent(row.Id) + " at update " + m_Frame;
                        string where = !row.Base.IsNull ? $"from base station {SkiLog.Ent(row.Base)} — not at a top station yet"
                            : !row.Top.IsNull ? $"from top station {SkiLog.Ent(row.Top)} — not at a base station yet"
                            : $"first section {SkiLog.Ent(row.Id)} — not connected to a station yet";
                        Mod.Log.Info($"Lift [new line]: {where} ({row.Sections} section(s), {row.LengthM:F0} m)");
                        break;
                    }
                }
            }
            LogNotesIfChanged();
        }

        /// <summary>Build notes (odd topologies) are logged when the set changes, not on every build
        /// (a watchdog build of an unchanged odd lift stays silent).</summary>
        private void LogNotesIfChanged()
        {
            // One INFO line per load per node where two lift types share a node and are counted apart
            for (int n = 0; n < m_Census.NewSplits.Count; n++)
                Mod.Log.Info("[census] " + m_Census.NewSplits[n]);
            m_Census.NewSplits.Clear();   // announced: the DUMP path calls this again without a build
            string sig = m_Census.Notes.Count == 0 ? null : string.Join("\n", m_Census.Notes);
            if (sig == m_LastNotes)
                return;
            m_LastNotes = sig;
            for (int n = 0; n < m_Census.Notes.Count; n++)
                Mod.Log.Info("LiftCensus [note]: " + m_Census.Notes[n]);
        }

        private string m_LastNotes;

        private void LogSectionsDeleted(LiftCensus.Event ev, LiftCensus.Row named)
        {
            int chairs = 0, towers = 0, matched = 0;
            bool stub = false;
            var sb = new StringBuilder(96);
            m_Scratch.Clear();   // gone nodes already counted
            for (int i = 0; i < m_DeletedEdges.Count; i++)
            {
                DeletedEdge d = m_DeletedEdges[i];
                if (d.PrevRow != ev.PrevRow)
                    continue;
                matched++;
                m_GoneChairsByOwner.TryGetValue(d.Edge, out int c);
                chairs += c;
                towers += GoneTowersAt(d.Start, d.StartGone) + GoneTowersAt(d.End, d.EndGone);
                stub |= m_DeletedMarkerNodes.Contains(d.Start) || m_DeletedMarkerNodes.Contains(d.End);
                AppendDeadEnd(sb, d.Start, d.StartGone, d.StartPos);
                AppendDeadEnd(sb, d.End, d.EndGone, d.EndPos);
            }
            m_Scratch.Clear();
            string ends = sb.Length > 0 ? "; dead ends at " + sb : string.Empty;
            string went = matched > 0
                ? $"; {chairs} chair(s) and {towers} tower(s) went with it" + (stub ? " and the station's connection stub" : string.Empty)
                : "; chairs and towers not counted (the deletion was not seen in this frame)";
            LastEvent = "section deleted " + SkiLog.Ent(named.Id) + " at update " + m_Frame;
            Mod.Log.Info($"Lift [section deleted]: {Describe(named)} lost {ev.Count} section(s) ({ev.LengthM:F0} m{ends}){went}");
        }

        private int GoneTowersAt(Entity node, bool gone)
        {
            if (!gone || node == Entity.Null || m_Scratch.Contains(node))
                return 0;
            m_Scratch.Add(node);
            return m_GoneTowersByOwner.TryGetValue(node, out int n) ? n : 0;
        }

        private void AppendDeadEnd(StringBuilder sb, Entity node, bool gone, float3 pos)
        {
            if (gone || node == Entity.Null || StationOfNode(node) >= 0)
                return;   // a deleted node is no dead end. A station connection node is not one either
            if (sb.Length > 0)
                sb.Append(" and ");
            sb.Append('(').Append(pos.x.ToString("F0")).Append(',').Append(pos.z.ToString("F0")).Append(')');
        }

        private void OnOpened(LiftCensus.Event ev, LiftCensus.Row row)
        {
            int sections = 0, chairs = 0, riders = 0;
            bool moving = ChairPinSystem.MovingChairsOn;
            if (moving)
            {
                for (int i = 0; i < m_Edges.Count; i++)
                {
                    if (!m_Census.TryGetRowOfEdge(m_Edges[i].Id, out int r) || r != ev.Row)
                        continue;
                    Entity edge = Ent(m_Edges[i].Id);
                    if (!m_Parked.Add(edge))
                        continue;   // once per open episode
                    m_ParkQueue.Add(edge);
                    sections++;
                    chairs += m_Edges[i].Chairs;
                    riders += CountRiders(edge);
                }
                if (sections > 0)
                {
                    if (m_ParkQueuedFrame < 0)
                        m_ParkQueuedFrame = m_Frame;
                    m_ParkRiders += riders;
                    m_ParkChairs += chairs;
                }
            }
            // A complete lift that lost a STATION keeps its key and opens too (LiftCensus rule b). The line says which station went instead
            // of "a gap"
            bool baseGone = !row.Base.IsNull && !StationInBuild(row.Base);
            bool topGone = !row.Top.IsNull && !StationInBuild(row.Top);
            string what = baseGone && topGone ? "both stations removed"
                : baseGone ? $"base station {SkiLog.Ent(row.Base)} removed"
                : topGone ? $"top station {SkiLog.Ent(row.Top)} removed"
                : $"{ev.Count} gap(s)";
            LastEvent = (baseGone || topGone ? "station removed " : "line opened ") + SkiLog.Ent(row.Id) + " at update " + m_Frame;
            string until = baseGone || topGone ? "a station is placed and connected again" : "the gap is redrawn";
            // "parked" counts every chair on the surviving sections. The re-seat check counts the chairs that were riding. Print both: they
            // differ by design
            string tail = moving
                ? $"{chairs} chair(s) parked ({riders} were riding) on {sections} section(s); chairs stop until {until}"
                : "moving chairs are off — chairs stay where they are";
            Mod.Log.Info($"Lift [{(baseGone || topGone ? "station removed" : "line opened")}]: {Describe(row)} — {what}; {tail}");
        }

        /// <summary>Chairs of an edge that carry InterpolatedTransform (they were riding a loop).</summary>
        private int CountRiders(Entity edge)
        {
            if (!EntityManager.TryGetBuffer(edge, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return 0;
            // The carrier view, once
            IReadOnlyDictionary<Entity, float> carriers = m_PrefabCatalog.CarrierGripTops;
            int n = 0;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity sub = subs[i].m_SubObject;
                if (EntityManager.HasComponent<InterpolatedTransform>(sub) &&
                    EntityManager.TryGetComponent<PrefabRef>(sub, out var prefab) &&
                    carriers.ContainsKey(prefab.m_Prefab))
                    n++;
            }
            return n;
        }

        private void UnparkRow(int row)
        {
            for (int i = 0; i < m_Edges.Count; i++)
            {
                if (m_Census.TryGetRowOfEdge(m_Edges[i].Id, out int r) && r == row)
                    m_Parked.Remove(Ent(m_Edges[i].Id));
            }
        }

        /// <summary>Drops parked edges that left the census or whose row is no longer Open.</summary>
        private void PruneParked()
        {
            if (m_Parked.Count == 0)
                return;
            m_Scratch.Clear();
            foreach (Entity edge in m_Parked)
            {
                if (!m_Census.TryGetRowOfEdge(Ref(edge), out int r) || m_Census.Rows[r].State != LiftCensus.State.Open)
                    m_Scratch.Add(edge);
            }
            for (int i = 0; i < m_Scratch.Count; i++)
                m_Parked.Remove(m_Scratch[i]);
            m_Scratch.Clear();
        }

        private void ParkFollowUps()
        {
            // The emitter (LiftParkSystem, UIUpdate) did not take the queue: not registered / disabled.
            if (m_ParkQueue.Count > 0 && m_ParkQueuedFrame >= 0 && m_Frame - m_ParkQueuedFrame >= ParkEmitterTimeoutFrames)
            {
                if (!m_ParkEmitterWarned)
                {
                    m_ParkEmitterWarned = true;
                    Mod.Log.Warn($"Lift [park]: {m_ParkQueue.Count} section(s) waited {m_Frame - m_ParkQueuedFrame} frames for " +
                                 $"{nameof(LiftParkSystem)} (UIUpdate) — it is not running (not registered, or disabled by an " +
                                 "exception): chairs of opened lifts stay where the mover left them (logged once per load)");
                }
                m_ParkQueue.Clear();
                m_ParkQueuedFrame = -1;
                m_ParkRiders = m_ParkChairs = 0;
            }

            // The frame after the events were created: SubObjectSystem (2B) has re-seated the chairs. Pin them onto their own lanes now
            // instead of after the 30-frame cooldown.
            if (m_ParkFlushedFrame >= 0 && m_Frame == m_ParkFlushedFrame + 1 && ChairPinSystem.MovingChairsOn)
                m_ChairPin.RequestImmediateRebuild("park re-seat");

            if (m_ParkCheckFrame >= 0 && m_Frame >= m_ParkCheckFrame)
            {
                m_ParkCheckFrame = -1;
                m_ParkFlushedFrame = -1;
                int still = 0, sections = 0;
                for (int i = 0; i < m_ParkCheckEdges.Count; i++)
                {
                    Entity edge = m_ParkCheckEdges[i];
                    if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge))
                        continue;
                    sections++;
                    still += CountRiders(edge);
                }
                // "N chairs parked (R were riding)", the same pair as the line-opened line. The check itself is about the R riders (still =
                // riders left on the parked sections)
                if (m_ParkRiders > 0)
                {
                    if (still > 0)
                        Mod.Log.Warn($"Lift [park]: {still} chair(s) on parked sections were not re-seated " +
                                     $"({m_ParkChairs} chair(s) parked ({m_ParkRiders} were riding) when the line opened; " +
                                     "the SubObjectsUpdated event was not consumed?) — they stay where the mover left them");
                    else
                        Mod.Log.Info($"Lift [park]: re-seat confirmed — {m_ParkChairs} chair(s) parked ({m_ParkRiders} were " +
                                     $"riding) on {sections} section(s); the riders are back on their own sections");
                }
                m_ParkRiders = m_ParkChairs = 0;
                m_ParkCheckEdges.Clear();
            }
        }

        // ── unexplained drops (a removal whose Deleted tag we never saw) ──
        private void ComputeRowSignatures()
        {
            m_RowSig.Clear();
            for (int r = 0; r < m_Census.Rows.Count; r++)
                m_RowSig.Add(2166136261u);
            for (int i = 0; i < m_Edges.Count; i++)
            {
                if (!m_Census.TryGetRowOfEdge(m_Edges[i].Id, out int r))
                    continue;
                unchecked
                {
                    uint h = (uint)m_Edges[i].Id.Index * 2654435761u ^ (uint)m_Edges[i].Id.Version;
                    h ^= (uint)math.round(m_Edges[i].LengthM * 10f) * 40503u;
                    m_RowSig[r] += h;   // order-independent
                }
            }
        }

        /// <summary>Rows with a section the load-time respace re-placed (LiftRespaceSystem) changed their carrier count on purpose:
        /// LogUnexplainedDrops skips them, as it skips the rows of AppendRemovedEvents.</summary>
        private void MarkRespacedRows()
        {
            if (m_Respace == null)
                return;
            foreach (Entity edge in m_Respace.ExplainedEdges)
                if (m_Census.TryGetRowOfEdge(Ref(edge), out int r))
                    m_RowsWithRemoved.Add(r);
        }

        private void LogUnexplainedDrops(string why)
        {
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                LiftCensus.Row row = rows[r];
                if (row.Sections == 0 || m_RowsWithRemoved.Contains(r))
                    continue;
                if (!m_RowCounts.TryGetValue(RowKey(row), out RowCounts last) || last.EdgeSig != m_RowSig[r])
                    continue;   // the sections changed: any count change is explained by the edit
                int chairs = last.Chairs - row.Chairs, towers = last.Towers - row.Towers;
                if (chairs <= 0 && towers <= 0)
                    continue;
                LastEvent = "unexplained drop " + SkiLog.Ent(row.Id) + " at update " + m_Frame;
                Mod.Log.Info($"Lift [removed by another tool]: {Describe(row)} has {math.max(0, chairs)} chair(s) and " +
                             $"{math.max(0, towers)} tower(s) fewer than at the last census with no deletion seen " +
                             $"(found by the '{why}' census){(towers > 0 ? " — redraw a section next to a missing tower to restore it" : string.Empty)}");
            }
            m_RowsWithRemoved.Clear();
        }

        private void StoreRowCounts()
        {
            m_RowCounts.Clear();
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count && r < m_RowSig.Count; r++)
                m_RowCounts[RowKey(rows[r])] = new RowCounts { Chairs = rows[r].Chairs, Towers = rows[r].Towers, EdgeSig = m_RowSig[r] };
        }

        private static long RowKey(LiftCensus.Row row)
        {
            unchecked
            {
                return ((long)row.Id.Index << 32 | (uint)row.Id.Version) * 1000003L ^
                       ((long)row.Top.Index << 32 | (uint)row.Top.Version);
            }
        }

        /// <summary>The row a line edge belongs to, its length along the line (the hub's) and its plan length.</summary>
        internal bool TryGetRowOfLine(Entity edge, out int row, out float lengthM, out float horizontalM)
        {
            row = RowOfEdge(edge);
            lengthM = row >= 0 ? m_Census.Rows[row].LengthM : 0f;
            horizontalM = row >= 0 ? m_Census.Rows[row].HorizontalM : 0f;
            return row >= 0;
        }

        private int RowOfEdge(Entity edge)
        {
            return m_Census.TryGetRowOfEdge(Ref(edge), out int r) ? r : -1;
        }

        private int RowOfNode(Entity node)
        {
            if (EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> connected))
            {
                for (int i = 0; i < connected.Length; i++)
                {
                    int r = RowOfEdge(connected[i].m_Edge);
                    if (r >= 0)
                        return r;
                }
            }
            return -1;
        }


        private void LogArm()
        {
            int complete = 0, open = 0, unfinished = 0, stationsOnly = 0, towersRemoved = 0;
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                switch (rows[r].State)
                {
                    case LiftCensus.State.Complete: complete++; break;
                    case LiftCensus.State.Open: open++; break;
                    case LiftCensus.State.Unfinished: unfinished++; break;
                    default: stationsOnly++; break;
                }
                towersRemoved += rows[r].TowersRemoved;
            }
            // The line(s) per lift type, the marker, the station count with the base name(s) of the Role Base rows ("; roles from SkiCatalog"
            // appended)
            Entity marker = m_PrefabCatalog.MarkerEntity;
            // An EXPECTED line MISSING keeps the `!!!` line (pending lines are listed in the ARM line, never `!!!`). The all-missing case is
            // OnUpdate's `!!!` (the census is inactive).
            IReadOnlyList<LiftTypeDef> types = SkiCatalog.Lifts;
            for (int i = 0; i < types.Count; i++)
            {
                if (types[i].LineExpected && m_PrefabCatalog.LineEntity(types[i]) == Entity.Null)
                    Mod.Log.Error($"!!! LiftCensus [arm]: net prefab '{types[i].LinePrefab}' not found — {types[i].Id} lifts are " +
                                  "missing from the lift census, section logs, park and the hub's lift rows this load");
            }
            int mixedRows = 0;
            for (int r = 0; r < rows.Count; r++)
                if (rows[r].Mixed)
                    mixedRows++;
            SkiLog.Armed("LiftCensus [arm]", $"LiftCensus [arm]: lines: {ChairliftsText()}, stub " +
                         $"'{SkiCatalog.MarkerPrefab}' {(marker == Entity.Null ? "NOT FOUND (no stub note in section lines)" : SkiLog.Ent(marker))}, " +
                         $"{m_PrefabCatalog.StationPrefabSet.Count} station prefab(s) (base = {BaseStationNames()}; roles and types from SkiCatalog); coalesce {CoalesceFrames} frames, " +
                         $"watchdog {WatchdogFrames} frames, park check +{ParkCheckFrames} frames, park emitter timeout " +
                         $"{ParkEmitterTimeoutFrames} frames, removed-line cap {RemovedLinesPerBuild}/census, " +
                         $"stub tip z per station row ({StubTipsText()}; fixed-grip {StationAlign.StubTipLocalZ} m), min focus radius " +
                         $"{LiftCensus.MinFocusRadiusM} m; moving chairs {(ChairPinSystem.MovingChairsOn ? "on (park on open)" : "off (no park)")}" +
                         $"; served: run top within ServeRadiusM={LiftServedRule.ServeRadiusM:0} m of a complete lift's chords, " +
                         $"TopMarginM={LiftServedRule.TopMarginM:0} ({ServeRulesText()}); power at the base station, " +
                         $"PowerGatesService={(LiftServedRule.PowerGatesService ? "true" : "false")} " +
                         $"PowerBackHoldFrames={LiftServedRule.PowerBackHoldFrames} PowerStreakStaleFrames={LiftServedRule.PowerStreakStaleFrames}");
            Mod.Log.Info($"LiftCensus [first census]: {m_Edges.Count} section(s), {m_Nodes.Count} node(s), {m_Stations.Count} station(s) → " +
                         $"{rows.Count} row(s): {complete} complete / {open} open / {unfinished} unfinished / {stationsOnly} stations only" +
                         $"{(towersRemoved > 0 ? $", {towersRemoved} tower(s) missing" : string.Empty)}" +
                         $"{(mixedRows > 0 ? $", {mixedRows} mixing lift types" : string.Empty)}; {LastBuildMs:F2} ms");
            m_LastNotes = null;
            LogNotesIfChanged();
        }

        /// <summary>"'Copper Express' (base 119459:77 → top 119398:67)" or "lift (base … → top …)".</summary>
        private string Describe(LiftCensus.Row row)
        {
            // The live base's name, else the live top's (a key may hold a removed station)
            string name = "lift";
            if (StationInBuild(row.Base) && m_NameSystem.TryGetCustomName(Ent(row.Base), out string custom) && !string.IsNullOrEmpty(custom))
                name = "'" + custom + "'";
            else if (StationInBuild(row.Top) && m_NameSystem.TryGetCustomName(Ent(row.Top), out string topName) && !string.IsNullOrEmpty(topName))
                name = "'" + topName + "'";
            string b = row.Base.IsNull ? "none" : SkiLog.Ent(row.Base) + (StationInBuild(row.Base) ? "" : " (removed)");
            string t = row.Top.IsNull ? "none" : SkiLog.Ent(row.Top) + (StationInBuild(row.Top) ? "" : " (removed)");
            return $"{name} (base {b} → top {t})";
        }


        /// <summary>"SkiChairliftHV" (several EXPECTED lift lines: "A', 'B"). The `!!!` line wraps it in quotes. Expected lines only (a
        /// pending line is never `!!!`). The caller appends the pending ones.</summary>
        private static string LineNames()
        {
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            var names = new List<string>(lifts.Count);
            for (int i = 0; i < lifts.Count; i++)
                if (lifts[i].LineExpected)
                    names.Add(lifts[i].LinePrefab);
            return string.Join("', '", names.ToArray());
        }

        /// <summary>The pending lift lines (not imported yet), or "none".</summary>
        private static string PendingLineNames()
        {
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            var names = new List<string>(lifts.Count);
            for (int i = 0; i < lifts.Count; i++)
                if (!lifts[i].LineExpected)
                    names.Add(lifts[i].LinePrefab);
            return names.Count > 0 ? string.Join(", ", names.ToArray()) : "none";
        }

        /// <summary>"fixedGrip 'SkiChairliftHV' 812:1, detachable 'SkiDetachableHV' pending, ..." per lift type. NOT FOUND for a missing
        /// EXPECTED line, "pending" for a missing pending one.</summary>
        private string ChairliftsText()
        {
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            var sb = new StringBuilder(128);
            for (int i = 0; i < lifts.Count; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                Entity line = m_PrefabCatalog.LineEntity(lifts[i]);
                sb.Append(lifts[i].Id).Append(" '").Append(lifts[i].LinePrefab).Append("' ")
                  .Append(line != Entity.Null ? SkiLog.Ent(line) : lifts[i].LineExpected ? "NOT FOUND" : "pending");
            }
            return sb.ToString();
        }

        /// <summary>"fixedGrip -12, detachable -16, ...": each lift type's stations' stub tip z.</summary>
        private static string StubTipsText()
        {
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            var sb = new StringBuilder(96);
            for (int i = 0; i < lifts.Count; i++)
            {
                StationDef b = SkiCatalog.StationOf(i, StationRole.Base);
                if (b == null)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[i].Id).Append(' ').Append(b.StubTipLocalZ.ToString("0.##"));
            }
            return sb.ToString();
        }

        /// <summary>"fixedGrip along 150 / 15 m, ..., tram terminals 300 / 15 m": each type's serve rule.</summary>
        private static string ServeRulesText()
        {
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            var sb = new StringBuilder(128);
            for (int i = 0; i < lifts.Count; i++)
            {
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[i].Id).Append(lifts[i].ServeRule == ServeRuleKind.TerminalsOnly ? " terminals " : " along ")
                  .Append(lifts[i].ServeRadiusM.ToString("0")).Append(" / ").Append(lifts[i].TopMarginM.ToString("0")).Append(" m");
            }
            return sb.ToString();
        }

        /// <summary>"'SkiBaseStationBuilding'": every catalog station with Role Base (", "-joined).</summary>
        private static string BaseStationNames()
        {
            IReadOnlyList<StationDef> stations = SkiCatalog.Stations;
            var sb = new StringBuilder(48);
            for (int i = 0; i < stations.Count; i++)
            {
                if (stations[i].Role != StationRole.Base)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append('\'').Append(stations[i].Prefab).Append('\'');
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>Every row and build note as one block in the mod log (developer tab button).</summary>
        internal void DumpCensus(string reason)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine($"LiftCensus [dump: {reason}] armed={m_Armed} disabled={m_Disabled} revision={Revision} builds={Builds} " +
                          $"last {LastBuildMs:F2} ms max {MaxBuildMs:F2} ms; last event \"{LastEvent}\"; update {m_Frame}, last build {m_LastBuildFrame}; " +
                          $"{m_Edges.Count} section(s), {m_Nodes.Count} node(s), {m_Stations.Count} station(s); parked {m_Parked.Count}, " +
                          $"queue {m_ParkQueue.Count}; last moved {SkiLog.Ent(LastMovedStation)} at frame {LastMovedFrame}; " +
                          $"power reads: {PowerCachedReads} from the prefetch, {PowerSyncReads} through EntityManager (a station not prefetched yet)");
            var rows = m_Census.Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                LiftCensus.Row row = rows[r];
                LiftTypeDef rowDef = SkiCatalog.LiftByIndex(row.Type);   // the row's type (and Mixed)
                sb.AppendLine($"  row {r}: {Describe(row)} id {SkiLog.Ent(row.Id)} {row.State} " +
                              $"[{(rowDef != null ? rowDef.Id : "untyped")}{(row.Mixed ? ", MIXES lift types" : string.Empty)}]; " +
                              $"{row.Sections} section(s), {row.Towers} tower(s) " +
                              (row.SplitNodes > 0 ? $"[touches {row.SplitNodes} split node(s)] " : string.Empty) +
                              $"({row.TowersRemoved} missing), {row.Chairs} chair(s), {row.Gaps} gap(s){(row.HasGap ? $" at ({row.GapAt.x:F0},{row.GapAt.z:F0})" : string.Empty)}; " +
                              $"{row.LengthM:F0} m, rise {row.RiseM:F0} m, horizontal {row.HorizontalM:F0} m" +
                              (row.AlignKnown ? $", offset {row.AlignOffsetM:F2} m, yaw {row.AlignYawDeg:F2}°" : string.Empty) +
                              (row.BendDeg > 0f ? $", sharpest bend {row.BendDeg:F1}° at tower {row.BendTower} (node {SkiLog.Ent(row.BendNode)})" +
                                                  (LiftCensus.BendWarnTenths(row.BendDeg) > 0 ? " OVER the warning angle" : string.Empty) : string.Empty) +
                              (row.TrainTower > 0 ? $", tower {row.TrainTower} (node {SkiLog.Ent(row.TrainNode)}) {row.TrainOverDeg:F1}° past its train's limits" : string.Empty) +
                              (row.LowSpan ? $", carriers {row.LowClearM:F2} m above the ground between {LowEnd(row.LowFrom)} and " +
                                             $"{LowEnd(row.LowTo)} (edge {SkiLog.Ent(row.LowEdge)}) UNDER the floor" : string.Empty));
            }
            for (int n = 0; n < m_Census.Notes.Count; n++)
                sb.AppendLine("  note: " + m_Census.Notes[n]);
            for (int n = 0; n < m_Census.SplitNotes.Count; n++)
                sb.AppendLine("  note: " + m_Census.SplitNotes[n]);
            // Every base station inside the flicker guard (a Powered streak running while the effective value is NoPower), else "none".
            // Then the stations whose effective power is NoPower.
            uint dumpNow = m_Simulation != null ? m_Simulation.frameIndex : 0u;
            if (m_BackSince.Count == 0)
                sb.AppendLine("  power guard: none");
            foreach (KeyValuePair<Entity, uint> kv in m_BackSince)
            {
                int recuts = m_GuardRecuts.TryGetValue(kv.Key, out int r) ? r : 0;
                LiftPower effective = m_LastPower.TryGetValue(kv.Key, out LiftPower p) ? p : LiftPower.Unknown;
                sb.AppendLine($"  power guard: base {SkiLog.Ent(kv.Key)} raw Powered, effective {effective} for " +
                              $"{unchecked(dumpNow - kv.Value)} / {LiftServedRule.PowerBackHoldFrames} frames ({recuts} re-cut(s))");
            }
            int noPower = 0;
            var noPowerText = new StringBuilder();
            foreach (KeyValuePair<Entity, LiftPower> kv in m_LastPower)
            {
                if (kv.Value != LiftPower.NoPower)
                    continue;
                noPower++;
                if (noPowerText.Length > 0)
                    noPowerText.Append(", ");
                noPowerText.Append(SkiLog.Ent(kv.Key));
                if (m_GuardRecuts.TryGetValue(kv.Key, out int r) && r > 0)
                    noPowerText.Append(" (").Append(r).Append(" re-cut(s))");
            }
            sb.AppendLine($"  power: {m_LastPower.Count} base station(s) read this load, {noPower} without power" +
                          (noPower > 0 ? $" ({noPowerText})" : string.Empty) + $"; sim frame {dumpNow}");
            if (m_LastError != null)
                sb.AppendLine("  last error: " + m_LastError);
            Mod.Log.Info(sb.ToString().TrimEnd());
            m_TowerDiag?.DumpAll("census dump: " + reason);   // every line, per node
        }

        internal static EntityRef Ref(Entity e) => new EntityRef(e.Index, e.Version);
        private static string LowEnd(int tower) => tower > 0 ? "tower " + tower : "a station";

        internal static Entity Ent(EntityRef r) => new Entity { Index = r.Index, Version = r.Version };
    }

    // LiftParkSystem: the park emitter (why it exists: EngineNotes/LiftCensusSystem.md, "Near LiftParkSystem").
    // Mod.cs: UpdateAt<LiftParkSystem>(UIUpdate). Load-bearing: UIUpdate runs AFTER AllowBarrier<EndFrameBarrier> (SystemOrder.cs:62, :67),
    // so EndFrameBarrier.CreateCommandBuffer is allowed here (SafeCommandBufferSystem.cs:16-23). The same frame's 4B census has already
    // queued the edges. SubObjectSystem consumes the {Event, SubObjectsUpdated} entity at the next Modification2B (query :3944-3951, event
    // branch :369-381). Order within UIUpdate is not load-bearing.
    // House rules: "created" line, one ARM line per load, Game mode only, one-shot "!!!" catch that disables the emitter until the next
    // load. One command buffer per park (an event, not per frame).
    public sealed partial class LiftParkSystem : GameSystemBase
    {
        private LiftCensusSystem m_Census;
        private EndFrameBarrier m_EndFrameBarrier;
        private EntityArchetype m_EventArchetype;
        private bool m_Armed, m_Disabled;
        private ErrorLatch m_Error;

        /// <summary>Events created this load (dev tab).</summary>
        public int EventsCreated;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_EventArchetype = SubObjectRebuild.Archetype(EntityManager);
            Mod.Log.Info($"{nameof(LiftParkSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            EventsCreated = 0;
            if (m_Armed)
                SkiLog.Armed("LiftPark", "LiftPark: ARMED — parks the chairs of an opened lift: one {Event, SubObjectsUpdated} entity per " +
                             "surviving section from an EndFrameBarrier buffer at UIUpdate (consumed by SubObjectSystem at the " +
                             "next Modification2B); queue owned by LiftCensusSystem");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftParkSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (!m_Armed || m_Disabled)
                    return;
                int queued = m_Census.ParkQueueCount;
                if (queued == 0)
                    return;
                EntityCommandBuffer ecb = m_EndFrameBarrier.CreateCommandBuffer();
                int created = 0;
                for (int i = 0; i < queued; i++)
                {
                    Entity edge = m_Census.ParkQueueAt(i);
                    if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge) ||
                        !EntityManager.HasBuffer<Game.Objects.SubObject>(edge))
                        continue;   // deleted since it was queued: nothing to re-seat
                    SubObjectRebuild.Ask(ecb, m_EventArchetype, edge);
                    created++;
                }
                EventsCreated += created;
                m_Census.OnParkFlushed(created);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(LiftParkSystem), " — chairs of opened lifts are no longer parked until the next game load. Please " +
                                                     "report this stack", e);
            }
        }
    }
}
