// T2c host parity (PLAN-1.1 T2c, PLAN-1.1-CRITIQUE finding 1): the same resort as 1.0.x run polygons and as fitted trails must give the
// same consumer outputs within the T0 tolerance. Cases TB-P1..TB-P3:
//   TB-P1  RunSourceRules (the seam's pure half): the ring of a trail, its area and centroid, the ring facts (the catalog's RingMetrics
//          arithmetic), the point tests, the shadow rule, the trail kind round trip of every 1.0.x run kind.
//   TB-P2  the parity corpus: the 1.0.5 Corwen baseline (11 runs of a saved city), the four field test 5 regions of realized planner
//          runs, the hand-drawn captures and the synthetic shape families (tests/TrailSpikes, T0). Each region is one resort. Each run
//          is fitted with T0's TrailFit (S1Fit.Measure: the T5 routing). Corridor and network runs become trails (one per stored
//          spine, oriented top to bottom: T5's rule), a bowl stays an area on both sides (T4), a lost run leaves both sides (T5
//          refunds it). Both sides are rated by the same rater on the same terrain (SkiRunRater on the outline ring: the catalog's
//          path for an area and, T2c call 1, for a trail), scored by SkiResortScore.Compute with the served rule (LiftServedRule
//          AssignLinked, one lift ending at each polygon's top), and compared: the score, the run value, the ski-day capacity, the
//          census (area by kind), the name traits and forms, the glade cover and the served runs.
//   TB-P3  the steepest-window band (T2a's TrailRules.Profile) against the area rater, as evidence for T2c call 1 (report only).
// Measured numbers print as INFO lines; every tolerance is a named constant with its reason.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;
using Score = SkiResortMod.Systems.SkiResortScore;

namespace TrailBatch
{
    internal static partial class Program
    {
        // ---- tolerances (each is the T0 corridor limit carried through the consumer that reads the number)

        /// <summary>Census and capacity: the summed plan area of a kind may move by the T0 corridor area limit (S1Fit.CorridorAreaTol:
        /// a fit within 10 % area error per run passes T5, so a sum of such runs is within 10 % too).</summary>
        private const double AreaSumTol = S1Fit.CorridorAreaTol;

        /// <summary>Ski-day capacity (Result.RunsCapacity: skiers per ha x ha, capped area): linear in area per band, so the same 10 %,
        /// plus the band changes TB-P2 allows (BandChangeTol) at their skiers-per-ha step.</summary>
        private const double CapacityTol = 0.15;

        /// <summary>The score before the 200 clamp (Result.S) and the run value: the size factor is 1 + 0.3 ln(area / 20,000 m2), so a 10 %
        /// area error moves a run's value by under 3 %; a network splits one run into several (one trail per spine, PLAN-1.1 T5), each
        /// with its own size factor, which is the larger share of the drift. Any resort beyond this is a finding for G-B.</summary>
        private const double ScoreTol = 0.15;

        /// <summary>Share of converted runs whose rated band may change: the rater reads the steepest connected pitch of the outline, and
        /// the fitted outline differs from the drawn one at the edges by up to the T0 Hausdorff limit (max(20 m, 1 x width)).</summary>
        private const double BandChangeTol = 0.10;
        /// <summary>A converted run has a center line that its area had not, and P over 30 m along it: many cat tracks on a slope rate a band
        /// easier (32 of 313). None gets harder; the limit leaves room for one.</summary>
        private const double BandHarderTol = 0.005, BandEasierTol = 0.15;

        /// <summary>Share of the polygon's ground (a tree inside the run, the glade trait) that a trail of the run must cover: 1 - the T0
        /// XOR limit (S1Fit.CorridorXorTol = 25 %), summed per resort.</summary>
        private const double GladeCoverMin = 1.0 - S1Fit.CorridorXorTol;

        /// <summary>Share of converted runs that may lose the lift service: none on purpose. A trail's top is the fitted spine's top end,
        /// trimmed and re-extended by T0 (0.75 x width), well within the 150 m serve radius.</summary>
        private const double ServedLossTol = 0.0;

