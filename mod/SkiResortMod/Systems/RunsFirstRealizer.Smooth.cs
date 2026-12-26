// Runs-first realizer: smooth lines. A route search steps from cell center to cell center (14 m cells), so its line is a staircase. The
// planner softens it, and keeps the raw cell centers where the soft line breaks a rule somewhere. Here every cat track becomes a smooth
// line and a piste gets its sharp corners rounded (LineSmoothRules), before the outline is made.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class RunsFirstRealizer
    {
        private void SmoothTrack(Elem e) =>
            SmoothElem(e, true, p => Ground(FreeTrack(p, out int _)), SkiSlopeClassifier.GradeBlue - 0.01f, RunsFirstPlanner.ConnRiseMax, true);

        /// <summary>A piste has no own limits here: the new line is no steeper and climbs no more than the one it replaces. A graded piste is
        /// a cat track's line on steeper ground, so all of it is smoothed.</summary>
        private void SmoothPiste(Elem e) => SmoothElem(e, e.Type == ElemType.GradedPiste, PisteGround, 0f, 0f);

        private static byte Ground(byte cause) => cause == CRegion || cause == CObstacle ? LineSmoothRules.Blocked : cause == CFree ? LineSmoothRules.Free : cause;

        private byte PisteGround(float2 p) =>
            !Cell(p, out int c) || !RegionOpen(m_Flags[c], p, EdgeBlockM) || (m_Flags[c] & (FBlockHard | FBlockPiste)) != 0 ? LineSmoothRules.Blocked : LineSmoothRules.Free;

        private void SmoothElem(Elem e, bool whole, Func<float2, byte> ground, float pitchMax, float climbMax, bool track = false)
        {
            float2[] raw = LineSmoothRules.Even(e.Pts, LineSmoothRules.SampleM);
            if (raw == null || raw.Length < 5)
                return;
            float2[] line = LineSmoothRules.Smoothed(raw, whole, ground, H, pitchMax, climbMax, out int held, null, track);
            m_Rep.SmoothHeldM += held * LineSmoothRules.SampleM;
            if (line == null)
                return;
            m_Rep.LinesSmoothed++;
            e.Pts = new List<float2>(line);   // the plan keeps its own list; the samples of the contact relation (Samp) stay the planner's
        }
    }
}
