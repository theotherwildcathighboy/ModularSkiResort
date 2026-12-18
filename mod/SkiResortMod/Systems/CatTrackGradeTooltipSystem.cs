// Cat track tool mouse tooltip. The pattern is the same as LiftLineTooltipSystem. In Mod.cs, the system runs UpdateAfter
// TempCostTooltipSystem at UITooltip.
// Every line is a LocaleEN key SkiResort.CatTrack.* (GradeMsg) with its {ARG} values in display units (GradeMsg.UnitOf: lengths in the
// game's unit setting, slopes in degrees, earthwork in m³ or yd³). The lines are plain sentences for a
// player, with no ids, decimals or log syntax. The log keeps the detail. GradeBatch GR-23 gates the texts.
// The step hint always shows while the tool is open. A refusal (CatTrackGradeToolSystem.Notice) shows as a warning under it.
// A "!!!" ERROR disables the system until the next load.

using System;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Game.UI.Widgets;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class CatTrackGradeTooltipSystem : TooltipSystemBase
    {
        private CatTrackGradeToolSystem m_Tool;
        private StringTooltip m_Prompt, m_Mode, m_Notice, m_Plan, m_Guard, m_Bank, m_Check;
        private string m_LastPrompt, m_LastMode, m_LastNotice, m_LastPlan, m_LastGuard, m_LastBank, m_LastCheck, m_LoggedPrompt;
        private ErrorLatch m_Error;   // tripped = off until the next load

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<CatTrackGradeToolSystem>();
            m_Prompt = new StringTooltip { path = "skiGradePrompt", color = TooltipColor.Info };
            m_Mode = new StringTooltip { path = "skiGradeMode", color = TooltipColor.Info };
            m_Notice = new StringTooltip { path = "skiGradeNotice", color = TooltipColor.Warning };
            m_Plan = new StringTooltip { path = "skiGradePlan", color = TooltipColor.Info };
            m_Guard = new StringTooltip { path = "skiGradeGuard", color = TooltipColor.Error };
            m_Bank = new StringTooltip { path = "skiGradeBank", color = TooltipColor.Warning };
            m_Check = new StringTooltip { path = "skiGradeCheck", color = TooltipColor.Info };
            Mod.Log.Info($"{nameof(CatTrackGradeTooltipSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(CatTrackGradeTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_Tool.IsActive)
            {
                m_LoggedPrompt = null;
                return;
            }
            try
            {
                string promptKey = m_Tool.DeleteMode ? m_Tool.DeletePromptKey : GradeInput.PromptKey(m_Tool.Step, m_Tool.Dragging);
                if (!string.Equals(promptKey, m_LoggedPrompt, StringComparison.Ordinal))
                {
                    m_LoggedPrompt = promptKey;
                    Mod.Log.Info($"Grade [tooltip]: step {m_Tool.Step} — prompt {promptKey}");
                }
                if (promptKey != null)
                    Show(m_Prompt, ref m_LastPrompt, GradeMsg.Of(promptKey));
                string modeKey = m_Tool.DeleteMode ? null : m_Tool.ModeKey;   // the Ski way names itself under the step hint
                if (modeKey != null)
                    Show(m_Mode, ref m_LastMode, GradeMsg.Of(modeKey));
                GradeMsg notice = m_Tool.Notice;
                if (!notice.IsEmpty)
                    Show(m_Notice, ref m_LastNotice, notice);
                GradeMsg plan = m_Tool.Dragging || m_Tool.DeleteMode ? GradeMsg.Empty : m_Tool.PlanMsg;
                if (!plan.IsEmpty)
                {
                    m_Plan.color = m_Tool.PlanOk ? TooltipColor.Success : TooltipColor.Warning;
                    Show(m_Plan, ref m_LastPlan, plan);
                    GradeMsg check = m_Tool.CheckMsg;   // the guards of this plan are still being solved
                    if (!check.IsEmpty)
                        Show(m_Check, ref m_LastCheck, check);
                    GradeMsg guard = m_Tool.GuardMsg;
                    if (!guard.IsEmpty)
                        Show(m_Guard, ref m_LastGuard, guard);
                    GradeMsg bank = m_Tool.BankMsg;
                    if (!bank.IsEmpty)
                        Show(m_Bank, ref m_LastBank, bank);
                }
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(CatTrackGradeTooltipSystem), " — grading tooltip disabled until the next game load", ex);
            }
        }

        private void Show(StringTooltip tip, ref string last, GradeMsg msg)
        {
            string sig = msg.Signature + "|" + DisplayState.Packed;   // a unit or slope setting change re-sets the text
            if (!string.Equals(sig, last, StringComparison.Ordinal))
            {
                last = sig;
                tip.value = Text(msg);
            }
            AddMouseTooltip(tip);
        }

        /// <summary>The message as a LocalizedString: the key SkiResort.CatTrack.KEY with each {ARG} in its display unit.</summary>
        internal static LocalizedString Text(GradeMsg msg)
        {
            int n = msg.Args == null ? 0 : msg.Args.Length;
            var args = new (string, ILocElement)[n];
            for (int i = 0; i < n; i++)
                args[i] = (msg.Args[i].Name, Arg(msg.Args[i].Name, msg.Args[i].Value));
            return LocalizedString.Id(GradeMsg.Prefix + msg.Key, args);
        }

        /// <summary>One {ARG} in its display unit (GradeMsg.UnitOf).</summary>
        private static ILocElement Arg(string name, float v)
        {
            switch (GradeMsg.UnitOf(name))
            {
                case GradeArgUnit.Length: return DisplayText.Length(v);
                case GradeArgUnit.Degrees: return DisplayText.SlopeDeg(v);   // degrees or percent (Options > Slope)
                case GradeArgUnit.Volume: return DisplayText.Volume(v);
                default: return new LocalizedNumber<int>((int)math.round(v), "integer");
            }
        }
    }
}
