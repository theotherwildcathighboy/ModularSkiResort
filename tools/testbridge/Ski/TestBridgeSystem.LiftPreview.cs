// Op "liftpreview": can the game take a whole lift as ONE preview, both stations and the line, and build it in one Apply? The tool is
// LiftPreviewProbeTool.cs. The poses and heights are the ones of the mod's lift build queue (StationAlign.PoseLift, StationPlaceToolSystem
// .ResolveY, by reflection). Only a probe: the towers have one height and stand at equal distances. Arguments and reply: ref/ops-ski.md.

using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const BindingFlags kAnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private JObject LiftPreviewCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            LiftPreviewProbeTool tool = World.GetOrCreateSystemManaged<LiftPreviewProbeTool>();
            switch ((string)args["action"] ?? "read")
            {
                case "start": tool.Begin(LiftPreviewPlan(args)); break;
                case "apply": tool.AskApply(); break;
                case "clear": tool.AskClear(); break;
                case "read": break;
                default: throw new ArgumentException("liftpreview: action start (type, from, to) | read | apply | clear");
            }
            var reply = new JObject { ["step"] = tool.Now.ToString() };
            reply.Merge(tool.Report);
            return reply;
        }

        private LiftPreviewProbeTool.Plan LiftPreviewPlan(JObject args)
        {
            object placer = R21System("StationPlaceToolSystem");
            Assembly mod = placer.GetType().Assembly;
            Type catalog = mod.GetType("SkiResortMod.Systems.SkiCatalog", true), align = mod.GetType("SkiResortMod.Systems.StationAlign", true),
                role = mod.GetType("SkiResortMod.Systems.StationRole", true), rule = align.GetNestedType("StationHeightRule", BindingFlags.Public | BindingFlags.NonPublic);
            string type = (string)args["type"] ?? "fixedGrip";
            object[] lifts = ((IEnumerable)catalog.GetField("Lifts", kAnyStatic).GetValue(null)).Cast<object>().ToArray();
            int index = Array.FindIndex(lifts, l => string.Equals((string)LiftPreviewField(l, "Id"), type, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                throw new ArgumentException("liftpreview: type " + string.Join(", ", lifts.Select(l => LiftPreviewField(l, "Id"))));
            MethodInfo stationOf = catalog.GetMethod("StationOf", kAnyStatic, null, new[] { typeof(int), role }, null);
            object baseRow = stationOf.Invoke(null, new[] { index, Enum.ToObject(role, (byte)0) }), topRow = stationOf.Invoke(null, new[] { index, Enum.ToObject(role, (byte)1) });
            MethodInfo poseLift = align.GetMethod("PoseLift", kAnyStatic, null, new[] { typeof(float2), typeof(float2), baseRow.GetType(), topRow.GetType() }, null);
            object pose = poseLift.Invoke(null, new[] { LiftPreviewPoint(args, "from"), LiftPreviewPoint(args, "to"), baseRow, topRow });
            if (!(bool)LiftPreviewField(pose, "Valid"))
                throw new ArgumentException("liftpreview: from and to are too close for two stations");
            var plan = new LiftPreviewProbeTool.Plan
            {
                BasePrefab = FindPrefabEntity((string)LiftPreviewField(baseRow, "Prefab")), TopPrefab = FindPrefabEntity((string)LiftPreviewField(topRow, "Prefab")),
                LinePrefab = FindPrefabEntity((string)LiftPreviewField(lifts[index], "LinePrefab")),
                BaseAt = (float3)LiftPreviewField(pose, "BasePosition"), TopAt = (float3)LiftPreviewField(pose, "TopPosition"),
                BaseTurn = (quaternion)LiftPreviewField(pose, "BaseRotation"), TopTurn = (quaternion)LiftPreviewField(pose, "TopRotation"),
                BaseTip = ((float3)LiftPreviewField(pose, "BaseTip")).xz, TopTip = ((float3)LiftPreviewField(pose, "TopTip")).xz,
                SpanM = math.max(10f, (float?)args["span"] ?? 50f), TowerM = (float?)args["tower"] ?? 12f, Repeat = math.clamp((int?)args["repeat"] ?? 5, 1, 50),
            };
            MethodInfo resolveY = placer.GetType().GetMethod("ResolveY", kAny) ?? throw new InvalidOperationException("StationPlaceToolSystem has no ResolveY");
            object fit = Enum.Parse(rule, "Fit");
            plan.BaseAt.y = (float)resolveY.Invoke(placer, new[] { plan.BasePrefab, plan.BaseAt, plan.BaseTurn, fit });
            plan.TopAt.y = (float)resolveY.Invoke(placer, new[] { plan.TopPrefab, plan.TopAt, plan.TopTurn, fit });
            return plan;
        }

        private static object LiftPreviewField(object of, string name) =>
            (of.GetType().GetField(name, kAny) ?? throw new InvalidOperationException($"{of.GetType().Name} has no {name}")).GetValue(of);

        /// <summary>[x, z] or "x,z".</summary>
        private static object LiftPreviewPoint(JObject args, string name)
        {
            JToken value = args[name] ?? throw new ArgumentException($"liftpreview start: {name}=x,z");
            float[] v = value is JArray pair ? pair.Select(p => (float)p).ToArray()
                : ((string)value).Split(',').Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
            return v.Length == 2 ? new float2(v[0], v[1]) : throw new ArgumentException($"liftpreview start: {name}=x,z");
        }
    }
}
