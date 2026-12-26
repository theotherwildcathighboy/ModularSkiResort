#if SKI_DEV
// The trails' dev trigger. Dev builds only (SKI_DEV), never ships. The bridge tests drive the trails through it.
// One TriggerBinding in the group "skiResortDev" (not the hub's contract):
//   engine.trigger("skiResortDev.trail", "<command>"), commands:
//     line <x0> <z0> <x1> <z1> <width m> [<kind> [<flags hex>]]   a straight trail (TrailRules.Line) through TrailSystem: fee, money, sign
//     grid <n> <x0> <z0> <spacing m> <length m> <width m>          n parallel straight trails along +z, spaced along +x (scripted tests)
//     delete <target>                                                delete with refund (target: last | #<list index> | <index>:<version>)
//     undo                                                           one undo step
//     name <target> <text>                                           a typed custom name (vanilla NameSystem)
//     report                                                         every trail, the totals and the city's money, to the log
//     tool on [<width m>] | off | kind <k> | flags <hex> | status    the trail tool (TrailStrokeToolSystem)
//     tool cat [skiway] | grade                                      Cat track mode (the Ski way on or off), the pieces' grade status
//     tool pending <x0> <z0> <x1> <z1> [<width m>] | pnode <piece> <k> <x> <z> | create | cancel | undo
//                                                                    a straight stroke released into the pending trail, a node
//                                                                    drag on it, Create / Cancel (the dock's), Ctrl+Z (the tool's routing)
//   Edits (each through TrailSystem, undoable; <k> = a control node index, "controls" lists them):
//     controls <target>                                              the control node indices of a trail
//     node <target> <k> <x> <z>                                      move control node k (regenerates the two sections, ends re-snapped)
//     width <target> <k> <left|right> <drag m>                       one-sided edge drag at node k
//     insert <target> <at m>                                         add a control node at the arc length
//     split <target> <k> | join <a> <b> | cut <target> <k0> <k1>    sections
//     features <target> <kind|keep> <mask hex> <bits hex>            kind and flag bits (the Groomed toggle path)
//     groomed <target> on|off                                        the hub toggle path (SkiRunReemitSystem routes trails here)
//     ground <target> <0|1|2>                                        the Ground option (TrailGround): as it is, graded road, dig only
//     pin <target> <rating 1-4>                                      the pinned band, immediate (no undo)
//     junctions | loose | joinends <target>                         the junction census; the loose trail ends; join one trail's loose ends
//     snap <x> <z> start|end                                         what a stroke end at (x, z) snaps to
//     ribbon status | rebuild                                       the production ribbons (TrailRibbonSystem)
//     snow [<target> | all]                                          the snow model of a trail (all: one line per trail, to the log)
//   bowls: bowl disc | blob | paint | brush | report | lines (TrailDevUISystem.Bowls.cs header)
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
        private CitySystem m_City;
        private readonly List<string> m_Queue = new List<string>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Tool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_Names = World.GetOrCreateSystemManaged<NameSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            AddBinding(new TriggerBinding<string>(StationPlaceProbeUISystem.Group, "trail", OnCommand));
            Mod.Log.Info($"{nameof(TrailDevUISystem)} created (trigger {StationPlaceProbeUISystem.Group}.trail, dev build only)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Queue.Clear();
        }

        private void OnCommand(string command)
        {
            if (m_Queue.Count < 32)
                m_Queue.Add(command ?? string.Empty);
            else
                Mod.Log.Warn($"{Tag}: '{command}' dropped, 32 calls queued");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailDevUISystem), perfT0);
        }

        private void OnUpdateBody()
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
                    return "delete " + SkiLog.Ent(e) + " queued";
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
                    return "rename " + SkiLog.Ent(e) + " queued";
                }
                case "report":
                    return Report();
                case "controls": case "node": case "width": case "insert": case "split": case "join": case "cut": case "features":
                case "groomed": case "ground": case "pin": case "junctions": case "snap": case "loose": case "joinends":
                    return EditCmd(t);
                case "tool":
                    return ToolCmd(t);
                case "ribbon":
                    return RibbonCmd(t);
                case "snow":
                    return SnowCmd(t);
                case "bowl":
                    return BowlCmd(t);   // (TrailDevUISystem.Bowls.cs)
                default:
                    return "unknown command";
            }
        }

        /// <summary>The edit commands (header). Each builds the new shape with TrailEditRules and queues it, as the tool does.</summary>
        private string EditCmd(string[] t)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            switch (t[0])
            {
                case "junctions":
                {
                    IReadOnlyList<TrailJunction> js = m_Trails.Junctions();
                    var sb = new StringBuilder($"{js.Count} junction(s), {m_Trails.JunctionPointCount} junction point(s)");
                    foreach (TrailJunction j in js)
                        sb.Append($"\n  {j.Kind} #{j.From} -> #{j.To} at {j.AtM:F0} m ({j.Pos.x:F0}, {j.Pos.y:F0})");
                    return sb.ToString();
                }
                case "loose":
                {
                    IReadOnlyList<LooseJoin> ls = m_Trails.LooseEnds();
                    IReadOnlyList<TrailSystem.Entry> all = m_Trails.Trails();
                    var sb = new StringBuilder($"{ls.Count} loose end(s)");
                    foreach (LooseJoin j in ls)
                        sb.Append($"\n  #{j.Trail} {SkiLog.Ent(all[j.Trail].Entity)} {(j.AtStart ? "top" : "bottom")} -> #{j.Host} " +
                                  $"{SkiLog.Ent(all[j.Host].Entity)} {j.Snap.Kind} {j.Snap.DistanceM:F1} m at ({j.Snap.Pos.x:F0}, {j.Snap.Pos.y:F0})");
                    return sb.ToString();
                }
                case "snap":
                {
                    if (t.Length < 4)
                        return "snap <x> <z> start|end";
                    var tops = new List<float2>();
                    var bottoms = new List<float2>();
                    m_Trails.LiftStations(tops, bottoms);
                    var shapes = new List<TrailShape>();
                    foreach (TrailSystem.Entry en in m_Trails.Trails())
                        shapes.Add(en.Shape);
                    float2 p = new float2(F(t[1]), F(t[2]));
                    SnapPoint sp = t[3] == "end" ? TrailEditRules.SnapEnd(p, bottoms, shapes, -1) : TrailEditRules.SnapStart(p, tops, shapes, -1);
                    return $"{sp.Kind} target {sp.Target} at ({sp.Pos.x:F1}, {sp.Pos.y:F1}), {sp.AtM:F0} m along, {sp.DistanceM:F1} m off; " +
                           $"{tops.Count} lift top(s), {bottoms.Count} bottom(s), {shapes.Count} trail(s)";
                }
            }
            if (t.Length < 2)
                return t[0] + " <target> ...";
            Entity e = Target(t[1]);
            if (!m_Trails.IsLiveTrail(e))
                return SkiLog.Ent(e) + " is not a live trail";
            TrailShape s = m_Trails.ShapeOf(e);
            switch (t[0])
            {
                case "controls":
                    return string.Join(", ", Array.ConvertAll(TrailEditRules.Controls(s), k => k.ToString(ci))) + $" of {s.Count} point(s)";
                case "node":
                {
                    if (t.Length < 5)
                        return "node <target> <k> <x> <z>";
                    TrailShape n = TrailEditRules.MoveNode(s, int.Parse(t[2], ci), new float2(F(t[3]), F(t[4])), out int nk);
                    if (n == null)
                        return "refused by TrailEditRules.MoveNode";
                    m_Trails.RequestEdit(e, n, "node", "dev");
                    return $"node edit queued ({s.Count} -> {n.Count} points, node now {nk})";
                }
                case "width":
                {
                    if (t.Length < 5)
                        return "width <target> <k> <left|right> <drag m>";
                    TrailShape n = TrailEditRules.EdgeDrag(s, int.Parse(t[2], ci), t[3] == "left", F(t[4]), false, out int nk, out float applied);
                    if (n == null)
                        return "refused by TrailEditRules.EdgeDrag";
                    m_Trails.RequestEdit(e, n, "width", "dev");
                    return $"width edit queued (applied {applied:F1} m, node now {nk})";
                }
                case "insert":
                {
                    if (t.Length < 3)
                        return "insert <target> <at m>";
                    TrailShape n = TrailEditRules.InsertNode(s, F(t[2]), out int nk);
                    if (n == null)
                        return "refused by TrailEditRules.InsertNode";
                    m_Trails.RequestEdit(e, n, "insert", "dev");
                    return $"insert queued (node {nk})";
                }
                case "split":
                    if (t.Length < 3)
                        return "split <target> <k>";
                    m_Trails.RequestSplit(e, int.Parse(t[2], ci), "dev");
                    return "split queued";
                case "join":
                {
                    if (t.Length < 3)
                        return "join <a> <b>";
                    Entity b = Target(t[2]);
                    m_Trails.RequestJoin(e, b, "dev");
                    return $"join {SkiLog.Ent(e)} + {SkiLog.Ent(b)} queued";
                }
                case "cut":
                    if (t.Length < 4)
                        return "cut <target> <k0> <k1>";
                    m_Trails.RequestCut(e, int.Parse(t[2], ci), int.Parse(t[3], ci), "dev");
                    return "cut queued";
                case "features":
                {
                    if (t.Length < 5)
                        return "features <target> <kind|keep> <mask hex> <bits hex>";
                    byte kind = t[2] == "keep" ? TrailSystem.KeepKind : byte.Parse(t[2], ci);
                    m_Trails.RequestFeatures(e, kind, int.Parse(t[3], NumberStyles.HexNumber, ci), int.Parse(t[4], NumberStyles.HexNumber, ci), "dev");
                    return "features queued";
                }
                case "groomed":
                    return m_Trails.RequestGroomed(e, t.Length > 2 && t[2] == "on", "dev");
                case "ground":
                    return t.Length < 3 ? "ground <target> <0|1|2>" : m_Trails.RequestGround(e, (TrailGround)byte.Parse(t[2], ci), "dev");
                case "joinends":
                    m_Trails.RequestJoinLooseEnds(e, "dev");
                    return $"join loose ends of {SkiLog.Ent(e)} queued";
                case "pin":
                    return t.Length < 3 ? "pin <target> <rating 1-4>" : m_Trails.DevPin(e, byte.Parse(t[2], ci));
            }
            return "unknown edit command";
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
                sb.Append($"\n  #{i} {SkiLog.Ent(en.Entity)} kind {en.Trail.m_Kind} flags 0x{en.Trail.m_Flags:X} step {en.Trail.m_StepCm} cm, " +
                          $"{en.Shape.Count} points, {p.LengthM:F0} m, {p.AreaM2:F0} m2, drop {p.DropM:F0} m, steepest {p.MaxGrade:P0} at " +
                          $"{p.SteepFromM:F0}-{p.SteepToM:F0} m = {p.Band}; paid {en.Trail.m_Paid} (fee now {TrailRules.Fee(en.Trail.m_Kind, en.Trail.m_Flags, p.AreaM2)}), " +
                          $"rating {en.Trail.m_Rating}{((en.Trail.m_Flags & TrailRules.FlagBandPinned) != 0 ? " (pinned)" : "")}, " +
                          $"bind gate {SkiLog.Ent(b.m_Gate)} flags 0x{b.m_Flags:X2} paidAmount {b.m_PaidAmount}; name {n.m_Index}/{n.m_Form}" +
                          (custom != null ? $" \"{custom}\"" : "") + $"; day {en.Trail.m_Created}");
            }
            long money = m_City.City != Entity.Null && EntityManager.TryGetComponent(m_City.City, out PlayerMoney pm) ? pm.money : -1;
            return $"{trails.Count} trail(s), paid total {paid}, city money {money}, undo stack {m_Trails.UndoCount}, this load created " +
                   $"{m_Trails.Created} / deleted {m_Trails.DeletedCount} / undone {m_Trails.Undone}, version {m_Trails.Version}, junctions {m_Trails.Junctions().Count}, last " +
                   $"{SkiLog.Ent(m_Trails.LastCreated)}; tool {(m_Tool.Active ? "open" : "closed")}, strokes {m_Tool.Strokes}" + sb;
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
                case "cat":
                    m_Tool.SetSkiWay(t.Length > 2 && t[2] == "skiway", "dev");
                    return m_Tool.ActivateCatTrack("dev") + "; " + m_Tool.GradeStatus();
                case "grade":
                    return m_Tool.GradeStatus() + "; " + m_Tool.PendingStatus();
                case "kind":
                    m_Tool.Kind = byte.Parse(t[2], CultureInfo.InvariantCulture);
                    return "next stroke kind " + m_Tool.Kind;
                case "flags":
                    m_Tool.Flags = int.Parse(t[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    m_Tool.GunsChoice = (m_Tool.Flags & TrailRules.FlagSnowmaking) != 0;
                    return $"next stroke flags 0x{m_Tool.Flags:X}";
                case "pending":
                    if (t.Length < 6)
                        return "tool pending <x0> <z0> <x1> <z1> [<width m>]";
                    return m_Tool.InjectPending(TrailRules.Line(new float2(F(t[2]), F(t[3])), new float2(F(t[4]), F(t[5])),
                        t.Length > 6 ? F(t[6]) : m_Tool.WidthM), "dev") + "; " + m_Tool.PendingStatus();
                case "pnode":
                    if (t.Length < 6)
                        return "tool pnode <piece> <k> <x> <z>";
                    return m_Tool.MovePendingNode(int.Parse(t[2], CultureInfo.InvariantCulture), int.Parse(t[3], CultureInfo.InvariantCulture),
                        new float2(F(t[4]), F(t[5])), "dev") + "; " + m_Tool.PendingStatus();
                case "create":
                    return m_Tool.CreatePending("dev") + "; " + m_Tool.PendingStatus();
                case "cancel":
                    return m_Tool.CancelPending("dev") + "; " + m_Tool.PendingStatus();
                case "undo":
                    return m_Tool.UndoFromDev() + "; " + m_Tool.PendingStatus();
                case "rclick":   // a right click at the cursor: tool rclick [shift]
                    return m_Tool.RightClickFromDev(t.Length > 2 && t[2] == "shift") + "; " + m_Tool.PendingStatus();
                case "direct":   // Build on release: tool direct on|off
                    return "build on release: " + m_Tool.SetBuildOnRelease(t.Length > 2 && t[2] == "on", "dev");
                case "pick":     // the last trail, or tool pick none
                    m_Tool.PickTrail(t.Length > 2 && t[2] == "none" ? Entity.Null : t.Length > 2 ? Target(t[2]) : m_Trails.LastCreated, "dev");
                    return "picked " + SkiLog.Ent(m_Tool.Picked);
                case "op":       // tool op none|split|cut|point
                    return m_Tool.SetOp(t.Length > 2 && Enum.TryParse(t[2], true, out TrailOp op) ? op : TrailOp.None, "dev");
                case "snapping":
                    m_Tool.SetSnapping(t.Length > 2 && t[2] == "on", "dev");
                    return "snapping " + (m_Tool.Snapping ? "on" : "off");
                default:
                    TrailStrokeToolSystem.Live live = m_Tool.Current;
                    return $"active {m_Tool.Active}, drawing {m_Tool.Drawing}, width {m_Tool.WidthM:F1} m, kind {m_Tool.Kind} flags 0x{m_Tool.StrokeFlags:X}, snapping {(m_Tool.Snapping ? "on" : "off")}, " +
                           $"build on release {(m_Tool.BuildOnRelease ? "on" : "off")}, picked {SkiLog.Ent(m_Tool.Picked)} act {m_Tool.Op}, strokes {m_Tool.Strokes}, hover {SkiLog.Ent(m_Tool.Hover)}, {m_Tool.PendingStatus()}, {m_Tool.OverlayCostText()}" +
                           (live != null ? $", live {live.Profile.LengthM:F0} m fee {live.Fee} skiers {live.SkiersPerDay} snow {live.NaturalShare:P0}/{live.GunsShare:P0}" : "");
            }
        }

        // ------------------------------------------------------------------------------------------------------------ snow

        /// <summary>One trail's model in one line (state, shares, depths, guns, ice, bill), or every trail's to the log.</summary>
        private string SnowCmd(string[] t)
        {
            TrailSnowSystem snow = World.GetExistingSystemManaged<TrailSnowSystem>();
            if (snow == null)
                return "snow: TrailSnowSystem missing";
            if (t.Length > 1 && t[1] == "all")
            {
                int n = 0;
                foreach (TrailSystem.Entry e in m_Trails.Trails())
                {
                    Mod.Log.Info($"{Tag} snow {SnowLine(snow, e.Entity)}");
                    n++;
                }
                return $"{n} trail(s) to the log; {snow.TrailCount} model(s), automatic gun season {World.GetOrCreateSystemManaged<SkiSeasonSystem>().GunsMayRun(Entity.Null)}";
            }
            return SnowLine(snow, t.Length > 1 ? Target(t[1]) : m_Trails.LastCreated);
        }

        private static string SnowLine(TrailSnowSystem snow, Entity e)
        {
            TrailSnowModel m = snow.ModelOf(e);
            if (m == null)
                return SkiLog.Ent(e) + ": no model (not a live trail, or a bowl)";
            float made = 0f, nat = 0f, minD = float.MaxValue;
            int making = 0, icy = 0, bare = 0;
            for (int i = 0; i < m.Count; i++)
            {
                made += m.Made[i];
                nat += m.Natural[i];
                minD = Math.Min(minD, m.Depth(i));
                if ((m.Flags[i] & TrailSnowRules.SegMaking) != 0) making++;
                if ((m.Flags[i] & TrailSnowRules.SegIcy) != 0) icy++;
                if ((m.Flags[i] & TrailSnowRules.SegBare) != 0) bare++;
            }
            string bill = snow.TryUpkeep(e, out RunUpkeep u) ? FormattableString.Invariant($"bill {u.Total:F0} (grooming {u.Grooming:F0}, snowmaking {u.Snowmaking:F0}, lights {u.Lights:F0})") : "no bill";
            // Made holds the guns' snow and the groomer's pack alike; a trail without guns has no gun state
            RunFeatures f = m.Features;
            string gun = f.Snowmaking ? m.TrailGun.ToString() : f.IsPiste && f.Groomed ? "none (groomer top-up)" : "none";
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: {1} seg, {2:F0} m, state {3}, share {4:P0}, worst band {5:P0}{6}, mean pack (made and groomed) {7:F2} m, natural {8:F2} m, " +
                "min depth {9:F2} m, gun {10}, building {11}, icy {12}, bare {13}, {14}",
                SkiLog.Ent(e), m.Count, m.LengthM, m.State, m.Share, m.WorstBand, m.WorstIsBottom ? " (bottom)" : "", made / m.Count, nat / m.Count,
                minD, gun, making, icy, bare, bill);
        }

        // ------------------------------------------------------------------------------------------------------------ ribbon

        /// <summary>The production ribbons (TrailRibbonSystem): status, or rebuild every trail's ribbon at the next frames.</summary>
        private string RibbonCmd(string[] t)
        {
            TrailRibbonSystem r = World.GetExistingSystemManaged<TrailRibbonSystem>();
            if (r == null)
                return "ribbon: TrailRibbonSystem missing";
            if (t.Length > 1 && t[1] == "rebuild")
                r.RebuildAll();
            return r.Status;
        }
    }
}
#endif