        /// <summary>The rating lattice of the default map (tests/SlopeBatch Terrain: 14,336 m over 4,096 texels).</summary>
        private const float ParityTexel = 14336f / 4096f;
        private static readonly double2 ParityOrigin = new double2(-7166.25, -7166.25);

        private struct FnSampler : IHeightSampler
        {
            public Func<double2, double> F;
            public float Sample(float3 w) => (float)F(new double2(w.x, w.z));
        }

        /// <summary>One run of either side: what the consumers read off the catalog row.</summary>
        private sealed class ParityRun
        {
            public string Id;
            public RunFeatures Features;
            public float2[] Ring;
            public float[] RingY;
            public bool Rated;
            public float Grade;     // the rater's steepest pitch (SlopeResult.RatingGrade)
            public byte Band;
            public double AreaM2;
            public float TopM, BottomM;
            public float3 TopNode;
            public bool Trail;
            public int Source;      // index of the polygon it came from
            public bool Main;       // the first stored spine of a converted run (its name and form carrier)
            public sbyte WindowBand = -1;   // trails: TrailRules.Profile's steepest-window band
        }

        private sealed class ParityResort
        {
            public string Name;
            public List<RunShape> Shapes = new List<RunShape>();
        }

        // ------------------------------------------------------------------ TB-P1 the seam's pure rules

        private static void RunSourcePure()
        {
            // a straight trail 200 m long, 40 m wide, along +z
            var s = new TrailShape(21);
            for (int i = 0; i < 21; i++)
            {
                s.Pos[i] = new float2(100f, 50f + 10f * i);
                s.Width[i] = 40f;
            }
            float2[] ring = RunSourceRules.TrailRing(s);
            Check(ring != null && ring.Length == 42, "TB-P1a", "ring of n points has 2n points");
            double area = RunSourceRules.RingArea(ring);
            Check(math.abs(area - 8000.0) < 1.0 && math.abs(area - TrailRules.AreaM2(s)) < 1.0, "TB-P1b", $"ring area {area:F1} == width x length 8000");
            float2 c = RunSourceRules.Centroid(ring);
            Check(math.distance(c, new float2(100f, 150f)) < 0.01f, "TB-P1c", $"centroid {c} == (100, 150)");
            Check(RunSourceRules.Inside(ring, new float2(110f, 100f)) && !RunSourceRules.Inside(ring, new float2(130f, 100f)), "TB-P1d", "inside / outside");
            Check(RunSourceRules.DistanceToRing(ring, new float2(110f, 100f)) == 0f &&
                  math.abs(RunSourceRules.DistanceToRing(ring, new float2(130f, 100f)) - 10f) < 1e-3f, "TB-P1e", "distance 0 inside, 10 m outside");
            // left of the skiing direction (+z): -x
            Check(ring[0].x < 100f && ring[41].x > 100f, "TB-P1f", "left wall first (left of the skiing direction), right wall back");
            // a hairpin: the miter cap holds the wall within MiterCap half widths
            var h = new TrailShape(3);
            h.Pos[0] = new float2(0f, 0f); h.Pos[1] = new float2(0f, 100f); h.Pos[2] = new float2(1f, 0f);
            h.Width[0] = h.Width[1] = h.Width[2] = 20f;
            float2[] hr = RunSourceRules.TrailRing(h);
            Check(math.distance(hr[1], h.Pos[1]) <= RunSourceRules.MiterCap * 10f + 1e-3f, "TB-P1g", "hairpin corner capped at MiterCap half widths");
            Check(RunSourceRules.TrailRing(new TrailShape(1)) == null && RunSourceRules.TrailRing(null) == null, "TB-P1h", "under 2 points: no ring");

            // the lift-served test point: a trail 30 m wide on a side slope of 45 degrees starts at the lift top (y 340), and its uphill wall is 15 m higher
            var side = TrailRules.Line(new float2(0f, 0f), new float2(0f, 200f), 30f);
            float2[] sr = RunSourceRules.TrailRing(side);
            var sy = new float[sr.Length];
            for (int k = 0; k < sr.Length; k++)
                sy[k] = 345f - 0.5f * sr[k].y + sr[k].x;
            RunSourceRules.RingFacts(sr, sy, out float _, out float _, out float _, out float _, out ulong _, out ulong _, out float3 bank);
            float3 startTop = RunSourceRules.EndTop(sr, sy);
            Check(math.distance(startTop, new float3(0f, 345f, 0f)) < 0.01f && bank.y > 359f, "TB-P1i", $"the trail's top is its start {startTop}, not the uphill wall {bank}");
            var chords = new List<LiftServedRule.Chord> { new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 300f) } };
            var lift = new LiftServedRule.Lift { Id = new EntityRef(1, 1), Complete = true, Power = LiftPower.Powered, TopY = 338f, ChordCount = 1, TopXZ = float2.zero };
            Check(LiftServedRule.Reaches(startTop, in lift, chords, out float _) && !LiftServedRule.Reaches(bank, in lift, chords, out float _), "TB-P1j",
                "the lift it starts at serves it; the uphill wall alone would not be reached");
            System.Array.Reverse(side.Pos);
            float2[] ur = RunSourceRules.TrailRing(side);
            var uy = new float[ur.Length];
            for (int k = 0; k < ur.Length; k++)
                uy[k] = 345f - 0.5f * ur[k].y + ur[k].x;
            Check(math.distance(RunSourceRules.EndTop(ur, uy), startTop) < 0.01f, "TB-P1k", "drawn uphill: the same top");
            Check(float.IsNaN(RunSourceRules.EndTop(null, null).y), "TB-P1l", "no ring, no top");

