// The bridge summer op clears the 1.1 trails' snow too (TrailSnowRules.ClearSnow, TrailSnowSystem.DevClearSnow). Dev seam, no player path.
//   TB-R155a  ClearSnow: a winter trail (made pack + natural snow) reads 0 m on every segment, Closed, open factor 0, all segments bare,
//             guns stopped; it returns the deepest segment before; the saved buffer it writes holds 0 mm
//   TB-R155b  ReadAfterClear: a snapshot from the clear frame or before is ignored, a later one is read (wrap-safe); 0 = never cleared
//   TB-R155c  July after the clear (the season rules, out of the gun and open season): passes with the ignored old snapshot keep 0 m;
//             a fresh read of 0 keeps it closed; a summer snowfall read out of the open season still never opens it (GatedState)
//   TB-R155d  wiring: the system gates its natural read through ReadAfterClear, the bridge summer op calls DevClearSnow and replies
//             trailsCleared + trailSelfCheck

using System;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SummerClearTests()
        {
            uint frame = 1;
            TrailSnowModel m = WinterTrail(ref frame, 0f);   // the guns built the made pack
            float before = MaxDepth(m);
            Check(before >= 1f && m.State == RunSnowState.Open, "TB-R155a", $"setup: a winter made pack {before:F2} m, {m.State}");
            float deepest = TrailSnowRules.ClearSnow(m, frame);
            Check(Math.Abs(deepest - before) < 1e-4f, "TB-R155a", $"returns the deepest segment before ({deepest:F2} vs {before:F2} m)");
            Check(MaxDepth(m) == 0f && m.Made.All(x => x == 0f) && m.Natural.All(x => x == 0f) && m.RawNatural.All(x => x == 0f),
                  "TB-R155a", "made pack and natural snow are 0 on every segment");
            Check(m.State == RunSnowState.Closed && m.Published == 0f && m.MeanDepthM == 0f, "TB-R155a",
                  $"Closed, open factor 0, mean 0 (got {m.State}, {m.Published}, {m.MeanDepthM})");
            Check(Enumerable.Range(0, m.Count).All(i => (m.Flags[i] & TrailSnowRules.SegBare) != 0 && (m.Flags[i] & (TrailSnowRules.SegMaking | TrailSnowRules.SegIcy)) == 0),
                  "TB-R155a", "every segment bare, none making or icy");
            Check(m.TrailGun == RunSnowRules.PackGun.Stopped && !TrailSnowRules.AnyMaking(m), "TB-R155a", "the guns stopped");
            RunSnow rs = TrailSnowRules.ToRunSnow(m, TrailSnowRules.NaturalFresh(m, frame));
            Check(rs.State == RunSnowState.Closed && rs.Multiplier == 0f && rs.MeanDepthM == 0f && rs.Source == RunSnowSource.Measured,
                  "TB-R155a", $"the readers' view: {rs.State}, multiplier {rs.Multiplier}, mean {rs.MeanDepthM}, {rs.Source}");
            var into = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, into, null);
            Check(into.All(s => s.m_DepthMm == 0), "TB-R155a", "the saved buffer holds 0 mm");
            Check(TrailSnowRules.ClearSnow(null, 1) == 0f, "TB-R155a", "a null model is a no-op");

            Check(TrailSnowRules.ReadAfterClear(5, 0) && !TrailSnowRules.ReadAfterClear(100, 100) && !TrailSnowRules.ReadAfterClear(99, 100) &&
                  TrailSnowRules.ReadAfterClear(101, 100) && TrailSnowRules.ReadAfterClear(5, uint.MaxValue - 5) &&
                  !TrailSnowRules.ReadAfterClear(uint.MaxValue - 6, uint.MaxValue - 5), "TB-R155b", "older-or-same snapshots ignored, later read, wrap-safe");

            // TB-R155c: July passes (seasons on, out of the gun and the open season)
            uint clearedAt = frame;
            uint oldSnap = frame - 100;   // the readback before "Remove snow" still holds 2.2 m
            float[] winterRead = Fill(m.Count, WinterNaturalM);
            for (int k = 0; k < 6; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SummerJuly(frame, oldSnap);
                TrailSnowRules.Step(m, e, TrailSnowRules.ReadAfterClear(oldSnap, clearedAt) ? winterRead : null, null);
            }
            Check(MaxDepth(m) == 0f && m.State == RunSnowState.Closed, "TB-R155c",
                  $"the old snapshot is ignored: {MaxDepth(m):F2} m, {m.State}");
            for (int k = 0; k < 6; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowRules.Step(m, SummerJuly(frame, frame), Fill(m.Count, 0f), null);
            }
            Check(MaxDepth(m) == 0f && m.State == RunSnowState.Closed, "TB-R155c", $"a fresh 0 read keeps it bare and closed ({m.State})");
            for (int k = 0; k < 48; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SummerJuly(frame, frame);
                e.MorningCheck = k % 24 == 0;
                TrailSnowRules.Step(m, e, winterRead, null);
            }
            Check(m.State == RunSnowState.Closed, "TB-R155c", $"a snowfall read out of the open season never opens it ({m.State}, {MaxDepth(m):F2} m)");

            string root = FindRepoRoot();
            string sys = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailSnowSystem.cs"));
            string dev = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailSnowSystem.Dev.cs"));
            string summer = File.ReadAllText(Path.Combine(root, "tools", "testbridge", "Ski", "TestBridgeSystem.Summer.cs"));
            Check(sys.Contains("TrailSnowRules.ReadAfterClear(snapFrame, m_ClearedAtFrame) ? NaturalOf(m) : null") && sys.Contains("m_ClearedAtFrame = 0;"),
                  "TB-R155d", "the pass ignores snapshots from before the clear; a load resets the clear frame");
            Check(dev.Contains("internal int DevClearSnow(out int deepestCm, out int failures, out string detail)") && dev.Contains("TrailSnowRules.ClearSnow(kv.Value, m_ClearedAtFrame)") &&
                  dev.Contains("m_Injection.GetRunSnow(e, default, 0f, 0f)"), "TB-R155d", "DevClearSnow clears every model and self-checks through GetRunSnow");
            Check(summer.Contains("GetMethod(\"DevClearSnow\", SummerFlags)") && summer.Contains("[\"trailsCleared\"] = trailsCleared") &&
                  summer.Contains("[\"trailSelfCheck\"]"), "TB-R155d", "the bridge summer op calls DevClearSnow and replies the count and the self-check");
        }

        // TB-R155e..g: the draw readout's ring rater (D17 cost). Measured in game: dragging an 894 m stroke ran at 50.9 fps against 64 without the tool
        // (p99 44 ms): the ring rater ran at every readout (6 frames).
        private static void RingCostTests()
        {
            // TB-R155e: the rule
            Check(!TrailRules.RingDue(true, true, TrailRules.RingSettleFrames - 1, 500f) && TrailRules.RingDue(true, true, TrailRules.RingSettleFrames, 500f) &&
                  !TrailRules.RingDue(true, false, 100, 500f) && !TrailRules.RingDue(false, true, 100, 500f), "TB-R155e",
                  "the ring rates only an estimate, on a stroke unchanged for RingSettleFrames");
            Check(TrailRules.RingSettleFrames >= 6 && TrailRules.RingSettleFrames <= 20, "TB-R155e", $"settle {TrailRules.RingSettleFrames} frames is about 0.1-0.3 s");

            // TB-R155f: the schedule over a scripted stroke: 5 s of drawing at 60 fps (the stroke grows every frame), a 1 s pause, 2 s more,
            // the release. Before: a ring rate at every readout. Now: one per pause, one at the release (the pending readout).
            const int LiveEvery = 6;
            int oldRates = 0, newRates = 0, readouts = 0;
            int rawCount = 0, rawAtLive = -1, liveFrame = 0;
            bool estimate = false, have = false;
            for (int frame = 0; frame < 8 * 60; frame++)
            {
                bool moving = frame < 5 * 60 || frame >= 6 * 60;
                if (moving)
                    rawCount++;
                if (rawCount != rawAtLive && frame % LiveEvery == 0)
                {
                    readouts++;
                    oldRates++;
                    rawAtLive = rawCount;
                    liveFrame = frame;
                    estimate = true;
                    have = true;
                }
                else if (have && TrailRules.RingDue(estimate, rawCount == rawAtLive, frame - liveFrame, 500f))
                {
                    newRates++;
                    estimate = false;
                }
            }
            newRates++;   // the release: the pending readout rates
            Check(newRates == 2 && oldRates >= 60, "TB-R155f", $"ring rates over the stroke: {oldRates} before, {newRates} now ({readouts} readouts)");

            // TB-R155g: one ring rate of an 894 m trail on rough terrain, timed (managed code in the host; the game's cost is of the same order)
            var raw = new System.Collections.Generic.List<Unity.Mathematics.float3>();
            for (int k = 0; k <= 168; k++)
            {
                float z = -5f * k;
                raw.Add(new Unity.Mathematics.float3(60f * (float)Math.Sin(k * 0.05f), z, 30f));
            }
            TrailShape shape = TrailRules.Smooth(raw);
            float2[] ring = RunSourceRules.TrailRing(shape);
            Func<Unity.Mathematics.double2, double> h = p => 1200.0 + 0.32 * p.y + 6.0 * Math.Sin(p.x * 0.03) * Math.Cos(p.y * 0.021);
            var ys = new float[ring.Length];
            for (int k = 0; k < ring.Length; k++)
                ys[k] = (float)h(new Unity.Mathematics.double2(ring[k].x, ring[k].y));
            var sampler = new FnSampler { F = h };
            var grid = new SlopeGrid();
            var res = new SlopeResult();
            RateStatus st = SkiRunRater.Rate(Nodes(ring, ys), ring.Length, ParityOrigin, ref sampler, ParityTexel, 0, grid, null, res, out int _, out float _, out float _);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int Reps = 10;
            for (int r = 0; r < Reps; r++)
                SkiRunRater.Rate(Nodes(ring, ys), ring.Length, ParityOrigin, ref sampler, ParityTexel, 0, grid, null, res, out int _, out float _, out float _);
            double ms = sw.Elapsed.TotalMilliseconds / Reps;
            // the rest of a readout, for the share: the smoothing, the spine profile and the snow shares (the height function of the host)
            Func<float2, float> h2 = p => (float)h(new double2(p.x, p.y));
            sw.Restart();
            for (int r = 0; r < Reps; r++)
            {
                TrailShape again = TrailRules.Smooth(raw);
                TrailRules.Profile(again, h2);
                TrailRules.SnowShares(again, h2, 1100f, 1000f, out float _, out float _);
            }
            double restMs = sw.Elapsed.TotalMilliseconds / Reps;
            float len = TrailRules.LengthM(shape);
            Check(st == RateStatus.Rated && len > 850f && len < 950f, "TB-R155g", $"the {len:F0} m trail rates ({st})");
            Console.WriteLine($"INFO TB-R155g ring rate of a {len:F0} m trail: {ms:F2} ms a call, the rest of a readout {restMs:F2} ms (host, .NET 8); " +
                              $"over the scripted 8 s stroke the ring costs {oldRates * ms:F0} ms before, {newRates * ms:F0} ms now");
        }

        // TB-R155h (T2): an old run with a conversion plan draws on the piste map as the trails it becomes (their outline rings in its band
        // color, the 1.1 look), and the conversion preview leaves it to the map; bowls, lost runs and unplanned runs keep their polygon.
        // An old save at night drew the band-colored polygon with the preview's corridor green on top: one wide neon-green outline.
        private static void PlannedOutlineTests()
        {
            string sys = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string map = File.ReadAllText(Path.Combine(sys, "SkiPisteMapSystem.cs"));
            string ov = File.ReadAllText(Path.Combine(sys, "TrailConvertOverlaySystem.cs"));
            string conv = File.ReadAllText(Path.Combine(sys, "TrailConvertSystem.cs"));
            Check(map.Contains("else if (PlannedPieces(row.Entity, room, out n))") && map.Contains("RunSourceRules.TrailRing(t.Shape)") &&
                  map.Contains("m_Convert.Revision != m_BuiltConvertRevision ? \"conversion changed\""), "TB-R155h",
                  "the piste map draws a planned old run as its trails' rings and rebuilds on a conversion change");
            Check(ov.Contains("if (m_PisteMap.DrawsPlanOf(kv.Key))"), "TB-R155h", "the conversion preview leaves a run the map draws as its trails");
            Check(conv.Contains("(plan.Class == ConvertClass.Corridor || plan.Class == ConvertClass.Network) && plan.Trails.Count > 0"), "TB-R155h",
                  "only corridors and networks with trails draw as trails (bowls and lost runs keep their old outline)");
            // the planned ring of a corridor is a closed 1.1 outline: both walls and both ends of the trail
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, -300f), 40f);
            float2[] ring = RunSourceRules.TrailRing(s);
            float minX = ring.Min(p => p.x), maxX = ring.Max(p => p.x);
            Check(ring.Length >= 6 && Math.Abs(maxX - minX - 40f) < 2f, "TB-R155h", $"the planned ring spans the trail width ({maxX - minX:F1} m of 40)");
        }

        private static TrailSnowEnv SummerJuly(uint frame, uint snapFrame)
        {
            TrailSnowEnv e = SummerEnv(frame, true);
            e.SnapshotFrame = snapFrame;
            e.Seasons = true;
            e.OpenSeason = false;
            return e;
        }
    }
}
