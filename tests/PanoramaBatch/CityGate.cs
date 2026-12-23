// CityGate.cs - PB-city: a ski area beside a big city. The painter's lists hold what the player built, so no pass may count on a small number:
// 1,500 houses around the resort paint every house at its own place and every lift station too, and the same picture painted again on used
// lists is the same picture. The lists of this host (Parity.Grow) throw on an index outside the count and on a value read before it is written.

using System;
using System.Collections.Generic;
using System.Linq;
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
