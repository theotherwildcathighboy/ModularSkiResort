// Mouse tooltip of the lift-line tool. It shows the prompt for the current step, a refusal notice and the plan line (tower count, length
// and what is wrong, in words), the rise, the skiers per hour and the price. Over a tower it shows the tower's height and clearance. Over a built section's rope (first step) it shows
// the section a click removes. The overlay cannot draw text, so the height lives here.
// Player text is a LocaleEN SkiResort.LiftTool.* key with {ARG} values (LocalizedString.Id(key, args), like SkiRunTooltipSystem). Never use
// IdWithFallback(fixedId, text): the frontend's translate cache is keyed by the id alone (Cities2_Data/Content/Game/UI/index.js
// `function dc()`), so a fixed id with changing text keeps the first text. The log keeps the full detail (LiftLineEdit.Describe).
// One INFO log line per prompt change, so a field log shows the prompt.
// Mod.cs: UpdateAt UITooltip (the TooltipSystemBase phase). Tooltips draw only while the mouse is not over the UI
// (TooltipUISystem.OnUpdate: !mouseOverUI). One "!!!" ERROR disables it until the next load.

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Game.UI.Widgets;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineTooltipSystem : TooltipSystemBase
    {
        private LiftLineToolSystem m_Tool;
        private StringTooltip m_Prompt, m_Notice, m_Plan, m_Facts, m_Hover;
        private LocalizedString m_LastPrompt, m_LastNotice, m_LastPlan, m_LastFacts, m_LastHover;
        private string m_LoggedPrompt;
        private ErrorLatch m_Error;   // tripped = off until the next load

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<LiftLineToolSystem>();
            m_Prompt = new StringTooltip { path = "skiLiftLinePrompt", color = TooltipColor.Info };
            m_Notice = new StringTooltip { path = "skiLiftLineNotice", color = TooltipColor.Warning };
            m_Plan = new StringTooltip { path = "skiLiftLinePlan", color = TooltipColor.Info };
            m_Facts = new StringTooltip { path = "skiLiftLineFacts", color = TooltipColor.Info };
            m_Hover = new StringTooltip { path = "skiLiftLineHover", color = TooltipColor.Info };
            Mod.Log.Info($"{nameof(LiftLineTooltipSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftLineTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_Tool.IsActive)
            {
                m_LoggedPrompt = null;
                if (!m_Error.Tripped && m_Tool.LeftNotice is LocalizedString left)   // the player has another tool, and a lift he confirmed was not built
                    Show(m_Notice, ref m_LastNotice, left);
                return;
            }
            try
            {
                LiftLineEdit e = m_Tool.Edit;
                string key = LiftLineInput.PromptKey(m_Tool.Step, m_Tool.PendingTypeName, m_Tool.Dragging, m_Tool.DragOff);
                if (!string.Equals(key, m_LoggedPrompt, StringComparison.Ordinal))
                {
                    m_LoggedPrompt = key;
                    Mod.Log.Info($"LiftLine [tooltip]: step {m_Tool.Step}, prompt {key}");
                }
                Show(m_Prompt, ref m_LastPrompt, LiftLineToolSystem.T(key, ("TYPE", TypeText(m_Tool.PendingTypeName))));
                LocalizedString? notice = m_Tool.Notice;
                if (notice.HasValue)
                    Show(m_Notice, ref m_LastNotice, notice.Value);
                if (m_Tool.Step == LiftLineStep.PickBase && m_Tool.SectionHovered)   // the section a click removes (the rope pick)
                    Show(m_Hover, ref m_LastHover, LiftLineToolSystem.T("SECTION", ("TYPE", TypeText(m_Tool.HoverSectionTypeId)),
                        ("LENGTH", LiftLineToolSystem.M(m_Tool.HoverSectionLengthM))));
                if (e?.Plan != null)
                {
                    Show(m_Plan, ref m_LastPlan, PlanText(e.Plan, m_Tool.Drafting, out bool clear));
                    m_Plan.color = !clear ? TooltipColor.Warning : m_Tool.Drafting ? TooltipColor.Info : TooltipColor.Success;
                    if (m_Tool.TryFacts(out float rise, out float skiers, out long cost))
                        Show(m_Facts, ref m_LastFacts, FactsText(rise, skiers, m_Tool.GamePreview ? -1L : cost));   // the game shows its own price then
                    LocalizedString? hover = HoverText(e);
                    if (hover.HasValue)
                        Show(m_Hover, ref m_LastHover, hover.Value);
                }
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(LiftLineTooltipSystem), " — lift-line tooltip disabled until the next game load", ex);
            }
        }

        /// <summary>The lift type's name for {TYPE} (TYPE[id], and TYPE[any] while no type is known).</summary>
        private static LocalizedString TypeText(string typeId) =>
            LocalizedString.Id(LiftLineToolSystem.LocPrefix + "TYPE[" + (LiftLineInput.KnownType(typeId) ? typeId : "any") + "]");

        /// <summary>The plan line: tower count and length, and the first thing wrong in words (the overlay shows where): a span below the
        /// floor (red), an edge too steep for the engine (red), a span above the max rope height (purple), a tower whose rope bends past
        /// its sheave train's cap (red tower, PLAN_TRAIN), a tower the rope runs through steeper than the type's pitch cap (red tower,
        /// PLAN_PITCH), a tram tower whose rope bends past the saddle cap (red tower, PLAN_SADDLE), a tower whose rope half is past its
        /// carrier clearance (red tower, PLAN_CLEARANCE). Green (Success) only for PLAN_CLEAR, a Sound plan. A
        /// draft is never green and names nothing that stops the build (ShownPlanKey).</summary>
        internal static LocalizedString PlanText(LiftTowerPlan plan, bool draft, out bool clear)
        {
            string key = LiftLineInput.ShownPlanKey(LiftLineInput.PlanKey(plan, out float length), draft);
            clear = key == "PLAN_CLEAR";
            return LiftLineToolSystem.T(key, ("TOWERS", LiftLineToolSystem.N(plan.LineTowers)), ("LENGTH", LiftLineToolSystem.M(length)),
                ("TYPE", TypeText(plan.Constants.TypeId)), ("CAP", LiftLineToolSystem.A(plan.Constants.PitchCapDeg)));
        }

        /// <summary>The line's rise and the skiers it takes up in an hour, with the price while <paramref name="cost"/> is known (0 or more). The
        /// price moves in steps of 1,000: it is an estimate.</summary>
        private static LocalizedString FactsText(float riseM, float skiersPerHour, long cost)
        {
            int people = (int)math.round(skiersPerHour / 10f) * 10;
            return cost < 0L
                ? LiftLineToolSystem.T("FACTS", ("RISE", LiftLineToolSystem.H(riseM)), ("SKIERS", LiftLineToolSystem.N(people)))
                : LiftLineToolSystem.T("FACTS_PRICE", ("RISE", LiftLineToolSystem.H(riseM)), ("SKIERS", LiftLineToolSystem.N(people)),
                    ("COST", new LocalizedNumber<int>((int)math.min(int.MaxValue, (cost + 500L) / 1000L * 1000L), "money")));
        }

        /// <summary>Over a tower: its number, its height (the ladder member's tower top above its base) and the lowest chair or cabin
        /// over the ground in its two spans.</summary>
        private LocalizedString? HoverText(LiftLineEdit e)
        {
            LiftTowerPlan plan = e.Plan;
            int t = m_Tool.HoverTower;
            if (t <= 0 || t >= plan.Nodes.Length - 1)
                return null;
            string key = LiftLineInput.TowerKey(plan, t, e.IsPinned(plan.Nodes[t].AlongM), out float height, out float clear,
                                                out float bend, out float cap);
            return LiftLineToolSystem.T(key, ("N", LiftLineToolSystem.N(t)), ("COUNT", LiftLineToolSystem.N(plan.LineTowers)),
                ("HEIGHT", LiftLineToolSystem.H(height)), ("CLEAR", LiftLineToolSystem.H(clear)), ("DEG", LiftLineToolSystem.Deg(bend)),
                ("CAP", LiftLineToolSystem.A(cap)), ("LIMIT", LiftLineToolSystem.Deg(cap)));   // LIMIT: TOWER_CLEARANCE's 41.5 / 57.5
        }

        private void Show(StringTooltip tip, ref LocalizedString last, LocalizedString text)
        {
            if (!text.Equals(last))
            {
                last = text;
                tip.value = text;
            }
            AddMouseTooltip(tip);
        }
    }
}
