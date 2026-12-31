// What one watched month holds, without an engine type: the numbers SkiSeasonReportSystem adds to a saved month (SkiSeasonMonth.Plus) and
// the ones the findings read from it (SeasonReportRules). Frames, riders and hundredths of money: see SkiSeasonMonth's fields.

namespace SkiResortMod.Systems
{
    internal struct SkiSeasonMonthRow
    {
        public int Key, Day, Snow, Storm, Off, Closed, Full, Rides;
        public int GroomDue, Groomed, BusGuests;   // an area: the trails whose turn it was, those groomed in full, the guests the Ski Bus brought
        public bool Avalanche;       // an area: an avalanche or its danger kept a trail shut in the lift hours
        public SkiDayLimit FullBy;   // an area: what set its room when it was full last, None = never or not known
    }
}
