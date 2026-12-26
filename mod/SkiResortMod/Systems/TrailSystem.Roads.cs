// TrailSystem.Roads: the major roads a new trail may not cross. The rule is pure (TrailRules.MajorRoad, TrailRules.Refusal(shape, roads,
// old)); this file reads the roads for it: every live road edge whose prefab's RoadData is major (highway rules, or a speed limit at
// TrailRules.MajorRoadMps or more), at grade only (a tunnel or a bridge raised at both ends is no crossing: PlanGeometry.RailAtGrade, the
// planner's Elevation and composition Tunnel test), as plan polylines (its Bezier sampled every RoadSampleM).
// Cached for RoadCacheFrames rendered frames (the stroke tool asks every stroke step; Create / Edit refresh first). One "Trail [roads]"
// line when the count changes. A saved trail across a highway stays: nothing here runs at load, and an edit refuses only a crossing it adds.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        private const float RoadSampleM = 16f;
        private const int RoadCacheFrames = 30;

        private EntityQuery m_RoadQuery;
        private bool m_RoadQueryMade;
        private readonly List<float2[]> m_MajorRoads = new List<float2[]>();
        private readonly Dictionary<Entity, bool> m_MajorPrefab = new Dictionary<Entity, bool>();
        private int m_RoadsFrame = int.MinValue;
        private int m_RoadsLogged = -1;

        /// <summary>The at-grade major road edges as plan polylines (refreshed at most every RoadCacheFrames rendered frames;
        /// <paramref name="fresh"/> reads them now). Main thread.</summary>
        internal IReadOnlyList<float2[]> MajorRoads(bool fresh = false)
        {
            int frame = UnityEngine.Time.frameCount;
            if (!fresh && m_RoadsFrame != int.MinValue && frame - m_RoadsFrame < RoadCacheFrames)
                return m_MajorRoads;
            m_RoadsFrame = frame;
            ReadMajorRoads();
            return m_MajorRoads;
        }

        /// <summary>A road prefab with highway rules, or as fast (TrailRules.MajorRoad).</summary>
        internal bool IsMajorRoad(Entity prefab)
        {
            if (!m_MajorPrefab.TryGetValue(prefab, out bool major))
            {
                major = EntityManager.TryGetComponent(prefab, out RoadData rd) &&
                        TrailRules.MajorRoad((rd.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0, rd.m_SpeedLimit);
                m_MajorPrefab[prefab] = major;
            }
            return major;
        }

        private void ReadMajorRoads()
        {
            if (!m_RoadQueryMade)
            {
                m_RoadQueryMade = true;
                m_RoadQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<PrefabRef>() },
                    None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
                });
            }
            m_MajorRoads.Clear();
            EntityManager em = EntityManager;
            using (NativeArray<Entity> edges = m_RoadQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_RoadQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity prefab = prefabs[i].m_Prefab;
                    if (!IsMajorRoad(prefab))
                        continue;
                    Entity e = edges[i];
                    bool hasElevation = em.TryGetComponent(e, out Elevation el);
                    bool tunnel = em.TryGetComponent(e, out Composition comp) && comp.m_Edge != Entity.Null &&
                                  em.TryGetComponent(comp.m_Edge, out NetCompositionData data) &&
                                  (data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
                    if (!PlanGeometry.RailAtGrade(hasElevation, hasElevation ? el.m_Elevation : float2.zero, tunnel))
                        continue;   // A tunnel, or a bridge a trail passes under
                    Curve curve = em.GetComponentData<Curve>(e);
                    int n = math.clamp((int)math.ceil(curve.m_Length / RoadSampleM), 1, 64);
                    var pts = new float2[n + 1];
                    for (int k = 0; k <= n; k++)
                        pts[k] = MathUtils.Position(curve.m_Bezier, (float)k / n).xz;
                    m_MajorRoads.Add(pts);
                }
            }
            if (m_MajorRoads.Count != m_RoadsLogged)
            {
                m_RoadsLogged = m_MajorRoads.Count;
                Mod.Log.Info($"{Tag} [roads] {m_MajorRoads.Count} at-grade major road edge(s) a new trail may not cross (highway rules or a speed " +
                             $"limit from {TrailRules.MajorRoadMps:F0} m/s; tunnels and bridges excepted; {m_MajorPrefab.Count} road prefab(s) read)");
            }
        }

        /// <summary>The load clears the cache (the prefab table and the edges belong to the city).</summary>
        private void ForgetMajorRoads()
        {
            m_MajorRoads.Clear();
            m_MajorPrefab.Clear();
            m_RoadsFrame = int.MinValue;
            m_RoadsLogged = -1;
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeRoadsTypes()
        {
            GetComponentLookup<Edge>(isReadOnly: true);
            GetComponentLookup<Curve>(isReadOnly: true);
            GetComponentLookup<Road>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
        }
    }
}
