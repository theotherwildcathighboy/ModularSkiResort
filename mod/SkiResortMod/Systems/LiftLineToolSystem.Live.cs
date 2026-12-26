// The line to the cursor. After the first end is picked, the second end follows the mouse with the real plan: towers, rope, length, rise,
// price, riders per hour and what is wrong, before the second click. Where the mouse rests, the plan is the one a click there gives
// (OpenLine), so nothing changes at the click. While it travels, the plan is a draft on coarser ground (LiftLineEdit.Draft). LiftLivePace
// says when it is planned again. The two stations stand as the game's own preview all the time, and at rest the whole lift does.
// A mouse over the hub rests where it left the ground, so the card there gets the exact numbers. A live plan writes no log line.

using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineToolSystem
    {
        private bool m_LivePlan;        // m_Edit is the line to the cursor (PickTop), not a picked line
        private bool m_LiveDraft;       // that plan is a draft (LiftLivePace.DraftNow)
        private LineEnd m_LiveEnd;      // where the cursor's click would end the line, or would have before the mouse left the ground
        private float3 m_LiveCursor;    // the cursor's end, and when it last moved
        private float m_LiveStillAt, m_LivePlannedAt, m_LivePlanS;
        private float m_DraftS, m_ExactS, m_ExactAt = float.NegativeInfinity;   // each kind keeps its own pace, so a slow exact plan does not hold up the next draft
        // What the line to the cursor cost, for one log line per drawn line (LogLive).
        private int m_LiveCount, m_LivePreviews;
        private float m_LiveSumS, m_LiveWorstS, m_LiveWorstM, m_LiveWorstPreviewS, m_LiveWorstRestS;

        private void UpdateLive()
        {
            if (m_State != ToolState.PickTop)
                return;
            if (!LiftLivePace.LooksNow(m_HasHit, m_LivePlan))
                return;
            LineEnd end = m_LiveEnd;
            if (m_HasHit ? !TryLiveEnd(out end) : !EndAlive(end))
            {
                DropLive();
                m_LandStanding = false;
                return;
            }
            m_LiveEnd = end;
            float now = UnityEngine.Time.unscaledTime;
            float3 at = EndPos(end);
            float still = StillS(at);
            bool same = m_LivePlan && end.Kind == m_Top.Kind && end.Node == m_Top.Node;
            float moved = same ? math.distance(at.xz, EndPos(m_Top).xz) : float.PositiveInfinity;
            bool draft = LiftLivePace.DraftNow(still);
            if (LiftLivePace.PlanNow(moved, now - (draft ? m_LivePlannedAt : m_ExactAt), draft ? m_DraftS : m_ExactS, still, m_LivePlan && m_LiveDraft))
            {
                DropLive();
                m_LiveDraft = draft;
                m_LivePlannedAt = now;
                if (!draft)
                    m_ExactAt = now;
                string refusal = SecondEndRefusal(end, out _);
                m_LandStanding = refusal == "OUTSIDE_LAND";
                if (refusal != null)
                    return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                m_LivePlan = true;
                OpenLine(end);
                m_LivePlanS = (float)sw.Elapsed.TotalSeconds;
                m_LiveCount++;
                m_LiveSumS += m_LivePlanS;
                if (draft)
                {
                    m_DraftS = m_LivePlanS;
                }
                else
                {
                    m_ExactS = m_LivePlanS;
                    m_LiveWorstRestS = math.max(m_LiveWorstRestS, m_LivePlanS);
                }
                if (draft && m_LivePlanS > m_LiveWorstS)
                {
                    m_LiveWorstS = m_LivePlanS;
                    m_LiveWorstM = m_Edit?.LengthM ?? 0f;
                }
                if (m_Edit?.Plan == null)
                    DropLive();
                else
                    ShowStations();
            }
            else if (same && LiftLivePace.FollowNow(moved, now - m_ShownAt))
            {
                Follow(end);
            }
            else if (m_LivePlan && !m_LiveDraft && !m_Ghost && LiftLivePace.PreviewNow(moved, still))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ClearGhost(null);
                EmitCourses(true);
                m_LivePreviews++;
                m_LiveWorstPreviewS = math.max(m_LiveWorstPreviewS, (float)sw.Elapsed.TotalSeconds);
            }
        }

        /// <summary>One line with the frame cost of the line to the cursor, when it is clicked or dropped.</summary>
        private void LogLive()
        {
            if (m_LiveCount > 0)
                Mod.Log.Info(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "LiftLine [cost]: {0} line to the cursor: {1} plan(s), worst moving {2:F1} ms at {3:F0} m, worst at rest {12:F1} ms, mean {4:F1} ms, last {5:F1} ms; {6} preview(s), worst {7:F1} ms; " +
                    "{8} station preview(s), worst {9:F1} ms; mean frame with a new one {10:F1} ms, without {11:F1} ms",
                    m_Type?.Id ?? "?", m_LiveCount, m_LiveWorstS * 1000f, m_LiveWorstM, m_LiveSumS / m_LiveCount * 1000f, m_LivePlanS * 1000f, m_LivePreviews,
                    m_LiveWorstPreviewS * 1000f, m_ShownFrames, m_ShownWorstS * 1000f, m_ShownSumS / math.max(1, m_ShownFrames) * 1000f,
                    m_CalmSumS / math.max(1, m_CalmFrames) * 1000f, m_LiveWorstRestS * 1000f));
            m_LiveCount = m_LivePreviews = m_ShownFrames = m_CalmFrames = 0;
            m_ShownWorstS = m_ShownSumS = m_CalmSumS = 0f;
            m_LiveSumS = m_LiveWorstS = m_LiveWorstM = m_LiveWorstPreviewS = m_LiveWorstRestS = 0f;
        }

        /// <summary>The end a click here would pick, without a word and without touching the station. False = nothing to pick.</summary>
        private bool TryLiveEnd(out LineEnd end)
        {
            end = default;
            if (m_HoverStation >= 0)
            {
                Entity station = m_Census.StationEntityAt(m_HoverStation);
                if (!EntityManager.Exists(station) || !TryStubNode(station, m_Census.StationAt(m_HoverStation).StubTip, out Entity node, quiet: true) ||
                    LineEdgesAt(node) > 0)
                    return false;
                end = new LineEnd { Kind = LiftLineEndKind.Station, Station = station, Node = node, Pos = NodePos(node) };
                return true;
            }
            if (m_HoverLoose >= 0)
            {
                Entity node = m_LooseEnds[m_HoverLoose].Node;
                if (!EntityManager.Exists(node))
                    return false;
                end = new LineEnd { Kind = LiftLineEndKind.LooseEnd, Node = node, Pos = NodePos(node) };
                return true;
            }
            end = new LineEnd { Kind = LiftLineEndKind.Ground, Pos = m_GroundEnd };
            return true;
        }

        /// <summary>The line to the cursor goes, with its preview and its notices. Nothing without one.</summary>
        private void DropLive()
        {
            if (!m_LivePlan)
                return;
            m_LivePlan = false;
            ClearGhost(null);
            m_Edit = null;
            m_Draw = null;
            m_Top = default;
            ClearStanding();
        }

        /// <summary>What the line in hand gives and costs, for the tooltip and the hub's card. The price is an estimate with the stations its
        /// open ends take. False without a plan.</summary>
        internal bool TryFacts(out float riseM, out float ridersPerHour, out long cost)
        {
            riseM = ridersPerHour = -1f;
            cost = -1L;
            LiftTowerPlan plan = m_Edit?.Plan;
            if (plan?.Nodes == null || plan.Nodes.Length < 2 || m_Type == null)
                return false;
            riseM = math.abs(plan.Nodes[plan.Nodes.Length - 1].GroundM - plan.Nodes[0].GroundM);
            ridersPerHour = LiftPitchRules.RatedPerHour(m_Type, -1f, m_Edit.LengthM);
            cost = LiftActRules.Cost(m_Type, m_Edit.LengthM, Comes(StationRole.Base), Comes(StationRole.Top));
            return true;
        }

        /// <summary>The plan in hand is a draft: what stops the build is not said yet.</summary>
        internal bool Drafting => m_LivePlan && m_LiveDraft;

        /// <summary>The game's own preview stands, and with it the game's own price at the cursor.</summary>
        internal bool GamePreview => m_Ghost || m_StationsShown;

        /// <summary>A log line of a plan. The line to the cursor plans several times a second and stays silent.</summary>
        private void PlanLog(string line, bool warn = true)
        {
            if (m_LivePlan)
                return;
            if (warn)
                Mod.Log.Warn(line);
            else
                Mod.Log.Info(line);
        }
    }
}
