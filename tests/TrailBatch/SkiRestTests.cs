// TB-RS: skiers who stop at the side of a trail (SkiRestSpots, SkiStopRules), on random runs with park features, signs and masts.
// - RS-1  a place is free: no thing, road or other run within reach of any of its skiers, and it is far from both ends.
// - RS-2  a skier rides its whole run with a stop, frame by frame: it stands at the edge, outside the way of the others, never leaves the
//         trail or stands in a thing; no jump in place, speed or direction; after the way back it is on its own line again.
// - RS-3  families and strangers: the slots fill in the order in which they are reached, nobody skis through the ones who stand.
// - RS-4  the cost for a skier and frame. RS-5: a trail that changes under a stop moves nobody.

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
        private static void SkiRestTests()
        {
            var rnd = new System.Random(77);
            var runs = new List<SkiRun>();
            var ways = new List<SnowcatBox>();
            var cells = new SpineCells();
            for (int k = 0; k < 60; k++)
            {
                SkiRun run = MakeRun(rnd, 14f + 46f * (float)rnd.NextDouble(), 900f, 0.35f * (float)rnd.NextDouble());
                if (k % 3 != 0)
                    Furnish(run, rnd);
                run.Bake();
                runs.Add(run);
            }
            int places = 0, none = 0;
            float least = float.MaxValue;
            for (int k = 0; k < runs.Count; k++)
            {
                SkiRun run = runs[k];
                ways.Clear();
                cells = new SpineCells();
                cells.Add(k, run.Spine, SkiRestSpots.OtherM);
                if (k % 2 == 0)   // a road across it and another run beside its lower half
                {
                    float2 at = TrailRules.PointAt(run.Shape.Pos, run.Arc, 300f);
                    ways.Add(new SnowcatBox { Center = at, Axis = new float2(1f, 0f), Half = new float2(200f, 5f) });
                    UniformSpine beside = run.Spine;
                    beside.Pos = run.Spine.Pos.Skip(run.Spine.Pos.Length / 2).Select(p => p + new float2(run.Width + 2f, 0f)).ToArray();
                    beside.Half = run.Spine.Half.Skip(run.Spine.Half.Length / 2).ToArray();
                    cells.Add(1000, beside, SkiRestSpots.OtherM);
                }
                run.Table.Rests = SkiRestSpots.Of(k, run.Spine, run.Table, run.Boxes, ways, cells);
                places += run.Table.Rests.Length;
                none += run.Table.Rests.Length == 0 ? 1 : 0;
                float before = -1000f;
                foreach (RestSpot spot in run.Table.Rests)
                {
                    Check(spot.S - before >= SkiRestSpots.ApartM - 0.01f && spot.S >= SkiRestSpots.EntryM && spot.S <= run.Spine.LengthM - SkiRestSpots.EndM && math.abs(spot.Side) == 1,
                          "TB-RS1", $"run {k}: a place at {spot.S:F0} m of {run.Spine.LengthM:F0}");
                    before = spot.S;
                    for (int slot = 0; slot < SkiStopRules.Slots; slot++)
                    {
                        float2 p = RestPlace(run, spot, slot, out _, out float half);
                        float room = float.MaxValue;
                        foreach (SnowcatBox b in run.Boxes)
                            room = math.min(room, FromBox(b, p));
                        least = math.min(least, room);
                        float road = float.MaxValue;
                        foreach (SnowcatBox b in ways)
                            road = math.min(road, FromBox(b, p));
                        Check(half >= SkiRestSpots.MinHalfM && room >= 1.6f && road >= SkiRestSpots.WayM && !cells.Other(k, p), "TB-RS1",
                              $"run {k}, place {spot.S:F0} m, skier {slot}: {room:F1} m to a thing, {road:F1} m to a road");
                    }
                }
            }
            Console.WriteLine($"INFO  TB-RS1 {places} places for a break on {runs.Count} runs of 900 m, {none} runs have none; the nearest thing is {least:F1} m away");
            Check(places > 60, "TB-RS1", $"only {places} places on {runs.Count} runs");
            RestRides(runs);
            RestGroups(runs);
            RestReshaped(runs);
            RestCost(runs);
        }

        private static float FromBox(in SnowcatBox b, float2 at)
        {
            float2 d = at - b.Center;
            return math.length(math.max(0f, new float2(math.abs(math.dot(d, b.Axis)), math.abs(math.dot(d, new float2(-b.Axis.y, b.Axis.x)))) - b.Half));
        }

        private static float2 RestPlace(SkiRun run, in RestSpot spot, int slot, out float s, out float half)
        {
            s = SkiStopRules.SlotS(spot.S, slot);
            run.Spine.Sample(s, out float2 p, out float2 t, out half);
            return SpineMath.Offset(p, t, spot.Side * (half - SkiStopRules.EdgeM));
        }

        private static bool PlanOn(SkiRun run, in SkiLine line, in SkiPath path, in RestSpot spot, int slot, float brake, out SkiStop at)
        {
            RestPlace(run, spot, slot, out float s, out float half);
            return SkiStopRules.Plan(line, SkiCarrierRules.UsableHalfWidth(half), path.SStart + 10f, s, spot.Side * (half - SkiStopRules.EdgeM), brake, out at) &&
                   SkiStopRules.WayFree(run.Table.Sections, at);
        }

        private static SkiPose PoseOn(SkiRun run, in SkiLine line, in SkiPath path, in SkiStop stop, float s)
        {
            ClearNear near = SkierClear.Near(ref run.Clear, line, path, s);
            near.Stop = stop;
            return SkiCarrierRules.Pose(ref run.Spine, line, path, s, near);
        }

        private static void RestRides(List<SkiRun> runs)
        {
            const float dt = 1f / 60f;
            int rides = 0, refused = 0, inThing = 0;
            float plainStep = 0f;
            float mostStep = 0f, mostTurn = 0f, mostSlow = 0f, off = float.MinValue, back = 0f, worstLate = 0f, mostSide = 0f;
            for (int r = 0; r < runs.Count; r++)
                foreach (RestSpot spot in runs[r].Table.Rests)
                    for (uint k = 0; k < 12; k++)
                    {
                        SkiRun run = runs[r];
                        SkiLine line = LineOn(run, (uint)r * 100u + k);
                        SkiPath path = PathOn(run);
                        if (!PlanOn(run, line, path, spot, (int)(k % SkiStopRules.Slots), SkiStopRules.BrakeMps2, out SkiStop at))
                        {
                            refused++;
                            continue;
                        }
                        rides++;
                        float s = 60f, time = 0f, came = 0f, own = 2f * (k / 11f) - 1f, eta = SkiStopRules.EtaS(line, SkiCarrierRules.UsableHalfWidth(0.5f * run.Width), s, at.S);
                        SkiPose p = PoseOn(run, line, path, at, s);
                        float2 heading = p.Heading;
                        while (s < path.SEnd - 60f && time < 400f)
                        {
                            time += dt;
                            float next = SkiCarrierRules.Advance(s, dt, p);
                            if (s <= at.S && next >= at.S && time - (came > 0f ? came : time) < 5f)
                            {
                                came = came > 0f ? came : time;
                                next = at.S;
                            }
                            SkiPose q = PoseOn(run, line, path, at, next);
                            // the direction the skis point: the line's, turned across at the stop
                            float2 h = SkiStopRules.Turned(q.Heading, SkiStopRules.Across(at, next) * SkiStopRules.YawRad(at, own));
                            float step = math.distance(p.Position, q.Position);
                            if (next > at.S - at.In && next < at.S + at.Out)
                                mostStep = math.max(mostStep, step - (p.SpeedMps + 0.5f) * dt);
                            else
                                plainStep = math.max(plainStep, step - (p.SpeedMps + 0.5f) * dt);
                            mostTurn = math.max(mostTurn, math.degrees(math.acos(math.clamp(math.dot(h, heading), -1f, 1f))) / dt * (math.abs(next - at.S) < 6f ? 1f : 0f));
                            if (came > 0f || next < at.S - 0.1f)
                                mostSlow = math.max(mostSlow, math.abs(q.SpeedMps - p.SpeedMps) / dt * (math.abs(next - at.S) < at.In && step > 0f ? 1f : 0f));
                            run.Spine.Sample(next, out _, out _, out float half);
                            float side = SkiCarrierRules.Lateral(line, path, next, SkiCarrierRules.UsableHalfWidth(half), Rested(run, line, path, at, next));
                            off = math.max(off, math.abs(side) - half);
                            if (next > at.S - at.In && next < at.S + at.Out && run.In(q.Position, 0.2f) != null)
                                Check(inThing++ > 0, "TB-RS2", $"run {r}, rider {k}: in a thing at {next:F1} m, the stop is at {at.S:F0} m, {at.In:F0} m in, {at.Out:F0} m out");
                            if (next == at.S)
                                mostSide = math.max(mostSide, math.abs(math.abs(side) - (half - SkiStopRules.EdgeM)));
                            if (next > at.S + at.Out)
                                back = math.max(back, math.abs(side - LateralOn(run, line, path, next, true)));
                            heading = h;
                            p = q;
                            s = next;
                        }
                        worstLate = math.max(worstLate, math.abs(came - eta));
                    }
            Console.WriteLine($"INFO  TB-RS2 {rides} rides with a stop ({refused} had no room to ease over): the line turns at most {mostTurn:F0} deg/s and brakes {mostSlow:F1} m/s2, " +
                              $"stays {-off:F2} m inside the edge; the time to the stop is guessed within {worstLate:F1} s; a frame's step is {mostStep:F3} m too long near it, {plainStep:F3} m elsewhere");
            Check(rides > 200, "TB-RS2", $"only {rides} rides with a stop");
            Check(mostStep < math.max(0.02f, plainStep), "TB-RS2", $"a skier jumps {mostStep:F3} m in a frame");
            Check(mostTurn < 260f, "TB-RS2", $"the skis turn {mostTurn:F0} deg/s near the stop");
            Check(mostSlow < 6f, "TB-RS2", $"the speed changes by {mostSlow:F1} m/s2");
            Check(off < -0.35f, "TB-RS2", $"a skier's middle comes to {off:F2} m from the edge of the trail");
            Check(inThing == 0, "TB-RS2", $"{inThing} frames of a stop are in a thing");
            Check(mostSide < 0.02f && back < 0.02f, "TB-RS2", $"a skier stands {mostSide:F2} m beside its place, or comes back {back:F2} m beside its line");
            Check(worstLate < 12f, "TB-RS2", $"the time to a stop is off by {worstLate:F1} s");
        }

        private static ClearNear Rested(SkiRun run, in SkiLine line, in SkiPath path, in SkiStop at, float s)
        {
            ClearNear near = SkierClear.Near(ref run.Clear, line, path, s);
            near.Stop = at;
            return near;
        }

        /// <summary>Families of two to five, and strangers with other speeds, ride to one place frame by frame. The slots are given as
        /// SkiCarrierSystem.GiveSlot gives them, and who came stays until all are there.</summary>
        private static void RestGroups(List<SkiRun> runs)
        {
            const float dt = 1f / 60f;
            var rnd = new System.Random(5);
            float close = float.MaxValue, others = float.MaxValue, wrong = 0f;
            int groups = 0, members = 0, refused = 0, turned = 0, pairs = 0;
            double spent = 0.0, longest = 0.0;
            for (int r = 0; r < runs.Count; r++)
                foreach (RestSpot spot in runs[r].Table.Rests)
                    for (uint k = 0; k < 10; k++)
                    {
                        SkiRun run = runs[r];
                        SkiPath path = PathOn(run);
                        int n = 2 + (int)(k % 4), faller = k % 5 == 0 ? rnd.Next(n) : -1;
                        bool family = k % 3 != 0;
                        var state = new List<RestComer>();
                        var start = new float[n];
                        float speed = 0f;
                        for (int i = 0; i < n; i++)
                        {
                            SkiLine line = LineOn(run, (uint)r * 1000u + k * 10u + (uint)i);
                            if (family)
                                line.SpeedMps = speed = speed > 0f ? speed : line.SpeedMps;
                            if (PlanOn(run, line, path, spot, 0, SkiStopRules.BrakeMps2, out _))
                                state.Add(new RestComer { Line = line, Path = path, Falls = i == faller, Slot = -1, S = -1e4f });   // not on the trail yet
                        }
                        n = state.Count;
                        for (int i = 1; i < n; i++)
                            start[i] = start[i - 1] + 4f * (float)rnd.NextDouble();
                        var came = new float[n];
                        var due = new float[n];
                        int taken = 0, done = 0;
                        float last = float.MinValue, time = 0f;
                        groups++;
                        members += n;
                        for (; done < n && time < 400f; time += dt)
                            for (int i = 0; i < n; i++)
                            {
                                RestComer c = state[i];
                                if (time < start[i] || came[i] > 0f || c.Slot >= 0 && !c.At.Any)
                                    continue;
                                if (c.S < 0f)
                                {
                                    c.S = 0f;
                                    state[i] = c;
                                }
                                if (c.Slot < 0 && c.S >= spot.S - SkiStopRules.GateM)
                                {
                                    float lastIn = last - time;
                                    var watch = Stopwatch.StartNew();
                                    SkiStopRules.Give(ref run.Spine, ref run.Clear, state, i, spot.S, spot.Side, ref taken, ref lastIn, float.MaxValue);
                                    spent += watch.Elapsed.TotalMilliseconds;
                                    if (groups > 50)
                                        longest = math.max(longest, watch.Elapsed.TotalMilliseconds);
                                    last = lastIn + time;
                                    for (int j = 0; j < n; j++)
                                        if (state[j].Slot >= 0 && due[j] == 0f)
                                        {
                                            due[j] = time + state[j].InS;
                                            done += state[j].At.Any ? 0 : 1;
                                            refused += state[j].At.Any ? 0 : 1;
                                        }
                                    c = state[i];
                                    if (!c.At.Any)
                                        continue;
                                }
                                SkiPose p = PoseOn(run, c.Line, path, c.At, c.S);
                                c.S = SkiCarrierRules.Advance(c.S, dt, p);
                                if (c.At.Any && c.S >= c.At.S)
                                {
                                    c.S = c.At.S;
                                    came[i] = time;
                                    wrong = math.max(wrong, math.abs(time - due[i]));
                                    done++;
                                }
                                if (c.At.Any && c.S > c.At.S - 30f)
                                    for (int j = 0; j < n; j++)
                                        if (j != i && came[j] > 0f)
                                            close = math.min(close, math.distance(PoseOn(run, c.Line, path, c.At, c.S).Position, PoseOn(run, state[j].Line, path, state[j].At, state[j].At.S).Position));
                                state[i] = c;
                            }
                        Check(done == n, "TB-RS3", $"run {r}, group {k}: {n - done} of {n} never come");
                        for (int i = 0; i < n; i++)
                            for (int j = 0; j < i; j++)
                                if (came[i] > 0f && came[j] > 0f)
                                {
                                    pairs++;
                                    turned += came[i] < came[j] ? 1 : 0;
                                    Check(state[i].Slot != state[j].Slot && came[i] < came[j] == state[i].Slot < state[j].Slot, "TB-RS3",
                                          $"run {r}, group {k}: slots {state[j].Slot} and {state[i].Slot} are reached at {came[j]:F1} and {came[i]:F1} s");
                                }
                        // and a skier who passes: its line stays off the ones who stand, in every slot
                        SkiLine passer = LineOn(run, (uint)r * 100u + 50u + k);
                        for (float s = spot.S - 15f; s <= spot.S + 5f; s += 0.25f)
                            for (int o = 0; o < SkiStopRules.Slots; o++)
                                others = math.min(others, math.distance(PoseOn(run, passer, path, default, s).Position, RestPlace(run, spot, o, out _, out _)));
                    }
            Console.WriteLine($"INFO  TB-RS3 {groups} groups, {members} skiers, {refused} ski on; in {turned} of {pairs} pairs the later one comes first; who comes stays {close:F2} m " +
                              $"from the ones who stand, who passes {others:F2} m; the time to the slot is right within {wrong:F2} s; a slot costs {1000.0 * spent / members:F0} us, at most {1000.0 * longest:F0} us");
            // on the inside of a bend they stand closer than SlotM
            Check(close > 1.4f, "TB-RS3", $"a skier comes to {close:F2} m of one who stands");
            Check(others > 1f, "TB-RS3", $"a skier who passes comes to {others:F2} m of one who stands");
            Check(turned > pairs / 10 && refused < members / 20, "TB-RS3", $"{turned} of {pairs} pairs change their order, {refused} of {members} skiers find no slot");
            Check(wrong < 0.5f, "TB-RS3", $"the time to the slot is off by {wrong:F2} s");
        }

        /// <summary>The trail gets another shape under a skier who stands, comes or goes: it stays where it is and eases back to its line.</summary>
        private static void RestReshaped(List<SkiRun> runs)
        {
            int moved = 0, dropped = 0;
            float jump = 0f, along = 0f, back = 0f, step = 0f;
            for (int r = 0; r < runs.Count; r++)
                foreach (RestSpot spot in runs[r].Table.Rests)
                    for (uint k = 0; k < 9; k++)
                    {
                        SkiRun run = runs[r];
                        SkiPath path = PathOn(run);
                        SkiLine line = LineOn(run, (uint)r * 100u + k);
                        if (!PlanOn(run, line, path, spot, 0, SkiStopRules.BrakeMps2, out SkiStop at))
                            continue;
                        float s = at.S + 2f * (k % 3 - 1f), wider = 1f + 0.15f * (k / 3 - 1f);
                        float2 was = PoseOn(run, line, path, at, s).Position;
                        UniformSpine now = run.Spine;
                        now.Half = now.Half.Select(h => h * wider).ToArray();
                        now.Pos = now.Pos.Select(p => p + new float2(1.5f, 0f)).ToArray();
                        float newS = SkiCarrierRules.NearestArc(ref now, was, out _);
                        now.Sample(newS, out float2 mid, out float2 t, out float half);
                        if (!SkiStopRules.Moved(ref at, line, path, s, newS, math.dot(was - mid, new float2(t.y, -t.x)), half))
                        {
                            dropped++;
                            continue;
                        }
                        moved++;
                        float2 before = SkiCarrierRules.Point(ref now, line, path, newS, new ClearNear { Stop = at });
                        jump = math.max(jump, math.abs(math.dot(before - was, new float2(t.y, -t.x))));
                        along = math.max(along, math.abs(math.dot(before - was, t)));
                        for (float x = newS + 0.25f; x < at.S + at.Out + 5f; x += 0.25f)
                        {
                            float2 p = SkiCarrierRules.Point(ref now, line, path, x, new ClearNear { Stop = at });
                            step = math.max(step, math.distance(p, before));
                            before = p;
                            if (x > at.S + at.Out)
                                back = math.max(back, math.distance(p, SkiCarrierRules.Point(ref now, line, path, x)));
                        }
                    }
            Console.WriteLine($"INFO  TB-RS5 {moved} skiers at a stop when the trail moved ({dropped} dropped): they jump {jump:F3} m aside and {along:F3} m along it (as every skier on a trail that moves); the longest step of 0.25 m is {step:F2} m");
            Check(moved > 200 && jump < 0.01f && along < 0.5f && back < 0.01f && step < 0.8f, "TB-RS5", $"{moved} skiers, a jump of {jump:F3} m, a step of {step:F2} m, {back:F2} m beside the line after it");
        }

        private static void RestCost(List<SkiRun> runs)
        {
            const int n = 2000;
            var rnd = new System.Random(8);
            List<SkiRun> with = runs.Where(r => r.Table.Rests.Length > 0).ToList();
            var on = new SkiRun[n];
            var lines = new SkiLine[n];
            var paths = new SkiPath[n];
            var stops = new SkiStop[n];
            var at = new float[n];
            for (int i = 0; i < n; i++)
            {
                on[i] = with[rnd.Next(with.Count)];
                lines[i] = LineOn(on[i], (uint)i);
                paths[i] = PathOn(on[i]);
                if (PlanOn(on[i], lines[i], paths[i], on[i].Table.Rests[0], 0, SkiStopRules.BrakeMps2, out stops[i]))
                    at[i] = stops[i].S - 20f * (float)rnd.NextDouble();
            }
            float sink = 0f;
            double Run(bool stop)
            {
                double best = double.MaxValue;
                for (int rep = 0; rep < 150; rep++)
                {
                    var watch = Stopwatch.StartNew();
                    for (int i = 0; i < n; i++)
                    {
                        SkiStop p = stop ? stops[i] : default;
                        SkiPose a = PoseOn(on[i], lines[i], paths[i], p, at[i]);
                        sink += a.Position.x;
                    }
                    best = Math.Min(best, watch.Elapsed.TotalMilliseconds * 1000.0 / n);
                }
                return best;
            }
            Run(false);
            Run(true);
            double plain = Run(false), rests = Run(true);
            Console.WriteLine($"INFO  TB-RS4 a pose costs {plain:F3} us, near a stop {rests:F3} us (one thread, JIT; {sink:F0})");
            Check(rests - plain < 0.3, "TB-RS4", $"a stop costs {rests - plain:F2} us more a pose");
        }
    }
}
