// SkiResortHubUISystem, the snow load.
//   `snowLoads` (bindings.ts SnowLoad): one row per trail with a high snow load (SkiHazardSystem.Loads). Always observed: the launcher's mark reads
//            it. No Demand; pushed when a row changed.
// Trigger: snowLoad (trail, choice: LoadHold.Ordered or Kept). It works while the game is paused. One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private static readonly SnowLoad[] s_NoLoads = new SnowLoad[0];

        private RawValueBinding m_LoadsBinding;
        private int m_LoadsRevision = -1;   // as sent
        private SkiHazardSystem m_LoadsFrom;

        private void OnSnowLoad(Entity trail, int choice) => Trigger("snowLoad", new Request { Kind = RequestKind.SnowLoad, Entity = trail, Int = choice });

        private void ApplySnowLoad(in Request r)
        {
            string why = "no hazard system";
            bool done = SkiHazardSystem.Current != null && SkiHazardSystem.Current.ChooseLoad(r.Entity, (LoadHold)r.Int, out why);
            LastTriggerText = $"snowLoad {r.Int} {SkiLog.Ent(r.Entity)} -> {(done ? "" : "refused: ")}{why}";
            if (!done)
                Mod.Log.Info($"Hub: snowLoad {r.Int} for trail {SkiLog.Ent(r.Entity)} refused: {why}{SourceSuffix(r.Source)}");
        }

        private void PushLoads()
        {
            SkiHazardSystem from = SkiHazardSystem.Current;
            from?.EndLoadsWhenOff();
            int revision = from != null ? from.LoadRevision : 0;
            if (!m_LoadsBinding.active || (ReferenceEquals(from, m_LoadsFrom) && revision == m_LoadsRevision))
                return;
            m_LoadsFrom = from;
            m_LoadsRevision = revision;
            m_LoadsBinding.Update();
        }

        private void WriteLoads(IJsonWriter writer)
        {
            IReadOnlyList<SnowLoad> rows = SkiHazardSystem.Current != null ? SkiHazardSystem.Current.Loads : s_NoLoads;
            writer.ArrayBegin((uint)rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                SnowLoad l = rows[i];
                writer.TypeBegin("SkiResortMod.SnowLoad");
                writer.PropertyName("trail");
                UnityWriters.Write(writer, l.Trail);
                writer.PropertyName("sign");
                UnityWriters.Write(writer, l.Sign);
                writer.PropertyName("name");
                writer.Write(l.Name);
                writer.PropertyName("state");
                writer.Write((int)l.State);
                writer.PropertyName("size");
                writer.Write((int)l.Size);
                writer.PropertyName("buildings");
                writer.Write(l.Buildings);
                writer.PropertyName("roads");
                writer.Write(l.Roads);
                writer.PropertyName("lifts");
                writer.Write(l.Lifts);
                writer.PropertyName("trails");
                writer.Write(l.Trails);
                writer.PropertyName("names");
                writer.ArrayBegin((uint)l.Named.Length);
                foreach (Entity building in l.Named)
                    writer.Write(EntityManager.Exists(building) ? CityBuildingName(building) : "");
                writer.ArrayEnd();
                writer.PropertyName("cost");
                writer.Write(l.Cost);
                writer.PropertyName("cannon");
                writer.Write(l.Cannon);
                writer.PropertyName("canPay");
                writer.Write(l.CanPay);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
