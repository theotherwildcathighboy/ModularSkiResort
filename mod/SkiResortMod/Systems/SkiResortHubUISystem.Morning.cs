// SkiResortHubUISystem, the avalanche morning.
//   `avalancheMornings` (bindings.ts AvalancheMorning): one row per ski area with a morning to decide or decided (SkiHazardSystem.Mornings).
//            Always observed: the launcher's mark reads it. No Demand; pushed when a row changed.
// Trigger: avalancheMorning (sign, choice: MorningChoice). It works while the game is paused. One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private static readonly AvalancheMorning[] s_NoMornings = new AvalancheMorning[0];

        private RawValueBinding m_MorningsBinding;
        private int m_MorningsRevision = -1;   // as sent
        private SkiHazardSystem m_MorningsFrom;

        private void OnAvalancheMorning(Entity sign, int choice) =>
            Trigger("avalancheMorning", new Request { Kind = RequestKind.AvalancheMorning, Entity = sign, Int = choice });

        private void ApplyAvalancheMorning(in Request r)
        {
            string what = $"avalancheMorning {r.Int}";
            if (!IsSignRequest(r, what))
                return;
            string why = "no hazard system";
            bool known = r.Int >= (int)MorningChoice.Blast && r.Int <= (int)MorningChoice.Wait;
            if (!known)
                why = "no such choice";
            bool done = known && SkiHazardSystem.Current != null && SkiHazardSystem.Current.ChooseMorning(r.Entity, (MorningChoice)r.Int, out why);
            LastTriggerText = $"{what} {SkiLog.Ent(r.Entity)} -> {(done ? "" : "refused: ")}{why}";
            if (!done)
                Mod.Log.Info($"Hub: {what} for ski area {SkiLog.Ent(r.Entity)} refused: {why}{SourceSuffix(r.Source)}");
        }

        private void PushMornings()
        {
            SkiHazardSystem from = SkiHazardSystem.Current;
            int revision = from != null ? from.MorningRevision : 0;
            if (!m_MorningsBinding.active || (ReferenceEquals(from, m_MorningsFrom) && revision == m_MorningsRevision))
                return;
            m_MorningsFrom = from;
            m_MorningsRevision = revision;
            m_MorningsBinding.Update();
        }

        private void WriteMornings(IJsonWriter writer)
        {
            IReadOnlyList<AvalancheMorning> rows = SkiHazardSystem.Current != null ? SkiHazardSystem.Current.Mornings : s_NoMornings;
            writer.ArrayBegin((uint)rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                AvalancheMorning m = rows[i];
                writer.TypeBegin("SkiResortMod.AvalancheMorning");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, m.Sign);
                writer.PropertyName("choice");
                writer.Write((int)m.Choice);
                writer.PropertyName("quiet");
                writer.Write(m.Quiet);
                writer.PropertyName("danger");
                writer.Write(m.Danger);
                writer.PropertyName("newCm");
                writer.Write(m.NewCm);
                writer.PropertyName("trails");
                writer.Write(m.Trails);
                writer.PropertyName("openMin");
                writer.Write(m.OpenMin);
                writer.PropertyName("later");
                writer.Write(m.Later);
                writer.PropertyName("blastMin");
                writer.Write(m.BlastMin);
                writer.PropertyName("blastTrails");
                writer.Write(m.BlastTrails);
                writer.PropertyName("cost");
                writer.Write(m.Cost);
                writer.PropertyName("canPay");
                writer.Write(m.CanPay);
                writer.PropertyName("trail");
                UnityWriters.Write(writer, m.Trail);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
