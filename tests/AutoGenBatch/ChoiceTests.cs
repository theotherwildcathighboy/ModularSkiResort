// The Resort Planner's plans to pick from (PlanChoiceRules, PlanChoiceMap). Test groups:
// - a hand-made plan with three lifts: the way to a lift up the mountain, the way down over another lift's trail, the switches
// - scans of the synthetic regions: every plan stands on its own (ChoiceCheck, its own walk over the graph), the sizes differ
// - no plan, one lift: no choice between sizes
// - a lift that no guest could reach is in no plan (RoadFed)
// - the player's changes (PlanChoiceRules.Changes): every lift of every plan switched, single trails, another scan, the warnings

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
            HandMadeRoads();
            HandMadeChanges();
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
                CheckSwitches(job.Result, job.Choices, w);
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

        /// <summary>Two lifts as good as each other beside the first one: Growing takes the one the build queue builds alone.</summary>
        private static void GrowingAvoidsWaits()
        {
            for (int waits = 1; waits <= 3; waits++)
            {
                AutoPlanResult r = HandMade();
                r.Runs.RemoveRange(4, r.Runs.Count - 4);
                for (int i = 4; i < 16; i++)
                    r.Runs.Add(new AutoRun { Id = 100 + i, Band = SlopeBand.Blue, Kind = RunKind.Groomed, LengthM = 900, AreaM2 = 36000, TouchesBase = true, Centerline = new[] { new float2(i * 50, 900), new float2(i * 50, 0) } });
                PlanLift[] lifts = Enumerable.Range(0, 4).Select(l => new PlanLift { Id = l, Key = 70u + (uint)l, Pod = -1, Cost = l == 0 ? 100000 : 300000, Bottom = new float3(l * 1000, 0, 0),
                    Top = new float3(l * 1000, 200, 900), HandFit = l == waits }).ToArray();
                r.Resort.Lifts = lifts;
                r.Resort.RunLift = Enumerable.Range(0, 16).Select(i => i / 4).ToArray();
                r.Resort.RunPod = Enumerable.Repeat(-1, 16).ToArray();
                r.Resort.Graph = Enumerable.Range(0, 16).Select(i => new PlanEdge { From = i / 4, To = 8 + i, Run = i }).ToArray();
                PlanChoice growing = PlanChoiceRules.Of(r).FirstOrDefault(c => c.Size == PlanSize.Growing);
                Check(growing != null && !growing.Lifts[waits] && growing.Waits == 0, "choices by hand", $"Growing takes lift {waits}, which waits for the player, and leaves one as good");
            }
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
                var none = new HashSet<uint>();
                PlanChoiceRules.Toggles(r, c, none, offLifts, offIds, keepIds);
                Check(Enumerable.Range(0, c.Runs.Length).All(k => c.Runs[k] == QuickRunsPlanRules.RunOn(r, k, none, offLifts, offIds, keepIds)), where, "the switches show another plan");
                Check(Enumerable.Range(0, c.Lifts.Length).All(l => c.Lifts[l] == QuickRunsPlanRules.LiftOn(r.Resort, l, none, offLifts)), where, "the switches show other lifts");
                Check(PlanChoiceRules.Untouched(r, c, none, offLifts, offIds, keepIds), where, "a fresh pick reads as changed by the player");
                offIds.Add(r.Runs[Array.IndexOf(c.Runs, true)].Id);
                Check(!PlanChoiceRules.Untouched(r, c, none, offLifts, offIds, keepIds), where, "a trail left out is not seen as a change");
            }
        }

        /// <summary>One lift switched in a plan: the plan still stands on its own, and a second click brings the pick back.</summary>
        private static void CheckSwitches(AutoPlanResult r, PlanChoice[] list, string w)
        {
            PlanChoice whole = list[list.Length - 1];
            bool[] all = ChoiceCheck.Reached(r, whole, out bool[] allLifts);
            foreach (PlanChoice c in list)
                for (int l = 0; l < c.Lifts.Length; l++)
                {
                    string where = $"{w} {c.Size} lift {l} {(c.Lifts[l] ? "off" : "on")}";
                    var changes = new PlanChanges();
                    bool on = PlanChoiceRules.SwitchLift(r, c, changes, l);
                    PlanChoice p = PlanChoiceRules.Changed(r, c, changes);
                    Check(on == !c.Lifts[l] && p.Lifts[l] == on, where, "the lift is not as switched");
                    Stands(r, p, all, allLifts, where);
                    Check(!on || !allLifts[l] || Enumerable.Range(0, p.Lifts.Length).All(k => p.Lifts[k] || !c.Lifts[k]), where, "a lift that comes on takes another one off");
                    if (!on)
                    {
                        PlanChoiceRules.SwitchLift(r, c, changes, l);
                        Check(ReferenceEquals(PlanChoiceRules.Changed(r, c, changes), c), where, "switched back on it is not the picked plan again");
                    }
                }
        }

        private static void Stands(AutoPlanResult r, PlanChoice p, bool[] all, bool[] allLifts, string where)
        {
            bool[] reached = ChoiceCheck.Reached(r, p, out bool[] liftOk);
            Check(Enumerable.Range(0, p.Lifts.Length).All(k => !p.Lifts[k] || liftOk[k] || !allLifts[k]), where, "a lift skiers do not reach");
            Check(Enumerable.Range(0, p.Runs.Length).All(k => !p.Runs[k] || reached[k] || !all[k]), where, "a trail skiers do not reach");
            Check(ChoiceCheck.OpenEnds(r, p) == 0, where, $"{ChoiceCheck.OpenEnds(r, p)} trail(s) end where the plan does not go on");
        }

        /// <summary>The player's changes on the hand-made plan: a lift takes what it needs, another scan keeps them, the warnings follow.</summary>
        private static void HandMadeChanges()
        {
            const string W = "changes by hand";
            AutoPlanResult r = HandMade();
            PlanChoice[] list = PlanChoiceRules.Of(r);
            CheckSwitches(r, list, W);
            PlanChoice first = list[0], whole = list[list.Length - 1];
            var changes = new PlanChanges();
            Check(PlanChoiceRules.SwitchLift(r, first, changes, 1), W, "lift 1 does not come on");
            PlanChoice p = PlanChoiceRules.Changed(r, first, changes);
            Check(p.Lifts[0] && p.Lifts[1] && !p.Lifts[2] && p.Runs[4] && p.Runs[5] && p.Runs[7] && !p.Runs[8], W, "lift 1 comes with the trail that leads to it and the way down of its own trail");
            // the lift that leads to it goes off: both are off, and both come back
            Check(!PlanChoiceRules.SwitchLift(r, first, changes, 0) && PlanChoiceRules.Changed(r, first, changes).LiftCount == 0, W, "lift 1 stays on without a way to it");
            Check(PlanChoiceRules.SwitchLift(r, first, changes, 1), W, "lift 1 does not come back");
            p = PlanChoiceRules.Changed(r, first, changes);
            Check(p.Lifts[0] && p.Lifts[1] && p.Runs[4], W, "lift 1 comes back without the lift that leads to it");
            changes.Clear();
            Check(!PlanChoiceRules.SwitchLift(r, whole, changes, 2), W, "lift 2 does not go off");
            p = PlanChoiceRules.Changed(r, whole, changes);
            Check(p.Runs[7] && !p.Runs[8] && !p.Runs[11], W, "without lift 2 its trail 7 stays as a way down, trail 8 goes, and so does trail 11 that only led to the lift");
            // single trails, on top of the lifts, and another scan of the same ground
            Check(!PlanChoiceRules.SwitchRun(r, whole, changes, 0) && PlanChoiceRules.SwitchRun(r, whole, changes, 8), W, "trail 0 goes off, trail 8 comes on without its lift");
            changes.Lifts[4711] = true;
            changes.Runs[4711] = true;
            AutoPlanResult again = HandMade();
            p = PlanChoiceRules.Changed(again, PlanChoiceRules.Of(again)[list.Length - 1], changes);
            Check(!p.Lifts[2] && !p.Runs[0] && p.Runs[8] && p.Runs[1], W, "another scan loses the player's changes");
            changes.Runs.Remove(4711);
            PlanChoiceRules.SwitchRun(r, whole, changes, 0);
            PlanChoiceRules.SwitchRun(r, whole, changes, 8);
            Check(changes.Runs.Count == 0, W, "a trail switched twice still counts as a change");
            // links as a group, one of them on again
            again.Resort.RunLift[7] = -1;
            changes.Clear();
            changes.NoLinks = true;
            Check(!PlanChoiceRules.Changed(again, whole, changes).Runs[7], W, "the links do not go off as a group");
            Check(PlanChoiceRules.SwitchRun(again, whole, changes, 7) && PlanChoiceRules.Changed(again, whole, changes).Runs[7], W, "one link does not come on again");
            // the warnings of the plan as it is switched
            const AutoPlanWarning Parts = AutoPlanWarning.CrossesCatTrack | AutoPlanWarning.Download | AutoPlanWarning.DeadEnd | AutoPlanWarning.NoWayToBottom;
            r.Warnings = AutoPlanWarning.NoBlack | Parts;
            r.Runs[8].CrossesCatTrack = true;
            Check(PlanChoiceRules.Warnings(r, whole.Lifts, whole.Runs) == r.Warnings, W, "the whole plan has the scan's warnings");
            Check(PlanChoiceRules.Warnings(r, first.Lifts, first.Runs) == AutoPlanWarning.NoBlack, W, $"First warns of {PlanChoiceRules.Warnings(r, first.Lifts, first.Runs)}");
            var runs = (bool[])whole.Runs.Clone();
            runs[7] = false;
            AutoPlanWarning open = PlanChoiceRules.Warnings(r, whole.Lifts, runs);
            Check((open & AutoPlanWarning.DeadEnd) != 0 && (open & AutoPlanWarning.CrossesCatTrack) != 0, W, "trail 5 without the trail it goes on as is no dead end");
        }

        /// <summary>Lift 0 from the valley with four trails, lift 1 from the end of trail 4 up the mountain, lift 2 from the valley. Trail 5 of
        /// lift 1 ends on trail 7 of lift 2, the only way down from there. Trail 11 of lift 0 ends at lift 2, trail 12 is too short to build.</summary>
        private static AutoPlanResult HandMade()
        {
            AutoRun Run(int id, SlopeBand band, float len, bool toBase) => new AutoRun
            {
                Id = 100 + id, Band = band, Kind = RunKind.Groomed, LengthM = len, AreaM2 = len * 40f, TouchesBase = toBase, RatingGrade = 0.1f,
                Ring = new[] { new float2(0, 0), new float2(10, 0), new float2(0, 10) }, Centerline = new[] { new float2(id * 50, len), new float2(id * 50, 0) },
            };
            var r = new AutoPlanResult { Status = AutoPlanStatus.Ok };
            r.Runs.AddRange(new[]
            {
                Run(0, SlopeBand.Green, 900, true), Run(1, SlopeBand.Green, 800, true), Run(2, SlopeBand.Blue, 900, true), Run(3, SlopeBand.Black, 700, true),
                Run(4, SlopeBand.Black, 300, false), Run(5, SlopeBand.Blue, 900, false), Run(6, SlopeBand.Blue, 950, false),
                Run(7, SlopeBand.Green, 1200, true), Run(8, SlopeBand.DoubleBlack, 700, true), Run(9, SlopeBand.DoubleBlack, 750, true), Run(10, SlopeBand.DoubleBlack, 760, true),
                Run(11, SlopeBand.Green, 1500, false), Run(12, SlopeBand.Green, 6, true),
            });
            PlanLift Lift(int id, float x, float z, int pad, long cost) => new PlanLift
            {
                Id = id, Key = 70u + (uint)id, Origin = LiftOrigin.Proposed, Pod = -1, Bottom = new float3(x, 0, z), Top = new float3(x, 200, z + 900), BottomPad = pad, Cost = cost,
            };
            const int L = 3, A = 13, Entry = 2 * L, Exit = Entry + A;
            var g = new List<PlanEdge>();
            void Top(int lift, params int[] runs) { foreach (int i in runs) g.Add(new PlanEdge { From = lift, To = Entry + i, Run = i }); }
            Top(0, 0, 1, 2, 3, 4, 11, 12);
            Top(1, 5, 6);
            Top(2, 7, 8, 9, 10);
            g.Add(new PlanEdge { From = Exit + 4, To = L + 1 });       // trail 4 ends at lift 1
            g.Add(new PlanEdge { From = Exit + 5, To = Entry + 7 });   // trail 5 goes on as trail 7
            g.Add(new PlanEdge { From = Exit + 6, To = L + 1 });       // trail 6 goes back to lift 1
            g.Add(new PlanEdge { From = Exit + 11, To = L + 2 });      // trail 11 ends at lift 2
            r.Resort = new ResortPlan
            {
                Pads = new[] { new PlanPad { Id = 0, IsBase = true }, new PlanPad { Id = 1 } },
                Lifts = new[] { Lift(0, 0, 0, 0, 200000), Lift(1, 2000, 600, 1, 150000), Lift(2, 5000, 0, 0, 900000) },
                RunLift = new[] { 0, 0, 0, 0, 0, 1, 1, 2, 2, 2, 2, 0, 0 }, RunPod = Enumerable.Repeat(-1, A).ToArray(), Graph = g.ToArray(),
            };
            return r;
        }

        /// <summary>The lifts of a plan and the roads near: a base that no lodge feeds and no trail leads to stays out.</summary>
        private static void HandMadeRoads()
        {
            const string W = "choices and roads";
            AutoPlanResult r = HandMade();
            string Fed(AutoPlanInput input) => string.Concat((PlanChoiceRules.RoadFed(input, r.Resort) ?? new bool[0]).Select(x => x ? '1' : '0'));
            float2 valley = new float2(0, -200), far = new float2(5000, -1400);
            Check(Fed(new AutoPlanInput()) == "" && Fed(new AutoPlanInput { LodgeRoads = new float2[0] }) == "", W, "no road known: nothing is left out");
            Check(Fed(new AutoPlanInput { LodgeRoads = new[] { valley } }) == "100" && Fed(new AutoPlanInput { LodgeRoads = new[] { valley, far } }) == "101", W, "a road feeds the bases in a lodge's walk");
            var near = new AutoPlanInput { LodgeRoads = new[] { far }, Pinned = new List<PinnedLift> { new PinnedLift { Bottom = new float3(5000, 0, -1200), Top = new float3(5600, 200, -600), Complete = true } } };
            Check(Fed(near) == "000", W, "a lift that stands nearer to the road takes the lodge's skiers");
            near.Pinned[0] = new PinnedLift { Bottom = new float3(9000, 0, 0), Top = new float3(5100, 200, 0), Complete = true };
            Check(Fed(near) == "001", W, "the top of a standing lift beside the base brings its skiers");
            var run = new AutoPlanInput { LodgeRoads = new[] { valley }, Obstacles = new List<AutoObstacle> { new AutoObstacle { Kind = AutoObstacleKind.ExistingRun, Ring = new[] { new float2(4980, 900), new float2(5020, 900), new float2(5020, 30), new float2(4980, 30) } } } };
            Check(Fed(run) == "101", W, "a trail that stands and ends at the base brings its skiers");

            Check(PlanChoiceRules.Of(r, new[] { true, false, false }).Last().LiftCount == 3, W, "trails of the fed lift lead to both others: the whole plan has all three");
            Check(PlanChoiceRules.Of(r, new[] { false, false, false }).Last().LiftCount == 3, W, "no lift is fed (the road is still to come): nothing is left out");
            r.Resort.Graph = r.Resort.Graph.Where(e => e.To != 5).ToArray();   // no trail ends at lift 2 now
            PlanChoice[] list = PlanChoiceRules.Of(r, new[] { true, false, false });
            PlanChoice whole = list.Last();
            Check(whole.Lifts[0] && whole.Lifts[1] && !whole.Lifts[2] && list.All(c => !c.Lifts[2]), W, "lift 2, which nobody reaches, is in no plan");
            Check(whole.Runs[7] && !whole.Runs[8] && !whole.Runs[9] && !whole.Runs[10] && whole.Runs[11], W, "its trails stay out, but not the one that lift 1's skiers come down");
            Check(PlanChoiceRules.Of(r, new[] { true, false, true }).Last().LiftCount == 3 && PlanChoiceRules.Of(r).Last().LiftCount == 3, W, "with a road at its base it is in the plan");
        }

        private static void HandMadeChoices()
        {
            AutoPlanResult r = HandMade();
            int A = r.Runs.Count;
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
            Check(!list[0].Runs[11] && !list[1].Runs[11], "choices by hand", "a trail whose only way on is lift 2 is in a plan without lift 2");
            Check(list[2].Runs[12] && list[2].Trails == A - 1 && list[2].Count[1] == 4 && QuickRunsRules.TrailOf(r.Runs[12], out byte _, out int _) == null, "choices by hand",
                "a run too short for a trail is counted");
            // a lift that waits for the player: the card says so, and another lift that is nearly as good comes first
            r.Resort.Lifts[1].HandFit = true;
            list = PlanChoiceRules.Of(r);
            Check(list[0].Waits == 0 && list[list.Length - 1].Waits == 1, "choices by hand", "the lift that waits for the player is not counted");
            r.Resort.Lifts[1].BuildsFlagged = true;
            Check(PlanChoiceRules.Of(r)[list.Length - 1].Waits == 0, "choices by hand", "a lift the queue builds counts as waiting");
            r.Resort.Lifts[1].HandFit = r.Resort.Lifts[1].BuildsFlagged = false;
            GrowingAvoidsWaits();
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
