// S0: the 1-D snow model along a spine against today's grid model, on the same runs, climate and natural snow.
// Grid model (emulated from SkiSnowInjectionSystem, 1.0.5): 14 m snow texels (14,336 m / 1024); coverage by 4 x 4 supersampling;
//   EdgeValue = the 7 x 7 blur against the two-octave noise, the 3 x 3 spine rescue and the 2 cm fringe cap (Tuning constants and
//   Hash01 copied below); full texels get the run target, fringe texels at most 2 cm, dropped texels nothing. The measure counts full
//   and warm texels, never fringe, dropped ones only when nothing else is measured (RunSnowRules.CountDroppedTexels); continuity
//   over 8 elevation bands (T268). The snowmaking bill counts every cold targeted texel (full and fringe) while the run's guns run,
//   capped at the plan area (PisteUpkeep, BilledHa).
// 1-D model (T3 as planned): one cell per ~10 m of spine, width x length its area, every cell gets the full target; continuity over 8
//   arc-length bands per spine, the worst spine decides; the bill is the cold cells' area while the guns run.
// Both: the same climate year (T222 appendix CSVs), lapse 0.01 C/m, vanilla snowfall 0.35 m per precipitation-hour at or below 0 C,
//   the game's melt (PackMeltM), the same pack step (RunSnowRules.PackStep, mean ramp rate), gun state (NextPackGun on the run's pack),
//   the gun season and the open / keep bars with hysteresis (NextState, OpenShare). The only difference is the geometry: that is the test.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailSpikes
{
    internal static class S0Snow
    {
        public const double TexelM = 14336.0 / 1024.0;
        private const double MapHalf = 7168.0;
        private const int F = 3;                       // Tuning.EdgeFeatherTexels
        private const float EdgeNoiseFloor = 0.15f, EdgeNoiseSpan = 0.55f, EdgeSoftness = 0.30f, FringeMaxDepthM = 0.02f;
        private const float SpineCoverageFloor = 0.60f, SpineSoftness = 0.30f;
        private const double SegmentM = 10.0;
        private static readonly double BaseOffsetM = EnvD("S0_BASE_M", 500.0);
        private const float Dt = 0.25f;
        private const int HoursPerYear = 288;
        private const float AddPerPrecipHourM = RunSnowRules.MapAddPerPrecipHourM;
        private const float LapsePerM = 0.01f;

        private static double EnvD(string name, double dflt) =>
            double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : dflt;

        // ------------------------------------------------------------------ cells
        private sealed class Cell
        {
            public double W;          // measure weight (texel coverage, or segment area / texel area)
            public double AreaM2;     // what the bill and the made-snow volume count
            public double Elev;       // world height
            public int Class;         // grid: 0 dropped, 1 fringe, 2 full; 1-D: 2
            public float TargetM;     // the cell's own target at the run's full target (fringe: its partial)
            public int Band, Spine;   // 1-D: arc band and spine; grid: elevation band
            public bool CenterIn;     // grid: the texel center lies inside the outline (the runTexels census counts these)
            public float D;           // snow depth
        }

        private sealed class Model
        {
            public string Name;
            public List<Cell> Cells = new List<Cell>();
            public double PlanAreaM2;
            public bool Grid;
            public int Spines = 1;
            public double BottomY, TopY;
            public int Full, Fringe, Dropped;
            // season results
            public RunSnowState State = RunSnowState.Unknown;
            public double OpenH, GunH, BillHaH, MadeM3, OpenNaturalOnlyH;
            public RunSnowRules.PackGun Gun;
        }

        private static float Hash01(int x, int y, int salt)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + salt * 1442695041);
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFFu) / 16777216f;
        }

        /// <summary>SkiSnowInjectionSystem.EdgeValue: this run's own target for a texel (normalized), 0 = dropped.</summary>
        private static float EdgeValue(float blurred, float sumFine, int tx, int ty, float targetNorm)
        {
            float noise = 0.65f * Hash01(tx >> 3, ty >> 3, 0x5EED) + 0.35f * Hash01(tx, ty, 0x51DE);
            float t = math.saturate((blurred - (EdgeNoiseFloor + noise * EdgeNoiseSpan)) / EdgeSoftness);
            float tFine = math.saturate((sumFine * (1f / 9f) - SpineCoverageFloor) / SpineSoftness);
            if (t <= 0f && tFine <= 0f)
                return 0f;
            return t >= 1f || tFine >= 1f ? targetNorm : math.min(math.max(t, tFine) * (FringeMaxDepthM / 8f), targetNorm);
        }

        private static Model GridOf(float2[] ring, Func<double2, double> height, float targetM, double bottomY, double topY)
        {
            var m = new Model { Name = "grid", Grid = true, PlanAreaM2 = Geo.Area(ring), BottomY = bottomY, TopY = topY };
            double minX = ring.Min(p => p.x), maxX = ring.Max(p => p.x), minZ = ring.Min(p => p.y), maxZ = ring.Max(p => p.y);
            int tx0 = (int)Math.Floor((minX + MapHalf) / TexelM) - F - 1, tx1 = (int)Math.Floor((maxX + MapHalf) / TexelM) + F + 1;
            int ty0 = (int)Math.Floor((minZ + MapHalf) / TexelM) - F - 1, ty1 = (int)Math.Floor((maxZ + MapHalf) / TexelM) + F + 1;
            int nx = tx1 - tx0 + 1, ny = ty1 - ty0 + 1;
            var cov = new float[nx * ny];
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int inside = 0;
                    for (int b = 0; b < 4; b++)
                        for (int a = 0; a < 4; a++)
                        {
                            double x = (tx0 + i + (a + 0.5) / 4.0) * TexelM - MapHalf, z = (ty0 + j + (b + 0.5) / 4.0) * TexelM - MapHalf;
                            if (Geo.Inside(new double2(x, z), ring)) inside++;
                        }
                    cov[j * nx + i] = inside / 16f;
                }
            float targetNorm = targetM / 8f;
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    float c = cov[j * nx + i];
                    if (c <= 0f)
                        continue;
                    float sum = 0f, fine = 0f;
                    for (int dy = -F; dy <= F; dy++)
                        for (int dx = -F; dx <= F; dx++)
                        {
                            int ii = i + dx, jj = j + dy;
                            if (ii < 0 || jj < 0 || ii >= nx || jj >= ny) continue;
                            float v = Math.Min(cov[jj * nx + ii], 1f);
                            sum += v;
                            if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1) fine += v;
                        }
                    float value = EdgeValue(sum / 49f, fine, tx0 + i, ty0 + j, targetNorm);
                    var q = new double2((tx0 + i + 0.5) * TexelM - MapHalf, (ty0 + j + 0.5) * TexelM - MapHalf);
                    double elev = height(q);
                    var cell = new Cell
                    {
                        W = Math.Min(c, 1f), AreaM2 = TexelM * TexelM, Elev = elev,
                        Class = value <= 0f ? 0 : value >= targetNorm ? 2 : 1,
                        TargetM = value <= 0f ? 0f : value >= targetNorm ? targetM : value * 8f,
                        Band = RunSnowRules.ContinuityBand((float)elev, (float)bottomY, (float)topY),
                        CenterIn = Geo.Inside(q, ring),
                    };
                    if (cell.Class == 2) m.Full++; else if (cell.Class == 1) m.Fringe++; else m.Dropped++;
                    m.Cells.Add(cell);
                }
            return m;
        }

        private static Model SpineOf(IList<Spine> spines, Func<double2, double> height, float targetM)
        {
            var m = new Model { Name = "1-D", Spines = spines.Count };
            for (int si = 0; si < spines.Count; si++)
            {
                Spine s = spines[si];
                double len = s.LengthM;
                int k = Math.Max(1, (int)Math.Round(len / SegmentM));
                double step = len / k;
                // walk the stored polyline at `step`
                var arc = new double[s.P.Count];
                for (int i = 1; i < s.P.Count; i++) arc[i] = arc[i - 1] + math.distance(s.P[i - 1], s.P[i]);
                for (int c = 0; c < k; c++)
                {
                    double mid = (c + 0.5) * step;
                    int seg = 0;
                    while (seg < s.P.Count - 2 && arc[seg + 1] < mid) seg++;
                    double f = arc[seg + 1] > arc[seg] ? (mid - arc[seg]) / (arc[seg + 1] - arc[seg]) : 0.0;
                    double2 p = math.lerp(s.P[seg], s.P[seg + 1], f);
                    double w = s.W[seg] + f * (s.W[seg + 1] - s.W[seg]);
                    double area = w * step;
                    m.Cells.Add(new Cell
                    {
                        W = area / (TexelM * TexelM), AreaM2 = area, Elev = height(p), Class = 2, TargetM = targetM,
                        Band = Math.Min(RunSnowRules.ContinuityBands - 1, (int)(mid / len * RunSnowRules.ContinuityBands)), Spine = si,
                    });
                    m.PlanAreaM2 += area;
                }
            }
            m.Full = m.Cells.Count;
            return m;
        }

        // ------------------------------------------------------------------ the season
        private struct Hour { public float T, P; }

        private static Hour[] LoadClimate(string path)
        {
            var rows = new List<Hour>();
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.StartsWith("hourIndex")) continue;
                string[] f = line.Split(',');
                rows.Add(new Hour { T = float.Parse(f[2], CultureInfo.InvariantCulture), P = float.Parse(f[4], CultureInfo.InvariantCulture) });   // precipHourMean, as SnowPackSim (T222)
            }
            return rows.ToArray();
        }

        private sealed class Kind
        {
            public string Name;
            public float TargetM, MarginC, BillPerHaMonth;
            public bool Guns;
        }

        private static readonly Kind GunKind = new Kind { Name = "snowmaking", TargetM = RunSnowRules.GunStopDepthM, MarginC = RunSnowRules.DefaultSnowmakingMarginC, BillPerHaMonth = 350f, Guns = true };
        private static readonly Kind GroomedKind = new Kind { Name = "groomed", TargetM = RunSnowRules.GroomedTargetDepthM, MarginC = RunSnowRules.GroomedMarginC, BillPerHaMonth = 150f, Guns = false };

        /// <summary>Runs both models through two climate years (the second recorded), the same air, snowfall and rules.</summary>
        private static void Season(Hour[] hours, Kind kind, double yRef, params Model[] models)
        {
            var pCell = new Dictionary<float, RunSnowRules.PackParams>();
            RunSnowRules.PackParams pRun = RunSnowRules.PackParams.With(kind.TargetM, kind.MarginC);
            float threshold = kind.MarginC;   // freezing 0 + margin
            int start = (int)Math.Round(RunSnowRules.SeasonRolloverDate * HoursPerYear);
            int steps = (int)(1f / Dt);
            foreach (Model m in models)
            {
                foreach (Cell c in m.Cells) c.D = 0f;
                m.State = RunSnowState.Unknown;
                m.Gun = RunSnowRules.PackGun.Unknown;
            }
            var footB = new double[RunSnowRules.ContinuityBands];
            var skiB = new double[RunSnowRules.ContinuityBands];
            for (int year = 0; year < 2; year++)
            {
                bool rec = year == 1;
                for (int h = 0; h < HoursPerYear; h++)
                {
                    int hi = (start + h) % HoursPerYear;
                    Hour a = hours[hi], b = hours[(hi + 1) % HoursPerYear];
                    for (int k = 0; k < steps; k++)
                    {
                        float fr = k * Dt;
                        float tBase = a.T + (b.T - a.T) * fr;
                        float date = (hi + fr) / HoursPerYear;
                        bool season = SnowGunPlumeRules.InGunSeason("", date);
                        foreach (Model m in models)
                        {
                            // vanilla: snowfall and melt on every cell
                            double targetSum = 0.0, packSum = 0.0, billM2 = 0.0;
                            foreach (Cell c in m.Cells)
                            {
                                float t = Local(tBase, c.Elev, yRef);
                                if (t <= 0f) c.D += AddPerPrecipHourM * a.P * Dt;
                                else c.D = Math.Max(0f, c.D - RunSnowRules.PackMeltM(pRun, c.D, t, Dt));
                                if (c.TargetM > 0f && t <= threshold)
                                {
                                    targetSum += c.W * c.TargetM;
                                    packSum += c.W * Math.Min(c.D, c.TargetM);
                                }
                            }
                            if (kind.Guns)
                            {
                                float pack = SnowGunPlumeRules.PackDepthM(targetSum, packSum);
                                m.Gun = RunSnowRules.NextPackGun(pRun, m.Gun, pack);
                            }
                            else
                            {
                                m.Gun = RunSnowRules.PackGun.Running;   // a groomed run has no gun state: the ramp runs while cold
                            }
                            bool any = false;
                            foreach (Cell c in m.Cells)
                            {
                                if (c.TargetM <= 0f)
                                    continue;
                                float t = Local(tBase, c.Elev, yRef);
                                if (!(t <= threshold))
                                    continue;
                                if (!pCell.TryGetValue(c.TargetM, out RunSnowRules.PackParams pc))
                                    pCell[c.TargetM] = pc = RunSnowRules.PackParams.With(c.TargetM, kind.MarginC);
                                RunSnowRules.PackResult r = RunSnowRules.PackStep(pc, c.D, t, season, m.Gun, Dt, RunSnowRules.MeanRampRate, false);
                                if (rec) m.MadeM3 += r.BuiltM * c.AreaM2;
                                c.D = r.DepthM;
                                if (season && m.Gun == RunSnowRules.PackGun.Running)
                                {
                                    billM2 += c.AreaM2;
                                    any = true;
                                }
                            }
                            if (rec && any)
                            {
                                m.GunH += Dt;
                                m.BillHaH += Math.Min(billM2, m.PlanAreaM2) / 10000.0 * Dt;
                            }
                            float share = Measure(m, tBase, yRef, threshold, footB, skiB, out bool naturalOnly);
                            m.State = RunSnowRules.NextState(m.State, share);
                            if (rec && m.State == RunSnowState.Open)
                            {
                                m.OpenH += Dt;
                                if (naturalOnly) m.OpenNaturalOnlyH += Dt;
                            }
                        }
                    }
                }
            }
        }

        private static float Local(float tBase, double elev, double yRef) => tBase - LapsePerM * (float)(elev - yRef + BaseOffsetM);

        /// <summary>The run's open share. Grid: full and warm texels (never fringe; dropped only when nothing else counts), bands by
        /// elevation. 1-D: every cell, bands by arc length per spine, the worst spine. naturalOnly = the measured set has no cell the
        /// guns can raise to the bar (a spineless narrow grid run).</summary>
        private static float Measure(Model m, float tBase, double yRef, float threshold, double[] footB, double[] skiB, out bool naturalOnly)
        {
            double foot = 0, open = 0, keep = 0;
            naturalOnly = false;
            if (m.Grid)
            {
                Array.Clear(footB, 0, footB.Length);
                Array.Clear(skiB, 0, skiB.Length);
                bool anyFull = false;
                for (int pass = 0; pass < 2; pass++)
                {
                    foreach (Cell c in m.Cells)
                    {
                        bool cold = Local(tBase, c.Elev, yRef) <= threshold;
                        bool counted = pass == 0 ? (!cold || c.Class == 2) : (cold && c.Class == 0);
                        if (!counted)
                            continue;
                        if (c.Class == 2) anyFull = true;
                        foot += c.W;
                        if (c.D >= RunSnowRules.SkiableDepthM) open += c.W;
                        if (c.D >= RunSnowRules.KeepDepthM) keep += c.W;
                        footB[c.Band] += c.W;
                        if (c.D >= RunSnowRules.KeepDepthM) skiB[c.Band] += c.W;
                    }
                    if (pass == 0 && !RunSnowRules.CountDroppedTexels(foot))
                        break;
                    if (pass == 0)
                        naturalOnly = !anyFull;
                }
                if (!(foot > 0))
                    return float.NaN;
                float area = RunSnowRules.MeasuredShare(m.State, (float)(open / foot), (float)(keep / foot));
                float worst = RunSnowRules.WorstBandShare(footB, skiB, 0, out _);
                return RunSnowRules.OpenShare(area, worst);
            }
            float worstAll = float.NaN;
            for (int s = 0; s < m.Spines; s++)
            {
                Array.Clear(footB, 0, footB.Length);
                Array.Clear(skiB, 0, skiB.Length);
                foreach (Cell c in m.Cells)
                {
                    if (c.Spine != s) continue;
                    footB[c.Band] += c.W;
                    if (c.D >= RunSnowRules.KeepDepthM) skiB[c.Band] += c.W;
                }
                float w = RunSnowRules.WorstBandShare(footB, skiB, 0, out _);
                if (!float.IsNaN(w) && (float.IsNaN(worstAll) || w < worstAll)) worstAll = w;
            }
            foreach (Cell c in m.Cells)
            {
                foot += c.W;
                if (c.D >= RunSnowRules.SkiableDepthM) open += c.W;
                if (c.D >= RunSnowRules.KeepDepthM) keep += c.W;
            }
            float a1 = RunSnowRules.MeasuredShare(m.State, (float)(open / foot), (float)(keep / foot));
            return RunSnowRules.OpenShare(a1, worstAll);
        }

        // ------------------------------------------------------------------ runs
        private sealed class S0Run
        {
            public string Id, Set;
            public float2[] Ring;
            public Func<double2, double> Height;
            public double BottomY, TopY, MeanW;
            public List<Spine> Spines;
            public AshRow Ash;
            public string Class;      // the S1 class (corwen: corridor or network)
            public Kind[] Kinds;      // null: both kinds (snowmaking and groomed)
        }

        private sealed class AshRow
        {
            public string Name;
            public int Kind, Texels, Full, Fringe, Warm, Stopped, None;
            public double YMin, YMax, X0, Z0, X1, Z1;
        }

        private static List<AshRow> LoadAsh(string path)
        {
            var o = new List<AshRow>();
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                string[] f = line.Split('\t');
                double D(int i) => double.Parse(f[i], CultureInfo.InvariantCulture);
                int I(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
                o.Add(new AshRow
                {
                    Name = f[0], Kind = I(1), YMin = D(2), YMax = D(3), X0 = D(4), Z0 = D(5), X1 = D(6), Z1 = D(7),
                    Texels = I(8), Full = I(9), Fringe = I(10), Warm = I(11), Stopped = I(12), None = I(13),
                });
            }
            return o;
        }

        /// <summary>A straight corridor from a to b, width w, butt ends; height linear from ya at a to yb at b.</summary>
        private static S0Run Corridor(string id, string set, double2 a, double2 b, double w, double ya, double yb)
        {
            double2 d = math.normalize(b - a), n = new double2(-d.y, d.x) * (0.5 * w);
            var ring = new[] { (float2)(a + n), (float2)(b + n), (float2)(b - n), (float2)(a - n) };
            double len = math.distance(a, b);
            var sp = new Spine();
            sp.P.Add(a); sp.P.Add(b); sp.W.Add(w); sp.W.Add(w);
            return new S0Run
            {
                Id = id, Set = set, Ring = ring, BottomY = Math.Min(ya, yb), TopY = Math.Max(ya, yb), MeanW = w,
                Height = q => ya + (yb - ya) * math.saturate(math.dot(q - a, d) / len),
                Spines = new List<Spine> { sp },
            };
        }

        /// <summary>The Ash Flat proxy of a dumped run: a straight corridor on its bounds' diagonal whose contained texel count matches the dump.</summary>
        private static S0Run AshProxy(AshRow r)
        {
            var a0 = new double2(r.X0, r.Z0);
            var b0 = new double2(r.X1, r.Z1);
            double diag = math.distance(a0, b0);
            double2 dir = (b0 - a0) / diag;
            S0Run Make(double w)
            {
                double inset = Math.Min(0.5 * w, 0.25 * diag);
                return Corridor(r.Name, "ashflat", a0 + dir * inset, b0 - dir * inset, w, r.YMax, r.YMin);
            }
            double lo = 3.0, hi = 300.0;
            for (int it = 0; it < 30; it++)
            {
                double mid = 0.5 * (lo + hi);
                int n = GridOf(Make(mid).Ring, q => 0.0, 1f, 0, 1).Cells.Count(c => c.CenterIn);
                if (n < r.Texels) lo = mid; else hi = mid;
            }
            S0Run run = Make(0.5 * (lo + hi));
            run.Ash = r;
            return run;
        }

        private static S0Run FromShape(RunShape s, string set)
        {
            FitRow row = S1Fit.Measure(s, new TrailFitOptions());
            if (row.Fit.Fail != null || row.Class == "bowl" || row.Class == "lost")
                return null;   // S0 compares trails: a bowl stays on the grid model
            return new S0Run
            {
                Id = s.Id, Set = set, Ring = s.Ring, Height = s.Height, BottomY = s.BottomY, TopY = s.TopY, MeanW = row.MeanW,
                Spines = row.Fit.Stored, Class = row.Class,
            };
        }

        // ------------------------------------------------------------------ the report
        private sealed class Result
        {
            public S0Run Run;
            public string Climate, Kind;
            public Model Grid, Line;
        }

        public static int Run(string root, string climateDir, string outDir, StringBuilder md)
        {
            string[] climates = { "ContinentalMountainVillageClimate", "PolarTwinMountainClimate", "TemperateRiverDeltaClimate" };
            var hours = new Dictionary<string, Hour[]>();
            foreach (string c in climates)
            {
                string p = Path.Combine(climateDir, c + ".csv");
                if (!File.Exists(p))
                {
                    Console.WriteLine("S0: missing climate " + p);
                    return 1;
                }
                hours[c] = LoadClimate(p);
            }
            List<AshRow> ash = LoadAsh(Path.Combine(root, "tests", "TrailSpikes", "data", "ashflat-runtexels.tsv"));
            var runs = new List<S0Run>();
            foreach (AshRow r in ash.Where(x => x.Kind == 0))
                runs.Add(AshProxy(r));
            // the width sweep: 800 m runs, 250 m drop, at Ash Flat's location (its noise cells)
            foreach (double w in new[] { 14.0, 21.0, 28.0, 35.0, 42.0, 56.0, 70.0, 100.0, 140.0 })
                runs.Add(Corridor($"sweep-{w:0}", "sweep", new double2(6600, -1700), new double2(6600 + 800 * 0.6, -1700 + 800 * 0.8), w, 2250, 2000));
            foreach (RunShape s in Corpus.Captures(Path.Combine(root, "tests", "SlopeBatch", "captures")))
            {
                S0Run r = FromShape(s, "capture");
                if (r != null) runs.Add(r);
            }
            var realized = Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "realized-ft5.rings")).Where(x => x.Kind == "Groomed").ToList();
            for (int i = 0; i < realized.Count; i += 4)
            {
                S0Run r = FromShape(realized[i], "realized");
                if (r != null) runs.Add(r);
            }

            // Corwen 1.0.5: the bound pistes on their real outlines, with the features they paid for. Natural runs have no target, bill or
            // guns (both models read the same vanilla snow); cat tracks run on SkiTrackPack in 1.0.x, not on the grid: both are left out.
            foreach ((string set, string fixture) in new[] { ("corwen", "corwen-1.0.5"), ("torture", "torture-1.0.5") })
            {
                var savedMeta = Corpus.SavedMeta(Path.Combine(root, "tests", "TrailSpikes", "data", fixture + ".tsv"), fixture);
                foreach (RunShape s in Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", fixture + ".rings"), set).Where(x => x.Kind == "Groomed"))
                {
                    S0Run r = FromShape(s, set);
                    if (r == null) { Console.WriteLine($"S0: {s.Id} is not a trail, skipped"); continue; }
                    savedMeta.TryGetValue(s.Id, out Corpus.SavedRun m);
                    r.Kinds = m != null && (m.Flags & 8) != 0 ? new[] { GunKind } : new[] { GroomedKind };
                    runs.Add(r);
                }
            }

            // per set: the height reference, so every set spans the same band above the climate's base height
            var yRef = runs.GroupBy(r => r.Set).ToDictionary(g => g.Key, g => g.Min(r => r.BottomY));
            var results = new List<Result>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (S0Run r in runs)
                foreach (Kind kind in r.Kinds ?? new[] { GunKind, GroomedKind })
                {
                    Model g0 = GridOf(r.Ring, r.Height, kind.TargetM, r.BottomY, r.TopY);
                    Model l0 = SpineOf(r.Spines, r.Height, kind.TargetM);
                    foreach (string c in climates)
                    {
                        Model g = GridOf(r.Ring, r.Height, kind.TargetM, r.BottomY, r.TopY);
                        Model l = SpineOf(r.Spines, r.Height, kind.TargetM);
                        Season(hours[c], kind, yRef[r.Set], g, l);
                        results.Add(new Result { Run = r, Climate = c, Kind = kind.Name, Grid = g, Line = l });
                    }
                }
            Console.WriteLine($"S0: {runs.Count} runs x 2 kinds x {climates.Length} climates in {sw.Elapsed.TotalSeconds:F0} s");

            // per-run TSV
            var tsv = new StringBuilder("set\trun\tmeanW\tclimate\tkind\tfull\tfringe\tdropped\tgridOpenH\tlineOpenH\tgridNaturalOnlyH\tgridGunH\tlineGunH\tgridBillHaH\tlineBillHaH\tgridMadeM3\tlineMadeM3\tgridAreaHa\tlineAreaHa\n");
            foreach (Result x in results)
                tsv.Append(string.Join("\t", x.Run.Set, x.Run.Id, Fx(x.Run.MeanW, 1), x.Climate, x.Kind, x.Grid.Full, x.Grid.Fringe, x.Grid.Dropped, Fx(x.Grid.OpenH, 1), Fx(x.Line.OpenH, 1),
                    Fx(x.Grid.OpenNaturalOnlyH, 1), Fx(x.Grid.GunH, 1), Fx(x.Line.GunH, 1), Fx(x.Grid.BillHaH, 2), Fx(x.Line.BillHaH, 2), Fx(x.Grid.MadeM3, 0), Fx(x.Line.MadeM3, 0),
                    Fx(x.Grid.PlanAreaM2 / 1e4, 3), Fx(x.Line.PlanAreaM2 / 1e4, 3))).Append('\n');
            File.WriteAllText(Path.Combine(outDir, "s0-runs.tsv"), tsv.ToString());

            md.AppendLine("## S0 1-D snow model vs grid model");
            md.AppendLine();
            md.AppendLine($"{runs.Count} runs: {runs.Count(r => r.Set == "ashflat")} Ash Flat proxies, {runs.Count(r => r.Set == "sweep")} width-sweep corridors, " +
                $"{runs.Count(r => r.Set == "capture")} hand-drawn captures that fit as trails, {runs.Count(r => r.Set == "realized")} realized groomed pistes (every 4th). " +
                $"Each as a snowmaking run (2.0 m stop, +3.3 C margin, 350 / ha / month) and as a groomed run (0.96 m, 0 C, grooming 150 / ha / month), " +
                $"three vanilla climates, second year recorded. Heights: each set's lowest bottom sits {BaseOffsetM:F0} m above the climate's base height (S0_BASE_M).");
            md.AppendLine();

            // A. grid emulator check against the Ash Flat census
            var ashRuns = runs.Where(r => r.Set == "ashflat").ToList();
            int dumpFull = ashRuns.Sum(r => r.Ash.Full), dumpFringe = ashRuns.Sum(r => r.Ash.Fringe), dumpNone = ashRuns.Sum(r => r.Ash.None), dumpWarm = ashRuns.Sum(r => r.Ash.Warm);
            int emFull = 0, emFringe = 0, emDrop = 0;
            foreach (S0Run r in ashRuns)
            {
                Model g = GridOf(r.Ring, r.Height, GroomedKind.TargetM, r.BottomY, r.TopY);
                foreach (Cell c in g.Cells.Where(c => c.CenterIn))
                {
                    if (c.Class == 2) emFull++; else if (c.Class == 1) emFringe++; else emDrop++;
                }
            }
            int dumpCold = dumpFull + dumpFringe + dumpNone, emAll = emFull + emFringe + emDrop;
            md.AppendLine("**A. Grid emulator vs the Ash Flat census** (34 groomed runs; proxies = straight corridors on each run's bounds diagonal, width solved so " +
                "the count of texels whose center lies inside matches the dump (the runTexels op counts those); classes over those texels; the census's warm texels have no edge class, so shares are of its cold texels):");
            md.AppendLine();
            md.AppendLine("| | full | fringe | dropped | texels |");
            md.AppendLine("|---|---|---|---|---|");
            md.AppendLine($"| Ash Flat census (cold texels; {dumpWarm} warm) | {dumpFull} ({Sh(dumpFull, dumpCold)}) | {dumpFringe} ({Sh(dumpFringe, dumpCold)}) | {dumpNone} ({Sh(dumpNone, dumpCold)}) | {ashRuns.Sum(r => r.Ash.Texels)} |");
            md.AppendLine($"| emulator on the proxies | {emFull} ({Sh(emFull, emAll)}) | {emFringe} ({Sh(emFringe, emAll)}) | {emDrop} ({Sh(emDrop, emAll)}) | {emAll} |");
            md.AppendLine();
            md.AppendLine($"Proxy widths: median {S1Fit.Median(ashRuns.Select(r => r.MeanW)):F0} m, range {ashRuns.Min(r => r.MeanW):F0}-{ashRuns.Max(r => r.MeanW):F0} m.");
            md.AppendLine();

            // B. width sweep
            md.AppendLine("**B. Width sweep** (800 m x 250 m drop, at Ash Flat's map position). Open hours per recorded year; bill in hectare-hours of guns " +
                "(grooming for the groomed kind); made = m3 of made snow. g = grid, 1 = 1-D.");
            md.AppendLine();
            foreach (string c in climates)
            {
                md.AppendLine($"{c}:");
                md.AppendLine();
                md.AppendLine("| width m | texels full / fringe / dropped | snowmaking open h g / 1 | natural-only open h (g) | gun h g / 1 | bill ha h g / 1 | made m3 g / 1 | groomed open h g / 1 |");
                md.AppendLine("|---|---|---|---|---|---|---|---|");
                foreach (S0Run r in runs.Where(r => r.Set == "sweep"))
                {
                    Result gun = results.First(x => x.Run == r && x.Climate == c && x.Kind == "snowmaking");
                    Result gro = results.First(x => x.Run == r && x.Climate == c && x.Kind == "groomed");
                    md.AppendLine($"| {r.MeanW:F0} | {gun.Grid.Full} / {gun.Grid.Fringe} / {gun.Grid.Dropped} | {gun.Grid.OpenH:F0} / {gun.Line.OpenH:F0} | {gun.Grid.OpenNaturalOnlyH:F0} | " +
                        $"{gun.Grid.GunH:F0} / {gun.Line.GunH:F0} | {gun.Grid.BillHaH:F1} / {gun.Line.BillHaH:F1} | {gun.Grid.MadeM3:F0} / {gun.Line.MadeM3:F0} | {gro.Grid.OpenH:F0} / {gro.Line.OpenH:F0} |");
                }
                md.AppendLine();
            }

            // C. agreement by width class over all sets
            md.AppendLine("**C. Agreement by width class** (all sets, all climates). Agree = open hours within 10 % of the larger (or both under 5 h) and " +
                "bill within 15 %; made-snow ratio = 1-D / grid.");
            md.AppendLine();
            md.AppendLine("| set | width class | kind | run-climates | open h agree | bill agree | mean open h g / 1 | mean bill ha h g / 1 | made ratio 1-D / grid | grid runs with no full texel |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
            foreach (string set in new[] { "ashflat", "sweep", "capture", "realized" })
                foreach ((string label, double lo, double hi) in new[] { ("< 28 m", 0.0, 28.0), ("28-56 m", 28.0, 56.0), ("56-100 m", 56.0, 100.0), (">= 100 m", 100.0, 1e9) })
                    foreach (string kind in new[] { "snowmaking", "groomed" })
                    {
                        var sel = results.Where(x => x.Run.Set == set && x.Kind == kind && x.Run.MeanW >= lo && x.Run.MeanW < hi).ToList();
                        if (sel.Count == 0) continue;
                        int agreeOpen = sel.Count(x => AgreeOpen(x.Grid.OpenH, x.Line.OpenH));
                        int agreeBill = sel.Count(x => AgreeBill(x.Grid.BillHaH, x.Line.BillHaH));
                        double gm = sel.Sum(x => x.Grid.MadeM3), lm = sel.Sum(x => x.Line.MadeM3);
                        int noFull = sel.Count(x => x.Grid.Full == 0);
                        md.AppendLine($"| {set} | {label} | {kind} | {sel.Count} | {Sh(agreeOpen, sel.Count)} | {Sh(agreeBill, sel.Count)} | {sel.Average(x => x.Grid.OpenH):F0} / {sel.Average(x => x.Line.OpenH):F0} | " +
                            $"{sel.Average(x => x.Grid.BillHaH):F2} / {sel.Average(x => x.Line.BillHaH):F2} | {(gm > 0 ? (lm / gm).ToString("F2", CultureInfo.InvariantCulture) : "grid made 0")} | {Sh(noFull, sel.Count)} |");
                    }
            md.AppendLine();

            // D. Ash Flat totals per climate
            md.AppendLine("**D. Ash Flat (34 proxies) totals per climate:**");
            md.AppendLine();
            md.AppendLine("| climate | kind | open run-hours g / 1 | bill ha h g / 1 | bill money g / 1 (per year) | made m3 g / 1 | runs open on made snow at all (g / 1) |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (string c in climates)
                foreach (Kind kind in new[] { GunKind, GroomedKind })
                {
                    var sel = results.Where(x => x.Run.Set == "ashflat" && x.Climate == c && x.Kind == kind.Name).ToList();
                    double gb = sel.Sum(x => x.Grid.BillHaH), lb = sel.Sum(x => x.Line.BillHaH);
                    md.AppendLine($"| {c} | {kind.Name} | {sel.Sum(x => x.Grid.OpenH):F0} / {sel.Sum(x => x.Line.OpenH):F0} | {gb:F1} / {lb:F1} | " +
                        $"{gb * kind.BillPerHaMonth / 24.0:F0} / {lb * kind.BillPerHaMonth / 24.0:F0} | {sel.Sum(x => x.Grid.MadeM3):F0} / {sel.Sum(x => x.Line.MadeM3):F0} | " +
                        $"{sel.Count(x => x.Grid.OpenH - x.Grid.OpenNaturalOnlyH > 0)} / {sel.Count(x => x.Line.OpenH > 0)} |");
                }
            md.AppendLine();

            // E / F. the saved cities on their real outlines
            foreach ((string set, string fixture, string title) in new[] { ("corwen", "corwen-1.0.5", "E. Corwen 1.0.5"), ("torture", "torture-1.0.5", "F. Torture save 1.0.5") })
            {
            var cw = results.Where(x => x.Run.Set == set).ToList();
            if (cw.Count > 0)
            {
                md.AppendLine("**" + title + "** (the bound pistes that fit as trails on their real outlines, each with the features it paid for; heights from the outline " +
                    "nodes, the lowest bottom " + BaseOffsetM.ToString("F0", CultureInfo.InvariantCulture) + " m above the climate base like every set). " +
                    "Worse = the 1-D run opens fewer hours (over 5 % and 5 h), or bills more than 15 % more per open hour.");
                md.AppendLine();
                md.AppendLine("| run | mean w | class | kind | climate | grid texels full / fringe / dropped | open h g / 1 | natural-only h (g) | bill ha h g / 1 | bill money g / 1 | made m3 g / 1 | worse |");
                md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (Result x in cw)
                {
                    Kind k = x.Kind == GunKind.Name ? GunKind : GroomedKind;
                    var worse = new List<string>();
                    if (x.Grid.OpenH - x.Line.OpenH > Math.Max(5.0, 0.05 * x.Grid.OpenH)) worse.Add("fewer open h");
                    double gph = x.Grid.OpenH > 0 ? x.Grid.BillHaH / x.Grid.OpenH : double.NaN, lph = x.Line.OpenH > 0 ? x.Line.BillHaH / x.Line.OpenH : double.NaN;
                    if (x.Grid.BillHaH < 0.05 && x.Line.BillHaH >= 0.05) worse.Add($"bill starts (grid bills 0), open h {x.Line.OpenH - x.Grid.OpenH:+0;-0;0}");
                    else if (!double.IsNaN(gph) && !double.IsNaN(lph) && gph > 0 && lph > 1.15 * gph) worse.Add("bill / open h +" + ((lph / gph - 1) * 100).ToString("F0", CultureInfo.InvariantCulture) + " %");
                    md.AppendLine($"| {x.Run.Id.Replace(fixture + "#", "")} | {x.Run.MeanW:F0} | {x.Run.Class} | {x.Kind} | {x.Climate.Replace("Climate", "")} | {x.Grid.Full} / {x.Grid.Fringe} / {x.Grid.Dropped} | " +
                        $"{x.Grid.OpenH:F0} / {x.Line.OpenH:F0} | {x.Grid.OpenNaturalOnlyH:F0} | {x.Grid.BillHaH:F1} / {x.Line.BillHaH:F1} | " +
                        $"{x.Grid.BillHaH * k.BillPerHaMonth / 24.0:F0} / {x.Line.BillHaH * k.BillPerHaMonth / 24.0:F0} | {x.Grid.MadeM3:F0} / {x.Line.MadeM3:F0} | {(worse.Count == 0 ? "no" : string.Join(", ", worse))} |");
                }
                md.AppendLine();
                md.AppendLine("| climate | open run-hours g / 1 | bill money g / 1 (per year) | made m3 g / 1 |");
                md.AppendLine("|---|---|---|---|");
                foreach (string c in climates)
                {
                    var s = cw.Where(x => x.Climate == c).ToList();
                    double gm = s.Sum(x => x.Grid.BillHaH * (x.Kind == GunKind.Name ? GunKind : GroomedKind).BillPerHaMonth / 24.0);
                    double lm = s.Sum(x => x.Line.BillHaH * (x.Kind == GunKind.Name ? GunKind : GroomedKind).BillPerHaMonth / 24.0);
                    md.AppendLine($"| {c.Replace("Climate", "")} | {s.Sum(x => x.Grid.OpenH):F0} / {s.Sum(x => x.Line.OpenH):F0} | {gm:F0} / {lm:F0} | {s.Sum(x => x.Grid.MadeM3):F0} / {s.Sum(x => x.Line.MadeM3):F0} |");
                }
                md.AppendLine();
            }
            }
            return 0;
        }

        private static bool AgreeOpen(double g, double l) => (g < 5 && l < 5) || Math.Abs(g - l) <= 0.10 * Math.Max(g, l);
        private static bool AgreeBill(double g, double l) => (g < 0.05 && l < 0.05) || Math.Abs(g - l) <= 0.15 * Math.Max(g, l);
        private static string Fx(double v, int d) => S1Fit.F(v, d);
        private static string Sh(int a, int b) => b > 0 ? (100.0 * a / b).ToString("F0", CultureInfo.InvariantCulture) + " %" : "-";
    }
}
