// The Ski Bus Station: a bus stop with four bays on its own lanes. In town it owns buses like a Ski Bus Stop. Next to a hill lodge it is the
// drop-off: it owns none, every ski bus of the area ends there, and the people walk to the lodge and back.
// - Bays: where the buses stand, in the coordinates of the prefab. The model, its lanes and the board use the same numbers and places.
// - IsDropOff, Bay, Billed: what a station is, which bay fills first, what its buses cost.
// - Boards: who sets out from the lodge for a bus that stands at the drop-off.
// Pure file: System only (tests/ResortBatch "bus station"). Engine notes: EngineNotes/SkiCoachSystem.md

using System;

namespace SkiResortMod.Systems
{
    public static class SkiBusStationPlan
    {
        /// <summary>The middle of a bus that stands in a bay. Front of the lot = +Z. Heading: degrees clockwise from +Z, seen from above.</summary>
        public readonly struct Bay
        {
            public readonly float X, Z, Heading;

            public Bay(float x, float z, float heading)
            {
                X = x;
                Z = z;
                Heading = heading;
            }
        }

        /// <summary>By number, bay 1 first: the one next to the street. The code finds each bay's lane by these points (LaneM, LaneTurn), so the
        /// order of the lanes in the prefab is free.</summary>
        public static readonly Bay[] Bays =
        {
            new Bay(-0.95f, 6.6f, 270f), new Bay(-0.95f, -0.6f, 270f), new Bay(-0.95f, -7.8f, 270f), new Bay(-0.95f, -15f, 270f),
        };

        /// <summary>From the middle of a bay to the place where its people wait, meters, on the side of the bus doors.</summary>
        public const float PlatformM = 3f;

        /// <summary>A point on the platform of this bay, in the coordinates of the prefab. A bus that heads to -X has its doors on +Z.</summary>
        public static void WaitAt(int bay, out float x, out float z) => Beside(bay, PlatformM, 0.0, out x, out z);

        /// <summary>The walk between the street and the bays 2 to 4 (x), and half the lot. The way to bay 1 is no longer than the one to the middle.</summary>
        private const float WalkX = -9.6f, HalfM = 20f;

        /// <summary>From the street to the platform of this bay: the meters that a straight line to the middle of the station does not have.</summary>
        public static float OnM(int bay)
        {
            if (bay <= 0)
                return 0f;
            WaitAt(bay, out float x, out float z);
            return Math.Max(0f, x - WalkX - z);
        }

        /// <summary>The same for somebody at this point, in the coordinates of the prefab. On the lot it is the straight line to the platform that counts, so it can be below 0.</summary>
        public static float OnM(float x, float z, int bay)
        {
            if (bay <= 0 || Math.Abs(x) > HalfM || Math.Abs(z) > HalfM)
                return OnM(bay);
            WaitAt(bay, out float toX, out float toZ);
            return (float)(Math.Sqrt((toX - x) * (toX - x) + (toZ - z) * (toZ - z)) - Math.Sqrt(x * x + z * z));
        }

        /// <summary>Places on each platform for people who get off (StepOff).</summary>
        public const int StepOffPlaces = 25;

        /// <summary>Where the <paramref name="n"/>th of them stands: two rows between the bus and the benches, 0.6 m apart. The next one is never his neighbor.</summary>
        public static void StepOff(int bay, int n, out float x, out float z)
        {
            int i = (n % StepOffPlaces + StepOffPlaces) * 7 % StepOffPlaces;
            Beside(bay, i < 13 ? 2.05 : 2.5, 0.65 * (i < 13 ? i - 6 : i - 18.5), out x, out z);
        }

        /// <summary>From the middle of a bay so many meters to the side of the bus doors and so many ahead.</summary>
        private static void Beside(int bay, double sideM, double aheadM, out float x, out float z)
        {
            double turn = Bays[bay].Heading * Math.PI / 180.0;
            x = Bays[bay].X + (float)(Math.Sin(turn) * aheadM + Math.Cos(turn) * sideM);
            z = Bays[bay].Z + (float)(Math.Cos(turn) * aheadM - Math.Sin(turn) * sideM);
        }

        /// <summary>A ray from the point to +X crosses the side a to b. An odd number of crossings: the point is inside the ring.</summary>
        public static bool Crosses(float x, float z, float ax, float az, float bx, float bz) => az > z != bz > z && x < (bx - ax) * (z - az) / (bz - az) + ax;

        /// <summary>A bay's lane passes its point within this many meters and degrees.</summary>
        public const float LaneM = 0.5f, LaneTurn = 5f;

        /// <summary>A station this near to a hill lodge, in a straight line, is the drop-off. 100 m on foot cost about 25 minutes on the clock.</summary>
        public const float DropOffM = 200f;

        public static bool IsDropOff(bool hillLodge, float distanceM) => hillLodge && distanceM >= 0f && distanceM <= DropOffM;

        /// <summary>The place that the <paramref name="i"/>th look takes: in town bay 1 first, next to the street. At the hill the last bay first, next to the
        /// way to the lodge.</summary>
        public static int PlaceAt(int i, int count, bool atHill) => atHill ? count - 1 - i : i;

        /// <summary>The buses with a bill of their own (SkiBusRules.MonthlyBill). The upkeep of a station pays its first one. A drop-off runs none.</summary>
        public static int Billed(int owned, bool station, bool dropOff) => dropOff ? 0 : station ? Math.Max(0, owned - 1) : owned;

        /// <summary>May more people set out from the lodge for the bus at the drop-off? Not when it is about to leave without the skiers who are still up:
        /// then it waits only for those who are on the way, and the next guests take the next bus. <paramref name="leaves"/>: SkiBusRideRules.GoesHome.
        /// <paramref name="aboardOrComing"/> 0: it leaves with nobody, so the next one may come.</summary>
        public static bool Boards(bool leaves, double stood, int skiing, int aboardOrComing) =>
            !leaves || skiing == 0 || aboardOrComing == 0 || stood < SkiBusRideRules.MinStand;

        /// <summary>The same for a bus with these people aboard or on the way to it. The guests at the lodge do not fill it: they still have to set out.</summary>
        public static bool Boards(in SkiBusRideRules.Day day, in SkiBusRideRules.RideTimes times, double hour, double stood, int aboardOrComing, SkiBusRideRules.Home home)
        {
            home.Ready = aboardOrComing;
            return Boards(SkiBusRideRules.GoesHome(day, times, hour, home), stood, home.Skiing, aboardOrComing);
        }
    }
}
