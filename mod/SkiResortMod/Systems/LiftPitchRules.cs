// LiftPitchRules: the ride pitch of a Loop lift (meters of loop per carrier riding) and what follows from it: people per hour and
// the line wait. Pure (no ECS): tests/LiftBatch PitchTests.
// One source. The line prefab's NetSubObjects m_Spacing = SkiCatalog SpacingM places the carriers: EvenSpacing spawns
// n = (int)(L_xz / m_Spacing - 0.5) per edge and row (SkiCatalog.EvenSpacingCount = Game.Objects.SubObjectSystem.cs:1798-1812 in 1.7.0f1),
// and ChairPinSystem rides every one of them evenly around the loop, so the live ride pitch is loop / carriers riding (RidePitchM).
// The hub (SkiResortStatsSystem), the day model (SkiDaySystem.LiftPeopleOf) and the line waits (SkiCarrierSystem.LiftNumbersAt,
// SkiRiderSystem.EntryWaitS) all read RidePitchM, so they cannot disagree. DesignSpacingM is only the fallback while a lift has no known
// loop; RP-2 pins it to the pitch SpacingM realizes on a straight course (CoursePitchM).
using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class LiftPitchRules
    {
        /// <summary>The waits for a lift of no known type: the old defaults (4 seats, 5 m/s, 12 m).</summary>
        public const int UnknownSeats = 4;
        public const float UnknownSpeedMps = 5f, UnknownPitchM = 12f;

        /// <summary>The ride pitch: <paramref name="loopM"/> / <paramref name="carriersRiding"/> when the loop is known and carries, else
        /// the type's DesignSpacingM (SpacingM when that is 0; 0 for no type or a Shuttle).</summary>
        public static float RidePitchM(int carriersRiding, double loopM, LiftTypeDef type)
        {
            if (carriersRiding > 0 && loopM > 0.0 && !double.IsInfinity(loopM))
                return (float)(loopM / carriersRiding);
            return FallbackPitchM(type);
        }

        /// <summary>RidePitchM of a loop with a speed of its own (<paramref name="speedMps"/>, 0 = the type's): the pitch that brings as many people
        /// per hour at the type's speed. Two loops at a mid station run a little beside it.</summary>
        public static float RidePitchM(int carriersRiding, double loopM, LiftTypeDef type, float speedMps)
        {
            float pitch = RidePitchM(carriersRiding, loopM, type);
            return type != null && speedMps > 0f && type.SpeedMps > 0f ? pitch * type.SpeedMps / speedMps : pitch;
        }

        /// <summary>The design pitch of a type: DesignSpacingM, else SpacingM, else 0.</summary>
        public static float FallbackPitchM(LiftTypeDef type) =>
            type == null ? 0f : type.DesignSpacingM > 0f ? type.DesignSpacingM : math.max(0f, type.SpacingM);

        /// <summary>The line wait in seconds for <paramref name="ridersAhead"/>. A Loop lift: riders over its seats per second at the ride
        /// pitch (<paramref name="pitchM"/>, 0 = the design pitch; SkiCarrierRules.LineWaitS). A Shuttle (the tram): riders over its people
        /// per hour at <paramref name="lengthM"/> (one way; SkiDayRules.LiftPeoplePerHour). A pitch of 0 would clamp to 1 m:
        /// 1,000 riders a second, a line that never waits.</summary>
        public static float LineWaitS(int ridersAhead, LiftTypeDef type, double lengthM, double pitchM)
        {
            int riders = math.max(0, ridersAhead);
            if (type == null)
                return SkiCarrierRules.LineWaitS(riders, UnknownSeats, UnknownSpeedMps, UnknownPitchM);
            if (type.Mover == MoverKind.Shuttle)
            {
                double perHour = SkiDayRules.LiftPeoplePerHour(type, math.max(0.0, lengthM));
                return perHour > 0.0 ? (float)(riders * 3600.0 / perHour) : 0f;
            }
            float pitch = pitchM > 0.0 && !double.IsInfinity(pitchM) ? (float)pitchM : FallbackPitchM(type);
            return SkiCarrierRules.LineWaitS(riders, type.SeatsPerCarrier, type.SpeedMps, pitch > 0f ? pitch : UnknownPitchM);
        }

        /// <summary>The capacity a complete lift is built for, people per hour, whatever the hour, the power or the snow: a printed map and
        /// the mountain's facts show it. <paramref name="livePerHour"/> is the number its carriers give (-1 while none are known, as before the
        /// mover's first pass); without it the type at its design pitch and <paramref name="lengthM"/>. -1 for no type.</summary>
        public static float RatedPerHour(LiftTypeDef type, float livePerHour, double lengthM)
        {
            if (livePerHour > 0f && !float.IsInfinity(livePerHour))
                return livePerHour;
            double design = SkiDayRules.LiftPeoplePerHour(type, lengthM);
            return design > 0.0 ? (float)design : -1f;
        }

        // ------------------------------------------------------------ the course model (the design pitch, RP-2)

        /// <summary>The terminal runs of a Loop type, base + top, anchor to wheel (m): FG 7.2 + 5.0, DQ 20.6 + 17.6 (SkiDQ*StationA
        /// manifests), gondola 20.4 + 17.4, T-bar 3.26 + 2.28. Each lane runs through both terminals (CourseLoopM counts them twice). 0 for another type.</summary>
        public static double TerminalRunsM(string typeId)
        {
            switch (typeId)
            {
                case SkiCatalog.FixedGrip.Id: return 7.2 + 5.0;
                case "detachable": return 20.6 + 17.6;
                case "gondola": return 20.4 + 17.4;
                case "tbar": return 3.26 + 2.28;
                default: return 0.0;
            }
        }

        /// <summary>The edges a straight course of <paramref name="planLengthM"/> splits into: k = ceil((L - 0.16) / MaxPylon)
        /// (CourseSplitSystem.cs:3493 in 1.6.0f1), at least 1. 0 for a bad length.</summary>
        public static int CourseEdges(LiftTypeDef type, double planLengthM)
        {
            if (type == null || !(planLengthM > 0.0) || double.IsInfinity(planLengthM) || !(type.Envelope.MaxPylonM > 0f))
                return 0;
            return math.max(1, (int)Math.Ceiling((planLengthM - 0.16) / type.Envelope.MaxPylonM));
        }

        /// <summary>The carriers a straight course spawns: 2 rows (both lanes) x k edges x EvenSpacingCount(L / k, SpacingM).</summary>
        public static int CourseCarriers(LiftTypeDef type, double planLengthM)
        {
            int k = CourseEdges(type, planLengthM);
            return k > 0 ? 2 * k * SkiCatalog.EvenSpacingCount((float)(planLengthM / k), type.SpacingM) : 0;
        }

        /// <summary>The loop of a straight course: both chains, the two bullwheel turns (2 pi x gauge) and the terminal runs on both lanes.</summary>
        public static double CourseLoopM(LiftTypeDef type, double lengthM) =>
            type == null ? 0.0 : 2.0 * math.max(0.0, lengthM) + 2.0 * Math.PI * type.GaugeHalfM + 2.0 * TerminalRunsM(type.Id);

        /// <summary>The ride pitch on a straight flat course of <paramref name="lengthM"/> (CourseLoopM / CourseCarriers), 0 when it spawns
        /// none.</summary>
        public static double CoursePitchM(LiftTypeDef type, double lengthM)
        {
            int n = CourseCarriers(type, lengthM);
            return n > 0 ? CourseLoopM(type, lengthM) / n : 0.0;
        }

        // ------------------------------------------------------------ the load-time respace (LiftRespaceSystem)

        /// <summary>Whether an edge must re-place its carriers: it holds <paramref name="carriersOnEdge"/> objects of its EvenSpacing rows,
        /// the prefab wants <paramref name="expected"/> (the sum of EvenSpacingCount over those rows at the edge's plan length). A saved edge
        /// keeps the carriers placed at the spacing of its day until something re-places them; any difference re-places.</summary>
        public static bool NeedsRespace(int carriersOnEdge, int expected) => carriersOnEdge >= 0 && expected >= 0 && carriersOnEdge != expected;

        /// <summary>Whether the chair mover warns that a loop carries more than it holds at the catalog spacing. Not while the load's
        /// re-space is still settling (<paramref name="respaceSettling"/>: LiftRespaceSystem has not compared the sections yet, or the engine
        /// is still deleting what it re-placed): an old save's sections carry their old, denser count until then, and the re-space trims
        /// them once (a 1.0.5 save: "92 carriers, more than its 876 m loop holds (79)", then 736 -> 508 re-placed, no warning on the next
        /// load). After it, more than <paramref name="holds"/> means the line prefab drifted below the catalog.</summary>
        public static bool SpacingWarnDue(bool respaceSettling, int carriers, long holds) => !respaceSettling && carriers > holds;
    }
}
