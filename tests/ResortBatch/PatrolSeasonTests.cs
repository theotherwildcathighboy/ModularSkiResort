// The ski patrol closed off-season must be open for the first avalanche control of a season. Where-tags `hazard/PC-n`.
//   PC-1  no deadlock, every state: a patrol that the resort closed opens on the danger, on an open trail and on snow in the work season.
//   PC-2  no deadlock, the worst case: a resort whose trails open only while the patrol is open still opens, and closes in summer.
//   PC-3  every fixture climate, two years, no trail snow reported: the danger alone opens the patrol before the danger of the morning
//         control. So the control runs as with a patrol open all year, and no trail closes for danger.
//   PC-5  a load: an open patrol keeps its close until the first hazard pass has given the danger, and the wait ends.
//   PC-4  the player's own switch, the close that waits for the end of the danger, and the sources.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class PatrolSeasonTests
    {
        private const string ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const float WinterStart = 11f / 12f, WinterEnd = 14f / 12f;   // December to February
        private const string Season = "SeasonAutumn";                          // a name that decides nothing: the window does
        private const OffSeasonRules.CloseKind Patrol = OffSeasonRules.CloseKind.Patrol;
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            EveryState();
            WorstCase();
            FirstControl();
            PlayerAndDanger();
            Load();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, "hazard/" + where, msg);

        /// <summary>The patrol of one area, stepped as OffSeasonStaffSystem steps it (StepRests, then SyncClosing).</summary>
        private sealed class Hut
        {
            public bool Inactive, Ours;
            public int Closes, Opens;
            private OffSeasonRules.RestState m_Rest;
            private bool m_Held;   // the close waits for the end of the danger
            private int m_Waited;

            public void Step(bool off, bool guns, bool openSeason, int danger, bool openTrail, bool snow, bool dangerKnown = true)
            {
                bool season = OffSeasonRules.WorkSeason(Patrol, guns, openSeason);
                bool due = OffSeasonRules.RestDue(ref m_Rest, off && !season, false), now = off && openTrail;
                bool work = Ours && OffSeasonRules.PatrolWork(season, off ? danger : -1, now, snow), urgent = off && OffSeasonRules.PatrolDanger(danger) || now;
                m_Held &= !Inactive;
                if (OffSeasonRules.AwaitsDanger(off, !Inactive && (due || m_Held), dangerKnown, m_Waited))
                {
                    urgent = true;
                    m_Waited++;
                }
                due = OffSeasonRules.PatrolCloseDue(due, urgent, ref m_Held);
                switch (OffSeasonRules.ServiceActionOf(true, true, true, off, season || urgent, work, due, Inactive, Ours, false))
                {
                    case OffSeasonRules.CloseAction.Close: Inactive = Ours = true; Closes++; break;
                    case OffSeasonRules.CloseAction.Open: Inactive = Ours = false; Opens++; m_Held = off && !season; break;
                }
            }
        }

        private static void EveryState()
        {
            Check(OffSeasonRules.PatrolDangerWord == (int)DangerLevel.Moderate && AvalancheRules.ModerateAt < AvalancheRules.ControlAt, "PC-1",
                  "the patrol opens at Moderate, under the danger of the morning control");
            for (int m = 0; m < 96; m++)
            {
                bool guns = (m & 1) != 0, open = (m & 2) != 0, trail = (m & 4) != 0, snow = (m & 8) != 0;
                int danger = m / 16 - 1;   // -1 (hazards off) .. 4
                var hut = new Hut();
                hut.Step(true, false, false, -1, false, false);   // summer
                bool wasClosed = hut.Inactive && hut.Ours;
                hut.Step(true, guns, open, danger, trail, snow);
                bool want = danger >= 1 || trail || (snow && (guns || open));
                if (!Check(wasClosed && hut.Inactive == !want && hut.Ours == !want, "PC-1", $"guns {guns}, open season {open}, danger word {danger}, open trail {trail}, snow {snow}: want {(want ? "open" : "closed")}"))
                    break;
            }
        }

        private static void WorstCase()
        {
            var hut = new Hut();
            string log = "";
            bool wasOpen = true, off = false;
            for (int k = 0; k < 24; k++)   // from May on, twice through the year
            {
                int month = (4 + k) % 12;
                bool guns = month >= 9 || month < 3, openSeason = month >= 10 || month < 5, snow = month >= 9 || month < 4;
                bool trail = openSeason && snow && !hut.Inactive;   // the coupling the game does not have: no patrol, no open trail
                off = !trail && !(openSeason && !off);
                hut.Step(off, guns, openSeason, -1, trail, snow);
                if (hut.Inactive == wasOpen)
                {
                    wasOpen = !hut.Inactive;
                    log += (wasOpen ? "open " : "close ") + (month + 1) + ";";
                }
            }
            Check(log == "close 6;open 10;close 6;open 10;", "PC-2", "a year of a resort whose trails wait for the patrol: " + log);
        }

        private static void FirstControl()
        {
            int years = 0, preSeason = 0, controls = 0, summerHours = 0, mostCloses = 0;
            double least = double.PositiveInfinity;
            foreach (string path in Directory.GetFiles(ClimateDir, "*.csv"))
            {
                HazardTests.ReadClimate(path, out float[] temp, out float[] precip);
                if (temp.Length != 288)
                    continue;
                string name = Path.GetFileNameWithoutExtension(path);
                foreach (float above in new[] { 0f, 290f, 500f, 1000f, 1500f, 2000f })
                    foreach (float terrain in new[] { 0.57f, 0.8f, 1f })
                        foreach (int frequency in new[] { 100, 200 })
                        {
                            years++;
                            string at = $"{name} +{above} m T {terrain} F{frequency}";
                            var hut = new Hut();
                            double scale = AvalancheRules.StormScaleAt(precip, temp, above, 0f, 0.01f, 0f, out _, out _);
                            HazardState seasonal = default, allYear = default;
                            double prev = double.NaN;
                            int openedAt = -1;
                            bool ok = true;
                            for (int h = 5 * 24; h < 5 * 24 + 2 * 288 && ok; h++)   // from June on; the area never opens a trail
                            {
                                int hour = h % 288, day = h / 24;
                                float date = hour / 288f;
                                uint now = (uint)Math.Round((h + 1) * AvalancheRules.FramesPerHour);
                                AvalancheRules.Weather(precip, temp, hour, AvalancheRules.RingHours, above, 0f, 0.01f, 0f, out double cm, out int warm);
                                double danger = AvalancheRules.DangerOf(terrain, cm, warm, scale, frequency);
                                // the hourly pass reads the coverage of the hours before it: the patrol steps after it
                                bool covered = !hut.Inactive;
                                HazardState before = seasonal;
                                seasonal = AvalancheRules.Step(seasonal, danger, prev, covered, now, h % 24, day);
                                allYear = AvalancheRules.Step(allYear, danger, prev, true, now, h % 24, day);
                                ok = Check(h == 5 * 24 || covered || danger < AvalancheRules.ControlAt, "PC-3", $"{at}: danger {danger:F2} at hour {hour} with the patrol closed") &&
                                     Check((seasonal.Flags & AvalancheRules.FlagRiskClosed) == 0, "PC-3", $"{at}: a trail closed for danger at hour {hour}") &&
                                     Check(AvalancheRules.ReasonOf(allYear, now) == HazardReason.None || AvalancheRules.ReasonOf(seasonal, now) == HazardReason.Control, "PC-3",
                                         $"{at}: a patrol open all year keeps the trail closed at hour {hour}, this one does not");
                                if ((seasonal.Flags & AvalancheRules.FlagControlToday) != 0 && before.DayKey != seasonal.DayKey)
                                {
                                    controls++;
                                    if (openedAt >= 0)
                                    {
                                        least = Math.Min(least, h - openedAt);
                                        openedAt = -1;
                                        preSeason++;
                                    }
                                }
                                prev = danger;
                                bool was = hut.Inactive;
                                hut.Step(true, SnowGunPlumeRules.InGunSeason(Season, date, WinterStart, WinterEnd),
                                    SnowGunPlumeRules.InOpenSeason(Season, date, WinterStart, WinterEnd), (int)AvalancheRules.LevelOf(danger), false, false);
                                if (was && !hut.Inactive)
                                    openedAt = h;
                                bool summer = hour >= 5 * 24 && hour < 9 * 24, moderate = AvalancheRules.LevelOf(danger) >= DangerLevel.Moderate;
                                if (summer && moderate)
                                    summerHours++;
                                ok &= Check(!summer || hut.Inactive == !moderate, "PC-3", $"{at}: hour {hour} of the summer, danger {danger:F2}, patrol {(hut.Inactive ? "closed" : "open")}");
                            }
                            mostCloses = Math.Max(mostCloses, hut.Closes);
                        }
            }
            Console.WriteLine($"INFO  hazard/PC-3 {years} runs of two years with no open trail: {controls} control mornings, {preSeason} of them the first after the patrol " +
                              $"opened, at the earliest {least:F0} h after it; {summerHours} hours from June to September with the danger that opens it; at most {mostCloses} closes");
            Check(mostCloses <= 8, "PC-3", $"{mostCloses} closes in two years: the patrol flaps");
            Check(years >= 200 && preSeason > 0, "PC-3", $"{years} runs, {preSeason} first controls: the replay is empty");
        }

        private static void Load()
        {
            foreach (int danger in new[] { -1, 0, 1, 3 })
            {
                var hut = new Hut();   // open in the save, summer, no other building closed
                for (int i = 0; i < 12; i++)
                    hut.Step(true, false, false, -1, false, false, false);
                bool waited = !hut.Inactive && hut.Closes == 0;
                hut.Step(true, false, false, danger, false, false);
                bool right = hut.Inactive == (danger < 1);
                hut.Step(true, false, false, 0, false, false);
                Check(waited && right && hut.Closes == 1 && hut.Opens == 0 && hut.Ours, "PC-5", $"a load with danger word {danger}: {hut.Closes} closes, {hut.Opens} opens");
            }
            var stalled = new Hut();
            for (int i = 0; i < OffSeasonRules.DangerWaitMaxPolls; i++)
                stalled.Step(true, false, false, -1, false, false, false);
            bool open = !stalled.Inactive;
            stalled.Step(true, false, false, -1, false, false, false);
            Check(open && stalled.Inactive && stalled.Ours, "PC-5", "a first pass that never comes keeps the patrol open");
            var closed = new Hut { Inactive = true, Ours = true };
            closed.Step(true, false, false, -1, false, false, false);
            Check(closed.Inactive && closed.Opens == 0, "PC-5", "a danger that is not known yet opened a closed patrol");
            Check(OffSeasonRules.DangerWaitMaxPolls > HazardRules.SliceCap + 1 + HazardRules.TreeDeferCap, "PC-5", "the wait ends before the last slice of the first pass");
            string src = File.ReadAllText("mod/SkiResortMod/Systems/OffSeasonStaffSystem.cs");
            Check(src.Contains("OffSeasonRules.AwaitsDanger(off, !inactive && (due || held), SkiHazardSystem.DangerKnown, m_DangerWaitPolls)") &&
                  src.Contains("OffSeasonRules.PatrolDanger(danger) || openTrail || awaits;") && src.Contains("m_DangerWaitPolls++;"), "PC-5",
                  "OffSeasonStaffSystem does not hold a patrol's close until the danger is known");
        }

        private static void PlayerAndDanger()
        {
            // switched off by the player: neither danger nor snow opens it, and it gets no marker
            var hut = new Hut { Inactive = true };
            hut.Step(true, false, false, 4, false, false);
            hut.Step(true, true, true, 4, true, true);
            Check(hut.Inactive && !hut.Ours && hut.Opens == 0, "PC-4", "a patrol the player switched off was opened or marked");
            // switched on by the player in summer: it stays on until the next season is over
            hut = new Hut();
            hut.Step(true, false, false, -1, false, false);
            hut.Inactive = hut.Ours = false;
            for (int i = 0; i < 9; i++)
                hut.Step(true, false, false, -1, false, false);
            Check(hut.Closes == 1 && !hut.Inactive, "PC-4", "a patrol the player switched on in summer closed again");
            hut.Step(false, true, true, -1, true, true);
            hut.Step(true, false, false, -1, false, false);
            Check(hut.Closes == 2, "PC-4", "... and it closes with the next season");
            // danger at the end of the season: the close waits, once
            hut = new Hut();
            hut.Step(false, false, true, 2, true, true);
            hut.Step(true, false, false, 2, false, true);
            bool waited = !hut.Inactive;
            hut.Step(true, false, false, 1, false, true);
            waited &= !hut.Inactive;
            hut.Step(true, false, false, 0, false, true);
            hut.Step(true, false, false, 0, false, true);
            Check(waited && hut.Inactive && hut.Closes == 1 && hut.Opens == 0, "PC-4", "the close waits for the end of the danger, then comes once");
            // a storm in August opens it for the time of the danger; the player's switch-off in that time wins
            hut = new Hut();
            foreach (int danger in new[] { 0, 1, 2, 1, 0, 0 })
                hut.Step(true, false, false, danger, false, false);
            Check(hut.Inactive && hut.Ours && hut.Closes == 2 && hut.Opens == 1, "PC-4", "a storm in August opens the patrol once and leaves it closed");
            hut.Step(true, false, false, 1, false, false);
            hut.Inactive = true;
            hut.Step(true, false, false, 1, false, false);
            hut.Step(true, false, false, 0, false, false);
            Check(!hut.Ours && hut.Closes == 2, "PC-4", "a patrol the player switched off in that storm got the resort's marker");
            string src = File.ReadAllText("mod/SkiResortMod/Systems/OffSeasonStaffSystem.cs");
            Check(src.Contains("OffSeasonRules.PatrolWork(workSeason, danger, openTrail,") && src.Contains("OffSeasonRules.PatrolCloseDue(due, urgent, ref held)") &&
                  src.Contains("bool tram = kind == OffSeasonRules.CloseKind.Lodge ? TramLodge(b)") &&
                  src.Contains(": kind == OffSeasonRules.CloseKind.Depot && m_TramAreas.Contains(sign);"), "PC-4",
                  "OffSeasonStaffSystem asks PatrolWork, holds the close, and keeps no patrol open for a tram");
        }
    }
}
