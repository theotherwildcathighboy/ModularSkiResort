// The trail tool's park mode lines (1.1 T355c): the prompt with the picked feature, its price (red when the city cannot pay), why it does
// not fit (the same REFUSE_PARK_* text as the click's notice), the refund of a feature under the cursor, and the season rule. The notice line
// carries the picked feature's numbers (W, MIN, MAX, N): a REFUSE_PARK_* notice names the same limit as the live warning.

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem
    {
        private IntTooltip m_ParkFee;

        private void ParkLines()
        {
            TrailStrokeToolSystem.ParkLive live = m_Tool.ParkCurrent;
            ParkSpec spec = TerrainParkRules.Palette[m_Tool.ParkPick];
            LocalizedString feature = LocalizedString.Id("SkiResort.Park." + spec.Key);
            m_Prompt.value = LocalizedString.Id(Prefix + "PROMPT_PARK", ("FEATURE", feature));
            AddMouseTooltip(m_Prompt);
            if (live == null || !live.HasCursor)
                return;
            if (live.HoverFeature >= 0)
            {
                m_HoverRefund.value = LocalizedString.Id(Prefix + "PARK_HOVER_REFUND", ("MONEY", new LocalizedNumber<int>(live.HoverRefund, "money")));
                AddMouseTooltip(m_HoverRefund);
                return;
            }
            if (m_ParkFee == null)
                m_ParkFee = new IntTooltip
                {
                    path = "skiParkFee",
                    icon = "Media/Game/Icons/Money.svg",
                    label = LocalizedString.Id(Prefix + "PARK_FEE"),
                    unit = "money",
                };
            m_ParkFee.value = live.Price;
            m_ParkFee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
            AddMouseTooltip(m_ParkFee);
            if (live.Refusal != ParkRefusal.None)
            {
                m_Warn.value = ParkText("NOTICE_REFUSE_PARK_" + TerrainParkRules.RefusalKey(live.Refusal), spec, 0);
                AddMouseTooltip(m_Warn);
            }
            else if (!live.CanPay)
            {
                m_Warn.value = LocalizedString.Id(Prefix + "NO_MONEY");
                AddMouseTooltip(m_Warn);
            }
            else
            {
                m_Snow.value = LocalizedString.Id(Prefix + (spec.Kind == TerrainParkRules.KindPipe ? "PARK_SEASON_PIPE" : "PARK_SEASON"),
                    ("D", DisplayText.Length(TerrainParkRules.PipeSnowM)));
                AddMouseTooltip(m_Snow);
            }
        }

        /// <summary>NoticeLine for the park mode: the same notice with the picked feature's limits as arguments.</summary>
        private void ParkNoticeLine()
        {
            string notice = m_Trails.NoticeKey;
            if (notice == null || UnityEngine.Time.frameCount - m_Trails.NoticeFrame > NoticeFrames)
                return;
            bool bad = notice.StartsWith("REFUSE", StringComparison.Ordinal) || notice == "UNDO_NONE" || notice == "NOTHING";
            m_Notice.color = bad ? TooltipColor.Warning : TooltipColor.Success;
            m_Notice.value = ParkText("NOTICE_" + notice, TerrainParkRules.Palette[m_Tool.ParkPick], m_Trails.NoticeMoney);
            AddMouseTooltip(m_Notice);
        }

        private static LocalizedString ParkText(string key, ParkSpec spec, int money) =>
            LocalizedString.Id(Prefix + key,
                ("MONEY", new LocalizedNumber<int>(money, "money")),
                ("W", DisplayText.Length(math.ceil(spec.MinTrailWidthM * 10f) / 10f)),   // critique v1 L7: rounded up (10.23 m reads 10.3 m, not 10.2)
                ("MIN", new LocalizedNumber<int>((int)spec.GradeMinPct, "percentage")),
                ("MAX", new LocalizedNumber<int>((int)spec.GradeMaxPct, "percentage")),
                ("N", new LocalizedNumber<int>(TerrainParkRules.MaxPerTrail, "integer")));
    }
}
