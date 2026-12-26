// The hub's low-span warning (LiftLowSpan). It measures how high the carriers pass over the ground between two towers, on the
// line as it stands. The planner keeps carriers FloorM above the ground (LiftTowerPlanConstants: 3 m, the tram 5 m). A line can stand lower
// than that later. Two cases: a line fitted at a deeper rope sag than it was planned for (LiftTowerFitSystem raises and slides towers,
// never adds one), or terrain raised under a finished line.
// This pass measures the real rope. It samples every HV cable lane of a lift edge (the lanes the carriers ride, ChairPinSystem.TryPinChair)
// every StepM. The Curve of a lane already carries its sag. The carrier's lowest point is the rope point minus the type's CarrierDropM
// (catalog HangM). The ground is the terrain under it. Samples within StationClearM of a station end are skipped (the carriers come down to
// loading height there, and the planner's floor ramps to 0 the same way, LiftTowerPlanConstants.ApproachFloor). An edge whose lowest
// carrier passes more than TolM under the floor enters Low (TolM = LiftTowerPlanner.LowSpanTolM, the fit's keep tolerance).
// When that set changes, the pass asks LiftCensusSystem for a coalesced build. The build reads the set into LiftCensus.Edge.Low*.
// When: after each census build (its edge list), when a lift edge is Updated (a tower moved: its lanes are rebuilt this frame), and every
// RemeasureFrames (terrain raised under a line updates no lift entity). A pass measures whole edges until SliceSamples terrain samples per
// frame (about 1 us each). A new trigger mid-pass starts it over. A span that sank goes to LiftTowerFitSystem.GroundRose (its line is fitted again).
// Never: Temp or Deleted edges and lanes, the Editor. This pass changes no line itself.
// Log discipline: one line when the set changes (with the worst span), a one-shot "!!!" catch.
// Mod.cs: UpdateAfter<LiftClearanceSystem, LiftCensusSystem>(Modification4B).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using SubLane = Game.Net.SubLane;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftClearanceSystem : GameSystemBase
    {
        /// <summary>A span warns when its lowest carrier passes more than this under the floor (LiftTowerPlanner.LowSpan).
        /// The planner plans spans to exactly the floor and the fit keeps a line within KeepTolM of it, so a tighter tolerance would flag
        /// lines the planner had accepted.</summary>
        internal const float TolM = LiftTowerPlanner.LowSpanTolM;

        /// <summary>Re-measure period, frames (about 10 s at 60 fps): terrain raised under a line updates no lift entity.</summary>
        internal const int RemeasureFrames = 600;

        /// <summary>Terrain samples per frame, about 0.25 ms. Whole edges are measured until a frame reaches it. A chair edge is 40 to 80
        /// samples over its two rope lanes. A long tram span is up to 2 x 300, and it then has a frame of its own.</summary>
        internal const int SliceSamples = 256;

        /// <summary>At most this many samples per lane (a 3 km tram span at the tram's 10 m step is 300).</summary>
        internal const int MaxSamples = 400;

        /// <summary>The lowest carrier of a low span: meters above the ground (negative: below it) and where.</summary>
        internal struct Low
        {
            public float ClearM;
            public float3 At;
            // The worst sample's inputs (LiftTowerPlanner.LowSpanDetailText): rope y, the lane's end heights, the ground, and where
            // the sample lies (xz meters from the edge's start / end node, offset from the node chord).
            public float RopeY, LaneStartY, LaneEndY, GroundY, FromStartM, FromEndM, OffChordM;
            // The lane's xz length anchor to anchor, and the node chord's. A station end anchors the lane inside the station, past
            // its stub node (DQ top 3.875 m), so the lane runs longer than the chord and sags more (LiftTowerPlanner.EndAnchorRunA / B).
            public float LaneXzM, ChordXzM;
        }

        private TerrainSystem m_TerrainSystem;
        private LiftCensusSystem m_Census;
        private EntityQuery m_UpdatedEdges;
        private bool m_Armed, m_Disabled;
        private readonly CensusTrigger m_Trigger = new CensusTrigger();
        private int m_Frame, m_LastPassFrame, m_Passes;
        // The pass in progress: m_Cursor = the next edge (-1 = none), its trigger, counters and time (Stopwatch ticks, all frames / the
        // largest one).
        private int m_Cursor = -1, m_PassLanes, m_PassSamples, m_PassFrames;
        private long m_PassTicks, m_PassMaxTicks;
        private string m_PassWhy;
        private readonly Dictionary<byte, LiftTowerPlanConstants> m_Constants = new Dictionary<byte, LiftTowerPlanConstants>();
        private Dictionary<Entity, Low> m_Low = new Dictionary<Entity, Low>();
        private Dictionary<Entity, Low> m_LowNext = new Dictionary<Entity, Low>();

        /// <summary>The lift edges whose lowest carrier passes under the floor (last pass).</summary>
        internal IReadOnlyDictionary<Entity, Low> LowEdges => m_Low;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_UpdatedEdges = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            Mod.Log.Info($"{nameof(LiftClearanceSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Trigger.Reset();
            m_Low.Clear();
            m_Passes = 0;
            m_Cursor = -1;
            m_Frame = 0;
            m_LastPassFrame = 0;
        }

        /// <summary>Called by LiftCensusSystem after each build with its line edges (main thread, no ECS read here).</summary>
        internal void OnCensusBuilt(List<LiftCensus.Edge> edges)
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Trigger.TakeCensus(edges);
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftClearanceSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Frame++;
            try
            {
                if (m_Trigger.LiftEdgeUpdated(World, m_UpdatedEdges))
                    m_Trigger.Arm("edge updated");
                if (!m_Trigger.Dirty && m_Cursor < 0 && m_Trigger.Edges.Count > 0 && m_Frame - m_LastPassFrame >= RemeasureFrames)
                    m_Trigger.Arm("remeasure");
                if (!m_Trigger.Dirty && m_Cursor < 0)
                    return;
                TerrainHeightData hd = m_TerrainSystem.GetHeightData();
                if (!hd.isCreated)
                    return;   // stay armed. The heightmap comes with the first frames of a load
                if (m_Trigger.Dirty)
                {
                    // A new trigger (re)starts the pass on the current edge list.
                    m_Trigger.Dirty = false;
                    m_Passes++;
                    m_PassWhy = m_Trigger.Why;
                    m_Cursor = 0;
                    m_PassLanes = m_PassSamples = m_PassFrames = 0;
                    m_PassTicks = m_PassMaxTicks = 0;
                    m_LowNext.Clear();
                }
                long t0 = Stopwatch.GetTimestamp();
                int budget = m_PassSamples + SliceSamples;
                while (m_Cursor < m_Trigger.Edges.Count && m_PassSamples < budget)
                    MeasureEdge(m_Trigger.Edges[m_Cursor++], ref hd);
                long dt = Stopwatch.GetTimestamp() - t0;
                m_PassTicks += dt;
                m_PassMaxTicks = math.max(m_PassMaxTicks, dt);
                m_PassFrames++;
                if (m_Cursor >= m_Trigger.Edges.Count)
                {
                    m_Cursor = -1;
                    m_LastPassFrame = m_Frame;
                    Finish();
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Towers [clearance]: {e.GetType().Name}: {e.Message} — disabled for this load (the hub keeps its last " +
                              $"low-span rows)\n{e}");
            }
        }

        private LiftTowerPlanConstants ConstantsOf(byte type)
        {
            if (!m_Constants.TryGetValue(type, out LiftTowerPlanConstants c))
            {
                c = LiftTowerPlanConstants.For(SkiCatalog.LiftByIndex(type));
                m_Constants[type] = c;
            }
            return c;
        }

        /// <summary>One edge into m_LowNext when its lowest carrier passes more than TolM under the floor.</summary>
        private void MeasureEdge(LiftCensus.Edge ce, ref TerrainHeightData hd)
        {
            Entity edge = LiftCensusSystem.Ent(ce.Id);
            if (ce.Type == LiftCensus.NoType || !EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge) ||
                EntityManager.HasComponent<Temp>(edge) || !EntityManager.TryGetBuffer(edge, true, out DynamicBuffer<SubLane> subLanes))
                return;                               // a newer census build carries the replacement
            LiftTowerPlanConstants c = ConstantsOf(ce.Type);
            if (c == null)
                return;
            bool stationStart = m_Census.IsStationNode(LiftCensusSystem.Ent(ce.Start));
            bool stationEnd = m_Census.IsStationNode(LiftCensusSystem.Ent(ce.End));
            bool low = false;
            Low worst = new Low { ClearM = float.MaxValue };
            for (int l = 0; l < subLanes.Length; l++)
            {
                Entity lane = subLanes[l].m_SubLane;
                if (EntityManager.HasComponent<Deleted>(lane) || !EntityManager.TryGetComponent(lane, out Curve curve) ||
                    !EntityManager.TryGetComponent(lane, out PrefabRef lanePrefab) ||
                    !CableLanePrefabs.IsHighVoltage(EntityManager, lanePrefab.m_Prefab))
                    continue;
                m_PassLanes++;
                int n = math.clamp((int)math.ceil(curve.m_Length / c.StepM), 4, MaxSamples);
                for (int q = 0; q <= n; q++)
                {
                    float3 rope = MathUtils.Position(curve.m_Bezier, q / (float)n);
                    if ((stationStart && math.distance(rope.xz, ce.StartPos.xz) < c.StationClearM) ||
                        (stationEnd && math.distance(rope.xz, ce.EndPos.xz) < c.StationClearM))
                        continue;
                    m_PassSamples++;
                    float3 carrier = new float3(rope.x, rope.y - c.CarrierDropM, rope.z);
                    float ground = TerrainUtils.SampleHeight(ref hd, carrier);
                    float clear = carrier.y - ground;
                    if (clear < worst.ClearM)
                        worst = new Low { ClearM = clear, At = carrier, RopeY = rope.y, LaneStartY = curve.m_Bezier.a.y, LaneEndY = curve.m_Bezier.d.y,
                                          GroundY = ground, FromStartM = math.distance(rope.xz, ce.StartPos.xz),
                                          FromEndM = math.distance(rope.xz, ce.EndPos.xz),
                                          OffChordM = LiftTowerPlanner.ChordOffsetM(ce.StartPos.xz, ce.EndPos.xz, rope.xz),
                                          LaneXzM = math.distance(curve.m_Bezier.a.xz, curve.m_Bezier.d.xz),
                                          ChordXzM = math.distance(ce.StartPos.xz, ce.EndPos.xz) };
                    if (LiftTowerPlanner.LowSpan(clear, c))
                        low = true;
                }
            }
            if (low)
                m_LowNext[edge] = worst;
        }

        private void Finish()
        {
            // The low spans: when the set or a span's figure changed, log it and have the census re-measure. So the hub's LiftLowSpan row
            // follows the line within one coalesce window (the census reads m_Low at its harvest).
            if (!SameLow(m_Low, m_LowNext))
            {
                (m_Low, m_LowNext) = (m_LowNext, m_Low);
                double ms = SkiFrameCost.TicksMs(m_PassTicks), maxMs = SkiFrameCost.TicksMs(m_PassMaxTicks);
                Low w = new Low { ClearM = float.MaxValue };
                Entity we = Entity.Null;
                foreach (KeyValuePair<Entity, Low> kv in m_Low)
                    if (kv.Value.ClearM < w.ClearM)
                    {
                        w = kv.Value;
                        we = kv.Key;
                    }
                Mod.Log.Info($"Towers [clearance]: pass {m_Passes} ({m_PassWhy}) {m_Low.Count} span(s) whose carriers pass under the floor " +
                             $"(3 m, tram 5 m, less {TolM:F1}; T-bar {TBarRules.EmptyClearM:F1} m, less {TBarRules.KeepTolM:F1})" +
                             (m_Low.Count > 0 ? $", worst {w.ClearM:F2} m above the ground on edge {we.Index}:{we.Version} at " +
                                                $"({w.At.x:F0}, {w.At.z:F0}) [{DetailText(we)}]" : string.Empty) +
                             $"; {m_PassLanes} rope lane(s), {m_PassSamples} samples, {ms:F2} ms over {m_PassFrames} frame(s), at most {maxMs:F2} " +
                             "ms in one (hub: LiftLowSpan)");
                // m_LowNext holds the last pass now
                var sank = new List<Entity>();
                foreach (KeyValuePair<Entity, Low> kv in m_Low)
                    if (LiftTowerPlanner.SpanSank(m_LowNext.TryGetValue(kv.Key, out Low was) ? was.ClearM : float.NaN, kv.Value.ClearM))
                        sank.Add(kv.Key);
                if (sank.Count > 0)
                    World.GetExistingSystemManaged<LiftTowerFitSystem>()?.GroundRose(sank);
                m_Census?.RequestBuild("low spans");
            }
        }

        /// <summary>The worst sample of a low edge in words ("none" when the edge is not low). The fit's disagreement line reads it too.</summary>
        internal string DetailText(Entity edge)
        {
            if (!m_Low.TryGetValue(edge, out Low w))
                return "none";
            float drop = w.RopeY - w.At.y;
            return LiftTowerPlanner.LowSpanDetailText(w.ClearM, w.RopeY, w.LaneStartY, w.LaneEndY, drop, w.GroundY, w.FromStartM, w.FromEndM, w.OffChordM,
                                                      w.LaneXzM, w.ChordXzM);
        }

        private static bool SameLow(Dictionary<Entity, Low> a, Dictionary<Entity, Low> b)
        {
            if (a.Count != b.Count)
                return false;
            foreach (KeyValuePair<Entity, Low> kv in a)
                if (!b.TryGetValue(kv.Key, out Low v) || math.abs(v.ClearM - kv.Value.ClearM) >= 0.05f)
                    return false;
            return true;
        }
    }
}
