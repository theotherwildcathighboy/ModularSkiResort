// The count of what a slide reaches, in small parts over several frames. Pure.
//   The work     is an iterator. Before each part it says which one comes next.
//   Run          does parts until the time of this frame is used. All does the whole work at once. Both walk the same iterator, so the
//                answer is the same.
// The numbers: EngineNotes/SlopeLoadRules.md, "The cost of a count".

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>The parts of a count, for its times. Wait: nothing can be done in this frame.</summary>
    internal enum CountPart : byte { Wait = 0, Path = 1, Trails = 2, Snow = 3, City = 4, Buildings = 5, Lifts = 6, Streets = 7, Count = 8 }

    internal sealed class SlicedCount
    {
        /// <summary>The time (ms) of one frame. A frame ends after the part that passes it, so the longest one is this and one part more.</summary>
        public const double BudgetMs = 0.5;

        private readonly IEnumerator<CountPart> m_Work;
        private CountPart m_Next;

        public bool Done { get; private set; }
        public int Slices { get; private set; }       // frames with work in them
        public double SumMs { get; private set; }
        public double SliceMaxMs { get; private set; }
        public readonly double[] PartMs = new double[(int)CountPart.Count];

        public SlicedCount(IEnumerator<CountPart> work)
        {
            m_Work = work;
        }

        /// <summary>A part that cannot be split and takes a good share of a frame: it starts early in a frame or in the next one.</summary>
        private static bool Long(CountPart part) => part == CountPart.Path || part == CountPart.Lifts;

        /// <summary>One frame of work. <paramref name="clockMs"/>: a clock in ms. True: all done.</summary>
        public bool Run(double budgetMs, Func<double> clockMs)
        {
            if (Done)
                return true;
            double from = clockMs(), at = from;
            bool worked = false;
            while (true)
            {
                Done = !m_Work.MoveNext();
                double now = clockMs();
                PartMs[(int)m_Next] += now - at;
                worked |= m_Next != CountPart.Wait;
                at = now;
                if (Done)
                    break;
                m_Next = m_Work.Current;
                if (m_Next == CountPart.Wait || now - from >= budgetMs || (Long(m_Next) && now - from >= 0.25 * budgetMs))
                    break;
            }
            double used = at - from;
            Slices += worked ? 1 : 0;
            SumMs += used;
            SliceMaxMs = Math.Max(SliceMaxMs, used);
            return Done;
        }

        /// <summary>The whole work now.</summary>
        public static void All(IEnumerator<CountPart> work)
        {
            while (work.MoveNext())
            {
            }
        }

        /// <summary>The times of the parts, the ones with a share.</summary>
        public string PartsText()
        {
            var sb = new System.Text.StringBuilder(96);
            for (int i = 1; i < PartMs.Length; i++)
                if (PartMs[i] >= 0.05)
                    sb.Append(sb.Length > 0 ? ", " : "").Append(((CountPart)i).ToString().ToLowerInvariant()).Append(' ')
                      .Append(PartMs[i].ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
