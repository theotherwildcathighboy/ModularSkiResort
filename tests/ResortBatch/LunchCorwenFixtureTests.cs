// LC-1..LC-3 (r12/lunch2, test slot 7): the lunch rules on the real Mt Corwen link table. Where-tags `lunchcorwen/LC-n`.
// The fixture is the slot's `rider lunchlinks` read (docs/research/field/2026-12-06/test-slot-7/logs/bridge/D-lunchlinks-1530.json, save
// bridgeTS3parties: plan meters per station) and the 14:00 lunchread (seats, others inside). LiftBatch LT-6 runs the day simulation on the
// same table (LunchSimTests.CorwenReal).
//   LC-1  the reach: per station the nearest lodge and the lodges in reach (ReachExtraM) match the slot's lunchread counts (nearestOf
//         A-frame 3, Grand 0, Mid 2, Summit 1, Hut 1; inReachOf A-frame 3, Grand 3, Mid 3, Summit 1, Hut 1).
//   LC-2  the pick (PickLodgeBySeats over 20,000 draws per station, the slot's seats): every base station sends a share to both base lodges
//         (the Grand at least 25 % at each base, though it is no station's nearest), the tram top sends a share to the Mid lodge, and a
//         station with one lodge in reach always picks it.
//   LC-3  the slot 7 FAIL, pinned: the 9 lunches all at the Mid lodge cannot come from a base decision (the Mid lodge is in no base
//         station's reach), so no base arrival decided a lunch that day; the base lodges are reached only from base line arrivals.
// Oracles are the slot's read values and literal hand bounds.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class LunchCorwenFixtureTests
    {
        private static readonly string[] Lodge = { "A-frame", "Grand", "Mid", "Summit", "Hut" };
        private static readonly int[] Seats = { 100, 300, 200, 135, 55 };
        private static readonly int[] Others = { 73, 114, 0, 0, 0 };

        /// <summary>The slot's link table: station name, base (true) or top, links (lodge, plan meters).</summary>
        private static readonly (string station, bool isBase, (int lodge, float m)[] links)[] Stations =
        {
            ("Gully base 467601", true, new[] { (0, 46.4f), (1, 104.3f) }),
            ("First Time base 467600", true, new[] { (0, 157.5f), (1, 177.4f) }),
            ("Gondola base 452532", true, new[] { (0, 103.3f), (1, 155.0f) }),
            ("Gondola top 173380", false, new[] { (3, 69.7f) }),
            ("Tram top 173379", false, new[] { (4, 49.9f), (2, 194.7f) }),
            ("Gully top 519880", false, new[] { (2, 32.5f) }),
            ("Detachable top 884355", false, new[] { (2, 54.6f) }),
        };

        public static void Run(Func<bool, string, string, bool> check)
        {
            var nearestOf = new int[Lodge.Length];
            var inReachOf = new int[Lodge.Length];
            var fromBase = new bool[Lodge.Length];
            var fromTop = new bool[Lodge.Length];
            var cands = new List<LunchCandidate>();
            foreach (var st in Stations)
            {
                cands.Clear();
                foreach ((int lodge, float m) in st.links)
                    cands.Add(new LunchCandidate(lodge, m, Seats[lodge], Others[lodge], 0, 0));
                int nearest = SkiLunchRules.PickLodge(cands, 1);
                nearestOf[cands[nearest].Key]++;
                float reach = cands[nearest].DistM + SkiLunchRules.ReachExtraM;
                foreach (LunchCandidate c in cands)
                    if (c.DistM <= reach)
                    {
                        inReachOf[c.Key]++;
                        if (st.isBase)
                            fromBase[c.Key] = true;
                        else
                            fromTop[c.Key] = true;
                    }

                // LC-2: the pick over many draws
                var picks = new int[Lodge.Length];
                const int draws = 20000;
                for (int i = 0; i < draws; i++)
                    picks[cands[SkiLunchRules.PickLodgeBySeats(cands, 1, SkiLunchRules.PickDraw(1000 + i, 1, 24338))].Key]++;
                var shares = new List<string>();
                for (int l = 0; l < Lodge.Length; l++)
                    if (picks[l] > 0)
                        shares.Add($"{Lodge[l]} {(double)picks[l] / draws:P0}");
                string text = $"{st.station}: {string.Join(", ", shares)}";
                Console.WriteLine("INFO  LC-2 " + text);
                if (st.isBase)
                    check(picks[0] > 0 && picks[1] >= draws / 4, "lunchcorwen/LC-2", $"{text} (both base lodges; the Grand at least 25 %)");
                else if (st.links.Length == 1)
                    check(picks[st.links[0].lodge] == draws, "lunchcorwen/LC-2", $"{text} (one lodge in reach: always it)");
                else
                    check(picks[2] >= draws / 5 && picks[4] >= draws / 2, "lunchcorwen/LC-2", $"{text} (the Hut first, the Mid lodge at least 20 %)");
            }
            int[] wantNearest = { 3, 0, 2, 1, 1 }, wantReach = { 3, 3, 3, 1, 1 };
            for (int l = 0; l < Lodge.Length; l++)
            {
                check(nearestOf[l] == wantNearest[l], "lunchcorwen/LC-1", $"{Lodge[l]} nearest of {nearestOf[l]} stations (slot lunchread {wantNearest[l]})");
                check(inReachOf[l] == wantReach[l], "lunchcorwen/LC-1", $"{Lodge[l]} in reach of {inReachOf[l]} stations (slot lunchread {wantReach[l]})");
            }
            check(fromBase[0] && fromBase[1] && !fromTop[0] && !fromTop[1] && !fromBase[2] && !fromBase[3] && !fromBase[4], "lunchcorwen/LC-3",
                  "the base lodges are in reach of base stations only, the Mid lodge of none: slot 7's 9 Mid lunches were all top decisions");
        }
    }
}
