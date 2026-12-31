// SkiCoachSystem.Stars: what the season goals and the resort stars read of a stop. A read: it starts no road search, as a look at the stop's card does.

using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>A bus from this stop reaches the hill in the season (SkiBusCardRules.CanRun). True also while that is not known yet. False for a drop-off.</summary>
        internal bool CanRun(Entity stop)
        {
            int at = m_Views.FindIndex(v => v.Depot == stop);
            if (at < 0)
                return true;
            m_Stops.TryGetValue(stop, out Stop its);
            return !m_Views[at].DropOff && SkiBusCardRules.CanRun(WhyNot(m_Views[at], its));
        }
    }
}
