// SlopeLoadTests - the snow load of a trail's start zone (SlopeLoadRules.cs).
//   AV-W1  the hour: snow adds, settles and thaws, never below zero; the step over many hours is the hours one by one, over the year's end too
//   AV-W2  the size of a blast by the load, what a slide leaves, the size roll and the factor on a natural slide's chance
//   AV-W3  a zone that is cleared every day can never reach a large blast, on any weather; a covered trail never does without the player's own choice
//   AV-W4  source gates: no blast without the read of who is in the way, no question left out, the load never touches the danger; what is new to the player
//   AV-W5  years on every climate: slides, blasts and buildings for "always cleared", "one morning in three" and "never", with and without the factor, and with the size by the day's snow alone

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SlopeLoadTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems", ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const int Years = 2000;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Hours(check);
            Sizes(check);
            Cleared(check);
            Gates(check);
            Batch(check);
        }

        private static bool Near(double a, double b, double e = 1e-4) => Math.Abs(a - b) <= e;

        private static void Hours(Func<bool, string, string, bool> check)
        {
            const float add = RunSnowRules.MapAddPerPrecipHourM;
            check(Near(SlopeLoadRules.Hour(0f, true, -5f), add) && Near(SlopeLoadRules.Hour(0f, false, -5f), 0f) && SlopeLoadRules.Hour(0.1f, false, 2f) == 0f, "AV-W1", "snow, a dry hour or a warm one on a bare slope is wrong");
            float day = 10f;
            for (int h = 0; h < 24; h++)
                day = SlopeLoadRules.Hour(day, false, -5f);
            check(Near(day, 10.0 * Math.Exp(-0.25), 0.01), "AV-W1", "a cold day does not take 22 % of the load: " + day);
            check(SlopeLoadRules.Hour(10f, false, 1f) < SlopeLoadRules.Hour(10f, false, 0f) && SlopeLoadRules.Hour(10f, false, -9f) == SlopeLoadRules.Hour(10f, false, 0f) && SlopeLoadRules.Hour(float.NaN, true, 0f) == 0f &&
                  SlopeLoadRules.Hour(100f, true, -5f) == SlopeLoadRules.MostM, "AV-W1", "thaw, NaN or the upper end is wrong");
            var rain = new float[48];
            var air = new float[48];
            for (int h = 0; h < 48; h++)
            {
                rain[h] = h % 5 < 3 ? 1f : 0f;
                air[h] = h > 30 && h < 34 ? 4f : -3f;
            }
            foreach (int from in new[] { 0, 29, 40, 47 })
            {
                float one = 2f, all = SlopeLoadRules.Until(2f, from, (from + 20) % 48, rain, air, 100f, 0f, 0.01f, 0f);
                for (int k = 1; k <= 20; k++)
                    one = SlopeLoadRules.Until(one, (from + k - 1) % 48, (from + k) % 48, rain, air, 100f, 0f, 0.01f, 0f);
                check(Near(one, all), "AV-W1", $"20 hours from {from} on are not the hours one by one: {all} and {one}");
            }
            check(SlopeLoadRules.Until(3f, 7, 7, rain, air, 100f, 0f, 0.01f, 0f) == 3f && SlopeLoadRules.Until(3f, 7, 9, null, air, 100f, 0f, 0.01f, 0f) == 3f, "AV-W1", "the same hour or no table changes the load");
        }

        private static void Sizes(Func<bool, string, string, bool> check)
        {
            foreach ((float load, int size) in new[] { (0f, 1), (8.99f, 1), (9f, 3), (10.49f, 3), (10.5f, 4), (11.99f, 4), (12f, 5), (16f, 5) })
                check(SlopeLoadRules.BlastSize(load) == size, "AV-W2", $"{load} m gives a blast of size {SlopeLoadRules.BlastSize(load)}, not {size}");
            check(SlopeLoadRules.Left(8f, 1) == 4f && SlopeLoadRules.Left(8f, 2) == 2f && SlopeLoadRules.Left(8f, 3) == 0f && SlopeLoadRules.Left(8f, 5) == 0f, "AV-W2", "what a slide leaves is wrong");
            check(SlopeLoadRules.ChanceFactor(0f) == 1.0 && SlopeLoadRules.ChanceFactor(4.5f) == 1.0 && Near(SlopeLoadRules.ChanceFactor(8.25f), 2.0) && SlopeLoadRules.ChanceFactor(12f) == 3.0 && SlopeLoadRules.ChanceFactor(16f) == 3.0,
                  "AV-W2", "the factor is not 1 up to 4.5 m and 3 from 12 m on");
            check(HazardSlideRules.Chance(0.39) * SlopeLoadRules.ChanceFactor(16f) == 0.0, "AV-W2", "the load alone starts a slide");
            check(Near(AvalancheSizeRules.Odds(1.0, SlopeLoadRules.SizeLoad(9f)), 1.8) && Near(AvalancheSizeRules.Odds(0.4, SlopeLoadRules.SizeLoad(0f)), 0.6) &&
                  Near(AvalancheSizeRules.Odds(1.0, SlopeLoadRules.SizeLoad(16f)), 2.1), "AV-W2", "the size odds of a load are wrong");
            HazardState s = SlopeLoadRules.Held(new HazardState { Flags = AvalancheRules.FlagRiskClosed | 1 << 20 }, 5000, 77);
            check(AvalancheRules.ReasonOf(s, 5000) == HazardReason.Control && AvalancheRules.ReasonOf(s, AvalancheRules.FrameAfter(s.UntilFrame, 5000) ? (uint)s.UntilFrame + 1 : 5000) == HazardReason.None && s.DayKey == 77 &&
                  (s.Flags & 1 << 20) != 0 && AvalancheRules.FrameAfter(s.UntilFrame, 5000 + (uint)AvalancheRules.FramesPerHour), "AV-W2", "a held trail is not closed until past the next pass, or lost a flag bit");
            check(SlopeLoadRules.StateOf(true, false, false, false, true) == LoadHold.Auto && SlopeLoadRules.StateOf(true, false, false, false, false) == LoadHold.Asks &&
                  SlopeLoadRules.StateOf(true, false, false, true, true) == LoadHold.Kept && SlopeLoadRules.StateOf(true, false, true, false, false) == LoadHold.Ordered, "AV-W2", "a blast that reaches something does not ask");
            foreach (bool any in new[] { false, true })
                check(SlopeLoadRules.StateOf(false, any, any, any, any) == LoadHold.Bare && SlopeLoadRules.StateOf(true, true, any, any, any) == LoadHold.Closed, "AV-W2",
                      "a trail without a patrol or a cannon is held, or a blast is due on a trail that the player closed");
            check(!SlopeLoadRules.Holds(LoadHold.Bare) && !SlopeLoadRules.Holds(LoadHold.Closed) && SlopeLoadRules.Holds(LoadHold.Auto) && SlopeLoadRules.Holds(LoadHold.Asks) && SlopeLoadRules.Holds(LoadHold.Kept) &&
                  SlopeLoadRules.Holds(LoadHold.Ordered), "AV-W2", "the wrong states close a trail");
            HazardState calm = CannonDayRules.Step(default, 0.1, true, 5000, 5.2, 9), due = CannonDayRules.Step(default, 0.1, true, 5000, 5.2, 9, true), idle = CannonDayRules.Step(default, 0.1, false, 5000, 5.2, 9, true);
            check(!CannonDayRules.ControlledOn(calm, 9) && CannonDayRules.ControlledOn(due, 9) && !CannonDayRules.ControlledOn(idle, 9), "AV-W2", "a cannon does not clear a calm day's snow, or fires when it cannot");
        }

        private static void Cleared(Func<bool, string, string, bool> check)
        {
            float worst = SlopeLoadRules.RoutineM, after = 0f;   // just under the bar yesterday, or cleared
            for (int h = 0; h < 24; h++)
            {
                worst = SlopeLoadRules.Hour(worst, true, -5f);
                after = SlopeLoadRules.Hour(after, true, -5f);
            }
            check(worst < SlopeLoadRules.HighM && after < SlopeLoadRules.HighM, "AV-W3", $"a day of snow brings {worst:F2} m: a large blast on a trail that is cleared every day");
            for (float m = 0f; m <= SlopeLoadRules.MostM; m += 0.25f)
                foreach (bool covered in new[] { false, true })
                    foreach (bool skipped in new[] { false, true })
                        foreach (bool large in new[] { false, true })
                            foreach (int gap in new[] { 0, 1, 2, 3, 287 })
                            {
                                float got = SlopeLoadRules.Capped(m, covered, skipped, large, gap);
                                bool free = large && gap <= 2 && (!covered || skipped);   // only nature on a bare trail, or the player's own choice
                                check(got == (free || m < 9f ? m : SlopeLoadRules.CapM) && (free || SlopeLoadRules.BlastSize(got) < SlopeLoadRules.LargeSize), "AV-W3",
                                      $"{m} m, covered {covered}, skipped {skipped}, large slides {large}, {gap} hours since the last count: {got} m");
                            }
            check(SlopeLoadRules.HoursSince(286, 1, 288) == 3 && SlopeLoadRules.HoursSince(5, 5, 288) == 0 && SlopeLoadRules.HoursSince(5, 9, 0) == 0, "AV-W3", "the hours since the last count are wrong over the year's end, or without a table");
            var snow = new float[48];
            var frost = new float[48];
            for (int h = 0; h < 48; h++)
            {
                snow[h] = 1f;
                frost[h] = -9f;
            }
            float late = SlopeLoadRules.MostM;   // a new patrol in the worst winter: the snow of months, a storm that never ends, a clearing each morning
            for (int h = 1; h <= 480; h++)
            {
                late = SlopeLoadRules.Capped(SlopeLoadRules.Until(late, (h - 1) % 48, h % 48, snow, frost, 100f, 0f, 0.01f, 0f), true, false, true, 1);
                if (h % 24 != 6)
                    continue;
                check(SlopeLoadRules.BlastSize(late) < SlopeLoadRules.LargeSize, "AV-W3", $"a new patrol's blast after {h} hours starts a large avalanche");
                late = 0f;
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  load/AV-W3 24 hours of snow on {0} m that nobody cleared: {1:F2} m, a large blast needs {2}", SlopeLoadRules.RoutineM, worst, SlopeLoadRules.HighM));
        }

        private static void Gates(Func<bool, string, string, bool> check)
        {
            string load = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Load.cs")), reach = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Reach.cs")), rules = File.ReadAllText(Path.Combine(SystemsDir, "AvalancheRules.cs"));
            int at = load.IndexOf("private bool BlastLarge(", StringComparison.Ordinal), end = load.IndexOf("// ----", at + 1, StringComparison.Ordinal);
            string blast = at < 0 ? "" : load.Substring(at, end - at);
            int first = blast.IndexOf("if (PeopleAt(trail, l.Path, now)", StringComparison.Ordinal), seen = blast.IndexOf("CountReach(", StringComparison.Ordinal), people = blast.IndexOf("Occupancy(trail, aimed", StringComparison.Ordinal), pay = blast.IndexOf("PayBlast(", StringComparison.Ordinal),
                slide = blast.IndexOf("Slide(trail, aimed", StringComparison.Ordinal);
            check(first > 0 && seen > first && people > seen && pay > people && slide > pay, "AV-W4", "a large blast does not read the known people, then what it reaches, then all people, then the money, before the slide");
            check(load.Split(new[] { "Slide(trail, aimed" }, StringSplitOptions.None).Length == 2 && load.Split(new[] { "SlopeLoadRules.MoreThanShown(l.Path.HasNew(seen.Path), l.Size, seen.Size," }, StringSplitOptions.None).Length == 2 &&
                  blast.Contains("if (ordered ? l.Order.Exceeded(l.Path.HasNew, l.Size, CostOf(m)) : l.Path.HasNew(before))") && blast.Contains("hits.RemoveAll(b => !shown.Buildings.Contains(b.Entity))"), "AV-W4", "a second place starts a large blast, or it reaches more than the player saw");
            check(load.Contains("l.State == LoadHold.Ordered || (l.State == LoadHold.Auto && AvalancheMorningRules.QuietWindow(hour))"), "AV-W4", "a blast without an order can come while the lifts run, or with a question open");
            foreach (string kind in new[] { "Buildings", "Streets", "Lifts", "Trails" })
                check(load.Contains($"SlopeLoadRules.AnyNew({kind}, seen.{kind})"), "AV-W4", "the player is not asked again about new " + kind);
            check(load.Contains("Buildings.Count + Streets.Count + Lifts.Count + Trails.Count == 0") && reach.Contains("run.Size >= SlopeLoadRules.TrailsFromSize && !PlayerClosedTrail(c.Trail)"), "AV-W4",
                  "an open trail in the way of a large avalanche does not need a question");
            check(SlopeLoadRules.TrailsFromSize == 4, "AV-W4", "the size from which on the trails in the way count moved");
            check(SlopeLoadRules.AnyNew(new[] { 1, 3 }, new[] { 1, 2 }) && !SlopeLoadRules.AnyNew(new[] { 2 }, new[] { 1, 2 }) && !SlopeLoadRules.AnyNew(new int[0], new int[0]), "AV-W4",
                  "one building in the place of another is not new, or a building less is");
            check(!SlopeLoadRules.MoreThanShown(false, 4, 4, 1500, 1500) && !SlopeLoadRules.MoreThanShown(false, 3, 4, 150, 1500) && SlopeLoadRules.MoreThanShown(true, 4, 4, 1500, 1500) &&
                  SlopeLoadRules.MoreThanShown(false, 5, 4, 1500, 1500) && SlopeLoadRules.MoreThanShown(false, 4, 4, 1500, 150), "AV-W4", "a new thing, a larger avalanche or a higher price does not ask again, or less does");
            Orders(check);
            int choose = load.IndexOf("internal bool ChooseLoad(", StringComparison.Ordinal), given = load.IndexOf(".Order = ", StringComparison.Ordinal);
            check(choose > 0 && given > choose && load.IndexOf("if (more || !CanPayLoad(m))", choose, StringComparison.Ordinal) < given && load.Split(new[] { ".Order = " }, StringSplitOptions.None).Length == 2 &&
                  !reach.Contains(".Order = ") && reach.Contains("if (l.State == LoadHold.Ordered && l.Order.Exceeded(l.Path.HasNew, l.Size, CostOf(m)))"), "AV-W4", "a new count changes what the player approved, or is not compared with it");
            int off = load.IndexOf("internal void EndLoadsWhenOff()", StringComparison.Ordinal), tick = load.IndexOf("private void LoadTick(", StringComparison.Ordinal);
            string ends = off < 0 ? "" : load.Substring(off, load.IndexOf("Published();", off, StringComparison.Ordinal) - off), ticks = tick < 0 ? "" : load.Substring(tick, load.IndexOf("double hour", tick, StringComparison.Ordinal) - tick);
            check(ends.Contains("|| LargeOn)") && ends.Contains("SetChoice(trail, 0);") && ends.Contains("m_High.Clear();") && ends.Contains("ClearLoads();") && ticks.Contains("EndLoadsWhenOff();"), "AV-W4",
                  "with the large slides switched off an order or a row waits for the next pass");
            string hub = File.ReadAllText(Path.Combine(SystemsDir, "SkiResortHubUISystem.Load.cs"));
            int ask = hub.IndexOf("from?.EndLoadsWhenOff();", StringComparison.Ordinal);
            check(ask > 0 && ask < hub.IndexOf("from.LoadRevision", StringComparison.Ordinal), "AV-W4", "the hub shows a blast that was switched off while the game is paused");
            string slides = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Slide.cs"));
            int own = blast.IndexOf("m_OwnBlast = true;", StringComparison.Ordinal), over = blast.IndexOf("m_OwnBlast = false;", StringComparison.Ordinal), last = blast.IndexOf("finally", StringComparison.Ordinal);
            check(own > 0 && slide > own && last > slide && over > last && load.Split(new[] { "m_OwnBlast = " }, StringSplitOptions.None).Length == 3 &&
                  slides.Contains("if (m_OwnBlast)\n                SkiRecordSystem.Current?.NoteBlast(") && slides.Contains("else\n                SkiRecordSystem.Current?.NoteSlide(") &&
                  slides.Contains("m_OwnBlast ? Entity.Null : m.Gate, trail);") && slides.Split(new[] { "NoteSlide(" }, StringSplitOptions.None).Length == 2, "AV-W4",
                  "a blast of the resort counts for more than its own kind of record, or a natural slide after it counts for none");
            check(load.Contains("? LoadSize(trail, m) : (byte)0;") && load.Split(new[] { "MaxSizeOn(" }, StringSplitOptions.None).Length == 1 && load.Contains("WarmSize();"), "AV-W4", "every pass walks the largest slide of every trail with deep snow");
            check(load.Contains("if (!due || l.Due ||") && load.Split(new[] { "CountReach(" }, StringSplitOptions.None).Length == 4, "AV-W4", "a blast does not wait for the count, or a whole count at once runs at more places than the order, the blast and the dev bridge");
            check(string.Join(" ", ((LoadHold[])Enum.GetValues(typeof(LoadHold))).Where(s => s != LoadHold.Closed && s != LoadHold.Auto).OrderByDescending(SlopeLoadRules.CountRank)) == "Ordered Asks Kept Bare" &&
                  SlopeLoadRules.CountRank(LoadHold.Auto) == SlopeLoadRules.CountRank(LoadHold.Asks) && reach.Contains("if (kv.Value.Due && SlopeLoadRules.CountRank(kv.Value.State) > rank)"), "AV-W4", "a trail that waits for a blast is not counted before the others");
            check(load.Contains("l.SeenTrails != m_Trails.Version ||") && load.Contains("l.SeenTerrain != m_Trails.TerrainKey || !l.SeenZone.Equals(ZoneOf(m)));"), "AV-W4", "a finished row stays as it is after terraforming");
            string order = choose < 0 ? "" : load.Substring(choose, load.IndexOf("private static int CostOf(", choose, StringComparison.Ordinal) - choose);
            foreach (string at1 in new[] { blast, order })
                check(at1.IndexOf("if (!SizeNow(trail, m, ref l))", StringComparison.Ordinal) > 0 && at1.IndexOf("if (!SizeNow(trail, m, ref l))", StringComparison.Ordinal) < at1.IndexOf("CountReach(", StringComparison.Ordinal), "AV-W4", "an order or a blast takes the largest slide from before the last terraforming");
            check(load.Contains("byte most = TakeSize(trail, m);") && order.IndexOf("m_PathScanned = false;", StringComparison.Ordinal) > 0 && order.IndexOf("m_PathScanned = false;", StringComparison.Ordinal) < order.IndexOf("CountReach(", StringComparison.Ordinal), "AV-W4", "an order while the game is paused misses what the player just built");
            check(load.Contains("SkiResortSettings.AvalanchesOn && NaturalDisastersOn"), "AV-W4", "a large blast ignores the avalanche or the natural disaster switch");
            foreach (string file in new[] { "SkiHazardSystem.Slide.cs", "SkiHazardSystem.Daytime.cs" })
                check(File.ReadAllText(Path.Combine(SystemsDir, file)).Contains(file.Contains("Slide.cs") ? "NaturalDisastersOn, m.Covered, hourOfDay" : "m.Covered, hourOfDay, HazardRules.TakesSkiers("), "AV-W4",
                      "a natural slide can come down on a trail with a patrol or a cannon: " + file);
            int routine = load.IndexOf("private void ClearRoutine(", StringComparison.Ordinal);
            string clear = routine < 0 ? "" : load.Substring(routine, load.IndexOf("LoadCleared(trail);", routine, StringComparison.Ordinal) - routine);
            check(clear.Contains("!m_High.ContainsKey(trail)") && !clear.Contains("PlayerClosedTrail"), "AV-W4", "the patrol does not clear a trail that the player closed, or takes a high load with a small release");
            string look = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"));
            check(look.Contains("if (!m.HasRelease || m_High.ContainsKey(trail))") && look.Contains("LoadSkipped(trail);"), "AV-W4", "a small release takes a high load, or a morning that the player let go by is not remembered");
            int stop = blast.IndexOf("if (PlayerClosedTrail(trail))", StringComparison.Ordinal);
            check(stop > 0 && stop < first, "AV-W4", "a blast does not first ask for the player's closed trail, or the reason for it is given in another case too");
            check(!rules.Contains("SlopeLoadRules"), "AV-W4", "the danger reads the snow load: the closures and the avalanche mornings would move");
        }

        /// <summary>The player approved size 4 with the things 1 and 2, for 1,500. Then the counts of the next days.</summary>
        private static void Orders(Func<bool, string, string, bool> check)
        {
            var order = new LoadOrder<int[]>(new[] { 1, 2 }, 4, 1500);
            bool More(int size, int cost, params int[] now) => order.Exceeded(seen => SlopeLoadRules.AnyNew(now, seen), size, cost);
            check(!More(4, 1500, 1, 2) && !More(3, 1500) && !More(4, 1500, 2, 1) && !More(3, 150, 1) && !More(4, 1500, 1), "AV-W4", "a slide that settled and grew back to what the player approved asks a second time");
            check(More(5, 1500, 1, 2) && More(4, 1500, 1, 3) && More(3, 1500, 3) && More(4, 1501, 1, 2) && !More(4, 1500, 1, 2), "AV-W4", "a slide that does or costs more than the player approved does not ask, or the approved order moved");
            check(default(LoadOrder<int[]>).Exceeded(seen => false, 1, 0), "AV-W4", "an order that is not known after a load fires without a question");
        }

        // ------------------------------------------------------------------------------------------------ the years

        private struct Sum
        {
            public double Small, Large, Buildings, BlastBuildings, MaxM;
            public double[] Blasts, Natural;

            public void Add(in Sum o)
            {
                Small += o.Small;
                Large += o.Large;
                Buildings += o.Buildings;
                BlastBuildings += o.BlastBuildings;
                MaxM = Math.Max(MaxM, o.MaxM);
                Blasts ??= new double[6];
                Natural ??= new double[6];
                for (int i = 0; i < 6; i++)
                {
                    Blasts[i] += o.Blasts[i];
                    Natural[i] += o.Natural[i];
                }
            }
        }

        /// <summary>A trail with something to destroy all along its path. <paramref name="works"/>: the share of the mornings on which someone clears it.</summary>
        private static Sum Trail(float[] air, float[] rain, float y, float terrain, double works, bool factor, int seed, bool byLoad = true)
        {
            int n = air.Length;
            double scale = AvalancheRules.StormScaleAt(rain, air, y, 0f, 0.01f, 0f, out _, out _);
            double[] h = new double[n], day = new double[n];
            for (int i = 0; i < n; i++)
            {
                AvalancheRules.Weather(rain, air, i, AvalancheRules.RingHours, y, 0f, 0.01f, 0f, out double cm, out int warm);
                h[i] = AvalancheRules.DangerOf(terrain, cm, warm, scale, 100);
                day[i] = AvalancheRules.LoadTerm(cm * scale);
            }
            var rng = new Random(seed);
            var r = new Sum { Blasts = new double[6], Natural = new double[6] };
            float load = 0f;
            int debris = 0;
            for (int t = 0; t < n * (Years + 1); t++)
            {
                int hour = t % n;
                load = SlopeLoadRules.Until(load, (hour + n - 1) % n, hour, rain, air, y, 0f, 0.01f, 0f);
                debris--;
                if (t == n)
                    r = new Sum { Blasts = new double[6], Natural = new double[6] };   // the first year fills the slope
                r.MaxM = Math.Max(r.MaxM, load);
                if (hour % 24 != 5 || debris > 0)
                    continue;
                if (rng.NextDouble() < works)
                {
                    if (load < SlopeLoadRules.RoutineM)
                        continue;
                    byte size = SlopeLoadRules.BlastSize(load);
                    r.Blasts[size]++;
                    r.BlastBuildings += size >= SlopeLoadRules.LargeSize ? AvalancheSizeRules.Buildings(size) : 0;
                    load = 0f;
                }
                else if (rng.NextDouble() < Math.Min(1.0, HazardSlideRules.Chance(h[hour]) * (factor ? SlopeLoadRules.ChanceFactor(load) : 1.0)))
                {
                    byte size = AvalancheSizeRules.Roll(h[hour], byLoad ? SlopeLoadRules.SizeLoad(load) : day[hour], rng.NextDouble());
                    r.Natural[size]++;
                    if (size >= SlopeLoadRules.LargeSize)
                        r.Large++;
                    else
                        r.Small++;
                    r.Buildings += AvalancheSizeRules.Buildings(size);
                    load = SlopeLoadRules.Left(load, size);
                    debris = (int)AvalancheSizeRules.ClearHours(size, false);
                }
            }
            return r;
        }

        private static void Batch(Func<bool, string, string, bool> check)
        {
            var regimes = new (string Name, double Works, bool Factor, bool ByLoad)[]
                { ("always", 1.0, true, true), ("one in 3", 1.0 / 3.0, true, true), ("never", 0.0, true, true), ("never, no factor", 0.0, false, true), ("never, no load", 0.0, false, false) };
            foreach (float terrain in new[] { 1f, 0.85f, 0.7f })
            {
                var all = new Sum[regimes.Length];
                int places = 0;
                foreach ((string name, float[] heights) in HazardTests.Climates)
                {
                    HazardTests.ReadClimate(Path.Combine(ClimateDir, name + ".csv"), out float[] air, out float[] rain);
                    foreach (float y in heights)
                    {
                        places++;
                        for (int i = 0; i < regimes.Length; i++)
                        {
                            Sum s = Trail(air, rain, y, terrain, regimes[i].Works, regimes[i].Factor, 4711 + places, regimes[i].ByLoad);
                            all[i].Add(s);
                            string at = $"{name} +{y} m, slope {terrain}, {regimes[i].Name}";
                            if (i == 0)
                                check(s.Small + s.Large + s.Blasts[3] + s.Blasts[4] + s.Blasts[5] == 0, "AV-W5", at + ": a slide or a large blast on a trail that is cleared every morning");
                            if (terrain == 1f && i > 1)
                                Print($"{name} +{y} m", regimes[i].Name, s, 1);
                        }
                    }
                }
                for (int i = 0; i < regimes.Length; i++)
                    Print($"ALL {places} places, slope {terrain.ToString(CultureInfo.InvariantCulture)}", regimes[i].Name, all[i], places);
                double never = all[2].Buildings / places / Years, before = all[3].Buildings / places / Years;
                check(never <= 0.1 && never >= before * 0.99, "AV-W5", $"slope {terrain}: a trail that nobody clears loses {never:F3} buildings a year where its path is full of them, without the factor {before:F3}");
                check(terrain < 1f || never > before * 1.5, "AV-W5", "the factor does not show");
                check(all[1].Blasts[1] > 0 && all[1].Blasts[3] + all[1].Blasts[4] + all[1].Blasts[5] < 0.15 * all[1].Blasts[1], "AV-W5", "one cleared morning in three brings many large blasts");
            }
        }

        private static void Print(string where, string who, in Sum s, int places)
        {
            double y = 1.0 / places / Years;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  load/AV-W5 {0,-42} {1,-17} a trail and year: natural size 1..5 {2:F4} {3:F4} {11:F4} {12:F4} {13:F4}, buildings {4:F3} | blasts small {5:F2}, size 3 {6:F3}, 4 {7:F3}, 5 {8:F3}, buildings if all fired {9:F3} | most snow {10:F1} m",
                where, who, s.Natural[1] * y, s.Natural[2] * y, s.Buildings * y, s.Blasts[1] * y, s.Blasts[3] * y, s.Blasts[4] * y, s.Blasts[5] * y, s.BlastBuildings * y, s.MaxM, s.Natural[3] * y, s.Natural[4] * y, s.Natural[5] * y));
        }
    }
}
