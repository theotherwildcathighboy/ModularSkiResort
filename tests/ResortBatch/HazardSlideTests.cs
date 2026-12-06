// Avalanche slides (1.1 T354b, T354-DESIGN section 2.3, DECISIONS 807 call 1 = B): the pure rules of HazardSlideRules and the storm
// normalization (fix-check N2, N3). Where-tags `hazard/AV-Sn`. Oracles are literal hand values.
//   AV-S1   Gate order: switches, the city's Natural disasters, coverage, the window (05:00 to the 07:00 pass), the day's decision, debris,
//           danger, occupancy last (occupied waits; at the 07:00 pass the day is skipped).
//   AV-S2   MarksDay: only Roll and SkipDay make the day's decision (Low asks again at the next window pass).
//   AV-S3   Chance: 0.5 x (H - 0.40) / 0.60, clamped; NaN and H under 0.40 give 0. The frequency option acts through H only (fix check L11).
//   AV-S4   Dice: deterministic from saved facts, in [0, 1), uniform enough (mean, quartile share), neighbors differ (Fmix32).
//   AV-S5   Clear times: 12 h with a patrol building, 36 h without.
//   AV-S6   Runout: the samples and the end (first 30 m window under grade 0.18, at least 30 m, at most 300 m, never past the end).
//   AV-S7   FateOf: the Welcome Sign and sub-buildings are spared; a building with a rider of ours at it is Occupied (the slide waits);
//           any other building in the corridor is destroyed (the order: custody first).
//   AV-S8   Corridor geometry: circle and chord against the widened runout; the half width.
//   AV-S9   The debris span in cm (clamped to the trail).
//   AV-S10  Fix-check N2: the storm scale normalizes the year's fresh snow by the table length (a table twice as long gives the same scale).
//   AV-S11  Fix-check N3: StormRefYearFresh sweep over the four fixture climates (INFO lines); the shipped value meets every target.
//   AV-S12  The runout window mirrors TrailRules.GradeWindowM (source read: ResortBatch does not link TrailRules).
//   AV-S13  The destroy order, a source gate: vanilla Damage + Destroy events are made in ONE place (SkiHazardSystem.Slide.cs), after the
//           occupancy check (RidersAt, CarriersOn, FateOf) and in the order debris, lift close, buildings.
//   AV-S14  Critique H1: the oriented footprint against the corridor (a long building is hit by its rectangle, not a half-diagonal
//           circle), the corridor bounds prefilter, the distance to the center line.
//   AV-S15  Critique H1: the targets (ours first, then the nearest, at most 3), vanilla's indestructible skip (structural integrity
//           >= 1e8, the spawnable-level integrity), FateOf spares an indestructible building.
// The lift side (debris close, timed wait) is LiftBatch LD-H-7 / LD-H-8; the saved fields are SaveBatch SL-LS4 / SL-HZ5 / SL-HZ6.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class HazardSlideTests
    {
        private const string Tag = "hazard/";
        private const string ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const string ModDir = "mod/SkiResortMod";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Gate();
            Chance();
            Dice();
            Runout();
            Fate();
            Corridor();
            Span();
            Normalization();
            RefSweep();
            Mirror();
            DestroyOrder();
            Footprint();
            TargetsAndSkips();
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S14, S15

        private static void Footprint()
        {
            float2[] line = { new float2(0f, 0f), new float2(0f, 100f) };
            HazardSlideRules.Footprint(new float3(50f, 0f, 50f), quaternion.identity, new float2(-10f), new float2(10f), out float2 a, out float2 b,
                                       out float2 c, out float2 d);
            Check(!HazardSlideRules.QuadInCorridor(line, 30f, a, b, c, d) && HazardSlideRules.QuadInCorridor(line, 45f, a, b, c, d), "AV-S14",
                  "a square 40 m from the line: out at half width 30, in at 45");
            // a long thin building (200 m x 4 m) centered 80 m beside the line: along x it reaches the line, turned 90 degrees it does not
            float2 lo = new float2(-100f, -2f), hi = new float2(100f, 2f);
            HazardSlideRules.Footprint(new float3(80f, 0f, 50f), quaternion.identity, lo, hi, out a, out b, out c, out d);
            Check(HazardSlideRules.QuadInCorridor(line, 5f, a, b, c, d), "AV-S14", "a long building across the line is not hit");
            HazardSlideRules.Footprint(new float3(80f, 0f, 50f), quaternion.RotateY(math.PI / 2f), lo, hi, out a, out b, out c, out d);
            Check(!HazardSlideRules.QuadInCorridor(line, 5f, a, b, c, d), "AV-S14",
                  "the same building turned along the line (78-82 m away) is hit: the footprint does not turn with the rotation");
            Check(HazardSlideRules.CircleInCorridor(line, 5f, new float2(80f, 50f), math.length(new float2(100f, 2f))), "AV-S14",
                  "setup: the old half-diagonal circle would have hit it");
            HazardSlideRules.Footprint(new float3(0f, 0f, 50f), quaternion.identity, new float2(-1f), new float2(1f), out a, out b, out c, out d);
            Check(HazardSlideRules.QuadInCorridor(line, 0f, a, b, c, d) && HazardSlideRules.QuadInCorridor(new[] { new float2(0f, 50f) }, 0f, a, b, c, d),
                  "AV-S14", "a footprint on the line (or around a one-point runout) is not hit");
            HazardSlideRules.CorridorBounds(line, 10f, out float2 blo, out float2 bhi);
            Check(blo.Equals(new float2(-10f, -10f)) && bhi.Equals(new float2(10f, 110f)), "AV-S14", "corridor bounds != the runout's box + margin");
            Check(Near(HazardSlideRules.PolylineDist2(line, new float2(3f, 50f)), 9.0, 1e-4) &&
                  float.IsPositiveInfinity(HazardSlideRules.PolylineDist2(null, float2.zero)), "AV-S14", "distance to the center line");
        }

        private static void TargetsAndSkips()
        {
            int[] t = HazardSlideRules.Targets(new[] { false, true, false, false }, new[] { 1f, 50f, 0.5f, 9f }, 4, 3);
            Check(t.Length == 3 && t[0] == 1 && t[1] == 2 && t[2] == 0, "AV-S15", "targets are not ours first, then the nearest, at most 3");
            Check(HazardSlideRules.Targets(new bool[0], new float[0], 0, 3).Length == 0 &&
                  HazardSlideRules.Targets(new[] { true, true }, new[] { 4f, 4f }, 2, 3).Length == 2, "AV-S15", "fewer candidates than the cap");
            Check(HazardSlideRules.MaxBuildingsPerSlide == 3, "AV-S15", "the cap is not 3 buildings a slide");
            Check(HazardSlideRules.BuildingIntegrity(3, 9f, 1f, 2f, 3f, 4f, 5f) == 3f && HazardSlideRules.BuildingIntegrity(-1, 9f, 1f, 2f, 3f, 4f, 5f) == 9f &&
                  HazardSlideRules.BuildingIntegrity(6, 9f, 1f, 2f, 3f, 4f, 5f) == 9f, "AV-S15", "integrity by level != vanilla's GetStructuralIntegrity");
            Check(HazardSlideRules.Indestructible(1e8f) && HazardSlideRules.Indestructible(float.PositiveInfinity) &&
                  !HazardSlideRules.Indestructible(9.9e7f) && !HazardSlideRules.Indestructible(float.NaN), "AV-S15", "the 1e8 skip");
            Check(HazardSlideRules.FateOf(false, false, false, 0, true) == SlideBuildingFate.Spare &&
                  HazardSlideRules.FateOf(false, false, true, 2, true) == SlideBuildingFate.Spare, "AV-S15", "an indestructible building is a target");
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static bool Near(double a, double b, double eps) => Math.Abs(a - b) <= eps;

        // ------------------------------------------------------------------------------------------------------------------------ AV-S1, S2, S5

        private static SlideGate G(bool on = true, bool av = true, bool dis = true, bool cov = false, double hour = 5.0, bool rolled = false,
                                   bool debris = false, double h = 0.8, bool occ = false) =>
            HazardSlideRules.Gate(on, av, dis, cov, hour, rolled, debris, h, occ);

        private static void Gate()
        {
            Check(G() == SlideGate.Roll, "AV-S1", "every gate open does not roll");
            Check(G(on: false) == SlideGate.SwitchOff && G(av: false) == SlideGate.SwitchOff, "AV-S1", "a switch off rolls");
            Check(G(dis: false) == SlideGate.DisastersOff && G(dis: false, cov: true, hour: 12) == SlideGate.DisastersOff, "AV-S1",
                  "Natural disasters off is not the first gate after the switches");
            Check(G(cov: true) == SlideGate.Covered, "AV-S1", "a covered trail rolls");
            Check(G(hour: 4.99) == SlideGate.NotNow && G(hour: 8.0) == SlideGate.NotNow && G(hour: 7.99) == SlideGate.Roll &&
                  G(hour: 6.0) == SlideGate.Roll, "AV-S1", "the window is not 05:00 up to 08:00");
            Check(G(rolled: true) == SlideGate.Rolled && G(debris: true) == SlideGate.Debris, "AV-S1", "rolled today / debris");
            Check(G(h: 0.39) == SlideGate.Low && G(h: double.NaN) == SlideGate.Low && G(h: 0.40) == SlideGate.Roll, "AV-S1", "the 0.40 floor");
            Check(G(occ: true) == SlideGate.Wait && G(occ: true, hour: 6.5) == SlideGate.Wait && G(occ: true, hour: 7.0) == SlideGate.SkipDay,
                  "AV-S1", "occupied: waits at 05:00 / 06:00, skips the day at the 07:00 pass");
            Check(G(occ: true, h: 0.2) == SlideGate.Low && G(occ: true, rolled: true) == SlideGate.Rolled, "AV-S1",
                  "occupancy is not the last gate (it is read only when the trail would roll)");
            Check(HazardSlideRules.MarksDay(SlideGate.Roll) && HazardSlideRules.MarksDay(SlideGate.SkipDay) &&
                  !HazardSlideRules.MarksDay(SlideGate.Low) && !HazardSlideRules.MarksDay(SlideGate.Wait) &&
                  !HazardSlideRules.MarksDay(SlideGate.NotNow) && !HazardSlideRules.MarksDay(SlideGate.DisastersOff), "AV-S2",
                  "MarksDay is not Roll + SkipDay only");
            Check(HazardSlideRules.ClearHours(true) == 12.0 && HazardSlideRules.ClearHours(false) == 36.0, "AV-S5", "clear times != 12 / 36 h");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S3, S4

        private static void Chance()
        {
            Check(HazardSlideRules.Chance(0.40) == 0.0 && HazardSlideRules.Chance(0.2) == 0.0, "AV-S3", "H <= 0.40 has a chance");
            Check(Near(HazardSlideRules.Chance(1.0), 0.5, 1e-12) && Near(HazardSlideRules.Chance(0.7), 0.25, 1e-12), "AV-S3",
                  "H 1.0 / 0.7 != 0.5 / 0.25");
            Check(Near(HazardSlideRules.Chance(1.5), 0.5, 1e-12) && HazardSlideRules.Chance(double.NaN) == 0.0, "AV-S3",
                  "H over 1 not saturated, or NaN has a chance");
            // fix check L11: the frequency option is in H only; at H 1.0 a slide is no longer certain at 200 %
            Check(HazardSlideRules.Chance(AvalancheRules.Danger(1f, 0.35, 0.0, 100)) == 0.0 &&
                  Near(HazardSlideRules.Chance(AvalancheRules.Danger(1f, 0.35, 0.0, 200)), 0.25, 1e-9) &&
                  Near(HazardSlideRules.Chance(AvalancheRules.Danger(1f, 1.0, 0.0, 200)), 0.5, 1e-12), "AV-S3",
                  "the frequency does not act through H alone, or 200 % at H 1.0 is a certain slide");
        }

        private static void Dice()
        {
            double a = HazardSlideRules.Dice(123456, -98765, 4711), b = HazardSlideRules.Dice(123456, -98765, 4711);
            Check(a == b && a >= 0.0 && a < 1.0, "AV-S4", "the dice are not deterministic in [0, 1)");
            Check(HazardSlideRules.Dice(123457, -98765, 4711) != a && HazardSlideRules.Dice(123456, -98765, 4712) != a, "AV-S4",
                  "a neighbor top or the next day rolls the same dice");
            double sum = 0;
            int low = 0, n = 10000;
            for (int d = 0; d < n; d++)
            {
                double x = HazardSlideRules.Dice(50000, 70000, d);
                sum += x;
                if (x < 0.25)
                    low++;
            }
            Check(Near(sum / n, 0.5, 0.02) && Near(low / (double)n, 0.25, 0.02), "AV-S4",
                  "the dice are not uniform over 10,000 days: mean " + (sum / n) + ", share under 0.25 " + (low / (double)n));
            Check(HazardSlideRules.Slides(1.0, 50000, 70000, 3) == (HazardSlideRules.Dice(50000, 70000, 3) < 0.5), "AV-S4",
                  "Slides is not dice < chance");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S6

        private static float[] Heights(float[] s, Func<float, float> y)
        {
            var h = new float[s.Length];
            for (int i = 0; i < s.Length; i++)
                h[i] = y(s[i]);
            return h;
        }

        private static void Runout()
        {
            float[] s = HazardSlideRules.RunoutSamples(100f, 500f);
            Check(s.Length == 67 && s[0] == 100f && s[66] == 430f, "AV-S6", "samples 100..430 m every 5 m != 67 (got " + s.Length + ")");
            Check(HazardSlideRules.RunoutSamples(100f, 100f).Length == 0 && HazardSlideRules.RunoutSamples(-1f, 100f).Length == 0, "AV-S6",
                  "a start zone at the trail's end (or a bad one) has samples");
            // steep (grade 0.5) to 200 m, then 0.1: the first 30 m window under 0.18 starts at 195 m, so the runout ends at 225 m
            float end = HazardSlideRules.RunoutEnd(100f, 500f, Heights(s, x => x < 200f ? -0.5f * (x - 100f) : -50f - 0.1f * (x - 200f)));
            Check(Near(end, 225.0, 1e-3), "AV-S6", "steep then flat: end " + end + " != 225 m");
            Check(HazardSlideRules.RunoutEnd(100f, 500f, Heights(s, x => -0.5f * x)) == 400f, "AV-S6", "all steep: end != 300 m below (400 m)");
            Check(HazardSlideRules.RunoutEnd(100f, 500f, Heights(s, x => 0f)) == 130f, "AV-S6", "flat at once: end != the 30 m minimum (130 m)");
            Check(HazardSlideRules.RunoutEnd(100f, 500f, Heights(s, x => float.NaN)) == 400f, "AV-S6", "NaN heights: end != the maximum");
            Check(HazardSlideRules.RunoutEnd(100f, 110f, Heights(HazardSlideRules.RunoutSamples(100f, 110f), x => 0f)) == 110f &&
                  HazardSlideRules.RunoutEnd(100f, 100f, null) == 100f, "AV-S6", "a short trail: the runout passes its end");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S7, S8, S9

        private static void Fate()
        {
            Check(HazardSlideRules.FateOf(true, false, false, 0) == SlideBuildingFate.Spare && HazardSlideRules.FateOf(true, false, false, 3) ==
                  SlideBuildingFate.Spare, "AV-S7", "the Welcome Sign is not spared");
            Check(HazardSlideRules.FateOf(false, true, false, 0) == SlideBuildingFate.Spare, "AV-S7", "a sub-building is not spared");
            Check(HazardSlideRules.FateOf(false, true, true, 0) == SlideBuildingFate.Destroy && HazardSlideRules.FateOf(false, false, false, 0) ==
                  SlideBuildingFate.Destroy, "AV-S7", "an empty station / building in the path is not destroyed");
            Check(HazardSlideRules.FateOf(false, false, false, 1) == SlideBuildingFate.Occupied && HazardSlideRules.FateOf(false, true, true, 2) ==
                  SlideBuildingFate.Occupied, "AV-S7", "a building with a rider of ours at it is not Occupied (custody first)");
        }

        private static void Corridor()
        {
            float2[] line = { new float2(0f, 0f), new float2(0f, 100f) };
            Check(!HazardSlideRules.CircleInCorridor(line, 30f, new float2(40f, 50f), 5f) &&
                  HazardSlideRules.CircleInCorridor(line, 30f, new float2(40f, 50f), 15f), "AV-S8", "a circle beside the runout");
            Check(!HazardSlideRules.CircleInCorridor(line, 30f, new float2(0f, 140f), 5f) &&
                  HazardSlideRules.CircleInCorridor(line, 30f, new float2(0f, 125f), 5f), "AV-S8", "a circle past the runout's end");
            Check(HazardSlideRules.CircleInCorridor(new[] { new float2(10f, 10f) }, 20f, new float2(10f, 35f), 6f) &&
                  !HazardSlideRules.CircleInCorridor(new[] { new float2(10f, 10f) }, 20f, new float2(10f, 40f), 6f), "AV-S8", "a one-point runout");
            Check(!HazardSlideRules.CircleInCorridor(null, 30f, float2.zero, 5f) && !HazardSlideRules.ChordInCorridor(new float2[0], 30f, float2.zero,
                  new float2(1f, 1f)), "AV-S8", "no runout touches something");
            Check(HazardSlideRules.ChordInCorridor(line, 30f, new float2(-100f, 50f), new float2(100f, 50f)), "AV-S8", "a crossing chord");
            Check(!HazardSlideRules.ChordInCorridor(line, 30f, new float2(35f, 0f), new float2(35f, 100f)) &&
                  HazardSlideRules.ChordInCorridor(line, 30f, new float2(25f, 0f), new float2(25f, 100f)), "AV-S8", "a parallel chord");
            Check(!HazardSlideRules.ChordInCorridor(line, 30f, new float2(40f, -100f), new float2(100f, -100f)), "AV-S8", "a far chord");
            Check(HazardSlideRules.CorridorHalfWidth(40f) == 40f && HazardSlideRules.CorridorHalfWidth(float.NaN) == 20f &&
                  HazardSlideRules.CorridorHalfWidth(-5f) == 20f, "AV-S8", "half width != width / 2 + 20 m");
        }

        private static void Span()
        {
            HazardSlideRules.SpanCm(100f, 225f, 500f, out int a, out int b);
            Check(a == 10000 && b == 22500, "AV-S9", "span 100..225 m != 10000..22500 cm");
            HazardSlideRules.SpanCm(-5f, 600f, 500f, out a, out b);
            Check(a == 0 && b == 50000, "AV-S9", "the span is not clamped to the trail");
            HazardSlideRules.SpanCm(200f, 150f, 500f, out a, out b);
            Check(a == 20000 && b == 20000, "AV-S9", "an end above the start is not an empty span");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S10, S11

        private static void Normalization()
        {
            Check(Near(AvalancheRules.PerReferenceYear(24.0, 576), 12.0, 1e-12) && Near(AvalancheRules.PerReferenceYear(24.0, 288), 24.0, 1e-12) &&
                  AvalancheRules.PerReferenceYear(24.0, 0) == 24.0, "AV-S10", "PerReferenceYear is not fresh x 288 / table hours");
            Check(AvalancheRules.StormScaleOf(24.0, 576) == 1.0 && Near(AvalancheRules.StormScaleOf(24.0, 288), 0.5, 1e-12), "AV-S10",
                  "StormScaleOf does not normalize by the table length");
            string hi = Path.Combine(ClimateDir, "R2cgHighTopCalibratedClimate.csv");
            if (!Check(File.Exists(hi), "AV-S10", "fixture missing: " + hi))
                return;
            HazardTests.ReadClimate(hi, out float[] t, out float[] p);
            float[] t2 = Twice(t), p2 = Twice(p);
            AvalancheRules.ReplayResult one = AvalancheRules.ReplaySeason(t, p, 1642f, 0f, 0.01f, 0f, 1f, 100, false);
            AvalancheRules.ReplayResult two = AvalancheRules.ReplaySeason(t2, p2, 1642f, 0f, 0.01f, 0f, 1f, 100, false);
            Check(Near(two.YearFresh, 2 * one.YearFresh, 1e-3) && Near(two.StormScale, one.StormScale, 1e-9) && one.StormScale < 1.0, "AV-S10",
                  "the r2c-g table twice: scale " + two.StormScale + " != " + one.StormScale + " (N2: a longer year must not shrink the storms)");
        }

        private static float[] Twice(float[] a)
        {
            var r = new float[a.Length * 2];
            Array.Copy(a, r, a.Length);
            Array.Copy(a, 0, r, a.Length, a.Length);
            return r;
        }

        private static readonly (string Name, float[] Heights)[] s_Climates =
        {
            ("ContinentalMountainVillageClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("PolarTwinMountainClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("TemperateRiverDeltaClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("R2cgHighTopCalibratedClimate", new[] { 1000f, 1400f, 1642f, 2000f }),
        };
        private static readonly float[] s_Bands = { 0.80f, 0.9667f, 1.0f };
        private static readonly double[] s_Refs = { 6.0, 8.0, 10.0, 12.0, 14.0, 16.0, 18.0, 24.0 };

        /// <summary>N3: the AV-12 targets per StormRefYearFresh value, over every fixture height and band (INFO), and the shipped value
        /// meets them all. Targets: uncovered F100 at most 1 closed day and 1 episode; patrolled at most 2 control days, never risk-closed;
        /// the r2c-g top's biggest storm still closes (the scale does not erase danger).</summary>
        private static void RefSweep()
        {
            var tables = new List<(string Name, float Above, float[] T, float[] P)>();
            foreach ((string name, float[] heights) in s_Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!File.Exists(path))
                    return;   // AV-12 reports it
                HazardTests.ReadClimate(path, out float[] t, out float[] p);
                foreach (float above in heights)
                    tables.Add((name, above, t, p));
            }
            bool shippedOk = false;
            foreach (double rf in s_Refs)
            {
                int worstClosed = 0, worstEp = 0, worstControl = 0, risk = 0;
                string worstAt = "-";
                bool r2Closes = false;
                foreach ((string name, float above, float[] t, float[] p) in tables)
                {
                    foreach (float band in s_Bands)
                    {
                        AvalancheRules.ReplayResult open = AvalancheRules.ReplaySeason(t, p, above, 0f, 0.01f, 0f, band, 100, false, rf);
                        AvalancheRules.ReplayResult pat = AvalancheRules.ReplaySeason(t, p, above, 0f, 0.01f, 0f, band, 100, true, rf);
                        if (open.ClosedDays > worstClosed || open.Episodes > worstEp)
                            worstAt = name + " +" + above + " T " + band.ToString("0.00", CultureInfo.InvariantCulture);
                        worstClosed = Math.Max(worstClosed, open.ClosedDays);
                        worstEp = Math.Max(worstEp, open.Episodes);
                        worstControl = Math.Max(worstControl, pat.ControlDays);
                        risk += pat.ClosedDays;
                        if (name.StartsWith("R2cg", StringComparison.Ordinal) && above == 1642f && band == 1.0f)
                            r2Closes = open.Episodes >= 1 && open.MaxH >= AvalancheRules.CloseAt;
                    }
                }
                bool ok = worstClosed <= 1 && worstEp <= 1 && worstControl <= 2 && risk == 0 && r2Closes;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "INFO  hazard/AV-S11 StormRefYearFresh {0,4:0.0}: worst uncovered closed days {1}, episodes {2} ({3}); worst patrol control days {4}; " +
                    "patrolled risk closures {5}; r2c-g +1642 m biggest storm closes {6} -> {7}",
                    rf, worstClosed, worstEp, worstAt, worstControl, risk, r2Closes ? "yes" : "no", ok ? "meets every target" : "misses"));
                if (rf == AvalancheRules.StormRefYearFresh)
                    shippedOk = ok;
            }
            Check(shippedOk, "AV-S11", "the shipped StormRefYearFresh " + AvalancheRules.StormRefYearFresh + " misses an AV-12 target (see the INFO lines)");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-S12, S13

        private static void Mirror()
        {
            string path = Path.Combine(SystemsDir, "TrailRules.cs");
            if (!Check(File.Exists(path), "AV-S12", "missing " + path))
                return;
            Match m = Regex.Match(File.ReadAllText(path), @"const float GradeWindowM\s*=\s*([0-9.]+)f");
            Check(m.Success && float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) == TrailRulesMirror.GradeWindowM &&
                  HazardSlideRules.RunoutWindowM == TrailRulesMirror.GradeWindowM, "AV-S12",
                  "TrailRulesMirror.GradeWindowM != TrailRules.GradeWindowM (" + (m.Success ? m.Groups[1].Value : "not found") + ")");
        }

        private static void DestroyOrder()
        {
            if (!Check(Directory.Exists(ModDir), "AV-S13", "no " + ModDir + " (run from the repo root)"))
                return;
            string[] makers = { "new Game.Objects.Destroy(", "new Game.Objects.Damage(", "Game.Objects.Destroy>", "Game.Objects.Damage>" };
            foreach (string path in Directory.GetFiles(ModDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/"))
                    continue;
                string name = Path.GetFileName(path);
                string code = Code(File.ReadAllText(path));
                foreach (string mk in makers)
                {
                    int n = Count(code, mk);
                    if (name == "SkiHazardSystem.Slide.cs")
                        Check(n == 1, "AV-S13", name + " has " + n + " x " + mk + " (want exactly 1)");
                    else
                        Check(n == 0, "AV-S13", name + " makes a vanilla Damage / Destroy event (" + mk + "): only the slide may, after its occupancy check");
                }
            }
            string slidePath = Path.Combine(SystemsDir, "SkiHazardSystem.Slide.cs");
            if (!Check(File.Exists(slidePath), "AV-S13", "missing " + slidePath))
                return;
            string s = Code(File.ReadAllText(slidePath));
            Check(Count(s, "DestroyBuilding(") == 2, "AV-S13", "DestroyBuilding is called from more than one place (want the definition + Slide)");
            Check(Count(s, "CloseLiftForDebris(") == 2, "AV-S13", "CloseLiftForDebris is called from more than one place");
            string occ = Body(s, "private bool Occupancy(");
            Check(occ != null && occ.Contains("m_Riders.RidersAt(") && occ.Contains("m_Carriers.CarriersOn(") && occ.Contains("HazardSlideRules.FateOf("),
                  "AV-S13", "Occupancy does not read RidersAt, CarriersOn and FateOf (custody first)");
            Check(occ != null && occ.Contains("m_Riders.RidersOnCarriers(") && occ.Contains("HazardSlideRules.Targets("), "AV-S13",
                  "Occupancy does not wait for riders on a closed lift's carriers (critique M1) or does not cap the targets (H1)");
            string scan = Body(s, "private void ScanPath(");
            Check(scan != null && scan.Contains("HazardSlideRules.CorridorBounds(") && scan.Contains("HazardSlideRules.QuadInCorridor(") &&
                  scan.Contains("HazardSlideRules.Indestructible(") && scan.Contains("m_ScanMaxMs"), "AV-S13",
                  "ScanPath lost its bounds prefilter, footprint test, indestructible skip or timing (critique M2, H1)");
            string kill = Body(s, "private bool DestroyBuilding(");
            Check(kill != null && kill.Contains("m_DestroyedThisPass.Add(") && kill.Contains("IconDestroyed("), "AV-S13",
                  "DestroyBuilding lost its per-pass dedupe (critique L1) or the destroyed icon (H1)");
            string make = Body(s, "private void CreateSlides(");
            Check(make != null && make.Contains("ComponentType.Exclude<Game.Objects.Placeholder>()"), "AV-S13",
                  "the slide's building query takes Placeholder buildings (every vanilla disaster path skips them: fix check N1)");
            string slide = Body(s, "private bool Slide(");
            int i1 = slide?.IndexOf(".WithDebris(", StringComparison.Ordinal) ?? -1, i2 = slide?.IndexOf("CloseLiftForDebris(", StringComparison.Ordinal) ?? -1,
                i3 = slide?.IndexOf("DestroyBuilding(", StringComparison.Ordinal) ?? -1;
            Check(i1 >= 0 && i2 > i1 && i3 > i2, "AV-S13", "Slide's order is not debris, lift close, buildings");
            string step = Body(s, "private bool SlideStep(");
            // r14: the cap count lives in Slide, so the bridge's forced slide counts the spared buildings too (not only the dice path)
            Check(slide != null && slide.Contains("m_BuildingsCapped += capped") && step != null && !step.Contains("m_BuildingsCapped"), "AV-S13",
                  "the spared-by-the-cap count is not in Slide (the forced path would miss it)");
            int o = step?.IndexOf("Occupancy(", StringComparison.Ordinal) ?? -1, w = step?.IndexOf("SlideGate.Wait", StringComparison.Ordinal) ?? -1,
                sl = step?.IndexOf("Slide(trail", StringComparison.Ordinal) ?? -1;
            Check(o >= 0 && w > o && sl > w, "AV-S13", "SlideStep does not check the occupancy (and wait) before the slide");
            Check(step != null && step.Contains("SkiResortSettings.AvalanchesOn") && step.Contains("NaturalDisastersOn"), "AV-S13",
                  "SlideStep does not gate on the Avalanches option and the city's Natural disasters");
        }

        /// <summary>The text of a method from its signature to its closing brace (brace count).</summary>
        private static string Body(string code, string signature)
        {
            int at = code.IndexOf(signature, StringComparison.Ordinal);
            if (at < 0)
                return null;
            int open = code.IndexOf('{', at);
            if (open < 0)
                return null;
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}' && --depth == 0)
                    return code.Substring(at, i - at + 1);
            }
            return null;
        }

        private static string Code(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (string line in text.Split('\n'))
            {
                int c = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(c >= 0 ? line.Substring(0, c) : line).Append('\n');
            }
            return sb.ToString();
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
