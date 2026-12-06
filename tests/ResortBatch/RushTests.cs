// Powder-day rush (1.1 T354d, docs/research/1.1/T354-DESIGN.md section 4): SkiDayRules.RushFactor and WithRush. Where-tags `rush/RU-n`.
//   RU-1  window and taper: 05:00 to 09:00 full, linear to 1 at 10:00, 1 before 05:00 and from 10:00.
//   RU-2  the powder mark: under 0.5, NaN powder or NaN hour give 1.
//   RU-3  both kinds: residents s = 1.0, tourists s = 0.5, on the powder (not on a flat step).
//   RU-4  clamp: the chance after the rush stays in [0, 1]; a factor of exactly 1 returns the chance unchanged.
//   RU-5  shape: never under 1, never over 2, continuous at 9 and 10, non-increasing in the taper.
//   RU-OFF  off equals today's Chance bit for bit, over a sweep of every input of the Chance call and the whole day.
//   RU-SRC  both Chance calls of ClaimJob go through WithRush, the AreaJob field and the option exist, off by default is false.
//   RU-6  (r14) the latch: the morning's highest powder at the mark since 05:00 holds while the 24 h powder falls; 0 outside 05:00-10:00.
//   RU-7  (r14) the line watch: 0 before the first chair, 1 from 08:00, 2 from 08:30; the rush's extra claims; the measure in the source.
// Not covered headless: ClaimJob (ECS), the line count (SkiRiderSystem) and the log line (test slot 8, T354D-REPORT).

using System;
using System.IO;
using SkiResortMod.Systems;
using GK = SkiResortMod.Systems.SkiDayRules.GuestKind;
using Rules = SkiResortMod.Systems.SkiDayRules;

namespace ResortBatch
{
    public static class RushTests
    {
        private const string Tag = "rush/";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private const string SettingsFile = "mod/SkiResortMod/Settings/SkiResortSettings.cs";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Window();
            Mark();
            Kinds();
            Clamp();
            Shape();
            Off();
            Sources();
            Latch();
            Watch();
        }

        // RU-6: a storm that ended at 03:00 reads 0.8 at 05:00 and slides under the mark by 07:00: the latch keeps 0.8 to 10:00
        private static void Latch()
        {
            double l = 0.0;
            l = Rules.RushLatch(l, 0.8, 4.9);
            Check(l == 0.0, "RU-6", "before 05:00 the latch is not 0");
            l = Rules.RushLatch(l, 0.8, 5.0);
            Check(l == 0.8, "RU-6", "at 05:00 the latch is not the powder");
            l = Rules.RushLatch(l, 0.6, 6.0);
            l = Rules.RushLatch(l, 0.3, 7.0);   // under the mark
            l = Rules.RushLatch(l, double.NaN, 8.0);
            Check(l == 0.8, "RU-6", $"the latch fell with the 24 h powder ({l})");
            Check(Rules.RushFactor(GK.Resident, l, 8.0, true) == 1.8, "RU-6", "the latched rush at 08:00 is not 1 + 0.8");
            l = Rules.RushLatch(l, 0.9, 9.5);
            Check(l == 0.9, "RU-6", "new snow in the morning does not raise the latch");
            l = Rules.RushLatch(l, 0.9, 10.0);
            Check(l == 0.0, "RU-6", "at 10:00 the latch is not 0 (the next morning must start again)");
            Check(Rules.RushLatch(double.NaN, 0.4, 6.0) == 0.0 && Rules.RushLatch(0.0, 0.7, double.NaN) == 0.0, "RU-6", "NaN latch or hour");
        }

