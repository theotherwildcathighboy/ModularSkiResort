// RS-PK (1.1 T355c, T355-DESIGN 2.4): the terrain park term of the attraction model (SkiResortScore.ParkValueOf, RunInput.ParkSize).
//   RS-PK1 ParkValueOf: best 8 / 12 / 16 by size, 4 for each other park, at most 8 more (24 in all); 0 without a park.
//   RS-PK2 without a park S is bit-exact the pre-T355c sum (RunsValue + LiftsApplied + SchoolValue) x variety x vertical.
//   RS-PK3 a park on a counted run adds its term inside the sum, before variety and vertical; the best size counts once.
//   RS-PK4 a park on a run that does not count (not served, closed) adds nothing.
//   RS-PK5 a park lift (T-bar) at a counted park adds 4 once, over the 24. Without one S is bit-exact.
// Oracles are literal hand values.

using System;
using System.Collections.Generic;
using Score = SkiResortMod.Systems.SkiResortScore;

namespace ResortBatch
{
    public static class ParkScoreTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Check(Score.ParkValueOf(0, 0) == 0.0 && Score.ParkValueOf(3, 0) == 0.0 && Score.ParkValueOf(0, 2) == 0.0, "RS-PK1", "no park, no term");
            Check(Score.ParkValueOf(1, 1) == 8.0 && Score.ParkValueOf(2, 1) == 12.0 && Score.ParkValueOf(3, 1) == 16.0, "RS-PK1", "best 8 / 12 / 16 by size");
            Check(Score.ParkValueOf(3, 2) == 20.0 && Score.ParkValueOf(3, 3) == 24.0 && Score.ParkValueOf(3, 9) == 24.0 && Score.ParkValueOf(1, 3) == 16.0,
                "RS-PK1", "4 for each other park, at most 24 in all");

            List<Score.RunInput> runs = Runs();
            Score.Result plain = Compute(runs);
            Check(plain.ParkValue == 0.0 && plain.ParksCounted == 0, "RS-PK2", $"no park: ParkValue {plain.ParkValue}, counted {plain.ParksCounted}");
            double old = (plain.RunsValue + plain.LiftsApplied + plain.SchoolValue) * plain.VarietyMultiplier * plain.VerticalMultiplier;
            Check(BitConverter.DoubleToInt64Bits(plain.S) == BitConverter.DoubleToInt64Bits(old), "RS-PK2", $"S {plain.S:R} != the pre-park sum {old:R}");

            List<Score.RunInput> one = WithPark(runs, 1, 2);
            Score.Result m = Compute(one);
            double want = (m.RunsValue + m.LiftsApplied + m.SchoolValue + 12.0) * m.VarietyMultiplier * m.VerticalMultiplier;
            Check(m.ParkValue == 12.0 && m.ParksCounted == 1 && Math.Abs(m.S - want) < 1e-9 && m.S > plain.S, "RS-PK3",
                $"an M park: ParkValue {m.ParkValue} (want 12), S {m.S} (want {want})");
            Check(m.RunsValue == plain.RunsValue, "RS-PK3", "a park changed the runs term");
            Score.Result two = Compute(WithPark(WithPark(runs, 0, 1), 2, 3));
            Check(two.ParkValue == 20.0 && two.ParksCounted == 2, "RS-PK3", $"an S and an L park: {two.ParkValue} (want 16 + 4)");

