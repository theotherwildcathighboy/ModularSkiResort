// The trail tooltip's bowl lines, the partial of TrailTooltipSystem for the tool's area mode (the bowl brush). Lines,
// all LocaleEN keys SkiResort.Trail.*:
//   * always: the prompt (painting, erasing, a hovered bowl, or idle) and the brush size;
//   * while painting (TrailStrokeToolSystem.AreaCurrent): the rating on the outline, the area, the fee (a new bowl) or the edit's charge, skiers
//     a day, and one warning: too small, too large, in pieces, no money, no sign in range;
//   * on a hovered bowl: its name, rating and the refund its delete gives (the trail lines);
//   * the notice line (TrailTooltipSystem.NoticeLine).

using Game.UI.Localization;
using Game.UI.Tooltip;
using Game.UI.Widgets;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem
    {
        private IntTooltip m_BowlFee;
        private StringTooltip m_BowlSize;

        private void AreaLines()
        {
            if (m_BowlFee == null)
            {
                m_BowlFee = new IntTooltip
                {
                    path = "skiTrailBowlFee",
                    icon = "Media/Game/Icons/Money.svg",
                    label = LocalizedString.Id(Prefix + "BOWL_FEE"),
                    unit = "money",
                };
                m_BowlSize = new StringTooltip { path = "skiTrailBowlSize", color = TooltipColor.Info };
            }
            bool painting = m_Tool.Drawing;
            Entity hover = painting ? Entity.Null : m_Tool.Hover;
            // No prompt while a stroke is painted (releasing a drag is standard; the size and rating lines stay)
            if (!painting)
            {
                m_Prompt.value = LocalizedString.Id(Prefix + (hover != Entity.Null ? "PROMPT_BOWL_HOVER" : "PROMPT_BOWL"));
                AddMouseTooltip(m_Prompt);
            }
            m_Width.value = LocalizedString.Id(Prefix + "BRUSH", ("W", DisplayText.Length(m_Tool.WidthM)));
            AddMouseTooltip(m_Width);

            TrailStrokeToolSystem.AreaLive live = m_Tool.AreaCurrent;
            if (painting && live != null)
            {
                if (live.Rated)
                {
                    m_Rating.value = LocalizedString.Id(Prefix + "BOWL_RATING", ("BAND", Band(live.Band, float.NaN)));
                    AddMouseTooltip(m_Rating);
                }
                m_BowlSize.value = LocalizedString.Id(Prefix + "BOWL_SIZE", ("A", DisplayText.Area(live.AreaM2)));
                AddMouseTooltip(m_BowlSize);
                IntTooltip fee = live.Editing ? m_EditFee : m_BowlFee;
                fee.value = live.Fee;
                fee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
                AddMouseTooltip(fee);
                if (live.Rated)
                {
                    m_Skiers.value = LocalizedString.Id(Prefix + "SKIERS" + TrailRules.SkiersCountSuffix(live.SkiersPerDay),
                        ("N", new LocalizedNumber<int>(live.SkiersPerDay, "integer")));
                    AddMouseTooltip(m_Skiers);
                }
                string warn = live.Refusal == "REFUSE_BOWL_SMALL" ? "BOWL_SMALL"
                            : live.Refusal == "REFUSE_BOWL_LARGE" ? "BOWL_LARGE"
                            : live.Refusal == "REFUSE_BOWL_SPLIT" ? "BOWL_SPLIT"
                            : live.Refusal == CityLand.RefuseBowl ? "NOTICE_REFUSE_BOWL_LAND"
                            : !live.CanPay ? "NO_MONEY"
                            : !live.HasGate && !live.Editing ? "NO_SIGN"
                            : null;
                if (warn != null)
                {
                    m_Warn.value = LocalizedString.Id(Prefix + warn,
                        ("MINAREA", DisplayText.Area(CoverageRules.MinAreaM2)), ("MAXAREA", DisplayText.Area(CoverageRules.MaxAreaM2)),
                        ("RADIUS", DisplayText.Length(SkiRunOwnershipSystem.TetherMeters)));
                    AddMouseTooltip(m_Warn);
                }
            }
            else if (hover != Entity.Null)
            {
                HoverLines();
            }
        }
    }
}
