// PrintGate.cs - PR: the printed trail map. The rules of its sheet as tables (percents, the trail table's order, heights that add up, the
// second sheet), and on a printed picture: every lift and trail named, no name on another one, the game's own trail numbers.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class PrintGate
    {
        public static void Run(Action<bool, string, string> check)
        {
            check(PrintSheet.Percents(new[] { 2, 7, 6, 6 }).SequenceEqual(new[] { 9, 33, 29, 29 }), "PR-percent", "2, 7, 6 and 6 of 21 trails are 9, 33, 29 and 29 %");
            check(PrintSheet.Percents(new[] { 1, 1, 1 }).SequenceEqual(new[] { 34, 33, 33 }) && PrintSheet.Percents(new[] { 0, 5 }).SequenceEqual(new[] { 0, 100 }) && PrintSheet.Percents(new int[4]).Sum() == 0,
                "PR-percent", "equal thirds, one difficulty only, no trail");
            var rnd = new System.Random(5);
            int bad = 0;
            for (int k = 0; k < 2000; k++)
            {
                int[] n = Enumerable.Range(0, 1 + rnd.Next(6)).Select(_ => rnd.Next(rnd.Next(2) == 0 ? 4 : 90)).ToArray(), p = PrintSheet.Percents(n);
                float all = n.Sum();
                if (all > 0f && (p.Sum() != 100 || Enumerable.Range(0, n.Length).Any(i => math.abs(p[i] - 100f * n[i] / all) >= 1f || n[i] == 0 && p[i] != 0)))
                    bad++;
            }
            check(bad == 0, "PR-percent", $"2,000 random splits add up to 100, each within one of its exact share ({bad} do not)");

            var rows = new List<PrintSheet.TrailRow> { Row(0, "Switchback"), Row(14, "Vertigo"), Row(2, "Rime Ridge"), Row(0, "Hidden Couloir"), Row(1, "Ledges") };
            PrintSheet.Sort(rows);
            check(string.Join(",", rows.Select(r => r.Name)) == "Ledges,Rime Ridge,Vertigo,Hidden Couloir,Switchback", "PR-table", "the table goes by number, trails without one follow by name");
            check(!PrintSheet.OwnSheet(21) && !PrintSheet.OwnSheet(24) && PrintSheet.OwnSheet(25) && PrintSheet.OwnSheet(60), "PR-table", "24 trails fit on the poster, 25 take a second sheet");
            foreach (float unit in new[] { 1f, 3.28084f })
            {
                int off = 0;
                for (int k = 0; k < 500; k++)
                {
                    float top = 3000f * (float)rnd.NextDouble(), low = top * (float)rnd.NextDouble();
                    if (math.round(PrintSheet.Drop(top, low, unit) * unit) != math.round(top * unit) - math.round(low * unit))
                        off++;
                }
                check(off == 0, "PR-table", $"top minus bottom is the drop the row shows, {(unit == 1f ? "meters" : "feet")} ({off} of 500 are not)");
            }
        }

        private static PrintSheet.TrailRow Row(int number, string name) => new PrintSheet.TrailRow { Number = number, Name = name };

        /// <summary>The numbers of the trail table against the capture's own (state.json, by name and number together).</summary>
        public static void Numbers(string sceneDir, Scene s, Action<bool, string, string> check, Action<string> info)
        {
            string file = Path.Combine(sceneDir, "state.json");
            var want = new List<string>();
            if (File.Exists(file))
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(file)))
                    if (doc.RootElement.TryGetProperty("trails", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement t in list.EnumerateArray())
                            if (t.TryGetProperty("number", out JsonElement n) && t.TryGetProperty("name", out JsonElement name))
                                want.Add(n.GetInt32() + " " + name.GetString());
            if (want.Count == 0)
            {
                info("PR-number: the capture has no trail numbers of the game");
                return;
            }
            var have = Poster.TrailFacts(s, false, out _).Trails.Select(r => r.Number + " " + r.Name).ToList();
            var wrong = have.Where(h => !want.Contains(h)).ToList();
            check(wrong.Count == 0, "PR-number", $"{have.Count} trails carry the game's own number ({string.Join(", ", wrong)})");
        }

        /// <summary>Two names of a printed picture that lie on each other (their boxes without the air around them).</summary>
        public static List<string> Overlaps(PanoramaPasses.IFloats boxes, int stride, Func<int, string> nameOf)
        {
            var hit = new HashSet<string>();
            int n = boxes.Count / stride;
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    int i = a * stride, j = b * stride, oa = (int)boxes.Get(i + 6), ob = (int)boxes.Get(j + 6);
                    if (oa == ob)
                        continue;
                    float2 d = new float2(boxes.Get(j) - boxes.Get(i), boxes.Get(j + 1) - boxes.Get(i + 1)), u = new float2(boxes.Get(i + 4), boxes.Get(i + 5)), v = new float2(boxes.Get(j + 4), boxes.Get(j + 5));
                    float2 e = 0.8f * new float2(boxes.Get(i + 2), boxes.Get(i + 3)), g = 0.8f * new float2(boxes.Get(j + 2), boxes.Get(j + 3)), un = new float2(-u.y, u.x), vn = new float2(-v.y, v.x);
                    float c = math.abs(math.dot(u, v)), s = math.abs(math.dot(u, vn));
                    if (math.abs(math.dot(d, u)) < e.x + g.x * c + g.y * s && math.abs(math.dot(d, un)) < e.y + g.x * s + g.y * c &&
                        math.abs(math.dot(d, v)) < g.x + e.x * c + e.y * s && math.abs(math.dot(d, vn)) < g.y + e.x * s + e.y * c)
                        hit.Add(nameOf(oa) + " / " + nameOf(ob));
                }
            return hit.ToList();
        }
    }
}
