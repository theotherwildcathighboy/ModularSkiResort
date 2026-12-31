// Where the buses of a Ski Bus Stop stand, at the stop and at the lodge: on the road at the curb of the building's side, one behind the other,
// parallel to the curb and in the direction of the traffic there. Place 0 is in front of the building. The others lie behind it, then ahead of
// it, and only where a whole bus fits between the two crossings of that piece of road.
// Also how a bus gets from its lane to the curb (Next): no part of it crosses the curb line on the way, and it ends in the exact pose.
// Pure file: System only (tests/ResortBatch "bus places"). SkiCoachSystem.Places.cs makes them. Engine notes: EngineNotes/SkiCoachSystem.md

using System;

namespace SkiResortMod.Systems
{
    public static class SkiBusPlaceRules
    {
        /// <summary>Meters between two buses, and between a bus and the end of the road piece. The crossings begin there.</summary>
        public const float GapM = 2.7f, MarginM = 2f;

        /// <summary>A bus leaves its lane this far before its place, or where the lane begins.</summary>
        public const float PullInM = 14f;

        /// <summary>Between the side of a bus and the curb.</summary>
        public const float CurbGapM = 0.1f;

        /// <summary>A lot that is farther from its lane than this has the game's own place only: the road beside it is not its street.</summary>
        public const float MostSideM = 20f;

        /// <summary>The place 0 and the ones around it, in meters along the lane. <paramref name="frontM"/>: the middle of the lot. Behind it first, so a
        /// bus that comes passes no bus that stands. Returns how many there are, 1 to <paramref name="into"/>.Length.</summary>
        public static int Along(float frontM, float laneM, float busM, float[] into)
        {
            into[0] = frontM;
            if (!(busM > 1f) || !(laneM > 0f) || float.IsInfinity(laneM) || float.IsNaN(frontM))
                return 1;
            float step = busM + GapM, first = busM * 0.5f + MarginM, last = laneM - first;
            into[0] = last < first ? laneM * 0.5f : Math.Max(first, Math.Min(last, frontM));
            int places = 1;
            for (float at = into[0] - step; places < into.Length && at >= first; at -= step)
                into[places++] = at;
            for (float at = into[0] + step; places < into.Length && at <= last; at += step)
                into[places++] = at;
            return places;
        }

        /// <summary>Two places on one lane, of two buildings, with this distance between their middles: only one of them can have a bus.</summary>
        public static bool Overlap(float distanceM, float busM) => distanceM <= busM + 0.5f;

        /// <summary>A vehicle seen from above: its middle, its direction (a unit vector), and half its length and width.</summary>
        public struct Body
        {
            public float X, Y, Z, AheadX, AheadZ, HalfM, HalfWideM;
        }

        /// <summary>Two vehicles stand one inside the other, or nearer than TouchM. Not when one is on a bridge above the other.</summary>
        public static bool Touch(in Body a, in Body b) =>
            Math.Abs(a.Y - b.Y) <= 4f && !Apart(a, b, a.AheadX, a.AheadZ) && !Apart(a, b, a.AheadZ, -a.AheadX) && !Apart(a, b, b.AheadX, b.AheadZ) && !Apart(a, b, b.AheadZ, -b.AheadX);

        public const float TouchM = 0.2f;

        /// <summary>Along this direction there is a gap between them.</summary>
        private static bool Apart(in Body a, in Body b, float x, float z) => Math.Abs((b.X - a.X) * x + (b.Z - a.Z) * z) > Reach(a, x, z) + Reach(b, x, z) + TouchM;

        private static float Reach(in Body a, float x, float z) => a.HalfM * Math.Abs(a.AheadX * x + a.AheadZ * z) + a.HalfWideM * Math.Abs(a.AheadZ * x - a.AheadX * z);

        /// <summary>A bus whose place has moved goes over to the nearest one along the curb, when that is not farther than this. Else it drives there. MostPullM: a
        /// bus that has left its lane for its place is never farther from it.</summary>
        public const float SlideM = 20f, MostPullM = 40f;

        /// <summary>A road this far away and this much higher or lower can be the same street on a slope. False: it crosses above or below.</summary>
        public static bool IsLevel(float distanceM, float heightM) => Math.Abs(heightM) <= 4f + 0.15f * distanceM;

        /// <summary>From the middle of the lane to the middle of a bus at the curb. <paramref name="curbM"/>: from the middle of the lane to the curb.</summary>
        public static float Side(float curbM, float busWidthM) => curbM - busWidthM * 0.5f - CurbGapM;

