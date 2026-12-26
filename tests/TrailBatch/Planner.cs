// T7 (PLAN-1.1, the Resort Planner builds trails): the pure rules of PlannerTrailRules.cs. Cases TB-PL1..TB-PL8:
// - TB-PL1 the spine runs midway between the realizer's walls: a straight centerline with 20 m left and 10 m right is a spine 5 m to the
//          left, 30 m wide
// - TB-PL2 without per-sample half widths (a cat track), or with arrays of the wrong length, the width is the element's area / length
// - TB-PL3 the points: every PointStepM or less, both ends exact, control nodes at both ends and about every ControlEveryM, widths clamped
// - TB-PL4 degenerate input: null, one point, two equal points, non-finite samples dropped
// - TB-PL5 kinds and flags: the conversion's mapping (cat track + two-way, groomed with its snowmaking and lights, natural with none),
//          never the band pin or signs off
// - TB-PL6 the fee is TrailRules.Fee on the shape's plan area (what TrailSystem charges at create); none for no shape
// - TB-PL7 the ends snap like the trail tool's: a start on a lift top, a start on another planned trail's spine (a Split junction), a
//          start near another's end point (a Chain), an end on a spine (a Merge); FindJunctions sees each within HoldM
// - TB-PL8 never both ends onto one spot (the end keeps its place); a snap the rules refuse is not applied; deterministic

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void PlannerTests()
        {
            PlannerCentered();
            PlannerUniform();
            PlannerPoints();
            PlannerDegenerate();
            PlannerKinds();
            PlannerFee();
            PlannerSnap();
            PlannerSnapGuards();
        }

        private static float2[] PlLine(float2 a, float2 b, int n)
        {
            var l = new float2[n];
            for (int i = 0; i < n; i++)
                l[i] = math.lerp(a, b, i / (float)(n - 1));
            return l;
        }

        private static float[] PlFill(int n, float v)
        {
            var a = new float[n];
            for (int i = 0; i < n; i++)
                a[i] = v;
            return a;
        }

        private static void PlannerCentered()
        {
            float2[] line = PlLine(new float2(0f, 0f), new float2(0f, 200f), 41);
            TrailShape s = PlannerTrailRules.ShapeOf(line, PlFill(41, 20f), PlFill(41, 10f), 0f, 0f);
            Check(s != null, "TB-PL1a", "a 200 m piste makes a shape");
            if (s == null)
                return;
            bool centered = true, widths = true;
            for (int k = 0; k < s.Count; k++)
            {
                centered &= Near(s.Pos[k].x, -5f, 0.01f);   // skiing +y: left is -x
                widths &= Near(s.Width[k], 30f, 0.01f);
            }
            Check(centered, "TB-PL1b", "the spine is 5 m left of the centerline (midway between the walls)");
            Check(widths, "TB-PL1c", "the width is hl + hr");
            // a varying wall: the width follows the samples
            float[] hl = PlFill(41, 10f), hr = PlFill(41, 10f);
            for (int i = 20; i < 41; i++)
                hl[i] = 30f;
            TrailShape v = PlannerTrailRules.ShapeOf(line, hl, hr, 0f, 0f);
            Check(v != null && Near(v.Width[0], 20f, 0.01f) && Near(v.Width[v.Count - 1], 40f, 0.01f) && Near(v.Pos[v.Count - 1].x, -10f, 0.01f),
                "TB-PL1d", "a wider lower half: the width and the spine follow it");
        }

        private static void PlannerUniform()
        {
            float2[] line = PlLine(new float2(0f, 0f), new float2(300f, 0f), 7);
            TrailShape s = PlannerTrailRules.ShapeOf(line, null, null, 300f * 12f, 300f);
            Check(s != null && Near(s.Width[3], 12f, 0.01f) && Near(s.Pos[3].y, 0f, 0.01f), "TB-PL2a", "no half widths: area / length, the line kept");
            TrailShape w = PlannerTrailRules.ShapeOf(line, PlFill(3, 20f), PlFill(3, 20f), 300f * 12f, 300f);
            Check(w != null && Near(w.Width[3], 12f, 0.01f), "TB-PL2b", "half widths of the wrong length are ignored");
            TrailShape z = PlannerTrailRules.ShapeOf(line, null, null, 0f, 0f);
            Check(z != null && Near(z.Width[3], TrailRules.MinWidthM, 0.01f), "TB-PL2c", "no area: the tool's minimum width");
        }

        private static void PlannerPoints()
        {
            // an L-shaped line, 250 m + 150 m
            var line = new List<float2>();
            for (int i = 0; i <= 25; i++)
                line.Add(new float2(0f, 10f * i));
            for (int i = 1; i <= 15; i++)
                line.Add(new float2(10f * i, 250f));
            float2[] l = line.ToArray();
            TrailShape s = PlannerTrailRules.ShapeOf(l, PlFill(l.Length, 600f), PlFill(l.Length, 1f), 0f, 0f);
            Check(s != null, "TB-PL3a", "an L line makes a shape");
            if (s == null)
                return;
            float maxGap = 0f;
            for (int k = 1; k < s.Count; k++)
                maxGap = math.max(maxGap, math.distance(s.Pos[k - 1], s.Pos[k]));
            Check(maxGap <= TrailRules.PointStepM + 0.01f, "TB-PL3b", $"points at most PointStepM apart: {maxGap}");
            TrailShape c = PlannerTrailRules.ShapeOf(l, null, null, 400f * 20f, 400f);
            Check(c.Pos[0].Equals(l[0]) && c.Pos[c.Count - 1].Equals(l[l.Length - 1]), "TB-PL3c", "both ends exact");
            int controls = 0;
            for (int k = 0; k < c.Count; k++)
                if ((c.Flags[k] & TrailRules.PointControl) != 0)
                    controls++;
            Check((c.Flags[0] & TrailRules.PointControl) != 0 && (c.Flags[c.Count - 1] & TrailRules.PointControl) != 0 && controls >= 8 && controls <= 10,
                "TB-PL3d", $"controls at both ends and about every {TrailRules.ControlEveryM} m: {controls}");
            bool clamped = true;
            for (int k = 0; k < s.Count; k++)
                clamped &= s.Width[k] <= TrailRules.MaxWidthM && s.Width[k] >= TrailRules.MinWidthM;
            Check(clamped, "TB-PL3e", "widths clamped to the trail tool's range");
            Check(TrailRules.Refusal(c) == null, "TB-PL3f", "a 400 m planner trail is a valid trail");
        }

        private static void PlannerDegenerate()
        {
            Check(PlannerTrailRules.ShapeOf(null, null, null, 0f, 0f) == null, "TB-PL4a", "null line");
            Check(PlannerTrailRules.ShapeOf(new[] { new float2(1f, 1f) }, null, null, 100f, 10f) == null, "TB-PL4b", "one point");
            Check(PlannerTrailRules.ShapeOf(new[] { new float2(1f, 1f), new float2(1f, 1f) }, null, null, 100f, 10f) == null, "TB-PL4c", "two equal points");
            float2[] l = PlLine(float2.zero, new float2(0f, 100f), 11);
            l[4] = new float2(float.NaN, 40f);
            TrailShape s = PlannerTrailRules.ShapeOf(l, null, null, 2000f, 100f);
            bool finite = s != null;
            if (s != null)
                for (int k = 0; k < s.Count; k++)
                    finite &= math.all(math.isfinite(s.Pos[k])) && float.IsFinite(s.Width[k]);
            Check(finite && Near(TrailRules.LengthM(s), 100f, 0.5f), "TB-PL4d", "a non-finite sample is dropped");
            float[] nanW = PlFill(11, 10f);
            nanW[3] = float.PositiveInfinity;
            TrailShape t = PlannerTrailRules.ShapeOf(PlLine(float2.zero, new float2(0f, 100f), 11), nanW, PlFill(11, 10f), 0f, 0f);
            bool ok = t != null;
            if (t != null)
                for (int k = 0; k < t.Count; k++)
                    ok &= float.IsFinite(t.Width[k]) && math.all(math.isfinite(t.Pos[k]));
            Check(ok, "TB-PL4e", "a non-finite half width counts as 0");
        }

        private static void PlannerKinds()
        {
            RunFeatures cat = RunFeatures.Of(RunBase.CatTrack, true, false, false);
            RunFeatures groomed = RunFeatures.Of(RunBase.Piste, true, true, true);
            RunFeatures natural = RunFeatures.Of(RunBase.Piste, false, true, true);
            Check(PlannerTrailRules.KindOf(cat) == TrailRules.TrailCatTrack && PlannerTrailRules.KindOf(groomed) == TrailRules.TrailGroomed &&
                  PlannerTrailRules.KindOf(natural) == TrailRules.TrailNatural && PlannerTrailRules.KindOf(RunFeatures.Unknown) == TrailRules.TrailUnknown,
                "TB-PL5a", "kinds: cat track, groomed, natural, unknown");
            int fc = PlannerTrailRules.FlagsOf(TrailRules.TrailCatTrack, cat);
            int fg = PlannerTrailRules.FlagsOf(TrailRules.TrailGroomed, groomed);
            int fn = PlannerTrailRules.FlagsOf(TrailRules.TrailNatural, natural);
            Check(fc == (TrailRules.FlagTwoWay | TrailRules.FlagSnowmaking), "TB-PL5b", $"a cat track is two-way with snow guns, no lights unless asked: 0x{fc:X}");
            Check(fg == (TrailRules.FlagSnowmaking | TrailRules.FlagLights), "TB-PL5c", $"a groomed piste keeps snowmaking and lights: 0x{fg:X}");
            Check(fn == 0, "TB-PL5d", $"a natural trail carries no features: 0x{fn:X}");
            int all = fc | fg | fn | PlannerTrailRules.FlagsOf(TrailRules.TrailCatTrack, RunFeatures.Of(RunBase.CatTrack, true, true, true));
            Check((all & (TrailRules.FlagBandPinned | TrailRules.FlagSignsOff)) == 0, "TB-PL5e", "never the band pin or signs off");
            // the realizer's run kinds through RunFeatures.FromKind (the planner's call)
            RunFeatures fk = RunFeatures.FromKind((int)RunKind.CatTrack);
            Check(PlannerTrailRules.KindOf(fk) == TrailRules.TrailCatTrack && PlannerTrailRules.FlagsOf(TrailRules.TrailCatTrack, fk) == fc,
                "TB-PL5f", "a realizer cat track: cat track kind, with snow guns");
        }

        private static void PlannerFee()
        {
            TrailShape s = PlannerTrailRules.ShapeOf(PlLine(float2.zero, new float2(0f, 300f), 31), PlFill(31, 15f), PlFill(31, 15f), 0f, 0f);
            int flags = TrailRules.FlagSnowmaking;
            Check(PlannerTrailRules.FeeOf(s, TrailRules.TrailGroomed, flags) == TrailRules.Fee(TrailRules.TrailGroomed, flags, TrailRules.AreaM2(s)),
                "TB-PL6a", "the fee is TrailRules.Fee on the plan area");
            Check(PlannerTrailRules.FeeOf(s, TrailRules.TrailCatTrack, flags) == PlannerTrailRules.FeeOf(s, TrailRules.TrailCatTrack, 0), "TB-PL6d", "a cat track's snow guns cost nothing to build");
            Check(Near(TrailRules.AreaM2(s), 300f * 30f, 1f), "TB-PL6b", $"plan area {TrailRules.AreaM2(s)}");
            Check(PlannerTrailRules.FeeOf(null, TrailRules.TrailGroomed, 0) < 0 && PlannerTrailRules.FeeOf(s, TrailRules.TrailUnknown, 0) < 0, "TB-PL6c",
                "no shape / unknown kind: no fee");
        }

        private static TrailShape PlUniform(float2 a, float2 b, float w)
        {
            int n = math.max(2, (int)math.ceil(math.distance(a, b) / 10f) + 1);
            return PlannerTrailRules.ShapeOf(PlLine(a, b, n), PlFill(n, 0.5f * w), PlFill(n, 0.5f * w), 0f, 0f);
        }

        private static void PlannerSnap()
        {
            var planned = new List<TrailShape>
            {
                PlUniform(new float2(0f, 0f), new float2(0f, 400f), 30f),       // 0: the main trail, its top 8 m from a lift top
                PlUniform(new float2(12f, 150f), new float2(150f, 450f), 20f),  // 1: starts 12 m off 0's spine (inside 15 + 4): a branch
                PlUniform(new float2(6f, 408f), new float2(10f, 700f), 20f),    // 2: starts 10 m from 0's end: a chain
                PlUniform(new float2(300f, 200f), new float2(95f, 326f), 20f),  // 3: ends about 6 m off 1's spine: a merge
                PlUniform(new float2(600f, 0f), new float2(600f, 300f), 20f),   // 4: alone
            };
            var tops = new List<float2> { new float2(0f, -8f) };
            int moved = PlannerTrailRules.SnapEnds(planned, null, tops, null);
            Check(planned[0].Pos[0].Equals(new float2(0f, -8f)), "TB-PL7a", $"the top onto the lift top: {planned[0].Pos[0]}");
            Check(Near(planned[1].Pos[0].x, 0f, 0.01f) && Near(planned[1].Pos[0].y, 150f, 0.5f), "TB-PL7b", $"the branch start onto the spine: {planned[1].Pos[0]}");
            Check(planned[2].Pos[0].Equals(planned[0].Pos[planned[0].Count - 1]), "TB-PL7c", "the chain start onto the end point");
            Check(planned[4].Pos[0].Equals(new float2(600f, 0f)) && planned[4].Pos[planned[4].Count - 1].Equals(new float2(600f, 300f)), "TB-PL7d", "a lone trail keeps its ends");
            Check(moved == 4, "TB-PL7e", $"four ends moved: {moved}");
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(planned, js);
            bool split = false, chain = false, merge = false;
            foreach (TrailJunction j in js)
            {
                split |= j.Kind == JunctionKind.Split && j.From == 1 && j.To == 0;
                chain |= j.Kind == JunctionKind.Chain && j.From == 0 && j.To == 2;
                merge |= j.Kind == JunctionKind.Merge && j.From == 3 && j.To == 1;
            }
            Check(split && chain && merge, "TB-PL7f", $"junctions found: split {split}, chain {chain}, merge {merge} ({js.Count} in all)");
            // a live trail is a target too
            var p2 = new List<TrailShape> { PlUniform(new float2(1010f, 100f), new float2(1100f, 400f), 20f) };
            var live = new List<TrailShape> { PlUniform(new float2(1000f, 0f), new float2(1000f, 400f), 20f) };
            PlannerTrailRules.SnapEnds(p2, live, null, null);
            Check(Near(p2[0].Pos[0].x, 1000f, 0.01f), "TB-PL7g", "a planned start snaps onto a live trail's spine");
        }

        private static void PlannerSnapGuards()
        {
            // both ends near one lift: the end keeps its place
            var tops = new List<float2> { new float2(0f, 0f) };
            var bottoms = new List<float2> { new float2(0f, 20f) };
            var p = new List<TrailShape> { PlUniform(new float2(0f, 5f), new float2(0f, 44f), 20f) };
            PlannerTrailRules.SnapEnds(p, null, tops, bottoms);
            Check(p[0].Pos[0].Equals(new float2(0f, 0f)) && p[0].Pos[p[0].Count - 1].Equals(new float2(0f, 44f)), "TB-PL8a",
                $"start snapped, end kept: {p[0].Pos[0]} .. {p[0].Pos[p[0].Count - 1]}");
            // a snap that leaves a refused (too short) trail is not applied
            var q = new List<TrailShape> { PlUniform(new float2(500f, 0f), new float2(500f, 32f), 10f) };
            var lt = new List<float2> { new float2(500f, 20f) };
            PlannerTrailRules.SnapEnds(q, null, lt, null);
            Check(q[0].Pos[0].Equals(new float2(500f, 0f)), "TB-PL8b", "a snap that makes it too short is not applied");
            // deterministic
            var a = new List<TrailShape> { PlUniform(new float2(0f, 0f), new float2(0f, 400f), 30f), PlUniform(new float2(12f, 150f), new float2(150f, 450f), 20f) };
            var b = new List<TrailShape> { PlUniform(new float2(0f, 0f), new float2(0f, 400f), 30f), PlUniform(new float2(12f, 150f), new float2(150f, 450f), 20f) };
            PlannerTrailRules.SnapEnds(a, null, null, null);
            PlannerTrailRules.SnapEnds(b, null, null, null);
            bool same = a[1].Count == b[1].Count;
            for (int k = 0; same && k < a[1].Count; k++)
                same = a[1].Pos[k].Equals(b[1].Pos[k]);
            Check(same, "TB-PL8c", "the same input snaps the same");
            Check(PlannerTrailRules.SnapEnds(null, null, null, null) == 0, "TB-PL8d", "null list");
            // a start pulled 20 m down its own line drops the points it passed: no fold back
            var f = new List<TrailShape> { PlUniform(new float2(800f, 0f), new float2(800f, 300f), 20f) };
            PlannerTrailRules.SnapEnds(f, null, new List<float2> { new float2(800f, 20f) }, null);
            bool down = true;
            for (int k = 1; k < f[0].Count; k++)
                down &= f[0].Pos[k].y > f[0].Pos[k - 1].y;
            Check(f[0].Pos[0].Equals(new float2(800f, 20f)) && down && Near(TrailRules.LengthM(f[0]), 280f, 0.01f), "TB-PL8e",
                $"no fold: length {TrailRules.LengthM(f[0])}");
        }
    }
}
