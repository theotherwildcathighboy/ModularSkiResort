// PB-parts: the split of an area into parts (PanoramaParts.cs) and the fitted framing's math (PanoramaFraming.cs).
// The scenes data/parts-*.txt hold the lines of two captured resorts on a coarse height grid (Parts.WriteLines): one that faces every way,
// one that faces one way. The split of the full capture and of its line scene must be the same (checked when a capture is the --scene).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class PartsGate
    {
        private const float GridM = 60f, GridPadM = 240f;

        /// <summary>Writes a scene's lines (whole meters) and a coarse height grid.</summary>
        public static void WriteLines(Scene s, string path)
        {
            Field f = s.Field();
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 q in s.Trails.SelectMany(t => t.Pts).Concat(s.Lifts.SelectMany(l => new[] { l.Base, l.Top })))
            {
                lo = math.min(lo, q);
                hi = math.max(hi, q);
            }
            lo = math.floor((lo - GridPadM) / GridM) * GridM;
            int cols = (int)math.ceil((hi.x + GridPadM - lo.x) / GridM) + 1, rows = (int)math.ceil((hi.y + GridPadM - lo.y) / GridM) + 1;
            string N(float v) => ((int)math.round(v)).ToString(CultureInfo.InvariantCulture);
            var lines = new List<string> { $"grid {N(lo.x)} {N(lo.y)} {N(GridM)} {cols} {rows}" };
            for (int r = 0; r < rows; r++)
                lines.Add(string.Join(" ", Enumerable.Range(0, cols).Select(c => N(f.Height(lo.x + c * GridM, lo.y + r * GridM)))));
            foreach (TrailIn t in s.Trails)
            {
                // every point 25 m or more from the last one kept, and the last point
                var keep = new List<float2>();
                for (int i = 0; i < t.Pts.Length; i++)
                    if (i == 0 || i == t.Pts.Length - 1 || math.distance(t.Pts[i], keep[keep.Count - 1]) >= 25f)
                        keep.Add(t.Pts[i]);
                lines.Add($"trail {(t.Loop ? 1 : 0)} {t.Kind} {t.Band} {N(t.WidthM)} {string.Join(" ", keep.Select(q => N(q.x) + " " + N(q.y)))} | {t.Name}");
            }
            foreach (LiftIn l in s.Lifts)
                lines.Add($"lift {N(l.Base.x)} {N(l.Base.y)} {N(l.Top.x)} {N(l.Top.y)} | {l.Name}");
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        public static Scene ReadLines(string path)
        {
            string[] lines = File.ReadAllText(path).Split('\n');
            float[] Nums(string a) => a.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            float[] g = Nums(lines[0].Substring(5));
            var s = new Scene { Name = Path.GetFileNameWithoutExtension(path) };
            s.Main = new HeightGrid { MinX = g[0], MinZ = g[1], CellM = g[2], Cols = (int)g[3], Rows = (int)g[4] };
            s.Main.H = lines.Skip(1).Take(s.Main.Rows).SelectMany(Nums).ToArray();
            foreach (string line in lines.Skip(1 + s.Main.Rows))
            {
                int bar = line.IndexOf(" | ", StringComparison.Ordinal);
                if (bar < 0)
                    continue;
                string name = line.Substring(bar + 3);
                bool lift = line.StartsWith("lift ", StringComparison.Ordinal);
                float[] v = Nums(line.Substring(lift ? 5 : 6, bar - (lift ? 5 : 6)));
                if (lift)
                    s.Lifts.Add(new LiftIn { Name = name, Base = new float2(v[0], v[1]), Top = new float2(v[2], v[3]) });
                else
                    s.Trails.Add(new TrailIn { Name = name, Loop = v[0] > 0f, Kind = (byte)v[1], Band = (int)v[2], WidthM = v[3], Pts = Enumerable.Range(0, (v.Length - 4) / 2).Select(i => new float2(v[4 + 2 * i], v[5 + 2 * i])).ToArray() });
            }
            return s;
        }

        /// <summary>A scene with invented lines on the back bowl's ridge: two lifts on each face (BackFixtures.BowlHeight).</summary>
        private static Scene Bowl()
        {
            const int n = 121;
            var s = new Scene { Name = "bowl", Main = new HeightGrid { MinX = -1800f, MinZ = -1800f, CellM = 30f, Cols = n, Rows = n, H = new float[n * n] } };
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    s.Main.H[r * n + c] = BackFixtures.BowlHeight(-1800.0 + 30.0 * c, -1800.0 + 30.0 * r);
            foreach (int side in new[] { -1, 1 })
            {
                string face = side < 0 ? "South" : "North";
                s.Lifts.Add(new LiftIn { Name = face + " lift 1", Base = new float2(-300f, side * 1000f), Top = new float2(-80f, side * 60f) });
                s.Lifts.Add(new LiftIn { Name = face + " lift 2", Base = new float2(340f, side * 940f), Top = new float2(150f, side * 60f) });
                for (int i = 0; i < 4; i++)
                    s.Trails.Add(new TrailIn { Name = face + " trail " + (i + 1), Kind = 1, Band = 1 + i % 4, WidthM = 30f, Pts = new[] { new float2(-120f + 120f * i, side * 90f), new float2(-260f + 200f * i, side * 480f), new float2(-300f + 190f * i, side * 980f) } });
            }
            return s;
        }

        /// <summary>The scene with its trails and lifts in another order.</summary>
        private static Scene Shuffled(Scene s, int seed, out int[] trail)
        {
            var rnd = new System.Random(seed);
            int[] t = Enumerable.Range(0, s.Trails.Count).OrderBy(_ => rnd.Next()).ToArray(), l = Enumerable.Range(0, s.Lifts.Count).OrderBy(_ => rnd.Next()).ToArray();
            var r = new Scene { Name = s.Name, Main = s.Main, Back = s.Back };
            r.Trails.AddRange(t.Select(i => s.Trails[i]));
            r.Lifts.AddRange(l.Select(i => s.Lifts[i]));
            trail = t;
            return r;
        }

        /// <summary>One more trail such as a player draws: from near a lift's top down toward near a base of the same part of the hill.</summary>
        private static Scene WithTrail(Scene s, int seed, out string what)
        {
            var rnd = new System.Random(seed);
            LiftIn l = s.Lifts[rnd.Next(s.Lifts.Count)];
            float2 Off(float m) => new float2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * 2f * m;
            float2 a = l.Top + Off(80f), b = math.lerp(l.Top, l.Base, 0.4f + 0.6f * (float)rnd.NextDouble()) + Off(150f);
            what = $"by {l.Name}";
            var r = new Scene { Name = s.Name, Main = s.Main, Back = s.Back };
            r.Trails.AddRange(s.Trails);
            r.Trails.Add(new TrailIn { Name = "New trail", Kind = 1, Band = 2, WidthM = 30f, Pts = new[] { a, math.lerp(a, b, 0.5f) + Off(90f), b } });
            r.Lifts.AddRange(s.Lifts);
            return r;
        }

        private static bool Together(Scene s, Parts.Split p, params string[] trails) =>
            trails.Select(n => p.Trail[s.Trails.FindIndex(t => t.Name == n)]).Distinct().Count() == 1;

        public static void Run(string dataDir, Action<bool, string, string> check, Action<string> info)
        {
            Framing(check);
            Layout(check);
            Scene many = ReadLines(Path.Combine(dataDir, "parts-tappan.txt")), one = ReadLines(Path.Combine(dataDir, "parts-corwen.txt")), bowl = Bowl();
            foreach ((Scene s, int want) in new[] { (many, 3), (one, 1), (bowl, 2) })
            {
                Parts.Split p = Parts.Of(s);
                info($"PB-parts {s.Name}: {p.Count} part(s): {string.Join(", ", p.Names)}; gain {p.Gain * 100f:F1} %, {p.Ms:F1} ms");
                check(p.Count == want, "PB-parts", $"{s.Name}: {want} part(s) ({p.Count})");
                Whole(s, p, check);
                int other = 0;
                for (int k = 0; k < 8; k++)
                {
                    Parts.Split q = Parts.Of(Shuffled(s, 100 + k, out int[] map));
                    if (q.Count != p.Count || Enumerable.Range(0, map.Length).Any(i => q.Trail[i] != p.Trail[map[i]]))
                        other++;
                }
                check(other == 0, "PB-parts", $"{s.Name}: the split does not depend on the order of the trails and lifts ({other} of 8 orders differ)");
                Steady(s, p, check, info);
            }
            Parts.Split m = Parts.Of(many);
            check(Together(many, m, "Precipice", "Plummet", "Ledges", "Chimney", "Raven Ridge", "Osprey Headwall"), "PB-parts", "parts-tappan: the trails above the main base are one part");
            check(Together(many, m, "Vertigo", "Edelweiss", "Falcon Plunge"), "PB-parts", "parts-tappan: the upper lifts' trails are one part");
            check(!Together(many, m, "Vertigo", "Ledges"), "PB-parts", "parts-tappan: the upper and the lower trails are two parts");
            string[] links = Enumerable.Range(0, many.Lifts.Count).Where(l => m.LiftBase[l] != m.LiftTop[l]).Select(l => many.Lifts[l].Name).ToArray();
            check(links.SequenceEqual(new[] { "Summit Tram", "Village Gondola" }), "PB-parts", $"parts-tappan: the links are the tram and the gondola ({string.Join(", ", links)})");
            check(m.Names[0] == "Main base" && m.Names.Distinct().Count() == m.Names.Length, "PB-parts", $"parts-tappan: the main part first, every name once ({string.Join(", ", m.Names)})");
            Parts.Split b = Parts.Of(bowl);
            check(Enumerable.Range(0, 8).All(t => b.Trail[t] == b.Trail[t < 4 ? 0 : 4]) && b.Trail[0] != b.Trail[4], "PB-parts", "bowl: each face of the ridge is a part");
            // the back side is a part: seen from the front, every trail of the other face belongs to one part
            Scene bare = new Scene { Name = "no lifts", Main = one.Main };
            bare.Trails.AddRange(one.Trails);
            check(Parts.Of(bare).Count == 1, "PB-parts", "an area without a lift is one part");
        }

        /// <summary>On the --scene: the split of a capture equals the split of its line scene, and the port paints each part's picture to
        /// the host's bytes.</summary>
        public static void SceneChecks(Scene scene, string tag, string dataDir, Action<bool, string, string> check, Action<string> info)
        {
            Parts.Split p = Parts.Of(scene);
            info($"PB-parts {tag}: {p.Count} part(s): {string.Join(", ", p.Names)}");
            Parts.Describe(scene, p, info);
            Whole(scene, p, check);
            string file = Path.Combine(dataDir, "parts-" + tag + ".txt");
            if (File.Exists(file))
            {
                Parts.Split q = Parts.Of(ReadLines(file));
                check(q.Trail.SequenceEqual(p.Trail) && q.LiftBase.SequenceEqual(p.LiftBase) && q.LiftTop.SequenceEqual(p.LiftTop), "PB-parts", $"{tag}: the line scene splits as the capture does");
            }
            for (int k = 0; p.Count > 1 && k < p.Count; k++)
            {
                Scene part = scene.PartOf(k, p.Trail, p.LiftBase, p.LiftTop);
                Prepared prep = Prepared.Of(part);
                ViewResult best = Parts.Best(prep);
                Parity.Part = true;
                int diff = Parity.Compare(prep, part, best.V.AzDeg, 384, 384, out _, out string where);
                var wk = Parity.Work(part);
                PanoramaState st = Parity.Run(ref wk, float.NaN, 384, 384);
                Parity.Part = false;
                check(diff == 0, "PB-P1", $"{tag} \"{p.Names[k]}\": the shared pass port paints the host's bytes ({diff} differ{(diff > 0 ? ", " + where : "")})");
                check(st.AzDeg == best.V.AzDeg, "PB-az", $"{tag} \"{p.Names[k]}\": the port's scan picks the host's view ({st.AzDeg:F0} and {best.V.AzDeg:F0} deg)");
                check(best.VisibleShare >= 0.95f && best.HiddenLiftEnds == 0, "PB-parts", $"{tag} \"{p.Names[k]}\": its own view shows its trails and stations ({best.VisibleShare * 100f:F1} %, {best.HiddenLiftEnds} stations hidden)");
            }
        }

        private static void Whole(Scene s, Parts.Split p, Action<bool, string, string> check)
        {
            check(p.Count >= 1 && p.Count <= PanoramaParts.MaxParts && p.Trail.Concat(p.LiftBase).Concat(p.LiftTop).All(k => k >= 0 && k < p.Count), "PB-parts", $"{s.Name}: every trail and station has a part, at most {PanoramaParts.MaxParts} parts");
            check(Enumerable.Range(0, p.Count).All(k => p.Trail.Contains(k) && (p.LiftBase.Contains(k) || p.LiftTop.Contains(k))), "PB-parts", $"{s.Name}: every part has a trail and a lift station");
        }

        /// <summary>One more trail (60 invented ones): with the split kept, the old trails and lifts stay where they were.</summary>
        private static void Steady(Scene s, Parts.Split p, Action<bool, string, string> check, Action<string> info)
        {
            const int runs = 60;
            int moved = 0, fresh = 0;
            var how = new List<string>();
            for (int k = 0; k < runs; k++)
            {
                Scene n = WithTrail(s, 500 + k, out string what);
                float[] kept = p.Own.Take(s.Trails.Count).Append(-1f).Concat(p.Own.Skip(s.Trails.Count)).ToArray();
                Parts.Split q = Parts.Of(n, kept), f = Parts.Of(n);
                bool Same(Parts.Split r) => r.Count == p.Count && r.Trail.Take(s.Trails.Count).SequenceEqual(p.Trail) && r.LiftBase.SequenceEqual(p.LiftBase) && r.LiftTop.SequenceEqual(p.LiftTop);
                if (!Same(q))
                {
                    moved++;
                    how.Add($"{what}: {q.Count} parts");
                }
                if (!Same(f))
                    fresh++;
            }
            check(moved == 0, "PB-parts", $"{s.Name}: one more trail moves nothing ({moved} of {runs} runs{(how.Count > 0 ? ": " + string.Join("; ", how.Take(4)) : "")})");
            info($"PB-parts {s.Name}: without the kept split {fresh} of {runs} new trails would move something");
        }

        /// <summary>The squeeze's map and its inverse, and that a compact resort is not squeezed.</summary>
        /// <summary>PB-poster: the part pictures stay in the painting, off each other and off the whole mountain, at a usable shape.</summary>
        private static void Layout(Action<bool, string, string> check)
        {
            foreach (int[] names in new[] { new[] { 5, 5 }, new[] { 19, 13, 2 }, new[] { 14, 14, 21 }, new[] { 3, 30, 4 }, new[] { 9, 1, 2, 12 } })
            {
                int n = names.Length, w = PosterRules.PosterW, h = PosterRules.PosterH - PosterRules.MaxBandH;
                var b = Enumerable.Range(0, n).Select(i => PosterRules.PartLayoutOf(w, h, n, i, names)).ToArray();
                bool ok = b.All(q => q.X >= PosterRules.PartsMainW(w) && q.Y >= 0f && q.X + q.W <= w && q.Y + q.H <= h && q.PicW > 0 && q.PicH > 0
                    && q.PicX + q.PicW <= q.X + q.W && q.PicY + q.PicH <= q.Y + q.H && q.PicW / (float)q.PicH > 0.6f && q.PicW / (float)q.PicH < 2.6f);
                for (int i = 0; i < n; i++)
                    for (int k = 0; k < i; k++)
                        ok &= b[i].X + b[i].W <= b[k].X || b[k].X + b[k].W <= b[i].X || b[i].Y + b[i].H <= b[k].Y || b[k].Y + b[k].H <= b[i].Y;
                check(ok, "PB-poster", $"{n} part pictures ({string.Join(", ", names)} names) stand beside the whole mountain, apart: {string.Join("; ", b.Select(q => $"{q.PicW} x {q.PicH}"))}");
            }
        }

        private static void Framing(Action<bool, string, string> check)
        {
            float worst = 0f;
            bool up = true;
            foreach (float keep in new[] { 0.45f, 0.7f, 0.95f })
            {
                float last = -1f;
                for (float s = 0f; s <= 4000f; s += 7f)
                {
                    float y = PanoramaFraming.Ease(s, keep, 180f);
                    up &= y > last;
                    last = y;
                    worst = math.max(worst, math.abs(PanoramaFraming.Unease(y, keep, 180f) - s));
                }
            }
            check(up && worst < 0.05f, "PB-frame", $"the squeeze grows steadily and its inverse returns the plan value (worst {worst:F3} m)");
            PanoramaRules.View Run(float peak, out float uMax)
            {
                HFloats samples = HFloats.New(), bins = HFloats.New();
                for (int i = 0; i < 400; i++)
                {
                    samples.Add(-500f + 2.5f * i);
                    samples.Add(i * 2f);
                    samples.Add(1f);
                }
                PanoramaRules.View v = PanoramaRules.MakeView(0f, float2.zero, 0f, 40f, 26f, 8f);
                float l0 = -500f, l1 = 500f, u0 = 0f;
                uMax = peak;
                PanoramaFraming.Squeeze(ref v, ref samples, 400, ref bins, 0.9f, ref l0, ref l1, ref u0, ref uMax);
                return v;
            }
            PanoramaRules.View flat = Run(900f, out float u);
            check(flat.KeepU == 0f && flat.KeepL0 == 0f && flat.KeepL1 == 0f && u == 900f, "PB-frame", "a compact resort is drawn at one scale");
            PanoramaRules.View tall = Run(2600f, out u);
            check(tall.KeepU >= PanoramaFraming.KeepUp && tall.KeepU < 1f && u < 2000f, "PB-frame", $"a peak far above the trails is squeezed (kept scale {tall.KeepU:F2}, 2600 m drawn as {u:F0} m)");
        }
    }
}
