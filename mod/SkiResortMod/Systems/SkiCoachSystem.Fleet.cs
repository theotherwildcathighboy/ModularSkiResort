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
        /// <summary>An empty bus that nobody needs leaves the road this far from the camera.</summary>
        private const float UnseenM = 1000f;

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
            m_OnRoad.Clear();
            foreach (Coach coach in m_Coaches.Values)
                if (coach.Stop == stop.Entity && !coach.Removed)
                    m_FleetOf.Add(coach);
            foreach (Coach coach in m_FleetOf)
            {
                bool toStop = coach.Target == coach.Stop, ends = coach.AtEnd && !coach.Calls;
                m_Loads.TryGetValue(coach.Vehicle, out int2 load);
                int before = 0;   // who came first loads first
                foreach (Coach other in m_FleetOf)
                {
                    int later = (int)(coach.Since - other.Since);
                    before += later > 0 || later == 0 && other.Vehicle.Index < coach.Vehicle.Index ? 1 : 0;
                }
                m_FleetOrder.Add(before);
                At where = ends ? toStop ? At.Stop : At.Hill : coach.Up ? At.Up : At.Down;
                if (where == At.Up && stop.Route != null)
                    m_OnRoad.Add(OnRoadOf(stop, coach, load.x + load.y, frame));
                m_Fleet.Add(new SkiBusFleetRules.Bus
                {
                    Where = where, Able = coach.CanDrive, HasPlace = coach.Place >= 0, CanStand = coach.Place >= 0 && EntityManager.HasComponent<Game.Objects.Transform>(coach.Target),
                    Up = load.x, Home = load.y, Stood = ends ? StoodHours(coach, frame) : RideHours(coach, frame),
                    Rest = where != At.Down ? 0.0 : coach.CanDrive ? RestOf(stop, coach, stop.Times.Down(LeftAt(coach, frame))) : double.PositiveInfinity,
                });
            }
            m_StopLoader = LoaderAt(At.Stop, ref stop.LoadsUp, frame);
            m_HillLoader = LoaderAt(At.Hill, ref stop.LoadsHome, frame);
        }

        /// <summary>The hour this ride began.</summary>
        private double LeftAt(Coach coach, uint frame) => SkiDayRules.HourOf(m_Time.normalizedTime) - RideHours(coach, frame);

        private static double RideHours(Coach coach, uint frame) => (frame - coach.RideSince) / SkiDayRules.FramesPerHour;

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

        /// <summary>The people for the buses of this stop: its own, and those of the stops that ride along with it (into m_ByCall too). A stop that rides along has
        /// only the people in buses of its own that finish their ride. After ReadFleet of the same stop.</summary>
        private void PeopleOf(Stop stop, out SkiBusRideRules.People up, out SkiBusRideRules.Home home)
        {
            PeopleAt(stop.Entity, out up, out home);
            if (stop.Home != null)
            {
                up = new SkiBusRideRules.People { Seats = m_Seats };
                home = new SkiBusRideRules.Home { Seats = m_Seats, Ready = home.Ready - home.Waiting, Longest = home.Longest };
            }
            if (stop.Route != null)
            {
                ReadCalls(stop.Route);
                up = SkiBusRouteRules.Combine(m_ByCall, m_OnRoad);
                home = SkiBusRouteRules.Combine(m_HomeByCall);
            }
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            home.Held = stop.Kept.Left(hour, IdOf(m_HillLoader), out home.Due);
            up.Named = stop.Home == null ? stop.KeptUp.For(hour, IdOf(m_StopLoader)) : 0.0;
        }

        /// <summary>The bus that loads at an end, for SkiBusBoard.Kept. 0: none.</summary>
        private int IdOf(int loader) => loader >= 0 ? m_FleetOf[loader].Vehicle.Index : 0;

        private static readonly List<double> s_NobodyComes = new List<double>();   // stays empty

        /// <summary>The people of one stop. One count of all riders per tick, and one more after a bus has left an end (Drive).</summary>
        private void PeopleAt(Entity stop, out SkiBusRideRules.People up, out SkiBusRideRules.Home home)
        {
            if (!m_PeopleRead)
                m_Riders.CountBuses(m_People);
            m_PeopleRead = true;
            m_People.TryGetValue(stop, out SkiRiderSystem.BusCount count);
            up = new SkiBusRideRules.People
            {
                Waiting = count.Waiting, Coming = count.Coming, Aboard = count.Aboard, Seats = m_Seats, Asking = m_SkiDays.BusAsking(stop), Fetch = count.HomeWaiting, Comes = count.Comes ?? s_NobodyComes,
                Up = count.HomeWaiting + count.HomeLoaded + count.Skiing,
            };
            home = new SkiBusRideRules.Home
            {
                Ready = count.HomeWaiting + count.HomeLoaded, Waiting = count.HomeWaiting, Skiing = count.Skiing, Seats = m_Seats, Longest = count.Longest,
                Ends = count.Ends, FirstIn = count.FirstIn, LastIn = count.LastIn,
            };
        }

        /// <summary>The guests on the way from the lodge to the bus at the drop-off.</summary>
        private int HomeComingOf(Stop stop)
        {
            m_People.TryGetValue(stop.Entity, out SkiRiderSystem.BusCount count);
            int people = count.HomeComing;
            for (int i = 1; stop.Route != null && i < stop.Route.Calls.Count; i++)
                people += m_People.TryGetValue(stop.Route.Calls[i].Entity, out count) ? count.HomeComing : 0;
            return people;
        }

        // ---------------------------------------------------------------- the orders

        /// <summary>What each coach does next (SkiBusFleetRules.Decide). A coach on the road drives on.</summary>
        private void GiveOrders(uint frame, double hour)
        {
            if (m_Riders.IsAdopting)
                return;
            foreach (Stop stop in m_Stops.Values)
            {
                ReadFirstDay(stop, frame, hour);
                SendSold(stop, frame);
            }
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
                    if (coach.Calls)
                        DriveOn(coach, stop, math.max(0, coach.Call - 1), frame, hour, "a stop on its way is gone");
                    else
                        Drive(coach, Alive(stop.End) ? HillPlace(stop, coach, frame) : coach.Stop, Alive(stop.End), frame, hour, "its end at the hill is gone");
                    continue;
                }
                if (coach.Crashed)
                {
                    TendAccident(coach, frame);
                    continue;
                }
                if (coach.RoadAgain != 0 && TendRoad(coach, frame))
                    continue;
                if (!coach.WayKnown)
                    continue;
                if (!coach.AtEnd)
                {
                    TendJam(coach, frame);
                    if (coach.Calls && coach.Up && coach.NoRoadSince != 0)
                        DriveOn(coach, stop, coach.Call, frame, hour, "no road leads to a stop on its way, it leaves that one out");
                    else if (coach.New && frame - coach.Since >= NewCoachFrames)
                    {
                        // who got on at the hill is known now
                        coach.New = false;
                        Entity first = NextPlace(stop, coach, false, 0, frame);
                        if (first != coach.Target)
                            Drive(coach, first, false, frame, hour, "people aboard get off on the way");
                    }
                    continue;
                }
                if (coach.Calls)
                {
                    TendCall(coach, stop, frame, hour);
                    continue;
                }
                bool atStop = coach.Target == coach.Stop;
                ReadFleet(stop, frame);
                int its = m_FleetOf.IndexOf(coach);
                if (load > 0 && (atStop ? m_Fleet[its].Home : m_Fleet[its].Up) > 0)
                {
                    // they are getting off. Who sits here for a stop that has left the route is taken there first
                    if (atStop && !m_Riders.GetsOffAt(coach.Vehicle, coach.Stop) && NextPlace(stop, coach, false, 0, frame) is Entity other && other != coach.Stop)
                    {
                        coach.Stops++;
                        Drive(coach, other, false, frame, hour, "people aboard get off at another stop");
                    }
                    continue;
                }
                if (!stop.Working || !stop.Known || !stop.Times.Known)
                {
                    if (!atStop && load > 0 && stop.Idle >= NoStopTicks)
                        Drive(coach, NextPlace(stop, coach, false, 0, frame), false, frame, hour, "its stop does not work any more, it takes its people home");
                    continue;
                }
                PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
                if (!atStop && !HomeBoards(stop, home, hour))
                {
                    int coming = HomeComingOf(stop);
                    home.Stay = home.Waiting - coming;
                    home.Waiting = coming;
                }
                bool place = FreePlace(stop.Entity, coach, frame) >= 0;
                Order order = SkiBusFleetRules.Decide(stop.Day, stop.Times, hour, stop.RanUp, people, home, m_Fleet, its, place, out bool parks);
                if (parks)
                    coach.Since = frame;
                if (order == Order.Remove && load == 0)
                {
                    stop.InLodge = SkiBusFleetRules.InLodge(stop.InLodge + 1, stop.Buses, m_Fleet.Count - 1);
                    Remove(coach, !stop.Day.Open ? "its ski area is closed, it leaves the hill" : coach.Place < 0 ? "no place is free at the hill, it waits in the lodge" : "no more rides now, it leaves the hill");
                }
                if (order != Order.Go)
                    continue;
                stop.RanUp |= atStop && IsByDay(stop, hour);
                Drive(coach, NextPlace(stop, coach, atStop, 0, frame), atStop, frame, hour, null);
            }
        }

        /// <summary>A load by day does not say whether today's first run has left. The people do.</summary>
        private void ReadFirstDay(Stop stop, uint frame, double hour)
        {
            if (!stop.FirstDay || stop.RanUp || stop.Home != null)
                return;
            ReadFleet(stop, frame);
            PeopleOf(stop, out _, out SkiBusRideRules.Home home);
            stop.RanUp = SkiBusFleetRules.HasRunUp(stop.Day, hour, home, m_Fleet);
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

        /// <summary>More people may set out from the lodge for the bus that loads at the drop-off (SkiBusStationPlan.Boards). At the lodge they get on at once.
        /// Before the hour on the board only those who are there by then, when it leaves without all. It leaves nobody at the lodge for whom the other buses have no seat (Home.Stay).</summary>
        private bool HomeBoards(Stop stop, SkiBusRideRules.Home home, double hour)
        {
            if (LoadsAt(stop) == Entity.Null)
                return true;
            if (home.Held > 0.0 && home.Held <= SkiBusPlanRules.WalkHours(LodgeWalkM(stop)))
            {
                home.Held = 0.0;
                home.Due = true;
            }
            int coming = HomeComingOf(stop);
            home.Stay = home.Waiting - coming;
            home = SkiBusFleetRules.LeavesWith(stop.Times, hour, home, m_Fleet, m_HillLoader);
            SkiBusFleetRules.Bus bus = m_Fleet[m_HillLoader];
            return SkiBusStationPlan.Boards(stop.Day, stop.Times, hour, bus.Stood, bus.Home + coming, home);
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
            else if (stop.Home != null)
                SendUnseen(frame);
        }

        /// <summary>The stop rides along with another one now (often a new one, right after its first bus set off): nobody waits for its own bus any more. An
        /// empty one on the road goes as soon as the player is not near. After ReadFleet.</summary>
        private void SendUnseen(uint frame)
        {
            bool watched = m_Camera.TryGetViewer(out _);
            float3 from = watched ? (float3)m_Camera.position : default;
            foreach (Coach coach in m_FleetOf)
                if (!coach.AtEnd && coach.WayKnown && !coach.Crashed && coach.MissingSince == 0 && frame - coach.Since >= NewCoachFrames && m_Riders.BusLoad(coach.Vehicle) == 0 &&
                    (!watched || math.distance(coach.Row.At, from) > UnseenM))
                    Remove(coach, "empty on the road, its stop shares the buses of another one");
        }

        private void Drive(Coach coach, Entity to, bool up, uint frame, double hour, string why)
        {
            if (why != null)
                Mod.Log.Info($"SkiBus [turn] {Who(coach)}: {why}, now to {SkiLog.Ent(to)}");
            EndPlaces from = coach.AtEnd && coach.Place >= 0 ? PlacesOf(coach.Target, frame) : null;
            coach.LeftMarker = from != null && from.Own && coach.Place < from.Count ? MarkerOf(from, coach.Place) : Entity.Null;
            m_Stops.TryGetValue(coach.Stop, out Stop stop);
            int call = stop?.Route?.CallOf(to) ?? -1;
            bool calls = up ? call > 0 : to != coach.Stop, on = coach.Calls && coach.Up == up;   // on: the same ride
            double leg = stop == null ? double.NaN : !calls && !on && stop.Route == null ? up ? stop.WayH : stop.WayHomeH : coach.AtEnd ? LegHours(coach.Target, to) : double.NaN;
            coach.DoneH = (on ? coach.DoneH + (up ? SkiBusRouteRules.CallHours : SkiBusRouteRules.CallHomeHours) : 0.0) + leg;
            coach.Call = call > 0 ? call : coach.Call;
            coach.Up = up;
            coach.Calls = calls;
            coach.WayKnown = true;
            coach.Target = to;
            SetOff(coach, on, frame, hour);
            Give(coach.Vehicle, to);
        }

        /// <summary>A ride to its target begins, or goes <paramref name="on"/> after a call.</summary>
        private void SetOff(Coach coach, bool on, uint frame, double hour)
        {
            coach.Place = FreePlace(coach.Target, coach, frame);
            coach.AtEnd = coach.New = false;
            m_PeopleRead = false;
            coach.Since = frame;
            coach.LoadsSince = 0;
            coach.RideSince = on ? coach.RideSince : frame;
            coach.LeftHour = on ? coach.LeftHour : hour;
            coach.LegFromM = coach.Row.DrivenM;
            coach.NearSince = coach.CallText == null ? 0 : coach.NearSince;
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
                known &= !stop.Working || stop.Known && (stop.Times.Known || stop.Roads.None);
                if (stop.Home == null)
                    TellStop(stop, frame, hour);
            }
            StopsKnown |= known || frame - m_FirstFrame >= StopsKnownFrames;
            m_SkiDays.SetBusOffers(m_Offers, m_Riders.BusGuestsRead, StopsKnown);
        }

        /// <summary>A stop with its own buses, and the stops that ride along with it.</summary>
        private void TellStop(Stop stop, uint frame, double hour)
        {
            bool closed = stop.Idle >= NoStopTicks || stop.Working && stop.Known && !stop.AreaOpen;
            bool planned = stop.Working && stop.Known && stop.Times.Known && !m_Riders.CustodyOff, up = planned && !stop.Roads.None;
            ReadFleet(stop, frame);
            PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
            stop.Offer = stop.Loads = default;
            stop.NextUp = new SkiBusBoard.Next { Hour = -1.0 };
            At at = At.None;
            int next = -1;   // the bus of the next run up
            double calls = -1.0;   // the hour at which that run leaves for the stops on the way
            bool open = false;
            Entity lodge = LodgeOf(stop);
            int free = 0;   // seats, for the whole route
            stop.Booked = 0;
            stop.Room = int.MaxValue;
            stop.ComesNext = Entity.Null;
            if (!up)
                stop.KeptUp = default;
            else
            {
                int coming = people.Waiting + people.Coming;
                for (int i = 1; stop.Route != null && i < m_ByCall.Count; i++)
                    coming += m_ByCall[i].Waiting + m_ByCall[i].Coming;
                int room = SkiBusRideRules.EveningSeats(stop.Times, m_Seats) * stop.Buses - coming - people.Aboard - home.Ready - home.Skiing;
                bool another = SkiBusRideRules.Worth(stop.Day, stop.Times, hour) && FreePlace(stop.Entity, null, frame) >= 0;
                SkiBusFleetRules.Lead lead = SkiBusFleetRules.LeadOf(people, m_Fleet, stop.Buses, m_StopLoader, room, another);
                at = lead.Where;
                next = lead.Bus;
                stop.Offer = OfferBy(stop, lead.Bus, at, lead.Seats, frame, hour);
                stop.Offer.MoreSeats = lead.MoreSeats;
                free = lead.Seats;
                stop.Booked = people.Waiting + people.Coming + people.OnWay;
                stop.Room = room;
                stop.ComesNext = at == At.Down ? m_FleetOf[next].Vehicle : Entity.Null;
                if (stop.Route != null)
                    stop.Offer.Seats = SkiBusRouteRules.SeatsAt(free, m_ByCall, 0);
                // the coach that loads now may be full with those on their way: they still get on, and later people take the next run
                if (m_StopLoader >= 0)
                    stop.Loads = OfferBy(stop, m_StopLoader, At.Stop, SkiBusRouteRules.SeatsHere(people) - m_Fleet[m_StopLoader].Up - people.Waiting - people.Coming, frame, hour);
                stop.NextUp = SkiBusFleetRules.NextUp(stop.Day, stop.Times, hour, stop.RanUp, people, m_Fleet, m_StopLoader, IdOf(m_StopLoader), next, ref stop.Offer, ref stop.Loads, ref stop.KeptUp, room);
                if (m_StopLoader >= 0 && (next != m_StopLoader || stop.Loads.Seats <= 0))
                    stop.Offer = SkiBusPlanRules.Behind(stop.Offer, stop.Day, stop.Times, stop.Loads.Latest);
                people.Named = stop.KeptUp.For(hour, IdOf(m_StopLoader));
                calls = m_StopLoader >= 0 && next != m_StopLoader && stop.Offer.Runs ? stop.Offer.Latest : stop.NextUp.Hour;
                open = stop.Offer.Runs || stop.Loads.Runs || SkiBusFleetRules.WaitsForLast(stop.Day, stop.Times, hour, people, m_Fleet, m_StopLoader);
                int guests = people.Waiting + people.Coming + people.OnWay;
                foreach (SkiBusFleetRules.Bus bus in m_Fleet)
                    guests += bus.Where == At.Stop ? bus.Up : 0;
                m_Offers.Add(new SkiDaySystem.BusStop
                {
                    Stop = stop.Entity, Home = stop.Entity, Sign = stop.Sign, Xz = Place(stop.Entity).m_Position.xz, EndXz = stop.EndXz, Offer = stop.Offer, Closes = stop.Closes, OnM = OnM(stop.Entity, frame),
                    DayRuns = stop.Day.Runs, Guests = guests, BusSeats = m_Seats, CanTake = room,
                });
            }
            ReadTraffic(stop, up, frame, hour);
            stop.NextHome = planned ? SkiBusFleetRules.NextHome(stop.Day, stop.Times, hour, home, m_Fleet, m_HillLoader, people, stop.NextUp.Hour) : new SkiBusBoard.Next { Hour = -1.0 };
            if (stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station)
                stop.NextHome = stop.Kept.Say(stop.NextHome, hour, IdOf(m_HillLoader), home.Ready > 0);
            else
                stop.Kept = default;
            stop.NextHome.Stands = LoadsAt(stop) != Entity.Null;
            Entity homeCoach = HomeCoachOf(stop, planned, home, frame, hour);
            bool loads = m_HillLoader >= 0 && homeCoach == m_FleetOf[m_HillLoader].Vehicle;
            var view = new BusView
            {
                Stop = stop.Entity, Home = stop.Entity, UpSeats = stop.Route == null ? m_Seats : SkiBusFleetRules.SeatsHere(stop.Day, stop.Times, hour, people, m_Fleet, m_StopLoader), UpCoach = m_StopLoader >= 0 ? m_FleetOf[m_StopLoader].Vehicle : Entity.Null, HomeCoach = homeCoach,
                UpBay = BayOf(stop.Entity, m_StopLoader >= 0 ? m_FleetOf[m_StopLoader] : next >= 0 ? m_FleetOf[next] : null, frame),
                HomeStation = loads ? LoadsAt(stop) : Entity.Null, HomeBoards = HomeBoards(stop, home, hour),
                DropOff = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station ? stop.HillEnd.Station : Entity.Null, WalkH = SkiBusPlanRules.WalkHours(LodgeWalkM(stop)),
                Sign = stop.Sign, Lodge = lodge, LodgeXz = lodge == Entity.Null ? default : Place(lodge).m_Position.xz,
                Open = open, Late = up && m_StopLoader < 0 && at == At.Down && !stop.Offer.Sure,
                LodgeHasRoad = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.Station ? stop.HillEnd.HillRoad : stop.HillEnd.Kind != SkiBusRules.CoachEndKind.RoadNearHill,
                Calls = planned && (m_HillLoader >= 0 || m_Fleet.Count == 0) && SkiBusFleetRules.CallsAll(stop.Day, stop.Times, hour, home, m_Fleet, m_HillLoader),
                Drives = lodge != Entity.Null && !(stop.Roads.NoneDown && m_Fleet.Count == 0) && stop.Idle < NoStopTicks,
                Closed = closed, Settled = closed || stop.Working && stop.Known, Closes = stop.Closes, Seats = m_Seats,
            };
            Views.Add(view);
            for (int i = 1; stop.Route != null && i < stop.Route.Calls.Count; i++)
                TellCall(stop, i, view, up, free, calls, frame, hour);
        }

        /// <summary>What the hub says of a traffic jam. After ReadFleet and the stop's offer.</summary>
        private void ReadTraffic(Stop stop, bool planned, uint frame, double hour)
        {
            int stuck = 0;
            bool was = stop.LostDay;
            for (int i = 0; planned && i < m_Fleet.Count; i++)
            {
                SkiBusFleetRules.Bus bus = m_Fleet[i];
                stuck += (bus.Where == At.Up || bus.Where == At.Down) && IsStuck(stop, m_FleetOf[i], bus.Stood, frame) ? 1 : 0;
            }
            stop.LostDay = planned && SkiBusRideRules.LosesDay(stop.Day, hour, stop.RanUp, stop.Offer.Runs || stop.Loads.Runs, stuck > 0, was);
            if (stuck > stop.Stuck || stop.LostDay && !was)
                Mod.Log.Info($"SkiBus [late] stop {SkiLog.Ent(stop.Entity)}: {stuck} of {m_Fleet.Count} bus(es) in a traffic jam{(stop.LostDay ? ", no run up today" : "")}");
            stop.Stuck = stuck;
        }

        /// <summary>A stop that rides along: the run of the home's bus as it comes there, and a bus that is on the way to it now. At the hill its people are
        /// guests of the home's buses. <paramref name="leaves"/>: the hour at which that run leaves the home, below 0 when none is planned.</summary>
        private void TellCall(Stop home, int call, in BusView its, bool planned, int free, double leaves, uint frame, double hour)
        {
            Route route = home.Route;
            Stop stop = route.Calls[call];
            bool closed = its.Closed || stop.Idle >= NoStopTicks || stop.Working && stop.Known && !stop.AreaOpen, comes = false;
            Entity there = Entity.Null;
            int bay = 0;
            foreach (SkiBusRouteRules.OnRoad bus in m_OnRoad)
                comes |= bus.Next <= call && bus.Free > 0;
            foreach (Coach coach in m_FleetOf)
                if (coach.Up && coach.Calls && coach.AtEnd && coach.CanDrive && coach.Target == stop.Entity && m_Riders.BusLoad(coach.Vehicle) < m_Seats)
                {
                    there = coach.Vehicle;
                    bay = BayOf(stop.Entity, coach, frame);
                }
            stop.Offer = stop.Loads = default;
            stop.NextUp = new SkiBusBoard.Next { Hour = -1.0 };
            planned &= stop.Working && stop.Known;
            if (planned)
            {
                SkiBusRouteRules.Both share = route.Share(call);
                SkiBusPlanRules.Offer run = SkiBusRouteRules.OfferAt(home.Offer, hour, share), passing = default;
                run.Seats = SkiBusRouteRules.SeatsAt(free, m_ByCall, call);
                int seats = 0, bus = home.Day.Runs ? SkiBusRouteRules.Passing(m_ByCall, m_OnRoad, call, out seats) : -1;
                if (bus >= 0)
                {
                    double up = home.Times.Up(hour), toCall = m_OnRoad[bus].ToNext + math.max(0.0, route.Share(m_OnRoad[bus].Next).Up - share.Up) * up;
                    if (hour + toCall + share.Up * up <= home.Day.LastArrive)
                        passing = SkiBusRouteRules.OfferOf(home.Offer, hour, share, toCall, seats);
                }
                m_Offers.Add(new SkiDaySystem.BusStop
                {
                    Stop = stop.Entity, Home = home.Entity, Sign = stop.Sign, Xz = Place(stop.Entity).m_Position.xz, EndXz = home.EndXz, Offer = run, Passing = passing, Closes = home.Closes, OnM = OnM(stop.Entity, frame),
                    DayRuns = home.Day.Runs,
                });
                stop.Offer = passing.Runs ? passing : run;
                if (home.Day.Runs)
                    stop.NextUp = SkiBusRouteRules.NextAt(stop.Offer, passing.Runs, leaves, leaves >= 24.0 ? home.Times.UpMorning : home.Offer.Up, share, hour, there.Index, ref stop.KeptUp);
            }
            BusView view = its;
            view.Stop = stop.Entity;
            view.UpCoach = there;
            view.UpBay = bay;
            view.UpSeats = m_Seats;
            view.Open = planned && (its.Open || comes || there != Entity.Null);
            view.Late = its.Late && !comes;
            view.Closed = closed;
            view.Settled = closed || its.Settled && (!stop.Working || stop.Known);
            Views.Add(view);
        }

        /// <summary>The bay of a station where this bus stands, or to which it drives. 0: bay 1, no bay, or not known yet.</summary>
        private int BayOf(Entity station, Coach bus, uint frame)
        {
            if (bus == null || bus.Target != station || bus.Place <= 0)
                return 0;
            EndPlaces places = PlacesOf(station, frame);
            return places != null && places.Bays ? bus.Place : 0;
        }

        /// <summary>At a station, from the street on to its farthest bay (SkiBusStationPlan.OnM).</summary>
        private float OnM(Entity stop, uint frame) => PlacesOf(stop, frame) is EndPlaces places && places.Bays ? SkiBusStationPlan.OnM(places.Count - 1) : 0f;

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
                rest = RestOf(stop, its, stop.Times.Down(since));
                pace = !its.CanDrive ? double.PositiveInfinity
                    : SkiBusPlanRules.PaceHours(RestHomeM(stop, its), its.Row.DrivenM - its.PaceM, (frame - its.PaceAt) / SkiDayRules.FramesPerHour);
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

        /// <summary>This coach is there and nothing keeps it from driving: no accident, no wreck or missing road, and the game has its parts.</summary>
        internal bool CanDrive(Entity vehicle) => m_Coaches.TryGetValue(vehicle, out Coach coach) && !coach.Removed && coach.CanDrive;

        /// <summary>Where a coach with people in it is now, and at which building it stands. <paramref name="atStop"/>: also at a stop on the way. Both false: on the
        /// road, or gone.</summary>
        internal void CoachAt(Entity vehicle, out bool atStop, out bool atHill, out Entity building)
        {
            bool atEnd = m_Coaches.TryGetValue(vehicle, out Coach coach) && coach.AtEnd && coach.WayKnown && !coach.Removed;
            atStop = atEnd && (coach.Calls || !coach.Up);
            atHill = atEnd && !atStop;
            building = atEnd ? coach.Target : Entity.Null;
        }

        /// <summary>The bay of this station in which the coach stands now. False: on the road, at another building, or not in a bay.</summary>
        internal bool StandsInBay(Entity vehicle, Entity station, out int bay)
        {
            bay = -1;
            if (station == Entity.Null || !m_Coaches.TryGetValue(vehicle, out Coach coach) || coach.Removed || !coach.AtEnd || coach.Target != station ||
                !m_Places.TryGetValue(station, out EndPlaces places) || !places.Bays || coach.Place < 0 || coach.Place >= places.Count ||
                !(math.distance(coach.Row.At.xz, places.At[coach.Place].xz) <= OnPlaceM))
                return false;
            bay = coach.Place;
            return true;
        }
    }
}
