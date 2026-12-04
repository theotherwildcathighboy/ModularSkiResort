// SkiLiftTicketSystem, the Ski School side of a lesson (1.1 S2, PLAN-1.1 "S2 Ability, lines, snowboarders, Ski School"). The lesson roll and
// its price stay as in 1.0.x (SkiMoneyRules.LessonsTaken / LessonsPaid in the Burst TicketJob, the LessonShare setting, a working school).
// New: a RESIDENT arrival (one citizen, from the leisure scan) whose lesson was paid raises that citizen's SkiAbility on the main thread
// after the job (ApplyAbility): read-modify-write through SkiAbility.WithLesson (spare rule), added on the first lesson
// (SkiAbilityRules.AfterLesson: fewer points the better the skier, half for a second lesson in the same season, none at the top of black).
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
                int start = SkiAbilityRules.StartSkill(hash, (byte)c.GetAge());
                bool has = em.HasComponent<SkiAbility>(citizen);
                SkiAbility before = has ? em.GetComponentData<SkiAbility>(citizen) : SkiAbility.New();
                int next = SkiAbilityRules.AfterLesson(start, before.m_Skill, before.m_SeasonKey, season);
                SkiAbility after = before.WithLesson(next, season);
                if (has)
                    em.SetComponentData(citizen, after);
                else
                {
                    em.AddComponentData(citizen, after);
                    m_AbilityAdded++;
                }
                m_AbilityLessons++;
                int was = SkiAbilityRules.Effective(start, before.m_Skill), now = SkiAbilityRules.Effective(start, next);
                if (SkiAbilityRules.TierOf(now) > SkiAbilityRules.TierOf(was))
                    m_AbilityTierUps++;
                if (!m_AbilityFirstLogged)
                {
                    m_AbilityFirstLogged = true;
                    Mod.Log.Info($"Lessons [ability] first: resident {citizen.Index}:{citizen.Version} took a lesson: skill {was} -> {now} " +
                                 $"(tier {SkiAbilityRules.TierOf(was)} -> {SkiAbilityRules.TierOf(now)}; start {start} from the citizen hash and age " +
                                 $"group, progress {before.m_Skill} -> {next}, season {season}{(before.m_SeasonKey == season ? ", a second lesson this season" : "")}); " +
                                 "saved on the citizen (SkiAbility), read at its next lift top");
                }
            }
            m_LessonTakers.Clear();
        }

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
