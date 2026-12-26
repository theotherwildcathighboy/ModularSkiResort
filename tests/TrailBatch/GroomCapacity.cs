// The grooming sheds' night: the snow network (GroomNetwork) and the assignment (GroomCapacityRules).
// The list of the checks stands above GroomCapacityTests.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static GroomTrail Gt(int id, float2[] pos, float width, byte band = 2, int interval = 1, bool needs = true)
        {
            var s = new TrailShape(pos.Length);
            for (int i = 0; i < pos.Length; i++)
            {
                s.Pos[i] = pos[i];
                s.Width[i] = width;
            }
            return new GroomTrail { Id = id, Shape = s, AreaM2 = TrailRules.AreaM2(s), Band = band, Grade = 0.2f, IntervalDays = interval, NeedsGroomer = needs };
        }

        /// <summary>A resort of pods of five trails: each pod's trails fan out from one top to a base road (a cat track), 450 m apart. The base
        /// road runs on for <paramref name="roadM"/> to the west; its end is where a shed stands. The widths make the total area.</summary>
        private static List<GroomTrail> GroomResort(int trails, float totalHa, float roadM, int seed = 7)
        {
            var rnd = new System.Random(seed);
            var list = new List<GroomTrail>();
            int pods = (trails + 4) / 5;
            for (int i = 0; i < trails; i++)
            {
                int p = i / 5, k = i % 5;
                float top = 850f + 60f * k, x = p * 450f, bow = (k - 2) * 55f;
                float2 a = new float2(x + (k - 2) * 8f, top), b = new float2(x + bow, 400f + (float)rnd.NextDouble() * 60f), c = new float2(x + bow * 0.7f, 5f);
                list.Add(Gt(i + 1, new[] { a, math.lerp(a, b, 0.5f) + new float2(bow * 0.3f, 0f), b, c }, 30f, (byte)(1 + i % 3)));
            }
            float ha = list.Sum(t => t.AreaM2) / 10000f, f = totalHa / ha;
            for (int i = 0; i < list.Count; i++)
            {
                GroomTrail t = list[i];
                for (int k = 0; k < t.Shape.Count; k++)
                    t.Shape.Width[k] *= f;
                t.AreaM2 = TrailRules.AreaM2(t.Shape);
                list[i] = t;
            }
            list.Add(Gt(1000, new[] { new float2(-120f - roadM, 0f), new float2(-60f, 0f), new float2((pods - 1) * 450f + 120f, 0f) }, 8f, 0, 1, false));
            return list;
        }

        private static GroomShed Shed(float x, float z, int groomers) => new GroomShed { Door = new float2(x, z), Groomers = groomers };

        //   TB-GN1..4   the network: trails that touch or cross are joined, others are not; ways over snow; the same network from any input order
        //   TB-GC1      one groomer near its trails grooms about 6 ha
        //   TB-GC2      a shuffled input gives the same shares, windows and tours
        //   TB-GC3      a shed moved farther away grooms less and never more (along snow, off snow, and on random hills while the served order
        //               stays); one more groomer never less
        //   TB-GC4      two sheds: together at least what each does alone; the far half is served from its own shed
        //   TB-GC5      no snow route: still groomed, at the fallback distance, and the stop says so
        //   TB-GC6      an over-full night: the served order is filled from the front, one trail in part, the same every night
        //   TB-GC7      plan intervals: two trails on every second night cost one groomer what one nightly trail costs; never = nothing asked
        //   TB-GC8      the tours: every stop of the plan once, every machine home inside its budget, the drives join up on the snow
        //   TB-GC9      the coverage colors: covered, by the first, by all four, not; selecting an existing shed
        //   TB-GC10     the cost of the colors on 60 trails (INFO; a loose ceiling)
        //   TB-GC11     the size table (INFO): groomers needed near and 0.5, 1 and 2 km from the trails
        //   TB-GC12     odd input: no trails, no shed, NaN doors, broken shapes, more sheds than are combined
        private static void GroomCapacityTests()
        {
            GroomNetworkTests();
            // TB-GC1
            GroomNetwork small = GroomNetwork.Build(GroomResort(10, 12f, 0f));
            GroomPlan one = GroomCapacityRules.Assign(small, new[] { Shed(-60f, 40f, 1) });
            Check(one.DoneHa >= 5f && one.DoneHa <= 6.4f && Near(one.NeedHa, 12f, 0.05f), "TB-GC1",
                $"one groomer with near trails does {one.DoneHa:F2} ha of {one.NeedHa:F1} ha a night");
            GroomShuffle();
            GroomMonotone();
            GroomTwoSheds();
            GroomNoRoute();
            GroomOverfull();
            GroomIntervals();
            GroomTours();
            GroomColors();
            CoverageBands();
            GroomCost();
            GroomTable();
            GroomOdd();
        }

        private static void GroomNetworkTests()
        {
            var a = Gt(1, new[] { new float2(0, 1000), new float2(0, 0) }, 30f);
            var b = Gt(2, new[] { new float2(30, 500), new float2(400, 0) }, 30f);       // starts 30 m from a's spine: walls touch
            var c = Gt(3, new[] { new float2(-300, 300), new float2(600, 310) }, 8f, 0, 1, false);   // crosses a and b
            var far = Gt(4, new[] { new float2(3000, 1000), new float2(3000, 0) }, 30f);
            GroomNetwork net = GroomNetwork.Build(new[] { a, b, c, far });
            int A(float2 p, int trail) => net.NodeNear(net.OfInput[trail], NearArc(net, net.OfInput[trail], p));
            Check(net.ComponentCount == 2 && net.Component[A(a.Shape.Pos[0], 0)] == net.Component[A(b.Shape.Pos[1], 1)], "TB-GN1",
                $"touching and crossing trails are joined, a far one is not ({net.ComponentCount} parts)");
            float way = net.RouteM(A(a.Shape.Pos[0], 0), A(b.Shape.Pos[1], 1)), want = 500f + 30f + math.distance(b.Shape.Pos[0], b.Shape.Pos[1]);
            Check(Near(way, want, 1f), "TB-GN2", $"the way from the top of one to the foot of the other: {way:F0} m (by the fork {want:F0})");
            bool gaps = true, sym = true, triangle = true;
            for (int i = 1; i < net.NodeCount; i++)
                gaps &= net.NodeTrail[i] != net.NodeTrail[i - 1] || net.NodeArcM[i] - net.NodeArcM[i - 1] <= GroomNetwork.NodeGapM + 0.1f;
            for (int i = 0; i < net.NodeCount; i++)
                for (int k = 0; k < net.NodeCount; k++)
                {
                    sym &= net.RouteM(i, k) == net.RouteM(k, i);
                    for (int j = 0; j < net.NodeCount; j++)
                        triangle &= !(net.RouteM(i, k) > net.RouteM(i, j) + net.RouteM(j, k) + 0.01f);
                }
            Check(gaps && sym && triangle, "TB-GN3", $"{net.NodeCount} nodes, no gap over {GroomNetwork.NodeGapM:F0} m, ways alike in both directions, no detour shorter");
            GroomNetwork again = GroomNetwork.Build(new[] { far, c, a, b });
            Check(again.Route.SequenceEqual(net.Route) && again.NodeArcM.SequenceEqual(net.NodeArcM) &&
                  again.Order.Select(t => again.Trails[t].Id).SequenceEqual(net.Order.Select(t => net.Trails[t].Id)), "TB-GN4", "any input order builds the same network");
        }

        private static float NearArc(GroomNetwork net, int t, float2 p)
        {
            TrailRules.DistanceToSpine(net.Trails[t].Shape, p, out float at, out _);
            return at;
        }

        private static string TourKey(GroomNetwork net, List<GroomTour> tours, Func<int, int> id) =>
            string.Join("|", tours.Select(t => string.Join(",", t.Stops.Select(s => $"{id(s.Trail)}:{s.FromShare:F2}-{s.ToShare:F2}@{s.EntryM:F0}+{s.DriveM:F0}")) + $" back {t.BackM:F0}"));

        // TB-GC2
        private static void GroomShuffle()
        {
            List<GroomTrail> trails = GroomResort(20, 38f, 300f);
            for (int i = 0; i < 20; i += 3)
            {
                GroomTrail t = trails[i];
                t.IntervalDays = i % 2 == 0 ? 2 : 4;
                trails[i] = t;
            }
            var sheds = new[] { Shed(-400f, 40f, 2), Shed(900f, 60f, 2) };
            GroomNetwork net = GroomNetwork.Build(trails);
            GroomPlan plan = GroomCapacityRules.Assign(net, sheds);
            string key = TourKey(net, GroomCapacityRules.Tours(net, sheds, plan, 5), i => trails[i].Id);
            var share = trails.Select((t, i) => (t.Id, plan.Share[i], plan.FromM[i], plan.ToM[i])).OrderBy(x => x.Id).ToList();
            var rnd = new System.Random(3);
            bool same = true;
            for (int round = 0; round < 10; round++)
            {
                List<GroomTrail> mixed = trails.OrderBy(_ => rnd.Next()).ToList();
                // a reload gives new entity numbers too
                var ids = mixed.ToDictionary(t => t.Id, _ => rnd.Next(1, 1 << 20));
                List<GroomTrail> renamed = mixed.Select(t => { t.Id = ids[t.Id]; return t; }).ToList();
                GroomShed[] back = round % 2 == 0 ? sheds.Reverse().ToArray() : sheds;
                GroomNetwork n2 = GroomNetwork.Build(renamed);
                GroomPlan p2 = GroomCapacityRules.Assign(n2, back);
                var share2 = mixed.Select((t, i) => (t.Id, p2.Share[i], p2.FromM[i], p2.ToM[i])).OrderBy(x => x.Id).ToList();
                same &= share.SequenceEqual(share2) && key == TourKey(n2, GroomCapacityRules.Tours(n2, back, p2, 5), i => mixed[i].Id);
            }
            Check(same && plan.DoneHa > 0f && !plan.Whole, "TB-GC2", $"ten shuffles with new entity numbers: the same shares, windows and tours ({plan.DoneHa:F1} of {plan.NeedHa:F1} ha)");
        }

        // TB-GC3
        private static void GroomMonotone()
        {
            bool never = true, more = true;
            var text = new List<string>();
            for (int seed = 1; seed <= 12; seed++)
                foreach (int groomers in new[] { 1, 2, 4 })
                {
                    float last = float.MaxValue, first = 0f;
                    // straight away from the trails: every way gets longer, first along the base road's snow, then off it
                    for (float d = 0f; d <= 2400f; d += 150f)
                    {
                        GroomNetwork net = GroomNetwork.Build(GroomResort(5 + seed * 3, 10f + 3f * seed, 2500f, seed));
                        float done = GroomCapacityRules.Assign(net, new[] { Shed(-120f - d, 30f, groomers) }).DoneHa;
                        never &= done <= last + 1e-4f;
                        last = done;
                        if (d == 0f)
                            first = done;
                    }
                    if (seed == 12)
                        text.Add($"{groomers}: {first:F1} -> {last:F1} ha");
                    never &= last < first || first == 0f;
                    GroomNetwork n = GroomNetwork.Build(GroomResort(5 + seed * 3, 10f + 3f * seed, 0f, seed));
                    more &= GroomCapacityRules.Assign(n, new[] { Shed(-60f, 30f, groomers + 1) }).DoneHa >=
                            GroomCapacityRules.Assign(n, new[] { Shed(-60f, 30f, groomers) }).DoneHa;
                }
            Check(never, "TB-GC3a", $"a shed moved up to 2.4 km away grooms less and never more ({string.Join(", ", text)})");
            Check(more, "TB-GC3b", "one more groomer never grooms less");
            // off the snow the same
            GroomNetwork off = GroomNetwork.Build(GroomResort(12, 24f, 0f));
            float prev = float.MaxValue;
            bool down = true;
            for (float d = 200f; d <= 3000f; d += 200f)
            {
                float done = GroomCapacityRules.Assign(off, new[] { Shed(-120f - d, 0f, 2) }).DoneHa;
                down &= done <= prev + 1e-4f;
                prev = done;
            }
            Check(down && prev > 0f, "TB-GC3c", $"without a snow route the same, and never nothing ({prev:F1} ha from 3 km)");
            // random hills, the shed on a ray that leaves every trail behind
            var rnd = new System.Random(11);
            float R(float a, float b) => a + (b - a) * (float)rnd.NextDouble();
            int steps = 0, up = 0, turned = 0;
            float worst = 0f;
            for (int round = 0; round < 150; round++)
            {
                var hill = new List<GroomTrail>();
                for (int i = 0; i < 16; i++)
                {
                    float2 a = i > 0 && i % 3 != 0 ? hill[rnd.Next(i)].Shape.Pos[rnd.Next(2)] : new float2(R(0f, 1600f), R(0f, 1600f));
                    hill.Add(Gt(i + 1, new[] { a, new float2(R(0f, 1600f), R(0f, 1600f)) }, R(15f, 40f), (byte)R(1f, 4.99f), 1 << rnd.Next(3), i % 5 != 4));
                }
                GroomNetwork h = GroomNetwork.Build(hill);
                float before = float.MaxValue;
                int[] order = null;
                for (float d = 0f; d < 1500f; d += 100f)
                {
                    GroomPlan q = GroomCapacityRules.Assign(h, new[] { Shed(-160f - d, 800f - 0.1f * d, 1 + round % 4) });
                    steps++;
                    if (q.DoneHa > before + 1e-3f)
                    {
                        // the nearest-first order can turn on the way (the door leaves the snow): then a little more is possible
                        if (order != null && !order.SequenceEqual(q.Order))
                            turned++;
                        else
                            up++;
                        worst = math.max(worst, q.DoneHa - before);
                    }
                    before = q.DoneHa;
                    order = q.Order;
                }
            }
            Check(up == 0 && turned <= steps / 200 && worst < 1.5f, "TB-GC3d",
                $"150 random hills, {steps} steps away: none grooms more in the same order, {turned} where the nearest-first order turned (at most {worst:F2} ha)");
        }

        // TB-GC4
        private static void GroomTwoSheds()
        {
            GroomNetwork net = GroomNetwork.Build(GroomResort(30, 44f, 0f));
            GroomShed west = Shed(-60f, 30f, 2), east = Shed(2250f, 30f, 2);
            GroomPlan w = GroomCapacityRules.Assign(net, new[] { west }), e = GroomCapacityRules.Assign(net, new[] { east });
            GroomPlan both = GroomCapacityRules.Assign(net, new[] { west, east });
            GroomPlan stacked = GroomCapacityRules.Assign(net, new[] { west, Shed(-60f, 30f, 2) });
            Check(both.DoneHa >= math.max(w.DoneHa, e.DoneHa) + 4f && both.DoneHa >= stacked.DoneHa, "TB-GC4a",
                $"two sheds of two: {both.DoneHa:F1} ha, alone {w.DoneHa:F1} and {e.DoneHa:F1}, both at one end {stacked.DoneHa:F1}");
            List<GroomTour> tours = GroomCapacityRules.Tours(net, new[] { west, east }, both, 1);
            float Mid(GroomTour t) => t.Stops.Average(s => net.Trails[net.OfInput[s.Trail]].Shape.Pos[0].x);
            float mw = tours.Where(t => t.Shed == 0).Select(Mid).DefaultIfEmpty(0f).Average(), me = tours.Where(t => t.Shed == 1).Select(Mid).DefaultIfEmpty(0f).Average();
            Check(tours.Select(t => t.Shed).Distinct().Count() == 2 && mw < me, "TB-GC4b", $"each shed's machines work its own side (mean x {mw:F0} and {me:F0} m)");
        }

        // TB-GC5
        private static void GroomNoRoute()
        {
            var trails = new List<GroomTrail>
            {
                Gt(1, new[] { new float2(0, 600), new float2(0, 0) }, 25f),
                Gt(2, new[] { new float2(1200, 600), new float2(1200, 0) }, 25f),       // its own hill
                Gt(3, new[] { new float2(1230, 600), new float2(1500, 0) }, 25f),       // joined to it
            };
            GroomNetwork net = GroomNetwork.Build(trails);
            var sheds = new[] { Shed(-60f, 0f, 2) };
            GroomPlan p = GroomCapacityRules.Assign(net, sheds);
            List<GroomTour> tours = GroomCapacityRules.Tours(net, sheds, p, 0);
            GroomStop near = tours.SelectMany(t => t.Stops).First(s => s.Trail == 0), far = tours.SelectMany(t => t.Stops).First(s => s.Trail != 0);
            Check(!near.NoRoute && far.NoRoute && p.Share.All(s => s > 0f), "TB-GC5a",
                $"trails without a snow route are groomed ({string.Join(" ", p.Share.Select(s => s.ToString("F2")))}) and their stop says so");
            GroomCapacityRules.Ways w = GroomCapacityRules.WaysFrom(net, sheds[0].Door);
            int foot = net.NodeNear(net.OfInput[1], 600f), top3 = net.NodeNear(net.OfInput[2], 0f);
            Check(Near(w.ToNode[foot], GroomCapacityRules.NoRouteFactor * 1260f, 1f) && w.ToNode[top3] <= w.ToNode[foot] + 600f + 31f &&
                  w.ToNode.All(x => x <= GroomCapacityRules.MaxWayM), "TB-GC5b",
                $"its way is {GroomCapacityRules.NoRouteFactor:F0} times the straight line ({w.ToNode[foot]:F0} m), then its own snow, at most {GroomCapacityRules.MaxWayM:F0} m");
            // a cat track across joins it and makes it cheaper
            trails.Add(Gt(9, new[] { new float2(0, 0), new float2(1200, 0) }, 8f, 0, 1, false));
            GroomNetwork joined = GroomNetwork.Build(trails);
            GroomPlan q = GroomCapacityRules.Assign(joined, sheds);
            var legs = new List<GroomLeg>();
            List<GroomTour> t2 = GroomCapacityRules.Tours(joined, sheds, q, 0);
            Check(q.DoneHa >= p.DoneHa && t2.SelectMany(t => t.Stops).All(s => !s.NoRoute) && !GroomCapacityRules.Drive(net, sheds[0].Door, tours[0], tours[0].Stops.FindIndex(s => s.NoRoute), legs),
                "TB-GC5c", $"a cat track to it opens the route ({p.DoneHa:F2} -> {q.DoneHa:F2} ha); without one there is no drive to show");
        }

        // TB-GC6
        private static void GroomOverfull()
        {
            List<GroomTrail> trails = GroomResort(25, 50f, 0f);
            GroomNetwork net = GroomNetwork.Build(trails);
            var sheds = new[] { Shed(-60f, 30f, 3) };
            GroomPlan p = GroomCapacityRules.Assign(net, sheds);
            var order = p.Order.Select(t => net.InputOf[t]).ToList();
            int full = order.TakeWhile(i => p.Share[i] == 1f).Count();
            bool prefix = order.Skip(full + 1).All(i => p.Share[i] == 0f);
            float[] way = GroomCapacityRules.WaysFrom(net, sheds[0].Door).ToTrail;
            float nearest = order.Min(i => way[net.OfInput[i]]);
            int Ring(int i) => (int)((way[net.OfInput[i]] - nearest) / GroomCapacityRules.RingM);
            bool bands = order.Zip(order.Skip(1), (a, b) => Ring(a) < Ring(b) || (Ring(a) == Ring(b) && trails[a].Band <= trails[b].Band)).All(x => x);
            Check(prefix && bands && full > 0 && !p.Whole && p.Share[1000 - 975] == 0f, "TB-GC6a",
                $"{p.DoneHa:F1} of {p.NeedHa:F1} ha: {full} trails in full, one at {p.Share[order[full]]:P0}, the rest wait; near before far, in one ring green before blue before black; the cat track asks for nothing");
            int part = order.FindIndex(i => p.Share[i] > 0f && p.Share[i] < 1f);
            bool window = part < 0 || Near(p.ToM[order[part]] - p.FromM[order[part]], p.Share[order[part]] * TrailRules.LengthM(trails[order[part]].Shape), 0.5f);
            string k0 = TourKey(net, GroomCapacityRules.Tours(net, sheds, p, 0), i => i), k1 = TourKey(net, GroomCapacityRules.Tours(net, sheds, p, 1), i => i);
            Check(window && k0 == k1, "TB-GC6b", "the part's window has its length; the next night is the same");
        }

        // TB-GC7
        private static void GroomIntervals()
        {
            GroomPlan Run(int interval, int groomers)
            {
                List<GroomTrail> trails = GroomResort(20, 24f, 0f);
                for (int i = 0; i < 20; i++)
                {
                    GroomTrail t = trails[i];
                    t.IntervalDays = interval;
                    trails[i] = t;
                }
                return GroomCapacityRules.Assign(GroomNetwork.Build(trails), new[] { Shed(-60f, 30f, groomers) });
            }
            GroomPlan nightly = Run(1, 2), second = Run(2, 2), fourth = Run(4, 2), never = Run(0, 2);
            Check(!nightly.Whole && Near(second.NeedHa, 12f, 0.1f) && second.DoneHa / second.NeedHa > 1.5f * nightly.DoneHa / nightly.NeedHa && fourth.Whole &&
                  never.NeedHa == 0f && never.Whole && never.Share.All(s => s == 0f), "TB-GC7a",
                $"two groomers on 24 ha: nightly {nightly.DoneHa / nightly.NeedHa:P0}, every 2nd night {second.DoneHa / second.NeedHa:P0}, every 4th {fourth.DoneHa / fourth.NeedHa:P0}; never asks for nothing");
            List<GroomTrail> mix = GroomResort(20, 24f, 0f);
            for (int i = 0; i < 20; i++)
            {
                GroomTrail t = mix[i];
                t.IntervalDays = i % 3 == 0 ? 1 : i % 3 == 1 ? 2 : 4;
                mix[i] = t;
            }
            GroomNetwork net = GroomNetwork.Build(mix);
            bool rhythm = true;
            for (int i = 0; i < 20; i++)
            {
                int t = net.OfInput[i], due = Enumerable.Range(100, 8).Count(n => net.DueOn(t, n));
                rhythm &= due == 8 / mix[i].IntervalDays && net.DueOn(t, 100) == net.DueOn(t, 104);
            }
            float[] load = Enumerable.Range(0, 4).Select(n => net.Order.Where(t => net.DueOn(t, n)).Sum(t => net.Trails[t].AreaM2)).ToArray();
            Check(rhythm && load.Max() - load.Min() < 0.25f * load.Max(), "TB-GC7b", $"each trail keeps its nights; the nights carry alike ({string.Join(" ", load.Select(x => (x / 1e4f).ToString("F1")))} ha)");
        }

        // TB-GC8
        private static void GroomTours()
        {
            List<GroomTrail> trails = GroomResort(25, 40f, 400f);
            for (int i = 0; i < 25; i += 4)
            {
                GroomTrail t = trails[i];
                t.IntervalDays = 2;
                trails[i] = t;
            }
            GroomNetwork net = GroomNetwork.Build(trails);
            var sheds = new[] { Shed(-500f, 40f, 4), Shed(1000f, 40f, 3) };
            GroomPlan p = GroomCapacityRules.Assign(net, sheds);
            bool once = true, home = true, sums = true, joined = true;
            float most = 0f, least = float.MaxValue;
            int drives = 0, exact = 0;
            for (int night = 0; night < 4; night++)
            {
                List<GroomTour> tours = GroomCapacityRules.Tours(net, sheds, p, night);
                var done = new float[trails.Count];
                foreach (GroomTour t in tours)
                {
                    most = math.max(most, t.TotalM);
                    least = math.min(least, t.TotalM);
                    home &= t.TotalM <= GroomCapacityRules.NightBudgetM + 1f;
                    sums &= Near(t.TotalM, t.BackM + t.Stops.Sum(s => s.DriveM + s.WorkM), 0.5f);
                    foreach (GroomStop s in t.Stops)
                        done[s.Trail] += s.ToShare - s.FromShare;
                    var legs = new List<GroomLeg>();
                    for (int k = 0; k <= t.Stops.Count; k++)
                    {
                        // the drawn way: from the door or the last entry to this entry, joined runs, about as long as the counted way
                        joined &= GroomCapacityRules.Drive(net, sheds[t.Shed].Door, t, k, legs);
                        float2 At(int trail, float m) => TrailRules.PointAt(trails[trail].Shape.Pos, TrailRules.Arc(trails[trail].Shape.Pos), m);
                        float2 from = k == 0 ? sheds[t.Shed].Door : At(t.Stops[k - 1].Trail, t.Stops[k - 1].EntryM);
                        float2 to = k == t.Stops.Count ? sheds[t.Shed].Door : At(t.Stops[k].Trail, t.Stops[k].EntryM);
                        float counted = k == t.Stops.Count ? t.BackM : t.Stops[k].DriveM, drawn = 0f;
                        float2 at = from;
                        foreach (GroomLeg l in legs)
                        {
                            float hop = math.distance(at, At(l.Trail, l.FromM));
                            joined &= hop <= 2f * GroomCapacityRules.ShedLinkM + 1f;   // from one trail at the shed to another, over its yard
                            drawn += hop + math.abs(l.ToM - l.FromM);
                            at = At(l.Trail, l.ToM);
                        }
                        drawn += math.distance(at, to);
                        // (over the yard the drawn way may cut the corner at the door)
                        bool same = counted >= GroomCapacityRules.MaxWayM - 1f ||
                                    (drawn <= counted + 5f && drawn >= counted - 2f * GroomCapacityRules.ShedLinkM);
                        exact += math.abs(drawn - counted) <= 5f ? 1 : 0;
                        joined &= same;
                        drives++;
                    }
                }
                for (int i = 0; i < trails.Count; i++)
                    once &= Near(done[i], net.DueOn(net.OfInput[i], night) && trails[i].NeedsGroomer ? p.Share[i] : 0f, 1e-3f);
            }
            Check(once, "TB-GC8a", "each night's tours do exactly the plan's shares of the trails due that night");
            Check(home && sums, "TB-GC8b", $"every machine is home inside {GroomCapacityRules.NightBudgetM:F0} m (from {least:F0} to {most:F0} m)");
            Check(joined, "TB-GC8c", $"{drives} drives run over joined snow and are as long as counted ({exact} to 5 m, the others cross the shed's yard)");
            // little work is shared out, not left to the first machine
            GroomNetwork few = GroomNetwork.Build(GroomResort(8, 9f, 0f));
            var four = new[] { Shed(-60f, 30f, 4) };
            List<GroomTour> easy = GroomCapacityRules.Tours(few, four, GroomCapacityRules.Assign(few, four), 0);
            Check(easy.Count >= 3 && easy.Max(t => t.TotalM) < 5000f, "TB-GC8d", $"9 ha with four groomers: {string.Join(", ", easy.Select(t => t.TotalM.ToString("F0")))} m each");
        }

        // TB-GC9
        private static void GroomColors()
        {
            List<GroomTrail> trails = GroomResort(25, 44f, 0f);
            GroomNetwork net = GroomNetwork.Build(trails);
            var sheds = new[] { Shed(-60f, 30f, 1) };
            GroomPlan now = GroomCapacityRules.Assign(net, sheds);
            CoverageLook[] look = GroomCapacityRules.Look(net, sheds, now, new float2(1000f, 40f));
            int N(CoverageLook l) => look.Count(x => x == l);
            GroomPlan with1 = GroomCapacityRules.Assign(net, new[] { sheds[0], Shed(1000f, 40f, 1) }), with4 = GroomCapacityRules.Assign(net, new[] { sheds[0], Shed(1000f, 40f, 4) });
            bool match = true;
            for (int i = 0; i < 25; i++)
                match &= look[i] == (now.Share[i] >= 0.5f ? CoverageLook.Covered : with1.Share[i] >= 0.5f ? CoverageLook.ByFirst : with4.Share[i] >= 0.5f ? CoverageLook.ByAll : CoverageLook.Not);
            Check(match && look[25] == CoverageLook.NotAsked && N(CoverageLook.Covered) > 0 && N(CoverageLook.ByFirst) > 0 && N(CoverageLook.ByAll) > 0 && N(CoverageLook.Not) > 0, "TB-GC9a",
                $"placing a second shed: {N(CoverageLook.Covered)} covered, {N(CoverageLook.ByFirst)} by its first groomer, {N(CoverageLook.ByAll)} by all four, {N(CoverageLook.Not)} not; the cat track has no color");
            look = GroomCapacityRules.Look(net, sheds, now, default, 0);
            GroomPlan own2 = GroomCapacityRules.Assign(net, new[] { Shed(-60f, 30f, 2) });
            Check(Enumerable.Range(0, 25).All(i => (look[i] == CoverageLook.Covered || look[i] == CoverageLook.ByFirst) == (own2.Share[i] >= 0.5f)), "TB-GC9b",
                "selecting the shed shows what its next groomer adds");
            look = GroomCapacityRules.Look(net, Array.Empty<GroomShed>(), GroomCapacityRules.Assign(net, null), new float2(-60f, 30f));
            Check(N(CoverageLook.Covered) == 0 && N(CoverageLook.ByFirst) > 0, "TB-GC9c", $"the first shed of a city: nothing covered yet, {N(CoverageLook.ByFirst)} by its first groomer");
        }

        // TB-CC: the colors on the ground
        private static void CoverageBands()
        {
            CoverageLook[] looks = { CoverageLook.Not, CoverageLook.Covered, CoverageLook.ByFirst, CoverageLook.ByAll };
            float Linear(float c) => c <= 0.04045f ? c / 12.92f : math.pow((c + 0.055f) / 1.055f, 2.4f);
            float Luminance(float4 c) => 0.2126f * Linear(c.x) + 0.7152f * Linear(c.y) + 0.0722f * Linear(c.z);
            float Lightness(float4 c) => 116f * math.pow(Luminance(c), 1f / 3f) - 16f;
            float Contrast(float4 a, float4 b) => (math.max(Luminance(a), Luminance(b)) + 0.05f) / (math.min(Luminance(a), Luminance(b)) + 0.05f);
            for (int i = 1; i < looks.Length; i++)
                Check(Lightness(CoverageColors.Fill(looks[i])) - Lightness(CoverageColors.Fill(looks[i - 1])) >= 15f, "TB-CC1",
                    $"{looks[i - 1]} {Lightness(CoverageColors.Fill(looks[i - 1])):F0} and {looks[i]} {Lightness(CoverageColors.Fill(looks[i])):F0} are too alike in brightness");
            var snow = new float4(0.93f, 0.95f, 0.98f, 1f);
            var grass = new float4(0.33f, 0.40f, 0.20f, 1f);
            foreach (CoverageLook l in looks)
                foreach (float4 ground in new[] { snow, grass })
                    Check(math.max(Contrast(CoverageColors.Fill(l), ground), Contrast(CoverageColors.Edge(l), ground)) >= 2.5f && Contrast(CoverageColors.Fill(l), CoverageColors.Edge(l)) >= 2.5f,
                        "TB-CC2", $"{l} is hard to see on {(ground.x > 0.5f ? "snow" : "grass")}");
            var shape = new TrailShape(3) { Pos = new[] { new float2(0f, 0f), new float2(0f, 50f), new float2(10f, 100f) }, Width = new[] { 30f, 30f, 20f } };
            var lines = new List<TrailOverlayCmd>();
            Check(CoverageColors.ForCannon(true, false, true) == CoverageLook.ByFirst && CoverageColors.ForCannon(true, true, true) == CoverageLook.Covered &&
                  CoverageColors.ForCannon(true, true, false) == CoverageLook.ByFirst && CoverageColors.ForCannon(false, true, true) == CoverageLook.Covered &&
                  CoverageColors.ForCannon(false, false, true) == CoverageLook.Not, "TB-CC4", "the colors of a cannon in the hand and of a selected one");
            CoverageColors.Draw(new[] { new KeyValuePair<TrailShape, CoverageLook>(shape, CoverageLook.Covered), new KeyValuePair<TrailShape, CoverageLook>(shape, CoverageLook.Not) }, 1f, lines);
            Check(lines.Count == 8 && lines[0].Width > lines[2].Width && lines[2].Fill.Equals(CoverageColors.Fill(CoverageLook.Not)) && lines[6].Fill.Equals(CoverageColors.Fill(CoverageLook.Covered)) &&
                  lines[6].Width > lines[2].Width && lines[6].Width < 30f, "TB-CC3", "edges below bands, uncovered trails lowest and narrower, the band inside the trail");
        }

        // TB-GC10
        private static void GroomCost()
        {
            GroomNetwork net = null;
            List<GroomTrail> trails = GroomResort(60, 110f, 0f);
            GroomNetwork.Build(trails);   // warm the code up
            double build = Best(() => net = GroomNetwork.Build(trails), 5);
            var sheds = new[] { Shed(-60f, 30f, 4), Shed(1800f, 30f, 4), Shed(3600f, 30f, 2) };
            foreach (int count in new[] { 0, 1, 3 })
            {
                GroomShed[] have = sheds.Take(count).ToArray();
                GroomPlan now = null;
                GroomCapacityRules.Keep(net, have);   // as the system does
                double assign = Best(() => now = GroomCapacityRules.Assign(net, have), 20), look = Best(() => GroomCapacityRules.Look(net, have, now, new float2(2500f, 60f)), 20);
                double tours = Best(() => GroomCapacityRules.Tours(net, have, now, 3), 20);
                Console.WriteLine($"INFO  TB-GC10 60 trails, {net.NodeCount} nodes, {count} shed(s): network {build:F2} ms (on a trail change), night {assign:F2} ms, " +
                                  $"colors {look:F2} ms per ghost move, tours {tours:F2} ms ({now.DoneHa:F0} of {now.NeedHa:F0} ha)");
                // the same search in steps, each at its quickest of three
                var ms = new List<double>();
                for (int rep = 0; rep < 3; rep++)
                {
                    int k = 0;
                    var watch = new System.Diagnostics.Stopwatch();
                    using (IEnumerator<int> it = GroomCapacityRules.LookSteps(net, have, now, new float2(2500f, 60f), -1, new CoverageLook[net.OfInput.Length]).GetEnumerator())
                        for (bool more = true; more; k++)
                        {
                            watch.Restart();
                            more = it.MoveNext();
                            double took = watch.Elapsed.TotalMilliseconds;
                            if (rep == 0)
                                ms.Add(took);
                            else
                                ms[k] = Math.Min(ms[k], took);
                        }
                }
                Console.WriteLine($"INFO  TB-GC10 {count} shed(s): the colors in {ms.Count} steps, at most {ms.Max():F2} ms each");
                Check(ms.Max() < 1.0, "TB-GC10", $"one step of the colors takes {ms.Max():F2} ms");
                Check(look < 25.0, "TB-GC10", $"the colors of a ghost move cost {look:F2} ms on 60 trails with {count} shed(s)");
            }
        }

        private static double Best(Action a, int runs)
        {
            double best = double.MaxValue;
            for (int i = 0; i < runs; i++)
            {
                long t = Stopwatch.GetTimestamp();
                a();
                best = Math.Min(best, (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency);
            }
            return best;
        }

        // TB-GC11
        private static void GroomTable()
        {
            foreach ((string name, int trails, float ha) in new[] { ("small", 3, 6f), ("mid", 9, 18.6f), ("large", 16, 32f) })
            {
                var cells = new List<string>();
                int last = 0;
                bool rising = true;
                foreach (float road in new[] { 0f, 500f, 1000f, 2000f })
                {
                    GroomNetwork net = GroomNetwork.Build(GroomResort(trails, ha, road));
                    int need = 0;
                    float one = GroomCapacityRules.Assign(net, new[] { Shed(-120f - road, 30f, 1) }).DoneHa;
                    for (int g = 1; g <= 40 && need == 0; g++)
                        if (GroomCapacityRules.Assign(net, new[] { Shed(-120f - road, 30f, g) }).Whole)
                            need = g;
                    cells.Add($"{road / 1000f:0.#} km: {need} ({one:F1} ha for the first)");
                    rising &= need >= last && need > 0;
                    last = need;
                }
                Console.WriteLine($"INFO  TB-GC11 {name} resort, {trails} trails, {ha:F1} ha: groomers needed {string.Join(", ", cells)}");
                Check(rising, "TB-GC11", $"{name}: a farther shed never needs fewer groomers");
            }
        }

        // TB-GC12
        private static void GroomOdd()
        {
            GroomNetwork none = GroomNetwork.Build(null);
            GroomPlan p = GroomCapacityRules.Assign(none, new[] { Shed(0, 0, 1) });
            Check(p.Whole && p.NeedHa == 0f && GroomCapacityRules.Tours(none, new[] { Shed(0, 0, 1) }, p, 0).Count == 0 && GroomCapacityRules.Look(none, null, p, default).Length == 0,
                "TB-GC12a", "no trails: nothing asked, nothing driven");
            List<GroomTrail> trails = GroomResort(10, 12f, 0f);
            trails.Insert(2, new GroomTrail { Id = 77, NeedsGroomer = true, IntervalDays = 1 });
            trails.Add(Gt(78, new[] { new float2(float.NaN, 0f), new float2(0f, 10f) }, 20f));
            trails.Add(Gt(79, new[] { new float2(5f, 5f), new float2(5f, 5f) }, 20f));
            GroomNetwork net = GroomNetwork.Build(trails);
            GroomPlan bad = GroomCapacityRules.Assign(net, new[] { Shed(float.NaN, 0f, 4) }), good = GroomCapacityRules.Assign(net, new[] { Shed(float.NaN, 0f, 4), Shed(-60f, 30f, 4) });
            Check(bad.DoneHa == 0f && good.Whole && good.Share[2] == 0f && good.Share[good.Share.Length - 1] == 0f && net.OfInput[2] == -1, "TB-GC12b",
                "a broken shape and a door that is no point are left out, the rest is served");
            CoverageLook[] nan = GroomCapacityRules.Look(net, null, bad, new float2(float.NaN, 0f));
            Check(nan.Count(x => x == CoverageLook.Not) == 10, "TB-GC12c", "a ghost without a point adds nothing");
            GroomNetwork big = GroomNetwork.Build(GroomResort(60, 150f, 0f));
            var many = Enumerable.Range(0, 7).Select(i => Shed(-60f + 800f * i, 30f, 4)).ToArray();
            GroomPlan m = GroomCapacityRules.Assign(big, many), four = GroomCapacityRules.Assign(big, many.Take(4).ToArray());
            Check(m.DoneHa > four.DoneHa && GroomCapacityRules.Tours(big, many, m, 0).All(t => t.TotalM <= GroomCapacityRules.NightBudgetM + 1f), "TB-GC12d",
                $"seven sheds take the best next machine ({m.DoneHa:F0} ha, four sheds {four.DoneHa:F0})");
        }
    }
}
