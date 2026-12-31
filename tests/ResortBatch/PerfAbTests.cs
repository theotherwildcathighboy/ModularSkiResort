// Tests for the bridge's on/off alternation (tools/testbridge/PerfAbRules.cs): the order of the halves, the step grid, the guard, and
// what is counted where. The perf budget gate judges the mod by these numbers.

using System;
using System.Linq;
using SkiTestBridge;

namespace ResortBatch
{
    public static class PerfAbTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "PerfAb";
            bool[] order = PerfAbRun.OnFirst(40, 7);
            check(Enumerable.Range(0, 10).All(g => order.Skip(4 * g).Take(4).Count(x => x) == 2), W, "two of every four pairs start with on");
            check(order.SequenceEqual(PerfAbRun.OnFirst(40, 7)) && !order.SequenceEqual(PerfAbRun.OnFirst(40, 8)), W, "the seed decides the order");
            check(Enumerable.Range(1, 200).Select(s => PerfAbRun.OnFirst(4, s)).Select(o => string.Concat(o.Select(x => x ? '1' : '0'))).Distinct().Count() == 6, W,
                  "all six orders of four pairs come up");
            int firstOn = Enumerable.Range(1, 2000).Count(s => PerfAbRun.OnFirst(1, s)[0]);
            check(firstOn > 850 && firstOn < 1150, W, $"on comes first in about half of the runs, got {firstOn} of 2000");

            check(PerfAbRun.OnFirst(40, 7, true).Zip(order, (a, b) => a != b).All(x => x), W, "mirrored: the opposite order of the same seed");

            // Six steps per frame; on costs 12 ms per frame more, the first frames of an on half 100 ms more, frame time drifts.
            var run = new PerfAbRun(1024, 256, 8, 3, 5000, 3f);
            uint step = 5000;
            double t = 180;
            bool on = run.WantOn;
            int sinceSwitch = 0, frames = 0;
            while (!run.Finished && frames < 100000)
            {
                step += 6;
                t += 0.01;
                run.Add(step, t + (on ? 12 : 0) + (on && sinceSwitch < 3 ? 100 : 0), 60, 900, 3f);
                sinceSwitch++;
                frames++;
                if (run.WantOn != on)
                {
                    on = run.WantOn;
                    sinceSwitch = 0;
                }
            }
            check(run.Done.Count == 16 && run.WantOn, W, "16 halves for 8 pairs, and on at the end");
            check(run.Done.Count(h => h.On) == 8 && Enumerable.Range(0, 8).All(p => run.Done[2 * p].On != run.Done[2 * p + 1].On), W, "every pair holds one half of each state");
            check(step - 5000 >= 16 * 1024 && step - 5000 < 16 * 1024 + 6, W, "the halves lie on a fixed step grid: overshoot does not add up");
            check(run.Done.All(h => Math.Abs(h.GuardSteps - 256) <= 6 && Math.Abs(h.EarlySteps + h.LateSteps - 768) <= 6 && Math.Abs(h.EarlySteps - h.LateSteps) <= 12), W,
                  "guard 256 steps, then two equal parts");
            double cost = Enumerable.Range(0, 8).Average(p =>
            {
                PerfAbHalf a = run.Done[2 * p], b = run.Done[2 * p + 1];
                double diff = (a.EarlyMs + a.LateMs) / (a.EarlySteps + a.LateSteps) - (b.EarlyMs + b.LateMs) / (b.EarlySteps + b.LateSteps);
                return a.On ? diff : -diff;
            });
            check(Math.Abs(cost - 2.0) < 0.02, W, $"12 ms per frame of six steps = 2 ms per step, without the catch-up of the switch and the drift, got {cost:F3}");
            double guard = run.Done.Where(h => h.On).Average(h => h.GuardMs / h.GuardSteps) - run.Done.Where(h => !h.On).Average(h => h.GuardMs / h.GuardSteps);
            check(guard > 2.5, W, "the catch-up shows in the guard");
            check(run.Done.All(h => h.CutFrames == 0 && h.MinLead == 60 && h.MaxRequests == 900 && !h.OffSpeed), W, "no cut frame at six steps");
            check(run.Done[0].FirstFrame == 0 && Enumerable.Range(1, 15).All(i => run.Done[i].FirstFrame == run.Done[i - 1].EndFrame) && run.Done[15].EndFrame == frames, W,
                  "every frame belongs to one half");

            var cut = new PerfAbRun(24, 0, 1, 1, 0, 3f);
            cut.Add(4, 180, 33, 5000, 3f);
            cut.Add(10, 180, -1, 0, 3f);
            cut.Add(16, 180, 50, 10, 0f);
            check(cut.Add(24, 180, 50, 10, 3f) && cut.Done[0].CutFrames == 1 && cut.Done[0].MinLead == 33 && cut.Done[0].MaxRequests == 5000 && cut.Done[0].OffSpeed, W,
                  "a frame with fewer steps, the shortest lead and a pause are kept");
            check(PerfAbRun.Lead(uint.MaxValue, 100) == -1 && PerfAbRun.Lead(149, 100) == 48 && PerfAbRun.Lead(101, 100) == 0 && PerfAbRun.Lead(90, 100) == 0, W,
                  "the lead: nothing pending, 48 steps, due now, overdue");
            bool threw = false;
            try { _ = new PerfAbRun(256, 256, 1, 1, 0, 3f); } catch (ArgumentException) { threw = true; }
            check(threw, W, "a guard as long as the half is refused");
        }
    }
}
