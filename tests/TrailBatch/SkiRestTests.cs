// TB-RS: skiers who stop at the side of a trail (SkiRestSpots, SkiStopRules), on random runs with park features, signs and masts.
// - RS-1  a place is free: no thing, road or other run within reach of any of its skiers, and it is far from both ends.
// - RS-2  a skier rides its whole run with a stop, frame by frame: it stands at the edge, outside the way of the others, never leaves the
//         trail or stands in a thing; no jump in place, speed or direction; after the way back it is on its own line again.
// - RS-3  a group: nobody skis through the ones who stand. RS-4 the cost for a skier and frame.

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

        private static void RestGroups(List<SkiRun> runs)
        {
            // the others stand while one more comes: its way to its place keeps off them, and off the one below it
            float close = float.MaxValue, others = float.MaxValue;
            for (int r = 0; r < runs.Count; r++)
                foreach (RestSpot spot in runs[r].Table.Rests)
                    for (uint k = 0; k < 8; k++)
                    {
                        SkiRun run = runs[r];
                        SkiLine line = LineOn(run, (uint)r * 100u + 50u + k);
                        SkiPath path = PathOn(run);
                        int slot = 1 + (int)(k % (SkiStopRules.Slots - 1));
                        if (PlanOn(run, line, path, spot, slot, SkiStopRules.BrakeMps2, out SkiStop at))
                            for (float s = at.S - at.In; s <= at.S; s += 0.25f)
                                for (int o = 0; o < slot; o++)
                                    close = math.min(close, math.distance(PoseOn(run, line, path, at, s).Position, RestPlace(run, spot, o, out _, out _)));
                        // and a skier who passes: its line stays off the ones who stand
                        for (float s = spot.S - 15f; s <= spot.S + 5f; s += 0.25f)
                            for (int o = 0; o < SkiStopRules.Slots; o++)
                                others = math.min(others, math.distance(PoseOn(run, line, path, default, s).Position, RestPlace(run, spot, o, out _, out _)));
                    }
            Console.WriteLine($"INFO  TB-RS3 the next one of a group comes to {close:F2} m of the others; a skier who passes comes to {others:F2} m");
            // on the inside of a bend they stand closer than SlotM
            Check(close > 1.4f, "TB-RS3", $"a skier comes to {close:F2} m of one who stands");
            Check(others > 1f, "TB-RS3", $"a skier who passes comes to {others:F2} m of one who stands");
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
