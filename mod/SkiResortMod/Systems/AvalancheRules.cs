// Mountain hazards (1.1 T354a, docs/research/1.1/T354-DESIGN.md sections 2.1-2.2, owner calls DECISIONS 807): the avalanche danger of one
// trail and what it does to the trail, every game hour. Pure file: System + Unity.Mathematics + the pure SkiDayRules (the T134 snow-hour
// rule) and HazardRules (the trail kinds, mirrored from TrailRules). Static, allocation-free, Burst-safe except ReplaySeason (managed
// arrays, the host's tuning sheet).
// Linked into tests/ResortBatch (AV-1..AV-12, the season replay per fixture climate).
//
//   Start zone  the trail's steepest TrailRules.GradeWindowM window (TrailProfile.SteepFromM..SteepToM), its mean terrain height StartY.
//   Terrain T   clamp01((grade - 0.45) / 0.30) x the kind factor (Natural and Bowl 1.0, Groomed 0.4, cat track and unknown 0).
//   Load Wf     the 24 h fresh snow at StartY (the T134 rule: precipitation of the hours that snow there): clamp01((fresh - 2.0) / 4.0).
//   Warm Ww     hours of the last 24 with the air at StartY above freezing + 1 C, only with fresh >= 2.0: 0.25 x clamp01(hours / 8).
//               Tuned on the fixture climates (T354A-REPORT season replay): the design's 0.5 with fresh >= 1.0 closed an uncovered steep
//               trail on 3 days of a 12-day year at +500 m (owner target: at most about 1 day a season).
//   Danger H    clamp01(T x clamp01(Wf + Ww) x frequency / 100). Only snow after the arm frame counts: old saves and new trails start at 0.
//
//   Covered by patrol: morning avalanche control. The first pass at or after ControlHour (05:00) of a day decides: H >= ControlAt closes
//   the trail until 08:00 + (1 + 2H) h of that day. A rise over ControlAt later that day (the previous pass under it) closes it RiseCloseHours.
//   Not covered: closed at H >= CloseAt until H < ReopenAt (hysteresis, often into the next day as the 24 h window slides on).
//   A trail that becomes covered while risk-closed: patrol takes over, closed RiseCloseHours, then open.
// Frame stamps are i32 (as SkiTrailSnow.m_GroomFrame): compare with a signed difference (FrameAfter), never with < on raw values.

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The North American danger scale words (facts on a snow report, not how-to). T354c shows them.</summary>
    public enum DangerLevel : byte { Low = 0, Moderate = 1, Considerable = 2, High = 3, Extreme = 4 }

    /// <summary>The saved part of one trail's hazard state (SkiTrailHazard's fields the rules read and write).</summary>
    public struct HazardState
    {
        public int Flags;        // AvalancheRules.Flag*
        public int ArmFrame;     // snow before this frame never counts
        public int UntilFrame;   // control / rise closure ends here (0 = none)
        public int DayKey;       // the day of the last morning decision (SkiDayRules.DayKey), int.MinValue = none yet
        public int DebrisUntilFrame;   // T354b
    }

    public static class AvalancheRules
    {
        // ---- SkiTrailHazard.m_Flags bits (saved; spare rule: a writer changes only its own bits)
        public const int FlagRiskClosed = 1 << 0;   // closed: avalanche danger (not covered)
        public const int FlagDebris = 1 << 1;       // T354b: a slide's debris lies on the runout
        public const int FlagControlToday = 1 << 2; // the morning decision of DayKey was "control"
        public const int OwnMask = FlagRiskClosed | FlagControlToday;   // the bits T354a's Step writes

        // ---- terrain
        public const float TerrainFromGrade = 0.45f, TerrainSpanGrade = 0.30f;   // 0 at 24 deg, 1 at 37 deg
        public const float KindFactorNatural = 1f, KindFactorGroomed = 0.4f;     // Bowl = Natural; cat track and unknown 0

        // ---- weather
        public const double LoadFromFresh = 2.0, LoadSpanFresh = 4.0;   // powder mark (fresh 4.5) -> 0.625, powder full (6.0) -> 1.0
        public const double WarmShare = 0.25, WarmFreshMin = 2.0;
        public const int WarmFullHours = 8;
        public const float WarmAboveC = 1f;
        public const int RingHours = SkiDayRules.SnowHourSamples;       // 24

        // ---- frequency (Options "Hazard frequency")
        public const int FrequencyMinPct = 25, FrequencyMaxPct = 200, FrequencyDefaultPct = 100;

        // ---- consequences
        public const double ControlAt = 0.30, CloseAt = 0.50, ReopenAt = 0.35;
        public const double ControlHour = 5.0;            // the morning decision (the resort day rolls at 05:00 too)
        public const double ControlOpenBaseHour = 8.0;    // SkiDayRules.LiftsOpenHour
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

        /// <summary>Terrain T = clamp01((grade - 0.45) / 0.30) x KindFactor. NaN grade gives 0.</summary>
        public static float Terrain(float steepestGrade, byte kind)
        {
            if (!(steepestGrade > TerrainFromGrade))
                return 0f;
            return math.saturate((steepestGrade - TerrainFromGrade) / TerrainSpanGrade) * KindFactor(kind);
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

        /// <summary>The hour of the day a controlled trail opens: 08:00 + (1 + 2H) h.</summary>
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

        /// <summary>Signed frame compare: <paramref name="frame"/> lies after <paramref name="now"/>.</summary>
        public static bool FrameAfter(int frame, uint now) => frame != 0 && (int)((uint)frame - now) > 0;

        /// <summary>The frame <paramref name="hours"/> after <paramref name="now"/> (never 0: 0 means "none").</summary>
        public static int FrameIn(uint now, double hours)
        {
            int f = (int)(now + (uint)math.max(0.0, math.round(hours * FramesPerHour)));
            return f == 0 ? 1 : f;
        }

        /// <summary>One hourly (or on-demand) pass over one trail. <paramref name="h"/> = this pass's danger, <paramref name="prevH"/> =
        /// the last pass's (this load; NaN at the first pass: no rise). <paramref name="hourOfDay"/> 0..24, <paramref name="dayKey"/> the
        /// calendar day (SkiDayRules.DayKey). Writes only OwnMask bits, UntilFrame and DayKey.</summary>
        public static HazardState Step(HazardState s, double h, double prevH, bool covered, uint now, double hourOfDay, int dayKey)
        {
            bool risk = (s.Flags & FlagRiskClosed) != 0;
            if (!covered)
            {
                s.UntilFrame = 0;   // control is the patrol's: it ends with the coverage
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
                    bool control = h >= ControlAt;
                    s.Flags = control ? s.Flags | FlagControlToday : s.Flags & ~FlagControlToday;
                    if (control)
                    {
                        double toOpen = ControlOpenHour(h) - hourOfDay;
                        if (toOpen > 0.0)
                            s.UntilFrame = Later(s.UntilFrame, FrameIn(now, toOpen), now);
                    }
                }
                else if (hourOfDay >= ControlHour && s.DayKey == dayKey && prevH < ControlAt && h >= ControlAt)
                {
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

        // ------------------------------------------------------------------------------------------------ the tuning sheet (host only)

        public struct ReplayResult
        {
            public int ClosedDays, ControlDays, SnowHours;
            public double MaxH, MaxFresh, ClosedLiftHours;
            public string ClosedDayList, ControlDayList;
        }

        /// <summary>A whole year twice over (the first pass warms the ring and the hysteresis) through Step, one pass an hour, at
        /// <paramref name="aboveBaseM"/> over the climate's base height (lapse 0.01 C/m, freezing 0 C: the vanilla values). A day counts as
        /// closed when the trail is closed in any lift hour (08:00-16:30) of it. Host tuning sheet only (allocates strings).</summary>
        public static ReplayResult ReplaySeason(float[] tempC, float[] precip, float aboveBaseM, float terrain, int frequencyPct, bool covered)
        {
            var r = new ReplayResult();
            int n = tempC.Length;
            int days = n / 24;
            var s = new HazardState { DayKey = int.MinValue, ArmFrame = 0 };
            var closedDays = new bool[days];
            var controlDays = new bool[days];
            double prevH = double.NaN;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int hr = 0; hr < n; hr++)
                {
                    uint now = (uint)math.round((pass * n + hr + RingHours + 1) * FramesPerHour);
                    Weather(precip, tempC, hr, RingHours, aboveBaseM, 0f, 0.01f, 0f, out double fresh, out int warm);
                    double h = Danger(terrain, LoadTerm(fresh), WarmTerm(warm, fresh), frequencyPct);
                    int day = hr / 24;
                    s = Step(s, h, prevH, covered, now, hr % 24, pass * days + day);
                    prevH = h;
                    if (pass == 0)
                        continue;
                    if (SkiDayRules.IsSnowHour(precip[hr], tempC[hr], aboveBaseM, 0f, 0.01f, 0f))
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
                        double closedHours;
                        if ((s.Flags & FlagRiskClosed) != 0)
                            closedHours = to - from;
                        else if (FrameAfter(s.UntilFrame, now))
                            closedHours = math.clamp(((int)((uint)s.UntilFrame - now)) / FramesPerHour + hod - from, 0.0, to - from);
                        else
                            closedHours = 0.0;
                        if (closedHours > 0.0)
                        {
                            r.ClosedLiftHours += closedHours;
                            if ((s.Flags & FlagRiskClosed) != 0)
                                closedDays[day] = true;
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
