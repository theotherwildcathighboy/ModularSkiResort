// The season pass by the season dates of a ski area: what a pass is worth against one for the map's own season, the sale months of the default
// plan, and the value left for a late buyer. Pure (Unity.Mathematics and the rule files named here only).
// A window with the map's own dates is always Automatic: a worth of exactly 1, the default sale months and the climate winter's value left
// (SkiPassPlanRules.ValueLeft), so such an area sells as before.
// SkiSeasonSystem.PassSeasonOf holds one PassSeason per area. SkiLiftTicketSystem.Prices.cs reads it.
// Engine notes: EngineNotes/SkiLiftTicketSystem.md "The pass and the season dates"

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What the pass prices read of one area's season. Build it with SkiPassSeasonRules.Of or Automatic.</summary>
    internal struct PassSeason
    {
        public bool Own;              // the player's months, else the map's
        public double Worth;          // of a pass against one for the map's own season, WorthMin to WorthMax. Exactly 1 in automatic
        public int SaleMask, RiseMask;   // the default plan's months, bits of the pass year (0 = the month its key turns)
        public int FullUntil;         // the pass-year month up to whose start a pass has its full value
        public bool Later;            // it has snow after the map's last month: a late buyer has more left than with the map's dates
        public double[] Ahead;        // the snow months of each pass-year month of the season (12), null in automatic
    }

    internal static class SkiPassSeasonRules
    {
        private const int Months = SkiPassPlanRules.Months;

        /// <summary>A month whose mean air at the trails is this far above freezing holds no snow: hardly an hour of it is cold enough. This far
        /// below, all of its snow stays (SeasonWindowRules.ColdBelowFreezingC). Between the two the share of its cold hours rises evenly.</summary>
        public const float SnowSpanC = SeasonWindowRules.ColdBelowFreezingC;
        /// <summary>A month of the map's own season counts at least this much: the winter's snow is still melting in April and May.</summary>
        public const double MapMonthMin = 0.25;
        public const double WorthMin = 0.5, WorthMax = 1.25;
        /// <summary>The default plan sells in this many months.</summary>
        public const int SaleMonths = SkiPassRules.WindowMonths;

        public static PassSeason Automatic => new PassSeason
        {
            Worth = 1.0, SaleMask = SkiPassPlanRules.DefaultSaleMask, RiseMask = SkiPassPlanRules.DefaultRiseMask,
        };

        /// <summary>The pass season of an area with the dates <paramref name="w"/> on a mountain whose map dates are <paramref name="map"/>.
        /// <paramref name="firstMonth"/> = the calendar month (1..12) in which the pass year turns.</summary>
        public static PassSeason Of(in SeasonWindow w, in SeasonWindow map, SeasonClimate c, float elevationM, float baseHeightM, float lapsePerM, int firstMonth)
        {
            if (!w.Own || w.Span <= 0f)
                return Automatic;
            int first = math.clamp(firstMonth, 1, Months) - 1;
            var s = new PassSeason { Own = true, Ahead = new double[Months] };
            s.Worth = Worth(w, map, c, elevationM, baseHeightM, lapsePerM);
            SaleOf(w, first, out s.SaleMask, out s.RiseMask, out bool atTurn);
            s.FullUntil = atTurn ? 1 : OpeningOf(w, first) + 1;
            double sum = 0.0;
            int lastSnow = -1, lastMap = -1;
            for (int i = 0; i < Months; i++)
            {
                int m = (first + i) % Months;
                s.Ahead[i] = InMonth(w, m) ? SnowMonth(c, m, map, elevationM, baseHeightM, lapsePerM) : 0.0;
                sum += i >= s.FullUntil ? s.Ahead[i] : 0.0;
                lastSnow = s.Ahead[i] > 0.0 ? i : lastSnow;
                lastMap = InMonth(map, m) ? i : lastMap;
            }
            s.Later = lastSnow > lastMap;
            for (int i = 0; i < Months && !(sum > 0.0); i++)   // no snow to expect in any month left: every month counts the same
                s.Ahead[i] = InMonth(w, (first + i) % Months) ? 1.0 : 0.0;
            return s;
        }

        /// <summary>How much of calendar month <paramref name="m"/> (0..11) has snow to ski on, 0 to 1, by its mean air at the trails. An unknown height
        /// or climate: 1 for each month.</summary>
        public static double SnowMonth(SeasonClimate c, int m, in SeasonWindow map, float elevationM, float baseHeightM, float lapsePerM)
        {
            float above = (elevationM - baseHeightM) * lapsePerM;
            if (c?.MonthC == null || c.MonthC.Length != Months || !math.isfinite(above))
                return 1.0;
            double cold = math.saturate((c.FreezingC + SnowSpanC - ((double)c.MonthC[m] - above)) / (2.0 * SnowSpanC));
            return InMonth(map, m) ? math.max(cold, MapMonthMin) : cold;
        }

        /// <summary>The snow months of the season over those of the map's own season, WorthMin to WorthMax. 1 while the height is unknown, and on a
        /// map without a season.</summary>
        public static double Worth(in SeasonWindow w, in SeasonWindow map, SeasonClimate c, float elevationM, float baseHeightM, float lapsePerM)
        {
            if (!w.Own || c?.MonthC == null || !math.isfinite((elevationM - baseHeightM) * lapsePerM))
                return 1.0;
            double own = 0.0, of = 0.0;
            for (int m = 0; m < Months; m++)
            {
                double snow = SnowMonth(c, m, map, elevationM, baseHeightM, lapsePerM);
                own += InMonth(w, m) ? snow : 0.0;
                of += InMonth(map, m) ? snow : 0.0;
            }
            return of > 0.0 ? math.clamp(own / of, WorthMin, WorthMax) : 1.0;
        }

        /// <summary>The default plan's sale months, bits of the pass year: the four months that end with the opening month, or fewer when the
        /// year turns in between. The rise starts halfway. <paramref name="atTurn"/>: the season opens in the month the year turns, or at least half
        /// of it lies behind the next turn. A pass sold up to that opening would run out soon after it, so the sale takes the year's first four months, up
        /// to the season's last month at most. A sale of one month has no rise.</summary>
        public static void SaleOf(in SeasonWindow w, int turnMonth, out int sale, out int rise, out bool atTurn)
        {
            int open = OpeningOf(w, turnMonth), length = (int)math.round(w.Span * Months);
            atTurn = open == 0 || 2 * (Months - open) <= length;
            int last = atTurn ? math.min(SaleMonths - 1, (open + length - 1) % Months) : open, first = math.max(0, last - (SaleMonths - 1));
            sale = rise = 0;
            for (int m = first; m <= last; m++)
                sale |= 1 << m;
            if (last > first)
                rise = 1 << (first + (last - first + 2) / 2);
        }

        /// <summary>The share of the player's season still ahead at a position in the pass year, by its snow months: 1 up to the end of the opening
        /// month (FullUntil), 0 from the end of the last month or of the pass year on. After the opening month never more than with the map's dates
        /// (SkiPassPlanRules.ValueLeft of <paramref name="winterStart"/>, <paramref name="winterEnd"/>), unless the season has snow after the map's
        /// last month. Own months only.</summary>
        public static double ValueLeft(in PassSeason s, double position, double winterStart, double winterEnd)
        {
            if (!math.isfinite(position) || s.Ahead == null)
                return 0.0;
            if (position < s.FullUntil)
                return 1.0;
            double all = 0.0, left = 0.0;
            for (int i = s.FullUntil; i < Months; i++)
            {
                all += s.Ahead[i];
                left += s.Ahead[i] * math.saturate(i + 1 - position);
            }
            double own = all > 0.0 ? left / all : 0.0;
            return s.Later ? own : math.min(own, SkiPassPlanRules.ValueLeft(position, winterStart, winterEnd));
        }

        /// <summary>The ticket a household judges the season pass against: SkiWorthRules.PassTicket (or BestTicket) x the pass's worth. A worth of 1
        /// gives the same number back.</summary>
        public static int Ticket(int ticket, double worth) => worth == 1.0 ? ticket : (int)math.floor(ticket * worth + 0.5);

        /// <summary>The share of its pass income an area keeps when the worth of a pass goes from <paramref name="now"/> to <paramref name="then"/>.
        /// An automatic price follows the worth. A price the player set does not, so it finds fewer buyers (SkiPassPlanRules.Demand).
        /// 1 = all of it, also for a higher worth. NaN = not known.</summary>
        public static double Kept(bool automatic, int earlyPrice, int passTicket, double now, double then)
        {
            if (!(now > 0.0) || !(then >= 0.0))
                return double.NaN;
            if (then >= now)
                return 1.0;
            if (automatic)
                return then / now;
            double before = SkiPassPlanRules.Demand(earlyPrice, Ticket(passTicket, now), 1.0);
            return before > 0.0 ? math.min(1.0, SkiPassPlanRules.Demand(earlyPrice, Ticket(passTicket, then), 1.0) / before) : double.NaN;
        }

        /// <summary>The pass-year month (0..11) the season opens in.</summary>
        private static int OpeningOf(in SeasonWindow w, int turnMonth) => (SeasonWindowRules.OpenMonth(w) - turnMonth + Months) % Months;

        private static bool InMonth(in SeasonWindow w, int month) => SeasonWindowRules.InDates(w, (month + 0.5f) / Months);
    }
}
