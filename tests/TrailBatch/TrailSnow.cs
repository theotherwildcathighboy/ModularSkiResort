// T3 (PLAN-1.1): the per-segment trail snow model, TrailSnowRules.cs. Cases TB-S1..TB-S9:
//   TB-S1  layout: segment count by the step, areas sum to the plan area, arc bands, the sun factor (aspect x grade)
//   TB-S2  the saved buffer: resample by arc length (depth kept on average, never throws), Write keeps unknown flag bits, Seed reads back
//   TB-S3  narrow trails open on made snow (snowmaking and groomed, 12 m wide, no natural snow); natural ones stay closed
//   TB-S4  a steep sunny ungroomed trail ices over through a thaw and a refreeze; a shady or nightly groomed one does not; fresh snow clears it
//   TB-S5  continuity: a trail with a bare run-out closes although 85 % of it is covered; the area rule alone keeps it open
//   TB-S6  the bill: sum of segment area x rate (piste: making area, cold area; cat track: TrackUpkeep), the plan scales grooming
//   TB-S7  save / load: Write then Seed gives the same made pack within half a mm; a load opens a trail on the keep bar
//   TB-S8  G-P6 stand-in: 100 trails of 1 km (10,000 segments) per pass, p50 on this host
//   TB-S9  G-B: the 1.0.5 soak (R0b, tests/TrailBatch/data/gb-soak-1.0.5.tsv) against the converted trails on the same air, per climate
// Numbers print as INFO lines; every tolerance is a named constant with its reason.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const float SnowDt = 0.25f;   // game hours per host pass (S0's step)

        private static void TrailSnowTests()
        {
            SnowLayout();
            SnowBuffer();
            SnowNarrowOpens();
            SnowIce();
            SnowContinuity();
            SnowBill();
            SnowSaveLoad();
            SnowUndo();
            SnowEditTests();
            SnowPerf();
            SnowRelayoutSpread();
            SnowGb();
        }

        // TB-S12: undo of a delete. The snapshot is a copy of the buffer; the re-created trail is laid and seeded from it as on a load
        private static void SnowUndo()
        {
            TrailSnowModel m = SnowLine(600f, 30f, TrailRules.TrailGroomed, 0, 1000f, 150f);
            for (int i = 0; i < m.Count; i++)
            {
                m.Made[i] = 0.2f + 0.013f * i;
                m.Wear[i] = 7 * i;
                m.GroomFrame[i] = 5000 + i;
                m.IceFrame[i] = i % 5 == 0 ? 900 + i : 0;
                m.Flags[i] = i % 5 == 0 ? TrailSnowRules.SegIcy : 0;
                m.Aux[i] = i;
            }
            var saved = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, saved, null);
            saved[3].m_Flags |= 1 << 20;   // an unknown bit
            SkiTrailSnow[] buffer = (SkiTrailSnow[])saved.Clone();
            bool same = true, groomed = true;
            for (int cycle = 0; cycle < 20; cycle++)   // delete, undo, a write-through; again and again
            {
                var snapshot = (SkiTrailSnow[])buffer.Clone();
                TrailSnowModel back = SnowLine(600f, 30f, TrailRules.TrailGroomed, 0, 1000f, 150f);
                RunSnowRules.PackParams p = TrailSnowRules.PackFor(back.Features, 0f, RunSnowRules.DefaultSnowmakingMarginC, out _);
                TrailSnowRules.Seed(back, snapshot, p, out bool resampled);
                buffer = new SkiTrailSnow[back.Count];
                TrailSnowRules.Write(back, buffer, snapshot);
                same &= !resampled && buffer.Length == saved.Length && buffer.Zip(saved, (a, b) => a.Equals(b)).All(x => x);
                groomed &= TrailRibbonRules.GroomedOnce(back);
            }
            Check(same && groomed, "TB-S12a", "20 delete and undo rounds give back the same made snow, wear, grooming and ice, unknown bits kept");
            TrailSnowModel bare = SnowLine(600f, 30f, TrailRules.TrailGroomed, 0, 1000f, 150f);
            TrailSnowRules.Seed(bare, null, TrailSnowRules.PackFor(bare.Features, 0f, RunSnowRules.DefaultSnowmakingMarginC, out _), out _);
            Check(bare.Made.All(x => x == 0f) && bare.Wear.All(x => x == 0f) && !TrailRibbonRules.GroomedOnce(bare), "TB-S12b",
                  "a trail without the buffer comes back as a new one");
        }

        /// <summary>A straight trail from (0, 0) toward +z (or -z) of the given length and width, falling from top to top - drop.</summary>
        private static TrailSnowModel SnowLine(float lengthM, float widthM, byte kind, int flags, float top, float drop, bool southward = true)
        {
            float2 a = float2.zero, b = new float2(0f, southward ? -lengthM : lengthM);
            TrailShape s = TrailRules.Line(a, b, widthM);
            return TrailSnowRules.Layout(s, TrailRules.DefaultStepCm, kind, flags, p => top - drop * math.length(p) / lengthM);
        }

        private static TrailSnowEnv SnowEnv(float airAtBase, float baseHeight, bool day, bool night, uint frame, float dt = SnowDt) => new TrailSnowEnv
        {
            AirAtBaseC = airAtBase, BaseHeight = baseHeight, LapsePerM = 0.01f, FreezingC = 0f, MarginC = RunSnowRules.DefaultSnowmakingMarginC,
            GunSeason = true, DtHours = dt, Frame = frame, Day = day, Night = night, TrafficLoad = TrailSnowRules.EstimatedTrafficLoad, Continuity = true,
        };

        private static float[] Fill(int n, float v)
        {
            var a = new float[n];
            for (int i = 0; i < n; i++) a[i] = v;
            return a;
        }

        // TB-S1
        private static void SnowLayout()
        {
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailGroomed, 0, 1000f, 300f);
            Check(m.Count == 100, "TB-S1a", $"1 km at 10 m = 100 segments (got {m.Count})");
            Check(Near(m.PlanAreaM2, 30000f, 1f), "TB-S1b", $"segment areas sum to the plan area (got {m.PlanAreaM2:F1})");
            int[] perBand = new int[RunSnowRules.ContinuityBands];
            foreach (int b in m.Band) perBand[b]++;
            Check(perBand.Min() >= 12 && perBand.Max() <= 13 && m.Band[0] == 0 && m.Band[m.Count - 1] == RunSnowRules.ContinuityBands - 1,
                "TB-S1c", "eight arc bands, band 0 at the top, the last at the run-out");
            Check(Near(m.Grade[50], 0.3f, 0.01f) && Near(m.Elev[0], 998.5f, 0.1f), "TB-S1d", $"grade 30 % and heights at the segment middles ({m.Grade[50]:F3}, {m.Elev[0]:F1})");
            Check(Near(m.Sun[50], 1f, 1e-3f), "TB-S1e", "a 30 % slope falling to -z faces the sun fully");
            TrailSnowModel north = SnowLine(1000f, 30f, TrailRules.TrailGroomed, 0, 1000f, 300f, southward: false);
            Check(north.Sun[50] == 0f, "TB-S1f", "a slope falling to +z is in the shade");
            Check(TrailSnowRules.SegmentCount(14f, 1000) == 1 && TrailSnowRules.SegmentCount(0f, 1000) == 1 && TrailSnowRules.SegmentCount(26f, 1000) == 3,
                "TB-S1g", "segment counts round, at least 1");
        }

        // TB-S2
        private static void SnowBuffer()
        {
            var old = new SkiTrailSnow[100];
            for (int i = 0; i < old.Length; i++)
                old[i] = new SkiTrailSnow { m_DepthMm = 500 + 10 * i, m_Wear = i * 5, m_GroomFrame = 1000 + i, m_IceFrame = i % 7 == 0 ? 77 : 0, m_Flags = 1 << 20, m_Aux = i, m_Version = 1 };
            SkiTrailSnow[] r = TrailSnowRules.Resample(old, 37);
            double meanOld = old.Average(x => x.m_DepthMm), meanNew = r.Average(x => x.m_DepthMm);
            Check(r.Length == 37 && Math.Abs(meanNew - meanOld) / meanOld < 0.02, "TB-S2a", $"resample 100 -> 37 keeps the mean depth ({meanOld:F0} -> {meanNew:F0} mm)");
            Check(r[0].m_DepthMm < r[36].m_DepthMm && r.All(x => (x.m_Flags & (1 << 20)) != 0), "TB-S2b", "order and unknown bits survive the resample");
            Check(TrailSnowRules.Resample(null, 5).Length == 5 && TrailSnowRules.Resample(old, 0).Length == 0 && TrailSnowRules.Resample(new SkiTrailSnow[0], 3)[2].m_DepthMm == 0,
                "TB-S2c", "empty and zero cases never throw");
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailGroomed, 0, 1000f, 300f);
            RunSnowRules.PackParams p = TrailSnowRules.PackFor(m.Features, 0f, 3.3f, out _);
            TrailSnowRules.Seed(m, old, p, out bool res);
            Check(!res && Near(m.Made[10], 0.6f, 1e-4f) && m.GroomFrame[10] == 1010, "TB-S2d", "Seed reads an aligned buffer as is");
            m.Flags[3] |= TrailSnowRules.SegIcy;
            var into = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, into, old);
            Check((into[3].m_Flags & (1 << 20)) != 0 && (into[3].m_Flags & TrailSnowRules.SegIcy) != 0 && into[10].m_DepthMm == 600,
                "TB-S2e", "Write keeps the bits it does not own (the spare rule) and writes its own");
            TrailSnowModel shorter = SnowLine(500f, 30f, TrailRules.TrailGroomed, 0, 1000f, 150f);
            TrailSnowRules.Seed(shorter, old, p, out bool res2);
            Check(res2 && shorter.Count == 50, "TB-S2f", "a length mismatch resamples (logged by the system, never an error)");
        }

        /// <summary>Runs <paramref name="hours"/> of passes at a fixed air, natural snow fixed (or null = no read), day all the time.</summary>
        private static void SnowRun(TrailSnowModel m, float hours, float airAtBase, float baseHeight, float[] natural, ref uint frame, bool day = true, bool night = false)
        {
            int steps = (int)(hours / SnowDt);
            for (int k = 0; k < steps; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowRules.Step(m, SnowEnv(airAtBase, baseHeight, day, night, frame), natural, null);
            }
        }

        // TB-S3
        private static void SnowNarrowOpens()
        {
            uint frame = 1;
            var zero = Fill(80, 0f);
            TrailSnowModel gun = SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            SnowRun(gun, 48f, -2f, 500f, zero, ref frame);
            Check(gun.State == RunSnowState.Open && gun.Made.Min() >= RunSnowRules.SkiableDepthM, "TB-S3a",
                $"a 12 m snowmaking trail opens on made snow in 48 h at -4..-7 C (state {gun.State}, min made {gun.Made.Min():F2} m)");
            TrailSnowModel groomed = SnowLine(800f, 12f, TrailRules.TrailGroomed, 0, 1000f, 200f);
            SnowRun(groomed, 48f, -2f, 500f, zero, ref frame);
            Check(groomed.State == RunSnowState.Open && groomed.Made.Max() <= RunSnowRules.GroomedTargetDepthM + 1e-3f, "TB-S3b",
                $"a 12 m groomed trail opens on its 0.96 m ramp (state {groomed.State}, max {groomed.Made.Max():F2} m)");
            TrailSnowModel natural = SnowLine(800f, 12f, TrailRules.TrailNatural, 0, 1000f, 200f);
            SnowRun(natural, 48f, -2f, 500f, zero, ref frame);
            Check(natural.State == RunSnowState.Closed && natural.Made.Max() == 0f && TrailSnowRules.Upkeep(natural, true).Total == 0f, "TB-S3c",
                "a natural trail without natural snow stays closed and bills nothing");
            TrailSnowModel warm = SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            SnowRun(warm, 48f, 12f, 500f, zero, ref frame);
            Check(warm.State == RunSnowState.Closed && warm.MakingAreaM2 == 0f, "TB-S3d", "too warm for the guns: closed, no gun work");
            // T154: a segment whose natural pack reaches the stop depth stops its guns at once
            TrailSnowModel deep = SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            var nat = Fill(80, 0f);
            for (int i = 0; i < 40; i++) nat[i] = 2.1f;
            SnowRun(deep, 1f, -2f, 500f, nat, ref frame);
            Check(deep.Gun[5] == RunSnowRules.PackGun.Stopped && deep.Gun[60] == RunSnowRules.PackGun.Running &&
                  (deep.Flags[5] & TrailSnowRules.SegMaking) == 0 && (deep.Flags[60] & TrailSnowRules.SegMaking) != 0,
                "TB-S3e", "per-segment guns (T154): the deep top half stops, the bare half makes snow");
        }

        // TB-S4
        private static void SnowIce()
        {
            uint frame = 1;
            var deep = Fill(20, 1.2f);
            TrailSnowModel sunny = SnowLine(200f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);               // 50 %, falls to -z
            TrailSnowModel shady = SnowLine(200f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f, southward: false);
            TrailSnowModel groomed = SnowLine(200f, 30f, TrailRules.TrailGroomed, 0, 1000f, 100f);
            foreach (TrailSnowModel m in new[] { sunny, shady, groomed })
                m.State = RunSnowState.Open;
            // three days: 10 h of day at base +3.5 (the trail at -1.5..-0.5 C, the sun lifts the sunny one over freezing), then 14 h of
            // night at base 0 (-5..-4 C: it refreezes)
            uint f0 = frame;
            for (int day = 0; day < 3; day++)
            {
                uint fs = frame, fh = frame, fg = frame;
                SnowRun(sunny, 10f, 3.5f, 500f, deep, ref fs, day: true);
                SnowRun(shady, 10f, 3.5f, 500f, deep, ref fh, day: true);
                SnowRun(groomed, 10f, 3.5f, 500f, deep, ref fg, day: true);
                frame = fs;
                fs = fh = fg = frame;
                SnowRun(sunny, 14f, 0f, 500f, deep, ref fs, day: false, night: true);
                SnowRun(shady, 14f, 0f, 500f, deep, ref fh, day: false, night: true);
                SnowRun(groomed, 14f, 0f, 500f, deep, ref fg, day: false, night: true);
                frame = fs;
            }
            Console.WriteLine($"INFO  TB-S4 icy share after 3 days: sunny ungroomed {sunny.IcyShare:P0}, shady ungroomed {shady.IcyShare:P0}, sunny groomed nightly {groomed.IcyShare:P0}");
            Check(sunny.IcyShare > 0.9f, "TB-S4a", $"a steep sunny ungroomed trail ices over ({sunny.IcyShare:P0})");
            Check(shady.IcyShare == 0f, "TB-S4b", $"the same trail in the shade does not ({shady.IcyShare:P0})");
            Check(groomed.IcyShare == 0f && groomed.GroomFrame.All(g => g != 0), "TB-S4c", $"groomed nightly it does not, every segment groomed ({groomed.IcyShare:P0})");
            Check(sunny.State == RunSnowState.Open, "TB-S4d", "ice is a look and a stat, not a closure");
            // fresh snow over the ice clears it
            uint ff = frame;
            SnowRun(sunny, 1f, 0f, 500f, Fill(20, 1.3f), ref ff, day: false);
            Check(sunny.IcyShare == 0f, "TB-S4e", $"10 cm of fresh snow clears the ice ({sunny.IcyShare:P0})");
            _ = f0;
        }

        // TB-S5
        private static void SnowContinuity()
        {
            uint frame = 1;
            // 1 km from 1000 m down to 400 m, base 500 m at +3.1 C: the gun gate (+3.3 C) lies at 480 m, so the run-out under it (the
            // last 13 % of the arc, all of the bottom band) is too warm for the guns and stays bare; no natural snow anywhere.
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 600f);
            float airAtBase = 3.1f;
            SnowRun(m, 72f, airAtBase, 500f, Fill(100, 0f), ref frame);
            float covered = 0f;
            for (int i = 0; i < m.Count; i++) if (m.Depth(i) >= RunSnowRules.SkiableDepthM) covered += m.AreaM2[i];
            covered /= m.PlanAreaM2;
            Console.WriteLine($"INFO  TB-S5 covered {covered:P0}, area share {m.Share:P0}, worst band {m.WorstBand:P0} (bottom {m.WorstIsBottom}), open share {m.OpenShare:P0}, state {m.State}");
            Check(covered >= 0.8f && m.Share >= RunSnowRules.OpenAtShare && m.State == RunSnowState.Closed && m.WorstIsBottom,
                "TB-S5a", "a bare run-out closes the trail although most of it is covered (the continuity walk, worst band at the bottom)");
            TrailSnowRules.Measure(m, continuity: false);
            Check(m.State == RunSnowState.Open, "TB-S5b", "with the area rule alone it opens");
        }

        // TB-S6
        private static void SnowBill()
        {
            uint frame = 1;
            TrailSnowModel m = SnowLine(800f, 20f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights, 1000f, 400f);
            // base 0 C at 500 m: the trail at -5..-1 C, all cold, guns making on the first pass
            SnowRun(m, 0.25f, 0f, 500f, Fill(80, 0f), ref frame);
            double making = 0, cold = 0;
            for (int i = 0; i < m.Count; i++)
            {
                if ((m.Flags[i] & TrailSnowRules.SegMaking) != 0) making += m.AreaM2[i];
                cold += m.AreaM2[i];
            }
            RunUpkeep u = TrailSnowRules.Upkeep(m, true);
            double expect = making * TrailSnowRules.SnowmakingBilledShare / 1e4 * SkiRunUpkeepRates.SnowmakingStepPerHaMonth + cold / 1e4 * (SkiRunUpkeepRates.GroomedPerHaMonth + SkiRunUpkeepRates.LightsStepPerHaMonth);
            Check(Math.Abs(u.Total - expect) < 0.01 && making > 0, "TB-S6a", $"bill = sum of segment area x rate, the snowmaking step on the billed share ({u.Total:F2} vs {expect:F2})");
            m.TrailFlags |= 1 << 4;   // plan 1: every second night
            RunUpkeep half = TrailSnowRules.Upkeep(m, true);
            Check(Math.Abs(half.Grooming - u.Grooming * 0.5f) < 0.01 && half.Snowmaking == u.Snowmaking && half.Lights == u.Lights, "TB-S6b",
                "plan 'every second night' bills half the grooming, nothing else");
            m.TrailFlags |= 3 << 4;
            Check(TrailSnowRules.Upkeep(m, true).Grooming == 0f, "TB-S6c", "plan 'never' bills no grooming");
            Check(TrailSnowRules.Upkeep(m, false).Total == 0f, "TB-S6d", "out of the gun season: no bill");
            TrailSnowModel track = SnowLine(800f, 8f, TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, 1000f, 100f);
            SnowRun(track, 0.25f, 0f, 500f, Fill(80, 0f), ref frame);
            RunUpkeep t = TrailSnowRules.Upkeep(track, true);
            RunUpkeep ref1 = SkiRunUpkeepRates.TrackUpkeep(track.Features, track.PlanAreaM2, true, true, track.MakingAreaM2 / track.PlanAreaM2);
            Check(Math.Abs(t.Total - ref1.Total) < 0.01 && t.Snowmaking > 0f, "TB-S6e", "a cat-track trail bills the 1.0.x track rule on its segment areas");
            TrailSnowModel noGuns = SnowLine(800f, 8f, TrailRules.TrailCatTrack, 0, 1000f, 100f);
            SnowRun(noGuns, 0.25f, 0f, 500f, Fill(80, 0f), ref frame);
            Check(TrailSnowRules.Upkeep(noGuns, true).Total == 0f, "TB-S6f", "a cat track with its guns off bills nothing (1.0.x)");
        }

        // TB-S7
        private static void SnowSaveLoad()
        {
            uint frame = 1;
            TrailSnowModel m = SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            SnowRun(m, 30f, -2f, 500f, Fill(80, 0f), ref frame);
            var buf = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, buf, null);
            TrailSnowModel back = SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f);
            TrailSnowRules.Seed(back, buf, TrailSnowRules.PackFor(back.Features, 0f, 3.3f, out _), out _);
            float worst = 0f;
            for (int i = 0; i < m.Count; i++) worst = math.max(worst, math.abs(back.Made[i] - m.Made[i]));
            Check(worst <= 0.0005f, "TB-S7a", $"made pack round trip within half a mm ({worst * 1000f:F2} mm)");
            back.State = RunSnowState.Open;   // the saved FlagOpen bit
            TrailSnowRules.Measure(back, true);
            Check(back.State == RunSnowState.Open, "TB-S7b", "a load with the open bit stays open on the keep bar");
            var aged = new TrailSnowModel[1] { SnowLine(800f, 12f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 200f) };
            for (int i = 0; i < buf.Length; i++) buf[i].m_DepthMm = 500;   // 0.5 m: between the bars
            TrailSnowRules.Seed(aged[0], buf, TrailSnowRules.PackFor(aged[0].Features, 0f, 3.3f, out _), out _);
            TrailSnowRules.Measure(aged[0], true);
            Check(aged[0].State == RunSnowState.Open, "TB-S7c", "Unknown (no open bit) on 0.5 m: the keep bar opens it, as the 1.0.x first refresh");
        }

        // TB-S8
        private static void SnowPerf()
        {
            // .NET runs a method in slow, counting code until its background compiler has the final version, which one round of 60 passes
            // does not outlast. So the same round runs several times and the fastest one counts: slower code slows every round.
            var nat = Fill(100, 0.4f);
            double p50 = double.MaxValue, p95 = 0.0, first = 0.0;
            for (int round = 0; round < SnowPerfRounds; round++)
            {
                var trails = new List<TrailSnowModel>();
                for (int t = 0; t < 100; t++)
                    trails.Add(SnowLine(1000f, 20f + t % 5 * 10f, TrailRules.TrailGroomed, t % 2 == 0 ? TrailRules.FlagSnowmaking : 0, 1000f + t, 300f));
                var times = new List<double>();
                uint frame = 1;
                for (int pass = 0; pass < 60; pass++)
                {
                    frame += 2730;
                    TrailSnowEnv e = SnowEnv(-1f, 500f, pass % 2 == 0, pass % 2 == 1, frame);
                    long t0 = Stopwatch.GetTimestamp();
                    foreach (TrailSnowModel m in trails)
                        TrailSnowRules.Step(m, e, nat, null);
                    times.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                }
                times.Sort();
                double mid = times[times.Count / 2];
                if (round == 0)
                    first = mid;
                if (mid < p50)
                {
                    p50 = mid;
                    p95 = times[(int)(times.Count * 0.95)];
                }
            }
            Console.WriteLine($"INFO  TB-S8 G-P6 stand-in: 100 trails x 100 segments per pass, p50 {p50:F3} ms, p95 {p95:F3} ms, first round {first:F3} ms (host, " +
#if DEBUG
                "Debug" +
#else
                "Release" +
#endif
                ")");
            Check(p50 <= 0.5 * SnowPerfHostFactor * CiTimingSlack, "TB-S8", $"p50 {p50:F3} ms over the G-P6 budget 0.5 ms x {SnowPerfHostFactor} x {CiTimingSlack} (CI slack)");
        }

        // TB-S8b
        private static void SnowRelayoutSpread()
        {
            // 52 trails in entity order: in 32 passes each is laid again once, never more than two in one pass
            const int first = 306444;
            var times = new int[52];
            int most = 0;
            for (int pass = 100; pass < 100 + TrailSnowRules.RelayoutPasses; pass++)
            {
                int now = 0;
                for (int t = 0; t < times.Length; t++)
                    if (TrailSnowRules.RelayoutDue(pass, first + t))
                    {
                        times[t]++;
                        now++;
                    }
                most = Math.Max(most, now);
            }
            Check(times.All(n => n == 1) && most == 2, "TB-S8b", $"each trail once in {TrailSnowRules.RelayoutPasses} passes (between {times.Min()} and {times.Max()}), at most {most} in one pass");

            // The same trails with every re-layout in one pass and spread: the same snow after 32 passes, and new ground reaches both
            float raised = 0f;
            TrailSnowModel Lay(int t) => TrailSnowRules.Layout(TrailRules.Line(float2.zero, new float2(0f, -600f - 10f * t), 30f), TrailRules.DefaultStepCm, TrailRules.TrailGroomed,
                t % 2 == 0 ? TrailRules.FlagSnowmaking : 0, p => 900f + 0.2f * p.y + raised);
            var together = new List<TrailSnowModel>();
            var spread = new List<TrailSnowModel>();
            for (int t = 0; t < 8; t++)
            {
                together.Add(Lay(t));
                spread.Add(Lay(t));
            }
            uint frame = 1;
            void Run(int from, int passes)
            {
                for (int pass = from; pass < from + passes; pass++)
                {
                    frame += 512;
                    TrailSnowEnv e = SnowEnv(-4f, 700f, pass % 64 < 32, pass % 64 >= 32, frame);
                    for (int t = 0; t < 8; t++)
                    {
                        if (pass % TrailSnowRules.RelayoutPasses == TrailSnowRules.RelayoutPasses - 1)
                            TrailSnowRules.TakeGround(together[t], Lay(t));
                        if (TrailSnowRules.RelayoutDue(pass, first + 5 * t))
                            TrailSnowRules.TakeGround(spread[t], Lay(t));
                        var nat = Fill(together[t].Count, 0.3f);
                        TrailSnowRules.Step(together[t], e, nat, null);
                        TrailSnowRules.Step(spread[t], e, nat, null);
                    }
                }
            }
            bool Same(Func<TrailSnowModel, float[]> f) => Enumerable.Range(0, 8).All(t => f(together[t]).SequenceEqual(f(spread[t])));
            Run(0, TrailSnowRules.RelayoutPasses);
            Check(Same(m => m.Made) && Same(m => m.Natural) && Same(m => m.Elev) && together[0].Made.Max() > 0f, "TB-S8c", "spread re-layouts leave other snow after 32 passes");
            raised = 25f;
            Run(TrailSnowRules.RelayoutPasses, TrailSnowRules.RelayoutPasses);
            Check(Same(m => m.Elev) && Same(m => m.Grade) && Same(m => m.Sun) && spread.All(m => m.Elev[0] > 920f), "TB-S8d", "raised ground reaches every trail within 32 passes");
            Check(!TrailSnowRules.TakeGround(spread[0], Lay(3)), "TB-S8e", "another shape's ground is refused");
        }

        /// <summary>The host is not the game: a Debug build without Burst runs plain C#. The gate is the in-game G-P6 measurement (T3 test
        /// sheet); here the compiled model takes about 0.2 ms, and a regression shows at 0.75 ms.</summary>
        private const double SnowPerfHostFactor = 2.0;

        private const int SnowPerfRounds = 10;

        /// <summary>Timing budgets on a shared CI runner: 2x (it runs 2-3x slower than the dev box and varies). Locally 1x, so a
        /// regression still fails here before a push. GitHub Actions sets GITHUB_ACTIONS=true.</summary>
        private static readonly double CiTimingSlack = System.Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 2.0 : 1.0;

        // ---- TB-S9 G-B

        private sealed class GbLeg { public string Save, Climate; public float T, Hours; public double Snow, Groom, Lights, OpenRunHours; public List<GbRun> Runs = new List<GbRun>(); }
        private static List<GbLeg> s_GbLegs;

        private sealed class GbRun { public string Name; public int Kind; public float2 Center; public float StartM, EndM, OpenH; }

        /// <summary>temperatureBaseHeight of the soak saves: Corwen logs 530.75 m (R0b-REPORT, field logs 2026-11-17). The torture save is
        /// Corwen's map; the same base is ASSUMED (unverified: no torture load logged the line).</summary>
        private const float GbBaseHeight = 530.75f;

        /// <summary>G-B pass bands (PLAN-1.1 "G-B"): the snowmaking bill per open run-hour may not rise beyond this, and the grooming bill of a
        /// cold leg (every run frozen, so area alone decides) stays within the T0 area tolerance plus the texel edge (the 1.0.x bill counts
        /// texels; a trail its plan area).</summary>
        private const double GbSnowPerOpenHourTol = 0.10, GbColdGroomTol = 0.20;

        /// <summary>Open hours a converted run may lose against 1.0.5 (no run goes from open to closed for snow reasons): the continuity
        /// walk splits a trail by arc, 1.0.x a run by elevation (T268), so a warm run-out closes the two at slightly different hours; two
        /// hours of a 24 h leg (owner to review: the in-game G-B pass on the converted save is the real gate).</summary>
        private const float GbOpenLossH = 2.0f;

        private static void SnowGb()
        {
            string root = FindRepoRoot();
            string tsv = root == null ? null : Path.Combine(root, "tests", "TrailBatch", "data", "gb-soak-1.0.5.tsv");
            if (tsv == null || !File.Exists(tsv))
            {
                Check(false, "TB-S9", "tests/TrailBatch/data/gb-soak-1.0.5.tsv missing");
                return;
            }
            var legs = new List<GbLeg>();
            foreach (string line in File.ReadAllLines(tsv))
            {
                if (line.StartsWith("#") || line.Length == 0) continue;
                string[] f = line.Split('\t');
                if (f[0] == "leg")
                    legs.Add(new GbLeg { Save = f[1], Climate = f[2], T = P(f[3]), Hours = P(f[4]), Snow = P(f[5]), Groom = P(f[6]), Lights = P(f[7]), OpenRunHours = P(f[8]) });
                else if (f[0] == "run")
                    legs.Last().Runs.Add(new GbRun { Name = f[3], Kind = int.Parse(f[4], CultureInfo.InvariantCulture), Center = new float2(P(f[5]), P(f[6])), StartM = P(f[7]) / 100f, EndM = P(f[8]) / 100f, OpenH = P(f[9]) });   // hours = open or patchy (patchy is part of it)
            }
            s_GbLegs = legs;
            Check(legs.Count == 6, "TB-S9a", $"six legs (2 saves x 3 climates), read {legs.Count}");
            string data = Path.Combine(root, "tests", "TrailSpikes", "data");
            Console.WriteLine("INFO  TB-S9 G-B per leg: 1.0.5 soak -> converted trails (host, same air, frozen noon). Money over the leg; open run-hours.");
            foreach (string save in new[] { "corwen", "torture" })
            {
                List<GbTrail> trails = GbTrails(Path.Combine(data, save + "-1.0.5.rings"), Path.Combine(data, save + "-1.0.5.tsv"), save + "-1.0.5");
                foreach (GbLeg leg in legs.Where(l => l.Save == save))
                    GbLegRun(leg, trails);
            }
        }

        private sealed class GbTrail { public string RunId; public float2 Centroid; public TrailSnowModel M; public bool Main; public GbRun Soak; public double OpenH; public bool EverOpen; }

        /// <summary>The saved resort as converted trails: T5's routing (S1Fit.Measure) on each ring, one trail per stored spine top to bottom;
        /// features from the binding's paid steps (tsv flags: 8 snowmaking, 16 lights; a cat track's guns on, the 1.0.x default); a bowl or
        /// lost run is left out (T4 / T5).</summary>
        private static List<GbTrail> GbTrails(string rings, string bindings, string set)
        {
            var flags = new Dictionary<string, (string prefab, int flags)>();
            foreach (string l in File.ReadAllLines(bindings).Skip(1))
            {
                string[] f = l.Split('\t');
                if (f.Length >= 6) flags[f[0]] = (f[1], int.Parse(f[5], CultureInfo.InvariantCulture));
            }
            var o = new List<GbTrail>();
            foreach (RunShape s in Corpus.Realized(rings, set))
            {
                string id = s.Id.Split('#')[1];
                if (!flags.TryGetValue(id, out var b)) continue;
                byte kind = b.prefab.Contains("CatTrack") ? TrailRules.TrailCatTrack : b.prefab.Contains("Natural") ? TrailRules.TrailNatural : TrailRules.TrailGroomed;
                int tf = 0;
                if (kind == TrailRules.TrailCatTrack) tf |= TrailRules.FlagSnowmaking;
                else if (kind == TrailRules.TrailGroomed)
                {
                    if ((b.flags & 8) != 0) tf |= TrailRules.FlagSnowmaking;
                    if ((b.flags & 16) != 0) tf |= TrailRules.FlagLights;
                }
                FitRow fit = S1Fit.Measure(s, new TrailFitOptions());
                if (fit.Class == "lost" || fit.Class == "bowl") continue;
                float2 c = float2.zero;
                foreach (float2 q in s.Ring) c += q;
                c /= s.Ring.Length;
                bool first = true;
                foreach (Spine sp in fit.Fit.Stored)
                {
                    TrailShape ts = ToShape(sp, s.Height);
                    if (ts == null) continue;
                    TrailSnowModel m = TrailSnowRules.Layout(ts, TrailRules.DefaultStepCm, kind, tf, q => (float)s.Height(new double2(q.x, q.y)));
                    o.Add(new GbTrail { RunId = id, Centroid = c, M = m, Main = first });
                    first = false;
                }
            }
            return o;
        }

        private static void GbLegRun(GbLeg leg, List<GbTrail> trails)
        {
            // match each soak run to the converted run with the nearest outline centroid
            foreach (GbTrail t in trails) { t.Soak = null; t.OpenH = 0; t.EverOpen = false; }
            foreach (IGrouping<string, GbTrail> run in trails.GroupBy(t => t.RunId))
            {
                float2 c = run.First().Centroid;
                GbRun best = leg.Runs.OrderBy(r => math.distance(r.Center, c)).First();
                foreach (GbTrail t in run) t.Soak = best;
            }
            // conversion: the grid keeps the run's snow (natural to the trail, melting by the vanilla law), the made pack starts at 0
            // a depth the soak did not measure (-1: the run read its estimate) is the save's own: the same run's start in another leg
            // of the same save (every leg is a fresh load of one save)
            foreach (GbTrail t in trails)
                if (!(t.Soak.StartM >= 0f) && t.M.Features.IsCatTrack)   // a track's saved made pack; a piste's grid read its estimate (closed)
                {
                    GbRun other = s_GbLegs.Where(l => l.Save == leg.Save).SelectMany(l => l.Runs).FirstOrDefault(r => r.Name == t.Soak.Name && r.StartM >= 0f);
                    t.Soak.StartM = other != null ? other.StartM : 0f;
                }
                else if (!(t.Soak.StartM >= 0f))
                    t.Soak.StartM = 0f;
            var natural = new Dictionary<GbTrail, float[]>();
            foreach (GbTrail t in trails)
            {
                TrailSnowModel m = t.M;
                Array.Clear(m.Made, 0, m.Count);
                Array.Clear(m.Wear, 0, m.Count);
                Array.Clear(m.Flags, 0, m.Count);
                Array.Clear(m.GroomFrame, 0, m.Count);
                Array.Clear(m.IceFrame, 0, m.Count);
                for (int i = 0; i < m.Count; i++) m.Gun[i] = RunSnowRules.PackGun.Unknown;
                m.TrailGun = RunSnowRules.PackGun.Unknown;
                m.State = RunSnowState.Open;   // every soak run started open (startRuns openState 2)
                m.Published = float.NaN;
                // T5 seeding (recommended to T5): a cat track's made pack is its saved SkiTrackPack depth (the soak's track depth IS
                // made snow; the grid under it holds none); a groomed piste's grid snow is the snow it paid for, seeded as made snow once
                // and kept as the grid's natural snow too (max of the two counts, so nothing is counted twice).
                bool track = m.Features.IsCatTrack;
                natural[t] = Fill(m.Count, track ? 0f : t.Soak.StartM);
                if (m.Features.Groomed)
                    for (int i = 0; i < m.Count; i++) m.Made[i] = t.Soak.StartM;
            }
            double snow = 0, groom = 0, lights = 0;
            int steps = (int)Math.Round(leg.Hours / SnowDt);
            uint frame = 2700;
            RunSnowRules.PackParams melt = RunSnowRules.PackParams.Default;
            for (int k = 0; k < steps; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowEnv e = SnowEnv(leg.T, GbBaseHeight, day: true, night: false, frame);   // frozen noon (R0b): no night, no grooming pass
                foreach (GbTrail t in trails)
                {
                    float[] nat = natural[t];
                    for (int i = 0; i < nat.Length; i++)
                        nat[i] = math.max(0f, nat[i] - RunSnowRules.PackMeltM(melt, nat[i], TrailSnowRules.AirAt(t.M, i, e), SnowDt));
                    TrailSnowRules.Step(t.M, e, nat, null);
                    RunUpkeep u = TrailSnowRules.Upkeep(t.M, true);
                    snow += u.Snowmaking * SnowDt / 24.0;
                    groom += u.Grooming * SnowDt / 24.0;
                    lights += u.Lights * SnowDt / 24.0;
                    if (t.M.State == RunSnowState.Open || RunSnowRules.OpenMultiplier(t.M.OpenShare) > 0f) t.OpenH += SnowDt;   // open or patchy, as the soak counts
                }
            }
            // per run: open hours of its main trail
            double openRunH = 0;
            int lost = 0;
            var lostNames = new List<string>();
            foreach (GbTrail t in trails.Where(x => x.Main))
            {
                openRunH += t.OpenH;
                if (t.OpenH + GbOpenLossH < t.Soak.OpenH)
                {
                    lost++;
                    lostNames.Add($"{t.Soak.Name} {t.Soak.OpenH:F1} -> {t.OpenH:F1} h");
                }
            }
            double snowPerH0 = leg.OpenRunHours > 0 ? leg.Snow / leg.OpenRunHours : 0, snowPerH1 = openRunH > 0 ? snow / openRunH : 0;
            Console.WriteLine($"INFO  TB-S9 {leg.Save} {leg.Climate} {leg.T:F1} C: snowmaking {leg.Snow:F0} -> {snow:F0}, grooming {leg.Groom:F0} -> {groom:F0}, " +
                              $"lights {leg.Lights:F0} -> {lights:F0}; open run-hours {leg.OpenRunHours:F1} -> {openRunH:F1}; " +
                              $"snowmaking per open run-hour {snowPerH0:F1} -> {snowPerH1:F1}; runs that lose open hours {lost}" +
                              (lostNames.Count > 0 ? " (" + string.Join(", ", lostNames) + ")" : ""));
            string where = "TB-S9 " + leg.Save + " " + leg.Climate;
            Check(snowPerH1 <= snowPerH0 * (1 + GbSnowPerOpenHourTol) + 1.0, where + " b", $"snowmaking per open run-hour rises {snowPerH0:F1} -> {snowPerH1:F1}");
            Check(lost == 0, where + " c", $"{lost} converted run(s) lose open hours: {string.Join(", ", lostNames)}");
            if (leg.T < -5f)
                Check(Math.Abs(groom - leg.Groom) <= GbColdGroomTol * leg.Groom, where + " d", $"cold-leg grooming {leg.Groom:F0} -> {groom:F0} beyond {GbColdGroomTol:P0}");
            if (leg.Snow == 0 && leg.Groom == 0)
                Check(snow == 0 && groom == 0 && lights == 0, where + " e", "a leg too warm for every gate bills nothing on trails too");
        }

        private static float P(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : float.NaN;
    }
}
