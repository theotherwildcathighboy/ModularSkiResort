// AvalancheMorningTests - the player's choice of an avalanche morning (AvalancheMorningRules.cs).
//   AV-M1  the saved choice holds on its own day only
//   AV-M2  when a blast opens the trails, and when it is offered
//   AV-M3  which choice follows which; a blast is final
//   AV-M4  the until frames: no choice changes nothing, a blast never opens a trail later, closed and back gives the waiting time
//   AV-M5  a blast and the hourly pass: the pass of the same day keeps the choice, the next morning decides anew
//   AV-M6  source gates: the numbers the UI reads, one charge, the blast never with people on the trail

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AvalancheMorningTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static uint At(double hours) => (uint)math.round(hours * AvalancheRules.FramesPerHour);
        private static bool Near(double a, double b, double eps = 1e-3) => Math.Abs(a - b) <= eps;
        private static double HourOf(int until, double hour, uint now) => hour + (int)((uint)until - now) / AvalancheRules.FramesPerHour;

        public static void Run(Func<bool, string, string, bool> check)
        {
            const MorningChoice None = MorningChoice.None, Blast = MorningChoice.Blast, Closed = MorningChoice.Closed, Wait = MorningChoice.Wait, Bare = MorningChoice.NoPatrol;
            foreach (MorningChoice c in new[] { Blast, Closed, Wait })
            {
                int saved = AvalancheMorningRules.Pack(24312, c);
                check(AvalancheMorningRules.ChoiceOf(saved, 24312) == c && AvalancheMorningRules.ChoiceOf(saved, 24313) == None && AvalancheMorningRules.ChoiceOf(saved, 24311) == None,
                    "AV-M1", c + " is not read back on its day only");
            }
            check(AvalancheMorningRules.ChoiceOf(0, 24312) == None, "AV-M1", "an empty value is a choice");

            check(Near(AvalancheMorningRules.BlastOpenHour(5.0), 9.0) && Near(AvalancheMorningRules.BlastOpenHour(8.0), 9.0) && Near(AvalancheMorningRules.BlastOpenHour(8.5), 9.5) &&
                  Near(AvalancheMorningRules.BlastOpenHour(9.02), 10.0833), "AV-M2", "a blast does not open at 09:00, or one hour later in whole 5 minutes");
            check(AvalancheMorningRules.BlastHelps(6.0, 10.8) && AvalancheMorningRules.BlastHelps(9.0, 10.8) && !AvalancheMorningRules.BlastHelps(9.5, 10.8) &&
                  AvalancheMorningRules.BlastHelps(14.0, 22.0), "AV-M2", "a blast is offered when it does not help, or not offered when it does");
            check(AvalancheMorningRules.InWindow(5.0) && !AvalancheMorningRules.InWindow(4.99) && !AvalancheMorningRules.InWindow(16.5), "AV-M2", "the message does not stand from 05:00 until the lifts close");
            check(AvalancheMorningRules.Cost(3) == 4500 && AvalancheMorningRules.Cost(0) == 0, "AV-M2", "the price is not 1,500 a trail");

            string can = "";
            foreach (MorningChoice was in new[] { None, Blast, Closed, Wait, Bare })
                foreach (MorningChoice next in new[] { None, Blast, Closed, Wait, Bare })
                    if (AvalancheMorningRules.CanChoose(was, next, true))
                        can += was + ">" + next + " ";
            check(can == "None>Blast None>Closed None>Wait Closed>Blast Closed>Wait Wait>Blast Wait>Closed ", "AV-M3", "wrong choices: " + can);
            check(!AvalancheMorningRules.CanChoose(None, Blast, false) && AvalancheMorningRules.CanChoose(None, Closed, false), "AV-M3", "a blast that does not help can be chosen");

            uint now = At(1000.0);
            foreach (double hour in new[] { 5.0, 6.3, 8.9, 9.6 })
            {
                double wait = AvalancheRules.MorningOpenHour(0.5, 0.5, false);   // 11:00
                int until = AvalancheRules.FrameIn(now, wait - hour);
                check(AvalancheMorningRules.UntilFrame(None, Wait, until, wait, hour, now) == until, "AV-M4", "to wait moves the opening at " + hour);
                int blast = AvalancheMorningRules.UntilFrame(None, Blast, until, wait, hour, now);
                check(Near(HourOf(blast, hour, now), Math.Max(9.0, AvalancheMorningRules.BlastOpenHour(hour))) && blast < until, "AV-M4", "a blast at " + hour + " does not open sooner");
                int closed = AvalancheMorningRules.UntilFrame(None, Closed, until, wait, hour, now);
                check(Near(HourOf(closed, hour, now), 22.0), "AV-M4", "stay closed at " + hour + " does not last until 22:00");
                check(Near(HourOf(AvalancheMorningRules.UntilFrame(Closed, Wait, closed, wait, hour, now), hour, now), wait), "AV-M4", "closed and back to wait changes the opening");
                check(Near(HourOf(AvalancheMorningRules.UntilFrame(Closed, Blast, closed, wait, hour, now), hour, now), AvalancheMorningRules.BlastOpenHour(hour)), "AV-M4", "a blast after closed opens at a wrong hour");
            }
            int soon = AvalancheRules.FrameIn(now, 0.4);
            check(AvalancheMorningRules.UntilFrame(None, Blast, soon, 10.4, 10.0, now) == soon, "AV-M4", "a blast makes a trail wait longer that opens in minutes");
            check(AvalancheMorningRules.UntilFrame(Closed, Wait, AvalancheRules.FrameIn(now, 9.0), 11.0, 13.0, now) == 0, "AV-M4", "back from closed after the waiting time does not open at once");

            // The hourly pass over a trail with a choice, at H 0.6 through the day, then the next morning
            var s = new HazardState { DayKey = 9, ArmFrame = 0 };
            uint day = At(2400.0);
            s = AvalancheRules.Step(s, 0.6, 0.6, true, day + At(5.0), 5.0, 10);
            check(AvalancheRules.ReasonOf(s, day + At(5.0)) == HazardReason.Control, "AV-M5", "no control at 05:00 with H 0.6");
            HazardState left = s, blasted = s, held = s;
            blasted.UntilFrame = AvalancheMorningRules.UntilFrame(None, Blast, s.UntilFrame, 11.2, 5.5, day + At(5.5));
            held.UntilFrame = AvalancheMorningRules.UntilFrame(None, Closed, s.UntilFrame, 11.2, 5.5, day + At(5.5));
            for (int h = 6; h < 24; h++)
            {
                uint f = day + At(h);
                left = AvalancheRules.Step(left, 0.6, 0.6, true, f, h, 10);
                blasted = AvalancheRules.Step(blasted, 0.6, 0.6, true, f, h, 10);
                held = AvalancheRules.Step(held, 0.6, 0.6, true, f, h, 10);
                bool open = AvalancheRules.ReasonOf(left, f) == HazardReason.None, openB = AvalancheRules.ReasonOf(blasted, f) == HazardReason.None, openC = AvalancheRules.ReasonOf(held, f) == HazardReason.None;
                check(open == h >= 12 && openB == h >= 9 && openC == h >= 22, "AV-M5", $"at {h}:00 the trail is open {open} without a choice, {openB} after a blast, {openC} after stay closed");
            }
            held = AvalancheRules.Step(held, 0.6, 0.6, true, day + At(29.0), 5.0, 11);
            check(held.DayKey == 11 && Near(HourOf(held.UntilFrame, 5.0, day + At(29.0)), 11.2), "AV-M5", "the next morning does not decide anew after stay closed");

            Sources(check);
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string morning = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Morning.cs"));
            int pay = morning.IndexOf("!PayBlast(sign, row.Cost)", StringComparison.Ordinal), write = morning.IndexOf("hz.WithState(s)", StringComparison.Ordinal);
            check(pay > 0 && write > pay && morning.IndexOf("PayBlast(sign, row.Cost)", pay + 20, StringComparison.Ordinal) < 0, "AV-M6", "a blast is not paid once before the trails change");
            check(morning.Contains("m_Carriers.CarriersOn(trail) != 0"), "AV-M6", "a blast does not wait for the people on the trail");
            foreach (string no in new[] { "FlagDebris", "WithDebris", "DestroyBuilding", "RoadDebrisFor", "HurtSkiers" })
                check(!morning.Contains(no), "AV-M6", "a blast does harm: " + no);
        }
    }
}
