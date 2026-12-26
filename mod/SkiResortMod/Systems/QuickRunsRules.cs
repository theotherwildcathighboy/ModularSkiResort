// Quick runs: the tool's pure rules (QuickRunsToolSystem). The file holds: region readout against the area cap, preview totals (count, mix
// against the planner's target, the fee, skiers), the money check, the click pick, the warning / refusal locale keys and the knob clamps.
// Pure file: it uses System, Collections and Unity.Mathematics only, plus the pure rules it reads (SkiRunFees, SkiResortScore, the
// planner's geometry). So tests/AutoGenBatch links it and proves every rule headless.
// Engine notes: EngineNotes/QuickRunsToolSystem.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The live size line's state (tooltip color): Open = fewer than 3 corners. TooSmall = under the planner's minimum area. Near
    /// = from NearCapShare of the cap. Over = above the cap (Enter refuses).</summary>
    public enum QuickRegionState : byte { Open, TooSmall, Ok, Near, Over }

    /// <summary>What a click does while the region is on the map (no preview): RegionClick.</summary>
    public enum QuickRegionClick : byte { Ignore, AddCorner, InsertCorner, CloseRegion, DragCorner }

    public struct QuickRegionReadout
    {
        public float AreaM2, VerticalM;
        public QuickRegionState State;
    }

    /// <summary>A print of the obstacles per group, so a build can say what changed since the scan.</summary>
    public struct ObstaclePrint
    {
        /// <summary>Areas = surfaces and unowned map tiles, Runs = our trails, runs and cat tracks.</summary>
        public ulong Areas, Runs, Rail;

        public ulong All => ((Areas ^ (Runs * 1099511628211UL)) * 1099511628211UL ^ Rail) * 1099511628211UL;

        /// <summary>The groups that differ from an earlier print, "" = none.</summary>
        public string Changed(in ObstaclePrint before)
        {
            string s = Areas != before.Areas ? "areas" : string.Empty;
            if (Runs != before.Runs)
                s += (s.Length > 0 ? ", " : string.Empty) + "runs";
            if (Rail != before.Rail)
                s += (s.Length > 0 ? ", " : string.Empty) + "rail";
            return s;
        }
    }

    /// <summary>The preview totals over the enabled candidates. Count / Target are indexed by SlopeBand (0 Flat .. 4 DoubleBlack).</summary>
    public sealed class QuickTotals
    {
        public int Runs, Enabled;
        public readonly int[] Count = new int[5], Target = new int[5];
        public readonly int[] Kinds = new int[5];   // by RunKind
        public long Fee;
        public double SkiersPerDay;
        public float AreaM2;
        public bool Variety;

        public void Clear()
        {
            Runs = Enabled = 0;
            Array.Clear(Count, 0, Count.Length);
            Array.Clear(Target, 0, Target.Length);
            Array.Clear(Kinds, 0, Kinds.Length);
            Fee = 0;
            SkiersPerDay = 0.0;
            AreaM2 = 0f;
            Variety = false;
        }
    }

    /// <summary>The tool's own warnings, next to the planner's AutoPlanWarning.</summary>
    [Flags]
    public enum QuickToolWarning : byte
    {
        None = 0,
        MoneyShort = 1,       // the total fee is more than the city has (Enter refuses)
        Renumber = 2,         // default-named runs exist: the new runs renumber them (SkiRunCatalogSystem ordinals)
        OtherResort = 4,      // the enabled runs bind to more than one Welcome Sign
        NoSign = 8,           // no enabled piste has a Welcome Sign within the tether: they build and wait unbound, as drawn runs do
        // Bit 16 is retired and never reused (the build log keeps the checks state)
        NoSignSome = 32,      // some enabled pistes (not all) have no Welcome Sign within the tether. The hub and tooltip say how many
    }

    public static class QuickRunsRules
    {
        /// <summary>Puts the obstacles in an order of their own (kind, then the ring's print) and prints them. They come in the order of the
        /// game's entity chunks, and that order moves while the game is paused (a component added to a rail edge is enough): the same world
        /// then printed differently, and the first Build click only scanned again. The planner reads the list in this order too.</summary>
        public static ObstaclePrint SortObstacles(List<AutoObstacle> obstacles)
        {
            const ulong Offset = 14695981039346656037UL, Prime = 1099511628211UL;
            var keys = new KeyValuePair<ulong, AutoObstacle>[obstacles.Count];
            for (int i = 0; i < keys.Length; i++)
            {
                ulong h = Offset;
                foreach (float2 p in obstacles[i].Ring)
                {
                    h = (h ^ (uint)math.asint(p.x)) * Prime;
                    h = (h ^ (uint)math.asint(p.y)) * Prime;
                }
                keys[i] = new KeyValuePair<ulong, AutoObstacle>(h, obstacles[i]);
            }
            Array.Sort(keys, (a, b) => a.Value.Kind != b.Value.Kind ? a.Value.Kind.CompareTo(b.Value.Kind) : a.Key.CompareTo(b.Key));
            var print = new ObstaclePrint { Areas = Offset, Runs = Offset, Rail = Offset };
            for (int i = 0; i < keys.Length; i++)
            {
                AutoObstacleKind kind = keys[i].Value.Kind;
                obstacles[i] = keys[i].Value;
                ref ulong h = ref print.Areas;
                if (kind == AutoObstacleKind.ExistingRun || kind == AutoObstacleKind.CatTrack)
                    h = ref print.Runs;
                else if (kind == AutoObstacleKind.Rail)
                    h = ref print.Rail;
                h = ((h ^ (ulong)kind) * Prime ^ keys[i].Key) * Prime;
            }
            return print;
        }

        /// <summary>The size line turns amber from this share of the cap.</summary>
        public const float NearCapShare = 0.85f;

        /// <summary>A click this close (xz, m) to a candidate's outline picks it when it is inside none.</summary>
        public const float PickM = 12f;

        /// <summary>Tree-line slider step (m) and its reach beyond the region's ground range.</summary>
        public const float TreeLineStepM = 10f;

        public const string TipPrefix = "SkiResort.Tooltip.QUICK_";

        // ---------------------------------------------------------------- region

        /// <summary>A click on the map with no preview. Open: the first corner closes a region of 3 or more. Other corners drag. A click on
        /// an edge inserts. Anywhere else adds. Closed: corners drag and edges insert. Anywhere else does nothing, so a stray click cannot
        /// make the outline cross itself. insertIndex == corners means no edge is near
        /// (GradeEdit.InsertIndex).</summary>
        public static QuickRegionClick RegionClick(bool closed, int corners, int hoverCorner, int insertIndex)
        {
            if (hoverCorner >= 0)
                return !closed && corners >= 3 && hoverCorner == 0 ? QuickRegionClick.CloseRegion : QuickRegionClick.DragCorner;
            if (insertIndex < corners)
                return QuickRegionClick.InsertCorner;
            return closed ? QuickRegionClick.Ignore : QuickRegionClick.AddCorner;
        }

        /// <summary>Area and vertical of the outline drawn so far. minY / maxY = the ground range of the outline (GroundRange:
        /// corners, edges and inside). The planner measures the vertical over open ground on Enter.</summary>
        public static QuickRegionReadout Readout(float2[] corners, float minY, float maxY, float maxAreaM2, float minAreaM2)
        {
            var r = new QuickRegionReadout { State = QuickRegionState.Open };
            if (corners == null || corners.Length < 3)
                return r;
            r.AreaM2 = (float)PlanGeometry.PolygonArea(corners);
            r.VerticalM = math.isfinite(minY) && math.isfinite(maxY) && maxY >= minY ? maxY - minY : 0f;
            if (!(r.AreaM2 >= minAreaM2))
                r.State = QuickRegionState.TooSmall;
            else if (r.AreaM2 > maxAreaM2)
                r.State = QuickRegionState.Over;
            else if (r.AreaM2 >= NearCapShare * maxAreaM2)
                r.State = QuickRegionState.Near;
            else
                r.State = QuickRegionState.Ok;
            return r;
        }

        // ---------------------------------------------------------------- site verdict

        /// <summary>The plain-language verdict on how steep the outlined ground is (locale QUICK_SITE[Gentle|Steep|VerySteep|Beyond]).
        /// Unknown = no figure yet. Tiers come from real-resort data (base areas 15-57 %,
        /// pods over 55 % have no green descent, 45-55 % rarely).</summary>
        public enum SiteTier : byte { Unknown, Gentle, Steep, VerySteep, Beyond }

        /// <summary>Lowest whole percent of each tier: Steep from 25, Very steep from 45, Beyond from 58 (57 % is the steepest real area).</summary>
        public const int SiteSteepPct = 25, SiteVerySteepPct = 45, SiteBeyondPct = 58;

        /// <summary>Mean grade (0.25 = 25 %) as the whole percent the player reads. -1 for NaN, infinity or a negative value.</summary>
        public static int SitePercent(float meanGrade) =>
            float.IsNaN(meanGrade) || float.IsInfinity(meanGrade) || meanGrade < 0f ? -1 : (int)Math.Round(meanGrade * 100f, MidpointRounding.AwayFromZero);

        /// <summary>The tier of a whole percent (the number shown, so the label and the figure never disagree): under 25 Gentle, 25-44
        /// Steep, 45-57 Very steep, 58 and over Beyond. A negative value = Unknown.</summary>
        public static SiteTier SiteTierOf(int pct) =>
            pct < 0 ? SiteTier.Unknown : pct < SiteSteepPct ? SiteTier.Gentle : pct < SiteVerySteepPct ? SiteTier.Steep
            : pct < SiteBeyondPct ? SiteTier.VerySteep : SiteTier.Beyond;

        /// <summary>The locale key of a tier (tooltip prefix, which the hub mirrors in hubText.ts). null for Unknown.</summary>
        public static string SiteKey(SiteTier tier) => tier == SiteTier.Unknown ? null : TipPrefix + "SITE[" + tier + "]";

        /// <summary>Estimated mean grade of the ring before any scan. It samples a grid of at most maxSamples points inside the ring (at
        /// least 10 m apart). Each sample is the gradient magnitude of the height over a baselineM window (central differences, the same 20
        /// m window the planner rates with), capped at PlanGeometry.MeanGradeCap. The result is NaN when no sample falls inside (a
        /// sliver) or the ring has fewer than 3 corners.</summary>
        public static float EstimateMeanGrade(float2[] ring, Func<float2, float> height, int maxSamples = 300, float baselineM = 20f)
        {
            if (ring == null || ring.Length < 3 || height == null)
                return float.NaN;
            float2 lo = ring[0], hi = ring[0];
            for (int i = 1; i < ring.Length; i++)
            {
                lo = math.min(lo, ring[i]);
                hi = math.max(hi, ring[i]);
            }
            double area = PlanGeometry.PolygonArea(ring);
            if (!(area > 0.0))
                return float.NaN;
            float step = math.max(10f, (float)Math.Sqrt(area / Math.Max(1, maxSamples)));
            float h = 0.5f * baselineM;
            double sum = 0.0;
            int n = 0;
            for (float z = lo.y + 0.5f * step; z < hi.y; z += step)
                for (float x = lo.x + 0.5f * step; x < hi.x; x += step)
                {
                    if (!RingMath.Inside(ring, new float2(x, z)))
                        continue;
                    float gx = (height(new float2(x + h, z)) - height(new float2(x - h, z))) / baselineM;
                    float gz = (height(new float2(x, z + h)) - height(new float2(x, z - h))) / baselineM;
                    sum += Math.Min(Math.Sqrt(gx * gx + gz * gz), PlanGeometry.MeanGradeCap);
                    n++;
                }
            return n > 0 ? (float)(sum / n) : float.NaN;
        }

        /// <summary>The ground range of the ring before any scan, for the region line's vertical: a ridge or a hollow
        /// inside the outline counts, not only the corners. It samples the corners, every edge at the grid step, and a grid of at most maxSamples points
        /// inside the ring (at least 10 m apart, as EstimateMeanGrade). lo / hi stay infinite (and false returns) with fewer than 3
        /// corners or no finite height.</summary>
        public static bool GroundRange(float2[] ring, Func<float2, float> height, out float lo, out float hi, int maxSamples = 4000)
        {
            lo = float.PositiveInfinity;
            hi = float.NegativeInfinity;
            if (ring == null || ring.Length < 3 || height == null)
                return false;
            float2 bl = ring[0], bh = ring[0];
            for (int i = 1; i < ring.Length; i++)
            {
                bl = math.min(bl, ring[i]);
                bh = math.max(bh, ring[i]);
            }
            double area = PlanGeometry.PolygonArea(ring);
            float step = math.max(10f, (float)Math.Sqrt(Math.Max(0.0, area) / Math.Max(1, maxSamples)));
            float l = float.PositiveInfinity, h = float.NegativeInfinity;
            void Take(float2 p)
            {
                float y = height(p);
                if (!math.isfinite(y))
                    return;
                l = math.min(l, y);
                h = math.max(h, y);
            }
            for (int i = 0; i < ring.Length; i++)
            {
                float2 a = ring[i], b = ring[(i + 1) % ring.Length];
                int n = math.max(1, (int)math.ceil(math.distance(a, b) / step));
                for (int k = 0; k < n; k++)
                    Take(math.lerp(a, b, (float)k / n));
            }
            for (float z = bl.y + 0.5f * step; z < bh.y; z += step)
                for (float x = bl.x + 0.5f * step; x < bh.x; x += step)
                    if (RingMath.Inside(ring, new float2(x, z)))
                        Take(new float2(x, z));
            lo = l;
            hi = h;
            return l <= h;
        }

        /// <summary>The area-weighted centroid of a ring (xz, either winding, no closing duplicate needed). It is the sign check's point.
        /// It is nearer the bind's Geometry.m_CenterPosition than a vertex average when one end of a run is a narrow tongue.
        /// A ring of (nearly) zero area gives the vertex average. A null or empty ring gives 0.</summary>
        public static float2 Centroid(float2[] ring)
        {
            if (ring == null || ring.Length == 0)
                return 0f;
            double2 o = ring[0], s = 0.0;
            double a2 = 0.0;
            for (int i = 0; i < ring.Length; i++)
            {
                double2 p = (double2)ring[i] - o, q = (double2)ring[i + 1 < ring.Length ? i + 1 : 0] - o;
                double cross = p.x * q.y - q.x * p.y;
                a2 += cross;
                s += (p + q) * cross;
            }
            if (math.abs(a2) < 1e-6)
            {
                double2 avg = 0.0;
                for (int i = 0; i < ring.Length; i++)
                    avg += ring[i];
                return (float2)(avg / ring.Length);
            }
            return (float2)(o + s / (3.0 * a2));
        }

        // ---------------------------------------------------------------- fees, skiers, totals

        /// <summary>The one-time fee the bind will charge (SkiRunFees.Fee, the call SkiRunOwnershipSystem.RunFeeFor makes on the plan area).</summary>
        public static int FeeOf(RunKind kind, float areaM2) => Math.Max(0, SkiRunFees.Fee((int)kind, areaM2));

        /// <summary>Skiers a day the run holds once served and open (SkiResortScore.RunSkiersPerDay, counted, factors 1).</summary>
        public static double SkiersOf(RunKind kind, SlopeBand band, float areaM2)
        {
            var run = new SkiResortScore.RunInput
            {
                Kind = (byte)kind, State = SkiResortScore.BandState.Rated, Band = (byte)band, AreaM2 = areaM2, Served = true, OpenFactor = 1.0,
            };
            var part = new SkiResortScore.RunPart { Counted = band != SlopeBand.Flat, ServedFactor = 1.0, OpenFactor = 1.0 };
            return SkiResortScore.RunSkiersPerDay(run, part);
        }

        /// <summary>Totals over the enabled candidates (enabled[i] for result.Runs[i]). A null or short array counts a run as enabled.
        /// Variety = the score's rule (green, blue and black or double black: SkiResortScore.VarietyAll). <paramref name="fees"/>: the
        /// fee of each run as built (the planner's trails: TrailRules.Fee on the trail shape; -1 = never built, counts nowhere), null = the area fee.</summary>
        public static void Sum(AutoPlanResult result, bool[] enabled, QuickTotals t, int[] fees = null)
        {
            t.Clear();
            if (result == null)
                return;
            for (int b = 0; b < 5; b++)
                t.Target[b] = result.BandTarget[b];
            for (int i = 0; i < result.Runs.Count; i++)
            {
                AutoRun run = result.Runs[i];
                if (fees != null && i < fees.Length && fees[i] < 0)
                    continue;
                t.Runs++;
                if (run == null || (enabled != null && i < enabled.Length && !enabled[i]))
                    continue;
                t.Enabled++;
                int band = (int)run.Band;
                if (band >= 0 && band < 5)
                    t.Count[band]++;
                int kind = (int)run.Kind;
                if (kind >= 0 && kind < t.Kinds.Length)
                    t.Kinds[kind]++;
                t.Fee += FeeAt(run, i, fees);
                t.SkiersPerDay += SkiersOf(run.Kind, run.Band, run.AreaM2);
                t.AreaM2 += run.AreaM2;
            }
            t.Variety = t.Count[(int)SlopeBand.Green] > 0 && t.Count[(int)SlopeBand.Blue] > 0 &&
                        t.Count[(int)SlopeBand.Black] + t.Count[(int)SlopeBand.DoubleBlack] > 0;
        }

        /// <summary>A piece shorter than this is no trail to a skier.</summary>
        public const float ShortTrailM = 100f;
        /// <summary>The ends of two pieces of one planned run lie this far apart at most (the gap another run cut), of two different runs so
        /// near that the trail tool would snap them.</summary>
        public const float SameRunGapM = 40f, NextRunGapM = TrailEditRules.SnapEndM;
        private const float ConnectorWidthM = 12f, PartTurnCos = 0.5f;

        /// <summary>No short stubs with a name and a number. A piece under ShortTrailM that goes on where another piece ends (or ends where one
        /// starts) becomes part of it: the longer one takes its line (AutoRun.PartOf). Two pieces of one planned run join over the gap another
        /// run cut in it, with nothing in the gap that stops skiers (<paramref name="blocked"/>); pieces of two runs join when the ends meet,
        /// run on straight enough, and the short one is no harder. A short piste that is left only joins two others from the side: a cat
        /// track, so the way stays, without a number and in no trail count. Returns how many joined a neighbor and how many became tracks.</summary>
        public static (int Joined, int Tracks) TidyShort(AutoPlanResult r, Func<float2, bool> blocked)
        {
            int joined = 0, tracks = 0, n = r.Runs.Count;
            bool Whole(int i) => r.Runs[i].PartOf < 0 && r.Runs[i].Centerline != null && r.Runs[i].Centerline.Length >= 2;
            bool Short(int i) => r.Runs[i].LengthM < ShortTrailM;
            var last = new int[n];   // the last piece of its planned run each one holds, and in Segment the first
            for (int i = 0; i < n; i++)
                last[i] = r.Runs[i].Segment;
            while (true)
            {
                float best = float.PositiveInfinity;
                int up = -1, down = -1;
                for (int a = 0; a < n; a++)
                    for (int b = 0; b < n && Whole(a); b++)
                        if (a != b && Whole(b) && (Short(a) || Short(b)) && GoesOn(r.Runs[a], last[a], r.Runs[b], blocked, out float gap) && gap < best)
                            (best, up, down) = (gap, a, b);
                if (up < 0)
                    break;
                AutoRun u = r.Runs[up], d = r.Runs[down];
                bool upKeeps = u.LengthM >= d.LengthM;
                AutoRun host = upKeeps ? u : d, part = upKeeps ? d : u;
                int at = upKeeps ? up : down, gone = upKeeps ? down : up;
                bool widths = Widths(u) && Widths(d);
                (host.HalfLeft, host.HalfRight) = (widths ? Both(u.HalfLeft, d.HalfLeft) : null, widths ? Both(u.HalfRight, d.HalfRight) : null);
                host.Centerline = Both(u.Centerline, d.Centerline);
                (host.TopY, host.BottomY) = (Math.Max(u.TopY, d.TopY), Math.Min(u.BottomY, d.BottomY));
                host.DropM = host.TopY - host.BottomY;
                last[at] = d.Source == host.Source ? last[down] : last[up];
                host.Segment = u.Source == host.Source ? u.Segment : host.Segment;
                host.LengthM += part.LengthM;
                host.AreaM2 += part.AreaM2;
                host.TouchesBase |= part.TouchesBase;
                foreach (AutoRun x in r.Runs)
                    if (x.PartOf == gone)
                        x.PartOf = at;
                part.PartOf = at;
                Uncount(r, part);
                joined++;
            }
            for (int i = 0; i < n; i++)
            {
                AutoRun run = r.Runs[i];
                if (!Whole(i) || !Short(i) || RunFeatures.FromKind((int)run.Kind).IsCatTrack)
                    continue;
                Uncount(r, run);
                run.Kind = RunFeatures.Of(RunBase.CatTrack, true, false, false).SnowKind;
                run.HalfLeft = run.HalfRight = null;
                run.AreaM2 = Math.Min(run.AreaM2, run.LengthM * ConnectorWidthM);
                tracks++;
            }
            return (joined, tracks);
        }

        /// <summary>Takes a run that is no trail of its own out of the band counts. The cat tracks are not in them.</summary>
        private static void Uncount(AutoPlanResult r, AutoRun run)
        {
            int band = (int)run.Band;
            if (band >= 0 && band < r.BandCount.Length && !RunFeatures.FromKind((int)run.Kind).IsCatTrack)
                r.BandCount[band]--;
        }

        /// <summary>Run b goes on where a ends, as one trail: see TidyShort.</summary>
        private static bool GoesOn(AutoRun a, int lastOfA, AutoRun b, Func<float2, bool> blocked, out float gap)
        {
            float2 end = a.Centerline[a.Centerline.Length - 1], start = b.Centerline[0];
            gap = math.distance(end, start);
            bool same = a.Source == b.Source && lastOfA + 1 == b.Segment;
            if (a.Kind != b.Kind || gap > (same ? SameRunGapM : NextRunGapM))
                return false;
            AutoRun shorter = a.LengthM < b.LengthM ? a : b, longer = shorter == a ? b : a;
            if (!same && shorter.Band > longer.Band)
                return false;
            float2 da = Heading(a.Centerline, true), db = Heading(b.Centerline, false);
            if (math.dot(da, db) < PartTurnCos || (gap > 5f && math.dot(da, (start - end) / gap) < PartTurnCos))
                return false;
            if (blocked != null)
                for (float s = 0f; s <= gap; s += 2f)
                    if (blocked(math.lerp(end, start, s / Math.Max(gap, 1e-3f))))
                        return false;
            return true;
        }

        /// <summary>The direction of a line's last (or first) 20 m.</summary>
        private static float2 Heading(float2[] line, bool atEnd)
        {
            int n = line.Length, k = atEnd ? n - 1 : 0, step = atEnd ? -1 : 1;
            float2 from = line[k];
            int j = k + step;
            while (j + step >= 0 && j + step < n && math.distance(line[j], from) < 20f)
                j += step;
            return math.normalizesafe(atEnd ? from - line[j] : line[j] - from);
        }

        private static bool Widths(AutoRun run) =>
            run.HalfLeft != null && run.HalfRight != null && run.HalfLeft.Length == run.Centerline.Length && run.HalfRight.Length == run.Centerline.Length;

        private static T[] Both<T>(T[] a, T[] b)
        {
            var c = new T[a.Length + b.Length];
            a.CopyTo(c, 0);
            b.CopyTo(c, a.Length);
            return c;
        }

        /// <summary>The trail a planned run is built as, before its ends are snapped, with its trail kind and flags. Null: the run has no
        /// centerline, is shorter than a trail may be, or is part of another run's trail, so it is not built and counts nowhere.</summary>
        public static TrailShape TrailOf(AutoRun run, out byte kind, out int flags)
        {
            RunFeatures f = run == null ? RunFeatures.Unknown : RunFeatures.FromKind((int)run.Kind);
            if (f.IsCatTrack)
                f = RunFeatures.FromKind((int)run.Kind, false);   // a planner cat track has no snow guns
            kind = PlannerTrailRules.KindOf(f);
            flags = PlannerTrailRules.FlagsOf(kind, f);
            TrailShape s = kind == TrailRules.TrailUnknown || run.PartOf >= 0 ? null : PlannerTrailRules.ShapeOf(run.Centerline, run.HalfLeft, run.HalfRight, run.AreaM2, run.LengthM);
            return TrailRules.Refusal(s) == null ? s : null;
        }

        /// <summary>The fee of result run i: fees[i] when given (a negative entry = not built = 0), else the area fee (FeeOf).</summary>
        public static int FeeAt(AutoRun run, int i, int[] fees) =>
            fees != null && i < fees.Length ? System.Math.Max(0, fees[i]) : FeeOf(run.Kind, run.AreaM2);

        /// <summary>Enter is allowed only when the city can pay the whole batch (PlayerMoney.money: unlimited money reads 2e9,
        /// Game.City/PlayerMoney.cs:15-24).</summary>
        public static bool CanPay(long money, long fee) => fee <= 0 || money >= fee;

        // ---------------------------------------------------------------- preview input

        /// <summary>The candidate a click at p picks: the smallest ring containing p, otherwise the nearest outline within PickM. -1 =
        /// none.</summary>
        public static int Pick(float2 p, IReadOnlyList<AutoRun> runs)
        {
            if (runs == null)
                return -1;
            int best = -1;
            float bestArea = float.PositiveInfinity;
            for (int i = 0; i < runs.Count; i++)
            {
                AutoRun r = runs[i];
                if (r?.Ring == null || r.Ring.Length < 3 || !GradeRaster.Inside(r.Ring, p))
                    continue;
                if (r.AreaM2 < bestArea)
                {
                    bestArea = r.AreaM2;
                    best = i;
                }
            }
            if (best >= 0)
                return best;
            float bestD = PickM;
            for (int i = 0; i < runs.Count; i++)
            {
                AutoRun r = runs[i];
                if (r?.Ring == null || r.Ring.Length < 3)
                    continue;
                float d = PlanGeometry.PointRingDistance(r.Ring, p);
                if (d <= bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- locale keys

        /// <summary>The refusal line of a planner status (null for Running / Ok).</summary>
        public static string StatusKey(AutoPlanStatus s)
        {
            switch (s)
            {
                case AutoPlanStatus.Running:
                case AutoPlanStatus.Ok:
                    return null;
                default:
                    return TipPrefix + "STATUS[" + s + "]";
            }
        }

        /// <summary>A scan that found nothing with unowned tiles in the region. Those tiles count as obstacles, so the plain reason ("too
        /// little vertical") would blame a hill the city just does not own yet.</summary>
        public static string StatusKey(AutoPlanStatus s, bool regionHasUnownedTiles)
        {
            bool sayTiles = regionHasUnownedTiles &&
                            (s == AutoPlanStatus.NoVertical || s == AutoPlanStatus.TooFlat || s == AutoPlanStatus.NoRuns);
            return sayTiles ? TipPrefix + "STATUS[OutsideTiles]" : StatusKey(s);
        }

        /// <summary>Warning keys in display order (planner warnings first, by bit, then the tool's). Clears and fills keys.</summary>
        public static void WarningKeys(AutoPlanWarning planner, QuickToolWarning tool, List<string> keys)
        {
            keys.Clear();
            for (int bit = 0; bit < 16; bit++)
            {
                var w = (AutoPlanWarning)(1 << bit);
                if ((planner & w) != 0 && Enum.IsDefined(typeof(AutoPlanWarning), w))
                    keys.Add(TipPrefix + "WARN[" + w + "]");
            }
            for (int bit = 0; bit < 8; bit++)
            {
                var w = (QuickToolWarning)(1 << bit);
                if ((tool & w) != 0 && Enum.IsDefined(typeof(QuickToolWarning), w))
                    keys.Add(TipPrefix + "WARN[" + w + "]");
            }
        }

        // ---------------------------------------------------------------- knobs (the hub sends ints)

        /// <summary>Kinds bit set. Groomed is always on. The hub's three feature chips are the other
        /// bits (Natural = leave black runs natural, Snowmaking = snowmaking near the base, Night = light the two lowest).</summary>
        public static AutoKinds ClampKinds(int v) => (AutoKinds)(v & (int)AllKinds) | AutoKinds.Groomed;

        /// <summary>Flip one feature chip. Groomed cannot be turned off.</summary>
        public static AutoKinds ToggleKind(AutoKinds kinds, AutoKinds kind) => ClampKinds((int)(ClampKinds((int)kinds) ^ (kind & AllKinds & ~AutoKinds.Groomed)));

        /// <summary>The Snowmaking chip follows the ski area's pump house until the player sets it (<paramref name="picked"/>).</summary>
        public static AutoKinds DefaultSnowmaking(AutoKinds kinds, bool picked, bool pumpHouse) =>
            picked ? kinds : pumpHouse ? kinds | AutoKinds.Snowmaking : kinds & ~AutoKinds.Snowmaking;

        public const AutoKinds AllKinds = AutoKinds.Groomed | AutoKinds.Natural | AutoKinds.Snowmaking | AutoKinds.Night;

        /// <summary>The planner's reject histogram in the player's words (bindings.ts QuickRunsState.rejects, same order): 0 too short
        /// (TooShort, MergeStub), 1 overlaps other runs (TopTaken, Overlap), 2 too close to the region edge (Region), 3 blocked by
        /// other areas (Obstacle), 4 too narrow (Pinched), 5 too twisted (Crosses), 6 too flat (FlatLine, Flat), 7 other (Unrated,
        /// RatingCap). Duplicate (the same centerline twice) and Kept are not drops.</summary>
        public const int RejectBuckets = 8;

        public static int RejectBucket(AutoReject r)
        {
            switch (r)
            {
                case AutoReject.TooShort:
                case AutoReject.MergeStub: return 0;
                case AutoReject.TopTaken:
                case AutoReject.Overlap:
                case AutoReject.PodFull: return 1;   // Resort fans: the pod already holds its developable share of runs
                case AutoReject.Region: return 2;
                case AutoReject.Obstacle: return 3;
                case AutoReject.Pinched: return 4;
                case AutoReject.Crosses: return 5;
                case AutoReject.FlatLine:
                case AutoReject.Flat: return 6;
                case AutoReject.Unrated:
                case AutoReject.RatingCap: return 7;
                default: return -1;
            }
        }

        /// <summary>Sums the histogram into the RejectBuckets buckets (a null or short input gives zeros).</summary>
        public static int[] RejectCounts(int[] rejects)
        {
            var counts = new int[RejectBuckets];
            for (int i = 1; rejects != null && i < rejects.Length && i < (int)AutoReject.Count; i++)
            {
                int b = RejectBucket((AutoReject)i);
                if (b >= 0 && rejects[i] > 0)
                    counts[b] += rejects[i];
            }
            return counts;
        }

        /// <summary>The tree-line slider's value: clamped to [groundMin, groundMax + TreeLineStepM] (one step above the region's top =
        /// no tree line inside it), NaN to groundMax + TreeLineStepM.</summary>
        public static float ClampTreeLine(float h, float groundMin, float groundMax)
        {
            float hi = groundMax + TreeLineStepM;
            if (float.IsNaN(h))
                return hi;
            return math.clamp(h, groundMin, hi);
        }

        /// <summary>The pieces of segment a-b inside the region polygon (even-odd), appended to <paramref name="into"/> as (ax, az, bx, bz).
        /// The tree-line contour is marched over the region's bounding square, so a line outside the region drew too. It cuts a-b at
        /// every edge crossing and keeps the pieces whose midpoint is inside. Returns the number of pieces added.</summary>
        public static int ClipToRegion(float2[] region, float2 a, float2 b, List<float4> into)
        {
            if (region == null || region.Length < 3 || into == null)
                return 0;
            var cuts = new List<float> { 0f, 1f };
            float2 d = b - a;
            for (int i = 0, j = region.Length - 1; i < region.Length; j = i++)
            {
                float2 p = region[j], e = region[i] - region[j];
                float den = d.x * e.y - d.y * e.x;
                if (math.abs(den) < 1e-9f)
                    continue;
                float2 ap = p - a;
                float t = (ap.x * e.y - ap.y * e.x) / den, u = (ap.x * d.y - ap.y * d.x) / den;
                if (t > 0f && t < 1f && u >= 0f && u <= 1f)
                    cuts.Add(t);
            }
            cuts.Sort();
            int added = 0;
            for (int k = 0; k + 1 < cuts.Count; k++)
            {
                float t0 = cuts[k], t1 = cuts[k + 1];
                if (t1 - t0 < 1e-6f || !RingMath.Inside(region, a + d * (0.5f * (t0 + t1))))
                    continue;
                float2 s = a + d * t0, f = a + d * t1;
                into.Add(new float4(s.x, s.y, f.x, f.y));
                added++;
            }
            return added;
        }

        // ---------------------------------------------------------------- the Undo trees batch over a tool close

        /// <summary>A close keeps the Undo trees batch only when it keeps the region, which is the planner's close for its own lift
        /// build (the queue opens it again with that region). Every other close ends the undo with the tool session.</summary>
        public static bool KeepTreeBatchOnClose(bool regionKept) => regionKept;

        /// <summary>Makes a kept batch honest again. The first <paramref name="appliedPrefix"/> entries leave (an undo that applied
        /// those slices before the close), and so does each entry <paramref name="alive"/> rejects (felled by the lift corridor, bulldozed,
        /// removed). The order of the rest stays. Returns the number removed.</summary>
        public static int CompactBatch<T>(List<T> batch, int appliedPrefix, Func<T, bool> alive)
        {
            if (batch == null)
                return 0;
            int before = batch.Count;
            batch.RemoveRange(0, math.clamp(appliedPrefix, 0, batch.Count));
            if (alive != null)
                batch.RemoveAll(e => !alive(e));
            return before - batch.Count;
        }
    }
}
