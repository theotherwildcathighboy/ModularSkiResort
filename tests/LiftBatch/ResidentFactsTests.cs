// ResidentFactsTests - the resident half of the day ledger (1.1 T342, SkiResortDayRules.Residents.cs): one SkiAbility row into the city-wide
// fold (bindings.ts ResidentSkiersState). Where-tags `residents/RF-n`.
// - RF-1 who counts: a tourist row is skipped; a resident with no progress and no practice season is a row but not on skis.
// - RF-2 skied this season: the packed practice season (spare / PracticePack) is this season; another season or an unknown season (0) not.
// - RF-3 a lesson this season: m_SeasonKey is this season; an unknown season counts none.
// - RF-4 moved up: the level with the progress is above the start; 1 point below a tier edge is not; the elderly nudge (only without
//        progress) never makes a 1-point learner look moved up.
// - RF-5 grew up here, advanced and above, local advanced.
// - RF-6 the tally sums (Add) and the job's result slots (fixed, distinct, SlotCount).
// - RF-7 a cohort: 20,000 adults who moved here, no lessons, all skied this season: none moved up, advanced and above = the black and
//        double black share of the adult mix (20 %, within 1.5 points).

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;
using A = SkiResortMod.Systems.SkiAbilityRules;
using R = SkiResortMod.Systems.SkiResortDayRules;

