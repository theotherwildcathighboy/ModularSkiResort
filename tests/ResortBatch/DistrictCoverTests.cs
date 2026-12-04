// DistrictCoverRule (B5, the park district "do no harm" check). Test groups:
// - DC1: no district in the city, nobody is covered (the ticket system runs as before)
// - DC2: a leisure arrival on the game's district visit is covered; a ski-day claim (no visit) and a game-sent party (no citizen) are not
// - DC3: the hub note and the log gate

using System;
using SkiResortMod.Systems;

namespace ResortBatch
{
    internal static class DistrictCoverTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            // DC1: every other input true, still nobody without a district in the city.
            check(!DistrictCoverRule.Covered(false, true, true, true), "DC1", "no LeisureDistrict in the city: nobody is covered, whatever the guest");

            // DC2
            check(DistrictCoverRule.Covered(true, true, true, true), "DC2", "district in the city, a counted citizen on the district visit: covered (its fee is booked)");
            check(!DistrictCoverRule.Covered(true, true, true, false), "DC2b", "a ski-day claim bypasses the district entry: pays our ticket once");
            check(!DistrictCoverRule.Covered(true, false, false, true) && !DistrictCoverRule.Covered(true, true, false, true), "DC2c",
                  "a game-sent party (meeting scan) carries no citizen: never covered");
            check(!DistrictCoverRule.Covered(true, false, true, true), "DC2d", "not a leisure scan arrival: not covered");

            // DC3
            check(!DistrictCoverRule.ShowsNote(0) && DistrictCoverRule.ShowsNote(1), "DC3", "the hub note shows from one building inside");
            check(!DistrictCoverRule.LogsChange(0, 0, 0, 0, 0, 8) && DistrictCoverRule.LogsChange(0, 1, 0, 0, 0, 8) && DistrictCoverRule.LogsChange(2, 2, 1, 3, 0, 8) &&
                  !DistrictCoverRule.LogsChange(2, 2, 3, 3, 0, 8) && DistrictCoverRule.LogsChange(1, 0, 0, 0, 0, 8), "DC3b",
                  "a log line only when the district count crosses zero or our count inside moves");
            check(!DistrictCoverRule.LogsChange(0, 1, 0, 0, 8, 8), "DC3c", "capped at 8 change lines per load");
        }
    }
}
