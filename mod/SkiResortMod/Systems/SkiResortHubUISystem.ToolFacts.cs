// SkiResortHubUISystem, the numbers of the hub's small card while the trail tool or the lift tool draws.
//   `toolFacts` (bindings.ts ToolFacts): length, height, towers, price and what is wrong. The same sources as the two cursor readouts
//            (TrailTooltipSystem, LiftLineTooltipSystem), which hide while the mouse is over the panel. Panel binding, no Demand.
// Whole meters, so a still mouse pushes nothing. One struct and constant keys: no allocation per frame.

using System;
using Colossal.UI.Binding;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        /// <summary>-1 = not known (nothing drawn yet). Why: a TrailRules refusal key, "NO_SIGN" or a LiftLineInput plan key, "" = fine.</summary>
        public struct HubToolFacts : IJsonWritable, IEquatable<HubToolFacts>
        {
            public int LengthM, HeightM, Towers, Cost;
            public string Why;

            public static HubToolFacts None => new HubToolFacts { LengthM = -1, HeightM = -1, Towers = -1, Cost = -1, Why = "" };

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("SkiResortMod.ToolFacts");
                writer.PropertyName("lengthM");
                writer.Write(LengthM);
                writer.PropertyName("heightM");
                writer.Write(HeightM);
                writer.PropertyName("towers");
                writer.Write(Towers);
                writer.PropertyName("cost");
                writer.Write(Cost);
                writer.PropertyName("why");
                writer.Write(Why ?? "");
                writer.TypeEnd();
            }

            public bool Equals(HubToolFacts o) =>
                LengthM == o.LengthM && HeightM == o.HeightM && Towers == o.Towers && Cost == o.Cost && string.Equals(Why, o.Why, StringComparison.Ordinal);
            public override bool Equals(object obj) => obj is HubToolFacts o && Equals(o);
            public override int GetHashCode() => (LengthM * 397) ^ Cost;
        }

        private ValueBinding<HubToolFacts> m_ToolFactsBinding;

        private void PushToolFacts()
        {
            if (m_ToolFactsBinding.active)
                m_ToolFactsBinding.Update(ToolFactsNow());   // ValueBinding dedups (IEquatable)
        }

        private HubToolFacts ToolFactsNow()
        {
            if (TrailToolActive)
                return TrailFacts(m_TrailTool.Drawing ? m_TrailTool.Current : m_TrailTool.HasPending ? m_TrailTool.PendingLive : null);
            LiftLineToolSystem lift = m_LiftLineTool;
            LiftTowerPlan plan = lift != null && lift.IsActive ? lift.Edit?.Plan : null;
            if (plan == null || plan.Nodes == null || plan.Nodes.Length < 2)
                return HubToolFacts.None;
            string key = LiftLineInput.PlanKey(plan, out float length);
            return new HubToolFacts
            {
                LengthM = Whole(length),
                HeightM = Whole(math.abs(plan.Nodes[plan.Nodes.Length - 1].GroundM - plan.Nodes[0].GroundM)),
                Towers = plan.LineTowers,
                Cost = -1,   // the game's own cost line at the cursor has it
                Why = key == "PLAN_CLEAR" ? "" : key,
            };
        }

        private static HubToolFacts TrailFacts(TrailStrokeToolSystem.Live live)
        {
            if (live == null)
                return HubToolFacts.None;
            TrailProfile p = live.Profile;
            return new HubToolFacts
            {
                LengthM = Whole(p.LengthM),
                HeightM = Whole(p.SkiedDropM),
                Towers = -1,
                Cost = TrailRules.ReadoutPrices(live.Refusal) ? live.Fee : -1,
                Why = live.Refusal ?? (!live.CanPay ? "REFUSE_MONEY" : live.HasGate ? "" : "NO_SIGN"),
            };
        }

        private static int Whole(float m) => math.isfinite(m) ? (int)math.round(m) : -1;
    }
}