            // ring facts == the catalog's RingMetrics arithmetic (LengthRect over the closed ring, height span, top node = first highest)
            var ys = new float[ring.Length];
            for (int k = 0; k < ring.Length; k++)
                ys[k] = 1500f - 0.3f * (ring[k].y - 50f);
            RunSourceRules.RingFacts(ring, ys, out float len, out float drop, out float top, out float bottom, out ulong key, out ulong yKey, out float3 topNode);
            double per = 0.0;
            for (int k = 0; k < ring.Length; k++)
                per += math.distance(ring[k], ring[(k + 1) % ring.Length]);
            double lr = (per + Math.Sqrt(Math.Max(0.0, per * per - 16.0 * area))) / 4.0;
            Check(math.abs(len - lr) < 0.05 && math.abs(len - 200f) < 0.05f, "TB-P1i", $"length {len:F2} == LengthRect {lr:F2} == 200");
            Check(math.abs(drop - 60f) < 1e-3f && math.abs(top - 1500f) < 1e-3f && math.abs(bottom - 1440f) < 1e-3f, "TB-P1j", $"drop {drop} top {top} bottom {bottom}");
            Check(topNode.Equals(new float3(ring[0].x, 1500f, ring[0].y)), "TB-P1k", "top node = the first highest ring point");
            SkiRunRatingRules.Keys(Nodes(ring, ys), ring.Length, out ulong k2, out ulong y2);
            Check(key == k2 && yKey == y2, "TB-P1l", "rating keys == SkiRunRatingRules.Keys over the same nodes (the catalog's rerate test)");

