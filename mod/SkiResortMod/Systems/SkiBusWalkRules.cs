// Before a Ski Bus Stop is placed: who counts as its people, when to count again, and how the map shows it (SkiBusWalkOverlaySystem).
// The walk itself is SkiBusPlanRules.WalkM. People near a lodge do not count, as in SkiBusPlanRules.AsksHome.
// Pure file: System and Unity.Mathematics only, Burst-safe (tests/ResortBatch SkiBusWalkTests).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiBusWalkRules
    {
        /// <summary>A new count when the stop moved this far (m), and at most one start in this many seconds.</summary>
        public const float MovedM = 8f;
        public const float EverySeconds = 0.2f;
        /// <summary>A stop that rests is counted again after this many seconds: people move in, and another stop may be built.</summary>
        public const float RestSeconds = 3f;
        /// <summary>The object tool shows no building in some frames. The count holds this long without one.</summary>
        public const float HoldSeconds = 0.5f;

        /// <summary>One more stop into the search for a home's nearest one. Start with nearest -1 and best = the longest walk.</summary>
        public static void TakeStop(float2 home, float2 stop, int index, ref int nearest, ref float best)
        {
            float d = math.distance(home, stop);
            if (!(d <= best))
                return;
            best = d;
            nearest = index;
        }

        /// <summary>A lodge with a road is within a walk: these people need no bus.</summary>
        public static bool WalksToLodge(float2 home, float2 roadLodge) => SkiDayRules.DistanceXZ(home, roadLodge) <= SkiDayRules.WalkMaxM;

        /// <summary><paramref name="since"/>: seconds since the last count started. <paramref name="movedM"/>: from where that one was.</summary>
        public static bool CountDue(bool running, bool counted, float since, float movedM)
        {
            if (running)
                return false;
            if (!counted)
                return true;
            return since >= EverySeconds && !(movedM < MovedM) || since >= RestSeconds;
        }

        /// <summary>The line at the cursor.</summary>
        public enum Line : byte { None = 0, Nobody = 1, One = 2, Many = 3 }

        /// <summary><paramref name="people"/> below 0: not counted yet. Near a lodge the line about the lodge says it all: most people there walk to
        /// it and are not in the count.</summary>
        public static Line LineOf(SkiDayRules.DepotSpot spot, int people) =>
            people < 0 || spot == SkiDayRules.DepotSpot.None || spot == SkiDayRules.DepotSpot.NearLodge ? Line.None
            : people == 0 ? Line.Nobody : people == 1 ? Line.One : Line.Many;

        /// <summary>A home's dot (diameter in m). Up to DotZoomM of camera zoom it has its plain size. Farther away it grows and keeps its size on
        /// the screen, at most DotMaxScale times.</summary>
        public const float DotPlainM = 7f, DotZoomM = 450f, DotMaxScale = 4f;

        public static float DotM(float zoom) => DotPlainM * (zoom > DotZoomM ? math.min(zoom / DotZoomM, DotMaxScale) : 1f);

        /// <summary>The middle of a dot. <paramref name="front"/>: the middle of the lot's edge at the sidewalk. <paramref name="street"/>: the unit
        /// vector from there to the street. Nine tenths of the dot lie outside the lot, so the building does not hide it.</summary>
        public static float2 DotAt(float2 front, float2 street, float dotM) => front + 0.4f * dotM * street;
    }
}
