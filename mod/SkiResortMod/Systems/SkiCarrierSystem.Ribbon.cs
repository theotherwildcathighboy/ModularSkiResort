// SkiCarrierSystem.Ribbon - the trail ribbon under the skis. The ribbon (TrailRibbonSystem) is drawn over the terrain, so a skier placed
// on the terrain would sink its skis 0.07-0.24 m into it. m_RibbonDepth (per spine sample, parallel to m_Pos) holds the segment's snow
// depth; m_RibbonSlices (per slice, parallel to m_Slices) holds the ribbon frame (TrailRibbonRules.FrameOf), grid columns and direction.
// MoveJob reads the ribbon's own per-vertex lift at the skier's lane as the mesh draws it (SkierRibbonRules.MeshLift over
// TrailRibbonRules.LiftAt) and rate-limits it per carrier (CarrierState.RibbonLift), so no step is a one-frame jump.
// Rebuilt with every repack and when TrailSnowSystem.LookVersion, TrailRibbonSystem.SkierVersion or the "Snow on trails" option change;
// hidden ribbons, bowls, legacy run areas and natural trails (BareLift: a joined neighbor only) give 0. Runtime only: nothing is saved.

using Unity.Collections;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private NativeList<float> m_RibbonDepth;          // per spine sample (parallel to m_Pos): the trail segment's snow depth, m
        private NativeList<RibbonSlice> m_RibbonSlices;   // per slice (parallel to m_Slices)
        private long m_RibbonKey = -1;                    // the look the table was built for: 0 = ribbons hidden
        private int m_RibbonRefreshes, m_RibbonDrawn, m_RibbonJoined, m_RibbonBare;   // the summary line's counters
        private TrailRibbonSystem m_RibbonSystem;
        // the lift stations in plan (LiftCensus via TrailSystem.LiftStations), the ribbon's keep-clear holes the glide reads
        private NativeList<float2> m_KeepStations;
        private readonly System.Collections.Generic.List<float2> m_KeepTops = new System.Collections.Generic.List<float2>(16);
        private readonly System.Collections.Generic.List<float2> m_KeepBottoms = new System.Collections.Generic.List<float2>(16);
        private const int KeepStationsEveryFrames = 128;   // a new lift's stations reach the glide within about 2 s

        /// <summary>Rebuilds the ribbon table when <paramref name="force"/> (a repack) or when the snow look, the ribbon's joins or shown
        /// shares, or the option changed. Slices follow Repack's order (m_Spines with a slice).</summary>
        private void RefreshRibbon(bool force)
        {
            if (!m_Allocated)
                return;
            if (force || m_Frame % KeepStationsEveryFrames == 0)
                RefreshKeepStations();
            if (m_RibbonSystem == null)
                m_RibbonSystem = World.GetExistingSystemManaged<TrailRibbonSystem>();
            bool shown = Mod.Settings == null || Mod.Settings.ShowTrailRibbons;
            long key = shown ? ((long)m_TrailSnow.LookVersion << 32) + (uint)TrailRibbonSystem.SkierVersion + 1L : 0L;
            if (!force && key == m_RibbonKey)
                return;
            m_RibbonKey = key;
            m_RibbonRefreshes++;
            m_RibbonDepth.Clear();
            m_RibbonSlices.Clear();
            m_RibbonDrawn = m_RibbonBare = 0;
            m_RibbonJoined = 0;
            foreach (Spine sp in m_Spines)
            {
                if (sp.Slice < 0 || sp.U.Pos == null)
                    continue;
                RunEntry run = sp.Owner;
                bool drawn = shown && run != null && run.Source == SourceTrail && sp.TrailLengthM > 0f;
                uint seed = run != null ? (uint)run.Run.Index : 0u;   // TrailRibbonSystem's seed: the trail's entity index
                RibbonEnd e0 = default, e1 = default;
                float show = 1f, melt = 0f;
                if (drawn && m_RibbonSystem != null)
                {
                    m_RibbonSystem.JoinedEndsOf(run.Run, sp.TrailLengthM, out e0, out e1);
                    show = m_RibbonSystem.ShowOf(run.Run);
                    melt = m_RibbonSystem.MeltOf(run.Run);
                    m_RibbonJoined += (e0.Joined ? 1 : 0) + (e1.Joined ? 1 : 0);
                }
                float2 ends = EndHalves(sp.U.Half, sp.Reversed);
                var rs = new RibbonSlice
                {
                    Frame = TrailRibbonRules.FrameOf(sp.TrailLengthM, ends.x, ends.y, seed, e0, e1, show, melt),
                    TrailLenM = sp.TrailLengthM,
                    Cols = TrailRibbonRules.Columns(2f * MaxHalf(sp.U.Half)),
                    Drawn = drawn && show > 0f,
                    Bare = drawn && m_RibbonSystem != null && m_RibbonSystem.BareOf(run.Run),
                    Reversed = sp.Reversed,
                };
                m_RibbonSlices.Add(rs);
                TrailSnowModel model = rs.Drawn ? m_TrailSnow.ModelOf(run.Run) : null;   // null: the ribbon draws full snow, and so does this
                for (int k = 0; k < sp.U.Pos.Length; k++)
                {
                    if (!rs.Drawn)
                    {
                        m_RibbonDepth.Add(0f);
                        continue;
                    }
                    float at = rs.TrailArc(k * sp.U.Step, sp.Length);
                    m_RibbonDepth.Add(TrailRibbonRules.SegmentAt(model, at).DepthM);
                }
                if (rs.Drawn)
                    m_RibbonDrawn++;
                if (rs.Drawn && rs.Bare)
                    m_RibbonBare++;
            }
            if (m_RibbonDepth.Length != m_Pos.Length || m_RibbonSlices.Length != m_Slices.Length)
            {
                // never expected (Repack's own order); the skiers stand on the terrain rather than read a wrong sample (once per table build)
                int samples = m_RibbonDepth.Length, slices = m_RibbonSlices.Length;
                m_RibbonDepth.Clear();
                m_RibbonSlices.Clear();
                m_RibbonDrawn = 0;
                Mod.Log.Error($"Skiers [ribbon]: the ribbon table ({samples} samples, {slices} slices) does not match the spines ({m_Pos.Length} " +
                              $"samples, {m_Slices.Length} slices): skiers stand on the terrain until the next repack or look change");
            }
        }

        /// <summary>The lift stations' plan points, the ribbon's keep-clear centers (TrailRibbonSystem.KeepClear's list).</summary>
        private void RefreshKeepStations()
        {
            m_KeepStations.Clear();
            m_Trails.LiftStations(m_KeepTops, m_KeepBottoms);
            foreach (float2 p in m_KeepTops)
                m_KeepStations.Add(p);
            foreach (float2 p in m_KeepBottoms)
                m_KeepStations.Add(p);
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
            $"{m_RibbonBare} of them on natural trails (the terrain), " +
            $"{m_RibbonJoined} joined end(s), {m_RibbonRefreshes} table builds";
    }
}