            Check(!RunSourceRules.Shadowed(false, false) && RunSourceRules.Shadowed(true, false) && RunSourceRules.Shadowed(false, true),
                "TB-P1m", "an area is shadowed when converted (SkiConverted) or the source of a live trail");
            for (int kind = 0; kind <= (int)RunKind.CatTrack; kind++)
            {
                ToTrail(RunFeatures.FromKind(kind), out byte tk, out int flags);
                Check(RunSourceRules.KindOf(tk, flags) == kind && TrailRules.FeaturesOf(tk, flags).Equals(RunFeatures.FromKind(kind)), "TB-P1n",
                    $"run kind {(RunKind)kind} -> trail ({tk}, {flags}) -> kind {RunSourceRules.KindOf(tk, flags)}");
            }
            Check(RunSourceRules.KindOf(TrailRules.TrailUnknown, 0) == -1, "TB-P1o", "unknown trail kind -> -1");
        }

        private static float3[] Nodes(float2[] ring, float[] ys)
        {
            var n = new float3[ring.Length];
            for (int k = 0; k < n.Length; k++)
                n[k] = new float3(ring[k].x, ys[k], ring[k].y);
            return n;
        }

        /// <summary>T5's carry-over of kind and features: the trail kind of the base and grooming, the snowmaking and lights flags.</summary>
        private static void ToTrail(RunFeatures f, out byte kind, out int flags)
        {
            kind = f.IsCatTrack ? TrailRules.TrailCatTrack : f.Groomed ? TrailRules.TrailGroomed : TrailRules.TrailNatural;
            flags = (f.Snowmaking ? TrailRules.FlagSnowmaking : 0) | (f.Lights ? TrailRules.FlagLights : 0);
        }

        // ------------------------------------------------------------------ TB-P2 / TB-P3 the parity corpus

        private static void ParityCorpus()
        {
            string root = FindRepoRoot();
            if (root == null)
            {
                Check(false, "TB-P2", "repo root not found (run from the ModularSkiResort root)");
                return;
            }
            string data = Path.Combine(root, "tests", "TrailSpikes", "data");
            var resorts = new List<ParityResort>();
            var corwen = new ParityResort { Name = "corwen-1.0.5" };
            corwen.Shapes.AddRange(Corpus.Realized(Path.Combine(data, "corwen-1.0.5.rings"), "corwen-1.0.5"));
            resorts.Add(corwen);
            foreach (IGrouping<string, RunShape> g in Corpus.Realized(Path.Combine(data, "realized-ft5.rings")).GroupBy(s => s.Id.Split('#')[0]))
            {
                var r = new ParityResort { Name = g.Key };
                r.Shapes.AddRange(g);
                resorts.Add(r);
            }
            var cap = new ParityResort { Name = "captures" };
            cap.Shapes.AddRange(Corpus.Captures(Path.Combine(root, "tests", "SlopeBatch", "captures")));
            resorts.Add(cap);
            var syn = new ParityResort { Name = "synthetic" };
            syn.Shapes.AddRange(Corpus.Synthetic());
            resorts.Add(syn);
            Check(corwen.Shapes.Count == 11, "TB-P2a", $"Corwen 1.0.5 has 11 runs (read {corwen.Shapes.Count})");
            Check(resorts.Count >= 6, "TB-P2a", $"corpus resorts {resorts.Count}");

            int varietyFlips = 0, convTotal = 0, bandSame = 0, bandHarder = 0, windowSame = 0, windowRated = 0, nameSame = 0, formSame = 0, servedLost = 0, servedPoly = 0;
            Console.WriteLine("INFO  TB-P2 parity per resort: runs (corridor / network / bowl / lost), trails; score S, run value, capacity; area by kind; glade cover; served");
            foreach (ParityResort r in resorts)
            {
                var poly = new List<ParityRun>();
                var trail = new List<ParityRun>();
                int corridor = 0, network = 0, bowl = 0, lost = 0, pisteBandChanges = 0;
                int mayLose = 0, mayGain = 0;   // variety bits: the bands that a changed run or branch had, and has now
                double coverIn = 0.0, coverKept = 0.0;
                for (int i = 0; i < r.Shapes.Count; i++)
                {
                    RunShape s = r.Shapes[i];
                    if (!Enum.TryParse(s.Kind, out RunKind rk))
                        rk = RunKind.Groomed;
                    RunFeatures f = RunFeatures.FromKind((int)rk);
                    FitRow fit = S1Fit.Measure(s, new TrailFitOptions());
                    if (fit.Class == "lost")
                    {
                        lost++;
                        continue;   // T5 refunds a lost run: it leaves both sides
                    }
                    ParityRun p = RateRun(s.Id, f, s.Ring, s.Height, false, poly.Count);
                    poly.Add(p);
                    if (fit.Class == "bowl")
                    {
                        bowl++;
                        trail.Add(p);   // T4: a bowl stays an area-like run, the same on both sides
                        continue;
                    }
                    if (fit.Class == "network") network++; else corridor++;
                    convTotal++;
                    var rings = new List<float2[]>();
                    bool first = true;
                    foreach (Spine sp in fit.Fit.Stored)
                    {
                        TrailShape ts = ToShape(sp, s.Height);
                        if (ts == null)
                            continue;
                        float2[] ring = RunSourceRules.TrailRing(ts);
                        ParityRun t = RateRun(s.Id, f, ring, s.Height, true, p.Source, TrailRules.SpineOf(ts.Pos));
                        t.Main = first;
                        t.AreaM2 = TrailRules.AreaM2(ts);   // the catalog's trail row area (TrailRules, not the ring's)
                        TrailProfile prof = TrailRules.Profile(ts, q => (float)s.Height(new double2(q.x, q.y)));
                        t.WindowBand = (sbyte)prof.Band;
                        trail.Add(t);
                        rings.Add(ring);
                        if (t.Rated && p.Rated && t.Band != p.Band && p.Features.IsPiste)
                        {
                            mayLose |= Score.VarietyBitOf(p.Band);
                            mayGain |= Score.VarietyBitOf(t.Band);   // a branch is a trail of its own: it can bring a band that the one run did not have
                        }
                        if (first)
                        {
                            if (t.Rated && p.Rated)
                            {
                                if (t.Band == p.Band) bandSame++;
                                else if (p.Features.IsPiste) pisteBandChanges++;
                                if (t.Band > p.Band) bandHarder++;
                                if (t.Band != p.Band) Console.WriteLine($"INFO  TB-P2 band change {r.Name} {s.Id} ({s.Kind}, {fit.Class}): {(SlopeBand)p.Band} {p.Grade:P1} -> {(SlopeBand)t.Band} {t.Grade:P1}, area err {fit.AreaErr:+0.0%;-0.0%}, haus {fit.Haus:F0} m");
                                windowRated++;
                                if ((byte)prof.Band == p.Band) windowSame++;
                            }
                        }
                        else if (t.Rated && p.Rated && t.Band != p.Band && p.Features.IsPiste)
                        {
                            Console.WriteLine($"INFO  TB-P2 branch band {r.Name} {s.Id}: the run {(SlopeBand)p.Band} {p.Grade:P1}, its branch {(SlopeBand)t.Band} {t.Grade:P1}, {prof.LengthM:F0} m");
                        }
                        first = false;
                    }
                    Cover(s.Ring, rings, ref coverIn, ref coverKept);
                }

                Score.Result rp = ScoreOf(poly, poly, out List<bool> servedP);
                Score.Result rt = ScoreOf(trail, poly, out List<bool> servedT);
                // names: the traits and the form of each converted run's main trail against its polygon
                AreaRange(poly, out float lo, out float hi);
                AreaRange(trail, out float tlo, out float thi);
                foreach (ParityRun t in trail)
                {
                    if (!t.Trail || !t.Main)
                        continue;
                    ParityRun p = poly[t.Source];
                    byte trP = SkiRunNameRules.RunTraits(p.Features.IsCatTrack, p.Rated ? p.Band : -1, false);
                    byte trT = SkiRunNameRules.RunTraits(t.Features.IsCatTrack, t.Rated ? t.Band : -1, false);
                    if (trP == trT) nameSame++;
                    if (SkiRunNameRules.FormOf(p.BottomM, p.TopM, lo, hi) == SkiRunNameRules.FormOf(t.BottomM, t.TopM, tlo, thi)) formSame++;
                }
                // served: every polygon is served by its own lift; count the converted runs whose trails all lost it
                var lostRuns = new HashSet<int>();
                for (int k = 0; k < trail.Count; k++)
                    if (trail[k].Trail && !servedT[k])
                        lostRuns.Add(trail[k].Source);
                for (int k = 0; k < poly.Count; k++)
                    if (servedP[k] && lostRuns.Contains(k))
                    {
                        bool anyServed = false;
                        for (int j = 0; j < trail.Count; j++)
                            anyServed |= trail[j].Trail && trail[j].Source == k && servedT[j];
                        if (!anyServed) servedLost++;
                    }
                servedPoly += servedP.Count(x => x);
                int unservedTrails = 0;
                for (int k = 0; k < trail.Count; k++)
                    if (trail[k].Trail && !servedT[k]) unservedTrails++;

                double sTol = Rel(rt.S, rp.S), vTol = Rel(rt.RunsValue, rp.RunsValue), cTol = Rel(rt.RunsCapacity, rp.RunsCapacity);
                Console.WriteLine($"INFO  TB-P2 {r.Name}: runs {r.Shapes.Count} ({corridor} / {network} / {bowl} / {lost}), trails {trail.Count(x => x.Trail)}; " +
                                  $"S {rp.S:F1} -> {rt.S:F1} ({sTol:+0.0%;-0.0%}), A {rp.Attraction} -> {rt.Attraction}, value {rp.RunsValue:F2} -> {rt.RunsValue:F2} ({vTol:+0.0%;-0.0%}), " +
                                  $"capacity {rp.RunsCapacity:F0} -> {rt.RunsCapacity:F0} ({cTol:+0.0%;-0.0%}); variety {rp.VarietyBands} -> {rt.VarietyBands}; " +
                                  $"glade cover {Share(coverKept, coverIn):P1}; unserved trails {unservedTrails}");
                // The variety multiplier (1.15 for green + blue + black counted) is a step: one piste whose band changes can flip it. The
                // continuous part of the score (S without it) must hold; a flip must be explained by a piste band change of the same resort.
                double sx = Rel(rt.S / rt.VarietyMultiplier, rp.S / rp.VarietyMultiplier);
                Check(Math.Abs(sx) <= ScoreTol, "TB-P2b " + r.Name, $"score S without variety {rp.S / rp.VarietyMultiplier:F2} -> {rt.S / rt.VarietyMultiplier:F2} ({sx:P1}) beyond {ScoreTol:P0}");
                if (rt.VarietyBands != rp.VarietyBands)
                {
                    varietyFlips++;
                    Console.WriteLine($"INFO  TB-P2 FINDING {r.Name}: variety bands {rp.VarietyBands} -> {rt.VarietyBands} after {pisteBandChanges} piste band change(s): " +
                                      $"S {sTol:+0.0%;-0.0%}, attraction {rp.Attraction} -> {rt.Attraction} (G-B: the economy check of T5)");
                }
                Check(Math.Abs(vTol) <= ScoreTol, "TB-P2c " + r.Name, $"run value {rp.RunsValue:F2} -> {rt.RunsValue:F2} ({vTol:P1}) beyond {ScoreTol:P0}");
                Check(Math.Abs(cTol) <= CapacityTol, "TB-P2d " + r.Name, $"ski-day capacity {rp.RunsCapacity:F0} -> {rt.RunsCapacity:F0} ({cTol:P1}) beyond {CapacityTol:P0}");
                int gained = rt.VarietyBands & ~rp.VarietyBands, dropped = rp.VarietyBands & ~rt.VarietyBands;
                Check((gained & ~mayGain) == 0 && (dropped & ~mayLose) == 0, "TB-P2e " + r.Name,
                    $"variety bands {rp.VarietyBands} -> {rt.VarietyBands}: no run or branch changed to a gained band ({gained & ~mayGain}) or from a lost band ({dropped & ~mayLose})");
                Check(coverIn <= 0.0 || coverKept / coverIn >= GladeCoverMin, "TB-P2f " + r.Name, $"glade cover {Share(coverKept, coverIn):P1} under {GladeCoverMin:P0}");
                for (int kind = 0; kind <= (int)RunKind.CatTrack; kind++)
                {
                    double ap = poly.Where(x => (int)x.Features.SnowKind == kind).Sum(x => x.AreaM2);
                    double at = trail.Where(x => (int)x.Features.SnowKind == kind).Sum(x => x.AreaM2);
                    if (ap <= 0.0 && at <= 0.0)
                        continue;
                    double e = Rel(at, ap);
                    Console.WriteLine($"INFO  TB-P2 {r.Name} census {(RunKind)kind}: runs {poly.Count(x => (int)x.Features.SnowKind == kind)} -> " +
                                      $"{trail.Count(x => (int)x.Features.SnowKind == kind)}, area {ap:F0} -> {at:F0} m2 ({e:+0.0%;-0.0%})");
                    Check(Math.Abs(e) <= AreaSumTol, "TB-P2g " + r.Name, $"census area of {(RunKind)kind} {ap:F0} -> {at:F0} ({e:P1}) beyond {AreaSumTol:P0}");
                }
            }
            double bandShare = convTotal > 0 ? 1.0 - (double)bandSame / convTotal : 0.0;
            Console.WriteLine($"INFO  TB-P2 bands: {bandSame} / {convTotal} converted runs keep the area rater's band on the main trail ({bandShare:P1} changed); " +
                              $"name traits same {nameSame} / {convTotal}, forms same {formSame} / {convTotal}; served lost {servedLost} / {servedPoly}; " +
                              $"variety flips {varietyFlips} / {resorts.Count} resorts");
            Console.WriteLine($"INFO  TB-P3 steepest-window band (TrailRules.Profile) == area rater band on {windowSame} / {windowRated} converted runs " +
                              $"({Share(windowSame, windowRated):P1}): the reason the catalog rates trails with the area rater (T2c call 1)");
            double harder = convTotal > 0 ? (double)bandHarder / convTotal : 0.0;
            Check(harder <= BandHarderTol && bandShare - harder <= BandEasierTol, "TB-P2h",
                  $"of the converted runs {harder:P1} rate harder (at most {BandHarderTol:P1}), {bandShare - harder:P1} easier (at most {BandEasierTol:P0})");
            Check(convTotal - nameSame <= Math.Ceiling(BandChangeTol * convTotal), "TB-P2i", $"name traits differ on {convTotal - nameSame} of {convTotal}");
            Check(servedLost <= ServedLossTol * Math.Max(1, servedPoly), "TB-P2j", $"{servedLost} converted run(s) lose the lift service");
        }

        /// <summary>A stored spine as a trail shape, oriented top to bottom on the terrain (T5's rule). Null for under 2 points.</summary>
        private static TrailShape ToShape(Spine sp, Func<double2, double> h)
        {
            int n = sp.P.Count;
            if (n < 2)
                return null;
            bool reverse = h(sp.P[0]) < h(sp.P[n - 1]);
            var ts = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                int j = reverse ? n - 1 - i : i;
                ts.Pos[i] = (float2)sp.P[j];
                ts.Width[i] = (float)sp.W[j];
            }
            return ts;
        }

        /// <summary>What the catalog row of a run holds: the area rater on the ring and the center line, if it has one (the run's terrain), the ring facts, the plan area.</summary>
        private static ParityRun RateRun(string id, RunFeatures f, float2[] ring, Func<double2, double> h, bool trail, int source, SpineLine spine = null)
        {
            var ys = new float[ring.Length];
            for (int k = 0; k < ring.Length; k++)
                ys[k] = (float)h(new double2(ring[k].x, ring[k].y));
            var run = new ParityRun { Id = id, Features = f, Ring = ring, RingY = ys, Trail = trail, Source = source, AreaM2 = RunSourceRules.RingArea(ring) };
            RunSourceRules.RingFacts(ring, ys, out float _, out float _, out float top, out float bottom, out ulong _, out ulong _, out float3 topNode);
            run.TopM = top;
            run.BottomM = bottom;
            run.TopNode = trail ? RunSourceRules.EndTop(ring, ys) : topNode;
            var sampler = new FnSampler { F = h };
            var res = new SlopeResult();
            RateStatus st = SkiRunRater.Rate(Nodes(ring, ys), ring.Length, ParityOrigin, ref sampler, ParityTexel, 0, new SlopeGrid(), null, res,
                out int _, out float _, out float _);
            if (st == RateStatus.Rated)
                SkiSlopeClassifier.AddSpine(res, spine, p => (float)h(new double2(p.x, p.y)));
            if (st == RateStatus.Rated && (int)res.Band >= 0 && (int)res.Band <= Score.BandDoubleBlack)
            {
                run.Rated = true;
                run.Band = (byte)res.Band;
                run.Grade = res.RatingGrade;
                run.TopM = res.MaxHeight;
                run.BottomM = res.MinHeight;
            }
            return run;
        }

        /// <summary>The attractiveness system's score of one area over these runs: one lift ends at each polygon's top node (complete,
        /// powered), the served rule with downhill links (LiftServedRule.AssignLinked, as SkiResortAttractivenessSystem), every run open.</summary>
        private static Score.Result ScoreOf(List<ParityRun> runs, List<ParityRun> liftTops, out List<bool> served)
        {
            var lifts = new List<LiftServedRule.Lift>();
            var chords = new List<LiftServedRule.Chord>();
            for (int i = 0; i < liftTops.Count; i++)
            {
                float3 t = liftTops[i].TopNode;
                chords.Add(new LiftServedRule.Chord { A = t.xz, B = t.xz });
                lifts.Add(new LiftServedRule.Lift
                {
                    Id = new EntityRef(i + 1, 1), Complete = true, Power = LiftPower.Powered, TopY = t.y, FirstChord = i, ChordCount = 1, TopXZ = t.xz,
                });
            }
            var tops = new List<float3>();
            var outlines = new List<float2[]>();
            var heights = new List<float[]>();
            var areas = new List<int>();
            var tracks = new List<bool>();
            foreach (ParityRun r in runs)
            {
                tops.Add(r.TopNode);
                outlines.Add(r.Ring);
                heights.Add(r.RingY);
                areas.Add(0);
                tracks.Add(r.Features.IsCatTrack);
            }
            var links = new LiftServedRule.RunLinks();
            links.Build(outlines, heights, areas);
            var servingLift = new List<int>();
            var servingDistance = new List<float>();
            var servedCount = new List<int>();
            var servedRoot = new List<int>();
            var servedVia = new List<int>();
            LiftServedRule.AssignLinked(tops, links, lifts, chords, servingLift, servingDistance, servedCount, servedRoot, servedVia, tracks);
            served = new List<bool>();
            var inputs = new List<Score.RunInput>();
            for (int i = 0; i < runs.Count; i++)
            {
                ParityRun r = runs[i];
                bool s = servedRoot[i] >= 0;
                served.Add(s);
                inputs.Add(new Score.RunInput
                {
                    Kind = r.Features.ScoreKind, State = r.Rated ? Score.BandState.Rated : Score.BandState.Unrateable, Band = r.Band,
                    AreaM2 = r.AreaM2, Served = s, OpenFactor = 1.0, TopM = r.TopM, BottomM = r.BottomM,
                });
            }
            var area = new Score.AreaInput
            {
                ActiveLodges = 1, Efficiency = 1.0, Settings = new Score.ScoreSettings { K = 4, BackcountryPercent = 40, SnowGating = true },
            };
            return Score.Compute(area, inputs, new List<Score.LiftInput>(), new List<Score.RunPart>());
        }

        /// <summary>The glade trait's ground: lattice points (4 m) inside the polygon, and how many of them lie inside a trail of the run.</summary>
        private static void Cover(float2[] polygon, List<float2[]> rings, ref double inside, ref double kept)
        {
            float2 lo = polygon[0], hi = polygon[0];
            foreach (float2 p in polygon)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            const float step = 4f;
            for (float x = lo.x + step * 0.5f; x < hi.x; x += step)
                for (float z = lo.y + step * 0.5f; z < hi.y; z += step)
                {
                    var q = new float2(x, z);
                    if (!RunSourceRules.Inside(polygon, q))
                        continue;
                    inside++;
                    foreach (float2[] ring in rings)
                        if (RunSourceRules.Inside(ring, q))
                        {
                            kept++;
                            break;
                        }
                }
        }

        private static void AreaRange(List<ParityRun> runs, out float lo, out float hi)
        {
            lo = float.PositiveInfinity;
            hi = float.NegativeInfinity;
            foreach (ParityRun r in runs)
            {
                lo = math.min(lo, r.BottomM);
                hi = math.max(hi, r.TopM);
            }
        }

        private static double Rel(double now, double before) => before != 0.0 ? (now - before) / before : now == 0.0 ? 0.0 : double.PositiveInfinity;

        private static double Share(double a, double b) => b > 0.0 ? a / b : 1.0;

        private static string FindRepoRoot()
        {
            string d = Directory.GetCurrentDirectory();
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d, "tests", "TrailSpikes")) && Directory.Exists(Path.Combine(d, "mod")))
                    return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }
    }
}
