// SkiResortHubUISystem, the records' binding.
//   `records` (bindings.ts RecordRow): the books of SkiRecordSystem, every ski area's and the city's (sign Null: the avalanches outside the ski areas).
//             The hub picks the best of all areas itself. `name` = the lift, the trail or the place, "" when there is none or it is gone. Panel
//             binding, no Demand: pushed while observed, when a book or the set of areas changed.
// One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_RecordsBinding;
        private SkiRecordSystem m_RecordSystem;
        private bool m_RecordsWasActive;
        private int m_RecordsSeen, m_RecordsResorts;
        private readonly List<SkiRecord> m_RecordRows = new List<SkiRecord>(16);
        private readonly List<(Entity Sign, SkiRecord Row)> m_RecordOut = new List<(Entity, SkiRecord)>(64);

        /// <summary>The player closes the news line of a record.</summary>
        private void OnCloseRecordNews(Entity sign, int key) => SkiNewsSystem.Current?.CloseRecord(sign, key);

        private void PushRecords()
        {
            bool active = m_RecordsBinding.active;
            if (active)
            {
                m_RecordSystem ??= World.GetOrCreateSystemManaged<SkiRecordSystem>();
                int revision = m_RecordSystem.Revision, resorts = m_Stats.ResortsRevision;
                if (!m_RecordsWasActive || revision != m_RecordsSeen || resorts != m_RecordsResorts)
                {
                    m_RecordsSeen = revision;
                    m_RecordsResorts = resorts;
                    m_RecordsBinding.Update();
                }
            }
            m_RecordsWasActive = active;
        }

        private void WriteRecords(IJsonWriter writer)
        {
            m_RecordSystem ??= World.GetOrCreateSystemManaged<SkiRecordSystem>();
            m_RecordOut.Clear();
            for (int i = 0; i < m_Stats.ResortCount; i++)
            {
                ResortStats area = m_Stats.GetResort(i);
                if (area.Kind == 0 && area.Sign != Entity.Null && EntityManager.Exists(area.Sign))
                    AddRecords(area.Sign, area.Sign);
            }
            AddRecords(m_RecordSystem.City, Entity.Null);
            writer.ArrayBegin((uint)m_RecordOut.Count);
            foreach ((Entity sign, SkiRecord r) in m_RecordOut)
            {
                writer.TypeBegin("SkiResortMod.RecordRow");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, sign);
                writer.PropertyName("kind");
                writer.Write((int)r.m_Kind);
                writer.PropertyName("month");
                writer.Write(r.m_Month);
                writer.PropertyName("value");
                writer.Write(r.m_Value);
                writer.PropertyName("extra");
                writer.Write(r.m_Extra);
                writer.PropertyName("before");
                writer.Write(r.m_Before);
                writer.PropertyName("name");
                writer.Write(r.m_Subject != Entity.Null && EntityManager.Exists(r.m_Subject) ? m_NameSystem.GetRenderedLabelName(r.m_Subject) ?? "" : "");
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        private void AddRecords(Entity owner, Entity sign)
        {
            if (m_RecordSystem.Copy(owner, m_RecordRows))
                foreach (SkiRecord r in m_RecordRows)
                    m_RecordOut.Add((sign, r));
        }
    }
}
