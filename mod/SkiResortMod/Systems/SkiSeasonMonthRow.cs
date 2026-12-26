// What one watched month holds, without an engine type: the numbers SkiSeasonReportSystem adds to a saved month (SkiSeasonMonth.Plus) and
// the ones the findings read from it (SeasonReportRules). Frames, riders and hundredths of money: see SkiSeasonMonth's fields.

namespace SkiResortMod.Systems
{
    internal struct SkiSeasonMonthRow
    {
        public int Key, Day, Snow, Storm, Off, Closed, Full, Depot, DepotCents, Rides;
        public SkiDayLimit FullBy;   // an area: what set its room when it was full last, None = never or not known
    }
}
