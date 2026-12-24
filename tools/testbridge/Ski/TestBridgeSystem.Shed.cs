// tools/testbridge/TestBridgeSystem.Shed.cs - 1.1 r24/snowshed (docs/research/1.1/R24-SNOWSHED-REPORT.md, test slot 15). Dev bridge code,
// never player code. Op {op:"shed"}. Read only: the production SnowShedSystem does the forge, the portals and the roof snow; this op
// only reads them. (The r23 probe op of the same name lived on branch r23/shedprobe and was never merged.)
//
//   status: the shed system's counters (forged prefabs, shed edges, real ends, joints, portals, deck edges, joint portals, strips, rebuilds) and, per loaded
//        SkiSnowShed* net prefab, its masks now (required, connect, merge, the AllowMirror placement flag).
//   edges: per shed edge (prefab NetData.m_RequiredLayers has bit 30): prefab, start / end node and the shed edges at each, the drawing
//        direction (yaw of the start tangent), the composition Invert flag, the wall side of the drawing direction and the portal kind at
//        each real end (SnowShedRules), the composition width and height range.
//   under: per shed edge, the road / track / path edges under it (Game.Net.SearchSystem's net search tree over the shed bounds, each
//        candidate sampled every ~2 m: xz within the shed half width, |dy| < 3 m) with their covered meters. Power lines are left out by
//        layer (P0c fact P4).
//   inside {kinds (car, train, human)}: moving objects under a shed now (xz within the half width, y from the curve -2 m to + the band
//        top). The caller polls it and counts distinct ids (traffic under the shed).
using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const uint ShedBit = 1u << 30;

        private JObject ShedCommand(JObject args)
        {
            switch ((string)args["action"] ?? "status")
            {
                case "status": return ShedStatus();
                case "edges": return ShedEdgesReply();
                case "under": return ShedUnder();
                case "inside": return ShedInside(args);
                default: throw new ArgumentException("shed: action status | edges | under | inside");
            }
        }

        private JObject ShedStatus()
        {
            var reply = new JObject();
            object sys = R21System("SnowShedSystem");
            foreach (string p in new[] { "Forged", "EdgeCount", "Ends", "Joints", "PortalCount", "DeckEdges", "JointPortals", "StripsShown", "Rebuilds" })
                reply[p] = JToken.FromObject(sys.GetType().GetProperty(p, BindingFlags.Public | BindingFlags.Instance).GetValue(sys));
            var prefabs = new JArray();
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in all)
                {
                    string name = m_Prefabs.GetPrefabName(p);
                    if (name == null || !name.StartsWith("SkiSnowShed", StringComparison.Ordinal))
                        continue;
                    NetData nd = EntityManager.GetComponentData<NetData>(p);
                    EntityManager.TryGetComponent(p, out NetGeometryData geo);
                    EntityManager.TryGetComponent(p, out PlaceableNetData place);
                    prefabs.Add(new JObject
                    {
                        ["prefab"] = name, ["required"] = ((uint)nd.m_RequiredLayers).ToString("X"), ["connect"] = ((uint)nd.m_ConnectLayers).ToString("X"),
                        ["merge"] = ((uint)geo.m_MergeLayers).ToString("X"), ["geometry"] = geo.m_Flags.ToString(),
                        ["allowMirror"] = (place.m_PlacementFlags & Game.Net.PlacementFlags.AllowMirror) != 0, ["placement"] = place.m_PlacementFlags.ToString(),
                    });
                }
            }
            reply["prefabs"] = prefabs;
            return reply;
        }

        private struct BridgeShedEdge
        {
            public Entity Entity;
            public Bezier4x3 Curve;
            public float Half;
            public float Top;
            public Bounds3 Bounds;
            public bool Inverted;
        }

        private List<BridgeShedEdge> BridgeShedEdges()
        {
            var list = new List<BridgeShedEdge>();
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Composition>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!EntityManager.TryGetComponent(prefab, out NetData nd) || ((uint)nd.m_RequiredLayers & ShedBit) == 0)
                        continue;
                    Curve c = EntityManager.GetComponentData<Curve>(e);
                    NetCompositionData ncd = EntityManager.GetComponentData<NetCompositionData>(EntityManager.GetComponentData<Composition>(e).m_Edge);
                    float half = ncd.m_Width * 0.5f;
                    Bounds3 b = MathUtils.Bounds(c.m_Bezier);
                    b.min -= new float3(half, 0f, half);
                    b.max += new float3(half, 0f, half);
                    list.Add(new BridgeShedEdge
                    {
                        Entity = e, Curve = c.m_Bezier, Half = half, Top = ncd.m_HeightRange.max, Bounds = b,
                        Inverted = (ncd.m_Flags.m_General & CompositionFlags.General.Invert) != 0,
                    });
                }
            }
            return list;
        }

        private JObject ShedEdgesReply()
        {
            List<BridgeShedEdge> sheds = BridgeShedEdges();
            object sys = R21System("SnowShedSystem");
            MethodInfo describe = sys.GetType().GetMethod("DescribeEnd", BindingFlags.Public | BindingFlags.Instance);
            var set = new HashSet<Entity>();
            foreach (BridgeShedEdge s in sheds)
                set.Add(s.Entity);
            var rows = new JArray();
            foreach (BridgeShedEdge s in sheds)
            {
                Edge edge = EntityManager.GetComponentData<Edge>(s.Entity);
                var ends = new JArray();
                for (int side = 0; side < 2; side++)
                {
                    Entity node = side == 0 ? edge.m_Start : edge.m_End;
                    int n = 0;
                    DynamicBuffer<ConnectedEdge> ce = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                    for (int i = 0; i < ce.Length; i++)
                        if (set.Contains(ce[i].m_Edge))
                            n++;
                    bool atEnd = side == 1;
                    ends.Add(new JObject
                    {
                        ["node"] = EntityId(node), ["shedEdges"] = n, ["realEnd"] = n == 1,
                        ["portal"] = (string)describe.Invoke(sys, new object[] { s.Entity, atEnd }),   // Ground or Deck, R or L; none
                    });
                }
                float3 t = MathUtils.StartTangent(s.Curve);
                rows.Add(new JObject
                {
                    ["edge"] = EntityId(s.Entity), ["prefab"] = PrefabNameOf(s.Entity), ["lengthM"] = Math.Round(MathUtils.Length(s.Curve), 1),
                    ["yawDeg"] = Math.Round(math.degrees(math.atan2(t.x, t.z)), 1), ["inverted"] = s.Inverted,
                    ["wall"] = s.Inverted ? "left of the drawing direction" : "right of the drawing direction",
                    ["width"] = s.Half * 2f, ["bandTop"] = s.Top, ["start"] = ends[0], ["end"] = ends[1],
                });
            }
            return new JObject { ["sheds"] = rows.Count, ["rows"] = rows };
        }

        private struct BridgeShedIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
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

        private JObject ShedUnder()
        {
            Game.Net.SearchSystem search = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = search.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var rows = new JArray();
            var found = new NativeList<Entity>(64, Allocator.Temp);
            const Layer hostLayers = Layer.Road | Layer.TrainTrack | Layer.Pathway | Layer.TramTrack | Layer.SubwayTrack;
            try
            {
                foreach (BridgeShedEdge s in BridgeShedEdges())
                {
                    found.Clear();
                    var it = new BridgeShedIterator { m_Bounds = s.Bounds.xz, m_Results = found };
                    tree.Iterate(ref it);
                    var hosts = new JArray();
                    for (int k = 0; k < found.Length; k++)
                    {
                        Entity e = found[k];
                        if (e == s.Entity || !EntityManager.HasComponent<Edge>(e) || !EntityManager.TryGetComponent(e, out Curve hc) ||
                            EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e))
                            continue;
                        Entity hp = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                        Layer req = EntityManager.TryGetComponent(hp, out NetData hn) ? hn.m_RequiredLayers : Layer.None;
                        if ((req & hostLayers) == 0)
                            continue;
                        int n = math.max(2, (int)math.ceil(hc.m_Length / 2f) + 1);
                        int hit = 0;
                        for (int i = 0; i < n; i++)
                        {
                            float3 p = MathUtils.Position(hc.m_Bezier, i / (float)(n - 1));
                            float d = MathUtils.Distance(s.Curve.xz, p.xz, out float tt);
                            if (d <= s.Half && math.abs(MathUtils.Position(s.Curve, tt).y - p.y) < 3f)
                                hit++;
                        }
                        if (hit == 0)
                            continue;
                        hosts.Add(new JObject
                        {
                            ["edge"] = EntityId(e), ["prefab"] = PrefabNameOf(e), ["layers"] = req.ToString(),
                            ["coveredM"] = Math.Round(hc.m_Length * hit / n, 1), ["lengthM"] = Math.Round(hc.m_Length, 1),
                            ["sharesNode"] = SharesNode(s.Entity, e),
                        });
                    }
                    rows.Add(new JObject { ["shed"] = EntityId(s.Entity), ["prefab"] = PrefabNameOf(s.Entity), ["halfWidth"] = s.Half, ["hosts"] = hosts });
                }
            }
            finally
            {
                found.Dispose();
            }
            return new JObject { ["sheds"] = rows.Count, ["rows"] = rows };
        }

        /// <summary>The two edges share a node (a shed joined to its host: the P0b road failure).</summary>
        private bool SharesNode(Entity a, Entity b)
        {
            Edge ea = EntityManager.GetComponentData<Edge>(a), eb = EntityManager.GetComponentData<Edge>(b);
            return ea.m_Start == eb.m_Start || ea.m_Start == eb.m_End || ea.m_End == eb.m_Start || ea.m_End == eb.m_End;
        }

        private JObject ShedInside(JObject args)
        {
            var kinds = new List<string>(Names(args["kinds"]));
            if (kinds.Count == 0)
                kinds.AddRange(new[] { "car", "train", "human" });
            List<BridgeShedEdge> sheds = BridgeShedEdges();
            var reply = new JObject { ["sheds"] = sheds.Count };
            foreach (string kind in kinds)
            {
                ComponentType type = kind == "car" ? ComponentType.ReadOnly<Game.Vehicles.Car>()
                    : kind == "train" ? ComponentType.ReadOnly<Game.Vehicles.Train>()
                    : kind == "human" ? ComponentType.ReadOnly<Game.Creatures.Human>()
                    : throw new ArgumentException("shed inside: kinds car | train | human");
                EntityQuery q = EntityManager.CreateEntityQuery(type, ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Deleted>());
                var ids = new JArray();
                int total;
                using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
                {
                    total = all.Length;
                    foreach (Entity e in all)
                    {
                        float3 p = EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position;
                        foreach (BridgeShedEdge s in sheds)
                        {
                            if (!MathUtils.Intersect(s.Bounds.xz, p.xz))
                                continue;
                            float d = MathUtils.Distance(s.Curve.xz, p.xz, out float t);
                            float y = MathUtils.Position(s.Curve, t).y;
                            if (d <= s.Half && p.y > y - 2f && p.y < y + s.Top)
                            {
                                ids.Add(EntityId(e) + "@" + EntityId(s.Entity));
                                break;
                            }
                        }
                    }
                }
                reply[kind] = ids;
                reply[kind + "Total"] = total;
            }
            return reply;
        }
    }
}
