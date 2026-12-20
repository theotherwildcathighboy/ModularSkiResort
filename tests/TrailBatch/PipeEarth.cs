// The halfpipe's earthworks (PipeEarthworks.cs, TerrainParkRules.Check in PipeMode.Earthworks): TB-PE1 the bed solve, TB-PE2 cut = fill,
// TB-PE3 the skirt (no step, bounded added slope, the toe on the ground), TB-PE4 Check (Earthworks judges the bed's depth, a kept pipe
// Natural), TB-PE5 the shaped bed (pose, drift, Revalidate), TB-PE6 cost / rect / anchors, TB-PE7 the engine wiring (source scan).

using System;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static readonly float2 PeOffset = new float2(-1792f, -1792f), PeCell = new float2(3.5f, 3.5f);
        private static readonly int2 PeRes = new int2(1024, 1024);

        private static void PipeEarthTests()
        {
            PeSolve();
            PeBalance();
            PeSkirt();
            PeCheck();
            PeShaped();
            PeCostRect();
            PeWiring();
        }

        private static ParkSpec PePipe => TerrainParkRules.Palette[TerrainParkRules.PickPipe];

        // the bed of a pipe whose takeoff is at (0, 0), downhill along +y
        private static PipeBed PeBed(Func<float2, float> h) =>
            PipeEarthworks.Solve(new float2(0f, 0f), new float2(0f, 1f), PePipe.LengthM, PePipe.WidthM, PePipe.GradeMinPct, PePipe.GradeMaxPct, h);

        // a plane falling along +y at pct percent and across (+x up) at crossPct
        private static Func<float2, float> PePlane(float pct, float crossPct = 0f) => p => 500f - p.y * pct / 100f + p.x * crossPct / 100f;

        private static PipeEarthRaster PeRaster(PipeBed bed, Func<float2, float> h)
        {
            Check(PipeEarthworks.Rect(bed, PeOffset, PeCell, PeRes, out int4 rect), "TB-PE6", "the rect misses the map");
            return PipeEarthworks.Raster(bed, PeOffset, PeCell, rect, (i, j) => h(PeOffset + (new float2(i, j) + 0.5f) * PeCell));
        }

        // the ground after the earthworks, bilinear over the raster's After (the ground outside the rect)
        private static Func<float2, float> PeAfter(PipeEarthRaster r, Func<float2, float> h) => p =>
        {
            float2 t = (p - PeOffset) / PeCell - 0.5f;
            int i = (int)math.floor(t.x), j = (int)math.floor(t.y);
            if (i < r.X0 || j < r.Z0 || i + 1 >= r.X0 + r.W || j + 1 >= r.Z0 + r.H)
                return h(p);
            float fx = t.x - i, fz = t.y - j;
            float a = r.After[r.Index(i, j)], b = r.After[r.Index(i + 1, j)], c = r.After[r.Index(i, j + 1)], d = r.After[r.Index(i + 1, j + 1)];
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fz);
        };

        private static void PeSolve()
        {
            const string W = "TB-PE1";
            float ends = (PePipe.LengthM * 0.5f + PipeEarthworks.BedMarginM) / 100f;   // depth per percent of pitch change at the bed's ends
            PipeBed b30 = PeBed(PePlane(30f));
            Check(b30.Valid && Near(b30.PitchPct, 30f, 0.01f) && Near(b30.FitGradePct, 30f, 0.01f) && b30.DepthM < 0.01f, W, $"a 30 % plane: {b30.Describe()}");
            PipeBed b10 = PeBed(PePlane(10f));
            Check(Near(b10.PitchPct, 18f, 0.01f) && Near(b10.FitGradePct, 10f, 0.01f) && Near(b10.MaxCutM, 8f * ends, 0.02f) && Near(b10.MaxFillM, 8f * ends, 0.02f), W,
                $"a 10 % plane pitches to 18 % with {8f * ends:F2} m at each end: {b10.Describe()}");
            PipeBed b0 = PeBed(PePlane(0f));
            Check(Near(b0.DepthM, 18f * ends, 0.02f) && b0.DepthM > PipeEarthworks.EarthMaxM, W, $"a flat trail needs {18f * ends:F2} m, over the limit: {b0.Describe()}");
            PipeBed b50 = PeBed(PePlane(50f));
            Check(Near(b50.PitchPct, 45f, 0.01f) && Near(b50.DepthM, 5f * ends, 0.02f), W, $"a 50 % plane pitches to 45 %: {b50.Describe()}");
            PipeBed cross = PeBed(PePlane(30f, 20f));
            float halfW = PePipe.WidthM * 0.5f + PipeEarthworks.BedMarginM;
            Check(Near(cross.PitchPct, 30f, 0.01f) && Near(cross.MaxCutM, 0.2f * halfW, 0.02f) && Near(cross.MaxFillM, 0.2f * halfW, 0.02f), W,
                $"a 20 % cross slope stays level across ({0.2f * halfW:F2} m each side): {cross.Describe()}");
            Check(Near(cross.Height(new float2(halfW, 60f)), cross.Height(new float2(-halfW, 60f)), 1e-3f), W, "the bed is not level across");
            Check(!PeBed(null).Valid, W, "a bed without terrain is valid");
        }

        private static void PeBalance()
        {
            const string W = "TB-PE2";
            // a wavy 22 % slope: the plane passes the samples' mean at their mean t, so the residuals sum to ~0
            Func<float2, float> wavy = p => 500f - p.y * 0.22f + 1.5f * math.sin(p.y / 13f) + 0.8f * math.cos(p.x / 7f);
            PipeBed bed = PeBed(wavy);
            double sum = 0;
            int n = 0;
            for (float t = bed.T0; t <= bed.T1 + 1e-3f; t += PipeEarthworks.SampleM)
                for (float x = -bed.HalfW; x <= bed.HalfW + 1e-3f; x += PipeEarthworks.SampleM)
                {
                    float2 p = bed.World(t, x);
                    sum += wavy(p) - bed.Height(p);
                    n++;
                }
            Check(math.abs(sum / n) < 0.05, W, $"the bed samples' mean residual is {sum / n:F3} m (cut != fill)");
            PipeEarthRaster r = PeRaster(PeBed(PePlane(10f)), PePlane(10f));
            float bedCut = 0f, bedFill = 0f;
            for (int k = 0; k < r.After.Length; k++)
                if (r.Zone[k] == 2)
                {
                    float d = r.After[k] - r.Before[k];
                    if (d > 0f) bedFill += d; else bedCut -= d;
                }
            Check(bedCut > 0f && math.abs(bedCut - bedFill) / bedCut < 0.05f, W, $"on a 10 % plane the bed cuts {bedCut * r.TexelAreaM2:F0} m3 and fills {bedFill * r.TexelAreaM2:F0} m3");
            Check(r.CutM3 > 0f && r.FillM3 > 0f && r.Changed == r.BedTexels + r.SkirtTexels, W, $"the raster's counts: {r.Describe()}");
        }

        private static void PeSkirt()
        {
            const string W = "TB-PE3";
            foreach (float pct in new[] { 5f, 10f, 30f, 50f })
                foreach (float crossPct in new[] { 0f, 25f })
                {
                    Func<float2, float> g = PePlane(pct, crossPct);
                    PipeBed bed = PeBed(g);
                    if (bed.DepthM > PipeEarthworks.EarthMaxM)
                        continue;   // refused by Check: no skirt is ever built
                    PipeEarthRaster r = PeRaster(bed, g);
                    string tag = $"{pct} % along, {crossPct} % across";
                    bool bedOk = true, toeOk = true;
                    float worstStep = 0f;
                    for (int j = 0; j < r.H; j++)
                        for (int i = 0; i < r.W; i++)
                        {
                            int k = j * r.W + i;
                            float2 p = PeOffset + (new float2(r.X0 + i, r.Z0 + j) + 0.5f) * PeCell;
                            float2 e = bed.Nearest(p, out float d);
                            if (d <= 0f)
                                bedOk &= math.abs(r.After[k] - bed.Height(p)) < PipeEarthworks.ChangeEpsM;   // under ChangeEpsM the ground stays
                            else if (d >= PipeEarthworks.SkirtWidth(bed.Height(e) - g(e)) + PeCell.x)
                                toeOk &= r.Zone[k] == 0 && r.After[k] == r.Before[k];
                            if (i + 1 < r.W)
                                worstStep = math.max(worstStep, math.abs((r.After[k + 1] - r.Before[k + 1]) - (r.After[k] - r.Before[k])));
                        }
                    Check(bedOk, W, $"{tag}: a bed texel is off the plane");
                    Check(toeOk, W, $"{tag}: a texel past the skirt's toe changed");
                    Check(r.MaxSkirtSlope <= 1.5f / PipeEarthworks.SkirtRun + 0.06f, W,
                        $"{tag}: the skirt adds a slope of {r.MaxSkirtSlope:F2} (limit {1.5f / PipeEarthworks.SkirtRun:F2})");
                    // the bed's own edge against the first skirt texel: the change is continuous (no cliff at the bed's edge)
                    Check(worstStep <= PeCell.x * (bed.Grade + 1.5f / PipeEarthworks.SkirtRun + math.abs(crossPct) / 100f) + 0.05f, W,
                        $"{tag}: the change steps {worstStep:F2} m between neighbor texels");
                }
            // the skirt's weight: 1 at the bed, 0 at and past the toe, never a step
            float w = PipeEarthworks.SkirtWidth(6f);
            Check(Near(w, PipeEarthworks.SkirtMinM + 18f, 1e-4f) && PipeEarthworks.SkirtWidth(30f) == PipeEarthworks.SkirtMaxM, W, "SkirtWidth");
            Check(PipeEarthworks.SkirtWeight(0f, w) == 1f && PipeEarthworks.SkirtWeight(w, w) == 0f && PipeEarthworks.SkirtWeight(w + 5f, w) == 0f &&
                  PipeEarthworks.SkirtWeight(w * 0.5f, w) > 0.49f && PipeEarthworks.SkirtWeight(w * 0.5f, w) < 0.51f, W, "SkirtWeight");
        }

        private static ParkRefusal PeCheckOn(Func<float2, float> h, PipeMode mode, bool kept, out ParkMeasure m)
        {
            TrailShape s = TrailRules.Line(new float2(0f, -100f), new float2(0f, 400f), 59f);
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            ParkSpec p = PePipe;
            var cand = new ParkItem { Kind = p.Kind, Size = p.Size, AtM = 100f, LateralM = 0f, Paid = p.Price, Index = -1 };
            return TerrainParkRules.Check(s, TrailRules.Arc(s.Pos), TrailRules.TrailGroomed, guns, h, null, -1, cand, null, null, kept, mode, out m);
        }

        private static void PeCheck()
        {
            const string W = "TB-PE4";
            ParkRefusal r = PeCheckOn(PePlane(10f), PipeMode.Earthworks, false, out ParkMeasure m);
            Check(r == ParkRefusal.None && m.HasDepth && Near(m.PitchPct, 18f, 0.01f) && !m.HasUneven, W, $"a 10 % slope with earthworks: {r}, {m.Describe()}");
            Check(PeCheckOn(PePlane(10f), PipeMode.Natural, false, out _) == ParkRefusal.Flat, W, "a 10 % slope on the natural ground is not Flat");
            r = PeCheckOn(PePlane(0f), PipeMode.Earthworks, false, out m);
            Check(r == ParkRefusal.PipeDeep && m.DepthM > PipeEarthworks.EarthMaxM && Near(m.GradePct, 0f, 0.01f), W, $"a flat trail: {r}, {m.Describe()}");
            Func<float2, float> ridge = p => PePlane(30f)(p) + (math.abs(p.x) < 6f ? 5f : 0f);
            r = PeCheckOn(ridge, PipeMode.Earthworks, false, out m);
            Check(r == ParkRefusal.None && m.DepthM < PipeEarthworks.EarthMaxM, W, $"a 5 m ridge is shaped away: {r}, {m.Describe()}");
            Check(PeCheckOn(ridge, PipeMode.Natural, false, out _) == ParkRefusal.PipeUneven, W, "a 5 m ridge on the natural ground is not PipeUneven");
            Func<float2, float> mound = p => PePlane(30f)(p) + 14f * math.saturate(1f - math.length(p - new float2(0f, 60f)) / 25f);
            r = PeCheckOn(mound, PipeMode.Earthworks, false, out m);
            Check(r == ParkRefusal.PipeDeep, W, $"a 14 m mound under the pipe: {r}, {m.Describe()}");
            Check(PeCheckOn(PePlane(10f), PipeMode.Earthworks, true, out _) == ParkRefusal.Flat, W, "a kept pipe is not judged Natural");
            // the earthworks change nothing for the other features
            TrailShape s = TrailRules.Line(new float2(0f, -100f), new float2(0f, 400f), 59f);
            ParkSpec k = TerrainParkRules.Palette[TerrainParkRules.PickKickerL];
            var kick = new ParkItem { Kind = k.Kind, Size = k.Size, AtM = 100f, Paid = k.Price, Index = -1 };
            Check(TerrainParkRules.Check(s, TrailRules.Arc(s.Pos), TrailRules.TrailGroomed, TrailRules.FlagPark, PePlane(10f), null, -1, kick, null, null, false,
                PipeMode.Earthworks, out _) == ParkRefusal.Flat, W, "a large kicker at 10 % fits in Earthworks mode");
        }

        private static void PeShaped()
        {
            const string W = "TB-PE5";
            TrailShape s = TrailRules.Line(new float2(0f, -100f), new float2(0f, 400f), 59f);
            float[] arc = TrailRules.Arc(s.Pos);
            ParkSpec p = PePipe;
            var it = new ParkItem { Kind = p.Kind, Size = p.Size, AtM = 100f, LateralM = 0f, Paid = p.Price, Index = 0 };
            // a rough 12 % slope with a cross slope: natural ground refuses, the shaped ground keeps the pipe
            Func<float2, float> g = q => PePlane(12f, 15f)(q) + 1.2f * math.sin(q.y / 17f) * math.cos(q.x / 11f);
            TerrainParkRules.Frame(s, arc, it.AtM, 0f, p.LengthM, out float2 origin, out float2 axis);
            PipeBed bed = PipeEarthworks.Solve(origin, axis, p.LengthM, p.WidthM, p.GradeMinPct, p.GradeMaxPct, g);
            Func<float2, float> shaped = PeAfter(PeRaster(bed, g), g);
            Check(TerrainParkRules.Pose(s, arc, it, shaped, out ParkPose pose) && Near(pose.GradePct, bed.PitchPct, 0.1f) && math.abs(pose.RollRad) < 0.005f, W,
                $"the pose on the bed: grade {pose.GradePct:F2} % (bed {bed.PitchPct:F2} %), roll {math.degrees(pose.RollRad):F2} deg");
            var xz = new System.Collections.Generic.List<float2>();
            TerrainParkRules.Anchors(pose, p.LengthM, xz);
            var y = xz.Select(shaped).ToList();
            Check(!TerrainParkRules.Drifted(xz, y, shaped), W, "the height check takes the shaped bed for a drift");
            var anchorsY = PipeEarthworks.Anchors(bed, p.LengthM).Select(a => math.abs(shaped(a) - bed.Height(a))).Max();
            Check(anchorsY < 0.05f, W, $"the bed anchors read {anchorsY:F3} m off the plane on the shaped ground (BedWaits would never let go)");
            var kept = new System.Collections.Generic.List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, it) };
            var dropped = new System.Collections.Generic.List<SkiTrailFeature>();
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            TerrainParkRules.Revalidate(s, guns, shaped, null, null, kept, dropped);
            Check(kept.Count == 1 && dropped.Count == 0, W, "Revalidate drops the pipe from its shaped bed");
            kept = new System.Collections.Generic.List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, it) };
            dropped.Clear();
            TerrainParkRules.Revalidate(s, guns, g, null, null, kept, dropped);
            Check(kept.Count == 0 && dropped.Count == 1, W, "Revalidate keeps a pipe on unshaped 12 % ground (Natural for a kept pipe)");
        }

        private static void PeCostRect()
        {
            const string W = "TB-PE6";
            Check(PipeEarthworks.Cost(1234.4f, 2000f) == 3230 && PipeEarthworks.Cost(0f, 0f) == 0 && PipeEarthworks.Cost(-5f, 4f) == 0, W, "Cost");
            PipeBed bed = PeBed(PePlane(10f));
            Check(PipeEarthworks.Rect(bed, PeOffset, PeCell, PeRes, out int4 rect), W, "no rect");
            float2 lo = PeOffset + new float2(rect.x, rect.y) * PeCell, hi = PeOffset + new float2(rect.x + rect.z, rect.y + rect.w) * PeCell;
            bool covers = bed.Corners().All(c => math.all(c - PipeEarthworks.SkirtMaxM >= lo - 1e-3f) && math.all(c + PipeEarthworks.SkirtMaxM <= hi + 1e-3f));
            Check(covers, W, "the rect does not cover the bed plus the widest skirt");
            var edge = new PipeBed { Origin = PeOffset + 5f, Axis = new float2(0f, 1f), T0 = -3f, T1 = 123f, HalfW = 20f };
            Check(PipeEarthworks.Rect(edge, PeOffset, PeCell, PeRes, out int4 er) && er.x == 0 && er.y == 0, W, "a bed at the map's edge is not clamped");
            float2[] a = PipeEarthworks.Anchors(bed, PePipe.LengthM);
            Check(a.Length == 5 && a.All(q => bed.Nearest(q, out float d).Equals(q) && d == 0f), W, "an anchor off the bed");
        }

        private static void PeWiring()
        {
            const string W = "TB-PE7";
            string Src(string name)
            {
                string f = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", name));
                return f == null ? null : File.ReadAllText(f);
            }
            string earth = Src("TrailSystem.PipeEarth.cs"), park = Src("TrailSystem.Park.cs"), stand = Src("ParkFeatureSystem.cs"), rules = Src("TerrainParkRules.cs");
            string tool = Src("TrailStrokeToolSystem.Park.cs");
            if (new[] { earth, park, stand, rules, tool }.Any(x => x == null))
            {
                Check(false, W, "a source file is missing");
                return;
            }
            // every base heightmap write tells the run catalog (the terrain epoch): ratings and the trail views re-read the ground
            string dir = Path.GetDirectoryName(FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "HeightmapWriter.cs")));
            foreach (string f in Directory.GetFiles(dir, "*.cs"))
            {
                string src = File.ReadAllText(f);
                if (Path.GetFileName(f) == "HeightmapWriter.cs" || Path.GetFileName(f) == "PipeBedWriter.cs" || !System.Text.RegularExpressions.Regex.IsMatch(src, @"\.Write\(\s*map\s*,"))
                    continue;
                // r247: the cat track grade writes through TrackBed (its NoteChanged is the NoteTerrainChanged call, checked in TrackBed.cs)
                string note = src.Contains("bed.Write(map,") ? "bed.NoteChanged(" : "NoteTerrainChanged(";
                Check(src.Contains(note), W, $"{Path.GetFileName(f)} writes the base heightmap without {note.TrimEnd('(')}");
            }
            Check(earth.Contains(".Write(map, preRect, pre, ") && earth.Contains("mismatches > 0"), W, "a failed bed write does not restore the pre-image");
            Check(park.Contains("cand.Paid = spec.Price;") && park.Contains("ParkStep(what, e, snap, spec.Price, 0, \"PARK_PLACED\"") && park.Contains(", earth);"), W,
                "the earth cost reaches m_Paid or the undo's Charged");
            Check(park.Contains("BuyPipeEarth(c, cand, spec.Price, what, r.Source)") && park.Contains("c.PipeMode == PipeMode.Earthworks"), W,
                "the buy does not shape the bed");
            int wait = stand.IndexOf("m_Trails.BedWaits(e.Entity, height)", StringComparison.Ordinal), restand = stand.IndexOf("Restand(e, flags, st,", StringComparison.Ordinal);
            Check(wait > 0 && restand > wait, W, "ParkFeatureSystem stands before the bed is in the CPU heights");
            Check(rules.Contains("bool earth = cand.Kind == KindPipe && pipe == PipeMode.Earthworks && !kept;") &&
                  rules.Contains("Check(s, arc, TrailRules.TrailGroomed, flags, height, ok, -1, it, stations, lines, true)"), W,
                "a kept pipe is not re-checked Natural");
            Check(tool.Contains("ParkEarthHover(c, live, spec);") && tool.Contains("DrawParkEarth(buffer, ref hd, live);"), W, "the tool does not preview the bed");
            // the guards of every terrain write: lift lines, buildings, water, and another run keeps its ground
            Check(earth.Contains("EarthGuards(map, plan.Raster, c.Lines, water, out plan.GuardAt)") && earth.Contains("OtherTrailIn(c.Trail, map, plan.Raster, out plan.GuardAt)") &&
                  earth.Contains("TrailRules.Hits(e.Shape, p, 0f, out _)") && earth.Contains("CoverageRules.Hits(mask, p)"), W, "the bed is not guarded against other trails");
            string locale = File.ReadAllText(FindUp(Path.Combine("mod", "SkiResortMod", "LocaleEN.cs")));
            bool texts = true;
            foreach (ParkRefusal r in Enum.GetValues(typeof(ParkRefusal)))
                if (r != ParkRefusal.None && !locale.Contains("\"SkiResort.Trail.NOTICE_REFUSE_PARK_" + TerrainParkRules.RefusalKey(r) + "\""))
                {
                    texts = false;
                    Check(false, W, $"no notice text for {r}");
                }
            Check(texts, W, "every refusal has its notice text");
        }
    }
}
