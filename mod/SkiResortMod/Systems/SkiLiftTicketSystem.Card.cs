// SkiLiftTicketSystem, the skier card's ticket row: what each guest came in on today, kept from the booked result at the gate. A citizen
// that arrived alone has its own entry, a tourist party one entry under its household. Memory only: after a load only the saved season
// pass is known. Main thread.

using System.Collections.Generic;
using Game.Citizens;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem
    {
        // citizen, or the household of a party -> what it came in on. Cleared with m_LessonToday (a new day, a load)
        private readonly Dictionary<Entity, (SkierTicket Ticket, bool Lesson)> m_GateToday = new Dictionary<Entity, (SkierTicket, bool)>();

        private void NoteGate(in TicketRequest q, in TicketResult r)
        {
            Entity who = q.Citizen != Entity.Null ? q.Citizen : q.Household;
            if (who == Entity.Null)
                return;
            SkierTicket ticket = SkierCardRules.TicketOf(q.People, r.SightseeingFare > 0 ? 0 : r.Paid, r.PassHolders, r.DestPaid, r.Covered);
            bool lesson = q.Citizen != Entity.Null && r.Lessons > 0;   // whose lesson it is, is not known in a party
            if (m_GateToday.TryGetValue(who, out (SkierTicket Ticket, bool Lesson) had))
            {
                lesson |= had.Lesson;
                if (ticket == SkierTicket.None)
                    ticket = had.Ticket;
            }
            m_GateToday[who] = (ticket, lesson);
        }

        /// <summary>What this citizen came in on today and whether it took a lesson. Without a booked arrival today: the household's season
        /// pass of this season when it is good at the ski area <paramref name="sign"/> (the gate's own rule), else None.</summary>
        internal SkierTicket TicketOf(Entity citizen, Entity sign, out bool lesson)
        {
            lesson = false;
            EntityManager em = EntityManager;
            bool today = m_LessonTodayKey == JobDayKeyNow();   // the first job of a day clears the last one's
            if (today && m_GateToday.TryGetValue(citizen, out (SkierTicket Ticket, bool Lesson) own))
            {
                lesson = own.Lesson;
                if (own.Ticket != SkierTicket.None)
                    return own.Ticket;
            }
            Entity household = em.HasComponent<HouseholdMember>(citizen) ? em.GetComponentData<HouseholdMember>(citizen).m_Household : Entity.Null;   // perf-sync-ok: the hub's card only, one selected citizen
            if (household == Entity.Null || !em.Exists(household))
                return SkierTicket.None;
            if (today && m_GateToday.TryGetValue(household, out (SkierTicket Ticket, bool Lesson) party))
                return party.Ticket;
            if (sign == Entity.Null || !em.HasComponent<SkiSeasonPass>(household))
                return SkierTicket.None;
            SkiSeasonPass pass = em.GetComponentData<SkiSeasonPass>(household);
            if (SkiMoneyRules.PassStandingOf(true, pass.m_SeasonKey, pass.m_Flags, JobSeasonKeyNow()) != SkiMoneyRules.PassStanding.Holder)
                return SkierTicket.None;
            bool hasArea = em.HasComponent<SkiSeasonPassArea>(household);
            SkiSeasonPassArea area = hasArea ? em.GetComponentData<SkiSeasonPassArea>(household) : default;
            SkiPassPlanRules.Resolved plan = AreaPriceOf(sign).R;
            return SkiPassPlanRules.PassValidAt(hasArea, area.m_Flags, hasArea && area.m_Sign == sign, hasArea && !em.Exists(area.m_Sign),
                                                plan.OnDefault != 0, plan.Locked != 0, pass.m_PricePaid, plan.Plan.Early)
                ? SkierTicket.SeasonPass : SkierTicket.None;
        }
    }
}
