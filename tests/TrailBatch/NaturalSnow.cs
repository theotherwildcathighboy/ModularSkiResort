// Natural trails show the game's own snow: the ribbon draws nothing over it (NaturalNone).
//   TB-NS1 groomed and cat-track plans are the same as before the natural looks (one hash over a set of plans, the Sheet look).
//   TB-NS2 the look of a trail kind; DrawsNothing. TB-NS3 None: nothing on a natural trail with snow, chop and ice. TB-NS4 None with a
//   slide: only the slide's bed (Debris), the same area as in the Sheet look, skirted. TB-NS6 the skiers on a natural trail (BareLift):
//   0, but on a groomed neighbor's ribbon where the trail ends inside it. TB-NL8 an open trail's first build after a load (ProvisionalDepthM).
//   TB-NS10, TB-NS11 made snow on a trail never groomed draws once the game's snow is gone; edits and passes carry it.
//   TB-NS7 a groomed trail before its first grooming pass draws nothing (None); after it, the groomed plan of TB-NS1.
// With TB_PREVIEW_DIR set: plan views of one natural trail on vanilla snow, Sheet and None.

using System;
using System.Linq;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>The groomed plan hash before the natural looks (TB-NS1). One of its plans holds debris: a change to the slide's
        /// outline (AvalancheLookRules: the deposit's lobes) moves it.</summary>
        private const ulong NsGroomedHashBefore = 0x213C9C61C0AF493EUL;

        private static void NaturalSnowTests()
        {
            NsGroomedSame();
            NsLookOf();
            NsNone();
            NsNoneSlide();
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
            byte before = TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, TrailRibbonRules.GroomedOnce(m));
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan none = TrailRibbonRules.Lay(s, at => TrailRibbonRules.SegmentAt(m, at), null, 7u, true, default(SlideLook), default(RibbonEnd),
                                                   default(RibbonEnd), natural: before);
            int tris = 0;
            for (int k = 0; k < TrailRibbonRules.Surfaces; k++)
                tris += NsTriangles(none, k);
            m.GroomFrame[4] = 12345;
            byte after = TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, TrailRibbonRules.GroomedOnce(m));
            bool unchanged = NsGroomedHash() == NsGroomedHashBefore;   // the groomed plans the Sheet look lays (TB-NS1)
            Check(before == TrailRibbonRules.NaturalNone && TrailRibbonRules.DrawsNothing(before, false) && tris == 0 && none.OutlineSegments == 0 &&
                  after == TrailRibbonRules.NaturalSheet && unchanged &&
                  !TrailRibbonRules.GroomedOnce(null) && TrailRibbonRules.NaturalLookOf(TrailRules.TrailCatTrack, false) == TrailRibbonRules.NaturalNone &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailCatTrack, true) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural, true) == TrailRibbonRules.NaturalNone, "TB-NS7",
                  $"a groomed trail before its first pass draws nothing ({tris} triangle(s), look {before}); after one pass the Sheet look " +
                  $"(look {after}) and the groomed plans are unchanged (hash {(unchanged ? "same" : "CHANGED")}); a cat track follows the same rule");
            NsCatTrackStamp();
            NsMadeShows();
        }

        // TB-NS10: a pump house and no grooming shed. In a thaw the game's snow goes and the made pack stays: the trail draws it.
        private static void NsMadeShows()
        {
            var m = new TrailSnowModel(30) { StepM = 10f, State = RunSnowState.Open, Features = RunFeatures.Of(RunBase.Piste, true, false, false) };
            bool At(float natural, float made)
            {
                for (int i = 0; i < m.Count; i++)
                    m.Natural[i] = natural;
                m.Made[3] = made;
                int look = TrailSnowRules.LookKey(m), draw = TrailRibbonRules.DrawKey(m);
                bool was = m.MadeShows;
                m.MadeShows = TrailSnowRules.MadeShowsNext(m);
                keys &= m.MadeShows == was || (TrailSnowRules.LookKey(m) != look && TrailRibbonRules.DrawKey(m) != draw);
                return TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed, TrailRibbonRules.OwnSnow(m)) == TrailRibbonRules.NaturalSheet;
            }
            keys = true;
            bool loading = At(0f, 1.3f);     // open, no natural read since the load: drawn
            m.State = RunSnowState.Closed;
            bool loadingClosed = At(0f, 1.3f);
            m.State = RunSnowState.Open;
            m.NaturalKnown = true;
            bool winter = At(1f, 1.3f), thaw = At(0f, 1.3f), dusting = At(0.15f, 1.3f), fresh = At(0.3f, 1.3f), dustingAgain = At(0.15f, 1.3f);
            bool summer = At(0f, 0f), thinMade = At(0f, 0.05f);
            bool natural = At(0f, 1.3f) && TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural, true) == TrailRibbonRules.NaturalNone;
            // an edit takes the look along: a piece of the trail, laid anew while the game is paused
            m.LengthM = 300f;
            At(0.15f, 1.3f);
            m.MadeShows = true;
            var saved = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, saved, null);
            TrailSnowModel piece = TrailSnowRules.Rebuild(new[] { new TrailSnowPart { Snow = saved, LengthM = 300f, Live = m } }, 0f, 150f,
                TrailRules.Line(float2.zero, new float2(0f, 150f), 30f), TrailRules.DefaultStepCm, TrailRules.TrailGroomed, TrailRules.FlagOpen, null, 0f,
                RunSnowRules.DefaultSnowmakingMarginC, out _);
            // a pass of the snow model sets it and moves the look version
            TrailSnowModel step = SnowLine(300f, 30f, TrailRules.TrailGroomed, 0, 1000f, 30f);
            TrailSnowRules.Step(step, SnowEnv(5f, 970f, true, false, 100000u), Fill(step.Count, 1f), null);
            for (int i = 0; i < step.Count; i++)
                step.Made[i] = 1.3f;
            bool before = step.MadeShows;
            int version = step.LookVersion;
            for (int k = 1; k <= 4; k++)   // an hour: 1.3 m is gone after about three
                TrailSnowRules.Step(step, SnowEnv(5f, 970f, true, false, 100000u + (uint)k * 512u), Fill(step.Count, 0f), null);
            bool passes = !before && step.MadeShows && step.LookVersion != version && piece.MadeShows;
            // a load draws the made snow until the first read; 15 cm of natural snow in that read end it (the 25 cm hold is for a known look)
            TrailSnowModel load = SnowLine(300f, 30f, TrailRules.TrailGroomed, TrailRules.FlagOpen, 1000f, 30f);
            for (int i = 0; i < load.Count; i++)
                load.Made[i] = 1.3f;
            load.State = RunSnowState.Open;
            load.MadeShows = TrailSnowRules.MadeShowsNext(load);
            bool guessed = load.MadeShows;
            TrailSnowRules.Step(load, SnowEnv(-5f, 970f, true, false, 100000u), Fill(load.Count, 0.15f), null);
            Check(guessed && load.NaturalKnown && !load.MadeShows, "TB-NS11", $"after a load: drawn {guessed}, after the first read of 15 cm {load.MadeShows}");
            TrailSnowRules.ClearSnow(m, 100u);
            Check(passes, "TB-NS11", $"a split piece keeps the look ({piece.MadeShows}); a thaw pass turns it on ({before} -> {step.MadeShows}) and moves the look version");
            Check(loading && !loadingClosed && !winter && thaw && dusting && !fresh && !dustingAgain && !summer && !thinMade && natural && !m.MadeShows && keys, "TB-NS10",
                  $"never groomed, 1.3 m made: drawn while loading, open {loading}, closed {loadingClosed}, in 1 m natural {winter}, natural gone {thaw}, then 0.15 m {dusting}, " +
                  $"0.3 m {fresh}, 0.15 m again {dustingAgain}; no made snow {summer}, 5 cm made {thinMade}; both look keys move with it {keys}");
        }

        private static bool keys;

        // TB-NS9: a cat track gets its first grooming stamp with no shed and no groomer limits, so it never stays plain for good
        private static void NsCatTrackStamp()
        {
            TrailSnowModel m = SnowLine(300f, 8f, TrailRules.TrailCatTrack, 0, 1000f, 30f);
            TrailSnowRules.Step(m, SnowEnv(-5f, 970f, false, true, 100000u), Fill(m.Count, 0.5f), null);
            Check(TrailRibbonRules.GroomedOnce(m) && m.GroomFrame.All(g => g != 0), "TB-NS9",
                  "one night pass with snow stamps every segment of a cat track (plan nightly, GroomLimited off)");
        }

        // TB-NS2
        private static void NsLookOf()
        {
            Check(TrailRibbonRules.NaturalLookOf(TrailRules.TrailNatural) == TrailRibbonRules.NaturalNone &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailGroomed) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.NaturalLookOf(TrailRules.TrailCatTrack) == TrailRibbonRules.NaturalSheet &&
                  TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalNone, false) && !TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalNone, true) &&
                  !TrailRibbonRules.DrawsNothing(TrailRibbonRules.NaturalSheet, false),
                  "TB-NS2", "natural trails: None; groomed trails and cat tracks: Sheet; only None with no slide draws nothing");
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
            Console.WriteLine("INFO  TB-NS previews written: a natural trail (wear 0.6, ice at 120-160 m) on vanilla snow: Sheet and None");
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
