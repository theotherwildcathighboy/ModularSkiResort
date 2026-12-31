// SkiCoachSystem.Desk: the hub's side of the Ski Bus (ISkiBusDesk): what is known of a stop, and one bus more or less.
// Facts come from the last ski-day pass (m_Views), the stop's day and its coaches. What is not known stays below 0 (SkiBusCard.Unknown).
// Whose buses serve a stop is saved on it (SkiBusRoute). Those that a stop owns stay its own while it shares the buses of another one.
// The number of buses is saved (SkiSetting.BusCount). The road follows it: a bought bus is made when one is needed (IsDue), a sold one leaves
// when it stands empty (SendSold). Main thread only.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.City;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Routes = SkiResortMod.Systems.SkiBusRouteRules;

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
            int owned = OwnedBy(EntityManager, stop);
            bool shares = its != null && its.Home != null;
            if (shares)
                card.KeptBuses = owned;
            else
            {
                card.Buses = owned;
                card.MaxBuses = MostBuses(stop, owned);
            }
            if (its != null)
                CardRoute(its, ref card);
            card.Seats = m_Seats > 0 ? m_Seats : -1;
            card.BuyPrice = OperationsPrices.BusBuy;
            card.SellPrice = OperationsPrices.BusSell;
            card.Why = WhyNot(view, its);
            card.OnBoard = shares ? -1 : 0;   // the home's card counts them
            foreach (Coach coach in m_Coaches.Values)
                if (!shares && coach.Stop == stop && !coach.Removed)
                    card.OnBoard += m_Riders.BusLoad(coach.Vehicle);
            m_SkiDays.BusToday(stop, out card.BroughtToday, out int byCar, out card.LeftToday);
            card.Station = view.Station;
            card.FreeSpaces = m_SkiDays.BusSpaces(stop);
            card.CarsToday = card.FreeSpaces >= 0 ? byCar : -1;
            if (view.HillLodge != Entity.Null)
            {
                float one = SkiBusRules.MonthlyBill(view.DistanceM);
                card.OneBusMonthly = (int)Math.Round(one);
                card.BusesMonthly = SkiBusRules.IsBilled(view.Verdict) && !shares ? (int)Math.Round(one * SkiBusStationPlan.Billed(owned, view.Station, view.DropOff)) : 0;
            }
            if (its != null && NextUp(its, out SkiBusBoard.Next next))
            {
                card.NextUpHour = next.Hour;
                card.FreeSeats = next.Seats;
                card.PowderRun = !shares && its.Offer.Runs && its.Offer.Ready < its.Day.FirstLeave;
                card.LastHomeHour = its.Day.LastBus;
                if (!shares)
                    card.DayTrips = SkiBusRideRules.RunsUp(its.Day, its.Times);
            }
            return true;
        }

        /// <summary>The next bus to the hill from this stop, and its seats that nobody has yet. False: not known, or no bus drives today.</summary>
        private bool NextUp(Stop its, out SkiBusBoard.Next next)
        {
            next = new SkiBusBoard.Next { Hour = -1.0 };
            Stop home = its.Home ?? its;
            if (!its.Working || !its.Known || !home.Times.Known || !its.Day.Runs)
                return false;
            next.Hour = its.Offer.Runs ? its.Offer.Ready : 24.0 + its.Day.FirstLeave + (home.Route == null ? 0.0 : (1.0 - home.Route.Share(home.Route.CallOf(its.Entity)).Up) * home.Times.UpMorning);
            next.Seats = its.Offer.Runs ? its.Offer.Seats : m_Seats;
            return true;
        }

        /// <summary>The board in town: the bus that stands there with its own free seats, else the next bus as on the hub's card.</summary>
        private SkiBusBoard.Next BoardUp(Stop its, double hour)
        {
            SkiBusPlanRules.Offer bus = its.Loads.Runs ? its.Loads : its.Offer;
            if (NextUp(its, out SkiBusBoard.Next next) && bus.Runs)
                next = new SkiBusBoard.Next { Hour = SkiBusBoard.LeavesAt(bus.Ready, bus.Latest, hour, its.Parks && its.Loads.Runs), Seats = bus.Seats };
            return next;
        }

        /// <summary>What the board of every Ski Bus Station shows: in town the next bus to the hill, at a drop-off the first bus home of all stops whose buses end
        /// there. A stop with guests at the hill or on the way comes before one without.</summary>
        internal void Boards(Dictionary<Entity, SkiBusBoard.Next> into)
        {
            into.Clear();
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            foreach (SkiDaySystem.DepotView view in m_Views)
            {
                if (!view.Station || !Alive(view.Depot))
                    continue;
                var next = new SkiBusBoard.Next { Hour = -1.0 };
                if (!view.DropOff)
                {
                    if (m_Stops.TryGetValue(view.Depot, out Stop its))
                        next = BoardUp(its, hour);
                }
                else
                    foreach (Stop stop in m_Stops.Values)
                        if (stop.Home == null && stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station && stop.HillEnd.Station == view.Depot && stop.NextHome.Hour >= 0.0 &&
                            (next.Hour < 0.0 || (stop.NextHome.Guess == next.Guess ? stop.NextHome.Hour < next.Hour : next.Guess)))
                            next = stop.NextHome;
                into[view.Depot] = next;
            }
        }

        /// <summary>Whose buses serve it, its ride to the hill, and what each other choice would add to a ride. While somebody looks, the roads for that are
        /// searched (NeedsLeg).</summary>
        private void CardRoute(Stop its, ref SkiBusCard card)
        {
            its.LegsAsked = math.max(1u, m_SimulationSystem.frameIndex);
            Stop home = its.Home ?? its;
            Route route = home.Route;
            card.Home = its.Home == null ? default : LiftCensusSystem.Ref(its.Home.Entity);
            card.RouteStops = its.Home == null && route != null ? route.Calls.Count - 1 : 0;
            if (home.Times.Known)
                card.RideHours = home.Times.UpMorning * (route == null ? 1.0 : route.Share(route.CallOf(its.Entity)).Up);
            if (!its.Working || its.Route != null)
                return;   // others ride along with it: they choose, it does not
            card.Choices = new List<BusChoice>(2);
            foreach (Stop other in m_Stops.Values)
            {
                if (!IsChoice(its, other))
                    continue;
                Routes.Joining may = MayJoin(its, other, true, out double grows, out bool known);
                bool way = known && !double.IsInfinity(grows) && !double.IsNaN(grows);
                card.Choices.Add(new BusChoice
                {
                    Home = LiftCensusSystem.Ref(other.Entity), AddHours = way ? Math.Max(0.0, grows * LearnedOf(other)) : -1.0,
                    Can = may == Routes.Joining.Full ? BusJoin.Full : !known ? BusJoin.Unknown : may == Routes.Joining.Joins ? BusJoin.Can : BusJoin.NoDay,
                });
            }
            card.Choices.Sort((a, b) => a.Home.Index.CompareTo(b.Home.Index));
        }

        /// <inheritdoc/>
        public bool ChooseRoute(Entity stop, Entity home, string source)
        {
            string why = null;
            Stop to = null;
            if (!IsStop(stop) || IsDropOff(stop) || !m_Stops.TryGetValue(stop, out Stop its))
                why = "it is no stop that works";
            else if (home != Entity.Null && its.Route != null)
                why = "other stops ride along with it";
            else if (home != Entity.Null && (!m_Stops.TryGetValue(home, out to) || !IsChoice(its, to)))
                why = "that stop has no buses of its own in this ski area";
            else if (to != null && MayJoin(its, to, true, out _, out _) is Routes.Joining may && may != Routes.Joining.Joins)
                why = may == Routes.Joining.Full ? "that route is full" : "the ride would leave no time to ski";
            if (why != null)
            {
                Mod.Log.Info($"SkiBus [refused] stop {SkiLog.Ent(stop)} shares the buses of {SkiLog.Ent(home)}: {why} ({source})");
                return false;
            }
            if (LinkOf(stop, out SkiBusRoute link))
                EntityManager.SetComponentData(stop, link.With(home, SkiBusRoute.FlagChosen));   // perf-sync-ok: once per click
            else
                EntityManager.AddComponentData(stop, SkiBusRoute.New(home, SkiBusRoute.FlagChosen));   // SPARE-OK: it has none. perf-sync-ok: once per stop
            Mod.Log.Info($"SkiBus [route] the player: stop {SkiLog.Ent(stop)} {(home == Entity.Null ? "has its own buses" : $"shares the buses of stop {SkiLog.Ent(home)}")} ({source})");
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
            if (!IsStop(stop) || IsDropOff(stop) || RidesAlong(stop))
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
