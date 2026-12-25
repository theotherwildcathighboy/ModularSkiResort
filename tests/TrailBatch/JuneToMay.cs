// TB-JM: a ski area whose own months cover the whole year, from June to May, hour by hour over three years on a December winter
// (SeasonWindowRules, TrailSnowRules.GatedState, OffSeasonRules, OperationsRules, HubRules.Season).
//   TB-JM1 the dates: open in every hour, never over, the guns allowed in every hour, one key step a year at the start of June 1.
//   TB-JM2 a normal climate (snow from November to April): the trails, the staff and the lodges are as with the map's own months in every
//          hour: half staff and closed lodges from June 1 to the first snow, no layoff in a January thaw.
//   TB-JM3 an arctic climate with snow all year: the trails never close, also over June 1, and nobody is laid off.
//   TB-JM4 an arctic climate with a snowless July: the area opened in June, so it keeps its staff and lodges through July.
//   TB-JM5 the free season without a shed and a pump house ends on June 1, or at once when the months are set in June to October.

using System;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const int JuneHours = 3 * 288;   // from November 1, 2030: 12 days a year, one day a month

        private struct JuneYear
        {
            public bool[] Open, Staffed;
        }

        /// <summary>One ski area over three years. <paramref name="snow"/>: the hour of the year (0 = January 1, 00:00) has enough snow.</summary>
        private static JuneYear JuneRun(SeasonWindow w, Func<int, bool> snow)
        {
            var run = new JuneYear { Open = new bool[JuneHours], Staffed = new bool[JuneHours] };
            RunSnowState trail = RunSnowState.Unknown;
            var area = new OffSeasonState();
            int opened = OffSeasonRules.NeverOpened;
            float held = 0f;
            for (int i = 0; i < JuneHours; i++)
            {
                int hour = (240 + i) % 288, year = 2030 + (240 + i) / 288;
                float date = (hour + 0.5f) / 288f;
                bool open = SeasonWindowRules.Open(w, date, SnowGunPlumeRules.InOpenSeason("Any", date, w.WinterStart, w.WinterEnd));
                int key = SeasonWindowRules.Key(w, year, date);
                trail = TrailSnowRules.GatedState(trail, snow(hour) ? 1f : 0f, ref held, 1f, hour % 24 == 7, open, true,
                    TrailSnowRules.SeasonEnds(SeasonWindowRules.Over(w, date), hour % 24 == 7, hour % 24));
                bool noRun = trail != RunSnowState.Open;
                OffSeasonRules.Step(ref area, noRun, (uint)(i * 10923), OffSeasonRules.StaysInSeason(open, opened, key));
                if (OffSeasonRules.MarksOpened(area, noRun, open))
                    opened = key;
                run.Open[i] = !noRun;
                run.Staffed[i] = !area.Off;
            }
            return run;
        }

        private static void JuneToMayTests()
        {
            var climate = new SeasonClimate { WinterStart = 11f / 12f, WinterEnd = 14f / 12f };
            SeasonWindow june = SeasonWindowRules.OwnMonths(climate, 5, 4), map = SeasonWindowRules.Automatic(climate, 0);

            int closed = 0, dry = 0, steps = 0, wrongDay = 0, last = SeasonWindowRules.Key(june, 2030, 0f);
            for (int i = 0; i < 3 * 288; i++)
            {
                float date = i % 288 / 288f;
                int key = SeasonWindowRules.Key(june, 2030 + i / 288, date);
                if (!SeasonWindowRules.Open(june, date, false) || SeasonWindowRules.Over(june, date))
                    closed++;
                if (!SeasonWindowRules.Guns(june, date, false))
                    dry++;
                if (key != last)
                {
                    steps += key - last;
                    if (i % 288 != 5 * 24)
                        wrongDay++;
                }
                last = key;
            }
            Check(closed == 0 && dry == 0, "TB-JM1", $"June to May is closed in {closed} hours and forbids the guns in {dry}");
            Check(steps == 3 && wrongDay == 0, "TB-JM1", $"{steps} key steps in three years, {wrongDay} not on June 1");
            Check(SeasonWindowRules.Key(june, 2030, 5.01f / 12f) == SnowGunPlumeRules.OpenSeasonKey(2030, 11f / 12f, climate.WinterStart), "TB-JM1",
                  "the season that opens on June 1 is not the coming winter's");

            // a normal climate: snow from noon on November 1 to noon on April 1, with a thaw of 14 hours in January
            bool Normal(int h) => (h >= 252 || h < 84) && !(h >= 4 && h < 18);
            JuneYear own = JuneRun(june, Normal), auto = JuneRun(map, Normal);
            int trails = 0, staff = 0, july = 0;
            for (int i = 0; i < JuneHours; i++)
            {
                int hour = (240 + i) % 288;
                trails += own.Open[i] != auto.Open[i] ? 1 : 0;
                staff += own.Staffed[i] != auto.Staffed[i] && i >= 24 ? 1 : 0;
                july += (own.Staffed[i] || own.Open[i]) && hour >= 6 * 24 && hour < 7 * 24 ? 1 : 0;
                if (hour >= 10 && hour < 24 && i > 288 && !own.Staffed[i])
                    staff++;
            }
            Check(trails == 0 && staff == 0, "TB-JM2", $"a normal climate: {trails} trail hours and {staff} staff hours are not as with the map's months");
            Check(july == 0, "TB-JM2", $"a normal climate: open or fully staffed in {july} hours of a snowless July");
            Check(HubRules.Season(true, 5, 0, true, true, false, true, 18f, 0f, 2f, true, true, false) == SeasonHint.TooWarm, "TB-JM2", "the hub calls the open season a summer closure");

            JuneYear arctic = JuneRun(june, h => true);
            Check(Array.LastIndexOf(arctic.Open, false) < 32 && Array.LastIndexOf(arctic.Staffed, false) < 32, "TB-JM3", "snow all year: a trail closes, or somebody is laid off");

            JuneYear bare = JuneRun(june, h => h < 6 * 24 || h >= 7 * 24);
            int open = 0, off = 0;
            for (int i = 288; i < JuneHours; i++)
            {
                int hour = (240 + i) % 288;
                open += bare.Open[i] && hour >= 6 * 24 && hour < 7 * 24 ? 1 : 0;
                off += bare.Staffed[i] ? 0 : 1;
            }
            Check(open == 0 && off == 0, "TB-JM4", $"a snowless arctic July: {open} trail hours open, {off} hours with half staff");

            // the free season of a save from 1.1, with the months set on any day after the load
            int wrong = 0;
            for (int load = 0; load < 12; load++)
            {
                int stored = OperationsRules.FirstValue(false, SeasonWindowRules.Key(map, 2030, (load + 0.5f) / 12f));
                for (int m = load; m < load + 24; m++)
                {
                    float date = (m % 12 + 0.5f) / 12f;
                    int year = 2030 + m / 12, firstJune = load < 5 ? 5 : load < 10 ? load : 17;   // June 1, at once in June to October, the next June 1
                    bool force = OperationsRules.InForceFor(stored, SeasonWindowRules.Key(june, year, date), SnowGunPlumeRules.OpenSeasonKey(year, date, climate.WinterStart));
                    if (force != (m >= firstJune))
                        wrong++;
                }
            }
            Check(wrong == 0, "TB-JM5", wrong + " months where the free season does not end on June 1 (at once in June to October)");
        }
    }
}
