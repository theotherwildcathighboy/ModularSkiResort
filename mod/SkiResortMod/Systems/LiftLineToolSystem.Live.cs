// The line to the cursor. After the first end is picked, the second end follows the mouse with the real plan: towers, rope, length, rise,
// price, riders per hour and what is wrong, before the second click. The plan is the one a click there gives (OpenLine), so nothing
// changes at the click. LiftLivePace says when it is planned again. Where the mouse rests, the game's own preview of the same line stands.
// A mouse over the hub keeps the last plan, so the card there keeps its numbers. A live plan writes no log line.

using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineToolSystem
    {
        private bool m_LivePlan;        // m_Edit is the line to the cursor (PickTop), not a picked line
        private float3 m_LiveCursor;    // the cursor's end, and when it last moved
        private float m_LiveStillAt, m_LivePlannedAt, m_LivePlanS;

        private void UpdateLive()
        {
            if (m_State != ToolState.PickTop)
                return;
            if (!m_HasHit)
                return;
            if (!TryLiveEnd(out LineEnd end))
            {
                DropLive();
                return;
            }
            float now = UnityEngine.Time.unscaledTime;
            float3 at = EndPos(end);
            if (!(math.distance(at.xz, m_LiveCursor.xz) <= 0.05f))
            {
                m_LiveCursor = at;
                m_LiveStillAt = now;
            }
            bool same = m_LivePlan && end.Kind == m_Top.Kind && end.Node == m_Top.Node;
            float moved = same ? math.distance(at.xz, EndPos(m_Top).xz) : float.PositiveInfinity;
            if (LiftLivePace.PlanNow(moved, now - m_LivePlannedAt, m_LivePlanS, now - m_LiveStillAt))
            {
                DropLive();
                m_LivePlannedAt = now;
                if (SecondEndRefusal(end, out _) != null)
                    return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                m_LivePlan = true;
                OpenLine(end);
                m_LivePlanS = (float)sw.Elapsed.TotalSeconds;
                if (m_Edit?.Plan == null)
                    DropLive();
            }
            else if (m_LivePlan && !m_Ghost && LiftLivePace.PreviewNow(moved, now - m_LiveStillAt))
                EmitCourses(true);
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
            end = new LineEnd { Kind = LiftLineEndKind.Ground, Pos = m_Hit };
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
            bool openA = m_Base.Kind == LiftLineEndKind.Ground, openB = m_Top.Kind == LiftLineEndKind.Ground;
            StationRole role = LiftActRules.RoleOfGroundEnd(RoleOf(openA ? m_Top : m_Base), openA ? m_Edit.A.y : m_Edit.B.y, openA ? m_Edit.B.y : m_Edit.A.y, openA);
            bool withBase = openA && openB || (openA || openB) && role == StationRole.Base;
            bool withTop = openA && openB || (openA || openB) && role == StationRole.Top;
            cost = LiftActRules.Cost(m_Type, m_Edit.LengthM, withBase, withTop);
            return true;
        }

        /// <summary>The game's own preview stands, and with it the game's own price at the cursor.</summary>
        internal bool GamePreview => m_Ghost;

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
