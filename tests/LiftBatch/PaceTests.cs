// PaceTests - the skier pace: the pure rules of SkiPaceRules.cs, the lap budget (SkiCarrierRules.LapBudgetFrames / LapFits) and the
// outing stays by level (SkiOutingRules.StayFrames). Where-tags `pace/PA-n`. The day simulation is PaceSimTests.cs (PD-*).
// - PA-1 the clocks: ClockRatio = 60 x 86,400 / 262,144 (19.78), FramesPerDay = SkiDayRules.TicksPerDay, LapGraceFrames =
//        SkiLiftDayRules.LastRideGraceFrames.
// - PA-2 the hidden run down: on the game clock at the level's mean pace (a 1,000 m lift: 4 game minutes blue, never under one minute),
//        faster with the level, longer with the lift, at least 5x shorter than the old mixed estimate (blue 12x) (RunDownFrames).
// - PA-3 the visible run estimate (VisibleRunFrames) by level, against a carrier skied along a straight 1,300 m spine with the real line
//        (LineOf, FitToRun, Pose, Advance) at 1/60 s: within 15 % for every level; experts faster than beginners.
// - PA-4 the lap budget: the line and its way in, plus only the part of the ride past the grace; LapFits exactly / one short / no deadline /
//        closed / wrap.
// - PA-5 the budget agrees with the line's own rule: a lap that fits boards by the deadline and its ride ends within the grace
//        (SkiLiftDayRules.MayBoard), over 20,000 random cases.
// - PA-6 the hidden glide stops at the spine entry and never moves back.
// - PA-8 the last run (SkiPaceRules.AtTop): a skier at the top before its deadline skis down when the run ends within half an hour past
//        it; at or past the deadline, or past the grace, the hidden way home; every old lap is still a lap.
// - PA-7 outing stays by level: inside each level's band, the means rise with the level, the two-argument form is the blue band, every
//        band inside StayMinHours..StayMaxHours.
// - PA-SRC source pins: the carriers' bottom and transfer use LapFits / LapBudgetFrames, the move job advances a hidden skier at
//        HiddenRate, the hidden lap runs HiddenRunFrames by level, the top estimate VisibleRunFrames, the outing stay its level.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class PaceTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Clocks();
            HiddenRun();
            VisibleRun();
            Budget();
            BudgetAgreesWithLine();
            HiddenGlide();
            LastRun();
            Stays();
            Sources();
        }

        private static void Clocks()
        {
            const string W = "pace/PA-1";
            s_Check(math.abs(SkiPaceRules.ClockRatio - 60.0 * 86400.0 / 262144.0) < 1e-3, W, "ClockRatio " + SkiPaceRules.ClockRatio);
            s_Check(SkiPaceRules.FramesPerDay == SkiDayRules.TicksPerDay && SkiPaceRules.FramesPerDay == SkiLiftDayRules.FramesPerDay, W,
                    "FramesPerDay = SkiDayRules.TicksPerDay");
            s_Check(SkiCarrierRules.LapGraceFrames == SkiLiftDayRules.LastRideGraceFrames, W, "LapGraceFrames = LastRideGraceFrames");
            s_Check(SkiPaceRules.HiddenRate >= 10f, W, "a hidden glide runs on the game clock");
        }

        private static void HiddenRun()
        {
            const string W = "pace/PA-2";
            const double FramesPerMinute = SkiDayRules.FramesPerHour / 60.0;
            uint blue = SkiPaceRules.HiddenRunFrames(1000f, SkiCarrierRules.TierBlue);
            double blueMin = blue / FramesPerMinute;
            s_Check(blueMin > 3.5 && blueMin < 4.5, W, $"1,000 m blue: {blueMin:F1} game minutes (1,300 m at 20 km/h = 234 s)");
            for (byte t = 1; t < SkiCarrierRules.TierCount; t++)
                s_Check(SkiPaceRules.HiddenRunFrames(1000f, t) < SkiPaceRules.HiddenRunFrames(1000f, (byte)(t - 1)), W, $"level {t} runs down faster than {t - 1}");
            s_Check(SkiPaceRules.HiddenRunFrames(1500f, 1) > SkiPaceRules.HiddenRunFrames(800f, 1), W, "a longer lift, a longer run");
            s_Check(SkiPaceRules.HiddenRunFrames(0f, 3) == SkiPaceRules.MinHiddenRunFrames && SkiPaceRules.HiddenRunFrames(-5f, 0) ==
                    SkiPaceRules.MinHiddenRunFrames, W, "never under one game minute");
            s_Check(SkiPaceRules.HiddenRunFrames(1000f, 9) == SkiPaceRules.HiddenRunFrames(1000f, 3), W, "a level past double black clamps");
            for (byte t = 0; t < SkiCarrierRules.TierCount; t++)
                s_Check(SkiPaceRules.HiddenRunFrames(1000f, t) * 5u < SkiLiftDayRules.RunDownFrames(1000f), W,
                        $"level {t}: hidden {SkiPaceRules.HiddenRunFrames(1000f, t)} frames, 5x under the old {SkiLiftDayRules.RunDownFrames(1000f)}");
        }

        /// <summary>A straight spine along +z, half width <paramref name="half"/>.</summary>
        private static UniformSpine Straight(float lengthM, float half)
        {
            int n = (int)(lengthM / 2f) + 1;
            var pos = new float2[n];
            var tan = new float2[n];
            var hw = new float[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = new float2(0f, i * 2f);
                tan[i] = new float2(0f, 1f);
                hw[i] = half;
            }
            return new UniformSpine(pos, tan, hw, 2f);
        }

        private static void VisibleRun()
        {
            const string W = "pace/PA-3";
            const float Lift = 1000f;
            float runM = Lift * SkiLiftDayRules.RunDetour;
            UniformSpine spine = Straight(runM, 16f);
            double[] mean = new double[SkiCarrierRules.TierCount];
            for (byte t = 0; t < SkiCarrierRules.TierCount; t++)
            {
                double sum = 0;
                const int Skiers = 24;
                for (int k = 0; k < Skiers; k++)
                {
                    uint hash = (uint)(k + 1) * 2654435761u + t;
                    SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(t, hash), SkiCarrierRules.UsableRef(spine.Half));
                    var path = new SkiPath { SStart = 0f, SEnd = spine.LengthM, GlideFrom = new float2(0f, -1f), GlideLen = 1f, OutTo = float2.zero, OutLen = 0f };
                    float s = path.Begin;
                    int frames = 0;
                    while (s < path.Finish && frames < 1000000)
                    {
                        SkiPose p = SkiCarrierRules.Pose(ref spine, line, path, s);
                        s = SkiCarrierRules.Advance(s, 1f / 60f, p);
                        frames++;
                    }
                    sum += frames + SkiCarrierRules.LapOverheadS * 60.0;   // the estimate holds the glide-in and lead-out too
                }
                mean[t] = sum / Skiers;
                uint est = SkiPaceRules.VisibleRunFrames(Lift, t);
                double ratio = est / mean[t];
                s_Check(ratio > 0.85 && ratio < 1.15, W, $"level {t}: estimate {est} frames vs skied {mean[t]:F0} (x{ratio:F2})");
            }
            s_Check(mean[3] < mean[1] && mean[1] < mean[0], W, "experts ski the run faster than beginners");
        }

        private static void Budget()
        {
            const string W = "pace/PA-4";
            uint shortLift = SkiCarrierRules.LapBudgetFrames(60f, 400f, 5f);   // ride 80 s: inside the grace
            s_Check(shortLift == (uint)((60f + SkiCarrierRules.LapOverheadS) * 60f), W, "a short ride adds nothing: " + shortLift);
            uint longFg = SkiCarrierRules.LapBudgetFrames(0f, 1315f, 2.5f);   // ride 526 s = 31,560 frames
            uint ride = (uint)math.ceil(1315f / 2.5f * 60f);
            s_Check(math.abs((long)longFg - (SkiCarrierRules.LapOverheadS * 60L + ride - SkiCarrierRules.LapGraceFrames)) <= 1, W,
                    $"a 2.9 h ride needs the part past the grace before the deadline: {longFg}");
            const uint now = 1000000u, b = 5000u;
            s_Check(SkiCarrierRules.LapFits(now, now + b, true, b, true) == BottomChoice.AnotherLap, W, "exactly enough: lap");
            s_Check(SkiCarrierRules.LapFits(now, now + b - 1, true, b, true) == BottomChoice.GoHome, W, "one frame short: home");
            s_Check(SkiCarrierRules.LapFits(now, now + 100 * b, false, b, true) == BottomChoice.GoHome, W, "no deadline: home");
            s_Check(SkiCarrierRules.LapFits(now, now + 100 * b, true, b, false) == BottomChoice.GoHome, W, "lift closed: home");
            s_Check(SkiCarrierRules.LapFits(now, now - 5, true, 0u, true) == BottomChoice.GoHome, W, "deadline passed: home");
            uint wrap = uint.MaxValue - 100u;
            s_Check(SkiCarrierRules.LapFits(wrap, unchecked(wrap + b + 10u), true, b, true) == BottomChoice.AnotherLap, W, "wrap: lap");
            // the old rule wanted the whole lap plus the half hour: the new one fits a lap the old one sent home
            uint lap = SkiCarrierRules.LapFrames(60f, 1000f, 5f, 1300f, 8.9f);
            uint left = SkiCarrierRules.LapBudgetFrames(60f, 1000f, 5f) + 100u;
            s_Check(SkiCarrierRules.AtBottom(now, now + left, true, lap, true) == BottomChoice.GoHome &&
                    SkiCarrierRules.LapFits(now, now + left, true, SkiCarrierRules.LapBudgetFrames(60f, 1000f, 5f), true) == BottomChoice.AnotherLap,
                    W, "the last chair: a lap the old rule sent home");
        }

        private static void BudgetAgreesWithLine()
        {
            const string W = "pace/PA-5";
            var rnd = new System.Random(138);
            int bad = 0, fits = 0;
            for (int i = 0; i < 20000; i++)
            {
                uint now = (uint)rnd.Next(1, int.MaxValue / 2);
                float wait = (float)(rnd.NextDouble() * 1200.0), len = 100f + (float)(rnd.NextDouble() * 2400.0);
                float speed = rnd.Next(4) switch { 0 => 2.5f, 1 => 5f, 2 => 5.5f, _ => 10f };
                uint deadline = now + (uint)rnd.Next(0, 80000);
                uint budget = SkiCarrierRules.LapBudgetFrames(wait, len, speed);
                if (SkiCarrierRules.LapFits(now, deadline, true, budget, true) != BottomChoice.AnotherLap)
                    continue;
                fits++;
                uint board = now + (uint)math.ceil((wait + SkiCarrierRules.LapOverheadS) * 60f);
                uint rideF = SkiLiftDayRules.RideFrames(len, speed);
                // one frame of rounding either way
                if (!SkiLiftDayRules.MayBoard(board - 1u, deadline, rideF > 0 ? rideF - 1u : 0u))
                    bad++;
            }
            s_Check(bad == 0 && fits > 1000, W, $"{fits} laps that fit all board by the deadline with the ride inside the grace ({bad} do not)");
        }

        private static void HiddenGlide()
        {
            const string W = "pace/PA-6";
            s_Check(SkiPaceRules.HiddenGlideS(10f, 300f, 50f) == 50f, W, "a hidden glide stops at the entry");
            s_Check(SkiPaceRules.HiddenGlideS(10f, 40f, 50f) == 40f, W, "short of the entry: as advanced");
            s_Check(SkiPaceRules.HiddenGlideS(50f, 60f, 50f) == 60f, W, "at or past the entry: as advanced (a transfer has no entry)");
        }

        private static void LastRun()
        {
            const string W = "pace/PA-8";
            const uint dl = 2000000u, run = 6000u, g = SkiPaceRules.LastRunGraceFrames;
            s_Check(SkiPaceRules.LastRunGraceFrames == SkiLiftDayRules.AfterCloseHomeFrames, W, "the grace is the half hour of the way home");
            s_Check(SkiPaceRules.AtTop(dl - run - 10u, dl, run, true) == TopExit.Lap, W, "a run that ends before the deadline: lap");
            s_Check(SkiPaceRules.AtTop(dl - 100u, dl, 5000u, true) == TopExit.Lap, W, "the last chair: the last run ends inside the grace");
            s_Check(SkiPaceRules.AtTop(dl - 1u, dl, g + 5u, true) == TopExit.Leave, W, "a run past the grace: the hidden way home");
            s_Check(SkiPaceRules.AtTop(dl, dl, 10u, true) == TopExit.Leave && SkiPaceRules.AtTop(dl + 50u, dl, 10u, true) == TopExit.Leave, W,
                    "at or past the deadline (a reload after the closing reads now): home");
            s_Check(SkiPaceRules.AtTop(dl - run - 10u, dl, run, false) == TopExit.Leave, W, "lodge gone: home");
            uint wrap = uint.MaxValue - 50u;
            s_Check(SkiPaceRules.AtTop(wrap, unchecked(wrap + 100u), 200u, true) == TopExit.Lap, W, "wrap-safe");
            for (uint t = dl - 3u * run; t < dl + 10u; t += 97u)
                if (SkiLiftDayRules.DayTop(t, dl, run, true) == TopExit.Lap && SkiPaceRules.AtTop(t, dl, run, true) != TopExit.Lap)
                {
                    s_Check(false, W, "every lap of the old rule is a lap of the new one");
                    break;
                }
        }

        private static void Stays()
        {
            const string W = "pace/PA-7";
            double perHour = SkiDayRules.FramesPerHour;
            double prevMean = 0;
            for (byte t = 0; t < SkiCarrierRules.TierCount; t++)
            {
                double lo = SkiOutingRules.StayMinByTier[t], hi = SkiOutingRules.StayMaxByTier[t], sum = 0;
                bool inBand = true;
                for (uint c = 1; c <= 2000; c++)
                {
                    double h = SkiOutingRules.StayFrames(c * 2654435761u, 740000u, t) / perHour;
                    inBand &= h >= lo - 1.0 / perHour && h <= hi + 1e-6;   // floored to a whole frame
                    sum += h;
                }
                double mean = sum / 2000;
                s_Check(inBand, W, $"level {t}: every stay in {lo}-{hi} h");
                s_Check(lo >= SkiOutingRules.StayMinHours && hi <= SkiOutingRules.StayMaxHours, W, $"level {t}: inside the overall band");
                s_Check(mean > prevMean, W, $"level {t}: mean stay {mean:F2} h above the level below ({prevMean:F2})");
                prevMean = mean;
            }
            s_Check(SkiOutingRules.StayFrames(77u, 9u) == SkiOutingRules.StayFrames(77u, 9u, 1), W, "the two-argument stay is the blue one");
            s_Check(SkiOutingRules.StayFrames(77u, 9u, 200) == SkiOutingRules.StayFrames(77u, 9u, 3), W, "a level past double black clamps");
        }

        private static void Sources()
        {
            const string W = "pace/PA-SRC";
            string Read(string rel) => File.ReadAllText(CatalogTests.RepoFile(rel));
            string graph = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs");
            string sys = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.cs");
            string spread = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.Spread.cs");
            string day = Read("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs");
            string outings = Read("mod/SkiResortMod/Systems/SkiRiderSystem.Outings.cs");
            s_Check(graph.Contains("SkiCarrierRules.LapFits(now, deadline, hasDeadline, accepts ? LapBudgetAt(bottom)") &&
                    !graph.Contains("SkiCarrierRules.AtBottom("), W, "a run's end decides by LapFits");
            s_Check(graph.Contains("SkiCarrierRules.LapBudgetFrames(waitS, liftLen, speed)") && spread.Contains("SkiCarrierRules.LapBudgetFrames(v.WaitS"),
                    W, "a transfer and a lift move budget by LapBudgetFrames");
            s_Check(sys.Contains("float dts = c.Hidden != 0 ? DtS * HiddenRate : DtS;") && sys.Contains("HiddenRate = SkiPaceRules.HiddenRate,") &&
                    sys.Contains("SkiPaceRules.HiddenGlideS(c.S, s, c.Path.SStart)"), W, "the move job: a hidden skier on the game clock, shown at the entry");
            s_Check(day.Contains("uint run = SkiPaceRules.HiddenRunFrames(LengthOf(loop), TierOfCitizen(r.Citizen));") &&
                    day.Contains("SkiPaceRules.AtTop(m_Simulation.frameIndex, r.Deadline, SkiPaceRules.VisibleRunFrames(LengthOf(loop), TierOfCitizen(r.Citizen))"),
                    W, "the top: the last-run rule, the hidden run and the estimate by level");
            s_Check(sys.Contains("SkiCarrierRules.Advance(c.S, c.S >= c.Path.Begin ? dts : DtS, here)"), W, "the unload stagger keeps the shown rate");
            s_Check(outings.Contains("SkiOutingRules.StayFrames(CitizenHash(citizen), EntryDayNow(), TierOfCitizen(citizen))"), W, "the outing stay by level");
        }
    }
}
