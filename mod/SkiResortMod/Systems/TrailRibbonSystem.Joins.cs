// Where trails join, the ribbons join too. A trail end that lies inside another trail's corridor, or within
// TrailRibbonRules.JoinReachM of its wall, is joined (a geometric test: TrailEditRules' end-to-end finder logged "0 junction(s)" for
// Corwen's 11 trails). The joined end is laid square and longer, into the neighbor (TrailRibbonRules.JoinOf, RibbonEnd); in the
// overlap the higher grooming state wins (groomed over natural; equal: the seed bias, OverlapBiasM). The geometry is found once per
// trails version (every pair, a box test first); the ranks read the models each Sync, so a first grooming pass rebuilds the join.
// Pure inputs only: RibbonEnd holds the neighbor near the join as a line in the end's frame (Burst-safe: the skiers read the same
// ends, SkiCarrierSystem.Ribbon). Nothing is saved.

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>A trail's joins as found from the shapes: per end the neighbor (Entity.Null: none), the extension and the arc on
        /// the neighbor where the extended end lands.</summary>
        private struct JoinGeo
        {
            public Entity N0, N1;
            public float Ext0, Ext1, At0, At1;
        }

        private readonly Dictionary<Entity, JoinGeo> m_JoinGeo = new Dictionary<Entity, JoinGeo>();
        private int m_JoinGeoVersion = -1;
        private int m_JoinedEnds;

        /// <summary>The trails' joins again when the trails changed (every live trail against every other; a box test first).</summary>
        private void RefreshJoins(IReadOnlyList<TrailSystem.Entry> trails)
        {
            if (m_JoinGeoVersion == m_Trails.Version)
                return;
            m_JoinGeoVersion = m_Trails.Version;
            s_SkierVersion++;   // the skiers' table reads the joined ends too
            m_JoinGeo.Clear();
            m_JoinedEnds = 0;
            int n = trails.Count;
            var lo = new float2[n];
            var hi = new float2[n];
            for (int i = 0; i < n; i++)
            {
                TrailShape s = trails[i].Shape;
                float2 a = new float2(float.MaxValue), b = new float2(float.MinValue);
                float w = 0f;
                for (int k = 0; s != null && k < s.Count; k++)
                {
                    a = math.min(a, s.Pos[k]);
                    b = math.max(b, s.Pos[k]);
                    w = math.max(w, s.Width[k]);
                }
                float pad = 0.5f * w + TrailRibbonRules.JoinReachM;
                lo[i] = a - pad;
                hi[i] = b + pad;
            }
            for (int i = 0; i < n; i++)
            {
                TrailSystem.Entry t = trails[i];
                if (t.Trail.m_Kind == TrailRules.TrailBowl || t.Shape == null || t.Shape.Count < 2)
                    continue;
                var g = new JoinGeo();
                for (int end = 0; end < 2; end++)
                {
                    float2 p = end == 0 ? t.Shape.Pos[0] : t.Shape.Pos[t.Shape.Count - 1];
                    float best = float.MaxValue;
                    for (int j = 0; j < n; j++)
                    {
                        TrailSystem.Entry o = trails[j];
                        if (j == i || o.Trail.m_Kind == TrailRules.TrailBowl || math.any(p < lo[j]) || math.any(p > hi[j]))
                            continue;
                        if (!TrailRibbonRules.JoinOf(t.Shape, end, o.Shape, out float ext, out float at) || ext >= best)
                            continue;
                        best = ext;
                        if (end == 0) { g.N0 = o.Entity; g.Ext0 = ext; g.At0 = at; }
                        else { g.N1 = o.Entity; g.Ext1 = ext; g.At1 = at; }
                    }
                }
                if (g.N0 != Entity.Null || g.N1 != Entity.Null)
                {
                    m_JoinGeo[t.Entity] = g;
                    m_JoinedEnds += (g.N0 != Entity.Null ? 1 : 0) + (g.N1 != Entity.Null ? 1 : 0);
                }
            }
        }

        private static float LengthOf(TrailShape s)
        {
            if (s == null || s.Count < 2)
                return 0f;
            float[] arc = TrailRules.Arc(s.Pos);
            return arc[arc.Length - 1];
        }

        /// <summary>The base a trail draws where no model exists yet: groomed for a groomed trail or a cat track, natural otherwise.</summary>
        private static bool GroomedDefault(byte kind) => kind != TrailRules.TrailNatural && kind != TrailRules.TrailBowl;

        /// <summary>The base rank of trail <paramref name="e"/> at arc <paramref name="atM"/> (JoinRank of its model's segment there).</summary>
        private int RankAt(Entity e, float atM)
        {
            TrailSnowModel m = m_Snow.ModelOf(e);
            if (m == null || m.Count == 0)
                return EntityManager.HasComponent<SkiTrail>(e) && GroomedDefault(EntityManager.GetComponentData<SkiTrail>(e).m_Kind) ? 1 : 0;
            return TrailRibbonRules.JoinRank(TrailRibbonRules.SegmentAt(m, atM));
        }

        /// <summary>The join key of a trail: what its joined ends draw (neighbors, extensions in 0.5 m, who wins, a natural
        /// neighbor with no ribbon). 0 = no join.</summary>
        private int JoinKeyOf(Entity e, float lenM)
        {
            if (!m_JoinGeo.TryGetValue(e, out JoinGeo g))
                return 0;
            unchecked
            {
                int h = 17;
                if (g.N0 != Entity.Null)
                    h = h * 31 + g.N0.Index * 7 + (int)math.round(g.Ext0 * 2f) * 131 + (RankAt(e, 0f) - RankAt(g.N0, g.At0) + 2) * 977 +
                        (BareOf(g.N0) ? 4099 : 0);
                h = h * 31;
                if (g.N1 != Entity.Null)
                    h = h * 31 + g.N1.Index * 7 + (int)math.round(g.Ext1 * 2f) * 131 + (RankAt(e, lenM) - RankAt(g.N1, g.At1) + 2) * 977 +
                        (BareOf(g.N1) ? 4099 : 0);
                return h == 0 ? 1 : h;
            }
        }

        /// <summary>The RibbonEnd of one end for the layout: the neighbor near the join as a line (JoinEnd), the ranks compared, the neighbor's
        /// highest possible top (so a deeper neighbor never rises over a winning end between rebuilds).</summary>
        private RibbonEnd EndOf(Entity e, Entity n, float ext, float nAt, float ownAtM)
        {
            if (n == Entity.Null || !m_Trails.IsLiveTrail(n) || BareOf(n))
                return default;   // a natural neighbor draws no ribbon to join: a free end (round, frayed) onto the game's snow
            TrailShape ns = m_Trails.ShapeOf(n), own = m_Trails.ShapeOf(e);
            if (ns == null || ns.Count < 2 || own == null || own.Count < 2)
                return default;
            int mine = RankAt(e, ownAtM), other = RankAt(n, nAt);
            RibbonEnd re = TrailRibbonRules.JoinEnd(own, ownAtM > 0f ? 1 : 0, ns, ext, mine < other, mine > other,
                TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBias((uint)n.Index));
            TrailSnowModel nm = m_Snow.ModelOf(n);
            RibbonSegment ns0 = nm != null ? TrailRibbonRules.SegmentAt(nm, nAt) : new RibbonSegment { DepthM = 1f };
            re.NeighborNowM = TrailRibbonRules.Cover(ns0.DepthM) > 0f ? TrailRibbonRules.TopLift(ns0, (uint)n.Index) * ShowOf(n) : 0f;
            return re;
        }

        /// <summary>Both ends of a trail for the layout (default: not joined).</summary>
        private void EndsOf(Entity e, float lenM, out RibbonEnd e0, out RibbonEnd e1)
        {
            e0 = e1 = default;
            if (!m_JoinGeo.TryGetValue(e, out JoinGeo g))
                return;
            e0 = EndOf(e, g.N0, g.Ext0, g.At0, 0f);
            e1 = EndOf(e, g.N1, g.Ext1, g.At1, lenM);
        }
    }
}
