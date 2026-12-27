// SkiResortHubUISystem, the numbers of the hub's small card while the trail tool or the lift tool draws.
//   `toolFacts` (bindings.ts ToolFacts): length, height, towers, price and what is wrong. The same sources as the two cursor readouts
//            (TrailTooltipSystem, LiftLineTooltipSystem), which hide while the mouse is over the panel. Panel binding, no Demand.
// Whole meters, so a still mouse pushes nothing. The side view's arrays are kept by the tool (SideOf): no allocation per frame.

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
            /// <summary>Skiers per hour of the drawn lift, -1 = none.</summary>
            public int PerHour;
            public string Why;
            /// <summary>A trail's rating (SlopeBand, -1 = none) and steepest part (%), as the cursor readout says them. About: an estimate
            /// until the mouse rests or the stroke ends.</summary>
            public int Band, GradePct;
            public bool About;
            /// <summary>+ 1 per Create of drawn trails this load, whatever tool runs now.</summary>
            public int Built;
            public TrailSide Side;
            /// <summary>The pending trails Cost is for. The other facts are the focus piece's. 0 for a stroke being drawn and for a lift.</summary>
            public int Pieces;

            public static HubToolFacts None => new HubToolFacts
                { LengthM = -1, HeightM = -1, Towers = -1, Cost = -1, PerHour = -1, Why = "", Band = -1, GradePct = -1, Side = TrailSide.None };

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
                writer.PropertyName("perHour");
                writer.Write(PerHour);
                writer.PropertyName("why");
                writer.Write(Why ?? "");
                writer.PropertyName("band");
                writer.Write(Band);
                writer.PropertyName("gradePct");
                writer.Write(GradePct);
                writer.PropertyName("about");
                writer.Write(About);
                writer.PropertyName("built");
                writer.Write(Built);
                TrailSide side = Side ?? TrailSide.None;
                writer.PropertyName("ground");
                WriteInts(writer, side.GroundDm);
                writer.PropertyName("grades");
                WriteInts(writer, side.Grades);
                writer.PropertyName("bands");
                WriteInts(writer, side.Bands);
                writer.PropertyName("pieces");
                writer.Write(Pieces);
                writer.TypeEnd();
            }

            private static void WriteInts(IJsonWriter writer, int[] v)
            {
                writer.ArrayBegin((uint)v.Length);
                for (int i = 0; i < v.Length; i++)
                    writer.Write(v[i]);
                writer.ArrayEnd();
            }

            public bool Equals(HubToolFacts o) =>
                LengthM == o.LengthM && HeightM == o.HeightM && Towers == o.Towers && Cost == o.Cost && PerHour == o.PerHour && string.Equals(Why, o.Why, StringComparison.Ordinal) &&
                Band == o.Band && GradePct == o.GradePct && About == o.About && Built == o.Built && Pieces == o.Pieces && (Side ?? TrailSide.None).Equals(o.Side ?? TrailSide.None);
            public override bool Equals(object obj) => obj is HubToolFacts o && Equals(o);
            public override int GetHashCode() => (LengthM * 397) ^ Cost;
        }

        private ValueBinding<HubToolFacts> m_ToolFactsBinding;

        private void PushToolFacts()
        {
            if (m_ToolFactsBinding.active)
            {
                HubToolFacts facts = ToolFactsNow();
                facts.Built = m_TrailTool != null ? m_TrailTool.PendingCreated : 0;
                m_ToolFactsBinding.Update(facts);   // ValueBinding dedups (IEquatable)
            }
        }

        private HubToolFacts ToolFactsNow()
        {
            if (TrailToolActive)
                return TrailFacts(m_TrailTool.Drawing ? m_TrailTool.Current : m_TrailTool.HasPending ? m_TrailTool.PendingLive : null);
            LiftLineToolSystem lift = m_LiftLineTool;
            LiftTowerPlan plan = lift != null && lift.IsActive ? lift.Edit?.Plan : null;
            if (plan == null || plan.Nodes == null || plan.Nodes.Length < 2)
                return HubToolFacts.None;
            string planKey = LiftLineInput.PlanKey(plan, out float length);
            string key = lift.TBarRefusalKey ?? LiftLineInput.ShownPlanKey(planKey, lift.Drafting);
            lift.TryFacts(out float rise, out float skiers, out long cost);
            return new HubToolFacts
            {
                LengthM = Whole(length),
                HeightM = Whole(rise),
                Towers = plan.LineTowers,
                Cost = (int)Math.Min(int.MaxValue, cost),   // an estimate: the card says "about"
                PerHour = Whole(skiers),
                Why = key == "PLAN_CLEAR" ? "" : key,
            };
        }

        private HubToolFacts TrailFacts(TrailStrokeToolSystem.Live live)
        {
            if (live == null)
                return HubToolFacts.None;
            TrailProfile p = live.Profile;
            return new HubToolFacts
            {
                LengthM = Whole(p.LengthM),
                HeightM = Whole(p.SkiedDropM),
                Towers = -1,
                PerHour = -1,
                Cost = TrailRules.ReadoutPrices(live.Refusal) ? live.Fee : -1,
                Why = live.Refusal ?? (!live.CanPay ? "REFUSE_MONEY" : live.HasGate ? "" : "NO_SIGN"),
                Band = (int)live.Band,
                GradePct = Whole(live.Grade * 100f),
                About = live.Estimate,
                Side = m_TrailTool.CatTrackMode ? TrailSide.None : m_TrailTool.SideOf(live),   // a cat track is dug, so the ground of today is not its slope
                Pieces = live.Pieces,
            };
        }

        private static int Whole(float m) => math.isfinite(m) ? (int)math.round(m) : -1;
    }
}
