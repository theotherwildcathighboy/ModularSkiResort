// r90, the r89 check: one Riders [cost] spike of 5.67 ms (day 4.90; releases 3, 4.71 ms; lane searches 2, 4.26 ms). No Riders [spot] line
// that load, so no release used the base lanes: the two searches were 100 m station or near searches, not the r78 base ring (that ring is
// kept per base for a game day since r8). Before r90 a host's station lanes were searched again in every frame with a release there.
// - SL90-1 the keep rule (SkiCustodyRules.KeepStationLanes): its own frame always; a found list up to StationLanesKeepFrames; an empty
//          list only in its frame; never across the host's live / gone change; wrap-safe
// - SL90-2 a day of releases at one host: the searches with the keep rule against one per frame with a release
// - SL90-3 the wiring: StationLanes keeps per host, PickSpot checks a kept pick against the walk network (WalkLaneAt) and searches
//          again when it fails, RollSpotCaches no longer clears the station lanes, every search names its kind in the cost line
// Where-tags `custody/SL90-*`.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class StationLaneTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Keep(check);
            Day(check);
            Sources(check);
        }

        // SL90-1
        private static void Keep(Func<bool, string, string, bool> check)
        {
            const string W = "custody/SL90-1";
            uint keep = SkiCustodyRules.StationLanesKeepFrames;
            check(keep == 10922u, W, $"kept about one game hour (262,144 frames a day / 24 = 10,922), got {keep}");
            check(SkiCustodyRules.KeepStationLanes(0, 500u, 500u, true, true), W, "an empty list in its own frame (a power cut releases a loop at once)");
            check(!SkiCustodyRules.KeepStationLanes(0, 500u, 501u, true, true), W, "an empty list is searched again the next frame (a path built a moment later)");
            check(SkiCustodyRules.KeepStationLanes(4, 500u, 501u, true, true), W, "a found list is kept the next frame");
            check(SkiCustodyRules.KeepStationLanes(4, 500u, 500u + keep, true, true), W, "a found list is kept up to the keep frames");
            check(!SkiCustodyRules.KeepStationLanes(4, 500u, 501u + keep, true, true), W, "and searched again after them");
            check(!SkiCustodyRules.KeepStationLanes(4, 500u, 600u, true, false), W, "the host was deleted (Delete all): its remembered position is searched");
            check(!SkiCustodyRules.KeepStationLanes(4, 500u, 600u, false, true), W, "a gone host that stands again: searched again");
            check(SkiCustodyRules.KeepStationLanes(4, uint.MaxValue - 10u, 100u, true, true), W, "wrap-safe across the frame counter's wrap");
        }

        // SL90-2: one host with lanes, a release in 3 of every 4 frames for a game day (262,144 frames)
        private static void Day(Func<bool, string, string, bool> check)
        {
            const string W = "custody/SL90-2";
            int before = 0, after = 0;
            bool have = false;
            uint madeAt = 0u;
            for (uint f = 1u; f <= 262144u; f++)
            {
                if (f % 4u == 0u)
                    continue;
                before++;   // before r90: the frame's first release searched the host again
                if (!have || !SkiCustodyRules.KeepStationLanes(3, madeAt, f, true, true))
                {
                    after++;
                    have = true;
                    madeAt = f;
                }
            }
            check(after == 24 && before == 196608, W, $"a game day of releases at one host: {before} searches before r90, {after} with the keep rule");
        }

        // SL90-3
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "custody/SL90-3";
            string rider = Path.Combine(Dir, "SkiRiderSystem.cs"), cost = Path.Combine(Dir, "SkiFrameCost.cs");
            if (!File.Exists(rider) || !File.Exists(cost))
            {
                check(false, W, "sources not found from the repo root");
                return;
            }
            string c = File.ReadAllText(rider), k = File.ReadAllText(cost);
            check(c.Contains("SkiCustodyRules.KeepStationLanes(lanes.Count, made.Frame, now, made.Live, live)"), W, "StationLanes keeps per host by the rule");
            check(c.Contains("if (kept != SkiCustodyRules.ReleaseSpot.StationLane || !StationLanesNeedCheck(host) || WalkLaneAt(point))") &&
                  c.Contains("DropStationLanes(host);") && c.Contains("made.Frame != now && made.Checked != now"), W,
                  "PickSpot checks a kept list's first pick of a frame against the walk network and searches again when it fails");
            int roll = c.IndexOf("private void RollSpotCaches()", StringComparison.Ordinal);
            int rollEnd = roll < 0 ? -1 : c.IndexOf("private bool WalkLaneAt(", roll, StringComparison.Ordinal);
            string rollText = roll >= 0 && rollEnd > roll ? c.Substring(roll, rollEnd - roll) : "";
            check(rollText.Length > 0 && !rollText.Contains("m_StationLanes.Clear();"), W, "RollSpotCaches no longer drops the station lanes every frame");
            check(c.Contains("LaneSearchKind.Station") && c.Contains("LaneSearchKind.Near") && c.Contains("LaneSearchKind.BaseRing") &&
                  c.Contains("LaneSearchKind.Check") && c.Contains("SkiWaitProbe.LaneSearchByKind[(int)kind]++;"), W, "every lane search names its kind");
            check(k.Contains("lane searches {LaneSearches} ({LaneSearchMs:F2} ms), of them station {LaneSearchByKind[(int)LaneSearchKind.Station]}, ") &&
                  k.Contains("Array.Clear(LaneSearchByKind, 0, LaneSearchByKind.Length);"), W, "the cost line splits the lane searches by kind, reset per frame");
        }
    }
}
