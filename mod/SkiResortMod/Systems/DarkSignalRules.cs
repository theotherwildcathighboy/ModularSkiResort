// Pure rules of the shared "dark" signal: the light hysteresis on the game's sun brightness (LightingSystem.dayLightBrightness, 0..1),
// the clock fallback when the brightness cannot say dark (the day/night visual cycle is off), the gate and required flags of our own
// Night-gated light effects, and the lift hours of an area (LiftSession: the floods' session and the groomers' park window).
// SkiDarkSignalSystem, SkiGroomerSystem and SkiDaySystem.AnyLiftSession call it. Linked into tests/ResortBatch (DarkSignalTests).
// `System` + `Unity.Mathematics`, plus the pure sibling SkiDayRules.cs.
// Engine notes: EngineNotes/SkiDarkSignalSystem.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Where the signal comes from. None = not known yet (a load is still warming up).</summary>
    public enum DarkSource : byte { None = 0, Light = 1, Clock = 2 }

    /// <summary>What our own light effects follow. Vanilla = the prefab's own conditions (the game's fixed 18:00-06:00 Night flag).
    /// On = lit now. Off = dark now.</summary>
    public enum LightGate : byte { Vanilla = 0, On = 1, Off = 2 }

    public static class DarkSignalRules
    {
        /// <summary>Dark from below this brightness. Vanilla street lights switch on below a per-light random 0.20-0.30
        /// (StreetLightSystem.cs:89, :109, :368). From 0.20 ours are on once the last road light is on.</summary>
        public const float DarkBelow = 0.20f;
        /// <summary>Light again from this brightness. The band between is the hysteresis: a brightness that hovers does not flicker.</summary>
        public const float LightFrom = 0.30f;
        /// <summary>The clock fallback: dark from 17:00 to 07:00.</summary>
        public const float ClockDarkFromHour = 17f;
        public const float ClockDarkToHour = 7f;

        /// <summary>EffectConditionFlags.Night and .Occurring (Game.Prefabs/EffectConditionFlags.cs; the game-surface lock pins the enum).
        /// Occurring is true only on a weather event entity (EffectControlData.cs:425-430), so a required Occurring keeps our light off.</summary>
        public const int NightFlag = 0x2000;
        public const int OccurringFlag = 0x1000;
        /// <summary>EffectConditionFlags.Disaster: true while the owner's EarlyDisasterWarningDuration.m_EndFrame is ahead of the sim frame
        /// (EffectControlData.cs:419-424). On our snow guns that is the run-gun lease (SkiSnowGunPlumeSystem, SnowGunPlumeRules.LeaseOn).</summary>
        public const int DisasterFlag = 0x800;

        /// <summary>One step of the light hysteresis. Not finite gives the last value.</summary>
        public static bool StepLight(bool wasDark, float brightness)
        {
            if (!math.isfinite(brightness))
                return wasDark;
            if (wasDark)
                return brightness < LightFrom;
            return brightness < DarkBelow;
        }

        /// <summary>The first look of a load: no history, so the midpoint of the band decides.</summary>
        public static bool FirstLight(float brightness)
        {
            return math.isfinite(brightness) && brightness < 0.5f * (DarkBelow + LightFrom);
        }

        /// <summary>The clock fallback on the game's normalized time of day (0..1, TimeSystem.normalizedTime). NaN gives false.</summary>
        public static bool ClockDark(float normalizedTime)
        {
            if (!math.isfinite(normalizedTime))
                return false;
            float hour = (normalizedTime - math.floor(normalizedTime)) * 24f;
            return hour >= ClockDarkFromHour || hour < ClockDarkToHour;
        }

        /// <summary>The brightness signal is used while the day/night visual cycle is on. With it off, the game pins the sun at 14:30
        /// (PlanetarySystem.cs:422-429), so the brightness never says dark and the clock decides.</summary>
        public static DarkSource SourceFor(bool dayNightVisual, bool haveLighting)
        {
            return dayNightVisual && haveLighting ? DarkSource.Light : DarkSource.Clock;
        }

        /// <summary>The gate for our lights. Only the brightness moves them off the vanilla flag: with the clock fallback the game's own
        /// Night flag is closer to what the player sees than ours.</summary>
        public static LightGate GateFor(DarkSource source, bool dark)
        {
            if (source != DarkSource.Light)
                return LightGate.Vanilla;
            return dark ? LightGate.On : LightGate.Off;
        }

        /// <summary>The required flags an effect prefab gets for a gate. Only effects whose own conditions require Night are steered;
        /// any other bit of the original stays. On drops Night (lit). Off drops Night and requires Occurring (never true on our props).</summary>
        public static int RequiredFor(LightGate gate, int originalRequired)
        {
            if (gate == LightGate.Vanilla || (originalRequired & NightFlag) == 0)
                return originalRequired;
            int withoutNight = originalRequired & ~NightFlag;
            return gate == LightGate.On ? withoutNight : withoutNight | OccurringFlag;
        }

        /// <summary>The snow gun beacon's required flags (SkiSnowGunBeaconSource, the amber lamp on a tower gun's cabinet): the gate's
        /// (RequiredFor) plus Disaster while <paramref name="leased"/> (a Game load), so the lamp shines only in the dark AND while that gun's
        /// run makes snow; never on an idle gun in the off season. Not leased: the prefab's own gate alone.</summary>
        public static int BeaconRequiredFor(LightGate gate, int originalRequired, bool leased)
        {
            int required = RequiredFor(gate, originalRequired);
            return leased ? required | DisasterFlag : required;
        }

        /// <summary>The floodlights (SkiPisteFloodSource: the trail masts and the stations' load and unload floods) stay on past the
        /// close for this long, so the last skiers and the sweep get down in light (game hours).</summary>
        public const double FloodGraceHours = 0.5;

        /// <summary>An area is in its lift hours at <paramref name="hour"/>: not off-season (OffSeasonStaffSystem.IsOffSeason: November
        /// before the snow, summer) and from <paramref name="leadHours"/> before the opening (SkiDayRules.LiftsOpenHour) to
        /// <paramref name="lagHours"/> after its closing (SkiDayRules.CloseHourOf: 22:00 with its night run open, else <paramref name="dayClose"/>, the sunset). NaN reads
        /// no session.</summary>
        public static bool LiftSession(bool nightRunOpen, bool offSeason, double hour, double leadHours, double lagHours,
                                       double dayClose = SkiDayRules.CloseHour) =>
            !offSeason && hour >= SkiDayRules.LiftsOpenHour - leadHours && hour < SkiDayRules.CloseHourOf(nightRunOpen, dayClose) + lagHours;

        /// <summary>The night-run input of LiftSession for one area: its last pass once that pass ran on a known, released score
        /// (SkiDaySystem.TryNightRunKnown). Before that (after a load the score is held while the snow settles, about a game minute) the
        /// caller's <paramref name="whenUnknown"/>: the groomers assume a night session (they never drive onto a lit trail that is open),
        /// the floods assume one in the trails' open season (a night session loaded at 20:45 is lit from the first frame).</summary>
        public static bool SessionNightRun(bool nightKnown, bool nightRunOpen, bool whenUnknown) => nightKnown ? nightRunOpen : whenUnknown;

        /// <summary>The lift hours before the areas are read after a load (SkiDaySystem.AreasRead: no ski-day pass applied yet, so no area
        /// has a pass). One area is assumed: in season (an area's off-season is also unknown before its first poll) with its night run
        /// unknown, so <paramref name="whenUnknown"/> decides as in SessionNightRun. A 20:45 load keeps the groomers parked and the floods'
        /// session from the first frame instead of reading "no area in its lift hours" until the first pass.</summary>
        public static bool SessionBeforeAreasRead(bool whenUnknown, double hour, double leadHours, double lagHours,
                                                  double dayClose = SkiDayRules.CloseHour) =>
            LiftSession(SessionNightRun(false, false, whenUnknown), false, hour, leadHours, lagHours, dayClose);

        /// <summary>One area's lift hours: LiftSession once a pass read it (<paramref name="areaRead"/>), else SessionBeforeAreasRead. A Welcome
        /// Sign placed in the evening keeps its groomers parked until its first pass.</summary>
        public static bool AreaSession(bool areaRead, bool nightKnown, bool nightRunOpen, bool offSeason, bool whenUnknown, double hour, double leadHours,
                                       double lagHours, double dayClose = SkiDayRules.CloseHour) =>
            areaRead ? LiftSession(SessionNightRun(nightKnown, nightRunOpen, whenUnknown), offSeason, hour, leadHours, lagHours, dayClose)
                     : SessionBeforeAreasRead(whenUnknown, hour, leadHours, lagHours, dayClose);

        /// <summary>The floods are wanted: some area is in its flood session, or a patrol sweep is still out (a patroller called or on
        /// the hill, SkiPatrolSweepSystem.AnyOut). The sweep starts at the closing and can run past FloodGraceHours; it rides and skis
        /// in light until its last patroller is done.</summary>
        public static bool FloodsWanted(bool anySession, bool sweepOut) => anySession || sweepOut;

        /// <summary>The floods' session: the lift hours, from the opening to the closing plus FloodGraceHours. The whole lift day, not the
        /// night session alone: a station's load floods must light a 16:00 winter dusk while its lift runs.</summary>
        public static bool FloodSession(bool nightRunOpen, bool offSeason, double hour) =>
            LiftSession(nightRunOpen, offSeason, hour, 0.0, FloodGraceHours);

        /// <summary>The floodlights' gate. The dark signal's gate while some area is in its flood session, else Off: never lit after the
        /// last closing or out of season, whatever the sun says. The effect is one shared prefab, so the gate is city-wide: a closed lit trail
        /// lights while another area's session runs (engine notes: a per-prop condition is not possible on a shared prefab).</summary>
        public static LightGate FloodGateFor(LightGate darkGate, bool anySession) => anySession ? darkGate : LightGate.Off;

        /// <summary>Whether our lights are lit under a gate. vanillaNight is the game's Night flag (EffectFlagSystem m_IsNightTime).</summary>
        public static bool LightsOn(LightGate gate, bool vanillaNight)
        {
            return gate == LightGate.Vanilla ? vanillaNight : gate == LightGate.On;
        }
    }
}
