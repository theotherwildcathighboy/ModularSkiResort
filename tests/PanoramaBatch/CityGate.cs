// CityGate.cs - PB-city: a ski area beside a big city. The painter's lists hold what the player built, so no pass may count on a small number:
// 1,500 houses around the resort paint every house at its own place and every lift station too, and the same picture painted again on used
// lists is the same picture. The lists of this host (Parity.Grow) throw on an index outside the count and on a value read before it is written.
// PB-stress: many pictures of two resorts on three threads at once, half of them dropped at a random stage and their lists used again, as a
// player who opens, closes and saves the map; every finished one equals the picture painted alone.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class CityGate
    {
        private const int Houses = 1500;
        private const float PitchM = 26f;

        /// <summary>The scene with a town of equal houses in a square grid around the lift bases. The houses nearest the lifts come last, so the high
        /// numbers are the ones in the picture.</summary>
        private static List<BuildingIn> Town(Scene s)
        {
            float2 c = float2.zero;
            foreach (LiftIn l in s.Lifts)
                c += l.Base / s.Lifts.Count;
            int side = (int)math.ceil(math.sqrt(Houses));
            var all = new List<BuildingIn>();
            for (int i = 0; i < Houses; i++)
            {
                float2 p = c + (new float2(i % side, i / side) - 0.5f * side) * PitchM;
                all.Add(new BuildingIn { Name = "House", Kind = "hut", X = p.x, Z = p.y, W = 12f, D = 10f, H = 8f });
            }
            return all.OrderByDescending(b => math.distancesq(new float2(b.X, b.Z), c)).ToList();
        }

        public static void Run(string sceneDir, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-city";
            Scene s = Scene.Load(sceneDir);
            s.Buildings.AddRange(Town(s));
            Reach(sceneDir, check, info);
            string why = "";
            try
            {
                var wk = Parity.Work(s);
                PanoramaState st = Parity.Run(ref wk, float.NaN, 480, 480);
                float3[] first = Copy(wk.Img);
                int houses = 0, stations = 0;
                bool order = true;
                for (int i = 0; i < wk.Items.Count; i++)
                {
                    PanoItem it = wk.Items.Get(i);
                    int b = -1 - it.Index;
                    houses += b >= 0 && b < wk.Buildings.Count ? 1 : 0;
                    stations += b >= wk.Buildings.Count && b < wk.Buildings.Count + wk.Stations.Count ? 1 : 0;
                    order &= b < wk.Buildings.Count + wk.Stations.Count && (i == 0 || wk.Items.Get(i - 1).D >= it.D);
                }
                info($"{W} {s.Buildings.Count} buildings, {wk.Stations.Count} stations: {houses} houses and {stations} stations drawn");
                check(order && houses > 200 && stations > 0, W, $"every drawn item is a tree, a building or a station of the scene ({houses} houses, {stations} stations)");
                // the same lists again, as they are now
                st = Parity.Run(ref wk, float.NaN, 480, 480);
                check(first.SequenceEqual(Copy(wk.Img)), W, "painted again on the used lists, the picture is the same");
                Prepared prep = Prepared.Of(s);
                int diff = Parity.Compare(prep, s, st.AzDeg, 320, 320, out int maxDiff, out string where);
                check(diff == 0, W, $"the port paints the host's bytes with a city ({diff} differ, worst {maxDiff}; {where})");
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message} at {e.StackTrace?.Split('\n').Skip(1).FirstOrDefault()?.Trim().Split(" in ")[0]}";
            }
            check(why.Length == 0, W, $"a ski area beside a city of {Houses} houses paints{(why.Length > 0 ? ": " + why : "")}");
            Stress(new[] { s, Scene.Load(sceneDir) }, check, info);
            Mountain(s, check, info);
        }

        private const int MountainRounds = 20;

        /// <summary>PB-mountain beside a city: the hub's wide picture painted 20 times on the same buffers, every second one dropped at a random stage
        /// (the hub closed), with 1 to 4 threads. The finished ones are the picture one thread paints, byte for byte.</summary>
        private static void Mountain(Scene s, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-mountain";
            const int w = 880, h = 480;
            float az = Poster.GameAzimuth(s);
            var rnd = new System.Random(75);
            int finished = 0, dropped = 0, different = 0;
            long peak = 0;
            string why = "";
            try
            {
                var wk = Parity.Work(s);
                var held = new List<Dictionary<string, long>>();
                ExportBench.Paint(ref wk, az, w, h, 1, out _, true, held, bottom: PrintRules.MountainBottom);
                peak = held.Max(d => d.Values.Sum());
                float3[] alone = Copy(wk.Img);
                for (int r = 0; r < MountainRounds; r++)
                {
                    int stop = r % 2 == 0 ? rnd.Next(PanoramaPlan.Kind.Length - 1) : int.MaxValue;
                    Parity.Reuse(ref wk, Parity.Work(s));
                    ExportBench.Paint(ref wk, az, w, h, 1 + r % 4, out _, true, null, stop, PrintRules.MountainBottom);
                    finished += stop == int.MaxValue ? 1 : 0;
                    dropped += stop == int.MaxValue ? 0 : 1;
                    different += stop == int.MaxValue && !alone.SequenceEqual(Copy(wk.Img)) ? 1 : 0;
                }
            }
            catch (Exception e)
            {
                why = $": {e.GetType().Name}: {e.Message}";
            }
            info($"{W} beside a city: {s.Buildings.Count} buildings, {finished} pictures finished, {dropped} dropped, at most {peak / 1048576.0:F0} MB of buffers");
            check(why.Length == 0 && finished == MountainRounds / 2 && dropped == MountainRounds / 2, W, $"the wide picture beside a city of {Houses} houses is painted and dropped {MountainRounds} times{why}");
            check(different == 0, W, $"one to four threads paint the same bytes ({different} of {finished} differ)");
        }

        /// <summary>PB-reach: of a city of 1,500 houses at the lifts the map reads the nearest ones and never more than its limit; of one that stands
        /// farther off none, but the big ones that make the town; the distance grid tells the true distance.</summary>
        private static void Reach(string sceneDir, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-reach";
            Scene s = Scene.Load(sceneDir);
            info($"{W} {s.Name}: {s.Buildings.Count} of {s.BuildingsIn} buildings are read");
            s.Buildings.Clear();
            s.Buildings.AddRange(Town(s));
            float[] d = Scene.Distances(s);
            float worst = 0f;
            for (int i = 0; i < d.Length; i += 7)
            {
                float2 p = new float2(s.Buildings[i].X, s.Buildings[i].Z);
                float real = s.Lifts.Min(l => TrailMapRules.DistanceToSegment(p, l.Base, l.Top));
                foreach (TrailIn t in s.Trails)
                    for (int k = 0; k < t.Pts.Length - (t.Loop ? 0 : 1); k++)
                        real = math.min(real, TrailMapRules.DistanceToSegment(p, t.Pts[k], t.Pts[(k + 1) % t.Pts.Length]));
                for (int k = 0; k + PanoramaPlaces.PlaceStride <= s.Places.Count; k += PanoramaPlaces.PlaceStride)
                    real = math.min(real, math.distance(p, new float2(s.Places[k + 1], s.Places[k + 2])));
                worst = math.max(worst, math.abs(d[i] - real));
            }
            // a point is up to half a cell's diagonal from its cell's center, and that counts there and back
            check(worst <= 1.5f * PanoramaReach.CellM, W, $"the distance to the resort is right within one and a half grid cells ({worst:F1} m off at most)");
            var of = Enumerable.Range(0, d.Length).ToDictionary(i => s.Buildings[i], i => d[i]);
            int near = d.Count(v => v <= PanoramaReach.NearM);
            Scene.ReadBuildings(s, Scene.Reach);
            var kept = new HashSet<BuildingIn>(s.Buildings);
            float farthest = s.Buildings.Max(b => of[b]), left = of.Where(q => !kept.Contains(q.Key)).Min(q => q.Value);
            check(near > PanoramaReach.MostBuildings && s.Buildings.Count == PanoramaReach.MostBuildings, W, $"a city beside the lifts is cut to the limit ({s.Buildings.Count} of {near} near ones)");
            check(farthest <= left + 10f, W, $"the nearest ones win (farthest read {farthest:F0} m, nearest left out {left:F0} m)");
            check(!PanoramaReach.Reads(900f, 20f) && PanoramaReach.Reads(900f, 45f) && !PanoramaReach.Reads(1700f, 45f) && PanoramaReach.Reads(790f, 5f), W, "a far house is not read, a big one makes the town, none beyond it");
        }

        /// <summary>Where the painted buildings of a scene stand (--reach-table): per 100 m from the resort how many are read, how many the picture
        /// shows, and how tall they are in it.</summary>
        public static void ReachTable(string sceneDir, bool oldRuns, Action<string> info)
        {
            Scene.Reach = new float4(1e8f, 1e8f, 0f, 1e8f);
            Scene s = Scene.Load(sceneDir);
            float[] far = Scene.Distances(s);
            if (oldRuns)
                Poster.Outlines(s);
            foreach (int2 size in new[] { new int2(1040, 1040), new int2(3072, 1988) })   // the hub's picture and the poster's
            {
                var wk = Parity.Work(s);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                ExportBench.Paint(ref wk, Poster.GameAzimuth(s), size.x, size.y, 1, out PanoramaState st);
                info($"reach {s.Name} {size.x} x {size.y}: {s.Buildings.Count} buildings, {s.Trees.Count} trees, painted in {watch.ElapsedMilliseconds} ms, scale {st.V.Scale:F2} px/m");
                var rows = new SortedDictionary<int, List<(float Side, float Px)>>();
                for (int i = 0; i < wk.Items.Count; i++)
                {
                    PanoItem it = wk.Items.Get(i);
                    int b = -1 - it.Index;
                    if (b < 0 || b >= s.Buildings.Count || it.S.x < 0f || it.S.y < 0f || it.S.x > size.x || it.S.y > size.y + 40f)
                        continue;
                    BuildingIn q = s.Buildings[b];
                    int bin = (int)(far[b] / 100f);
                    if (!rows.ContainsKey(bin))
                        rows[bin] = new List<(float, float)>();
                    rows[bin].Add((math.max(q.W, q.D), math.max(q.W, q.D) * wk.BuildingK.Get(b) * st.V.Scale));
                }
                int trees = 0, farTrees = 0;
                float[] treeM = Scene.Distances(s, Enumerable.Range(0, wk.Trees.Count).Select(i => new float2(wk.Trees.Get(i).X, wk.Trees.Get(i).Z)));
                for (int i = 0; i < wk.Items.Count; i++)
                {
                    PanoItem it = wk.Items.Get(i);
                    if (it.Index < 0 || it.Index >= wk.Trees.Count || it.S.x < 0f || it.S.y < 0f || it.S.x > size.x || it.S.y > size.y)
                        continue;
                    trees++;
                    if (treeM[it.Index] > PanoramaReach.NearM)
                        farTrees++;
                }
                info($"reach trees: {trees} in the picture, {farTrees} of them farther than {PanoramaReach.NearM:F0} m from the resort");
                foreach (var r in rows)
                    info($"reach {r.Key * 100,5} m: {far.Count(d => (int)(d / 100f) == r.Key),4} read, {r.Value.Count,4} in the picture, {r.Value.Count(v => v.Side >= 40f),3} of 40 m or more, wide {r.Value.Average(v => v.Px),5:F1} px on average, {r.Value.Max(v => v.Px),5:F1} at most");
            }
        }

        private const int Crew = 3, Rounds = 16;

        private static void Stress(Scene[] scenes, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-stress";
            int2[] sizes = { new int2(240, 150), new int2(160, 160), new int2(330, 180) };   // the last: the shape of the hub's mountain
            var alone = new Dictionary<int, float3[]>();
            var az = new float[scenes.Length];
            for (int k = 0; k < scenes.Length; k++)
                for (int z = 0; z < sizes.Length; z++)
                {
                    var wk = Parity.Work(scenes[k]);
                    az[k] = Poster.GameAzimuth(scenes[k]);
                    ExportBench.Paint(ref wk, az[k], sizes[z].x, sizes[z].y, 1, out _, true);
                    alone[k * sizes.Length + z] = Copy(wk.Img);
                }
            int finished = 0, dropped = 0, different = 0;
            var faults = new List<string>();
            var crew = new Thread[Crew];
            for (int c = 0; c < Crew; c++)
            {
                int me = c;
                crew[c] = new Thread(() =>
                {
                    var rnd = new System.Random(20 + me);
                    var used = Parity.Work(scenes[me % scenes.Length]);
                    for (int r = 0; r < Rounds; r++)
                    {
                        int k = rnd.Next(scenes.Length), z = rnd.Next(sizes.Length), stop = rnd.Next(2) == 0 ? rnd.Next(PanoramaPlan.Kind.Length) : int.MaxValue;
                        try
                        {
                            Parity.Reuse(ref used, Parity.Work(scenes[k]));
                            ExportBench.Paint(ref used, az[k], sizes[z].x, sizes[z].y, 1 + rnd.Next(3), out _, rnd.Next(2) == 0, null, stop);
                            bool whole = stop >= PanoramaPlan.Kind.Length - 1;
                            bool same = !whole || alone[k * sizes.Length + z].SequenceEqual(Copy(used.Img));
                            lock (faults)
                            {
                                finished += whole ? 1 : 0;
                                dropped += whole ? 0 : 1;
                                different += same ? 0 : 1;
                            }
                        }
                        catch (Exception e)
                        {
                            lock (faults)
                                faults.Add($"thread {me} round {r}, {(k == 0 ? "city" : "resort")} to stage {math.min(stop, PanoramaPlan.Kind.Length - 1)}: {e.GetType().Name}: {e.Message}");
                        }
                    }
                });
                crew[c].Start();
            }
            foreach (Thread t in crew)
                t.Join();
            info($"{W} {Crew} threads x {Rounds} rounds over 2 resorts: {finished} pictures finished, {dropped} dropped at a random stage");
            check(finished > 8 && dropped > 8 && faults.Count == 0, W, $"no picture reads outside its lists or an element nobody wrote ({faults.Count} faults{(faults.Count > 0 ? ": " + faults[0] : "")})");
            check(different == 0, W, $"every finished picture is the one painted alone ({different} of {finished} differ)");
        }

        private static float3[] Copy(HColors c)
        {
            var a = new float3[c.Count];
            for (int i = 0; i < a.Length; i++)
                a[i] = c.Get(i);
            return a;
        }
    }
}
