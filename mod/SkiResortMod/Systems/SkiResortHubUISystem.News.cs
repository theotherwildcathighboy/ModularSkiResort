// SkiResortHubUISystem, the news' binding.
//   `news` (bindings.ts NewsRow): the entries of SkiNewsSystem, the newest first. The hub words them and takes the names of lifts and trails from its
//            own rows; guests and money of a season are the history's. Panel binding, no Demand: pushed while observed, when an entry changed.
// One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_NewsBinding;
        private SkiNewsSystem m_NewsSystem;
        private bool m_NewsWasActive;
        private int m_NewsSeen;
        private bool m_NewsRead;   // the News page was open since the hub was opened
        private readonly List<SkiNews> m_NewsRows = new List<SkiNews>(SkiNewsRules.Max);

        /// <summary>The News page shows. Its entries stop being new when the hub closes.</summary>
        private void OnNewsSeen() => m_NewsRead = true;

        private void NewsHub(bool open)
        {
            if (!open && m_NewsRead)
                SkiNewsSystem.Current?.MarkRead();
            m_NewsRead = false;
        }

        private void PushNews()
        {
            bool active = m_NewsBinding.active;
            if (active)
            {
                m_NewsSystem ??= World.GetOrCreateSystemManaged<SkiNewsSystem>();
                if (!m_NewsWasActive || m_NewsSystem.Revision != m_NewsSeen)
                {
                    m_NewsSeen = m_NewsSystem.Revision;
                    m_NewsBinding.Update();
                }
            }
            m_NewsWasActive = active;
        }

        private void WriteNews(IJsonWriter writer)
        {
            m_NewsSystem ??= World.GetOrCreateSystemManaged<SkiNewsSystem>();
            m_NewsSystem.Copy(m_NewsRows);
            writer.ArrayBegin((uint)m_NewsRows.Count);
            for (int i = m_NewsRows.Count - 1; i >= 0; i--)
            {
                SkiNews n = m_NewsRows[i];
                writer.TypeBegin("SkiResortMod.NewsRow");
                writer.PropertyName("kind");
                writer.Write((int)n.m_Kind);
                writer.PropertyName("fresh");
                writer.Write((n.m_Flags & SkiNews.FlagNew) != 0);
                writer.PropertyName("month");
                writer.Write(n.m_Month);
                writer.PropertyName("sign");
                UnityWriters.Write(writer, n.m_Area);
                writer.PropertyName("subject");
                UnityWriters.Write(writer, n.m_Subject);
                writer.PropertyName("count");
                writer.Write(n.m_Count);
                writer.PropertyName("total");
                writer.Write(n.m_Total);
                writer.PropertyName("key");
                writer.Write(n.m_Key);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
