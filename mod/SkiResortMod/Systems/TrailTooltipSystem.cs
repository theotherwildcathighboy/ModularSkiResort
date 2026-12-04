// The trail tool's mouse tooltip (1.1, PLAN-1.1 T2a). The pattern is CatTrackGradeTooltipSystem's; in Mod.cs the system runs UpdateAfter
// TempCostTooltipSystem at UITooltip (load-bearing: TooltipUISystem clears the mouse group each frame, TooltipUISystem.cs:48-55).
// Lines, all LocaleEN keys SkiResort.Trail.* in display units (DisplayText):
//   * always: the prompt (drawing, a hovered trail, or idle) and the width;
//   * while drawing (TrailStrokeToolSystem.Current): the rating band and the steepest window (marked on the trail), length and drop, the
//     fee (the vanilla money row; red when the city cannot pay), skiers a day, the winter snow shares, no sign in range, too short;
//   * on a hovered trail: its name, rating and the refund a right click gives;
//   * a notice for NoticeSeconds after a create, delete, undo or refusal (TrailSystem.NoticeKey).
// A "!!!" ERROR disables the system until the next load.

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Game.UI.Widgets;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailTooltipSystem : TooltipSystemBase
    {
        internal const string Prefix = "SkiResort.Trail.";
        private const int NoticeFrames = 240;   // about 4 s at 60 fps
        private static readonly string[] FormKeys = { "SkiResort.Hub.RUN_NAME_FORM[Upper]", "SkiResort.Hub.RUN_NAME_FORM[Lower]" };

        private TrailStrokeToolSystem m_Tool;
        private TrailSystem m_Trails;
        private StringTooltip m_Prompt, m_Width, m_Rating, m_Size, m_Skiers, m_Snow, m_Warn, m_Notice, m_HoverName, m_HoverRefund;
        private IntTooltip m_Fee;
        private bool m_Disabled;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Prompt = new StringTooltip { path = "skiTrailPrompt", color = TooltipColor.Info };
            m_Width = new StringTooltip { path = "skiTrailWidth", color = TooltipColor.Info };
            m_Rating = new StringTooltip { path = "skiTrailRating", color = TooltipColor.Info };
            m_Size = new StringTooltip { path = "skiTrailSize", color = TooltipColor.Info };
            m_Skiers = new StringTooltip { path = "skiTrailSkiers", color = TooltipColor.Info };
            m_Snow = new StringTooltip { path = "skiTrailSnow", color = TooltipColor.Info };
            m_Warn = new StringTooltip { path = "skiTrailWarn", color = TooltipColor.Warning };
            m_Notice = new StringTooltip { path = "skiTrailNotice", color = TooltipColor.Info };
            m_HoverName = new StringTooltip { path = "skiTrailHoverName", color = TooltipColor.Info };
            m_HoverRefund = new StringTooltip { path = "skiTrailHoverRefund", color = TooltipColor.Info };
            // The vanilla cost row's widget shape (TempCostTooltipSystem.cs:44-56) with our label, as SkiRunTooltipSystem's fee row.
            m_Fee = new IntTooltip
            {
                path = "skiTrailFee",
                icon = "Media/Game/Icons/Money.svg",
                label = LocalizedString.Id(Prefix + "FEE"),
                unit = "money",
            };
            Mod.Log.Info($"{nameof(TrailTooltipSystem)} created");
        }

        protected override void OnUpdate()
        {
            if (m_Disabled || !m_Tool.Active)
                return;
            try
            {
                Lines();
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! {nameof(TrailTooltipSystem)} EXCEPTION — the trail tooltip is off until the next game load:\n{ex}");
            }
        }

        private void Lines()
        {
            TrailStrokeToolSystem.Live live = m_Tool.Current;
            bool drawing = m_Tool.Drawing;
            Entity hover = drawing ? Entity.Null : m_Tool.Hover;
            m_Prompt.value = LocalizedString.Id(Prefix + (drawing ? "PROMPT_DRAWING" : hover != Entity.Null ? "PROMPT_HOVER" : "PROMPT"));
            AddMouseTooltip(m_Prompt);
            m_Width.value = LocalizedString.Id(Prefix + "WIDTH", ("W", DisplayText.Length(m_Tool.WidthM)));
            AddMouseTooltip(m_Width);

            if (drawing && live != null)
            {
                TrailProfile p = live.Profile;
                m_Rating.value = LocalizedString.Id(Prefix + "RATING",
                    ("BAND", Band(p.Band)), ("SD", DisplayText.Slope(p.MaxGrade)), ("WIN", DisplayText.Length(math.min(TrailRules.GradeWindowM, p.LengthM))));
                AddMouseTooltip(m_Rating);
                m_Size.value = LocalizedString.Id(Prefix + "SIZE", ("L", DisplayText.Length(p.LengthM)), ("D", DisplayText.Height(p.DropM)));
                AddMouseTooltip(m_Size);
                m_Fee.value = live.Fee;
                m_Fee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
                AddMouseTooltip(m_Fee);
                m_Skiers.value = LocalizedString.Id(Prefix + "SKIERS", ("N", new LocalizedNumber<int>(live.SkiersPerDay, "integer")));
                AddMouseTooltip(m_Skiers);
                if (!float.IsNaN(live.NaturalShare))
                {
                    m_Snow.value = LocalizedString.Id(Prefix + "SNOW",
                        ("NAT", new LocalizedNumber<int>((int)math.round(live.NaturalShare * 100f), "percentage")),
                        ("GUNS", new LocalizedNumber<int>((int)math.round(live.GunsShare * 100f), "percentage")));
                    AddMouseTooltip(m_Snow);
                }
                if (live.Refusal == "REFUSE_SHORT")
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "TOO_SHORT", ("MIN", DisplayText.Length(TrailRules.MinLengthM)));
                    AddMouseTooltip(m_Warn);
                }
                else if (!live.CanPay)
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "NO_MONEY");
                    AddMouseTooltip(m_Warn);
                }
                else if (!live.HasGate)
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "NO_SIGN", ("RADIUS", DisplayText.Length(SkiRunOwnershipSystem.TetherMeters)));
                    AddMouseTooltip(m_Warn);
                }
            }
            else if (hover != Entity.Null)
            {
                m_HoverName.value = LocalizedString.Id(Prefix + "HOVER", ("NAME", Name()), ("BAND", Band(m_Tool.HoverProfile.Band)),
                    ("SD", DisplayText.Slope(m_Tool.HoverProfile.MaxGrade)));
                AddMouseTooltip(m_HoverName);
                m_HoverRefund.value = LocalizedString.Id(Prefix + "HOVER_REFUND", ("MONEY", new LocalizedNumber<int>(m_Tool.HoverRefund, "money")));
                AddMouseTooltip(m_HoverRefund);
            }

            string notice = m_Trails.NoticeKey;
            if (notice != null && UnityEngine.Time.frameCount - m_Trails.NoticeFrame <= NoticeFrames)
            {
                bool bad = notice.StartsWith("REFUSE", StringComparison.Ordinal) || notice == "UNDO_NONE" || notice == "NOTHING";
                m_Notice.color = bad ? TooltipColor.Warning : TooltipColor.Success;
                m_Notice.value = LocalizedString.Id(Prefix + "NOTICE_" + notice,
                    ("MONEY", new LocalizedNumber<int>(m_Trails.NoticeMoney, "money")),
                    ("MIN", DisplayText.Length(TrailRules.MinLengthM)));
                AddMouseTooltip(m_Notice);
            }
        }

        private static LocalizedString Band(SlopeBand band) => LocalizedString.Id(DisplayText.Key("SkiResort.SlopeBand[" + band + "]"));

        private LocalizedString Name()
        {
            if (!string.IsNullOrEmpty(m_Tool.HoverCustomName))
                return LocalizedString.Value(m_Tool.HoverCustomName);
            SkiRunName n = m_Tool.HoverName;
            string key = m_Tool.HoverHasName ? SkiRunNameRules.Key(n.m_Index) : null;
            if (key == null)
                return LocalizedString.Id(Prefix + "UNNAMED");
            if (n.m_Form == SkiRunNameRules.FormUpper || n.m_Form == SkiRunNameRules.FormLower)
                return LocalizedString.Id(FormKeys[n.m_Form - 1], ("NAME", LocalizedString.Id(key)));
            return LocalizedString.Id(key);
        }
    }
}
