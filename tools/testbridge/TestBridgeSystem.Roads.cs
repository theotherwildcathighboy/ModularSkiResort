// tools/testbridge/TestBridgeSystem.Roads.cs - {op:"roads", x0, z0, x1, z1}: road edges in the panorama scene's extras.json roads[]
// form, see RoadsCommand. Read-only; dev bridge code, never player code.

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>Every road edge whose curve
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
