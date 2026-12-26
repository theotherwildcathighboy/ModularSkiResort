// Quick runs tool: the plans to pick from (PlanChoiceRules: up to three sizes of the scan's one plan). The scan's worker finds them, so a pick
// plans nothing: it sets the lift and trail switches (PlanChoiceRules.Toggles) and the rest of the mountain stays on the map as a faint line.
// A scan starts with the growing resort, or the whole mountain when there is none. A click switches one trail or lift of the picked plan.
// Such changes and the picked size stay with the region: every scan of it, also after a build or its Undo, shows them again (SetSwitches).
// Another pick drops the changes, and the hub says so (ChoiceEdited).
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
        private PlanSize m_Want = StartSize, m_Size = StartSize;   // the size picked, and the one shown: this scan may not have the picked one
        private readonly PlanChanges m_Changes = new PlanChanges();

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

        /// <summary>FinishScan, before the enabled flags: the scan's plans, and the switches of the picked one with the player's changes.</summary>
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
            m_Size = PlanChoiceRules.IndexOf(m_Choices, m_Want) >= 0 ? m_Want
                : m_Want == PlanSize.First && PlanChoiceRules.IndexOf(m_Choices, PlanSize.Growing) >= 0 ? PlanSize.Growing : PlanSize.Whole;
            m_Refused.Clear();
            if (Pick == null)
                ClearPlanToggles();   // no plans: the whole mountain is on
            SetSwitches();
            Say($"QuickRuns [plans]: {m_Choices.Length} plan(s) to pick from: {text}; shown {m_Size} with {ChangesText()}");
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

        private string ChangesText() => $"{m_Changes.Lifts.Count} lift(s) and {m_Changes.Runs.Count} trail(s) switched by the player";

        /// <summary>The picked plan of m_Published, null when the scan has no plans to pick from (ChoicesError).</summary>
        private PlanChoice Pick
        {
            get
            {
                int at = PlanChoiceRules.IndexOf(m_Choices, m_Size);
                return at >= 0 ? m_Choices[at] : null;
            }
        }

        /// <summary>The switches from the picked plan and the player's changes.</summary>
        private void SetSwitches()
        {
            PlanChoice pick = Pick;
            if (pick != null)
                PlanChoiceRules.Toggles(m_Published, PlanChoiceRules.Changed(m_Published, pick, m_Changes), m_OffPods, m_OffLifts, m_OffIds, m_KeepIds);
        }

        /// <summary>The player switches a lift, with what it needs (PlanChoiceRules.SwitchLift). Returns whether it is on now.</summary>
        private bool SwitchLift(int lift)
        {
            if (Pick == null)
            {
                uint key = m_Published.Resort.Lifts[lift].Key;
                return m_OffLifts.Remove(key) || !m_OffLifts.Add(key);
            }
            bool on = PlanChoiceRules.SwitchLift(m_Published, Pick, m_Changes, lift);
            SetSwitches();
            return on;
        }

        /// <summary>The player switches the links and ways home as a group: the pod without a lift.</summary>
        private bool SwitchLinks(uint pod)
        {
            bool on = m_OffPods.Remove(pod) || !m_OffPods.Add(pod);
            m_Changes.NoLinks = !on;
            SetSwitches();
            return on;
        }

        /// <summary>The player switches one trail.</summary>
        private void SwitchRun(int run)
        {
            if (Pick == null)
            {
                int id = m_Published.Runs[run].Id;
                if (!m_OffIds.Remove(id))
                    m_OffIds.Add(id);
                return;
            }
            PlanChoiceRules.SwitchRun(m_Published, Pick, m_Changes, run);
            SetSwitches();
        }

        /// <summary>Another region: the start size, and no changes.</summary>
        private void ForgetPick()
        {
            ClearPlanToggles();
            m_Want = m_Size = StartSize;
        }

        /// <summary>The hub's plan card (HubSet "plan", value = PlanSize).</summary>
        private string PickPlan(int value)
        {
            int at = value >= 0 && value <= (int)PlanSize.Whole ? PlanChoiceRules.IndexOf(Choices, (PlanSize)value) : -1;
            if (at < 0)
                return "no such plan in this preview";
            bool edited = ChoiceEdited;
            m_Want = m_Size = m_Choices[at].Size;
            ClearPlanToggles();
            m_Refused.Clear();
            SetSwitches();
            RefreshEnabled();
            SyncSheetToggles();
            Say($"QuickRuns [plans]: picked {ChoiceText(at)}{(edited ? "; the player's own changes are dropped" : "")}");
            return "plan " + m_Size;
        }
    }
}