            List<Score.RunInput> unserved = WithPark(runs, 1, 3);
            Score.RunInput r = unserved[1];
            r.Served = false;
            unserved[1] = r;
            Score.Result u = Compute(unserved);
            Check(u.ParkValue == 0.0 && u.ParksCounted == 0, "RS-PK4", $"a park on an unserved trail counted: {u.ParkValue}");
            List<Score.RunInput> closed = WithPark(runs, 1, 3);
            r = closed[1];
            r.OpenFactor = 0.0;
            closed[1] = r;
            Score.Result c = Compute(closed);
            Check(c.ParkValue == 0.0 && c.ParksCounted == 0, "RS-PK4", $"a park on a closed trail counted: {c.ParkValue}");
            ParkLift(runs, plain, m);
        }

        private static void ParkLift(List<Score.RunInput> runs, Score.Result plain, Score.Result onePark)
        {
            const string W = "RS-PK5";
            Check(plain.ParkLiftValue == 0.0 && onePark.ParkLiftValue == 0.0, W, "a bonus without a park lift");
            double old = (onePark.RunsValue + onePark.LiftsApplied + onePark.SchoolValue + onePark.ParkValue) * onePark.VarietyMultiplier * onePark.VerticalMultiplier;
            Check(BitConverter.DoubleToInt64Bits(onePark.S) == BitConverter.DoubleToInt64Bits(old), W, $"S {onePark.S:R} != the sum without the bonus {old:R}");
            // a park lift at a trail without a park adds nothing
            Score.Result bare = Compute(WithLift(runs, 1, true, true));
            Check(bare.ParkLiftValue == 0.0 && bare.Equals(plain), W, "a park lift without a park changed the result");
            Score.Result with = Compute(WithLift(WithPark(runs, 1, 2), 1, true, true));
            double want = (with.RunsValue + with.LiftsApplied + with.SchoolValue + 12.0 + 4.0) * with.VarietyMultiplier * with.VerticalMultiplier;
            Check(with.ParkLiftValue == 4.0 && with.ParkValue == 12.0 && Math.Abs(with.S - want) < 1e-9 && !with.Equals(onePark), W,
                $"an M park with a park lift: {with.ParkValue} + {with.ParkLiftValue} (want 12 + 4), S {with.S} (want {want})");
            // once per area, and over the parks' own 24
            Score.Result all = Compute(WithLift(WithLift(WithPark(WithPark(WithPark(runs, 0, 3), 1, 3), 2, 3), 0, true, true), 2, true, true));
            Check(all.ParkValue == 24.0 && all.ParkLiftValue == 4.0, W, $"three L parks, two of them with a park lift: {all.ParkValue} + {all.ParkLiftValue} (want 24 + 4)");
            // not on a trail that does not count; built but not running = only as if open
            List<Score.RunInput> unserved = WithLift(WithPark(runs, 1, 2), 1, true, true);
            Score.RunInput r = unserved[1];
            r.Served = false;
            unserved[1] = r;
            Check(Compute(unserved).ParkLiftValue == 0.0, W, "a park lift at an unserved park trail counted");
            List<Score.RunInput> idle = WithLift(WithPark(runs, 1, 2), 1, false, true);
            Check(Compute(idle).ParkLiftValue == 0.0, W, "a park lift without power counted");
            idle[1] = Score.AsIfOpen(idle[1], true, false);
            Check(Compute(idle).ParkLiftValue == 4.0, W, "a built park lift does not count as if open");
        }

        private static List<Score.RunInput> WithLift(List<Score.RunInput> runs, int index, bool now, bool built)
        {
            var copy = new List<Score.RunInput>(runs);
            Score.RunInput r = copy[index];
            r.ParkLift = now;
            r.ParkLiftBuilt = built;
            copy[index] = r;
            return copy;
        }

        private static Score.Result Compute(List<Score.RunInput> runs)
        {
            var lifts = new List<Score.LiftInput> { new Score.LiftInput { Complete = true, Powered = true } };
            var area = new Score.AreaInput
            {
                ActiveLodges = 1,
                Efficiency = 1.0,
                Settings = new Score.ScoreSettings { K = 4, BackcountryPercent = 40, SnowGating = true },
            };
            return Score.Compute(area, runs, lifts, new List<Score.RunPart>());
        }

        private static List<Score.RunInput> Runs()
        {
            return new List<Score.RunInput>
            {
                Run(Score.BandGreen, 20000, 1150, 1000),
                Run(Score.BandBlue, 25000, 1250, 1000),
                Run(Score.BandBlue, 20000, 1250, 1050),
            };
        }

        private static Score.RunInput Run(byte band, double areaM2, double topM, double bottomM) => new Score.RunInput
        {
            Kind = Score.KindGroomed, State = Score.BandState.Rated, Band = band, AreaM2 = areaM2, Served = true, OpenFactor = 1.0,
            OpenEstimated = false, TopM = topM, BottomM = bottomM,
        };

        private static List<Score.RunInput> WithPark(List<Score.RunInput> runs, int index, int size)
        {
            var copy = new List<Score.RunInput>(runs);
            Score.RunInput r = copy[index];
            r.ParkSize = size;
            copy[index] = r;
            return copy;
        }
    }
}
