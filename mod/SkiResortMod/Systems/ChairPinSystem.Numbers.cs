// What ChairNumberSystem needs from the loop cache: each loop's lift type, its carriers with their places along the rope, and whether
// the camera is near it. Read on the main thread after this system's Modification4B. Nothing here writes.
// Engine notes: EngineNotes/ChairNumberSystem.md

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        /// <summary>The loops of the current cache (WheelBuilds counts its builds).</summary>
        internal int NumberLoops => m_LoopCache.m_Loops.Count;

        /// <summary>One loop's carriers and their places (parallel lists, empty while the rebuild left them out of step).</summary>
        internal void CopyNumberLoop(int loop, List<Entity> carriers, List<double> offsets, out string liftTypeId)
        {
            carriers.Clear();
            offsets.Clear();
            LiftLoopCache.Loop l = m_LoopCache.m_Loops[loop];
            liftTypeId = SkiCatalog.LiftByIndex(l.m_TypeIndex)?.Id;
            if (l.m_Offsets.Count != l.m_Chairs.Count)
                return;
            carriers.AddRange(l.m_Chairs);
            offsets.AddRange(l.m_Offsets);
        }

        /// <summary>A carrier of this loop can be within <paramref name="rangeM"/> of the point. True too while the loop's box is not known.</summary>
        internal bool NumberLoopNear(int loop, float3 point, float rangeM)
        {
            if (loop < 0 || loop >= m_LoopCache.m_Loops.Count)
                return false;
            LiftLoopCache.Loop l = m_LoopCache.m_Loops[loop];
            return !l.m_BoxKnown || LiftMoverMath.BoxDistance(point, l.m_BoxMin, l.m_BoxMax) <= rangeM;
        }
    }
}
