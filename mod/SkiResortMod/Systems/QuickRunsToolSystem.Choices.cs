// Quick runs tool: the plans to pick from (PlanChoiceRules: up to three sizes of the scan's one plan). The scan's worker finds them, so a pick
// plans nothing: it sets the lift and trail switches (PlanChoiceRules.Toggles) and the rest of the mountain stays on the map as a faint line.
// A scan starts with the growing resort, or the whole mountain when there is none. A new plan (another region) takes the size picked last.
// The switches stay the player's: a click changes one trail or lift of the picked plan. A pick drops such changes, and the hub says so (ChoiceEdited).
// The building is not changed: Build builds the trails that are on, the plan sheet the lifts that are on.
// Logs: "[plans]" per scan and per pick, a [cost] line per scan.
// Engine notes: EngineNotes/ResortPlanner.md (Plans to pick from)

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class QuickRunsToolSystem
    {
        private static readonly PlanChoice[] s_NoChoices = new PlanChoice[0];
        private readonly HashSet<int> m_KeepIds = new HashSet<int>();   // runs that stay on although their lift is off (AutoRun.Id)
        private PlanChoice[] m_Choices = s_NoChoices;
        private long[] m_ChoicePrices = new long[0];
        private const PlanSize StartSize = PlanSize.Growing;   // the plausible plan for most players
        private PlanSize m_Size = StartSize;
        private ulong m_SwitchesOf;   // the plan hash the switches belong to, 0 = none

        /// <summary>The plans of the shown scan, smallest first. Empty without a preview.</summary>
        internal PlanChoice[] Choices => HasPreview ? m_Choices : s_NoChoices;

        /// <summary>The place in Choices of the picked plan, -1 without one.</summary>
        internal int PickedChoice => PlanChoiceRules.IndexOf(Choices, m_Size);

        /// <summary>The player switched lifts or trails since the pick. The next pick drops that.</summary>
        internal bool ChoiceEdited
        {
            get
            {
                int at = PickedChoice;
                return at >= 0 && !PlanChoiceRules.Untouched(m_Published, m_Choices[at], m_OffPods, m_OffLifts, m_OffIds, m_KeepIds);
            }
        }

        /// <summary>What a plan costs in all: its lifts and its trails as they are built (PlanFees).</summary>
        internal long ChoicePrice(int choice) => m_ChoicePrices[choice];

        /// <summary>One bit per plan the city cannot pay now. The hub pushes when it changes.</summary>
        internal int ChoicesShort
        {
            get
            {
                PlanChoice[] list = Choices;
                if (list.Length == 0)
                    return 0;
                long money = CityMoney();
                int bits = 0;
                for (int i = 0; i < list.Length; i++)
                    if (!QuickRunsRules.CanPay(money, m_ChoicePrices[i]))
                        bits |= 1 << i;
                return bits;
            }
        }

        /// <summary>FinishScan, before the enabled flags: the scan's plans, and the switches of the picked one when this is another plan than the
        /// switches belong to (a Kinds change keeps the plan and the player's switches).</summary>
        private void TakeChoices(QuickRunsScanJob job)
        {
            m_Choices = s_NoChoices;
            if (job == null || job.Result.Status != AutoPlanStatus.Ok)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (job.ChoicesError != null)
                Mod.Log.Error($"!!! {nameof(QuickRunsToolSystem)}: the plans to pick from failed, the whole plan is shown. Please report this stack: {job.ChoicesError}");
            m_Choices = job.Choices;
            m_ChoicePrices = new long[m_Choices.Length];
            int[] fees = PlanFees();
            double feesMs = SkiFrameCost.Ms(t0);
            t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var text = new StringBuilder();
            for (int c = 0; c < m_Choices.Length; c++)
            {
                PlanChoice plan = m_Choices[c];
                for (int l = 0; l < plan.Lifts.Length; l++)
                    if (plan.Lifts[l] && job.Result.Resort.Lifts[l].Origin == LiftOrigin.Proposed)
                        m_ChoicePrices[c] += math.max(0L, job.Result.Resort.Lifts[l].Cost);
                for (int i = 0; i < plan.Runs.Length; i++)
                    if (plan.Runs[i])
                        m_ChoicePrices[c] += QuickRunsRules.FeeAt(job.Result.Runs[i], i, fees);
                text.Append(c == 0 ? "" : "; ").Append(ChoiceText(c));
            }
            ulong hash = job.Plan?.Hash ?? 0UL;
            if (m_Choices.Length > 0 && hash != m_SwitchesOf)
            {
                if (PlanChoiceRules.IndexOf(m_Choices, m_Size) < 0)
                    m_Size = m_Size == PlanSize.First && m_Choices[0].Size == PlanSize.Growing ? PlanSize.Growing : PlanSize.Whole;
                SetSwitches(job.Result, m_Choices[PlanChoiceRules.IndexOf(m_Choices, m_Size)]);
                m_SwitchesOf = hash;
            }
            else if (PlanChoiceRules.IndexOf(m_Choices, m_Size) < 0)
                m_Size = PlanSize.Whole;
            Say($"QuickRuns [plans]: {m_Choices.Length} plan(s) to pick from: {text}; shown {m_Size}");
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "QuickRuns [cost] plans to pick from: {0:F1} ms on the scan's worker, {1:F2} ms on the main thread, once per scan (the trails' shapes and fees, needed by the preview anyway: {2:F2} ms)",
                job.ChoicesMs, SkiFrameCost.Ms(t0), feesMs));
        }

        private string ChoiceText(int choice)
        {
            PlanChoice c = m_Choices[choice];
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} lift(s), {2} trail(s) (G/B/K/DB {3}/{4}/{5}/{6}), {7} cat track(s), {8} in all",
                c.Size, c.LiftCount, c.Trails, c.Count[1], c.Count[2], c.Count[3], c.Count[4], c.Tracks, m_ChoicePrices[choice]);
        }

        private void SetSwitches(AutoPlanResult r, PlanChoice choice)
        {
            m_OffPods.Clear();
            m_Refused.Clear();
            PlanChoiceRules.Toggles(r, choice, m_OffLifts, m_OffIds, m_KeepIds);
        }

        /// <summary>The hub's plan card (HubSet "plan", value = PlanSize).</summary>
        private string PickPlan(int value)
        {
            int at = value >= 0 && value <= (int)PlanSize.Whole ? PlanChoiceRules.IndexOf(Choices, (PlanSize)value) : -1;
            if (at < 0)
                return "no such plan in this preview";
            bool edited = ChoiceEdited;
            m_Size = m_Choices[at].Size;
            SetSwitches(m_Published, m_Choices[at]);
            RefreshEnabled();
            SyncSheetToggles();
            Say($"QuickRuns [plans]: picked {ChoiceText(at)}{(edited ? "; the player's own switches are dropped" : "")}");
            return "plan " + m_Size;
        }
    }
}
