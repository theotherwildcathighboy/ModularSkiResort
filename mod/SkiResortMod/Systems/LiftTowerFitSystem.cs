// Fits every new or changed lift line so its carriers keep the floor over the ground. The planner is the pure LiftTowerPlanner (Fit). This
// system reads the line, asks, writes the answer back and logs.
// Per inner node it sets a position along the line (slid only when heights cannot clear a straight line). It sets a height (node y = center
// ground + E, Elevation = (E, E), E = TopM[member] - TopM[0]). It sets a straight Curve on each touched edge. Station stub, branch and
// owned nodes are never touched.
// Phase (Mod.cs): UpdateAt Modification1: every consumer of the Updated tag runs later in the frame, CleanUp wipes it at frame end.
// Triggered by LiftCensusSystem.OnCensusBuilt after a quiet period, one line per update (a load's lines never all fit in one frame). On
// the load build a line that stands as a fit built it (Built) is kept as saved, not re-fitted. It is a fixed point, with a write guard.
// Tool lines (LiftToolLines) are fitted heights-only. A BUILT line is judged at its towers' feet (node y - E), never on the ground our own
// cut sank under them. A line whose ground rose is fitted again (GroundRose). An exception disables the system until the next load.
// Engine notes: EngineNotes/LiftTowerFitSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftTowerFitSystem : GameSystemBase
    {
        internal const int SettleFrames = 30;
        internal const int MaxWrites = 3;
        internal const int GuardFrames = 600;
        private const float MoveEpsM = 0.05f;      // xz change that counts as a move
        // Height writes with the member unchanged: LiftTowerEdit.HeightWrite (one-sided: below 0.25 m / above 1.0 m)
        private const float StraightTolM = 0.5f;   // inner node off the end-to-end line: the line is bent, heights only

        private LiftTowerDiagSystem m_Diag;
        private TerrainSystem m_TerrainSystem;
        private LiftLineToolSystem m_LineTool;
        private PrefabSystem m_PrefabSystem;
        private LiftCensusSystem m_Census;
        private LiftClearanceSystem m_Clearance;   // The problem check's low edges, for the disagreement line
        private readonly LiftTowerPlanner m_Planner = new LiftTowerPlanner();

        private bool m_Armed, m_Disabled, m_OffLogged;
        private ErrorLatch m_Error;
        private int m_Frame, m_LastQueueFrame;
        private readonly HashSet<uint> m_Seen = new HashSet<uint>();
        private readonly HashSet<EntityRef> m_StationNodes = new HashSet<EntityRef>();   // the last census build's station connection nodes
        // Queued lines, fitted one per update. Load = queued by the load (baseline) census build: a built line is kept as saved.
        private readonly List<(List<LiftCensus.Edge> Comp, bool Load)> m_Pending = new List<(List<LiftCensus.Edge> Comp, bool Load)>();
        private readonly HashSet<Entity> m_Rose = new HashSet<Entity>();   // edges whose line the next census build queues again (GroundRose)
        private int m_LoadKept, m_LoadFitted;   // this load's baseline lines: kept as saved / fitted (one summary line when the last is done)
        private readonly Dictionary<Entity, int2> m_Writes = new Dictionary<Entity, int2>();   // first inner node -> (count, first frame)
        // Each line tower's train kind as last classified (it feeds m_Planner.PreviousKinds, which drives the heads): the hysteresis input (LiftAlignMath.KindHystDeg)
        // and the "Towers [angles]" change detector. In session only. Never saved. Cleared per load.
        private readonly Dictionary<Entity, LiftTrainKind> m_Kinds = new Dictionary<Entity, LiftTrainKind>();
        private int m_Fitted, m_Written, m_Short;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Diag = World.GetOrCreateSystemManaged<LiftTowerDiagSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_LineTool = World.GetOrCreateSystemManaged<LiftLineToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Clearance = World.GetOrCreateSystemManaged<LiftClearanceSystem>();
            Mod.Log.Info($"{nameof(LiftTowerFitSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_OffLogged = false;
            m_Frame = m_LastQueueFrame = 0;
            m_Seen.Clear();
            m_Pending.Clear();
            m_Rose.Clear();
            m_Writes.Clear();
            m_Kinds.Clear();
            m_Fitted = m_Written = m_Short = 0;
            m_LoadKept = m_LoadFitted = 0;
            LoadTwins();
            if (m_Armed)
                SkiLog.Armed("Towers [fit]", $"Towers [fit]: ARMED — fits new / changed lift lines {SettleFrames} quiet census updates after the edit " +
                             $"(heights by node elevation, positions along straight lines, the engine's node count); setting Plan lift towers = " +
                             $"{(Mod.Settings?.LiftTowerPlanner ?? true ? "on" : "OFF")}");
            else
                SkiLogLine.NotArmed("Towers [fit]", mode);
        }

        /// <summary>The twin heads the planner may place this load (LiftTowerPlanConstants.TwinFilter): the twin prefabs the game has
        /// loaded. A build without them plans support heads only. So no node is raised by a twin's E with the support member spawned above
        /// the ground. One log line per load.</summary>
        private void LoadTwins()
        {
            var found = new HashSet<string>();
            var missing = new List<string>();
            int all = 0;
            foreach (LiftTowerTwin t in LiftTowerPlanConstants.AllTwins())
            {
                all++;
                // PrefabID name-only: version-0 (the twin heads; tools/check-prefab-id.js keeps them version-0)
                if (m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), t.Name), out PrefabBase p) && p != null)
                    found.Add(t.Name);
                else
                    missing.Add(t.Name);
            }
            LiftTowerPlanConstants.TwinFilter = found.Contains;
            if (missing.Count == 0)
                Mod.Log.Info($"Towers [twins]: {found.Count} of {all} twin heads loaded (hold-down / push-pull / breakover): the planner places them");
            else
                Mod.Log.Warn($"Towers [twins]: {found.Count} of {all} twin heads loaded; missing {string.Join(", ", missing)}: those towers keep " +
                             "their support head");
        }

        /// <summary>Called by LiftCensusSystem after each build with its line edges and nodes (main thread, no ECS read here). The key of a
        /// line is its edges and node positions plus which of its nodes are station connections (LiftCensus.Node.Station). A station
        /// attached line-first to a built line changes no edge or node, but changes the line's ends. So the line is re-fitted in session as
        /// after a load. <paramref name="baseline"/>: the load's census build (its built lines are kept as saved).</summary>
        internal void OnCensusBuilt(List<LiftCensus.Edge> edges, List<LiftCensus.Node> nodes, bool baseline)
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                m_StationNodes.Clear();
                for (int i = 0; i < nodes.Count; i++)
                    if (nodes[i].Station >= 0)
                        m_StationNodes.Add(nodes[i].Id);
                List<List<LiftCensus.Edge>> comps = LiftTowerDiagSystem.Components(new List<LiftCensus.Edge>(edges));
                for (int c = 0; c < comps.Count; c++)
                {
                    bool rose = m_Rose.Count > 0 && comps[c].Exists(e => m_Rose.Contains(LiftCensusSystem.Ent(e.Id)));
                    if (m_Seen.Add(LiftTowerDiagSystem.Signature(comps[c]) ^ StationKey(comps[c])) || rose)
                    {
                        m_Pending.Add((comps[c], baseline && !rose));
                        m_LastQueueFrame = m_Frame;
                    }
                }
                m_Rose.Clear();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>LiftClearanceSystem: the carriers of these edges pass lower than before, as the ground under them rose (a trail, a lot or the
        /// player's terrain tool). The census build it asks for next queues their lines, also one the load kept as saved. The fit judges a built
        /// line at its feet, or at the ground where that is higher, and never writes a worse one.</summary>
        internal void GroundRose(List<Entity> edges)
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Rose.UnionWith(edges);
            Mod.Log.Info($"Towers [fit]: {edges.Count} span(s) hang too low over the ground, first edge {SkiLog.Ent(edges[0])}: their lines are fitted again");
        }

        /// <summary>The station ends of a line, hashed (0 = none): the node index of every station connection node it touches.</summary>
        private uint StationKey(List<LiftCensus.Edge> comp)
        {
            uint k = 0;
            for (int i = 0; i < comp.Count; i++)
            {
                if (m_StationNodes.Contains(comp[i].Start))
                    k += ((uint)comp[i].Start.Index + 1u) * 2246822519u;
                if (m_StationNodes.Contains(comp[i].End))
                    k += ((uint)comp[i].End.Index + 1u) * 3266489917u;
            }
            return k;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftTowerFitSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            m_Frame++;
            if (m_Pending.Count == 0 || m_Frame - m_LastQueueFrame < SettleFrames)
                return;
            if (Mod.Settings != null && !Mod.Settings.LiftTowerPlanner)
            {
                if (!m_OffLogged)
                    Mod.Log.Info($"Towers [fit]: {m_Pending.Count} new or changed line(s) NOT fitted — setting Plan lift towers is off");
                m_OffLogged = true;
                m_Pending.Clear();
                return;
            }
            m_OffLogged = false;
            try
            {
                TerrainHeightData hd = m_TerrainSystem.GetHeightData();
                if (!hd.isCreated)
                    return;   // keep the queue; the heightmap comes with the first frames of a load
                // One line per update: same total work, no single long frame (a load queues every line at once). Each write tags only
                // its own line, so the lines left in the queue stay valid (FitLine skips a stale one).
                (List<LiftCensus.Edge> comp, bool load) = m_Pending[0];
                m_Pending.RemoveAt(0);
                FitLine(comp, load, ref hd);
                if (load && !m_Pending.Exists(p => p.Load) && m_LoadKept + m_LoadFitted > 0)
                {
                    Mod.Log.Info($"Towers [fit]: load — {m_LoadKept} line(s) kept as saved (they stand as a fit built them), {m_LoadFitted} " +
                                 "line(s) taken to the fit");
                    m_LoadKept = m_LoadFitted = 0;
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            m_Disabled = true;
            m_Pending.Clear();
            m_Error.Fail(nameof(LiftTowerFitSystem), " — lift lines are no longer fitted until the next game load (lines already fitted " +
                                                     "keep their towers). Please report this stack", e);
        }


        private struct Target
        {
            public Entity Node;
            public float3 Old, New;
            public int OldMember, NewMember;
            public LiftTowerHead OldHead, NewHead;
            public float Elevation;   // LiftTowerEdit.ElevationM(NewMember, NewHead): node y - center ground, written as Elevation (E, E)
            public bool Write;
        }

        private void FitLine(List<LiftCensus.Edge> comp, bool load, ref TerrainHeightData hd)
        {
            for (int i = 0; i < comp.Count; i++)
            {
                Entity edge = LiftCensusSystem.Ent(comp[i].Id);
                if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge))
                    return;   // stale: a newer build queued the replacement
            }
            LiftTypeDef typeDef = SkiCatalog.LiftByIndex(comp[0].Type);
            string typeName = typeDef != null ? typeDef.Id : "untyped";
            Entity firstEdge = LiftCensusSystem.Ent(comp[0].Id);
            string head = "line " + typeName + " edge " + SkiLog.Ent(firstEdge);
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(typeDef);
            if (c == null)
            {
                Mod.Log.Info($"Towers [fit]: {head} — no planner constants for lift type '{typeName}': not fitted");
                return;
            }
            List<List<LiftTowerDiagSystem.Hop>> paths = m_Diag.Paths(comp);
            if (paths.Count != 1)
            {
                Mod.Log.Info($"Towers [fit]: {head} — {paths.Count} paths (a branched line): not fitted (one straight run per line only)");
                return;
            }
            List<LiftTowerDiagSystem.Hop> path = paths[0];
            int n = path.Count;
            if (n < 3)
            {
                Mod.Log.Info($"Towers [fit]: {head} — {n} node(s), no line tower to fit");
                return;
            }
            if (!EntityManager.TryGetComponent<PrefabRef>(firstEdge, out var linePrefab) ||
                !EntityManager.TryGetComponent<NetGeometryData>(linePrefab.m_Prefab, out var netGeo))
            {
                Mod.Log.Info($"Towers [fit]: {head} — no NetGeometryData on the line prefab: not fitted");
                return;
            }
            // Inner nodes must be plain nodes of this line: the line prefab, no Owner (a station's sub-net), exactly two edges
            for (int i = 1; i < n - 1; i++)
            {
                Entity node = path[i].Node;
                bool plain = EntityManager.TryGetComponent<PrefabRef>(node, out var np) && np.m_Prefab == linePrefab.m_Prefab &&
                             !EntityManager.HasComponent<Owner>(node) &&
                             EntityManager.TryGetBuffer(node, true, out DynamicBuffer<Game.Net.ConnectedEdge> ce) && ce.Length == 2;
                if (!plain)
                {
                    Mod.Log.Info($"Towers [fit]: {head} — node {SkiLog.Ent(node)} (n{i + 1}) is not a plain line node (station sub-net, junction " +
                                 "or another prefab): not fitted");
                    return;
                }
            }

            // Geometry along the node polyline (xz), from the first node.
            var pts = new float3[n];
            for (int i = 0; i < n; i++)
                pts[i] = EntityManager.GetComponentData<Game.Net.Node>(path[i].Node).m_Position;
            var cum = new float[n];
            for (int i = 1; i < n; i++)
                cum[i] = cum[i - 1] + math.distance(pts[i - 1].xz, pts[i].xz);
            float length = cum[n - 1];
            if (length < 2f * c.StepM)
            {
                Mod.Log.Info($"Towers [fit]: {head} — {length:F1} m of line, too short to fit");
                return;
            }
            bool straight = Straight(pts, out float offLine);
            TerrainHeightData terrain = hd;
            LiftTerrainSampler raw = (along, lateral) =>
                TerrainUtils.SampleHeight(ref terrain, LiftTowerDiagSystem.PolylineAt(pts, cum, along, lateral, out _));
            // The ground the player made: a sample at this line's own cut ceiling (edge y + height range min + terrain offset,
            // LiftTowerEdit) is our trench, not the ground. The plane through the uncut ground beside it replaces it.
            var cutAt = new HashSet<int>();
            LiftTerrainSampler sampler = LiftTowerEdit.UncutSampler(raw, pts, cum, netGeo.m_Hanging, CutOffsets(path, netGeo),
                c.HalfWidthM + LiftTowerEdit.CutFarMarginM, along => cutAt.Add((int)math.round(along)));

            // And how far past the end node the end's rope lane is anchored (a station's HV sub-lane end, inside the station): the
            // planner hangs the end span from there, as the engine does (LiftTowerPlanner.EndAnchorRunA / B)
            float ropeA = StationRope(EntityManager, path[0].Node, path[0].NextEdge, pts[0],
                pts[0].y + LiftTowerDiagSystem.RopeAboveNode(EntityManager, path[0].Node, c), pts[1].xz, out bool laneA, out float runA);
            float ropeB = StationRope(EntityManager, path[n - 1].Node, path[n - 2].NextEdge, pts[n - 1],
                pts[n - 1].y + LiftTowerDiagSystem.RopeAboveNode(EntityManager, path[n - 1].Node, c), pts[n - 2].xz, out bool laneB, out float runB);

            var inner = new float[n - 2];
            var oldMembers = new int[n - 2];
            var oldHeads = new LiftTowerHead[n - 2];
            var oldKinds = new LiftTrainKind[n - 2];
            for (int i = 1; i < n - 1; i++)
            {
                inner[i - 1] = cum[i];
                float e = EntityManager.TryGetComponent<Game.Net.Elevation>(path[i].Node, out var el) ? math.cmin(el.m_Elevation) : 0f;
                oldMembers[i - 1] = LiftTowerEdit.MemberOf(c, e, out oldHeads[i - 1]);
                // the hysteresis input: the kind last classified this session, else the one the node's head implies (planner Previous)
                oldKinds[i - 1] = m_Kinds.TryGetValue(path[i].Node, out LiftTrainKind k) ? k : LiftTrainKind.None;
            }
            // Never a worse plan over a built line: a line whose every inner node carries a fit's exact elevation is the line
            // as built (before = its own members and heads, read back by MemberOf). An unsound fit worse on any axis is not written.
            bool built = Built(path, c, oldMembers, oldHeads);
            if (load)
            {
                // The load keeps a line that stands as a fit built it: no planner run, and a save made by an older planner keeps its
                // towers. An edit of the line later queues it again (new signature) and fits it as usual.
                if (built)
                {
                    m_LoadKept++;
                    return;
                }
                m_LoadFitted++;
            }
            // A built tower's ground is its foot (node y - E: the ground the fit stood it on, plus a tram tower's pedestal float), unless
            // the ground now under it is higher. The line's own cut sinks the ground under its towers after the fit that placed them. Judged
            // at the ground under it, a reload would read a tram tower's foot too low, judge its rope that much low and re-ground it. So the
            // fit judges and writes a built line at the heights it really stands at.
            int sunk = 0;
            float sunkMax = 0f;
            if (built)
            {
                var foot = new float[n - 2];
                for (int i = 0; i < n - 2; i++)
                {
                    foot[i] = pts[i + 1].y - LiftTowerEdit.ElevationM(c, oldMembers[i], oldHeads[i]);
                    float under = foot[i] - sampler(inner[i], 0f);
                    if (under > LiftTowerEdit.FootSunkLogM)
                    {
                        sunk++;
                        sunkMax = math.max(sunkMax, under);
                    }
                }
                sampler = LiftTowerEdit.BuiltFootSampler(sampler, inner, foot);
            }
            float engineMax = netGeo.m_EdgeLengthRange.max;
            // A line the lift-line tool built (every inner node a registered tool node, LiftToolLines.Match) is a tool line: heights only
            // with the tool's members, never Moved, so a pinned node is never snapped.
            var innerPts = new List<float3>(n - 2);
            for (int i = 1; i < n - 1; i++)
                innerPts.Add(pts[i]);
            LiftToolLines.Line toolLine = m_LineTool.ToolLines.Match(innerPts, out int[] toolMembers, out _);
            // The engine built the tool's courses as MORE edges (CourseSplitSystem elevation-transition splits, CourseSplitSystem.cs:2884-2942).
            // Still a tool line when every emitted node has its own path node within 0.5 m: the extras get the member that keeps the
            // rope on the planned chord, and nothing is moved.
            LiftToolMatch split = null;
            string splitNote = string.Empty;
            if (toolLine == null)
            {
                split = m_LineTool.ToolLines.MatchSplit(pts);
                if (split != null)
                {
                    toolLine = split.Line;
                    toolMembers = (int[])split.Members.Clone();
                    var ground = new float[n - 2];
                    for (int i = 0; i < n - 2; i++)
                        ground[i] = sampler(inner[i], 0f);
                    LiftToolLines.ChordMembers(c, inner, ground, toolMembers, oldMembers, length, ropeA, ropeB);
                    var at = new StringBuilder();
                    for (int i = 0; i < n - 2; i++)
                        if (split.Extra[i])
                            at.Append(at.Length > 0 ? ", " : string.Empty).Append(F(inner[i], "F0")).Append(" m ")
                              .Append(Short(c.Ladder[toolMembers[i]].Name));
                    splitNote = $"; {split.Extras} extra engine split node(s) at {at} (members nearest the planned chord; an extra that breaks the clearance is re-filled)";
                    Mod.Log.Info($"Towers [fit]: {head} — TOOL LINE matched despite engine splits: {split.Registered} tool node(s) " +
                                 $"({split.Pins} pinned) found within {LiftToolLines.MatchTolM:F1} m among {n - 2} line node(s), " +
                                 $"{split.Extras} extra split node(s){(split.Reversed ? ", path runs top to base" : string.Empty)}; " +
                                 "heights only, never moved, the tool's members kept" + splitNote);
                }
            }
            LiftToolLines.Line partial = null;
            int partialFound = 0, partialPins = 0;
            if (toolLine == null)
                partial = m_LineTool.ToolLines.BestPartial(pts, out partialFound, out partialPins);
            // A station end gets the approach floor. A loose end or plain node is a tower: the full floor. Every line edge has HV rope
            // lanes ending at both its nodes, so a rope lane (laneA / laneB) says only where the rope height came from.
            // The test is the census rule (LiftCensusSystem.StationOfNode). So a line-first station (its stub course reuses the line's
            // UNOWNED end node) is a station end in session as after a load  (Owner alone would read a ground end in session, a
            // station after a load).
            m_Planner.StationA = IsStationEnd(path[0].Node);
            m_Planner.StationB = IsStationEnd(path[n - 1].Node);
            // Kinds and heads with hysteresis: every plan at the line's own node positions starts from the kinds and heads it carries.
            m_Planner.PreviousKinds = oldKinds;
            m_Planner.PreviousHeads = oldHeads;
            m_Planner.FootAlong = built ? inner : null;   // their feet hold any pedestal float already
            m_Planner.EndAnchorRunA = runA;
            m_Planner.EndAnchorRunB = runB;
            m_Planner.BaseAtB = c.FollowsGround ? LiftLineInput.BaseIsB(m_Census?.RoleOfNode(path[0].Node), m_Census?.RoleOfNode(path[n - 1].Node), ropeA, ropeB) : (bool?)null;
            LiftTowerPlan before;
            LiftTowerFit fit;
            try
            {
                m_Planner.HeadsAsGiven = true;   // the line as it stands: its own heads
                before = m_Planner.PlanFixed(sampler, length, ropeA, ropeB, c, inner, oldMembers, null, assign: false);
                m_Planner.HeadsAsGiven = false;
                // The line's own members are passed in, so a line that clears as it stands is Kept unchanged (hysteresis)
                fit = m_Planner.Fit(sampler, length, ropeA, ropeB, c, inner, straight && toolLine == null, engineMax,
                                    toolLine != null ? toolMembers : oldMembers, split?.Extra);
            }
            finally
            {
                m_Planner.HeadsAsGiven = false;
                m_Planner.PreviousKinds = null;
                m_Planner.PreviousHeads = null;
                m_Planner.FootAlong = null;
                m_Planner.EndAnchorRunA = m_Planner.EndAnchorRunB = 0f;
                m_Planner.BaseAtB = null;
            }
            LiftTowerPlan plan = fit.Plan;
            m_Fitted++;
            // A pinned tower must never move silently
            int toolPins = split != null ? split.Pins : toolLine != null ? toolLine.Pins : 0;
            if (toolLine != null && toolPins > 0 && fit.Mode == LiftFitMode.Short)
                Mod.Log.Warn($"Towers [fit]: {head} — tool line with {toolPins} pinned tower(s) is not clear with heights alone " +
                             $"(min floor margin {Sg(plan.MinFloorMarginM)} m): the pinned towers stay where they were placed; a clear line " +
                             "would need them moved (open the lift tool on that section, move them, build again)");
            if (partial != null && partialPins > 0 && fit.Mode == LiftFitMode.Moved)
                Mod.Log.Warn($"Towers [fit]: {head} — {partialFound} of {partial.Inner.Length} node(s) of a tool line ({partialPins} " +
                             $"pinned) are on this line but it did not match the tool's plan (ends or a node more than " +
                             $"{LiftToolLines.MatchTolM:F1} m off): fitted as an ordinary line, so the PINNED towers MOVE (please send the log)");
            if (plan.Nodes.Length != n)
            {
                Mod.Log.Warn($"Towers [fit]: {head} — the fit returned {plan.Nodes.Length} nodes for {n} (two nodes in one {c.StepM:F0} m sample?): " +
                             "not written");
                return;
            }
            LogCheckDisagreement(head, path, cum, sampler, c, before, plan, fit.Mode);   // the model at the check's worst sample
            if (LiftTowerPlanner.ToWrite(before, fit, built, out string worse) == null)
            {
                before.KindCounts(out _, out _, out _, out _, out int overB);
                plan.KindCounts(out _, out _, out _, out _, out int overP);
                Mod.Log.Warn($"Towers [fit]: {head} — KEPT AS BUILT: the line as it stands has min floor margin {Sg(before.MinFloorMarginM)} m " +
                             $"({before.ViolatedSpans} span(s) violated, {overB} tower(s) over cap; station ends {(m_Planner.StationA ? "base" : "-")}/" +
                             $"{(m_Planner.StationB ? "top" : "-")}, ropes y {F(ropeA, "F2")} / {F(ropeB, "F2")}); the best fit ({fit.Mode}: " +
                             $"{Sg(plan.MinFloorMarginM)} m, {overP} over cap, members {{{plan.MemberCounts()}}}, twin heads {{{plan.HeadCounts()}}}) " +
                             $"is worse on {worse}: nothing written");
                return;
            }
            LogKinds(head, path, plan, c, oldHeads);

            var targets = new Target[n - 2];
            int writes = 0;
            for (int i = 1; i < n - 1; i++)
            {
                LiftPlanNode pn = plan.Nodes[i];
                float3 xz = LiftTowerDiagSystem.PolylineAt(pts, cum, pn.AlongM, 0f, out _);
                if (!straight)
                    xz = new float3(pts[i].x, 0f, pts[i].z);   // bent line: positions are kept (the fit did not move them)
                float elevation = LiftTowerEdit.ElevationM(c, pn.Member, pn.Head);
                float3 np = new float3(xz.x, pn.GroundM + elevation + pn.FloatM, xz.z);   // + a tram tower's pedestal float
                bool moved = math.distance(np.xz, pts[i].xz) > MoveEpsM;
                bool reMembered = pn.Member != oldMembers[i - 1] || pn.Head != oldHeads[i - 1];
                bool drift = LiftTowerEdit.HeightWrite(pts[i].y, np.y, built);   // built: never lowered onto our own cut
                // The node's Elevation must be exactly (E, E) (the ladder rule, LiftTowerEdit): an engine-derived value (the tool's fresh
                // nodes, CourseSplitSystem.CalculateElevation, a one-sided (7.93, 0)) is rewritten once.
                bool elevOff = ElevationOff(path[i].Node, elevation);
                if (elevOff && !moved && !reMembered && !drift)
                    np.y = pts[i].y;   // only the component is off: keep the node where it stands (no carve chase)
                Target t = new Target { Node = path[i].Node, Old = pts[i], New = np, OldMember = oldMembers[i - 1], NewMember = pn.Member,
                                        OldHead = oldHeads[i - 1], NewHead = pn.Head, Elevation = elevation,
                                        Write = LiftTowerEdit.NodeWrite(built, moved, reMembered, pts[i].y, np.y, elevOff) };
                if (t.Write)
                    writes++;
                targets[i - 1] = t;
            }

            string cutNote = cutAt.Count > 0
                ? $"; own cut: ground at {cutAt.Count} sample spot(s) taken from beside this line's own trench"
                : string.Empty;
            if (sunk > 0)
                cutNote += $"; {sunk} built tower(s) stand up to {F(sunkMax, "F2")} m over the ground now under them (our own cut sank it): judged at their feet (FIX-LIST 57)";
            string clearText = plan.Clear ? "every span clear" + plan.OverCapNote   // Never "clear" alone with a tower over its cap
                : fit.Mode == LiftFitMode.Kept ? $"within {LiftTowerPlanner.KeepTol(c):F1} m of the floor, kept as it stands" + plan.OverCapNote
                : "VIOLATED";
            if (writes == 0)
            {
                Mod.Log.Info($"Towers [fit]: {head} — already fitted ({fit.Mode}; {plan.LineTowers} line tower(s) {{{plan.MemberCounts()}}}, twin heads {{{plan.HeadCounts()}}}; " +
                             $"min floor margin {Sg(plan.MinFloorMarginM)} m; {clearText}{cutNote}): nothing written");
                return;
            }
            Entity guardKey = path[1].Node;
            if (m_Writes.TryGetValue(guardKey, out int2 w) && m_Frame - w.y < GuardFrames && w.x >= MaxWrites)
            {
                Mod.Log.Warn($"Towers [fit]: {head} — written {w.x} times in {m_Frame - w.y} updates without settling: left as it is " +
                             "(fit loop guard; please send the log)");
                return;
            }
            m_Writes[guardKey] = m_Writes.TryGetValue(guardKey, out w) && m_Frame - w.y < GuardFrames ? new int2(w.x + 1, w.y) : new int2(1, m_Frame);

            // Log first (the write cannot fail silently after it), then write.
            var sb = new StringBuilder(2048);
            sb.Append("Towers [fit]: ").Append(head).Append(" — ").Append(fit.Mode).Append(": ").Append(n - 2).Append(" line tower(s), ")
              .Append(F(length, "F0")).Append(" m xz, ").Append(straight ? "straight" : "bent (" + F(offLine, "F1") + " m off the end-to-end line; heights only)")
              .Append("; engine max span ").Append(F(engineMax, "F0")).Append(" m; station ropes y ").Append(F(ropeA, "F2"))
              .Append(laneA ? " (rope lane, anchored " + F(runA, "F1") + " m past the node)" : " (node + " + F(ropeA - pts[0].y, "F2") + ")")
              .Append(" / ").Append(F(ropeB, "F2"))
              .Append(laneB ? " (rope lane, anchored " + F(runB, "F1") + " m past the node)" : " (node + " + F(ropeB - pts[n - 1].y, "F2") + ")").Append("; rules floor ").Append(F(c.FloorM, "F1"))
              .Append(" + drop ").Append(F(c.CarrierDropM, "F1")).Append(" over the high side (±").Append(F(c.HalfWidthM, "F1"))
              .Append(" m), max rope ").Append(c.MaxRopeAboveGroundM > 0f ? F(c.MaxRopeAboveGroundM, "F0") : "none")
              .Append(toolLine != null ? $"; TOOL LINE (lift-line tool, {toolPins} pinned): heights only with the tool's members, never moved{splitNote}" : string.Empty)
              .Append(cutNote).Append('\n');
            for (int i = 0; i < n; i++)
            {
                LiftPlanNode pn = plan.Nodes[i];
                if (i == 0 || i == n - 1)
                {
                    sb.Append("  t").Append(i + 1).Append(' ').Append(SkiLog.Ent(path[i].Node)).Append(" at ").Append(F(pn.AlongM, "F0"))
                      .Append(" m: station end, rope y ").Append(F(pn.RopeM, "F2")).Append('\n');
                }
                else
                {
                    Target t = targets[i - 1];
                    sb.Append("  t").Append(i + 1).Append(' ').Append(SkiLog.Ent(t.Node)).Append(" at ").Append(F(before.Nodes[i].AlongM, "F0"))
                      .Append(" -> ").Append(F(pn.AlongM, "F0")).Append(" m: ").Append(Short(c.NameOf(t.OldMember, t.OldHead))).Append(" -> ")
                      .Append(Short(c.NameOf(t.NewMember, t.NewHead))).Append(", elevation ").Append(F(t.Elevation, "F2"))
                      .Append(", node y ").Append(F(t.Old.y, "F2")).Append(" -> ").Append(F(t.New.y, "F2")).Append(" (ground ").Append(F(pn.GroundM, "F2"))
                      .Append(", high side ").Append(Sg(pn.HighSideM - pn.GroundM)).Append("), rope y ").Append(F(pn.RopeM, "F2"))
                      .Append(" [").Append(LiftTowerPlan.FlagText(pn.Flags)).Append(']').Append(t.Write ? string.Empty : " (unchanged)")
                      .Append(", ").Append(plan.AngleText(i)).Append('\n');
                }
                if (i < n - 1)
                {
                    LiftPlanSpan s = plan.Spans[i], s0 = before.Spans[i];
                    sb.Append("      span -> t").Append(i + 2).Append(": ").Append(F(s.LengthM, "F0")).Append(" m, lowest carrier over the high side ")
                      .Append(Sg(s0.MinChairAboveGroundM)).Append(" -> ").Append(Sg(s.MinChairAboveGroundM)).Append(" m at ")
                      .Append(F(s.MinFloorMarginAtM, "F0")).Append(" m, rope max ").Append(Sg(s.MaxRopeAboveM)).Append(" above ground -> ")
                      .Append(s.FloorViolated ? "FLOOR VIOLATED" : s.HeightViolated ? "MAX HEIGHT VIOLATED" : "clear").Append('\n');
                }
            }
            int violatedBefore = 0;
            for (int s = 0; s < before.Spans.Length; s++)
                if (before.Spans[s].FloorViolated || before.Spans[s].HeightViolated)
                    violatedBefore++;
            sb.Append("Towers [fit summary]: ").Append(head).Append(": ").Append(fit.Mode).Append("; min floor margin ")
              .Append(Sg(before.MinFloorMarginM)).Append(" m (").Append(violatedBefore).Append(" span(s) violated) -> ")
              .Append(Sg(plan.MinFloorMarginM)).Append(" m (").Append(clearText).Append("); members {")
              .Append(before.MemberCounts()).Append("} -> {").Append(plan.MemberCounts()).Append("}, twin heads {").Append(plan.HeadCounts())
              .Append("}; free plan ").Append(fit.Needed)
              .Append(" line tower(s); writing ").Append(writes).Append(" node(s)");
            if (fit.Mode == LiftFitMode.Short)
                Mod.Log.Warn(sb.ToString() + $"\nTowers [fit]: {head} — no clear arrangement with {n - 2} line tower(s) (the planner needs " +
                             $"{fit.Needed}{(straight ? string.Empty : " and a straight line to move them")}): the best one is built. Click points " +
                             "along the line while drawing (every click is a node) or redraw it in shorter sections.");
            else
                Mod.Log.Info(sb.ToString());
            if (fit.Mode == LiftFitMode.Short)
                m_Short++;

            Write(path, targets, netGeo.m_Hanging);
            m_Written++;
        }


        /// <summary>The problem check (LiftClearanceSystem) can measure a lower span than this fit's model on a line the fit kept with
        /// "every span clear". Both use the same rule (LiftTowerPlanner.LowSpan, the
        /// floor less LowSpanTolM = KeepTolM, the station approach of StationClearM), but the check measures the real HV lanes and the
        /// terrain under each carrier, while the fit measures its model of the rope (the anchors' rope heights, the engine's sag) over its
        /// sampled ground profile. Which input differs is unverified. When the check flags an edge of this line, this line logs both sides:
        /// the check's worst sample (rope y, lane ends, ground, where it lies) and the fit's model of the line as it stands, span by span.
        /// Log only: nothing is written.
        /// A station end's lane hangs from the station's anchor past the stub node (EndAnchorRunA / B, 3.875 m on a DQ top), so the fit hangs a
        /// station end's span from there too. Each flagged edge adds the fit's model at the check's worst sample: the rope, the anchors it
        /// hangs from, the ground under the lane the check judged (its lateral offset) and the fit's high side (center, ±sides, the side it
        /// took). The log then shows which input differs, if any.</summary>
        private void LogCheckDisagreement(string head, List<LiftTowerDiagSystem.Hop> path, float[] cum, LiftTerrainSampler sampler,
                                          LiftTowerPlanConstants c, LiftTowerPlan before, LiftTowerPlan plan, LiftFitMode mode)
        {
            if (m_Clearance == null || m_Clearance.LowEdges.Count == 0)
                return;
            var flagged = new StringBuilder();
            for (int i = 0; i < path.Count; i++)
            {
                Entity e = path[i].NextEdge;
                if (e == Entity.Null || !m_Clearance.LowEdges.TryGetValue(e, out LiftClearanceSystem.Low low))
                    continue;
                flagged.Append(flagged.Length > 0 ? "; " : string.Empty).Append("edge ").Append(e.Index).Append(':').Append(e.Version)
                       .Append(" (span ").Append(i + 1).Append(" -> ").Append(i + 2).Append("): ").Append(m_Clearance.DetailText(e));
                if (i + 1 < cum.Length && i < before.Spans.Length)
                    flagged.Append(ModelAtCheck(path, i, e, low, cum, sampler, c, before));
            }
            if (flagged.Length == 0)
                return;
            if (!before.Clear && plan.Clear)
            {
                // Check and model agree: a line just built, whose towers still stand at the game's own heights.
                Mod.Log.Info($"Towers [fit]: {head} — low before this fit, clear after it: {flagged}");
                return;
            }
            var sb = new StringBuilder(2048);
            sb.Append("Towers [fit]: ").Append(head).Append(" — the problem check flags this line's real rope (").Append(flagged)
              .Append("); the fit (").Append(mode).Append(") judges the line as it stands at min floor margin ").Append(Sg(before.MinFloorMarginM))
              .Append(" m (").Append(before.Clear ? "every span clear" : "not clear").Append("), its result at ").Append(Sg(plan.MinFloorMarginM))
              .Append(" m. The line as it stands in the fit's model:\n");
            before.AppendLog(sb, head + " (as it stands)");
            Mod.Log.Warn(sb.ToString());
        }

        /// <summary>The fit's model at the check's worst sample of span <paramref name="i"/> (edge <paramref name="e"/>), in words.
        /// The check measures from the EDGE's start node with the chord's left positive (LiftTowerPlanner.ChordOffsetM); the fit's
        /// sampler runs along the path with its right positive. An edge drawn against the path flips both.</summary>
        private string ModelAtCheck(List<LiftTowerDiagSystem.Hop> path, int i, Entity e, LiftClearanceSystem.Low low, float[] cum,
                                    LiftTerrainSampler sampler, LiftTowerPlanConstants c, LiftTowerPlan before)
        {
            float spanLen = cum[i + 1] - cum[i];
            bool forward = !EntityManager.TryGetComponent<Game.Net.Edge>(e, out var ed) || ed.m_Start == path[i].Node;
            float fromStart = math.sqrt(math.max(0f, low.FromStartM * low.FromStartM - low.OffChordM * low.OffChordM));
            float inSpan = math.clamp(forward ? fromStart : spanLen - fromStart, 0f, spanLen);
            float lateral = forward ? -low.OffChordM : low.OffChordM;
            float along = cum[i] + inSpan;
            float rope = before.RopeAt(i, along);
            float hw = c.HalfWidthM;
            float gLane = sampler(along, lateral), gC = sampler(along, 0f), gL = sampler(along, -hw), gR = sampler(along, hw);
            float high = math.max(gC, math.max(gL, gR));
            string side = high == gC ? "center" : high == gL ? "left" : "right";
            LiftPlanNode a = before.Nodes[i], b = before.Nodes[i + 1];
            return " [the fit's model there, " + F(inSpan, "F1") + " m into the span: rope y " + F(rope, "F2") + " hung from anchors " +
                   Sg(a.AnchorAlongM - a.AlongM) + " / " + Sg(b.AnchorAlongM - b.AlongM) + " m off its nodes (" +
                   F(b.AnchorAlongM - a.AnchorAlongM, "F1") + " m xz); ground under the check's lane (lateral " + Sg(lateral) + " m right) " +
                   F(gLane, "F2") + ", the fit's high side " + F(high, "F2") + " (" + side + "; center " + F(gC, "F2") + ", left " + F(gL, "F2") +
                   " / right " + F(gR, "F2") + " at ±" + F(hw, "F1") + " m); carrier " + Sg(rope - c.CarrierDropM - high) +
                   " m over the high side, " + Sg(rope - c.CarrierDropM - gLane) + " m over the lane's ground]";
        }

        /// <summary>The line towers' train kinds and heads (support / hold-down / push-pull from the two load cases with the kind each had
        /// before as the hysteresis input, LiftTowerPlanner.PreviousKinds, and the head the planner placed for it,
        /// LiftTowerPlanner.AssignHeads): one "Towers [angles]" line when any kind or head is new or changed. The heads are written with
        /// the node heights (E of the twin). The tram's saddles get their deflections and the bare-rope breakover check (14.4.4), logged
        /// only.</summary>
        private void LogKinds(string head, List<LiftTowerDiagSystem.Hop> path, LiftTowerPlan plan, LiftTowerPlanConstants c,
                              LiftTowerHead[] oldHeads)
        {
            int n = path.Count;
            int changed = 0, s = 0, h = 0, p = 0, over = 0, under = 0, twins = 0;
            var sb = new StringBuilder(512);
            for (int i = 1; i < n - 1; i++)
            {
                LiftPlanNode pn = plan.Nodes[i];
                Entity node = path[i].Node;
                bool had = m_Kinds.TryGetValue(node, out LiftTrainKind before);
                LiftTrainKind kind = pn.HasAngles && c.HasTrains ? pn.Kind : LiftTrainKind.None;
                LiftTowerHead was = oldHeads[i - 1];
                if (!had || kind != before || pn.Head != was)
                    changed++;
                m_Kinds[node] = kind;
                if (kind == LiftTrainKind.Support) s++;
                else if (kind == LiftTrainKind.HoldDown) h++;
                else if (kind == LiftTrainKind.PushPull) p++;
                if (pn.Head != LiftTowerHead.Line) twins++;
                if (pn.HasAngles && math.abs(pn.DeflectionDeg) > pn.CapDeg + LiftTowerPlan.AngleTolDeg) over++;   // the tram: its saddle cap
                if (pn.HasAngles && !c.HasTrains && pn.BareDeg < LiftAlignMath.SaddleMinBreakDeg) under++;
                sb.Append(i == 1 ? string.Empty : ", ").Append('t').Append(i + 1).Append(' ').Append(F(pn.AlongM, "F0")).Append(" m ")
                  .Append(Short(c.NameOf(pn.Member, pn.Head))).Append(" d ").Append(Sg(pn.DeflectionDeg));
                if (c.HasTrains)
                    sb.Append(" (").Append(Sg(pn.TightDeg)).Append(" / ").Append(Sg(pn.HeavyDeg)).Append(") ").Append(LiftAlignMath.KindLetter(kind))
                      .Append(had && kind != before ? " (was " + LiftAlignMath.KindLetter(before) + ")" : string.Empty)
                      .Append(pn.Head != was ? " head " + was + " -> " + pn.Head : string.Empty);
                else
                    sb.Append(" (bare ").Append(Sg(pn.BareDeg)).Append(')');
            }
            if (changed == 0)
                return;
            string counts = c.HasTrains
                ? $"support {s}, hold-down {h}, push-pull {p}, twin heads {twins} ({c.Twins.Length} twin(s) loaded for {c.TypeId}), over cap {over}"
                : $"tram saddles: over the saddle cap ({2f * c.SaddleHalfCapDeg:F0} deg bend) {over}, bare-rope breakover under {LiftAlignMath.SaddleMinBreakDeg:F2} deg at {under} tower(s)";
            Mod.Log.Info($"Towers [angles]: {head} — {changed} new or changed kind(s) / head(s); {counts}; " +
                         $"d = in - out (tight / heavy load case), S / H / P: {sb}");
            for (int i = 0; i < plan.AngleNotes.Count; i++)
                Mod.Log.Info($"Towers [angles]: {head} — {plan.AngleNotes[i]}");
        }

        private void Write(List<LiftTowerDiagSystem.Hop> path, Target[] targets, float hanging)
        {
            var touched = new HashSet<Entity>();
            for (int i = 0; i < targets.Length; i++)
            {
                Target t = targets[i];
                if (!t.Write)
                    continue;
                touched.Add(t.Node);
                Game.Net.Node node = EntityManager.GetComponentData<Game.Net.Node>(t.Node);
                node.m_Position = t.New;
                EntityManager.SetComponentData(t.Node, node);
                float e = t.Elevation;
                if (e > 0f)
                {
                    var elev = new Game.Net.Elevation(new float2(e, e));
                    if (EntityManager.HasComponent<Game.Net.Elevation>(t.Node))
                        EntityManager.SetComponentData(t.Node, elev);
                    else
                        EntityManager.AddComponentData(t.Node, elev);
                }
                else if (EntityManager.HasComponent<Game.Net.Elevation>(t.Node))
                {
                    EntityManager.RemoveComponent<Game.Net.Elevation>(t.Node);
                }
                EntityManager.AddComponent<Updated>(t.Node);
            }
            // Every edge of the path with a written end: the engine's power-line curve between the (new) node points.
            for (int i = 0; i < path.Count - 1; i++)
            {
                Entity edgeE = path[i].NextEdge;
                if (edgeE == Entity.Null || !EntityManager.TryGetComponent<Game.Net.Edge>(edgeE, out var edge) ||
                    !(touched.Contains(edge.m_Start) || touched.Contains(edge.m_End)))
                    continue;
                float3 a = EntityManager.GetComponentData<Game.Net.Node>(edge.m_Start).m_Position;
                float3 d = EntityManager.GetComponentData<Game.Net.Node>(edge.m_End).m_Position;
                LiftTowerEdit.HangingCurve(a, d, hanging, out float3 b, out float3 c);
                var curve = new Game.Net.Curve { m_Bezier = new Bezier4x3(a, b, c, d) };
                curve.m_Length = MathUtils.Length(curve.m_Bezier);
                EntityManager.SetComponentData(edgeE, curve);
                EntityManager.AddComponent<Updated>(edgeE);
                // Both end nodes, as GroundHeightSystem does for a re-curved edge (:678-680): the station stub node's geometry
                // follows the edge.
                if (!touched.Contains(edge.m_Start))
                    EntityManager.AddComponent<Updated>(edge.m_Start);
                if (!touched.Contains(edge.m_End))
                    EntityManager.AddComponent<Updated>(edge.m_End);
            }
        }


        /// <summary>True when every inner node lies within StraightTolM (xz) of the first-to-last segment: then sliding a node along
        /// the polyline keeps the line's shape. <paramref name="worst"/> = the largest offset.</summary>
        private static bool Straight(float3[] pts, out float worst)
        {
            worst = 0f;
            float2 a = pts[0].xz, b = pts[pts.Length - 1].xz;
            float2 ab = b - a;
            float len = math.length(ab);
            if (len < 1e-3f)
                return false;
            float2 dir = ab / len;
            for (int i = 1; i < pts.Length - 1; i++)
            {
                float2 ap = pts[i].xz - a;
                worst = math.max(worst, math.abs(ap.x * dir.y - ap.y * dir.x));
            }
            return worst <= StraightTolM;
        }

        private static readonly List<Game.Net.Curve> s_RopeCurves = new List<Game.Net.Curve>();   // StationRope scratch (main thread)

        /// <summary>The rope height at a station end: the lowest end point (at the station) of the HV rope lanes of the end edge. This is
        /// the lane LaneSystem anchored to the station (FindAnchor, LaneSystem.cs:4116-4121). The result is <paramref name="fallback"/>
        /// (node y + the shortest tower's rope) when the edge has none. The HV test is CableLanePrefabs' (UtilityTypes.HighVoltageLine =
        /// 0x40: every carrier rope of the four lines). The tram's LV haul rope carries no cabin.
        /// <paramref name="run"/>: how far past the node, along the line away from <paramref name="otherXz"/> (the next node), that
        /// lane end lies (LiftLineInput.AnchorRunM; 0 without a lane). A station's anchor lies inside the station (DQ top 3.875 m).</summary>
        internal static float StationRope(EntityManager em, Entity endNode, Entity edge, float3 nodePos, float fallback, float2 otherXz, out bool fromLane, out float run)
        {
            fromLane = false;
            run = 0f;
            float3 at = default;
            if (!LiftRopeLanes.Curves(em, edge, s_RopeCurves, utilityLaneOnly: true))
                return fallback;
            float best = float.PositiveInfinity;
            for (int i = 0; i < s_RopeCurves.Count; i++)
            {
                Game.Net.Curve lc = s_RopeCurves[i];
                float3 p = math.distancesq(lc.m_Bezier.a.xz, nodePos.xz) <= math.distancesq(lc.m_Bezier.d.xz, nodePos.xz) ? lc.m_Bezier.a : lc.m_Bezier.d;
                if (math.distance(p.xz, nodePos.xz) > 30f)
                    continue;   // not this end
                if (p.y < best)
                {
                    best = p.y;
                    at = p;
                }
            }
            if (float.IsPositiveInfinity(best))
                return fallback;
            fromLane = true;
            run = LiftLineInput.AnchorRunM(at.xz, nodePos.xz, otherXz);
            return best;
        }

        /// <summary>Per path span, the offset of this line's own cut ceiling above the edge curve: the edge composition's m_HeightRange.min
        /// (NetCompositionData) + its TerrainComposition m_MinHeightOffset (middle), the sum TerrainSystem.AddSegment uses
        /// (TerrainSystem.cs:1397-1516). The offset uses the prefab's default range and the pieces' 0 when the edge has no composition
        /// yet.</summary>
        private float[] CutOffsets(List<LiftTowerDiagSystem.Hop> path, NetGeometryData netGeo)
        {
            var off = new float[math.max(1, path.Count - 1)];
            for (int i = 0; i < path.Count - 1; i++)
            {
                float min = netGeo.m_DefaultHeightRange.min;
                float terr = LiftTowerEdit.PieceMinHeightOffsetM;
                Entity e = path[i].NextEdge;
                if (e != Entity.Null && EntityManager.TryGetComponent<Game.Net.Composition>(e, out var comp) &&
                    EntityManager.TryGetComponent<NetCompositionData>(comp.m_Edge, out var ncd))
                {
                    min = ncd.m_HeightRange.min;
                    if (EntityManager.TryGetComponent<TerrainComposition>(comp.m_Edge, out var tc))
                        terr = tc.m_MinHeightOffset.y;
                }
                off[i] = min + terr;
            }
            return off;
        }

        /// <summary>The line as a fit built it: every inner node's Game.Net.Elevation is exactly (E, E) of the member and
        /// head MemberOf reads from it, and the evidence is not all zero (a node raised to a member or twin, or every node classified this
        /// session). An engine-drawn line on the ground (no Elevation) or the tool's fresh nodes (engine elevations such as (7.93, 0)) are
        /// not built and always take the fit.</summary>
        private bool Built(List<LiftTowerDiagSystem.Hop> path, LiftTowerPlanConstants c, int[] members, LiftTowerHead[] heads)
        {
            bool raised = false, known = true;
            for (int i = 1; i < path.Count - 1; i++)
            {
                float e = LiftTowerEdit.ElevationM(c, members[i - 1], heads[i - 1]);
                if (ElevationOff(path[i].Node, e))
                    return false;
                raised |= e > 0f;
                known &= m_Kinds.ContainsKey(path[i].Node);
            }
            return raised || known;
        }

        /// <summary>A station's connection node by the census rule (LiftCensusSystem.IsStationNode: stations-first the station-owned
        /// stub node, line-first the line's own node with the station's stub edge on it), else any owned node.</summary>
        private bool IsStationEnd(Entity node) =>
            (m_Census != null && m_Census.IsStationNode(node)) || EntityManager.HasComponent<Owner>(node);

        /// <summary>True when the node's Game.Net.Elevation is not exactly (E, E) for E = <paramref name="e"/> (0 = no component or
        /// (0, 0)), within 0.05 m.</summary>
        private bool ElevationOff(Entity node, float e)
        {
            bool has = EntityManager.TryGetComponent<Game.Net.Elevation>(node, out var el);
            if (e <= 0f)
                return has && math.any(math.abs(el.m_Elevation) > 0.05f);
            return !has || math.any(math.abs(el.m_Elevation - e) > 0.05f);
        }

        private static string Short(string member) => member.Replace("SkiLiftTower", string.Empty).Replace("SkiTramTower", "T").Replace("SkiTBarTower", "TB");
        private static string F(float v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
        private static string Sg(float v) => (v >= 0f ? "+" : string.Empty) + v.ToString("F1", CultureInfo.InvariantCulture);
    }
}
