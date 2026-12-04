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
//         ski plane, slopes 0 to 35 deg; the pole tips against the terrain go to the report.
// - SC-13 board roles: 25 % boarders, 35 % of them goofy, the same share in every tier.
// - SC-14 the body frame: pitch 0 / yaw 0 = LookRotation, the tilt tips the up 7 deg forward, the lean survives, regular faces right.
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
            ScPerf();
            s_Check = null;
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
                    if (!SkiCarrierRules.InsidePolygon(p, outline))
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

        /// <summary>The terrain plane falling along +z at slope deg (downhill ahead), as the two 1.5 m probes and its unit normal.</summary>
        private static void Slope(float slopeDeg, out float3 behind, out float3 ahead, out float3 normal)
        {
            float t = math.tan(math.radians(slopeDeg));
            behind = new float3(0f, SkiCarrierRules.SlopeProbeM * t, -SkiCarrierRules.SlopeProbeM);
            ahead = new float3(0f, -SkiCarrierRules.SlopeProbeM * t, SkiCarrierRules.SlopeProbeM);
            normal = math.normalize(new float3(0f, 1f, t));
        }

        /// <summary>SC-12 the boot oracle: at the production tilt (7 deg) and slope share, for slopes 0..35 deg and leans -25..25 deg, the
        /// boot soles (toe +0.15, heel -0.12, at the skis' boot points x +-0.10) stay within 0.03 m of the ski top plane (the skis are
        /// edged by the lean, SkisAxes). The pole tips (authored at (-0.08 fwd, +-0.34 lat, 0.03 up) in the body frame) are measured
        /// against the TERRAIN: the margin goes to the report (the inside tip of a hard turn digs in through the lean, not the tilt).</summary>
        private static void Sc12BootOracle()
        {
            const string W = "skicarrier/SC-12";
            float3 fwdH = new float3(0f, 0f, 1f);
            float tilt = math.radians(SkiCarrierRules.ForwardTiltDeg);
            float worstBoot = 0f, worstTipNoLean = float.MaxValue, worstTip = float.MaxValue;
            string worstBootAt = "", worstTipAt = "";
            foreach (float slope in new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f })
            {
                Slope(slope, out float3 behind, out float3 ahead, out float3 n);
                float down = SkiCarrierRules.SlopeDown(behind, ahead);
                s_Check(math.abs(math.degrees(down) - slope) < 0.01f, W, $"SlopeDown {math.degrees(down):0.00} at {slope}");
                for (float lean = -25f; lean <= 25.01f; lean += 5f)
                {
                    float l = math.radians(lean);
                    float3 up = new float3(math.sin(l), math.cos(l), 0f);
                    quaternion body = SkiCarrierRules.BodyRotation(fwdH, up, down, SkiCarrierRules.BodySlopeShare, tilt, 0f);
                    SkiCarrierRules.SkisAxes(behind, ahead, up, out float3 sf, out float3 su);
                    foreach (float x in new[] { -0.10f, 0.10f })
                        foreach (float z in new[] { 0.15f, 0f, -0.12f })
                        {
                            float d = math.abs(math.dot(math.mul(body, new float3(x, 0f, z)), su));
                            if (d > worstBoot)
                            {
                                worstBoot = d;
                                worstBootAt = $"slope {slope} lean {lean} boot ({x}, {z})";
                            }
                        }
                    foreach (float x in new[] { -0.34f, 0.34f })
                    {
                        float h = math.dot(math.mul(body, new float3(x, 0.03f, -0.08f)), n);   // above the terrain plane
                        if (h < worstTip)
                        {
                            worstTip = h;
                            worstTipAt = $"slope {slope} lean {lean} tip x {x}";
                        }
                        if (lean == 0f)
                            worstTipNoLean = math.min(worstTipNoLean, h);
                    }
                }
            }
            s_Check(worstBoot <= 0.03f, W, $"boot off the skis {worstBoot:0.000} m at {worstBootAt}");
            s_Check(worstTipNoLean >= 0f, W, $"a pole tip under the snow with no lean: {worstTipNoLean:0.000} m");
            Report.Add($"SC-12 boots: worst {worstBoot:0.000} m off the ski plane ({worstBootAt}); pole tips: lowest {worstTipNoLean:0.000} m above the " +
                       $"snow with no lean, {worstTip:0.000} m with the lean ({worstTipAt})");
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
