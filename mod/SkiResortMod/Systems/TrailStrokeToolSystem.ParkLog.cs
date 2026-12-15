// The park mode's refusal log: silence must be impossible, and a hover must not spam. A hover refusal logs one line per
// TerrainParkRules.RefusalLogKey (the trail, the pick, the rule, the takeoff and the lateral offset rounded to RefusalLogStepM); a click
// refusal always logs. Each line carries what the rule measured (ParkMeasure) and the limit, so a playtest log says why a feature did
// not fit (the 2026-12-15 halfpipe refusals were silent). The keys of a park session are forgotten when the target changes, and at
// RefusalLogCap keys (one line says so).

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private readonly HashSet<long> m_ParkLogged = new HashSet<long>();
        private Entity m_ParkLoggedTarget = Entity.Null;

        /// <summary>What the check measured at the last refused click (the click notice's numbers).</summary>
        internal ParkMeasure ParkClickMeasure { get; private set; }

        /// <summary>Hover refusal lines logged this load (dev / bridge).</summary>
        internal int ParkRefusalLines;

        private void ParkLogHover(TrailSystem.ParkContext c, ParkLive live, ParkSpec spec)
        {
            if (c == null || !live.HasCursor || live.HoverFeature >= 0 || live.Refusal == ParkRefusal.None)
                return;
            if (m_ParkLoggedTarget != ParkTarget)
            {
                m_ParkLogged.Clear();
                m_ParkLoggedTarget = ParkTarget;
            }
            if (m_ParkLogged.Count >= TerrainParkRules.RefusalLogCap)
            {
                Mod.Log.Info($"{Tag} [park] {m_ParkLogged.Count} refusal keys logged on {SkiLog.Ent(ParkTarget)}: the key set starts again");
                m_ParkLogged.Clear();
            }
            if (!m_ParkLogged.Add(TerrainParkRules.RefusalLogKey(ParkTarget.Index, ParkPick, live.Refusal, live.Cand.AtM, live.Cand.LateralM)))
                return;
            ParkRefusalLines++;
            Mod.Log.Info($"{Tag} [park] hover refused: {ParkRefusalLine(c, live, spec)}");
        }

        private void ParkLogClick(TrailSystem.ParkContext c, ParkLive live, ParkSpec spec)
        {
            ParkClickMeasure = live.Measure;
            Mod.Log.Info($"{Tag} [park] click refused: {ParkRefusalLine(c, live, spec)}");
        }

        private string ParkRefusalLine(TrailSystem.ParkContext c, ParkLive live, ParkSpec spec) =>
            $"{spec.Key} on {SkiLog.Ent(ParkTarget)} at {live.Cand.AtM:F0} m ({live.Cand.LateralM:+0;-0;0} m): {live.Refusal} — " +
            $"{live.Measure.Describe()}; {TerrainParkRules.LimitsOf(spec)}; trail width {TerrainParkRules.WidthAt(c.Shape, c.Arc, live.Cand.AtM):F1} m, " +
            $"{c.Saved.Length} feature(s)";
    }
}
