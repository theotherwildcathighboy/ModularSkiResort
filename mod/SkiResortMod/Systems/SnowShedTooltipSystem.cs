// Mouse tooltip for a snow shed being drawn (1.1 r46, owner decision 2026-12-09 "option 2 now for 1.1": avalanche debris and snow sheds
// use height honestly). A shed covers a road, track or path only within SnowShedRules.BandDyM of its own height (the debris test,
// SnowShedRules.UnderShed). The shed stands on the terrain (FencePrefab, OnGround), so a shed drawn along a road the net tool raised or cut
// covers nothing there, and nothing said so. While the vanilla net tool previews shed edges (Temp edges of a SkiSnowShed* prefab), this
// system finds the hosts near them (Game.Net.SearchSystem's net search tree, the debris test's own lookup) and SnowShedRules.HostOffset
// decides: a host BandDyM or more above or below the shed along OffShareMin of its length gets one warning line, a fact with the median
// height difference in the player's units (DisplayText.Height: m or ft). Tunnels are left out (a tunnel needs no shed). The work runs only
// when the preview changes (a key over the Temp shed edges' entities and end points); the line's text is rebuilt only when what it shows
// changes. One "Shed [tooltip]" log line per shown change. Mod.cs: UpdateAfter TempCostTooltipSystem at UITooltip. A "!!!" ERROR disables it
// until the next load.
// Engine notes: EngineNotes/SnowShedTooltipSystem.md

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SnowShedTooltipSystem : TooltipSystemBase
    {
        /// <summary>The line's keys: KeyPrefix + "ABOVE[Road]", "BELOW[Track]" ... (SnowShedRules.HostKindNames), with {HEIGHT}.</summary>
        public const string KeyPrefix = "SkiResort.ShedTooltip.";
        private const float HostReachM = 20f;   // the search margin around the shed: more than the widest shed's half width (12 m)

        private Game.Net.SearchSystem m_NetSearch;
        private PrefabSystem m_Prefabs;
        private EntityQuery m_TempEdgeQuery;
        private StringTooltip m_Line;
        private uint m_Key;
        private bool m_Show, m_Disabled;
        private string m_ShownKey;
        private int m_ShownWhole = int.MinValue, m_ShownUnits = -1;
        private float m_OffsetM;
        private string m_LineKey;
        private readonly List<float3[]> m_Hosts = new List<float3[]>(8);
        private readonly List<int> m_HostKinds = new List<int>(8);
        private readonly List<float3> m_Spine = new List<float3>(64);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_TempEdgeQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.Exclude<Deleted>());
            m_Line = new StringTooltip { path = "skiShedHostOffset", color = TooltipColor.Warning };
            Mod.Log.Info($"{nameof(SnowShedTooltipSystem)} created");
        }

        protected override void OnUpdate()
        {
            if (m_Disabled)
                return;
            if (m_TempEdgeQuery.IsEmptyIgnoreFilter)
            {
                m_Key = 0;
                m_Show = false;
                return;
            }
            try
            {
                uint key = PreviewKey(out ShedClass cls);
                if (key == 0)
                {
                    m_Key = 0;
                    m_Show = false;
                    return;
                }
                if (key != m_Key)
                {
                    m_Key = key;
                    Measure(cls);
                }
                if (!m_Show)
                    return;
                int whole = DisplayUnits.Whole(math.abs(m_OffsetM));
                int units = DisplayState.Packed;
                if (!string.Equals(m_LineKey, m_ShownKey, StringComparison.Ordinal) || whole != m_ShownWhole || units != m_ShownUnits)
                {
                    m_ShownKey = m_LineKey;
                    m_ShownWhole = whole;
                    m_ShownUnits = units;
                    m_Line.value = LocalizedString.Id(m_LineKey, ("HEIGHT", DisplayText.Height(math.abs(m_OffsetM))));
                    Mod.Log.Info($"Shed [tooltip] {m_LineKey}: a host runs {m_OffsetM:F1} m off the shed being drawn (band {SnowShedRules.BandDyM:F0} m)");
                }
                AddMouseTooltip(m_Line);
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! {nameof(SnowShedTooltipSystem)} EXCEPTION — the snow shed height line is off until the next game load " +
                              $"(the sheds themselves still work):\n{ex}");
            }
        }

        /// <summary>An order-free key over the Temp shed edges (entity, end points in cm); 0 when none is a shed. <paramref name="cls"/>: the
        /// first shed edge's width class (a drawing uses one prefab).</summary>
        private uint PreviewKey(out ShedClass cls)
        {
            cls = null;
            uint key = 0;
            using (NativeArray<Entity> edges = m_TempEdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> refs = m_TempEdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (NativeArray<Curve> curves = m_TempEdgeQuery.ToComponentDataArray<Curve>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!SnowShedSystem.IsShedPrefab(EntityManager, refs[i].m_Prefab))
                        continue;
                    if (cls == null)
                        cls = SnowShedRules.ClassOf(m_Prefabs.GetPrefabName(refs[i].m_Prefab));
                    Bezier4x3 b = curves[i].m_Bezier;
                    key ^= SnowShedRules.EdgeKey(edges[i].Index, edges[i].Version, b.a, b.d, refs[i].m_Prefab.Index);
                }
            }
            return cls == null ? 0u : key | 1u;
        }

        /// <summary>The Temp shed edges' spines (every SpineStepM) against the hosts near them: m_Show, m_LineKey, m_OffsetM.</summary>
        private void Measure(ShedClass cls)
        {
            m_Show = false;
            m_Spine.Clear();
            m_Hosts.Clear();
            m_HostKinds.Clear();
            var area = new Bounds2(new float2(float.MaxValue), new float2(float.MinValue));
            using (NativeArray<Entity> edges = m_TempEdgeQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> refs = m_TempEdgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (NativeArray<Curve> curves = m_TempEdgeQuery.ToComponentDataArray<Curve>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!SnowShedSystem.IsShedPrefab(EntityManager, refs[i].m_Prefab))
                        continue;
                    int n = SnowShedRules.SpineSamples(curves[i].m_Length);
                    for (int j = 0; j < n; j++)
                        m_Spine.Add(MathUtils.Position(curves[i].m_Bezier, j / (float)(n - 1)));
                    Bounds3 bb = MathUtils.Bounds(curves[i].m_Bezier);
                    area.min = math.min(area.min, bb.min.xz);
                    area.max = math.max(area.max, bb.max.xz);
                }
            }
            if (m_Spine.Count == 0)
                return;
            area.min -= HostReachM;
            area.max += HostReachM;
            FindHosts(area);
            if (m_Hosts.Count == 0)
                return;
            float half = cls != null ? cls.WidthM * 0.5f : SnowShedRules.Classes[0].WidthM * 0.5f;
            if (!SnowShedRules.HostOffset(m_Spine.ToArray(), half, m_Hosts, m_HostKinds, out _, out float offset, out int kind) || kind < 0)
                return;
            m_Show = true;
            m_OffsetM = offset;
            m_LineKey = KeyPrefix + (offset > 0f ? "ABOVE" : "BELOW") + "[" + SnowShedRules.HostKindNames[kind] + "]";
        }

        /// <summary>The road, track and path edges near the preview (the net search tree; no Temp, no Deleted, no shed, no tunnel), each as a
        /// polyline every SpineStepM with its kind. Main thread; the tree's writers are completed first.</summary>
        private void FindHosts(Bounds2 area)
        {
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new HostIterator { m_Bounds = area, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (!EntityManager.HasComponent<Edge>(e) || EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e) ||
                        !EntityManager.TryGetComponent(e, out PrefabRef pr) || SnowShedSystem.IsShedPrefab(EntityManager, pr.m_Prefab) ||
                        !EntityManager.TryGetComponent(e, out Curve c) || !EntityManager.TryGetComponent(e, out Composition comp))
                        continue;
                    int kind = HostKind(e, comp);
                    if (kind < 0)
                        continue;
                    int n = SnowShedRules.SpineSamples(c.m_Length);
                    var line = new float3[n];
                    for (int j = 0; j < n; j++)
                        line[j] = MathUtils.Position(c.m_Bezier, j / (float)(n - 1));
                    m_Hosts.Add(line);
                    m_HostKinds.Add(kind);
                }
            }
            finally
            {
                found.Dispose();
            }
        }

        /// <summary>The host kind of an edge (the debris test's hosts): a road, a train or tram track, a pedestrian path; -1 for anything else
        /// and for a tunnel (its composition's Tunnel flag).</summary>
        private int HostKind(Entity e, Composition comp)
        {
            if (comp.m_Edge == Entity.Null || !EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data) ||
                (data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0)
                return -1;
            if (EntityManager.HasComponent<Road>(e))
                return SnowShedRules.HostRoad;
            if (EntityManager.HasComponent<TrainTrack>(e) || EntityManager.HasComponent<TramTrack>(e))
                return SnowShedRules.HostTrack;
            if (EntityManager.HasComponent<PathwayComposition>(comp.m_Edge))
                return SnowShedRules.HostPath;
            return -1;
        }

        private struct HostIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 m_Bounds;
            public NativeList<Entity> m_Results;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    m_Results.Add(entity);
            }
        }
    }
}
