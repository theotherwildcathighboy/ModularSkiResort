// SkiResortHubUISystem, the avalancheLegend binding (bindings.ts AvalancheLegendState): the legend of the avalanche areas beside the game's
// Disaster Control panel. Always observed, like busCard. Two bools a frame, no push while the view is closed or the option is off.
// The colors are AvalancheZoneColors, the ones that SkiAvalancheMapSystem draws. EngineNotes/SkiAvalancheMapSystem.md, The legend.

using System;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private static readonly string s_LegendSmall = AvalancheZoneColors.Css(AvalancheAreaRules.Small);
        private static readonly string s_LegendLarge = AvalancheZoneColors.Css(AvalancheAreaRules.Large);
        private static readonly string s_LegendVeryLarge = AvalancheZoneColors.Css(AvalancheAreaRules.VeryLarge);

        private ValueBinding<HubAvalancheLegendState> m_AvalancheLegend;

        /// <summary>bindings.ts AvalancheLegendState.</summary>
        public struct HubAvalancheLegendState : IJsonWritable, IEquatable<HubAvalancheLegendState>
        {
            public bool Shown, Computing;

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.AvalancheLegendState");
                writer.PropertyName("shown");
                writer.Write(Shown);
                writer.PropertyName("computing");
                writer.Write(Computing);
                writer.PropertyName("small");
                writer.Write(s_LegendSmall);
                writer.PropertyName("large");
                writer.Write(s_LegendLarge);
                writer.PropertyName("veryLarge");
                writer.Write(s_LegendVeryLarge);
                writer.TypeEnd();
            }

            public bool Equals(HubAvalancheLegendState o) => Shown == o.Shown && Computing == o.Computing;
            public override bool Equals(object obj) => obj is HubAvalancheLegendState o && Equals(o);
            public override int GetHashCode() => (Shown ? 1 : 0) | (Computing ? 2 : 0);
        }

        private void PushAvalancheLegend()
        {
            SkiAvalancheMapSystem map = SkiAvalancheMapSystem.Current;
            m_AvalancheLegend.Update(map != null && map.ViewOn ? new HubAvalancheLegendState { Shown = true, Computing = map.Computing } : default);
        }
    }
}
