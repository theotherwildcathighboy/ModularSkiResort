// (the trail tool's readout ran to ten chips, the highway refusal stood eighth, the bottom lines left the screen):
//   TB-R126-1a..d  TooltipFlipRules.Above / AboveY: below in the upper half and with room, above near the bottom, the hysteresis, junk
//   TB-R126-2      TooltipFlipRules.WarningsFirst: a stable partition, in place
//   TB-R126-3a..c  the readout's folded lines: SIZE_WIDTH, SKIERS_SNOW(_NO_GUNS) and SNAPS carry their placeholders; the tooltip uses them,
//                  emits through Emit, and the snow line's tooltip keeps quiet while the readout shows

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TooltipFlipTests()
        {
            // TB-R126-1a below: the upper half never flips; with room below it stays below
            Check(!TooltipFlipRules.Above(100f, 1080f, 10, false) && !TooltipFlipRules.Above(539f, 1080f, 20, false) &&
                  !TooltipFlipRules.Above(700f, 1080f, 5, false), "TB-R126-1a",
                  "the lines flip above in the upper half or with room below (700 + 16 + 5 x 28 + 24 = 880 < 1080)");
            // TB-R126-1b near the bottom: 5 lines at y 950 of 1080 need 950 + 16 + 140 + 24 = 1130; the same at 4K scales (1900 of 2160)
            Check(TooltipFlipRules.Above(950f, 1080f, 5, false) && TooltipFlipRules.Above(1900f, 2160f, 5, false) &&
                  !TooltipFlipRules.Above(1400f, 2160f, 5, false), "TB-R126-1b", "five lines near the bottom do not flip above, or flip with room at 4K");
            // TB-R126-1c hysteresis: at the edge (end 1090 vs 1080, 1040 + 40 = 1080) it stays above, and comes back below only with 40 px more room
            float edge = 1080f - 16f - 5f * 28f - 24f;   // 900: the lines end exactly at the margin
            Check(!TooltipFlipRules.Above(edge, 1080f, 5, false) && TooltipFlipRules.Above(edge + 1f, 1080f, 5, false) &&
                  TooltipFlipRules.Above(edge - 20f, 1080f, 5, true) && !TooltipFlipRules.Above(edge - 41f, 1080f, 5, true), "TB-R126-1c",
                  "the flip edge or its hysteresis is off");
            // TB-R126-1d junk: no lines, NaN cursor, no screen; the anchor just above the cursor, never above the screen's top
            Check(!TooltipFlipRules.Above(1000f, 1080f, 0, true) && !TooltipFlipRules.Above(float.NaN, 1080f, 5, true) &&
                  !TooltipFlipRules.Above(1000f, 0f, 5, true) && !TooltipFlipRules.Above(1000f, float.PositiveInfinity, 5, false) &&
                  Near(TooltipFlipRules.AboveY(1000f, 1080f), 990f, 1e-3f) && Near(TooltipFlipRules.AboveY(2000f, 2160f), 1980f, 1e-3f) &&
                  TooltipFlipRules.AboveY(4f, 1080f) == 0f && Near(TooltipFlipRules.BelowHeight(3, 2160f), 16f + 3f * 56f, 1e-3f),
                  "TB-R126-1d", "the junk cases or the anchor are off");

            // TB-R126-2 warnings first, the rest in their order; nothing moves without a warning or with only warnings; a short list
            var l = new List<string> { "prompt", "rating", "size", "!refused", "fee", "!notice", "skiers" };
            TooltipFlipRules.WarningsFirst(l, s => s.StartsWith("!"));
            var none = new List<string> { "a", "b" };
            TooltipFlipRules.WarningsFirst(none, s => s.StartsWith("!"));
            var all = new List<string> { "!b", "!a" };
            TooltipFlipRules.WarningsFirst(all, s => s.StartsWith("!"));
            TooltipFlipRules.WarningsFirst<string>(null, s => true);
            Check(string.Join(",", l) == "!refused,!notice,prompt,rating,size,fee,skiers" && string.Join(",", none) == "a,b" &&
                  string.Join(",", all) == "!b,!a", "TB-R126-2", $"WarningsFirst: {string.Join(",", l)}");

            // TB-R126-2b the cap holds in every mode, and the price stays while the lines behind the warnings go
            var many = new List<string> { "!refused", "!lot", "snaps", "rating", "size", "$fee", "skiers", "notice" };
            TooltipFlipRules.Cap(many, TooltipFlipRules.MaxLines, s => s.StartsWith("$"));
            var kept = new List<string> { "$a", "$b", "c" };
            TooltipFlipRules.Cap(kept, 1, s => s.StartsWith("$"));
            Check(string.Join(",", many) == "!refused,!lot,snaps,rating,$fee" && string.Join(",", kept) == "$a", "TB-R126-2b", $"Cap: {string.Join(",", many)} / {string.Join(",", kept)}");

            // TB-R126-3a the folded lines' texts
            string root = FindRepoRoot();
            string loc = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "LocaleEN.cs"));
            string Text(string key)
            {
                Match m = Regex.Match(loc, "\"SkiResort\\.Trail\\." + Regex.Escape(key) + "\", \"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            string sw = Text("SIZE_WIDTH"), ss = Text("SKIERS_SNOW"), sn = Text("SKIERS_SNOW_NO_GUNS"), snaps = Text("SNAPS");
            Check(sw != null && sw.Contains("{L}") && sw.Contains("{D}") && sw.Contains("{W}") &&
                  ss != null && ss.Contains("{N}") && ss.Contains("{NAT}") && ss.Contains("{GUNS}") &&
                  sn != null && sn.Contains("{N}") && sn.Contains("{NAT}") && !sn.Contains("{GUNS}") &&
                  snaps != null && snaps.Contains("{A}") && snaps.Contains("{B}"), "TB-R126-3a",
                  "LocaleEN lacks SIZE_WIDTH {L} {D} {W}, SKIERS_SNOW {N} {NAT} {GUNS}, SKIERS_SNOW_NO_GUNS without {GUNS} or SNAPS {A} {B}");
            // TB-R126-3b the tooltip: lines through Emit (the hidden AddMouseTooltip), the width joins the size line with a readout and
            // stays off over a built trail, no
            // prompt over a readout, the notice and the same refusal once
            string tip = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailTooltipSystem.cs"));
            Check(tip.Contains("private new void AddMouseTooltip(IWidget tooltip) => m_Lines.Add(tooltip);") && tip.Contains("Emit();") &&
                  tip.Contains("Prefix + \"SIZE_WIDTH\"") && tip.Contains("if (!readout && hover == Entity.Null)") && tip.Contains("promptKey == \"PROMPT\"") &&
                  tip.Contains("notice != live.Refusal") && tip.Contains("TooltipFlipRules.WarningsFirst(") && tip.Contains("TooltipFlipRules.Above("),
                  "TB-R126-3b", "TrailTooltipSystem lost a part of the r126 readout (Emit, SIZE_WIDTH, no prompt, one refusal, warnings first, flip)");
            // TB-R126-3c the snow line's tooltip keeps quiet while the readout shows
            string sl = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "SkiSnowLineOverlaySystem.cs"));
            Check(sl.Contains("if (TrailTooltipSystem.ReadoutShown(m_TrailTool))"), "TB-R126-3c",
                  "SkiSnowLineTooltipSystem adds its lines under the trail readout");
        }
    }
}
