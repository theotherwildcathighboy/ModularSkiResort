#if SKI_DEV
// The trails' dev trigger (1.1, PLAN-1.1 T2a; replaces the T1 spike trigger). Dev builds only (SKI_DEV), never ships. The bridge test spec of
// the wave merge drives the trails through it (T2a-REPORT, "Bridge test spec").
// One TriggerBinding in the group "skiResortDev" (not the hub's contract):
//   engine.trigger("skiResortDev.trail", "<command>"), commands:
//     line <x0> <z0> <x1> <z1> <width m> [<kind> [<flags hex>]]   a straight trail (TrailRules.Line) through TrailSystem: fee, money, sign
//     grid <n> <x0> <z0> <spacing m> <length m> <width m>          n parallel straight trails along +z, spaced along +x (scripted tests)
//     delete <target>                                                delete with refund (target: last | #<list index> | <index>:<version>)
//     undo                                                           one undo step
//     name <target> <text>                                           a typed custom name (vanilla NameSystem)
//     report                                                         every trail, the totals and the city's money, to the log
//     tool on [<width m>] | off | kind <k> | flags <hex> | status    the trail tool (TrailStrokeToolSystem)
//     ribbon build [<target>] [profile | uniform <m> | thin]         the T1 S3 ribbon (TrailRibbonSpike) on a trail's spine
//     ribbon on | off | clear | status | mode opaque|cutout|transparent | detail on|off | groove <pitch> [<strength>] | shader <name> |
//            lift <base m> [<per m>] | feather <share> | smooth <0..1> | copies <n> [stack | spread [<m>]]
// The trigger body only queues; OnUpdate (UIUpdate, main thread) hands requests to TrailSystem (applied at the next PostTool) or reads.
// Logs: one line per call, "Trail [dev]". No Measurement diagnostics gate: SKI_DEV is the gate.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Colossal.UI.Binding;
using Game;
using Game.City;
using Game.Simulation;
using Game.UI;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailDevUISystem : UISystemBase
    {
        private const string Tag = "Trail [dev]";
        private TrailSystem m_Trails;
        private TrailStrokeToolSystem m_Tool;
        private NameSystem m_Names;
        private TerrainSystem m_Terrain;
        private CitySystem m_City;
        private readonly List<string> m_Queue = new List<string>();
        private readonly TrailRibbonSpike m_Ribbon = new TrailRibbonSpike();
        private readonly TrailRibbonSpike.Options m_RibbonOptions = new TrailRibbonSpike.Options();
        private string m_DepthMode = "profile";
        private float m_DepthUniform = 0.5f;
        private Entity m_RibbonOn = Entity.Null;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Tool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_Names = World.GetOrCreateSystemManaged<NameSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            AddBinding(new TriggerBinding<string>(StationPlaceProbeUISystem.Group, "trail", OnCommand));
            Mod.Log.Info($"{nameof(TrailDevUISystem)} created (trigger {StationPlaceProbeUISystem.Group}.trail, dev build only)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Queue.Clear();
            m_Ribbon.Dispose();
            m_RibbonOn = Entity.Null;
        }

        protected override void OnDestroy()
        {
            m_Ribbon.Dispose();
            base.OnDestroy();
        }

        private void OnCommand(string command)
        {
            if (m_Queue.Count < 32)
                m_Queue.Add(command ?? string.Empty);
            else
                Mod.Log.Warn($"{Tag}: '{command}' dropped, 32 calls queued");
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (m_Queue.Count == 0)
                return;
            string[] calls = m_Queue.ToArray();
            m_Queue.Clear();
            foreach (string call in calls)
            {
                try
                {
                    Mod.Log.Info($"{Tag}: '{call}' -> {Handle(call.Trim())}");
                }
                catch (Exception e)
                {
                    Mod.Log.Error($"!!! {Tag}: '{call}' threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                }
            }
        }

        private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        private string Handle(string call)
        {
            string[] t = call.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0)
                return "empty call";
            switch (t[0])
            {
                case "line":
                {
                    if (t.Length < 6)
                        return "line <x0> <z0> <x1> <z1> <width> [<kind> [<flags hex>]]";
                    byte kind = t.Length > 6 ? byte.Parse(t[6], CultureInfo.InvariantCulture) : TrailRules.TrailGroomed;
                    int flags = t.Length > 7 ? int.Parse(t[7], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
                    m_Trails.RequestCreate(TrailRules.Line(new float2(F(t[1]), F(t[2])), new float2(F(t[3]), F(t[4])), F(t[5])), kind, flags, "dev line");
                    return "queued (applied at the next PostTool)";
                }
                case "grid":
                {
                    if (t.Length < 7)
                        return "grid <n> <x0> <z0> <spacing> <length> <width>";
                    int n = int.Parse(t[1], CultureInfo.InvariantCulture);
                    float x0 = F(t[2]), z0 = F(t[3]), sp = F(t[4]), len = F(t[5]), w = F(t[6]);
                    for (int i = 0; i < n; i++)
                        m_Trails.RequestCreate(TrailRules.Line(new float2(x0 + i * sp, z0), new float2(x0 + i * sp, z0 + len), w),
                            TrailRules.TrailGroomed, 0, "dev grid " + (i + 1) + "/" + n);
                    return $"{n} trails queued";
                }
                case "delete":
                {
                    Entity e = Target(t.Length > 1 ? t[1] : "last");
                    m_Trails.RequestDelete(e, "dev");
                    return "delete " + TrailSystem.Id(e) + " queued";
                }
                case "undo":
                    m_Trails.RequestUndo("dev");
                    return $"undo queued ({m_Trails.UndoCount} step(s) on the stack)";
                case "name":
                {
                    if (t.Length < 3)
                        return "name <target> <text>";
                    Entity e = Target(t[1]);
                    m_Trails.RequestRename(e, string.Join(" ", t, 2, t.Length - 2), "dev");
                    return "rename " + TrailSystem.Id(e) + " queued";
                }
                case "report":
                    return Report();
                case "tool":
                    return ToolCmd(t);
                case "ribbon":
                    return RibbonCmd(t);
                default:
                    return "unknown command";
            }
        }

        /// <summary>last | #n (index in TrailSystem.Trails()) | index:version.</summary>
        private Entity Target(string s)
        {
            if (s == "last")
                return m_Trails.LastCreated;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            if (s.StartsWith("#", StringComparison.Ordinal))
            {
                int i = int.Parse(s.Substring(1), CultureInfo.InvariantCulture);
                return i >= 0 && i < trails.Count ? trails[i].Entity : Entity.Null;
            }
            string[] iv = s.Split(':');
            if (iv.Length == 2)
                return new Entity { Index = int.Parse(iv[0], CultureInfo.InvariantCulture), Version = int.Parse(iv[1], CultureInfo.InvariantCulture) };
            return Entity.Null;
        }

        private string Report()
        {
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var sb = new StringBuilder();
            long paid = 0;
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry en = trails[i];
                paid += en.Trail.m_Paid;
                TrailProfile p = m_Trails.ProfileOf(en.Shape);
                EntityManager.TryGetComponent(en.Entity, out SkiRunBinding b);
                EntityManager.TryGetComponent(en.Entity, out SkiRunName n);
                m_Names.TryGetCustomName(en.Entity, out string custom);
                sb.Append($"\n  #{i} {TrailSystem.Id(en.Entity)} kind {en.Trail.m_Kind} flags 0x{en.Trail.m_Flags:X} step {en.Trail.m_StepCm} cm, " +
                          $"{en.Shape.Count} points, {p.LengthM:F0} m, {p.AreaM2:F0} m2, drop {p.DropM:F0} m, steepest {p.MaxGrade:P0} at " +
                          $"{p.SteepFromM:F0}-{p.SteepToM:F0} m = {p.Band}; paid {en.Trail.m_Paid} (fee now {TrailRules.Fee(en.Trail.m_Kind, en.Trail.m_Flags, p.AreaM2)}), " +
                          $"bind gate {TrailSystem.Id(b.m_Gate)} flags 0x{b.m_Flags:X2} paidAmount {b.m_PaidAmount}; name {n.m_Index}/{n.m_Form}" +
                          (custom != null ? $" \"{custom}\"" : "") + $"; day {en.Trail.m_Created}");
            }
            long money = m_City.City != Entity.Null && EntityManager.TryGetComponent(m_City.City, out PlayerMoney pm) ? pm.money : -1;
            return $"{trails.Count} trail(s), paid total {paid}, city money {money}, undo stack {m_Trails.UndoCount}, this load created " +
                   $"{m_Trails.Created} / deleted {m_Trails.DeletedCount} / undone {m_Trails.Undone}, version {m_Trails.Version}, last " +
                   $"{TrailSystem.Id(m_Trails.LastCreated)}; tool {(m_Tool.Active ? "open" : "closed")}, strokes {m_Tool.Strokes}" + sb;
        }

        private string ToolCmd(string[] t)
        {
            string sub = t.Length > 1 ? t[1] : "status";
            switch (sub)
            {
                case "on":
                    return m_Tool.Activate(t.Length > 2 ? F(t[2]) : 0f, "dev");
                case "off":
                    return m_Tool.Deactivate("dev");
                case "kind":
                    m_Tool.Kind = byte.Parse(t[2], CultureInfo.InvariantCulture);
                    return "next stroke kind " + m_Tool.Kind;
                case "flags":
                    m_Tool.Flags = int.Parse(t[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return $"next stroke flags 0x{m_Tool.Flags:X}";
                default:
                    TrailStrokeToolSystem.Live live = m_Tool.Current;
                    return $"active {m_Tool.Active}, drawing {m_Tool.Drawing}, width {m_Tool.WidthM:F1} m, kind {m_Tool.Kind} flags 0x{m_Tool.Flags:X}, " +
                           $"strokes {m_Tool.Strokes}, hover {TrailSystem.Id(m_Tool.Hover)}" +
                           (live != null ? $", live {live.Profile.LengthM:F0} m fee {live.Fee} skiers {live.SkiersPerDay} snow {live.NaturalShare:P0}/{live.GunsShare:P0}" : "");
            }
        }

        // ------------------------------------------------------------------------------------------------------------ ribbon (T1 S3, for T3)

        private string RibbonCmd(string[] t)
        {
            if (t.Length < 2)
                return "ribbon: subcommand missing";
            TrailRibbonSpike.Options o = m_RibbonOptions;
            switch (t[1])
            {
                case "build":
                {
                    int at = 2;
                    if (t.Length > at && (t[at] == "last" || t[at].StartsWith("#", StringComparison.Ordinal) || t[at].Contains(":")))
                        m_RibbonOn = Target(t[at++]);
                    else if (m_RibbonOn == Entity.Null)
                        m_RibbonOn = m_Trails.LastCreated;
                    if (t.Length > at)
                    {
                        m_DepthMode = t[at];
                        if (m_DepthMode == "uniform" && t.Length > at + 1)
                            m_DepthUniform = F(t[at + 1]);
                    }
                    return BuildRibbon();
                }
                case "on":
                    m_Ribbon.Visible = true;
                    return "ribbon visible " + m_Ribbon.Visible;
                case "off":
                    m_Ribbon.Visible = false;
                    return "ribbon visible " + m_Ribbon.Visible;
                case "clear":
                    m_Ribbon.Dispose();
                    return "ribbon cleared";
                case "mode":
                    o.Mode = t.Length > 2 && t[2] == "opaque" ? TrailRibbonSpike.Surface.Opaque
                        : t.Length > 2 && t[2] == "cutout" ? TrailRibbonSpike.Surface.Cutout : TrailRibbonSpike.Surface.Transparent;
                    return BuildRibbon();
                case "detail":
                    o.Detail = t.Length > 2 && t[2] == "on";
                    return BuildRibbon();
                case "groove":
                    o.GroovePitchM = F(t[2]);
                    if (t.Length > 3)
                        o.GrooveStrength = F(t[3]);
                    return BuildRibbon();
                case "shader":
                    o.ShaderName = string.Join(" ", t, 2, t.Length - 2);
                    return BuildRibbon();
                case "lift":
                    o.BaseLiftM = F(t[2]);
                    if (t.Length > 3)
                        o.DepthLift = F(t[3]);
                    return BuildRibbon();
                case "feather":
                    o.FeatherShare = F(t[2]);
                    return BuildRibbon();
                case "smooth":
                    o.Smoothness = F(t[2]);
                    return BuildRibbon();
                case "copies":
                    return m_Ribbon.SetCopies(int.Parse(t[2], CultureInfo.InvariantCulture), t.Length > 3 && t[3] == "stack", t.Length > 4 ? F(t[4]) : 150f);
                case "status":
                    return $"on {TrailSystem.Id(m_RibbonOn)}, built {m_Ribbon.Built}, visible {m_Ribbon.Visible}, {m_Ribbon.Vertices} vertices, " +
                           $"{m_Ribbon.Triangles} triangles, {m_Ribbon.LengthM:F0} m, build {m_Ribbon.BuildMs:F1} ms, depth {m_DepthMode}; " +
                           $"{o.Describe()}; material {m_Ribbon.MaterialReport}";
                default:
                    return "unknown ribbon subcommand";
            }
        }

        private string BuildRibbon()
        {
            if (!m_Trails.IsLiveTrail(m_RibbonOn))
                return "no live trail to put the ribbon on (ribbon build <target>)";
            TrailShape s = m_Trails.ShapeOf(m_RibbonOn);
            int n = s.Count;
            var half = new float[n];
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                half[i] = s.Width[i] * 0.5f;   // the spine centered between the walls (W16)
                float f = n > 1 ? (float)i / (n - 1) : 0f;
                switch (m_DepthMode)
                {
                    case "uniform":
                        d[i] = m_DepthUniform;
                        break;
                    case "thin":
                        d[i] = 0.08f + 0.1f * math.sin(f * 17f) * math.sin(f * 5f);
                        break;
                    default:
                        // a season-like profile: deep made snow on top, a thin patch in the middle, a bare run-out at the bottom
                        d[i] = math.lerp(0.9f, 0.35f, f) * (math.abs(f - 0.55f) < 0.05f ? 0.25f : 1f) * (f > 0.9f ? math.saturate((1f - f) * 10f) : 1f);
                        break;
                }
            }
            TerrainHeightData hd = m_Terrain.GetHeightData(true);
            return m_Ribbon.Build(s.Pos, half, half, d, ref hd, m_RibbonOptions) + $"; on {TrailSystem.Id(m_RibbonOn)}, depth {m_DepthMode}";
        }
    }
}
#endif
