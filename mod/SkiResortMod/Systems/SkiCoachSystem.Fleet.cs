// SkiCoachSystem.Fleet: what the one to four buses of a stop do now, one after the other, and what the people are told of them. Each order
// changes what the next bus sees, so two buses never leave for the same people. Pure rules: SkiBusFleetRules, SkiBusRideRules, SkiBusPlanRules.
// Main thread, once per tick, on the list of buses that the last job wrote. Engine notes: EngineNotes/SkiCoachSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;
using At = SkiResortMod.Systems.SkiBusPlanRules.At;
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>Coach.Place before the first look.</summary>
        private const int NoPlaceYet = -2;

        private readonly Dictionary<Entity, int2> m_Loads = new Dictionary<Entity, int2>(4);   // the people aboard: x up, y home. As of this tick's start
        private readonly Dictionary<Entity, SkiRiderSystem.BusCount> m_People = new Dictionary<Entity, SkiRiderSystem.BusCount>(4);   // by stop, this tick's
        private bool m_PeopleRead;
        // the stop that ReadFleet looked at last
        private readonly List<Coach> m_FleetOf = new List<Coach>(SkiBusFleetRules.MaxBuses);
        private readonly List<SkiBusFleetRules.Bus> m_Fleet = new List<SkiBusFleetRules.Bus>(SkiBusFleetRules.MaxBuses);
        private readonly List<int> m_FleetOrder = new List<int>(SkiBusFleetRules.MaxBuses);
        private readonly List<Coach> m_Turns = new List<Coach>(SkiBusFleetRules.MaxBuses);
        private int m_StopLoader, m_HillLoader;   // in m_Fleet, -1 = none

        /// <summary>How many buses this stop owns. A stop of a save from before they could be bought has one.</summary>
        internal static int OwnedBy(EntityManager em, Entity stop) => em.TryGetSetting(stop, SkiSetting.BusCount, out int saved) ? SkiBusFleetRules.Owned(saved) : 1;

        /// <summary>The buses of this stop now, and at each end the one that takes people.</summary>
        private void ReadFleet(Stop stop, uint frame)
        {
            m_FleetOf.Clear();
            m_Fleet.Clear();
            m_FleetOrder.Clear();
            foreach (Coach coach in m_Coaches.Values)
                if (coach.Stop == stop.Entity && !coach.Removed)
                    m_FleetOf.Add(coach);
            foreach (Coach coach in m_FleetOf)
            {
                bool toStop = coach.Target == coach.Stop;
                m_Loads.TryGetValue(coach.Vehicle, out int2 load);
                int before = 0;   // who came first loads first
                foreach (Coach other in m_FleetOf)
                {
                    int later = (int)(coach.Since - other.Since);
                    before += later > 0 || later == 0 && other.Vehicle.Index < coach.Vehicle.Index ? 1 : 0;
                }
                m_FleetOrder.Add(before);
                At where = coach.AtEnd ? toStop ? At.Stop : At.Hill : toStop ? At.Down : At.Up;
                m_Fleet.Add(new SkiBusFleetRules.Bus
                {
                    Where = where, Able = coach.CanDrive, HasPlace = coach.Place >= 0, CanStand = coach.Place >= 0 && EntityManager.HasComponent<Game.Objects.Transform>(coach.Target),
                    Up = load.x, Home = load.y, Stood = StoodHours(coach, frame),
                    Rest = where != At.Down ? 0.0 : coach.CanDrive ? SkiBusPlanRules.RestHours(coach.RestM, stop.RoadM, stop.Times.Down(LeftAt(coach, frame))) : double.PositiveInfinity,
                });
            }
            m_StopLoader = LoaderAt(At.Stop, ref stop.LoadsUp, frame);
            m_HillLoader = LoaderAt(At.Hill, ref stop.LoadsHome, frame);
        }

        /// <summary>The hour it left its last end, or came to this one.</summary>
        private double LeftAt(Coach coach, uint frame) => SkiDayRules.HourOf(m_Time.normalizedTime) - (frame - coach.Since) / SkiDayRules.FramesPerHour;

        private static double StoodHours(Coach coach, uint frame)
        {
            uint since = coach.LoadsSince != 0 && (int)(coach.LoadsSince - coach.Since) > 0 ? coach.LoadsSince : coach.Since;
            return (frame - since) / SkiDayRules.FramesPerHour;
        }

        private int LoaderAt(At end, ref Entity was, uint frame)
        {
            int i = SkiBusFleetRules.Loader(m_Fleet, m_FleetOrder, end);
            Entity now = i < 0 ? Entity.Null : m_FleetOf[i].Vehicle;
            if (now != Entity.Null)
            {
                if (was != Entity.Null && was != now)
                    m_FleetOf[i].LoadsSince = math.max(1u, frame);
                SkiBusFleetRules.Bus bus = m_Fleet[i];
                bus.Loads = true;
                bus.Stood = StoodHours(m_FleetOf[i], frame);
                m_Fleet[i] = bus;
            }
            was = now;
            return i;
        }

        /// <summary>The people of this stop. One count of all riders per tick, and one more after a bus has left an end (Drive).</summary>
        private void PeopleOf(Stop stop, out SkiBusRideRules.People up, out SkiBusRideRules.Home home)
        {
            if (!m_PeopleRead)
                m_Riders.CountBuses(m_People);
            m_PeopleRead = true;
            m_People.TryGetValue(stop.Entity, out SkiRiderSystem.BusCount count);
            up = new SkiBusRideRules.People
            {
                Waiting = count.Waiting, Coming = count.Coming, Aboard = count.Aboard, Seats = m_Seats, Asking = m_SkiDays.BusAsking(stop.Entity), Fetch = count.HomeWaiting,
                Up = count.HomeWaiting + count.HomeLoaded + count.Skiing,
            };
            home = new SkiBusRideRules.Home
            {
                Ready = count.HomeWaiting + count.HomeLoaded, Waiting = count.HomeWaiting, Skiing = count.Skiing, Seats = m_Seats, Longest = count.Longest,
            };
        }

        // ---------------------------------------------------------------- the orders

        /// <summary>What each coach does next (SkiBusFleetRules.Decide). A coach on the road drives on.</summary>
        private void GiveOrders(uint frame, double hour)
        {
            if (m_Riders.IsAdopting)
                return;
            foreach (Stop stop in m_Stops.Values)
                SendSold(stop, frame);
            m_Turns.Clear();
            m_Turns.AddRange(m_Coaches.Values);
            foreach (Coach coach in m_Turns)
            {
                if (coach.Removed || coach.MissingSince != 0)
                    continue;
                m_Stops.TryGetValue(coach.Stop, out Stop stop);
                if (stop == null)
                    continue;   // its building is gone: the job removes it
                int load = m_Riders.BusLoad(coach.Vehicle);
                if (load == 0 && stop.Idle >= NoStopTicks)
                {
                    Remove(coach, "its stop does not work");
                    continue;
                }
                if (!Alive(coach.Target))
                {
                    // its lodge or road end was removed: on to the new one, else back to the stop. In this tick, or the game removes the coach.
                    Drive(coach, Alive(stop.End) ? HillPlace(stop, coach, frame) : coach.Stop, frame, hour, "its end at the hill is gone");
                    continue;
                }
                if (coach.Crashed)
                {
                    TendAccident(coach, frame);
                    continue;
                }
                if (coach.RoadAgain != 0 && TendRoad(coach, frame))
                    continue;
                if (!coach.AtEnd)
                {
                    TendJam(coach, frame);
                    continue;
                }
                bool atStop = coach.Target == coach.Stop;
                ReadFleet(stop, frame);
                int its = m_FleetOf.IndexOf(coach);
                if (load > 0 && (atStop ? m_Fleet[its].Home : m_Fleet[its].Up) > 0)
                    continue;   // they are getting off
                if (!stop.Working || !stop.Known || !stop.Times.Known)
                {
                    if (!atStop && load > 0 && stop.Idle >= NoStopTicks)
                        Drive(coach, coach.Stop, frame, hour, "its stop does not work any more, it takes its people home");
                    continue;
                }
                PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
                if (!atStop && !HomeBoards(stop, home, hour))
                    home.Waiting = m_People.TryGetValue(stop.Entity, out SkiRiderSystem.BusCount count) ? count.HomeComing : 0;
                bool place = FreePlace(stop.Entity, coach, frame) >= 0;
                Order order = SkiBusFleetRules.Decide(stop.Day, stop.Times, hour, stop.RanUp, people, home, m_Fleet, its, place, out bool parks);
                if (parks)
                    coach.Since = frame;
                if (order == Order.Remove && load == 0)
                    Remove(coach, !stop.Day.Open ? "its ski area is closed, it leaves the hill" : coach.Place < 0 ? "no place is free at the hill, it waits in the lodge" : "no more rides now, it leaves the hill");
                if (order != Order.Go)
                    continue;
                stop.RanUp |= atStop && IsByDay(stop, hour);
                Drive(coach, atStop ? HillPlace(stop, coach, frame) : coach.Stop, frame, hour, null);
            }
        }

        /// <summary>Where this bus stops at the hill: at the stop's hill end. With every bay of the drop-off taken, at the curb of the lodge.</summary>
        private Entity HillPlace(Stop stop, Coach coach, uint frame)
        {
            HillEnd end = stop.HillEnd;
            return end.Kind == SkiBusRules.CoachEndKind.Station && end.HillRoad && Alive(end.Hill) && FreePlace(stop.End, coach, frame) < 0 && FreePlace(end.Hill, coach, frame) >= 0
                ? end.Hill : stop.End;
        }

        /// <summary>The drop-off that the bus which loads at the hill stands at. Null: none, or it stands at the lodge.</summary>
        private Entity LoadsAt(Stop stop) =>
            m_HillLoader >= 0 && stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station && m_FleetOf[m_HillLoader].Target == stop.HillEnd.Station ? stop.HillEnd.Station : Entity.Null;

        /// <summary>More people may set out from the lodge for the bus that loads at the drop-off (SkiBusStationPlan.Boards). At the lodge they get on at once.</summary>
        private bool HomeBoards(Stop stop, in SkiBusRideRules.Home home, double hour)
        {
            if (LoadsAt(stop) == Entity.Null)
                return true;
            m_People.TryGetValue(stop.Entity, out SkiRiderSystem.BusCount count);
            SkiBusFleetRules.Bus bus = m_Fleet[m_HillLoader];
            return SkiBusStationPlan.Boards(SkiBusRideRules.GoesHome(stop.Day, stop.Times, hour, home), bus.Stood, home.Skiing, bus.Home + count.HomeComing);
        }

        /// <summary>From the stop's hill end to the lodge where its people ski. Only a drop-off is a walk away.</summary>
        private float LodgeWalkM(Stop stop) => stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station
            ? SkiDayRules.DistanceXZ(Place(stop.HillEnd.Station).m_Position.xz, Place(stop.HillEnd.Hill).m_Position.xz) : 0f;

        /// <summary>More coaches on the road than the stop owns: one was sold, or a save has one too many. It goes when it stands empty.</summary>
        private void SendSold(Stop stop, uint frame)
        {
            if (!Alive(stop.Entity))
                return;
            ReadFleet(stop, frame);
            if (m_Fleet.Count <= stop.Buses)
                return;
            PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
            int i = SkiBusFleetRules.Leaves(m_Fleet, stop.Buses, people.Waiting + people.Coming, home.Waiting + home.Skiing);
            if (i >= 0 && m_FleetOf[i].MissingSince == 0 && m_Riders.BusLoad(m_FleetOf[i].Vehicle) == 0)
                Remove(m_FleetOf[i], $"the stop owns {stop.Buses}");
        }

        private void Drive(Coach coach, Entity to, uint frame, double hour, string why)
        {
            if (why != null)
                Mod.Log.Info($"SkiBus [turn] {Who(coach)}: {why}, now to {SkiLog.Ent(to)}");
            EndPlaces from = coach.AtEnd && coach.Place >= 0 ? PlacesOf(coach.Target, frame) : null;
            coach.LeftMarker = from != null && from.Own && coach.Place < from.Count ? MarkerOf(from, coach.Place) : Entity.Null;
            coach.Target = to;
            SetOff(coach, frame, hour);
            Give(coach.Vehicle, to);
        }

        /// <summary>A ride to its target begins.</summary>
        private void SetOff(Coach coach, uint frame, double hour)
        {
            coach.Place = FreePlace(coach.Target, coach, frame);
            coach.AtEnd = coach.New = false;
            m_PeopleRead = false;
            coach.Since = frame;
            coach.LoadsSince = 0;
            coach.LeftHour = hour;
            ForgetRoad(coach);
            coach.RestM = float.NaN;   // the last road's 0 m would call it near the stop until the game has found the new road
        }

        private static bool IsByDay(Stop stop, double hour) => stop.Day.Runs && hour >= stop.Day.Start && hour < stop.Day.LastBus;

        private void Remove(Coach coach, string why)
        {
            if (!coach.Removed)
                Mod.Log.Info($"SkiBus [removed] stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}: {why}");
            coach.Removed = true;
            ForgetRoad(coach);
            Give(coach.Vehicle, Entity.Null);
        }

        private void Give(Entity vehicle, Entity to) => m_JobOrders[vehicle] = to;

        /// <summary>The stop owns more than are on the road, and one is needed now.</summary>
        private bool IsDue(Stop stop, uint frame, double hour)
        {
            if (!stop.Known || stop.Spawned)
                return false;
            ReadFleet(stop, frame);
            if (m_Fleet.Count >= stop.Buses)
                return false;
            PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
            return SkiBusFleetRules.Due(stop.Day, stop.Times, hour, stop.RanUp, people, home, m_Fleet, FreePlace(stop.Entity, null, frame) >= 0);
        }

        // ---------------------------------------------------------------- what the people are told

        /// <summary>After the orders: each stop's next run for the planning, and where its coaches are for the people who wait or ride. A stop that does
        /// not work any more is told too, while people of it are on the way.</summary>
        private void TellPeople(uint frame, double hour)
        {
            Views.Clear();
            m_Offers.Clear();
            bool known = m_Views.Count > 0;
            foreach (Stop stop in m_Stops.Values)
            {
                if (!Alive(stop.Entity))
                    continue;
                known &= !stop.Working || stop.Known && (stop.Times.Known || stop.NoRoad);
                bool closed = stop.Idle >= NoStopTicks || stop.Working && stop.Known && !stop.AreaOpen;
                bool planned = stop.Working && stop.Known && stop.Times.Known && !m_Riders.CustodyOff;
                ReadFleet(stop, frame);
                PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
                stop.Offer = default;
                At at = At.None;
                bool open = false;
                Entity lodge = LodgeOf(stop);
                if (planned)
                {
                    int room = SkiBusRideRules.EveningSeats(stop.Times, m_Seats) * stop.Buses - people.Waiting - people.Coming - people.Aboard - home.Ready - home.Skiing;
                    bool another = SkiBusRideRules.Worth(stop.Day, stop.Times, hour) && FreePlace(stop.Entity, null, frame) >= 0;
                    SkiBusFleetRules.Lead lead = SkiBusFleetRules.LeadOf(people, m_Fleet, stop.Buses, m_StopLoader, room, another);
                    at = lead.Where;
                    stop.Offer = OfferBy(stop, lead.Bus, at, lead.Seats, frame, hour);
                    stop.Offer.MoreSeats = lead.MoreSeats;
                    // the coach that loads now may be full with those on their way: they still get on, and later people take the next run
                    open = stop.Offer.Runs || m_StopLoader >= 0 && OfferBy(stop, m_StopLoader, At.Stop, 0, frame, hour).Runs;
                    m_Offers.Add(new SkiDaySystem.BusStop
                    {
                        Stop = stop.Entity, Sign = stop.Sign, Xz = Place(stop.Entity).m_Position.xz, EndXz = stop.EndXz, Offer = stop.Offer, Closes = stop.Closes,
                    });
                }
                Entity homeCoach = HomeCoachOf(stop, planned, home, frame, hour);
                bool loads = m_HillLoader >= 0 && homeCoach == m_FleetOf[m_HillLoader].Vehicle;
                Views.Add(new BusView
                {
                    Stop = stop.Entity, UpCoach = m_StopLoader >= 0 ? m_FleetOf[m_StopLoader].Vehicle : Entity.Null, HomeCoach = homeCoach,
                    HomeStation = loads ? LoadsAt(stop) : Entity.Null, HomeBoards = HomeBoards(stop, home, hour),
                    DropOff = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station ? stop.HillEnd.Station : Entity.Null, WalkH = SkiBusPlanRules.WalkHours(LodgeWalkM(stop)),
                    Sign = stop.Sign, Lodge = lodge, LodgeXz = lodge == Entity.Null ? default : Place(lodge).m_Position.xz,
                    Open = open, Late = planned && m_StopLoader < 0 && at == At.Down && !stop.Offer.Sure,
                    LodgeHasRoad = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station ? stop.HillEnd.HillRoad : stop.HillEnd.Kind != SkiBusRules.CoachEndKind.RoadNearHill,
                    Calls = planned && (m_HillLoader >= 0 || m_Fleet.Count == 0) && SkiBusFleetRules.CallsAll(stop.Day, stop.Times, hour, home, m_Fleet, m_HillLoader),
                    Drives = lodge != Entity.Null && !(stop.NoRoad && m_Fleet.Count == 0) && stop.Idle < NoStopTicks,
                    Closed = closed, Settled = closed || stop.Working && stop.Known, Closes = stop.Closes, Seats = m_Seats,
                });
            }
            StopsKnown |= known || frame - m_FirstFrame >= StopsKnownFrames;
            m_SkiDays.SetBusOffers(m_Offers, m_Riders.BusGuestsRead, StopsKnown);
        }

        private Entity LodgeOf(Stop stop)
        {
            Entity lodge = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.OtherLodge ? stop.HillEnd.Fallback : stop.HillEnd.Hill;
            return Alive(lodge) ? lodge : Entity.Null;
        }

        /// <summary>The run up by this bus of the fleet. <paramref name="bus"/> -1: by one that is not on the road yet.</summary>
        private SkiBusPlanRules.Offer OfferBy(Stop stop, int bus, At at, int seats, uint frame, double hour)
        {
            double since = bus < 0 ? hour : hour - m_Fleet[bus].Stood, rest = 0.0, pace = 0.0;
            if (at == At.Down)
            {
                Coach its = m_FleetOf[bus];
                rest = SkiBusPlanRules.RestHours(its.RestM, stop.RoadM, stop.Times.Down(since));
                pace = !its.CanDrive ? double.PositiveInfinity
                    : SkiBusPlanRules.PaceHours(its.RestM, its.Row.DrivenM - its.PaceM, (frame - its.PaceAt) / SkiDayRules.FramesPerHour);
            }
            SkiBusPlanRules.Offer offer = default;
            if (at == At.Stop && SkiBusFleetRules.IsEarly(stop.Day, stop.RanUp, m_Fleet, bus))
                offer = SkiBusPlanRules.OfferOf(SkiBusRideRules.Early(stop.Day), stop.Times, hour, at, since, rest, pace, seats);
            if (!offer.Runs)
                offer = SkiBusPlanRules.OfferOf(stop.Day, stop.Times, hour, at, since, rest, pace, seats);
            offer.Walk = SkiBusPlanRules.WalkHours(LodgeWalkM(stop));
            return offer;
        }

        /// <summary>The coach that takes people home now: the one that loads at the hill, or a new one that drives off at once.</summary>
        private Entity HomeCoachOf(Stop stop, bool planned, in SkiBusRideRules.Home home, uint frame, double hour)
        {
            if (planned && m_HillLoader >= 0 && m_Fleet[m_HillLoader].Up == 0 &&
                (m_Fleet[m_HillLoader].CanStand || SkiBusRideRules.GoesHome(stop.Day, stop.Times, hour, home)))
                return m_FleetOf[m_HillLoader].Vehicle;
            for (int i = 0; i < m_FleetOf.Count; i++)
                if (m_FleetOf[i].New && frame - m_FleetOf[i].Since < NewCoachFrames && m_Fleet[i].Home < m_Seats)
                    return m_FleetOf[i].Vehicle;
            return Entity.Null;
        }

        /// <summary>Where a coach with people in it is now, and at which building it stands. Both false: on the road, or gone.</summary>
        internal void CoachAt(Entity vehicle, out bool atStop, out bool atHill, out Entity building)
        {
            bool atEnd = m_Coaches.TryGetValue(vehicle, out Coach coach) && coach.AtEnd && !coach.Removed;
            atStop = atEnd && coach.Target == coach.Stop;
            atHill = atEnd && !atStop;
            building = atEnd ? coach.Target : Entity.Null;
        }
    }
}
