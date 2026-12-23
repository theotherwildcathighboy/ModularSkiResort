// PanoramaReach.cs - which buildings of a city the painted map reads. A resort can stand beside a city of thousands: only the houses near a
// trail, a lift or a place of the resort shape the picture, and the bigger ones behind them make the town. The distance comes from a coarse
// grid that knows its nearest resort point per cell, so the search can drop a far building by its bounds alone. Burst-safe, shared with the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaReach
    {
        /// <summary>Every building within NearM of the resort; to TownM only one whose longer side is at least TownSideM. At most MostBuildings,
        /// the nearest ones.</summary>
        public const float NearM = 800f, TownM = 1600f, TownSideM = 40f;
        public const int MostBuildings = 600;

        public const float CellM = 40f;
        private const float BinM = 10f, Unknown = 1e9f;

        /// <summary>The grid's size over the picture's main box.</summary>
        public static int2 Size(in PanoGrid main) => new int2((int)math.ceil((main.MaxX - main.MinX) / CellM) + 1, (int)math.ceil((main.MaxZ - main.MinZ) / CellM) + 1);

        /// <summary>Fills grid (x, z of the nearest resort point per cell) from the trails and lifts the picture shows and the resort's places.</summary>
        public static void Fill<TF, TP, TT, TL>(ref TF grid, in PanoGrid main, ref TT trails, ref TP pts, ref TL lifts, ref TF places)
            where TF : struct, PanoramaPasses.IFloats where TP : struct, PanoramaPasses.IItems<float2> where TT : struct, PanoramaPasses.IItems<PanoTrail> where TL : struct, PanoramaPasses.IItems<PanoLift>
        {
            int2 n = Size(main);
            grid.Clear();
            for (int i = 0; i < 2 * n.x * n.y; i++)
                grid.Add(Unknown);
            for (int t = 0; t < trails.Count; t++)
            {
                PanoTrail tr = trails.Get(t);
                for (int i = 0; i + 1 < tr.Count + (tr.Loop != 0 ? 1 : 0); i++)
                    Line(ref grid, main, n, pts.Get(tr.First + i), pts.Get(tr.First + (i + 1) % tr.Count));
            }
            for (int l = 0; l < lifts.Count; l++)
                Line(ref grid, main, n, lifts.Get(l).Base, lifts.Get(l).Top);
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= places.Count; i += PanoramaPlaces.PlaceStride)
                Point(ref grid, main, n, new float2(places.Get(i + 1), places.Get(i + 2)));
            // each cell takes the nearest point its neighbors know, once forward and once back, twice over
            for (int pass = 0; pass < 4; pass++)
            {
                bool back = (pass & 1) != 0;
                for (int k = 0; k < n.x * n.y; k++)
                {
                    int c = back ? n.x * n.y - 1 - k : k, x = c % n.x, z = c / n.x, s = back ? -1 : 1;
                    Take(ref grid, main, n, x, z, x - s, z);
                    Take(ref grid, main, n, x, z, x - s, z - s);
                    Take(ref grid, main, n, x, z, x, z - s);
                    Take(ref grid, main, n, x, z, x + s, z - s);
                }
            }
        }

        private static float2 Center(in PanoGrid main, int x, int z) => new float2(main.MinX + x * CellM, main.MinZ + z * CellM);

        private static void Line<TF>(ref TF grid, in PanoGrid main, int2 n, float2 a, float2 b) where TF : struct, PanoramaPasses.IFloats
        {
            int steps = math.clamp((int)math.ceil(math.distance(a, b) / (0.5f * CellM)), 1, 4096);
            for (int k = 0; k <= steps; k++)
                Point(ref grid, main, n, math.lerp(a, b, (float)k / steps));
        }

        private static void Point<TF>(ref TF grid, in PanoGrid main, int2 n, float2 p) where TF : struct, PanoramaPasses.IFloats
        {
            int x = math.clamp((int)math.round((p.x - main.MinX) / CellM), 0, n.x - 1), z = math.clamp((int)math.round((p.y - main.MinZ) / CellM), 0, n.y - 1);
            Offer(ref grid, Center(main, x, z), 2 * (z * n.x + x), p);
        }

        private static void Take<TF>(ref TF grid, in PanoGrid main, int2 n, int x, int z, int fromX, int fromZ) where TF : struct, PanoramaPasses.IFloats
        {
            if (fromX < 0 || fromZ < 0 || fromX >= n.x || fromZ >= n.y)
                return;
            int f = 2 * (fromZ * n.x + fromX);
            if (grid.Get(f) < Unknown)
                Offer(ref grid, Center(main, x, z), 2 * (z * n.x + x), new float2(grid.Get(f), grid.Get(f + 1)));
        }

        private static void Offer<TF>(ref TF grid, float2 center, int at, float2 p) where TF : struct, PanoramaPasses.IFloats
        {
            if (grid.Get(at) < Unknown && math.distancesq(center, new float2(grid.Get(at), grid.Get(at + 1))) <= math.distancesq(center, p))
                return;
            grid.Set(at, p.x);
            grid.Set(at + 1, p.y);
        }

        /// <summary>The distance (m) from p to the resort; float.MaxValue with nothing in the grid.</summary>
        public static float Distance<TF>(ref TF grid, in PanoGrid main, int2 n, float2 p) where TF : struct, PanoramaPasses.IFloats
        {
            int x = math.clamp((int)math.round((p.x - main.MinX) / CellM), 0, n.x - 1), z = math.clamp((int)math.round((p.y - main.MinZ) / CellM), 0, n.y - 1), at = 2 * (z * n.x + x);
            return at + 1 < grid.Count && grid.Get(at) < Unknown ? math.distance(p, new float2(grid.Get(at), grid.Get(at + 1))) : float.MaxValue;
        }

        /// <summary>Whether the map reads a building this far from the resort with this longer side.</summary>
        public static bool Reads(float distanceM, float sideM, float nearM = NearM, float townM = TownM, float townSideM = TownSideM) =>
            distanceM <= nearM || distanceM <= townM && sideM >= townSideM;

        /// <summary>The distances of the candidates in, 1 for each one kept and 0 for the rest out: the nearest ones, at most
        /// <paramref name="most"/>, in steps of BinM (within the last step the first ones).</summary>
        public static void Nearest<TF>(ref TF d, int most) where TF : struct, PanoramaPasses.IFloats
        {
            int n = d.Count;
            int from = 0, left = most;
            while (left > 0 && from < n)
            {
                // the next bin that holds something
                float lo = float.MaxValue;
                for (int i = 0; i < n; i++)
                    if (d.Get(i) >= 0f)
                        lo = math.min(lo, d.Get(i));
                if (lo == float.MaxValue)
                    break;
                for (int i = 0; i < n && left > 0; i++)
                    if (d.Get(i) >= 0f && d.Get(i) < lo + BinM)
                    {
                        d.Set(i, -1f);
                        left--;
                        from++;
                    }
            }
            for (int i = 0; i < n; i++)
                d.Set(i, d.Get(i) < 0f ? 1f : 0f);
        }
    }
}