        // RU-7: the watch steps, the extra claims, and the source of the measure and the window max
        private static void Watch()
        {
            Check(Rules.RushWatchStep(7.99) == 0 && Rules.RushWatchStep(8.0) == 1 && Rules.RushWatchStep(8.49) == 1 && Rules.RushWatchStep(8.5) == 2 &&
                  Rules.RushWatchStep(12.0) == 2 && Rules.RushWatchStep(double.NaN) == 0, "RU-7", "RushWatchStep steps");
            Check(Near(Rules.RushExtraClaims(30, 6.0, 3.0), 15.0, 1e-12) && Rules.RushExtraClaims(0, 6.0, 3.0) == 0.0 &&
                  Rules.RushExtraClaims(5, 0.0, 0.0) == 0.0 && Rules.RushExtraClaims(5, 3.0, 4.0) == 0.0, "RU-7", "RushExtraClaims");
            string jobs = Path.Combine(SystemsDir, "SkiDaySystem.Jobs.cs"), sys = Path.Combine(SystemsDir, "SkiDaySystem.cs"),
                   day = Path.Combine(SystemsDir, "SkiResortDaySystem.cs");
            if (!Check(File.Exists(jobs) && File.Exists(sys) && File.Exists(day), "RU-7", "files missing (run from the repo root)"))
                return;
            string j = File.ReadAllText(jobs), s = File.ReadAllText(sys), d = File.ReadAllText(day);
            Check(Count(j, "won.RushDecisions++") == 2 && Count(j, "won.RushClaims++") == 1 && j.Contains("bool rushed = bestP != bestP0"), "RU-7",
                  "ClaimJob counts the rushed decisions (a miss at its last sighting, a claim) and the claims");
            Check(s.Contains("SkiDayRules.RushLatch(mem.RushLatch, powder,") && s.Contains("SkiDays [rush] ski area"), "RU-7",
                  "the snapshot latches the rush powder and the apply writes the SkiDays [rush] line");
            Check(d.Contains("SkiDayRules.RushWatchStep(hour)") && d.Contains("SampleRushLine(sign, area, minute)") && d.Contains("LogPowderRush(sign, area)"),
                  "RU-7", "the rush event samples the line over the claim window and decides on the max");
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static bool Near(double a, double b, double eps) => Math.Abs(a - b) <= eps;

        private static void Window()
        {
            double[] hours = { 0, 4.99, 5.0, 7.0, 9.0, 9.25, 9.5, 9.75, 9.999, 10.0, 12.0, 23.99 };
            double[] want = { 1, 1, 2, 2, 2, 1.75, 1.5, 1.25, 1.0, 1, 1, 1 };
            for (int i = 0; i < hours.Length; i++)
            {
                double got = Rules.RushFactor(GK.Resident, 1.0, hours[i], true);
                Check(Near(got, want[i], 1e-3), "RU-1", $"resident powder 1 at {hours[i]} h: {got}, expected {want[i]}");
            }
            Check(Rules.RushFactor(GK.Resident, 1.0, 5.0, true) == 2.0 && Rules.RushFactor(GK.Resident, 1.0, 9.0, true) == 2.0 &&
                  Rules.RushFactor(GK.Resident, 1.0, 10.0, true) == 1.0 && Rules.RushFactor(GK.Resident, 1.0, 4.9999, true) == 1.0,
                  "RU-1", "the window edges are exact: 05:00 and 09:00 full, 10:00 and before 05:00 one");
            Check(Near(Rules.RushFactor(GK.Resident, 1.0, 9.5, true), 1.5, 1e-12), "RU-1", "the taper is linear: 09:30 is the half");
        }

        private static void Mark()
        {
            Check(Rules.RushFactor(GK.Resident, 0.49, 7, true) == 1.0 && Rules.RushFactor(GK.Resident, 0.0, 7, true) == 1.0 &&
                  Rules.RushFactor(GK.Resident, -1.0, 7, true) == 1.0, "RU-2", "under the mark: 1");
            Check(Near(Rules.RushFactor(GK.Resident, 0.5, 7, true), 1.5, 1e-12), "RU-2", "at the mark residents get x1.5");
            Check(Rules.RushFactor(GK.Resident, double.NaN, 7, true) == 1.0 && Rules.RushFactor(GK.Tourist, double.NaN, 7, true) == 1.0,
                  "RU-2", "unknown powder: no rush");
            Check(Rules.RushFactor(GK.Resident, 1.0, double.NaN, true) == 1.0 && Rules.RushFactor(GK.Resident, 1.0, double.PositiveInfinity, true) == 1.0 &&
                  Rules.RushFactor(GK.Resident, 1.0, double.NegativeInfinity, true) == 1.0, "RU-2", "a bad clock: no rush");
            Check(Near(Rules.RushFactor(GK.Resident, 7.0, 7, true), 2.0, 1e-12), "RU-2", "powder over 1 reads as 1");
            Check(Rules.PowderMark(0.5) && !Rules.PowderMark(0.4999), "RU-2", "the mark is SkiDayRules.PowderMark");
        }

        private static void Kinds()
        {
            Check(Near(Rules.RushFactor(GK.Tourist, 1.0, 7, true), 1.5, 1e-12) && Near(Rules.RushFactor(GK.Tourist, 0.5, 7, true), 1.25, 1e-12),
                  "RU-3", "tourists: +50 % x powder");
            Check(Near(Rules.RushFactor(GK.Resident, 0.75, 7, true), 1.75, 1e-12), "RU-3", "residents: +100 % x powder");
            Check(Near(Rules.RushFactor(GK.Tourist, 1.0, 9.5, true), 1.25, 1e-12), "RU-3", "tourists taper to 1 at 10:00 too");
            for (double pw = 0.5; pw <= 1.0; pw += 0.05)
                Check(Rules.RushFactor(GK.Resident, pw, 6, true) >= Rules.RushFactor(GK.Tourist, pw, 6, true), "RU-3", "residents first: never under tourists at " + pw);
        }

        private static void Clamp()
        {
            Check(Rules.WithRush(0.7, 2.0) == 1.0, "RU-4", "0.7 x 2 clamps to 1");
            Check(Near(Rules.WithRush(0.2, 2.0), 0.4, 1e-12), "RU-4", "0.2 x 2 = 0.4");
            Check(Rules.WithRush(0.0, 2.0) == 0.0, "RU-4", "zero stays zero");
            double c = 0.123456789012345;
            Check(BitConverter.DoubleToInt64Bits(Rules.WithRush(c, 1.0)) == BitConverter.DoubleToInt64Bits(c), "RU-4", "a factor of 1 returns the chance bit for bit");
            Check(Rules.WithRush(double.NaN, 1.0) != Rules.WithRush(double.NaN, 1.0), "RU-4", "a factor of 1 does not touch even NaN");
            bool inRange = true;
            double[] chances = { 0, 0.01, 0.1, 0.2, 0.45, 0.6, 0.9, 1.0 };
            foreach (double ch in chances)
                for (double h = 4; h <= 11; h += 0.25)
                    foreach (GK who in new[] { GK.Resident, GK.Tourist })
                    {
                        double p = Rules.WithRush(ch, Rules.RushFactor(who, 1.0, h, true));
                        inRange &= p >= ch && p <= 1.0;
                    }
            Check(inRange, "RU-4", "after the rush the chance is in [chance, 1]");
        }

        private static void Shape()
        {
            bool lo = true, hi = true, mono = true;
            foreach (GK who in new[] { GK.Resident, GK.Tourist })
                for (double pw = 0.0; pw <= 1.0; pw += 0.025)
                {
                    double prev = double.PositiveInfinity;
                    for (double h = 0; h < 24; h += 0.05)
                    {
                        double f = Rules.RushFactor(who, pw, h, true);
                        lo &= f >= 1.0;
                        hi &= f <= 2.0;
                        if (h >= 9.0 && h < 10.0)
                        {
                            mono &= f <= prev + 1e-12;
                            prev = f;
                        }
                    }
                }
            Check(lo && hi, "RU-5", "the factor stays in [1, 2]");
            Check(mono, "RU-5", "the taper never rises");
            double a = Rules.RushFactor(GK.Resident, 1.0, 9.0, true), b = Rules.RushFactor(GK.Resident, 1.0, 9.0 + 1e-9, true);
            double c = Rules.RushFactor(GK.Resident, 1.0, 10.0 - 1e-9, true), d = Rules.RushFactor(GK.Resident, 1.0, 10.0, true);
            Check(Near(a, b, 1e-6) && Near(c, d, 1e-6), "RU-5", "no jump at 09:00 or at 10:00");
        }

        private static void Off()
        {
            Rules.Knobs[] knobs = { Rules.DefaultKnobs(), new Rules.Knobs { LocalsPct = 50, TouristsPct = 100, ReachKm = 12, PowderPct = 200 },
                                    new Rules.Knobs { LocalsPct = 5, TouristsPct = 5, ReachKm = 2, PowderPct = 0 } };
            int[] attractions = { 0, 25, 100, 200 };
            double[] dists = { 0.5, 3.0, 6.9, 11.0 };
            double[] opens = { 0.0, 0.5, 1.0 };
            double[] powders = { double.NaN, 0.0, 0.5, 1.0 };
            int[] prices = { 40, 150 };
            double[] schools = { 1.0, 1.2 };
            long n = 0;
            bool same = true;
            foreach (Rules.Knobs k in knobs)
                foreach (GK who in new[] { GK.Resident, GK.Tourist })
                    foreach (int a in attractions)
                        foreach (double d in dists)
                            foreach (double o in opens)
                                foreach (double pw in powders)
                                    foreach (int pr in prices)
                                        foreach (double sc in schools)
                                            foreach (bool holder in new[] { false, true })
                                            {
                                                double before = Rules.Chance(who, a, d, o, pw, pr, 0, sc, 0.9, k, holder);
                                                for (double h = 0; h < 24; h += 0.5)
                                                {
                                                    // Off: the factor and the call are exactly the old path.
                                                    double f = Rules.RushFactor(who, double.IsNaN(pw) || pw < Rules.PowderMarkAt ? 0.0 : pw, h, false);
                                                    double after = Rules.WithRush(before, f);
                                                    n++;
                                                    same &= f == 1.0 && BitConverter.DoubleToInt64Bits(after) == BitConverter.DoubleToInt64Bits(before);
                                                }
                                            }
            Check(same, "RU-OFF", $"off gives Chance bit for bit over {n} (input, hour) cases");
            // The same for an area with no powder mark, whatever the option: RushPowder is 0 there.
            bool dry = true;
            foreach (GK who in new[] { GK.Resident, GK.Tourist })
                for (double h = 0; h < 24; h += 0.25)
                    dry &= Rules.RushFactor(who, 0.0, h, true) == 1.0;
            Check(dry, "RU-OFF", "no powder mark: the factor is exactly 1 at every hour with the option on");
        }

        private static void Sources()
        {
            string jobs = Path.Combine(SystemsDir, "SkiDaySystem.Jobs.cs");
            string sys = Path.Combine(SystemsDir, "SkiDaySystem.cs");
            if (!Check(File.Exists(jobs) && File.Exists(sys) && File.Exists(SettingsFile), "RU-SRC", "files missing (run from the repo root)"))
                return;
            string j = File.ReadAllText(jobs), s = File.ReadAllText(sys), st = File.ReadAllText(SettingsFile);
            Check(Count(j, "SkiDayRules.WithRush(") == 2, "RU-SRC", "ClaimJob must apply WithRush at both Chance calls (the claim and the too-late measure)");
            Check(Count(j, "SkiDayRules.RushFactor(") == 1 && j.Contains("public double RushPowder;") && j.Contains("public byte RushOn;"), "RU-SRC",
                  "AreaJob.RushPowder, ClaimJob.RushOn and one RushFactor call");
            Check(s.Contains("RushPowder = mem.RushLatch = SkiDayRules.RushLatch(") && s.Contains("RushOn = (byte)(SkiResortSettings.PowderRushOn"), "RU-SRC",
                  "the snapshot fills the area field and the pass fills the option");
            Check(st.Contains("DefaultPowderRush = true") && st.Contains("PowderRush = DefaultPowderRush;"), "RU-SRC", "the option is on by default and reset to it");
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
