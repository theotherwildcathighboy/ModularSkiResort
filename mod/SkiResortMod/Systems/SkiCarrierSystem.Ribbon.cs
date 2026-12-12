// SkiCarrierSystem.Ribbon - the trail ribbon under the skis. The ribbon (TrailRibbonSystem) is drawn over the
// terrain, so skiers placed on the terrain sank their skis 0.07-0.24 m into it. Per spine sample, the ribbon's center lift
// (SkierRibbonRules.CenterLift of the trail segment's snow there) sits in m_RibbonLift, parallel to m_Pos; per slice, the trail's seed,
// length, direction, grid columns and end widths sit in m_RibbonSlices, parallel to m_Slices. MoveJob feathers it to the skier's lane as the
// ribbon mesh draws it (SkierRibbonRules.MeshLift) and rate-limits the result per carrier (CarrierState.RibbonLift), so no step is a one-frame jump.
// The table is rebuilt with every repack and when the snow look (TrailSnowSystem.LookVersion) or the "Snow on trails" option changes:
// hidden ribbons, bowls and 1.0.x run areas give 0 (the skier on the terrain). Runtime only: nothing here is saved.

using Unity.Collections;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private NativeList<float> m_RibbonLift;           // per spine sample (parallel to m_Pos): SkierRibbonRules.CenterLift, m
        private NativeList<RibbonSlice> m_RibbonSlices;   // per slice (parallel to m_Slices)
        private long m_RibbonKey = -1;                    // the look the table was built for: 0 = ribbons hidden, else LookVersion + 1
        private int m_RibbonRefreshes, m_RibbonDrawn;     // the summary line's counters (refreshes this load, drawn slices now)

        /// <summary>Rebuilds the ribbon table when <paramref name="force"/> (a repack) or when the snow look or the option changed. Slices
        /// follow Repack's order (m_Spines with a slice).</summary>
        private void RefreshRibbon(bool force)
        {
            if (!m_Allocated)
                return;
            bool shown = Mod.Settings == null || Mod.Settings.ShowTrailRibbons;
            long key = shown ? m_TrailSnow.LookVersion + 1L : 0L;
            if (!force && key == m_RibbonKey)
                return;
            m_RibbonKey = key;
            m_RibbonRefreshes++;
            m_RibbonLift.Clear();
            m_RibbonSlices.Clear();
            m_RibbonDrawn = 0;
            foreach (Spine sp in m_Spines)
            {
                if (sp.Slice < 0 || sp.U.Pos == null)
                    continue;
                RunEntry run = sp.Owner;
                bool drawn = shown && run != null && run.Source == SourceTrail && sp.TrailLengthM > 0f;
                var rs = new RibbonSlice
                {
                    Seed = run != null ? (uint)run.Run.Index : 0u,   // TrailRibbonSystem's seed: the trail's entity index
                    TrailLenM = sp.TrailLengthM,
                    Cols = TrailRibbonRules.Columns(2f * MaxHalf(sp.U.Half)),
                    EndHalfM = EndHalves(sp.U.Half, sp.Reversed),
                    Drawn = drawn,
                    Reversed = sp.Reversed,
                };
                m_RibbonSlices.Add(rs);
                TrailSnowModel model = drawn ? m_TrailSnow.ModelOf(run.Run) : null;   // null: the ribbon draws full snow, and so does this
                for (int k = 0; k < sp.U.Pos.Length; k++)
                {
                    if (!drawn)
                    {
                        m_RibbonLift.Add(0f);
                        continue;
                    }
                    float at = rs.TrailArc(k * sp.U.Step, sp.Length);
                    m_RibbonLift.Add(SkierRibbonRules.CenterLift(TrailRibbonRules.SegmentAt(model, at).DepthM, rs.Seed));
                }
                if (drawn)
                    m_RibbonDrawn++;
            }
            if (m_RibbonLift.Length != m_Pos.Length || m_RibbonSlices.Length != m_Slices.Length)
            {
                // never expected (Repack's own order); the skiers stand on the terrain rather than read a wrong sample (once per table build)
                int samples = m_RibbonLift.Length, slices = m_RibbonSlices.Length;
                m_RibbonLift.Clear();
                m_RibbonSlices.Clear();
                m_RibbonDrawn = 0;
                Mod.Log.Error($"Skiers [ribbon]: the ribbon table ({samples} samples, {slices} slices) does not match the spines ({m_Pos.Length} " +
                              $"samples, {m_Slices.Length} slices): skiers stand on the terrain until the next repack or look change");
            }
        }

        /// <summary>The trail's half width at its first and last point (the spine's ends, swapped when it runs against the trail).</summary>
        private static float2 EndHalves(float[] half, bool reversed)
        {
            if (half == null || half.Length == 0)
                return default;
            float a = half[0], b = half[half.Length - 1];
            return reversed ? new float2(b, a) : new float2(a, b);
        }

        private static float MaxHalf(float[] half)
        {
            float m = 0f;
            if (half != null)
                for (int i = 0; i < half.Length; i++)
                    m = math.max(m, half[i]);
            return m;
        }

        /// <summary>The summary line's ribbon part.</summary>
        private string RibbonSummary() =>
            $"ribbon under the skis: {m_RibbonDrawn} of {m_RibbonSlices.Length} spines drawn ({(m_RibbonKey == 0L ? "Snow on trails off" : "on")}), " +
            $"{m_RibbonRefreshes} table builds";
    }
}
