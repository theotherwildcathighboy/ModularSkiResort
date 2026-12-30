// SkiCoachSystem.Desk: the hub's side of the Ski Bus (ISkiBusDesk): what is known of a stop, and one bus more or less.
// Facts come from the last ski-day pass (m_Views), the stop's day and its coaches. What is not known stays below 0 (SkiBusCard.Unknown).
// The number of buses is saved (SkiSetting.BusCount). The road follows it: a bought bus is made when one is needed (IsDue), a sold one leaves
// when it stands empty (SendSold). Main thread only.

using System;
using Colossal.Entities;
using Game.City;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem : ISkiBusDesk
    {
        private CitySystem m_City;
        private SkiSeasonSystem m_Seasons;

        private void OpenDesk()
        {
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            SkiBusDesk.Current = this;
        }

        private void CloseDesk()
        {
            if (ReferenceEquals(SkiBusDesk.Current, this))
                SkiBusDesk.Current = null;
        }

        /// <summary>One of ours, and it stands.</summary>
        private bool IsStop(Entity stop) =>
            m_Armed && !m_Disabled && m_StopPrefab != Entity.Null && Alive(stop) && EntityManager.TryGetComponent(stop, out PrefabRef its) && (its.m_Prefab == m_StopPrefab || its.m_Prefab == m_StationPrefab);

        /// <inheritdoc/>
        public bool TryCard(Entity stop, out SkiBusCard card)
        {
            card = SkiBusCard.Unknown;
            int at = IsStop(stop) ? m_Views.FindIndex(v => v.Depot == stop) : -1;
            if (at < 0)
                return false;   // no ski-day pass has seen it yet
            SkiDaySystem.DepotView view = m_Views[at];
            m_Stops.TryGetValue(stop, out Stop its);
            card.Known = true;
            if (view.DropOff)
                return true;   // it owns no buses
            card.Buses = OwnedBy(EntityManager, stop);
            card.MaxBuses = MostBuses(stop, card.Buses);
            card.Seats = m_Seats > 0 ? m_Seats : -1;
            card.BuyPrice = OperationsPrices.BusBuy;
            card.SellPrice = OperationsPrices.BusSell;
            card.Why = WhyNot(view, its);
            card.OnBoard = 0;
            foreach (Coach coach in m_Coaches.Values)
                if (coach.Stop == stop && !coach.Removed)
                    card.OnBoard += m_Riders.BusLoad(coach.Vehicle);
            m_SkiDays.BusToday(stop, out card.BroughtToday, out card.LeftToday);
            if (view.HillLodge != Entity.Null)
            {
                float one = SkiBusRules.MonthlyBill(view.DistanceM);
                card.OneBusMonthly = (int)Math.Round(one);
                card.BusesMonthly = SkiBusRules.IsBilled(view.Verdict) ? (int)Math.Round(one * SkiBusStationPlan.Billed(card.Buses, view.Station, view.DropOff)) : 0;
            }
            if (its != null && its.Working && its.Known && its.Times.Known && its.Day.Runs)
            {
                card.NextUpHour = its.Offer.Runs ? its.Offer.Ready : 24.0 + its.Day.FirstLeave;
                card.PowderRun = its.Offer.Runs && its.Offer.Ready < its.Day.FirstLeave;
                card.LastHomeHour = its.Day.LastBus;
            }
            return true;
        }

        /// <summary>The first true reason. None also while something is not known yet.</summary>
        private BusWhyNot WhyNot(in SkiDaySystem.DepotView view, Stop its)
        {
            if (view.Verdict == SkiDayRules.LodgeReject.NoRoad)
                return BusWhyNot.StopNoRoad;
            if (view.Verdict == SkiDayRules.LodgeReject.NoHillLodge)
                return BusWhyNot.NoLodge;
            if (its != null && its.HillEnd.Valid && its.HillEnd.Kind == SkiBusRules.CoachEndKind.None)
                return BusWhyNot.LodgeNoRoad;
            if (its != null && its.NoRoad)
                return BusWhyNot.NoWay;
            if (view.Sign != Entity.Null && !m_Seasons.IsOpen(view.Sign))
                return BusWhyNot.AreaClosed;
            if (view.ScoreKnown && !view.AreaOpen)
                return BusWhyNot.NoOpenTrail;
            return its != null && its.TooFar ? BusWhyNot.TooLong : BusWhyNot.None;
        }

        private int MostBuses(Entity stop, int owned) => SkiBusFleetRules.MostOwned(PlacesFor(stop, m_SimulationSystem.frameIndex), owned);

        /// <inheritdoc/>
        public bool ChangeBuses(Entity stop, bool buy, string source)
        {
            if (!IsStop(stop) || m_Views.Exists(v => v.Depot == stop && v.DropOff))
                return false;
            int owned = OwnedBy(EntityManager, stop), count = owned + (buy ? 1 : -1);
            bool fits = count >= 1 && count <= MostBuses(stop, owned);
            Entity city = m_City.City;
            if (!fits || city == Entity.Null || !EntityManager.TryGetComponent(city, out PlayerMoney money) || buy && money.money < OperationsPrices.BusBuy)
            {
                Mod.Log.Info($"SkiBus [refused] {(buy ? "buy" : "sell")} a bus at stop {SkiLog.Ent(stop)}: it has {owned}{(fits ? $", {OperationsPrices.BusBuy} is not there" : "")} ({source})");
                return false;
            }
            if (buy)
                money.Subtract(OperationsPrices.BusBuy);
            else
                money.Add(OperationsPrices.BusSell);
            EntityManager.SetComponentData(city, money);
            EntityManager.SetSetting(stop, SkiSetting.BusCount, count);
            if (m_Stops.TryGetValue(stop, out Stop its))
                its.Buses = count;
            Mod.Log.Info($"SkiBus [{(buy ? "buy" : "sell")}] stop {SkiLog.Ent(stop)}: {owned} to {count} bus(es), city {(buy ? $"-{OperationsPrices.BusBuy}" : $"+{OperationsPrices.BusSell}")} ({source})");
            return true;
        }
    }
}
