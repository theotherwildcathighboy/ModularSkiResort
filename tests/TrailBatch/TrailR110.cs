// The ribbon's look (playtest P4, P5, P7, P15, P19 and the slab edge): natural trails look natural, the snow matches vanilla, joined trails meet
// without a gap, wear and ice come as patches, the ribbon's edge runs out under the terrain.
//   TB-X1a..c  the base: a natural trail lays only Natural, a groomed one only corduroy; SurfaceOf / BaseOf / JoinRank; the model's
//              base (a groomed trail before its first pass, a natural trail, no model)
//   TB-X2a..c  patchy wear: the chopped share tracks the wear share (0, 25, 50, 75, 100 %), never a whole segment; the sheet stays
//              watertight with the bands
//   TB-X3      a wear step is a wavy boundary, not a straight line across the trail at a segment edge
//   TB-X4a..b  ice: an icy stretch is mostly ice in patches; none spills far past it
//   TB-X5      StateValue: the bands and the snap off the thresholds
//   TB-X6a..h  joins: JoinOf finds an end near a neighbor's wall and not one far off; the joined end is laid into the neighbor square
//              (no gap, no fray), a yielding end sinks under the neighbor, a winning one rises over it; still one sheet
//   TB-X7a..f  the textures: means at SnowLinear (the vanilla-matched snow) and IceLinear, TintFor, the natural normal does not repeat
//              inside its tile and has no direction, the chop is not a lattice, smoothness of ice 0.85
//   TB-X8      the DrawKey moves with the wear step
//   TB-X9      the baked thin-snow quantiles (Burst-safe PatchNoise) equal the computed ones
//   TB-X10a..e a piste closed for lack of snow dissolves: the clock and its steps, the drawn share follows the shown share with no
//              pop, the skier stands on the terrain where it is gone and on the patches while it dissolves

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void R110Tests()
        {
            R110Base();
            R110Wear();
            R110WearBoundary();
            R110Ice();
            R110StateValue();
            R110Joins();
            R110Textures();
            R110DrawKey();
            R110Quantiles();
            R110Dissolve();
        }

        /// <summary>The top area of one surface (m2) with triangle centers inside [lo, hi].</summary>
        private static double SurfaceArea(RibbonPlan p, int surface, float2 lo, float2 hi)
        {
            double area = 0;
            int[] t = p.Tri[surface];
            for (int i = 0; i < t.Length; i += 3)
            {
                if (!IsTop(p, t, i))
                    continue;
                float2 a = p.Xz[t[i]], b = p.Xz[t[i + 1]], c = p.Xz[t[i + 2]];
                float2 m = (a + b + c) / 3f;
                if (math.any(m < lo) || math.any(m > hi))
                    continue;
                area += 0.5 * math.abs(Cross2(b - a, c - a));
            }
            return area;
        }

        // TB-X1
        private static void R110Base()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan nat = TrailRibbonRules.Lay(s, _ => Seg(1f, groomed: false), null, 7u);
            RibbonPlan gro = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 7u);
            float2 lo = new float2(-20f, 0f), hi = new float2(20f, 300f);
            double natN = SurfaceArea(nat, TrailRibbonRules.SurfaceNatural, lo, hi), natG = SurfaceArea(nat, TrailRibbonRules.SurfaceGroomed, lo, hi);
            double groG = SurfaceArea(gro, TrailRibbonRules.SurfaceGroomed, lo, hi), groN = SurfaceArea(gro, TrailRibbonRules.SurfaceNatural, lo, hi);
            Check(natN > 7000 && natG == 0 && groG > 7000 && groN == 0, "TB-X1a",
                $"a natural trail lays natural snow only ({natN:F0} m2 natural, {natG:F0} corduroy), a groomed one corduroy only ({groG:F0} / {groN:F0})");
            Check(TrailRibbonRules.SurfaceOf(Seg(1f, groomed: false)) == TrailRibbonRules.SurfaceNatural &&
                  TrailRibbonRules.SurfaceOf(Seg(1f, groomed: false, wear: 0.6f)) == TrailRibbonRules.SurfacePacked &&
                  TrailRibbonRules.SurfaceOf(Seg(1f, wear: 0.3f)) == TrailRibbonRules.SurfaceGroomed &&
                  TrailRibbonRules.SurfaceOf(Seg(1f, icy: true)) == TrailRibbonRules.SurfaceIcy &&
                  TrailRibbonRules.SurfaceOf(Seg(0.05f)) == TrailRibbonRules.Hole &&
                  TrailRibbonRules.BaseOf(Seg(1f, groomed: false, wear: 1f)) == TrailRibbonRules.SurfaceNatural &&
                  TrailRibbonRules.BaseOf(Seg(1f, icy: true)) == TrailRibbonRules.SurfaceGroomed &&
                  TrailRibbonRules.JoinRank(Seg(1f)) > TrailRibbonRules.JoinRank(Seg(1f, groomed: false)), "TB-X1b",
                "SurfaceOf: bare, icy, chop from half worn, else the base; BaseOf: the base under chop and ice; groomed outranks natural at a join");
            // the model's base: a groomed trail shows corduroy only where the groomer has been; a natural trail never; no table: the default
            TrailSnowModel g = SnowLine(200f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            TrailSnowModel n = SnowLine(200f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            bool before = !TrailRibbonRules.SegmentOf(g, 0).Groomed;
            g.GroomFrame[0] = 5;
            n.GroomFrame[0] = 5;
            g.Wear[1] = 475f;
            Check(before && TrailRibbonRules.SegmentOf(g, 0).Groomed && !TrailRibbonRules.SegmentOf(n, 0).Groomed &&
                  math.abs(TrailRibbonRules.SegmentOf(g, 1).Wear - 0.5f * TrailRibbonRules.WearShareMax) < 1e-3f &&
                  TrailRibbonRules.SegmentAt(null, 10f, 5f, false).Groomed == false && TrailRibbonRules.SegmentAt(null, 10f, 5f).Groomed &&
                  TrailRibbonRules.WearShare(TrailRibbonRules.WearPatchFromPermille) == 0f && TrailRibbonRules.WearShare(TrailRibbonRules.WearPatchFullPermille) == TrailRibbonRules.WearShareMax && TrailRibbonRules.WearShareMax < 1f,
                "TB-X1c", "the model's base: corduroy after the first groom on a groomed trail only; wear 475 permille = half of WearShareMax chopped (a fully worn trail keeps base patches); no table = the trail kind's default");
        }

        // TB-X2
        private static void R110Wear()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
            float2 lo = new float2(-20f, 30f), hi = new float2(20f, 370f);
            float[] wears = { 0f, 0.25f, 0.5f, 0.75f, 1f };
            string got = "";
            bool near = true, monotone = true, tight = true;
            double last = -1;
            string why = "";
            // over four seeds: the chop patches run WearStretch x longer, so one 400 m trail holds few of them and one seed's noise
            // sits several points off its mean
            uint[] seeds = { 13u, 29u, 41u, 57u };
            foreach (float w in wears)
            {
                double chop = 0.0, all = 0.0;
                RibbonPlan p = null;
                foreach (uint seed in seeds)
                {
                    RibbonPlan q = TrailRibbonRules.Lay(s, _ => Seg(1f, wear: w), null, seed);
                    chop += SurfaceArea(q, TrailRibbonRules.SurfacePacked, lo, hi);
                    all += DrawnArea(q, lo, hi);
                    p = p ?? q;
                }
                double share = chop / math.max(1.0, all);
                got += $" {w:P0}->{share:P0}";
                near &= math.abs(share - w) <= 0.12;
                monotone &= share >= last;
                last = share;
                if (w > 0f && w < 1f)
                    tight &= Watertight(p, out why);
            }
            Console.WriteLine($"INFO  TB-X2 wear share -> chopped area:{got}");
            Check(near, "TB-X2a", $"the chopped area tracks the wear share within 12 points:{got}");
            Check(monotone, "TB-X2b", "more wear, more chop");
            Check(tight, "TB-X2c", $"with chop patches the top is still one sheet ({why})");
        }

        // TB-X3
        private static void R110WearBoundary()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, at => Seg(1f, wear: at < 150f ? 0f : 1f), null, 17u);
            // per column (the middle ones), the first row from the top where the state turns chop
            float lo = float.MaxValue, hi = float.MinValue;
            int cols = 0;
            for (int c = p.Cols / 4; c <= 3 * p.Cols / 4; c++)
            {
                for (int k = 0; k < p.Rows; k++)
                    if (p.State[k * p.Cols + c] >= 1f)
                    {
                        float y = p.Xz[k * p.Cols + c].y;
                        if (y < 100f)
                            continue;   // a stray patch above the step
                        lo = math.min(lo, y);
                        hi = math.max(hi, y);
                        cols++;
                        break;
                    }
            }
            Check(cols > 5 && hi - lo >= 4f && lo > 135f && hi < 165f, "TB-X3",
                $"a wear step at 150 m is a wavy line: its first chop row runs {lo:F0}..{hi:F0} m across the trail ({cols} columns), not straight across");
        }

        // TB-X4
        private static void R110Ice()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan all = TrailRibbonRules.Lay(s, _ => Seg(1f, icy: true), null, 19u);
            float2 lo = new float2(-20f, 30f), hi = new float2(20f, 270f);
            double share = SurfaceArea(all, TrailRibbonRules.SurfaceIcy, lo, hi) / DrawnArea(all, lo, hi);
            Check(share >= 0.75 && share <= 0.97, "TB-X4a", $"an icy trail is mostly ice ({share:P0}), with snow patches left (IcyFullShare {TrailRibbonRules.IcyFullShare})");
            RibbonPlan one = TrailRibbonRules.Lay(s, at => Seg(1f, icy: at >= 140f && at < 160f), null, 19u);
            double inside = SurfaceArea(one, TrailRibbonRules.SurfaceIcy, new float2(-20f, 140f), new float2(20f, 160f));
            double far = SurfaceArea(one, TrailRibbonRules.SurfaceIcy, new float2(-20f, 0f), new float2(20f, 128f)) +
                         SurfaceArea(one, TrailRibbonRules.SurfaceIcy, new float2(-20f, 172f), new float2(20f, 300f));
            Check(inside > 100 && far == 0, "TB-X4b", $"one icy segment: ice in it ({inside:F0} m2), none 12 m past it ({far:F0} m2)");
            // both borders of the icy stretch are wavy: per middle column the lowest and highest icy row
            float loMin = float.MaxValue, loMax = float.MinValue, hiMin = float.MaxValue, hiMax = float.MinValue;
            for (int c = one.Cols / 4; c <= 3 * one.Cols / 4; c++)
            {
                float first = float.NaN, last = float.NaN;
                for (int k = 0; k < one.Rows; k++)
                    if (one.State[k * one.Cols + c] >= 2f)
                    {
                        float y = one.Xz[k * one.Cols + c].y;
                        if (float.IsNaN(first)) first = y;
                        last = y;
                    }
                if (float.IsNaN(first))
                    continue;
                loMin = math.min(loMin, first); loMax = math.max(loMax, first);
                hiMin = math.min(hiMin, last); hiMax = math.max(hiMax, last);
            }
            Console.WriteLine($"INFO  TB-X4 icy stretch 140-160 m: lower border {loMin:F0}..{loMax:F0} m, upper border {hiMin:F0}..{hiMax:F0} m across the trail");
            Check(loMax - loMin >= 3f && hiMax - hiMin >= 3f, "TB-X4c", "both borders of an icy stretch are wavy, not straight across");
        }

        // TB-X5
        private static void R110StateValue()
        {
            float snap = TrailRibbonRules.StateSnap;
            float iceV = TrailRibbonRules.StateValue(0.0001f, 0.5f), chop = TrailRibbonRules.StateValue(-0.2f, 0.0001f);
            float chopHi = TrailRibbonRules.StateValue(-0.2f, 1.5f), baseV = TrailRibbonRules.StateValue(-0.2f, -0.0001f);
            Check(iceV >= 2f + snap && chop >= 1f + snap && chop < 2f && chopHi <= 2f - snap && baseV <= 1f - snap, "TB-X5",
                $"ice 2+, chop 1..2, base under 1, never within {snap} of a threshold ({iceV}, {chop}, {chopHi}, {baseV})");
        }

        // TB-X6
        private static void R110Joins()
        {
            TrailShape a = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);   // walls at x = +-15
            TrailShape b = TrailRules.Line(new float2(200f, 150f), new float2(20f, 150f), 20f);   // ends 5 m off a's wall
            TrailShape far = TrailRules.Line(new float2(200f, 150f), new float2(32f, 150f), 20f);   // ends 17 m off
            TrailShape side = TrailRules.Line(new float2(40f, 0f), new float2(40f, 300f), 20f);   // runs alongside
            bool jb = TrailRibbonRules.JoinOf(b, 1, a, out float ext, out float nAt);
            bool jf = TrailRibbonRules.JoinOf(far, 1, a, out _, out _);
            bool js0 = TrailRibbonRules.JoinOf(side, 0, a, out _, out _), js1 = TrailRibbonRules.JoinOf(side, 1, a, out _, out _);
            bool jstart = TrailRibbonRules.JoinOf(b, 0, a, out _, out _);
            Check(jb && ext >= 7.5f && ext <= 8.5f && math.abs(nAt - 150f) < 1f, "TB-X6a",
                $"an end 5 m off a neighbor's wall joins: laid {ext:F1} m on (to {TrailRibbonRules.JoinOverlapM} m inside the wall), landing at {nAt:F0} m on the neighbor");
            Check(!jf && !js0 && !js1 && !jstart, "TB-X6b", "an end 17 m off, a trail alongside and the far end do not join");

            var unjoined = TrailRibbonRules.Lay(b, _ => Seg(1f), null, 23u);
            float aTop = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(29u);
            RibbonEnd yield = TrailRibbonRules.JoinEnd(b, 1, a, ext, true, false, aTop);
            RibbonEnd win = TrailRibbonRules.JoinEnd(b, 1, a, ext, false, true, aTop);
            // the neighbor as a line in the end's frame: on a straight neighbor the frame's depth into the corridor is the exact one
            float frameErr = 0f;
            for (float x = -10f; x <= 12f; x += 1f)
                for (float o = -10f; o <= 10f; o += 2.5f)
                {
                    float2 q = new float2(20f - x, 150f + o);   // b runs -x: past its end is -x in the plan, its right is +z
                    float exact = 0.5f * 30f - TrailRules.DistanceToSpine(a, q, out _, out _);
                    float framed = yield.NeighborHalfM - math.abs(yield.NeighborS0 + yield.NeighborPerX * x + yield.NeighborPerOff * o);
                    frameErr = math.max(frameErr, math.abs(framed - exact));
                }
            Check(frameErr < 0.01f && yield.NeighborHalfM == 15f, "TB-X6i",
                $"the joined end's neighbor line matches the neighbor's corridor ({frameErr:F4} m off; half width {yield.NeighborHalfM})");
            RibbonPlan py = TrailRibbonRules.Lay(b, _ => Seg(1f, groomed: false), null, 23u, true, default(SlideLook), default(RibbonEnd), yield);
            RibbonPlan pw = TrailRibbonRules.Lay(b, _ => Seg(1f), null, 23u, true, default(SlideLook), default(RibbonEnd), win);
            Check(math.abs(py.ExtendEndM - ext) < 1e-4f && py.ExtendStartM == 0f && unjoined.ExtendEndM == 0f, "TB-X6c",
                $"the joined end is laid {py.ExtendEndM:F1} m longer, the other end and an unjoined trail not");
            // the strip from 3 m inside a's wall to 7 m past it, across b's middle: fully drawn when joined, frayed and short when not
            float2 lo = new float2(12.5f, 143f), hi = new float2(27f, 157f);
            double box = (hi.x - lo.x) * (hi.y - lo.y);
            double joinedShare = DrawnArea(py, lo, hi) / box, unjoinedShare = DrawnArea(unjoined, lo, hi) / box;
            Check(joinedShare >= 0.93, "TB-X6d", $"no gap: the joined end covers {joinedShare:P0} of the strip from inside the neighbor's wall to 12 m out");
            Check(unjoinedShare < 0.6, "TB-X6e", $"unjoined the same strip is the frayed end ({unjoinedShare:P0})");
            // the lift in the neighbor's corridor: a yielding end sinks under it, a winning one rises over it
            float yMax = 0f, wMin = float.MaxValue;
            for (int i = 0; i < py.GridVertices; i++)
            {
                float2 q = py.Xz[i];
                if (q.x <= 12f && math.abs(q.y - 150f) < 7f && py.Field[i] > 0f)
                    yMax = math.max(yMax, py.Lift[i]);
                if (q.x <= 13.5f && math.abs(q.y - 150f) < 7f && pw.Field[i] > 0f)
                    wMin = math.min(wMin, pw.Lift[i]);
            }
            Check(yMax <= TrailRibbonRules.JoinYieldLiftM + 1e-3f, "TB-X6f",
                $"a natural end yields: in the groomed neighbor's corridor its top stays at {yMax:F3} m, under the neighbor's edge ({TrailRibbonRules.EdgeLiftM} m)");
            Check(wMin >= yield.NeighborTopM + TrailRibbonRules.JoinWinM - 1e-3f, "TB-X6g",
                $"a groomed end wins: over the neighbor its top is at least {wMin:F3} m (the neighbor's highest top {yield.NeighborTopM:F3} m)");
            bool tightY = Watertight(py, out string why), tightW = Watertight(pw, out string why2);
            Check(tightY && tightW, "TB-X6h", $"joined ends are one sheet ({why}; {why2})");

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                RibbonPlan pa = TrailRibbonRules.Lay(a, _ => Seg(1f), null, 29u);
                JoinPng(Path.Combine(dir, "r110-join-plan.png"), new[] { pa, py }, new float2(-25f, 115f), new float2(60f, 185f));
                JoinPng(Path.Combine(dir, "r110-unjoined-plan.png"), new[] { pa, unjoined }, new float2(-25f, 115f), new float2(60f, 185f));
                Console.WriteLine("INFO  TB-X6 join previews written: r110-join-plan.png (joined, natural into groomed), r110-unjoined-plan.png (before)");
            }
        }

        /// <summary>Several plans in one plan image, later plans over earlier ones (the colors of PlanPng).</summary>
        private static void JoinPng(string path, RibbonPlan[] plans, float2 lo, float2 hi)
        {
            const float pxPerM = 6f;
            const int pad = 4;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = 92; img[i + 1] = 74; img[i + 2] = 58; img[i + 3] = 255;
            }
            byte[][] cols = { new byte[] { 236, 240, 246 }, new byte[] { 200, 204, 210 }, new byte[] { 120, 140, 170 }, new byte[] { 176, 164, 148 },
                              new byte[] { 222, 236, 216 } };
            foreach (RibbonPlan p in plans)
                RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
                {
                    int o = (y * w + x) * 4;
                    img[o] = cols[s][0]; img[o + 1] = cols[s][1]; img[o + 2] = cols[s][2];
                });
            PngTopDown(path, img, w, h);
        }

        // TB-X7
        private static void R110Textures()
        {
            const int n = 256, nn = TrailRibbonRules.NaturalTextureSize;
            float3 snow = TrailRibbonRules.SnowLinear;
            float3 mc = TrailRibbonRules.MeanLinear(TrailRibbonRules.CorduroyAlbedo(n));
            float3 mn = TrailRibbonRules.MeanLinear(TrailRibbonRules.NaturalAlbedo(nn));
            float3 mp = TrailRibbonRules.MeanLinear(TrailRibbonRules.PackedAlbedo(nn));
            float3 mi = TrailRibbonRules.MeanLinear(TrailRibbonRules.IcyAlbedo(n));
            bool Near3(float3 x, float3 want) => math.all(math.abs(x / want - 1f) <= 0.02f);
            Console.WriteLine($"INFO  TB-X7 mean linear: corduroy {mc}, natural {mn}, chop {mp}, ice {mi} (snow {snow}, ice {TrailRibbonRules.IceLinear})");
            Check(Near3(mc, TrailRibbonRules.GroomedLinear) && Near3(mn, snow) && Near3(mp, snow * TrailRibbonRules.ChopShade), "TB-X7a",
                "natural and chop average the vanilla-matched SnowLinear in linear light (within 2 %; chop x ChopShade), the corduroy the brighter GroomedLinear (r124, r144)");
            float r = snow.x / snow.z, g = snow.y / snow.z;
            Check(Near3(mi, TrailRibbonRules.IceLinear) && r > 0.72f && r < 0.78f && g > 0.84f && g < 0.9f, "TB-X7b",
                $"the ice averages IceLinear; the snow's linear ratio {r:F3}:{g:F3}:1 (about 0.88:0.94:1 in sRGB, the vanilla snow measured in the 12-11 shots)");
            float3 t = TrailRibbonRules.TintFor(new float3(0.5f, 0.8f, 0.001f), new float3(0.6f, 0.4f, 0.8f));
            Check(math.abs(t.x - 1.2f) < 1e-4f && math.abs(t.y - 0.5f) < 1e-4f && t.z == 1.6f &&
                  math.abs(TrailRibbonRules.SrgbToLinear(TrailRibbonRules.LinearToSrgb(0.6f)) - 0.6f) < 1e-5f, "TB-X7c",
                "TintFor = target / mean per channel, clamped (a near-black texture is not stretched); sRGB round trip");
            // the natural height: no repeat inside its tile, no direction; it wraps at the tile
            float Corr(Func<float, float, float> f, float du, float dv)
            {
                double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
                int k = 0;
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float u = (x + 0.37f) / 64f, v = (y + 0.71f) / 64f;
                        double ha = f(u, v), hb = f(u + du, v + dv);
                        sa += ha; sb += hb; saa += ha * ha; sbb += hb * hb; sab += ha * hb;
                        k++;
                    }
                double cov = sab / k - sa / k * sb / k, va = saa / k - sa * sa / k / k, vb = sbb / k - sb * sb / k / k;
                return (float)(cov / math.sqrt(math.max(1e-20, va * vb)));
            }
            float worst = 0f;
            foreach (float2 d in new[] { new float2(0.5f, 0f), new float2(0f, 0.5f), new float2(1f / 3f, 0f), new float2(0.25f, 0.25f), new float2(0.2f, 0f) })
                worst = math.max(worst, Corr(TrailRibbonRules.NaturalHeight, d.x, d.y));
            float wrap = Corr(TrailRibbonRules.NaturalHeight, 1f, 0f);
            double gu = 0, gv = 0;
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                {
                    float u = x / 128f, v = y / 128f, e = 1f / 512f;
                    gu += math.abs(TrailRibbonRules.NaturalHeight(u + e, v) - TrailRibbonRules.NaturalHeight(u, v));
                    gv += math.abs(TrailRibbonRules.NaturalHeight(u, v + e) - TrailRibbonRules.NaturalHeight(u, v));
                }
            float aniso = (float)(gu / gv);
            Check(worst < 0.4f && wrap > 0.999f && aniso > 0.8f && aniso < 1.25f, "TB-X7d",
                $"natural snow: no repeat inside its {TrailRibbonRules.TileM / TrailRibbonRules.NaturalTileScale:F1} m tile (worst correlation at a part-tile shift {worst:F2}), wraps at the tile ({wrap:F3}), no direction (across / along slope {aniso:F2})");
            float chopWorst = 0f;
            foreach (float2 d in new[] { new float2(0.5f, 0f), new float2(0f, 0.5f), new float2(0.25f, 0f), new float2(0f, 0.25f), new float2(0.125f, 0.125f) })
                chopWorst = math.max(chopWorst, Corr(TrailRibbonRules.ChopHeight, d.x, d.y));
            byte[] natN = TrailRibbonRules.NaturalNormal(nn), chopN = TrailRibbonRules.PackedNormal(nn), icyN = TrailRibbonRules.IcyNormal(n);
            Check(chopWorst < 0.4f && NormalsValid(natN) && NormalsValid(chopN) && NormalsValid(icyN) && SeamlessRel(natN, nn) && SeamlessRel(icyN, n),
                "TB-X7e", $"the chop is no lattice (worst correlation at a half / quarter tile shift {chopWorst:F2}); the new normal maps are valid and wrap");
            Check(TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceIcy) == 0.85f && TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceNatural) > 0f &&
                  TrailRibbonRules.TileScale(TrailRibbonRules.SurfaceNatural) == TrailRibbonRules.NaturalTileScale &&
                  TrailRibbonRules.TileScale(TrailRibbonRules.SurfaceGroomed) == 1f && TrailRibbonRules.TextureSizeOf(TrailRibbonRules.SurfaceNatural, 256) == nn &&
                  TrailRibbonRules.TextureSizeOf(TrailRibbonRules.SurfaceIcy, 256) == 256, "TB-X7f",
                "ice smoothness 0.85; natural tiles at NaturalTileScale on its own texture size, the rest as before");

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                Png(Path.Combine(dir, "r110-natural-albedo.png"), TrailRibbonRules.NaturalAlbedo(nn), nn, nn);
                Png(Path.Combine(dir, "r110-natural-normal.png"), natN, nn, nn);
                Png(Path.Combine(dir, "r110-chop-normal.png"), chopN, nn, nn);
                Png(Path.Combine(dir, "r110-icy-albedo.png"), TrailRibbonRules.IcyAlbedo(n), n, n);
                Png(Path.Combine(dir, "r110-icy-normal.png"), icyN, n, n);
                Png(Path.Combine(dir, "r110-corduroy-albedo.png"), TrailRibbonRules.CorduroyAlbedo(n), n, n);
                // lit renders: a natural trail, a groomed one worn 50 % with an icy stretch, both far (the long view)
                TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 160f), 30f);
                RibbonPlan nat = TrailRibbonRules.Lay(s, _ => Seg(1f, groomed: false), null, 31u);
                RibbonPlan worn = TrailRibbonRules.Lay(s, at => Seg(1f, icy: at > 100f && at < 120f, wear: 0.5f), null, 31u);
                RibbonPlan step = TrailRibbonRules.Lay(s, at => Seg(1f, wear: at < 80f ? 0.1f : 0.9f), null, 31u);
                LitPng(Path.Combine(dir, "r110-natural-lit.png"), nat, 8f, 1);
                LitPng(Path.Combine(dir, "r110-natural-far.png"), nat, 8f, 8);
                LitPng(Path.Combine(dir, "r110-worn-icy-lit.png"), worn, 8f, 1);
                LitPng(Path.Combine(dir, "r110-worn-icy-far.png"), worn, 8f, 8);
                PlanPng(Path.Combine(dir, "r110-worn-icy-plan.png"), worn, 4f);
                PlanPng(Path.Combine(dir, "r110-wear-step-plan.png"), step, 4f);
                Console.WriteLine("INFO  TB-X7 r110 texture and lit previews written");
            }
        }

        // TB-X8
        private static void R110DrawKey()
        {
            TrailSnowModel m = SnowLine(200f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            for (int i = 0; i < m.Count; i++)
            {
                m.GroomFrame[i] = 3;
                m.Made[i] = 0.8f;   // snow on it: a bare segment draws nothing, whatever its base
            }
            int k0 = TrailRibbonRules.DrawKey(m);
            m.Wear[4] = 160f;   // under one wear step
            int k1 = TrailRibbonRules.DrawKey(m);
            m.Wear[4] = 700f;
            int k2 = TrailRibbonRules.DrawKey(m);
            m.GroomFrame[5] = 0;
            int k3 = TrailRibbonRules.DrawKey(m);
            Check(k0 == k1 && k1 != k2 && k2 != k3, "TB-X8", "the draw key moves with a wear step and the base, not with every permille");
        }

        // TB-X9
        private static void R110Quantiles()
        {
            float[] q = TrailRibbonRules.PatchQuantiles();
            float worst = 0f;
            for (int m = 0; m <= TrailRibbonRules.PatchQuantileSteps; m++)
                worst = math.max(worst, math.abs(q[m] - TrailRibbonRules.PatchQuantile(m)));
            if (!(worst <= 1e-6f))
            {
                var sb = new System.Text.StringBuilder();
                for (int m = 0; m < q.Length; m++)
                    sb.Append("                case ").Append(m).Append(": return ").Append(q[m].ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("f;\n");
                Console.WriteLine("INFO  TB-X9 computed quantiles:\n" + sb);
            }
            Check(worst <= 1e-6f, "TB-X9", $"the baked thin-snow quantiles (PatchQuantile, Burst-safe) equal the computed ones ({worst:G3} off)");
        }

        // TB-X10
        private static void R110Dissolve()
        {
            // the clock: closed, the share falls to 0 in DissolveGameHours and grows back as long; steps of 1 / ShowSteps
            float sh = 1f;
            int steps = 0, lastKey = TrailRibbonRules.ShowKey(sh);
            for (int i = 0; i < 100; i++)
            {
                sh = TrailRibbonRules.NextShow(sh, false, TrailRibbonRules.DissolveGameHours / 50f);
                int key = TrailRibbonRules.ShowKey(sh);
                if (key != lastKey) steps++;
                Check(lastKey - key <= 1, "TB-X10a", $"one step at a time ({lastKey} -> {key})");
                lastKey = key;
            }
            float back = TrailRibbonRules.NextShow(0f, true, 0.5f * TrailRibbonRules.DissolveGameHours);
            Check(sh == 0f && steps == TrailRibbonRules.ShowSteps && TrailRibbonRules.ShowKey(1e-4f) == 1 && TrailRibbonRules.ShowKey(1f) == TrailRibbonRules.ShowSteps &&
                  math.abs(back - 0.5f) < 1e-5f && TrailRibbonRules.NextShow(0.5f, false, -3f) == 0.5f, "TB-X10a",
                $"closed for lack of snow: gone after {TrailRibbonRules.DissolveGameHours} game hours in {steps} steps; reopened, half back after half that; a share above 0 still draws");
            // the ribbon: the drawn share follows the shown share, through the thin-snow patches; each step changes little
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            float2 lo = new float2(-20f, 20f), hi = new float2(20f, 280f);
            double full = DrawnArea(TrailRibbonRules.Lay(s, _ => Seg(1f), null, 37u), lo, hi);
            string got = "";
            bool near = true, small = true;
            double last = full;
            for (int k = TrailRibbonRules.ShowSteps; k >= 0; k--)
            {
                float show = k / (float)TrailRibbonRules.ShowSteps;
                RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 37u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), show);
                double share = DrawnArea(p, lo, hi) / full;
                got += $" {show:F1}->{share:P0}";
                near &= math.abs(share - show) <= 0.12;
                small &= math.abs(last / full - share) <= 0.2;
                last = share * full;
            }
            Console.WriteLine($"INFO  TB-X10 shown share -> drawn area:{got}");
            Check(near, "TB-X10b", $"the drawn area follows the shown share within 12 points:{got}");
            Check(small, "TB-X10c", "no pop: one step changes at most a fifth of the trail's area");
            // the skiers: 0 where the ribbon is gone; on a dissolving ribbon they stand on the patches (the same LiftAt)
            float2 ends = new float2(15f, 15f);
            RibbonFrame gone = TrailRibbonRules.FrameOf(300f, ends.x, ends.y, 37u, default, default, 0f);
            Check(SkierRibbonRules.MeshLift(1f, 15f, 0f, 150f, gone, 13) == 0f && SkierRibbonRules.SurfaceLift(1f, 15f, 3f, 80f, gone) == 0f, "TB-X10d",
                "a dissolved ribbon: the skier stands on the terrain");
            const float half = 0.4f;
            RibbonPlan ph = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 37u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), half);
            RibbonFrame fh = TrailRibbonRules.FrameOf(300f, ends.x, ends.y, 37u, default, default, half);
            float worstFloat = 0f, worstSink = 0f, sum = 0f;
            int n = 0;
            for (float at = 20f; at < 280f; at += 1.5f)
                for (float off = -12f; off <= 12f; off += 0.5f)
                {
                    float plan = PlanLift(ph, at, off, out bool whole, out float hw);
                    float mine = SkierRibbonRules.MeshLift(1f, hw, off, at, fh, ph.Cols);
                    float d = mine - (whole ? plan : 0f);
                    if (!whole && mine > 0f && mine < TrailRibbonRules.EdgeLiftM + 0.02f)
                        continue;   // a clipped cell: the patch edge, the skier at the edge lift or fading
                    worstFloat = math.max(worstFloat, d);
                    worstSink = math.min(worstSink, d);
                    sum += math.abs(d);
                    n++;
                }
            float mean = sum / math.max(1, n);
            Console.WriteLine($"INFO  TB-X10 skier on a ribbon at {half:P0} shown: mean |d| {mean:0.000} m, worst float {worstFloat:0.000} m, worst sink {worstSink:0.000} m over {n} points");
            Check(mean <= 0.03f, "TB-X10e", $"on a dissolving ribbon the skier stands on the drawn patches (mean {mean:0.000} m off)");

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                // a spring thaw on a partly open trail: the bottom third thin (patchy), a bare stretch; closed, the whole ribbon dissolves
                TrailShape t = TrailRules.Line(float2.zero, new float2(0f, 240f), 30f);
                Func<float, RibbonSegment> thaw = at => Seg(at < 60f ? 0.18f : at < 80f ? 0.05f : at < 120f ? 0.3f : 0.9f);
                var plans = new RibbonPlan[4];
                float[] shows = { 1f, 0.7f, 0.4f, 0.1f };
                for (int i = 0; i < 4; i++)
                    plans[i] = TrailRibbonRules.Lay(t, thaw, null, 41u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), shows[i]);
                for (int i = 0; i < 4; i++)
                    PlanPng(Path.Combine(dir, $"r110b-dissolve-{(int)(shows[i] * 100):D3}.png"), plans[i], 2f);
                LitPng(Path.Combine(dir, "r110b-dissolve-040-lit.png"), plans[2], 4f, 1);
                Console.WriteLine("INFO  TB-X10 dissolve previews written: r110b-dissolve-100/070/040/010.png (a thawing trail closed for lack of snow)");
            }
        }
    }
}
