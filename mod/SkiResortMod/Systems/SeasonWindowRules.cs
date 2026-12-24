// The dates of a ski area's season. Pure (System, SnowGunPlumeRules and SnowLineRules only).
// Automatic: SnowGunPlumeRules' open season around the climate's winter, longer by the neighboring months that are cold on the area's
// mountain (ColdMonths). Own: the player's opening month to the end of the player's last month, on the Welcome Sign (SkiSeasonDates).
// SkiSeasonSystem builds one window per ski area and answers from it.
// Engine notes: EngineNotes/SkiSeasonSystem.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>What the season reads of a climate (SkiClimateCalendar.Seasons). Dates in normalized year time.</summary>
    internal sealed class SeasonClimate
    {
        public float WinterStart = SnowLineRules.CalendarWinterStart, WinterEnd = SnowLineRules.CalendarWinterEnd;   // the end may pass 1
        public float[] SummerStart = Array.Empty<float>(), SummerSpan = Array.Empty<float>();   // the seasons named "SeasonSummer"
        public float[] MonthC;         // the mean air of each calendar month at the climate's base height (12), null = not read
        public float FreezingC;
    }

    /// <summary>One area's season dates. Build it with SeasonWindowRules.Automatic or Own.</summary>
    internal struct SeasonWindow
    {
        public float Start;            // 0..1, the first day
        public float Span;             // 0 = no day of the year, 1 = the whole year
        public bool Own;               // the player's months, else automatic
        public bool Earlier;           // automatic, and it opens before SnowGunPlumeRules' open season
        public float WinterStart, WinterEnd;
    }

    internal static class SeasonWindowRules
    {
        public const int Months = 12;
        private const double Month = 1.0 / Months;

        /// <summary>The rounding room of a date compare (SnowGunPlumeRules has the same).</summary>
        private const double Eps = 1e-5;
        private const double Slack = 1e-4;

        /// <summary>A month is cold when its mean air at the area's mean trail height is this far below freezing. The air of a vanilla
        /// climate rises about 4 C over a month's mean at noon and falls 1 C per 100 m, so such a month has almost no thaw hour there and
        /// the low end of a 1,000 m drop still has a mean at or below freezing: snow that falls stays, from top to bottom.</summary>
        public const float ColdBelowFreezingC = 5f;

        /// <summary>The cold calendar months at <paramref name="elevationM"/>, bit 0 = January. None for an unknown height or climate.</summary>
        public static int ColdMonths(SeasonClimate c, float elevationM, float baseHeightM, float lapsePerM)
        {
            float above = (elevationM - baseHeightM) * lapsePerM;
            if (c?.MonthC == null || c.MonthC.Length != Months || float.IsNaN(above) || float.IsInfinity(above))
                return 0;
            int mask = 0;
            for (int m = 0; m < Months; m++)
                if (c.MonthC[m] - above <= c.FreezingC - ColdBelowFreezingC)
                    mask |= 1 << m;
            return mask;
        }

        /// <summary>The automatic window: SnowGunPlumeRules.InOpenSeason's dates (without the climate's named summer), then month by month
        /// longer at both ends while the next month is cold, also where the climate calls it summer. All year cold: the whole year,
        /// counted from today's start.</summary>
        public static SeasonWindow Automatic(SeasonClimate c, int coldMonths)
        {
            var w = new SeasonWindow { WinterStart = c.WinterStart, WinterEnd = c.WinterEnd };
            double start = TodayStart(w), end = start + Math.Min(1.0, TodaySpan(w)), winter = c.WinterStart;
            bool none = false;
            for (int i = 0; i < c.SummerStart.Length; i++)
                for (int year = -2; year <= 2; year++)
                {
                    double a = c.SummerStart[i] + year, b = a + c.SummerSpan[i];
                    if (b <= start + Eps || a >= end - Eps)
                        continue;
                    if (a <= winter + Eps && b > winter + Eps)
                        none = true;
                    else if (a > winter)
                        end = Math.Min(end, a);
                    else
                        start = Math.Max(start, b);
                }
            if (none)
                start = end = winter;
            if (!none || IsCold(coldMonths, MonthAt(winter)))
            {
                while (end - start < 1.0 - Slack && IsCold(coldMonths, MonthAt(start - 2 * Slack)))
                    start = Math.Floor((start - Slack) * Months) / Months;
                while (end - start < 1.0 - Slack && IsCold(coldMonths, MonthAt(end)))
                    end = (Math.Floor((end + Slack) * Months) + 1.0) / Months;
            }
            bool wholeYear = end - start >= 1.0 - Slack;
            if (wholeYear)
                start = TodayStart(w);
            w.Start = (float)Wrap(start);
            w.Span = wholeYear ? 1f : (float)(end - start);
            w.Earlier = !wholeYear && w.Span > 0f && start < TodayStart(w) - Slack;
            return w;
        }

        /// <summary>The player's months: from the first day of <paramref name="openMonth"/> to the last of <paramref name="closeMonth"/>
        /// (0..11). The close may lie before the opening (over the New Year); the month before it gives the whole year.</summary>
        public static SeasonWindow OwnMonths(SeasonClimate c, int openMonth, int closeMonth) => new SeasonWindow
        {
            WinterStart = c.WinterStart, WinterEnd = c.WinterEnd, Own = true, Start = (float)(openMonth * Month),
            Span = (float)(((closeMonth - openMonth + Months) % Months + 1) * Month),
        };

        public static bool ValidMonths(int openMonth, int closeMonth) => openMonth >= 0 && openMonth < Months && closeMonth >= 0 && closeMonth < Months;

        /// <summary>The date is one of the window's days.</summary>
        public static bool InDates(in SeasonWindow w, float normalizedDate) => w.Span > 0f && Wrap(normalizedDate - (double)w.Start + Eps) < w.Span;

        /// <summary>A closed trail of the area may open now. <paramref name="today"/>: SnowGunPlumeRules.InOpenSeason, which the automatic
        /// season never falls short of.</summary>
        public static bool Open(in SeasonWindow w, float normalizedDate, bool today) => InDates(w, normalizedDate) || (!w.Own && today);

        /// <summary>The player's season is over and a morning check (<paramref name="checkHour"/>) has passed since its last day, or since
        /// the player changed the dates (<paramref name="changedAt"/>, year + date; negative infinity = not this load): an open trail
        /// closes, whatever snow lies. Never in automatic.</summary>
        public static bool Over(in SeasonWindow w, int year, float normalizedDate, double changedAt, int daysPerYear, double checkHour)
        {
            if (!w.Own || w.Span >= 1f - Slack || InDates(w, normalizedDate))
                return false;
            double now = year + (double)normalizedDate, days = Math.Max(1, daysPerYear);
            double since = Math.Max(now - Wrap(normalizedDate - ((double)w.Start + w.Span) + Eps), changedAt);
            return Math.Floor(now * days - checkHour / 24.0) > Math.Floor(since * days - checkHour / 24.0);
        }

        /// <summary>One number per season of the area. It steps on the day the area's season opens, and belongs to a winter: an opening
        /// after the last day of SnowGunPlumeRules' open season counts for the coming winter. So inside that open season it is the number
        /// SnowGunPlumeRules.OpenSeasonKey gives once the area's season has opened, and for the automatic dates of a normal map it is that
        /// number on every day.</summary>
        public static int Key(in SeasonWindow w, int year, float normalizedDate)
        {
            double from = w.WinterStart - (double)(SnowGunPlumeRules.OpenMonthsBeforeWinter / Months);
            double opening = Near(w.Start - from);   // the opening, counted from today's start (0..1)
            bool coming = opening > 0.0 && opening >= TodaySpan(w) - Slack;
            if (!w.Own && !coming)
                opening = 0.0;
            return (int)Math.Floor(year + (double)normalizedDate + Eps - from - opening) + (coming ? 1 : 0);
        }

        /// <summary>The snow guns of the area may run (the temperature then decides). <paramref name="today"/>: SnowGunPlumeRules.InGunSeason.
        /// They may from one month before the area's opening, never later than <paramref name="today"/> allows it, and not after the last
        /// month of the player's own season. An automatic season that opens no earlier keeps <paramref name="today"/>.</summary>
        public static bool Guns(in SeasonWindow w, float normalizedDate, bool today)
        {
            if (!w.Own && !w.Earlier)
                return today;
            double at = PlaceInYear(w, normalizedDate + Eps), opening = Near(PlaceInYear(w, w.Start));
            bool open = InDates(w, normalizedDate);
            if (today && (!w.Own || open || at < opening))
                return true;
            double ahead = Near(w.Start - (double)normalizedDate - Eps);
            if (w.Span < 1f - Slack && !open && ahead <= Month)
                return true;
            return open && at >= opening && at < PlaceInYear(w, w.WinterStart - SnowGunPlumeRules.MonthsBeforeWinter / Months);
        }

        /// <summary>The month (1..12) a snow report counts the season from: <paramref name="todayFirst"/> (SnowReportRules.SeasonFirstMonthOf),
        /// or the area's opening month when the season opens before it.</summary>
        public static int ReportFirstMonth(in SeasonWindow w, int todayFirst)
        {
            if (w.Span <= 0f || (!w.Own && !w.Earlier))
                return todayFirst;
            return Near(PlaceInYear(w, w.Start)) < Near(PlaceInYear(w, (todayFirst - 1) * Month)) - Slack ? OpenMonth(w) + 1 : todayFirst;
        }

        /// <summary>The month (0..11) the season opens in, -1 = never.</summary>
        public static int OpenMonth(in SeasonWindow w) => w.Span > 0f ? MonthAt(w.Start) : -1;

        /// <summary>The last month (0..11) of the season, -1 = never.</summary>
        public static int CloseMonth(in SeasonWindow w) => w.Span > 0f ? MonthAt((double)w.Start + w.Span - 2 * Slack) : -1;

        private static double TodayStart(in SeasonWindow w) => w.WinterStart - (double)(SnowGunPlumeRules.OpenMonthsBeforeWinter / Months);

        private static double TodaySpan(in SeasonWindow w) =>
            (double)w.WinterEnd - w.WinterStart + (SnowGunPlumeRules.OpenMonthsBeforeWinter + SnowGunPlumeRules.OpenMonthsAfterWinter) / Months;

        /// <summary>A date's place in the ski year (0..1), which begins on the day after SnowGunPlumeRules' open season.</summary>
        private static double PlaceInYear(in SeasonWindow w, double date) => Wrap(date - TodayStart(w) - Math.Min(1.0, TodaySpan(w)));

        private static bool IsCold(int mask, int month) => (mask & (1 << month)) != 0;

        private static int MonthAt(double date) => (int)(Wrap(date + Slack) * Months) % Months;

        private static double Wrap(double v) => v - Math.Floor(v);

        /// <summary>Wrap, with a value a rounding step under a whole year read as 0.</summary>
        private static double Near(double v)
        {
            double d = Wrap(v);
            return d > 1.0 - Slack ? 0.0 : d;
        }
    }
}
