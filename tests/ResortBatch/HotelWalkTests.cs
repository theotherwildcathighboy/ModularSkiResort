// HotelWalkTests: HotelWalkRules' search on small drawn nets (HW1-HW14). A node is a number, a piece has two ends, a length and the
// side paths that join it on the way.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace ResortBatch
{
    internal static class HotelWalkTests
    {
        private sealed class Piece
        {
            public float Length;
            public bool Walkable = true;
            public readonly List<(int node, float at)> Stops = new List<(int, float)>();
        }

        private struct Net : IWalkNet<int, int>
        {
            public List<Piece> Pieces;
            public Dictionary<int, List<int>> At;
            public Dictionary<int, WalkTo> Best;
            public Queue<int> Queue;

            public static Net New() => new Net
            {
                Pieces = new List<Piece>(), At = new Dictionary<int, List<int>>(), Best = new Dictionary<int, WalkTo>(), Queue = new Queue<int>(),
            };

            public int Add(int a, int b, float length, bool walkable = true)
            {
                Pieces.Add(new Piece { Length = length, Walkable = walkable });
                Join(Pieces.Count - 1, a, 0f);
                Join(Pieces.Count - 1, b, 1f);
                return Pieces.Count - 1;
            }

            public void Join(int piece, int node, float at)
            {
                Pieces[piece].Stops.Add((node, at));
                if (!At.TryGetValue(node, out List<int> list))
                    At[node] = list = new List<int>();
                list.Add(piece);
            }

            public int EdgesAt(int node) => At.TryGetValue(node, out List<int> list) ? list.Count : 0;

            public bool Edge(int node, int i, out int edge, out float at)
            {
                edge = At[node][i];
                at = 0f;
                foreach ((int n, float t) in Pieces[edge].Stops)
                    if (n == node)
                        at = t;
                return Pieces[edge].Walkable;
            }

            public bool Walkable(int edge) => Pieces[edge].Walkable;
            public float Length(int edge) => Pieces[edge].Length;
            public int NodesOn(int edge) => Pieces[edge].Stops.Count;

            public int NodeOn(int edge, int i, out float at)
            {
                at = Pieces[edge].Stops[i].at;
                return Pieces[edge].Stops[i].node;
            }

            public bool Known(int node, out WalkTo to) => Best.TryGetValue(node, out to);

            public void Keep(int node, in WalkTo to)
            {
                Best[node] = to;
                Queue.Enqueue(node);
            }

            public bool Next(out int node)
            {
                node = Queue.Count > 0 ? Queue.Dequeue() : -1;
                return node >= 0;
            }

            public void Lodge(int edge, float at, float access, int lodge)
            {
                Net me = this;
                HotelWalkRules.Seed<Net, int, int>(ref me, edge, at, access, lodge);
            }

            public int Run()
            {
                Net me = this;
                return HotelWalkRules.Run<Net, int, int>(ref me);
            }

            public WalkTo Hotel(int edge, float at, float access)
            {
                Net me = this;
                return HotelWalkRules.Reach<Net, int, int>(ref me, edge, at, access);
            }
        }

        private static bool Is(in WalkTo w, float meters, int lodge) => w.Lodge == lodge && (lodge < 0 || Math.Abs(w.Meters - meters) < 0.01f);

        internal static void Run(Func<bool, string, string, bool> check)
        {
            check(HotelWalkRules.WalkM == 900f && HotelWalkRules.WalkM == (float)SkiDayRules.WalkMaxM, "HW1", "the hotels' walk is the ski-day guests' 900 m");

            // a straight street of three pieces: 1 -300- 2 -300- 3 -600- 4
            Net street = Net.New();
            int a = street.Add(1, 2, 300f), b = street.Add(2, 3, 300f), c = street.Add(3, 4, 600f);
            street.Lodge(a, 0.5f, 10f, 0);
            street.Run();
            check(Is(street.Hotel(b, 0.5f, 20f), 330f, 0), "HW2", "half a piece, half a piece and both ways to the door: 10 + 150 + 150 + 20");
            check(Is(street.Hotel(c, 0.7f, 0f), 880f, 0) && Is(street.Hotel(c, 0.8f, 0f), 0f, -1), "HW3", "880 m belongs, 940 m does not");
            check(Is(street.Hotel(c, 0.7f, 21f), 0f, -1), "HW4", "the way to the hotel's own door counts: 901 m is too far");

            // the straight line is short, the road is long
            Net around = Net.New();
            int near = around.Add(1, 2, 100f), far = around.Add(3, 4, 100f);
            around.Add(2, 3, 1200f);
            around.Lodge(near, 1f, 0f, 0);
            around.Run();
            check(Is(around.Hotel(far, 0f, 0f), 0f, -1), "HW5", "a hotel across the river with a 1,200 m detour does not belong, however near it stands");

            // the detour gets a footbridge
            around = Net.New();
            near = around.Add(1, 2, 100f);
            far = around.Add(3, 4, 100f);
            around.Add(2, 3, 1200f);
            around.Add(2, 3, 80f);
            around.Lodge(near, 1f, 0f, 0);
            around.Run();
            check(Is(around.Hotel(far, 0f, 0f), 80f, 0), "HW6", "a path between them, and it does: the shorter way wins");

            // a highway without a sidewalk
            Net highway = Net.New();
            int s1 = highway.Add(1, 2, 100f);
            highway.Add(2, 3, 100f, false);
            int s2 = highway.Add(3, 4, 100f);
            highway.Lodge(s1, 0f, 0f, 0);
            highway.Run();
            check(Is(highway.Hotel(s2, 0f, 0f), 0f, -1), "HW7", "nobody walks along a road without a sidewalk");
            int h = highway.Add(5, 6, 100f, false);
            Net onHighway = highway;
            onHighway.Lodge(h, 0f, 0f, 1);
            check(!highway.Known(5, out _) && Is(highway.Hotel(h, 0f, 0f), 0f, -1), "HW8", "a lodge or a hotel on such a road has no way on foot");

            // a path that joins a road in the middle
            Net side = Net.New();
            int road = side.Add(1, 2, 400f), path = side.Add(7, 8, 200f);
            side.Join(road, 7, 0.25f);
            side.Lodge(road, 0f, 0f, 0);
            side.Run();
            check(Is(side.Hotel(path, 0.5f, 0f), 200f, 0), "HW9", "a path that leaves the road on the way is walked from there: 100 + 100");
            Net back = Net.New();
            road = back.Add(1, 2, 400f);
            path = back.Add(7, 8, 200f);
            back.Join(road, 7, 0.25f);
            back.Lodge(path, 1f, 0f, 0);
            back.Run();
            check(Is(back.Hotel(road, 0.25f, 0f), 200f, 0) && Is(back.Hotel(road, 1f, 0f), 500f, 0), "HW10", "and from the path onto the road");

            // two ski areas
            Net two = Net.New();
            int x = two.Add(1, 2, 400f), y = two.Add(2, 3, 400f);
            two.Lodge(x, 0f, 0f, 0);
            two.Lodge(y, 1f, 0f, 1);
            two.Run();
            check(two.Hotel(x, 0.9f, 0f).Lodge == 0 && two.Hotel(y, 0.1f, 0f).Lodge == 1, "HW11", "two lodges: the nearer walk decides");
            check(Is(two.Hotel(y, 0f, 0f), 400f, 0), "HW12", "the same walk to both: the lodge listed first, whatever the search's order");

            // both on one piece
            WalkTo same = HotelWalkRules.OnSamePiece(0.4f, 5f, 0.5f, 7f, 1000f, 3);
            check(Is(same, 112f, 3) && Is(HotelWalkRules.Shorter(new WalkTo(200f, 1), same), 112f, 3) && Is(HotelWalkRules.Shorter(WalkTo.None, new WalkTo(901f, 1)), 0f, -1),
                  "HW13", "a lodge and a hotel on one long road walk along it: 5 + 100 + 7");

            // a big grid ends, and every node keeps its shortest way
            Net grid = Net.New();
            const int n = 40;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if (i + 1 < n)
                        grid.Add(i * n + j, (i + 1) * n + j, 80f);
                    if (j + 1 < n)
                        grid.Add(i * n + j, i * n + j + 1, 80f);
                }
            grid.Lodge(grid.At[20 * n + 20][0], 0f, 0f, 0);
            int steps = grid.Run();
            bool right = true;
            WalkTo start = default;
            foreach (KeyValuePair<int, WalkTo> node in grid.Best)
                if (start.Lodge == 0 && (node.Value.Meters == 0f))
                {
                    start = node.Value;
                    int si = node.Key / n, sj = node.Key % n;
                    foreach (KeyValuePair<int, WalkTo> other in grid.Best)
                        right &= Math.Abs(other.Value.Meters - 80f * (Math.Abs(other.Key / n - si) + Math.Abs(other.Key % n - sj))) < 0.01f;
                    right &= grid.Best.Count == 265;   // the diamond of 11 steps: 2 * 11 * 12 + 1
                    break;
                }
            check(right && grid.Best.Count > 0 && steps < 4 * grid.Best.Count, "HW14", "a street grid: 11 blocks of 80 m each way, " + grid.Best.Count + " nodes, " + steps + " steps");
        }
    }
}
