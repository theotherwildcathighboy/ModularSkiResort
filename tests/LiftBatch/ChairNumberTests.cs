// Headless tests for the numbers on chairs and cabins (ChairNumberRules.cs), cases CN-1..CN-8:
// - CN-1 1 to N in the order in which the carriers pass a tower. CN-2 the numbers stay: a hold, a rebuild, a carrier that goes, an open rope.
// - CN-3 two lifts side by side number on their own; two at a mid station trade numbers. CN-4 which lift types have plates.
// - CN-5 a plate is one closed plane with a rim to the metal: no overlap, no gap, the reader's side, left to right. CN-6 the digits' picture.
// - CN-7 the show distance goes by pixels. CN-8 the pool: the nearest carriers in the picture.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class ChairNumberTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static void Check(bool ok, string where, string msg) => s_Check(ok, "CN/" + where, msg);

        private static readonly string[] s_Types = { "fixedGrip", "detachable", "gondola" };

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Order();
            Stay();
            OpenStep();
            TwoLifts();
            MidStation();
            Types();
            Planes();
            Picture();
            Distance();
            Pool();
        }

        /// <summary>Writes the picture (raw RGBA, rows bottom-up) and the plates of a few numbers as the mod builds them. Null = nothing.</summary>
        public static void Dump(string folder)
        {
            if (string.IsNullOrEmpty(folder))
                return;
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "digits.rgba"), ChairNumberRules.Pixels());
            var sets = new List<object>();
            var pos = new List<float3>();
            var normal = new List<float3>();
            var uv = new List<float2>();
            var tris = new List<int>();
            foreach (string type in s_Types)
                foreach (int number in new[] { 7, 42, 138 })
                {
                    ChairNumberRules.Build(ChairNumberRules.PlatesOf(type), number, pos, normal, uv, tris);
                    // ToArray: the lists are used again for the next set
                    sets.Add(new
                    {
                        type, number, pos = pos.Select(p => new[] { p.x, p.y, p.z }).ToArray(), uv = uv.Select(p => new[] { p.x, p.y }).ToArray(), tris = tris.ToArray(),
                    });
                }
            File.WriteAllText(Path.Combine(folder, "plates.json"), JsonSerializer.Serialize(new
            {
                width = ChairNumberRules.Columns * ChairNumberRules.CellW, height = ChairNumberRules.CellH, sets,
            }));
        }

        private static List<int> Assign(IReadOnlyList<double> offsets, IReadOnlyList<int> keys, IReadOnlyList<int> previous)
        {
            var numbers = new List<int>();
            ChairNumberRules.Assign(offsets, keys, previous, numbers);
            return numbers;
        }

        /// <summary>The numbers in the order in which the carriers pass a fixed point of the rope, from number 1 on.</summary>
        private static bool InPassingOrder(IReadOnlyList<double> offsets, IReadOnlyList<int> numbers)
        {
            int[] byOffset = Enumerable.Range(0, offsets.Count).OrderByDescending(i => offsets[i]).ToArray();
            int one = Array.FindIndex(byOffset, i => numbers[i] == 1);
            return one >= 0 && Enumerable.Range(0, byOffset.Length).All(k => numbers[byOffset[(one + k) % byOffset.Length]] == k + 1);
        }

        private static void Order()
        {
            // as the mover's grid lays them: places by entity index, listed in any order
            int[] keys = { 40, 12, 33, 7, 25 };
            int[] rank = keys.Select(k => keys.Count(o => o < k)).ToArray();
            double[] offsets = rank.Select(r => r * 30.0).ToArray();
            List<int> n = Assign(offsets, keys, Array.Empty<int>());
            Check(n[3] == 1, "1", "number 1 belongs to the lowest entity index");
            Check(InPassingOrder(offsets, n), "1", "the numbers are not in passing order");
            Check(Assign(Array.Empty<double>(), Array.Empty<int>(), Array.Empty<int>()).Count == 0, "1", "an empty loop has numbers");
            double[] many = Enumerable.Range(0, 1200).Select(i => i * 15.0).ToArray();
            List<int> wrap = Assign(many, Enumerable.Range(1, 1200).ToArray(), Array.Empty<int>());
            Check(wrap.Min() == 1 && wrap.Max() == ChairNumberRules.MaxNumber && wrap.Count(x => x == 1) == 2, "1", "the count does not start again after 999");
        }

        private static void MidStation()
        {
            Check(ChairNumberRules.Complete(new[] { 3, 1, 2 }) && ChairNumberRules.Complete(Array.Empty<int>()), "3", "1 to 3 is not complete");
            Check(!ChairNumberRules.Complete(new[] { 1, 2, 2 }) && !ChairNumberRules.Complete(new[] { 0, 1, 2 }) && !ChairNumberRules.Complete(new[] { 1, 2, 4 }), "3", "a double, a missing and a high number count as complete");
        }

        private static void Stay()
        {
            const double length = 3000.0;
            const int count = 60;
            int[] keys = Enumerable.Range(0, count).Select(i => 900 + (i * 37) % count).ToArray();
            double[] offsets = Enumerable.Range(0, count).Select(i => i * length / count).ToArray();
            List<int> first = Assign(offsets, keys, Array.Empty<int>());
            // a hold moves every place by the same amount, around the end of the loop
            foreach (double shift in new[] { 0.0, 7.5, 1234.5, 2999.0 })
            {
                double[] moved = offsets.Select(o => (o + shift) % length).ToArray();
                Check(Assign(moved, keys, first).SequenceEqual(first), "2", $"a hold (shift {shift}) changed a number");
            }
            // the roster comes in another order
            int[] mix = Enumerable.Range(0, count).OrderBy(i => (i * 17) % count).ToArray();
            List<int> again = Assign(mix.Select(i => offsets[i]).ToArray(), mix.Select(i => keys[i]).ToArray(), mix.Select(i => first[i]).ToArray());
            Check(Enumerable.Range(0, count).All(k => again[k] == first[mix[k]]), "2", "a reordered list changed a number");
            // number 1 and one more are gone: still 1 to N in order, from the old number 2
            int[] left = Enumerable.Range(0, count).Where(i => first[i] != 1 && first[i] != 20).ToArray();
            List<int> less = Assign(left.Select(i => offsets[i]).ToArray(), left.Select(i => keys[i]).ToArray(), left.Select(i => first[i]).ToArray());
            Check(InPassingOrder(left.Select(i => offsets[i]).ToArray(), less), "2", "a gap or a jump after two carriers went");
            Check(less[Array.FindIndex(left, i => first[i] == 2)] == 1, "2", "the lowest survivor is not number 1");
            // a redrawn section: a third of the carriers is new (no number, lower indices)
            int[] previous = first.Select((x, i) => i % 3 == 0 && x != 1 ? 0 : x).ToArray();
            int[] newKeys = keys.Select((k, i) => previous[i] == 0 ? i : k).ToArray();
            List<int> redrawn = Assign(offsets, newKeys, previous);
            Check(redrawn[first.IndexOf(1)] == 1 && InPassingOrder(offsets, redrawn), "2", "a new carrier took number 1 or broke the order");
        }

        /// <summary>A span is bulldozed (its carriers go, the rope is open: no loop, no numbers) and drawn again with new carriers.</summary>
        private static void OpenStep()
        {
            const int count = 60;
            var memory = new ChairNumberRules.Memory<int>();
            var previous = new List<int>();
            List<int> Close(int[] carriers, double[] places)
            {
                memory.Read(carriers, previous);
                List<int> n = Assign(places, carriers, previous);
                memory.Keep(carriers, n);
                memory.Prune(_ => true);
                return n;
            }

            int[] ids = Enumerable.Range(0, count).Select(i => 900 + (i * 37) % count).ToArray();
            double[] at = Enumerable.Range(0, count).Select(i => i * 50.0).ToArray();
            List<int> first = Close(ids, at);
            // the span held places 20 to 29. Number 1 is not in it
            Check(first.GetRange(20, 10).All(x => x != 1), "2", "the test's span holds number 1");
            var alive = new HashSet<int>(ids.Where((_, i) => i < 20 || i >= 30));
            memory.Prune(alive.Contains);   // the build of the open rope: no loop
            Check(memory.Count == count - 10, "2", $"{memory.Count} numbers while the rope is open");
            memory.Prune(alive.Contains);   // and one more build before it closes
            // the same number of new carriers, with lower indices than every old one
            int[] redrawn = ids.Select((id, i) => i >= 20 && i < 30 ? i : id).ToArray();
            List<int> again = Close(redrawn, at);
            Check(Enumerable.Range(0, count).All(i => again[i] == first[i]), "2", "a span drawn again changed the numbers of the carriers that stayed");
            // fewer new carriers: one row without a gap, and number 1 stays
            var fewer = new ChairNumberRules.Memory<int>();
            fewer.Keep(ids, first);
            fewer.Prune(alive.Contains);
            int[] left = Enumerable.Range(0, count).Where(i => i < 20 || i >= 27).ToArray();
            int[] leftIds = left.Select(i => redrawn[i]).ToArray();
            fewer.Read(leftIds, previous);
            List<int> less = Assign(left.Select(i => at[i]).ToArray(), leftIds, previous);
            Check(less[Array.FindIndex(left, i => first[i] == 1)] == 1 && InPassingOrder(left.Select(i => at[i]).ToArray(), less), "2",
                  "after an open rope number 1 moved, or the row has a gap");
            memory.Prune(_ => false);
            Check(memory.Count == 0, "2", "dead carriers stay in the memory");
        }

        private static void TwoLifts()
        {
            // one call per loop: the same places, other entities, another length
            double[] a = Enumerable.Range(0, 20).Select(i => i * 30.0).ToArray(), b = Enumerable.Range(0, 33).Select(i => i * 30.0).ToArray();
            List<int> na = Assign(a, Enumerable.Range(100, 20).ToArray(), Array.Empty<int>()), nb = Assign(b, Enumerable.Range(120, 33).ToArray(), Array.Empty<int>());
            Check(na.OrderBy(x => x).SequenceEqual(Enumerable.Range(1, 20)) && nb.OrderBy(x => x).SequenceEqual(Enumerable.Range(1, 33)), "3",
                  "a lift does not count from 1 to its own carriers");
        }

        private static void Types()
        {
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                bool numbered = Array.IndexOf(s_Types, def.Id) >= 0;
                Check(ChairNumberRules.PlatesOf(def.Id).Count > 0 == numbered, "4", $"{def.Id}: numbered {!numbered}");
                foreach (ChairNumberRules.Plate p in ChairNumberRules.PlatesOf(def.Id))
                    Check(p.Center.y > 0f && p.Center.y < def.HangM && math.abs(p.Center.x) < 1.3f && math.abs(p.Center.z) < 1.2f, "4", $"{def.Id}: a plate is off the carrier");
            }
            Check(ChairNumberRules.PlatesOf(null).Count == 0, "4", "an unknown type has plates");
            // The import negates the file's x. The painted plates of the models sit at file x +0.55 (backrest), -0.059 (clamp block) and
            // -0.749 (hanger): a plate on the other side leaves the painted 27 in sight beside the real number.
            foreach ((string type, float fileX) in new[] { ("fixedGrip", 0.550f), ("detachable", -0.059f), ("gondola", -0.749f) })
                Check(math.abs(ChairNumberRules.PlatesOf(type)[0].Center.x + fileX) < 1e-4f, "4", $"{type}: the first plate does not lie on the painted one");
        }

        private static void Planes()
        {
            var pos = new List<float3>();
            var normal = new List<float3>();
            var uv = new List<float2>();
            var tris = new List<int>();
            foreach (string type in s_Types)
            {
                IReadOnlyList<ChairNumberRules.Plate> plates = ChairNumberRules.PlatesOf(type);
                foreach (int number in new[] { 1, 27, 304, 999 })
                {
                    string where = $"5 {type} {number}";
                    ChairNumberRules.Build(plates, number, pos, normal, uv, tris);
                    int digits = number.ToString().Length, quads = plates.Count * (8 + digits + (digits < 3 ? 2 : 0));
                    Check(pos.Count == 4 * quads && normal.Count == pos.Count && uv.Count == pos.Count && tris.Count == 6 * quads, where, "the mesh is not whole");
                    float area = 0f, want = plates.Sum(p => p.W * p.H + 2f * (p.W + p.H) * ChairNumberRules.LiftM);
                    bool faces = true, flat = true;
                    for (int t = 0; t < tris.Count; t += 3)
                    {
                        float3 a = pos[tris[t]], n = math.cross(pos[tris[t + 1]] - a, pos[tris[t + 2]] - a);
                        area += 0.5f * math.length(n);
                        faces &= math.dot(math.normalize(n), normal[tris[t]]) > 0.999f;
                    }
                    int perPlate = pos.Count / plates.Count;
                    string read = string.Empty;
                    for (int p = 0; p < plates.Count; p++)
                    {
                        ChairNumberRules.Plate plate = plates[p];
                        var found = new List<(float X, int Digit)>();
                        for (int i = p * perPlate; i < (p + 1) * perPlate; i++)
                        {
                            float3 d = pos[i] - plate.Center;
                            // the rim (four quads) stands on the metal, everything else lies in the front plane
                            float depth = math.dot(d, plate.Normal);
                            bool rim = i - p * perPlate < 16;
                            flat &= math.abs(depth - ChairNumberRules.LiftM) < 1e-5f || rim && math.abs(depth) < 1e-5f;
                            faces &= rim ? math.dot(normal[i], d) > 0f && math.abs(math.dot(normal[i], plate.Normal)) < 1e-5f : math.dot(normal[i], plate.Normal) > 0.999f;
                            flat &= math.abs(math.dot(d, plate.Right)) < 0.5f * plate.W + 1e-5f && math.abs(math.dot(d, plate.Up)) < 0.5f * plate.H + 1e-5f;
                            if (i % 4 == 0 && uv[i + 2].x - uv[i].x > 0.01f)
                                found.Add((math.dot(d, plate.Right), (int)math.round(uv[i].x * ChairNumberRules.Columns)));
                        }
                        string text = string.Concat(found.OrderBy(f => f.X).Select(f => f.Digit));
                        Check(text == number.ToString(), where, $"plate {p} reads {text}");
                    }
                    Check(faces, where, "a triangle faces the metal");
                    Check(flat, where, "a corner is off the plate");
                    Check(math.abs(area - want) < 1e-5f, where, $"the quads cover {area:F5} of {want:F5} m2 (a gap or an overlap)");
                }
                foreach (ChairNumberRules.Plate p in plates)
                    Check(p.Up.y > 0.9f && math.abs(math.dot(p.Up, p.Normal)) < 1e-5f, "5 " + type, "a plate is not upright");
            }
        }

        private static void Picture()
        {
            byte[] px = ChairNumberRules.Pixels();
            int w = ChairNumberRules.Columns * ChairNumberRules.CellW;
            Check(px.Length == w * ChairNumberRules.CellH * 4, "6", "the picture has another size");
            var seen = new HashSet<string>();
            for (int d = 0; d < 10; d++)
            {
                float[] ink = ChairNumberRules.Ink(d);
                float share = ink.Sum() / ink.Length;
                Check(ink.All(t => t > -1e-4f && t < 1.0001f), "6", $"digit {d}: ink outside 0 to 1");
                Check(share > 0.06f && share < 0.45f, "6", $"digit {d}: {share:P0} ink");
                bool edge = false;
                for (int y = 0; y < ChairNumberRules.CellH; y++)
                    edge |= ink[y * ChairNumberRules.CellW] > 0f || ink[(y + 1) * ChairNumberRules.CellW - 1] > 0f;
                Check(!edge, "6", $"digit {d} touches the next cell");
                seen.Add(string.Concat(ink.Select(t => t > 0.5f ? '#' : ' ')));
            }
            Check(seen.Count == 10, "6", "two digits look the same");
            // upright: the 7 is wide on top, the 4 has its bar in the lower half
            float[] seven = ChairNumberRules.Ink(7);
            float Row(float[] ink, float at) => Enumerable.Range(0, ChairNumberRules.CellW).Sum(x => ink[(int)(at * ChairNumberRules.CellH) * ChairNumberRules.CellW + x]);
            Check(Row(seven, 0.84f) > 2f * Row(seven, 0.2f), "6", "the 7 stands on its head");
            int At(int column) => (64 * w + column * ChairNumberRules.CellW + ChairNumberRules.CellW / 2) * 4;
            Check(px[At(ChairNumberRules.BlankColumn)] > 200 && px[At(ChairNumberRules.DarkColumn)] < 40, "6", "the field or the border has the wrong color");
        }

        private static void Distance()
        {
            float hd = ChairNumberRules.ShowDistanceM(45f, 1080f), uhd = ChairNumberRules.ShowDistanceM(45f, 2160f);
            Check(hd > 45f && hd < 65f, "7", $"1080p: {hd:F0} m");
            Check(math.abs(uhd - 2f * hd) < 0.01f, "7", $"2160p: {uhd:F0} m");
            Check(ChairNumberRules.ShowDistanceM(10f, 1080f) > 4f * hd, "7", "a long lens does not show it from farther");
            foreach (float fov in new[] { float.NaN, 0f, -5f, 0.001f, 180f })
            {
                float d = ChairNumberRules.ShowDistanceM(fov, 1080f);
                Check(d >= ChairNumberRules.MinShowM && d <= ChairNumberRules.MaxShowM, "7", $"fov {fov}: {d}");
            }
        }

        private struct Picks : ChairNumberRules.IPicks
        {
            public (int Index, float D2)[] List;
            public float D2(int slot) => List[slot].D2;
            public void Set(int slot, int index, float d2) => List[slot] = (index, d2);
        }

        private static void Pool()
        {
            var rnd = new Unity.Mathematics.Random(64u);
            float cone = ChairNumberRules.ViewCone(45f, 16f / 9f);
            float3 forward = new float3(0f, 0f, 1f);
            float tan = math.tan(math.radians(22.5f));
            Check(ChairNumberRules.Shows(30f * math.normalize(new float3(16f / 9f * tan, tan, 1f)), forward, cone, 40f, out _), "8", "the corner of the picture is outside the cone");
            Check(!ChairNumberRules.Shows(new float3(0f, 0f, -20f), forward, cone, 40f, out _), "8", "a carrier behind the camera takes a plate");
            Check(!ChairNumberRules.Shows(new float3(0f, 0f, 41f), forward, cone, 40f, out _), "8", "a carrier out of range takes a plate");
            var picks = new Picks { List = new (int, float)[ChairNumberRules.PoolSize] };
            int count = 0;
            var all = new List<(int Index, float D2)>();
            for (int i = 0; i < 3000; i++)
            {
                float d2 = rnd.NextFloat(1f, 1600f);
                all.Add((i, d2));
                ChairNumberRules.Offer(ref picks, ref count, ChairNumberRules.PoolSize, i, d2);
            }
            Check(count == ChairNumberRules.PoolSize, "8", $"{count} plates");
            var nearest = new HashSet<int>(all.OrderBy(a => a.D2).Take(ChairNumberRules.PoolSize).Select(a => a.Index));
            Check(picks.List.All(p => nearest.Remove(p.Index)), "8", "the pool does not hold the nearest carriers");
        }
    }
}
