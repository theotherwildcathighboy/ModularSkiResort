// What the map's slides read of the avalanche map: its paths, the heights they were walked on, and everything that stands in the path of
// one slide (SkiMapSlideSystem asks; the danger map's own job answers, so the map and the slide agree). One question at a time. It is
// scheduled with the map's update, which runs in a paused game too, and nobody waits for it: ReachDone says when it is there.

using System;
using System.Collections.Generic;
using Game.Citizens;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One thing in a slide's path.</summary>
    internal struct MapSlideHit
    {
        public Entity Entity, Prefab;   // Prefab: a building's
        public int Slide;               // the index in the question's list
        public byte Kind;               // an AvalancheZone bit, 0: a path or another line
        public byte Size;               // the size that arrives there
        public float Force, AlongM;     // a building: MapSlideRules.Force at its worst place, and how far down the path that is
    }

    public sealed partial class SkiAvalancheMapSystem
    {
        /// <summary>The ski areas' ground and the hit lists of one job.</summary>
        private sealed class OwnLists
        {
            public NativeList<OwnStretch> Ground;
            public NativeHashSet<Entity> Buildings, Hit;
            public NativeList<MapSlideHit> Hits;

            public static OwnLists Take(IMapSlideHost host)
            {
                var ground = new List<OwnStretch>();
                var buildings = new List<Entity>();
                host?.OwnGround(ground, buildings);
                var o = new OwnLists
                {
                    Ground = new NativeList<OwnStretch>(math.max(1, ground.Count), Allocator.Persistent), Buildings = new NativeHashSet<Entity>(math.max(1, buildings.Count), Allocator.Persistent),
                    Hit = new NativeHashSet<Entity>(16, Allocator.Persistent), Hits = new NativeList<MapSlideHit>(16, Allocator.Persistent),
                };
                foreach (OwnStretch s in ground)
                    o.Ground.Add(s);
                foreach (Entity b in buildings)
                    o.Buildings.Add(b);
                return o;
            }

            public void Dispose()
            {
                Ground.Dispose();
                Buildings.Dispose();
                Hit.Dispose();
                Hits.Dispose();
            }
        }

        private EntityQuery m_InsideQuery;
        private ComponentTypeHandle<CurrentBuilding> m_InsideType;

        private AvalancheZone[] m_Asked;        // the question; null: none
        private float3[] m_AskedPoints;
        private SlideRow[] m_AskedRows;
        private bool m_ReachRuns, m_ReachThere;
        private JobHandle m_ReachJob;
        private OwnLists m_ReachOwn;
        private NativeArray<AvalancheZone> m_ReachZones;
        private NativeArray<float3> m_ReachPoints;
        private NativeArray<SlideRow> m_ReachRows, m_NoRows;   // the asked slides' snow; none (a job needs an array)
        private NativeArray<int> m_ReachExposed;
        private NativeHashSet<Entity> m_Inside;

        private void CreateReach()
        {
            m_InsideQuery = GetEntityQuery(ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<CurrentBuilding>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_InsideType = GetComponentTypeHandle<CurrentBuilding>(true);
            m_NoRows = new NativeArray<SlideRow>(0, Allocator.Persistent);
        }

        /// <summary>There are paths (after the first scan of a load, about a second with the option on).</summary>
        internal bool Ready => m_Has && !m_Disabled;

        /// <summary>Moves with every scan.</summary>
        internal int Revision => m_Scans;

        internal int ZoneCount => m_Has ? m_Zones.Length : 0;

        internal AvalancheZone ZoneAt(int i) => m_Zones[i];

        /// <summary>How far a place lies from the center line of a path (m).</summary>
        internal float DistanceTo(in AvalancheZone z, float2 at)
        {
            float d2 = float.PositiveInfinity;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
                d2 = math.min(d2, HazardSlideRules.PointSegDist2(at, m_Points[i].xz, m_Points[i + 1].xz));
            return math.sqrt(d2);
        }

        private struct GroundGrid : IZoneGrid
        {
            public NativeArray<float> H;
            public float Height(int cell) => H[cell];
            public byte Flags(int cell) => 0;
            public void SetFlags(int cell, byte flags) { }
            public int Order(int i) => 0;
            public void SetOrder(int i, int cell) { }
            public void AddZone(in AvalancheZone zone) { }
            public void AddPoint(float3 p) { }
        }

        /// <summary>The ground of the last scan, as its paths were walked. Not to keep past the next update.</summary>
        internal Func<float2, float> Ground()
        {
            var g = new GroundGrid { H = m_Ground };
            return p => AvalancheZoneRules.HeightAt(ref g, p);
        }

        /// <summary>A question waits for its answer, or the answer for its reader.</summary>
        internal bool Asked => m_Asked != null;

        /// <summary>Asks what stands in the snow of <paramref name="slides"/> (MapSlideRules.Lay put their points into
        /// <paramref name="points"/>, Cover their snow into <paramref name="rows"/>). False while another question runs.</summary>
        internal bool AskReach(List<AvalancheZone> slides, List<float3> points, List<SlideRow> rows)
        {
            if (!Ready || m_Asked != null || slides.Count == 0)
                return false;
            m_Asked = slides.ToArray();
            m_AskedPoints = points.ToArray();
            m_AskedRows = rows.ToArray();
            return true;
        }

        private void StepReach()
        {
            if (m_Asked == null || m_ReachThere || !m_Has)
                return;
            if (m_ReachRuns)
            {
                if (!m_ReachJob.IsCompleted)
                    return;
                m_ReachJob.Complete();
                m_ReachThere = true;
                return;
            }
            m_ReachOwn = OwnLists.Take(MapSlideHost.Current);
            m_ReachZones = new NativeArray<AvalancheZone>(m_Asked, Allocator.Persistent);
            m_ReachPoints = new NativeArray<float3>(m_AskedPoints, Allocator.Persistent);
            m_ReachRows = new NativeArray<SlideRow>(m_AskedRows, Allocator.Persistent);
            m_ReachExposed = new NativeArray<int>(6, Allocator.Persistent);
            m_Inside = new NativeHashSet<Entity>(16, Allocator.Persistent);
            m_ReachRuns = true;
            ExposeJob job = m_Lookups;
            job.Zones = m_ReachZones;
            job.From = 0;
            job.To = m_ReachZones.Length;
            job.Points = m_ReachPoints;
            job.Rows = m_ReachRows;
            job.Heights = m_Ground;
            job.Exposed = m_ReachExposed;
            job.List = true;
            Schedule(ref job, m_ReachOwn);
            m_InsideType.Update(this);
            m_ReachJob = new InsideJob { At = m_InsideType, Hit = m_ReachOwn.Hit, Inside = m_Inside }.Schedule(m_InsideQuery, Dependency);
            Dependency = m_ReachJob;
        }

        /// <summary>True once the answer is there; it is handed over once. <paramref name="slides"/>: the asked slides with Exposed, Arrives and
        /// Own; <paramref name="inside"/>: the buildings among <paramref name="hits"/> with a person inside.</summary>
        internal bool ReachDone(List<AvalancheZone> slides, List<MapSlideHit> hits, HashSet<Entity> inside)
        {
            if (!m_ReachThere)
                return false;
            slides.Clear();
            hits.Clear();
            inside.Clear();
            for (int i = 0; i < m_ReachZones.Length; i++)
                slides.Add(m_ReachZones[i]);
            for (int i = 0; i < m_ReachOwn.Hits.Length; i++)
                hits.Add(m_ReachOwn.Hits[i]);
            foreach (Entity e in m_Inside)
                inside.Add(e);
            EndReach(false);
            return true;
        }

        /// <summary>Frees the question's memory. <paramref name="askAgain"/>: one that still runs starts again with the new heights.</summary>
        private void EndReach(bool askAgain)
        {
            if (askAgain && m_ReachThere)
                return;   // its answer no longer needs the heights
            if (m_ReachRuns)
            {
                m_ReachJob.Complete();
                m_ReachOwn.Dispose();
                m_ReachZones.Dispose();
                m_ReachPoints.Dispose();
                m_ReachRows.Dispose();
                m_ReachExposed.Dispose();
                m_Inside.Dispose();
                m_ReachOwn = null;
            }
            m_ReachRuns = m_ReachThere = false;
            if (!askAgain)
            {
                m_Asked = null;
                m_AskedPoints = null;
                m_AskedRows = null;
            }
        }
    }
}