namespace LiftBatch
{
    public static class ResidentFactsTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            WhoCounts();
            Skied();
            Lesson();
            MovedUp();
            Local();
            Slots();
            Cohort();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);
        private static uint HashOf(int i) => math.hash(new uint2((uint)i, 0x7342u));

        private static SkiResidentTally One(uint hash, byte age, bool tourist, bool local, int progress, int lessonSeason, int spare, int season)
        {
            var t = default(SkiResidentTally);
            R.AddResident(ref t, hash, age, tourist, local, progress, lessonSeason, spare, season);
            return t;
        }

        // RF-1
        private static void WhoCounts()
        {
            const string W = "residents/RF-1 who counts";
            SkiResidentTally t = One(HashOf(1), A.AgeAdult, true, false, 500, 3, 3 * A.PracticePack + 10, 3);
            C(t.Rows == 0 && t.OnSkis == 0 && t.SkiedThisSeason == 0, W, "a tourist row is skipped entirely");
            t = One(HashOf(2), A.AgeChild, false, true, 0, 0, 0, 3);
            C(t.Rows == 1 && t.OnSkis == 0 && t.GrewUp == 0 && t.AdvancedPlus == 0, W, "a born-here child who never skied: a row, not on skis");
        }

        // RF-2
        private static void Skied()
        {
            const string W = "residents/RF-2 skied";
            const int season = 7;
            C(One(HashOf(3), A.AgeAdult, false, false, 0, 0, season * A.PracticePack + 40, season).SkiedThisSeason == 1, W,
              "a practice day this season (spare packs the season) counts");
            SkiResidentTally t = One(HashOf(3), A.AgeAdult, false, false, 0, 0, (season - 1) * A.PracticePack + 40, season);
            C(t.SkiedThisSeason == 0 && t.OnSkis == 1, W, "last season's practice: on skis, not skied this season");
            C(One(HashOf(3), A.AgeAdult, false, false, 0, 0, season * A.PracticePack + 40, 0).SkiedThisSeason == 0, W,
              "an unknown season (0) counts no season facts");
        }

        // RF-3
        private static void Lesson()
        {
            const string W = "residents/RF-3 lesson";
            C(One(HashOf(4), A.AgeAdult, false, false, 300, 5, 0, 5).LessonThisSeason == 1, W, "a lesson this season counts");
            C(One(HashOf(4), A.AgeAdult, false, false, 300, 4, 0, 5).LessonThisSeason == 0, W, "a lesson last season does not");
            C(One(HashOf(4), A.AgeAdult, false, false, 300, 0, 0, 0).LessonThisSeason == 0, W, "unknown season and no lesson: 0, not 1");
        }

        // RF-4
        private static void MovedUp()
        {
            const string W = "residents/RF-4 moved up";
            int greenAdult = -1, midAdult = -1, elderlyEdge = -1;
            for (int i = 0; i < 200000 && (greenAdult < 0 || midAdult < 0 || elderlyEdge < 0); i++)
            {
                uint h = HashOf(i);
                int s = A.StartSkill(h, A.AgeAdult, A.OriginMovedIn, 0);
                if (greenAdult < 0 && A.TierOf(s) == 0)
                    greenAdult = i;
                if (midAdult < 0 && A.TierOf(s) == 1 && s % A.SkillPerTier < 500)
                    midAdult = i;
                // An elderly skier whose nudge (-250, only without progress) pulls the start a tier down.
                int e0 = A.StartSkill(h, A.AgeElderly, A.OriginMovedIn, 0);
                int e1 = A.StartSkill(h, A.AgeElderly, A.OriginMovedIn, 1);
                if (elderlyEdge < 0 && A.TierOf(e1) > A.TierOf(e0) && (e1 + 1) % A.SkillPerTier != 0)
                    elderlyEdge = i;
            }
            C(greenAdult >= 0 && midAdult >= 0 && elderlyEdge >= 0, W, "the search found a green adult, a mid-blue adult and an elderly edge case");
            if (greenAdult < 0 || midAdult < 0 || elderlyEdge < 0)
                return;
            C(One(HashOf(greenAdult), A.AgeAdult, false, false, A.SkillPerTier, 0, 0, 1).MovedUp == 1, W, "a green adult +1000 points moved up");
            C(One(HashOf(midAdult), A.AgeAdult, false, false, 100, 0, 0, 1).MovedUp == 0, W, "a mid-blue adult +100 points did not");
            SkiResidentTally t = One(HashOf(elderlyEdge), A.AgeElderly, false, false, 1, 0, 0, 1);
            C(t.OnSkis == 1 && t.MovedUp == 0, W, "an elderly learner with 1 point: the lifted nudge is not a level gained");
        }

        // RF-5
        private static void Local()
        {
            const string W = "residents/RF-5 local";
            SkiResidentTally t = One(HashOf(9), A.AgeTeen, false, true, A.LessonCeiling, 2, 0, 2);
            C(t.GrewUp == 1 && t.AdvancedPlus == 1 && t.LocalAdvanced == 1 && t.LessonThisSeason == 1, W,
              "a local at the lesson ceiling (3000): grew up here, advanced and above, local advanced");
            t = One(HashOf(9), A.AgeAdult, false, false, A.LessonCeiling, 0, 0, 2);
            C(t.GrewUp == 0 && t.AdvancedPlus == 1 && t.LocalAdvanced == 0, W, "a mover at 3000: advanced, not local");
            t = One(HashOf(9), A.AgeChild, false, true, 1, 0, 0, 2);
            int skill = A.SkillOf(HashOf(9), A.AgeChild, A.OriginLocal, 1);
            C(t.GrewUp == 1 && (t.AdvancedPlus == 1) == (A.TierOf(skill) >= R.LevelAdvanced), W, "a local beginner: grew up here; advanced only by its skill");
        }

        // RF-6
        private static void Slots()
        {
            const string W = "residents/RF-6 slots";
            var a = new SkiResidentTally { Rows = 1, OnSkis = 2, SkiedThisSeason = 3, LessonThisSeason = 4, MovedUp = 5, GrewUp = 6, AdvancedPlus = 7, LocalAdvanced = 8 };
            var b = a;
            b.Add(a);
            C(b.Rows == 2 && b.OnSkis == 4 && b.SkiedThisSeason == 6 && b.LessonThisSeason == 8 && b.MovedUp == 10 && b.GrewUp == 12
              && b.AdvancedPlus == 14 && b.LocalAdvanced == 16, W, "Add sums every field");
            int[] slots = { R.SlotRows, R.SlotOnSkis, R.SlotSkied, R.SlotLesson, R.SlotMovedUp, R.SlotGrewUp, R.SlotAdvanced, R.SlotLocalAdvanced, R.SlotTicks };
            bool ok = R.SlotCount == slots.Length;
            for (int i = 0; i < slots.Length; i++)
                ok &= slots[i] == i;
            C(ok, W, "the job's result slots are 0..8 in order, SlotCount 9");
        }

        // RF-7
        private static void Cohort()
        {
            const string W = "residents/RF-7 cohort";
            const int n = 20000, season = 4;
            var t = default(SkiResidentTally);
            for (int i = 0; i < n; i++)
                R.AddResident(ref t, HashOf(100000 + i), A.AgeAdult, false, false, 0, 0, season * A.PracticePack + 1, season);
            double adv = 100.0 * t.AdvancedPlus / n;
            C(t.Rows == n && t.OnSkis == n && t.SkiedThisSeason == n && t.MovedUp == 0 && t.GrewUp == 0, W,
              "20,000 movers, all skied this season, none moved up without progress");
            C(Math.Abs(adv - 20.0) <= 1.5, W, $"advanced and above {adv:0.0} % of adults (mix black 15 + double 5 = 20)");
        }
    }
}
