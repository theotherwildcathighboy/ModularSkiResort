// tools/testbridge/TestBridgeSystem.LvStub.cs - the fixed-grip base station's LV service (the pole off the loading deck, the
// old-save stub move of LvStubMoveSystem). Dev bridge code, never player code. Op {op:"lvstub"}, read only.
//
// Per placed SkiBaseStationBuilding: the live prefab rows (the pole mesh, the LV stub row, the riser row, the insulator anchors 10-12),
// the stub's two nodes in the station frame against the prefab row and the 1.0.x row ("new" / "old" / "elsewhere"), the gap between the
// stub curve's ends and its nodes, the station's riser lanes (same verdicts), and every foreign LV edge at a stub node or on its middle:
// the gap between its curve end and the node, and each of its wire lanes' ends against the insulators now ("landed" within 0.3 m) and the
// 1.0.x insulators ("onOld"). Then LvStubMoveSystem's last load line and counts (reflection; the bridge does not reference the mod).
// A healthy save after the move: every station stub "new", riser "new" or none, every curve gap under 0.01 m, every wire landed, none onOld.
using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        // The shipped FG rows on the loading deck (LvStubMoveRules.Shipped*), prefab-local.
        private static readonly float3 kLvOldStubA = new float3(6f, 0f, -7.5f), kLvOldStubD = new float3(6f, 0f, -10.5f);
        private static readonly float3 kLvOldRiserA = new float3(7.5f, 7.7f, -7.67f), kLvOldRiserD = new float3(7.5f, 0f, -7.67f);
        private static readonly float3[] kLvOldInsulators = { new float3(7.66f, 8.02f, -8.68f), new float3(7.66f, 8.02f, -7.7f), new float3(7.66f, 8.02f, -6.31f) };
        private const string kLvPoleMesh = "PowerLinePole8m01";

        private JObject LvStubCommand(JObject args)
        {
            var stations = new JArray();
            int total = 0, stubNew = 0, stubOld = 0, wires = 0, landed = 0, onOld = 0;
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity st in all)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(st).m_Prefab;
                    if (m_Prefabs.GetPrefabName(prefab) != "SkiBaseStationBuilding")
                        continue;
                    total++;
                    JObject row = LvStubStation(st, prefab, ref stubNew, ref stubOld, ref wires, ref landed, ref onOld);
                    stations.Add(row);
                }
            }
            q.Dispose();

            var result = new JObject
            {
                ["stations"] = stations,
                ["fgBases"] = total,
                ["stubNew"] = stubNew,
                ["stubOld"] = stubOld,
                ["wires"] = wires,
                ["wiresLanded"] = landed,
                ["wiresOnOldInsulators"] = onOld,
            };
            try
            {
                object sys = R21System("LvStubMoveSystem");
                result["lastLine"] = (string)sys.GetType().GetProperty("LastLine", kAny).GetValue(sys);
                result["lastCounts"] = JObject.FromObject(sys.GetType().GetProperty("LastCounts", kAny).GetValue(sys));
            }
            catch (Exception e)
            {
                result["lastLine"] = "LvStubMoveSystem not readable: " + e.Message;
            }
            return result;
        }

        private JObject LvStubStation(Entity st, Entity prefab, ref int stubNew, ref int stubOld, ref int wires, ref int landed, ref int onOld)
        {
            Game.Objects.Transform t = EntityManager.GetComponentData<Game.Objects.Transform>(st);
            quaternion inv = math.inverse(t.m_Rotation);
            Func<float3, float3> local = w => math.mul(inv, w - t.m_Position);
            Func<float3, float3> world = l => t.m_Position + math.mul(t.m_Rotation, l);
            var row = new JObject { ["id"] = EntityId(st), ["pos"] = Vec(t.m_Position) };

            // the live prefab rows
            float3 rowA = float3.zero, rowD = float3.zero, riserA = float3.zero, riserD = float3.zero;
            Entity riserPrefab = Entity.Null, wirePrefab = Entity.Null;
            var insulators = new List<float3>();
            if (EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<Game.Prefabs.SubNet> nets))
                for (int i = 0; i < nets.Length; i++)
                    if (LvIsLowPrefab(nets[i].m_Prefab))
                    {
                        rowA = nets[i].m_Curve.a;
                        rowD = nets[i].m_Curve.d;
                    }
            if (EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<Game.Prefabs.SubLane> lanesRows))
                for (int i = 0; i < lanesRows.Length; i++)
                {
                    Game.Prefabs.SubLane r = lanesRows[i];
                    if (!EntityManager.HasComponent<UtilityLaneData>(r.m_Prefab))
                        continue;
                    if (r.m_NodeIndex.x != r.m_NodeIndex.y)
                    {
                        riserPrefab = r.m_Prefab;
                        riserA = r.m_Curve.a;
                        riserD = r.m_Curve.d;
                    }
                    else if (r.m_NodeIndex.x >= 10 && r.m_NodeIndex.x <= 12)
                    {
                        wirePrefab = r.m_Prefab;
                        insulators.Add(r.m_Curve.a);
                    }
                }
            var pole = new JArray();
            if (EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<Game.Prefabs.SubMesh> meshes))
                for (int i = 0; i < meshes.Length; i++)
                    if (m_Prefabs.GetPrefabName(meshes[i].m_SubMesh) == kLvPoleMesh)
                        pole.Add(Vec(meshes[i].m_Position));
            row["prefabPole"] = pole;
            row["prefabStub"] = new JArray(Vec(rowA), Vec(rowD));
            row["prefabRiser"] = riserPrefab == Entity.Null ? null : new JArray(Vec(riserA), Vec(riserD));
            row["prefabIsOld"] = math.distance(rowA.xz, kLvOldStubA.xz) <= 0.1f && math.distance(rowD.xz, kLvOldStubD.xz) <= 0.1f;

            // the stub
            var stubNodes = new HashSet<Entity>();
            Entity stub = Entity.Null;
            if (EntityManager.TryGetBuffer(st, true, out DynamicBuffer<Game.Net.SubNet> subs))
            {
                var list = new List<Entity>();
                for (int i = 0; i < subs.Length; i++)
                    list.Add(subs[i].m_SubNet);
                foreach (Entity s in list)
                    if (stub == Entity.Null && EntityManager.HasComponent<Edge>(s) && LvIsLow(s))
                        stub = s;
            }
            if (stub != Entity.Null)
            {
                Edge e = EntityManager.GetComponentData<Edge>(stub);
                Curve c = EntityManager.GetComponentData<Curve>(stub);
                float3 ps = EntityManager.GetComponentData<Node>(e.m_Start).m_Position, pe = EntityManager.GetComponentData<Node>(e.m_End).m_Position;
                float3 ls = local(ps), le = local(pe);
                string spot = LvSpot(ls, le, rowA, rowD, kLvOldStubA, kLvOldStubD, 0.1f, true);
                if (spot == "new") stubNew++;
                if (spot == "old") stubOld++;
                row["stub"] = new JObject
                {
                    ["edge"] = EntityId(stub),
                    ["spot"] = spot,
                    ["startLocal"] = Vec(ls),
                    ["endLocal"] = Vec(le),
                    ["curveNodeGapM"] = Math.Round(math.max(math.distance(c.m_Bezier.a, ps), math.distance(c.m_Bezier.d, pe)), 3),
                };
                stubNodes.Add(e.m_Start);
                stubNodes.Add(e.m_End);
                if (EntityManager.TryGetBuffer(stub, true, out DynamicBuffer<ConnectedNode> mids))
                    for (int i = 0; i < mids.Length; i++)
                        stubNodes.Add(mids[i].m_Node);
            }
            else
            {
                row["stub"] = null;
            }

            // the riser lanes
            var risers = new JArray();
            if (riserPrefab != Entity.Null && EntityManager.TryGetBuffer(st, true, out DynamicBuffer<Game.Net.SubLane> owned))
            {
                var list = new List<Entity>();
                for (int i = 0; i < owned.Length; i++)
                    list.Add(owned[i].m_SubLane);
                foreach (Entity lane in list)
                {
                    if (!EntityManager.TryGetComponent(lane, out PrefabRef pr) || pr.m_Prefab != riserPrefab || !EntityManager.TryGetComponent(lane, out Curve lc))
                        continue;
                    float3 la = local(lc.m_Bezier.a), ld = local(lc.m_Bezier.d);
                    risers.Add(new JObject { ["lane"] = EntityId(lane), ["spot"] = LvSpot(la, ld, riserA, riserD, kLvOldRiserA, kLvOldRiserD, 0.1f, false), ["aLocal"] = Vec(la), ["dLocal"] = Vec(ld) });
                }
            }
            row["risers"] = risers;

            // the foreign LV edges at the stub
            var newIns = new List<float3>();
            foreach (float3 i in insulators)
                newIns.Add(world(i));
            var oldIns = new List<float3>();
            foreach (float3 i in kLvOldInsulators)
                oldIns.Add(world(i));
            var edges = new JArray();
            var seen = new HashSet<Entity>();
            foreach (Entity node in stubNodes)
            {
                if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> ces))
                    continue;
                var list = new List<Entity>();
                for (int i = 0; i < ces.Length; i++)
                    list.Add(ces[i].m_Edge);
                foreach (Entity ce in list)
                {
                    if (ce == stub || !seen.Add(ce) || !LvIsLow(ce) || !EntityManager.TryGetComponent(ce, out Edge te))
                        continue;
                    Curve cc = EntityManager.GetComponentData<Curve>(ce);
                    float gap = 0f;
                    if (stubNodes.Contains(te.m_Start))
                        gap = math.max(gap, math.distance(cc.m_Bezier.a, EntityManager.GetComponentData<Node>(te.m_Start).m_Position));
                    if (stubNodes.Contains(te.m_End))
                        gap = math.max(gap, math.distance(cc.m_Bezier.d, EntityManager.GetComponentData<Node>(te.m_End).m_Position));
                    var wireRows = new JArray();
                    if (EntityManager.TryGetBuffer(ce, true, out DynamicBuffer<Game.Net.SubLane> wl))
                    {
                        var ll = new List<Entity>();
                        for (int i = 0; i < wl.Length; i++)
                            ll.Add(wl[i].m_SubLane);
                        foreach (Entity w in ll)
                        {
                            if (!EntityManager.TryGetComponent(w, out PrefabRef wp) || wp.m_Prefab != wirePrefab || !EntityManager.TryGetComponent(w, out Curve wc))
                                continue;
                            float dNew = math.min(LvNearest(wc.m_Bezier.a, newIns), LvNearest(wc.m_Bezier.d, newIns));
                            float dOld = math.min(LvNearest(wc.m_Bezier.a, oldIns), LvNearest(wc.m_Bezier.d, oldIns));
                            bool isLanded = dNew <= 0.3f, isOld = dOld <= 0.3f;
                            wires++;
                            if (isLanded) landed++;
                            if (isOld) onOld++;
                            wireRows.Add(new JObject { ["lane"] = EntityId(w), ["toInsulatorM"] = Math.Round(dNew, 3), ["toOldInsulatorM"] = Math.Round(dOld, 3), ["landed"] = isLanded, ["onOld"] = isOld });
                        }
                    }
                    edges.Add(new JObject { ["edge"] = EntityId(ce), ["prefab"] = PrefabNameOf(ce), ["curveNodeGapM"] = Math.Round(gap, 3), ["wires"] = wireRows });
                }
            }
            row["foreignEdges"] = edges;
            return row;
        }

        /// <summary>"new" at the prefab row, "old" at the 1.0.x row, else "elsewhere"; either direction. Stub: plan distance only.</summary>
        private static string LvSpot(float3 a, float3 d, float3 rowA, float3 rowD, float3 oldA, float3 oldD, float tol, bool planOnly)
        {
            Func<float3, float3, float> dist = (p, q) => planOnly ? math.distance(p.xz, q.xz) : math.distance(p, q);
            bool Match(float3 x, float3 y) => (dist(a, x) <= tol && dist(d, y) <= tol) || (dist(a, y) <= tol && dist(d, x) <= tol);
            if (Match(rowA, rowD))
                return "new";
            if (Match(oldA, oldD))
                return "old";
            return "elsewhere";
        }

        private static float LvNearest(float3 p, List<float3> anchors)
        {
            float best = float.PositiveInfinity;
            foreach (float3 a in anchors)
                best = math.min(best, math.distance(p, a));
            return best;
        }

        private bool LvIsLow(Entity net) =>
            !EntityManager.HasComponent<Deleted>(net) && EntityManager.TryGetComponent(net, out PrefabRef pr) && LvIsLowPrefab(pr.m_Prefab);

        private bool LvIsLowPrefab(Entity prefab) =>
            EntityManager.TryGetComponent(prefab, out ElectricityConnectionData c) && c.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low;
    }
}
