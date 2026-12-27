// The frames of the snow load's count (SkiHazardSystem.Reach.cs). SkiHazardSystem itself updates every 256 frames, too seldom for work in
// small parts. This system gives the count a slice every 16 frames and lists the city around the slide in a job on its own Dependency.
// Nothing to count: one test per update. Saved: nothing. Scheduling: GameSimulation, after SkiHazardSystem.

using System.Collections.Generic;
using Game;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLoadCountSystem : GameSystemBase
    {
        public const int Interval = 16;   // more than the simulation steps of one drawn frame: two slices never share one

        private SkiHazardSystem m_Hazards;
        private EntityTypeHandle m_EntityType;
        private ComponentTypeHandle<Game.Objects.Transform> m_TransformType;
        private ComponentTypeHandle<Game.Net.Curve> m_CurveType;
        private NativeList<SlideReachBurst.Spot> m_Spots;
        private NativeList<SlideReachBurst.Line> m_Lines;
        private NativeArray<int> m_BuildingsSeen, m_EdgesSeen;
        private JobHandle m_Job;

        /// <summary>The city's size at the last list, for the cost line.</summary>
        internal int CityBuildings { get; private set; }
        internal int CityEdges { get; private set; }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => Interval;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Hazards = World.GetOrCreateSystemManaged<SkiHazardSystem>();
            m_EntityType = GetEntityTypeHandle();
            m_TransformType = GetComponentTypeHandle<Game.Objects.Transform>(isReadOnly: true);
            m_CurveType = GetComponentTypeHandle<Game.Net.Curve>(isReadOnly: true);
            m_Spots = new NativeList<SlideReachBurst.Spot>(256, Allocator.Persistent);
            m_Lines = new NativeList<SlideReachBurst.Line>(256, Allocator.Persistent);
            m_BuildingsSeen = new NativeArray<int>(1, Allocator.Persistent);
            m_EdgesSeen = new NativeArray<int>(1, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            m_Job.Complete();
            m_Spots.Dispose();
            m_Lines.Dispose();
            m_BuildingsSeen.Dispose();
            m_EdgesSeen.Dispose();
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiLoadCountSystem), perfT0);
        }

        private void OnUpdateBody() => m_Hazards.CountTick(this);   // it catches its own faults

        /// <summary>Starts the lists of the buildings in one box and of the edges in the other. Only from CountTick.</summary>
        internal void Ask(float2 lo, float2 hi, float2 edgeLo, float2 edgeHi)
        {
            m_Job.Complete();   // perf-sync-ok: the list of a dropped count: its job ran 16 or more frames ago
            m_Spots.Clear();
            m_Lines.Clear();
            m_BuildingsSeen[0] = m_EdgesSeen[0] = 0;
            m_EntityType.Update(this);
            m_TransformType.Update(this);
            m_CurveType.Update(this);
            JobHandle buildings = new SlideReachBurst.Buildings
            {
                EntityType = m_EntityType, TransformType = m_TransformType, Lo = lo, Hi = hi, Found = m_Spots, Seen = m_BuildingsSeen,
            }.Schedule(m_Hazards.CityBuildings, Dependency);
            var edges = new SlideReachBurst.Edges { EntityType = m_EntityType, CurveType = m_CurveType, Lo = edgeLo, Hi = edgeHi, Found = m_Lines, Seen = m_EdgesSeen };
            JobHandle roads = edges.Schedule(m_Hazards.CityRoads, Dependency);
            m_Job = JobHandle.CombineDependencies(buildings, edges.Schedule(m_Hazards.CityTracks, roads));
            Dependency = m_Job;
        }

        /// <summary>The lists that Ask started. False: the jobs still run.</summary>
        internal bool Take(List<SlideReachBurst.Spot> buildings, List<SlideReachBurst.Line> edges)
        {
            if (!m_Job.IsCompleted)
                return false;
            m_Job.Complete();   // perf-sync-ok: it has ended
            for (int i = 0; i < m_Spots.Length; i++)
                buildings.Add(m_Spots[i]);
            for (int i = 0; i < m_Lines.Length; i++)
                edges.Add(m_Lines[i]);
            CityBuildings = m_BuildingsSeen[0];
            CityEdges = m_EdgesSeen[0];
            return true;
        }
    }
}
