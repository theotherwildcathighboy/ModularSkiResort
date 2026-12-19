// TrackSweepBurst: the load sweep of SkiHazardSystem (SkiHazardSystem.Tracks.cs, SweepTracks) as a Burst read job, in a class of its own
// (a layout-guard fallback owner, not a system). The sweep looks at every road, train and tram edge of the city for a lane at exactly half
// its composition speed (our debris mark, HazardWorldRules.AtDebrisSpeed). Through EntityManager that is a city walk on the first update of
// a load: a Composition read, the SubLane buffer and a TrackLane read per edge, each a sync point (35 to 46 ms on a huge 4-core city).
// Here one job walks the edges on the system's Dependency and lists the lanes to put back; the main thread takes the list at
// the system's next update (SystemBase completes the last Dependency before every update) and writes those lanes (none on almost every
// load). When a game patch resizes one of these structs (GameLayoutGuardSystem.BurstOk is false), SweepTracks runs the managed walk.

using Game.Net;
using RoadComposition = Game.Prefabs.RoadComposition;
using TrackComposition = Game.Prefabs.TrackComposition;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrackLane = Game.Net.TrackLane;

namespace SkiResortMod.Systems
{
    internal static class TrackSweepBurst
    {
        /// <summary>One lane to put back: the lane and its composition's full speed.</summary>
        internal struct Hit
        {
            public Entity Lane;
            public Entity Edge;
            public float Full;
        }

        /// <summary>Counts[0] = edges without a resolved composition (the sweep retries), Counts[1] = edges walked.</summary>
        [BurstCompile]
        internal struct Job : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<Composition> CompositionType;
            [ReadOnly] public BufferTypeHandle<Game.Net.SubLane> SubLaneType;
            [ReadOnly] public ComponentLookup<TrackComposition> TrackCompositions;
            [ReadOnly] public ComponentLookup<RoadComposition> RoadCompositions;
            [ReadOnly] public ComponentLookup<TrackLane> TrackLanes;
            public NativeList<Hit> Hits;
            public NativeArray<int> Counts;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> edges = chunk.GetNativeArray(EntityType);
                NativeArray<Composition> comps = chunk.GetNativeArray(ref CompositionType);
                BufferAccessor<Game.Net.SubLane> subs = chunk.GetBufferAccessor(ref SubLaneType);
                for (int i = 0; i < edges.Length; i++)
                {
                    Counts[1]++;
                    // CompositionSpeed (SkiHazardSystem.Tracks.cs), the same order: the track composition first, then the road's
                    float full = 0f;
                    Entity c = comps[i].m_Edge;
                    if (c != Entity.Null)
                    {
                        if (TrackCompositions.TryGetComponent(c, out TrackComposition tc))
                            full = tc.m_SpeedLimit;
                        else if (RoadCompositions.TryGetComponent(c, out RoadComposition rc))
                            full = rc.m_SpeedLimit;
                    }
                    if (!(full > 0f))
                    {
                        Counts[0]++;
                        continue;
                    }
                    DynamicBuffer<Game.Net.SubLane> lanes = subs[i];
                    for (int j = 0; j < lanes.Length; j++)
                    {
                        Entity lane = lanes[j].m_SubLane;
                        if (TrackLanes.TryGetComponent(lane, out TrackLane tl) && HazardWorldRules.AtDebrisSpeed(tl.m_SpeedLimit, full))
                            Hits.Add(new Hit { Lane = lane, Edge = edges[i], Full = full });
                    }
                }
            }
        }
    }
}
