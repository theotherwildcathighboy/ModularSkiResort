// Today's sunrise and sunset for the resort's hours (DaylightRules): solved once per game day, and again when the climate or the
// "Day/night visuals" option changes. Read by the ski day, the lifts, the riders, the ski carriers, the patrol, the groomers and the hub.
// Today is right on the first read after a load (no warm-up, unlike the brightness signal). Nothing is saved.
// Log discipline: one [day] line per game day and per change of the option or the climate.
// Engine notes: EngineNotes/DaylightRules.md

using System;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.Settings;
using Game.Simulation;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaylightSystem : GameSystemBase
    {
        private TimeSystem m_Time;
        private PlanetarySystem m_Planet;
        private Daylight m_Today = DaylightRules.Clock;
        private (int Year, int Day, int PerYear, float Lat, float Lon, bool Visual) m_Key;
        private bool m_Solved, m_LogOwed, m_InGame;

        /// <summary>Today's sun. Main thread; a compare of six values when nothing changed.</summary>
        public Daylight Today
        {
            get
            {
                Solve();
                return m_Today;
            }
        }

        /// <summary>DaylightRules.DayCloseHour of today: the hour unlit trails, and an area without an open lit one, close.</summary>
        public double DayClose => DaylightRules.DayCloseHour(Today);

        /// <summary>What unlit trails do now.</summary>
        public DarkPhase Phase => DaylightRules.PhaseOf(SkiDayRules.HourOf(m_Time.normalizedTime), Today);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Planet = World.GetOrCreateSystemManaged<PlanetarySystem>();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_InGame = mode == GameMode.Game;
            m_Solved = false;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiDaylightSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_InGame)
                return;
            Solve();
            if (!m_LogOwed)
                return;
            m_LogOwed = false;
            double close = DaylightRules.DayCloseHour(m_Today);
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "Daylight [day]: {0}; unlit trails {1}, lit trails until {2} (latitude {3:0.00}, calendar day {4} of {5})",
                !m_Key.Visual ? "the day/night visuals are off, the clock decides"
                    : m_Today.NeverUp ? "the sun does not rise" : m_Today.NeverDown ? "the sun does not set"
                    : "sunrise " + Clock(m_Today.Sunrise) + ", sunset " + Clock(m_Today.Sunset),
                close > 0.0 ? Clock(DaylightRules.DayOpenHour(m_Today)) + " to " + Clock(close) : "closed all day",
                Clock(SkiDayRules.NightCloseHour), m_Key.Lat, m_Key.Day + 1, m_Key.PerYear));
        }

        private static string Clock(double hour)
        {
            int min = (int)Math.Floor(hour * 60.0);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", min / 60, min % 60);
        }

        private void Solve()
        {
            int perYear = m_Time.daysPerYear;
            if (perYear <= 0)
                return;   // no city yet: the clock
            float time = m_Time.normalizedTime;
            // the whole game days of the year gone at 00:00: the date less the time of day, both floats, so rounded, never floored
            int day = (int)Math.Round((double)m_Time.normalizedDate * perYear - time);
            bool visual = SharedSettings.instance?.gameplay?.dayNightVisual ?? true;
            var key = (m_Time.year, day, perYear, m_Planet.latitude, m_Planet.longitude, visual);
            if (m_Solved && key.Equals(m_Key))
                return;
            m_Key = key;
            m_Solved = true;
            m_LogOwed = true;
            m_Today = visual ? DaylightRules.OfGameDay(key.year, (double)day / perYear, perYear, key.latitude, key.longitude) : DaylightRules.Clock;
        }
    }
}
