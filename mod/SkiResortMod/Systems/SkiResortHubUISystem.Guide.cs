// SkiResortHubUISystem.Guide.cs - `guide` (bindings.ts OpeningGuide): does the city still have its first skier before it, and the lift that skier
// rode while it is news. OpeningGuideSystem knows both, the UI makes the steps from the lifts, trails and prices it has. No Demand.

using System;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public partial class SkiResortHubUISystem
    {
        /// <summary>bindings.ts OpeningGuide. Every field is written every time (one shape, the Gameface rule).</summary>
        public struct HubGuide : IJsonWritable, IEquatable<HubGuide>
        {
            public bool Steps;
            public Entity Lift;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.OpeningGuide");
                writer.PropertyName("steps");
                writer.Write(Steps);
                writer.PropertyName("lift");
                UnityWriters.Write(writer, Lift);
                writer.TypeEnd();
            }

            public bool Equals(HubGuide o) => Steps == o.Steps && Lift == o.Lift;
            public override bool Equals(object obj) => obj is HubGuide o && Equals(o);
            public override int GetHashCode() => Lift.GetHashCode() ^ (Steps ? 1 : 0);
        }

        private ValueBinding<HubGuide> m_GuideBinding;

        private void PushGuide()
        {
            if (m_GuideBinding == null || !m_GuideBinding.active)
                return;
            OpeningGuideSystem guide = OpeningGuideSystem.Current;
            Entity lift = guide != null ? guide.RodeLift : Entity.Null;
            m_GuideBinding.Update(new HubGuide { Steps = guide != null && guide.Steps, Lift = EntityManager.Exists(lift) ? lift : Entity.Null });
        }
    }
}
