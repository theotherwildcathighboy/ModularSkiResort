// The park mode's refusal log: silence must be impossible, and a hover must not spam. A hover refusal logs ONE line per
// (trail, kind, rule) (TerrainParkRules.RefusalLogKey), again only when the rule changes (at most once a second) or after the refusal
// was not seen for RefusalQuietS (the cursor left and came back); sweeping along a trail measures a new number at every step but is one
// refusal (a sweep would log about 30 lines a second). A click refusal always logs. Each line carries what the rule measured
// (ParkMeasure) and the limit, so a test log says why a feature did not fit.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private long m_ParkLastKey = -1;
        private double m_ParkLastSeenS, m_ParkLastLoggedS;

        /// <summary>What the check measured at the last refused click (the click notice's numbers).</summary>
        internal ParkMeasure ParkClickMeasure { get; private set; }

        /// <summary>Hover refusal lines logged this load (dev / bridge).</summary>
        internal int ParkRefusalLines;

        private void ParkLogHover(TrailSystem.ParkContext c, ParkLive live, ParkSpec spec)
        {
            if (c == null || !live.HasCursor || live.HoverFeature >= 0 || live.Refusal == ParkRefusal.None)
                return;
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            long key = TerrainParkRules.RefusalLogKey(ParkTarget.Index, ParkPick, live.Refusal);
            bool due = TerrainParkRules.RefusalLogDue(key, m_ParkLastKey, now, m_ParkLastSeenS, m_ParkLastLoggedS);
            m_ParkLastSeenS = now;
            if (!due)
                return;
            m_ParkLastKey = key;
            m_ParkLastLoggedS = now;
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
