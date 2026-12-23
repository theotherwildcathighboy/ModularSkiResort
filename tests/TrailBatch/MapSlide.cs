// The avalanches outside the ski areas (MapSlideRules, SkiMapSlideSystem) on the real terrain of two cities and on made numbers.
//   AV-W1 the budget: a snowy year has its number of slides, a dry year none, the frequency option scales it, and a storm can bring
//   several; AV-W2 the dice;
//   AV-W3 a slide runs down the line of the danger map, as far as its size; AV-W4 the damage by size, speed, side and integrity;
//   AV-W5 who is spared; AV-W6 slides never share ground with each other or a ski area; AV-W7 the front's times; AV-W8 the seam: the map
//   part names no type of the resort, and does nothing with the option off; AV-W9 what ends a slide and what a save keeps.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void MapSlideTests()
        {
            // AV-W1: 288 hours, a winter with three storms; the rest is cold and dry
            const int hours = 288;
            float[] cold = Enumerable.Repeat(-8f, hours).ToArray(), dry = new float[hours], snow = new float[hours];
            foreach (int from in new[] { 20, 60, 250 })
                for (int h = from; h < from + 16; h++)
                    snow[h] = 0.9f;
            double Year(float[] precip, int pct)
            {
                double[] year = new double[hours], small = new double[hours];
                MapSlideRules.AddBand(year, small, precip, cold, 900f, 1f, 1f, 500f, 0.0065f, 0f);
                double sum = year.Sum();
                return year.Sum(d => MapSlideRules.HourChance(d, sum, MapSlideRules.SlidesPerYear, pct));
            }
            double normal = Year(snow, 100);
            Check(normal > 0.5 && normal <= MapSlideRules.SlidesPerYear + 1e-9, "AV-W1", $"three storms bring {normal:F2} slides a year, want up to {MapSlideRules.SlidesPerYear}");
            Check(Year(dry, 200) == 0.0, "AV-W1", "a year without snow has a slide");
            Check(Year(snow, 200) > 1.5 * normal && Year(snow, 25) < 0.5 * normal, "AV-W1", $"the frequency option: {Year(snow, 25):F2} / {normal:F2} / {Year(snow, 200):F2}");
            Check(MapSlideRules.HourChance(double.NaN, 5.0, 1.5, 100) == 0.0 && MapSlideRules.HourChance(1.0, double.NaN, 1.5, 100) == 0.0 && MapSlideRules.HourChance(1.0, 1.0, 1e9, 100) == MapSlideRules.HourChanceMax &&
                  MapSlideRules.Excess(double.NaN) == 0.0, "AV-W1", "broken numbers start a slide");

            // AV-W1, over many years with a roll each hour: the same number a year, and several in one storm
            foreach ((string what, int[] storms, int pct) in new[] { ("three storms", new[] { 20, 60, 250 }, 100), ("three storms", new[] { 20, 60, 250 }, 200), ("one of them over New Year", new[] { 70, 150, 280 }, 100) })
            {
                var fall = new float[hours];
                foreach (int from in storms)
                    for (int h = from; h < from + 16; h++)
                        fall[h % hours] = 0.9f;
                double[] year = new double[hours], small = new double[hours];
                MapSlideRules.AddBand(year, small, fall, cold, 900f, 1f, 1f, 500f, 0.0065f, 0f);
                double sum = year.Sum(), want = year.Sum(d => MapSlideRules.HourChance(d, sum, MapSlideRules.SlidesPerYear, pct));
                const int years = 20000;
                int slides = 0, sameDay = 0, nextHour = 0, last = int.MinValue / 2;
                for (int h = 0; h < years * hours; h++)
                {
                    if (MapSlideRules.Dice(h, 77u, 1) >= MapSlideRules.HourChance(year[h % hours], sum, MapSlideRules.SlidesPerYear, pct))
                        continue;
                    sameDay += h - last < 24 ? 1 : 0;
                    nextHour += h - last == 1 ? 1 : 0;
                    last = h;
                    slides++;
                }
                Check(math.abs(slides / (double)years - want) < 0.03 * want, "AV-W1", $"{what}, frequency {pct}: {slides / (double)years:F3} slides a year, want {want:F3}");
                Check(sameDay > years / 50 && nextHour > 0, "AV-W1", $"{what}, frequency {pct}: in {years} years {sameDay} slides follow another within a day, {nextHour} in the next hour");
            }

            // AV-W2
            var dice = Enumerable.Range(0, 20000).Select(h => MapSlideRules.Dice(h, 77u, 1)).ToArray();
            Check(dice.All(d => d >= 0.0 && d < 1.0) && math.abs(dice.Average() - 0.5) < 0.01 && MapSlideRules.Dice(5, 77u, 1) == dice[5] && MapSlideRules.Dice(5, 78u, 1) != dice[5] &&
                  MapSlideRules.Dice(5, 77u, 2) != dice[5], "AV-W2", $"the dice: mean {dice.Average():F3}");
            Check(MapSlideRules.Pick(new double[] { 0, 2, 0, 1, 0 }, 0.0) == 1 && MapSlideRules.Pick(new double[] { 0, 2, 0, 1, 0 }, 0.7) == 3 && MapSlideRules.Pick(new double[] { 0, 2, 0, 1, 0 }, 0.999999999999) == 3 &&
                  MapSlideRules.Pick(new double[3], 0.5) == -1 && MapSlideRules.Pick(new double[0], 0.5) == -1, "AV-W2", "the pick by weight");
            Check(dice.Take(2000).All(d => (0b101000 >> MapSlideRules.SizeAmong(0.9, d, 0b101000) & 1) != 0) && MapSlideRules.SizeAmong(0.9, 0.5, 0) == 0, "AV-W2", "a size that was not allowed came up");
            double large = dice.Count(d => MapSlideRules.SizeAmong(0.95, d, 0b111100) >= 4) / (double)dice.Length;
            Check(large < 0.4, "AV-W2", $"{large:P0} of the slides are size 4 or 5");

            // AV-W3
            foreach ((string map, HostGrid grid) in AvalancheMaps())
            {
                HostGrid g = grid;
                Scan(ref g);
                float off = 0f;
                int shorter = 0, bad = 0;
                foreach (AvalancheZone z in g.Zones.Where((_, i) => i % 7 == 0))
                {
                    float2[] line = g.Path(z);
                    for (byte size = 1; size <= z.Size; size++)
                    {
                        AvalancheZone s = MapSlideRules.SlideOn(z, size);
                        var pts = new List<float3> { default };
                        float2[] walk = MapSlideRules.Lay(g.At, ref s, pts);
                        if (walk == null || s.From != 1 || s.Count != walk.Length || pts.Count != 1 + s.Count || s.Size != size || s.LengthM > z.LengthM + 0.01f ||
                            size < z.Size && s.LengthM > AvalancheSizeRules.PathM(size) + 0.01f || size == z.Size && (s.LengthM != z.LengthM || s.HalfM != z.HalfM))
                        {
                            bad++;
                            continue;
                        }
                        shorter += size < z.Size ? 1 : 0;
                        foreach (float2 p in walk)
                        {
                            float d2 = float.PositiveInfinity;
                            for (int i = 0; i + 1 < line.Length; i++)
                                d2 = math.min(d2, HazardSlideRules.PointSegDist2(p, line[i], line[i + 1]));
                            off = math.max(off, math.sqrt(d2) / z.HalfM);
                        }
                    }
                }
                Check(bad == 0 && shorter > 0, "AV-W3", $"{map}: {bad} slides do not lie on their path, {shorter} are shorter than it");
                // the map leaves out points that lie this near to the straight line between their neighbors
                Check(off < AvalancheZoneRules.StraightShare + 0.02f, "AV-W3", $"{map}: a slide runs {off:P0} of its half width beside the line that the danger map shows");
            }

            // AV-W4: a path of 500 m; a refinery's 15,000 and a cottage's 12,000
            float Hit(byte size, float along, float side, float integrity) => MapSlideRules.DamageOf(size, MapSlideRules.Force(along, 500f, side * side), integrity);
            float Worst(byte size, float integrity) => Enumerable.Range(0, 501).Max(i => Hit(size, i, 0f, integrity));
            Check(Worst(1, 12000f) == 0f && Worst(2, 15000f) < 0.3f && Worst(3, 15000f) < 1f && Worst(3, 12000f) >= 1f && Worst(4, 15000f) >= 1f && Worst(5, 15000f) >= 1f, "AV-W4",
                $"a direct hit on 15,000: {Worst(2, 15000f):P0} / {Worst(3, 15000f):P0} / {Worst(4, 15000f):P0} / {Worst(5, 15000f):P0} for size 2 to 5");
            Check(Hit(5, 0f, 0f, 15000f) == 0f && Hit(5, 500f, 0f, 15000f) == 0f && Hit(5, 480f, 0f, 15000f) < 0.3f && Hit(5, 250f, 1f, 15000f) == 0f && Hit(4, 250f, 0.8f, 15000f) < 0.6f, "AV-W4",
                $"a slide is weak at its start, its end and its side: {Hit(5, 480f, 0f, 15000f):P0} 20 m above the end, {Hit(4, 250f, 0.8f, 15000f):P0} near the side");
            for (int i = 0; i < 250; i++)
                Check(Hit(4, i, 0f, 15000f) <= Hit(4, i + 1, 0f, 15000f) + 1e-6f, "AV-W4", "the load falls while the slide speeds up");
            Check(MapSlideRules.DamageOf(5, 1f, 1e8f) == 0f && MapSlideRules.DamageOf(5, float.NaN, 15000f) == 0f && MapSlideRules.DamageOf(5, 1f, 0f) == 1f, "AV-W4", "an indestructible building or broken numbers");

            // AV-W5
            MapSlideFate Fate(float damage, float total, bool spare = false, bool people = false, bool busy = false, bool gone = false, float integrity = 15000f) =>
                MapSlideRules.FateOf(gone, integrity, spare, people, busy, damage, total);
            Check(Fate(0.4f, 0.4f) == MapSlideFate.Damage && Fate(0.4f, 1f) == MapSlideFate.Destroy && Fate(0.01f, 1f) == MapSlideFate.Nothing && Fate(float.NaN, 1f) == MapSlideFate.Nothing, "AV-W5", "damage first, collapse at 100 %");
            Check(Fate(1f, 1f, spare: true, people: true) == MapSlideFate.People && Fate(0.4f, 0.4f, spare: true, people: true) == MapSlideFate.People && Fate(1f, 1f, spare: true) == MapSlideFate.Destroy &&
                  Fate(1f, 1f, people: true) == MapSlideFate.Destroy, "AV-W5", "with injuries off, only a building with people inside is spared");
            Check(Fate(1f, 1f, gone: true) == MapSlideFate.Gone && Fate(1f, 1f, integrity: 1e8f) == MapSlideFate.Indestructible && Fate(1f, 1f, busy: true) == MapSlideFate.Busy, "AV-W5", "what the game never destroys stays");

            // AV-W6
            float2[] a = { new float2(0f, 0f), new float2(0f, 100f), new float2(0f, 200f) }, b = { new float2(60f, 50f), new float2(60f, 300f) };
            Check(MapSlideRules.Overlap(a, 31f, b, 31f) && !MapSlideRules.Overlap(a, 29f, b, 29f) && MapSlideRules.Overlap(b, 31f, a, 31f), "AV-W6", "two slides 60 m apart touch when their half widths make 60 m");
            var trail = new OwnStretch { A = new float2(-50f, 150f), B = new float2(50f, 150f), HalfM = 10f };
            Check(MapSlideRules.OnStretch(a[1], a[2], 5f, trail) && !MapSlideRules.OnStretch(a[0], a[1], 5f, trail) && MapSlideRules.OnStretch(a[0], a[1], 41f, trail), "AV-W6", "a path that crosses a trail is not the ski area's");

            // AV-W7
            Check(MapSlideRules.FrontS(0f, 500f) == 0f && MapSlideRules.FrontS(500f, 500f) == AvalancheCloudRules.StaggerS(500f) && MapSlideRules.FrontS(200f, 500f) < MapSlideRules.FrontS(300f, 500f) &&
                  MapSlideRules.FrontS(900f, 500f) == AvalancheCloudRules.StaggerS(500f), "AV-W7", "the front does not run from the crown to the toe");

            // AV-W8
            string dir = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            foreach (string file in Directory.GetFiles(dir, "*.cs").Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(MapSlide|SkiMapSlide|SkiAvalancheMapSystem)")))
            {
                string code = Regex.Replace(File.ReadAllText(file), @"//[^\n]*", "");
                Match m = Regex.Match(code, @"\b(SkiHazardSystem|TrailSystem|TrailRibbonSystem|SkiHubUISystem|SkiPatrol\w*|SkierCensusSystem|SkiResortCensus\w*|SkiTrail\w*|SkiDaySystem|SkiAvalancheCloudSystem)\b");
                Check(!m.Success, "AV-W8", $"{Path.GetFileName(file)} names {m.Value}: the map part reads the resort only through IMapSlideHost");
            }
            string sys = File.ReadAllText(Path.Combine(dir, "SkiMapSlideSystem.cs"));
            int off0 = sys.IndexOf("if (!SkiResortSettings.AvalanchesWholeMapOn)", StringComparison.Ordinal);
            // AV-W9: what ends a slide, and what a save keeps (source gates: the system needs the game)
            string put = "Put(city, row, r);", steps = sys.Substring(sys.IndexOf("private void Run(", StringComparison.Ordinal));
            Check(sys.Contains("r.m_State != SkiMapSlide.Lying && !host.DisastersOn ?"), "AV-W9", "a slide that runs goes on with Natural disasters off");
            Check(sys.Contains("if (m_Slides[0].Own != 0)"), "AV-W9", "only a slide that is due asks whether its path touches a ski area");
            Check(steps.IndexOf(put, StringComparison.Ordinal) < steps.IndexOf("switch (Hit(", StringComparison.Ordinal) && steps.IndexOf(put, steps.IndexOf("r.m_State = SkiMapSlide.Lying;", StringComparison.Ordinal), StringComparison.Ordinal) <
                  steps.IndexOf("EndWarning(city);", StringComparison.Ordinal), "AV-W9", "the row is written after a step that can fail: a load hits a building twice");
            string side = File.ReadAllText(Path.Combine(dir, "SkiHazardSystem.MapSlide.cs")), jobs = File.ReadAllText(Path.Combine(dir, "SkiAvalancheMapSystem.Jobs.cs"));
            Check(side.Contains("m_MergedQuery.ToEntityArray(") && side.Contains("HasComponent<SkiMergedLodge>(building)") && jobs.Contains("OwnBuildings.Contains(prefab) || OwnBuildings.Contains(e)"), "AV-W9",
                "a building merged into a ski area is hit");
            // several slides at once: each hour rolls once and for itself, an answer goes to the slide that asked, the warning ends with the last
            string hourly = File.ReadAllText(Path.Combine(dir, "SkiMapSlideSystem.Hour.cs")), warn = File.ReadAllText(Path.Combine(dir, "SkiMapSlideSystem.Warning.cs"));
            Check(hourly.Contains("m_LastHour = hour;\n            if (first || !host.DisastersOn || m_Live.Count >= MapSlideRules.MaxLying)\n                return;") || hourly.Contains("m_LastHour = hour;\r\n            if (first || !host.DisastersOn || m_Live.Count >= MapSlideRules.MaxLying)\r\n                return;"), "AV-W9",
                "an hour's roll waits for more than the first hour after a load, the disasters setting and the most slides at once");
            Check(hourly.Contains("Taken(city, line, s.HalfM, true)"), "AV-W9", "a slide starts on the ground of another one");
            Check(sys.Contains("m_Asked = live;") && sys.Contains("if (live != m_Asked ||"), "AV-W9", "the map's answer goes to another slide than the one that asked");
            Check(warn.Contains("if (!AllLying(city) ||") && warn.Contains("math.max(run.m_EndFrame, other.m_EndFrame)"), "AV-W9", "the end of one slide ends the warning of the next");
            Check(off0 > 0 && off0 < sys.IndexOf("SkiAvalancheMapSystem map = SkiAvalancheMapSystem.Current;", StringComparison.Ordinal), "AV-W8", "with the option off the system still asks the map");
        }
    }
}
