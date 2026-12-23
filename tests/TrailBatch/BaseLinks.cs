// What the base areas link (BaseLinkRules) in the two real cities of BaseAreas.cs, and on random layouts. Cases TB-BL1..TB-BL6:
// - TB-BL1 Corwen, TB-BL2 Old Tappan: every link is still there, and the new ones by name (cat track supply, lunch, summit lodges, the tram)
// - TB-BL3 no lodge of the two cities has a car space of its base beyond the 600 m of the parking rule
// - TB-BL4 random layouts of two ski areas on the same ground: only added links, each inside one base, none between the areas
// - TB-BL5 the outline test agrees with the drawn picture: a point in a circle or in the drawn lines, a track that has such a point
// - TB-BL6 a base falls apart when the building between two parts goes; the links by distance stay

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static readonly float2[][] s_CorwenTracks =
        {
            Ribbon(10f, -1211, -2560, -1229, -2544, -1282, -2520, -1290, -2499),
            Ribbon(20f, -2165, -2693, -2132, -2691, -2113, -2694, -2027, -2726, -1859, -2800, -1788, -2813, -1721, -2807, -1511, -2761, -1477, -2769, -1408, -2809,
                   -1350, -2822, -1327, -2819, -1273, -2791),
            Ribbon(20f, -1375, -2723, -1321, -2721, -1306, -2730, -1292, -2758, -1281, -2767, -1263, -2770, -1242, -2762, -1231, -2742, -1228, -2698, -1243, -2621,
                   -1228, -2589, -1207, -2575, -1190, -2582, -1128, -2687, -1104, -2698, -1082, -2692, -1073, -2681, -1069, -2662, -1084, -2580, -1084, -2552,
                   -1074, -2531, -1052, -2516, -1033, -2522, -1001, -2571, -953, -2613, -928, -2618, -900, -2604, -883, -2588, -878, -2566, -886, -2532,
                   -914, -2495, -915, -2480, -907, -2458, -895, -2445, -854, -2441, -836, -2428, -831, -2406, -840, -2343, -833, -2327, -817, -2321,
                   -772, -2329, -760, -2322, -754, -2312, -754, -2294, -762, -2272, -826, -2180, -825, -2161, -810, -2121, -818, -2082, -878, -1993,
                   -906, -1918, -906, -1883, -887, -1797, -890, -1765, -908, -1675, -893, -1614, -899, -1597, -918, -1574),
            Ribbon(10f, -2139, -2048, -2071, -2057, -1907, -2052, -1791, -2023, -1693, -1971, -1580, -1903, -1451, -1817, -1263, -1748, -1220, -1728, -1160, -1675,
                   -1054, -1597, -1014, -1549, -997, -1539, -973, -1536),
        };

        private static readonly float2[][] s_TappanTracks =
        {
            Ribbon(18f, -920, 2637, -940, 2640, -973, 2619, -984, 2602, -992, 2574, -988, 2534, -969, 2488, -965, 2449, -942, 2362, -913, 2288, -832, 2140,
                   -755, 2078, -699, 2059, -610, 2052, -552, 2066, -478, 2096, -418, 2131, -352, 2176, -304, 2226),
            Ribbon(26f, 373, 2749, 518, 2782, 547, 2775, 577, 2750, 579, 2740, 575, 2701, 583, 2662, 588, 2603, 610, 2558, 617, 2519, 621, 2450, 614, 2351,
                   607, 2322, 593, 2296, 518, 2216, 468, 2185, 449, 2191, 435, 2204, 416, 2208, 349, 2188, 210, 2195, -27, 2177),
        };

        /// <summary>The lots of the lodges with a road rule of their own, by member index: half width, half depth, the turn (radians).</summary>
        private static readonly (int Member, float2[] Ring)[] s_CorwenLots =
            { (0, LotRing(s_Corwen[0], 24f, 20f, -0.020f)), (1, LotRing(s_Corwen[1], 40f, 40f, 3.122f)), (2, LotRing(s_Corwen[2], 20f, 16f, 4.353f)) };
        private static readonly (int Member, float2[] Ring)[] s_TappanLots =
            { (0, LotRing(s_OldTappan[0], 24f, 20f, 3.224f)), (1, LotRing(s_OldTappan[1], 40f, 40f, 3.224f)), (2, LotRing(s_OldTappan[2], 20f, 16f, 4.943f)) };

        private static float2[] LotRing(BaseMember m, float half, float halfDepth, float turn)
        {
            float2 x = new float2(math.cos(turn), -math.sin(turn)) * half, z = new float2(math.sin(turn), math.cos(turn)) * halfDepth, c = m.At.xz;
            return new[] { c + x + z, c + x - z, c - x - z, c - x + z };
        }

        /// <summary>The outline of a track along the points x, z, x, z, ...: one side there, the other back.</summary>
        private static float2[] Ribbon(float width, params float[] xz)
        {
            int n = xz.Length / 2;
            var ring = new float2[2 * n];
            float2 P(int i) => new float2(xz[2 * i], xz[2 * i + 1]);
            for (int i = 0; i < n; i++)
            {
                float2 d = math.normalizesafe(P(math.min(n - 1, i + 1)) - P(math.max(0, i - 1)), new float2(1f, 0f));
                float2 side = 0.5f * width * new float2(-d.y, d.x);
                ring[i] = P(i) + side;
                ring[2 * n - 1 - i] = P(i) - side;
            }
            return ring;
        }

        /// <summary>One layout with its bases, numbered over all areas as SkiBaseAreaSystem numbers them.</summary>
        private sealed class LinkCity
        {
            public BaseMember[] Members;
            public int[] Area;
            public List<float2[]> Tracks;
            public List<int> TrackArea;
            public (int Member, float2[] Ring)[] Lots;
            public int[] Base;
            public BasePlace[] Place;
            public List<BasePlace> Places = new List<BasePlace>();

            public LinkCity Number()
            {
                Base = new int[Members.Length];
                Place = new BasePlace[Members.Length];
                foreach (int area in Area.Distinct().OrderBy(a => a))
                {
                    int[] own = Enumerable.Range(0, Members.Length).Where(i => Area[i] == area).ToArray();
                    foreach (BaseGroup g in BaseAreaRules.Derive(own.Select(i => Members[i]).ToArray(), out _))
                    {
                        Places.Add(BasePlace.Of(g.Members.Select(m => Members[own[m]].At.xz).ToArray()));
                        foreach (int m in g.Members)
                        {
                            Base[own[m]] = Places.Count;
                            Place[own[m]] = Places[Places.Count - 1];
                        }
                    }
                }
                return this;
            }

            /// <summary>Every link as text, with the bases or without.</summary>
            public HashSet<string> Links(bool bases)
            {
                var found = new HashSet<string>();
                int B(int i) => bases ? Base[i] : 0;
                var lodges = new List<LunchLodgeIn>();
                var stations = new List<LunchStationIn>();
                var stationMember = new List<int>();
                for (int i = 0; i < Members.Length; i++)
                {
                    BaseMember m = Members[i];
                    lodges.Add(new LunchLodgeIn(m.At, Area[i], m.Kind == BaseMemberKind.Lodge, i, B(i)));
                    if (m.Kind != BaseMemberKind.LiftBottom && m.Kind != BaseMemberKind.LiftTop)
                        continue;
                    stations.Add(new LunchStationIn(m.At, Area[i], B(i)));
                    stationMember.Add(i);
                }
                var lunch = new List<LunchLink>();
                SkiLunchRules.Links(lodges, stations, lunch);
                foreach (LunchLink k in lunch)
                    found.Add($"lunch {k.Lodge}-{stationMember[k.Station]}");
                for (int i = 0; i < Members.Length; i++)
                {
                    if (Members[i].Kind != BaseMemberKind.Lodge)
                        continue;
                    int[] tops = Enumerable.Range(0, Members.Length).Where(t => Members[t].Kind == BaseMemberKind.LiftTop && Area[t] == Area[i]).ToArray();
                    foreach (int t in tops)
                    {
                        var lift = new List<LiftServedRule.Lift>
                        {
                            new LiftServedRule.Lift { Complete = true, Power = LiftPower.Powered, ChordCount = 1, TopY = Members[t].At.y, TopXZ = Members[t].At.xz },
                        };
                        if (LiftServedRule.SummitServed(Members[i].At.xz, lift, SkiCatalog.Ladder.SummitServedRadiusM, new List<bool> { BaseLinkRules.SameBase(B(i), B(t)) }))
                            found.Add($"summit {i}-{t}");
                    }
                }
                var links = new LiftServedRule.RunLinks();
                links.Build(Tracks, TrackArea);
                var isTrack = Tracks.Select(_ => true).ToList();
                var roots = Lots.Where(l => Members[l.Member].Road).ToArray();
                var reached = new List<bool>();
                LodgeSupplyRule.Reach(Tracks, TrackArea, isTrack, links, roots.Select(l => l.Ring).ToArray(), roots.Select(l => Area[l.Member]).ToArray(), reached, new List<int>(),
                                      bases ? roots.Select(l => Place[l.Member]).ToArray() : null);
                for (int t = 0; t < reached.Count; t++)
                    if (reached[t])
                        found.Add($"track {t}");
                foreach (var l in Lots)
                    if (!Members[l.Member].Road && LodgeSupplyRule.Supplied(l.Ring, Area[l.Member], Tracks, TrackArea, reached, bases ? Place[l.Member] : null))
                        found.Add($"supply {l.Member}");
                return found;
            }
        }

        private static LinkCity RealCity(BaseMember[] members, float2[][] tracks, (int, float2[])[] lots) => new LinkCity
        {
            Members = members, Area = new int[members.Length], Tracks = tracks.ToList(), TrackArea = tracks.Select(_ => 0).ToList(), Lots = lots,
        }.Number();

        private static void BaseLinkTests()
        {
            LinkCity corwen = RealCity(s_Corwen, s_CorwenTracks, s_CorwenLots), tappan = RealCity(s_OldTappan, s_TappanTracks, s_TappanLots);
            CityLinks(corwen, "base-links/TB-BL1", CorwenNew);
            CityLinks(tappan, "base-links/TB-BL2", TappanNew);
            foreach (LinkCity city in new[] { corwen, tappan })
                for (int i = 0; i < city.Members.Length; i++)
                    if (city.Members[i].Kind == BaseMemberKind.Lodge && city.Members[i].Road)
                    {
                        float reach = city.Place[i].Lines.SelectMany(l => l).Max(p => math.distance(p, city.Members[i].At.xz));
                        Check(reach < 600f, "base-links/TB-BL3", $"lodge {i}: its base's outline ends {reach:F0} m away, inside the 600 m of the parking rule");
                    }
            BaseCost(tappan);
            RandomLinks();
            OutlinePicture();
            BridgeGone();
        }

        /// <summary>The A-frame (0) and the Grand (1) with the tram's base station (6), the Hut (3) with the top of a lift by the Chalet (14), and the low
        /// cat track that ends at the main base (3).</summary>
        private const string CorwenNew = "lunch 0-6, lunch 1-6, lunch 3-14, track 3";

        /// <summary>The Hut (4) with a lift top of its base (17), and the Chalet (2) with the cat track that ends in the main base (1).</summary>
        private const string TappanNew = "lunch 4-17, supply 2, track 1";

        private static void CityLinks(LinkCity city, string w, string want)
        {
            HashSet<string> old = city.Links(false), now = city.Links(true);
            Check(old.IsSubsetOf(now), w, $"no link lost ({old.Count} before, {now.Count} now; lost: {string.Join(", ", old.Except(now))})");
            string added = string.Join(", ", now.Except(old).OrderBy(s => s, StringComparer.Ordinal));
            Check(added == want, w, $"the new links ({added})");
        }

        /// <summary>What one derivation and one supply walk's base tests take here (a log line, no check: the time depends on the PC).</summary>
        private static void BaseCost(LinkCity city)
        {
            const int N = 200;
            int hits = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int k = 0; k < N; k++)
                hits += BaseAreaRules.Derive(city.Members, out _).Sum(g => BasePlace.Of(g.Members.Select(m => city.Members[m].At.xz).ToArray()).Lines.Count);
            double derive = clock.Elapsed.TotalMilliseconds / N;
            clock.Restart();
            for (int k = 0; k < N; k++)
                foreach (BasePlace place in city.Places)
                    foreach (float2[] track in city.Tracks)
                        hits += BaseLinkRules.Enters(place, track) ? 1 : 0;
            Console.WriteLine(FormattableString.Invariant($"INFO  base-links: one derivation {derive:F3} ms, every base against every cat track {clock.Elapsed.TotalMilliseconds / N:F3} ms ({hits})"));
        }

        private static void RandomLinks()
        {
            const string W = "base-links/TB-BL4";
            var random = new System.Random(270);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            int lost = 0, added = 0, foreign = 0, unexplained = 0, supply = 0;
            for (int round = 0; round < 400; round++)
            {
                int n = 4 + round % 14;
                float size = 300f + 100f * (round % 13);
                var city = new LinkCity { Members = new BaseMember[n], Area = new int[n], Tracks = new List<float2[]>(), TrackArea = new List<int>() };
                for (int i = 0; i < n; i++)
                {
                    city.Members[i] = Bm((BaseMemberKind)random.Next(5), R(0f, size), R(0f, 60f), R(0f, size), random.Next(2) == 0);
                    city.Area[i] = random.Next(2);
                }
                for (int t = 0; t < 1 + round % 4; t++)
                {
                    city.Tracks.Add(Ribbon(R(6f, 25f), R(0f, size), R(0f, size), R(0f, size), R(0f, size), R(0f, size), R(0f, size)));
                    city.TrackArea.Add(random.Next(2));
                }
                city.Lots = Enumerable.Range(0, n).Where(i => city.Members[i].Kind == BaseMemberKind.Lodge).Select(i => (i, LotRing(city.Members[i], R(10f, 40f), R(10f, 40f), R(0f, 6f)))).ToArray();
                city.Number();
                HashSet<string> old = city.Links(false), now = city.Links(true);
                lost += old.Except(now).Count();
                foreach (string link in now.Except(old))
                {
                    added++;
                    if (!link.StartsWith("lunch") && !link.StartsWith("summit"))
                    {
                        supply++;
                        continue;
                    }
                    int[] ends = link.Split(' ')[1].Split('-').Select(int.Parse).ToArray();
                    foreign += city.Area[ends[0]] != city.Area[ends[1]] ? 1 : 0;
                    unexplained += BaseLinkRules.SameBase(city.Base[ends[0]], city.Base[ends[1]]) ? 0 : 1;
                }
            }
            Check(lost == 0, W, $"400 layouts: {lost} links lost");
            Check(added > 100 && supply > 100, W, $"{added} links added, {supply} of them cat tracks and lodges they supply");
            Check(foreign == 0 && unexplained == 0, W, $"{foreign} new links between two ski areas, {unexplained} outside one base");
        }

        private static void OutlinePicture()
        {
            const string W = "base-links/TB-BL5";
            var random = new System.Random(5);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            int wrong = 0, notch = 0, tracks = 0, entered = 0;
            for (int round = 0; round < 300; round++)
            {
                BasePlace place = BasePlace.Of(Enumerable.Range(0, 2 + round % 5).Select(_ => new float2(R(0f, 500f), R(0f, 500f))).ToArray());
                for (int k = 0; k < 40; k++)
                {
                    var p = new float2(R(-150f, 650f), R(-150f, 650f));
                    bool circle = place.Centers.Any(c => math.distance(c, p) <= BaseAreaRules.OutlineM);
                    bool drawn = place.Lines.Sum(l => RingMath.Inside(l, p) ? 1 : 0) % 2 == 1;
                    wrong += BaseLinkRules.Inside(place, p) != (circle || drawn) ? 1 : 0;
                    notch += drawn && !circle ? 1 : 0;
                }
                float2 a = new float2(R(-300f, 800f), R(-300f, 800f)), b = new float2(R(-300f, 800f), R(-300f, 800f));
                float2[] track = Ribbon(4f, a.x, a.y, b.x, b.y);
                bool enters = BaseLinkRules.Enters(place, track);
                entered += enters ? 1 : 0;
                bool sampled = Enumerable.Range(0, 2001).Any(i => BaseLinkRules.Inside(place, math.lerp(a, b, i / 2000f)));
                // the middle line inside means the track enters; a track that enters has its middle line within its half width of the outline
                tracks += sampled && !enters ? 1 : 0;
                tracks += enters && !sampled && !(BaseLinkRules.MissingM(place, Ribbon(0.01f, a.x, a.y, b.x, b.y), 10f) <= 2.1f) ? 1 : 0;
            }
            Check(wrong == 0 && notch > 50, W, $"12000 points: {wrong} differ from the picture; {notch} lie in a rounded notch only");
            Check(tracks == 0 && entered > 50 && entered < 290, W, $"300 tracks: {tracks} wrong, {entered} enter");
            // two members 250 m apart: their circles only touch, the picture is wide between them
            BasePlace two = BasePlace.Of(new[] { new float2(0f, 0f), new float2(250f, 0f) });
            Check(BaseLinkRules.Inside(two, new float2(125f, 80f)) && !BaseLinkRules.Inside(two, new float2(125f, 90f)), W, "the notch between two circles is inside to 85 m from the middle");
        }

        private static void BridgeGone()
        {
            const string W = "base-links/TB-BL6";
            LinkCity Make(params BaseMember[] m) => new LinkCity { Members = m, Area = new int[m.Length], Tracks = new List<float2[]>(), TrackArea = new List<int>(), Lots = new (int, float2[])[0] }.Number();
            LinkCity with = Make(Lodge(0f, 0f, 0f), Bottom(340f, 0f, 0f), SignAt(170f, 0f, 0f), Bottom(150f, 0f, 0f));
            LinkCity without = Make(Lodge(0f, 0f, 0f), Bottom(340f, 0f, 0f), Bottom(-150f, 0f, 0f));
            Check(with.Links(true).SetEquals(new[] { "lunch 0-1", "lunch 0-3" }), W, $"the sign and a lift in between join lodge and lift ({string.Join(", ", with.Links(true))})");
            Check(without.Links(true).SetEquals(new[] { "lunch 0-2" }), W, $"without them only the lift within 200 m stays ({string.Join(", ", without.Links(true))})");
        }
    }
}
