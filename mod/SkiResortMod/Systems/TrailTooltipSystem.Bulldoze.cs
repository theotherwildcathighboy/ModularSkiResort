// The trail tooltip's lines under the game's bulldozer (TrailBulldozeSystem): the trail's name, what a click does and pays back, and after a
// delete the result with the way back.

using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem
    {
        private TrailBulldozeSystem m_Bulldoze;
        private StringTooltip m_DozeWarn, m_DozeBack;

        private void CreateBulldozeLines()
        {
            m_Bulldoze = World.GetOrCreateSystemManaged<TrailBulldozeSystem>();
            m_DozeWarn = new StringTooltip { path = "skiTrailDoze", color = TooltipColor.Warning };
            m_DozeBack = new StringTooltip { path = "skiTrailDozeBack", value = LocalizedString.Id(Prefix + "BULLDOZE_BACK"), color = TooltipColor.Info };
        }

        private void BulldozeLines()
        {
            Entity trail = m_Bulldoze.Hover;
            if (trail != Entity.Null && m_Trails.IsLiveTrail(trail))
            {
                SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
                bool named = EntityManager.HasComponent<SkiRunName>(trail);
                string custom = World.GetOrCreateSystemManaged<Game.UI.NameSystem>().TryGetCustomName(trail, out string text) ? text : null;
                m_HoverName.value = NameOf(custom, named, named ? EntityManager.GetComponentData<SkiRunName>(trail) : default);
                AddMouseTooltip(m_HoverName);
                int refund = TrailRules.Refund(t.m_Paid);
                m_DozeWarn.value = LocalizedString.Id(Prefix + (refund <= 0 ? "BULLDOZE_FREE" : t.m_Kind == TrailRules.TrailCatTrack ? "BULLDOZE_TRACK" : "BULLDOZE"),
                    ("MONEY", new LocalizedNumber<int>(refund, "money")));
                AddMouseTooltip(m_DozeWarn);
            }
            NoticeLine();
            if (m_Bulldoze.CanUndo && FreshNotice() == "DELETED")
                AddMouseTooltip(m_DozeBack);
        }
    }
}
