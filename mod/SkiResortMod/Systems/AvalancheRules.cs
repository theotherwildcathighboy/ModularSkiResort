// Mountain hazards: the avalanche danger of one trail and what it does to the trail, every game hour.
// Pure file (System, Unity.Mathematics, SkiDayRules, HazardRules, RunSnowRules): static, allocation-free, Burst-safe except ReplaySeason (managed arrays).
// Linked into tests/ResortBatch (AV-1..AV-12, the season replay per fixture climate).
// Only snow after the arm frame counts: old saves and new trails start at danger 0.
// Product rule: only the biggest storm of a year closes an uncovered steep trail (about 1 closed day a season).
// Frame stamps are i32 (as SkiTrailSnow.m_GroomFrame): compare with a signed difference (FrameAfter), never with < on raw values.
// Engine notes: EngineNotes/AvalancheRules.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The North American danger scale words (facts on a snow report, not how-to). The hub shows them.</summary>
    public enum DangerLevel : byte { Low = 0, Moderate = 1, Considerable = 2, High = 3, Extreme = 4 }

    /// <summary>What makes the danger. bindings.ts DANGER_CAUSE.</summary>
    public enum DangerCause : byte { None = 0, NewSnow = 1, WarmSpell = 2 }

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

        // ---- weather (cm of settled 24-hour new snow: RunSnowRules.SettledNewSnowCm, the snow report's number)
        public const double LoadFromCm = 60.0, LoadSpanCm = 200.0;   // fitted on the fixture climates: a full game day of snow settles to 215 cm
        public const double WarmShare = 0.15;
        public const int WarmFullHours = 8;
        public const float WarmAboveC = 1f;
        public const int RingHours = SkiDayRules.SnowHourSamples;       // 24
        public const int ReferenceYearHours = 288;       // one closing storm per this many hours: 12 days x 24 h
        /// <summary>The storm guard: the year's next storm after the allowed ones (StormsPerTable: 1 per ReferenceYearHours; a storm is a
        /// 24-hour new snow at least StormSeparationHours from every bigger one) is scaled to at most SecondStormCm, just under the new
        /// snow that closes a T 1.0 trail with no warm hours (CloseCm). So only the biggest storm of a year closes an uncovered steep trail
        /// (about 1 closed day a season). Two storms of the same size close neither.</summary>
        public const double SecondStormMarginCm = 0.5;
        public const int StormSeparationHours = 24;
        public const double CloseCm = LoadFromCm + CloseAt * LoadSpanCm;
        public const double SecondStormCm = CloseCm - SecondStormMarginCm;

        // ---- frequency (Options "Hazard frequency")
        public const int FrequencyMinPct = 25, FrequencyMaxPct = 200, FrequencyDefaultPct = 100;

        // ---- consequences
        public const double ControlAt = ConsiderableAt, CloseAt = 0.50, ReopenAt = 0.35;   // the patrol works at Considerable or more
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

        /// <summary>Load Wf = clamp01((new snow - LoadFromCm) / LoadSpanCm). NaN gives 0.</summary>
        public static double LoadTerm(double newCm) => newCm > LoadFromCm ? math.saturate((newCm - LoadFromCm) / LoadSpanCm) : 0.0;

        /// <summary>Warm Ww = WarmShare x clamp01(hours / 8) from LoadFromCm of new snow, else 0.</summary>
        public static double WarmTerm(int warmHours, double newCm) =>
            newCm >= LoadFromCm && warmHours > 0 ? WarmShare * math.saturate(warmHours / (double)WarmFullHours) : 0.0;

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

        /// <summary>The developer button's trail (Options > Diagnostics > Show a test avalanche): the open trail with a start zone and the highest
        /// terrain term; the first of equal ones. -1 when none is eligible. <paramref name="eligible"/>[i] = the trail is open (no closure, no
        /// debris) and has a start zone.</summary>
        public static int PickTestTrail(System.Collections.Generic.IReadOnlyList<float> terrain, System.Collections.Generic.IReadOnlyList<bool> eligible)
        {
            int best = -1;
            for (int i = 0; i < terrain.Count && i < eligible.Count; i++)
                if (eligible[i] && terrain[i] > 0f && (best < 0 || terrain[i] > terrain[best]))
                    best = i;
            return best;
        }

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

        /// <summary>The settled 24-hour new snow (cm) and the warm hours at <paramref name="startY"/> from the year's hourly climate table
        /// (hour of the year <paramref name="hourNow"/> = sample 0; older hours wrap around the year), counting only the
        /// <paramref name="armedHours"/> newest samples. An hour snows as the snow map and the snow report count it (RunSnowRules.MapAddHour).</summary>
        public static void Weather(float[] precip, float[] ambient, int hourNow, int armedHours, float startY, float baseHeightM,
                                   float lapsePerM, float freezingC, out double newCm, out int warmHours)
        {
            newCm = 0.0;
            warmHours = 0;
            if (precip == null || ambient == null || precip.Length == 0 || precip.Length != ambient.Length)
                return;
            int n = precip.Length, snowHours = 0;
            int count = math.min(armedHours, RingHours);
            for (int k = 0; k < count; k++)
            {
                int h = ((hourNow - k) % n + n) % n;
                if (RunSnowRules.MapAddHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC))
                    snowHours++;
                float air = ambient[h] - (startY - baseHeightM) * lapsePerM;
                if (air > freezingC + WarmAboveC)
                    warmHours++;
            }
            newCm = NewSnowCm(snowHours);
        }

        /// <summary>The settled new snow (cm) of <paramref name="snowHours"/> hours that snow.</summary>
        public static double NewSnowCm(int snowHours) => RunSnowRules.SettledNewSnowCm(snowHours * RunSnowRules.MapAddPerPrecipHourM);

        /// <summary>The storms a table of <paramref name="tableHours"/> may close a trail for: 1 per ReferenceYearHours (a 24-day table
        /// holds two 12-day years: a longer year must not shrink the storms), at least 1.</summary>
        public static int StormsPerTable(int tableHours) => Math.Max(1, (int)Math.Round(tableHours / (double)ReferenceYearHours));

        /// <summary>The storms of the table at <paramref name="startY"/>, biggest first: a storm is the 24-hour new snow (cm) of an hour
        /// (circular, a trailing 24 h window as the hourly pass reads it with the ring full) at least StormSeparationHours (circular) from
        /// every bigger storm. <paramref name="peak1"/> = the biggest and its hour; <paramref name="nextPeak"/> = the storm after the first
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
                int sum = 0, best = 0, bestH = -1;   // hours that snow in the window: the settled new snow rises with them
                for (int j = 0; j < w; j++)
                    sum += SnowAt(precip, ambient, n - 1 - j, startY, baseHeightM, lapsePerM, freezingC);
                for (int h = 0; h < n; h++)
                {
                    sum += SnowAt(precip, ambient, h, startY, baseHeightM, lapsePerM, freezingC) -
                           SnowAt(precip, ambient, ((h - w) % n + n) % n, startY, baseHeightM, lapsePerM, freezingC);
                    if (sum <= best)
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
                    peak1 = NewSnowCm(best);
                    peak1Hour = bestH;
                }
                if (s == k)
                    nextPeak = NewSnowCm(best);
                else if (bestH < 0)
                    return;
                else
                    chosen[s] = bestH;
            }
        }

        private static int SnowAt(float[] precip, float[] ambient, int h, float startY, float baseHeightM, float lapsePerM, float freezingC) =>
            RunSnowRules.MapAddHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC) ? 1 : 0;

        /// <summary>The storm guard's scale: <paramref name="cap"/> / <paramref name="nextPeak"/> when the next storm lies over the cap, else
        /// 1. <paramref name="cap"/> is the host's sweep lever (AV-15); the game passes SecondStormCm.</summary>
        public static double StormScale(double nextPeak, double cap = SecondStormCm) => nextPeak > cap ? cap / nextPeak : 1.0;

        /// <summary>The storm scale of one start zone as the hourly pass uses it (StormsPerTable storms allowed; 1 without
        /// <paramref name="guard"/>). The peaks (cm) are for the log lines. A few walks over the table.</summary>
        public static double StormScaleAt(float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC,
                                          out double peak1, out double peak2, bool guard = true, double cap = SecondStormCm)
        {
            StormPeaks(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, StormsPerTable(precip?.Length ?? 0), out peak1, out _, out peak2);
            return guard ? StormScale(peak2, cap) : 1.0;
        }

        /// <summary>The hourly danger: H from the settled 24-hour new snow (cm) times the storm scale (load and warm terms).</summary>
        public static double DangerOf(float terrain, double newCm, int warmHours, double stormScale, int frequencyPct)
        {
            double f = Scaled(newCm, stormScale);
            return Danger(terrain, LoadTerm(f), WarmTerm(warmHours, f), frequencyPct);
        }

        /// <summary>What makes the danger <paramref name="h"/> of <see cref="DangerOf"/>: the larger of its two terms (new snow when they are
        /// equal). None at Low: the hub names no cause for it.</summary>
        public static DangerCause CauseOf(double h, double newCm, int warmHours, double stormScale)
        {
            if (LevelOf(h) == DangerLevel.Low)
                return DangerCause.None;
            double f = Scaled(newCm, stormScale);
            return WarmTerm(warmHours, f) > LoadTerm(f) ? DangerCause.WarmSpell : DangerCause.NewSnow;
        }

        private static double Scaled(double newCm, double stormScale) => newCm * (stormScale > 0.0 && stormScale <= 1.0 ? stormScale : 1.0);

        /// <summary>Signed frame compare: <paramref name="frame"/> lies after <paramref name="now"/>.</summary>
        public static bool FrameAfter(int frame, uint now) => frame != 0 && (int)((uint)frame - now) > 0;

        /// <summary>The frame <paramref name="hours"/> after <paramref name="now"/> (never 0: 0 means "none").</summary>
        public static int FrameIn(uint now, double hours)
        {
            int f = (int)(now + (uint)math.max(0.0, math.round(hours * FramesPerHour)));
            return f == 0 ? 1 : f;
        }

        /// <summary>The clock minute of the day (0..1439) at which <paramref name="untilFrame"/> falls, given that it is
        /// <paramref name="nowMinute"/> now at frame <paramref name="now"/> (with its fraction: a whole minute made the answer move by one). -1 for no frame (0), a frame that is not after now, or a bad
        /// minute. A long closure (a debris close of up to 36 hours) names its clock time only: the day is not part of it.</summary>
        public static int MinuteOfFrame(int untilFrame, uint now, double nowMinute)
        {
            if (!(nowMinute >= 0.0) || nowMinute >= 1440.0 || !FrameAfter(untilFrame, now))
                return -1;
            long ahead = (long)(int)((uint)untilFrame - now);   // signed: FrameAfter proved it is positive
            return (int)((long)math.round(nowMinute + ahead * 60.0 / FramesPerHour) % 1440L);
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
                    // One rise closure a day, and none after a morning control (H wobbling around ControlAt as hours leave the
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

        internal static int Later(int a, int b, uint now) => !FrameAfter(a, now) ? b : !FrameAfter(b, now) ? a : (int)((uint)a - now) >= (int)((uint)b - now) ? a : b;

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
            public double MaxH, MaxNewCm, ClosedLiftHours, ControlLiftHours, StormScale;
            public double Peak1, Peak2;   // the two biggest 24-hour storms (cm of settled new snow)
            public string ClosedDayList, ControlDayList;
            public int Low, Moderate, Considerable, High, Extreme;   // days by the highest danger word of their lift hours
        }

        /// <summary>A whole year twice over (the first pass warms the ring and the hysteresis) through Step, one pass an hour, for a trail
        /// with terrain <paramref name="terrain"/> whose start zone lies at <paramref name="startY"/>, on the year's hourly table (the
        /// fixture CSVs in the host, SkiDaySystem's table in game: the "Hazard [replay]" line). Danger as the hourly pass computes it
        /// (DangerOf with the table's storm scale; 1 when <paramref name="stormGuard"/> is false). A day counts as closed
        /// when the trail is risk-closed in any lift hour (09:00-16:30) of it;
        /// Episodes = risk closures that start in the counted year. Allocates the two day lists (strings): the arm and the host only.</summary>
        public static ReplayResult ReplaySeason(float[] ambient, float[] precip, float startY, float baseHeightM, float lapsePerM,
                                                float freezingC, float terrain, int frequencyPct, bool covered,
                                                bool stormGuard = true, double stormCap = SecondStormCm)
        {
            var r = new ReplayResult();
            if (ambient == null || precip == null || precip.Length == 0 || precip.Length != ambient.Length)
            {
                r.ClosedDayList = r.ControlDayList = "-";
                return r;
            }
            int n = ambient.Length;
            int days = Math.Max(1, n / 24);
            r.StormScale = StormScaleAt(precip, ambient, startY, baseHeightM, lapsePerM, freezingC, out r.Peak1, out r.Peak2, stormGuard, stormCap);
            var s = new HazardState { DayKey = int.MinValue, ArmFrame = 0 };
            var closedDays = new bool[days];
            var controlDays = new bool[days];
            var words = new DangerLevel[days];
            double prevH = double.NaN;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int hr = 0; hr < n; hr++)
                {
                    uint now = (uint)math.round((pass * n + hr + RingHours + 1) * FramesPerHour);
                    Weather(precip, ambient, hr, RingHours, startY, baseHeightM, lapsePerM, freezingC, out double newCm, out int warm);
                    double h = DangerOf(terrain, newCm, warm, r.StormScale, frequencyPct);
                    int day = Math.Min(days - 1, hr / 24);
                    bool riskBefore = (s.Flags & FlagRiskClosed) != 0;
                    s = Step(s, h, prevH, covered, now, hr % 24, pass * days + day);
                    prevH = h;
                    if (pass == 0)
                        continue;
                    if (!riskBefore && (s.Flags & FlagRiskClosed) != 0)
                        r.Episodes++;
                    r.SnowHours += SnowAt(precip, ambient, hr, startY, baseHeightM, lapsePerM, freezingC);
                    r.MaxH = math.max(r.MaxH, h);
                    r.MaxNewCm = math.max(r.MaxNewCm, newCm);
                    if ((s.Flags & FlagControlToday) != 0 && s.DayKey == pass * days + day)
                        controlDays[day] = true;
                    // the lift hours of this hour: closed through the whole hour at the pass (Until can end inside it: count the share)
                    double hod = hr % 24;
                    if (hod + 1.0 > SkiDayRules.LiftsOpenHour && hod < SkiDayRules.CloseHour)
                    {
                        if (LevelOf(h) > words[day])
                            words[day] = LevelOf(h);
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
            foreach (DangerLevel w in words)
            {
                if (w == DangerLevel.Low) r.Low++;
                else if (w == DangerLevel.Moderate) r.Moderate++;
                else if (w == DangerLevel.Considerable) r.Considerable++;
                else if (w == DangerLevel.High) r.High++;
                else r.Extreme++;
            }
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
