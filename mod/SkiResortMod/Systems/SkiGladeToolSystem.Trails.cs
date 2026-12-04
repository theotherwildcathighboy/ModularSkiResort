// SkiGladeToolSystem, trail half (1.1, PLAN-1.1 T2c: "the glade tool creates glades on trails"). A trail is a prefab-less entity with no
// Area, Node, Triangle or Geometry, and the tool's raycast never hits it (it is no area). So the hover finds a trail by the point scan,
// and every geometry read of the tool has a trail branch here:
//   * the ring = the trail's outline (RunSourceRules.TrailRing through TrailSystem.RunSource) at the terrain heights, the triangles = the
//     strip between the two walls (two per segment: the area Triangle buffer's role), the bounds = the ring's;
//   * a cat-track trail is a foreign surface with the cat-track reason (no glade on a cat track, 601), like a cat-track run area;
//   * the planted trees are tagged with the trail entity (SkiRunTreeMember.m_Run, SkiGladeTagSystem is component-agnostic), so the census,
//     the name trait and the delete cascade (SkiGladeCleanupSystem: deleted trails) work on the trail entity as on an area.
// Main thread only (EntityManager reads), like the rest of the tool.

using Colossal.Mathematics;
using Game.Common;
using Game.Tools;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiGladeToolSystem
    {
        private TrailSystem m_TrailSystem;

        private TrailSystem Trails => m_TrailSystem ?? (m_TrailSystem = World.GetOrCreateSystemManaged<TrailSystem>());

        /// <summary>Any trail entity (live or not). The trail reads stay in this file: the main file destroys its definitions (TRAILDEL).</summary>
        private bool IsTrailEntity(Entity e) => e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<SkiTrail>(e);

        /// <summary>A live trail of ours (any kind).</summary>
        private bool IsOurTrail(Entity e)
        {
            return e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<SkiTrail>(e) &&
                   EntityManager.HasBuffer<SkiTrailPoint>(e) && !EntityManager.HasComponent<Deleted>(e) &&
                   !EntityManager.HasComponent<Temp>(e);
        }

        /// <summary>A trail a glade can be planned on: any live trail but a cat track or a bowl (T4: a bowl's outline is no two-wall strip,
        /// so TryTrailGeometry's triangles do not fit it; a tree island in a bowl is a hole in its mask instead).</summary>
        private bool IsGladeTrail(Entity e)
        {
            return IsOurTrail(e) && EntityManager.GetComponentData<SkiTrail>(e).m_Kind != TrailRules.TrailBowl &&
                   Trails.RunSource.TryGet(e, out RunSourceView v) && !v.Features.IsCatTrack && v.Outline != null;
        }

        /// <summary>A run the tool plans on: a run area of a glade-able prefab, or a glade-able trail.</summary>
        private bool IsGladeSubject(Entity e) => IsOurRunPrefabArea(e) || IsGladeTrail(e);

        /// <summary>The trail's ring (x, terrain y, z), strip triangles and bounds. False with a reason for a trail without an outline.</summary>
        private bool TryTrailGeometry(Entity trail, out float3[] ring, out int3[] triangles, out Bounds3 bounds, out string why)
        {
            ring = null;
            triangles = null;
            bounds = default;
            why = null;
            if (!Trails.RunSource.TryGet(trail, out RunSourceView v) || v.Outline == null || v.Outline.Length < 4)
            {
                why = "trail without an outline";
                return false;
            }
            int m = v.Outline.Length, n = m / 2;
            ring = new float3[m];
            float3 lo = new float3(float.PositiveInfinity), hi = new float3(float.NegativeInfinity);
            for (int k = 0; k < m; k++)
            {
                float y = v.OutlineY != null && k < v.OutlineY.Length ? v.OutlineY[k] : 0f;
                ring[k] = new float3(v.Outline[k].x, y, v.Outline[k].y);
                lo = math.min(lo, ring[k]);
                hi = math.max(hi, ring[k]);
            }
            // Left wall i = 0..n-1 (top to bottom), right wall at 2n-1-i: segment i gives (L_i, L_i+1, R_i) and (L_i+1, R_i+1, R_i).
            triangles = new int3[2 * (n - 1)];
            for (int i = 0; i < n - 1; i++)
            {
                int l0 = i, l1 = i + 1, r0 = m - 1 - i, r1 = m - 2 - i;
                triangles[2 * i] = new int3(l0, l1, r0);
                triangles[2 * i + 1] = new int3(l1, r1, r0);
            }
            bounds = new Bounds3(lo, hi);
            return true;
        }

        /// <summary>Is p (plan) on the trail: inside its outline ring (even-odd, RunSourceRules.Inside).</summary>
        private bool TrailContainsPoint(Entity trail, float2 p)
        {
            return Trails.RunSource.TryGet(trail, out RunSourceView v) && v.Outline != null && RunSourceRules.Inside(v.Outline, p);
        }

        /// <summary>The trail half of PointScan: bound glade trails containing p (the planned one wins, else the lowest index), and a
        /// cat-track trail under p for its reason.</summary>
        private void PointScanTrails(float2 p, ref Entity bound, ref bool boundIsPlanned, ref Entity catTrack)
        {
            TrailRunSource trails = Trails.RunSource;
            int count = trails.Count;
            for (int i = 0; i < count && !boundIsPlanned; i++)
            {
                RunSourceView v = trails.Get(i);
                if (v.Outline == null || !RunSourceRules.Inside(v.Outline, p))
                    continue;
                Entity e = v.Run;
                if (v.Features.IsCatTrack)
                {
                    if (catTrack == Entity.Null || e.Index < catTrack.Index)
                        catTrack = e;
                    continue;
                }
                if (!m_Ownership.IsBound(e))
                    continue;   // an unbound trail is a paid orphan the sweep re-links: not plannable, and no area to name
                if (e == m_PlannedRun)
                {
                    bound = e;
                    boundIsPlanned = true;
                    return;
                }
                if (bound == Entity.Null || e.Index < bound.Index)
                    bound = e;
            }
        }

        /// <summary>The trail half of NearestBoundRun: bound trails and their ring-bounds distance to p.</summary>
        private void NearestBoundTrail(float2 p, ref int count, ref Entity nearest, ref float distance)
        {
            TrailRunSource trails = Trails.RunSource;
            int n = trails.Count;
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = trails.Get(i);
                if (v.Outline == null || v.Features.IsCatTrack || !m_Ownership.IsBound(v.Run))
                    continue;
                count++;
                float d = RunSourceRules.DistanceToRing(v.Outline, p);
                if (d < distance)
                {
                    distance = d;
                    nearest = v.Run;
                }
            }
        }

        /// <summary>The trail half of CollectExclusionRings: the rings of every other bound trail and every cat-track trail near ours (a
        /// glade belt must not plant on a neighboring trail or a groomer lane, DECISIONS 601).</summary>
        private void AddTrailExclusionRings(Entity run, Bounds2 near, List<float3[]> rings)
        {
            TrailRunSource trails = Trails.RunSource;
            int n = trails.Count;
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = trails.Get(i);
                if (v.Run == run || v.Outline == null || v.Outline.Length < 3 ||
                    !SkiGladePlanner.ExcludesGlade(v.Features.IsCatTrack, v.Features.IsCatTrack || m_Ownership.IsBound(v.Run)))
                    continue;
                float2 lo = new float2(float.PositiveInfinity), hi = new float2(float.NegativeInfinity);
                for (int k = 0; k < v.Outline.Length; k++)
                {
                    lo = math.min(lo, v.Outline[k]);
                    hi = math.max(hi, v.Outline[k]);
                }
                if (!MathUtils.Intersect(new Bounds2(lo, hi), near))
                    continue;
                var r = new float3[v.Outline.Length];
                for (int k = 0; k < r.Length; k++)
                    r[k] = new float3(v.Outline[k].x, v.OutlineY != null && k < v.OutlineY.Length ? v.OutlineY[k] : 0f, v.Outline[k].y);
                rings.Add(r);
            }
        }

        /// <summary>The trail half of RefreshCandidatesIfDue: every bound glade trail's ring as a candidate outline.</summary>
        private void AddTrailCandidates(ref int runs, ref int points, ref int bound)
        {
            TrailRunSource trails = Trails.RunSource;
            int n = trails.Count;
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = trails.Get(i);
                if (v.Outline == null || v.Features.IsCatTrack || !m_Ownership.IsBound(v.Run))
                    continue;
                bound++;
                int count = v.Outline.Length;
                if (count < 2)
                    continue;
                GrowKeep(ref m_CandidatePoints, points + count);
                GrowKeep(ref m_CandidateStarts, runs + 1);
                GrowKeep(ref m_CandidateCounts, runs + 1);
                for (int k = 0; k < count; k++)
                    m_CandidatePoints[points + k] = new float3(v.Outline[k].x,
                        v.OutlineY != null && k < v.OutlineY.Length ? v.OutlineY[k] : 0f, v.Outline[k].y);
                m_CandidateStarts[runs] = points;
                m_CandidateCounts[runs] = count;
                runs++;
                points += count;
            }
        }

        /// <summary>A trail's center (the unbound hover text's distance point).</summary>
        private bool TryTrailCenter(Entity trail, out float2 center)
        {
            center = default;
            if (!Trails.RunSource.TryGet(trail, out RunSourceView v))
                return false;
            center = v.Center;
            return true;
        }
    }
}
