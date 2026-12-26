// Tests for SpecialtyRules.cs (what a ski area is known for). Oracles are literal hand values.
//   SP-1 what each specialty needs, one below and at it; at most two, the strongest
//   SP-2 the factor: 15 % for its own guests, once, nobody less
//   SP-3 with 9 % of the season goals the whole stays below 20 % more guests

using System;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.SpecialtyRules;
using S = SkiResortMod.Systems.Specialty;

namespace ResortBatch
{
    public static class SpecialtyTests
    {
        private static int Bits(params S[] all)
        {
            int m = 0;
            foreach (S s in all)
                m |= 1 << (int)s;
            return m;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            void C(bool ok, string where, string msg) => check(ok, "specialty " + where, msg);
            var family = new GoalFacts { School = true, Green = 2, Blue = 4, Lodges = 2 };
            var noSchool = family;
            noSchool.School = false;
            var oneLodge = family;
            oneLodge.Lodges = 1;
            C(R.Of(family) == Bits(S.Families) && R.Of(noSchool) == 0 && R.Of(oneLodge) == 0 && R.Of(default) == 0, "SP-1", "families: a school, two green trails, two lodges");
            var steep = new GoalFacts { Black = 2, Blue = 4, VerticalM = 400.0 };
            var low = steep;
            low.VerticalM = 399.0;
            var wide = steep;
            wide.Blue = 5;
            C(R.Of(steep) == Bits(S.Experts) && R.Of(low) == 0 && R.Of(wide) == 0, "SP-1", "experts: two black trails, a third of all, 400 m");
            C(R.Of(new GoalFacts { Blue = 9, Lit = 3 }) == Bits(S.Night) && R.Of(new GoalFacts { Blue = 9, Lit = 2 }) == 0 && R.Of(new GoalFacts { Blue = 4, Lit = 2 }) == Bits(S.Night), "SP-1", "night: three lit trails, or half of them");
            C(R.Of(new GoalFacts { Lifts = 8, VerticalM = 600.0 }) == Bits(S.BigMountain) && R.Of(new GoalFacts { Lifts = 7, VerticalM = 900.0 }) == 0, "SP-1", "a big mountain: eight lifts and 600 m");
            var all = new GoalFacts { School = true, Green = 8, Lodges = 8, Blue = 1, Black = 6, VerticalM = 700.0, Lit = 3, Lifts = 9 };
            C(R.Of(all) == Bits(S.Families, S.Experts), "SP-1", "all four: families 4.0, experts 1.2, big mountain 1.125, night 1.0: the first two");

            int two = Bits(S.Families, S.Night);
            C(R.Factor(two, false, true, false, 10.0) == 1.15 && R.Factor(two, false, true, false, 18.0) == 1.15 && R.Factor(two, false, false, false, 15.0) == 1.15 &&
              R.Factor(two, false, false, false, 14.9) == 1.0 && R.Factor(two, true, false, true, 18.0) == 1.0 && R.Factor(0, true, true, true, 18.0) == 1.0, "SP-2", "families and night skiing");
            C(R.Factor(Bits(S.Experts, S.BigMountain), true, false, true, 9.0) == 1.15 && R.Factor(Bits(S.Experts, S.BigMountain), false, false, false, 9.0) == 1.0, "SP-2", "experts and tourists");

            // a crowd of 1,000: a third tourists, a quarter young, a fifth experts, a fifth of the residents in the evening, each spread evenly over the others
            foreach (int mask in new[] { two, Bits(S.Families, S.Experts), Bits(S.Families, S.BigMountain), Bits(S.Experts, S.BigMountain), Bits(S.Night, S.BigMountain), Bits(S.Experts, S.Night) })
            {
                double sum = 0.0;
                for (int i = 0; i < 900; i++)
                    sum += R.Factor(mask, i % 3 == 0, i / 3 % 4 == 0, i / 12 % 5 == 0, i / 60 % 5 == 0 ? 18.0 : 10.0) / 900.0;
                C(sum > 1.02 && sum * (1.0 + SeasonGoalRules.PerGoalPct * SeasonGoalRules.Slots / 100.0) < 1.20, "SP-3", $"mask {mask}: {sum:F3} on its own, below 1.20 with three goals");
            }
        }
    }
}