        /// <summary>Where a bus leaves the lane: the curve position <paramref name="pullInM"/> before its place (<paramref name="place"/>), never back behind
        /// <paramref name="from"/>, where it comes from.</summary>
        public static float PullIn(float place, float from, float to, float laneM, float pullInM)
        {
            float way = to < from ? -1f : 1f, at = Math.Max(0f, Math.Min(1f, place - way * pullInM / Math.Max(1f, laneM)));
            return way > 0f ? Math.Max(from, at) : Math.Min(from, at);
        }

        /// <summary>A bus as its place sees it. AheadM: the way it still has along the curb. SideM: how far it is from the curb line of the place, more is
        /// toward the road. Turn: radians toward the curb.</summary>
        public struct Pose
        {
            public float AheadM, SideM, Turn, Speed;
            public bool There;
        }

        /// <summary>The fastest pull-in, the slowest, and the pace of a bus that has to move sideways, meters a second. The turn: radians a second.</summary>
        public const float MostSpeed = 5f, LeastSpeed = 0.5f, AsideSpeed = 1.5f, MostTurn = 0.6f;

        private const float ThereM = 0.03f, ThereTurn = 0.01f;

        /// <summary>The next step of a bus that has left its lane. It follows an S-curve to the curb and turns with it, but never so far that its front
        /// would cross the curb. A bus that is too near, or past its place, moves over at a walk: so it ends in the pose from wherever it comes.
        /// The speed is the one that takes it there in <paramref name="dt"/>.</summary>
        public static Pose Next(in Pose now, float pullInM, float busM, float acceleration, float braking, float dt)
        {
            if (Math.Abs(now.AheadM) <= ThereM && Math.Abs(now.SideM) <= ThereM && Math.Abs(now.Turn) <= ThereTurn)
                return new Pose { There = true };
            var next = new Pose();
            float turn = 0f, reach = Math.Max(4f, pullInM);
            if (now.AheadM > ThereM && now.AheadM >= Math.Abs(now.SideM))
            {
                float speed = Math.Min(Math.Min(now.Speed + acceleration * dt, MostSpeed), (float)Math.Sqrt(2.0 * braking * now.AheadM));
                float step = Math.Min(now.AheadM, Math.Max(LeastSpeed, speed) * dt);
                float before = Curve(now.AheadM / reach), aside = now.SideM * (1f - Curve((now.AheadM - step) / reach) / before) / step;
                step /= (float)Math.Sqrt(1f + aside * aside);   // the speed counts along the curve
                next.AheadM = now.AheadM - step;
                next.SideM = now.SideM * Curve(next.AheadM / reach) / before;
                turn = (float)Math.Atan2(now.SideM - next.SideM, step);
            }
            else
            {
                float far = (float)Math.Sqrt(now.AheadM * now.AheadM + now.SideM * now.SideM), left = Math.Max(0f, far - AsideSpeed * dt) / Math.Max(far, 1e-6f);
                next.AheadM = now.AheadM * left;
                next.SideM = now.SideM * left;
            }
            float most = (float)Math.Asin(Math.Min(1.0, Math.Abs(next.SideM) / (busM * 0.5f)));
            turn = Math.Max(-most, Math.Min(most, turn));
            next.Turn = now.Turn + Math.Max(-MostTurn * dt, Math.Min(MostTurn * dt, turn - now.Turn));
            if (Math.Abs(now.Turn) <= most)   // it was behind the curb line: it stays there
                next.Turn = Math.Max(-most, Math.Min(most, next.Turn));
            float ahead = now.AheadM - next.AheadM, side = now.SideM - next.SideM;
            next.Speed = (float)Math.Sqrt(ahead * ahead + side * side) / dt;
            return next;
        }

        private static float Curve(float part)
        {
            float u = Math.Max(1e-4f, Math.Min(1f, part));
            return u * u * (3f - 2f * u);
        }

        /// <summary>The part of a parking lane, in the 1/255 steps of the game's lane overlaps, that a bus covers between two curve positions of that lane.
        /// False: less than <paramref name="leastM"/> of it.</summary>
        public static bool Covers(float a, float b, float laneM, float leastM, out byte start, out byte end)
        {
            float from = Math.Max(0f, Math.Min(a, b)), to = Math.Min(1f, Math.Max(a, b));
            start = (byte)Math.Floor(from * 255f);
            end = (byte)Math.Ceiling(to * 255f);
            return (to - from) * laneM >= leastM;
        }
    }
}
