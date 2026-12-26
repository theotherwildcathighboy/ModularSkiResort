// SkiResortHubUISystem, the resort stars' binding.
//   `resortStars` (bindings.ts ResortStarsArea): per ski area with a score its stars, what the next one needs (ResortStarSystem.View) and its specialties, also while
//            the game is paused. Panel binding, no Demand: pushed while observed, when a check ran, an area's score or the area set moved.
// One shape per TypeBegin.

using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private RawValueBinding m_StarsBinding;
        private ResortStarSystem m_StarSystem;
        private bool m_StarsWasActive;
        private int m_StarsCheck, m_StarsResorts, m_StarsScores;
        private readonly List<Entity> m_StarSigns = new List<Entity>(8);
        private readonly List<StarNeed> m_StarNeeds = new List<StarNeed>(4);

        private void PushStars()
        {
            bool active = m_StarsBinding.active;
            if (active)
            {
                m_StarSystem ??= World.GetOrCreateSystemManaged<ResortStarSystem>();
                m_GoalSystem ??= World.GetOrCreateSystemManaged<SeasonGoalSystem>();
                int check = m_StarSystem.CheckRevision + m_GoalSystem.CheckRevision, resorts = m_Stats.ResortsRevision, scores = m_Attractiveness.Generation;
                if (!m_StarsWasActive || check != m_StarsCheck || resorts != m_StarsResorts || scores != m_StarsScores)
                {
                    m_StarsCheck = check;
                    m_StarsResorts = resorts;
                    m_StarsScores = scores;
                    m_StarsBinding.Update();
                }
            }
            m_StarsWasActive = active;
        }

        private void WriteResortStars(IJsonWriter writer)
        {
            m_StarSystem ??= World.GetOrCreateSystemManaged<ResortStarSystem>();
            m_GoalSystem ??= World.GetOrCreateSystemManaged<SeasonGoalSystem>();
            m_StarSigns.Clear();
            for (int i = 0; i < m_Stats.ResortCount; i++)
            {
                Entity sign = m_Stats.GetResort(i).Sign;
                if (sign != Entity.Null && m_StarSystem.View(sign, m_StarNeeds, out _))
                    m_StarSigns.Add(sign);
            }
            writer.ArrayBegin((uint)m_StarSigns.Count);
            foreach (Entity sign in m_StarSigns)
            {
                m_StarSystem.View(sign, m_StarNeeds, out int stars);
                writer.TypeBegin("SkiResortMod.ResortStarsArea");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, sign);
                writer.PropertyName("stars");
                writer.Write(stars);
                writer.PropertyName("needs");
                writer.ArrayBegin((uint)m_StarNeeds.Count);
                foreach (StarNeed n in m_StarNeeds)
                {
                    writer.TypeBegin("SkiResortMod.StarNeed");
                    writer.PropertyName("kind");
                    writer.Write((int)n.Kind);
                    writer.PropertyName("now");
                    writer.Write(n.Now);
                    writer.PropertyName("goal");
                    writer.Write(n.Goal);
                    writer.PropertyName("months");
                    writer.Write(n.Months);
                    writer.PropertyName("monthsNeeded");
                    writer.Write(n.MonthsNeeded);
                    writer.PropertyName("done");
                    writer.Write(n.Done);
                    writer.TypeEnd();
                }
                writer.ArrayEnd();
                writer.PropertyName("specialties");
                int known = m_GoalSystem.SpecialtiesOf(sign), count = 0;
                for (int s = 1; s <= (int)Specialty.BigMountain; s++)
                    count += SpecialtyRules.Has(known, (Specialty)s) ? 1 : 0;
                writer.ArrayBegin((uint)count);
                for (int s = 1; s <= (int)Specialty.BigMountain; s++)
                    if (SpecialtyRules.Has(known, (Specialty)s))
                        writer.Write(s);
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
