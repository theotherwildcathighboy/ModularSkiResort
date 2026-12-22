// GR-32: building lots and lift lines on a cat track. A lot is no refusal: its ground is held and the bench blends outside it.
//   (a) a start inside a station lot on a slope, (b) a lot in the middle, (c) a lot the track only clips with its side, (d) deep fill beside a
//   lot, (e) a lot between the track and its fill bank, (f) the refusals: held ground too steep, an extreme bank, (g) a one-way overlay's strip.
// Every built case keeps the same promises (LotPromises): nothing under a lot moves, no wall beside it, the surface along the track
// stays within the limit.
//   (h) lift lines: a cut under the rope builds, fill builds up to the carriers' clearance and refuses over it, a tower foot refuses.
//   (i) L2: the plan line of a track that is too steep shows the grade its ends (or its held points) need, never the limit itself.
//   (j) the Ski way next to a lot.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace GradeBatch
{
    internal static partial class Program
    {
        private static GradeObstacles.Lot LotAt(float2 center, float2 half, float deg = 0f)
        {
            float a = math.radians(deg);
            return new GradeObstacles.Lot { Center = center, Right = new float2(math.cos(a), math.sin(a)), Forward = new float2(-math.sin(a), math.cos(a)), Half = half };
        }

        private static bool Under(GradeObstacles.Lot lot, GradeRaster r, int t, float growM = 0f)
        {
            float2 d = Map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W) - lot.Center;
            float2 l = new float2(math.dot(d, lot.Right), math.dot(d, lot.Forward));
            return math.all(math.abs(l) <= lot.Half + growM);
        }

        private static GradeSolveResult Full(IList<float2> pts, Func<float2, float> ground, GradeParams p, GradeObstacles obs, out GradePath path)
        {
            path = GradePath.Build(pts, p.SampleStepM);
            if (!GradeRaster.Bounds(Map, path, null, p, out int4 rect, out float reach))
                throw new InvalidOperationException("off the map");
            return GradeSolver.Run(new GradeSolveInput
            {
                Map = Map, Path = path, Ground = GradeInput.SolveGround(path, p, ground, GradeLots.Of(Map, obs.Lots)), Params = p, Rect = rect, Reach = reach,
                Obstacles = obs, Height = w => ground(w.xz), RateOrigin = new double2(-7168d, -7168d), RateTexel = 3.5f,
            });
        }

        /// <summary>The steepest grade of the final surface along the path over 8 m, and over one step.</summary>
        private static float2 AlongMax(GradeRaster r, GradePath path)
        {
            float2 m = 0f;
            for (int i = 0; i < path.Count; i++)
                for (int k = 1; k <= 4 && i + k < path.Count; k += 3)
                {
                    float g = math.abs(r.SampleAt(Map, r.After, path.Xz[i + k]) - r.SampleAt(Map, r.After, path.Xz[i])) / (path.S[i + k] - path.S[i]);
                    if (k == 4)
                        m.x = math.max(m.x, g);
                    else
                        m.y = math.max(m.y, g);
                }
            return m;
        }

        /// <summary>The steepest slope between neighbors that the grade made steeper, over the texels within <paramref name="nearM"/> of a lot.</summary>
        private static float WallMax(GradeRaster r, GradeObstacles.Lot lot, float nearM)
        {
            float worst = 0f;
            for (int j = 0; j < r.H - 1; j++)
                for (int i = 0; i < r.W - 1; i++)
                {
                    int t = j * r.W + i;
                    if (!Under(lot, r, t, nearM))
                        continue;
                    foreach (int u in new[] { t + 1, t + r.W })
                    {
                        float a = math.abs(r.After[u] - r.After[t]) / 3.5f, b = math.abs(r.Before[u] - r.Before[t]) / 3.5f;
                        if (a > b + 0.02f)
                            worst = math.max(worst, a);
                    }
                }
            return worst;
        }

        private static void LotPromises(string w, GradeSolveResult s, GradePath path, GradeObstacles obs, GradeParams p, float nearM = 15f)
        {
            float2 along = AlongMax(s.Raster, path);
            float wall = obs.Lots.Max(l => WallMax(s.Raster, l, nearM));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  {0}: guard {1}, feasible {2}, need {3:P1}, surface along the track {4:P1} over 8 m, {5:P1} per step, " +
                "steepest new bank within {6:F0} m of a lot {7:P0}; {8}", w, s.Guard, s.Prof.Feasible, s.Prof.NeedGradeAbs, along.x, along.y, nearM, wall, s.Raster.Describe()));
            Check(s.Guard == GradeGuardKind.None && s.Prof.Feasible && s.Ring != null, w + " builds", $"{s.Guard} at {s.GuardAt}, feasible {s.Prof.Feasible}");
            foreach (GradeObstacles.Lot l in obs.Lots)
            {
                int moved = Enumerable.Range(0, s.Raster.After.Length).Count(t => Under(l, s.Raster, t, l.HasWindow ? 0f : 4.9f) && s.Raster.After[t] != s.Raster.Before[t]);
                Check(moved == 0, w + " ground under the lot", $"{moved} texel(s) moved");
            }
            Check(wall <= GradeRaster.MaxLotBank + 1e-3f, w + " no wall", $"a new bank of {wall:P0} within {nearM:F0} m of the lot");
            Check(along.x <= p.MaxGrade + GradeRaster.LotGradeSlack && along.y <= p.MaxGrade + GradeRaster.LotStepSlack, w + " drivable", $"{along.x:P1} / {along.y:P1}");
        }

        private static void LotsAndLines()
        {
            var p = new GradeParams();
            GradeObstacles With(params GradeObstacles.Lot[] lots)
            {
                var o = new GradeObstacles();
                o.Lots.AddRange(lots);
                return o;
            }

            // (a) a station on a 20 % slope, the track from its center down a hill that steepens to 33 %, then eases: cut and fill needed outside
            Func<float2, float> hill = xz => 1500f - 0.20f * xz.x - (xz.x > 60f ? 0.13f * math.min(xz.x - 60f, 60f) : 0f) + 0.10f * xz.y;
            {
                GradeObstacles obs = With(LotAt(new float2(0, 0), new float2(8, 16), 20f));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(400, 0)), hill, p, obs, out GradePath path);
                LotPromises("GR-32a station start", s, path, obs, p);
                Check(s.Raster.Changed > 0, "GR-32a graded", "the hill past the station needs earthwork");
                s = Full(Line(new float2(400, 0), new float2(0, 0)), hill, p, obs, out path);
                LotPromises("GR-32a station end", s, path, obs, p);
                // a base station whose pad is cut 3 m into the hill, with the 8 m apron the engine draws: the track climbs out of the pad
                Func<float2, float> natural = xz => 1500f + 0.15f * xz.x;
                Func<float2, float> pad = xz =>
                {
                    float d = math.length(math.max(math.abs(xz) - new float2(16, 16), 0f)), plane = 1499.4f;
                    return natural(xz) <= plane ? natural(xz) : math.lerp(plane, natural(xz), math.saturate(d / 8f));
                };
                GradeObstacles.Lot b = LotAt(new float2(0, 0), new float2(16, 16));
                b.HasWindow = b.Cuts = true;
                b.WinMin = -b.Half;
                b.WinMax = b.Half;
                b.PlaneY = 1499.4f;
                obs = With(b);
                s = Full(Line(new float2(0, 0), new float2(300, 0)), pad, p, obs, out path);
                float apron = (pad(new float2(24, 0)) - pad(new float2(16, 0))) / 8f;
                Check(apron > 0.4f, "GR-32a the pad case is real", $"the apron rises {apron:P0}");
                LotPromises("GR-32a out of a cut pad", s, path, obs, p);
            }

            // (b) a lot in the middle of a rolling hill that needs up to 5 m of cut and fill
            Func<float2, float> rolling = xz => 1500f + 0.12f * xz.x + 5f * math.sin(xz.x / 22f) + 0.08f * xz.y;
            {
                GradeObstacles obs = With(LotAt(new float2(207, 0), new float2(8, 12), 30f));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(420, 0)), rolling, p, obs, out GradePath path);
                LotPromises("GR-32b lot in the middle", s, path, obs, p);
            }

            // (c) the track passes 14 m beside the center of a 16 m lot: 6 m of its 20 m top lies over the lot. On a 25 % sidehill, and with the hump cut
            foreach (float side in new[] { 0f, 0.25f, -0.25f })
            {
                Func<float2, float> h = xz => 1500f + side * xz.y + 5f * math.exp(-(xz.x - 200f) * (xz.x - 200f) / 300f);
                GradeObstacles obs = With(LotAt(new float2(200, 14), new float2(12, 8)));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(400, 0)), h, p, obs, out GradePath path);
                LotPromises($"GR-32c side-clipped lot, sidehill {side:P0}", s, path, obs, p);
            }

            // (d) fill over a 14 m gully, a lodge 24 m from the centerline
            Func<float2, float> gully = xz => 1500f - 14f * math.exp(-(xz.x - 200f) * (xz.x - 200f) / 900f);
            {
                var ramp = new GradeParams { Mode = GradeProfileMode.ConstantGrade };   // straight over the gully: 14 m of fill
                var alone = Full(Line(new float2(0, 0), new float2(400, 0)), gully, ramp, With(), out GradePath path);
                GradeObstacles obs = With(LotAt(new float2(200, 34), new float2(12, 10)));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(400, 0)), gully, ramp, obs, out path);
                LotPromises("GR-32d deep fill beside a lot", s, path, obs, ramp);
                Check(alone.Raster.MaxFillM > 13f && s.Raster.MaxFillM < 10f, "GR-32d the fill gives way", $"{alone.Raster.MaxFillM:F1} m alone, {s.Raster.MaxFillM:F1} m beside the lot");
                // (e) the ground behind the lot, seen from the track, keeps still: no ridge there
                float behind = 0f;
                for (int t = 0; t < s.Raster.After.Length; t++)
                {
                    float2 c = Map.TexelCenter(s.Raster.X0 + t % s.Raster.W, s.Raster.Z0 + t / s.Raster.W);
                    if (math.abs(c.x - 200f) < 10f && c.y > 46f)
                        behind = math.max(behind, math.abs(s.Raster.After[t] - s.Raster.Before[t]));
                }
                Check(behind == 0f, "GR-32e behind the lot", $"{behind:F2} m");
            }

            // (f) refusals. A lot on a 45 % hillside the track climbs straight through: the held ground itself is too steep
            {
                Func<float2, float> steep = xz => 1500f + (xz.x < 180f ? 0f : 0.45f * math.min(xz.x - 180f, 40f));
                GradeObstacles obs = With(LotAt(new float2(200, 0), new float2(16, 16)));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(500, 0)), steep, p, obs, out GradePath path);
                Check(s.Guard == GradeGuardKind.Lot, "GR-32f held ground too steep", s.Guard.ToString());
                Check(math.abs(s.GuardAt.x - 200f) < 40f, "GR-32f the place", $"{s.GuardAt}");
                Check(Full(Line(new float2(0, 0), new float2(500, 0)), steep, p, With(), out path).Guard == GradeGuardKind.None, "GR-32f without the lot it builds", "");
                // two lots 60 m apart, 24 m of height between them
                Func<float2, float> cliff = xz => 1500f + 24f * math.saturate((xz.x - 130f) / 40f);
                obs = With(LotAt(new float2(110, 0), new float2(10, 10)), LotAt(new float2(190, 0), new float2(10, 10)));
                s = Full(Line(new float2(0, 0), new float2(400, 0)), cliff, p, obs, out path);
                Check(s.Guard == GradeGuardKind.Lot && !s.Prof.Feasible && s.Prof.HeldByLot && s.Prof.NeedGradeAbs > 0.35f, "GR-32f two held lots",
                      $"{s.Guard}, need {s.Prof.NeedGradeAbs:P0}");
                Check(s.Prof.ShortfallM > 20f && s.Prof.ShortfallM < 60f, "GR-32f shortfall", $"{s.Prof.ShortfallM:F0} m");
                Check(math.min(math.abs(s.GuardAt.x - 110f), math.abs(s.GuardAt.x - 190f)) < 25f, "GR-32f the mark stands at a lot", $"{s.GuardAt}");
                // one lot in a climb the free ground could make: the mark stands at the lot, not at the other end of the forced stretch
                Func<float2, float> rise = xz => 1500f + 24f * math.saturate((xz.x - 130f) / 60f);
                s = Full(Line(new float2(60, 0), new float2(210, 0)), rise, p, With(LotAt(new float2(110, 0), new float2(10, 10))), out path);
                Check(s.Guard != GradeGuardKind.Lot || math.abs(s.GuardAt.x - 110f) < 30f, "GR-32f the mark with one lot", $"{s.Guard} {s.GuardAt}");
                // the plan line of a lot refusal states no steepest part, and a tiny shortfall asks for no switchback
                GradeMsg earth = GradeInput.PlanMsg(path, new GradeProfile { MaxGradeAbs = p.MaxGrade }, s.Raster, p, GradeGuardKind.Lot);
                Check(earth.Key == "PLAN_EARTH", "GR-32f the plan line of a lot refusal", earth.Key);
                var spot = new GradeProfile { MaxGradeAbs = 0.36f, NeedGradeAbs = 0.36f, ShortfallM = 1f };
                Check(GradeInput.PlanMsg(path, spot, s.Raster, p).Key == "PLAN_STEEP_SPOT" && GradeInput.SteepMsg(spot, p).Key == "TOO_STEEP_SPOT", "GR-32f a steep spot", "");
                spot.ShortfallM = 30f;
                Check(GradeInput.PlanMsg(path, spot, s.Raster, p).Key == "PLAN_STEEP" && GradeInput.SteepMsg(spot, p).Key == "TOO_STEEP", "GR-32f a long climb", "");
                // a cut down a 60 % face right below a lot: the bank would be over 1:1
                Func<float2, float> face = xz => 1500f + 0.60f * math.min(0f, xz.y - 20f) + 10f * math.exp(-(xz.x - 200f) * (xz.x - 200f) / 700f);
                obs = With(LotAt(new float2(200, 34), new float2(16, 10)));
                s = Full(Line(new float2(0, 0), new float2(400, 0)), face, p, obs, out path);
                Console.WriteLine($"INFO  GR-32f 60 % face below a lot: {s.Guard} at {s.GuardAt}, new bank {WallMax(s.Raster, obs.Lots[0], 15f):P0}");
                Check(s.Guard == GradeGuardKind.LotBank || WallMax(s.Raster, obs.Lots[0], 15f) <= 1f, "GR-32f extreme bank", s.Guard.ToString());
                foreach (GradeGuardKind g in new[] { GradeGuardKind.LotBank, GradeGuardKind.LiftTower })
                    Check(!GradeGuards.Reason(g).IsEmpty, "GR-32f reason", g.ToString());
                // the bank measure itself: a synthetic 2:1 step beside a held texel
                s.Raster.LotHeld = Enumerable.Repeat(true, s.Raster.After.Length).ToArray();
                s.Raster.LotTexels = 1;
                s.Raster.After[s.Raster.W * 20 + 40] += 30f;
                Check(s.Raster.ExtremeLotBank(Map, out float2 _, out float bank) && bank > 5f, "GR-32f bank measured", $"{bank:P0}");
            }

            // (g) the strip of an overlay that only cuts: no texel within a diagonal of the lot goes below the pad, and none moves where the base is below it
            {
                GradeObstacles.Lot b = LotAt(new float2(100, 0), new float2(8, 16));
                b.HasWindow = b.Cuts = true;
                b.WinMin = -b.Half;
                b.WinMax = b.Half;
                b.PlaneY = 1500f;
                GradeLots lots = GradeLots.Of(Map, new List<GradeObstacles.Lot> { b });
                float2 near = new float2(111f, 0f), track = new float2(140f, 0f);
                lots.Limit(near, track, 1500.4f, 9f, p, out float down, out float up);
                Check(down <= 0.4001f && down > 0f, "GR-32g down to the pad", $"{down}");
                lots.Limit(near, track, 1499.5f, 9f, p, out down, out up);
                Check(down == 0f && up == 0f, "GR-32g base ground showing", $"{down} / {up}");
                lots.Limit(new float2(116f, 0f), track, 1499.5f, 9f, p, out down, out up);
                Check(down > 3f && up > 2f && down < 6f, "GR-32g past the strip", $"{down} / {up}");
                lots.Limit(new float2(80f, 0f), track, 1500f, 9f, p, out down, out up);
                Check(down == 0f && up == 0f, "GR-32g behind the lot", $"{down} / {up}");
                // a window smaller than the lot: the open part of the lot is base ground, held with its margin
                b.WinMin = -0.5f * b.Half;
                b.WinMax = 0.5f * b.Half;
                Check(GradeLots.Of(Map, new List<GradeObstacles.Lot> { b }).Holds(new float2(111f, 0f)), "GR-32g small window", "the lot's edge is open");
            }

            LotSweep(p);
            LinesAndTowers(p);
            NeededGrade(p);

            // (j) the Ski way beside and through a lot on a 30 % sidehill: still nothing filled
            foreach (float z in new[] { 0f, 13f })
            {
                Func<float2, float> h = xz => 1500f + 0.10f * xz.x + (z == 0f ? 0.05f : 0.30f) * xz.y + 2f * math.sin(xz.x / 25f);
                GradeParams sw = GradeParams.SkiWay(p);
                GradeObstacles obs = With(LotAt(new float2(200, z), new float2(12, 8)));
                GradeSolveResult s = Full(Line(new float2(0, 0), new float2(400, 0)), h, sw, obs, out GradePath path);
                LotPromises($"GR-32j ski way, lot {z:F0} m off", s, path, obs, sw);
                Check(s.Raster.FillM3 == 0f, "GR-32j no fill", s.Raster.Describe());
            }
        }

        /// <summary>Random hills, tracks, widths and one to four lots: whatever is built keeps every promise, and the sweep counts how many build.</summary>
        private static void LotSweep(GradeParams baseP)
        {
            var rnd = new System.Random(256);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            int built = 0, plain = 0, before = 0, bad = 0, moved = 0;
            var why = new Dictionary<string, int>();
            string worst = "";
            const int N = 400;
            for (int q = 0; q < N; q++)
            {
                float sx = R(-0.2f, 0.2f), sz = R(-0.3f, 0.3f), a1 = R(1f, 7f), w1 = R(18f, 60f), a2 = R(0f, 5f), w2 = R(20f, 50f), ph = R(0f, 6f);
                Func<float2, float> h = xz => 1500f + sx * xz.x + sz * xz.y + a1 * math.sin(xz.x / w1 + ph) + a2 * math.sin((xz.x + 2f * xz.y) / w2);
                var pts = new List<float2>();
                for (int k = 0; k < 5; k++)
                    pts.Add(new float2(k * 90f, R(-35f, 35f)));
                var p = baseP.Clone();
                p.TopWidthM = R(8f, 28f);
                var lots = new List<GradeObstacles.Lot>();
                int m = rnd.Next(1, 5);
                for (int k = 0; k < m; k++)
                {
                    float2 at = k == 0 && q % 2 == 0 ? pts[0] : new float2(R(30f, 330f), R(-45f, 45f));
                    lots.Add(LotAt(at, new float2(4f * rnd.Next(2, 5), 4f * rnd.Next(2, 6)), R(0f, 180f)));
                }
                var none = new GradeObstacles();
                GradeSolveResult free = Full(pts, h, p, none, out GradePath _);
                if (free.Guard != GradeGuardKind.None || !free.Prof.Feasible)
                    continue;
                plain++;
                var obs = new GradeObstacles();
                obs.Lots.AddRange(lots);
                if (GradeGuards.Check(Map, free.Raster, obs, out float2 _) == GradeGuardKind.None)
                    before++;
                GradeSolveResult s = Full(pts, h, p, obs, out GradePath path);
                if (s.Guard != GradeGuardKind.None || !s.Prof.Feasible)
                {
                    string key = s.Guard + (s.Prof.Feasible ? " surface" : " held");
                    why[key] = (why.TryGetValue(key, out int c) ? c : 0) + 1;
                    continue;
                }
                built++;
                foreach (GradeObstacles.Lot l in lots)
                    for (int t = 0; t < s.Raster.After.Length; t++)
                        if (s.Raster.After[t] != s.Raster.Before[t] && Under(l, s.Raster, t, 4.9f))
                            moved++;
                float wall = lots.Max(l => WallMax(s.Raster, l, 12f));
                if (wall > 1.001f)
                {
                    bad++;
                    worst += $" #{q} {wall:P0}";
                }
            }
            Console.WriteLine($"INFO  GR-32k sweep: {plain} tracks that build without lots; with lots the old rule passed {before}, now {built} build; refused: " +
                              string.Join(", ", why.Select(k => $"{k.Key} {k.Value}")) + $"; banks over 1:1 {bad}{worst}");
            Check(moved == 0, "GR-32k ground under the lots", $"{moved} texel(s)");
            Check(bad == 0, "GR-32k no wall", worst);
            Check(built > before, "GR-32k fewer refusals", $"{built} vs {before} of {plain}");
        }

        private static void LinesAndTowers(GradeParams p)
        {
            GradeObstacles Rope(float capY)
            {
                var o = new GradeObstacles();
                o.Lines.Add(new GradeObstacles.Line { A = new float2(200, -300), B = new float2(200, 300), Clearance = 6f,
                                                      Caps = new[] { new float3(200, capY, -300), new float3(200, capY, 300) } });
                return o;
            }
            var track = Line(new float2(0, 0), new float2(400, 0));
            Func<float2, float> hump = xz => 1500f + 8f * math.exp(-(xz.x - 200f) * (xz.x - 200f) / 400f);
            Func<float2, float> dip = xz => 1500f - 8f * math.exp(-(xz.x - 200f) * (xz.x - 200f) / 400f);
            GradeSolveResult s = Full(track, hump, p, Rope(1490f), out GradePath _);
            Check(s.Raster.MaxCutM > 0.5f && s.Guard == GradeGuardKind.None, "GR-32h cut under a rope", $"{s.Guard}; {s.Raster.Describe()}");
            s = Full(track, dip, p, Rope(1510f), out _);
            Check(s.Raster.MaxFillM > 0.5f && s.Guard == GradeGuardKind.None, "GR-32h fill with room to spare", $"{s.Guard}; {s.Raster.Describe()}");
            s = Full(track, dip, p, Rope(1492.1f), out _);
            Check(s.Guard == GradeGuardKind.LiftLine && math.abs(s.GuardAt.x - 200f) <= 6f, "GR-32h fill into the clearance", $"{s.Guard} at {s.GuardAt}");
            foreach (var (z, want) in new[] { (12f, GradeGuardKind.LiftTower), (90f, GradeGuardKind.None) })
                foreach (Func<float2, float> g in new[] { hump, dip })
                {
                    var o = new GradeObstacles();
                    o.Towers.Add(new GradeObstacles.Tower { At = new float2(200, z), Radius = 9.35f });
                    s = Full(track, g, p, o, out _);
                    Check(s.Guard == want, "GR-32h tower foot", $"tower {z:F0} m off: {s.Guard}");
                }
        }

        private static void NeededGrade(GradeParams p)
        {
            // the plan line's MAX: never the limit when the track is too steep, and the ends' own grade when that is clear of it
            foreach (float grade in new[] { 0.2502f, 0.253f, 0.27f, 0.34f, 0.45f })
            {
                var s = Solve(Line(new float2(0, 0), new float2(400, 0)), xz => 1500f + grade * xz.x, p);
                GradeMsg m = GradeInput.PlanMsg(s.Path, s.Prof, s.Raster, p);
                float max = m.Args.First(a => a.Name == "MAX").Value, limit = m.Args.First(a => a.Name == "LIMIT").Value, real = DisplayUnits.Deg1(grade);
                Check(m.Key == "PLAN_STEEP" && math.round(max) > math.round(limit), "GR-32i over the limit", $"{grade:P1}: {max} vs {limit}");
                Check(max >= real && max - real <= 1.5f, "GR-32i the grade needed", $"{grade:P1} = {real}: {max}");
            }
            // a crossed run with the ends 34 % apart: both ends stay on the ground and the plan names the 34 %
            float2[] run = { new float2(20, -60), new float2(80, -60), new float2(80, 60), new float2(20, 60) };
            var c = Solve(Line(new float2(0, 0), new float2(640, 0)), xz => 1500f + (xz.x < 100f ? 0.1f * xz.x : 10f + 0.385f * (xz.x - 100f)), p, true, new List<float2[]> { run });
            int n = c.Path.Count;
            Check(math.abs(c.Prof.Y[n - 1] - c.Prof.Ground[n - 1]) < 0.01f && math.abs(c.Prof.Y[0] - c.Prof.Ground[0]) < 0.01f, "GR-32i the ends stay on the ground",
                  $"{c.Prof.Y[n - 1] - c.Prof.Ground[n - 1]:F1} m off");
            Check(!c.Prof.Feasible && c.Prof.NeedGradeAbs > 0.33f, "GR-32i a crossed run", $"need {c.Prof.NeedGradeAbs:P1}, feasible {c.Prof.Feasible}");
        }
    }
}
