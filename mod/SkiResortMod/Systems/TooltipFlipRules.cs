// Pure rules for a mouse tooltip that must stay on screen (the trail tool's draw readout). Vanilla's mouse group always hangs
// below the cursor (TooltipUISystem: cursor + 16 px, alignment Start) and nothing keeps it on screen: near the bottom edge the trail
// readout's last lines ran off. TrailTooltipSystem asks Above whether its lines fit below; if not it puts them in an own TooltipGroup
// that grows upward (verticalAlignment End) from AboveY. Line heights are estimates in 1080p pixels, scaled by the screen height (the
// game UI scales with it); a margin covers the estimate. No game types here: TrailBatch tests these (TooltipFlip.cs).

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class TooltipFlipRules
    {
        /// <summary>The pointer distance of vanilla's mouse group (TooltipUISystem.kTooltipPointerDistance.y), screen pixels.</summary>
        public const float PointerPx = 16f;
        /// <summary>One tooltip line's pitch at 1080 px screen height (a chip plus its gap; measured on 4K shots: 56 px).</summary>
        public const float LinePx1080 = 28f;
        /// <summary>Room kept free under the last line at 1080 px (a chip that wraps, the taskbar edge).</summary>
        public const float MarginPx1080 = 24f;
        /// <summary>Once above, the lines go back below only with this much more room at 1080 px (no flicker at the edge).</summary>
        public const float HysteresisPx1080 = 40f;
        /// <summary>The gap between the cursor's tip and the lowest line when above, at 1080 px.</summary>
        public const float GapAbovePx1080 = 10f;

        /// <summary>The screen height's scale against 1080 (1 for an unknown or broken height).</summary>
        public static float Scale(float screenH) => screenH > 0f && !float.IsInfinity(screenH) ? screenH / 1080f : 1f;

        /// <summary>The estimated height of `lines` lines below the cursor, pointer distance included, screen pixels.</summary>
        public static float BelowHeight(int lines, float screenH) => PointerPx + Math.Max(0, lines) * LinePx1080 * Scale(screenH);

        /// <summary>True when the lines go above the cursor: they would end within the margin of the screen's bottom. `cursorY` is
        /// from the top (as the mouse group's position). `wasAbove`: last frame's answer; staying above needs HysteresisPx more room
        /// to come back. Never above with no lines, an unknown cursor or a cursor in the screen's upper half (there is room).</summary>
        public static bool Above(float cursorY, float screenH, int lines, bool wasAbove)
        {
            if (lines <= 0 || float.IsNaN(cursorY) || float.IsInfinity(cursorY) || !(screenH > 0f) || float.IsInfinity(screenH))
                return false;
            if (cursorY < screenH * 0.5f)
                return false;
            float s = Scale(screenH);
            float end = cursorY + BelowHeight(lines, screenH) + MarginPx1080 * s;
            return wasAbove ? end + HysteresisPx1080 * s > screenH : end > screenH;
        }

        /// <summary>The anchor (bottom edge of the lowest line) of the group above the cursor, screen pixels from the top; never below 0.</summary>
        public static float AboveY(float cursorY, float screenH) => Math.Max(0f, cursorY - GapAbovePx1080 * Scale(screenH));

        /// <summary>The most lines the trail tool's tooltip shows (Cap after WarningsFirst).</summary>
        public const int MaxLines = 5;

        /// <summary>At most <paramref name="max"/> lines, in their order (after WarningsFirst: the warnings, then the readout). The last lines
        /// go first; a line that <paramref name="keep"/> picks (the price) goes only when nothing else is left.</summary>
        public static void Cap<T>(List<T> lines, int max, Func<T, bool> keep = null)
        {
            if (lines == null || max < 0)
                return;
            while (lines.Count > max)
            {
                int drop = lines.Count - 1;
                while (keep != null && drop >= 0 && keep(lines[drop]))
                    drop--;
                lines.RemoveAt(drop >= 0 ? drop : lines.Count - 1);
            }
        }

        /// <summary>Moves the lines that `isWarning` picks to the front, in their own order; the others keep theirs (a stable partition).
        /// A refusal or warning leads the readout ("Not built: the trail crosses a highway" stood eighth of ten).</summary>
        public static void WarningsFirst<T>(List<T> lines, Func<T, bool> isWarning)
        {
            if (lines == null || isWarning == null || lines.Count < 2)
                return;
            int front = 0;   // in place, no allocation (every frame of the tool): a warning moves to the end of the warnings in front
            for (int i = 0; i < lines.Count; i++)
            {
                T t = lines[i];
                if (!isWarning(t))
                    continue;
                if (i != front)
                {
                    lines.RemoveAt(i);
                    lines.Insert(front, t);
                }
                front++;
            }
        }
    }
}
