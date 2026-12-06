// Test slot 7 (r12 lunch, R12-LUNCH-REPORT "Slot 7 checks" item 1 and its idea "read the real link distances"): the lunch links of every
// station with their meters, read from SkiRiderSystem's private m_LunchLinks (station -> List<LunchLinkTo {Lodge, DistM}>) by reflection
// after DevLunchRead has refreshed them. Read-only; dev bridge code, never player code.
// Op {op:"rider", action:"lunchlinks"} replies `stations`: per station its id, prefab, position, and `links` (lodge id, prefab, position,
// distM = the mod's own link distance, planM / dy = the transform-to-transform plan distance and height difference, for comparison),
// sorted by distM; `nearest` (the lodge with the smallest distM) and `inReach` (the lodges within the nearest + reachExtraM, the
// PickLodgeBySeats rule, seats aside), and `reachExtraM` (SkiLunchRules.ReachExtraM).
// Op {op:"roads", x0, z0, x1, z1} (T352D B-1, the Corwen recapture with roads): road edges in the extras.json roads[] form, see RoadsCommand.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject RiderLunchLinks()
        {
            object system = RiderSystem();
            RiderCall("DevLunchRead");   // refreshes m_LunchLinks (RefreshLunchLinks) like the lunchread action
            FieldInfo f = m_RiderType.GetField("m_LunchLinks", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("SkiRiderSystem has no m_LunchLinks (the mod is older than T351a)");
            var dict = (IDictionary)f.GetValue(system);
            Type rules = m_RiderType.Assembly.GetType("SkiResortMod.Systems.SkiLunchRules");
            object extraObj = rules?.GetField("ReachExtraM", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            float extra = extraObj != null ? Convert.ToSingle(extraObj) : 150f;
            var stations = new JArray();
            foreach (DictionaryEntry kv in dict)
            {
                var station = (Entity)kv.Key;
                float3 sp = EntityManager.HasComponent<OTransform>(station) ? EntityManager.GetComponentData<OTransform>(station).m_Position : float3.zero;
                var links = new List<(Entity lodge, float distM)>();
                foreach (object k in (IEnumerable)kv.Value)
                {
                    Type kt = k.GetType();
                    var lodge = (Entity)kt.GetField("Lodge").GetValue(k);
                    float d = (float)kt.GetField("DistM").GetValue(k);
                    links.Add((lodge, d));
                }
                links.Sort((a, b) => a.distM.CompareTo(b.distM));
                float best = links.Count > 0 ? links[0].distM : float.MaxValue;
                var arr = new JArray();
                var inReach = new JArray();
                foreach ((Entity lodge, float d) in links)
                {
                    float3 lp = EntityManager.HasComponent<OTransform>(lodge) ? EntityManager.GetComponentData<OTransform>(lodge).m_Position : float3.zero;
                    arr.Add(new JObject { ["lodge"] = EntityId(lodge), ["prefab"] = PrefabNameOf(lodge), ["pos"] = Vec(lp), ["distM"] = Math.Round(d, 1),
                        ["planM"] = Math.Round(math.distance(sp.xz, lp.xz), 1), ["dy"] = Math.Round(lp.y - sp.y, 1) });
                    if (d <= best + extra)
                        inReach.Add(EntityId(lodge));
                }
                stations.Add(new JObject { ["station"] = EntityId(station), ["prefab"] = PrefabNameOf(station), ["pos"] = Vec(sp), ["links"] = arr,
                    ["nearest"] = links.Count > 0 ? EntityId(links[0].lodge) : null, ["inReach"] = inReach });
            }
            return new JObject { ["stations"] = stations, ["count"] = stations.Count, ["reachExtraM"] = extra, ["frame"] = m_Simulation.frameIndex };
        }

        /// <summary>Op {op:"roads", x0, z0, x1, z1} (test slot 7, T352D B-1: the Corwen recapture with roads): every road edge whose curve
        /// end lies in the box, in the panorama scene's extras.json form (tests/PanoramaBatch/Scene.cs header): widthM (the prefab's
        /// NetGeometryData default width), kind as the mod's snapshot classes it (PanoramaSystem.cs: UseHighwayRules = highway, speed limit
        /// 15.2 m/s and up = major, else small), highway, name (NameSystem.GetRenderedLabelName of the edge's aggregate, "" when none or
        /// unresolved), pts [x, z, ...] sampled every 12 m (the snapshot's RoadStepM). Read-only.</summary>
        private JObject RoadsCommand(JObject args)
        {
            float x0 = (float?)args["x0"] ?? -1e9f, z0 = (float?)args["z0"] ?? -1e9f, x1 = (float?)args["x1"] ?? 1e9f, z1 = (float?)args["z1"] ?? 1e9f;
            var names = World.GetExistingSystemManaged<Game.UI.NameSystem>();
            var q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.Road>(), ComponentType.ReadOnly<Game.Net.Curve>(), ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Game.Prefabs.PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Game.Common.Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
            });
            var roads = new JArray();
            int skipped = 0, named = 0;
            var aggNames = new Dictionary<Entity, string>();
            using (var es = q.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                foreach (Entity e in es)
                {
                    var curve = EntityManager.GetComponentData<Game.Net.Curve>(e);
                    Entity prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab;
                    float3 a = curve.m_Bezier.a, d = curve.m_Bezier.d;
                    bool inA = a.x >= x0 && a.x <= x1 && a.z >= z0 && a.z <= z1, inD = d.x >= x0 && d.x <= x1 && d.z >= z0 && d.z <= z1;
                    if ((!inA && !inD) || !EntityManager.HasComponent<Game.Prefabs.RoadData>(prefab))
                    {
                        skipped++;
                        continue;
                    }
                    var rd = EntityManager.GetComponentData<Game.Prefabs.RoadData>(prefab);
                    bool highway = (rd.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
                    string kind = highway ? "highway" : rd.m_SpeedLimit >= 15.2f ? "major" : "small";
                    float width = EntityManager.HasComponent<Game.Prefabs.NetGeometryData>(prefab) ? EntityManager.GetComponentData<Game.Prefabs.NetGeometryData>(prefab).m_DefaultWidth : 12f;
                    string name = "";
                    if (EntityManager.HasComponent<Game.Net.Aggregated>(e))
                    {
                        Entity agg = EntityManager.GetComponentData<Game.Net.Aggregated>(e).m_Aggregate;
                        if (agg != Entity.Null && !aggNames.TryGetValue(agg, out name))
                        {
                            try { name = names?.GetRenderedLabelName(agg) ?? ""; } catch (Exception) { name = ""; }
                            if (string.IsNullOrWhiteSpace(name) || name.IndexOf('[') >= 0 || name.IndexOf(']') >= 0)
                                name = "";
                            name = name.Trim();
                            aggNames[agg] = name;
                        }
                        name = name ?? "";
                    }
                    if (name.Length > 0)
                        named++;
                    int n = math.clamp((int)math.ceil(curve.m_Length / 12f) + 1, 2, 64);
                    var pts = new JArray();
                    for (int k = 0; k < n; k++)
                    {
                        float3 p = Colossal.Mathematics.MathUtils.Position(curve.m_Bezier, k / (float)(n - 1));
                        pts.Add(Math.Round(p.x, 1));
                        pts.Add(Math.Round(p.z, 1));
                    }
                    roads.Add(new JObject { ["widthM"] = Math.Round(width, 2), ["kind"] = kind, ["highway"] = highway, ["name"] = name, ["prefab"] = m_Prefabs.GetPrefabName(prefab),
                        ["edge"] = EntityId(e), ["speedMps"] = Math.Round(rd.m_SpeedLimit, 2), ["pts"] = pts });
                }
            }
            q.Dispose();
            return new JObject { ["roads"] = roads, ["count"] = roads.Count, ["named"] = named, ["skipped"] = skipped, ["aggregates"] = aggNames.Count };
        }
    }
}
