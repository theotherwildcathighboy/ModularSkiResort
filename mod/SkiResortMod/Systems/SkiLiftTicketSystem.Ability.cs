// SkiLiftTicketSystem, the Ski School side of a lesson. The lesson roll and
// its price stay as in 1.0.x (SkiMoneyRules.LessonsTaken / LessonsPaid in the Burst TicketJob, the LessonShare setting, a working school).
// New: a RESIDENT arrival (one citizen, from the leisure scan) whose lesson was paid raises that citizen's SkiAbility on the main thread
// after the job (ApplyAbility): read-modify-write through SkiAbility.WithLesson (spare rule), added on the first lesson
// (SkiAbilityRules.AfterLesson: fewer points the better the skier, half for a second lesson in the same season, none at the top of black;
// YouthLessonScale more for a child or teen, and the start by origin, the same as SkiCarrierSystem.SkillOf). No age gate: a child or
// teen who arrives alone at a working school takes lessons like an adult (children reach the resort on foot only, SkiDayRules.ClassOf).
// Tourists and game-sent parties get no progress: theirs leaves town with them. The next top handoff of the citizen reads it
// (SkiCarrierSystem.SkillOf); a skier on a run keeps the skill frozen on its carrier.
// LOG DISCIPLINE: "Lessons [ability] first" once per load, the counts in the existing ticket summary line.

using System.Collections.Generic;
using Game.Citizens;
using Game.Common;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem
    {
        private readonly List<Entity> m_LessonTakers = new List<Entity>();   // this batch's resident lesson takers (main thread)
        // The residents who took a lesson on day m_LessonTodayKey (memory only; ScheduleJob clears it at a new day key), and the repeat
        // arrivals it kept from a second lesson since the load (the lessons log line)
        private readonly HashSet<Entity> m_LessonToday = new HashSet<Entity>();
        private int m_LessonTodayKey = int.MinValue;
        private int m_LessonRepeatsSkipped;
        private int m_JobSeasonKey;                                           // the season key the in-flight job was scheduled in
        private long m_AbilityLessons, m_AbilityAdded, m_AbilityTierUps;
        private bool m_AbilityFirstLogged;

        /// <summary>Step 1b, main thread, after the job: the batch's resident lesson takers learn (SkiAbility). <paramref name="quiet"/>
        /// (teardown) drops them.</summary>
        private void ApplyAbility(bool quiet)
        {
            if (m_LessonTakers.Count == 0)
                return;
            if (quiet)
            {
                m_LessonTakers.Clear();
                return;
            }
            EntityManager em = EntityManager;
            int season = m_JobSeasonKey;
            foreach (Entity citizen in m_LessonTakers)
            {
                if (!em.Exists(citizen) || !em.HasComponent<Citizen>(citizen) || em.HasComponent<Deleted>(citizen))
                    continue;
                Citizen c = em.GetComponentData<Citizen>(citizen);
                uint hash = SkiCarrierRules.SkierHash(c.m_PseudoRandom, c.m_BirthDay);
                byte age = (byte)c.GetAge();
                bool has = em.HasComponent<SkiAbility>(citizen);
                SkiAbility before = has ? em.GetComponentData<SkiAbility>(citizen) : SkiAbility.New(); // SPARE-OK: New() only when the citizen has no SkiAbility yet
                // the same start as SkiCarrierSystem.SkillOf (by origin); a child or teen learns faster (YouthLessonScale)
                byte origin = SkiAbilityRules.OriginOf((c.m_State & CitizenFlags.Tourist) != 0, before.Local);
                int start = SkiAbilityRules.StartSkill(hash, age, origin, before.m_Skill);   // the elderly nudge only without progress
                int next = SkiAbilityRules.AfterLesson(start, before.m_Skill, before.m_SeasonKey, season, age);
                SkiAbility after = before.WithLesson(next, season);
                if (has)
                    em.SetComponentData(citizen, after);
                else
                {
                    em.AddComponentData(citizen, after);
                    m_AbilityAdded++;
                }
                m_AbilityLessons++;
                int was = SkiAbilityRules.SkillOf(hash, age, origin, before.m_Skill), now = SkiAbilityRules.SkillOf(hash, age, origin, next);
                if (SkiAbilityRules.TierOf(now) > SkiAbilityRules.TierOf(was))
                {
                    m_AbilityTierUps++;
                    SkiResortDaySystem.Current?.NoteLevelUp(citizen, SkiAbilityRules.TierOf(was), SkiAbilityRules.TierOf(now), before.Local);
                }
                if (!m_AbilityFirstLogged)
                {
                    m_AbilityFirstLogged = true;
                    Mod.Log.Info($"Lessons [ability] first: resident {citizen.Index}:{citizen.Version} took a lesson: skill {was} -> {now} " +
                                 $"(tier {SkiAbilityRules.TierOf(was)} -> {SkiAbilityRules.TierOf(now)}; start {start} from the citizen hash, age " +
                                 $"group {age} and origin {origin}, progress {before.m_Skill} -> {next}, season {season}{(before.m_SeasonKey == season ? ", a second lesson this season" : "")}); " +
                                 "saved on the citizen (SkiAbility), read at its next lift top");
                }
            }
            m_LessonTakers.Clear();
        }

        /// <summary>The season key of the last ticket batch (0 until the first batch after a load). SkiCarrierSystem's practice counts
        /// in it: a skier who finishes a day arrived through a ticket batch of that season.</summary>
        internal int SeasonKeyNow => m_JobSeasonKey;

        private void AbilityOnLoad()
        {
            m_LessonTakers.Clear();
            m_JobSeasonKey = 0;
            m_AbilityLessons = m_AbilityAdded = m_AbilityTierUps = 0;
            m_AbilityFirstLogged = false;
        }

        /// <summary>The ticket summary's ability tail: resident lessons that raised a skill, first lessons, tier steps.</summary>
        private string AbilitySummary() =>
            $" (residents learned from {m_AbilityLessons}: {m_AbilityAdded} first lesson(s), {m_AbilityTierUps} moved up a tier)";
    }
}
