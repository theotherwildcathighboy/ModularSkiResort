// LiftCorridorRefellSystem: once per load (Game mode), applies the lift tree corridor rule to every built line (LiftTreeCorridor.Refell),
// so a line from an older save gets the same clear corridor as a new build.
// Fells trees only (a TreeData prefab with no Owner, not burning, not deleted: LiftLineToolSystem.FellableTree); no refund, no cost.
// Idempotent: a felled tree is not in the next save, so the next load finds the corridors clear and logs 0.
// Scheduling (load-bearing): Modification4B (Mod.cs), so the Deleted tag reaches Objects.SearchSystem at Modification5 before CleanUpSystem
// destroys the tree; a tag set at UIUpdate or later leaves a destroyed tree in the search tree (gate check-ui-phase-deletes).
// Logs: one "Lift [trees]" line per load; one "!!!" line on an exception, then off until the next load.
// Engine notes: EngineNotes/LiftCorridorRefellSystem.md

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftCorridorRefellSystem : GameSystemBase
    {
        /// <summary>Frames after the load before the pass (the static search tree and the station sub-nets settle).</summary>
        internal const int WaitFrames = 120;
        /// <summary>Frames the pass waits at most for the line prefabs to resolve; then it says so and gives up for this load.</summary>
        internal const int GiveUpFrames = 1200;

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private Game.Objects.SearchSystem m_TreeSearch;
        private EntityQuery m_EdgeQuery;
        private bool m_Pending, m_Disabled;
        private ErrorLatch m_Error;
        private int m_Frames;

        /// <summary>The last pass: trees felled (dev / bridge).</summary>
        internal int LastFelled { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_EdgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Edge>(),
                    ComponentType.ReadOnly<Curve>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Owner>(),
                },
            });
            Mod.Log.Info($"{nameof(LiftCorridorRefellSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending = mode == GameMode.Game;
            m_Disabled = false;
            m_Frames = 0;
            LastFelled = 0;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftCorridorRefellSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Pending || m_Disabled)
                return;
            if (++m_Frames < WaitFrames)
                return;
            try
            {
                IReadOnlyDictionary<Entity, LiftTypeDef> types = m_PrefabCatalog.LiftLineTypes;
                if (types == null || types.Count == 0)
                {
                    if (m_Frames < GiveUpFrames)
                        return;
                    m_Pending = false;
                    Mod.Log.Info("Lift [trees]: load pass: no lift line prefab found this load; nothing to check");
                    return;
                }
                m_Pending = false;
                Pass(types);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Pending = false;
                m_Error.Fail(nameof(LiftCorridorRefellSystem), " - trees in old lift lines stay until their sections are redone. Please " +
                                                               "report this stack", e);
            }
        }

        /// <summary>One query box: a segment of one lift type, its bounds grown by the type's reach.</summary>
        private struct Probe
        {
            public int Type;      // index into the typed lines
            public Bounds2 Box;
        }

        private void Pass(IReadOnlyDictionary<Entity, LiftTypeDef> types)
        {
            HashSet<Entity> stationPrefabs = m_PrefabCatalog.StationPrefabSet;
            var byType = new Dictionary<LiftTypeDef, LiftTreeCorridor.TypedLine>();
            var lines = new List<LiftTreeCorridor.TypedLine>(4);
            var probes = new List<Probe>(256);
            var segBoxes = new List<(int Type, int Seg, Bounds2 Box)>(256);
            var feet = new List<LiftTreeCorridor.Footprint>(16);
            var stations = new HashSet<Entity>();
            var stubs = new HashSet<Entity>();
            int sections = 0;
            EntityManager em = EntityManager;

            using (NativeArray<Entity> edges = m_EdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_EdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!types.TryGetValue(prefabs[i].m_Prefab, out LiftTypeDef def) || def == null)
                        continue;
                    if (!byType.TryGetValue(def, out LiftTreeCorridor.TypedLine line))
                    {
                        line = new LiftTreeCorridor.TypedLine { Def = def };
                        byType[def] = line;
                        lines.Add(line);
                    }
                    Curve curve = em.GetComponentData<Curve>(edges[i]);
                    sections++;
                    // the line edge, straight between its nodes (the tool's courses), with the rope heights of its ends
                    line.Segments.Add(new LiftTreeCorridor.Segment(curve.m_Bezier.a, curve.m_Bezier.d));
                    // each end node's station stub edges (owned by a station), in plan (the tool's AddStubEdges)
                    Edge edge = em.GetComponentData<Edge>(edges[i]);
                    AddStubs(edge.m_Start, line, stationPrefabs, stations, stubs);
                    AddStubs(edge.m_End, line, stationPrefabs, stations, stubs);
                }
            }
            if (sections == 0)
            {
                LastFelled = 0;
                Mod.Log.Info("Lift [trees]: load pass: no built lift line; nothing to fell");
                return;
            }
            foreach (Entity st in stations)
            {
                if (em.TryGetComponent(st, out Game.Objects.Transform tr) && em.TryGetComponent(st, out PrefabRef pr) &&
                    em.TryGetComponent(pr.m_Prefab, out ObjectGeometryData geo))
                    feet.Add(LiftTreeCorridor.FootprintOf(tr.m_Position, tr.m_Rotation, geo.m_Bounds.min, geo.m_Bounds.max));
            }
            for (int t = 0; t < lines.Count; t++)
            {
                float reach = LiftTreeCorridor.QueryReachM(lines[t].Def);
                for (int s = 0; s < lines[t].Segments.Count; s++)
                {
                    LiftTreeCorridor.Segment seg = lines[t].Segments[s];
                    var box = new Bounds2(math.min(seg.A, seg.B) - reach, math.max(seg.A, seg.B) + reach);
                    probes.Add(new Probe { Type = t, Box = box });
                    segBoxes.Add((t, s, box));
                }
            }
            for (int f = 0; f < feet.Count; f++)
            {
                LiftTreeCorridor.FootprintBox(feet[f], LiftTreeCorridor.FootprintReachM, out float2 fmin, out float2 fmax);
                probes.Add(new Probe { Type = -1, Box = new Bounds2(fmin, fmax) });
            }

            if (m_TreeSearch == null)
                m_TreeSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_TreeSearch.GetStaticSearchTree(readOnly: true, out JobHandle treeDeps);
            treeDeps.Complete();

            var seen = new HashSet<Entity>();
            var near = new List<LiftTreeCorridor.TypedLine>(4);
            var nearByType = new LiftTreeCorridor.TypedLine[lines.Count];
            int felled = 0, footprint = 0, under = 0, capped = 0, looked = 0;
            var fell = new NativeList<Entity>(256, Allocator.Temp);
            var results = new NativeList<Entity>(256, Allocator.Temp);
            try
            {
                for (int p = 0; p < probes.Count; p++)
                {
                    Probe probe = probes[p];
                    results.Clear();
                    var it = new SkiGladeToolSystem.TreeBoundsIterator { m_Bounds = probe.Box, m_UseTriangle = false, m_Results = results };
                    tree.Iterate(ref it);
                    if (results.Length == 0)
                        continue;
                    // the segments that can be nearest to a tree of this box: every segment whose own reach box meets it (the nearest
                    // segment of a type lies within that type's reach of a tree any of its corridors can fell)
                    near.Clear();
                    for (int t = 0; t < lines.Count; t++)
                    {
                        if (nearByType[t] == null)
                            nearByType[t] = new LiftTreeCorridor.TypedLine { Def = lines[t].Def };
                        nearByType[t].Segments.Clear();
                    }
                    for (int b = 0; b < segBoxes.Count; b++)
                        if (MathUtils.Intersect(segBoxes[b].Box, probe.Box))
                            nearByType[segBoxes[b].Type].Segments.Add(lines[segBoxes[b].Type].Segments[segBoxes[b].Seg]);
                    for (int t = 0; t < lines.Count; t++)
                        if (nearByType[t].Segments.Count > 0)
                            near.Add(nearByType[t]);
                    for (int r = 0; r < results.Length; r++)
                    {
                        Entity e = results[r];
                        if (!seen.Add(e) || !LiftLineToolSystem.FellableTree(em, e, out float2 trunk, out float crown, out float top))
                            continue;
                        looked++;
                        LiftTreeCorridor.RefellVerdict v = LiftTreeCorridor.Refell(trunk, crown, top, feet, near);
                        if (v == LiftTreeCorridor.RefellVerdict.UnderCarriers)
                        {
                            under++;
                            continue;
                        }
                        if (v == LiftTreeCorridor.RefellVerdict.Stands)
                            continue;
                        if (felled >= LiftTreeCorridor.MaxFellPerLoad)
                        {
                            capped++;
                            continue;
                        }
                        fell.Add(e);
                        felled++;
                        if (v == LiftTreeCorridor.RefellVerdict.Footprint)
                            footprint++;
                    }
                }
                if (fell.Length > 0)
                    em.AddComponent<Deleted>(fell.AsArray());   // vanilla's apply of a bulldoze (ApplyObjectsSystem.cs Delete), one change
            }
            finally
            {
                results.Dispose();
                fell.Dispose();
            }
            LastFelled = felled;

            var widths = new System.Text.StringBuilder();
            for (int t = 0; t < lines.Count; t++)
                widths.Append(t > 0 ? ", " : string.Empty).Append(lines[t].Def.Id).Append(' ')
                      .Append(LiftTreeCorridor.WidthM(lines[t].Def).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(" m");
            string where = $"{sections} lift section(s), {stubs.Count} station stub edge(s), {feet.Count} station footprint(s); corridors {widths} " +
                           $"wide plus any crown within {LiftTreeCorridor.CrownClearM:F2} m of the carriers";
            if (felled == 0 && capped == 0)
                Mod.Log.Info($"Lift [trees]: load pass: every lift corridor is clear ({looked} tree(s) near {where}; {under} well under the " +
                             "carriers stand); nothing to fell");
            else
                Mod.Log.Info($"Lift [trees]: load pass felled {felled} tree(s) standing in built lift lines ({footprint} of them on station " +
                             $"footprints; {where}); {under} well under the carriers stand" +
                             (capped > 0 ? $"; {capped} over the cap of {LiftTreeCorridor.MaxFellPerLoad} stand until the next load" : string.Empty) +
                             "; once: the next load finds the corridors clear");
        }

        /// <summary>The station stub edges at <paramref name="node"/> (ConnectedEdge owned by a station building) as plan pieces of
        /// <paramref name="line"/>, each curve in 4 (LiftLineToolSystem.AddStubEdges); the station goes into <paramref name="stations"/>.</summary>
        private void AddStubs(Entity node, LiftTreeCorridor.TypedLine line, HashSet<Entity> stationPrefabs, HashSet<Entity> stations,
                              HashSet<Entity> stubs)
        {
            EntityManager em = EntityManager;
            if (node == Entity.Null || !em.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected))
                return;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity e = connected[i].m_Edge;
                if (!em.TryGetComponent(e, out Owner owner) || !em.TryGetComponent(owner.m_Owner, out PrefabRef opr) ||
                    stationPrefabs == null || !stationPrefabs.Contains(opr.m_Prefab) || em.HasComponent<Deleted>(e) ||
                    !em.TryGetComponent(e, out Curve curve))
                    continue;
                stations.Add(owner.m_Owner);
                if (!stubs.Add(e))
                    continue;
                float2 prev = curve.m_Bezier.a.xz;
                for (int k = 1; k <= 4; k++)
                {
                    float2 next = MathUtils.Position(curve.m_Bezier, k * 0.25f).xz;
                    line.Segments.Add(new LiftTreeCorridor.Segment(prev, next));
                    prev = next;
                }
            }
        }
    }
}
