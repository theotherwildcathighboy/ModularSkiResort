// The rules of the old-run conversion. A 1.0.x save holds painted area runs. 1.1 converts each
// one into spine trails at the first load, after the player sees a preview and a backup save is written. Nothing here touches an entity:
// TrailConvertSystem reads the old runs into OldRun values, asks Plan for each, and applies the plans. Linked into tests/MigrationBatch.
//   * Classes:
//       corridor = one spine whose ribbon matches the old polygon: |area error| <= 10 %, XOR <= 25 %, Hausdorff <= max(20 m, 1 x mean width);
//       network  = the same test passed with branches (depth <= 2): one trail per spine, all with m_Source = the old area;
//       wide     = fails both, a GROOMED piste of at least 2,500 m2: one corridor down the fall line as wide as
//                  the outline (WideShape, at most the tool's 400 m), groomed, snowmaking and lights kept. Class Corridor, Detail
//                  WideGroomed;
//       bowl     = fails both, an ungroomed (natural) piste of at least 2,500 m2, or a groomed one whose wide shape is refused: a bowl
//                  (natural) from the polygon's cells;
//       lost     = fails and under 2,500 m2, a cat track that fails, or a bowl the bowl rules refuse. Refunded in full at "Keep trails".
//     The aspect (route^2 / area) is reported only: a short wide run that matches the ribbon test is still a corridor.
//   * What carries over: kind and features (snowmaking, lights; a bowl is natural, so a gun or night run that becomes a bowl loses them,
//     the preview says so; that needs a groomed run whose wide shape the trail rules refuse), the paid amount (split by trail area over a
//     network, SkiRunBinding.m_PaidAmount and SkiTrail.m_Paid both hold the share, nothing is charged again), the binding flags (paid
//     steps, restored), the name, the rules stamp, the rated band (pinned in m_Rating with FlagBandPinned until the first geometry edit),
//     the snow,
//     the glade trees (re-tagged to the trail that holds them). A converted cat track keeps the graded ground: a trail never writes terrain (check-trail-terrain).
//   * Widths are clamped to the trail tool's range (6-400 m) before the match test, so the test judges what the player gets.
//   * Points: the fit's Douglas-Peucker points, each gap split to at most TrailRules.PointStepM (the drawn trails' spacing, which the
//     ribbon drape and the snow segments assume). Control nodes at both ends and about every ControlEveryM.
//   * Direction: the main spine runs downhill (first point above the last). A branch that climbs from its junction is reversed, so it
//     ends at the junction (a feeder arm of a Y); a branch that falls from it stays a fork.
// Pure: System, System.Collections.Generic, Unity.Mathematics.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One 1.0.x area run as the conversion reads it.</summary>
    public sealed class OldRun
    {
        public int Id;
        /// <summary>The outline in plan (x, z), any winding.</summary>
        public float2[] Ring;
        /// <summary>RunKind of the prefab (0-4): for the log only. The rules read Features.</summary>
        public int Kind;
        /// <summary>RunFeatures.FromKind of the prefab and the cat track's gun and light switches: what the conversion reads.</summary>
        public RunFeatures Features;
        public bool HasBinding;
        public byte BindingFlags;
        public int PaidAmount;
        /// <summary>The catalog's rated band (1-4), or 0 when it had none.</summary>
        public byte Band;
        /// <summary>A cat track's made pack (SkiTrackPack.m_DepthMm), or -1 when the run has none.</summary>
        public int PackDepthMm = -1;
        public bool PackOpen;
        /// <summary>The run's guns-and-hydrants and light-mast spacing (m; SkiRunPropSettings, else the kind's default; 0 = off).
        /// Every trail of the plan carries it (ConvertTrail.GunSpacingM / LightSpacingM).</summary>
        public int GunSpacingM, LightSpacingM;
    }

    /// <summary>One trail of a plan.</summary>
    public sealed class ConvertTrail
    {
        public TrailShape Shape;
        public byte Kind;
        public int Flags;
        public byte Rating;
        public int Paid;
        public float AreaM2;
        public int Parent = -1;
        /// <summary>A bowl's coverage (Kind = TrailBowl); its spine comes from the bowl rules at apply.</summary>
        public CoverageMask Mask;
        /// <summary>The old run's spacing this trail carries (SkiTrail.WithPropSpacing; 0 = the trail kind's default). Without it an old run's
        /// guns at 80 m or 40 m and lights at 40 m would come back at the trail defaults (50 m, 90 m) after the conversion.</summary>
        public int GunSpacingM, LightSpacingM;
    }

    /// <summary>What becomes of one old run.</summary>
    public sealed class ConvertPlan
    {
        public int Id;
        public ConvertClass Class;
        /// <summary>Lost: why (a LocaleEN key part: FIT, SMALL, CAT_TRACK, BOWL). Null otherwise.</summary>
        public string Why;
        /// <summary>The fit's failure name, or the bowl rules' refusal key, for the log.</summary>
        public string Detail;
        public ConvertMatch Match;
        public double Aspect;
        public int BranchesRejected;
        public readonly List<ConvertTrail> Trails = new List<ConvertTrail>();
        /// <summary>Lost: the money "Keep trails" pays back (the old run's paid amount).</summary>
        public int Refund;
        /// <summary>A gun or night run that became a bowl: snowmaking or lights do not carry.</summary>
        public bool FeaturesDropped;
        public float OldAreaM2;
    }

    public static class TrailConvertRules
    {
        public const double CorridorAreaTol = 0.10;
        public const double XorTol = 0.25;
        public const double HausAbsM = 20.0;
        public const double HausPerWidth = 1.0;
        public const float BowlMinM2 = 2500f;
        /// <summary>The aspect that called a run a corridor without a fit. Reported, never a gate.</summary>
        public const double AspectHint = 2.5;

        // ---- kinds and flags

        /// <summary>The trail kind of an old run's features (the feature rules, not the kind): a cat track base is a cat track
        /// trail; a groomed piste (groomed, snowmaking and night runs) a groomed trail; an ungroomed piste a natural trail; unknown features
        /// (a kind outside the enum) none.</summary>
        public static byte TrailKindOf(RunFeatures f)
        {
            if (!f.Known)
                return TrailRules.TrailUnknown;
            if (f.Base == RunBase.CatTrack)
                return TrailRules.TrailCatTrack;
            return f.Groomed ? TrailRules.TrailGroomed : TrailRules.TrailNatural;
        }

        /// <summary>A cat track: its made pack seeds the snow and its open state carries.</summary>
        public static bool IsCatTrack(OldRun run) => run != null && run.Features.Known && run.Features.Base == RunBase.CatTrack;

        /// <summary>The trail flags of an old run: its features, two-way for a cat track (the cat track tool's trails are two-way), the band
        /// pin when it had a band.</summary>
        public static int FlagsOf(byte trailKind, RunFeatures f, byte band)
        {
            int flags = 0;
            if (trailKind == TrailRules.TrailGroomed || trailKind == TrailRules.TrailCatTrack)
            {
                if (f.Snowmaking)
                    flags |= TrailRules.FlagSnowmaking;
                if (f.Lights)
                    flags |= TrailRules.FlagLights;
            }
            if (trailKind == TrailRules.TrailCatTrack)
                flags |= TrailRules.FlagTwoWay;
            if (band >= (byte)SlopeBand.Green && band <= (byte)SlopeBand.DoubleBlack)
                flags |= TrailRules.FlagBandPinned;
            return flags;
        }

        /// <summary>The ribbon test of the class rules (file header).</summary>
        public static bool Matches(ConvertMatch m) =>
            !double.IsNaN(m.AreaErr) && Math.Abs(m.AreaErr) <= CorridorAreaTol && m.Xor <= XorTol &&
            m.HausdorffM <= Math.Max(HausAbsM, HausPerWidth * m.MeanWidthM);

        // ---- the plan

        /// <summary>The plan of one old run. <paramref name="heightAt"/> = terrain height at a plan point (null: no direction fix, the
        /// host's flat corpus).</summary>
        public static ConvertPlan Plan(OldRun run, Func<float2, float> heightAt)
        {
            ConvertPlan plan = PlanTrails(run, heightAt);
            CarrySpacing(plan, run);
            return plan;
        }

        /// <summary>Each planned trail carries the old run's spacing where it differs from the trail's own default base
        /// (TrailPropRules.CarriedSpacing; a trail without guns or masts carries 0).</summary>
        public static void CarrySpacing(ConvertPlan plan, OldRun run)
        {
            foreach (ConvertTrail t in plan.Trails)
            {
                RunFeatures f = TrailRules.FeaturesOf(t.Kind, t.Flags);
                t.GunSpacingM = TrailPropRules.CarriedSpacing(run.GunSpacingM, TrailPropRules.GunBaseM(f));
                t.LightSpacingM = TrailPropRules.CarriedMastSpacing(run.LightSpacingM, f);   // the old 90 m default carries 0
            }
        }

        private static ConvertPlan PlanTrails(OldRun run, Func<float2, float> heightAt)
        {
            var plan = new ConvertPlan { Id = run.Id };
            float2[] ring = run.Ring;
            plan.OldAreaM2 = ring != null && ring.Length >= 3 ? (float)ConvertGeo.Area(ring) : 0f;
            byte kind = TrailKindOf(run.Features);
            if (ring == null || ring.Length < 3 || kind == TrailRules.TrailUnknown)
                return Lose(plan, run, "FIT", ring == null || ring.Length < 3 ? "NoOutline" : "UnknownKind");

            ConvertFitResult fit = ConvertFit.Fit(ring);
            plan.Aspect = fit.Aspect;
            plan.BranchesRejected = fit.BranchesRejected;
            plan.Detail = fit.Fail;
            if (fit.Fail == null)
            {
                ClampWidths(fit.Stored);
                plan.Match = ConvertFit.Compare(ring, fit);
                if (Matches(plan.Match) && BuildTrails(plan, fit, run, kind, heightAt))
                {
                    plan.Class = plan.Trails.Count > 1 ? ConvertClass.Network : ConvertClass.Corridor;
                    SplitPaid(plan, run.PaidAmount);
                    return plan;
                }
                plan.Trails.Clear();
                plan.Detail = plan.Detail ?? "NoMatch";
            }
            else
            {
                plan.Match = new ConvertMatch { AreaErr = double.NaN, Xor = double.NaN, HausdorffM = double.NaN };
            }
            if (kind == TrailRules.TrailCatTrack)
                return Lose(plan, run, "CAT_TRACK", plan.Detail);
            if (plan.OldAreaM2 < BowlMinM2)
                return Lose(plan, run, "SMALL", plan.Detail);
            // A wide groomed run is a groomed corridor down its fall line, never an ungroomed bowl: it keeps its
            // grooming, snowmaking, lights and name. Only a genuinely ungroomed (natural) wide area becomes a bowl.
            if (kind == TrailRules.TrailGroomed)
            {
                TrailShape wide = WideShape(ring, heightAt);
                double xor = wide != null ? RibbonXor(wide, ring) : 1.0;
                if (wide != null && TrailRules.Refusal(wide) == null && xor <= WideMaxXor)
                {
                    if (heightAt != null)
                        wide = Orient(wide, heightAt, false);
                    plan.Class = ConvertClass.Corridor;
                    plan.Detail = WideDetail;
                    plan.Trails.Add(new ConvertTrail
                    {
                        Shape = wide,
                        Kind = kind,
                        Flags = FlagsOf(kind, run.Features, run.Band),
                        Rating = PinOf(run.Band),
                        Paid = Math.Max(0, run.PaidAmount),
                        AreaM2 = TrailRules.AreaM2(wide),
                    });
                    return plan;
                }
                // the bowl below (natural, the preview says what drops): a multi-arm outline one slab cannot follow
                plan.Detail = (plan.Detail ?? "NoMatch") + (wide != null && TrailRules.Refusal(wide) == null ? $"+WideXor{xor:F2}" : "+WideRefused");
            }
            CoverageMask mask = MaskOf(ring, CoverageRules.DefaultStepCm);
            string refusal = CoverageRules.Refusal(CoverageRules.Facts(mask));
            if (refusal != null)
                return Lose(plan, run, "BOWL", refusal);
            plan.Class = ConvertClass.Bowl;
            plan.FeaturesDropped = run.Features.Snowmaking || run.Features.Lights;
            plan.Trails.Add(new ConvertTrail
            {
                Kind = TrailRules.TrailBowl,
                Flags = FlagsOf(TrailRules.TrailBowl, run.Features, run.Band),
                Rating = PinOf(run.Band),
                Paid = Math.Max(0, run.PaidAmount),
                AreaM2 = CoverageRules.AreaM2(mask),
                Mask = mask,
            });
            return plan;
        }

        // ---- the wide groomed corridor

        /// <summary>ConvertPlan.Detail of a wide groomed run planned as one wide corridor (the log and the --table read it).</summary>
        public const string WideDetail = "WideGroomed";

        /// <summary>Slices across the wide corridor's axis, about this far apart (the drawn trails' point spacing).</summary>
        public const float WideStationM = TrailRules.PointStepM;

        /// <summary>A wide corridor whose ribbon differs from the old outline by more than this share of its area (RibbonXor) is not the
        /// run: a multi-arm outline (a Y or U the network fit refused) that one slab cannot follow. It stays a bowl. Between the ribbon
        /// test's 25 % and the 64 % of the worst hand-drawn capture (three arms).</summary>
        public const double WideMaxXor = 0.40;

        /// <summary>Under this mean grade the terrain gives no fall line: the axis is the outline's long axis instead.</summary>
        public const float WideMinGrade = 0.02f;

        /// <summary>One wide spine over a whole outline. The axis is the fall line (a plane fitted to the terrain inside the outline;
        /// the outline's principal axis when the terrain is flat or unknown). The outline is sliced across the axis every WideStationM:
        /// at each slice the spine point is the middle of the outermost crossings, smoothed along the spine (WideSmoothPasses), and the
        /// width reaches the farther crossing from it, clamped to the trail tool's range (so a run wider than MaxWidthM keeps its middle
        /// 400 m). The end slices sit a hair inside the outline's ends (the ribbon ends square there). Null for an
        /// outline shorter than two stations.</summary>
        public static TrailShape WideShape(float2[] ring, Func<float2, float> heightAt)
        {
            if (ring == null || ring.Length < 3)
                return null;
            // the fall line, never the long axis on a slope: a slab across the slope is a traverse, not the run (a 300 x 220 m blob on a
            // slope matches its long axis better, 4 % XOR against 11 %, and would ski flat)
            return WideShapeAlong(ring, WideAxis(ring, heightAt));
        }

        /// <summary>WideShape along one axis (unit length).</summary>
        public static TrailShape WideShapeAlong(float2[] ring, float2 axis)
        {
            var across = new float2(-axis.y, axis.x);
            float tMin = float.MaxValue, tMax = float.MinValue;
            foreach (float2 p in ring)
            {
                float t = math.dot(p, axis);
                tMin = math.min(tMin, t);
                tMax = math.max(tMax, t);
            }
            float span = tMax - tMin;
            int n = (int)math.floor(span / WideStationM);
            if (n < 2)
                return null;
            // n + 1 slices from end to end, the end slices a hair inside (a slice through a vertex has no width)
            float inset = math.min(0.5f, 0.01f * span);
            float step = (span - 2f * inset) / n;
            var ts = new List<float>(n + 1);
            var los = new List<float>(n + 1);
            var his = new List<float>(n + 1);
            for (int k = 0; k <= n; k++)
            {
                float t = tMin + inset + k * step;
                if (!SliceAcross(ring, axis, across, t, out float lo, out float hi))
                    continue;
                ts.Add(t);
                los.Add(lo);
                his.Add(hi);
            }
            if (ts.Count < 2)
                return null;
            // The middles smoothed (WideSmoothPasses x 1-2-1, ends held): on a wide trail a small turn of the spine swings its edges by
            // half the width times the turn, so a ragged edge must not wiggle the spine. Each width then reaches the slice's farther
            // edge from the smoothed middle, so the slice stays covered.
            int c = ts.Count;
            var mid = new float[c];
            for (int k = 0; k < c; k++)
                mid[k] = 0.5f * (los[k] + his[k]);
            var tmp = new float[c];
            for (int pass = 0; pass < WideSmoothPasses; pass++)
            {
                tmp[0] = mid[0];
                tmp[c - 1] = mid[c - 1];
                for (int k = 1; k < c - 1; k++)
                    tmp[k] = 0.25f * mid[k - 1] + 0.5f * mid[k] + 0.25f * mid[k + 1];
                Array.Copy(tmp, mid, c);
            }
            var spine = new ConvertSpine();
            for (int k = 0; k < c; k++)
            {
                float2 p = ts[k] * axis + mid[k] * across;
                spine.P.Add(new double2(p.x, p.y));
                float w = 2f * math.max(his[k] - mid[k], mid[k] - los[k]);
                spine.W.Add(math.clamp(w, TrailRules.MinWidthM, TrailRules.MaxWidthM));
            }
            return ShapeOf(spine);
        }

        /// <summary>WideShape's smoothing passes over the slice middles (each a 1-2-1 average; 8 passes spread over about 4 stations).</summary>
        public const int WideSmoothPasses = 8;

        /// <summary>The XOR of a trail's ribbon with an outline as a share of the outline's area, sampled on a grid of about 4,000 cells
        /// over the outline's bounds (the ribbon test's yardstick, measured instead of fitted). 1 for no outline or no shape.</summary>
        public static double RibbonXor(TrailShape s, float2[] ring)
        {
            if (s == null || s.Count < 2 || ring == null || ring.Length < 3)
                return 1.0;
            float2 lo = ring[0], hi = ring[0];
            foreach (float2 p in ring)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            float maxHalf = 0f;
            for (int i = 0; i < s.Count; i++)
                maxHalf = math.max(maxHalf, 0.5f * s.Width[i]);
            float2 slo = s.Pos[0], shi = s.Pos[0];
            for (int i = 0; i < s.Count; i++)
            {
                slo = math.min(slo, s.Pos[i]);
                shi = math.max(shi, s.Pos[i]);
            }
            lo = math.min(lo, slo - maxHalf);
            hi = math.max(hi, shi + maxHalf);
            float2 size = hi - lo;
            float step = math.max(1f, math.sqrt(size.x * size.y / 4000f));
            int inside = 0, miss = 0, spill = 0;
            for (float x = lo.x + 0.5f * step; x < hi.x; x += step)
                for (float z = lo.y + 0.5f * step; z < hi.y; z += step)
                {
                    var q = new float2(x, z);
                    bool inOld = ConvertGeo.Inside(q, ring);
                    bool onTrail = OnRibbon(s, q);
                    if (inOld)
                    {
                        inside++;
                        if (!onTrail)
                            miss++;
                    }
                    else if (onTrail)
                        spill++;
                }
            return inside > 0 ? (double)(miss + spill) / inside : 1.0;
        }

        /// <summary>On the drawn ribbon: within half the width of the spine and not past either end (the ribbon ends square, as
        /// TrailRules.AreaM2 counts it; TrailRules.Hits is a pick test with round ends, which on a 200 m wide trail adds two half discs).</summary>
        public static bool OnRibbon(TrailShape s, float2 p)
        {
            if (s == null || s.Count < 2 || !TrailRules.Hits(s, p, 0f, out _))
                return false;
            float2 d0 = s.Pos[1] - s.Pos[0], d1 = s.Pos[s.Count - 1] - s.Pos[s.Count - 2];
            return math.dot(p - s.Pos[0], d0) >= 0f && math.dot(p - s.Pos[s.Count - 1], d1) <= 0f;
        }

        /// <summary>The wide corridor's axis (unit length): downhill along the fitted plane's gradient, else the outline's principal axis.</summary>
        public static float2 WideAxis(float2[] ring, Func<float2, float> heightAt)
        {
            float2 lo = ring[0], hi = ring[0];
            foreach (float2 p in ring)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            const int Grid = 16;
            float2 cell = (hi - lo) / Grid;
            // the points: a grid inside the outline (the plane fit and the principal axis read the same points)
            var pts = new List<float2>(Grid * Grid);
            for (int i = 0; i < Grid; i++)
                for (int j = 0; j < Grid; j++)
                {
                    float2 q = lo + new float2((i + 0.5f) * cell.x, (j + 0.5f) * cell.y);
                    if (ConvertGeo.Inside(q, ring))
                        pts.Add(q);
                }
            if (pts.Count < 3)
                foreach (float2 p in ring)
                    pts.Add(p);
            double2 mean = double2.zero;
            foreach (float2 p in pts)
                mean += (double2)p;
            mean /= pts.Count;
            double sxx = 0, sxz = 0, szz = 0;
            foreach (float2 p in pts)
            {
                double2 d = (double2)p - mean;
                sxx += d.x * d.x;
                sxz += d.x * d.y;
                szz += d.y * d.y;
            }
            if (heightAt != null)
            {
                // least squares h = a dx + b dz + c over the centered points
                double sxh = 0, szh = 0, hMean = 0;
                int valid = 0;
                var hs = new float[pts.Count];
                for (int k = 0; k < pts.Count; k++)
                {
                    hs[k] = heightAt(pts[k]);
                    if (math.isfinite(hs[k]))
                    {
                        hMean += hs[k];
                        valid++;
                    }
                }
                if (valid == pts.Count)
                {
                    hMean /= valid;
                    for (int k = 0; k < pts.Count; k++)
                    {
                        double2 d = (double2)pts[k] - mean;
                        sxh += d.x * (hs[k] - hMean);
                        szh += d.y * (hs[k] - hMean);
                    }
                    double det = sxx * szz - sxz * sxz;
                    if (math.abs(det) > 1e-9)
                    {
                        double a = (szz * sxh - sxz * szh) / det, b = (sxx * szh - sxz * sxh) / det;
                        double g = math.sqrt(a * a + b * b);
                        if (g >= WideMinGrade)
                            return new float2((float)(-a / g), (float)(-b / g));
                    }
                }
            }
            // the principal axis of the 2x2 covariance
            double angle = 0.5 * math.atan2(2.0 * sxz, sxx - szz);
            return new float2((float)math.cos(angle), (float)math.sin(angle));
        }

        /// <summary>The outermost crossings of the line {p : dot(p, axis) = t} with the outline, as offsets along <paramref name="across"/>.
        /// False when the line misses it.</summary>
        private static bool SliceAcross(float2[] ring, float2 axis, float2 across, float t, out float lo, out float hi)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float ta = math.dot(ring[i], axis), tb = math.dot(ring[j], axis);
                if ((ta > t) == (tb > t))
                    continue;
                float f = (t - ta) / (tb - ta);
                float s = math.dot(math.lerp(ring[i], ring[j], f), across);
                lo = math.min(lo, s);
                hi = math.max(hi, s);
            }
            return hi > lo;
        }

        /// <summary>The trail or bowl rules refused a planned trail at apply (a flat bowl, bowls that overlap, a shape the terrain made
        /// invalid): the run is lost instead, refunded in full at Keep trails.</summary>
        public static void LoseAtApply(ConvertPlan plan, OldRun run, string refusal)
        {
            string why = plan.Class == ConvertClass.Bowl ? "BOWL" : "FIT";
            plan.Trails.Clear();
            Lose(plan, run, why, refusal);
        }

        private static ConvertPlan Lose(ConvertPlan plan, OldRun run, string why, string detail)
        {
            plan.Class = ConvertClass.Lost;
            plan.Why = why;
            plan.Detail = detail;
            plan.Trails.Clear();
            plan.Refund = Math.Max(0, run.PaidAmount);
            return plan;
        }

        private static byte PinOf(byte band) => band >= (byte)SlopeBand.Green && band <= (byte)SlopeBand.DoubleBlack ? band : (byte)0;

        private static void ClampWidths(List<ConvertSpine> spines)
        {
            foreach (ConvertSpine s in spines)
                for (int i = 0; i < s.W.Count; i++)
                    s.W[i] = Math.Min(Math.Max(s.W[i], TrailRules.MinWidthM), TrailRules.MaxWidthM);
        }

        private static bool BuildTrails(ConvertPlan plan, ConvertFitResult fit, OldRun run, byte kind, Func<float2, float> heightAt)
        {
            int flags = FlagsOf(kind, run.Features, run.Band);
            for (int i = 0; i < fit.Stored.Count; i++)
            {
                ConvertSpine sp = fit.Stored[i];
                TrailShape shape = ShapeOf(sp);
                if (shape == null || TrailRules.Refusal(shape) != null)
                    return false;
                if (heightAt != null)
                    shape = Orient(shape, heightAt, sp.Anchored);
                plan.Trails.Add(new ConvertTrail
                {
                    Shape = shape,
                    Kind = kind,
                    Flags = flags,
                    Rating = PinOf(run.Band),
                    AreaM2 = TrailRules.AreaM2(shape),
                    Parent = sp.Parent,
                });
            }
            return plan.Trails.Count > 0;
        }

        private static void SplitPaid(ConvertPlan plan, int paid)
        {
            var areas = new float[plan.Trails.Count];
            for (int i = 0; i < areas.Length; i++)
                areas[i] = plan.Trails[i].AreaM2;
            int[] shares = TrailEditRules.SplitPaid(paid, areas);
            for (int i = 0; i < areas.Length; i++)
                plan.Trails[i].Paid = shares[i];
        }

        /// <summary>A stored spine as a trail shape: every gap split to at most PointStepM, widths interpolated, control nodes at both ends
        /// and about every ControlEveryM. Null when it has under 2 points or more than MaxPoints.</summary>
        public static TrailShape ShapeOf(ConvertSpine s)
        {
            if (s == null || s.P.Count < 2)
                return null;
            var pos = new List<float2>();
            var wid = new List<float>();
            var isVertex = new List<bool>();
            for (int i = 0; i + 1 < s.P.Count; i++)
            {
                double2 a = s.P[i], b = s.P[i + 1];
                int k = Math.Max(1, (int)Math.Ceiling(math.distance(a, b) / TrailRules.PointStepM - 1e-6));
                for (int j = 0; j < k; j++)
                {
                    double f = (double)j / k;
                    pos.Add((float2)math.lerp(a, b, f));
                    wid.Add((float)(s.W[i] + f * (s.W[i + 1] - s.W[i])));
                    isVertex.Add(j == 0);
                }
            }
            pos.Add((float2)s.P[s.P.Count - 1]);
            wid.Add((float)s.W[s.W.Count - 1]);
            isVertex.Add(true);
            int n = pos.Count;
            if (n < 2 || n > TrailRules.MaxPoints)
                return null;
            var shape = new TrailShape(n);
            float[] arc = TrailRules.Arc(pos.ToArray());
            float nextControl = TrailRules.ControlEveryM;
            for (int i = 0; i < n; i++)
            {
                shape.Pos[i] = pos[i];
                shape.Width[i] = math.clamp(wid[i], TrailRules.MinWidthM, TrailRules.MaxWidthM);
                bool control = i == 0 || i == n - 1;
                if (!control && arc[i] >= nextControl && arc[n - 1] - arc[i] >= 0.5f * TrailRules.ControlEveryM)
                {
                    control = true;
                    nextControl = arc[i] + TrailRules.ControlEveryM;
                }
                shape.Flags[i] = control ? TrailRules.PointControl : 0;
            }
            return shape;
        }

        /// <summary>Downhill order. A main spine (not anchored) runs from its higher end. An anchored branch starts at its junction: it is
        /// reversed when its free end is the higher one (a feeder that skis into the junction).</summary>
        public static TrailShape Orient(TrailShape s, Func<float2, float> heightAt, bool anchored)
        {
            if (s == null || s.Count < 2 || heightAt == null)
                return s;
            float h0 = heightAt(s.Pos[0]), h1 = heightAt(s.Pos[s.Count - 1]);
            if (!math.isfinite(h0) || !math.isfinite(h1))
                return s;
            // Both cases reduce to "the last point is higher": a main spine then runs uphill, an anchored branch then climbs away from
            // its junction (a feeder).
            return h1 > h0 ? Reverse(s) : s;
        }

        public static TrailShape Reverse(TrailShape s) => TrailRules.Reversed(s);

        /// <summary>A bowl mask from a polygon: every cell whose center is inside gets the full value. Cells are world-aligned
        /// (CoverageMask.CellOf), so two bowls from neighboring runs share the grid.</summary>
        public static CoverageMask MaskOf(float2[] ring, int stepCm)
        {
            var mask = new CoverageMask(stepCm);
            if (ring == null || ring.Length < 3)
                return mask;
            float2 lo = ring[0], hi = ring[0];
            foreach (float2 p in ring)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            int z0 = mask.CellOf(lo.y), z1 = mask.CellOf(hi.y);
            var xs = new List<float>();
            for (int cz = z0; cz <= z1; cz++)
            {
                float z = mask.CenterOf(0, cz).y;
                xs.Clear();
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                {
                    float ay = ring[i].y, by = ring[j].y;
                    if ((ay > z) != (by > z))
                        xs.Add(ring[i].x + (z - ay) * (ring[j].x - ring[i].x) / (by - ay));
                }
                xs.Sort();
                for (int p = 0; p + 1 < xs.Count; p += 2)
                {
                    int cx0 = mask.CellOf(xs[p]), cx1 = mask.CellOf(xs[p + 1]);
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        float x = mask.CenterOf(cx, cz).x;
                        if (x >= xs[p] && x <= xs[p + 1])
                            mask.Set(cx, cz, 255);
                    }
                }
            }
            return mask;
        }

        // ---- snow

        /// <summary>The seeded snow buffer of a converted trail: one element per TrailSnowRules segment, each with the made pack at its arc
        /// midpoint. <paramref name="depthMmAt"/>: a cat track passes its pack depth everywhere, a piste the grid depth once.</summary>
        public static SkiTrailSnow[] SnowSeed(TrailShape s, int stepCm, Func<float2, int> depthMmAt)
        {
            float len = s != null && s.Count >= 2 ? TrailRules.LengthM(s) : 0f;
            int n = TrailSnowRules.SegmentCount(len, stepCm);
            var o = new SkiTrailSnow[n];
            float[] arc = s != null && s.Count >= 2 ? TrailRules.Arc(s.Pos) : null;
            for (int i = 0; i < n; i++)
            {
                int d = 0;
                if (arc != null && depthMmAt != null)
                    d = Math.Max(0, depthMmAt(TrailRules.PointAt(s.Pos, arc, len * (i + 0.5f) / n)));
                o[i] = SkiTrailSnow.New(d); // SPARE-OK: a fresh seeded segment for a converted trail
            }
            return o;
        }

        // ---- glade trees

        /// <summary>The trail of a plan that takes a tree at <paramref name="p"/>: the first whose ribbon or cells hold it, else the one with
        /// the nearest edge. -1 for a lost plan.</summary>
        public static int RetagIndex(ConvertPlan plan, float2 p)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < plan.Trails.Count; i++)
            {
                ConvertTrail t = plan.Trails[i];
                if (t.Mask != null)
                {
                    if (CoverageRules.Hits(t.Mask, p))
                        return i;
                    continue;
                }
                if (t.Shape == null)
                    continue;
                if (TrailRules.Hits(t.Shape, p, 0f, out float d))
                    return i;
                d -= 0.5f * (t.Shape.Width.Length > 0 ? t.Shape.Width[0] : 0f);   // about the edge distance (widths vary little)
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            if (best < 0 && plan.Trails.Count > 0)
                best = 0;
            return best;
        }

        // ---- load rules

        /// <summary>A 1.1 trail that went through 1.0.x: the binding survived, the trail type did not (the older build drops it). It has
        /// neither Area nor SkiTrail. TrailConvertSystem removes it at load and offers the conversion again.</summary>
        public static bool IsHusk(bool hasBinding, bool hasArea, bool hasTrail, bool deleted, bool temp) =>
            hasBinding && !hasArea && !hasTrail && !deleted && !temp;

        /// <summary>An old run waits for conversion: a live area of a run prefab without SkiConverted, not painted under the trail rules
        /// (SkiRulesLevel.FlagTrailEra on its stamp: an area painted in 1.1 or later is never offered, never frozen).</summary>
        public static bool IsPending(bool isRunArea, bool converted, bool deleted, bool temp, bool trailEra = false) =>
            isRunArea && !converted && !deleted && !temp && !trailEra;

        /// <summary>The snow injection runs on an old run area unless the conversion shadowed it (its trails snow themselves). A frozen run
        /// keeps its snow look while the card waits (<see cref="LookOnly"/>).</summary>
        public static bool InjectsSnow(bool shadowed, bool frozen) => !shadowed;

        /// <summary>A frozen run's injection is its look alone: the made snow on the map, its guns' plumes. It is not measured into an open
        /// state, books no made-snow ledger and bills no upkeep (SkiSnowInjectionSystem.PisteUpkeep reads 0); the score skips it
        /// (IsOutOfService). Without the look, a waiting run on deep natural snow shows only the faint winter decal.</summary>
        public static bool LookOnly(bool shadowed, bool frozen) => !shadowed && frozen;

        /// <summary>A pending old run is frozen (out of service: no score, no upkeep, its snow look only) until the player chooses. A cat track is NOT
        /// frozen: it would leave the lodge supply reach (LodgeSupplyRule.Reach reads only runs in service), so every
        /// lodge off the road that its cat track supplied would go without supply while the card waits. It keeps working as in 1.0.x: no
        /// snow injection either way (RunKindRules.HasSnowInjection), its reduced score weight and its upkeep as before the update.</summary>
        public static bool Freezes(RunFeatures f) => !(f.Known && f.Base == RunBase.CatTrack);

        /// <summary>A trail of an unfinished conversion: its m_Source is one of OUR run areas that is still pending (no SkiConverted). An
        /// apply writes trails and SkiConverted in one frame, so this needs a load that dropped SkiConverted but kept the trail. Such
        /// trails are deleted before the area is converted again, so the area never has two sets. A source that resolves to anything else
        /// (not a run area of ours) is an orphan link, never a reason to delete.</summary>
        public static bool IsStaleTrail(bool sourceSet, bool sourceExists, bool sourceIsOurRunArea, bool sourceConverted) =>
            sourceSet && sourceExists && sourceIsOurRunArea && !sourceConverted;

        /// <summary>A trail whose m_Source is gone, or resolves to something that is not a run area of ours: the link is cleared, the trail
        /// stays (it is the player's now).</summary>
        public static bool IsOrphanSource(bool sourceSet, bool sourceExists, bool sourceIsOurRunArea) =>
            sourceSet && (!sourceExists || !sourceIsOurRunArea);

        /// <summary>How long the hub shows the refusal notice after the last refused bulldozer click (s).</summary>
        public const float RefusalNoticeS = 8f;

        /// <summary>The least time between two hub openings for a refusal (s): a run of clicks opens the hub once.</summary>
        public const float RefusalOpenGapS = 30f;

        /// <summary>The refusal notice shows while the last refusal is less than RefusalNoticeS old (last &lt; 0 = never).</summary>
        public static bool RefusalShown(float now, float lastRefusal) => lastRefusal >= 0f && now - lastRefusal < RefusalNoticeS;

        /// <summary>A refusal opens the hub when the last opening for a refusal is RefusalOpenGapS old or more (last &lt; 0 = never).</summary>
        public static bool RefusalOpensHub(float now, float lastOpen) => lastOpen < 0f || now - lastOpen >= RefusalOpenGapS;

        /// <summary>The guard refuses a tool delete of a converted area: the bulldozer's TempFlags.Delete on an original with SkiConverted.
        /// A replace (the area tool made a new area in its place) is not refused: the new area takes over, the trails are released.</summary>
        public static bool RefusesDelete(bool originalConverted, bool delete, bool replace) => originalConverted && delete && !replace;

        // ---- money and staleness

        /// <summary>Undo conversion's booking for one converted area (positive = to the city). The area comes back with its old paid amount;
        /// its trails' m_Paid is what the player has paid on them since (the share at apply, plus widenings, minus narrowings and deletes
        /// that were refunded). So the city gets back sum - old: a widening comes back, a refund already paid out (a narrower or deleted
        /// trail) is charged back. A lost run had no trail and keeps its old fee: 0. An area whose trails were all deleted books -old.</summary>
        public static int UndoBooking(ConvertClass cls, int oldPaid, int trailPaidSum)
        {
            if (cls == ConvertClass.Lost)
                return 0;
            long d = (long)Math.Max(0, trailPaidSum) - Math.Max(0, oldPaid);
            return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, d));
        }

        /// <summary>Is the cached old run still what the area is now? Outline (exact), kind, features, binding and the band. The snow pack is
        /// not compared (it changes every snow pass; Apply reads it fresh). A mismatch re-plans the run at Apply.</summary>
        public static bool SameInput(OldRun a, OldRun b)
        {
            if (a == null || b == null)
                return false;
            if (a.Kind != b.Kind || !a.Features.Equals(b.Features) || a.HasBinding != b.HasBinding || a.BindingFlags != b.BindingFlags ||
                a.PaidAmount != b.PaidAmount || a.Band != b.Band || a.GunSpacingM != b.GunSpacingM || a.LightSpacingM != b.LightSpacingM)
                return false;
            if (a.Ring == null || b.Ring == null || a.Ring.Length != b.Ring.Length)
                return a.Ring == null && b.Ring == null;
            for (int i = 0; i < a.Ring.Length; i++)
                if (!a.Ring[i].Equals(b.Ring[i]))
                    return false;
            return true;
        }

        /// <summary>The backup save's name: the city name with every character a file name cannot hold replaced by a space, trimmed, at most
        /// 60 characters; "City" when nothing is left.</summary>
        public static string BackupNameOf(string city, string stamp)
        {
            var sb = new System.Text.StringBuilder();
            string c = city ?? "";
            char[] bad = System.IO.Path.GetInvalidFileNameChars();
            foreach (char ch in c)
                sb.Append(Array.IndexOf(bad, ch) >= 0 || char.IsControl(ch) ? ' ' : ch);
            string clean = sb.ToString().Trim().TrimEnd('.');
            while (clean.Contains("  "))
                clean = clean.Replace("  ", " ");
            if (clean.Length > 60)
                clean = clean.Substring(0, 60).TrimEnd();
            if (clean.Length == 0)
                clean = "City";
            return $"{clean} before trails {stamp}";
        }

        // ---- loose ends

        /// <summary>The planned trails' loose ends joined where their corridors touch another trail: a planned trail of another run or a
        /// built one (<paramref name="built"/>), never a trail of the same run or a bowl (TrailEditRules.JoinLooseEnd, the join a stroke end
        /// makes while drawing). An end on a trail of its own run (a branch on its trunk) is held. A cat track only hosts: it stays on the
        /// ground it was graded on. Plans in order, starts before ends; a joined trail's area follows its shape. Returns the ends joined.</summary>
        public static int JoinLooseEnds(IReadOnlyList<ConvertPlan> plans, IReadOnlyList<TrailShape> built)
        {
            int joined = 0;
            int np = plans == null ? 0 : plans.Count;
            var hosts = new List<TrailShape>();
            var own = new List<TrailShape>();
            for (int a = 0; a < np; a++)
            {
                ConvertPlan plan = plans[a];
                if (plan == null || plan.Class == ConvertClass.Lost)
                    continue;
                foreach (ConvertTrail t in plan.Trails)
                {
                    own.Clear();
                    foreach (ConvertTrail o in plan.Trails)
                        if (o != t && o.Kind != TrailRules.TrailBowl && o.Shape != null)
                            own.Add(o.Shape);
                    if (t.Kind == TrailRules.TrailBowl || t.Kind == TrailRules.TrailCatTrack || t.Shape == null || t.Shape.Count < 2)
                        continue;
                    for (int e = 0; e < 2; e++)
                    {
                        if (TrailEditRules.SnapToTrail(e == 0 ? t.Shape.Pos[0] : t.Shape.Pos[t.Shape.Count - 1], own, -1, true).Snapped)
                            continue;
                        hosts.Clear();
                        for (int b = 0; b < np; b++)
                        {
                            if (b == a || plans[b] == null || plans[b].Class == ConvertClass.Lost)
                                continue;
                            foreach (ConvertTrail h in plans[b].Trails)
                                if (h.Kind != TrailRules.TrailBowl && h.Shape != null)
                                    hosts.Add(h.Shape);
                        }
                        if (built != null)
                            hosts.AddRange(built);
                        TrailShape s = TrailEditRules.JoinLooseEnd(t.Shape, e == 0, hosts, -1, out SnapPoint _);
                        if (s == null)
                            continue;
                        t.Shape = s;
                        t.AreaM2 = TrailRules.AreaM2(s);
                        joined++;
                    }
                }
            }
            return joined;
        }

        // ---- totals

        /// <summary>Counts and money of a set of plans: what the preview card shows.</summary>
        public static void Totals(IEnumerable<ConvertPlan> plans, out int corridors, out int networks, out int bowls, out int lost,
            out int trails, out int refund, out int bandsKept, out int featuresDropped)
        {
            corridors = networks = bowls = lost = trails = refund = bandsKept = featuresDropped = 0;
            foreach (ConvertPlan p in plans)
            {
                switch (p.Class)
                {
                    case ConvertClass.Corridor: corridors++; break;
                    case ConvertClass.Network: networks++; break;
                    case ConvertClass.Bowl: bowls++; break;
                    case ConvertClass.Lost: lost++; refund += p.Refund; break;
                }
                trails += p.Trails.Count;
                if (p.Trails.Count > 0 && (p.Trails[0].Flags & TrailRules.FlagBandPinned) != 0)
                    bandsKept++;
                if (p.FeaturesDropped)
                    featuresDropped++;
            }
        }
    }
}
