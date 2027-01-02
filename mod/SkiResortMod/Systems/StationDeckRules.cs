// StationDeckRules: the walking surfaces of the lift stations that stand over the terrain. The heights the mod samples are the terrain's,
// so whoever stands on a deck needs these numbers. They are the models' (the manifests' M7 surfaces; LiftBatch GR115-DECK reads them).
// - The base: the deck at the load line. The riders at the load gate stand on it (SkiRiderSystem.Gate.cs).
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

        /// <summary>The height a gate place stands at: the deck over the station's origin, or the terrain where that is higher.</summary>
        public static float GateY(string liftId, float stationY, float terrainY)
        {
            float deck = LoadDeckM(liftId);
            return deck > 0f ? math.max(stationY + deck, terrainY) : terrainY;
        }

        /// <summary>The share of the climb onto the deck done at <paramref name="x"/> m from the lane: 0 on the ground, 1 on the deck.</summary>
        public static float Climb(float x, float halfM) => math.saturate((halfM + ClimbM - math.abs(x)) / ClimbM);
    }
}
