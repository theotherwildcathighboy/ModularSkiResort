#if SKI_DEV
// T1 spikes (PLAN-1.1 T1 block, round r8/t1-spikes): the dev trigger and the entity half. Dev builds only (SKI_DEV), never ships.
// One TriggerBinding in the group "skiResortDev" (not the hub's contract):
//   engine.trigger("skiResortDev.trailSpike", "<command>"), commands:
//     probe line <x0> <z0> <x1> <z1> <width m>   a probe trail on a straight line (points every 10 m)
//     probe run [<area index>]                    a probe trail on a bound run's GroomerCenterline (default: the longest corridor run)
//     probe stroke                                a probe trail from the last finished stroke (S6)
//     probe name <text>                           NameSystem.SetCustomName on the probe (LQ3)
//     probe retag                                 points the nearest glade tree (a tree; tagged if untagged) and the nearest gun at the
//                                                 probe (LQ4); the probe takes the gun's old sign as its SkiRunBinding gate
//     probe rows <n>                              n SkiProbeCoverageRow elements on the probe (S4: mask rows on the owner entity)
//     probe bulk <n>                              n filler entities (SkiProbeTrail kind 0 + one row each): the LQ1 cost of skipped entities
//     probe report                                everything about the probe, its members, the fillers and the entity count, to the log
//     ribbon build [profile | uniform <m> | thin] the S3 ribbon on the probe's spine with a depth profile; ribbon on | off | clear
//     ribbon mode opaque | cutout | transparent; ribbon detail on | off; ribbon groove <pitch m> <strength>; ribbon shader <name>;
//     ribbon lift <base m> <per m of depth>; ribbon feather <share>; ribbon smooth <0..1>; ribbon status;
//     ribbon copies <n> [stack | spread [<m>]]  (frame cost stand-in for a resort of ribbons)
//     stroke on [<size m>] | off | status | clear
// The probe trail is a prefab-less entity: SkiProbeTrail, SkiProbeTrailPoint[], SkiProbeCoverageRow[] (probe stand-ins of rows 17, 18,
// 20) plus the reused shipped SkiRunBinding, SkiRunName, SkiRulesStamp (PLAN T2a, LAYOUT-REVIEW 3.3).
// The trigger body only queues; OnUpdate (UIUpdate, main thread) acts with the EntityManager (the dev triggers' idiom: a command buffer
// from a trigger callback throws). No Measurement diagnostics gate: SKI_DEV is the gate. Logs: one line per call, "Trail spike [dev]".

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Colossal.UI.Binding;
using Game;
using Game.Areas;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSpikeUISystem : UISystemBase
    {
        private const string Tag = "Trail spike [dev]";
        private TrailSpikeSystem m_Spike;
        private NameSystem m_Names;
        private TerrainSystem m_Terrain;
        private SimulationSystem m_Sim;
        private readonly List<string> m_Queue = new List<string>();
        private bool m_Disabled;
        private string m_DepthMode = "profile";
        private float m_DepthUniform = 0.5f;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Spike = World.GetOrCreateSystemManaged<TrailSpikeSystem>();
            m_Names = World.GetOrCreateSystemManaged<NameSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Sim = World.GetOrCreateSystemManaged<SimulationSystem>();
            AddBinding(new TriggerBinding<string>(StationPlaceProbeUISystem.Group, "trailSpike", OnCommand));
            Mod.Log.Info($"{nameof(TrailSpikeUISystem)} created (trigger {StationPlaceProbeUISystem.Group}.trailSpike, dev build only)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            m_Queue.Clear();
        }

        private void OnCommand(string command)
        {
            if (m_Queue.Count < 16)
                m_Queue.Add(command ?? string.Empty);
            else
                Mod.Log.Warn($"{Tag}: '{command}' dropped, 16 calls queued");
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (m_Disabled || m_Queue.Count == 0)
                return;
            string[] calls = m_Queue.ToArray();
            m_Queue.Clear();
            foreach (string call in calls)
            {
                try
                {
                    string reply = Handle(call.Trim());
                    Mod.Log.Info($"{Tag}: '{call}' -> {reply}");
                }
                catch (Exception e)
                {
                    Mod.Log.Error($"!!! {Tag}: '{call}' threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                }
            }
        }

        private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        private static string E(Entity e) => e == Entity.Null ? "Null" : $"{e.Index}:{e.Version}";

        private string Handle(string call)
        {
            string[] t = call.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0)
                return "empty call";
            switch (t[0])
            {
                case "probe": return Probe(t, call);
                case "ribbon": return RibbonCmd(t);
                case "stroke": return StrokeCmd(t);
                case "status":
                    return $"probe {E(FindProbe())}; ribbon {(m_Spike.Ribbon.Built ? (m_Spike.Ribbon.Visible ? "on" : "off") : "none")}; stroke " +
                           $"{(m_Spike.StrokeActive ? "active" : "inactive")}, last {m_Spike.LastStrokeLog}";
                default: return "unknown command";
            }
        }

        // ------------------------------------------------------------------------------------------------------------ probe

        private Entity FindProbe()
        {
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SkiProbeTrail>(), ComponentType.Exclude<Deleted>()))
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiProbeTrail> ps = q.ToComponentDataArray<SkiProbeTrail>(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                    if (ps[i].m_Kind == 1)
                        return es[i];
            }
            return Entity.Null;
        }

        private string Probe(string[] t, string call)
        {
            if (t.Length < 2)
                return "probe: subcommand missing";
            Entity probe = FindProbe();
            switch (t[1])
            {
                case "line":
                {
                    if (t.Length < 7)
                        return "probe line <x0> <z0> <x1> <z1> <width>";
                    float2 a = new float2(F(t[2]), F(t[3])), b = new float2(F(t[4]), F(t[5]));
                    float w = F(t[6]);
                    int n = math.max(2, (int)math.ceil(math.distance(a, b) / 10f) + 1);
                    var pts = new float2[n];
                    var hw = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        pts[i] = math.lerp(a, b, (float)i / (n - 1));
                        hw[i] = w * 0.5f;
                    }
                    return CreateProbe(pts, hw, "line");
                }
                case "run":
                    return ProbeFromRun(t.Length > 2 ? int.Parse(t[2], CultureInfo.InvariantCulture) : -1);
                case "stroke":
                {
                    TrailStrokeSpine sp = m_Spike.LastStroke;
                    if (sp == null)
                        return "no finished stroke";
                    return CreateProbe(sp.Points, sp.HalfWidth, "stroke (" + sp.Describe() + ")");
                }
                case "name":
                {
                    if (probe == Entity.Null)
                        return "no probe";
                    string name = call.Substring(call.IndexOf("name", StringComparison.Ordinal) + 4).Trim();
                    m_Names.SetCustomName(probe, name);
                    return $"SetCustomName({E(probe)}, \"{name}\") queued (CustomName lands at the end of the frame)";
                }
                case "retag":
                    return probe == Entity.Null ? "no probe" : Retag(probe);
                case "rows":
                {
                    if (probe == Entity.Null)
                        return "no probe";
                    int n = t.Length > 2 ? int.Parse(t[2], CultureInfo.InvariantCulture) : 16;
                    DynamicBuffer<SkiProbeCoverageRow> rows = EntityManager.GetBuffer<SkiProbeCoverageRow>(probe);
                    rows.Clear();
                    long sum = 0;
                    for (int i = 0; i < n; i++)
                    {
                        SkiProbeCoverageRow r = PatternRow(i);
                        rows.Add(r);
                        sum ^= r.Sum() * (i + 1);
                    }
                    return $"{n} rows on {E(probe)}, checksum {sum}";
                }
                case "bulk":
                {
                    int n = t.Length > 2 ? int.Parse(t[2], CultureInfo.InvariantCulture) : 1000;
                    EntityArchetype arch = EntityManager.CreateArchetype(ComponentType.ReadWrite<SkiProbeTrail>(), ComponentType.ReadWrite<SkiProbeCoverageRow>());
                    using (NativeArray<Entity> es = EntityManager.CreateEntity(arch, n, Allocator.Temp))
                    {
                        for (int i = 0; i < es.Length; i++)
                        {
                            EntityManager.SetComponentData(es[i], new SkiProbeTrail { m_Kind = 0, m_Created = i, m_Version = SkiProbeTrail.CurrentVersion });
                            EntityManager.GetBuffer<SkiProbeCoverageRow>(es[i]).Add(PatternRow(i));
                        }
                    }
                    return $"{n} filler entities (SkiProbeTrail kind 0 + 1 row); entities now {EntityManager.UniversalQuery.CalculateEntityCount()}";
                }
                case "report":
                    return Report(probe);
                default:
                    return "unknown probe subcommand";
            }
        }

        private static SkiProbeCoverageRow PatternRow(int i)
        {
            long b = unchecked((long)0x0102040810204080UL * (i + 1));
            return new SkiProbeCoverageRow
            {
                m_Key = (i << 16) | (i & 0xFFFF),
                m_C0 = b, m_C1 = b ^ 0x7F7F, m_C2 = ~b, m_C3 = b >> 3, m_C4 = b << 5, m_C5 = -1L, m_C6 = 0L, m_C7 = 0x55AA55AA55AA55AAL,
                m_Version = SkiProbeCoverageRow.CurrentVersion,
            };
        }

        private string CreateProbe(float2[] pts, float[] hw, string source)
        {
            Entity old = FindProbe();
            if (old != Entity.Null)
                return $"a probe exists already ({E(old)}); probe delete first";
            Entity e = EntityManager.CreateEntity();
            EntityManager.AddComponentData(e, new SkiProbeTrail
            {
                m_Kind = 1, m_Flags = 0, m_StepCm = 1000, m_Created = (int)m_Sim.frameIndex, m_Version = SkiProbeTrail.CurrentVersion,
            });
            DynamicBuffer<SkiProbeTrailPoint> buf = EntityManager.AddBuffer<SkiProbeTrailPoint>(e);
            for (int i = 0; i < pts.Length; i++)
            {
                int w = (int)math.round(hw[i] * 100f);
                buf.Add(new SkiProbeTrailPoint
                {
                    m_X = (int)math.round(pts[i].x * 100f), m_Z = (int)math.round(pts[i].y * 100f), m_Left = w, m_Right = w,
                    m_Flags = (i == 0 || i == pts.Length - 1) ? 1 : 0, m_Version = SkiProbeTrailPoint.CurrentVersion,
                });
            }
            DynamicBuffer<SkiProbeCoverageRow> rows = EntityManager.AddBuffer<SkiProbeCoverageRow>(e);
            for (int i = 0; i < 4; i++)
                rows.Add(PatternRow(i));
            EntityManager.AddComponentData(e, new SkiRunBinding(Entity.Null, SkiRunBinding.FlagPaid, 12345));
            EntityManager.AddComponentData(e, new SkiRunName(7, SkiRunNameRules.FormNone));
            EntityManager.AddComponentData(e, new SkiRulesStamp(SkiRulesLevel.Current));
            float len = 0f;
            for (int i = 1; i < pts.Length; i++)
                len += math.distance(pts[i - 1], pts[i]);
            return $"probe {E(e)} from {source}: {pts.Length} points, {len:F0} m, first ({pts[0].x:F0}, {pts[0].y:F0}), last " +
                   $"({pts[pts.Length - 1].x:F0}, {pts[pts.Length - 1].y:F0}), created frame {m_Sim.frameIndex}";
        }

        private string ProbeFromRun(int index)
        {
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<Game.Areas.Node>(),
                       ComponentType.ReadOnly<SkiRunBinding>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>()))
            using (NativeArray<Entity> runs = q.ToEntityArray(Allocator.Temp))
            {
                GroomerPath best = null;
                Entity bestRun = Entity.Null;
                var sb = new StringBuilder();
                for (int i = 0; i < runs.Length; i++)
                {
                    if (index >= 0 && runs[i].Index != index)
                        continue;
                    DynamicBuffer<Game.Areas.Node> nodes = EntityManager.GetBuffer<Game.Areas.Node>(runs[i], true);
                    var ring = new float2[nodes.Length];
                    for (int k = 0; k < nodes.Length; k++)
                        ring[k] = nodes[k].m_Position.xz;
                    GroomerPath path = GroomerCenterline.Build(ring, out GroomerPathFail fail);
                    sb.Append(E(runs[i])).Append(path != null ? $" {path.LengthM:F0} m x {path.WidthM:F0}; " : $" {fail}; ");
                    if (path != null && (best == null || path.LengthM > best.LengthM))
                    {
                        best = path;
                        bestRun = runs[i];
                    }
                }
                if (best == null)
                    return "no corridor run found: " + sb;
                // the path runs either way along the run: start at the higher end (skiing direction)
                TerrainHeightData hd = m_Terrain.GetHeightData(true);
                float2[] src = best.Points;
                float h0 = TerrainUtils.SampleHeight(ref hd, new float3(src[0].x, 0f, src[0].y));
                float h1 = TerrainUtils.SampleHeight(ref hd, new float3(src[src.Length - 1].x, 0f, src[src.Length - 1].y));
                int n = math.max(2, (int)math.ceil(best.LengthM / 10f) + 1);
                var pts = new float2[n];
                var hw = new float[n];
                for (int i = 0; i < n; i++)
                {
                    double s = best.LengthM * i / (n - 1);
                    pts[i] = best.At(h0 >= h1 ? s : best.LengthM - s);
                    hw[i] = best.WidthM * 0.5f;
                }
                return CreateProbe(pts, hw, $"run {E(bestRun)} centerline ({best.LengthM:F0} m, mean width {best.WidthM:F0} m); scanned: {sb}");
            }
        }

        private string Retag(Entity probe)
        {
            float2 at = ProbeStart(probe);
            var sb = new StringBuilder();
            // glade tree: the nearest live tree
            Entity tree = Nearest(EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Tree>(), ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>()), at, out float treeDist);
            if (tree != Entity.Null)
            {
                string before = EntityManager.TryGetComponent(tree, out SkiRunTreeMember tm) ? $"was a member of {E(tm.m_Run)} layer {tm.m_Layer}" : "was untagged";
                var tag = new SkiRunTreeMember(probe, SkiRunTreeMember.LayerGlade, 0, SkiGladeCompose.PlanGeneration);
                if (EntityManager.HasComponent<SkiRunTreeMember>(tree))
                    EntityManager.SetComponentData(tree, tag);
                else
                    EntityManager.AddComponentData(tree, tag);
                float3 p = EntityManager.GetComponentData<Game.Objects.Transform>(tree).m_Position;
                sb.Append($"tree {E(tree)} at ({p.x:F1}, {p.z:F1}), {treeDist:F0} m from the probe start, {before}, now glade member of {E(probe)}; ");
            }
            else
                sb.Append("no tree found; ");
            // gun: the nearest gun member
            Entity gun = Entity.Null;
            float best = float.MaxValue;
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SkiRunPropMember>(), ComponentType.ReadOnly<Game.Objects.Transform>(),
                       ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>()))
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiRunPropMember> tags = q.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> tr = q.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    if (tags[i].m_Class != RunPropDensityRules.ClassGun)
                        continue;
                    float d = math.distance(tr[i].m_Position.xz, at);
                    if (d < best)
                    {
                        best = d;
                        gun = es[i];
                    }
                }
            }
            if (gun != Entity.Null)
            {
                SkiRunPropMember pm = EntityManager.GetComponentData<SkiRunPropMember>(gun);
                Entity oldRun = pm.m_Run;
                pm.m_Run = probe;
                EntityManager.SetComponentData(gun, pm);
                float3 p = EntityManager.GetComponentData<Game.Objects.Transform>(gun).m_Position;
                string gate = "no binding on the old run";
                if (oldRun != Entity.Null && EntityManager.TryGetComponent(oldRun, out SkiRunBinding ob))
                {
                    SkiRunBinding nb = EntityManager.GetComponentData<SkiRunBinding>(probe);
                    nb.m_Gate = ob.m_Gate;
                    EntityManager.SetComponentData(probe, nb);
                    gate = "probe gate set to the old run's sign " + E(ob.m_Gate);
                }
                sb.Append($"gun {E(gun)} at ({p.x:F1}, {p.z:F1}), {best:F0} m from the probe start, was on run {E(oldRun)}, now on {E(probe)}; {gate}");
            }
            else
                sb.Append("no gun member found");
            return sb.ToString();
        }

        private float2 ProbeStart(Entity probe)
        {
            DynamicBuffer<SkiProbeTrailPoint> pts = EntityManager.GetBuffer<SkiProbeTrailPoint>(probe, true);
            return pts.Length > 0 ? new float2(pts[0].m_X, pts[0].m_Z) / 100f : float2.zero;
        }

        private Entity Nearest(EntityQuery q, float2 at, out float dist)
        {
            Entity best = Entity.Null;
            dist = float.MaxValue;
            using (q)
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> tr = q.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    float d = math.distance(tr[i].m_Position.xz, at);
                    if (d < dist)
                    {
                        dist = d;
                        best = es[i];
                    }
                }
            }
            return best;
        }

        private string Report(Entity probe)
        {
            var sb = new StringBuilder();
            sb.Append($"entities {EntityManager.UniversalQuery.CalculateEntityCount()}; ");
            int fillers = 0, probes = 0;
            long fillerRows = 0;
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SkiProbeTrail>()))
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiProbeTrail> ps = q.ToComponentDataArray<SkiProbeTrail>(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    if (ps[i].m_Kind == 1)
                        probes++;
                    else
                    {
                        fillers++;
                        if (EntityManager.HasBuffer<SkiProbeCoverageRow>(es[i]))
                            fillerRows += EntityManager.GetBuffer<SkiProbeCoverageRow>(es[i], true).Length;
                    }
                }
            }
            sb.Append($"probe trails {probes}, fillers {fillers} ({fillerRows} rows); ");
            if (probe == Entity.Null)
                return sb.Append("no probe").ToString();
            SkiProbeTrail pt = EntityManager.GetComponentData<SkiProbeTrail>(probe);
            sb.Append($"probe {E(probe)} v{pt.m_Version} step {pt.m_StepCm} cm created frame {pt.m_Created}; components [");
            using (NativeArray<ComponentType> types = EntityManager.GetComponentTypes(probe, Allocator.Temp))
            {
                for (int i = 0; i < types.Length; i++)
                    sb.Append(i > 0 ? ", " : "").Append(types[i].GetManagedType()?.Name ?? types[i].ToString());
            }
            sb.Append("]; ");
            DynamicBuffer<SkiProbeTrailPoint> pts = EntityManager.GetBuffer<SkiProbeTrailPoint>(probe, true);
            long psum = 0;
            for (int i = 0; i < pts.Length; i++)
                psum = psum * 31 + pts[i].m_X + 7L * pts[i].m_Z + 13L * pts[i].m_Left + 17L * pts[i].m_Right + pts[i].m_Flags;
            sb.Append($"points {pts.Length} checksum {psum}; ");
            DynamicBuffer<SkiProbeCoverageRow> rows = EntityManager.GetBuffer<SkiProbeCoverageRow>(probe, true);
            long rsum = 0;
            for (int i = 0; i < rows.Length; i++)
                rsum ^= rows[i].Sum() * (i + 1);
            sb.Append($"rows {rows.Length} checksum {rsum}; ");
            if (EntityManager.TryGetComponent(probe, out SkiRunBinding b))
                sb.Append($"binding gate {E(b.m_Gate)} flags {b.m_Flags} paid {b.m_PaidAmount}; ");
            if (EntityManager.TryGetComponent(probe, out SkiRunName n))
                sb.Append($"run name index {n.m_Index} form {n.m_Form}; ");
            if (EntityManager.TryGetComponent(probe, out SkiRulesStamp st))
                sb.Append($"rules stamp {st.m_Rules}; ");
            bool named = m_Names.TryGetCustomName(probe, out string custom);
            sb.Append($"NameSystem custom name {(named ? "\"" + custom + "\"" : "none")}, CustomName component {EntityManager.HasComponent<CustomName>(probe)}; ");
            int trees = 0, guns = 0;
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SkiRunTreeMember>(), ComponentType.Exclude<Deleted>()))
            using (NativeArray<SkiRunTreeMember> ms = q.ToComponentDataArray<SkiRunTreeMember>(Allocator.Temp))
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i].m_Run == probe)
                        trees++;
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SkiRunPropMember>(), ComponentType.Exclude<Deleted>()))
            using (NativeArray<SkiRunPropMember> ms = q.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i].m_Run == probe)
                        guns++;
            sb.Append($"glade trees on the probe {trees}, props on the probe {guns}");
            return sb.ToString();
        }

        // ------------------------------------------------------------------------------------------------------------ ribbon (S3)

        private string RibbonCmd(string[] t)
        {
            if (t.Length < 2)
                return "ribbon: subcommand missing";
            TrailRibbonSpike.Options o = m_Spike.RibbonOptions;
            switch (t[1])
            {
                case "build":
                    if (t.Length > 2)
                    {
                        m_DepthMode = t[2];
                        if (m_DepthMode == "uniform" && t.Length > 3)
                            m_DepthUniform = F(t[3]);
                    }
                    return BuildRibbon();
                case "on":
                    m_Spike.Ribbon.Visible = true;
                    return "ribbon visible " + m_Spike.Ribbon.Visible;
                case "off":
                    m_Spike.Ribbon.Visible = false;
                    return "ribbon visible " + m_Spike.Ribbon.Visible;
                case "clear":
                    m_Spike.Ribbon.Dispose();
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
                case "copies":
                    return m_Spike.Ribbon.SetCopies(int.Parse(t[2], CultureInfo.InvariantCulture), t.Length > 3 && t[3] == "stack",
                        t.Length > 4 ? F(t[4]) : 150f);
                case "smooth":
                    o.Smoothness = F(t[2]);
                    return BuildRibbon();
                case "status":
                    return $"built {m_Spike.Ribbon.Built}, visible {m_Spike.Ribbon.Visible}, {m_Spike.Ribbon.Vertices} vertices, " +
                           $"{m_Spike.Ribbon.Triangles} triangles, {m_Spike.Ribbon.LengthM:F0} m, build {m_Spike.Ribbon.BuildMs:F1} ms, depth {m_DepthMode}; " +
                           $"{o.Describe()}; material {m_Spike.Ribbon.MaterialReport}";
                default:
                    return "unknown ribbon subcommand";
            }
        }

        private string BuildRibbon()
        {
            Entity probe = FindProbe();
            if (probe == Entity.Null)
                return "no probe trail to put the ribbon on";
            DynamicBuffer<SkiProbeTrailPoint> pts = EntityManager.GetBuffer<SkiProbeTrailPoint>(probe, true);
            int n = pts.Length;
            var xz = new float2[n];
            var l = new float[n];
            var r = new float[n];
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                xz[i] = new float2(pts[i].m_X, pts[i].m_Z) / 100f;
                l[i] = pts[i].m_Left / 100f;
                r[i] = pts[i].m_Right / 100f;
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
            return m_Spike.Ribbon.Build(xz, l, r, d, ref hd, m_Spike.RibbonOptions) + $"; depth {m_DepthMode}";
        }

        // ------------------------------------------------------------------------------------------------------------ stroke (S6)

        private string StrokeCmd(string[] t)
        {
            string sub = t.Length > 1 ? t[1] : "status";
            switch (sub)
            {
                case "on":
                    return m_Spike.ActivateStroke(t.Length > 2 ? F(t[2]) : 40f);
                case "off":
                    return m_Spike.DeactivateStroke();
                case "clear":
                    m_Spike.LastStroke = null;
                    return "last stroke cleared";
                default:
                    return $"active {m_Spike.StrokeActive}, size {m_Spike.BrushSize:F1} m, strokes {m_Spike.StrokesFinished}, last {m_Spike.LastStrokeLog}; " +
                           m_Spike.InputStats;
            }
        }
    }
}
#endif
