// The snow look second pass (chop, light pools, settled depth, spring melt, joins, one truth for open trails):
//   TB-Y1a..c  the chop: no crack-like ridges (the steepest 0.5 % of the normal map stays gentle), smooth spots inside the tile, and a
//              fully worn trail keeps base patches (WearShareMax)
//   TB-Y2a..e  the shown share: an open trail is drawn at once (one truth with the ticket gate), a closed trail whose guns
//              or groomer build its base grows back, a closed trail with nothing made dissolves; first sight; the name follows the snow
//   TB-Y3a..e  the legacy shown depth (an unconverted 1.0.x run): identity up to LegacyShowFromM, monotone, under the cap; a trail on an
//              8 m map shows the settled model depth its rules read
//   TB-Y4a..c  the sag raise: SagEdgeCapM on the drawn outline, 0 on the skirts, SagMaxM inside (no raised slab with a hard step)
//   TB-Y5a..f  the melt: the warmth and melt rules, a warm thin trail's edge recedes and frays, the keys move with the melt step
//   TB-Y6a..c  the trail light pool: a softer rim, a darker middle, the same far guard (the range)
//   TB-Y7a..c  joins: a Y join's overlap frays into patches inside the neighbor (no straight seam), a yielding end is unchanged
// With TB_PREVIEW_DIR set, it writes the snow look previews (lit chop near and far, natural lit, the melt edge, the Y join, the light pools),
// "before" beside "after" where the old look can be rebuilt from the rules (the join without its fray, the authored light).

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal struct HighGround : TrailRibbonRules.ITerrainHeight
    {
        public float H;
        public float Height(float2 xz) => H;
    }

    internal static partial class Program
    {
        private static void ChopMeltTests()
        {
            R118Chop();
            R118Show();
            R118Settle();
            R118Sag();
            R118Melt();
            R118Lights();
            R118Join();
            R118Previews();
        }

        /// <summary>Per normal-map pixel, the surface's tilt (tan of the angle off the vertical).</summary>
        private static float[] Tilts(byte[] normal)
        {
            var t = new float[normal.Length / 4];
            for (int i = 0; i < t.Length; i++)
            {
                float nx = normal[4 * i] / 255f * 2f - 1f, ny = normal[4 * i + 1] / 255f * 2f - 1f, nz = normal[4 * i + 2] / 255f * 2f - 1f;
                t[i] = math.sqrt(nx * nx + ny * ny) / math.max(0.05f, nz);
            }
            Array.Sort(t);
            return t;
        }

        // TB-Y1
        private static void R118Chop()
        {
            int nn = TrailRibbonRules.NaturalTextureSize;
            float[] tilt = Tilts(TrailRibbonRules.PackedNormal(nn));
            float p995 = tilt[(int)(tilt.Length * 0.995)], p50 = tilt[tilt.Length / 2];
            int flat = 0;
            foreach (float t in tilt)
                if (t < 0.04f)
                    flat++;
            float flatShare = flat / (float)tilt.Length;
            Console.WriteLine($"INFO  TB-Y1 chop normal: tilt median {p50:F3}, 99.5 % {p995:F3}, flat (under 0.04) {flatShare:P0}");
            Check(p995 < 0.25f, "TB-Y1a", $"the chop has no crack-like ridges: the steepest 0.5 % of its normal map tilts under 0.25 ({p995:F3}; the r110 chop's 12 cm grooves at relief 2.2 tilted about 0.5)");
            Check(flatShare >= 0.15f && p50 > 0.02f, "TB-Y1b", $"scraped smooth spots between the heaps ({flatShare:P0} of the tile nearly flat) and still a chop (median tilt {p50:F3})");
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
            float full = TrailRibbonRules.WearShare(1000f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f, wear: full), null, 13u);
            float2 lo = new float2(-20f, 30f), hi = new float2(20f, 370f);
            double all = DrawnArea(p, lo, hi), chop = SurfaceArea(p, TrailRibbonRules.SurfacePacked, lo, hi), cord = SurfaceArea(p, TrailRibbonRules.SurfaceGroomed, lo, hi);
            Check(full == TrailRibbonRules.WearShareMax && chop / all >= 0.78 && cord / all >= 0.06, "TB-Y1c",
                $"a fully worn trail is chop on {chop / all:P0} and keeps its corduroy in patches on {cord / all:P0} (never chop wall to wall)");
        }

        // TB-Y2
        private static void R118Show()
        {
            float hour = 1f;
            Check(TrailRibbonRules.NextShow(0f, true, false, 0.01f) == 1f && TrailRibbonRules.NextShow(0.3f, true, true, 0f) == 1f, "TB-Y2a",
                "an open trail is drawn at once, whatever its shown share was (REPORT D7: open runs over bare ground after a calendar jump)");
            float grown = TrailRibbonRules.NextShow(0f, false, true, hour), grown3 = TrailRibbonRules.NextShow(grown, false, true, 2f * hour);
            Check(math.abs(grown - 1f / TrailRibbonRules.DissolveGameHours) < 1e-5f && grown3 == TrailRibbonRules.BuildShow, "TB-Y2b",
                $"a closed trail whose base is being built grows back ({grown:F3} after an hour, BuildShow {TrailRibbonRules.BuildShow} after {TrailRibbonRules.DissolveGameHours:0} hours) and shows thin patches by depth (TB-L9)");
            float gone = TrailRibbonRules.NextShow(1f, false, false, hour);
            Check(math.abs(gone - (1f - 1f / TrailRibbonRules.DissolveGameHours)) < 1e-5f && TrailRibbonRules.NextShow(gone, false, false, 5f) == 0f, "TB-Y2c",
                "a closed trail with no snow being made dissolves as before");
            Check(TrailRibbonRules.FirstShow(true, false) == 1f && TrailRibbonRules.FirstShow(false, true) == TrailRibbonRules.BuildShow && TrailRibbonRules.FirstShow(false, false) == 0f,
                "TB-Y2d", "first sight takes the target: open 1, building BuildShow, closed with nothing made 0");
            Check(TrailRibbonRules.LabelAlpha(255, 0) == 0 && TrailRibbonRules.LabelAlpha(255, TrailRibbonRules.ShowSteps) == 255 &&
                  TrailRibbonRules.LabelAlpha(200, TrailRibbonRules.ShowSteps / 2) == 100 && TrailRibbonRules.LabelAlpha(255, 99) == 255, "TB-Y2e",
                "a trail's name on the hill fades with its drawn snow and is gone with it (the zoom fade times the shown share)");
            // the D7 sequence: a closed trail at 0 (summer), the groomer's ramp builds (making), then the model opens: drawn at once
            float v = 0f;
            v = TrailRibbonRules.NextShow(v, false, true, 0.5f);
            float building = v;
            v = TrailRibbonRules.NextShow(v, true, true, 0.25f);
            Check(building > 0f && building < 1f && v == 1f, "TB-Y2a", $"the D7 sequence: building {building:F2}, then open and drawn {v:F2} in the same poll");
        }

        // TB-Y3: trails, bowls and the snow report settle in the model (SnowSettle.cs TB-ST*); the display curve is only the shown depth
        // of a 1.0.x run not yet converted (RunSnowRules.LegacyShownDepthM).
        private static void R118Settle()
        {
            bool identity = true;
            foreach (float d in new[] { 0f, 0.03f, 0.3f, RunSnowRules.KeepDepthM, RunSnowRules.SkiableDepthM, 0.99f, RunSnowRules.LegacyShowFromM })
                identity &= RunSnowRules.LegacyShownDepthM(d) == d;
            Check(identity && float.IsNaN(RunSnowRules.LegacyShownDepthM(float.NaN)) && RunSnowRules.LegacyShownDepthM(-1f) == -1f, "TB-Y3a",
                $"an unconverted 1.0.x run shows its map mean as is up to {RunSnowRules.LegacyShowFromM} m (its rules read the map); NaN stays NaN");
            bool mono = true, under = true, slope = true;
            float prev = 0f;
            for (float d = 0f; d <= 8.001f; d += 0.01f)
            {
                float s = RunSnowRules.LegacyShownDepthM(d);
                mono &= s >= prev - 1e-6f;
                under &= s < RunSnowRules.LegacyShowCapM;
                if (d > 0f)
                    slope &= s - prev <= 0.01f * (1f + 1e-3f) + 1e-6f;
                prev = s;
            }
            Check(mono && slope, "TB-Y3b", "the legacy curve: monotone, never steeper than the map depth");
            float full = RunSnowRules.LegacyShownDepthM(RunSnowRules.SnowHeightScaleM);
            Check(under && full > 3.2f && full < 3.5f, "TB-Y3c", $"the legacy curve stays under {RunSnowRules.LegacyShowCapM} m (a full map reads {full:F2} m)");
            // a trail on a saturated snow map: the first read settles it at once, and the depth shown is the depth the rules read
            TrailSnowModel m = SnowLine(200f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            uint frame = 1;
            SnowRun(m, SnowDt, -5f, 500f, Fill(m.Count, 8f), ref frame);
            float eq = RunSnowRules.SettledEquilibriumM(8f);
            Check(math.abs(m.MeanDepthM - eq) < 0.02f && math.abs(m.Depth(0) - m.MeanDepthM) < 1e-3f && m.State == RunSnowState.Open, "TB-Y3d",
                $"a trail on an 8 m map shows {m.MeanDepthM:F2} m ({m.MeanDepthM / 0.0254f:F0} in, was 315 in) and its rules read the same {m.Depth(0):F2} m; open");
            for (int i = 0; i < m.Count; i++)
                m.Made[i] = 2.5f;
            TrailSnowRules.Measure(m, false);
            Check(math.abs(m.MeanDepthM - 2.5f) < 1e-3f, "TB-Y3e", $"a made pack shows as it is ({m.MeanDepthM:F2} m): it is laid dense and does not settle");
        }

        // TB-Y4
        private static void R118Sag()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 120f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 41u);
            bool outline = true, skirts = true;
            for (int i = p.OutlineStart; i < p.OutlineStart + p.OutlinePoints; i++)
                outline &= math.abs(p.SagCap[i] - TrailRibbonRules.SagEdgeCapM) < 1e-5f;
            for (int i = p.SkirtStart; i < p.Xz.Length; i++)
                skirts &= p.SagCap[i] == 0f;
            float deep = 0f;
            for (int i = 0; i < p.GridVertices; i++)
                if (p.Field[i] > TrailRibbonRules.SagFeatherM + 0.5f)
                    deep = math.max(deep, p.SagCap[i]);
            Check(p.SagCap.Length == p.Xz.Length && outline && skirts && deep == TrailRibbonRules.SagMaxM, "TB-Y4a",
                $"the raise cap: {TrailRibbonRules.SagEdgeCapM} m on the drawn outline, 0 on the skirts, {TrailRibbonRules.SagMaxM} m from {TrailRibbonRules.SagFeatherM} m inside");
            // a bulge everywhere (the ground 2 m over the ribbon): every vertex wants the most; the outline stays at its cap
            var y = new float[p.Xz.Length];
            for (int i = 0; i < y.Length; i++)
                y[i] = p.Lift[i];
            var ground = new HighGround { H = 2f };
            float[] raise = TrailRibbonRules.SagRaise(p, TrailRibbonRules.TopTriangles(p), y, ref ground);
            float edge = 0f, most = 0f;
            for (int i = p.OutlineStart; i < p.OutlineStart + p.OutlinePoints; i++)
                edge = math.max(edge, raise[i]);
            for (int i = 0; i < raise.Length; i++)
                most = math.max(most, raise[i]);
            Check(edge <= TrailRibbonRules.SagEdgeCapM + 1e-5f && most == TrailRibbonRules.SagMaxM, "TB-Y4b",
                $"under a bulge the outline rises at most {edge:F2} m (its skirt still runs into the ground, no slab), the middle {most:F2} m");
            bool rising = true;
            for (float f = 0f; f < 4f; f += 0.1f)
                rising &= TrailRibbonRules.SagCapAt(f + 0.1f) >= TrailRibbonRules.SagCapAt(f);
            Check(rising && TrailRibbonRules.SagCapAt(0f) == TrailRibbonRules.SagEdgeCapM && TrailRibbonRules.SagCapAt(-1f) == TrailRibbonRules.SagEdgeCapM &&
                  TrailRibbonRules.SagEdgeCapM < TrailRibbonRules.SkirtDepthM, "TB-Y4c", "the cap rises smoothly inward and stays under the skirt's depth at the edge");
        }

        // TB-Y5
        private static void R118Melt()
        {
            float thinShare = (TrailSnowRules.MeltDeepM - 1f) / (TrailSnowRules.MeltDeepM - TrailSnowRules.MeltThinM);
            Check(TrailSnowRules.MeltOf(0f, 0.3f) == 0f && TrailSnowRules.MeltOf(5f, TrailSnowRules.MeltDeepM) == TrailSnowRules.MeltEdgeFloor &&
                  TrailSnowRules.MeltOf(TrailSnowRules.MeltWarmFullC, TrailSnowRules.MeltThinM) == 1f &&
                  math.abs(TrailSnowRules.MeltOf(1.5f, 1.0f) - 1.5f / TrailSnowRules.MeltWarmFullC * math.max(thinShare, TrailSnowRules.MeltEdgeFloor)) < 1e-4f && TrailSnowRules.MeltOf(float.NaN, 0.2f) == 0f, "TB-Y5a",
                "the melt: none in the cold, MeltEdgeFloor on a deep base in a thaw (r144), full on a thin pack, warm share x thin share between");
            float w0 = TrailSnowRules.NextWarmth(float.NaN, 6f, 0f), w1 = TrailSnowRules.NextWarmth(0f, 6f, TrailSnowRules.WarmthTauHours),
                  w2 = TrailSnowRules.NextWarmth(3f, -4f, 0f), w3 = TrailSnowRules.NextWarmth(3f, -4f, 1f);
            Check(w0 == 6f && math.abs(w1 - 6f * (1f - math.exp(-1f))) < 1e-4f && w2 == 3f && w3 < 3f && w3 > 2.5f, "TB-Y5b",
                $"the warmth: a load takes the air at once ({w0}), then it follows over {TrailSnowRules.WarmthTauHours} h ({w1:F2} after one); a night frost takes it down slowly ({w3:F2})");
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan cold = TrailRibbonRules.Lay(s, _ => Seg(0.6f), null, 51u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, 0f);
            RibbonPlan warm = TrailRibbonRules.Lay(s, _ => Seg(0.6f), null, 51u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, 1f);
            float2 lo = new float2(-20f, 20f), hi = new float2(20f, 280f);
            double ac = DrawnArea(cold, lo, hi), aw = DrawnArea(warm, lo, hi);
            Check(aw < 0.9 * ac && aw > 0.55 * ac && warm.OutlineSegments > cold.OutlineSegments, "TB-Y5c",
                $"a melting trail's edge recedes and frays: drawn {aw / ac:P0} of the cold trail's area, {warm.OutlineSegments} outline segments (cold {cold.OutlineSegments})");
            bool tight = Watertight(warm, out string why);
            Check(tight, "TB-Y5d", $"the melting ribbon is still one sheet ({why})");
            TrailSnowModel m = SnowLine(200f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            for (int i = 0; i < m.Count; i++)
                m.Natural[i] = 0.5f;
            TrailSnowRules.Measure(m, false);
            m.Warmth = 0f;
            int look0 = TrailSnowRules.LookKey(m), draw0 = TrailRibbonRules.DrawKey(m);
            m.Warmth = 4f;
            int look1 = TrailSnowRules.LookKey(m), draw1 = TrailRibbonRules.DrawKey(m);
            Check(TrailSnowRules.MeltStep(m) == TrailSnowRules.MeltSteps && look0 != look1 && draw0 != draw1 && TrailSnowRules.MeltStepped(null) == 0f, "TB-Y5e",
                "the snow look key and the ribbon's draw key move with the melt step (the ribbon rebuilds; the skiers' table follows the look version)");
            RibbonFrame f0 = TrailRibbonRules.FrameOf(300f, 15f, 15f, 51u, default, default, 1f, 0f), f1 = TrailRibbonRules.FrameOf(300f, 15f, 15f, 51u, default, default, 1f, 1f);
            TrailRibbonRules.LiftAt(f0, 0.2f, 1f, 15f, 13f, 150f, -1e6f, out float shape0, out _);
            TrailRibbonRules.LiftAt(f1, 0.2f, 1f, 15f, 13f, 150f, -1e6f, out float shape1, out _);
            Check(f1.Melt == 1f && shape1 < shape0 - TrailRibbonRules.MeltInsetM + 1e-3f, "TB-Y5f",
                $"the skiers read the same melt (LiftAt through the frame): 2 m inside the wall the drawn field falls from {shape0:F2} to {shape1:F2} m");
        }

        // TB-Y6
        private static void R118Lights()
        {
            TrailLightSpot a = TrailLightRules.Authored, s = TrailLightRules.Soft;
            float ra = TrailLightRules.RimSharpness(a, TrailLightRules.MountStandardM), rs = TrailLightRules.RimSharpness(s, TrailLightRules.MountStandardM);
            Console.WriteLine($"INFO  TB-Y6 rim sharpness (steepest fall per m over the peak): authored {ra:F3}, soft {rs:F3}");
            Check(rs < 0.75f * ra, "TB-Y6a", $"the soft pool's rim falls at most 3/4 as fast as the authored one ({rs:F3} vs {ra:F3} of its peak a meter)");
            float pa = 0f, ps = 0f, pfA = 0f, pfS = 0f, behindS = 0f, farA = 0f, farS = 0f, allA = 0f, allS = 0f;
            const float wall = 1.5f, width = 30f;   // a mast EdgeOutsideM outside the near wall of a 30 m trail, aimed across it
            for (float f = -10f; f <= 45f; f += 0.5f)
                for (float x = -40f; x <= 40f; x += 0.5f)
                {
                    float ea = TrailLightRules.GroundLux(a, TrailLightRules.MountStandardM, f, x), es = TrailLightRules.GroundLux(s, TrailLightRules.MountStandardM, f, x);
                    if (ea > pa)
                    {
                        pa = ea;
                        pfA = f;
                    }
                    if (es > ps)
                    {
                        ps = es;
                        pfS = f;
                    }
                    allA += ea;
                    allS += es;
                    if (f < 0f)
                        behindS += es;
                    if (f > wall + width)
                    {
                        farA += ea;
                        farS += es;
                    }
                }
            Check(ps <= 0.6f * pa && pfS >= pfA + 3f, "TB-Y6b",
                $"the middle of the pool stays under white, out in the trail: peak {ps:F1} lux {pfS:0.#} m from the mast (authored {pa:F1} lux at {pfA:0.#} m)");
            Check(behindS == 0f && farS / allS <= farA / allA + 0.02f, "TB-Y6c",
                $"no light behind the mast (the trees behind it), and no more past the far wall of a {width:0} m trail than before ({farS / allS:P1} vs {farA / allA:P1}: the range is the guard)");
        }

        // TB-Y7
        private static void R118Join()
        {
            JoinY(out RibbonPlan pa, out RibbonPlan frayed, out RibbonPlan straight, out RibbonEnd end, out TrailShape c);
            // inside the neighbor's corridor, from 2 m in: the joiner's drawn share there falls into patches; outside it nothing changes
            float2 inLo = new float2(-13f, 100f), inHi = new float2(-4f, 170f);
            double fIn = DrawnArea(frayed, inLo, inHi), sIn = DrawnArea(straight, inLo, inHi);
            float2 outLo = new float2(-60f, 40f), outHi = new float2(-30f, 90f);
            double fOut = DrawnArea(frayed, outLo, outHi), sOut = DrawnArea(straight, outLo, outHi);
            Console.WriteLine($"INFO  TB-Y7 Y join: inside the neighbor {fIn:F0} m2 frayed vs {sIn:F0} m2 straight; outside {fOut:F0} vs {sOut:F0}");
            Check(fIn < 0.9 * sIn && fIn > 0.2 * sIn && math.abs(fOut - sOut) < 1.0, "TB-Y7a",
                $"a Y join's overlap frays into patches inside the neighbor ({fIn / sIn:P0} of the straight overlap), the trail outside it is unchanged");
            bool tight = Watertight(frayed, out string why);
            Check(tight, "TB-Y7b", $"the frayed join is one sheet ({why})");
            RibbonEnd yield = end;
            yield.Yield = true;
            RibbonEnd yieldOff = yield;
            yieldOff.NeighborHalfM = -1000f;
            RibbonPlan py = TrailRibbonRules.Lay(c, _ => Seg(1f, groomed: false), null, 61u, true, default(SlideLook), default(RibbonEnd), yield);
            float2 lo = new float2(-60f, 40f), hi = new float2(0f, 170f);
            double ay = DrawnArea(py, lo, hi);
            RibbonPlan pyw = TrailRibbonRules.Lay(c, _ => Seg(1f, groomed: false), null, 61u, true, default(SlideLook), default(RibbonEnd), yieldOff);
            Check(math.abs(ay - DrawnArea(pyw, lo, hi)) < 1e-6, "TB-Y7c", "a yielding end (it sinks under the neighbor) draws the same area with or without the neighbor model: no fray");
        }

        /// <summary>A Y join: trail c meets the vertical trail a at about 25 degrees, both groomed (neither yields nor wins: the seam the
        /// in-game check saw). <paramref name="straight"/>: the same end with the neighbor model off (no fray).</summary>
        private static void JoinY(out RibbonPlan pa, out RibbonPlan frayed, out RibbonPlan straight, out RibbonEnd end, out TrailShape c)
        {
            TrailShape a = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            c = TrailRules.Line(new float2(-70f, 20f), new float2(-16f, 140f), 24f);
            if (!TrailRibbonRules.JoinOf(c, 1, a, out float ext, out _))
                ext = 6f;
            float aTop = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(29u);
            end = TrailRibbonRules.JoinEnd(c, 1, a, ext, false, false, aTop);
            RibbonEnd off = end;
            off.NeighborHalfM = -1000f;
            pa = TrailRibbonRules.Lay(a, _ => Seg(1f), null, 29u);
            frayed = TrailRibbonRules.Lay(c, _ => Seg(1f), null, 61u, true, default(SlideLook), default(RibbonEnd), end);
            straight = TrailRibbonRules.Lay(c, _ => Seg(1f), null, 61u, true, default(SlideLook), default(RibbonEnd), off);
        }

        /// <summary>Two plans in one plan image in two tints (the second over the first): where they meet shows the seam.</summary>
        private static void TwoTonePng(string path, RibbonPlan under, RibbonPlan over, float2 lo, float2 hi)
        {
            const float pxPerM = 5f;
            const int pad = 4;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = 92; img[i + 1] = 74; img[i + 2] = 58; img[i + 3] = 255;
            }
            RasterTop(under, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                int o = (y * w + x) * 4;
                img[o] = 214; img[o + 1] = 222; img[o + 2] = 236;
            });
            RasterTop(over, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                int o = (y * w + x) * 4;
                img[o] = 246; img[o + 1] = 248; img[o + 2] = 252;
            });
            PngTopDown(path, img, w, h);
        }

        /// <summary>The ground light of three masts along the right wall of a 40 m trail, 60 m apart, aimed across it (plan view, the
        /// trail's walls drawn): a snow tone times (night ambient + the light), clipped at white like an exposure.</summary>
        private static void LightPng(string path, TrailLightSpot spot)
        {
            const float pxPerM = 4f, width = 40f, lenM = 200f;
            int w = (int)((width + 30f) * pxPerM), h = (int)(lenM * pxPerM);
            var img = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float px = x / pxPerM - 15f, pz = y / pxPerM;       // plan: the trail spans px 0..40, the masts at px 41.5
                    bool inside = px >= 0f && px <= width;
                    float lux = 0f;
                    for (int m = 0; m < 3; m++)
                    {
                        float mz = 40f + 60f * m, mx = width + TrailPropRules.EdgeOutsideM;
                        lux += TrailLightRules.GroundLux(spot, TrailLightRules.MountStandardM, mx - px, pz - mz);
                    }
                    float baseTone = inside ? 0.16f : 0.07f;           // the snow on the run, the forest floor beside it, at night
                    float v = math.saturate(baseTone + 0.09f * lux);   // the exposure: about 9 lux reads white on snow (unverified, for the shape)
                    bool wallLine = math.abs(px) < 0.3f || math.abs(px - width) < 0.3f;
                    int o = (y * w + x) * 4;
                    img[o] = (byte)(wallLine ? 200 : v * 230f);
                    img[o + 1] = (byte)(wallLine ? 120 : v * 238f);
                    img[o + 2] = (byte)(wallLine ? 60 : v * 255f);
                    img[o + 3] = 255;
                }
            PngTopDown(path, img, w, h);
        }

        /// <summary>A texture pair lit by a low afternoon sun (elevation 25 degrees from the west), <paramref name="tiles"/> x tiles, box
        /// filtered down by <paramref name="down"/>: how the surface reads from a near and a far camera.</summary>
        private static void TexLitPng(string path, byte[] albedo, byte[] normal, int size, int tiles, int down)
        {
            float3 light = math.normalize(new float3(-0.906f, 0.25f, 0.42f));
            int full = size * tiles, w = full / down;
            var img = new byte[w * w * 4];
            for (int y = 0; y < w; y++)
                for (int x = 0; x < w; x++)
                {
                    float3 acc = 0f;
                    for (int yy = 0; yy < down; yy++)
                        for (int xx = 0; xx < down; xx++)
                        {
                            int tx = (x * down + xx) % size, ty = (y * down + yy) % size, ti = (ty * size + tx) * 4;
                            float3 col = new float3(TrailRibbonRules.SrgbToLinear(albedo[ti] / 255f), TrailRibbonRules.SrgbToLinear(albedo[ti + 1] / 255f),
                                TrailRibbonRules.SrgbToLinear(albedo[ti + 2] / 255f));
                            float3 n = math.normalize(new float3(normal[ti] / 255f * 2f - 1f, normal[ti + 1] / 255f * 2f - 1f, normal[ti + 2] / 255f * 2f - 1f));
                            float lam = math.saturate(math.dot(n, light));
                            acc += col * (0.35f + 1.1f * lam);
                        }
                    acc /= down * down;
                    int o = (y * w + x) * 4;
                    img[o] = (byte)(math.saturate(TrailRibbonRules.LinearToSrgb(math.saturate(acc.x * 0.9f))) * 255f);
                    img[o + 1] = (byte)(math.saturate(TrailRibbonRules.LinearToSrgb(math.saturate(acc.y * 0.9f))) * 255f);
                    img[o + 2] = (byte)(math.saturate(TrailRibbonRules.LinearToSrgb(math.saturate(acc.z * 0.9f))) * 255f);
                    img[o + 3] = 255;
                }
            Png(path, img, w, w);
        }

        private static void R118Previews()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            int nn = TrailRibbonRules.NaturalTextureSize;
            byte[] pa = TrailRibbonRules.PackedAlbedo(nn), pn = TrailRibbonRules.PackedNormal(nn);
            TexLitPng(Path.Combine(dir, "r118-chop-lit-near.png"), pa, pn, nn, 1, 1);
            TexLitPng(Path.Combine(dir, "r118-chop-lit-far.png"), pa, pn, nn, 4, 4);
            byte[] na = TrailRibbonRules.NaturalAlbedo(nn), nnm = TrailRibbonRules.NaturalNormal(nn);
            TexLitPng(Path.Combine(dir, "r118-natural-lit-near.png"), na, nnm, nn, 1, 1);
            // the spring edge: the same thin trail cold and in a thaw
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 160f), 30f);
            PlanPng(Path.Combine(dir, "r118-melt-cold-plan.png"),
                TrailRibbonRules.Lay(s, _ => Seg(0.6f), null, 51u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, 0f), 4f);
            PlanPng(Path.Combine(dir, "r118-melt-warm-plan.png"),
                TrailRibbonRules.Lay(s, _ => Seg(0.6f), null, 51u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, 1f), 4f);
            JoinY(out RibbonPlan a, out RibbonPlan frayed, out RibbonPlan straight, out _, out _);
            float2 lo = new float2(-50f, 60f), hi = new float2(30f, 200f);
            TwoTonePng(Path.Combine(dir, "r118-join-y-before.png"), a, straight, lo, hi);
            TwoTonePng(Path.Combine(dir, "r118-join-y-after.png"), a, frayed, lo, hi);
            LightPng(Path.Combine(dir, "r118-light-pool-before.png"), TrailLightRules.Authored);
            LightPng(Path.Combine(dir, "r118-light-pool-after.png"), TrailLightRules.Soft);
            Console.WriteLine("INFO  TB-Y r118 previews written (chop, natural, melt edge, Y join, light pools)");
        }
    }
}
