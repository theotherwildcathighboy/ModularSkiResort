// StationDeckRules: the walking surfaces of the lift stations that stand over the terrain. The heights the mod samples are the terrain's,
// so whoever stands on a deck needs these numbers. They are the models' (the manifests' M7 surfaces; LiftBatch GR115-DECK reads them).
// - The base: the deck at the load line. The riders at the load gate stand on it (SkiRiderSystem.Gate.cs).
// - The top: the crest at the unload line. The riders ski off it (SkiCarrierSystem's MoveJob).
// Heights are over the station's origin. The load frame: x across the lane, + to the loading side, z along the travel, uphill.
// Pure: System + Unity.Mathematics. Engine notes: EngineNotes/SkiRiderSystem.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class StationDeckRules
    {
        /// <summary>Fixed grip: the timber deck 0.80 m high with its 0.03 m carpet, 2.4 m wide about the lane.</summary>
        public const float FixedGripLoadDeckM = 0.83f, FixedGripLoadHalfM = 1.20f;
        /// <summary>Detachable: the concrete slab under the whole terminal. Its loading side ends 5.5 m from the axis, the lane is at 2.6 m.</summary>
        public const float DetachableLoadDeckM = 0.30f, DetachableLoadHalfM = 2.90f;
        /// <summary>A rider coming from the line climbs onto the deck over this last stretch before its edge, m.</summary>
        public const float ClimbM = 1f;

        /// <summary>The deck's height at the load line of this lift's base, 0 = its riders stand on the terrain.</summary>
        public static float LoadDeckM(string liftId) => liftId == "fixedGrip" ? FixedGripLoadDeckM : liftId == "detachable" ? DetachableLoadDeckM : 0f;

        /// <summary>The deck's half width about the loading lane, m.</summary>
        public static float LoadHalfM(string liftId) => liftId == "fixedGrip" ? FixedGripLoadHalfM : liftId == "detachable" ? DetachableLoadHalfM : 0f;

        /// <summary>Whether the line's head stands beside its station's origin, where the deck is (both in plan). On a line that bends near
        /// its base, or at a station moved off its line, the load point is elsewhere (SkiLiftDayRules.FindLoadPoint): on the terrain.</summary>
        public static bool HeadAtDeck(string liftId, float2 station, float2 head) =>
            LoadDeckM(liftId) > 0f && math.distance(station, head) <=
            (liftId == "fixedGrip" ? SkiLiftDayRules.FixedGripLaneXM : SkiLiftDayRules.DetachableLaneXM) + HeadSlackM;

        /// <summary>HeadAtDeck: this much past the loading lane still counts, m.</summary>
        public const float HeadSlackM = 1f;

        /// <summary>The height a gate place stands at: the deck over the station's origin, or the terrain where that is higher.</summary>
        public static float GateY(string liftId, float stationY, float terrainY)
        {
            float deck = LoadDeckM(liftId);
            return deck > 0f ? math.max(stationY + deck, terrainY) : terrainY;
        }

        // ---- the fixed grip's top, prefab-local z (the line comes from -z, the unload line is z 0)

        /// <summary>The crest under the unload line, its ends along z, the toe of the up-ramp before it and the end of the run-out past it, m.</summary>
        public const float CrestM = 1f, CrestFromZ = -1.10f, CrestToZ = 1.30f, RampToeZ = -3.85f, RunoutToZ = 5.30f;
        /// <summary>A skier leaves the crest at its height for this long and comes down to the snow over this much more, m of its glide.</summary>
        public const float StepOffHoldM = 2.7f, StepOffFallM = RunoutToZ - CrestToZ;

        /// <summary>The height a rider gets off at, over the top station's origin, at prefab-local <paramref name="z"/>. 0 = the terrain.</summary>
        public static float UnloadDeckM(string liftId, float z)
        {
            if (liftId != "fixedGrip")
                return 0f;
            return CrestM * math.min(math.saturate((z - RampToeZ) / (CrestFromZ - RampToeZ)), math.saturate((RunoutToZ - z) / StepOffFallM));
        }

        /// <summary>What is left of a step off <paramref name="deckM"/> over the terrain after <paramref name="glidedM"/> m of the glide, m.</summary>
        public static float StepOffLift(float deckM, float glidedM) => deckM * math.saturate((StepOffHoldM + StepOffFallM - glidedM) / StepOffFallM);

        /// <summary>The share of the climb onto the deck done at <paramref name="x"/> m from the lane: 0 on the ground, 1 on the deck.</summary>
        public static float Climb(float x, float halfM) => math.saturate((halfM + ClimbM - math.abs(x)) / ClimbM);
    }
}
