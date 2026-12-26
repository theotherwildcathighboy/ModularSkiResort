// SkiCarrierSystem, the way past the things on the runs. SkierClearSystem gives each spine its sections (SkierClear); here they lie in
// native arrays beside the packed spines, for MoveJob. A skier whose run gets other sections keeps its place and eases over to the new
// line (CarrierState.Ease*), so a jump that is built or melts away moves nobody in one frame. Nothing is saved.
// Engine notes: EngineNotes/SkierClear.md

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        /// <summary>The sections of one spine in the packed arrays.</summary>
        private struct PackedClear : IClearSource
        {
            [ReadOnly] public NativeArray<ClearSection> Sections;
            [ReadOnly] public NativeArray<ClearGap> Gaps;
            public int2 First, Counts;   // sections, gaps

            public int Count => Counts.x;
            public ClearSection Section(int i) => Sections[First.x + i];
            public ClearGap Gap(int i) => Gaps[First.y + i];
        }

        /// <summary>Where a spine's sections lie.</summary>
        private struct ClearSlice
        {
            public int2 First, Counts;
        }

        private NativeList<ClearSlice> m_ClearSlices;      // per slice (parallel to m_Slices)
        private NativeList<ClearSection> m_ClearSections;
        private NativeList<ClearGap> m_ClearGaps;
        private List<SkierClearSystem.SpineClear> m_ClearOwed;
        private readonly List<float2> m_ClearWas = new List<float2>();

        /// <summary>Moves when the packed spines changed.</summary>
        internal int SpineRevision { get; private set; }

        internal bool SpinesReady => m_Armed && !m_Disabled && !m_AnyOwed && !m_RepackOwed && m_Catalog.Rebuilds > 0;

        internal void EachSpine(Action<int, UniformSpine> each)
        {
            foreach (Spine sp in m_Spines)
                if (sp.Slice >= 0 && sp.U.Pos != null)
                    each(sp.Id, sp.U);
        }

        /// <summary>New sections for some spines, taken at the next update; null = none on any run.</summary>
        internal void GiveClear(List<SkierClearSystem.SpineClear> changed)
        {
            if (changed == null)
            {
                changed = new List<SkierClearSystem.SpineClear>();
                foreach (Spine sp in m_Spines)
                    if (sp.Clear != null)
                        changed.Add(new SkierClearSystem.SpineClear { Id = sp.Id, Table = new ClearTable() });
            }
            else if (m_ClearOwed != null)   // the last ones still wait (a paused game): these come after them
                changed.InsertRange(0, m_ClearOwed);
            m_ClearOwed = changed;
        }

        private void CreateClear()
        {
            m_ClearSlices = new NativeList<ClearSlice>(64, Allocator.Persistent);
            m_ClearSections = new NativeList<ClearSection>(64, Allocator.Persistent);
            m_ClearGaps = new NativeList<ClearGap>(128, Allocator.Persistent);
        }

        private void DisposeClear()
        {
            m_ClearSlices.Dispose();
            m_ClearSections.Dispose();
            m_ClearGaps.Dispose();
        }

        private void ForgetClear()
        {
            m_ClearOwed = null;
            m_ClearSlices.Clear();
            m_ClearSections.Clear();
            m_ClearGaps.Clear();
        }

        /// <summary>The sections of every spine, in the slices' order (Repack).</summary>
        private void PackClear()
        {
            m_ClearSlices.Clear();
            m_ClearSections.Clear();
            m_ClearGaps.Clear();
            foreach (Spine sp in m_Spines)
            {
                if (sp.Slice < 0)
                    continue;
                ClearTable t = sp.Clear;
                m_ClearSlices.Add(new ClearSlice
                {
                    First = new int2(m_ClearSections.Length, m_ClearGaps.Length),
                    Counts = t == null ? int2.zero : new int2(t.Sections.Length, t.Gaps.Length),
                });
                if (t == null)
                    continue;
                foreach (ClearSection c in t.Sections)
                    m_ClearSections.Add(c);
                foreach (ClearGap g in t.Gaps)
                    m_ClearGaps.Add(g);
            }
        }

        /// <summary>Takes the sections owed. The job is complete here. Each skier on a changed run keeps its place.</summary>
        private void TakeClear()
        {
            if (m_ClearOwed == null)
                return;
            List<SkierClearSystem.SpineClear> changed = m_ClearOwed;
            m_ClearOwed = null;
            var ids = new HashSet<int>();
            foreach (SkierClearSystem.SpineClear c in changed)
                if (m_SpineById.ContainsKey(c.Id))
                    ids.Add(c.Id);
            if (ids.Count == 0)
                return;
            m_ClearWas.Clear();
            for (int i = 0; i < m_States.Length; i++)
                m_ClearWas.Add(ids.Contains(m_States[i].SpineId) ? ShiftOf(m_States[i]) : float2.zero);
            foreach (SkierClearSystem.SpineClear c in changed)
                if (m_SpineById.TryGetValue(c.Id, out Spine sp))
                    sp.Clear = c.Table;
            RestsMoved(ids);
            PackClear();
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (!ids.Contains(c.SpineId))
                    continue;
                c.EaseM = c.EaseSlope = 0f;
                float2 rest = m_ClearWas[i] - ShiftOf(c);
                c.EaseS = math.clamp(c.S, c.Path.SStart, c.Path.SEnd);
                c.EaseM = rest.x;
                c.EaseSlope = math.clamp(rest.y, -1f, 1f);
                m_States[i] = c;
            }
        }

        /// <summary>A skier who goes on from where it stands (a load, a run that moved) eases over from there to its line.</summary>
        private static void KeepPlace(ref CarrierState c, Spine sp)
        {
            c.EaseM = SkierClear.EaseFrom(ref sp.U, c.Line, c.Path, c.S, c.LastPos.xz);
            c.EaseSlope = 0f;
            c.EaseS = c.S;
        }

        /// <summary>How far a skier is moved aside now, and how that changes per meter.</summary>
        private float2 ShiftOf(in CarrierState c)
        {
            if (c.Slice < 0 || c.Slice >= m_ClearSlices.Length || c.Phase == PhaseWalk || c.Phase == PhaseTransfer)
                return float2.zero;
            SpineSlice slice = m_Slices[c.Slice];
            var spine = new PackedSpine { Pos = m_Pos.AsArray(), Tan = m_Tan.AsArray(), Half = m_Half.AsArray(), Offset = slice.Offset, Count = slice.Count, Step = slice.Step };
            ClearSlice at = m_ClearSlices[c.Slice];
            var clear = new PackedClear { Sections = m_ClearSections.AsArray(), Gaps = m_ClearGaps.AsArray(), First = at.First, Counts = at.Counts };
            return SkierClear.ShiftAndSlope(ref spine, ref clear, c.Line, c.Path, c.S, c.EaseM, c.EaseSlope, c.EaseS);
        }
    }
}
