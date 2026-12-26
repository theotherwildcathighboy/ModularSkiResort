// The Resort Planner's plans to pick from (PlanChoiceRules, PlanChoiceMap). Test groups:
// - a hand-made plan with three lifts: the way to a lift up the mountain, the way down over another lift's trail, the switches
// - scans of the synthetic regions: every plan stands on its own (ChoiceCheck, its own walk over the graph), the sizes differ
// - no plan, one lift: no choice between sizes

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        private static void ChoiceTests()
        {
            Check(PlanChoiceRules.Of(null).Length == 0 && PlanChoiceRules.Of(new AutoPlanResult { Status = AutoPlanStatus.NoRuns }).Length == 0, "choices", "no plan: no choice");
            HandMadeChoices();
            int three = 0, plans = 0;
            foreach (V2Case c in V2Fixtures.Synthetic().Take(6))
            {
                var job = new QuickRunsScanJob(JobInput(c.Snap(), c.Region), null, null, null, "choices");
                job.Run();
                if (job.Result?.Resort == null)
                    continue;
                plans++;
                three += job.Choices.Length == 3 ? 1 : 0;
                string w = "choices " + c.Id;
                CheckChoices(job.Result, job.Choices, w);
                Check(job.ChoicesMs < 100, w, $"{job.ChoicesMs:F1} ms for the choices");
                foreach (PlanChoice p in job.Choices)
                {
                    Check(p.Map != null && p.Map.Length == PlanChoiceMap.Paths, w, "a plan without its map");
                    Check(p.Map.All(d => d.Length == 0 || d[0] == 'M') && p.Map[PlanChoiceMap.Lifts].Count(ch => ch == 'M') == p.LiftCount, w, "one line per lift on the map");
                    Check(p.Map.Sum(d => d.Length) < 12000, w, $"the map has {p.Map.Sum(d => d.Length)} characters");
                }
            }
            Check(plans >= 3 && three >= 1, "choices", $"{three} of {plans} synthetic plans give three sizes");
            Console.WriteLine($"REPORT choices: {three} of {plans} synthetic plans give three sizes");
        }

        /// <summary>What holds for the plans of any result.</summary>
        private static void CheckChoices(AutoPlanResult r, PlanChoice[] list, string w)
        {
            Check(list.Length >= 1 && list[list.Length - 1].Size == PlanSize.Whole && list[list.Length - 1].Runs.All(x => x) && list[list.Length - 1].Lifts.All(x => x), w,
                "the last plan is not the whole mountain");
            bool[] all = ChoiceCheck.Reached(r, list[list.Length - 1], out bool[] _);
            for (int i = 0; i < list.Length; i++)
            {
                PlanChoice c = list[i];
                string where = w + " " + c.Size;
                bool[] reached = ChoiceCheck.Reached(r, c, out bool[] liftOk);
                if (c.Size != PlanSize.Whole)
                {
                    Check(Enumerable.Range(0, c.Lifts.Length).All(l => !c.Lifts[l] || liftOk[l]), where, "a lift skiers of this plan do not reach");
                    Check(Enumerable.Range(0, c.Runs.Length).All(k => !c.Runs[k] || reached[k] || !all[k]), where, "a trail skiers of this plan do not reach");
                    Check(ChoiceCheck.OpenEnds(r, c) == 0, where, $"{ChoiceCheck.OpenEnds(r, c)} trail(s) end where the plan does not go on");
                }
                Check(c.Trails == c.Count.Sum() && c.LiftCount == c.Lifts.Count(x => x) && c.EuGreen <= c.Count[1], where, "the counts do not add up");
                if (i > 0)
                {
                    PlanChoice s = list[i - 1];
                    Check(c.Size > s.Size && c.LiftCount > s.LiftCount && c.Price >= s.Price * PlanChoiceRules.StepRatio && c.Trails >= s.Trails * PlanChoiceRules.TrailRatio, where,
                        $"hardly larger than {s.Size}: {s.LiftCount} to {c.LiftCount} lifts, {s.Trails} to {c.Trails} trails, {s.Price} to {c.Price}");
                    Check(Enumerable.Range(0, c.Runs.Length).All(k => c.Runs[k] || !s.Runs[k]) && Enumerable.Range(0, c.Lifts.Length).All(l => c.Lifts[l] || !s.Lifts[l]), where,
                        $"does not hold all of {s.Size}");
                }
                var offLifts = new HashSet<uint>();
                var offIds = new HashSet<int> { 12345 };
                var keepIds = new HashSet<int> { 12345 };
                PlanChoiceRules.Toggles(r, c, offLifts, offIds, keepIds);
                var none = new HashSet<uint>();
                Check(Enumerable.Range(0, c.Runs.Length).All(k => c.Runs[k] == QuickRunsPlanRules.RunOn(r, k, none, offLifts, offIds, keepIds)), where, "the switches show another plan");
                Check(Enumerable.Range(0, c.Lifts.Length).All(l => c.Lifts[l] == QuickRunsPlanRules.LiftOn(r.Resort, l, none, offLifts)), where, "the switches show other lifts");
                Check(PlanChoiceRules.Untouched(r, c, none, offLifts, offIds, keepIds), where, "a fresh pick reads as changed by the player");
                offIds.Add(r.Runs[Array.IndexOf(c.Runs, true)].Id);
                Check(!PlanChoiceRules.Untouched(r, c, none, offLifts, offIds, keepIds), where, "a trail left out is not seen as a change");
            }
        }

        /// <summary>Lift 0 from the valley with four trails, lift 1 from the end of trail 4 up the mountain, lift 2 from the valley. Trail 5 of
        /// lift 1 ends on trail 7 of lift 2, the only way down from there.</summary>
        private static void HandMadeChoices()
        {
            AutoRun Run(int id, SlopeBand band, float len, bool toBase) => new AutoRun
            {
                Id = 100 + id, Band = band, Kind = RunKind.Groomed, LengthM = len, AreaM2 = len * 40f, TouchesBase = toBase, RatingGrade = 0.1f,
                Ring = new[] { new float2(0, 0), new float2(10, 0), new float2(0, 10) }, Centerline = new[] { new float2(id * 50, 900), new float2(id * 50, 0) },
            };
            var r = new AutoPlanResult { Status = AutoPlanStatus.Ok };
            r.Runs.AddRange(new[]
            {
                Run(0, SlopeBand.Green, 900, true), Run(1, SlopeBand.Green, 800, true), Run(2, SlopeBand.Blue, 900, true), Run(3, SlopeBand.Black, 700, true),
                Run(4, SlopeBand.Black, 300, false), Run(5, SlopeBand.Blue, 900, false), Run(6, SlopeBand.Blue, 950, false),
                Run(7, SlopeBand.Green, 1200, true), Run(8, SlopeBand.DoubleBlack, 700, true), Run(9, SlopeBand.DoubleBlack, 750, true), Run(10, SlopeBand.DoubleBlack, 760, true),
            });
            PlanLift Lift(int id, float x, float z, int pad, long cost) => new PlanLift
            {
                Id = id, Key = 70u + (uint)id, Origin = LiftOrigin.Proposed, Pod = -1, Bottom = new float3(x, 0, z), Top = new float3(x, 200, z + 900), BottomPad = pad, Cost = cost,
            };
            const int L = 3, A = 11, Entry = 2 * L, Exit = Entry + A;
            var g = new List<PlanEdge>();
            void Top(int lift, params int[] runs) { foreach (int i in runs) g.Add(new PlanEdge { From = lift, To = Entry + i, Run = i }); }
            Top(0, 0, 1, 2, 3, 4);
            Top(1, 5, 6);
            Top(2, 7, 8, 9, 10);
            g.Add(new PlanEdge { From = Exit + 4, To = L + 1 });       // trail 4 ends at lift 1
            g.Add(new PlanEdge { From = Exit + 5, To = Entry + 7 });   // trail 5 goes on as trail 7
            g.Add(new PlanEdge { From = Exit + 6, To = L + 1 });       // trail 6 goes back to lift 1
            r.Resort = new ResortPlan
            {
                Pads = new[] { new PlanPad { Id = 0, IsBase = true }, new PlanPad { Id = 1 } },
                Lifts = new[] { Lift(0, 0, 0, 0, 200000), Lift(1, 2000, 600, 1, 150000), Lift(2, 5000, 0, 0, 900000) },
                RunLift = new[] { 0, 0, 0, 0, 0, 1, 1, 2, 2, 2, 2 }, RunPod = Enumerable.Repeat(-1, A).ToArray(), Graph = g.ToArray(),
            };
            PlanChoice[] list = PlanChoiceRules.Of(r);
            CheckChoices(r, list, "choices by hand");
            Check(list.Length == 3 && list[0].Size == PlanSize.First && list[1].Size == PlanSize.Growing, "choices by hand", $"{list.Length} plan(s), want three");
            if (list.Length != 3)
                return;
            Check(list[0].Lifts[0] && list[0].LiftCount == 1 && list[0].Trails == 4 && list[0].Runs[0] && list[0].Runs[1] && list[0].Runs[2] && !list[0].Runs[4], "choices by hand",
                "First: the cheap valley lift with its four easiest trails, without the trail to a lift it does not have");
            Check(list[1].Lifts[1] && !list[1].Lifts[2] && list[1].Runs[4], "choices by hand", "Growing: the lift up the mountain, with the trail that leads to it");
            Check(!list[1].Runs[5] || list[1].Runs[7], "choices by hand", "a trail that goes on as another lift's trail takes that one along");
            Check(!list[1].Runs[8] && !list[1].Runs[9], "choices by hand", "the trails of a lift that is not in the plan stay out");
            // one lift: nothing smaller stands beside the whole
            r.Resort.Lifts = new[] { r.Resort.Lifts[0] };
            r.Resort.RunLift = new[] { 0, 0, 0, 0 };
            r.Resort.RunPod = new[] { -1, -1, -1, -1 };
            r.Runs.RemoveRange(4, A - 4);
            r.Resort.Graph = Enumerable.Range(0, 4).Select(i => new PlanEdge { From = 0, To = 2 + i, Run = i }).ToArray();
            list = PlanChoiceRules.Of(r);
            Check(list.Length == 1 && list[0].Size == PlanSize.Whole && list[0].Trails == 4, "choices by hand", "one lift: only the whole plan");
        }
    }
}
