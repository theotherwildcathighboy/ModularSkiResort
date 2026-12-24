// The running climate's winter, read from its prefab, for the rules that follow the map's own calendar. Those rules are the gun season, the
// spring fallback, the snow ledger's rollover and the ski season of passes and history. A map may have its winter in June.
// The rules themselves stay in pure files (SnowLineRules, SkiMoneyRules, RunSnowRules, SnowGunPlumeRules).

using System;
using System.Collections.Generic;
using Game.Prefabs;
using Game.Prefabs.Climate;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiClimateCalendar
    {
        private const string WinterSeasonName = "SeasonWinter";
        private const string SummerSeasonName = "SeasonSummer";

        // A climate prefab's seasons do not change while the game runs. The last read stands until the climate entity changes. This code
        // runs on the main thread.
        private static Entity s_Climate = Entity.Null;
        private static float s_Start = SnowLineRules.CalendarWinterStart, s_End = SnowLineRules.CalendarWinterEnd;

        /// <summary>The climate's winter in normalized year time (SnowLineRules.WinterWindow). With no climate or no winter season, it
        /// reads the calendar winter, December to February.</summary>
        public static void WinterWindow(ClimateSystem climates, PrefabSystem prefabs, out float start, out float end)
        {
            Entity climate = climates.currentClimate;
            if (climate != s_Climate)
            {
                ClimatePrefab prefab = climate != Entity.Null ? prefabs.GetPrefab<ClimatePrefab>(climate) : null;
                ClimateSystem.SeasonInfo[] seasons = prefab != null ? prefab.m_Seasons : null;
                float[] starts = null;
                int winter = -1;
                if (seasons != null && seasons.Length > 0)
                {
                    starts = new float[seasons.Length];
                    for (int i = 0; i < seasons.Length; i++)
                    {
                        starts[i] = seasons[i] != null ? seasons[i].m_StartTime : 0f;
                        if (winter < 0 && seasons[i] != null && seasons[i].name == WinterSeasonName)
                            winter = i;
                    }
                }
                SnowLineRules.WinterWindow(starts, winter, out s_Start, out s_End);
                s_Climate = climate;
            }
            start = s_Start;
            end = s_End;
        }

        private static SeasonClimate s_Seasons;
        private static Entity s_SeasonsOf = Entity.Null;

        /// <summary>What a ski area's season reads of the climate: its winter, its named summers and the mean air of each calendar month
        /// (24 samples of the prefab's own curve a month, without a weather override). Read once per climate.</summary>
        public static SeasonClimate Seasons(ClimateSystem climates, PrefabSystem prefabs)
        {
            Entity climate = climates.currentClimate;
            if (s_Seasons != null && climate == s_SeasonsOf)
                return s_Seasons;
            var c = new SeasonClimate();
            WinterWindow(climates, prefabs, out c.WinterStart, out c.WinterEnd);
            ClimatePrefab prefab = climate != Entity.Null ? prefabs.GetPrefab<ClimatePrefab>(climate) : null;
            if (prefab != null)
            {
                ClimateSystem.SeasonInfo[] seasons = prefab.m_Seasons ?? Array.Empty<ClimateSystem.SeasonInfo>();
                var starts = new float[seasons.Length];
                for (int i = 0; i < seasons.Length; i++)
                    starts[i] = seasons[i] != null ? seasons[i].m_StartTime : 0f;
                var from = new List<float>();
                var span = new List<float>();
                for (int i = 0; i < seasons.Length; i++)
                {
                    if (seasons[i] == null || seasons[i].name != SummerSeasonName)
                        continue;
                    SnowLineRules.WinterWindow(starts, i, out float a, out float b);   // any season's span, not only a winter's
                    from.Add(a);
                    span.Add(b - a);
                }
                c.SummerStart = from.ToArray();
                c.SummerSpan = span.ToArray();
                c.FreezingC = prefab.m_FreezingTemperature;
                c.MonthC = new float[SeasonWindowRules.Months];
                const int samples = 24;
                for (int m = 0; m < c.MonthC.Length; m++)
                {
                    double sum = 0.0;
                    for (int h = 0; h < samples; h++)
                        sum += climates.SampleClimate(prefab, (m + (h + 0.5f) / samples) / SeasonWindowRules.Months).temperature;
                    c.MonthC[m] = (float)(sum / samples);
                }
            }
            s_Seasons = c;
            s_SeasonsOf = climate;
            return c;
        }

        /// <summary>The first calendar month (1..12) of the ski season on this map (SkiMoneyRules.SeasonFirstMonthOf).</summary>
        public static int SeasonFirstMonth(ClimateSystem climates, PrefabSystem prefabs)
        {
            WinterWindow(climates, prefabs, out float start, out float _);
            return SkiMoneyRules.SeasonFirstMonthOf(start);
        }
    }
}
