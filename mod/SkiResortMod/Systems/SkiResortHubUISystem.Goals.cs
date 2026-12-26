// SkiResortHubUISystem, the season goals' binding.
//   `seasonGoals` (bindings.ts SeasonGoalsArea): per ski area with goals the three of its season as they stand, those of the season before and what
//            they bring now (SeasonGoalSystem.View), also while the game is paused. Panel binding, no Demand: pushed as `resortStars` is.
// One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_GoalsBinding;
        private SeasonGoalSystem m_GoalSystem;
        private bool m_GoalsWasActive;
        private int m_GoalsCheck, m_GoalsResorts, m_GoalsScores;
        private readonly List<Entity> m_GoalSigns = new List<Entity>(8);
        private readonly List<SeasonGoalSystem.GoalView> m_GoalRows = new List<SeasonGoalSystem.GoalView>(3);

        private void PushGoals()
        {
            bool active = m_GoalsBinding.active;
            if (active)
            {
                m_GoalSystem ??= World.GetOrCreateSystemManaged<SeasonGoalSystem>();
                int check = m_GoalSystem.CheckRevision, resorts = m_Stats.ResortsRevision, scores = m_Attractiveness.Generation;
                if (!m_GoalsWasActive || check != m_GoalsCheck || resorts != m_GoalsResorts || scores != m_GoalsScores)
                {
                    m_GoalsCheck = check;
                    m_GoalsResorts = resorts;
                    m_GoalsScores = scores;
                    m_GoalsBinding.Update();
                }
            }
            m_GoalsWasActive = active;
        }

        private void WriteSeasonGoals(IJsonWriter writer)
        {
            m_GoalSystem ??= World.GetOrCreateSystemManaged<SeasonGoalSystem>();
            m_GoalSigns.Clear();
            for (int i = 0; i < m_Stats.ResortCount; i++)
            {
                Entity sign = m_Stats.GetResort(i).Sign;
                if (sign != Entity.Null && m_GoalSystem.View(sign, m_GoalRows, out _, out _))
                    m_GoalSigns.Add(sign);
            }
            writer.ArrayBegin((uint)m_GoalSigns.Count);
            foreach (Entity sign in m_GoalSigns)
            {
                m_GoalSystem.View(sign, m_GoalRows, out SeasonGoals g, out int from);
                writer.TypeBegin("SkiResortMod.SeasonGoalsArea");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, sign);
                writer.PropertyName("season");
                writer.Write(g.Season);
                writer.PropertyName("from");
                writer.Write(from);
                writer.PropertyName("goals");
                writer.ArrayBegin((uint)m_GoalRows.Count);
                foreach (SeasonGoalSystem.GoalView row in m_GoalRows)
                    WriteGoal(writer, row.Goal, row.Now, row.Holds);
                writer.ArrayEnd();
                writer.PropertyName("last");
                bool any = g.LastBuild.Kind != SeasonGoalKind.None;
                writer.ArrayBegin(any ? 3u : 0u);
                if (any)
                {
                    WriteGoal(writer, g.LastBuild, 0L, g.LastBuild.Reached);
                    WriteGoal(writer, g.LastGuests, 0L, g.LastGuests.Reached);
                    WriteGoal(writer, g.LastRun, 0L, g.LastRun.Reached);
                }
                writer.ArrayEnd();
                writer.PropertyName("crowdDue");
                writer.Write(SeasonGoalRules.CrowdDue(g, g.Season));
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        private static void WriteGoal(IJsonWriter writer, in SeasonGoal goal, long now, bool holds)
        {
            writer.TypeBegin("SkiResortMod.SeasonGoalRow");
            writer.PropertyName("kind");
            writer.Write((int)goal.Kind);
            writer.PropertyName("goal");
            writer.Write(goal.Number);
            writer.PropertyName("now");
            writer.Write((int)System.Math.Max(int.MinValue, System.Math.Min(int.MaxValue, now)));
            writer.PropertyName("holds");
            writer.Write(holds);
            writer.PropertyName("reached");
            writer.Write(goal.Reached);
            writer.PropertyName("atEnd");
            writer.Write(SeasonGoalRules.AtTheEnd(goal.Kind));
            writer.TypeEnd();
        }
    }
}
