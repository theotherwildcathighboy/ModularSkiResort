// LodgeWalkRules - the pure part of LodgeWalkSystem. The game joins an access marker to a guest area only within 10 m
// (Game.Routes/WaypointConnectionSystem.cs, 1.7.0f1 decompile). The Grand Lodge's front guest area of 1.1.0 ends 15 m behind the front
// markers, so no pedestrian route reaches the lodge. The shape here keeps that area and adds a narrow walk toward the street.
// Host tests: BuildingBatch LW1-LW5. No saved field, no layout change.

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class LodgeWalkRules
    {
        /// <summary>The lodge with the fault (SkiCatalog.Names, shipped name, frozen).</summary>
        internal const string LodgeName = "SkiLodgeGrand";

        /// <summary>The game's search range from an access marker to an area, meters.</summary>
        internal const float LinkRangeM = 10f;

        /// <summary>The front access markers of the prefab, building space.</summary>
        internal const float MarkerX = 4f, MarkerZ = 39.2f;

        /// <summary>The walk: half width and street end, building space. Narrow, so few guests stop on it.</summary>
        internal const float WalkHalfWidth = 0.6f, WalkEndZ = 35f;

        /// <summary>The front area as shipped in 1.1.0: x -14..14, z 22.6..24.2.</summary>
        internal const float HalfWidth = 14f, BackZ = 22.6f, FrontZ = 24.2f;

        private const float ToleranceM = 0.3f;

        /// <summary>True for exactly the 1.1.0 front area. The rear area, the 1.0 front area (z 31..34, linked) and a repaired area all
        /// read false, so the repair is one-time without a saved field.</summary>
        internal static bool IsCutOffFront(float3[] nodes)
        {
            if (nodes == null || nodes.Length != 4)
                return false;
            foreach (float3 n in nodes)
            {
                bool x = Math.Abs(Math.Abs(n.x) - HalfWidth) <= ToleranceM;
                bool z = Math.Abs(n.z - BackZ) <= ToleranceM || Math.Abs(n.z - FrontZ) <= ToleranceM;
                if (!x || !z)
                    return false;
            }
            return true;
        }

        /// <summary>The front area with the walk, building space, in the node order of the shipped area.</summary>
        internal static float3[] WithWalk(float y) => new[]
        {
            new float3(HalfWidth, y, BackZ), new float3(-HalfWidth, y, BackZ), new float3(-HalfWidth, y, FrontZ),
            new float3(-WalkHalfWidth, y, FrontZ), new float3(-WalkHalfWidth, y, WalkEndZ),
            new float3(WalkHalfWidth, y, WalkEndZ), new float3(WalkHalfWidth, y, FrontZ), new float3(HalfWidth, y, FrontZ),
        };
    }
}
