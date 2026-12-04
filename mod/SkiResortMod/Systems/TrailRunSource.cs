// The two seams T2a hands on (1.1, PLAN-1.1 T2a; PLAN-1.1-CRITIQUE finding 1):
//   * ISpineSource for S1a (the ski carriers): TrailBufferSpine, a struct over a trail's SkiTrailPoint buffer (no managed allocation, so a
//     job can hold one), and TrailSpines.Of, a PolylineSpine per trail for main-thread readers. Contract: ISpineSource.cs.
//   * IRunSource for T2c (consumer parity): what a run consumer needs to know about "a run", whether an old run area or a trail. Every
//     consumer of today (hub capacity and ratings, the rating stamp, the gate cascade, snow, glade and gun members, the run labels,
//     DayRules) reads runs through SkiRunBinding + Area + the area geometry. T2c ports them, one by one, to IRunSource, with AreaRunSource
//     (the 1.0.x runs, T2c) and TrailRunSource (here) behind it. T2a ports NO consumer: this file only fixes the shape and backs the trail
//     half, so T2c can start from a tested trail side.
// RunSourceView carries the facts each consumer reads today, in meters and the run's own terms: the sign (gate) and the bind flags of
// SkiRunBinding, the features (groomed, snowmaking, lights, base kind), the rating band, the plan area (the capacity's base), length,
// vertical, top and bottom in plan, and open (not closed by the player; the snow and season gates stay with their systems).
// Main thread only (EntityManager reads); TrailRunSource rebuilds its views when TrailSystem.Version changes.

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A spine over a trail's SkiTrailPoint buffer (read-only, cm to m on the fly). Sample walks the segments from the top: O(n),
    /// no allocation. The buffer must outlive the struct (the usual DynamicBuffer rule).</summary>
    public struct TrailBufferSpine : ISpineSource
    {
        private readonly DynamicBuffer<SkiTrailPoint> m_Points;

        public TrailBufferSpine(DynamicBuffer<SkiTrailPoint> points)
        {
            m_Points = points;
            float len = 0f;
            for (int i = 1; i < points.Length; i++)
                len += math.distance(P(points[i - 1]), P(points[i]));
            LengthM = len;
        }

        public float LengthM { get; }

        public void Sample(float s, out float2 position, out float2 tangent, out float halfWidthM)
        {
            int n = m_Points.Length;
            if (n == 0)
            {
                position = tangent = float2.zero;
                halfWidthM = 0f;
                return;
            }
            if (n == 1)
            {
                position = P(m_Points[0]);
                tangent = float2.zero;
                halfWidthM = TrailRules.FromCm(m_Points[0].m_Width) * 0.5f;
                return;
            }
            s = math.clamp(s, 0f, LengthM);
            float at = 0f;
            for (int i = 1; i < n; i++)
            {
                float2 a = P(m_Points[i - 1]), b = P(m_Points[i]);
                float seg = math.distance(a, b);
                if (at + seg >= s || i == n - 1)
                {
                    float f = seg > 1e-6f ? math.saturate((s - at) / seg) : 0f;
                    position = math.lerp(a, b, f);
                    tangent = SpineMath.Tangent(a, b);
                    halfWidthM = math.lerp(TrailRules.FromCm(m_Points[i - 1].m_Width), TrailRules.FromCm(m_Points[i].m_Width), f) * 0.5f;
                    return;
                }
                at += seg;
            }
            position = P(m_Points[n - 1]);
            tangent = float2.zero;
            halfWidthM = 0f;
        }

        private static float2 P(SkiTrailPoint p) => new float2(TrailRules.FromCm(p.m_X), TrailRules.FromCm(p.m_Z));
    }

    /// <summary>Managed spines for main-thread readers.</summary>
    public static class TrailSpines
    {
        /// <summary>The trail's spine as a PolylineSpine (arc table built once), or null when the entity is not a live trail.</summary>
        public static ISpineSource Of(EntityManager em, Entity trail)
        {
            if (trail == Entity.Null || !em.Exists(trail) || !em.HasBuffer<SkiTrailPoint>(trail))
                return null;
            TrailShape s = TrailSystem.ShapeOf(em.GetBuffer<SkiTrailPoint>(trail, true));
            return s.Count >= 2 ? new PolylineSpine(s) : null;
        }
    }

    /// <summary>What a run consumer reads about one run (an area run or a trail). See the file header.</summary>
    public struct RunSourceView
    {
        /// <summary>The run entity: the area for a 1.0.x run, the trail entity for a trail.</summary>
        public Entity Run;
        /// <summary>SkiRunBinding.m_Gate (Null = no sign) and m_Flags.</summary>
        public Entity Gate;
        public byte BindFlags;
        public RunFeatures Features;
        /// <summary>True for a trail (SkiTrail), false for an area run.</summary>
        public bool IsTrail;
        /// <summary>The rating band (the steepest window for a trail; the run classifier for an area).</summary>
        public SlopeBand Band;
        public float AreaM2, LengthM, VerticalM;
        /// <summary>Plan positions of the top and the bottom (m).</summary>
        public float2 Top, Bottom;
        /// <summary>Not closed by the player.</summary>
        public bool Open;
    }

    /// <summary>The run seam of T2c (consumer parity). TrailRunSource backs it for trails; AreaRunSource (T2c) for the 1.0.x runs.</summary>
    public interface IRunSource
    {
        /// <summary>Changes whenever a run of this source was added, removed or changed (consumers rebuild their caches on a change).</summary>
        int Version { get; }
        int Count { get; }
        RunSourceView Get(int index);
        bool TryGet(Entity run, out RunSourceView view);
    }

    /// <summary>The trails as runs. Views are rebuilt on the main thread when TrailSystem.Version changes (the profile samples the terrain:
    /// a terraform under a trail shows at the next trail change, the same staleness as an area run's cached rating).</summary>
    public sealed class TrailRunSource : IRunSource
    {
        private readonly TrailSystem m_Trails;
        private readonly List<RunSourceView> m_Views = new List<RunSourceView>();
        private readonly Dictionary<Entity, int> m_Index = new Dictionary<Entity, int>();
        private int m_Built = -1;

        public TrailRunSource(TrailSystem trails)
        {
            m_Trails = trails;
        }

        public int Version => m_Trails.Version;

        public int Count
        {
            get
            {
                Refresh();
                return m_Views.Count;
            }
        }

        public RunSourceView Get(int index)
        {
            Refresh();
            return m_Views[index];
        }

        public bool TryGet(Entity run, out RunSourceView view)
        {
            Refresh();
            if (m_Index.TryGetValue(run, out int i))
            {
                view = m_Views[i];
                return true;
            }
            view = default;
            return false;
        }

        private void Refresh()
        {
            if (m_Built == m_Trails.Version)
                return;
            m_Built = m_Trails.Version;
            m_Views.Clear();
            m_Index.Clear();
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            EntityManager em = m_Trails.EntityManager;
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                TrailProfile p = m_Trails.ProfileOf(e.Shape);
                em.TryGetComponent(e.Entity, out SkiRunBinding b);
                m_Index[e.Entity] = m_Views.Count;
                m_Views.Add(new RunSourceView
                {
                    Run = e.Entity,
                    Gate = b.m_Gate,
                    BindFlags = b.m_Flags,
                    Features = TrailRules.FeaturesOf(e.Trail.m_Kind, e.Trail.m_Flags),
                    IsTrail = true,
                    Band = p.Band,
                    AreaM2 = p.AreaM2,
                    LengthM = p.LengthM,
                    VerticalM = p.TopM - p.BottomM,
                    Top = e.Shape.Pos[0],
                    Bottom = e.Shape.Pos[e.Shape.Count - 1],
                    Open = (e.Trail.m_Flags & TrailRules.FlagClosed) == 0,
                });
            }
        }
    }
}
