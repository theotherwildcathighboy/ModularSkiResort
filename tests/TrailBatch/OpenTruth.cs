// One truth for "a trail is open", the gun build rate, the spring thaw and a new trail's first look.
//   TB-R132-1a..c  the pure rules: RunSnowRules.OpenFactor (0 unless Open, the ramp with a floor when Open), RunSnowRules.SeasonGate
//                  (no source opens a run out of the open season), the published factor of a trail follows its state
//   TB-R132-2a..i  a Corwen year (fixtures/climate/CorwenMeasuredClimate.csv) on six trails (low south, south, north, high north, a cat
//                  track, a summit cat track): the factor every reader takes is above 0 exactly when the state is Open, every pass; nothing open in October;
//                  an October evening of guns lays well under a meter; the trails open in November; the April afternoons show the thaw
//                  on the low sunny trail first; the trails close one by one over the spring, the low sunny one first; the cat tracks
//                  close no later than the last piste (without TrailSnowRules.CatTrackCloses the summit one stays open until July 07:00)
//   TB-R132-3a..d  a new trail's first look (TrailSnowRules.FirstLook): July (no snow) reads closed with an empty ribbon, January (deep
//                  natural snow, open season) opens at once, deep snow out of season stays closed, no read yet stays Unknown for an hour

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void OpenTruthTests()
        {
            R132Pure();
            R132Year();
            R132FirstLook();
        }

        // TB-R132-1
        private static void R132Pure()
        {
            Check(RunSnowRules.OpenFactor(RunSnowState.Closed, 1f) == 0f && RunSnowRules.OpenFactor(RunSnowState.Unknown, 1f) == 0f &&
                  RunSnowRules.OpenFactor(RunSnowState.Open, 1f) == 1f && Near(RunSnowRules.OpenFactor(RunSnowState.Open, 0.5f), 0.5f, 1e-4f) &&
                  RunSnowRules.OpenFactor(RunSnowState.Open, 0.1f) == RunSnowRules.OpenFloorFactor &&
                  RunSnowRules.OpenFactor(RunSnowState.Open, float.NaN) == RunSnowRules.OpenFloorFactor &&
                  RunSnowRules.OpenFactor(RunSnowState.Closed, float.NaN) == 0f, "TB-R132-1a",
                  "OpenFactor: 0 unless the state is Open (a closed run on 2 m of made snow reads 0); an open one reads the ramp, at least the floor");
            Check(RunSnowRules.SeasonGate(RunSnowState.Closed, RunSnowState.Open, false) == RunSnowState.Closed &&
                  RunSnowRules.SeasonGate(RunSnowState.Unknown, RunSnowState.Open, false) == RunSnowState.Closed &&
                  RunSnowRules.SeasonGate(RunSnowState.Closed, RunSnowState.Open, true) == RunSnowState.Open &&
                  RunSnowRules.SeasonGate(RunSnowState.Open, RunSnowState.Open, false) == RunSnowState.Open &&
                  RunSnowRules.SeasonGate(RunSnowState.Open, RunSnowState.Closed, false) == RunSnowState.Closed, "TB-R132-1b",
                  "SeasonGate: out of the open season a closed or new run (a bowl, a 1.0.x run, an estimate) does not open; an open one keeps its snow rule");
            TrailSnowModel m = SnowLine(400f, 20f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 100f);
            for (int i = 0; i < m.Count; i++)
                m.Made[i] = 2f;
            TrailSnowRules.Measure(m, true);
            m.State = RunSnowState.Closed;
            TrailSnowRules.Publish(m);
            float closed = TrailSnowRules.ToRunSnow(m, true).Multiplier;
            m.State = RunSnowState.Open;
            TrailSnowRules.Publish(m);
            float open = TrailSnowRules.ToRunSnow(m, true).Multiplier;
            m.Published = 1f;
            m.State = RunSnowState.Closed;   // a state flip before the next publish: the view reads the state, not the stale factor
            float stale = TrailSnowRules.ToRunSnow(m, true).Multiplier;
            Check(closed == 0f && open == 1f && stale == 0f, "TB-R132-1c",
                  $"a closed trail on 2 m of made snow publishes 0 ({closed}), open 1 ({open}); a stale published factor never outlives the state ({stale})");
        }

        // TB-R132-2
        private static void R132Year()
        {
            string path = Path.Combine(FindRepoRoot(), "tests", "ResortBatch", "fixtures", "climate", "CorwenMeasuredClimate.csv");
            var temp = new List<float>();
            var precip = new List<float>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float t))
                    continue;
                temp.Add(t);
                precip.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            if (temp.Count != 288)
            {
                Check(false, "TB-R132-2", $"the Corwen year has 288 game hours ({temp.Count})");
                return;
            }
            const float addPerPrecipHourM = RunSnowRules.MapAddPerPrecipHourM, dt = 0.25f;
            float ws = 11f / 12f, we = 14f / 12f;
            string[] names = { "low south", "south", "north", "high north", "cat track", "summit cat track" };
            TrailSnowModel[] t5 =
            {
                SnowLine(500f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 100f, 100f),
                SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f),
                SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 300f, southward: false),
                SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 500f, 300f, southward: false),
                SnowLine(1000f, 8f, TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, 300f, 150f),
                // a summit cat track high on a north face: it holds its snow into July
                SnowLine(1000f, 8f, TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, 900f, 150f, southward: false),
            };
            var raw = new float[t5.Length][];
            for (int k = 0; k < t5.Length; k++)
                raw[k] = new float[t5[k].Count];
            RunSnowRules.PackParams p = RunSnowRules.PackParams.Default;
            uint frame = 1;
            double lastHour = double.NaN;
            int mismatch = 0, octOpen = 0;
            var firstOpen = new int[t5.Length];
            var springClose = new float[t5.Length];
            for (int k = 0; k < t5.Length; k++)
            {
                firstOpen[k] = -1;
                springClose[k] = float.NaN;
            }
            float madeOct17 = float.NaN, madeOct23 = float.NaN, aprilMeltLow = 0f, aprilMeltHigh = 0f, lowDepthApr30 = float.NaN;
            string mismatchAt = "";
            var shots = new List<(int H, RibbonSegment[] Table, float StepM, float Melt, RunSnowState State)>();
            for (int year = 0; year < 2; year++)
                for (int h = 0; h < 288; h++)
                    for (int sub = 0; sub < 4; sub++)
                    {
                        float tBase = temp[h] + (temp[(h + 1) % 288] - temp[h]) * sub / 4f;
                        frame += (uint)(dt * RunSnowRules.FramesPerGameHour);
                        double hour = (h % 24) + sub * dt;
                        float date = (h + sub * dt) / 288f;
                        bool day = h % 24 >= 8 && h % 24 < 18;
                        bool check = TrailSnowRules.CrossedMorningCheck(lastHour, hour, dt);
                        lastHour = hour;
                        TrailSnowEnv e = SnowEnv(tBase, 0f, day, !day, frame, dt);
                        e.SnapshotKnown = true;
                        e.SnapshotFrame = frame;
                        e.GunSeason = SnowGunPlumeRules.InGunSeason("SeasonAutumn", date, ws, we);
                        e.Seasons = true;
                        e.MorningCheck = check;
                        e.OpenSeason = SnowGunPlumeRules.InOpenSeason("SeasonAutumn", date, ws, we);
                        e.Raining = precip[h] >= 0.1f;
                        // the cat track steps after the pistes (TrailSnowSystem.Pass), with NoPisteOpen from their state of this step
                        for (int phase = 0; phase < 2; phase++)
                        for (int k = 0; k < t5.Length; k++)
                        {
                            TrailSnowModel m = t5[k];
                            if (m.Features.IsCatTrack != (phase == 1))
                                continue;
                            if (phase == 1)
                                e.NoPisteOpen = Array.TrueForAll(t5, x => !(x.State == RunSnowState.Open && x.Features.IsPiste));
                            for (int i = 0; i < m.Count; i++)
                            {
                                float air = tBase - 0.01f * m.Elev[i];
                                raw[k][i] = air <= 0f
                                    ? math.min(RunSnowRules.SnowHeightScaleM, raw[k][i] + addPerPrecipHourM * precip[h] * dt)
                                    : math.max(0f, raw[k][i] - RunSnowRules.PackMeltM(p, raw[k][i], air, dt));
                            }
                            RunSnowState before = m.State;
                            TrailSnowRules.Step(m, e, raw[k], null);
                            TrailSnowRules.Publish(m);
                            if (year == 0)
                                continue;
                            float factor = TrailSnowRules.ToRunSnow(m, true).Multiplier;
                            if ((factor > 0f) != (m.State == RunSnowState.Open))
                            {
                                if (mismatch++ == 0)
                                    mismatchAt = $"{names[k]} h {h}: state {m.State}, factor {factor:F2}";
                            }
                            if (h >= 216 && h < 240 && (m.State == RunSnowState.Open || factor > 0f))
                                octOpen++;
                            if (m.State == RunSnowState.Open && before != RunSnowState.Open && h >= 200 && firstOpen[k] < 0)
                                firstOpen[k] = h;
                            if (m.State == RunSnowState.Closed && before == RunSnowState.Open && h >= 72 && h < 200 && float.IsNaN(springClose[k]))
                                springClose[k] = h + sub * dt;
                        }
                        if (year == 0)
                            continue;
                        TrailSnowModel south = t5[1];
                        if (h == 233 && sub == 0)
                            madeOct17 = MeanMade(south);
                        if (h == 239 && sub == 0)
                            madeOct23 = MeanMade(south);
                        if (h >= 84 && h < 96 && h % 24 >= 12 && h % 24 < 18)
                        {
                            aprilMeltLow = math.max(aprilMeltLow, TrailSnowRules.MeltStepped(t5[0]));
                            aprilMeltHigh = math.max(aprilMeltHigh, TrailSnowRules.MeltStepped(t5[3]));
                        }
                        if (h == 95 && sub == 3)
                            lowDepthApr30 = t5[0].MeanDepthM;
                        if (sub == 0 && Array.IndexOf(R132PreviewHours, h) >= 0)
                            shots.Add((h, TrailRibbonRules.SegmentTable(t5[0]), t5[0].StepM, TrailSnowRules.MeltStepped(t5[0]), t5[0].State));
                    }
            R132Previews(shots);
            string Mon(float h) => float.IsNaN(h) || h < 0 ? "never" : $"h {h:F2} ({new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }[(int)h / 24]} {(int)(h % 24):00}:{(int)(h % 1f * 60f):00})";
            var opens = new List<string>();
            var closes = new List<string>();
            for (int k = 0; k < t5.Length; k++)
            {
                opens.Add($"{names[k]} {Mon(firstOpen[k])}");
                closes.Add($"{names[k]} {Mon(springClose[k])}");
            }
            Console.WriteLine($"INFO  TB-R132-2 Corwen year: October evening on the south trail 17:00 {madeOct17:F2} m -> 23:00 {madeOct23:F2} m made; " +
                              $"opens: {string.Join(", ", opens)}; spring closes: {string.Join(", ", closes)}; April afternoon melt look low south {aprilMeltLow:F2}, " +
                              $"high north {aprilMeltHigh:F2}; low south mean depth at the end of April {lowDepthApr30:F2} m");
            Check(mismatch == 0, "TB-R132-2a", $"the factor every reader takes is above 0 exactly when the state is Open ({mismatch} pass(es); first {mismatchAt})");
            Check(octOpen == 0, "TB-R132-2b", $"nothing reads open in October, the guns building the base ({octOpen} pass-trail(s))");
            Check(!float.IsNaN(madeOct23) && madeOct23 - madeOct17 <= 0.8f && madeOct23 - madeOct17 > 0.1f, "TB-R132-2c",
                  $"an October evening of guns (17:00 to 23:00) lays {madeOct23 - madeOct17:F2} m: real guns, not 2 m in two hours");
            bool novOpen = true;
            for (int k = 0; k < 4; k++)
                novOpen &= firstOpen[k] >= 240 && firstOpen[k] < 264;
            Check(novOpen, "TB-R132-2d", "the snowmaking trails open in November (at its morning checks): " + string.Join(", ", opens));
            Check(aprilMeltLow > 0f && aprilMeltLow >= aprilMeltHigh && lowDepthApr30 < 1.6f, "TB-R132-2e",
                  $"the April afternoons show the thaw on the low sunny trail (melt look {aprilMeltLow:F2}, high north {aprilMeltHigh:F2}; depth {lowDepthApr30:F2} m)");
            bool order = !float.IsNaN(springClose[0]) && !float.IsNaN(springClose[1]) && !float.IsNaN(springClose[2]) &&
                         springClose[0] <= springClose[2] && springClose[1] <= springClose[2] &&
                         (float.IsNaN(springClose[3]) || springClose[2] <= springClose[3]);
            Check(order, "TB-R132-2f", "the low and south trails close before the north ones: " + string.Join(", ", closes));
            float firstClose = float.MaxValue, lastClose = float.MinValue;
            for (int k = 0; k < 4; k++)
                if (!float.IsNaN(springClose[k]))
                {
                    firstClose = math.min(firstClose, springClose[k]);
                    lastClose = math.max(lastClose, springClose[k]);
                }
            Check(firstClose >= 96f && lastClose - firstClose >= 12f, "TB-R132-2g",
                  $"no trail closes in April, and the closes spread over {lastClose - firstClose:F1} game hours (one by one, not one night)");
            Check(!float.IsNaN(springClose[0]) && springClose[0] < 120f, "TB-R132-2h", "the low sunny trail closes in May: " + Mon(springClose[0]));
            Check(!float.IsNaN(springClose[5]) && springClose[5] <= lastClose && !float.IsNaN(springClose[4]) && springClose[4] <= lastClose, "TB-R132-2i",
                  $"the cat tracks close no later than the last piste they serve (summit {Mon(springClose[5])}, low {Mon(springClose[4])}, last piste {Mon(lastClose)})");
        }

        /// <summary>The spring look of the low sunny trail (plan view, the second year): mid April, late April, May morning, noon, evening.</summary>
        private static readonly int[] R132PreviewHours = { 82, 88, 94, 100, 106, 110, 114 };

        /// <summary>With TB_PREVIEW_DIR set: the low south trail's ribbon in plan view at R132PreviewHours (its segments, melt look and
        /// state from the Corwen year), so the spring reads as weeks of thinning, not one night.</summary>
        private static void R132Previews(List<(int H, RibbonSegment[] Table, float StepM, float Melt, RunSnowState State)> shots)
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, -500f), 30f);
            foreach (var shot in shots)
            {
                var table = shot.Table;
                float step = shot.StepM;
                RibbonPlan p = TrailRibbonRules.Lay(s, at => TrailRibbonRules.SegmentAt(table, step, at), null, 51u, true, default(SlideLook),
                    default(RibbonEnd), default(RibbonEnd), shot.State == RunSnowState.Open ? 1f : 0f, shot.Melt);
                string month = shot.H < 96 ? "apr" : "may";
                PlanPng(Path.Combine(dir, $"r132-spring-{month}-{shot.H % 24:00}h.png"), p, 1f);
            }
            Console.WriteLine($"INFO  TB-R132 spring previews written ({shots.Count})");
        }

        private static float MeanMade(TrailSnowModel m)
        {
            float s = 0f;
            for (int i = 0; i < m.Count; i++)
                s += m.Made[i];
            return m.Count > 0 ? s / m.Count : 0f;
        }

        // TB-R132-3
        private static void R132FirstLook()
        {
            TrailSnowModel july = SnowLine(600f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 200f);
            TrailSnowRules.FirstLook(july, Fill(july.Count, 0f), 7u, true, false);
            RibbonSegment[] seg = TrailRibbonRules.SegmentTable(july);
            float maxCover = 0f;
            foreach (RibbonSegment s in seg)
                maxCover = math.max(maxCover, TrailRibbonRules.Cover(s.DepthM));
            Check(july.State == RunSnowState.Closed && july.Published == 0f && july.MeanDepthM == 0f && maxCover == 0f &&
                  TrailRibbonRules.FirstShow(july.State == RunSnowState.Open, TrailSnowRules.AnyMaking(july)) == 0f, "TB-R132-3a",
                  $"a trail drawn in July reads closed, factor 0, and its ribbon draws no snow (state {july.State}, cover {maxCover:F2})");
            TrailSnowModel jan = SnowLine(600f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 200f);
            TrailSnowRules.FirstLook(jan, Fill(jan.Count, 1.4f), 7u, true, true);
            Check(jan.State == RunSnowState.Open && jan.Published == 1f && jan.MeanDepthM >= RunSnowRules.SkiableDepthM && jan.NaturalKnown, "TB-R132-3b",
                  $"a trail drawn in January on 1.4 m of natural snow opens at once (state {jan.State}, mean {jan.MeanDepthM:F2} m)");
            TrailSnowModel offSeason = SnowLine(600f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 200f);
            TrailSnowRules.FirstLook(offSeason, Fill(offSeason.Count, 1.4f), 7u, true, false);
            Check(offSeason.State == RunSnowState.Closed && offSeason.Published == 0f, "TB-R132-3c",
                  "deep snow out of the open season: a new trail does not open");
            TrailSnowModel noRead = SnowLine(600f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 300f, 200f);
            TrailSnowRules.FirstLook(noRead, null, 0u, true, true);
            RunSnowState waiting = noRead.State;
            TrailSnowRules.Measure(noRead, true, false, true, TrailSnowRules.UnknownWaitHours + 0.1f);
            TrailSnowRules.Measure(noRead, true, false, true, 0.1f);
            Check(waiting == RunSnowState.Unknown && noRead.Published == 0f && noRead.State == RunSnowState.Closed &&
                  TrailSnowRules.ToRunSnow(noRead, false).Multiplier == 0f, "TB-R132-3d",
                  $"no snapshot yet: the new trail waits in Unknown (factor 0), then decides on what it has ({noRead.State})");
        }
    }
}
