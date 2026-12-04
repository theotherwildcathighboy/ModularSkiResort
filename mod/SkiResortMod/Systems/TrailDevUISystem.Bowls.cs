#if SKI_DEV
// The bowls' dev commands (1.1, PLAN-1.1 T4), the partial of TrailDevUISystem. Dev builds only (SKI_DEV), never ships. The T4 in-game slot
// drives the bowls through these (T4-REPORT, "In-game test sheet"):
//   bowl disc <x> <z> <radius m> [<island x> <island z> <island r>]   a new round bowl (CoverageRules.Disc), optionally with an erased
//                                                                       tree island; through TrailSystem: judge, fee, money, sign, name
//   bowl blob <x> <z> <size m>                                         a new bowl of three overlapping discs (an irregular outline)
//   bowl paint <target> <x0> <z0> <x1> <z1> <brush m> [erase]          one brush stroke on a bowl (the tool's path: RequestBowlMask)
//   bowl brush [<brush m>]                                             opens the tool in area mode (the bowl brush)
//   bowl report                                                        every bowl: facts, rows, saved bytes, outline, lines, fee
//   bowl lines <target>                                                a bowl's fall lines (points, length, drop, ends)
// Targets as the trail commands: last | #<index in Trails()> | <index>:<version>.

using System.Globalization;
using System.Text;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailDevUISystem
    {
        private string BowlCmd(string[] t)
        {
            string sub = t.Length > 1 ? t[1] : "report";
            switch (sub)
            {
                case "disc":
                {
                    if (t.Length < 5)
                        return "bowl disc <x> <z> <radius> [<island x> <island z> <island r>]";
                    var mask = new CoverageMask(CoverageRules.DefaultStepCm);
                    CoverageRules.Disc(mask, new float2(F(t[2]), F(t[3])), F(t[4]), false);
                    if (t.Length >= 8)
                        CoverageRules.Disc(mask, new float2(F(t[5]), F(t[6])), F(t[7]), true);
                    MaskFacts f = CoverageRules.Facts(mask);
                    m_Trails.RequestCreateBowl(mask, 0, "dev bowl disc");
                    return $"queued: {f.AreaM2 / 10000f:F2} ha, {f.Holes} hole(s), {CoverageRules.ToRows(mask).Length} row(s)";
                }
                case "blob":
                {
                    if (t.Length < 5)
                        return "bowl blob <x> <z> <size>";
                    float2 c = new float2(F(t[2]), F(t[3]));
                    float s = F(t[4]);
                    var mask = new CoverageMask(CoverageRules.DefaultStepCm);
                    CoverageRules.Disc(mask, c, s * 0.35f, false);
                    CoverageRules.Disc(mask, c + new float2(s * 0.3f, s * 0.15f), s * 0.25f, false);
                    CoverageRules.Disc(mask, c + new float2(-s * 0.2f, s * 0.3f), s * 0.22f, false);
                    MaskFacts f = CoverageRules.Facts(mask);
                    m_Trails.RequestCreateBowl(mask, 0, "dev bowl blob");
                    return $"queued: {f.AreaM2 / 10000f:F2} ha, {f.Pieces} piece(s)";
                }
                case "paint":
                {
                    if (t.Length < 8)
                        return "bowl paint <target> <x0> <z0> <x1> <z1> <brush m> [erase]";
                    Entity e = Target(t[2]);
                    TrailSystem.BowlInfo info = m_Trails.InfoOf(e);
                    if (info == null)
                        return $"{TrailSystem.Id(e)} is not a live bowl";
                    CoverageMask mask = info.Mask.Clone();
                    bool erase = t.Length > 8 && t[8] == "erase";
                    int n = CoverageRules.Stroke(mask, new float2(F(t[3]), F(t[4])), new float2(F(t[5]), F(t[6])), F(t[7]), erase);
                    m_Trails.RequestBowlMask(e, mask, erase ? "bowl erase" : "bowl paint", "dev bowl paint");
                    return $"queued: {n} cell(s) changed, {CoverageRules.AreaM2(mask) / 10000f:F2} ha before the clip";
                }
                case "brush":
                    return m_Tool.ActivateArea(t.Length > 2 ? F(t[2]) : 0f, "dev");
                case "lines":
                {
                    Entity e = Target(t.Length > 2 ? t[2] : "last");
                    BowlLines lines = m_Trails.LinesOf(e);
                    if (lines == null)
                        return $"{TrailSystem.Id(e)}: no lines (not a bowl, or no way down fits)";
                    var sb = new StringBuilder($"{TrailSystem.Id(e)}: {lines.Lines.Count} line(s), top {lines.TopM:F0} m, exit {lines.BottomM:F0} m at " +
                                               $"({lines.Exit.x:F0}, {lines.Exit.y:F0})");
                    for (int i = 0; i < lines.Lines.Count; i++)
                    {
                        TrailShape s = lines.Lines[i];
                        TrailProfile p = m_Trails.ProfileOf(s);
                        sb.Append($"\n  line {i}{(i == 0 ? " (main, the saved points)" : "")}: {s.Count} points, {p.LengthM:F0} m, drop {p.DropM:F0} m, " +
                                  $"steepest {p.MaxGrade:P0} = {p.Band}, from ({s.Pos[0].x:F0}, {s.Pos[0].y:F0}) to ({s.Pos[s.Count - 1].x:F0}, " +
                                  $"{s.Pos[s.Count - 1].y:F0}), width {p.MinWidthM:F0}-{p.MaxWidthM:F0} m");
                    }
                    return sb.ToString();
                }
                default:
                {
                    var sb = new StringBuilder();
                    int rows = 0;
                    foreach (Entity e in m_Trails.Bowls())
                    {
                        TrailSystem.BowlInfo info = m_Trails.InfoOf(e);
                        SkiTrail tr = EntityManager.GetComponentData<SkiTrail>(e);
                        int n = CoverageRules.ToRows(info.Mask).Length;
                        rows += n;
                        BowlLines lines = m_Trails.LinesOf(e);
                        bool rated = m_Trails.RateBowl(e, out SlopeBand band, out float grade);
                        sb.Append($"\n  {TrailSystem.Id(e)} cell {tr.m_StepCm} cm: {info.Facts.AreaM2 / 10000f:F2} ha, {info.Facts.InsideCells} cells, " +
                                  $"{info.Facts.Pieces} piece(s), {info.Facts.Holes} hole(s), span {info.Facts.SpanM:F0} m; {n} row(s) = " +
                                  $"{CoverageRules.SavedBytes(n)} bytes; outline {info.Outline.Count} loop(s), outer " +
                                  $"{(info.Outline.Count > 0 ? info.Outline[0].Length : 0)} points; {lines?.Lines.Count ?? 0} fall line(s); " +
                                  $"{(rated ? band + " " + grade.ToString("P0", CultureInfo.InvariantCulture) : "not rated")}; paid {tr.m_Paid}, fee now " +
                                  $"{TrailRules.Fee(tr.m_Kind, tr.m_Flags, info.Facts.AreaM2)}, checksum {CoverageRules.Checksum(info.Mask):X16}");
                    }
                    return $"{m_Trails.Bowls().Count} bowl(s), {rows} coverage row(s), {rows * 69} bytes; brush {(m_Tool.AreaMode ? "on" : "off")}, " +
                           $"bowl strokes {m_Tool.BowlStrokes}" + sb;
                }
            }
        }
    }
}
#endif
