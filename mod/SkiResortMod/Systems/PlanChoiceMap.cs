// The small maps of the Resort Planner's plan cards: SVG path texts in one box of Width x Height units, north up (the card:
// QuickRunsControls.tsx PlanCards). Every card of a scan has the same frame, so the cards compare at a glance.
// The scan's worker thread writes them once per result (QuickRunsScanJob), the hub only sends them.
// Pure (System, Unity.Mathematics). Linked into tests/AutoGenBatch.
// Engine notes: EngineNotes/ResortPlanner.md (Plans to pick from)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PlanChoiceMap
    {
        public const int Width = 320, Height = 200;   // bindings.ts PLAN_MAP_W / PLAN_MAP_H
        private const int Pad = 8;
        private const int MinStep = 5;                // units between two points of a line: a card draws about 1 pixel per unit

        // bindings.ts PLAN_MAP: the paths of one map by place
        public const int Region = 0, Tracks = 1, EasyGreen = 2, Green = 3, Blue = 4, Black = 5, DoubleBlack = 6, Lifts = 7, Paths = 8;

        /// <summary>The paths of a part of the plan. EasyGreen: the green trails European grading shows green too, Green: the others.</summary>
        public static string[] Of(AutoPlanResult r, float2[] region, bool[] runs, bool[] lifts)
        {
            float2 lo = region[0], hi = region[0];
            foreach (float2 p in region)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            float2 span = math.max(hi - lo, 1f), room = new float2(Width - 2 * Pad, Height - 2 * Pad);
            float k = math.min(room.x / span.x, room.y / span.y);
            float2 at = (new float2(Width, Height) - span * k) * 0.5f;
            int2 U(float2 p) => new int2((int)math.round(at.x + (p.x - lo.x) * k), (int)math.round(at.y + (hi.y - p.y) * k));

            var sb = new StringBuilder[Paths];
            for (int i = 0; i < Paths; i++)
                sb[i] = new StringBuilder();
            Line(sb[Region], region, U);
            sb[Region].Append('Z');
            for (int i = 0; i < r.Runs.Count; i++)
                if ((runs == null || runs[i]) && r.Runs[i].Centerline != null)
                    Line(sb[PathOf(r.Runs[i])], r.Runs[i].Centerline, U);
            for (int l = 0; l < r.Resort.Lifts.Length; l++)
                if (lifts == null || lifts[l])
                    Line(sb[Lifts], new[] { r.Resort.Lifts[l].Bottom.xz, r.Resort.Lifts[l].Top.xz }, U);
            var texts = new string[Paths];
            for (int i = 0; i < Paths; i++)
                texts[i] = sb[i].ToString();
            return texts;
        }

        private static int PathOf(AutoRun run)
        {
            if (RunFeatures.FromKind((int)run.Kind).IsCatTrack)
                return Tracks;
            switch (run.Band)
            {
                case SlopeBand.Blue: return Blue;
                case SlopeBand.Black: return Black;
                case SlopeBand.DoubleBlack: return DoubleBlack;
                default: return DisplayUnits.EuClassOf((int)SlopeBand.Green, run.RatingGrade * 100f) == EuClass.Green ? EasyGreen : Green;
            }
        }

        private static void Line(StringBuilder sb, IReadOnlyList<float2> pts, Func<float2, int2> unit)
        {
            int2 last = default;
            bool first = true;
            for (int i = 0; i < pts.Count; i++)
            {
                if (!math.all(math.isfinite(pts[i])))
                    continue;
                int2 p = unit(pts[i]);
                if (!first && i + 1 < pts.Count && math.lengthsq((float2)(p - last)) < MinStep * MinStep)
                    continue;
                sb.Append(first ? 'M' : 'L').Append(p.x.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(p.y.ToString(CultureInfo.InvariantCulture));
                last = p;
                first = false;
            }
        }
    }
}
