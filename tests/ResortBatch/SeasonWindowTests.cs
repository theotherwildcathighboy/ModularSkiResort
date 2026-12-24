// The season dates of a ski area (SeasonWindowRules.cs). The oracle of "today" is SnowGunPlumeRules, the dates every older save has.
// SW-1 a normal map keeps its dates, keys and gun months. SW-2 a cold mountain opens longer, loses no day and keeps the old key inside the
// old window. SW-3 own months: every pair. SW-4 an own season ends at a morning check. SW-5 its key steps once a year, on the opening day.
// SW-6 the guns: from the month before the opening, never later than before, never after an own season. SW-7 the snow report's first month.
// SW-8 the climate's named summer. SW-9 the trail heights from which the vanilla curves add a month.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SeasonWindowTests
    {
        private const float DecStart = 11f / 12f, DecEnd = 14f / 12f, JunStart = 5f / 12f, JunEnd = 8f / 12f, Lapse = 0.01f;
        private const int Steps = 288;   // the hours of a year
        private static Func<bool, string, string, bool> s_Check;

        // Mean air per calendar month at the climate's base height. Mild and Normal: vanilla shapes; Arctic: snow from September to May.
        private static readonly float[] Mild = { 8.7f, 10.8f, 13.7f, 16.8f, 18.7f, 22.4f, 26.7f, 23.7f, 17.8f, 16.6f, 14.2f, 9.2f };
        private static readonly float[] Normal = { -6.6f, -6.6f, -1.9f, 2.8f, 9.1f, 16.5f, 21.1f, 16.9f, 8.6f, 0.7f, -7.7f, -8.2f };
        private static readonly float[] Arctic = { -20f, -19f, -15f, -9f, -3f, 2f, 5f, 3f, -1f, -8f, -14f, -18f };

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            NormalMaps();
            ColdMaps();
            Own();
            End();
            OwnKeys();
            Guns();
            Report();
            Summers();
            VanillaCurves();
            s_Check = null;
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static SeasonClimate December(float[] months) => new SeasonClimate
        {
            WinterStart = DecStart, WinterEnd = DecEnd, SummerStart = new[] { JunStart }, SummerSpan = new[] { 0.25f }, MonthC = months,
        };

        private static SeasonClimate June(float[] december) => new SeasonClimate
        {
            WinterStart = JunStart, WinterEnd = JunEnd, SummerStart = new[] { DecStart }, SummerSpan = new[] { 0.25f },
            MonthC = Enumerable.Range(0, 12).Select(m => december[(m + 6) % 12]).ToArray(),
        };

        private static string NameAt(SeasonClimate c, float d)
        {
            for (int i = 0; i < c.SummerStart.Length; i++)
                if (Frac(d - c.SummerStart[i] + 1e-5) < c.SummerSpan[i])
                    return "SeasonSummer";
            return Frac(d - c.WinterStart + 1e-5) < c.WinterEnd - c.WinterStart ? "SeasonWinter" : "SeasonOther";
        }

        private static double Frac(double v) => v - Math.Floor(v);
        /// <summary>A month counted from the end of the old open season (June = 0 on a December winter).</summary>
        private static int SkiMonth(SeasonClimate c, int month) => (month - (int)Math.Round(c.WinterEnd * 12f) - 3 + 24) % 12;
        private static bool WasOpen(SeasonClimate c, float d) => SnowGunPlumeRules.InOpenSeason(NameAt(c, d), d, c.WinterStart, c.WinterEnd);
        private static bool HadGuns(SeasonClimate c, float d) => SnowGunPlumeRules.InGunSeason(NameAt(c, d), d, c.WinterStart, c.WinterEnd);
        private static SeasonWindow Auto(SeasonClimate c, float height) => SeasonWindowRules.Automatic(c, SeasonWindowRules.ColdMonths(c, height, 0f, Lapse));
        private static float Day(int i) => i / (float)Steps;
        private static string Text(in SeasonWindow w) => $"{SeasonWindowRules.OpenMonth(w) + 1}..{SeasonWindowRules.CloseMonth(w) + 1}";

        private static void NormalMaps()
        {
            foreach (var (name, c, open, close) in new[] { ("mild", December(Mild), 10, 4), ("normal", December(Normal), 10, 4), ("June", June(Normal), 4, 10) })
                foreach (float height in new[] { 0f, 150f, 300f, 450f, float.NaN })
                {
                    SeasonWindow w = Auto(c, height);
                    int moved = 0, keys = 0, guns = 0;
                    for (int i = 0; i < Steps; i++)
                    {
                        float d = Day(i);
                        if (SeasonWindowRules.Open(w, d, WasOpen(c, d)) != WasOpen(c, d) || SeasonWindowRules.InDates(w, d) != WasOpen(c, d))
                            moved++;
                        if (SeasonWindowRules.Key(w, 2030, d) != SnowGunPlumeRules.OpenSeasonKey(2030, d, c.WinterStart))
                            keys++;
                        if (SeasonWindowRules.Guns(w, d, HadGuns(c, d)) != HadGuns(c, d))
                            guns++;
                    }
                    Check(moved == 0 && keys == 0 && guns == 0 && SeasonWindowRules.OpenMonth(w) == open && SeasonWindowRules.CloseMonth(w) == close,
                        "SW-1", $"{name} map, trails at +{height} m: {moved} open hours, {keys} keys, {guns} gun hours moved, dates {Text(w)}");
                }
            Check(SeasonWindowRules.OpenMonth(Auto(December(Normal), 0f)) == SnowGunPlumeRules.OpenSeasonStartMonth(DecStart), "SW-1", "the opening month is not the old one");
        }

        private static void ColdMaps()
        {
            foreach (var (c, height, open, close) in new[]
            {
                (December(Normal), 700f, 9, 4), (December(Arctic), 300f, 9, 4), (December(Arctic), 600f, 8, 4), (December(Arctic), 900f, 7, 5),
                (June(Arctic), 600f, 2, 10),
            })
            {
                SeasonWindow w = Auto(c, height);
                int lost = 0, keys = 0;
                for (int i = 0; i < Steps; i++)
                {
                    float d = Day(i);
                    bool was = WasOpen(c, d);
                    if (was && !SeasonWindowRules.Open(w, d, was))
                        lost++;
                    if (was && SeasonWindowRules.Key(w, 2030, d) != SnowGunPlumeRules.OpenSeasonKey(2030, d, c.WinterStart))
                        keys++;
                }
                Check(SeasonWindowRules.OpenMonth(w) == open && SeasonWindowRules.CloseMonth(w) == close && w.Earlier, "SW-2", $"+{height} m: dates {Text(w)}, want {open + 1}..{close + 1}");
                Check(lost == 0 && keys == 0, "SW-2", $"+{height} m: {lost} open hours lost, {keys} keys of the old window moved");
            }
            SeasonWindow sept = Auto(December(Arctic), 600f);
            Check(SeasonWindowRules.Key(sept, 2030, 8.01f / 12f) == SnowGunPlumeRules.OpenSeasonKey(2031, 0.1f, DecStart) &&
                  SeasonWindowRules.Key(sept, 2030, 7.99f / 12f) == SnowGunPlumeRules.OpenSeasonKey(2030, 0.1f, DecStart), "SW-2", "a September opening does not count for the coming winter");
            var ice = new float[12];
            for (int m = 0; m < 12; m++)
                ice[m] = -20f;
            SeasonWindow all = Auto(December(ice), 0f);
            Check(all.Span >= 1f && SeasonWindowRules.OpenMonth(all) == 10 && SeasonWindowRules.CloseMonth(all) == 9 && SeasonWindowRules.InDates(all, 0.5f) &&
                  SeasonWindowRules.Key(all, 2030, 0.5f) == SnowGunPlumeRules.OpenSeasonKey(2030, 0.5f, DecStart), "SW-2", "a map with no warm month is not open all year with the old key");
            // a cold month apart from the season adds nothing
            var island = (float[])Mild.Clone();
            island[7] = -30f;
            Check(SeasonWindowRules.OpenMonth(Auto(December(island), 0f)) == 10, "SW-2", "a lone cold August opened the season in August");
        }

        private static void Own()
        {
            SeasonClimate c = December(Normal);
            int bad = 0;
            for (int open = 0; open < 12; open++)
                for (int close = 0; close < 12; close++)
                {
                    SeasonWindow w = SeasonWindowRules.OwnMonths(c, open, close);
                    int months = (close - open + 12) % 12 + 1;
                    bool same = SeasonWindowRules.OpenMonth(w) == open && SeasonWindowRules.CloseMonth(w) == close;
                    for (int i = 0; i < Steps; i++)
                    {
                        bool want = (i / 24 - open + 12) % 12 < months;
                        same &= SeasonWindowRules.Open(w, Day(i), true) == want && SeasonWindowRules.Open(w, Day(i), false) == want;
                        if (want || months == 12)
                            same &= !SeasonWindowRules.Over(w, 2030, Day(i), double.NegativeInfinity, 12, 7.0);
                    }
                    if (!same)
                        bad++;
                }
            Check(bad == 0, "SW-3", $"{bad} of 144 month pairs do not open exactly in their months");
            Check(SeasonWindowRules.ValidMonths(0, 11) && !SeasonWindowRules.ValidMonths(-1, 3) && !SeasonWindowRules.ValidMonths(3, 12), "SW-3", "ValidMonths");
        }

        private static void End()
        {
            SeasonClimate c = December(Normal);
            SeasonWindow w = SeasonWindowRules.OwnMonths(c, 10, 2);   // November to March: over on April 1
            bool Over(float month, double changed) => SeasonWindowRules.Over(w, 2030, month / 12f, changed, 12, 7.0);
            Check(!Over(2.99f, double.NegativeInfinity) && !Over(3.01f, double.NegativeInfinity) && !Over(3f + 6.8f / 24f, double.NegativeInfinity) &&
                  Over(3f + 7.2f / 24f, double.NegativeInfinity) && Over(9.9f, double.NegativeInfinity) && !Over(10.01f, double.NegativeInfinity),
                "SW-4", "the trails do not close at the first morning check after the last month");
            double change = 2030 + (6.0 + 12.0 / 24.0) / 12.0;   // the player sets these months at noon in July
            Check(!Over(6f + 13f / 24f, change) && !Over(7f + 6f / 24f, change) && Over(7f + 7.5f / 24f, change), "SW-4", "a change out of the months does not wait for the next check");
            SeasonWindow auto = Auto(c, 0f);
            Check(!SeasonWindowRules.Over(auto, 2030, 0.6f, double.NegativeInfinity, 12, 7.0), "SW-4", "an automatic season closed open trails");
        }

        private static void OwnKeys()
        {
            foreach (SeasonClimate c in new[] { December(Normal), June(Normal) })
                for (int open = 0; open < 12; open++)
                    for (int close = 0; close < 12; close++)
                    {
                        SeasonWindow w = SeasonWindowRules.OwnMonths(c, open, close);
                        int steps = 0, wrong = 0, last = SeasonWindowRules.Key(w, 2029, Day(Steps - 1));
                        for (int i = 0; i < 2 * Steps; i++)
                        {
                            float d = Day(i % Steps);
                            int year = 2030 + i / Steps, key = SeasonWindowRules.Key(w, year, d);
                            if (key != last && (key != last + 1 || i % Steps != open * 24))
                                wrong++;
                            steps += key - last;
                            last = key;
                            // opened, and still in the old window
                            if (SkiMonth(c, i / 24) >= SkiMonth(c, open) && SeasonWindowRules.InDates(w, d) && WasOpen(c, d) &&
                                key != SnowGunPlumeRules.OpenSeasonKey(year, d, c.WinterStart))
                                wrong++;
                        }
                        Check(steps == 2 && wrong == 0, "SW-5", $"months {open + 1}..{close + 1}: {steps} key steps in two years, {wrong} wrong");
                    }
        }

        private static void Guns()
        {
            SeasonClimate c = December(Normal);
            int late = 0, lead = 0, after = 0;
            for (int open = 0; open < 12; open++)
                for (int close = 0; close < 12; close++)
                {
                    SeasonWindow w = SeasonWindowRules.OwnMonths(c, open, close);
                    int months = (close - open + 12) % 12 + 1;
                    bool Runs(int month) => SeasonWindowRules.Guns(w, (month + 0.5f) / 12f, HadGuns(c, (month + 0.5f) / 12f));
                    int first = SkiMonth(c, open), final = SkiMonth(c, close), ahead = (open + 11) % 12;
                    if (!Runs(ahead) && months < 12)
                        lead++;
                    for (int m = 0; m < 12; m++)
                    {
                        if (SkiMonth(c, m) < first && HadGuns(c, (m + 0.5f) / 12f) && !Runs(m))
                            late++;
                        if (final >= first && SkiMonth(c, m) > final && m != ahead && Runs(m))
                            after++;
                    }
                }
            Check(lead == 0, "SW-6", $"{lead} month pairs have no guns in the month before the opening");
            Check(late == 0, "SW-6", $"{late} months before an opening lost their guns");
            Check(after == 0, "SW-6", $"{after} seasons run their guns after their last month");
            SeasonWindow sept = Auto(December(Arctic), 600f);
            Check(SeasonWindowRules.Guns(sept, 7.5f / 12f, false) && SeasonWindowRules.Guns(sept, 8.5f / 12f, false) && !SeasonWindowRules.Guns(sept, 6.5f / 12f, false) &&
                  !SeasonWindowRules.Guns(sept, 4.5f / 12f, false), "SW-6", "an automatic September opening: guns from August, not in July or May");
        }

        private static void Report()
        {
            int Month(in SeasonWindow w) => SeasonWindowRules.ReportFirstMonth(w, SnowReportRules.SeasonFirstMonthOf(w.WinterStart));
            SeasonClimate c = December(Normal);
            Check(Month(Auto(c, 0f)) == 10 && Month(Auto(June(Normal), 0f)) == 4, "SW-7", "a normal map does not count from October (April)");
            Check(Month(Auto(December(Arctic), 600f)) == 9 && Month(SeasonWindowRules.OwnMonths(c, 8, 4)) == 9 && Month(SeasonWindowRules.OwnMonths(c, 7, 2)) == 8,
                "SW-7", "an early opening cuts off its own snow");
            Check(Month(SeasonWindowRules.OwnMonths(c, 11, 2)) == 10 && Month(SeasonWindowRules.OwnMonths(c, 0, 1)) == 10, "SW-7", "a late opening cuts off the snow before it");
        }

        private static void Summers()
        {
            // the climate calls April and May summer already
            SeasonClimate c = December(Normal);
            c.SummerStart = new[] { 3f / 12f };
            c.SummerSpan = new[] { 5f / 12f };
            SeasonWindow w = Auto(c, 0f);
            Check(SeasonWindowRules.OpenMonth(w) == 10 && SeasonWindowRules.CloseMonth(w) == 2, "SW-8", $"a summer from April: dates {Text(w)}, want 11..3");
            c.MonthC = Arctic;
            w = Auto(c, 300f);   // -12 C in April and -6 C in May
            Check(SeasonWindowRules.CloseMonth(w) == 4 && SeasonWindowRules.Open(w, 4.5f / 12f, false), "SW-8", $"a cold May the climate calls summer: dates {Text(w)}, want the end in May");
            var single = new SeasonClimate { SummerStart = new[] { 0f }, SummerSpan = new[] { 1f }, MonthC = Mild };
            w = Auto(single, 0f);
            Check(SeasonWindowRules.OpenMonth(w) == -1 && SeasonWindowRules.CloseMonth(w) == -1 && !SeasonWindowRules.Open(w, 0.95f, false) && !SeasonWindowRules.Guns(w, 0.95f, false),
                "SW-8", "a climate of one summer opens");
            Check(SeasonWindowRules.Open(SeasonWindowRules.OwnMonths(single, 0, 1), 0.05f, false), "SW-8", "own months do not open on a climate of one summer");
        }

        private static void VanillaCurves()
        {
            foreach (var (file, last) in new[]
            {
                ("ContinentalLakelandClimate", 550f), ("ContinentalMountainVillageClimate", 1500f), ("PolarTwinMountainClimate", 1150f), ("TemperateRiverDeltaClimate", 2000f),
                ("CorwenMeasuredClimate", 550f),
            })
            {
                float[] months = MonthsOf(file);
                if (months == null)
                    return;
                float from = 0f;
                while (from < 3000f && SeasonWindowRules.OpenMonth(Auto(December(months), from)) == 10)
                    from += 10f;
                Check(from > last && SeasonWindowRules.CloseMonth(Auto(December(months), last)) == 4, "SW-9", $"{file}: October opens from +{from} m, want above +{last} m");
                Console.WriteLine($"INFO  SW-9 {file}: the season opens in October from a mean trail height of {(from < 3000f ? "+" + from + " m over the base" : "none under +3000 m")}");
            }
        }

        private static float[] MonthsOf(string file)
        {
            string path = Path.Combine("tests", "ResortBatch", "fixtures", "climate", file + ".csv");
            if (!Check(File.Exists(path), "SW-9", "fixture missing: " + path))
                return null;
            float[] air = File.ReadAllLines(path).Select(l => l.Split(',')).Where(f => f.Length > 3 && float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                .Select(f => float.Parse(f[2], CultureInfo.InvariantCulture)).ToArray();
            return Check(air.Length == 288, "SW-9", $"{file} has {air.Length} hours") ? Enumerable.Range(0, 12).Select(m => air.Skip(m * 24).Take(24).Average()).ToArray() : null;
        }
    }
}
