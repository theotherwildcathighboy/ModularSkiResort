// The two seams T2a handed on (1.1, PLAN-1.1 T2a / T2c; PLAN-1.1-CRITIQUE finding 1):
//   * ISpineSource for S1a (the ski carriers): TrailBufferSpine, a struct over a trail's SkiTrailPoint buffer (no managed allocation, so a
//     job can hold one), and TrailSpines.Of, a PolylineSpine per trail for main-thread readers. Contract: ISpineSource.cs.
//   * IRunSource (T2c, consumer parity): what a run consumer needs to know about "a run", whether an old run area or a trail.
//     - TrailRunSource (here) backs the trail half from TrailSystem: kind, features, binding, the outline ring and its heights, the
//       spine profile. It is what SkiRunCatalogSystem reads to make a trail row.
//     - SkiRunCatalogSystem is the union source every consumer reads (it implements IRunSource): the area rows of 1.0.x and the trail
//       rows, both rated by the same rater (the trail on its ring), shadowed areas (RunSourceRules.Shadowed) left out. The T2c parity
//       table (docs/research/1.1/T2c-REPORT.md) lists every consumer and how it reads the union.
// RunSourceView carries the facts each consumer reads, in meters and the run's own terms: the sign (gate), bound, the bind flags, the run
// kind (RunKind of the features) and the features, the rating state and band, plan area (the capacity's base), length, vertical, the top
// and bottom heights, the plan top / bottom / center, the top node (the served rule's test point), the outline ring with its heights,
// and open: the trail takes new skiers (HazardRules.TakesSkiers: not closed by the player and, with "Mountain hazards" on, no hazard
// closure, 1.1 T354a; the snow and season gates stay with their systems). The hazard part is applied at each read (Get / TryGet) from
// SkiHazardSystem.ReasonOf, so a closure needs no view rebuild; the catalog rebuilds its rows on SkiHazardSystem.Version.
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
        /// <summary>SkiRunBinding.m_Gate (Null = no sign) and m_Flags; Bound = the ownership bound test (a live sign).</summary>
        public Entity Gate;
        public byte BindFlags;
        public bool Bound;
        /// <summary>The 1.0.x run kind (RunKind as int): the prefab kind of an area, RunSourceRules.KindOf for a trail.</summary>
        public int Kind;
        public RunFeatures Features;
        /// <summary>True for a trail (SkiTrail), false for an area run.</summary>
        public bool IsTrail;
        /// <summary>SkiRunRatingRules.Rate* state and the band (valid when RateState is RateRated).</summary>
        public byte RateState;
        public SlopeBand Band;
        public float AreaM2, LengthM, VerticalM, TopM, BottomM;
        /// <summary>Plan positions of the top, the bottom and the center (m). The catalog keeps no lowest node of an area row: its Bottom
        /// reads the center there (a trail row of the catalog too; TrailRunSource gives a trail's real spine end).</summary>
        public float2 Top, Bottom, Center;
        /// <summary>The highest outline point (x, y, z): the lift-served test point.</summary>
        public float3 TopNode;
        /// <summary>The outline ring in plan and its heights (shared arrays, read only; null when unknown).</summary>
        public float2[] Outline;
        public float[] OutlineY;
        /// <summary>Not closed by the player.</summary>
        public bool Open;
    }

    /// <summary>The run seam of T2c. TrailRunSource backs it for trails; SkiRunCatalogSystem is the union (areas + trails) consumers read.</summary>
    public interface IRunSource
    {
        /// <summary>Changes whenever a run of this source was added, removed or changed (consumers rebuild their caches on a change).</summary>
        int Version { get; }
        int Count { get; }
        RunSourceView Get(int index);
        bool TryGet(Entity run, out RunSourceView view);
    }

    /// <summary>The trails as runs. Views are rebuilt on the main thread when TrailSystem.Version changes (the profile and the ring heights
    /// sample the terrain: a terraform under a trail shows at the next trail change, and the catalog re-rates on its terrain epoch). The
    /// Band here is the spine's steepest window (the trail tool's preview); the catalog's row band is the rater's on the ring, and that one
    /// counts (T2c call 1). The ring and its height array are new objects only when the trail changed, so a consumer's reference test
    /// sees "unchanged".</summary>
    public sealed class TrailRunSource : IRunSource
    {
        private readonly TrailSystem m_Trails;
        private readonly List<RunSourceView> m_Views = new List<RunSourceView>();
        private readonly List<int> m_TrailFlags = new List<int>();   // T354a: SkiTrail.m_Flags per view (the player's Close for TakesSkiers)
        private readonly Dictionary<Entity, int> m_Index = new Dictionary<Entity, int>();
        private readonly HashSet<Entity> m_Sources = new HashSet<Entity>();
        private int m_Built = -1;
        // T339: each live trail's ring and ring heights of the last Refresh (kept when the values did not change); swapped per Refresh,
        // so a deleted trail's arrays go with it
        private Dictionary<Entity, Ring> m_Rings = new Dictionary<Entity, Ring>();
        private Dictionary<Entity, Ring> m_RingsNext = new Dictionary<Entity, Ring>();

        private struct Ring
        {
            public float2[] XZ;
            public float[] Y;
        }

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
            return WithHazard(m_Views[index], m_TrailFlags[index]);
        }

        public bool TryGet(Entity run, out RunSourceView view)
        {
            Refresh();
            if (m_Index.TryGetValue(run, out int i))
            {
                view = WithHazard(m_Views[i], m_TrailFlags[i]);
                return true;
            }
            view = default;
            return false;
        }

        /// <summary>1.1 T354a: the view with Open = HazardRules.TakesSkiers (the player's Close, and a hazard closure while "Mountain hazards"
        /// is on). O(1): one dictionary read in SkiHazardSystem.</summary>
        /// <summary>1.1 T354b (fix-check N1): the trail <paramref name="run"/> is closed only by a timed morning Control
        /// (HazardRules.ClosedOnlyTimed): it opens by itself at the control's end. False for a non-trail run. Main thread (the graph build).</summary>
        internal static bool ClosedOnlyTimed(EntityManager em, Entity run) =>
            run != Entity.Null && em.TryGetComponent(run, out SkiTrail t) &&
            HazardRules.ClosedOnlyTimed(t.m_Flags, SkiHazardSystem.On, SkiHazardSystem.ReasonOf(run));

        private static RunSourceView WithHazard(RunSourceView v, int trailFlags)
        {
            v.Open = HazardRules.TakesSkiers(trailFlags, SkiHazardSystem.On, SkiHazardSystem.ReasonOf(v.Run));
            return v;
        }

        /// <summary>Is this old run area the SkiTrail.m_Source of a live trail (converted, its trails stand for it)?</summary>
        public bool IsSourceOfLiveTrail(Entity area)
        {
            Refresh();
            return area != Entity.Null && m_Sources.Contains(area);
        }

        private void Refresh()
        {
            if (m_Built == m_Trails.Version)
                return;
            m_Built = m_Trails.Version;
            m_Views.Clear();
            m_TrailFlags.Clear();
            m_Index.Clear();
            m_Sources.Clear();
            m_RingsNext.Clear();
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            EntityManager em = m_Trails.EntityManager;
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                if (e.Trail.m_Source != Entity.Null)
                    m_Sources.Add(e.Trail.m_Source);
                TrailProfile p = m_Trails.ProfileOf(e.Shape);
                em.TryGetComponent(e.Entity, out SkiRunBinding b);
                // T4: a bowl's ring is its mask's outer outline and its area the mask's (the spine is only its main fall line)
                float2[] bowlRing = e.Trail.m_Kind == TrailRules.TrailBowl ? m_Trails.OuterOf(e.Entity) : null;
                float2[] ring = bowlRing ?? RunSourceRules.TrailRing(e.Shape);
                float[] ringY = m_Trails.HeightsAt(ring);
                // T339: an unchanged ring keeps its arrays (the consumers' reference tests: LiftServedRule.RunLinks)
                if (m_Rings.TryGetValue(e.Entity, out Ring kept))
                {
                    ring = RunSourceRules.KeepSame(kept.XZ, ring);
                    ringY = ReferenceEquals(ring, kept.XZ) ? RunSourceRules.KeepSame(kept.Y, ringY) : ringY;
                }
                m_RingsNext[e.Entity] = new Ring { XZ = ring, Y = ringY };
                RunSourceRules.RingFacts(ring, ringY, out float _, out float _, out float ringTop, out float ringBottom, out ulong _, out ulong _,
                    out float3 topNode);
                if (bowlRing != null)
                {
                    p.AreaM2 = m_Trails.InfoOf(e.Entity).Facts.AreaM2;
                    p.TopM = math.max(p.TopM, ringTop);
                    p.BottomM = math.min(p.BottomM, ringBottom);
                }
                m_Index[e.Entity] = m_Views.Count;
                m_TrailFlags.Add(e.Trail.m_Flags);
                m_Views.Add(new RunSourceView
                {
                    Run = e.Entity,
                    Gate = b.m_Gate,
                    BindFlags = b.m_Flags,
                    Bound = m_Trails.IsBound(e.Entity),
                    Kind = RunSourceRules.KindOf(e.Trail.m_Kind, e.Trail.m_Flags),
                    Features = TrailRules.FeaturesOf(e.Trail.m_Kind, e.Trail.m_Flags),
                    IsTrail = true,
                    RateState = SkiRunRatingRules.RateRated,
                    Band = p.Band,
                    AreaM2 = p.AreaM2,
                    LengthM = p.LengthM,
                    VerticalM = p.TopM - p.BottomM,
                    TopM = p.TopM,
                    BottomM = p.BottomM,
                    Top = e.Shape.Pos[0],
                    Bottom = e.Shape.Pos[e.Shape.Count - 1],
                    Center = RunSourceRules.Centroid(ring),
                    TopNode = topNode,
                    Outline = ring,
                    OutlineY = ringY,
                    Open = (e.Trail.m_Flags & TrailRules.FlagClosed) == 0,
                });
            }
            Dictionary<Entity, Ring> swap = m_Rings;
            m_Rings = m_RingsNext;
            m_RingsNext = swap;
        }
    }
}
