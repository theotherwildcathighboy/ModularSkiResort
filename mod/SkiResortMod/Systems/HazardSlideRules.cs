// Avalanche slides. Pure file
// (System + Unity.Mathematics + AvalancheRules), linked into tests/ResortBatch (AV-S1..AV-S13). Main thread callers only (managed arrays).
//
//   Gate        a trail may roll for a slide only when ALL hold: "Mountain hazards" on, the "Avalanches" option on, the city's Natural
//               disasters on, the trail not covered by patrol, no debris on it yet, not rolled yet this day, the hour in the roll window
//               (05:00 to the 07:00 pass), danger H >= SlideFrom 0.40. Outcome Roll (marks the day rolled: one dice a day) or a reason
//               it does not roll now. Low does not mark the day: a storm that lifts H over 0.40 by the 06:00 or 07:00 pass still rolls, and
//               a quiet trail gets no write.
//   Occupancy   the roll waits (Wait, next hourly pass) while any ski carrier is on the trail OR any rider of ours is in custody at a
//               building the slide would destroy (a lodge's lunch seat, a station's line, holding spot or carriers); at the last window
//               pass (07:00) it skips the day (SkipDay). So a building is destroyed only with nobody of ours in it: custody is never
//               touched, the slide waits for it (the order, gate HAZARDCUSTODY and AV-S7).
//   Chance      a day: SlideDayShare 0.5 x (H - 0.40) / 0.60, clamped to [0, 1] (the frequency option is in H only).
//               Seed: Fmix32(hash(top x cm, top z cm, day key)) (PIPELINE: math.hash alone is linear). Saved facts only, so a reload rolls the same answer.
//   Runout      the slide's path down the slope (SlidePathRules) below its start zone, at most 300 m, to the first 30 m window under
//               grade 0.18. The debris span saved on a trail = the stretch of its spine the slide covers (SkiTrailHazard).
//   Size        1 to 5 (AvalancheSizeRules): the longest runout, the width, the number of buildings, the clear time.
//   Corridor    the path widened by the slide's half width and the size's margin. A lift whose line chord crosses it closes (debris close:
//               SkiLiftService bit 1, the Close lift path) once its carriers are empty; a building of the resort whose oriented plan
//               footprint touches it is destroyed through vanilla Destruction (Damage + Destroy events, the DestroyAbandonedSystem /
//               DebugSystem path, plus vanilla's destroyed icon). FateOf names what is spared: nothing outside the resort is destroyed.
//               The nearest to the runout's center line go first. Centers farther than ReachCapM (150 m) beyond the corridor's bounds
//               are not read (the scan's prefilter).
// Frame stamps are i32 (AvalancheRules.FrameAfter / FrameIn).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a trail rolls or does not roll for a slide at this pass (HazardSlideRules.Gate).</summary>
    public enum SlideGate : byte
    {
        SwitchOff = 0,     // "Mountain hazards" or "Avalanches" off
        DisastersOff = 1,  // the city's Natural disasters off
        Covered = 2,       // patrolled: control releases the snow instead
        NotNow = 3,        // outside the roll window (05:00 to the 07:00 pass)
        Rolled = 4,        // this day's decision is made
        Debris = 5,        // debris lies on it already
        Low = 6,           // H under SlideFrom: no slide now (a later window pass asks again)
        Wait = 7,          // occupied (a skier on the trail, a rider at a building in the path): the next hourly pass asks again
        SkipDay = 8,       // still occupied at the last window pass: no slide today (marks the day rolled)
        Roll = 9,          // roll the dice (marks the day rolled)
    }

    /// <summary>What a slide does to one building in its corridor.</summary>
    public enum SlideBuildingFate : byte { Spare = 0, Destroy = 1, Occupied = 2 }

    public static class HazardSlideRules
    {
        public const double SlideFrom = 0.40, SlideSpan = 0.60, SlideDayShare = 0.5;
        public const double RollFromHour = 5.0, RollLastHour = 7.0;   // the passes at 05:00, 06:00 and 07:00 (the 07:00 pass is the last)
        public const float RunoutFlatGrade = 0.18f, RunoutWindowM = TrailRulesMirror.GradeWindowM;
        public const float ReachCapM = 150f;                  // the scan reads no building whose center lies farther out than this
        public const float IndestructibleIntegrity = 1e8f;    // vanilla: WeatherDamageSystem.cs:106-112 skips structural integrity >= 1e8

        /// <summary>The hour lies in the roll window: 05:00 up to (not including) 08:00, so the 07:00 pass is the last.</summary>
        public static bool InWindow(double hourOfDay) => hourOfDay >= RollFromHour && hourOfDay < RollLastHour + 1.0;

        /// <summary>The pass at or after 07:00 is the window's last: an occupied trail skips the day there.</summary>
        public static bool LastPass(double hourOfDay) => hourOfDay >= RollLastHour;

        /// <summary>The slide gate, in this order: switches, the city's disasters, coverage, the window, the day's decision, debris, danger,
        /// occupancy. <paramref name="occupied"/> is read only when every other gate passes (the caller may compute it lazily).</summary>
        public static SlideGate Gate(bool hazardsOn, bool avalanchesOn, bool naturalDisasters, bool covered, double hourOfDay, bool rolledToday,
                                     bool debrisNow, double h, bool occupied)
        {
            if (!hazardsOn || !avalanchesOn)
                return SlideGate.SwitchOff;
            if (!naturalDisasters)
                return SlideGate.DisastersOff;
            if (covered)
                return SlideGate.Covered;
            if (!InWindow(hourOfDay))
                return SlideGate.NotNow;
            if (rolledToday)
                return SlideGate.Rolled;
            if (debrisNow)
                return SlideGate.Debris;
            if (!(h >= SlideFrom))
                return SlideGate.Low;
            if (occupied)
                return LastPass(hourOfDay) ? SlideGate.SkipDay : SlideGate.Wait;
            return SlideGate.Roll;
        }

        /// <summary>The gate outcomes that make this day's decision (the trail does not roll again today).</summary>
        public static bool MarksDay(SlideGate g) => g == SlideGate.SkipDay || g == SlideGate.Roll;

        /// <summary>The chance of a slide this day: 0.5 x (H - 0.40) / 0.60, clamped to [0, 1]. NaN gives 0. The frequency option is in H
        /// only (AvalancheRules.DangerOf), not here again (200 % gives about twice the slides, as the text says).</summary>
        public static double Chance(double h)
        {
            if (!(h >= SlideFrom))
                return 0.0;
            double c = SlideDayShare * math.saturate((h - SlideFrom) / SlideSpan);
            return math.isfinite(c) ? math.saturate(c) : 0.0;
        }

        /// <summary>The day's dice in [0, 1) from saved facts: the trail's top point in cm and the day key.</summary>
        public static double Dice(int topXCm, int topZCm, int dayKey)
        {
            uint h = Fmix32(math.hash(new int4(topXCm, topZCm, dayKey, 0x51D3)));
            return h / 4294967296.0;
        }

        /// <summary>A slide happens this day: the dice under the chance.</summary>
        public static bool Slides(double h, int topXCm, int topZCm, int dayKey) =>
            Dice(topXCm, topZCm, dayKey) < Chance(h);

        /// <summary>MurmurHash3's 32-bit finalizer (as SkiGladePlanner.Fmix32): full avalanche over the linear math.hash.</summary>
        public static uint Fmix32(uint h)
        {
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }

        /// <summary>Squared distance from <paramref name="p"/> to segment a-b.</summary>
        public static float PointSegDist2(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float l2 = math.lengthsq(ab);
            float t = l2 > 1e-9f ? math.saturate(math.dot(p - a, ab) / l2) : 0f;
            return math.lengthsq(p - (a + t * ab));
        }

        /// <summary>Squared distance between segments a-b and c-d (0 when they cross).</summary>
        public static float SegSegDist2(float2 a, float2 b, float2 c, float2 d)
        {
            if (Crosses(a, b, c, d))
                return 0f;
            return math.min(math.min(PointSegDist2(a, c, d), PointSegDist2(b, c, d)), math.min(PointSegDist2(c, a, b), PointSegDist2(d, a, b)));
        }

        private static bool Crosses(float2 a, float2 b, float2 c, float2 d)
        {
            float d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Cross(float2 o, float2 a, float2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// <summary>A circle (a building: center, half its plan diagonal) touches the corridor (the runout polyline widened by
        /// <paramref name="halfWidthM"/>). A one-point runout is a disc.</summary>
        public static bool CircleInCorridor(float2[] runout, float halfWidthM, float2 center, float radiusM)
        {
            if (runout == null || runout.Length == 0)
                return false;
            float r = halfWidthM + math.max(0f, radiusM);
            float r2 = r * r;
            if (runout.Length == 1)
                return math.lengthsq(center - runout[0]) <= r2;
            for (int i = 0; i + 1 < runout.Length; i++)
                if (PointSegDist2(center, runout[i], runout[i + 1]) <= r2)
                    return true;
            return false;
        }

        /// <summary>A lift line chord a-b crosses or touches the corridor.</summary>
        public static bool ChordInCorridor(float2[] runout, float halfWidthM, float2 a, float2 b)
        {
            if (runout == null || runout.Length == 0)
                return false;
            float r2 = halfWidthM * halfWidthM;
            if (runout.Length == 1)
                return PointSegDist2(runout[0], a, b) <= r2;
            float2 lo = math.min(a, b) - halfWidthM - 0.1f, hi = math.max(a, b) + halfWidthM + 0.1f;   // 0.1: more than the rounding
            for (int i = 0; i + 1 < runout.Length; i++)
            {
                float2 p = runout[i], q = runout[i + 1];
                if ((p.x < lo.x && q.x < lo.x) || (p.x > hi.x && q.x > hi.x) || (p.y < lo.y && q.y < lo.y) || (p.y > hi.y && q.y > hi.y))
                    continue;   // most of the runout, without the distance
                if (SegSegDist2(p, q, a, b) <= r2)
                    return true;
            }
            return false;
        }

        /// <summary>A building in the corridor. Spared: every building that is not the resort's own (homes, services, utilities, unique and
        /// signature buildings, a hotel that joined a ski area), the Welcome Sign, sub-buildings, buildings vanilla treats as indestructible,
        /// and with <paramref name="sparePeople"/> one with people inside. One with a rider of ours in custody at it (or on its lift's
        /// carriers) is Occupied (the slide waits, AV-S7). Any other is a target (destroyed when it is among the size's count: Targets).</summary>
        public static SlideBuildingFate FateOf(bool ours, bool isSign, bool hasOwner, bool isStation, int ridersAt, bool indestructible = false,
                                               bool sparePeople = false)
        {
            if (!ours || isSign || (hasOwner && !isStation) || indestructible || sparePeople)
                return SlideBuildingFate.Spare;
            return ridersAt > 0 ? SlideBuildingFate.Occupied : SlideBuildingFate.Destroy;
        }

        /// <summary>Vanilla's structural integrity of a building prefab without DestructibleObjectData (EventHelpers.cs:142-156): by the
        /// spawnable level 1-5, else the building value. <paramref name="level"/> &lt; 0: not a spawnable building.</summary>
        public static float BuildingIntegrity(int level, float building, float l1, float l2, float l3, float l4, float l5) =>
            level == 1 ? l1 : level == 2 ? l2 : level == 3 ? l3 : level == 4 ? l4 : level == 5 ? l5 : building;

        /// <summary>Vanilla's weather damage skips this integrity (WeatherDamageSystem.cs:106-112). NaN reads destructible.</summary>
        public static bool Indestructible(float integrity) => integrity >= IndestructibleIntegrity;

        /// <summary>The slide's targets among <paramref name="n"/> candidates: ours first, then the nearest to the runout's center line
        /// (<paramref name="dist2"/>, ties by index), at most <paramref name="cap"/>. Returns the candidate indices in that order.</summary>
        public static int[] Targets(bool[] ours, float[] dist2, int n, int cap)
        {
            var idx = new int[n];
            for (int i = 0; i < n; i++)
                idx[i] = i;
            System.Array.Sort(idx, (a, b) =>
            {
                if (ours[a] != ours[b])
                    return ours[a] ? -1 : 1;
                int c = dist2[a].CompareTo(dist2[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            int k = math.clamp(cap, 0, n);
            var r = new int[k];
            System.Array.Copy(idx, r, k);
            return r;
        }

        /// <summary>The squared distance from <paramref name="p"/> to the runout polyline (a one-point runout: to that point).</summary>
        public static float PolylineDist2(float2[] runout, float2 p)
        {
            if (runout == null || runout.Length == 0)
                return float.PositiveInfinity;
            if (runout.Length == 1)
                return math.lengthsq(p - runout[0]);
            float best = float.PositiveInfinity;
            for (int i = 0; i + 1 < runout.Length; i++)
                best = math.min(best, PointSegDist2(p, runout[i], runout[i + 1]));
            return best;
        }

        /// <summary>A convex plan quad (a building's oriented footprint, corners in order) touches the corridor: a runout point inside it,
        /// or an edge within <paramref name="halfWidthM"/> of a runout segment (no half-diagonal circle).</summary>
        public static bool QuadInCorridor(float2[] runout, float halfWidthM, float2 c0, float2 c1, float2 c2, float2 c3)
        {
            if (runout == null || runout.Length == 0)
                return false;
            float r2 = halfWidthM * halfWidthM;
            foreach (float2 p in runout)
                if (InQuad(p, c0, c1, c2, c3))
                    return true;
            if (runout.Length == 1)
                return PointSegDist2(runout[0], c0, c1) <= r2 || PointSegDist2(runout[0], c1, c2) <= r2 ||
                       PointSegDist2(runout[0], c2, c3) <= r2 || PointSegDist2(runout[0], c3, c0) <= r2;
            for (int i = 0; i + 1 < runout.Length; i++)
            {
                float2 a = runout[i], b = runout[i + 1];
                if (SegSegDist2(a, b, c0, c1) <= r2 || SegSegDist2(a, b, c1, c2) <= r2 || SegSegDist2(a, b, c2, c3) <= r2 ||
                    SegSegDist2(a, b, c3, c0) <= r2)
                    return true;
            }
            return false;
        }

        /// <summary>The plan corners of a building: its local bounds (xz min / max) turned by its rotation and moved to its position.</summary>
        public static void Footprint(float3 position, quaternion rotation, float2 lo, float2 hi, out float2 c0, out float2 c1, out float2 c2,
                                     out float2 c3)
        {
            c0 = position.xz + math.rotate(rotation, new float3(lo.x, 0f, lo.y)).xz;
            c1 = position.xz + math.rotate(rotation, new float3(hi.x, 0f, lo.y)).xz;
            c2 = position.xz + math.rotate(rotation, new float3(hi.x, 0f, hi.y)).xz;
            c3 = position.xz + math.rotate(rotation, new float3(lo.x, 0f, hi.y)).xz;
        }

        /// <summary>The corridor's plan bounds widened by <paramref name="marginM"/> (the scan's prefilter).</summary>
        public static void CorridorBounds(float2[] runout, float marginM, out float2 lo, out float2 hi)
        {
            lo = new float2(float.PositiveInfinity);
            hi = new float2(float.NegativeInfinity);
            if (runout == null)
                return;
            foreach (float2 p in runout)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            lo -= marginM;
            hi += marginM;
        }

        /// <summary>A place (a building's center) lies in the box.</summary>
        public static bool InBox(float2 p, float2 lo, float2 hi) => p.x >= lo.x && p.x <= hi.x && p.y >= lo.y && p.y <= hi.y;

        /// <summary>The box around a curve's control points touches the box. It holds the curve, so false is a true miss.</summary>
        public static bool CurveInBox(float2 a, float2 b, float2 c, float2 d, float2 lo, float2 hi) =>
            !math.any(math.max(math.max(a, b), math.max(c, d)) < lo) && !math.any(math.min(math.min(a, b), math.min(c, d)) > hi);

        /// <summary>A circle around four points: it holds their quad, and a curve with them as control points.</summary>
        public static void Circle(float2 a, float2 b, float2 c, float2 d, out float2 mid, out float radiusM)
        {
            mid = 0.25f * (a + b + c + d);
            radiusM = math.sqrt(math.max(math.max(math.distancesq(mid, a), math.distancesq(mid, b)), math.max(math.distancesq(mid, c), math.distancesq(mid, d))));
        }

        internal static bool InQuad(float2 p, float2 c0, float2 c1, float2 c2, float2 c3)
        {
            float d0 = Cross(c0, c1, p), d1 = Cross(c1, c2, p), d2 = Cross(c2, c3, p), d3 = Cross(c3, c0, p);
            bool neg = d0 < 0f || d1 < 0f || d2 < 0f || d3 < 0f, pos = d0 > 0f || d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }
    }

    /// <summary>TrailRules' rating window, mirrored so this file links without TrailRules' chain (LiftBatch LD-H-5 style gate: ResortBatch
    /// AV-S12 asserts it equals TrailRules.GradeWindowM).</summary>
    public static class TrailRulesMirror
    {
        public const float GradeWindowM = 30f;
    }
}
