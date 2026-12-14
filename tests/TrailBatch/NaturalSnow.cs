// Natural trails show the game's own snow: the ribbon draws nothing over it (NaturalNone) or only the skier chop and the ice (NaturalMarks).
//   TB-NS1 groomed and cat-track plans are the same as before the natural looks (one hash over a set of plans, the Sheet look).
//   TB-NS2 the look of a trail kind; DrawsNothing. TB-NS3 None: nothing on a natural trail with snow, chop and ice. TB-NS4 None with a
//   slide: only the slide's bed (Debris), the same area as in the Sheet look, skirted. TB-NS5 Marks: only chop and ice, at the edge
//   lift, thinning out toward the walls, nothing with no wear and no ice. TB-NS6 the skiers on a natural trail (BareLift): 0, but on
//   a groomed neighbor's ribbon where the trail ends inside it. TB-NL8 an open trail's first build after a load (ProvisionalDepthM).
//   TB-NS7 a groomed trail before its first grooming pass draws nothing (None); after it, the groomed plan of TB-NS1.
// With TB_PREVIEW_DIR set: plan views of one natural trail on vanilla snow, Sheet (before), None and Marks.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>The groomed plan hash before the natural looks (TB-NS1).</summary>
        private const ulong NsGroomedHashBefore = 0x37C43644886322DFUL;

        private static void NaturalSnowTests()
        {
            NsGroomedSame();
            NsLookOf();
            NsNone();
            NsNoneSlide();
            NsMarks();
            NsSkier();
            NsGroomedFirstPass();
            NlFirstBuild();
            NsPreviews();
        }

        /// <summary>FNV-1a over every array of a plan (the grid, the cells, the triangles, the outline).</summary>
        private static ulong PlanHash(RibbonPlan p)
        {
            ulong h = 14695981039346656037UL;
            void Mix(uint v)
            {
                for (int i = 0; i < 4; i++)
                {
                    h ^= (v >> (8 * i)) & 0xFF;
                    h *= 1099511628211UL;
                }
            }
            void F(float v) => Mix(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
            Mix((uint)p.Rows);
            Mix((uint)p.Cols);
            if (p.Xz != null)
                foreach (float2 q in p.Xz) { F(q.x); F(q.y); }
            if (p.Lift != null)
                foreach (float v in p.Lift) F(v);
            if (p.Uv != null)
                foreach (float2 q in p.Uv) { F(q.x); F(q.y); }
            if (p.Cell != null)
                foreach (byte b in p.Cell) Mix(b);
            if (p.Tri != null)
                foreach (int[] t in p.Tri)
                {
                    Mix((uint)t.Length);
                    foreach (int i in t) Mix((uint)i);
                }
            if (p.Segments != null)
                foreach (int i in p.Segments) Mix((uint)i);
            if (p.SagCap != null)
                foreach (float v in p.SagCap) F(v);
            return h;
        }

        /// <summary>Groomed and cat-track ribbons (corduroy, chop, ice, a slide, joins, thin snow, a melt, keep-clear points, a groomed
        /// trail before its first pass) as one hash.</summary>
        private static ulong NsGroomedHash()
        {
            ulong h = 0;
            void Add(RibbonPlan p) => h = h * 31 + PlanHash(p);
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            Add(TrailRibbonRules.Lay(s, at => Seg(1f, icy: at > 120f && at < 160f, wear: at / 300f), null, 7u));
            Add(TrailRibbonRules.Lay(SBend(), at => Seg(0.2f + at / 300f, wear: 0.5f), new[] { new float3(10f, 100f, 14f) }, 11u));
            Add(TrailRibbonRules.Lay(DebrisTrail(), _ => Seg(1f), null, 5u, new float2(60f, 120f)));
            Add(TrailRibbonRules.Lay(Widening(), _ => Seg(1f, groomed: false, wear: 0.4f), null, 13u));   // a groomed trail before its first pass
            Add(TrailRibbonRules.Lay(s, _ => Seg(0.6f), null, 17u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 0.6f, 0.4f));
            TrailShape a = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            TrailShape b = TrailRules.Line(new float2(200f, 150f), new float2(20f, 150f), 20f);
            TrailRibbonRules.JoinOf(b, 1, a, out float ext, out _);
            float aTop = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias(29u);
            Add(TrailRibbonRules.Lay(b, _ => Seg(1f), null, 23u, true, default(SlideLook), default(RibbonEnd),
                                     TrailRibbonRules.JoinEnd(b, 1, a, ext, false, true, aTop)));
            Add(TrailRibbonRules.Lay(b, _ => Seg(1f, wear: 0.3f), null, 23u, true, default(SlideLook), default(RibbonEnd),
                                     TrailRibbonRules.JoinEnd(b, 1, a, ext, true, false, aTop)));
            return h;
        }

        // TB-NS1
        private static void NsGroomedSame()
        {
            ulong h = NsGroomedHash();
            Check(h == NsGroomedHashBefore, "TB-NS1", $"groomed and cat-track plans unchanged: hash {h:X16} (before {NsGroomedHashBefore:X16})");
        }

        // TB-NS7
        private static void NsGroomedFirstPass()
        {
            // a groomed trail 300 m x 30 m with snow on every segment: the model before any pass, then after the first night's pass on one segment
            var m = new TrailSnowModel(30) { StepM = 10f, NaturalKnown = true, State = RunSnowState.Open, Features = RunFeatures.Of(RunBase.Piste, true, false, false) };
            for (int i = 0; i < m.Count; i++)
            {
                m.Natural[i] = 1f;
                m.AtM[i] = i * 10f;
            }
            byte before = TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, false, TrailRibbonRules.GroomedOnce(m));
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan none = TrailRibbonRules.Lay(s, at => TrailRibbonRules.SegmentAt(m, at), null, 7u, true, default(SlideLook), default(RibbonEnd),
                                                   default(RibbonEnd), natural: before);
            int tris = 0;
            for (int k = 0; k < TrailRibbonRules.Surfaces; k++)
                tris += NsTriangles(none, k);
            m.GroomFrame[4] = 12345;
            byte after = TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, false, TrailRibbonRules.GroomedOnce(m));
            bool unchanged = NsGroomedHash() == NsGroomedHashBefore;   // the groomed plans the Sheet look lays (TB-NS1)
            Check(before == TrailRibbonRules.NaturalNone && TrailRibbonRules.DrawsNothing(before, false) && tris == 0 && none.OutlineSegments == 0 &&
                  after == TrailRibbonRules.NaturalSheet && unchanged &&
                  !TrailRibbonRules.GroomedOnce(null) && TrailRibbonRules.NaturalLookOf(TrailRules.TrailCatTrack, false, false) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural, false, true) == TrailRibbonRules.NaturalNone, "TB-NS7",
                  $"a groomed trail before its first pass draws nothing ({tris} triangle(s), look {before}); after one pass the Sheet look " +
                  $"(look {after}) and the groomed plans are unchanged (hash {(unchanged ? "same" : "CHANGED")}); a cat track keeps its sheet");
        }

        // TB-NS2
        private static void NsLookOf()
        {
            Check(TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural, false) == TrailRibbonRules.NaturalNone &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural, true) == TrailRibbonRules.NaturalMarks &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, false) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, true) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailCatTrack, true) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalNone, false) && !TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalNone, true) &&
                  !TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalMarks, false) && !TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalSheet, false),
                  "TB-NS2", "natural trails: None (Marks with the developer switch); groomed trails and cat tracks: Sheet; only None with no slide draws nothing");
        }

        /// <summary>A natural trail 300 m x 30 m with deep snow, chop (wear 0.6) and an icy stretch at 120-160 m.</summary>
        private static RibbonPlan NsNatural(byte natural, float wear = 0.6f, bool ice = true, uint seed = 7u) =>
            TrailRibbonRules.Lay(TrailRules.Line(float2.zero, new float2(0f, 300f), 30f),
                                 at => Seg(1f, groomed: false, icy: ice && at > 120f && at < 160f, wear: wear), null, seed, true, default(SlideLook),
                                 default(RibbonEnd), default(RibbonEnd), natural: natural);

        /// <summary>The drawn share of the box [lo, hi] in plan (top triangles rastered at 4 px a meter).</summary>
        private static float NsShare(RibbonPlan p, float2 lo, float2 hi)
        {
            const float px = 4f;
            int w = (int)math.round((hi.x - lo.x) * px), h = (int)math.round((hi.y - lo.y) * px);
            var hit = new bool[w * h];
            RasterTop(p, lo, px, w, h, 0, (s, a, b, c, bary, x, y) => hit[(h - 1 - y) * w + x] = true);
            int n = 0;
            foreach (bool b in hit)
                n += b ? 1 : 0;
            return (float)n / hit.Length;
        }

        private static int NsTriangles(RibbonPlan p, int surface) => p.Tri != null ? p.Tri[surface].Length / 3 : 0;

        // TB-NS3
        private static void NsNone()
        {
            RibbonPlan sheet = NsNatural(TrailRibbonRules.NaturalSheet), none = NsNatural(TrailRibbonRules.NaturalNone);
            int all = 0;
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                all += NsTriangles(none, s);
            Check(NsTriangles(sheet, TrailRibbonRules.SurfaceNatural) > 0 && all == 0 && none.OutlineSegments == 0, "TB-NS3",
                  $"None draws nothing on a natural trail with snow, chop and ice: {all} triangle(s), {none.OutlineSegments} outline segment(s) " +
                  $"(Sheet: {NsTriangles(sheet, TrailRibbonRules.SurfaceNatural)} natural triangles)");
        }

        // TB-NS4
        private static void NsNoneSlide()
        {
            TrailShape s = DebrisTrail();
            var slide = SlideLook.Of(60f, 120f);
            RibbonPlan sheet = TrailRibbonRules.Lay(s, _ => Seg(1f, groomed: false, wear: 0.5f), null, 5u, true, slide, default(RibbonEnd), default(RibbonEnd));
            RibbonPlan none = TrailRibbonRules.Lay(s, _ => Seg(1f, groomed: false, wear: 0.5f), null, 5u, true, slide, default(RibbonEnd), default(RibbonEnd),
                                                   natural: TrailRibbonRules.NaturalNone);
            float2 lo = new float2(-20f, -10f), hi = new float2(20f, 210f);
            double bedSheet = SurfaceArea(sheet, TrailRibbonRules.SurfaceDebris, lo, hi), bedNone = SurfaceArea(none, TrailRibbonRules.SurfaceDebris, lo, hi);
            int other = NsTriangles(none, TrailRibbonRules.SurfaceNatural) + NsTriangles(none, TrailRibbonRules.SurfaceGroomed) +
                        NsTriangles(none, TrailRibbonRules.SurfacePacked) + NsTriangles(none, TrailRibbonRules.SurfaceIcy);
            Check(other == 0 && bedSheet > 100 && math.abs(bedNone - bedSheet) <= 0.05 * bedSheet && none.OutlineSegments > 0, "TB-NS4",
                  $"None with a slide draws the slide's bed only: {bedNone:F0} m2 (Sheet {bedSheet:F0} m2), {other} other triangle(s), " +
                  $"{none.OutlineSegments} skirted outline segment(s)");
        }

        // TB-NS5
        private static void NsMarks()
        {
            RibbonPlan marks = NsNatural(TrailRibbonRules.NaturalMarks);
            float2 lo = new float2(-20f, 20f), hi = new float2(20f, 280f);
            double packed = SurfaceArea(marks, TrailRibbonRules.SurfacePacked, lo, hi), icy = SurfaceArea(marks, TrailRibbonRules.SurfaceIcy, lo, hi);
            int baseTris = NsTriangles(marks, TrailRibbonRules.SurfaceNatural) + NsTriangles(marks, TrailRibbonRules.SurfaceGroomed) +
                           NsTriangles(marks, TrailRibbonRules.SurfaceDebris);
            double icyIn = SurfaceArea(marks, TrailRibbonRules.SurfaceIcy, new float2(-20f, 125f), new float2(20f, 155f));
            Check(baseTris == 0 && packed > 1000 && icy > 200 && icyIn >= 0.8 * icy, "TB-NS5a",
                  $"Marks draws chop ({packed:F0} m2) and ice ({icy:F0} m2, {icyIn / math.max(1.0, icy):P0} of it in the icy stretch) only: " +
                  $"{baseTris} base or bed triangle(s)");
            // thinning toward the walls (|x| from 12.5 m) against the middle (|x| under 7.5 m)
            double edge = (DrawnArea(marks, new float2(-15f, 20f), new float2(-12.5f, 280f)) + DrawnArea(marks, new float2(12.5f, 20f), new float2(15f, 280f))) /
                          (2.0 * 2.5 * 260.0);
            double mid = DrawnArea(marks, new float2(-7.5f, 20f), new float2(7.5f, 280f)) / (15.0 * 260.0);
            Check(edge < 0.25 * mid && mid > 0.3, "TB-NS5b",
                  $"the marks thin out toward the walls (no trail edge shows): drawn share {edge:P1} within 2.5 m of the walls, {mid:P1} in the middle");
            float most = 0f;
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
            {
                int[] t = marks.Tri[s];
                for (int i = 0; i < t.Length; i++)
                    if (t[i] < marks.SkirtStart)
                        most = math.max(most, marks.Lift[t[i]]);
            }
            Check(most <= TrailRibbonRules.EdgeLiftM + TrailRibbonRules.OverlapBiasM + 1e-4f, "TB-NS5c",
                  $"the marks lie flat at the edge lift: highest drawn vertex {most:F3} m (at most {TrailRibbonRules.EdgeLiftM + TrailRibbonRules.OverlapBiasM:F3})");
            RibbonPlan quiet = NsNatural(TrailRibbonRules.NaturalMarks, 0f, false);
            int any = 0;
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                any += NsTriangles(quiet, s);
            Check(any == 0, "TB-NS5d", $"Marks on a natural trail nobody skied, with no ice: {any} triangle(s) (nothing)");
        }

        // TB-NS6
        private static void NsSkier()
        {
            // A: the natural trail draws nothing, so the skier stands on the terrain everywhere on it
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonFrame f = TrailRibbonRules.FrameOf(300f, 15f, 15f, 7u, default(RibbonEnd), default(RibbonEnd));
            float worst = 0f;
            for (float at = -5f; at <= 305f; at += 1.5f)
                for (float off = -14f; off <= 14f; off += 0.5f)
                    worst = math.max(worst, math.abs(SkierRibbonRules.BareLift(off, at, f)));
            RibbonPlan none = NsNatural(TrailRibbonRules.NaturalNone);
            Check(worst == 0f && none.TopTriangles == 0, "TB-NS6a",
                  $"a skier on a natural trail (None: no mesh) stands on the terrain: lift at most {worst:F3} m over the whole trail");
            // a natural trail whose end lies inside a groomed neighbor's corridor: on the neighbor's ribbon there, 0 before it
            TrailShape nb = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            TrailShape jb = TrailRules.Line(new float2(200f, 150f), new float2(10f, 150f), 20f);
            TrailRibbonRules.JoinOf(jb, 1, nb, out float ext, out _);
            float nTop = TrailRibbonRules.TopLift(Seg(1f), 29u);
            RibbonEnd yield = TrailRibbonRules.JoinEnd(jb, 1, nb, ext, true, false, nTop);
            yield.NeighborNowM = nTop;
            RibbonFrame fj = TrailRibbonRules.FrameOf(190f, 10f, 10f, 23u, default(RibbonEnd), yield);
            // jb runs toward -x: arc 200 - x; the neighbor's drawn wall (the mean inset in) at x = 14.25, arc 185.75; the end at x = 10, 4.25 m inside
            float before = SkierRibbonRules.BareLift(0f, 150f, fj), inside = SkierRibbonRules.BareLift(0f, 190f, fj);
            float wall = SkierRibbonRules.BareLift(0f, 185.25f, fj);
            Check(before == 0f && math.abs(inside - nTop) < 1e-4f && wall == 0f, "TB-NS6b",
                  $"its end inside a groomed neighbor: on the neighbor's ribbon {inside:F3} m (top {nTop:F3}), 0 outside its drawn wall ({wall:F3}) " +
                  $"and up the trail ({before:F3})");
            // B: the marks lie at most the edge lift high; a skier on the terrain sinks at most that into a chop patch
            float markTop = TrailRibbonRules.EdgeLiftM + TrailRibbonRules.OverlapBias(7u);
            Console.WriteLine($"INFO  TB-NS6 Marks: a skier on the terrain sinks at most {markTop:F3} m into a chop or ice patch (no lift on natural trails)");
        }

        // TB-NL8
        private static void NlFirstBuild()
        {
            // a groomed trail and a natural trail open in a save: the natural snow is not saved, so before the first read the model holds 0 m
            foreach (byte kind in new[] { TrailRules.TrailNatural, TrailRules.TrailGroomed })
            {
                TrailSnowModel t = SnowLine(400f, 30f, kind, 0, 1000f, 100f);
                var saved = new SkiTrailSnow[t.Count];
                for (int i = 0; i < saved.Length; i++)
                    saved[i] = SkiTrailSnow.New(0);
                TrailSnowRules.Seed(t, saved, TrailSnowRules.PackFor(t.Features, 0f, 3.3f, out _), out _);
                t.State = RunSnowState.Open;
                TrailSnowRules.LoadMeasure(t, true);
                TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
                float2 lo = new float2(-8f, 20f), hi = new float2(8f, 380f);
                bool groomedDefault = kind != TrailRules.TrailNatural;
                float FirstShare(TrailSnowModel m)
                {
                    RibbonSegment[] segs = TrailRibbonRules.SegmentTable(m);
                    RibbonPlan p = TrailRibbonRules.Lay(s, at => TrailRibbonRules.SegmentAt(segs, m.StepM, at, groomedDefault), null, 3u);
                    return p.Rows > 1 ? NsShare(p, lo, hi) : 0f;
                }
                float before = FirstShare(t);
                float provisional = TrailRibbonRules.SegmentOf(t, t.Count / 2).DepthM;
                int lookBefore = TrailSnowRules.LookKey(t);
                // the first pass with a read: 2.0 m as fallen
                uint frame = 1;
                TrailSnowEnv e = SnowEnv(-5f, 500f, true, false, frame);
                e.Seasons = e.OpenSeason = e.GunSeason = true;
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                e.Frame = frame;
                e.SnapshotKnown = true;
                e.SnapshotFrame = frame;
                TrailSnowRules.Step(t, e, Fill(t.Count, 2.0f), null);
                float settled = FirstShare(t);
                bool keyMoved = TrailSnowRules.LookKey(t) != lookBefore;
                Check(t.NaturalKnown && before >= 0.97f && settled >= 0.97f && provisional >= RunSnowRules.TrailOpenBarM(t.Features) - 1e-4f && keyMoved,
                      "TB-NL8a", $"an open {(groomedDefault ? "groomed" : "natural")} trail after a load draws {before:0.000} of its middle (Sheet) before the " +
                      $"first read (depth {provisional:0.00} m, the open bar) and {settled:0.000} after it (>= 0.97 both); the read moves the look key ({keyMoved})");
            }
            // a closed one draws nothing until it is read: no provisional snow
            TrailSnowModel c = SnowLine(400f, 30f, TrailRules.TrailNatural, 0, 1000f, 100f);
            var none = new SkiTrailSnow[c.Count];
            for (int i = 0; i < none.Length; i++)
                none[i] = SkiTrailSnow.New(0);
            TrailSnowRules.Seed(c, none, TrailSnowRules.PackFor(c.Features, 0f, 3.3f, out _), out _);
            c.State = RunSnowState.Closed;
            TrailSnowRules.LoadMeasure(c, true);
            float closedDepth = TrailRibbonRules.SegmentOf(c, c.Count / 2).DepthM;
            Check(closedDepth == 0f, "TB-NL8b", $"a closed natural trail before its first read: depth {closedDepth:0.00} m (0, no provisional snow)");
        }

        private static void NsPreviews()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            float2 from = new float2(-25f, 60f), to = new float2(25f, 240f);
            NsPlanPng(Path.Combine(dir, "r202-natural-sheet-before.png"), NsNatural(TrailRibbonRules.NaturalSheet), from, to);
            NsPlanPng(Path.Combine(dir, "r202-natural-a-none.png"), NsNatural(TrailRibbonRules.NaturalNone), from, to);
            NsPlanPng(Path.Combine(dir, "r202-natural-b-marks.png"), NsNatural(TrailRibbonRules.NaturalMarks), from, to);
            NsPlanPng(Path.Combine(dir, "r202-natural-b-marks-light.png"), NsNatural(TrailRibbonRules.NaturalMarks, 0.25f, false), from, to);
            Console.WriteLine("INFO  TB-NS previews written: a natural trail (wear 0.6, ice at 120-160 m) on vanilla snow: Sheet (before), A None, " +
                              "B Marks; B Marks at wear 0.25, no ice");
        }

        /// <summary>Plan view in category colors: the game's snow gray-blue, the Natural sheet pale green-white (with its wall line), chop
        /// gray, ice blue-gray, a bed tan; the trail's walls as thin dark lines.</summary>
        private static void NsPlanPng(string path, RibbonPlan p, float2 lo, float2 hi)
        {
            const float pxPerM = 3f;
            const int pad = 4;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    float wx = lo.x + (x - pad + 0.5f) / pxPerM;
                    bool wall = math.abs(math.abs(wx) - 15f) < 0.2f;
                    img[o] = (byte)(wall ? 90 : 196); img[o + 1] = (byte)(wall ? 96 : 204); img[o + 2] = (byte)(wall ? 110 : 216); img[o + 3] = 255;
                }
            byte[][] cols = { new byte[] { 246, 248, 252 }, new byte[] { 150, 156, 168 }, new byte[] { 96, 124, 168 }, new byte[] { 176, 150, 120 },
                              new byte[] { 226, 240, 220 } };
            RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                int o = (y * w + x) * 4;
                img[o] = cols[s][0]; img[o + 1] = cols[s][1]; img[o + 2] = cols[s][2];
            });
            PngTopDown(path, img, w, h);
        }
    }
}
