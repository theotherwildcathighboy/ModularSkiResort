// Tests for SpecialtyRules.cs (what a ski area is known for). Oracles are literal hand values.
//   SP-1 what each specialty needs, one below and at it; at most two, the strongest
//   SP-2 the factor: 15 % for its own guests, once, nobody less
//   SP-3 with 9 % of the season goals the whole stays below 20 % more guests
//   SP-4 every kind of closure: what stands in the area, its stars and what it is known for stay the same   SP-5 a new answer has to hold for a day
//   SP-6 the Ski Bus: its best month, a stop that stands, guests without a car, and no star needs one thing more

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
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
            var all = new GoalFacts { School = true, Green = 8, Lodges = 4, MountainLodges = 1, Blue = 1, Black = 6, VerticalM = 700.0, Lit = 3, Lifts = 9 };
            C(R.Of(all) == Bits(S.Families, S.Experts), "SP-1", "four of them: families 2.0, experts 1.2, big mountain 1.125, night 1.0: the first two");

            C(R.Of(new GoalFacts { Blue = 9, Parks = 2 }) == Bits(S.Parks) && R.Of(new GoalFacts { Blue = 9, Parks = 1 }) == 0, "SP-1", "parks: two");
            C(R.Of(new GoalFacts { Lodges = 5, MountainLodges = 2 }) == Bits(S.Lunches) && R.Of(new GoalFacts { Lodges = 4, MountainLodges = 2 }) == 0 && R.Of(new GoalFacts { Lodges = 4, MountainLodges = 4 }) == 0, "SP-1",
              "long lunches: five lodges, two without a road");
            C(R.Of(new GoalFacts { Lodges = 5, MountainLodges = 1 }) == Bits(S.Apres) && R.Of(new GoalFacts { Lodges = 4, MountainLodges = 1 }) == 0, "SP-1", "apres: four lodges by a road");
            C(R.Factor(Bits(S.Apres), true, false, false, false, false, 13.0) == 1.15 && R.Factor(Bits(S.Apres), true, false, false, false, false, 12.9) == 1.0 && R.Factor(Bits(S.Apres), true, true, false, false, false, 16.0) == 1.0, "SP-2",
              "apres: adults from 13:00 on");
            var small = new GoalFacts { Green = 4, Blue = 6, Lifts = 3, VerticalM = 200.0 };
            var tall = small;
            tall.VerticalM = 201.0;
            var few = small;
            few.Blue = 5;
            var unread = small;
            unread.VerticalM = 0.0;
            C(R.Of(small) == Bits(S.SmallHill) && R.Of(tall) == 0 && R.Of(few) == 0 && R.Of(unread) == 0, "SP-1", "a small hill: ten trails, three lifts, 200 m at most, and heights that are known");
            C(R.Factor(Bits(S.Parks), false, false, false, false, true, 10.0) == 1.15 && R.Factor(Bits(S.Parks), false, false, false, false, false, 10.0) == 1.0 &&
              R.Factor(Bits(S.SmallHill), true, false, false, true, false, 10.0) == 1.15 && R.Factor(Bits(S.SmallHill), true, false, false, false, false, 10.0) == 1.0, "SP-2", "boarders and beginners");
            C(R.Factor(Bits(S.Lunches), true, false, false, false, false, 11.0) == 1.15 && R.Factor(Bits(S.Lunches), true, false, false, false, false, 10.9) == 1.0 && R.Factor(Bits(S.Lunches), true, false, false, false, false, 15.0) == 1.0, "SP-2",
              "long lunches: from 11:00 to 15:00");

            int two = Bits(S.Families, S.Night);
            C(R.Factor(two, false, true, false, false, false, 10.0) == 1.15 && R.Factor(two, false, true, false, false, false, 18.0) == 1.15 && R.Factor(two, false, false, false, false, false, 15.0) == 1.15 &&
              R.Factor(two, false, false, false, false, false, 14.9) == 1.0 && R.Factor(two, true, false, true, false, false, 18.0) == 1.0 && R.Factor(0, true, true, true, false, false, 18.0) == 1.0, "SP-2", "families and night skiing");
            C(R.Factor(Bits(S.Experts, S.BigMountain), true, false, true, false, false, 9.0) == 1.15 && R.Factor(Bits(S.Experts, S.BigMountain), false, false, false, false, false, 9.0) == 1.0, "SP-2", "experts and tourists");

            // a crowd of 1,000: a third tourists, a quarter young, a fifth experts, two fifths beginners, a fifth in the evening and a fifth at midday, each spread evenly over the others
            foreach (int mask in new[] { two, Bits(S.ByBus, S.Families), Bits(S.ByBus, S.BigMountain), Bits(S.ByBus, S.Apres), Bits(S.SmallHill, S.Families), Bits(S.SmallHill, S.Lunches), Bits(S.SmallHill, S.Night), Bits(S.BigMountain, S.Lunches), Bits(S.Parks, S.Families), Bits(S.Apres, S.Families), Bits(S.Apres, S.SmallHill), Bits(S.Apres, S.BigMountain), Bits(S.Families, S.Experts), Bits(S.Families, S.BigMountain), Bits(S.Experts, S.BigMountain), Bits(S.Night, S.BigMountain), Bits(S.Experts, S.Night) })
            {
                double sum = 0.0;
                for (int i = 0; i < 900; i++)
                    sum += R.Factor(mask, i % 3 == 0, i / 3 % 4 == 0, i / 12 % 5 == 0, i / 12 % 5 == 1 || i / 12 % 5 == 2, i / 300 % 3 == 0 && i % 4 == 0, i / 60 % 5 == 0 ? 18.0 : i / 60 % 5 == 1 ? 12.0 : 9.0, i % 10 < 4) / 900.0;
                C(sum > 1.02 && sum * (1.0 + SeasonGoalRules.PerGoalPct * SeasonGoalRules.Slots / 100.0) < 1.20, "SP-3", $"mask {mask}: {sum:F3} on its own, below 1.20 with three goals");
            }
            Closures(C);
            Held(C);
            ByBus(C);
        }

        private enum Shut { Nothing, Danger, Control, Debris, TrailByPlayer, NoSnow, Night, Storm, Season, NoPower, PowerPending, LiftForDay, LiftNow, Lodges }

        /// <summary>Two lifts, each with two trails of its own, one of them lit, and one trail below both: 2 of 5 trails are lit. The closure takes the second lift
        /// or its trails (the whole area for snow, night, storm and season), as the score's inputs show it.</summary>
        private static GoalFacts Stands(Shut shut, out StarFacts star, out int live)
        {
            bool all = shut == Shut.NoSnow || shut == Shut.Night || shut == Shut.Storm || shut == Shut.Season;
            bool trails = all || shut == Shut.Danger || shut == Shut.Control || shut == Shut.Debris || shut == Shut.TrailByPlayer;
            var serve = new List<LiftServedRule.Lift>();
            var chords = new List<LiftServedRule.Chord>();
            var lifts = new List<SkiResortScore.LiftInput>();
            for (int i = 0; i < 2; i++)
            {
                LiftPower power = i == 0 ? LiftPower.Powered : shut == Shut.NoPower ? LiftPower.NoPower : shut == Shut.PowerPending ? LiftPower.Pending : LiftPower.Powered;
                bool day = i == 1 && shut == Shut.LiftForDay;
                chords.Add(new LiftServedRule.Chord { A = new float2(3000f * i, 0f), B = new float2(3000f * i, 1000f) });
                serve.Add(new LiftServedRule.Lift { Id = new EntityRef { Index = 7 + i, Version = 1 }, Complete = true, Power = power, TopY = 1050f, FirstChord = i, ChordCount = 1, TopXZ = chords[i].B, ClosedForDay = day });
                lifts.Add(new SkiResortScore.LiftInput
                {
                    Complete = true, Powered = LiftServedRule.IsPowered(power), ClosedForDay = day, PlayerClosed = day || (i == 1 && shut == Shut.LiftNow), SeasonHeld = shut == Shut.Season,
                });
            }
            List<LiftServedRule.Lift> powered = new List<LiftServedRule.Lift>(), built = new List<LiftServedRule.Lift>();
            LiftServedRule.AllPowered(serve, powered);
            bool Served(int lift, List<LiftServedRule.Lift> by) => LiftServedRule.ServingLift(new float3(3000f * lift + 20f, 1030f, 990f), by, chords, out _) >= 0;
            bool asBuilt = LiftServedRule.AsBuilt(serve, built);
            var f = new GoalFacts();
            var now = new List<SkiResortScore.RunInput>();
            var open = new List<SkiResortScore.RunInput>();
            byte[] bands = { SkiResortScore.BandGreen, SkiResortScore.BandBlue, SkiResortScore.BandGreen, SkiResortScore.BandBlack, SkiResortScore.BandBlue };
            for (int i = 0; i < 5; i++)
            {
                int lift = i / 2 % 2;
                var run = new SkiResortScore.RunInput
                {
                    Kind = SkiResortScore.KindGroomed, Band = bands[i], AreaM2 = 40000, OpenFactor = trails && (all || lift == 1) ? 0.0 : 1.0, Served = Served(lift, serve), TopM = 1030, BottomM = 600,
                };
                now.Add(run);
                bool served = Served(lift, powered) || (asBuilt && Served(lift, built));
                open.Add(SkiResortScore.AsIfOpen(run, served, false));
                if (served)
                    ResortStarRules.AddTrail(ref f, bands[i], 1200f, true, false, i == 0 || i == 2, false);
            }
            var lodges = new List<SkiResortScore.LodgeInput> { new SkiResortScore.LodgeInput(), new SkiResortScore.LodgeInput() };
            SkiResortScore.AreaInput Area(bool gating, int n) => new SkiResortScore.AreaInput
            {
                ActiveLodges = n, Efficiency = 1.0, SchoolActive = true, Lodges = lodges.Take(n).ToList(), Settings = new SkiResortScore.ScoreSettings { K = 4, SnowGating = gating },
            };
            live = SkiResortScore.Compute(Area(true, shut == Shut.Lodges ? 1 : 2), now, lifts, null).Attraction;
            SkiResortScore.Result r = SkiResortScore.Compute(Area(false, 2), open, lifts.Select(SkiResortScore.AsBuilt).ToList(), null);
            f.School = r.SchoolActive;
            f.Lodges = r.ActiveLodges;
            f.Lifts = lifts.Count(l => l.Complete);
            f.VerticalM = r.VerticalM;
            f.Attraction = r.Attraction;
            star = new StarFacts { Lifts = f.Lifts, Lodges = f.Lodges, Trails = f.Trails, Attraction = f.Attraction, Specialties = R.Of(f), Lit = f.Lit, BestMonth = 9999, School = true, Patrol = true, Bands = 7 };
            return f;
        }

        private static void Closures(Action<bool, string, string> c)
        {
            GoalFacts all = Stands(Shut.Nothing, out StarFacts allStar, out int allLive);
            c(all.Trails == 5 && all.Lit == 2 && all.Attraction > 0 && R.Of(all) == Bits(S.Families), "SP-4", "five trails, two of them lit: a family hill, no night skiing");
            foreach (Shut shut in Enum.GetValues(typeof(Shut)))
            {
                if (shut == Shut.Nothing)
                    continue;
                GoalFacts f = Stands(shut, out StarFacts star, out int live);
                c(f.Equals(all) && star.Equals(allStar) && R.Of(f) == R.Of(all), "SP-4", $"{shut}: {f.Trails} trails, {f.Lit} lit, {f.Lifts} lifts, {f.Lodges} lodges, attraction {f.Attraction}, known for {R.Of(f)}");
                c(ResortStarRules.Earned(star, new List<StarNeed>()) == ResortStarRules.Earned(allStar, new List<StarNeed>()) &&
                  SeasonGoalRules.BuildGoal(f, SeasonGoalKind.None).Equals(SeasonGoalRules.BuildGoal(all, SeasonGoalKind.None)), "SP-4", shut + ": the same stars and the same goal to build");
                c(shut == Shut.LiftNow || live < allLive, "SP-4", $"{shut}: the closure is in the inputs, the live attraction {live} is below {allLive}");
            }
            // The rule before: with the second lift's trails left out, 1 lit trail of 3 or 2 of 4 turned into a name overnight
            c(R.Of(new GoalFacts { Blue = 4, Lit = 2 }) == Bits(S.Night) && R.Of(new GoalFacts { Blue = 5, Lit = 2 }) == 0, "SP-4", "one closed trail left out is enough to flip night skiing");
            string system = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "ResortStarSystem.cs"));
            int from = system.IndexOf("internal bool Stock(", StringComparison.Ordinal), to = system.IndexOf("private bool Facts(", StringComparison.Ordinal);
            string stock = from >= 0 && to > from ? system.Substring(from, to - from) : "";
            c(stock.Contains("view.ServedBuilt") && stock.Contains("v.BuiltResult.Attraction") &&
              !new[] { ".Open", "Input.Served", "PresaleResult", "v.Result", ".Counted", ".Powered", "FlagClosed", "FlagOpen" }.Any(stock.Contains), "SP-4", "the stock reads no open state, no power and no score of today");
        }

        private static void ByBus(Action<bool, string, string> c)
        {
            const int Now = 24340;
            StarMonth M(int key, int skiDays) => new StarMonth { Key = key, Guests = Math.Max(0, skiDays), SkiDays = skiDays };
            SkiSeasonMonthRow W(int key, int bus) => new SkiSeasonMonthRow { Key = key, Day = 100, BusGuests = bus };
            string Best(List<StarMonth> m, params SkiSeasonMonthRow[] w)
            {
                R.BusMonth(m, w.ToList(), Now, out int guests, out int pct);
                return guests + " " + pct;
            }
            var months = new List<StarMonth> { M(Now - 13, 200), M(Now - 12, 400), M(Now - 3, 1000), M(Now - 2, 300), M(Now - 1, -1), M(Now, 500) };
            c(Best(months) == "0 0" && Best(months, W(Now - 3, 240), W(Now - 2, 90)) == "240 24", "SP-6", "240 of 1,000 is 0.96 of the way, 90 of 300 is 0.9: " + Best(months, W(Now - 3, 240), W(Now - 2, 90)));
            c(Best(months, W(Now - 3, 240), W(Now - 2, 120)) == "120 40" && Best(months, W(Now - 12, 100)) == "100 25", "SP-6", "120 of 300 is 1.2; twelve months ago counts");
            c(Best(months, W(Now - 13, 200), W(Now - 1, 300), W(Now, 400), W(Now - 5, 99)) == "0 0", "SP-6", "too old, no guests, the month that runs, no month on record");
            c(Best(months, W(Now - 2, 900)) == "900 100", "SP-6", "never more than all");
            // A load in the middle of the month: its ski days start again at 0 (200 of 1,000), its guests and those by bus go on from the save
            var loaded = new List<StarMonth> { new StarMonth { Key = Now - 1, Guests = 1000, SkiDays = 200 } };
            c(Best(loaded, W(Now - 1, 140)) == "140 14" && R.Of(new GoalFacts { BusStops = 1, BusGuests = 140, BusPct = 14 }) == 0, "SP-6", "120 of 800 and 20 of 200 are 14 %, not 70 %: " + Best(loaded, W(Now - 1, 140)));
            var bus = new GoalFacts { BusStops = 1, BusGuests = 100, BusPct = 25 };
            var none = bus;
            none.BusStops = 0;
            c(R.Of(bus) == Bits(S.ByBus) && R.Of(none) == 0 && R.Of(new GoalFacts { BusStops = 1, BusGuests = 99, BusPct = 90 }) == 0 && R.Of(new GoalFacts { BusStops = 1, BusGuests = 9000, BusPct = 24 }) == 0, "SP-6", "100 guests and a quarter, and a stop that stands");
            c(R.Factor(Bits(S.ByBus), true, false, false, false, false, 10.0, true) == 1.15 && R.Factor(Bits(S.ByBus), true, true, true, true, true, 18.0) == 1.0 && R.Factor(Bits(S.Night), false, false, false, false, false, 18.0, true) == 1.15, "SP-6", "guests without a car, nobody else, and once");
            c(R.BusFactor(Bits(S.ByBus, S.Night), true) == 1.15 && R.BusFactor(Bits(S.ByBus), false) == 1.0 && R.BusFactor(Bits(S.Night, S.Families), true) == 1.0 && R.BusFactor(0, true) == 1.0, "SP-6", "a household that thinks about the bus");
            // The new name can take the place of an older one. The extras of the stars never go down with it
            var hills = new[]
            {
                new GoalFacts { School = true, Green = 2, Blue = 4, Lodges = 2 }, new GoalFacts { Blue = 9, Lit = 3 }, new GoalFacts { Blue = 4, Lit = 2 }, new GoalFacts { Blue = 9, Parks = 2 }, new GoalFacts { Blue = 9, Parks = 2, Lit = 3 }, new GoalFacts(),
                new GoalFacts { Blue = 4, Lit = 2, School = true, Green = 2, Lodges = 5, MountainLodges = 2 }, new GoalFacts { School = true, Green = 8, Lodges = 4, MountainLodges = 1, Blue = 1, Black = 6, VerticalM = 700.0, Lit = 3, Lifts = 9 },
            };
            foreach (GoalFacts hill in hills)
                foreach (int pct in new[] { 0, 25, 60, 100 })
                {
                    GoalFacts with = hill;
                    with.BusStops = 1;
                    with.BusGuests = 4000;
                    with.BusPct = pct;
                    int before = ResortStarRules.Extras(new StarFacts { Parks = hill.Parks, Lit = hill.Lit, Specialties = R.Of(hill) }), after = ResortStarRules.Extras(new StarFacts { Parks = hill.Parks, Lit = hill.Lit, Specialties = R.Of(with) });
                    c(after >= before, "SP-6", $"extras {before} -> {after} with {pct} % by bus");
                }
        }

        private static void Held(Action<bool, string, string> c)
        {
            var k = new R.Known();
            int night = Bits(S.Night);
            c(R.Hold(ref k, 0, 5000) && k.Mask == 0 && !R.Hold(ref k, 0, 9000), "SP-5", "the first answer after a load counts at once, also: nothing yet");
            c(!R.Hold(ref k, night, 10000) && !R.Hold(ref k, night, 10000 + R.HoldFrames - 1) && k.Mask == 0 && !R.Hold(ref k, 0, 10000 + R.HoldFrames) && k.Mask == 0, "SP-5", "night skiing for less than a day: nothing changes");
            c(!R.Hold(ref k, night, 400000) && R.Hold(ref k, night, 400000 + R.HoldFrames) && k.Mask == night, "SP-5", "a whole day without a break: the new name");
            c(!R.Hold(ref k, 0, 900000) && !R.Hold(ref k, Bits(S.Families), 900000 + 200000) && !R.Hold(ref k, Bits(S.Families), 900000 + R.HoldFrames) &&
              R.Hold(ref k, Bits(S.Families), 900000 + 200000 + R.HoldFrames), "SP-5", "another answer on the way starts the day again");
            var wrap = new R.Known();
            R.Hold(ref wrap, 0, uint.MaxValue - 1000);
            c(!R.Hold(ref wrap, night, uint.MaxValue - 500) && !R.Hold(ref wrap, night, 1000) && R.Hold(ref wrap, night, R.HoldFrames), "SP-5", "over the end of the frame counter");
        }
    }
}
