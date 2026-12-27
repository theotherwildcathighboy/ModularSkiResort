// SkiResortHubUISystem, the records' binding.
//   `records` (bindings.ts RecordRow): the books of SkiRecordSystem, every ski area's and the city's (sign Null: the avalanches outside the ski areas).
//             The hub picks the best of all areas itself. `name` = the lift or the trail as the hub's own rows name it, outside the ski areas the place,
//             "" when there is none or it is gone. `subject` = that lift, trail or place, and of the most vertical the citizen, whose name is `skier`
//             (the game's Name). Null when it is gone. Months without an injury have no row while nobody can be injured. Panel binding, no Demand: pushed
//             while observed, when a book, the areas, the lifts or the trails changed.
// One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.UI;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_RecordsBinding;
        private SkiRecordSystem m_RecordSystem;
        private bool m_RecordsWasActive;
        private (int Books, int Resorts, int Lifts, int Runs, bool CanInjure) m_RecordsSeen;
        private readonly List<Entity> m_RecordSkiers = new List<Entity>(8);   // the citizens named in the last push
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
                var now = (m_RecordSystem.Revision, m_Stats.ResortsRevision, m_Stats.LiftsRevision, m_Stats.RunsRevision, SkiRecordSystem.CanInjure);
                if (!m_RecordsWasActive || now != m_RecordsSeen || RecordSkierLeft())
                {
                    m_RecordsSeen = now;
                    m_RecordsBinding.Update();
                }
            }
            m_RecordsWasActive = active;
        }

        private bool RecordSkierLeft()
        {
            foreach (Entity e in m_RecordSkiers)
                if (!IsAliveInCity(e))
                    return true;
            return false;
        }

        private void WriteRecords(IJsonWriter writer)
        {
            m_RecordSkiers.Clear();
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
                bool skier = r.Kind == SkiRecordKind.Vertical && IsAliveInCity(r.m_Subject);
                if (skier)
                    m_RecordSkiers.Add(r.m_Subject);
                string name = r.Kind == SkiRecordKind.Vertical ? "" : RecordPlace(sign, r);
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
                writer.PropertyName("volume");
                writer.Write(SkiRecordRules.ByVolume(r.Kind) ? r.m_Spare : 0);
                writer.PropertyName("before");
                writer.Write(r.m_Before);
                writer.PropertyName("name");
                writer.Write(name);
                writer.PropertyName("subject");
                UnityWriters.Write(writer, skier || name != "" ? r.m_Subject : Entity.Null);
                writer.PropertyName("skier");
                writer.Write(skier ? m_NameSystem.GetName(r.m_Subject) : NameSystem.Name.CustomName(""));   // always a Name: one shape
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        /// <summary>The game's own name of a trail or lift is its prefab or nothing, so those come from the hub's rows. A place in the city is a building.</summary>
        private string RecordPlace(Entity sign, in SkiRecord r)
        {
            if (r.m_Subject == Entity.Null || !EntityManager.Exists(r.m_Subject))
                return "";
            if (sign == Entity.Null)
                return m_NameSystem.GetRenderedLabelName(r.m_Subject) ?? "";
            if (r.Kind == SkiRecordKind.Line)
                return TryLiftOfBase(r.m_Subject, out LiftStats lift) ? lift.Name ?? "" : "";
            return TryRunName(r.m_Subject, out string name) ? name : "";
        }

        private void AddRecords(Entity owner, Entity sign)
        {
            if (!m_RecordSystem.Copy(owner, m_RecordRows))
                return;
            bool canInjure = SkiRecordSystem.CanInjure;
            foreach (SkiRecord r in m_RecordRows)
                if (canInjure || r.Kind != SkiRecordKind.NoInjury)
                    m_RecordOut.Add((sign, r));
        }
    }
}
