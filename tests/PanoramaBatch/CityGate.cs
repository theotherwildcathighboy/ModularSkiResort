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
        }

        private const int Crew = 3, Rounds = 16;

        private static void Stress(Scene[] scenes, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-stress";
            int2[] sizes = { new int2(240, 150), new int2(160, 160) };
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
