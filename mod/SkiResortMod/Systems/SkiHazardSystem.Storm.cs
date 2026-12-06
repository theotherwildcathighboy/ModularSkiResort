// Storm holds (1.1 T354e, T354-DESIGN section 5, owner call 9 = yes; the rules are StormRules.cs). Part of SkiHazardSystem: one check
// per game hour (and when the lifts, the trails or the options change), main thread, no per-frame work.
//   The weather    SkiDaySystem's year table (precipitation: TryHazardClimate; cloudiness and fog: TryStormClimate) at the hour now, the
//                  strongest level of this hour and the hour before it (StormRules.LevelAt: a one-hour hold-over), the "Hazard frequency"
//                  option scaling the precipitation.
//   The lifts      the census' Complete rows (LiftCensusSystem.CopyStormLifts), a lift held when its type class is at or under the level
//                  (chair 1, gondola 2, tram 3) and its top lies in the upper third of its ski area's vertical (the area = the gate of the
//                  trail whose top is nearest to the lift's top; its vertical = the lowest bottom to the highest top of that gate's trails).
//   The hold       a Close lift without saved state: the held base stations live in memory only (m_StormHeld) and join the debris close in
//                  the readers (SkiRiderSystem.Day ReadClose: the boarding inputs AND the loop gate, "run until empty, then hold"). A change
//                  calls SkiRiderSystem.NoteLiftService (the hub word, the ski day's lift term, the line's reroute). Never a custody API
//                  (gate HAZARDCUSTODY). Off with "Mountain hazards" off, "Storm holds" off, or after an exception of the system.
//   Logs           "Hazard [storm]" once per year table (storm hours per class), on a level change, and one "Hazard [event]" per lift that
//                  stops or starts again (the hub ledger kind for it joins at T354c's successor: the contract is not changed here).

