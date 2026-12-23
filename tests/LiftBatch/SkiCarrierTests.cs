// SkiCarrierTests - the pure ski carrier rules of 1.1 S1a (SkiCarrierRules.cs, ISpineSource.cs). Where-tags `skicarrier/...`.
// - SC-1  the ability mix: SkierHash + TierOf over 196,608 citizens lands within 1 point of green 20 / blue 60 / black 15 / double 5.
// - SC-2  ability lanes: |lane| + amplitude <= 1, every value in its tier's range, beginners traverse wider and longer than experts,
//         experts keep near the fall line, lean cap = the tier cap, speed within 10 %.
// - SC-3  line generation inside the width: real GroomerCenterline spines of synthetic corridor outlines (straight 40 m, an S bend with
//         a 30-60 m width), 300 skiers each, every 0.5 m: inside the outline and within the usable half width; the lines spread over
//         the trail width.
// - SC-4  lean sign: always INTO the turn (the body's up leans toward the sideways acceleration, which points to the turn's center): at
//         an S-turn apex on the right the skier leans left; on a circular spine the lean points to the center.
// - SC-5  lean cap: never past the tier cap or MaxLeanDeg (a 60 deg cap still stops at 32); a fast skier reaches its cap.
// - SC-6  the time-budget loop: another lap only with a deadline, an open lift and time for one lap plus the home margin; wrap-safe;
//         the lap estimate adds line, ride, overhead and run.
// - SC-7  widths: the outline distance, ErodeBlur never raises a width, OrientDownhill puts the top end first.
// - SC-8  NearestArc finds the entry point within 0.05 m.
// - SC-9  the path: the glide starts at the unload point, no position jump anywhere on the trip, speed ramps from the glide speed, and
//         Advance moves the skier v x dt along its winding line.
// - SC-10 run pick: fits by band, uniform among fits, the easiest run when none fits, -1 when empty.
// - SC-11 the gear seam: the skis' axes are orthonormal, pitched along the slope, edged on the lean's side.
// - SC-12 the boot oracle (DECISIONS 718): the 7 deg tilt + the slope share + leans to 25 deg keep the boot soles within 0.03 m of the
//         ski plane, slopes 0 to 35 deg and travel up to 90 deg off the fall line (the cross slope); the pole tips (previews-d) stay
//         above the terrain; the stack roll (lean + cross slope) never passes 32 deg; with no lean the skis lie on the terrain; with the
//         board's lift (DECISIONS 724) no ski edge is deeper than 0.04 m.
// - SC-13 board roles: 25 % boarders, 35 % of them goofy, the same share in every tier.
// - SC-14 the body frame: pitch 0 / yaw 0 = LookRotation, the tilt tips the up 7 deg forward, the lean survives, regular faces right.
// - SC-15 gear colors: the replayed MeshColorSystem pick; 100 riders give at least 5 of the 6 worn colors (skis / board and poles apart).
// - SC-16 the board on the terrain: flat on any cross slope with no lean, nose and tail above the snow, no edge deeper than 0.035 m.
//         The skis get the same lift (BoardLift, at most 0.03 m along the terrain normal; DECISIONS 724): SC-12 gates their edge.
//         Both measure the terrain; TrailBatch SC-12R / SC-16R measure the same gear against the drawn trail ribbon (SkierRibbonRules).
// - SC-17 the glide that reads (GlideVisible: at most 30 m, no step steeper than 0.45 down or 0.12 up), FoldGrade, GlideSamples.
// - SC-P  host cost: 1,000 carriers posed and advanced per frame (managed .NET, no Burst: an upper bound of the job's worker time).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class SkiCarrierTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Sc1Mix();
            Sc2Lines();
            Sc3InsideWidth();
            Sc4LeanSign();
            Sc5LeanCap();
            Sc6TimeBudget();
            Sc7Widths();
            Sc8NearestArc();
            Sc9Path();
            Sc10PickRun();
            Sc11Gear();
            Sc12BootOracle();
            Sc13Boarders();
            Sc14BodyFrame();
            Sc15GearColors();
            Sc16BoardEdges();
            Sc17GlideVisible();
            ScPerf();
            s_Check = null;
        }

        // ---------------------------------------------------------------- SC-17 the glide that reads

        /// <summary>SC-17: GlideVisible shows a short glide over gentle ground only; FoldGrade folds the steepest drop and rise of a
        /// sampled profile; GlideSamples spans the chord every 5 m.</summary>
        private static void Sc17GlideVisible()
        {
            const string W = "skicarrier/SC-17";
            s_Check(SkiCarrierRules.GlideVisible(20f, 0.2f, 0.05f), W, "a 20 m glide down a 0.2 grade reads");
            s_Check(SkiCarrierRules.GlideVisible(30f, 0.45f, 0.12f), W, "the limits themselves read");
            s_Check(!SkiCarrierRules.GlideVisible(31f, 0f, 0f), W, "a 31 m glide is hidden whatever the ground");
            s_Check(!SkiCarrierRules.GlideVisible(150f, 0.1f, 0f), W, "a 150 m straight line (GlideMaxM) is hidden");
            s_Check(!SkiCarrierRules.GlideVisible(20f, 0.6f, 0f), W, "a 0.6 drop (31 deg) reads as straight-lining a face: hidden");
            s_Check(!SkiCarrierRules.GlideVisible(20f, 0f, 0.2f), W, "a 0.2 rise reads as skiing uphill: hidden");
            s_Check(SkiCarrierRules.GlideHiddenBy(31f, 0.6f, 0.2f) == GlideHide.Long && SkiCarrierRules.GlideHiddenBy(20f, 0.6f, 0f) == GlideHide.Steep &&
                    SkiCarrierRules.GlideHiddenBy(20f, 0f, 0.2f) == GlideHide.Uphill && SkiCarrierRules.GlideHiddenBy(20f, 0.2f, 0.05f) == GlideHide.None, W,
                    "a hidden glide names its reason");
            s_Check(!SkiCarrierRules.GlideVisible(float.NaN, 0f, 0f) && !SkiCarrierRules.GlideVisible(10f, float.NaN, 0f), W, "NaN is hidden");
            s_Check(SkiCarrierRules.GlideSamples(0f) == 2 && SkiCarrierRules.GlideSamples(20f) == 5 && SkiCarrierRules.GlideSamples(21f) == 6 &&
                    SkiCarrierRules.GlideSamples(1e6f) == 64, W, "samples: both ends and every 5 m, 2..64");
            // a 25 m profile: gentle, then a 3 m step down over 5 m (0.6), then a 0.5 m rise over 5 m (0.1)
            float[] h = { 100f, 99.5f, 96.5f, 96f, 96.5f, 96.5f };
            float drop = 0f, rise = 0f;
            for (int k = 1; k < h.Length; k++)
                SkiCarrierRules.FoldGrade(h[k - 1], h[k], 5f, ref drop, ref rise);
            s_Check(math.abs(drop - 0.6f) < 1e-5f && math.abs(rise - 0.1f) < 1e-5f, W, $"fold: drop {drop}, rise {rise} (want 0.6, 0.1)");
            s_Check(!SkiCarrierRules.GlideVisible(25f, drop, rise), W, "the 3 m step hides the glide");
            float d2 = 0f, r2 = 0f;
            SkiCarrierRules.FoldGrade(0f, float.NaN, 5f, ref d2, ref r2);
            s_Check(float.IsPositiveInfinity(d2) && float.IsPositiveInfinity(r2), W, "a NaN height hides the glide");
            float d3 = 0f, r3 = 0f;
            SkiCarrierRules.FoldGrade(0f, 5f, 0f, ref d3, ref r3);
            s_Check(d3 == 0f && r3 == 0f, W, "a zero step folds nothing");
            s_Check(SkiCarrierRules.GlideHiddenWeight > 0f && SkiCarrierRules.GlideHiddenWeight < 1f, W, "a hidden glide's route is demoted, not removed");
        }

        // ---------------------------------------------------------------- fixtures

        /// <summary>A closed outline around a centerline: left edge forward, right edge back. width(i) full width at point i.</summary>
        private static float2[] Corridor(float2[] center, Func<int, float> width)
        {
            int n = center.Length;
            var ring = new float2[2 * n];
            for (int i = 0; i < n; i++)
            {
                float2 t = SpineMath.Tangent(center[math.max(0, i - 1)], center[math.min(n - 1, i + 1)]);
                float2 right = new float2(t.y, -t.x);
                ring[i] = center[i] - right * (width(i) * 0.5f);
                ring[2 * n - 1 - i] = center[i] + right * (width(i) * 0.5f);
            }
            return ring;
        }

        private static float2[] StraightCenter(float lengthM, float stepM)
        {
            int n = (int)(lengthM / stepM) + 1;
            var c = new float2[n];
            for (int i = 0; i < n; i++)
                c[i] = new float2(0f, -i * stepM);   // downhill = -z
            return c;
        }

        private static float2[] SBendCenter(out Func<int, float> width)
        {
            const int n = 161;
            var c = new float2[n];
            for (int i = 0; i < n; i++)
            {
                float z = -i * 5f;
                c[i] = new float2(60f * math.sin(i / 160f * 2f * math.PI), z);
            }
            width = i => 45f + 15f * math.sin(i / 25f);
            return c;
        }

        private static UniformSpine SpineOf(float2[] outline, float2 topXZ, out GroomerPathFail fail)
        {
            GroomerPath path = GroomerCenterline.Build(outline, out fail);
            if (path == null)
                return default;
            float2[] pts = (float2[])path.Points.Clone();
            float[] w = SkiCarrierRules.WidthsFromOutline(pts, outline);
            SkiCarrierRules.OrientDownhill(pts, w, topXZ);
            var poly = new PolylineSpine(pts, w);
            return UniformSpine.Of(ref poly);
        }

        private static SkiPath FullPath(ref UniformSpine spine) => new SkiPath { SStart = 0f, SEnd = spine.LengthM };

        // ---------------------------------------------------------------- SC-1

        private static void Sc1Mix()
        {
            const string W = "skicarrier/SC-1";
            var count = new int[SkiCarrierRules.TierCount];
            int n = 0;
            foreach (short birth in new short[] { 0, 731, 5000 })
                for (int pr = 0; pr < 65536; pr++)
                {
                    count[SkiCarrierRules.TierOf(SkiCarrierRules.SkierHash((ushort)pr, birth))]++;
                    n++;
                }
            float[] want = { 0.20f, 0.60f, 0.15f, 0.05f };
            for (int t = 0; t < SkiCarrierRules.TierCount; t++)
            {
                float share = count[t] / (float)n;
                s_Check(math.abs(share - want[t]) < 0.01f, W, $"tier {t} share {share:0.0000}, want {want[t]}");
            }
            s_Check(SkiCarrierRules.SkierHash(17, 5) == SkiCarrierRules.SkierHash(17, 5), W, "hash not stable");
            Report.Add($"SC-1 mix over {n}: {count[0] / (float)n:0.000} / {count[1] / (float)n:0.000} / {count[2] / (float)n:0.000} / {count[3] / (float)n:0.000}");
        }

        // ---------------------------------------------------------------- SC-2

        private static void Sc2Lines()
        {
            const string W = "skicarrier/SC-2";
            var meanAmp = new double[4];
            var meanWave = new double[4];
            var meanLane = new double[4];
            const int per = 20000;
            for (byte t = 0; t < 4; t++)
            {
                for (int i = 0; i < per; i++)
                {
                    SkiLine l = SkiCarrierRules.LineFor(t, math.hash(new uint2((uint)i, t)));
                    s_Check(l.Tier == t, W, "tier");
                    s_Check(math.abs(l.LaneFrac) + l.AmpFrac <= 1f + 1e-5f, W, $"tier {t} lane {l.LaneFrac} + amp {l.AmpFrac} > 1");
                    s_Check(l.AmpFrac >= SkiCarrierRules.AmpMin[t] - 1e-6f && l.AmpFrac <= SkiCarrierRules.AmpMax[t] + 1e-6f, W, $"tier {t} amp {l.AmpFrac}");
                    s_Check(l.WaveM >= SkiCarrierRules.WaveMin[t] - 1e-4f && l.WaveM <= SkiCarrierRules.WaveMax[t] + 1e-4f, W, $"tier {t} wave {l.WaveM}");
                    s_Check(math.abs(l.LaneFrac) <= (1f - l.AmpFrac) * SkiCarrierRules.LaneSpread[t] + 1e-5f, W, $"tier {t} lane spread {l.LaneFrac}");
                    s_Check(math.abs(math.degrees(l.LeanCapRad) - SkiCarrierRules.LeanCapDeg[t]) < 1e-3f, W, $"tier {t} cap {math.degrees(l.LeanCapRad)}");
                    s_Check(l.SpeedMps >= SkiCarrierRules.SpeedMps[t] * 0.9f - 1e-4f && l.SpeedMps <= SkiCarrierRules.SpeedMps[t] * 1.1f + 1e-4f, W, $"tier {t} speed {l.SpeedMps}");
                    meanAmp[t] += l.AmpFrac;
                    meanWave[t] += l.WaveM;
                    meanLane[t] += math.abs(l.LaneFrac);
                }
                meanAmp[t] /= per;
                meanWave[t] /= per;
                meanLane[t] /= per;
            }
            for (int t = 0; t < 3; t++)
            {
                s_Check(meanAmp[t] > meanAmp[t + 1], W, $"beginners traverse wider: amp {meanAmp[t]:0.000} vs {meanAmp[t + 1]:0.000}");
                s_Check(meanWave[t] > meanWave[t + 1], W, $"beginners turn longer: wave {meanWave[t]:0.0} vs {meanWave[t + 1]:0.0}");
            }
            // Experts near the fall line: the double-black lane center stays well inside; the blue lanes use the room the turns leave.
            s_Check(meanLane[3] < 0.2, W, $"experts near the fall line: mean |lane| {meanLane[3]:0.000}");
            s_Check(meanLane[1] > 0.15, W, $"blue lanes spread: mean |lane| {meanLane[1]:0.000}");
            // Same hash, same line (rebuilt after a load from the saved citizen fields).
            SkiLine a = SkiCarrierRules.LineFor(1, 12345u), b = SkiCarrierRules.LineFor(1, 12345u);
            s_Check(a.LaneFrac == b.LaneFrac && a.Phase == b.Phase && a.WaveM == b.WaveM, W, "line not deterministic");
            Report.Add($"SC-2 mean amp {meanAmp[0]:0.00}/{meanAmp[1]:0.00}/{meanAmp[2]:0.00}/{meanAmp[3]:0.00}, wave {meanWave[0]:0}/{meanWave[1]:0}/{meanWave[2]:0}/{meanWave[3]:0} m, |lane| {meanLane[0]:0.00}/{meanLane[1]:0.00}/{meanLane[2]:0.00}/{meanLane[3]:0.00}");
        }

        // ---------------------------------------------------------------- SC-3

        private static void Sc3InsideWidth()
        {
            const string W = "skicarrier/SC-3";
            float2[] straight = Corridor(StraightCenter(600f, 10f), i => 40f);
            float2[] sCenter = SBendCenter(out Func<int, float> sWidth);
            float2[] sBend = Corridor(sCenter, sWidth);
            InsideCase(W + " straight", straight, new float2(0f, 0f));
            InsideCase(W + " s-bend", sBend, sCenter[0]);
        }

        private static void InsideCase(string w, float2[] outline, float2 top)
        {
            UniformSpine spine = SpineOf(outline, top, out GroomerPathFail fail);
            if (!s_Check(spine.Pos != null, w, "no spine: " + fail))
                return;
            s_Check(math.distance(spine.Pos[0], top) < math.distance(spine.Pos[spine.Pos.Length - 1], top), w, "spine not oriented downhill");
            SkiPath path = FullPath(ref spine);
            int outside = 0, overWidth = 0, samples = 0;
            float minLat = float.MaxValue, maxLat = float.MinValue, maxUsable = 0f;
            float mid = spine.LengthM * 0.5f;
            for (int k = 0; k < 300; k++)
            {
                uint hash = math.hash(new uint2((uint)k, 77u));
                SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(hash), hash), SkiCarrierRules.UsableRef(spine.Half));
                for (float s = 0f; s <= spine.LengthM; s += 0.5f)
                {
                    float2 p = SkiCarrierRules.Point(ref spine, line, path, s);
                    spine.Sample(s, out float2 c, out float2 t, out float half);
                    float usable = SkiCarrierRules.UsableHalfWidth(half);
                    float lat = SkiCarrierRules.Lateral(line, path, s, usable);
                    samples++;
                    if (!RingMath.Inside(outline, p))
                        outside++;
                    if (math.abs(lat) > usable + 1e-3f)
                        overWidth++;
                    if (math.abs(s - mid) < 25f)
                    {
                        // signed offset from the spine at mid-run, measured, not from Lateral
                        float off = math.dot(p - c, new float2(t.y, -t.x));
                        minLat = math.min(minLat, off);
                        maxLat = math.max(maxLat, off);
                        maxUsable = math.max(maxUsable, usable);
                    }
                }
            }
            s_Check(outside == 0, w, $"{outside} of {samples} line points outside the outline");
            s_Check(overWidth == 0, w, $"{overWidth} of {samples} lateral offsets past the usable half width");
            // spread across the whole width: the lines at mid-run cover most of the usable width on both sides
            s_Check(maxLat > 0.8f * maxUsable && minLat < -0.8f * maxUsable, w,
                $"lines do not spread over the width: {minLat:0.0} .. {maxLat:0.0} m of +-{maxUsable:0.0}");
            Report.Add($"{w.Substring(w.IndexOf(' ') + 1)}: spine {spine.LengthM:0} m, {samples} points, 0 outside wanted (got {outside}), mid-run spread {minLat:0.0} .. {maxLat:0.0} m of +-{maxUsable:0.0}");
        }

        // ---------------------------------------------------------------- SC-4

        private static void Sc4LeanSign()
        {
            const string W = "skicarrier/SC-4";
            // A straight 600 m spine, 40 m wide, one blue skier with turns only (no lane).
            float2[] center = StraightCenter(600f, 2f);
            var half = new float[center.Length];
            for (int i = 0; i < half.Length; i++) half[i] = 20f;
            var tan = new float2[center.Length];
            for (int i = 0; i < tan.Length; i++) tan[i] = new float2(0f, -1f);
            var spine = new UniformSpine(center, tan, half, 2f);
            SkiPath path = FullPath(ref spine);
            var line = new SkiLine { Tier = 1, LaneFrac = 0f, AmpFrac = 0.5f, WaveM = 50f, Phase = 0f, SpeedMps = 9f, LeanCapRad = math.radians(19f) };
            int turning = 0, into = 0, apexRight = 0, apexRightLeansLeft = 0;
            for (float s = 60f; s < spine.LengthM - 60f; s += 0.25f)
            {
                SkiPose p = SkiCarrierRules.Pose(ref spine, line, path, s);
                if (math.length(p.SideAccel) < 0.2f)
                    continue;
                turning++;
                // the body's up leans toward the acceleration = toward the turn's center
                if (math.dot(p.Up.xz, p.SideAccel) > 0f)
                    into++;
                float lat = SkiCarrierRules.Lateral(line, path, s, SkiCarrierRules.UsableHalfWidth(20f));
                if (lat > 0.95f * 0.5f * SkiCarrierRules.UsableHalfWidth(20f))
                {
                    apexRight++;
                    if (p.LeanRad < 0f)
                        apexRightLeansLeft++;
                }
            }
            s_Check(turning > 1000, W, "too few turning samples " + turning);
            s_Check(into == turning, W, $"lean into the turn: {into} of {turning}");
            s_Check(apexRight > 20 && apexRightLeansLeft == apexRight, W, $"apex on the right leans left: {apexRightLeansLeft} of {apexRight}");

            // A circular spine (radius 80 m, turning left): no lane, no turns: the lean points to the circle's center.
            const int n = 200;
            var pos = new float2[n];
            var ct = new float2[n];
            var hw = new float[n];
            float2 centerC = new float2(-80f, 0f);
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)(n - 1) * math.PI;   // half a circle, counterclockwise seen from above (x right, z forward)
                pos[i] = centerC + 80f * new float2(math.cos(a), math.sin(a));
                hw[i] = 15f;
            }
            for (int i = 0; i < n; i++)
                ct[i] = SpineMath.Tangent(pos[math.max(0, i - 1)], pos[math.min(n - 1, i + 1)]);
            float step = math.distance(pos[0], pos[1]);
            var arc = new UniformSpine(pos, ct, hw, step);
            SkiPath ap = FullPath(ref arc);
            var still = new SkiLine { Tier = 3, LaneFrac = 0f, AmpFrac = 0f, WaveM = 20f, SpeedMps = 12f, LeanCapRad = math.radians(25f) };
            int bad = 0, tested = 0;
            for (float s = 40f; s < arc.LengthM - 40f; s += 1f)
            {
                SkiPose p = SkiCarrierRules.Pose(ref arc, still, ap, s);
                float2 toCenter = math.normalize(centerC - p.Position);
                tested++;
                if (math.dot(math.normalize(p.Up.xz), toCenter) < 0.99f)
                    bad++;
            }
            s_Check(tested > 100 && bad == 0, W, $"circle: {bad} of {tested} samples do not lean to the center");
            Report.Add($"SC-4 lean into the turn {into} of {turning}; apex right leans left {apexRightLeansLeft} of {apexRight}; circle {tested - bad} of {tested}");
        }

        // ---------------------------------------------------------------- SC-5

        private static void Sc5LeanCap()
        {
            const string W = "skicarrier/SC-5";
            float2[] center = StraightCenter(600f, 2f);
            var half = new float[center.Length];
            var tan = new float2[center.Length];
            for (int i = 0; i < half.Length; i++) { half[i] = 25f; tan[i] = new float2(0f, -1f); }
            var spine = new UniformSpine(center, tan, half, 2f);
            SkiPath path = FullPath(ref spine);
            var maxByTier = new float[4];
            for (byte t = 0; t < 4; t++)
            {
                for (int k = 0; k < 40; k++)
                {
                    SkiLine line = SkiCarrierRules.LineFor(t, math.hash(new uint2((uint)k, 9u + t)));
                    for (float s = 0f; s <= spine.LengthM; s += 0.5f)
                    {
                        SkiPose p = SkiCarrierRules.Pose(ref spine, line, path, s);
                        float lean = math.degrees(math.abs(p.LeanRad));
                        maxByTier[t] = math.max(maxByTier[t], lean);
                        s_Check(lean <= SkiCarrierRules.LeanCapDeg[t] + 1e-3f, W, $"tier {t} lean {lean:0.000} > cap");
                        float fromUp = math.degrees(math.acos(math.saturate(p.Up.y)));
                        s_Check(math.abs(fromUp - lean) < 0.05f, W, $"up {fromUp:0.00} vs lean {lean:0.00}");
                    }
                }
                s_Check(math.abs(maxByTier[t] - SkiCarrierRules.LeanCapDeg[t]) < 0.01f, W, $"tier {t} never reaches its cap: max {maxByTier[t]:0.000}");
            }
            // The hard cap: a 60 deg tier cap still stops at MaxLeanDeg.
            var wild = new SkiLine { Tier = 3, LaneFrac = 0f, AmpFrac = 1f, WaveM = 14f, SpeedMps = 20f, LeanCapRad = math.radians(60f) };
            float wildMax = 0f;
            for (float s = 0f; s <= spine.LengthM; s += 0.5f)
                wildMax = math.max(wildMax, math.degrees(math.abs(SkiCarrierRules.Pose(ref spine, wild, path, s).LeanRad)));
            s_Check(wildMax <= SkiCarrierRules.MaxLeanDeg + 1e-3f && wildMax > SkiCarrierRules.MaxLeanDeg - 0.01f, W, $"hard cap: max {wildMax:0.000}");
            Report.Add($"SC-5 max lean by tier {maxByTier[0]:0.00}/{maxByTier[1]:0.00}/{maxByTier[2]:0.00}/{maxByTier[3]:0.00} deg; hard cap {wildMax:0.00}");
        }

        // ---------------------------------------------------------------- SC-6

        private static void Sc6TimeBudget()
        {
            const string W = "skicarrier/SC-6";
            uint lap = SkiCarrierRules.LapFrames(60f, 1000f, 5f, 900f, 9f);
            float wantS = 60f + 200f + SkiCarrierRules.LapOverheadS + 100f;
            s_Check(math.abs(lap - wantS * 60f) < 2f, W, $"lap frames {lap}, want {wantS * 60f}");
            uint m = SkiCarrierRules.HomeMarginFrames;
            uint now = 1_000_000;
            s_Check(SkiCarrierRules.AtBottom(now, now + lap + m, true, lap, true) == BottomChoice.AnotherLap, W, "exactly enough: lap");
            s_Check(SkiCarrierRules.AtBottom(now, now + lap + m - 1, true, lap, true) == BottomChoice.GoHome, W, "one frame short: home");
            s_Check(SkiCarrierRules.AtBottom(now, now + 10 * lap, false, lap, true) == BottomChoice.GoHome, W, "no deadline: home");
            s_Check(SkiCarrierRules.AtBottom(now, now + 10 * lap, true, lap, false) == BottomChoice.GoHome, W, "lift closed: home");
            s_Check(SkiCarrierRules.AtBottom(now, now - 5, true, lap, true) == BottomChoice.GoHome, W, "deadline passed: home");
            uint nearWrap = uint.MaxValue - 1000;
            s_Check(SkiCarrierRules.AtBottom(nearWrap, unchecked(nearWrap + lap + m + 10), true, lap, true) == BottomChoice.AnotherLap, W, "wrap: lap");
            s_Check(SkiCarrierRules.AtBottom(unchecked(nearWrap + 5000), nearWrap, true, lap, true) == BottomChoice.GoHome, W, "wrap: passed");
            // A day: laps until the deadline, the last one ends before it with the margin left.
            uint deadline = now + 30u * lap;
            int laps = 0;
            uint t = now;
            while (SkiCarrierRules.AtBottom(t, deadline, true, lap, true) == BottomChoice.AnotherLap && laps < 100)
            {
                t += lap;
                laps++;
            }
            s_Check(laps > 20 && laps < 30 && unchecked((int)(deadline - t)) >= 0, W, $"a day: {laps} laps, {unchecked((int)(deadline - t))} frames left");
            float wait = SkiCarrierRules.LineWaitS(30, 4, 5f, 30f);
            s_Check(math.abs(wait - 45f) < 1e-3f, W, $"line wait {wait}");
            Report.Add($"SC-6 lap {lap} frames ({lap / 60f:0} s); a 30-lap window gives {laps} laps");
        }

        // ---------------------------------------------------------------- SC-7

        private static void Sc7Widths()
        {
            const string W = "skicarrier/SC-7";
            float2[] rect = { new float2(-20f, 0f), new float2(20f, 0f), new float2(20f, -300f), new float2(-20f, -300f) };
            float2[] pts = { new float2(0f, -150f), new float2(5f, -150f), new float2(0f, -10f) };
            float[] w = SkiCarrierRules.WidthsFromOutline(pts, rect);
            s_Check(math.abs(w[0] - 40f) < 1e-3f && math.abs(w[1] - 30f) < 1e-3f && math.abs(w[2] - 20f) < 1e-3f, W, $"widths {w[0]} {w[1]} {w[2]}");
            var rnd = new Unity.Mathematics.Random(5u);
            var raw = new float[400];
            for (int i = 0; i < raw.Length; i++) raw[i] = rnd.NextFloat(5f, 60f);
            var sm = (float[])raw.Clone();
            SkiCarrierRules.ErodeBlur(sm, 3);
            int raised = 0;
            for (int i = 0; i < raw.Length; i++)
                if (sm[i] > raw[i] + 1e-5f) raised++;
            s_Check(raised == 0, W, $"ErodeBlur raised {raised} widths");
            float2[] line = { new float2(0f, -300f), new float2(0f, -150f), new float2(0f, 0f) };
            float[] lw = { 1f, 2f, 3f };
            s_Check(SkiCarrierRules.OrientDownhill(line, lw, new float2(0f, 5f)) && line[0].y == 0f && lw[0] == 3f, W, "orient: top first");
            s_Check(!SkiCarrierRules.OrientDownhill(line, lw, new float2(0f, 5f)), W, "orient: already");
        }

        // ---------------------------------------------------------------- SC-8

        private static void Sc8NearestArc()
        {
            const string W = "skicarrier/SC-8";
            float2[] sCenter = SBendCenter(out Func<int, float> sWidth);
            UniformSpine spine = SpineOf(Corridor(sCenter, sWidth), sCenter[0], out _);
            if (spine.Pos == null)
            {
                s_Check(false, W, "no spine");
                return;
            }
            int bad = 0;
            for (float s = 3f; s < spine.LengthM - 3f; s += 37f)
            {
                spine.Sample(s, out float2 p, out float2 t, out _);
                float2 q = p + new float2(t.y, -t.x) * 6f;   // 6 m to the right
                float got = SkiCarrierRules.NearestArc(ref spine, q, out float d);
                if (math.abs(got - s) > 0.6f || math.abs(d - 6f) > 0.05f)
                    bad++;
            }
            s_Check(bad == 0, W, $"{bad} entries off");
        }

        // ---------------------------------------------------------------- SC-9

        private static void Sc9Path()
        {
            const string W = "skicarrier/SC-9";
            float2[] sCenter = SBendCenter(out Func<int, float> sWidth);
            UniformSpine spine = SpineOf(Corridor(sCenter, sWidth), sCenter[0], out _);
            if (spine.Pos == null)
            {
                s_Check(false, W, "no spine");
                return;
            }
            spine.Sample(0f, out float2 start, out _, out _);
            spine.Sample(spine.LengthM, out float2 end, out _, out _);
            var path = new SkiPath
            {
                SStart = 0f, SEnd = spine.LengthM,
                GlideFrom = start + new float2(-30f, 25f), GlideLen = math.distance(start, start + new float2(-30f, 25f)),
                OutTo = end + new float2(20f, -15f), OutLen = 25f,
            };
            int bad = 0;
            for (int k = 0; k < 60; k++)
            {
                uint hash = math.hash(new uint2((uint)k, 3u));
                SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(hash), hash), SkiCarrierRules.UsableRef(spine.Half));
                float2 first = SkiCarrierRules.Point(ref spine, line, path, path.Begin);
                if (math.distance(first, path.GlideFrom) > 1e-3f)
                    bad++;
                float2 last = SkiCarrierRules.Point(ref spine, line, path, path.Finish);
                if (math.distance(last, path.OutTo) > 1e-3f)
                    bad++;
                float2 prev = first;
                for (float s = path.Begin + 0.05f; s <= path.Finish; s += 0.05f)
                {
                    float2 p = SkiCarrierRules.Point(ref spine, line, path, s);
                    if (math.distance(p, prev) > 0.25f)   // the line may wind (stretch up to about 3), 5 cm of spine never jumps
                        bad++;
                    prev = p;
                }
                if (math.abs(SkiCarrierRules.SpeedAt(line, path, path.Begin) - SkiCarrierRules.GlideSpeedMps) > 1e-4f)
                    bad++;
            }
            s_Check(bad == 0, W, $"{bad} path faults (start, end, jumps, glide speed)");
            // Advance: the line's real speed is v. Measure the drawn length over 10 s at 1/60 s steps.
            SkiLine fast = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierGreen, 42u), SkiCarrierRules.UsableRef(spine.Half));
            float sNow = spine.LengthM * 0.4f, traveled = 0f, expected = 0f;
            float2 at = SkiCarrierRules.Point(ref spine, fast, path, sNow);
            for (int f = 0; f < 600; f++)
            {
                SkiPose pose = SkiCarrierRules.Pose(ref spine, fast, path, sNow);
                expected += pose.SpeedMps / 60f;
                sNow = SkiCarrierRules.Advance(sNow, 1f / 60f, pose);
                float2 next = SkiCarrierRules.Point(ref spine, fast, path, sNow);
                traveled += math.distance(at, next);
                at = next;
            }
            s_Check(math.abs(traveled / expected - 1f) < 0.05f, W, $"advance: traveled {traveled:0.0} m, v x dt {expected:0.0} m");
            Report.Add($"SC-9 advance on a green line: {traveled:0.0} m drawn vs {expected:0.0} m of v x dt");
        }

        // ---------------------------------------------------------------- SC-10

        private static void Sc10PickRun()
        {
            const string W = "skicarrier/SC-10";
            s_Check(SkiCarrierRules.BandFits(0, 1) && !SkiCarrierRules.BandFits(0, 2) && SkiCarrierRules.BandFits(0, 0), W, "green fits");
            s_Check(SkiCarrierRules.BandFits(1, 2) && !SkiCarrierRules.BandFits(1, 3) && SkiCarrierRules.BandFits(1, -1), W, "blue fits (unrated = blue)");
            s_Check(SkiCarrierRules.BandFits(3, 4), W, "double black fits all");
            s_Check(SkiCarrierRules.PickRun(1, new sbyte[0], 1u) == -1, W, "empty");
            var bands = new sbyte[] { 4, 1, 3, 2 };
            var seen = new int[4];
            for (uint h = 0; h < 4000; h++)
                seen[SkiCarrierRules.PickRun(1, bands, math.hash(new uint2(h, 1u)))]++;
            s_Check(seen[0] == 0 && seen[2] == 0, W, "blue never picks a black run when a fit exists");
            s_Check(seen[1] > 1700 && seen[3] > 1700, W, $"uniform among fits: {seen[1]} / {seen[3]}");
            s_Check(SkiCarrierRules.PickRun(0, new sbyte[] { 4, 3, 4 }, 9u) == 1, W, "no fit: the easiest run");
        }

        // ---------------------------------------------------------------- SC-11

        private static void Sc11Gear()
        {
            const string W = "skicarrier/SC-11";
            float3 behind = new float3(0f, 10f, 1.5f), ahead = new float3(0f, 9f, -1.5f);   // downhill along -z, 18 deg
            float3 bodyUp = math.normalize(new float3(0.3f, 1f, 0f));                       // leaning right (+x)
            SkiCarrierRules.SkisAxes(behind, ahead, bodyUp, out float3 f, out float3 u);
            s_Check(math.abs(math.dot(f, u)) < 1e-4f && math.abs(math.length(f) - 1f) < 1e-4f && math.abs(math.length(u) - 1f) < 1e-4f, W, "orthonormal");
            s_Check(f.y < -0.2f, W, $"pitched down the slope: f.y {f.y}");
            s_Check(u.x > 0.2f, W, $"edged on the lean's side: u.x {u.x}");
        }

        // ---------------------------------------------------------------- SC-12 .. SC-14 (DECISIONS 718)

        /// <summary>A terrain plane through the foot point (the origin) whose fall line is <paramref name="slopeDeg"/> steep and lies
        /// <paramref name="traverseDeg"/> off the travel (+z): 0 = straight down, +90 = a traverse with the valley on the right (+x).
        /// Returns the four 1.5 m probes the pose code samples and the plane's unit normal.</summary>
        private static void Plane(float slopeDeg, float traverseDeg, out float3 behind, out float3 ahead, out float3 left, out float3 right,
            out float3 normal)
        {
            float t = math.tan(math.radians(slopeDeg)), a = math.radians(traverseDeg);
            float tz = t * math.cos(a), tx = t * math.sin(a);   // the height falls by tz per m along +z and by tx per m along +x
            float P = SkiCarrierRules.SlopeProbeM;
            behind = new float3(0f, P * tz, -P);
            ahead = new float3(0f, -P * tz, P);
            left = new float3(-P, P * tx, 0f);
            right = new float3(P, -P * tx, 0f);
            normal = math.normalize(new float3(tx, 1f, tz));
        }

        private static readonly float[] s_Slopes = { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f };
        private static readonly float[] s_Traverses = { -90f, -60f, -30f, 0f, 30f, 60f, 90f };

        /// <summary>The production pose at one terrain plane and lean (MoveJob's order): body rotation, gear axes, stack roll, cross slope.</summary>
        private static void PoseOn(float slope, float traverse, float leanDeg, float tiltRad, out quaternion body, out float3 sf, out float3 su,
            out float3 n, out float roll, out float cross)
        {
            float3 fwdH = new float3(0f, 0f, 1f);
            Plane(slope, traverse, out float3 behind, out float3 ahead, out float3 left, out float3 right, out n);
            float3 tn = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
            cross = SkiCarrierRules.CrossSlope(tn, fwdH);
            roll = SkiCarrierRules.StackRoll(math.radians(leanDeg), cross);
            body = SkiCarrierRules.BodyRotation(fwdH, SkiCarrierRules.RollUp(fwdH, roll), SkiCarrierRules.SlopeDown(behind, ahead),
                SkiCarrierRules.BodySlopeShare, tiltRad, 0f);
            SkiCarrierRules.GearAxes(behind, ahead, tn, roll - cross, out sf, out su);
        }

        /// <summary>SC-12 the boot oracle: at the production tilt (7 deg) and slope share, for fall lines 0..35 deg, travel 0..90 deg off
        /// the fall line either way (the cross slope) and leans -25..25 deg, the boot soles (toe +0.15, heel -0.12, at the skis' boot points
        /// x +-0.10) stay within 0.03 m of the ski top plane. The pole tips (previews-d: authored at (-0.40 fwd, +-0.32 lat, 0.32 up) in the
        /// body frame) are measured against the TERRAIN and stay above it at every slope, cross slope and lean; the margin goes to the report.
        /// Also: the probes give the plane's normal, a straight run has no cross slope, the stack roll never passes 32 deg, and with no lean
        /// the skis lie on the terrain.</summary>
        private static void Sc12BootOracle()
        {
            const string W = "skicarrier/SC-12";
            float tilt = math.radians(SkiCarrierRules.ForwardTiltDeg);
            float worstBoot = 0f, worstTipNoLean = float.MaxValue, worstTip = float.MaxValue, worstFlat = 0f, maxRoll = 0f, worstSki = float.MaxValue;
            float worstSkiLift = float.MaxValue;
            string worstBootAt = "", worstTipAt = "", worstSkiAt = "", worstSkiLiftAt = "";
            foreach (float slope in s_Slopes)
                foreach (float trav in s_Traverses)
                {
                    Plane(slope, trav, out float3 behind, out float3 ahead, out float3 left, out float3 right, out float3 n0);
                    float3 tn = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
                    s_Check(math.dot(tn, n0) > 0.99999f, W, $"probe normal at slope {slope} traverse {trav}: {tn} vs {n0}");
                    if (trav == 0f)
                    {
                        s_Check(math.abs(math.degrees(SkiCarrierRules.SlopeDown(behind, ahead)) - slope) < 0.01f, W, $"SlopeDown at {slope}");
                        s_Check(math.abs(SkiCarrierRules.CrossSlope(tn, new float3(0f, 0f, 1f))) < 1e-5f, W, $"no cross slope straight down {slope}");
                    }
                    for (float lean = -25f; lean <= 25.01f; lean += 5f)
                    {
                        PoseOn(slope, trav, lean, tilt, out quaternion body, out float3 sf, out float3 su, out float3 n, out float roll, out float cross);
                        maxRoll = math.max(maxRoll, math.degrees(math.abs(roll)));
                        if (lean == 0f && math.abs(math.degrees(cross)) <= SkiCarrierRules.MaxLeanDeg)
                            worstFlat = math.max(worstFlat, math.degrees(math.acos(math.saturate(math.dot(su, n)))));
                        foreach (float x in new[] { -0.10f, 0.10f })
                            foreach (float z in new[] { 0.15f, 0f, -0.12f })
                            {
                                float d = math.abs(math.dot(math.mul(body, new float3(x, 0f, z)), su));
                                if (d > worstBoot)
                                {
                                    worstBoot = d;
                                    worstBootAt = $"slope {slope} traverse {trav} lean {lean} boot ({x}, {z})";
                                }
                            }
                        // The skis' inside edge: boot point +-0.10 plus the widest half width (0.049 x 1.3), without and with the lift (the
                        // board's BoardLift along the terrain normal, DECISIONS 724).
                        float3 side = math.cross(su, sf);
                        float skiLift = SkiCarrierRules.BoardLift(roll - cross);
                        foreach (float x in new[] { -0.164f, 0.164f })
                        {
                            float h = math.dot(side * x, n);
                            if (h < worstSki)
                            {
                                worstSki = h;
                                worstSkiAt = $"slope {slope} traverse {trav} lean {lean}";
                            }
                            if (h + skiLift < worstSkiLift)
                            {
                                worstSkiLift = h + skiLift;
                                worstSkiLiftAt = $"slope {slope} traverse {trav} lean {lean}";
                            }
                        }
                        foreach (float x in new[] { -0.32f, 0.32f })
                        {
                            float h = math.dot(math.mul(body, new float3(x, 0.32f, -0.40f)), n);   // above the terrain plane
                            if (h < worstTip)
                            {
                                worstTip = h;
                                worstTipAt = $"slope {slope} traverse {trav} lean {lean} tip x {x}";
                            }
                            if (lean == 0f)
                                worstTipNoLean = math.min(worstTipNoLean, h);
                        }
                    }
                }
            s_Check(worstBoot <= 0.03f, W, $"boot off the skis {worstBoot:0.000} m at {worstBootAt}");
            s_Check(worstTip >= 0f, W, $"a pole tip under the snow: {worstTip:0.000} m at {worstTipAt}");
            s_Check(maxRoll <= SkiCarrierRules.MaxLeanDeg + 1e-3f, W, $"stack roll {maxRoll:0.00} deg past the cap");
            s_Check(worstFlat < 0.1f, W, $"no lean: the skis {worstFlat:0.000} deg off the terrain");
            s_Check(worstSkiLift >= -0.04f, W, $"a ski edge {-worstSkiLift:0.000} m deep with the lift at {worstSkiLiftAt}");
            s_Check(worstSkiLift >= worstSki, W, "the lift never sinks a ski deeper");
            Report.Add($"SC-12 boots: worst {worstBoot:0.000} m off the ski plane ({worstBootAt}); pole tips: lowest {worstTipNoLean:0.000} m above the " +
                       $"snow with no lean, {worstTip:0.000} m with the lean ({worstTipAt}); stack roll max {maxRoll:0.0} deg; inside ski edge " +
                       $"{worstSkiLift:0.000} m with the lift ({worstSkiLiftAt}), {worstSki:0.000} m without ({worstSkiAt})");
        }

        /// <summary>SC-15 gear colors: GearColorIndex replays MeshColorSystem's pick (seed 0, the slot's one-color state, is variation 5);
        /// 100 riders give at least 5 of the 6 worn colors on the skis or board and on the poles; the pick is uniform over 65,536 hashes
        /// (each color within 2 points of 1/6); the seed is a pure function of the hash; the poles pick independently of the skis.</summary>
        private static void Sc15GearColors()
        {
            const string W = "skicarrier/SC-15";
            // Seed 0 (every gear entity in the 2026-12-04 slot) replays to variation 5, orange (0.95, 0.40, 0.05): the slot photos show
            // red-orange gear in dim light, consistent with it. A regression pin for the replay, not a field measurement.
            s_Check(SkiCarrierRules.GearColorIndex(0, SkiCarrierRules.GearColorCount) == 5, W, "seed 0 replays to variation 5");
            var gear = new HashSet<int>();
            var poles = new HashSet<int>();
            int same = 0;
            for (int i = 0; i < 100; i++)
            {
                uint h = SkiCarrierRules.SkierHash((ushort)(i * 641 + 17), (short)(i * 37));
                SkiLine a = SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(h), h), b = SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(h), h);
                s_Check(a.GearSeed == b.GearSeed && a.PoleSeed == b.PoleSeed, W, "seed stable per hash");
                int g = SkiCarrierRules.GearColorIndex(a.GearSeed, SkiCarrierRules.GearColorCount);
                int p = SkiCarrierRules.GearColorIndex(a.PoleSeed, SkiCarrierRules.GearColorCount);
                gear.Add(g);
                poles.Add(p);
                if (g == p)
                    same++;
            }
            s_Check(gear.Count >= 5, W, $"100 riders: {gear.Count} skis / board colors");
            s_Check(poles.Count >= 5, W, $"100 riders: {poles.Count} pole colors");
            s_Check(same < 40, W, $"poles independent of the skis: {same} of 100 match");
            var counts = new int[SkiCarrierRules.GearColorCount];
            for (uint h = 0; h < 65536; h++)
                counts[SkiCarrierRules.GearColorIndex(SkiCarrierRules.GearSeedOf(h * 2654435761u, SkiCarrierRules.GearSaltSkisOrBoard),
                    SkiCarrierRules.GearColorCount)]++;
            string dist = "";
            foreach (int c in counts)
            {
                s_Check(math.abs(c / 65536f - 1f / SkiCarrierRules.GearColorCount) < 0.02f, W, $"color share {c / 65536f:0.000}");
                dist += $"{c / 65536f:P1} ";
            }
            Report.Add($"SC-15 colors: 100 riders {gear.Count} skis/board + {poles.Count} pole colors, {same} same; shares {dist.Trim()}");
        }

        /// <summary>SC-16 the board on the terrain: at every fall line 0..35 deg, travel 0..90 deg off it either way and lean -25..25 deg,
        /// the board's base outline (cs2_bldg BOARD_STATIONS: the widest edges +-0.146 at +-0.60 m, the waist, the nose and tail kicks to
        /// +-0.775 m) against the terrain plane, with the production lift (BoardLift). Gates: no lean on any cross slope = flat on the snow
        /// within 0.005 m; nose and tail always above the snow; no edge deeper than 0.035 m (a carved edge in the snow). The worst case
        /// with and without the lift goes to the report.</summary>
        private static void Sc16BoardEdges()
        {
            const string W = "skicarrier/SC-16";
            float tilt = math.radians(SkiCarrierRules.BoardTiltDeg);
            // (along m, half width m, kick m) from BOARD_STATIONS (s / L, hw, kick), L = 1.55; s 0.5 = the waist.
            float3[] st =
            {
                new float3(-0.775f, 0.070f, 0.050f), new float3(-0.721f, 0.128f, 0.030f), new float3(-0.6045f, 0.146f, 0f),
                new float3(0f, 0.124f, 0f), new float3(0.6045f, 0.146f, 0f), new float3(0.721f, 0.128f, 0.030f), new float3(0.775f, 0.070f, 0.050f),
            };
            float worstEdge = float.MaxValue, worstEdgeNoLift = float.MaxValue, worstEnd = float.MaxValue, worstFlat = 0f, maxLift = 0f;
            string worstEdgeAt = "", worstEndAt = "", worstNoLiftAt = "";
            foreach (float slope in s_Slopes)
                foreach (float trav in s_Traverses)
                    for (float lean = -25f; lean <= 25.01f; lean += 5f)
                    {
                        PoseOn(slope, trav, lean, tilt, out _, out float3 sf, out float3 su, out float3 n, out float roll, out float cross);
                        float lift = SkiCarrierRules.BoardLift(roll - cross);
                        maxLift = math.max(maxLift, lift);
                        float3 side = math.cross(su, sf);
                        float lowFlat = float.MaxValue;
                        foreach (float3 s in st)
                            foreach (float sg in new[] { -1f, 1f })
                            {
                                float3 p = sf * s.x + side * (sg * s.y) + su * s.z;
                                float h0 = math.dot(p, n), h = h0 + lift;   // the lift runs along the terrain normal
                                bool end = math.abs(s.x) > 0.75f;   // the nose and tail tips; the kick start (0.72) is still edge
                                if (lean == 0f && s.z == 0f)
                                    lowFlat = math.min(lowFlat, h);
                                if (end)
                                {
                                    if (h < worstEnd)
                                    {
                                        worstEnd = h;
                                        worstEndAt = $"slope {slope} traverse {trav} lean {lean}";
                                    }
                                    continue;
                                }
                                if (h < worstEdge)
                                {
                                    worstEdge = h;
                                    worstEdgeAt = $"slope {slope} traverse {trav} lean {lean} at ({s.x:0.00}, {sg * s.y:0.000})";
                                }
                                if (h0 < worstEdgeNoLift)
                                {
                                    worstEdgeNoLift = h0;
                                    worstNoLiftAt = $"slope {slope} traverse {trav} lean {lean}";
                                }
                            }
                        if (lean == 0f && math.abs(math.degrees(cross)) <= SkiCarrierRules.MaxLeanDeg)
                            worstFlat = math.max(worstFlat, math.abs(lowFlat));
                    }
            s_Check(worstFlat <= 0.005f, W, $"no lean: the board {worstFlat:0.000} m off the snow");
            s_Check(worstEnd >= 0f, W, $"nose / tail under the snow: {worstEnd:0.000} m at {worstEndAt}");
            s_Check(worstEdge >= -0.035f, W, $"an edge {-worstEdge:0.000} m deep at {worstEdgeAt}");
            s_Check(maxLift <= SkiCarrierRules.BoardLiftMaxM + 1e-6f, W, $"lift {maxLift:0.000} m");
            Report.Add($"SC-16 board: worst edge {worstEdge:0.000} m vs the snow with the lift ({worstEdgeAt}), {worstEdgeNoLift:0.000} m without " +
                       $"({worstNoLiftAt}); nose / tail lowest {worstEnd:0.000} m ({worstEndAt}); no lean flat within {worstFlat:0.0000} m; lift max {maxLift:0.000} m");
        }

        /// <summary>SC-13 the board roles: BoarderShare of 196,608 hashes board (within 1 point), GoofyShare of those goofy (within 2
        /// points), the boarder share the same in every tier (within 2 points), stable per hash.</summary>
        private static void Sc13Boarders()
        {
            const string W = "skicarrier/SC-13";
            int n = 0, boarders = 0, goofy = 0;
            var perTier = new int[SkiCarrierRules.TierCount];
            var perTierBoard = new int[SkiCarrierRules.TierCount];
            for (uint pr = 0; pr < 65536; pr += 1)
                for (short bd = 0; bd < 3; bd++)
                {
                    uint h = SkiCarrierRules.SkierHash((ushort)pr, (short)(bd * 977));
                    byte b = SkiCarrierRules.BoardOf(h);
                    byte t = SkiCarrierRules.TierOf(h);
                    n++;
                    perTier[t]++;
                    if (b != SkiCarrierRules.BoardNone)
                    {
                        boarders++;
                        perTierBoard[t]++;
                        if (b == SkiCarrierRules.BoardGoofy)
                            goofy++;
                    }
                    if (pr % 4096 == 0)
                        s_Check(SkiCarrierRules.LineFor(t, h).Board == b, W, "LineFor carries BoardOf");
                }
            float share = boarders / (float)n, gshare = goofy / (float)math.max(1, boarders);
            s_Check(math.abs(share - SkiCarrierRules.BoarderShare) < 0.01f, W, $"boarder share {share:0.0000}");
            s_Check(math.abs(gshare - SkiCarrierRules.GoofyShare) < 0.02f, W, $"goofy share {gshare:0.0000}");
            for (int t = 0; t < SkiCarrierRules.TierCount; t++)
                s_Check(math.abs(perTierBoard[t] / (float)perTier[t] - SkiCarrierRules.BoarderShare) < 0.02f, W, $"tier {t} boarder share {perTierBoard[t] / (float)perTier[t]:0.0000} of {perTier[t]}");
            Report.Add($"SC-13 boarders {share:P1}, goofy {gshare:P1} of them");
        }

        /// <summary>SC-14 the body frame: no pitch and no yaw is S1a's LookRotation; the tilt alone on flat snow tips the up 7 deg toward the
        /// travel; the lean's side survives the tilt; a regular boarder faces the right of the travel, a goofy one the left; the board mesh
        /// yaw is 0 / 180 deg.</summary>
        private static void Sc14BodyFrame()
        {
            const string W = "skicarrier/SC-14";
            float3 fwd = math.normalize(new float3(0.6f, 0f, 0.8f));
            float3 up = math.normalize(new float3(0.24f, 1f, -0.18f) - fwd * math.dot(new float3(0.24f, 1f, -0.18f), fwd));
            quaternion a = SkiCarrierRules.BodyRotation(fwd, up, 0f, SkiCarrierRules.BodySlopeShare, 0f, 0f);
            quaternion b = quaternion.LookRotationSafe(fwd, up);
            s_Check(math.abs(math.dot(a.value, b.value)) > 0.99999f, W, "pitch 0 yaw 0 = LookRotation");
            float tilt = math.radians(SkiCarrierRules.ForwardTiltDeg);
            quaternion t = SkiCarrierRules.BodyRotation(new float3(0f, 0f, 1f), new float3(0f, 1f, 0f), 0f, SkiCarrierRules.BodySlopeShare, tilt, 0f);
            float3 tu = math.mul(t, new float3(0f, 1f, 0f));
            s_Check(math.abs(math.degrees(math.acos(tu.y)) - SkiCarrierRules.ForwardTiltDeg) < 0.01f && tu.z > 0f, W, $"tilt: up {tu}");
            float l = math.radians(20f);
            quaternion tl = SkiCarrierRules.BodyRotation(new float3(0f, 0f, 1f), new float3(math.sin(l), math.cos(l), 0f), math.radians(20f),
                SkiCarrierRules.BodySlopeShare, tilt, 0f);
            float3 tlu = math.mul(tl, new float3(0f, 1f, 0f));
            s_Check(tlu.x > 0.3f && tlu.z > 0.1f, W, $"lean right + forward pitch both kept: up {tlu}");
            quaternion reg = SkiCarrierRules.BodyRotation(new float3(0f, 0f, 1f), new float3(0f, 1f, 0f), 0f, 0f, 0f,
                SkiCarrierRules.BoardYawRad(SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardBodyYawDeg));
            quaternion goo = SkiCarrierRules.BodyRotation(new float3(0f, 0f, 1f), new float3(0f, 1f, 0f), 0f, 0f, 0f,
                SkiCarrierRules.BoardYawRad(SkiCarrierRules.BoardGoofy, SkiCarrierRules.BoardBodyYawDeg));
            s_Check(math.mul(reg, new float3(0f, 0f, 1f)).x > 0.99f, W, "regular faces +x (right of the travel)");
            s_Check(math.mul(goo, new float3(0f, 0f, 1f)).x < -0.99f, W, "goofy faces -x (left of the travel)");
            s_Check(SkiCarrierRules.BoardYawRad(SkiCarrierRules.BoardNone, 90f) == 0f, W, "skis: no yaw");
            s_Check(SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardRegular, false) == 0f &&
                    math.abs(SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardGoofy, false) - math.PI) < 1e-6f &&
                    math.abs(SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardGoofy, true) - 2f * math.PI) < 1e-6f, W, "board mesh yaw");
        }

        // ---------------------------------------------------------------- SC-P

        private static void ScPerf()
        {
            const string W = "skicarrier/SC-P";
            float2[] sCenter = SBendCenter(out Func<int, float> sWidth);
            UniformSpine spine = SpineOf(Corridor(sCenter, sWidth), sCenter[0], out _);
            if (spine.Pos == null)
            {
                s_Check(false, W, "no spine");
                return;
            }
            const int carriers = 1000, frames = 120;
            var lines = new SkiLine[carriers];
            var s = new float[carriers];
            SkiPath path = FullPath(ref spine);
            for (int i = 0; i < carriers; i++)
            {
                uint h = math.hash(new uint2((uint)i, 11u));
                lines[i] = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(h), h), SkiCarrierRules.UsableRef(spine.Half));
                s[i] = (i * 7.3f) % spine.LengthM;
            }
            float sink = 0f;
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < frames; f++)
                for (int i = 0; i < carriers; i++)
                {
                    SkiPose p = SkiCarrierRules.Pose(ref spine, lines[i], path, s[i]);
                    s[i] = SkiCarrierRules.Advance(s[i], 1f / 60f, p);
                    if (s[i] > path.SEnd)
                        s[i] = 0f;
                    sink += p.Up.x;
                }
            double perFrameMs = sw.Elapsed.TotalMilliseconds / frames;
            s_Check(!float.IsNaN(sink), W, "NaN pose");
            s_Check(perFrameMs < 10.0, W, $"1,000 carriers cost {perFrameMs:0.000} ms per frame managed (sanity bound 10 ms)");
            Report.Add($"SC-P 1,000 carriers: {perFrameMs:0.000} ms per frame (managed .NET, one thread, no Burst; upper bound of the worker-thread job)");
        }
    }
}
