// TrailStrokeToolSystem, the side view of the trail in the readout (TrailSideRules), for the hub's small card.
// Made once per readout and only when somebody asks for it: a readout is a new object, and a still mouse keeps the old one.

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private Live m_SideOf;
        private TrailSide m_Side = TrailSide.None;

        /// <summary>The side view of this readout's trail; None for null.</summary>
        internal TrailSide SideOf(Live live)
        {
            if (live == null)
                return TrailSide.None;
            if (!ReferenceEquals(m_SideOf, live))
            {
                m_SideOf = live;
                TrailSide side = TrailSideRules.Of(live.Shape, live.Profile, live.Grade, Height());
                if (!side.Equals(m_Side))
                    m_Side = side;
            }
            return m_Side;
        }
    }
}
