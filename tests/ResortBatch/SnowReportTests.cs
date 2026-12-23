// Tests for the snow report's pure rules (SnowReportRules.cs, T200). Oracles are hand values (worked with a calculator), never a second run
// of the code. Not testable headless: the climate samples, the snow-map read (SkiSnowInjectionSystem.TrySampleDepthM), the run outline
// extremes (SkiSnowReportSystem) and the map's add rate itself (the T200 in-game check measures it). SR-SIM ties the season row to a
// raw-map simulation of the measured Corwen year: the season total never reads under the settled depth. SR-STORM replays a bridge storm on the test save
// (a 1.65 m map, 5.5 snowing hours adding 2.00 m): the 24-hour row is the snow of the window settled for good (RunSnowRules.SettledNewSnowCm,
// the avalanche danger's number too), so it stays under the depth row, which still holds loose snow.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class SnowReportTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            SectionSeason();
            SectionHour();
            SectionSnowNow();
            SectionSums();
            SectionRounding();
            SectionNewShown();
            SectionSeasonShown();
            SectionRawMapSeason();
            SectionStorm();
            SectionHoldLastRead();
            s_Check = null;
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        /// <summary>A gap in the snow map's snapshots keeps the node's last read, for the same node and up to MaxSnapshotAgeFrames.</summary>
        private static void SectionHoldLastRead()
        {
            const string w = "SR-HOLD";
            uint max = RunSnowRules.MaxSnapshotAgeFrames;
            Check(SnowReportRules.HoldsLastRead(true, 0f, 0u), w, "a read this frame holds");
            Check(SnowReportRules.HoldsLastRead(true, 0.5f, max), w, "a read MaxSnapshotAgeFrames old, 0.7 m away, holds");
            Check(!SnowReportRules.HoldsLastRead(true, 0f, max + 1u), w, "a read one frame older does not hold");
            Check(!SnowReportRules.HoldsLastRead(true, 1f, 0u), w, "a moved node (1 m) does not hold");
            Check(!SnowReportRules.HoldsLastRead(false, 0f, 0u), w, "no read yet: not measured");
            Check(!SnowReportRules.HoldsLastRead(true, 0f, unchecked(0u - 5u)), w, "a frame index behind the read (a new load) does not hold");
        }

        /// <summary>The word for how hard it snows now: by the precipitation (0..1), and only where the map adds snow.</summary>
        private static void SectionSnowNow()
        {
            const string w = "SR-NOW";
            Check(SnowReportRules.SnowNowOf(0f, -5f, 0f) == SnowNow.None, w, "dry != None");
            Check(SnowReportRules.SnowNowOf(0.01f, -5f, 0f) == SnowNow.None, w, "0.01: the map adds nothing, != None");
            Check(SnowReportRules.SnowNowOf(0.02f, -5f, 0f) == SnowNow.Light && SnowReportRules.SnowNowOf(0.14f, -5f, 0f) == SnowNow.Light, w, "0.02 and 0.14 != Light");
            Check(SnowReportRules.SnowNowOf(0.15f, -5f, 0f) == SnowNow.Steady && SnowReportRules.SnowNowOf(0.34f, -5f, 0f) == SnowNow.Steady, w, "0.15 and 0.34 != Steady");
            Check(SnowReportRules.SnowNowOf(0.35f, -5f, 0f) == SnowNow.Heavy && SnowReportRules.SnowNowOf(1f, 0f, 0f) == SnowNow.Heavy, w, "0.35 and 1 (at freezing) != Heavy");
            Check(SnowReportRules.SnowNowOf(0.8f, 1f, 0f) == SnowNow.None, w, "rain at +1 C != None");
            Check(SnowReportRules.SnowNowOf(float.NaN, -5f, 0f) == SnowNow.Unknown && SnowReportRules.SnowNowOf(0.5f, float.NaN, 0f) == SnowNow.Unknown, w, "NaN != Unknown");
        }

        /// <summary>The new snow never exceeds the depth on the ground (rain on a cold night's snow, a green summit).</summary>
        private static void SectionNewShown()
        {
            const string w = "SR-NEW";
            Check(SnowReportRules.NewShownCm(5, 0) == 0, w, "5 cm fell, bare ground now: 0 (melted in the rain)");
            Check(SnowReportRules.NewShownCm(5, 3) == 3, w, "5 cm fell, 3 cm on the ground: 3");
            Check(SnowReportRules.NewShownCm(5, 80) == 5, w, "5 cm fell on an 80 cm base: 5");
            Check(SnowReportRules.NewShownCm(5, -1) == 5, w, "depth unknown keeps what fell");
            Check(SnowReportRules.NewShownCm(-1, 40) == -1, w, "unknown snowfall stays unknown");
            Check(SnowReportRules.NewShownCm(0, 40) == 0, w, "no snowfall: 0");
            const string s = "SR-NEW settled";
            // hand values of the settle integral (RunSnowRules.SettledEquilibriumExactM): 2 m as fallen -> 66 cm, 4 m -> 120 cm, 8 m -> 215 cm
            Check(Math.Abs(SnowReportRules.SettledNewCm(200) - 66) <= 1 && Math.Abs(SnowReportRules.SettledNewCm(400) - 120) <= 1 && Math.Abs(SnowReportRules.SettledNewCm(800) - 215) <= 1, s,
                  $"200 / 400 / 800 cm fell: {SnowReportRules.SettledNewCm(200)} / {SnowReportRules.SettledNewCm(400)} / {SnowReportRules.SettledNewCm(800)} cm, want 66 / 120 / 215");
            Check(SnowReportRules.SettledNewCm(0) == 0, s, "nothing fell: 0");
            Check(SnowReportRules.SettledNewCm(-1) == -1, s, "unknown snowfall stays unknown");
            Check(SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(100), 20) == 20, s, "settled 36 cm on a 20 cm depth row: 20");
            // SR-LOAD: right after a load (the node's first read: RunSnowRules.SettleStartM), a 5 m map under a storm day's 311 cm. As fallen
            // the row was capped at the depth row (60 in on both rows); settled it reads under it
            const string l = "SR-LOAD";
            float loadSettled = RunSnowRules.SettleStartM(5f);
            int loadDepth = SnowReportRules.DepthCm(loadSettled);
            int asFallen = SnowReportRules.NewShownCm(311, loadDepth);
            int shown = SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(311), loadDepth);
            Check(asFallen == loadDepth && shown > 0 && shown < loadDepth, l,
                  $"first read after a load: depth row {loadDepth} cm; as fallen the 24-hour row read {asFallen} cm (= the depth row), settled {shown} cm");
            Console.WriteLine($"INFO  SR-LOAD first read after a load on a 5 m map, 311 cm fell: depth row {loadDepth} cm, 24-hour row {asFallen} cm as fallen, {shown} cm settled");
        }

        /// <summary>A bridge storm on the test save. The save's map was bare at 1 January about 11:30 (the bridge's summer op), the
        /// forced hours laid 1.65 m by the save at 15:00, the load's first read starts the node there (SettleStartM), and 5.5 storm hours
        /// add the measured 2.00 m with a read every game quarter hour. The 24-hour window (the Corwen year's own hours, at the probe's
        /// +36 m) holds 15 snowing hours: 500 cm fell, more than the 365 cm the map holds, so every cm on the ground is new; the 24-hour
        /// row reads it fully settled, at most the depth row. The same storm on a 1.65 m pack older than the window (settled for two days) reads the
        /// storm's 6 snowing hours: the 24-hour row is well under the depth row. INFO: both cards.</summary>
        private static void SectionStorm()
        {
            const string w = "SR-STORM";
            string path = Path.Combine("tests", "ResortBatch", "fixtures", "climate", "CorwenMeasuredClimate.csv");
            if (!Check(File.Exists(path), w, "fixture missing: " + path))
                return;
            var temp = new List<float>();
            var precip = new List<float>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            float[] p = precip.ToArray(), a = temp.ToArray();
            const float probe = 566.6f - 530.75f;   // the bridge's probe grid over the climate's base height
            const float before = 1.65f, rise = 2.00f, stormHours = 5.5f;
            const int readHour = 20;                // the load at climate hour 15, the card read 5.5 hours later
            int fellNew = SnowReportRules.WholeCm(SnowReportRules.SnowfallCm(p, a, readHour, SnowReportRules.HoursInWindow, probe, 0f, 0.01f, 0f));

            // as run: the pack fell inside the window; the load's first read is the node's first
            float raw = before, settled = RunSnowRules.SettleStartM(raw), rawRef = raw;
            const int steps = (int)(stormHours * 4f);
            for (int k = 0; k < steps; k++)
            {
                float next = before + rise * (k + 1) / steps;
                settled = RunSnowRules.SettleStepM(settled, rawRef, next, 0.25f);
                rawRef = RunSnowRules.SettleRawRef(rawRef, next);
                raw = next;
            }
            int depth = SnowReportRules.DepthCm(settled);
            int new24 = SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(fellNew), depth);
            Check(fellNew == 500 && fellNew >= Math.Round(raw * 100f) && new24 > 0 && new24 <= depth, w,
                  $"as run: {fellNew} cm fell in the window (15 snowing hours of 24), the map holds {raw * 100f:F0} cm: the 24-hour row {new24} cm " +
                  $"reads over the depth row {depth} cm");

            // an older pack: the same 1.65 m settled for 48 hours before the storm, and only the storm's hours snowed in the window
            float oldSettled = RunSnowRules.SettleStartM(before), oldRef = before;
            for (int h = 0; h < 48; h++)
                oldSettled = RunSnowRules.SettleStepM(oldSettled, oldRef, before, 1f);
            float oldRaw = before;
            for (int k = 0; k < steps; k++)
            {
                float next = before + rise * (k + 1) / steps;
                oldSettled = RunSnowRules.SettleStepM(oldSettled, oldRef, next, 0.25f);
                oldRef = RunSnowRules.SettleRawRef(oldRef, next);
                oldRaw = next;
            }
            int stormFell = SnowReportRules.WholeCm(6 * SnowReportRules.CmPerSnowHour);   // 5.5 hours over 6 hour keys
            int oldDepth = SnowReportRules.DepthCm(oldSettled);
            int oldNew = SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(stormFell), oldDepth);
            Check(stormFell < Math.Round(oldRaw * 100f) && oldNew > 0 && oldNew < oldDepth && oldDepth - oldNew >= 30, w,
                  $"over an older pack: {stormFell} cm fell on a {oldRaw * 100f:F0} cm map, the 24-hour row {oldNew} cm under the depth row {oldDepth} cm");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  SR-STORM the bridge storm, as run: depth {0} cm ({1:F0} in), new 24 h {2} cm ({3:F0} in), {4} cm fell, map {5:F2} m; " +
                "over an older pack: depth {6} cm ({7:F0} in), new 24 h {8} cm ({9:F0} in), {10} cm fell", depth, depth / 2.54f, new24, new24 / 2.54f,
                fellNew, raw, oldDepth, oldDepth / 2.54f, oldNew, oldNew / 2.54f, stormFell));
        }

        /// <summary>The season row never reads under the depth row (a pack older than the season's first month).</summary>
        private static void SectionSeasonShown()
        {
            const string w = "SR-SEASON";
            Check(SnowReportRules.SeasonShownCm(750, 215) == 750, w, "750 cm fell, 215 cm settled on the ground: 750");
            Check(SnowReportRules.SeasonShownCm(20, 215) == 215, w, "20 cm fell since the season began on a 215 cm old pack: 215");
            Check(SnowReportRules.SeasonShownCm(0, 0) == 0, w, "nothing fell, bare ground: 0");
            Check(SnowReportRules.SeasonShownCm(40, -1) == 40, w, "depth unknown keeps what fell");
            Check(SnowReportRules.SeasonShownCm(-1, 100) == -1, w, "unknown snowfall stays unknown");
            Check(Near(RunSnowRules.MapAddPerPrecipHourM, 0.333, 1e-6) && Near(SnowReportRules.CmPerSnowHour, 33.3, 1e-4), w,
                  "the season adds the map's own measured as-fallen rate (0.333 m per snowing hour, flat in precipitation), not the kernel call site's 4.37 cm");
        }

        /// <summary>A raw-map simulation of the measured Corwen year (fixtures/climate/CorwenMeasuredClimate.csv, 290 m over the climate's base:
        /// the start zone): the map adds RunSnowRules.MapAddM (a flat rate per hour) in every hour RunSnowRules.MapAddHour holds (the report's own rule),
        /// melts by RunSnowRules.PackMeltM above the add's cut and saturates at 8 m; the depth row settles it as SkiSnowReportSystem.Settle does.
        /// Every hour of the season (from October 1) the season total is at least the map's rise since the season began, and the season row
        /// never reads under the depth row. INFO: the February numbers on both bases.</summary>
        private static void SectionRawMapSeason()
        {
            const string w = "SR-SIM";
            string path = Path.Combine("tests", "ResortBatch", "fixtures", "climate", "CorwenMeasuredClimate.csv");
            if (!Check(File.Exists(path), w, "fixture missing: " + path))
                return;
            var temp = new List<float>();
            var precip = new List<float>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            if (!Check(temp.Count == 288, w, $"the Corwen year has 288 game hours ({temp.Count})"))
                return;
            float[] p = precip.ToArray(), a = temp.ToArray();
            const float elevation = 290f, baseHeight = 0f, lapse = 0.01f, freezing = 0f;
            int seasonStart = SnowReportRules.MonthStartHour(9, 12);   // October 1
            RunSnowRules.PackParams melt = RunSnowRules.PackParams.Default;
            float raw = 0f, rawAtStart = float.NaN, settled = float.NaN, rawRef = float.NaN;
            int hours = 0, under = 0, shownUnder = 0, febHour = SnowReportRules.MonthStartHour(1, 12) + 23;
            int peakNew = 0, peakNewRaw = 0, peakSettledNew = 0, stormSettledNew = -1, stormFell = 0, stormRise = 0, overRise = 0, overFell = 0;
            int atDepth = 0, atDepthLoad = 0, atDepthOld = 0;   // hours the 24-hour row equals a non-zero depth row while older snow lies under it
            var depthHist = new int[SnowReportRules.HoursInWindow];
            float worstGap = 0f, febRaw = 0f, febSettled = 0f, febFallen = 0f, febOld = 0f, precipRuleCm = 0f;
            // a year of spin-up, then the season from October 1 of the second year to the end of March of the third
            int first = 288 + seasonStart, last = first + SnowReportRules.MonthStartHour(6, 12);
            for (int g = 0; g < last; g++)
            {
                int h = g % 288;
                if (g == first)
                    rawAtStart = raw;   // the ground before the season's first hour
                // the hour's add, as the report counts it (the hour's own sample), then the hour's melt in four steps
                bool snowHour = RunSnowRules.MapAddHour(p[h], a[h], elevation, baseHeight, lapse, freezing);
                if (snowHour)
                    raw = Math.Min(RunSnowRules.SnowHeightScaleM, raw + RunSnowRules.MapAddM(p[h], 1f));
                if (g >= first && snowHour)
                    precipRuleCm += p[h] * 35f;   // the retired rule (precipitation x 0.35 m), for the INFO line only
                for (int sub = 0; sub < 4; sub++)
                {
                    float air = a[h] + (a[(h + 1) % 288] - a[h]) * sub / 4f - lapse * (elevation - baseHeight);
                    if (air > freezing)
                        raw = Math.Max(0f, raw - RunSnowRules.PackMeltM(melt, raw, air, 0.25f));
                }
                settled = float.IsNaN(settled) ? RunSnowRules.SettleStartM(raw) : RunSnowRules.SettleStepM(settled, rawRef, raw, 1f);
                rawRef = float.IsNaN(rawRef) ? raw : RunSnowRules.SettleRawRef(rawRef, raw);
                if (g < first)
                    continue;
                int season = SnowReportRules.SeasonHours(h, seasonStart, 288);
                hours++;
                float fallenCm = SnowReportRules.SnowfallCm(p, a, h, season, elevation, baseHeight, lapse, freezing);
                float gap = (raw - rawAtStart) * 100f - fallenCm;
                worstGap = Math.Max(worstGap, gap);
                if (gap > 0.5f)
                    under++;
                int depthCm = SnowReportRules.DepthCm(settled);
                if (SnowReportRules.SeasonShownCm(SnowReportRules.WholeCm(fallenCm), depthCm) < depthCm)
                    shownUnder++;
                int newRaw = SnowReportRules.WholeCm(SnowReportRules.SnowfallCm(p, a, h, SnowReportRules.HoursInWindow, elevation, baseHeight, lapse, freezing));
                peakNewRaw = Math.Max(peakNewRaw, newRaw);
                peakNew = Math.Max(peakNew, SnowReportRules.NewShownCm(newRaw, depthCm));
                // the 24-hour row as shown: settled, never over the depth row; the depth row's rise over the window
                int settledNew = SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(newRaw), depthCm);
                int slot = hours % SnowReportRules.HoursInWindow;
                int rise = hours > SnowReportRules.HoursInWindow ? Math.Max(0, depthCm - depthHist[slot]) : int.MaxValue;
                depthHist[slot] = depthCm;
                if (rise != int.MaxValue && settledNew > rise)
                    overRise++;
                if (settledNew > newRaw)
                    overFell++;
                // the row equals the depth row only when all the snow on the ground fell in the window; a load's first read too (SR-LOAD)
                bool older = newRaw < raw * 100f - 1f;
                float loadSettled = RunSnowRules.SettleStartM(raw);
                int loadDepth = SnowReportRules.DepthCm(loadSettled);
                if (older && depthCm > 0 && settledNew == depthCm)
                    atDepth++;
                if (older && loadDepth > 0 && SnowReportRules.NewShownCm(SnowReportRules.SettledNewCm(newRaw), loadDepth) == loadDepth)
                    atDepthLoad++;
                if (older && depthCm > 0 && SnowReportRules.NewShownCm(newRaw, depthCm) == depthCm)
                    atDepthOld++;
                if (newRaw >= stormFell)
                {
                    stormFell = newRaw;   // the storm day: the most snow fallen in a 24-hour window
                    stormSettledNew = settledNew;
                    stormRise = rise;
                }
                peakSettledNew = Math.Max(peakSettledNew, settledNew);
                if (h == febHour)
                {
                    febRaw = raw;
                    febSettled = settled;
                    febFallen = fallenCm;
                    febOld = precipRuleCm;
                }
            }
            Check(hours > 100, w, $"{hours} season hours simulated");
            Check(under == 0, w, $"{under} hour(s) the season total read under the map's rise since October 1 (worst {worstGap:F1} cm)");
            Check(shownUnder == 0, w, $"{shownUnder} hour(s) the season row read under the depth row");
            Check(SnowReportRules.SeasonShownCm(SnowReportRules.WholeCm(febFallen), SnowReportRules.DepthCm(febSettled)) >= SnowReportRules.DepthCm(febSettled) &&
                  febFallen >= (febRaw - rawAtStart) * 100f - 0.5f, w,
                  $"February: season {febFallen:F0} cm against a settled {febSettled * 100f:F0} cm (map {febRaw * 100f:F0} cm)");
            Check(overFell == 0, w, $"{overFell} hour(s) the settled 24-hour row read over what fell");
            Check(atDepth == 0 && atDepthLoad == 0, "SR-LOAD", $"the 24-hour row equals the depth row over older snow: {atDepth} hour(s) in play, " +
                  $"{atDepthLoad} as a load's first read (as fallen it did {atDepthOld} hour(s))");
            Console.WriteLine($"INFO  SR-LOAD the 24-hour row equals the depth row over older snow: as fallen {atDepthOld} of {hours} season hours, settled {atDepth} (in play) and {atDepthLoad} (first read after a load)");
            Check(stormSettledNew >= 0 && stormSettledNew < stormFell && stormSettledNew <= stormRise, w,
                  $"the storm day ({stormFell} cm fell in 24 h) reads {stormSettledNew} cm settled, not over the depth row's rise of {stormRise} cm");
            Console.WriteLine($"INFO  SR-SIM 24-hour row settled: storm day {stormSettledNew} cm ({stormFell} cm fell, depth row +{stormRise} cm), peak " +
                              $"{peakSettledNew} cm; {overRise} of {hours} season hours read over the depth row's 24-hour rise (the old pack settles under the new snow)");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  SR-SIM Corwen +{0:0} m, end of February: map {1:F2} m (October 1: {2:F2} m), depth row {3:F2} m settled, season row {4:F2} m " +
                "({5:F0} in); the retired precipitation x 0.35 m rule would read {6:F2} m; the 24-hour row peaks at {7} cm shown ({8} cm fell)", elevation, febRaw,
                rawAtStart, febSettled, febFallen / 100f, febFallen / 2.54f, febOld / 100f, peakNew, peakNewRaw));
        }

        private static void SectionSeason()
        {
            const string w = "SR-1 season";
            // 12 days a year: a month is 24 hours. October (9) starts at hour 216.
            Check(SnowReportRules.MonthStartHour(9, 12) == 216, w, "MonthStartHour(9, 12) != 216");
            Check(SnowReportRules.MonthStartHour(0, 12) == 0, w, "MonthStartHour(0, 12) != 0");
            // 1 day a year: a month is 2 hours. December (11) starts at hour 22.
            Check(SnowReportRules.MonthStartHour(11, 1) == 22, w, "MonthStartHour(11, 1) != 22");
            // Out of range clamps.
            Check(SnowReportRules.MonthStartHour(14, 12) == 264, w, "MonthStartHour(14, 12) != 264 (clamped to 11)");
            // The start hour is the first hour of that month (SkiDayRules.MonthOfHour) and the hour before is the month before.
            for (int days = 1; days <= 30; days++)
                for (int m = 1; m < 12; m++)
                {
                    int h = SnowReportRules.MonthStartHour(m, days);
                    if (SkiDayRules.MonthOfHour(h, days) != m || SkiDayRules.MonthOfHour(h - 1, days) != m - 1)
                    {
                        Check(false, w, $"MonthStartHour({m}, {days}) = {h} is not the month's first hour");
                        return;
                    }
                }
            // Season hours, the current hour included, wrapping over the year start (288 hours).
            Check(SnowReportRules.SeasonHours(220, 216, 288) == 5, w, "SeasonHours(220, 216, 288) != 5");
            Check(SnowReportRules.SeasonHours(216, 216, 288) == 1, w, "SeasonHours at the first hour != 1");
            Check(SnowReportRules.SeasonHours(10, 216, 288) == 83, w, "SeasonHours(10, 216, 288) != 83 (72 before the year start + 11)");
            Check(SnowReportRules.SeasonHours(215, 216, 288) == 288, w, "SeasonHours the hour before the start != 288 (a full year)");
            Check(SnowReportRules.SeasonHours(5, 0, 0) == 0, w, "SeasonHours with no hours != 0");
            SectionSeasonStart();
        }

        /// <summary>The snow season starts with the gun season (two months before the climate's winter), not with the pass season
        /// (July for a December winter): "counts from July 1" read wrong on a northern map. On the Lakeland year no hour from July through
        /// September snows at any height up to 1,500 m over the base, so October 1 loses no snowfall there.</summary>
        private static void SectionSeasonStart()
        {
            const string w = "SR-START";
            Check(SnowReportRules.SeasonFirstMonthOf(11f / 12f) == 10, w, $"a December winter: October ({SnowReportRules.SeasonFirstMonthOf(11f / 12f)})");
            Check(SnowReportRules.SeasonFirstMonthOf(5f / 12f) == 4, w, $"a June winter: April ({SnowReportRules.SeasonFirstMonthOf(5f / 12f)})");
            Check(SnowReportRules.SeasonFirstMonthOf(0f) == 11, w, $"a January winter: November ({SnowReportRules.SeasonFirstMonthOf(0f)})");
            Check(SnowReportRules.SeasonFirstMonthOf(1f + 11f / 12f) == 10 && SnowReportRules.SeasonFirstMonthOf(float.NaN) == 10, w,
                  "the winter start wraps; not finite reads the December winter");
            Check(SnowReportRules.SeasonFirstMonthOf(11f / 12f) != SkiMoneyRules.SeasonFirstMonthOf(11f / 12f), w,
                  $"the snow season is not the pass season (pass season month {SkiMoneyRules.SeasonFirstMonthOf(11f / 12f)})");
            string path = Path.Combine("tests", "ResortBatch", "fixtures", "climate", "ContinentalLakelandClimate.csv");
            if (!Check(File.Exists(path), w, "fixture missing: " + path))
                return;
            var temp = new List<float>();
            var precip = new List<float>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            if (!Check(temp.Count == 288, w, $"the Lakeland year has 288 game hours ({temp.Count})"))
                return;
            int julyFirst = SnowReportRules.MonthStartHour(6, 12), octoberFirst = SnowReportRules.MonthStartHour(9, 12);
            double lost = 0.0;
            for (float e = 0f; e <= 1500f; e += 100f)
                for (int h = julyFirst; h < octoberFirst; h++)
                    lost += SnowReportRules.HourSnowCm(precip[h], temp[h], e, 0f, 0.01f, 0f);
            Check(lost == 0.0, w, $"Lakeland, July through September, 0..1,500 m over the base: {lost:F1} cm of snow a July start would count");
        }

        private static void SectionHour()
        {
            const string w = "SR-2 hour";
            // Base height 0, lapse 0.01 °C per m (vanilla snowTemperatureHeightScale), freezing 0 °C.
            Check(Near(SnowReportRules.HourSnowCm(1f, -5f, 1000f, 0f, 0.01f, 0f), 33.3, 1e-4), w, "precip 1, -15 °C: 33.3 cm");
            Check(SnowReportRules.HourSnowCm(0.005f, -5f, 1000f, 0f, 0.01f, 0f) == 0f, w, "precip 0.005 is under the map's add threshold: no snow");
            Check(SnowReportRules.HourSnowCm(1f, 5f, 0f, 0f, 0.01f, 0f) == 0f, w, "5 °C at the base height: rain, no snow");
            // The same hour snows 600 m higher (5 - 6 = -1 °C): the elevation decides.
            Check(Near(SnowReportRules.HourSnowCm(0.5f, 5f, 600f, 0f, 0.01f, 0f), 33.3, 1e-4), w, "5 °C ambient, 600 m: -1 °C, 33.3 cm");
            Check(SnowReportRules.HourSnowCm(float.NaN, -5f, 0f, 0f, 0.01f, 0f) == 0f, w, "NaN precipitation: no snow");
            // SR-FLAT: the map adds the same per snowing hour at every precipitation (bridge reads: 0.15 / 0.5 / 1 gave 0.334 / 0.333 / 0.333 m, at
            // -2 and -10 C alike), so a light hour counts as much as a heavy one. Only the threshold and the freezing test decide.
            const string f = "SR-FLAT";
            float light = SnowReportRules.HourSnowCm(0.15f, -10f, 0f, 0f, 0.01f, 0f);
            Check(light == SnowReportRules.HourSnowCm(0.5f, -10f, 0f, 0f, 0.01f, 0f) && light == SnowReportRules.HourSnowCm(1f, -2f, 0f, 0f, 0.01f, 0f) &&
                  Near(light, 33.3, 1e-4), f, $"precipitation 0.15 / 0.5 / 1 (-10 and -2 C) add the same {light} cm");
            // The measured add threshold (bare ground, -0.5 C, per game hour): 0.10 / 0.09 / 0.03 add, 0.005 and 0 add nothing.
            Check(SnowReportRules.HourSnowCm(0.10f, -0.5f, 0f, 0f, 0.01f, 0f) == light && SnowReportRules.HourSnowCm(0.09f, -0.5f, 0f, 0f, 0.01f, 0f) == light &&
                  SnowReportRules.HourSnowCm(0.03f, -0.5f, 0f, 0f, 0.01f, 0f) == light, f, "precipitation 0.10 / 0.09 / 0.03 each add the full hour (measured)");
            Check(SnowReportRules.HourSnowCm(0.005f, -0.5f, 0f, 0f, 0.01f, 0f) == 0f && SnowReportRules.HourSnowCm(0f, -0.5f, 0f, 0f, 0.01f, 0f) == 0f, f,
                  "precipitation 0.005 and 0 add nothing (measured)");
            Check(RunSnowRules.MapAddPrecipMin > 0.005f && RunSnowRules.MapAddPrecipMin <= 0.03f && RunSnowRules.MapAddPrecipMin < SkiDayRules.SnowPrecipMin, f,
                  "the map's add threshold lies in the measured bracket (0.005, 0.03], under the powder rule's 0.1");
            Check(SnowReportRules.HourSnowCm(RunSnowRules.MapAddPrecipMin, -5f, 0f, 0f, 0.01f, 0f) == light &&
                  SnowReportRules.HourSnowCm(RunSnowRules.MapAddPrecipMin * 0.99f, -5f, 0f, 0f, 0.01f, 0f) == 0f, f, "the threshold is inclusive");
            // The measured cut on the lapsed air (bridge reads, precipitation 0.02, grid at 566.6 m, climate base height 530.75 m, lapse 0.01 C per m, so
            // lapsed air = climate temperature - 0.3585 C): climate -0.5 / +0.2 / +0.3 C (lapsed -0.86 / -0.16 / -0.06) add, +0.4 C (lapsed +0.04) adds nothing.
            // An earlier read at climate +0.1 C (lapsed -0.26) added and +0.5 C (lapsed +0.14) melted: both fit.
            Check(SnowReportRules.HourSnowCm(0.02f, -0.5f, 566.6f, 530.75f, 0.01f, 0f) == light && SnowReportRules.HourSnowCm(0.02f, 0.2f, 566.6f, 530.75f, 0.01f, 0f) == light &&
                  SnowReportRules.HourSnowCm(0.02f, 0.3f, 566.6f, 530.75f, 0.01f, 0f) == light && SnowReportRules.HourSnowCm(0.5f, 0.1f, 566.6f, 530.75f, 0.01f, 0f) == light,
                  f, "climate -0.5 / +0.2 / +0.3 / +0.1 C at the measured grid (lapsed air under 0 C) add the full hour (measured)");
            Check(SnowReportRules.HourSnowCm(0.02f, 0.4f, 566.6f, 530.75f, 0.01f, 0f) == 0f && SnowReportRules.HourSnowCm(0.5f, 0.5f, 566.6f, 530.75f, 0.01f, 0f) == 0f, f,
                  "climate +0.4 / +0.5 C at the measured grid (lapsed air over 0 C): no snow (measured: it melts)");
            Check(SnowReportRules.HourSnowCm(0.5f, 0f, 0f, 0f, 0.01f, 0f) == light && SnowReportRules.HourSnowCm(0.5f, 0.04f, 0f, 0f, 0.01f, 0f) == 0f, f,
                  "at the base, air 0 C adds and +0.04 C does not: no slack over freezing");
            Check(!RunSnowRules.MapAddHour(float.NaN, -5f, 0f, 0f, 0.01f, 0f) && !RunSnowRules.MapAddHour(0.5f, float.NaN, 0f, 0f, 0.01f, 0f) &&
                  !RunSnowRules.MapAddHour(0.5f, -5f, float.NaN, 0f, 0.01f, 0f), f, "MapAddHour: NaN adds nothing");
            Check(RunSnowRules.MapAddM(0.15f, 0.25f) == RunSnowRules.MapAddM(1f, 0.25f) && Near(RunSnowRules.MapAddM(0.15f, 0.25f), 0.08325, 1e-6) &&
                  RunSnowRules.MapAddM(0.005f, 0.25f) == 0f && RunSnowRules.MapAddM(float.NaN, 0.25f) == 0f, f, "MapAddM: flat per hour, 0 under the threshold and for NaN");
            Check(Near(RunSnowRules.MapAddPerPrecipHourM, 0.333, 1e-6) && Near(SnowReportRules.CmPerSnowHour, 33.3, 1e-4), f,
                  "the one rate is the measured 0.333 m per snowing hour (the bridge mean, 0.3333)");
        }

        private static void SectionSums()
        {
            const string w = "SR-3 sums";
            var precip = new float[288];
            var ambient = new float[288];
            for (int h = 0; h < 288; h++)
            {
                precip[h] = h < 24 ? 0.5f : 0f;
                ambient[h] = -2f;
            }
            // Hours 0..23 snow at 0.5 each: a flat 33.3 cm per snowing hour (the precipitation does not scale it), 24 x 33.3 = 799.2 cm.
            Check(Near(SnowReportRules.SnowfallCm(precip, ambient, 23, 24, 0f, 0f, 0.01f, 0f), 799.2, 1e-2), w, "24 h at hour 23 != 799.2");
            // At hour 5 the window is hours 5..0 and 287..270: 6 x 33.3 = 199.8 cm.
            Check(Near(SnowReportRules.SnowfallCm(precip, ambient, 5, 24, 0f, 0f, 0.01f, 0f), 199.8, 1e-2), w, "24 h at hour 5 != 199.8 (wrap)");
            // A window longer than the year counts each hour once.
            Check(Near(SnowReportRules.SnowfallCm(precip, ambient, 100, 1000, 0f, 0f, 0.01f, 0f), 799.2, 1e-2), w, "an over-long window != one year");
            // Too warm at 0 m with ambient +3 °C, snowing above 300 m: the summit gets it, the base does not.
            for (int h = 0; h < 288; h++)
                ambient[h] = 3f;
            Check(SnowReportRules.SnowfallCm(precip, ambient, 23, 24, 100f, 0f, 0.01f, 0f) == 0f, w, "base at 100 m (+2 °C) != 0");
            Check(Near(SnowReportRules.SnowfallCm(precip, ambient, 23, 24, 2000f, 0f, 0.01f, 0f), 799.2, 1e-2), w, "summit at 2,000 m != 799.2");
            Check(SnowReportRules.SnowfallCm(precip, ambient, 23, 24, float.NaN, 0f, 0.01f, 0f) == -1f, w, "NaN elevation != -1");
            Check(SnowReportRules.SnowfallCm(precip, new float[10], 23, 24, 0f, 0f, 0.01f, 0f) == -1f, w, "mismatched arrays != -1");
            Check(SnowReportRules.SnowfallCm(null, ambient, 23, 24, 0f, 0f, 0.01f, 0f) == -1f, w, "no samples != -1");
        }

        private static void SectionRounding()
        {
            const string w = "SR-4 rounding";
            Check(SnowReportRules.WholeCm(2.5f) == 3, w, "WholeCm(2.5) != 3");
            Check(SnowReportRules.WholeCm(0f) == 0, w, "WholeCm(0) != 0");
            Check(SnowReportRules.WholeCm(-0.1f) == -1, w, "WholeCm(-0.1) != -1");
            Check(SnowReportRules.WholeCm(float.NaN) == -1, w, "WholeCm(NaN) != -1");
            Check(SnowReportRules.DepthCm(1.62f) == 162, w, "DepthCm(1.62 m) != 162");
            Check(SnowReportRules.DepthCm(-1f) == -1, w, "DepthCm(-1) != -1");
        }
    }
}
