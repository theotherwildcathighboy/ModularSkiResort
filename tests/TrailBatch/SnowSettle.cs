// The natural snow settles in the model (RunSnowRules.SettledEquilibriumM / SettleStartM / SettleStepM; TrailSnowRules.Step).
//   TB-ST1a..e  the equilibrium (a table of the closed form): 0 at 0, monotone, concave, under the raw depth; bulk densities in the settled band (250-400 kg/m3);
//               a full 8 m map settles into the plausible base band (1.5-3.5 m)
//   TB-ST2a..f  the step: fresh snow lands as fallen and settles toward the equilibrium (monotone, never below it); a fall takes the
//               fresh excess first; the first read of a load (SettleStartM: 8 m at once, a thin pack held); NaN never leaks; read noise
//               under SettleNoiseM does not ratchet
//   TB-ST3a..d  an old save: a trail on an 8 m pack loads settled, no NaN, stays open; a trail open on a thin pack stays open on the load
//               and settles over the next hours; the groomer packs fresh snow; the gun stop reads the natural snow as fallen once it
//               holds the open bar settled, else the guns run on (never closed with guns off)
//   TB-ST4a..e  a season on Mt Corwen (fixtures/climate/CorwenMeasuredClimate.csv, the map's measured add per precipitation hour, the
//               game's melt): the hub's peak depth is plausible (the as-fallen map 3-6.5 m, under the 8 m cap), the pack settles monotonically in dry
//               cold spells, the spring melt-out moves by at most a week (5.6 game hours at 12 days a year), no NaN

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
        private static void SnowSettleTests()
        {
            R121Equilibrium();
            R121Step();
            R121Load();
            R121Season();
        }

        // TB-ST1
        private static void R121Equilibrium()
        {
            bool mono = true, concave = true, under = true;
            float prev = 0f, prevSlope = float.MaxValue;
            for (float r = 0.01f; r <= 8.0001f; r += 0.01f)
            {
                float e = RunSnowRules.SettledEquilibriumM(r);
                float slope = (e - prev) / 0.01f;
                mono &= e > prev;
                concave &= slope <= prevSlope + 1e-3f;
                under &= e <= r;
                prev = e;
                prevSlope = slope;
            }
            float e0 = RunSnowRules.SettledEquilibriumM(0f), eNaN = RunSnowRules.SettledEquilibriumM(float.NaN), eNeg = RunSnowRules.SettledEquilibriumM(-1f);
            Check(mono && concave && under && e0 == 0f && eNaN == 0f && eNeg == 0f, "TB-ST1a",
                "the settled equilibrium: 0 for 0, NaN or less; monotone, concave, never above the depth as fallen");
            float bar = RunSnowRules.SettledEquilibriumM(RunSnowRules.SkiableDepthM), full = RunSnowRules.SettledEquilibriumM(RunSnowRules.SnowHeightScaleM);
            float rhoBar = RunSnowRules.SkiableDepthM * RunSnowRules.NewSnowDensity / bar * 1000f;
            float rhoFull = RunSnowRules.SnowHeightScaleM * RunSnowRules.NewSnowDensity / full * 1000f;
            Check(rhoBar >= 250f && rhoBar <= 400f && rhoFull >= 250f && rhoFull <= 400f, "TB-ST1b",
                $"bulk densities in the settled band: {rhoBar:F0} kg/m3 for 0.91 m as fallen ({bar:F2} m), {rhoFull:F0} for 8 m ({full:F2} m)");
            Check(full >= 1.5f && full <= 3.5f, "TB-ST1c",
                $"a full 8 m map settles to {full:F2} m ({full / 0.0254f:F0} in): a deep mid-winter base, was 315 in");
            float worstTable = 0f;
            for (float r = 0f; r <= 8f; r += 0.0007f)
                worstTable = math.max(worstTable, math.abs(RunSnowRules.SettledEquilibriumM(r) - RunSnowRules.SettledEquilibriumExactM(r)));
            Check(worstTable < 1e-4f, "TB-ST1e", $"the table matches the closed form within {worstTable * 1000f:F3} mm");
            float slope0 = RunSnowRules.SettledEquilibriumM(0.001f) / 0.001f;
            Check(math.abs(slope0 - RunSnowRules.NewSnowDensity / RunSnowRules.SettledSnowDensity) < 0.01f, "TB-ST1d",
                $"thin snow settles to {slope0:F2} of its fallen depth (new snow {RunSnowRules.NewSnowDensity * 1000f:F0} into settled {RunSnowRules.SettledSnowDensity * 1000f:F0} kg/m3)");
            Console.WriteLine($"INFO  TB-ST1 settled equilibrium: 0.3 m -> {RunSnowRules.SettledEquilibriumM(0.3f):F2}, 0.91 -> {bar:F2}, 2 -> " +
                              $"{RunSnowRules.SettledEquilibriumM(2f):F2}, 4 -> {RunSnowRules.SettledEquilibriumM(4f):F2}, 8 -> {full:F2} m");
        }

        // TB-ST2
        private static void R121Step()
        {
            // fresh snow on a settled 3 m pack: 0.5 m lands as fallen, then settles toward the new equilibrium, never below it
            float raw0 = 3f, s = RunSnowRules.SettledEquilibriumM(raw0);
            float raw1 = 3.5f, s1 = RunSnowRules.SettleStepM(s, raw0, raw1, 0f);
            float e1 = RunSnowRules.SettledEquilibriumM(raw1);
            float rise = (raw1 - raw0) - (e1 - RunSnowRules.SettledEquilibriumM(raw0));
            Check(math.abs(s1 - (e1 + rise)) < 1e-4f && s1 - s > 0.4f, "TB-ST2a",
                $"0.5 m of fresh snow on a settled pack adds {s1 - s:F2} m at once ({s:F2} -> {s1:F2} m)");
            bool monotone = true, above = true;
            float cur = s1;
            for (int k = 0; k < 48; k++)
            {
                float next = RunSnowRules.SettleStepM(cur, raw1, raw1, 0.25f);
                monotone &= next <= cur + 1e-6f;
                above &= next >= e1 - 1e-5f;
                cur = next;
            }
            float afterTau = RunSnowRules.SettleStepM(s1, raw1, raw1, RunSnowRules.SettleTauHours);
            Check(monotone && above && math.abs(cur - e1) < 0.01f && math.abs((afterTau - e1) / (s1 - e1) - 1f / MathF.E) < 1e-3f, "TB-ST2b",
                $"it settles monotonically toward {e1:F2} m and never below it (1/e of the excess left after {RunSnowRules.SettleTauHours:0} game hours; {cur:F3} m after 12 h)");
            // a fall takes the fresh excess first
            float fell = RunSnowRules.SettleStepM(s1, raw1, raw0, 0f);
            Check(math.abs(fell - s) < 1e-4f, "TB-ST2c", $"melting the fresh 0.5 m again gives the settled pack back ({fell:F3} vs {s:F3} m)");
            // the first read of a load
            float st8 = RunSnowRules.SettleStartM(8f), st05 = RunSnowRules.SettleStartM(0.5f), st095 = RunSnowRules.SettleStartM(0.95f);
            Check(math.abs(st8 - RunSnowRules.SettledEquilibriumM(8f)) < 1e-5f && st05 == 0.5f && st095 == 0.95f &&
                  RunSnowRules.SettleStepM(float.NaN, float.NaN, 8f, 1f) == st8, "TB-ST2d",
                $"the first read of a load: an 8 m pack settles at once ({st8:F2} m); a pack up to {RunSnowRules.LoadHoldM} m keeps its depth (no bar crossed on the load)");
            bool finite = true;
            foreach (float a in new[] { float.NaN, -1f, 0f, 2f, float.PositiveInfinity })
                foreach (float b in new[] { float.NaN, -1f, 0f, 2f })
                    foreach (float c in new[] { float.NaN, -1f, 0f, 3f })
                    {
                        float v = RunSnowRules.SettleStepM(a, b, c, 0.5f);
                        finite &= !float.IsNaN(v) && !float.IsInfinity(v) && v >= 0f;
                    }
            Check(finite && RunSnowRules.SettleStepM(1.2f, 2f, float.NaN, 1f) == 1.2f && RunSnowRules.SettleStepM(0.4f, 0.5f, 0f, 0f) == 0f, "TB-ST2e",
                "no NaN or infinity ever comes out; a missing read keeps the depth; a bare read is bare");
            // read noise: a read jittering 9 mm down and up every pass on a settled pack must not ratchet the excess up
            float rawRef = 4f, settled = RunSnowRules.SettledEquilibriumM(4f), worst = 0f;
            for (int k = 0; k < 2000; k++)
            {
                float read = 4f + ((k & 1) == 0 ? -0.009f : 0f);
                settled = RunSnowRules.SettleStepM(settled, rawRef, read, 0.047f);
                rawRef = RunSnowRules.SettleRawRef(rawRef, read);
                worst = math.max(worst, settled - RunSnowRules.SettledEquilibriumM(4f));
            }
            Check(worst < 0.005f, "TB-ST2f", $"a read jittering under {RunSnowRules.SettleNoiseM * 100f:0} cm does not ratchet the pack (worst excess {worst * 1000f:F1} mm)");
        }

        // TB-ST3
        private static void R121Load()
        {
            // an old save on a saturated map: the first read settles it, the trail stays open (State from the saved bit)
            TrailSnowModel m = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            m.State = RunSnowState.Open;
            uint frame = 1;
            SnowRun(m, SnowDt, -5f, 500f, Fill(m.Count, 8f), ref frame);
            bool finite = true;
            for (int i = 0; i < m.Count; i++)
                finite &= !float.IsNaN(m.Natural[i]) && !float.IsNaN(m.Depth(i));
            float eq = RunSnowRules.SettledEquilibriumM(8f);
            Check(finite && m.State == RunSnowState.Open && math.abs(m.MeanDepthM - eq) < 0.01f && !float.IsNaN(m.MeanDepthM), "TB-ST3a",
                $"an old save's 8 m pack loads at {m.MeanDepthM:F2} m ({m.MeanDepthM / 0.0254f:F0} in), no NaN, open");
            // a trail open on a thin spring pack (0.6 m as fallen, between the keep and the open bar): open on the load, then it settles
            TrailSnowModel t = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            t.State = RunSnowState.Open;
            frame = 1;
            float[] thin = Fill(t.Count, 0.6f);
            SnowRun(t, SnowDt, -5f, 500f, thin, ref frame);
            RunSnowState onLoad = t.State;
            float loadDepth = t.MeanDepthM;
            SnowRun(t, 12f, -5f, 500f, thin, ref frame);
            Check(onLoad == RunSnowState.Open && math.abs(loadDepth - 0.6f) < 1e-3f && t.MeanDepthM < 0.25f, "TB-ST3b",
                $"a trail open on 0.6 m as fallen stays open on the load ({loadDepth:F2} m), then settles to {t.MeanDepthM:F2} m over 12 hours ({t.State})");
            // the groomer packs fresh snow: a groomed trail after a storm reads the settled equilibrium after its night
            TrailSnowModel g = SnowLine(400f, 30f, TrailRules.TrailGroomed, 0, 1000f, 100f);
            TrailSnowModel n = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            uint fg = 1, fn = 1;
            SnowRun(g, 1f, -5f, 500f, Fill(g.Count, 3f), ref fg, day: true, night: false);
            SnowRun(n, 1f, -5f, 500f, Fill(n.Count, 3f), ref fn);
            SnowRun(g, SnowDt, -5f, 500f, Fill(g.Count, 3.6f), ref fg, day: true, night: false);   // the storm
            SnowRun(n, SnowDt, -5f, 500f, Fill(n.Count, 3.6f), ref fn);
            SnowRun(g, SnowDt, -5f, 500f, Fill(g.Count, 3.6f), ref fg, day: false, night: true);   // the groomer's night
            SnowRun(n, SnowDt, -5f, 500f, Fill(n.Count, 3.6f), ref fn);
            float eq36 = RunSnowRules.SettledEquilibriumM(3.6f);
            Check(math.abs(g.Natural[5] - eq36) < 1e-3f && n.Natural[5] > eq36 + 0.2f, "TB-ST3c",
                $"the groomer packs the fresh snow at once ({g.Natural[5]:F2} m, the equilibrium) while the ungroomed trail still shows its powder ({n.Natural[5]:F2} m)");
            // the gun stop: natural snow stops the guns as fallen (the 1.0.x 2.0 m stop) once it holds the open bar settled; under that the
            // guns run on, so a trail with a thin made pack never sits closed with its guns off
            TrailSnowModel deep = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            TrailSnowModel mid = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            uint fd = 1, fm = 1;
            SnowRun(deep, 12f, -8f, 500f, Fill(deep.Count, 3.5f), ref fd);
            SnowRun(mid, 12f, -8f, 500f, Fill(mid.Count, 2.5f), ref fm);
            float deepMade = 0f, midMade = 0f;
            for (int i = 0; i < deep.Count; i++)
            {
                deepMade = math.max(deepMade, deep.Made[i]);
                midMade = math.max(midMade, mid.Made[i]);
            }
            Check(deepMade == 0f && deep.Natural[3] >= RunSnowRules.SkiableDepthM && deep.WorkableDepth(3) == 3.5f && deep.State == RunSnowState.Open,
                "TB-ST3d", $"3.5 m as fallen ({deep.Natural[3]:F2} m settled, over the open bar) keeps the guns off as before (made {deepMade:F2} m); open");
            Check(mid.Natural[3] < RunSnowRules.SkiableDepthM && midMade >= RunSnowRules.GunStopDepthM - 0.01f && mid.State == RunSnowState.Open &&
                  !TrailSnowRules.AnyMaking(mid), "TB-ST3e",
                $"2.5 m as fallen settles to {mid.Natural[3]:F2} m, under the open bar: the guns run on, build their {midMade:F2} m base and stop; open");
        }

        // TB-ST4
        private static void R121Season()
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
            Check(temp.Count == 288, "TB-ST4", $"the Corwen year has 288 game hours ({temp.Count})");
            if (temp.Count != 288)
                return;
            const float addPerPrecipHourM = RunSnowRules.MapAddPerPrecipHourM;   // the map's measured add
            const float dt = 0.25f;
            // a natural trail from the climate base up 290 m (Corwen's start zone, CorwenAbove), 1 km
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailNatural, 0, 290f, 290f);
            TrailSnowModel old = SnowLine(1000f, 30f, TrailRules.TrailNatural, 0, 290f, 290f);   // the model before settling: the bars on the map depth
            float[] raw = new float[m.Count];
            RunSnowRules.PackParams p = RunSnowRules.PackParams.Default;
            uint frame = 1;
            float peakNew = 0f, peakOld = 0f, febNew = 0f, febOld = 0f, openNew = 0f, openOld = 0f, prevMean = float.NaN;
            int closeNew = -1, closeOld = -1;
            bool finite = true, settleMono = true;
            for (int year = 0; year < 2; year++)
                for (int h = 0; h < 288; h++)
                    for (int sub = 0; sub < 4; sub++)
                    {
                        float tBase = temp[h] + (temp[(h + 1) % 288] - temp[h]) * sub / 4f;
                        bool changed = false;
                        for (int i = 0; i < m.Count; i++)
                        {
                            float air = tBase - 0.01f * m.Elev[i];
                            float before = raw[i];
                            if (air <= 0f)
                                raw[i] = math.min(RunSnowRules.SnowHeightScaleM, raw[i] + addPerPrecipHourM * precip[h] * dt);
                            else
                                raw[i] = math.max(0f, raw[i] - RunSnowRules.PackMeltM(p, raw[i], air, dt));
                            changed |= raw[i] != before;
                        }
                        frame += (uint)(dt * RunSnowRules.FramesPerGameHour);
                        TrailSnowEnv e = SnowEnv(tBase, 0f, h % 24 >= 8 && h % 24 < 18, false, frame, dt);
                        e.SnapshotKnown = true;
                        e.SnapshotFrame = frame;
                        TrailSnowRules.Step(m, e, raw, null);
                        for (int i = 0; i < old.Count; i++)
                            old.Natural[i] = raw[i];
                        TrailSnowRules.Measure(old, true);
                        if (year == 0)
                        {
                            prevMean = m.MeanDepthM;
                            continue;
                        }
                        finite &= !float.IsNaN(m.MeanDepthM) && !float.IsInfinity(m.MeanDepthM);
                        // dry and cold: the map holds still, the pack only settles
                        if (!changed && !float.IsNaN(prevMean))
                            settleMono &= m.MeanDepthM <= prevMean + 1e-5f;
                        prevMean = m.MeanDepthM;
                        peakNew = math.max(peakNew, m.MeanDepthM);
                        peakOld = math.max(peakOld, old.MeanDepthM);
                        if (h == 36 && sub == 0)
                        {
                            febNew = m.MeanDepthM;
                            febOld = old.MeanDepthM;
                        }
                        if (m.State == RunSnowState.Open)
                        {
                            openNew += dt;
                            if (h < 200)
                                closeNew = h;
                        }
                        if (old.State == RunSnowState.Open)
                        {
                            openOld += dt;
                            if (h < 200)
                                closeOld = h;
                        }
                    }
            Console.WriteLine($"INFO  TB-ST4 Corwen season (natural trail, base to +290 m): peak {peakNew:F2} m shown (the map {peakOld:F2} m), mid-February " +
                              $"{febNew:F2} m ({febNew / 0.0254f:F0} in; the map {febOld:F2} m, {febOld / 0.0254f:F0} in); open {openNew:F0} h (before {openOld:F0} h); " +
                              $"spring close at game hour {closeNew} (before {closeOld}: {(closeOld - closeNew) * 30f / 24f:F1} calendar days earlier)");
            Check(peakOld >= 3f && peakOld <= 6.5f && peakNew >= 1f && peakNew <= 3.5f && febNew >= 1f && febNew <= 3f, "TB-ST4a",
                $"the hub's peak depth is plausible: {peakNew:F2} m (February {febNew:F2} m) where the map holds {peakOld:F2} m");
            Check(settleMono, "TB-ST4b", "in dry cold spells the shown depth only settles (never grows without new snow)");
            Check(closeNew >= 0 && closeOld >= 0 && closeOld - closeNew >= 0 && closeOld - closeNew <= 5, "TB-ST4c",
                $"the spring melt-out moves {closeOld - closeNew} game hour(s) earlier (at most a week: 5.6 game hours at 12 days a year)");
            Check(finite, "TB-ST4d", "no NaN or infinity through the season");
            Check(openNew >= 0.9f * openOld, "TB-ST4e", $"the open hours stay within 10 % ({openNew:F0} h vs {openOld:F0} h)");
        }
    }
}