using System;
using System.Collections.Generic;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private readonly HashSet<Entity> m_StormHeld = new HashSet<Entity>();   // base stations held by a storm now (memory only)
        private readonly List<Entity> m_StormBases = new List<Entity>(32);
        private readonly List<string> m_StormTypes = new List<string>(32);
        private readonly List<float3> m_StormTops = new List<float3>(32);
        private readonly List<float> m_StormBaseYs = new List<float>(32);
        private readonly Dictionary<Entity, float2> m_StormArea = new Dictionary<Entity, float2>();   // gate -> (lowest bottom, highest top)
        private readonly HashSet<Entity> m_StormNext = new HashSet<Entity>();
        private int m_StormLevel, m_StormKey, m_StormYearGen = int.MinValue, m_StormChecks, m_StormStops, m_StormStarts;
        private bool m_StormKeyValid;
        private double m_StormMaxMs;

        /// <summary>This base station's lift is held by a storm now (the lift's Close inputs read it with the debris close). False with
        /// the hazards off (HZ-OFF), with the option off or before the first check. O(1).</summary>
        internal static bool StormHeld(Entity baseStation)
        {
            SkiHazardSystem s = Current;
            return s != null && Live && s.m_StormHeld.Count > 0 && s.m_StormHeld.Contains(baseStation);
        }

        /// <summary>The storm level now (0 none .. 3 all) for the hub or a log; 0 with the holds off.</summary>
        internal int StormLevel => Live && SkiResortSettings.StormHoldsOn ? m_StormLevel : 0;

        private void ResetStorm()
        {
            m_StormHeld.Clear();
            m_StormLevel = 0;
            m_StormKey = 0;
            m_StormKeyValid = false;
            m_StormYearGen = int.MinValue;
            m_StormChecks = m_StormStops = m_StormStarts = 0;
            m_StormMaxMs = 0.0;
        }

        /// <summary>One storm check. Cheap when nothing changed (an int key); the lift read and the area vertical only run when a storm is on
        /// or a lift is held.</summary>
        private void StormTick(int hourNow, int frequency, float[] precip)
        {
            if (!SkiResortSettings.StormHoldsOn)
            {
                if (m_StormHeld.Count > 0)
                    DropStormHolds("storm holds off");
                m_StormLevel = 0;
                m_StormKeyValid = false;   // a check at once when it comes back on
                return;
            }
            if (!m_SkiDays.TryStormClimate(out float[] cloud, out float[] fog))
                return;
            int gen = m_SkiDays.HazardClimateGeneration;
            if (gen != m_StormYearGen)
            {
                m_StormYearGen = gen;
                int[] n = StormRules.YearHours(precip, cloud, fog, frequency);
                Mod.Log.Info($"Hazard [storm] the climate's year at {frequency} %: {n[0]} storm hours of {precip.Length} (chairs held in {n[1]}, " +
                             $"gondolas in {n[2]}, trams in {n[3]}); a lift stays held one hour after (T354e)");
            }
            int key = unchecked((((hourNow * 31 + frequency) * 31 + m_FactsVersion) * 31 + m_SeenCatalog) * 31 + m_Census.Revision + 7 * gen);
            if (m_StormKeyValid && key == m_StormKey)
                return;
            m_StormKeyValid = true;
            m_StormKey = key;
            m_StormChecks++;
            int level = StormRules.LevelAt(precip, cloud, fog, hourNow, frequency);
            if (level != m_StormLevel)
            {
                Mod.Log.Info($"Hazard [storm] level {m_StormLevel} -> {level} at hour {hourNow} " +
                             $"(0 none, 1 chairs, 2 chairs and gondolas, 3 all lifts; the exposed lifts only)");
                m_StormLevel = level;
            }
            if (level == 0 && m_StormHeld.Count == 0)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_StormNext.Clear();
            if (level > 0)
                PickStormLifts(level);
            ApplyStorm();
            m_StormMaxMs = Math.Max(m_StormMaxMs, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }

        /// <summary>The lifts a storm of this level holds, into m_StormNext.</summary>
        private void PickStormLifts(int level)
        {
            if (m_Census.CopyStormLifts(m_StormBases, m_StormTypes, m_StormTops, m_StormBaseYs) == 0)
                return;
            m_StormArea.Clear();
            foreach (TrailMemo m in m_Memo.Values)
            {
                if (m.Gate == Entity.Null || !(m.TopM > m.BottomM))
                    continue;
                m_StormArea[m.Gate] = m_StormArea.TryGetValue(m.Gate, out float2 a) ? new float2(math.min(a.x, m.BottomM), math.max(a.y, m.TopM))
                                                                                    : new float2(m.BottomM, m.TopM);
            }
            for (int i = 0; i < m_StormBases.Count; i++)
            {
                if (!StormRules.Holds(StormRules.ClassOf(m_StormTypes[i]), level))
                    continue;
                float2 topXz = m_StormTops[i].xz;
                Entity gate = Entity.Null;
                float best = float.MaxValue;
                foreach (TrailMemo m in m_Memo.Values)
                {
                    if (m.Gate == Entity.Null || !m_StormArea.ContainsKey(m.Gate))
                        continue;
                    float d = math.distancesq(topXz, m.Top);
                    if (d < best)
                    {
                        best = d;
                        gate = m.Gate;
                    }
                }
                if (gate == Entity.Null)
                    continue;   // no trail in the city: no vertical to judge the top by
                float2 area = m_StormArea[gate];
                if (StormRules.Exposed(m_StormTops[i].y, area.x, area.y))
                    m_StormNext.Add(m_StormBases[i]);
            }
        }

        /// <summary>m_StormNext becomes the held set: one service note and one event line per lift that changed.</summary>
        private void ApplyStorm()
        {
            foreach (Entity b in new List<Entity>(m_StormHeld))
            {
                if (m_StormNext.Contains(b))
                    continue;
                m_StormHeld.Remove(b);
                m_StormStarts++;
                if (EntityManager.Exists(b))
                {
                    m_Riders.NoteLiftService(b, "storm over, lift opens again");
                    Mod.Log.Info($"Hazard [event] \"{LiftName(b)}\" open again: storm over");
                }
            }
            foreach (Entity b in m_StormNext)
            {
                if (!m_StormHeld.Add(b))
                    continue;
                m_StormStops++;
                m_Riders.NoteLiftService(b, $"storm hold (level {m_StormLevel})");
                Mod.Log.Info($"Hazard [event] \"{LiftName(b)}\" stopped: storm (level {m_StormLevel})");
            }
        }

        /// <summary>Every held lift opens again at once (the option or the hazards switched off, a reset).</summary>
        private void DropStormHolds(string why)
        {
            foreach (Entity b in new List<Entity>(m_StormHeld))
            {
                m_StormHeld.Remove(b);
                if (EntityManager.Exists(b))
                    m_Riders.NoteLiftService(b, why);
            }
            Mod.Log.Info($"Hazard [storm] holds released: {why}");
        }

        private string StormCounters() =>
            $"storm: checks {m_StormChecks}, stops {m_StormStops}, starts {m_StormStarts}, held now {m_StormHeld.Count}, level {m_StormLevel}, " +
            $"max {m_StormMaxMs:F3} ms";
    }
}
