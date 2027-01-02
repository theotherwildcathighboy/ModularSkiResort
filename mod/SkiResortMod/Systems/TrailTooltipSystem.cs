// The trail tool's mouse tooltip. In Mod.cs the system runs UpdateAfter
// TempCostTooltipSystem at UITooltip (load-bearing: TooltipUISystem clears the mouse group each frame, TooltipUISystem.cs:48-55).
// Lines are LocaleEN keys SkiResort.Trail.* in display units (DisplayText); the bowl brush uses TrailTooltipSystem.Bowls.cs instead, and
// the Cat track mode adds its grade lines (TrailTooltipSystem.Grade.cs).
// A warning or refusal leads (TooltipFlipRules.WarningsFirst), five lines at most (Cap). Cat track mode: one steepest value, no skiers line.
// Near the screen's bottom the lines go to an own group that grows upward from above the cursor (TooltipFlipRules.Above).
// A "!!!" ERROR disables the system until the next load.
// Engine notes: EngineNotes/TrailTooltipSystem.md

using System;
using System.Collections.Generic;
using Game.Input;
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
        private StringTooltip m_Prompt, m_Width, m_Rating, m_Keep, m_NoWay, m_Size, m_Skiers, m_Snow, m_Warn, m_Lot, m_Notice, m_HoverName, m_SnapStart, m_SnapEnd;
        private IntTooltip m_Fee, m_EditFee;
        /// <summary>The fee's label says which of the trails pay for snow guns.</summary>
        private LocalizedString FeeLabel(TrailStrokeToolSystem.Live live)
        {
            if (live.Pieces == 0)
                return TrailRules.FeeHasGuns(live.Kind, live.Flags) ? m_FeeGunsLabel : m_FeeLabel;
            if (live.GunsPieces == 0 || live.GunsPieces == live.Pieces)
                return live.GunsPieces > 0 ? m_FeeGunsLabel : m_FeeLabel;
            if (m_FeeSomeN != live.GunsPieces || m_FeeSomeOf != live.Pieces)
            {
                m_FeeSomeN = live.GunsPieces;
                m_FeeSomeOf = live.Pieces;
                m_FeeSomeLabel = LocalizedString.Id(Prefix + "FEE_GUNS_SOME", ("N", new LocalizedNumber<int>(m_FeeSomeN, "integer")),
                    ("MAX", new LocalizedNumber<int>(m_FeeSomeOf, "integer")));
            }
            return m_FeeSomeLabel;
        }

        private LocalizedString m_FeeSomeLabel;   // "3 of 4 with snow guns", built when a number changed
        private int m_FeeSomeOf = -1, m_FeeSomeN = -1;
        private readonly LocalizedString m_FeeLabel = LocalizedString.Id(Prefix + "FEE"), m_FeeGunsLabel = LocalizedString.Id(Prefix + "FEE_GUNS");
        private ErrorLatch m_Error;   // tripped = off until the next load
        // this frame's lines, and the group above the cursor near the screen's bottom
        private readonly List<IWidget> m_Lines = new List<IWidget>();
        private TooltipGroup m_Above;
        private bool m_WasAbove;

        /// <summary>The trail tool shows its drawing or pending readout now (rating, size, fee, snow): the snow line's own tooltip
        /// (SkiSnowLineTooltipSystem) then adds nothing, the readout's snow line says it for this trail. The same test as Lines.</summary>
        internal static bool ReadoutShown(TrailStrokeToolSystem tool)
        {
            if (tool == null || !tool.Active || tool.AreaMode || tool.ParkMode)
                return false;
            if (tool.Drawing)
                return tool.Current != null;
            TrailStrokeToolSystem.Mode mode = tool.ModeNow;
            bool dragging = mode == TrailStrokeToolSystem.Mode.DragNode || mode == TrailStrokeToolSystem.Mode.DragEdge;
            return tool.HasPending && tool.PendingLive != null && (dragging ? tool.DraggingPending : tool.Hover == Entity.Null);
        }

        /// <summary>Collects a line for this frame (Emit sends them). Hides TooltipSystemBase.AddMouseTooltip for every partial.</summary>
        private new void AddMouseTooltip(IWidget tooltip) => m_Lines.Add(tooltip);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Prompt = new StringTooltip { path = "skiTrailPrompt", color = TooltipColor.Info };
            m_Width = new StringTooltip { path = "skiTrailWidth", color = TooltipColor.Info };
            m_Rating = new StringTooltip { path = "skiTrailRating", color = TooltipColor.Info };
            m_Keep = new StringTooltip { path = "skiTrailKeep" };
            m_NoWay = new StringTooltip { path = "skiTrailNoWay", color = TooltipColor.Info };
            m_Size = new StringTooltip { path = "skiTrailSize", color = TooltipColor.Info };
            m_Skiers = new StringTooltip { path = "skiTrailSkiers", color = TooltipColor.Info };
            m_Snow = new StringTooltip { path = "skiTrailSnow", color = TooltipColor.Info };
            m_Warn = new StringTooltip { path = "skiTrailWarn", color = TooltipColor.Warning };
            m_Lot = new StringTooltip { path = "skiTrailLot", color = TooltipColor.Warning };
            m_Notice = new StringTooltip { path = "skiTrailNotice", color = TooltipColor.Info };
            m_HoverName = new StringTooltip { path = "skiTrailHoverName", color = TooltipColor.Info };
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
                label = m_FeeLabel,
                unit = "money",
            };
            CreateBulldozeLines();   // TrailTooltipSystem.Bulldoze.cs
            Mod.Log.Info($"{nameof(TrailTooltipSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !(m_Tool.Active || m_Bulldoze.Active))
                return;
            try
            {
                m_Lines.Clear();
                if (m_Tool.Active)
                    Lines();
                else
                    BulldozeLines();
                Emit();
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(TrailTooltipSystem), " — the trail tooltip is off until the next game load", ex);
            }
        }

        /// <summary>This frame's lines, warnings first: to the mouse group, or above the cursor when they would run off the screen's
        /// bottom (TooltipFlipRules.Above, with hysteresis).</summary>
        private void Emit()
        {
            if (m_Lines.Count == 0)
            {
                m_WasAbove = false;
                return;
            }
            TooltipFlipRules.WarningsFirst(m_Lines, w => w is StringTooltip s && (s.color == TooltipColor.Warning || s.color == TooltipColor.Error));
            // the last lines go first, never the price (the only IntTooltips); the grade lines stand right after the rating
            TooltipFlipRules.Cap(m_Lines, TooltipFlipRules.MaxLines, w => w is IntTooltip);
            InputManager input = InputManager.instance;
            bool above = false;
            float2 at = default;
            if (input != null && input.mouseOnScreen)
            {
                UnityEngine.Vector3 mouse = input.mousePosition;
                float y = UnityEngine.Screen.height - mouse.y;   // from the top, as TooltipUISystem places the mouse group
                above = TooltipFlipRules.Above(y, UnityEngine.Screen.height, m_Lines.Count, m_WasAbove);
                at = math.round(new float2(mouse.x, TooltipFlipRules.AboveY(y, UnityEngine.Screen.height)));
            }
            m_WasAbove = above;
            if (!above)
            {
                for (int i = 0; i < m_Lines.Count; i++)
                    base.AddMouseTooltip(m_Lines[i]);
                return;
            }
            if (m_Above == null)
            {
                m_Above = new TooltipGroup
                {
                    path = "skiTrailAbove",
                    horizontalAlignment = TooltipGroup.Alignment.Start,
                    verticalAlignment = TooltipGroup.Alignment.End,   // the lines grow upward from the anchor
                };
            }
            m_Above.position = at;
            m_Above.children.Clear();
            for (int i = 0; i < m_Lines.Count; i++)
                m_Above.children.Add(m_Lines[i]);
            AddGroup(m_Above);
        }

        private void Lines()
        {
            if (m_Tool.AreaMode)
            {
                AreaLines();   // the bowl brush (TrailTooltipSystem.Bowls.cs)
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
            // the pending trail's readout (what Create builds) while idle off the built trails, or while one of its handles is dragged
            bool pending = !drawing && m_Tool.HasPending && m_Tool.PendingLive != null && (dragging ? m_Tool.DraggingPending : hover == Entity.Null);
            if (pending)
                live = m_Tool.PendingLive;
            bool readout = (drawing || pending) && live != null;
            string promptKey = PromptKey(mode, hover);
            // over a readout, no "Draw a trail" / "New trail, not built yet": the readout is the trail
            if (promptKey != null && !(readout && (promptKey == "PROMPT" || promptKey == "PROMPT_DIRECT" || promptKey == "PROMPT_PENDING")))
            {
                m_Prompt.value = LocalizedString.Id(Prefix + promptKey);
                AddMouseTooltip(m_Prompt);
            }
            ILocElement width = DisplayText.Length(dragging ? m_Tool.DragWidthM : m_Tool.WidthM);
            // The width of the next trail. Over a built trail it would read as that trail's own width. With a readout it joins the size line.
            if (!readout && hover == Entity.Null)
            {
                m_Width.value = LocalizedString.Id(Prefix + "WIDTH", ("W", width));
                AddMouseTooltip(m_Width);
            }
            if (m_Tool.GuideNoWay)
            {
                m_NoWay.value = LocalizedString.Id(Prefix + "KEEP_NONE", ("BAND", ColorWord(m_Tool.TargetBand)), ("WIN", DisplayText.Length(TrailGuideRules.RadiusM)));
                AddMouseTooltip(m_NoWay);
            }
            if (drawing || dragging)
                Snaps(drawing);
            if (dragging && m_Tool.DragPreview != null && !m_Tool.DraggingPending)
            {
                m_EditFee.value = m_Tool.DragCharge;
                m_EditFee.color = TrailRules.CanPay(m_Trails.CityMoney, m_Tool.DragCharge) ? TooltipColor.Info : TooltipColor.Error;
                AddMouseTooltip(m_EditFee);
                string refused = m_Tool.DragRefusal;
                if (refused != null)
                {
                    m_Warn.value = refused == "REFUSE_SHORT"
                        ? LocalizedString.Id(Prefix + "TOO_SHORT", ("MIN", DisplayText.Length(TrailRules.MinLengthM)))
                        : LocalizedString.Id(Prefix + "NOTICE_" + refused);
                    AddMouseTooltip(m_Warn);
                }
            }

            int gradeAt = -1;   // Cat track mode: the grade lines go right after the rating line
            if (readout)
            {
                TrailProfile p = live.Profile;
                // Cat track mode: the plan line names the graded steepest part, so the rating of today's ground stays off (one steepest value)
                if (!PlanShows(dragging || drawing))
                {
                    // "About": the spine profile's estimate while the stroke moves; the ring rater's rating once it holds still or is released
                    m_Rating.value = LocalizedString.Id(Prefix + (live.Estimate ? "RATING_ABOUT" : !m_Tool.CatTrackMode && RatingBandRules.Easier(live.Band, live.Grade) ? "RATING_EASIER" : "RATING"),
                        ("BAND", Band(live.Band, live.Grade)), ("SD", DisplayText.Slope(live.Grade)), ("WIN", DisplayText.Length(math.min(TrailRules.GradeWindowM, p.LengthM))));
                    AddMouseTooltip(m_Rating);
                    KeepLine(live);
                }
                gradeAt = m_Lines.Count;
                if (drawing || dragging)
                    RateOnReleaseLine(live);
                // The drop skied (a stroke drawn uphill is skied downhill; it read "drop -232 m"), and the width
                m_Size.value = LocalizedString.Id(Prefix + "SIZE_WIDTH",
                    ("L", DisplayText.Length(p.LengthM)), ("D", DisplayText.Height(p.SkiedDropM)), ("W", width));
                AddMouseTooltip(m_Size);
                // The fee Create charges: TrailRules.Fee over the pending shape, the same call as TrailSystem.Create (the "2,560 vs
                // 2,540" were two trails, 225 m and 215 m)
                // a stroke too short to be a trail: no fee and no skiers line, the too-short line says it (TrailRules.ReadoutPrices)
                bool prices = TrailRules.ReadoutPrices(live.Refusal);
                m_Fee.value = live.Fee;
                m_Fee.label = FeeLabel(live);
                m_Fee.color = live.CanPay ? TooltipColor.Info : TooltipColor.Error;
                if (prices)
                    AddMouseTooltip(m_Fee);
                ILocElement skiers = new LocalizedNumber<int>(live.SkiersPerDay, "integer");
                if (!float.IsNaN(live.NaturalShare))
                {
                    // the skiers and the winter snow on one line; guns only with the box on
                    m_Skiers.value = LocalizedString.Id(Prefix + "SKIERS_" + TrailRules.SnowLineKey(live.Kind, live.Flags) +
                        TrailRules.SkiersCountSuffix(live.SkiersPerDay), ("N", skiers),
                        ("NAT", DisplayText.Percent((int)math.round(live.NaturalShare * 100f))),
                        ("GUNS", DisplayText.Percent((int)math.round(live.GunsShare * 100f))));
                }
                else
                    m_Skiers.value = LocalizedString.Id(Prefix + "SKIERS" + TrailRules.SkiersCountSuffix(live.SkiersPerDay), ("N", skiers));
                if (TrailRules.ReadoutSkiers(live.Refusal, live.Kind))
                    AddMouseTooltip(m_Skiers);
                string notice = FreshNotice();
                if (live.Refusal == "REFUSE_SHORT")
                {
                    m_Warn.value = LocalizedString.Id(Prefix + "TOO_SHORT", ("MIN", DisplayText.Length(TrailRules.MinLengthM)));
                    AddMouseTooltip(m_Warn);
                }
                else if (live.Refusal != null)
                {
                    if (notice != live.Refusal)   // the notice line says the same refusal: once
                    {
                        m_Warn.value = LocalizedString.Id(Prefix + "NOTICE_" + live.Refusal);   // REFUSE_LONG, REFUSE_SHAPE, REFUSE_HIGHWAY, REFUSE_LAND: no argument
                        AddMouseTooltip(m_Warn);
                    }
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
                // a resort building lot the corridor crosses (TrailLotRules): a warning, Create still builds; not over a refusal
                if (live.LotCount > 0 && live.Refusal == null)
                {
                    ILocElement name = !string.IsNullOrEmpty(live.LotCustomName)
                        ? (ILocElement)LocalizedString.Value(live.LotCustomName)
                        : LocalizedString.Id("Assets.NAME[" + live.LotPrefab + "]");
                    // the Welcome Sign's custom name is the resort's: its line names the sign (TrailLotKinds.LotKey)
                    if (live.LotSign)
                        m_Lot.value = live.LotCount > 1
                            ? LocalizedString.Id(Prefix + TrailLotKinds.LotKey(true, live.LotCount), ("N", new LocalizedNumber<int>(live.LotCount - 1, "integer")))
                            : LocalizedString.Id(Prefix + TrailLotKinds.LotKey(true, live.LotCount));
                    else
                        m_Lot.value = live.LotCount > 1
                            ? LocalizedString.Id(Prefix + "LOT_MORE", ("NAME", name), ("N", new LocalizedNumber<int>(live.LotCount - 1, "integer")))
                            : LocalizedString.Id(Prefix + "LOT", ("NAME", name));
                    AddMouseTooltip(m_Lot);
                }
                ClimbLine(live);
            }
            else if (hover != Entity.Null)
            {
                HoverLines();
            }
            if (readout || m_Tool.HasPending)
            {
                int from = m_Lines.Count;
                GradeLines(dragging || drawing, readout ? live.Refusal : null, readout ? live : null);
                for (int i = from; gradeAt >= 0 && i < m_Lines.Count; i++)
                {
                    IWidget w = m_Lines[i];
                    m_Lines.RemoveAt(i);
                    m_Lines.Insert(gradeAt++, w);
                }
            }
            else
            {
                DroppedTrackLine();   // the refused stroke is gone (build on release)
            }
            NoticeLine();
        }

        /// <summary>A hovered trail or bowl: its name and rating.</summary>
        private void HoverLines()
        {
            m_HoverName.value = m_Tool.HoverPinned
                ? LocalizedString.Id(Prefix + "HOVER_PINNED", ("NAME", Name()), ("BAND", Band(m_Tool.HoverBand, m_Tool.HoverGrade)))
                : LocalizedString.Id(Prefix + (m_Tool.HoverEasier ? "HOVER_EASIER" : "HOVER"), ("NAME", Name()), ("BAND", Band(m_Tool.HoverBand, m_Tool.HoverGrade)), ("SD", DisplayText.Slope(m_Tool.HoverGrade)));
            AddMouseTooltip(m_HoverName);
        }

        /// <summary>TrailSystem.NoticeKey while it shows (NoticeFrames), else null.</summary>
        private string FreshNotice()
        {
            string notice = m_Trails.NoticeKey;
            return notice != null && UnityEngine.Time.frameCount - m_Trails.NoticeFrame <= NoticeFrames ? notice : null;
        }

        /// <summary>The last result (TrailSystem.NoticeKey) for NoticeFrames.</summary>
        private void NoticeLine()
        {
            string notice = FreshNotice();
            if (notice != null)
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
                        // an end offers the join only when it meets a piece to join, else no prompt
                        return m_Tool.HoverNode == 0 || m_Tool.HoverNode >= s.Count - 1 ? (m_Tool.HoverEndJoins() ? "PROMPT_END" : null) : "PROMPT_NODE";
                    case TrailStrokeToolSystem.HandleKind.Edge:
                        return null;
                    default:
                        return "PROMPT_PENDING";
                }
            }
            if (m_Tool.Op != TrailOp.None)
                return m_Tool.Op == TrailOp.Split ? "PROMPT_OP_SPLIT" : m_Tool.Op == TrailOp.Cut ? "PROMPT_OP_CUT" : "PROMPT_OP_POINT";
            if (hover == Entity.Null)
                return m_Tool.BuildOnRelease ? "PROMPT_DIRECT" : "PROMPT";
            if (hover != m_Tool.Picked)
                return "PROMPT_PICK";
            switch (m_Tool.HoverHandle)
            {
                case TrailStrokeToolSystem.HandleKind.Node:
                    return m_Tool.HoverBuiltEnd ? (m_Tool.HoverEndJoins() ? "PROMPT_END" : "PROMPT_END_MOVE") : "PROMPT_NODE";
                case TrailStrokeToolSystem.HandleKind.Edge:
                    return null;
                default:
                    return m_Tool.HoverIsBowl ? "PROMPT_HOVER_BOWL" : "PROMPT_HOVER";
            }
        }

        /// <summary>The snaps of the stroke (start and end) or of a dragged end node: one line ("{A} · {B}" when both).</summary>
        private void Snaps(bool drawing)
        {
            SnapPoint start = m_Tool.StartSnap, end = m_Tool.EndSnap;
            bool s = drawing && start.Snapped, e = end.Snapped;
            if (s && e)
            {
                m_SnapStart.value = LocalizedString.Id(Prefix + "SNAPS",
                    ("A", LocalizedString.Id(Prefix + "SNAP_START_" + start.Kind)), ("B", LocalizedString.Id(Prefix + "SNAP_END_" + end.Kind)));
                AddMouseTooltip(m_SnapStart);
            }
            else if (s)
            {
                m_SnapStart.value = LocalizedString.Id(Prefix + "SNAP_START_" + start.Kind);
                AddMouseTooltip(m_SnapStart);
            }
            else if (e)
            {
                m_SnapEnd.value = LocalizedString.Id(Prefix + "SNAP_END_" + end.Kind);
                AddMouseTooltip(m_SnapEnd);
            }
        }

        /// <summary>How much steep ground still fits before the stroke turns harder, or that it is past the dock's Keep to rating (the bar on the
        /// trail marks why). Nothing on a stroke whose end is not steep.</summary>
        private void KeepLine(TrailStrokeToolSystem.Live live)
        {
            if (m_Tool.CatTrackMode)
                return;
            if (live.Target != SlopeBand.Flat && live.Band > live.Target)
            {
                m_Keep.value = LocalizedString.Id(Prefix + "KEEP_PAST", ("BAND", ColorWord(live.Band)));
                m_Keep.color = TooltipColor.Warning;
            }
            else if (live.Profile.LeftM > 0f && live.Band <= live.Profile.LeftBand)
            {
                m_Keep.value = LocalizedString.Id(Prefix + "KEEP_LEFT", ("DROP", DisplayText.HeightLeft(live.Profile.LeftM)), ("BAND", ColorWord(live.Profile.LeftBand + 1)));
                m_Keep.color = TooltipColor.Info;
            }
            else
                return;
            AddMouseTooltip(m_Keep);
        }

        /// <summary>A rating as a color word in the grading scheme shown ("black"; European: "red" for the Blue band).</summary>
        private static LocalizedString ColorWord(SlopeBand band) => LocalizedString.Id(DisplayText.Key("SkiResort.Hub.ICON[" +
            (band <= SlopeBand.Green ? "green" : band == SlopeBand.Blue ? "blue" : band == SlopeBand.Black ? "black" : "dblack") + "]"));

        /// <summary>A rating name in the grading scheme shown (DisplayUnits.RatingNameKey): European grading names the piste class at
        /// the crux grade (a fraction; NaN = unknown, the hardest class the band can be). The North American scheme names the band.</summary>
        private static LocalizedString Band(SlopeBand band, float grade) =>
            LocalizedString.Id(DisplayUnits.RatingNameKey((int)band, grade, DisplayState.Scheme == GradeScheme.European));

        private LocalizedString Name() => NameOf(m_Tool.HoverCustomName, m_Tool.HoverHasName, m_Tool.HoverName);

        private static LocalizedString NameOf(string custom, bool named, SkiRunName n)
        {
            if (!string.IsNullOrEmpty(custom))
                return LocalizedString.Value(custom);
            string key = named ? SkiRunNameRules.Key(n.m_Index) : null;
            if (key == null)
                return LocalizedString.Id(Prefix + "UNNAMED");
            if (n.m_Form == SkiRunNameRules.FormUpper || n.m_Form == SkiRunNameRules.FormLower)
                return LocalizedString.Id(FormKeys[n.m_Form - 1], ("NAME", LocalizedString.Id(key)));
            return LocalizedString.Id(key);
        }
    }
}
