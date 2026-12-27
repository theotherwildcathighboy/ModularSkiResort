// The buildings and the road and track edges in the box around a slide, listed by Burst read jobs. A class of its own: a layout-guard
// fallback owner, not a system. SkiLoadCountSystem schedules them, so the main thread copies no list of the city and waits for no job.
// The box tests are the ones of the slide itself (HazardSlideRules.InBox, CurveInBox). When a game patch resizes one of the structs
// (GameLayoutGuardSystem.BurstOk is false), the count copies the city on the main thread as a real slide does.

using Colossal.Mathematics;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class SlideReachBurst
    {
        /// <summary>A building whose center lies in the box.</summary>
        internal struct Spot
        {
            public Entity Building;
            public float3 At;
            public quaternion Turn;
        }

        /// <summary>A road or track edge whose control points touch the box.</summary>
        internal struct Line
        {
            public Entity Edge;
            public Bezier4x3 Curve;
        }

        /// <summary>Seen[0] = the buildings of the city.</summary>
        [BurstCompile]
        internal struct Buildings : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<Game.Objects.Transform> TransformType;
            public float2 Lo, Hi;
            public NativeList<Spot> Found;
            public NativeArray<int> Seen;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> buildings = chunk.GetNativeArray(EntityType);
                NativeArray<Game.Objects.Transform> places = chunk.GetNativeArray(ref TransformType);
                Seen[0] += buildings.Length;
                for (int i = 0; i < buildings.Length; i++)
                    if (HazardSlideRules.InBox(places[i].m_Position.xz, Lo, Hi))
                        Found.Add(new Spot { Building = buildings[i], At = places[i].m_Position, Turn = places[i].m_Rotation });
            }
        }

        /// <summary>Seen[0] = the edges of the city.</summary>
        [BurstCompile]
        internal struct Edges : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<Game.Net.Curve> CurveType;
            public float2 Lo, Hi;
            public NativeList<Line> Found;
            public NativeArray<int> Seen;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> edges = chunk.GetNativeArray(EntityType);
                NativeArray<Game.Net.Curve> curves = chunk.GetNativeArray(ref CurveType);
                Seen[0] += edges.Length;
                for (int i = 0; i < edges.Length; i++)
                {
                    Bezier4x3 b = curves[i].m_Bezier;
                    if (HazardSlideRules.CurveInBox(b.a.xz, b.b.xz, b.c.xz, b.d.xz, Lo, Hi))
                        Found.Add(new Line { Edge = edges[i], Curve = b });
                }
            }
        }
    }
}
