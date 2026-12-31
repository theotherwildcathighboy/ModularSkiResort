// SkiResortHubUISystem, the resort stars' binding.
//   `resortStars` (bindings.ts ResortStarsArea): per ski area with a score its stars, what the next one needs (ResortStarSystem.View), the newest months with guests
//            and its specialties, also while the game is paused. Panel binding, no Demand: pushed while observed, when a check ran, an area's score or the area set moved.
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
                int check = m_StarSystem.CheckRevision + m_StarSystem.HotelRevision, resorts = m_Stats.ResortsRevision, scores = m_Attractiveness.Generation;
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
            m_StarSigns.Clear();
            for (int i = 0; i < m_Stats.ResortCount; i++)
            {
                Entity sign = m_Stats.GetResort(i).Sign;
                if (sign != Entity.Null && m_StarSystem.View(sign, m_StarNeeds, out _, out _))
                    m_StarSigns.Add(sign);
            }
            writer.ArrayBegin((uint)m_StarSigns.Count);
            foreach (Entity sign in m_StarSigns)
            {
                m_StarSystem.View(sign, m_StarNeeds, out int stars, out bool waits, out StarFacts facts);
                writer.TypeBegin("SkiResortMod.ResortStarsArea");
                writer.PropertyName("sign");
                UnityWriters.Write(writer, sign);
                writer.PropertyName("stars");
                writer.Write(stars);
                writer.PropertyName("waits");
                writer.Write(waits);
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
                writer.PropertyName("months");
                List<StarMonthLook> months = waits ? null : m_StarSystem.MonthsOf(sign);
                writer.ArrayBegin((uint)(months?.Count ?? 0));
                for (int i = 0; months != null && i < months.Count; i++)
                {
                    StarMonthLook m = months[i];
                    writer.TypeBegin("SkiResortMod.StarMonth");
                    writer.PropertyName("month");
                    writer.Write(SkiMoneyRules.MonthOfKey(m.Key) - 1);
                    writer.PropertyName("guests");
                    writer.Write(m.Guests);
                    writer.PropertyName("open");
                    writer.Write(m.OpenPct);
                    writer.PropertyName("full");
                    writer.Write(m.FullPct);
                    writer.PropertyName("fullBy");
                    writer.Write((int)m.FullBy);
                    writer.PropertyName("good");
                    writer.Write(ResortStarRules.GoodMonth(System.Math.Min(ResortStarRules.MaxStars, System.Math.Max(4, stars + 1)), m));
                    writer.TypeEnd();
                }
                writer.ArrayEnd();
                writer.PropertyName("specialties");
                int known = m_StarSystem.SpecialtiesOf(sign), count = 0;
                for (int s = 1; s <= (int)SpecialtyRules.Last; s++)
                    count += SpecialtyRules.Has(known, (Specialty)s) ? 1 : 0;
                writer.ArrayBegin((uint)count);
                for (int s = 1; s <= (int)SpecialtyRules.Last; s++)
                    if (SpecialtyRules.Has(known, (Specialty)s))
                        writer.Write(s);
                writer.ArrayEnd();
                writer.PropertyName("uses");
                count = 0;
                for (StarPart p = StarPart.Lift; p <= ResortStarRules.LastPart; p++)
                    count += ResortStarRules.UseOf(p, m_StarNeeds, facts).Kind != StarNeedKind.None ? 1 : 0;
                writer.ArrayBegin((uint)count);
                for (StarPart p = StarPart.Lift; p <= ResortStarRules.LastPart; p++)
                {
                    StarNeed use = ResortStarRules.UseOf(p, m_StarNeeds, facts);
                    if (use.Kind == StarNeedKind.None)
                        continue;
                    writer.TypeBegin("SkiResortMod.StarUse");
                    writer.PropertyName("part");
                    writer.Write((int)p);
                    writer.PropertyName("need");
                    writer.Write((int)use.Kind);
                    writer.PropertyName("now");
                    writer.Write(use.Now);
                    writer.PropertyName("goal");
                    writer.Write(use.Goal);
                    writer.PropertyName("tooShort");
                    writer.Write(ResortStarRules.TooShort(p, use, facts));
                    writer.TypeEnd();
                }
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
