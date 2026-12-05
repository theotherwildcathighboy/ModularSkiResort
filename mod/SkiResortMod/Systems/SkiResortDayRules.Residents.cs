// The resident half of the day ledger's pure rules (1.1 T342, DESIGN-HUB-LIFE.md 1.5 "Residents on skis"): one SkiAbility row (save type
// row 22) of one resident citizen, classified for the city-wide fold. SkiResortHubUISystem.SkiDay.cs runs it over every Citizen + SkiAbility
// in a job, once per in-game hour, only while the `residentSkiers` binding is observed. Nothing is saved; the rows are vanilla's and ours.
//   On skis      progress > 0 or a practice season stamped (a born-here baby who never skied is no skier).
//   Skied        the packed practice season (m_Spare) is this season. A skier at the practice ceiling (middle of black) gains nothing more,
//                so AfterPractice keeps its spare: such a day does not show (accepted; S2 rule, T332).
//   Lesson       m_SeasonKey is this season.
//   Moved up     the level now (SkillOf) is above its start without the progress points (StartSkill with the same progress, so the
//                elderly nudge, which applies only without progress, cannot make a 1-point learner look moved up).
//   Grew up here FlagLocal and on skis. Advanced+: level >= Advanced.
// Tests: tests/LiftBatch/ResidentFactsTests.cs (RF-*). Needs SkiAbilityRules (and SkiCarrierRules through it).

namespace SkiResortMod.Systems
{
    /// <summary>The city-wide resident fold's counts (bindings.ts ResidentSkiersState). Season fields count only with a known season.</summary>
    public struct SkiResidentTally
    {
        public int Rows, OnSkis, SkiedThisSeason, LessonThisSeason, MovedUp, GrewUp, AdvancedPlus, LocalAdvanced;

        public void Add(in SkiResidentTally o)
        {
            Rows += o.Rows;
            OnSkis += o.OnSkis;
            SkiedThisSeason += o.SkiedThisSeason;
            LessonThisSeason += o.LessonThisSeason;
            MovedUp += o.MovedUp;
            GrewUp += o.GrewUp;
            AdvancedPlus += o.AdvancedPlus;
            LocalAdvanced += o.LocalAdvanced;
        }
    }

    public static partial class SkiResortDayRules
    {
        /// <summary>The resident tally's slots in the scan job's result array (fixed order; Ticks is the job's own time).</summary>
        public const int SlotRows = 0, SlotOnSkis = 1, SlotSkied = 2, SlotLesson = 3, SlotMovedUp = 4, SlotGrewUp = 5, SlotAdvanced = 6,
                         SlotLocalAdvanced = 7, SlotTicks = 8, SlotCount = 9;

        /// <summary>One resident's SkiAbility row into the tally. <paramref name="seasonNow"/> 0 = unknown (no season counts).
        /// <paramref name="tourist"/> rows are skipped (a tourist never keeps a SkiAbility; a stale one does not count).</summary>
        public static void AddResident(ref SkiResidentTally t, uint hash, byte ageGroup, bool tourist, bool local, int progress, int lessonSeason,
                                       int spare, int seasonNow)
        {
            if (tourist)
                return;
            t.Rows++;
            if (progress <= 0 && spare <= 0)
                return;
            t.OnSkis++;
            if (seasonNow > 0)
            {
                if (spare > 0 && spare / SkiAbilityRules.PracticePack == seasonNow)
                    t.SkiedThisSeason++;
                if (lessonSeason == seasonNow)
                    t.LessonThisSeason++;
            }
            byte origin = SkiAbilityRules.OriginOf(false, local);
            int startSkill = SkiAbilityRules.StartSkill(hash, ageGroup, origin, progress);
            int now = SkiAbilityRules.TierOf(SkiAbilityRules.Effective(startSkill, progress));
            int start = SkiAbilityRules.TierOf(startSkill);
            if (now > start)
                t.MovedUp++;
            if (local)
                t.GrewUp++;
            if (now >= LevelAdvanced)
            {
                t.AdvancedPlus++;
                if (local)
                    t.LocalAdvanced++;
            }
        }
    }
}
