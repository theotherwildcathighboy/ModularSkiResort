// DistrictCoverRule - the pure rule of the park district "do no harm" check (B5, OPPORTUNITIES 2 and R9). It never looks at DLC ownership:
// a vanilla LeisureDistrict (the Park District tool of the Park Adventures DLC, or a district another mod makes) existing in the city is the
// only trigger. The game's own district machinery charges its entry fee when a citizen on a district visit enters a venue in it
// (AreaVisitorEventSystem.OnLeisureEnter, :577-597, booked as the Leisure fee line). A guest who is on such a visit when our leisure
// scan counts them at a lodge has paid that fee already, so the lift ticket (and a pass sale) is skipped: nobody pays twice. Our own ski-day
// claims bypass the district entry (they write Leisure.m_TargetAgent + TripNeeded, no AreaVisitor), so they pay our ticket as before.
// With no LeisureDistrict in the city the rule is false for everyone and the ticket system runs exactly as before.
// Pure file: linked into tests/ResortBatch (DistrictCoverTests). Engine notes: EngineNotes/LeisureDistrictCheckSystem.md

namespace SkiResortMod.Systems
{
    public static class DistrictCoverRule
    {
        /// <summary>The district visit marks every leisure scan arrival of a counted citizen. Meeting-scan arrivals (a tourist party the
        /// game sent) carry no citizen and are never covered.</summary>
        public static bool Covered(bool districtInCity, bool onLeisureArrival, bool hasCitizen, bool citizenOnDistrictVisit)
        {
            return districtInCity && onLeisureArrival && hasCitizen && citizenOnDistrictVisit;
        }

        /// <summary>The hub note: at least one of our resort buildings stands inside a district.</summary>
        public static bool ShowsNote(int buildingsInDistrict)
        {
            return buildingsInDistrict > 0;
        }

        /// <summary>The check logs a line only when the picture changed: the district count crossed zero, or the number of our buildings
        /// inside moved. At most <paramref name="maxLines"/> change lines per load (the first scan line is separate).</summary>
        public static bool LogsChange(int lastDistricts, int districts, int lastInside, int inside, int linesSoFar, int maxLines)
        {
            if (linesSoFar >= maxLines)
                return false;
            return (lastDistricts > 0) != (districts > 0) || lastInside != inside;
        }
    }
}
