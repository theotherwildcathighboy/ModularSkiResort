// The season dates of a ski area (SeasonWindowRules.cs). The oracle of "today" is SnowGunPlumeRules, the dates every older save has.
// SW-1 a normal map keeps its dates, keys and gun months. SW-2 a cold mountain opens longer, loses no day and keeps the old key inside the
// old window. SW-3 own months: every pair. SW-4 an own season is over outside its months. SW-5 its key steps once a year, on the opening day.
// SW-6 the guns, every pair and hour: from the month before the opening to the last month. SW-7 the snow report's first month.
// SW-8 the climate's named summer. SW-9 the trail heights from which the vanilla curves add a month. SW-10 whose months are in force: never
// the player's while they equal the map's or while snow gating is off. SW-11 new months wait one game hour after the last click.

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
            InForce();
            EditWait();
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
                        same &= SeasonWindowRules.Over(w, Day(i)) == !want;
                    }
                    same &= SeasonWindowRules.SameMonths(w, open, close) && !SeasonWindowRules.SameMonths(w, (open + 1) % 12, close) && !SeasonWindowRules.SameMonths(w, open, (close + 1) % 12);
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
            Check(!SeasonWindowRules.Over(w, 2.99f / 12f) && SeasonWindowRules.Over(w, 3.01f / 12f) && SeasonWindowRules.Over(w, 9.99f / 12f) && !SeasonWindowRules.Over(w, 10.01f / 12f),
                "SW-4", "the season is not over from the first hour after the last month to the opening");
            SeasonWindow auto = Auto(c, 0f);
            Check(!SeasonWindowRules.Over(auto, 0.6f), "SW-4", "an automatic season closed open trails");
            // the way back to automatic: only the map's own two months, and a map without a season has none
            Check(SeasonWindowRules.SameMonths(auto, 10, 4) && !SeasonWindowRules.SameMonths(auto, 5, 4) && SeasonWindowRules.SameMonths(Auto(December(Arctic), 600f), 8, 4) &&
                  !SeasonWindowRules.SameMonths(new SeasonWindow(), 0, 0), "SW-4", "the player's months that equal the map's are not automatic");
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
                            // counted from the old opening (November on a December winter): an opening in its first 4 months is that winter's, a later one the next one's
                            int old = (int)Math.Round(c.WinterStart * 12f) - 1, from = (open - old + 12) % 12, now = (i / 24 - old + 12) % 12;
                            if (key != SnowGunPlumeRules.OpenSeasonKey(year, d, c.WinterStart) + (now >= from ? 0 : -1) + (from >= 4 ? 1 : 0))
                                wrong++;
                        }
                        Check(steps == 2 && wrong == 0, "SW-5", $"months {open + 1}..{close + 1}: {steps} key steps in two years, {wrong} wrong");
                    }
        }

        private static void Guns()
        {
            foreach (SeasonClimate c in new[] { December(Normal), June(Normal) })
                for (int open = 0; open < 12; open++)
                    for (int close = 0; close < 12; close++)
                    {
                        SeasonWindow w = SeasonWindowRules.OwnMonths(c, open, close);
                        int months = (close - open + 12) % 12 + 1, wrong = 0;
                        for (int i = 0; i < Steps; i++)
                        {
                            int m = i / 24;
                            bool inMonths = (m - open + 12) % 12 < months, ahead = (m + 1) % 12 == open;
                            // April to September (December winter): only a season that opened in this year's March or later
                            int march = (int)Math.Round(c.WinterEnd * 12f) % 12;
                            bool summer = (open - march + 12) % 12 <= (m - march + 12) % 12;
                            bool want = months == 12 || ahead || (inMonths && (HadGuns(c, Day(i)) || summer));
                            if (SeasonWindowRules.Guns(w, Day(i), HadGuns(c, Day(i))) != want)
                                wrong++;
                        }
                        Check(wrong == 0, "SW-6", $"months {open + 1}..{close + 1}: the guns are wrong in {wrong} hours");
                    }
            SeasonWindow mayToJanuary = SeasonWindowRules.OwnMonths(December(Normal), 4, 0);
            Check(!SeasonWindowRules.Guns(mayToJanuary, 1.5f / 12f, true) && !SeasonWindowRules.Guns(mayToJanuary, 2.5f / 12f, true) && SeasonWindowRules.Guns(mayToJanuary, 3.5f / 12f, false),
                "SW-6", "May to January runs its guns in February or March, or not in April");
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

        private static void InForce()
        {
            foreach (SeasonClimate c in new[] { December(Normal), December(Arctic), June(Normal), new SeasonClimate { SummerStart = new[] { 0f }, SummerSpan = new[] { 1f }, MonthC = Mild } })
                foreach (float height in new[] { 0f, 300f, 600f, 2500f })
                {
                    SeasonWindow map = Auto(c, height);
                    int wrong = 0, same = 0;
                    for (int open = -1; open < 13; open++)
                        for (int close = -1; close < 13; close++)
                        {
                            bool valid = open >= 0 && open < 12 && close >= 0 && close < 12;
                            bool equal = valid && open == SeasonWindowRules.OpenMonth(map) && close == SeasonWindowRules.CloseMonth(map);
                            same += equal ? 1 : 0;
                            SeasonWindow off = SeasonWindowRules.InForce(map, c, false, open, close), on = SeasonWindowRules.InForce(map, c, true, open, close);
                            if (!off.Equals(map) || on.Own != (valid && !equal) || (!on.Own && !on.Equals(map)))
                                wrong++;
                            for (int i = 0; i < Steps; i += 12)   // the guns and their bill, the closing and the season's number: the map's
                            {
                                bool had = HadGuns(c, Day(i));
                                if (SeasonWindowRules.Guns(off, Day(i), had) != SeasonWindowRules.Guns(map, Day(i), had) || SeasonWindowRules.Over(off, Day(i)) ||
                                    (equal && SeasonWindowRules.Over(on, Day(i))) || SeasonWindowRules.Key(off, 2030, Day(i)) != SeasonWindowRules.Key(map, 2030, Day(i)))
                                    wrong++;
                            }
                        }
                    Check(wrong == 0, "SW-10", $"map {Text(map)}: {wrong} cases with the wrong months in force");
                    Check(same == (map.Span > 0f ? 1 : 0), "SW-10", $"map {Text(map)}: {same} pairs equal the map's months");
                }
            // the player's October to May, then trails so high that the map says the same: automatic, also when the heights change again
            SeasonClimate arctic = December(Arctic);
            SeasonWindow low = SeasonWindowRules.InForce(Auto(arctic, -600f), arctic, true, 9, 4), high = SeasonWindowRules.InForce(Auto(arctic, 300f), arctic, true, 9, 4);
            Check(low.Own && !high.Own && SeasonWindowRules.OpenMonth(high) == 9 && SeasonWindowRules.CloseMonth(high) == 4, "SW-10", $"own October to May: low {Text(low)}, high {Text(high)}");
        }

        private static void EditWait()
        {
            uint hour = SeasonWindowRules.EditFrames;
            Check(hour == 10922u || hour == 10923u, "SW-11", $"the wait is {hour} frames, want one game hour");
            Check(!SeasonWindowRules.EditDone(1000u, 1000u) && !SeasonWindowRules.EditDone(1000u, 1000u + hour - 1u) && SeasonWindowRules.EditDone(1000u, 1000u + hour),
                "SW-11", "new months join too early or not at all");
            Check(!SeasonWindowRules.EditDone(uint.MaxValue - 5u, 100u) && SeasonWindowRules.EditDone(uint.MaxValue - 5u, hour), "SW-11", "the frame counter's turn breaks the wait");
            // December to March made longer to April on March 31 at 23:20: the old months count to 00:20, and nothing closes at midnight
            SeasonClimate c = December(Normal);
            SeasonWindow march = SeasonWindowRules.OwnMonths(c, 11, 2), april = SeasonWindowRules.OwnMonths(c, 11, 3), map = Auto(c, 0f);
            float At(double month, double hours) => (float)((month + hours / 24.0) / 12.0);   // one day a month
            int closed = 0;
            for (int minute = 0; minute <= 60; minute++)
            {
                float d = At(2, 23.0 + (20 + minute) / 60.0);
                if (SeasonWindowRules.Over(march, april, d) || SeasonWindowRules.Over(march, map, d) || (minute == 60 && SeasonWindowRules.Over(april, d)))
                    closed++;
            }
            Check(closed == 0, "SW-16", $"months made longer at 23:20 close the trails in {closed} of 61 minutes");
            Check(SeasonWindowRules.Over(march, march, At(3, 0.1)) && !SeasonWindowRules.Over(april, march, At(3, 0.1)) && SeasonWindowRules.Over(march, april, At(4, 0.1)), "SW-16",
                "a season without new months does not end, one made shorter ends before the new months join, or one past both sets goes on");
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
