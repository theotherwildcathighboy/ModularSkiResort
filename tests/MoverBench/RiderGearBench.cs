// B-6: the riders' gear pose at 500 riders (SkiRiderGearSystem.PoseJob's math: RiderGearRules seat and line poses, the chair or
// anchor frame, the terrain frame of a line rider) and the skiers' pole counter-rotation at 500 skiers (SkiCarrierSystem.MoveJob's
// added math: RiderGearRules.PoleCounterRad + CounterPose). One thread on the .NET 8 JIT; the game runs both as Burst
// IJobParallelFor on the workers, so these are upper bounds of the worker time. The main thread's per-frame check of the geared riders
// (dictionary lookups, no math) is not in this host: the "Riders [gear]" cost line measures it in the game.
// Gate: each pass under 0.3 ms at p95 (the budget: < 0.3 ms per tick at 500 riders), after a timed warm-up (Warm).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace MoverBench
{
    internal static class RiderGearBench
    {
        private const int Riders = 500, Passes = 600;
        private const float BudgetMs = 0.3f;

        private struct Rider
        {
            public byte Mode, Board;
            public float3 Seat;          // the Relative (chair frame) or the line slot (anchor frame)
            public float3 ChairPos;
            public quaternion ChairRot;
            public float Scale;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "bench/B-6";
            var rnd = new Unity.Mathematics.Random(0xB6u);
            var riders = new Rider[Riders];
            for (int i = 0; i < Riders; i++)
            {
                byte mode = i < 200 ? RiderGearRules.ModeFixedGrip : i < 400 ? RiderGearRules.ModeDetachable : RiderGearRules.ModeLine;
                int seats = mode == RiderGearRules.ModeFixedGrip ? 3 : 4;
                float3 seat = mode == RiderGearRules.ModeLine
                    ? new float3(SkiLiftDayRules.CorralSlot(i - 400, SkiLiftDayRules.LineSideM("detachable"), out _).x, 0f, SkiLiftDayRules.CorralSlot(i - 400, SkiLiftDayRules.LineSideM("detachable"), out _).y)
                    : SkiCustodyRules.SeatOffset(i % seats, seats, true, mode == RiderGearRules.ModeFixedGrip ? 0.15f : 0.4f,
                                                 mode == RiderGearRules.ModeFixedGrip ? -0.16f : 0.073f);
                riders[i] = new Rider
                {
                    Mode = mode,
                    Board = SkiCarrierRules.BoardOf((uint)(i * 2654435761u)),
                    Seat = seat,
                    ChairPos = new float3(rnd.NextFloat(-3000f, 3000f), rnd.NextFloat(500f, 1500f), rnd.NextFloat(-3000f, 3000f)),
                    ChairRot = quaternion.Euler(rnd.NextFloat(-0.4f, 0.4f), rnd.NextFloat(0f, 6.28f), rnd.NextFloat(-0.1f, 0.1f)),
                    Scale = (i % 9) == 0 ? 0.7f : 1f,
                };
            }
            var outPos = new float3[Riders * 2];
            var outRot = new quaternion[Riders * 2];
            var samples = new float[Passes];
            Warm(() => GearPass(riders, outPos, outRot));
            for (int p = 0; p < Passes; p++)
            {
                long t0 = Stopwatch.GetTimestamp();
                GearPass(riders, outPos, outRot);
                samples[p] = Ms(t0);
            }
            Stats(samples, out float g50, out float g95, out float gmax);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "BENCH B-6 rider gear pose ({0} riders: 200 triple seats, 200 quad seats, 100 in a line; skis or board + poles; one thread, JIT): " +
                "p50 {1:F3} / p95 {2:F3} / max {3:F3} ms per pass ({4:F3} us per rider at p50)", Riders, g50, g95, gmax, g50 * 1000.0 / Riders));
            check(g95 < BudgetMs, W, $"rider gear pose p95 {g95:F3} ms at {Riders} riders (budget {BudgetMs} ms)");

            // the skiers' pole counter-rotation: 500 skiers on slopes 0-35 deg, rolls and cross slopes as on the runs
            var bodies = new quaternion[Riders];
            var normals = new float3[Riders];
            var pitches = new float[Riders];
            for (int i = 0; i < Riders; i++)
            {
                float slope = math.radians(rnd.NextFloat(0f, 35f)), cross = math.radians(rnd.NextFloat(-15f, 15f));
                float3 fwd = math.normalize(new float3(rnd.NextFloat(-1f, 1f), 0f, rnd.NextFloat(-1f, 1f)));
                float3 rightH = new float3(fwd.z, 0f, -fwd.x);
                float3 behind = -fwd * 1.5f + new float3(0f, math.tan(slope) * 1.5f, 0f), ahead = fwd * 1.5f - new float3(0f, math.tan(slope) * 1.5f, 0f);
                float3 left = -rightH * 1.5f + new float3(0f, math.tan(cross) * 1.5f, 0f), right = rightH * 1.5f - new float3(0f, math.tan(cross) * 1.5f, 0f);
                normals[i] = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
                float roll = SkiCarrierRules.StackRoll(math.radians(rnd.NextFloat(-25f, 25f)), SkiCarrierRules.CrossSlope(normals[i], fwd));
                float down = SkiCarrierRules.SlopeDown(behind, ahead);
                pitches[i] = SkiCarrierRules.BodySlopeShare * down + math.radians(SkiCarrierRules.ForwardTiltDeg);
                bodies[i] = SkiCarrierRules.BodyRotation(fwd, SkiCarrierRules.RollUp(fwd, roll), down, SkiCarrierRules.BodySlopeShare,
                    math.radians(SkiCarrierRules.ForwardTiltDeg), 0f);
            }
            Warm(() => PolePass(bodies, normals, pitches, outPos, outRot));
            float worstMargin = float.MaxValue;
            for (int p = 0; p < Passes; p++)
            {
                long t0 = Stopwatch.GetTimestamp();
                PolePass(bodies, normals, pitches, outPos, outRot);
                samples[p] = Ms(t0);
            }
            for (int i = 0; i < Riders; i++)
            {
                float c = RiderGearRules.PoleCounterRad(bodies[i], normals[i], pitches[i], RiderGearRules.TipMarginM);
                worstMargin = math.min(worstMargin, RiderGearRules.TipClearance(bodies[i], normals[i], c));
            }
            Stats(samples, out float p50, out float p95, out float pmax);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "BENCH B-6 skier pole counter-rotation ({0} skiers, slopes 0-35 deg, one thread, JIT): p50 {1:F3} / p95 {2:F3} / max {3:F3} ms per " +
                "pass ({4:F3} us per skier at p50); least tip margin {5:F3} m", Riders, p50, p95, pmax, p50 * 1000.0 / Riders, worstMargin));
            check(p95 < BudgetMs, W, $"pole counter-rotation p95 {p95:F3} ms at {Riders} skiers (budget {BudgetMs} ms)");
            check(worstMargin >= RiderGearRules.TipMarginM - 1e-4f, W, $"a pole tip {worstMargin:F3} m over the snow");
        }

        private static void GearPass(Rider[] riders, float3[] outPos, quaternion[] outRot)
        {
            for (int i = 0; i < riders.Length; i++)
            {
                Rider r = riders[i];
                if (r.Mode == RiderGearRules.ModeLine)
                {
                    // the anchor frame x Relative, then the terrain frame from four probes (an analytic hill as the height field)
                    float3 body = r.ChairPos + math.mul(r.ChairRot, r.Seat);
                    float3 fwd = math.mul(r.ChairRot, new float3(0f, 0f, 1f));
                    fwd = math.normalizesafe(new float3(fwd.x, 0f, fwd.z), new float3(0f, 0f, 1f));
                    float3 right = new float3(fwd.z, 0f, -fwd.x);
                    float3 boot = body + fwd * (RiderGearRules.StandBootZ * r.Scale);
                    boot.y = Height(boot);
                    float3 behind = boot - fwd * RiderGearRules.SkiTailM, ahead = boot + fwd * RiderGearRules.SkiTipM;
                    float3 left = boot - right * 0.5f, rgt = boot + right * 0.5f;
                    behind.y = Height(behind);
                    ahead.y = Height(ahead);
                    left.y = Height(left);
                    rgt.y = Height(rgt);
                    quaternion ground = RiderGearRules.GroundRotation(behind, ahead, left, rgt);
                    RiderGearRules.LineGear(r.Board, true, boot, ground, out outPos[2 * i], out outRot[2 * i]);
                    if (r.Board == SkiCarrierRules.BoardNone)
                    {
                        float cross = SkiCarrierRules.CrossSlope(SkiCarrierRules.TerrainNormal(behind, ahead, left, rgt), fwd);
                        RiderGearRules.LinePoles(boot, quaternion.LookRotationSafe(fwd, math.up()), cross, out outPos[2 * i + 1], out outRot[2 * i + 1]);
                    }
                    continue;
                }
                RiderGearRules.SeatGear(r.Mode, r.Board, true, r.Seat, r.Scale, out float3 gp, out quaternion gr);
                outPos[2 * i] = r.ChairPos + math.mul(r.ChairRot, gp);
                outRot[2 * i] = math.mul(r.ChairRot, gr);
                if (r.Board == SkiCarrierRules.BoardNone)
                {
                    RiderGearRules.SeatPoles(r.Mode, r.Seat, r.Scale, out float3 pp, out quaternion pr);
                    outPos[2 * i + 1] = r.ChairPos + math.mul(r.ChairRot, pp);
                    outRot[2 * i + 1] = math.mul(r.ChairRot, pr);
                }
            }
        }

        private static void PolePass(quaternion[] bodies, float3[] normals, float[] pitches, float3[] outPos, quaternion[] outRot)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                float c = RiderGearRules.PoleCounterRad(bodies[i], normals[i], pitches[i], RiderGearRules.TipMarginM);
                RiderGearRules.CounterPose(float3.zero, bodies[i], c, out outPos[i], out outRot[i]);
            }
        }

        /// <summary>Runs the pass for 0.6 s first: tiered JIT recompiles a hot method (tier 0, the PGO tier, tier 1) on a background thread
        /// about 100 ms after it is hot, so a count of warm-up passes can time the slower tiers.</summary>
        private static void Warm(Action pass)
        {
            long t0 = Stopwatch.GetTimestamp();
            while (Ms(t0) < 600f)
                pass();
        }

        private static float Height(float3 p) => 900f + 40f * math.sin(p.x * 0.01f) + 25f * math.cos(p.z * 0.013f);

        private static float Ms(long t0) => (float)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);

        private static void Stats(float[] s, out float p50, out float p95, out float max)
        {
            var sorted = (float[])s.Clone();
            Array.Sort(sorted);
            p50 = sorted[sorted.Length / 2];
            p95 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))];
            max = sorted[sorted.Length - 1];
        }
    }
}
