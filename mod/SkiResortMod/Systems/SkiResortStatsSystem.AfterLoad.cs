// SkiResortStatsSystem.AfterLoad.cs - what the hub knows of a ski area in a city that was loaded paused. The snow, open trails, open lifts and the
// attraction need the simulation, so they stay unknown (-1) until it ran (HubRules.FactsKnownAfterLoad). What the save itself holds is shown at
// once: the month in progress and the one before it, the money booked in it, the season's dates and the prices.

using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortStatsSystem
    {
        private SkiResortHistorySystem m_HistoryForLoad;

        /// <summary>The ledger's month of this load starts with the first rebuild, not with the first tick: it is seeded from the save.</summary>
        private void SeedMonthAfterLoad()
        {
            m_HistoryForLoad ??= World.GetExistingSystemManaged<SkiResortHistorySystem>();
            m_HistoryForLoad?.SeedBeforeFirstTick();
        }

        /// <summary>The row of an area before the simulation ran: unknown, but for what <paramref name="full"/> has from the save.</summary>
        private ResortLiveStats LiveFromSave(in ResortLiveStats full)
        {
            ResortLiveStats live = NotLinkedLive();
            live.Sign = full.Sign;
            // no ski area's own lift bill (NotLinkedLive has that of the unlinked lifts)
            live.LiftCostMonth = 0;
            live.LiftsBilled = live.LiftsBilledReduced = 0;

            live.OpenSeason = full.OpenSeason;
            live.SeasonOwn = full.SeasonOwn;
            live.SeasonOpen = full.SeasonOpen;
            live.SeasonClose = full.SeasonClose;
            live.SeasonMapOpen = full.SeasonMapOpen;
            live.SeasonMapClose = full.SeasonMapClose;
            live.SeasonMonth = full.SeasonMonth;
            live.SeasonFirstMonth = full.SeasonFirstMonth;
            live.WinterStart = full.WinterStart;
            live.WinterEnd = full.WinterEnd;

            live.ThisMonthSinceLoad = full.ThisMonthSinceLoad;
            live.LastMonthFull = full.LastMonthFull;
            live.GuestsThisMonth = full.GuestsThisMonth;
            live.TouristsThisMonth = full.TouristsThisMonth;
            live.TouristGroupsThisMonth = full.TouristGroupsThisMonth;
            live.ResidentsThisMonth = full.ResidentsThisMonth;
            live.PaidThisMonth = full.PaidThisMonth;
            live.UnpaidThisMonth = full.UnpaidThisMonth;
            live.FreeThisMonth = full.FreeThisMonth;
            live.GuestsLastMonth = full.GuestsLastMonth;
            live.TouristsLastMonth = full.TouristsLastMonth;
            live.TouristGroupsLastMonth = full.TouristGroupsLastMonth;
            live.ResidentsLastMonth = full.ResidentsLastMonth;
            live.PaidLastMonth = full.PaidLastMonth;
            live.TicketsLastMonth = full.TicketsLastMonth;
            live.LessonsThisMonth = full.LessonsThisMonth;
            live.LessonsLastMonth = full.LessonsLastMonth;
            live.PassHoldersThisMonth = full.PassHoldersThisMonth;
            live.PassHoldersLastMonth = full.PassHoldersLastMonth;

            HubMonthMoney money = full.NetTerms;
            SetNetRows(ref live, in money);
            live.BuildingsMonth = full.BuildingsMonth;
            live.WagesMonth = full.WagesMonth;
            live.MonthShare = full.MonthShare;
            live.NetMonth = full.NetMonth;
            live.NetEstimated = full.NetEstimated;
            live.PassIncomePreMonth = full.PassIncomePreMonth;
            live.PassesSoldMonth = full.PassesSoldMonth;
            live.PassesSoldSeason = full.PassesSoldSeason;
            live.PassIncomeSeason = full.PassIncomeSeason;
            live.PassesPreSeason = full.PassesPreSeason;
            live.PassIncomePreSeason = full.PassIncomePreSeason;

            live.AreaTicket = full.AreaTicket;
            live.TicketOwn = full.TicketOwn;
            live.TicketWaits = full.TicketWaits;
            live.AreaLesson = full.AreaLesson;
            live.LessonDefault = full.LessonDefault;
            live.LessonOwn = full.LessonOwn;
            live.PassEarly = full.PassEarly;
            live.PassRisePct = full.PassRisePct;
            live.PassSaleMask = full.PassSaleMask;
            live.PassRiseMask = full.PassRiseMask;
            live.PassNextEarly = full.PassNextEarly;
            live.PassNextRisePct = full.PassNextRisePct;
            live.PassNextSaleMask = full.PassNextSaleMask;
            live.PassNextRiseMask = full.PassNextRiseMask;
            live.PlanOwn = full.PlanOwn;
            live.PlanOwnEarly = full.PlanOwnEarly;
            live.PlanLocked = full.PlanLocked;
            live.PlanOnDefault = full.PlanOnDefault;
            live.PassNow = full.PassNow;
            return live;
        }
    }
}
