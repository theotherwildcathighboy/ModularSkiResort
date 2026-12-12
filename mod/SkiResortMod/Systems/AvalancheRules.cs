// Mountain hazards: the avalanche danger of one
// trail and what it does to the trail, every game hour. Pure file: System + Unity.Mathematics + the pure SkiDayRules (the snow-hour
// rule) and HazardRules (the trail kinds, mirrored from TrailRules). Static, allocation-free, Burst-safe except ReplaySeason (managed
// arrays, the host's tuning sheet).
// Linked into tests/ResortBatch (AV-1..AV-12, the season replay per fixture climate).
//
//   Start zone  the trail's steepest TrailRules.GradeWindowM window (TrailProfile.SteepFromM..SteepToM), its mean terrain height StartY.
//   Terrain T   clamp01((grade - 0.45) / 0.30) x the kind factor (Natural and Bowl 1.0, Groomed 0.4, cat track and unknown 0).
//               Upper taper: snow sloughs off very steep faces before a slab builds. Above grade 1.19 (50 deg) the ramp
//               falls linearly to TaperFloor 0.3 at grade 1.73 (60 deg) and stays there. 37..50 deg keeps 1.0.
//   Load Wf     the 24 h fresh snow at StartY (the snow-hour rule: precipitation of the hours that snow there): clamp01((fresh - 2.0) / 4.0).
//   Warm Ww     hours of the last 24 with the air at StartY above freezing + 1 C, only with fresh >= 2.0: 0.25 x clamp01(hours / 8).
//               Tuned on the fixture climates (season replay): 0.5 with fresh >= 1.0 closed an uncovered steep
//               trail on 3 days of a 12-day year at +500 m (target: at most about 1 day a season).
//   Storm scale both terms read fresh x StormScale: 1 up to a year snowfall of 12 at the start zone, 12 / snowfall above (
//               no absolute snowfall threshold gives "about 1 day" in both the vanilla fixtures and the snowy high top). The year
//               snowfall is normalized to 288 h (ReferenceYearHours, the 12-day table the reference is fitted to), so a
//               longer climate table does not scale hazards away. The reference 12 is the only swept value that meets every AV-12 target
//               (ResortBatch AV-S11).
//               Second-storm guard: the scale is lowered further so the year's second biggest 24 h storm (at least 24 h from the
//               biggest) stays under SecondStormFresh (the fresh that closes a T 1.0 trail less SecondStormMargin, no ratio pair):
//               only the biggest storm of a year closes an uncovered steep trail. Corwen's field year and the game's measured
//               Corwen year (storms 5.2 and 5.0) closed 2 days without it.
//   Danger H    clamp01(T x clamp01(Wf + Ww) x frequency / 100). Only snow after the arm frame counts: old saves and new trails start at 0.
//
//   Covered by patrol: morning avalanche control. The first pass at or after ControlHour (05:00) of a day decides: H >= ControlAt closes
//   the trail until the first chair (09:00) + (1 + 2H) h of that day. A rise over ControlAt later that day (the previous pass under it) closes it RiseCloseHours,
//   once a day and not after a morning control.
//   Not covered: closed at H >= CloseAt until H < ReopenAt (hysteresis, often into the next day as the 24 h window slides on). A control
//   closure already decided runs to its end when the coverage goes (a coverage flicker never wipes a saved control time).
//   A trail that becomes covered while risk-closed: patrol takes over, closed RiseCloseHours, then open.
//   Experts' hold: a covered Experts-only trail (double black) opens after the rest when its area's danger word is Considerable or
//   higher. The morning decision reads the area's danger when it is above the trail's own, and the trail opens ExpertsHoldHours after
//   that control time; at High or Extreme it stays closed all day (until the night close). An area that reaches Considerable later in the
//   day closes it RiseCloseHours (the rise closure, once a day). The area's danger is the highest H of its
//   trails that can slide (the hub's word), so a groomed steep trail does not open with the cruisers on a big storm day.
// Frame stamps are i32 (as SkiTrailSnow.m_GroomFrame): compare with a signed difference (FrameAfter), never with < on raw values.

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The North American danger scale words (facts on a snow report, not how-to). The hub shows them.</summary>
    public enum DangerLevel : byte { Low = 0, Moderate = 1, Considerable = 2, High = 3, Extreme = 4 }

    /// <summary>The saved part of one trail's hazard state (SkiTrailHazard's fields the rules read and write).</summary>
    public struct HazardState
    {
        public int Flags;        // AvalancheRules.Flag*
        public int ArmFrame;     // snow before this frame never counts
        public int UntilFrame;   // control / rise closure ends here (0 = none)
        public int DayKey;       // the day of the last morning decision (SkiDayRules.DayKey), int.MinValue = none yet
        public int DebrisUntilFrame;   // the debris closure ends here (0 = none)
    }

    public static class AvalancheRules
    {
        // ---- SkiTrailHazard.m_Flags bits (saved; spare rule: a writer changes only its own bits)
        public const int FlagRiskClosed = 1 << 0;   // closed: avalanche danger (not covered)
        public const int FlagDebris = 1 << 1;       // a slide's debris lies on the runout
        public const int FlagControlToday = 1 << 2; // the morning decision of DayKey was "control"
        public const int FlagRiseToday = 1 << 3;    // a same-day rise closure fired on DayKey (one a day)
        public const int FlagSlideRolled = 1 << 4;  // the slide decision of the day in SkiTrailHazard.m_Spare is made (HazardSlideRules)
        public const int OwnMask = FlagRiskClosed | FlagControlToday | FlagRiseToday;   // the bits Step writes

        // ---- terrain
        public const float TerrainFromGrade = 0.45f, TerrainSpanGrade = 0.30f;   // 0 at 24 deg, 1 at 37 deg
        public const float TaperFromGrade = 1.1918f, TaperToGrade = 1.7321f, TaperFloor = 0.3f;   // tan 50 deg .. tan 60 deg, the floor
        public const float KindFactorNatural = 1f, KindFactorGroomed = 0.4f;     // Bowl = Natural; cat track and unknown 0

        // ---- weather
        public const double LoadFromFresh = 2.0, LoadSpanFresh = 4.0;   // powder mark (fresh 4.5) -> 0.625, powder full (6.0) -> 1.0
        public const double WarmShare = 0.25, WarmFreshMin = 2.0;
        public const int WarmFullHours = 8;
        public const float WarmAboveC = 1f;
        public const int RingHours = SkiDayRules.SnowHourSamples;       // 24
        public const double StormRefYearFresh = 12.0;   // year snowfall at the start zone above which fresh snow is scaled (StormScale)
        public const int ReferenceYearHours = 288;       // the table StormRefYearFresh is fitted to: 12 days x 24 h
        /// <summary>Second-storm guard: the year's next storm after the allowed ones (StormsPerTable: 1 per ReferenceYearHours; a storm
        /// is a 24 h fresh at least StormSeparationHours from every bigger one) is scaled to at most SecondStormFresh, just under the fresh
        /// that closes a T 1.0 trail with no warm hours (CloseFresh = LoadFromFresh + CloseAt x LoadSpanFresh = 4.0): only the biggest storm
        /// of a year closes an uncovered steep trail (the "about 1 day a season" target). Corwen's field year (two storms 2 days
        /// apart, 5.6 and 4.6 at the start zone) closed 2 days without it.
        /// The cap is the closing fresh itself (CloseFresh - SecondStormMargin), not a ratio pair. A ratio pair
        /// capped the next storm at 0.95 x CloseFresh but kept the biggest at 1.05 x CloseFresh or more, and took the larger scale of the
        /// two: the game's measured Corwen year (storms 5.2 and 5.0, fixture CorwenMeasuredClimate) took
        /// max(3.8 / 5.0, 4.2 / 5.2) = 0.808, so the next storm scaled to 4.04 and closed too (2 days). Now the next storm always stays
        /// under the closing fresh; the biggest closes when it is more than CloseFresh / SecondStormFresh (1.0025) times the next, and two
        /// storms of the same size close neither (the danger still shows: High just under the closing mark).</summary>
        public const double SecondStormMargin = 0.01;
        public const int StormSeparationHours = 24;
        public const double CloseFresh = LoadFromFresh + CloseAt * LoadSpanFresh;
        public const double SecondStormFresh = CloseFresh - SecondStormMargin;

        // ---- frequency (Options "Hazard frequency")
        public const int FrequencyMinPct = 25, FrequencyMaxPct = 200, FrequencyDefaultPct = 100;

        // ---- consequences
        public const double ControlAt = 0.30, CloseAt = 0.50, ReopenAt = 0.35;
        public const double ControlHour = 5.0;            // the morning decision (the resort day rolls at 05:00 too)
        public const double ControlOpenBaseHour = SkiDayRules.LiftsOpenHour;   // the first chair
        public const double ControlMinHours = 1.0, ControlPerDangerHours = 2.0;
        public const double RiseCloseHours = 2.0;
        public const double FramesPerHour = SkiDayRules.FramesPerHour;

        // ---- danger scale (lower bounds of Moderate .. Extreme)
        public const double ModerateAt = 0.2, ConsiderableAt = 0.4, HighAt = 0.6, ExtremeAt = 0.8;

        /// <summary>The kind factor of the terrain term: Natural and Bowl 1.0, Groomed 0.4 (packed by grooming and traffic), cat track and
        /// any other kind 0.</summary>
        public static float KindFactor(byte kind) =>
            kind == HazardRules.TrailKindNatural || kind == HazardRules.TrailKindBowl ? KindFactorNatural
            : kind == HazardRules.TrailKindGroomed ? KindFactorGroomed : 0f;

        /// <summary>Terrain T = clamp01((grade - 0.45) / 0.30) x Taper(grade) x KindFactor. NaN grade gives 0.</summary>
        public static float Terrain(float steepestGrade, byte kind)
        {
            if (!(steepestGrade > TerrainFromGrade))
                return 0f;
            return math.saturate((steepestGrade - TerrainFromGrade) / TerrainSpanGrade) * Taper(steepestGrade) * KindFactor(kind);
        }

        /// <summary>The upper slope taper. 1 up to TaperFromGrade (50 deg), then linear down to TaperFloor at TaperToGrade
        /// (60 deg), TaperFloor above (snow sloughs off before a slab builds). NaN gives 1 (Terrain already returns 0 for it).</summary>
        public static float Taper(float grade)
        {
            if (!(grade > TaperFromGrade))
                return 1f;
            float s = math.saturate((grade - TaperFromGrade) / (TaperToGrade - TaperFromGrade));
            return 1f - s * (1f - TaperFloor);
        }

        /// <summary>Load Wf = clamp01((fresh - 2.0) / 4.0). NaN gives 0.</summary>
        public static double LoadTerm(double fresh) => fresh > LoadFromFresh ? math.saturate((fresh - LoadFromFresh) / LoadSpanFresh) : 0.0;

        /// <summary>Warm Ww = 0.25 x clamp01(hours / 8) when fresh >= 2.0, else 0.</summary>
        public static double WarmTerm(int warmHours, double fresh) =>
            fresh >= WarmFreshMin && warmHours > 0 ? WarmShare * math.saturate(warmHours / (double)WarmFullHours) : 0.0;

        /// <summary>A frequency in percent clamped to the Options range.</summary>
        public static int ClampFrequency(int pct) => math.clamp(pct, FrequencyMinPct, FrequencyMaxPct);

        /// <summary>Danger H = clamp01(T x clamp01(Wf + Ww) x frequency / 100). NaN terrain, load or warm gives 0.</summary>
        public static double Danger(float terrain, double load, double warm, int frequencyPct)
        {
            if (!(terrain > 0f))
                return 0.0;   // NaN or none: saturate(NaN) would read 1
            double t = math.saturate((double)terrain);
            double w = load + warm > 0.0 ? math.saturate(load + warm) : 0.0;   // NaN reads 0, not 1
            double h = t * w * ClampFrequency(frequencyPct) / 100.0;
            return math.isfinite(h) ? math.saturate(h) : 0.0;
        }

        public static DangerLevel LevelOf(double h) =>
            !(h >= ModerateAt) ? DangerLevel.Low : h < ConsiderableAt ? DangerLevel.Moderate : h < HighAt ? DangerLevel.Considerable
            : h < ExtremeAt ? DangerLevel.High : DangerLevel.Extreme;

        /// <summary>The experts' hold (file header): an Experts-only trail opens this many hours after the control time of its area's danger.</summary>
        public const double ExpertsHoldHours = 2.0;

        /// <summary>Whether the experts' hold applies: an Experts-only trail in an area whose danger word is Considerable or higher.</summary>
        public static bool ExpertsHeld(bool expertsOnly, double areaH) => expertsOnly && LevelOf(areaH) >= DangerLevel.Considerable;

        /// <summary>The danger the morning decision reads: the trail's own, or under the experts' hold the area's when that is higher.</summary>
        public static double MorningDanger(double h, double areaH, bool expertsOnly) =>
            ExpertsHeld(expertsOnly, areaH) ? Math.Max(h, areaH) : h;

        /// <summary>The hour a trail controlled this morning opens: ControlOpenHour of the morning danger, ExpertsHoldHours later under the
        /// experts' hold, and the night close (closed all day) when the area is at High or above.</summary>
        public static double MorningOpenHour(double h, double areaH, bool expertsOnly)
        {
            if (!ExpertsHeld(expertsOnly, areaH))
                return ControlOpenHour(h);
            if (LevelOf(areaH) >= DangerLevel.High)
                return SkiDayRules.NightCloseHour;
            return ControlOpenHour(MorningDanger(h, areaH, true)) + ExpertsHoldHours;
        }

        /// <summary>The hour of the day a controlled trail opens: the first chair (09:00) + (1 + 2H) h.</summary>
        public static double ControlOpenHour(double h) => ControlOpenBaseHour + ControlMinHours + ControlPerDangerHours * math.saturate(h);

        /// <summary>Hours of the 24-hour ring that count after the arm: floor((now - arm) / FramesPerHour), clamped to [0, 24]. Sample k (k
        /// hours ago, 0 = this hour) counts when k &lt; the result: at the arm nothing counts.</summary>
        public static int ArmedHours(uint now, int armFrame)
        {
            long since = (long)(int)(now - (uint)armFrame);   // signed: an arm "in the future" (a frame wrap, a bad save) counts nothing
            if (since <= 0)
                return 0;
            return (int)math.min((long)RingHours, (long)(since / FramesPerHour));
        }

        /// <summary>The 24 h fresh snow and warm hours at <paramref name="startY"/> from the year's hourly climate table (hour of the year
        /// <paramref name="hourNow"/> = sample 0; older hours wrap around the year), counting only the <paramref name="armedHours"/> newest
        /// samples. Snow hours and fresh are SkiDayRules.IsSnowHour / FreshOfHour, bit for bit with the powder rule.</summary>
        public static void Weather(float[] precip, float[] ambient, int hourNow, int armedHours, float startY, float baseHeightM,
                                   float lapsePerM, float freezingC, out double fresh, out int warmHours)
        {
            fresh = 0.0;
            warmHours = 0;
            if (precip == null || ambient == null || precip.Length == 0 || precip.Length != ambient.Length)
                return;
            int n = precip.Length;
            int count = math.min(armedHours, RingHours);
            for (int k = 0; k < count; k++)
            {
                int h = ((hourNow - k) % n + n) % n;
                bool snow = SkiDayRules.IsSnowHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC);
                fresh += SkiDayRules.FreshOfHour(precip[h], snow);
                float air = ambient[h] - (startY - baseHeightM) * lapsePerM;
                if (air > freezingC + WarmAboveC)
                    warmHours++;
            }
        }

        /// <summary>The year's snowfall at <paramref name="startY"/>: precipitation summed over every snow-hour of the table (IsSnowHour /
        /// FreshOfHour, the whole year, no arm). The climate's snow-hours weighted by how hard it snows: the StormScale input.</summary>
        public static double YearFresh(float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC)
        {
            if (precip == null || ambient == null || precip.Length != ambient.Length)
                return 0.0;
            double sum = 0.0;
            for (int h = 0; h < precip.Length; h++)
                sum += SkiDayRules.FreshOfHour(precip[h], SkiDayRules.IsSnowHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC));
            return sum;
        }

        /// <summary>The fresh-snow scale of a snowy climate: StormRefYearFresh / yearFresh when the start zone's year snowfall
        /// is above the reference, else 1. A climate up to the reference (the vanilla fixtures: Continental 11.5 at +1500 m, Polar 11.4) keeps
        /// the absolute rule bit for bit; a snowier one (a high top, 20.7) needs proportionally more fresh snow for the same danger,
        /// so its biggest storm, not every storm, closes a steep trail. NaN or not above 0 gives 1.</summary>
        public static double StormScale(double yearFresh) => StormScale(yearFresh, StormRefYearFresh);

        /// <summary>StormScale against another reference (the host's lever sweep).</summary>
        public static double StormScale(double yearFresh, double refYearFresh) =>
            yearFresh > refYearFresh && refYearFresh > 0.0 ? refYearFresh / yearFresh : 1.0;

        /// <summary>The year snowfall per reference year: YearFresh sums the whole table, which is 24 x daysPerYear hours;
        /// the reference 12 is fitted to 288 hours (12 days). A longer year (a mod, the developer menu) must not scale hazards away.
        /// <paramref name="tableHours"/> not above 0 returns the sum as is.</summary>
        public static double PerReferenceYear(double yearFresh, int tableHours) =>
            tableHours > 0 ? yearFresh * ReferenceYearHours / tableHours : yearFresh;

        /// <summary>The storm scale of a table of <paramref name="tableHours"/> hours: StormScale of PerReferenceYear (N2).</summary>
        public static double StormScaleOf(double yearFresh, int tableHours, double refYearFresh = StormRefYearFresh) =>
            StormScale(PerReferenceYear(yearFresh, tableHours), refYearFresh);

        /// <summary>The storms a table of <paramref name="tableHours"/> may close a trail for: 1 per ReferenceYearHours (a 24-day table
        /// holds two 12-day years: a longer year must not shrink the storms), at least 1.</summary>
        public static int StormsPerTable(int tableHours) => Math.Max(1, (int)Math.Round(tableHours / (double)ReferenceYearHours));

        /// <summary>The storms of the table at <paramref name="startY"/>, biggest first: a storm is the 24 h fresh of an hour (circular,
        /// a trailing 24 h window as the hourly pass reads it with the ring full) at least StormSeparationHours (circular) from every bigger
        /// storm. <paramref name="peak1"/> = the biggest and its hour; <paramref name="nextPeak"/> = the storm after the first
        /// <paramref name="allowed"/> (0 when there is none). One sliding pass per storm (allowed + 1 passes); allocates one small array.</summary>
        public static void StormPeaks(float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC,
                                      int allowed, out double peak1, out int peak1Hour, out double nextPeak)
        {
            peak1 = nextPeak = 0.0;
            peak1Hour = -1;
            if (precip == null || ambient == null || precip.Length == 0 || precip.Length != ambient.Length)
                return;
            int n = precip.Length, w = Math.Min(RingHours, n), k = Math.Max(1, allowed);
            var chosen = new int[k];
            for (int s = 0; s <= k; s++)
            {
                double sum = 0.0, best = 0.0;
                int bestH = -1;
                for (int j = 0; j < w; j++)
                    sum += FreshAt(precip, ambient, n - 1 - j, startY, baseHeightM, lapsePerM, freezingC);
                for (int h = 0; h < n; h++)
                {
                    sum += FreshAt(precip, ambient, h, startY, baseHeightM, lapsePerM, freezingC) -
                           FreshAt(precip, ambient, ((h - w) % n + n) % n, startY, baseHeightM, lapsePerM, freezingC);
                    if (!(sum > best + 1e-9))
                        continue;
                    bool far = true;
                    for (int c = 0; c < s && far; c++)
                    {
                        int d = Math.Abs(h - chosen[c]);
                        far = Math.Min(d, n - d) >= StormSeparationHours;
                    }
                    if (!far)
                        continue;
                    best = sum;
                    bestH = h;
                }
                if (s == 0)
                {
                    peak1 = best;
                    peak1Hour = bestH;
                }
                if (s == k)
                    nextPeak = best;
                else if (bestH < 0)
                    return;
                else
                    chosen[s] = bestH;
            }
        }

        /// <summary>The 288 h form (one storm allowed): the biggest storm and the next one at least StormSeparationHours away.</summary>
        public static void StormPeaks(float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC,
                                      out double peak1, out int peak1Hour, out double peak2) =>
            StormPeaks(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, 1, out peak1, out peak1Hour, out peak2);

        private static double FreshAt(float[] precip, float[] ambient, int h, float startY, float baseHeightM, float lapsePerM, float freezingC) =>
            SkiDayRules.FreshOfHour(precip[h], SkiDayRules.IsSnowHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC));

        /// <summary>The second-storm guard on a storm scale : min(<paramref name="scale"/>, <paramref name="cap"/> / next),
        /// so the next storm scaled stays at or under the cap (SecondStormFresh, just under the closing fresh). A next storm already at or
        /// under the cap leaves the scale unchanged. <paramref name="peak1"/> is for the log lines and the host; it no longer floors the
        /// scale (a ratio pair let two near-equal storms both close). <paramref name="cap"/> is the host's sweep
        /// lever (AV-15); the game passes SecondStormFresh.</summary>
        public static double GuardSecondStorm(double scale, double peak1, double nextPeak, double cap = SecondStormFresh) =>
            nextPeak > 0.0 && nextPeak * scale > cap ? Math.Min(scale, cap / nextPeak) : scale;

        /// <summary>The storm scale of one start zone as the hourly pass uses it: the year scale (StormScaleOf of YearFresh),
        /// then the second-storm guard unless <paramref name="guard"/> is false (StormsPerTable storms allowed).
        /// <paramref name="yearFresh"/>, <paramref name="yearScale"/> and the peaks are for the log lines. A few walks over the table.</summary>
        public static double StormScaleAt(float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC,
                                          out double yearFresh, out double yearScale, out double peak1, out double peak2,
                                          double refYearFresh = StormRefYearFresh, bool guard = true, double cap = SecondStormFresh)
        {
            yearFresh = YearFresh(precip, ambient, startY, baseHeightM, lapsePerM, freezingC);
            yearScale = StormScaleOf(yearFresh, precip?.Length ?? 0, refYearFresh);
            StormPeaks(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, StormsPerTable(precip?.Length ?? 0), out peak1, out _, out peak2);
            return guard ? GuardSecondStorm(yearScale, peak1, peak2, cap) : yearScale;
        }

        /// <summary>The hourly danger: H from the 24 h fresh scaled by StormScale (load and warm terms read the scaled fresh).</summary>
        public static double DangerOf(float terrain, double fresh, int warmHours, double stormScale, int frequencyPct)
        {
            double f = fresh * (stormScale > 0.0 && stormScale <= 1.0 ? stormScale : 1.0);
            return Danger(terrain, LoadTerm(f), WarmTerm(warmHours, f), frequencyPct);
        }

        /// <summary>Signed frame compare: <paramref name="frame"/> lies after <paramref name="now"/>.</summary>
        public static bool FrameAfter(int frame, uint now) => frame != 0 && (int)((uint)frame - now) > 0;

        /// <summary>The frame <paramref name="hours"/> after <paramref name="now"/> (never 0: 0 means "none").</summary>
        public static int FrameIn(uint now, double hours)
        {
            int f = (int)(now + (uint)math.max(0.0, math.round(hours * FramesPerHour)));
            return f == 0 ? 1 : f;
        }

        /// <summary>The clock minute of the day (0..1439) at which <paramref name="untilFrame"/> falls, given that it is
        /// <paramref name="nowMinute"/> now at frame <paramref name="now"/>. -1 for no frame (0), a frame that is not after now, or a bad
        /// minute. A long closure (a debris close of up to 36 hours) names its clock time only: the day is not part of it.</summary>
        public static int MinuteOfFrame(int untilFrame, uint now, int nowMinute)
        {
            if (nowMinute < 0 || nowMinute >= 1440 || !FrameAfter(untilFrame, now))
                return -1;
            long ahead = (long)(int)((uint)untilFrame - now);   // signed: FrameAfter proved it is positive
            long minutes = (long)math.round(ahead * 60.0 / FramesPerHour);
            return (int)((nowMinute + minutes) % 1440L);
        }

        /// <summary>One hourly (or on-demand) pass over one trail. <paramref name="h"/> = this pass's danger, <paramref name="prevH"/> =
        /// the last pass's (this load; NaN at the first pass: no rise). <paramref name="hourOfDay"/> 0..24, <paramref name="dayKey"/> the
        /// calendar day (SkiDayRules.DayKey). Writes only OwnMask bits, UntilFrame and DayKey. <paramref name="areaH"/> = the area's danger
        /// this pass and <paramref name="expertsOnly"/> = an Experts-only trail (the experts' hold, file header); NaN / false: none.</summary>
        public static HazardState Step(HazardState s, double h, double prevH, bool covered, uint now, double hourOfDay, int dayKey,
                                       double areaH = double.NaN, bool expertsOnly = false)
        {
            bool risk = (s.Flags & FlagRiskClosed) != 0;
            if (!covered)
            {
                // A control closure already decided runs to its end: a coverage flicker (a load before the patrol lists
                // exist, a patrol building removed mid-morning) never opens a controlled trail early or wipes a saved control time.
                if (risk && !(h >= ReopenAt))
                    risk = false;
                else if (!risk && h >= CloseAt)
                    risk = true;
            }
            else
            {
                if (risk)
                {
                    risk = false;   // the patrol takes over a risk-closed trail: controlled now, open after RiseCloseHours
                    s.UntilFrame = Later(s.UntilFrame, FrameIn(now, RiseCloseHours), now);
                }
                if (hourOfDay >= ControlHour && s.DayKey != dayKey)
                {
                    s.DayKey = dayKey;
                    bool control = MorningDanger(h, areaH, expertsOnly) >= ControlAt;
                    s.Flags = control ? s.Flags | FlagControlToday : s.Flags & ~FlagControlToday;
                    s.Flags &= ~FlagRiseToday;
                    if (control)
                    {
                        double toOpen = MorningOpenHour(h, areaH, expertsOnly) - hourOfDay;
                        if (toOpen > 0.0)
                            s.UntilFrame = Later(s.UntilFrame, FrameIn(now, toOpen), now);
                    }
                }
                else if (hourOfDay >= ControlHour && s.DayKey == dayKey && (s.Flags & (FlagControlToday | FlagRiseToday)) == 0 &&
                         prevH < ControlAt && MorningDanger(h, areaH, expertsOnly) >= ControlAt)
                {
                    // One rise closure a day, and none after a morning control (H wobbling around 0.30 as hours leave the
                    // 24 h window gave a 2 h closure per upward crossing). An Experts-only trail closes the same way when its area
                    // reaches Considerable during the day (the experts' hold: control first)
                    s.Flags |= FlagRiseToday;
                    s.UntilFrame = Later(s.UntilFrame, FrameIn(now, RiseCloseHours), now);
                }
            }
            s.Flags = risk ? s.Flags | FlagRiskClosed : s.Flags & ~FlagRiskClosed;
            if (s.UntilFrame != 0 && !FrameAfter(s.UntilFrame, now))
                s.UntilFrame = 0;
            return s;
        }

        private static int Later(int a, int b, uint now) => !FrameAfter(a, now) ? b : !FrameAfter(b, now) ? a : (int)((uint)a - now) >= (int)((uint)b - now) ? a : b;

        /// <summary>The reason the trail takes no skiers now, None when it does (as far as hazards go).</summary>
        public static HazardReason ReasonOf(in HazardState s, uint now)
        {
            if ((s.Flags & FlagDebris) != 0 && FrameAfter(s.DebrisUntilFrame, now))
                return HazardReason.Debris;
            if ((s.Flags & FlagRiskClosed) != 0)
                return HazardReason.Danger;
            if (FrameAfter(s.UntilFrame, now))
                return HazardReason.Control;
            return HazardReason.None;
        }

        // ------------------------------------------------------------------------------------------------ the season replay

        public struct ReplayResult
        {
            public int ClosedDays, ControlDays, SnowHours, Episodes;
            public double MaxH, MaxFresh, ClosedLiftHours, ControlLiftHours, YearFresh, StormScale;   // YearFresh: the table's raw sum
            public double YearScale, Peak1, Peak2;   // the scale before the second-storm guard, the two biggest 24 h storms
            public string ClosedDayList, ControlDayList;
        }

        /// <summary>A whole year twice over (the first pass warms the ring and the hysteresis) through Step, one pass an hour, for a trail
        /// with terrain <paramref name="terrain"/> whose start zone lies at <paramref name="startY"/>, on the year's hourly table (the
        /// fixture CSVs in the host, SkiDaySystem's table in game: the "Hazard [replay]" line). Danger as the hourly pass computes it
        /// (DangerOf with the table's StormScale; after the second-storm guard unless <paramref name="secondStormGuard"/> is false). A day counts as closed
        /// when the trail is risk-closed in any lift hour (09:00-16:30) of it;
        /// Episodes = risk closures that start in the counted year. Allocates the two day lists (strings): the arm and the host only.</summary>
        public static ReplayResult ReplaySeason(float[] ambient, float[] precip, float startY, float baseHeightM, float lapsePerM,
                                                float freezingC, float terrain, int frequencyPct, bool covered,
                                                double refYearFresh = StormRefYearFresh, bool secondStormGuard = true,
                                                double secondStormCap = SecondStormFresh)
        {
            var r = new ReplayResult();
            if (ambient == null || precip == null || precip.Length == 0 || precip.Length != ambient.Length)
            {
                r.ClosedDayList = r.ControlDayList = "-";
                return r;
            }
            int n = ambient.Length;
            int days = Math.Max(1, n / 24);
            r.StormScale = StormScaleAt(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, out r.YearFresh, out r.YearScale, out r.Peak1,
                                        out r.Peak2, refYearFresh, secondStormGuard, secondStormCap);
            var s = new HazardState { DayKey = int.MinValue, ArmFrame = 0 };
            var closedDays = new bool[days];
            var controlDays = new bool[days];
            double prevH = double.NaN;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int hr = 0; hr < n; hr++)
                {
                    uint now = (uint)math.round((pass * n + hr + RingHours + 1) * FramesPerHour);
                    Weather(precip, ambient, hr, RingHours, startY, baseHeightM, lapsePerM, freezingC, out double fresh, out int warm);
                    double h = DangerOf(terrain, fresh, warm, r.StormScale, frequencyPct);
                    int day = Math.Min(days - 1, hr / 24);
                    bool riskBefore = (s.Flags & FlagRiskClosed) != 0;
                    s = Step(s, h, prevH, covered, now, hr % 24, pass * days + day);
                    prevH = h;
                    if (pass == 0)
                        continue;
                    if (!riskBefore && (s.Flags & FlagRiskClosed) != 0)
                        r.Episodes++;
                    if (SkiDayRules.IsSnowHour(precip[hr], ambient[hr], startY, baseHeightM, lapsePerM, freezingC))
                        r.SnowHours++;
                    r.MaxH = math.max(r.MaxH, h);
                    r.MaxFresh = math.max(r.MaxFresh, fresh);
                    if ((s.Flags & FlagControlToday) != 0 && s.DayKey == pass * days + day)
                        controlDays[day] = true;
                    // the lift hours of this hour: closed through the whole hour at the pass (Until can end inside it: count the share)
                    double hod = hr % 24;
                    if (hod + 1.0 > SkiDayRules.LiftsOpenHour && hod < SkiDayRules.CloseHour)
                    {
                        double from = math.max(hod, SkiDayRules.LiftsOpenHour), to = math.min(hod + 1.0, SkiDayRules.CloseHour);
                        if ((s.Flags & FlagRiskClosed) != 0)
                        {
                            r.ClosedLiftHours += to - from;
                            closedDays[day] = true;
                        }
                        else if (FrameAfter(s.UntilFrame, now))
                        {
                            r.ControlLiftHours += math.clamp(((int)((uint)s.UntilFrame - now)) / FramesPerHour + hod - from, 0.0, to - from);
                        }
                    }
                }
            }
            r.ClosedDayList = DayList(closedDays, out r.ClosedDays);
            r.ControlDayList = DayList(controlDays, out r.ControlDays);
            return r;
        }

        private static string DayList(bool[] days, out int count)
        {
            count = 0;
            string s = "";
            for (int i = 0; i < days.Length; i++)
            {
                if (!days[i])
                    continue;
                count++;
                s += (s.Length > 0 ? " " : "") + i;
            }
            return s.Length > 0 ? s : "-";
        }
    }
}
