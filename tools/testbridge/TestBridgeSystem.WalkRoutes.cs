using System;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        // Test slot 13: why a boot walk route is refused. {"op":"skier","action":"walkroutes"} lists SkiCarrierSystem's route table
        // (lodge, base) -> kind (Straight, Detour, Blocked, TooLong, NoDoor), the door and corral approach points, the planned points and
        // length. For each route with a door it re-collects the obstacles around the straight line (CollectRouteObstacles, read only)
        // and names the building lots and tower circles that the straight line crosses. Water and grade are not re-sampled here (the
        // route's leg test is a closure): read the heights along door -> approach with the heights op. Read only: nothing is rebuilt.
        private JObject SkierWalkRoutes(JObject args)
        {
            object system = CarrierSystem();
            const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var table = m_CarrierType.GetField("m_BootRoutes", all)?.GetValue(system) as IDictionary
                ?? throw new InvalidOperationException("SkiCarrierSystem has no m_BootRoutes (the mod is older than r18)");
            MethodInfo collect = m_CarrierType.GetMethod("CollectRouteObstacles", all);
            var boxes = m_CarrierType.GetField("m_RouteBoxes", all)?.GetValue(system) as Array;
            var circles = m_CarrierType.GetField("m_RouteCircles", all)?.GetValue(system) as Array;
            Type rules = m_CarrierType.Assembly.GetType("SkiResortMod.Systems.BootWalkRules");
            MethodInfo hitsBox = rules?.GetMethod("SegmentHitsBox", BindingFlags.Static | BindingFlags.Public);
            MethodInfo hitsCircle = rules?.GetMethod("SegmentHitsCircle", BindingFlags.Static | BindingFlags.Public);
            int limit = (int?)args["limit"] ?? 16;
            var rows = new JArray();
            foreach (DictionaryEntry de in table)
            {
                if (rows.Count >= limit)
                    break;
                object key = de.Key, r = de.Value;
                Type kt = key.GetType(), rt = r.GetType();
                var lodge = (Entity)kt.GetField("Item1").GetValue(key);
                var baseStation = (Entity)kt.GetField("Item2").GetValue(key);
                object F(string name) => rt.GetField(name, all).GetValue(r);
                var door = (float2)F("Door");
                var approach = (float2)F("Approach");
                int count = (int)F("Count");
                var pts = (float2[])F("Pts");
                var ptsJ = new JArray();
                for (int i = 0; i < count && i < pts.Length; i++)
                    ptsJ.Add(new JArray(Math.Round(pts[i].x, 1), Math.Round(pts[i].y, 1)));
                var row = new JObject
                {
                    ["lodge"] = $"{lodge.Index}:{lodge.Version}",
                    ["base"] = $"{baseStation.Index}:{baseStation.Version}",
                    ["ok"] = (bool)F("Ok"),
                    ["kind"] = F("Kind").ToString(),
                    ["length"] = Math.Round((float)F("Length"), 1),
                    ["count"] = count,
                    ["pts"] = ptsJ,
                    ["door"] = new JArray(Math.Round(door.x, 1), Math.Round(door.y, 1)),
                    ["approach"] = new JArray(Math.Round(approach.x, 1), Math.Round(approach.y, 1)),
                    ["straight"] = Math.Round(math.distance(door, approach), 1),
                    ["builtAt"] = (uint)F("BuiltAt"),
                };
                bool haveDoor = !(door.x == 0f && door.y == 0f) && !float.IsNaN(door.x);
                if (haveDoor && collect != null && boxes != null && circles != null && hitsBox != null && hitsCircle != null)
                {
                    object[] a = { door, approach, 0, 0 };
                    collect.Invoke(system, a);
                    int nB = (int)a[2], nC = (int)a[3];
                    row["boxes"] = nB;
                    row["circles"] = nC;
                    var crossB = new JArray();
                    for (int i = 0; i < nB; i++)
                    {
                        object b = boxes.GetValue(i);
                        if (!(bool)hitsBox.Invoke(null, new object[] { door, approach, b }))
                            continue;
                        Type bt = b.GetType();
                        var c = (float2)bt.GetField("Center").GetValue(b);
                        var h = (float2)bt.GetField("Half").GetValue(b);
                        crossB.Add(new JObject { ["center"] = new JArray(Math.Round(c.x, 1), Math.Round(c.y, 1)), ["half"] = new JArray(Math.Round(h.x, 1), Math.Round(h.y, 1)) });
                    }
                    var crossC = new JArray();
                    for (int i = 0; i < nC; i++)
                    {
                        object cc = circles.GetValue(i);
                        if (!(bool)hitsCircle.Invoke(null, new object[] { door, approach, cc }))
                            continue;
                        Type ct = cc.GetType();
                        var c = (float2)ct.GetField("Center").GetValue(cc);
                        crossC.Add(new JObject { ["center"] = new JArray(Math.Round(c.x, 1), Math.Round(c.y, 1)), ["radius"] = Math.Round((float)ct.GetField("Radius").GetValue(cc), 1) });
                    }
                    row["crossBoxes"] = crossB;
                    row["crossCircles"] = crossC;
                }
                rows.Add(row);
            }
            return new JObject { ["routes"] = table.Count, ["rows"] = rows, ["frame"] = m_Simulation.frameIndex, ["ok"] = true };
        }
    }
}
