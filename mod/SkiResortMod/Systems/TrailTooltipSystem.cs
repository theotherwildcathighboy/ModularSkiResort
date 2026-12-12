// The trail tool's mouse tooltip. The pattern is CatTrackGradeTooltipSystem's; in Mod.cs the system runs UpdateAfter
// TempCostTooltipSystem at UITooltip (load-bearing: TooltipUISystem clears the mouse group each frame, TooltipUISystem.cs:48-55).
// Lines, all LocaleEN keys SkiResort.Trail.* in display units (DisplayText):
//   * always: the prompt (drawing, a hovered trail, or idle) and the width;
//   * while drawing (TrailStrokeToolSystem.Current): the rating band and the steepest window (marked on the trail), length and drop, the
//     fee (the vanilla money row; red when the city cannot pay), skiers a day, the winter snow shares (the snowmaking share only with
//     the dock's Snow guns box on, TrailRules.SnowLineKey), no sign in range, too short;
//   * with a trail pending (TrailStrokeToolSystem.PendingLive): the same lines for what Create builds (the fee is the total of
//     its pieces), off the built trails or while one of its handles is dragged; its refusal (why Create is off) as the warning;
//   * on a hovered trail: its name, rating (the ring rater, the hub band; a pinned band says so) and the refund a right click gives;
//   * the prompt names the handle under the cursor (node, wall, body); the snaps while drawing; while dragging a handle the
//     new width and the fee of the edit;
//   * a notice for NoticeSeconds after a create, delete, undo or refusal (TrailSystem.NoticeKey).
//   * in the tool's area mode (the bowl brush) the lines of TrailTooltipSystem.Bowls.cs instead.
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
        private StringTooltip m_Prompt, m_Width, m_Rating, m_Size, m_Skiers, m_Snow, m_Warn, m_Notice, m_HoverName, m_HoverRefund, m_SnapStart, m_SnapEnd;
        private IntTooltip m_Fee, m_EditFee;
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
            m_SnapStart = new StringTooltip { path = "skiTrailSnapStart", color = TooltipColor.Success };
            m_SnapEnd = new StringTooltip { path = "skiTrailSnapEnd", color = TooltipColor.Success };
            m_EditFee = new IntTooltip
            {
                path = "skiTrailEditFee",
                icon = "Media/Game/Icons/Money.svg",
                label = LocalizedString.Id(Prefix + "EDIT_FEE"),
                unit = "money",
            };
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
            if (m_Tool.AreaMode)
            {
                AreaLines();   // the bowl brush (TrailTooltipSystem.Bowls.cs)
                NoticeLine();
                return;
            }
            if (m_Tool.ParkPicking)
            {
                // The dock's Park mode before a trail is picked. A hovered trail that cannot be a park says why at once.
                bool other = m_Tool.PickHover != Entity.Null && !m_Tool.PickHoverGroomed;
                m_Prompt.value = LocalizedString.Id(Prefix + (other ? "PROMPT_PARK_PICK_OTHER" : "PROMPT_PARK_PICK"));
                AddMouseTooltip(m_Prompt);
                NoticeLine();
                return;
            }
            if (m_Tool.ParkMode)
            {
                ParkLines();   // terrain park features (TrailTooltipSystem.Park.cs)
                ParkNoticeLine();
                return;
            }
            TrailStrokeToolSystem.Live live = m_Tool.Current;
            bool drawing = m_Tool.Drawing;
            TrailStrokeToolSystem.Mode mode = m_Tool.ModeNow;
            bool dragging = mode == TrailStrokeToolSystem.Mode.DragNode || mode == TrailStrokeToolSystem.Mode.DragEdge;
            Entity hover = drawing || dragging ? Entity.Null : m_Tool.Hover;
            string promptKey = PromptKey(mode, hover);
            if (promptKey != null)
            {
                m_Prompt.value = LocalizedString.Id(Prefix + promptKey);
                AddMouseTooltip(m_Prompt);
            }
            m_Width.value = LocalizedString.Id(Prefix + "WIDTH", ("W", DisplayText.Length(dragging ? m_Tool.DragWidthM : m_Tool.WidthM)));
            AddMouseTooltip(m_Width);
            if (drawing || dragging)
                Snaps(drawing);
            if (dragging && m_Tool.DragPreview != null && !m_Tool.DraggingPending)
            {
                m_EditFee.value = m_Tool.DragCharge;
                m_EditFee.color = TrailRules.CanPay(m_Trails.CityMoney, m_Tool.DragCharge) ? TooltipColor.Info : TooltipColor.Error;
                AddMouseTooltip(m_EditFee);
            }

            // the pending trail's readout (what Create builds) while idle off the built trails, or while one of its handles is dragged
            bool pending = !drawing && m_Tool.HasPending && m_Tool.PendingLive != null && (dragging ? m_Tool.DraggingPending : hover == Entity.Null);
            if (pending)
                live = m_Tool.PendingLive;
            if ((drawing || pending) && live != null)
            {
                TrailProfile p = live.Profile;
                m_Rating.value = LocalizedString.Id(Prefix + "RATING",
                    ("BAND", Band(p.Band, p.MaxGrade)), ("SD", DisplayText.Slope(p.MaxGrade)), ("WIN", DisplayText.Length(math.min(TrailRules.GradeWindowM, p.LengthM))));
                AddMouseTooltip(m_Rating);
                // The drop skied (a stroke drawn uphill is skied downhill; it read "drop -232 m")
                m_Size.value = LocalizedString.Id(Prefix + "SIZE", ("L", DisplayText.Length(p.LengthM)), ("D", DisplayText.Height(p.SkiedDropM)));
                AddMouseTooltip(m_Size);
                m_Fee.value = live.Fee;
                m_Fee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
                AddMouseTooltip(m_Fee);
                m_Skiers.value = LocalizedString.Id(Prefix + "SKIERS", ("N", new LocalizedNumber<int>(live.SkiersPerDay, "integer")));
                AddMouseTooltip(m_Skiers);
                if (!float.IsNaN(live.NaturalShare))
                {
                    m_Snow.value = LocalizedString.Id(Prefix + TrailRules.SnowLineKey(live.Kind, live.Flags),   // guns only with the box on
                        ("NAT", new LocalizedNumber<int>((int)math.round(live.NaturalShare * 100f), "percentage")),
                        ("GUNS", new LocalizedNumber<int>((int)math.round(live.GunsShare * 100f), "percentage")));
                    AddMouseTooltip(m_Snow);
                }
                if (live.Refusal == "REFUSE_SHORT")
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "TOO_SHORT", ("MIN", DisplayText.Length(TrailRules.MinLengthM)));
                    AddMouseTooltip(m_Warn);
                }
                else if (live.Refusal != null)
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "NOTICE_" + live.Refusal);   // REFUSE_LONG, REFUSE_SHAPE: no argument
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
                HoverLines();
            }
            NoticeLine();
        }

        /// <summary>A hovered trail or bowl: its name, rating and the refund a right click gives.</summary>
        private void HoverLines()
        {
            m_HoverName.value = m_Tool.HoverPinned
                ? LocalizedString.Id(Prefix + "HOVER_PINNED", ("NAME", Name()), ("BAND", Band(m_Tool.HoverBand, m_Tool.HoverGrade)))
                : LocalizedString.Id(Prefix + "HOVER", ("NAME", Name()), ("BAND", Band(m_Tool.HoverBand, m_Tool.HoverGrade)), ("SD", DisplayText.Slope(m_Tool.HoverGrade)));
            AddMouseTooltip(m_HoverName);
            m_HoverRefund.value = LocalizedString.Id(Prefix + "HOVER_REFUND", ("MONEY", new LocalizedNumber<int>(m_Tool.HoverRefund, "money")));
            AddMouseTooltip(m_HoverRefund);
        }

        /// <summary>The last result (TrailSystem.NoticeKey) for NoticeFrames.</summary>
        private void NoticeLine()
        {
            string notice = m_Trails.NoticeKey;
            if (notice != null && UnityEngine.Time.frameCount - m_Trails.NoticeFrame <= NoticeFrames)
            {
                bool bad = notice.StartsWith("REFUSE", StringComparison.Ordinal) || notice == "UNDO_NONE" || notice == "NOTHING";
                m_Notice.color = bad ? TooltipColor.Warning : TooltipColor.Success;
                m_Notice.value = LocalizedString.Id(Prefix + "NOTICE_" + notice,
                    ("MONEY", new LocalizedNumber<int>(m_Trails.NoticeMoney, "money")),
                    ("MIN", DisplayText.Length(TrailRules.MinLengthM)),
                    ("BAND", Band(m_Trails.NoticeBand, m_Trails.NoticeGrade)),
                    ("MINAREA", DisplayText.Area(CoverageRules.MinAreaM2)),
                    ("MAXAREA", DisplayText.Area(CoverageRules.MaxAreaM2)));
                AddMouseTooltip(m_Notice);
            }
        }

        /// <summary>The prompt: what the left button does now (the handle under the cursor). Null = no prompt line (a drag in progress
        ///  and an edge handle need none, the width and slope readouts show the state).</summary>
        private string PromptKey(TrailStrokeToolSystem.Mode mode, Entity hover)
        {
            switch (mode)
            {
                case TrailStrokeToolSystem.Mode.Drawing:
                case TrailStrokeToolSystem.Mode.DragNode:
                case TrailStrokeToolSystem.Mode.DragEdge:
                    return null;
            }
            if (hover == Entity.Null && m_Tool.HoverPiece >= 0)
            {
                // the pending trail's handles (its ends join only another pending piece; a built trail after Create)
                switch (m_Tool.HoverHandle)
                {
                    case TrailStrokeToolSystem.HandleKind.Node:
                        TrailShape s = m_Tool.Pending[m_Tool.HoverPiece];
                        return m_Tool.HoverNode == 0 || m_Tool.HoverNode >= s.Count - 1 ? "PROMPT_END" : "PROMPT_NODE";
                    case TrailStrokeToolSystem.HandleKind.Edge:
                        return null;
                    default:
                        return "PROMPT_PENDING";
                }
            }
            if (hover == Entity.Null)
                return "PROMPT";
            switch (m_Tool.HoverHandle)
            {
                case TrailStrokeToolSystem.HandleKind.Node:
                    return m_Tool.HoverNode == 0 || (m_Trails.IsLiveTrail(hover) && m_Tool.HoverNode >= m_Trails.ShapeOf(hover).Count - 1)
                        ? "PROMPT_END" : "PROMPT_NODE";
                case TrailStrokeToolSystem.HandleKind.Edge:
                    return null;
                default:
                    return m_Tool.HoverIsBowl ? "PROMPT_HOVER_BOWL" : "PROMPT_HOVER";
            }
        }

        /// <summary>The snaps of the stroke (start and end) or of a dragged end node.</summary>
        private void Snaps(bool drawing)
        {
            SnapPoint start = m_Tool.StartSnap, end = m_Tool.EndSnap;
            if (drawing && start.Snapped)
            {
                m_SnapStart.value = LocalizedString.Id(Prefix + "SNAP_START_" + start.Kind);
                AddMouseTooltip(m_SnapStart);
            }
            if (end.Snapped)
            {
                m_SnapEnd.value = LocalizedString.Id(Prefix + "SNAP_END_" + end.Kind);
                AddMouseTooltip(m_SnapEnd);
            }
        }

        /// <summary>A rating name in the grading scheme shown (DisplayUnits.RatingNameKey): European grading names the piste class at
        /// the crux grade (a fraction; NaN = unknown, the hardest class the band can be). The North American scheme names the band.</summary>
        private static LocalizedString Band(SlopeBand band, float grade) =>
            LocalizedString.Id(DisplayUnits.RatingNameKey((int)band, grade, DisplayState.Scheme == GradeScheme.European));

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
