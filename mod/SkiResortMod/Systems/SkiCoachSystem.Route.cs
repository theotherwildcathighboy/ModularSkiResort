// SkiCoachSystem.Route: one stop's buses for up to four stops (rules: SkiBusRouteRules, saved: SkiBusRoute on each stop).
// The home owns the buses, has the timetable and learns the hours. A stop that rides along owns none while it does. A stop without other
// stops has no Route, and everything about it is as it was before there were routes.
// - ReadRoutes: whose buses serve which stop, in which order. DecideRoutes: which route a new stop joins by itself.
// - TendLegs: the roads between the stops, one search at a time. TendCall, NextPlace: where a bus calls and where it drives next.
// - ReadWay: a bus of a save says nothing of its direction. HeirOf: where the people of a removed stop get off.
// Main thread only. Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Pathfind;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Routes = SkiResortMod.Systems.SkiBusRouteRules;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>A road between two stops that was not searched yet is this much longer than the straight line, at this many meters a second.</summary>
        private const float GuessDetour = 1.3f, GuessMps = 14f;

        /// <summary>The road between two stops is searched again after a day on the clock, and when one of them has moved farther than this.</summary>
        private const double LegHoldHours = 24.0;
        private const float LegMovedM = 30f;

        /// <summary>The hub shows what sharing would cost: the roads for that are searched while somebody looks at the card, and this long after.</summary>
        private const uint LegsAskedFrames = 1024;

        /// <summary>A new stop waits this long for the roads to the others. Then it takes what is known.</summary>
        private const uint DecideFrames = 4096;

        /// <summary>The meters before and after a call over which its real cost is measured.</summary>
        private const float CallMeasureM = 100f;

        private sealed class Route
        {
            public readonly List<Stop> Calls = new List<Stop>(Routes.MostStops);   // [0] = the home, the last one is nearest the hill
            public readonly List<Routes.Both> Rest = new List<Routes.Both>(Routes.MostStops); // hours between each and the hill, by the road search
            public float RoadM;
            public int Revision;   // of the roads it was made with

            public int CallOf(Entity stop) => Calls.FindIndex(s => s.Entity == stop);

            /// <summary>The part of the ride between this call and the hill. The hill = the number of calls. Not one of its stops: all of it.</summary>
            public Routes.Both Share(int call) => call >= Calls.Count ? default : Routes.Share(Rest, call);
        }

        /// <summary>The road between two stops, in the direction of the way home.</summary>
        private sealed class Leg
        {
            public Entity From, To;
            public float2 FromXz, ToXz;
            public bool Known;       // it was searched
            public double Hours;     // infinite: no road
            public float M;
            public uint Frame;
            public readonly List<PathElement> Road = new List<PathElement>();   // for the map
        }

        /// <summary>The people aboard who go home, by the stop where they get off.</summary>
        private readonly Dictionary<Entity, int> m_GetOff = new Dictionary<Entity, int>(Routes.MostStops);
        private readonly List<int> m_GetOffByCall = new List<int>(Routes.MostStops);
        private readonly List<SkiBusRideRules.People> m_ByCall = new List<SkiBusRideRules.People>(Routes.MostStops);
        private readonly List<SkiBusRideRules.Home> m_HomeByCall = new List<SkiBusRideRules.Home>(Routes.MostStops);
        private readonly List<Routes.OnRoad> m_OnRoad = new List<Routes.OnRoad>(SkiBusFleetRules.MaxBuses);   // of the stop that ReadFleet looked at last
        private readonly List<Entity> m_RouteStops = new List<Entity>(4), m_RouteSigns = new List<Entity>(4);
        private readonly List<Routes.Link> m_Links = new List<Routes.Link>(4);
        private readonly List<int> m_LinkHomes = new List<int>(4);
        private readonly List<Stop> m_Others = new List<Stop>(Routes.MostStops);
        private readonly List<int> m_CallOrder = new List<int>(Routes.MostStops);
        private readonly List<Leg> m_Legs = new List<Leg>(8);
        private readonly Dictionary<Entity, Entity> m_Heirs = new Dictionary<Entity, Entity>(2);
        private readonly HashSet<Entity> m_StopsSeen = new HashSet<Entity>();   // since the load, the first look at the save's stops included
        private bool m_StopsRead;     // the save's stops are in m_StopsSeen
        private int m_LegRevision;    // changes with every road that is known new
        private Leg m_LegSearched;
        private Entity m_LegProbe;
        private uint m_LegFrame;
        private int m_CallLines;

        private void ForgetRoutes()
        {
            m_Legs.Clear();
            m_Heirs.Clear();
            m_StopsSeen.Clear();
            m_StopsRead = false;
            m_LegSearched = null;
            m_CallLines = 0;
        }

        // ---------------------------------------------------------------- whose buses

        /// <summary>After ReadStops: whose buses serve each stop now, the order of the calls, and the home's hours for the whole way.</summary>
        private void ReadRoutes(uint frame)
        {
            if (m_Views.Count == 0)
                return;
            m_RouteStops.Clear();
            m_RouteSigns.Clear();
            m_Links.Clear();
            for (int i = 0; i < m_Views.Count; i++)
                if (!m_Views[i].DropOff && Alive(m_Views[i].Depot))
                {
                    m_RouteStops.Add(m_Views[i].Depot);
                    m_RouteSigns.Add(m_Views[i].Sign);
                }
            FindNewStops();
            for (int i = 0; i < m_RouteStops.Count; i++)
            {
                int home = LinkOf(m_RouteStops[i], out SkiBusRoute link) ? m_RouteStops.IndexOf(link.m_Home) : -1;
                home = home == i ? -1 : home;
                // without its road a stop has no ski area for a while: that does not end the route
                Entity sign = home >= 0 && (m_RouteSigns[i] == Entity.Null || m_RouteSigns[home] == Entity.Null) ? m_RouteSigns[home] : m_RouteSigns[i];
                m_Links.Add(new Routes.Link { Home = home, Area = m_RouteSigns.IndexOf(sign) });
            }
            Routes.Resolve(m_Links, m_LinkHomes);
            foreach (Stop stop in m_Stops.Values)
                if (!Alive(stop.Entity) && !m_Heirs.ContainsKey(stop.Entity) && (stop.Home ?? stop).Route != null)
                    m_Heirs[stop.Entity] = HeirOf(stop.Entity);
            for (int h = 0; h < m_RouteStops.Count; h++)
            {
                m_Others.Clear();
                for (int i = 0; i < m_RouteStops.Count; i++)
                    if (i != h && m_LinkHomes[i] == h)
                        m_Others.Add(StopOf(m_RouteStops[i]));
                if (m_LinkHomes[h] != h || m_Others.Count == 0 && !m_Stops.ContainsKey(m_RouteStops[h]))
                    continue;
                SetRoute(StopOf(m_RouteStops[h]), frame);
            }
        }

        private Stop StopOf(Entity entity)
        {
            if (!m_Stops.TryGetValue(entity, out Stop stop))
                m_Stops[entity] = stop = NewStop(entity);
            return stop;
        }

        private bool LinkOf(Entity stop, out SkiBusRoute link) => EntityManager.TryGetComponent(stop, out link);   // perf-sync-ok: no job uses the type

        /// <summary>The home with the stops of m_Others.</summary>
        private void SetRoute(Stop home, uint frame)
        {
            Route was = home.Route;
            bool same = home.Home == null && (was == null ? 0 : was.Calls.Count - 1) == m_Others.Count && (was == null || was.Revision == m_LegRevision);
            for (int i = 0; i < m_Others.Count && same; i++)
                same = m_Others[i].Home == home && was.Calls.Contains(m_Others[i]);
            if (!same)
            {
                bool wasRider = home.Home != null, others = was == null || was.Calls.Count - 1 != m_Others.Count || m_Others.Exists(s => !was.Calls.Contains(s));
                if (was != null)
                    foreach (Stop stop in was.Calls)
                        if (stop.Home == home && !m_Others.Contains(stop))
                            LeaveRoute(stop);
                if (wasRider)
                    LeaveRoute(home);
                home.Route = null;
                RoadRevision++;
                foreach (Stop stop in m_Others)
                {
                    stop.Home = home;
                    stop.Route = null;
                    stop.Buses = 0;
                }
                if (m_Others.Count > 0)
                {
                    home.Route = Ordered(home, m_Others);
                    if (others)
                        Mod.Log.Info($"SkiBus [route] {RouteText(home.Route)}");
                }
            }
            Routes.Both way = home.Route != null ? home.Route.Rest[0] : new Routes.Both(home.DirectH, home.DirectH);
            if (home.Times.Known && home.WayH > 0.0 && way.Up > 0.0 && way.Up != home.WayH && !double.IsInfinity(way.Up))
            {
                var grows = new Routes.Both(way.Up / home.WayH, way.Home / home.WayHomeH);
                home.Times = Routes.Scaled(home.Times, grows);
                home.FirstTimes = Routes.Scaled(home.FirstTimes, grows);
                home.WayH = way.Up;
                home.WayHomeH = way.Home;
            }
            if (home.Route == null)
                return;
            foreach (Stop stop in home.Route.Calls)
            {
                stop.Day = home.Day;
                stop.RanUp = home.RanUp;
                stop.TooFar = home.TooFar;
                stop.Powder = home.Powder;
            }
        }

        /// <summary>The stop has its own buses again. Its hours are its own all the time.</summary>
        private void LeaveRoute(Stop stop)
        {
            stop.Home = null;
            stop.Buses = OwnedBy(EntityManager, stop.Entity);
            Mod.Log.Info($"SkiBus [route] stop {SkiLog.Ent(stop.Entity)} has its own {stop.Buses} bus(es) again");
        }

        private string RouteText(Route route)
        {
            var text = new System.Text.StringBuilder($"the buses of stop {SkiLog.Ent(route.Calls[0].Entity)} call at");
            for (int i = 1; i < route.Calls.Count; i++)
                text.Append(i > 1 ? ", " : " ").Append(SkiLog.Ent(route.Calls[i].Entity)).Append($" ({route.Rest[i].Up:F2} h from the hill)");
            return text.Append($"; {route.Rest[0].Up:F2} h for the whole way up by the road search, {route.Calls[0].DirectH:F2} h without them").ToString();
        }

        /// <summary>The home and these stops in the order with the shortest ride (SkiBusRouteRules.BestOrder).</summary>
        private Route Ordered(Stop home, List<Stop> others)
        {
            double[,] legs = LegsOf(home, others, out float[,] meters, out _);
            if (double.IsInfinity(Routes.BestOrder(legs, m_CallOrder)))
            {
                // no order has a road all the way: the bus calls as far as it gets, those far from the hill first
                m_CallOrder.Clear();
                for (int i = 0; i <= others.Count; i++)
                    m_CallOrder.Add(i);
                m_CallOrder.Sort(1, others.Count, Comparer<int>.Create((a, b) => legs[b, others.Count + 1].CompareTo(legs[a, others.Count + 1])));
                for (int a = 0; a <= others.Count + 1; a++)
                    for (int b = 0; b <= others.Count + 1; b++)
                        legs[a, b] = double.IsInfinity(legs[a, b]) ? GuessHours(meters[a, b]) : legs[a, b];
            }
            var route = new Route { Revision = m_LegRevision };
            for (int i = 0; i < m_CallOrder.Count; i++)
            {
                route.Calls.Add(m_CallOrder[i] == 0 ? home : others[m_CallOrder[i] - 1]);
                route.RoadM += meters[m_CallOrder[i], i + 1 < m_CallOrder.Count ? m_CallOrder[i + 1] : others.Count + 1];
            }
            Routes.Way(legs, m_CallOrder, route.Rest);
            return route;
        }

        // ---------------------------------------------------------------- the roads between the stops

        private static double GuessHours(float meters) => math.max(1f, meters) / GuessMps / SkiBusRideRules.DriveSecondsPerHour;

        /// <summary>The hours and meters from stop to stop: the home is 0, then <paramref name="others"/>, then the hill. <paramref name="known"/>: all of them were
        /// searched, else some are a guess by the straight line.</summary>
        private double[,] LegsOf(Stop home, List<Stop> others, out float[,] meters, out bool known)
        {
            int hill = others.Count + 1;
            var hours = new double[hill + 1, hill + 1];
            meters = new float[hill + 1, hill + 1];
            known = true;
            for (int a = 0; a < hill; a++)
            {
                Stop from = a == 0 ? home : others[a - 1];
                bool direct = from.DirectH > 0.0;
                known &= direct;
                meters[a, hill] = direct ? from.DirectM : SkiDayRules.DistanceXZ(XzOf(from), from.EndXz) * GuessDetour;
                hours[a, hill] = direct ? from.DirectH : GuessHours(meters[a, hill]);
                for (int b = 0; b < a; b++)
                {
                    Stop to = b == 0 ? home : others[b - 1];
                    Leg leg = LegOf(from.Entity, to.Entity);
                    bool searched = leg != null && leg.Known;
                    known &= searched;
                    float m = searched && !double.IsInfinity(leg.Hours) ? leg.M : SkiDayRules.DistanceXZ(XzOf(from), XzOf(to)) * GuessDetour;
                    meters[a, b] = meters[b, a] = m;
                    hours[a, b] = hours[b, a] = searched ? leg.Hours : GuessHours(m);
                }
            }
            return hours;
        }

        private float2 XzOf(Stop stop) => stop == m_Ghost ? m_Spot.At : Place(stop.Entity).m_Position.xz;

        /// <summary>Null = the stop on the cursor (SkiCoachSystem.Preview).</summary>
        private Leg LegOf(Entity a, Entity b) => (a == Entity.Null || b == Entity.Null ? m_GhostLegs : m_Legs).Find(l => l.From == a && l.To == b || l.From == b && l.To == a);

        /// <summary>One search at a time for the roads that a route, a new stop or an open card needs.</summary>
        private void TendLegs(uint frame)
        {
            if (m_LegSearched != null)
            {
                Search answer = Alive(m_LegSearched.From) && Alive(m_LegSearched.To) ? ReadSearch(m_LegProbe, m_LegFrame, frame, out PathInformation info) : ReadSearch(Entity.Null, 0, frame, out info);
                if (answer == Search.Runs)
                    return;
                if (answer == Search.Found)
                    KeepRoad(m_LegProbe, m_LegSearched.Road);
                DropProbe(ref m_LegProbe);
                Leg leg = m_LegSearched;
                m_LegSearched = null;
                if (answer == Search.Lost)
                    return;   // searched again when it is still needed
                double hours = answer == Search.Found ? info.m_Duration / SkiBusRideRules.DriveSecondsPerHour : double.PositiveInfinity;
                if (!leg.Known || double.IsInfinity(hours) != double.IsInfinity(leg.Hours) || math.abs(hours - leg.Hours) > 0.05 * leg.Hours)
                {
                    m_LegRevision++;
                    Mod.Log.Info($"SkiBus [route] road between stops {SkiLog.Ent(leg.From)} and {SkiLog.Ent(leg.To)}: {(answer == Search.Found ? $"{info.m_Distance:F0} m, {hours:F2} h by the pathfinder" : "none")}");
                }
                leg.Known = true;
                leg.Hours = hours;
                leg.M = info.m_Distance;
                leg.Frame = frame;
                return;
            }
            m_Legs.RemoveAll(l => !Alive(l.From) || !Alive(l.To));
            foreach (Stop from in m_Stops.Values)
                foreach (Stop to in m_Stops.Values)
                    if (from.Entity.Index < to.Entity.Index && NeedsLeg(from, to, frame) && StartLeg(from.Entity, to.Entity, frame))
                        return;
        }

        /// <summary>They share a bus, or a new stop or an open card asks what that would cost.</summary>
        private bool NeedsLeg(Stop a, Stop b, uint frame)
        {
            if (!a.Working || !b.Working || a.Sign != b.Sign)
                return false;
            return (a.Home ?? a) == (b.Home ?? b) || IsUndecided(a.Entity) || IsUndecided(b.Entity) || a.LegsAsked != 0 && frame - a.LegsAsked < LegsAskedFrames ||
                   b.LegsAsked != 0 && frame - b.LegsAsked < LegsAskedFrames;
        }

        private bool StartLeg(Entity from, Entity to, uint frame)
        {
            float2 fromXz = Place(from).m_Position.xz, toXz = Place(to).m_Position.xz;
            Leg leg = LegOf(from, to);
            if (leg != null && leg.Known && (frame - leg.Frame) / SkiDayRules.FramesPerHour < LegHoldHours &&
                SkiDayRules.DistanceXZ(fromXz, leg.From == from ? leg.FromXz : leg.ToXz) < LegMovedM && SkiDayRules.DistanceXZ(toXz, leg.From == from ? leg.ToXz : leg.FromXz) < LegMovedM)
                return false;
            if (leg == null)
                m_Legs.Add(leg = new Leg());
            leg.From = from;
            leg.To = to;
            leg.FromXz = fromXz;
            leg.ToXz = toXz;
            m_LegSearched = leg;
            m_LegFrame = frame;
            m_LegProbe = SearchRoad(from, to);
            return true;
        }

        /// <summary>The hours between two ends of the way by the road search: a stop, or the hill. NaN: not known.</summary>
        private double LegHours(Entity a, Entity b)
        {
            bool first = m_Stops.TryGetValue(a, out Stop from) && !IsDropOff(a), second = m_Stops.TryGetValue(b, out Stop to) && !IsDropOff(b);
            if (first && second)
                return LegOf(a, b) is Leg leg && leg.Known && !double.IsInfinity(leg.Hours) ? leg.Hours : double.NaN;
            double direct = first ? from.DirectH : second ? to.DirectH : 0.0;
            return direct > 0.0 ? direct : double.NaN;
        }

        /// <summary>Changes when RoadOf has a new answer.</summary>
        internal int RoadRevision { get; private set; }

        /// <summary>The road that a search found, lane by lane, for the map.</summary>
        private void KeepRoad(Entity probe, List<PathElement> road)
        {
            road.Clear();
            DynamicBuffer<PathElement> found = EntityManager.GetBuffer<PathElement>(probe, isReadOnly: true);   // perf-sync-ok: once per search
            for (int i = 0; i < found.Length; i++)
                road.Add(found[i]);
            RoadRevision++;
        }

        /// <summary>The way of the buses that serve this stop: its lanes from the home to the hill, and the stops, the home first. False: not known.</summary>
        internal bool RoadOf(Entity stop, NativeList<PathElement> road, NativeList<float2> stops)
        {
            road.Clear();
            stops.Clear();
            if (!m_Stops.TryGetValue(stop, out Stop home) || !home.Working || IsDropOff(stop))
                return false;
            home = home.Home ?? home;
            Route route = home.Route;
            int calls = route?.Calls.Count ?? 1;
            for (int i = 0; i < calls; i++)
            {
                Stop at = i == 0 ? home : route.Calls[i];
                if (!Alive(at.Entity))
                    continue;
                stops.Add(Place(at.Entity).m_Position.xz);
                List<PathElement> next = i + 1 == calls ? at.Road : LegOf(at.Entity, route.Calls[i + 1].Entity)?.Road;
                for (int k = 0; next != null && k < next.Count; k++)
                    road.Add(next[k]);
            }
            return road.Length > 0;
        }

        private bool IsDropOff(Entity station) => m_Views.Exists(v => v.Depot == station && v.DropOff);

        // ---------------------------------------------------------------- a new stop

        private bool IsUndecided(Entity stop) => LinkOf(stop, out SkiBusRoute link) && link.IsUndecided;

        private bool IsStation(Entity stop) => m_StationPrefab != Entity.Null && EntityManager.TryGetComponent(stop, out Game.Prefabs.PrefabRef its) && its.m_Prefab == m_StationPrefab;   // perf-sync-ok: once per new stop

        /// <summary>A stop that was not in the save is new: the game picks a route for it once. A stop of an older save keeps its own buses. So does a new
        /// station: its first bus is in its price, and other stops share it. The player can change both.</summary>
        private void FindNewStops()
        {
            EntityCommandBuffer commands = default;
            foreach (Entity stop in m_RouteStops)
            {
                if (!m_StopsSeen.Add(stop) || !m_StopsRead || EntityManager.HasComponent<SkiBusRoute>(stop))
                    continue;
                if (!commands.IsCreated)
                    commands = m_Barrier.CreateCommandBuffer();
                bool station = IsStation(stop);
                commands.AddComponent(stop, SkiBusRoute.New(Entity.Null, station ? 0 : SkiBusRoute.FlagUndecided));   // SPARE-OK: a stop that has none
                if (station)
                    Mod.Log.Info($"SkiBus [route] new station {SkiLog.Ent(stop)}: it has its own bus");
            }
            m_StopsRead = true;
        }

        /// <summary>A new stop joins the route that grows least, by half an hour at most. Without one it has its own buses. The player can change it.</summary>
        private void DecideRoutes(uint frame)
        {
            foreach (Stop stop in m_Stops.Values)
            {
                if (!stop.Working || !(stop.DirectH > 0.0) || !Alive(stop.Entity) || !LinkOf(stop.Entity, out SkiBusRoute link) || !link.IsUndecided)
                    continue;
                if (m_Links.Exists(l => l.Home >= 0 && m_RouteStops[l.Home] == stop.Entity))
                {
                    SetLink(stop, link.With(Entity.Null, 0));   // others ride along with it already
                    continue;
                }
                stop.Undecided = stop.Undecided != 0 ? stop.Undecided : math.max(1u, frame);
                bool wait = false;
                var homes = new List<Stop>();
                var growth = new List<double>();
                foreach (Stop home in m_Stops.Values)
                {
                    if (!IsChoice(stop, home))
                        continue;
                    Routes.Joining may = MayJoin(stop, home, false, out double grows, out bool known);
                    wait |= !known && !home.Roads.None;
                    homes.Add(home);
                    growth.Add(known && may == Routes.Joining.Joins ? grows : double.NaN);
                }
                if (wait && frame - stop.Undecided < DecideFrames)
                    continue;   // a road is still searched
                int best = Routes.Pick(growth);
                SetLink(stop, link.With(best < 0 ? Entity.Null : homes[best].Entity, 0));
                Mod.Log.Info($"SkiBus [route] new stop {SkiLog.Ent(stop.Entity)}: " + (best < 0 ? $"no route is near enough of {homes.Count}, it has its own bus"
                    : $"it rides along with stop {SkiLog.Ent(homes[best].Entity)}, whose way grows by {growth[best]:F2} h"));
            }
        }

        private void SetLink(Stop stop, in SkiBusRoute link) => EntityManager.SetComponentData(stop.Entity, link);   // callers have read it. perf-sync-ok: once per new stop or click, no job uses the type

        /// <summary>Another stop's buses serve this one: it owns none now, and pays for none.</summary>
        internal bool RidesAlong(Entity stop) => m_Stops.TryGetValue(stop, out Stop its) && its.Home != null;

        /// <summary>A stop with its own buses and the same ski area.</summary>
        private bool IsChoice(Stop stop, Stop home) =>
            home != stop && home.Home == null && home.Working && home.Sign == stop.Sign && stop.Sign != Entity.Null && Alive(home.Entity) && !IsUndecided(home.Entity);

        /// <summary>What the way of <paramref name="home"/> would be with this stop. <paramref name="grows"/>: hours by the road search. <paramref name="known"/>: no road
        /// of it is a guess.</summary>
        private Routes.Joining MayJoin(Stop stop, Stop home, bool byPlayer, out double grows, out bool known)
        {
            Ways(stop, home, out int stops, out double was, out double grown, out known);
            grows = grown - was;
            return Judge(home, byPlayer, stops, was, grown);
        }

        /// <summary>The hours of the way of <paramref name="home"/> by the road search, without this stop and with it. <paramref name="stops"/>: those it has
        /// without it.</summary>
        private void Ways(Stop stop, Stop home, out int stops, out double was, out double grown, out bool known)
        {
            m_Others.Clear();
            if (home.Route != null)
                for (int i = 1; i < home.Route.Calls.Count; i++)
                    if (home.Route.Calls[i] != stop && (stop != m_Ghost || home.Route.Calls[i].Entity != m_Spot.Moved))
                        m_Others.Add(home.Route.Calls[i]);
            stops = m_Others.Count + 1;
            was = WayOf(home, m_Others, out known);
            grown = double.PositiveInfinity;
            if (stops < Routes.MostStops)
            {
                m_Others.Add(stop);
                grown = WayOf(home, m_Others, out known);
            }
        }

        private static double ClosesOf(Stop home) => home.Closes > 0.0 ? home.Closes : SkiDayRules.CloseHour;

        private static Routes.Joining Judge(Stop home, bool byPlayer, int stops, double was, double grown)
        {
            double closes = ClosesOf(home);
            SkiBusRideRules.RideTimes times = home.WayH > 0.0 ? Routes.Scaled(home.Times, was / home.WayH) : home.Times;
            return byPlayer ? Routes.MayChoose(stops, was, grown, times, SkiDayRules.LiftsOpenHour, closes) : Routes.MayJoin(stops, was, grown, times, SkiDayRules.LiftsOpenHour, closes);
        }

        private double WayOf(Stop home, List<Stop> others, out bool known)
        {
            double[,] legs = LegsOf(home, others, out _, out known);
            if (double.IsInfinity(Routes.BestOrder(legs, m_CallOrder)))
                return double.PositiveInfinity;
            var rest = new List<Routes.Both>(Routes.MostStops);
            Routes.Way(legs, m_CallOrder, rest);
            return rest[0].Up;
        }

        // ---------------------------------------------------------------- the people

        /// <summary>The people of each stop of this route, into m_ByCall and m_HomeByCall. A stop that does not work has nobody to fetch.</summary>
        private void ReadCalls(Route route)
        {
            m_ByCall.Clear();
            m_HomeByCall.Clear();
            for (int i = 0; i < route.Calls.Count; i++)
            {
                Stop stop = route.Calls[i];
                PeopleAt(stop.Entity, out SkiBusRideRules.People up, out SkiBusRideRules.Home home);
                up.Part = route.Share(i).Up;
                if (!stop.Working)
                    up.Waiting = up.Coming = up.Asking = 0;
                m_ByCall.Add(up);
                m_HomeByCall.Add(home);
            }
        }

        /// <summary>The hours a bus on the way still needs to the stop where it sleeps, or up to the hill, with the calls between.</summary>
        private double RestOf(Stop stop, Coach coach, double ride)
        {
            double to = SkiBusPlanRules.RestHours(coach.RestM, stop.Route?.RoadM ?? stop.RoadM, ride);
            if (stop.Route == null || !coach.Calls)
                return to;
            Routes.Both share = stop.Route.Share(stop.Route.CallOf(coach.Target));
            return coach.Up ? to + share.Up * ride : Routes.RestHome(to, share.Home, ride);
        }

        /// <summary>The meters it still has to the stop where it sleeps.</summary>
        private float RestHomeM(Stop stop, Coach coach) =>
            stop.Route == null || !coach.Calls ? coach.RestM : coach.RestM + (float)(1.0 - stop.Route.Share(stop.Route.CallOf(coach.Target)).Home) * stop.Route.RoadM;

        /// <summary>A bus on the way up as the stops ahead of it see it.</summary>
        private Routes.OnRoad OnRoadOf(Stop stop, Coach coach, int aboard, uint frame)
        {
            Route route = stop.Route;
            int at = !coach.Calls ? route.Calls.Count : route.CallOf(coach.Target);
            at = at < 0 ? math.min(coach.Call, route.Calls.Count) : at;   // a stop that is no longer on the route: the next one is
            double up = stop.Times.Up(LeftAt(coach, frame)), to = coach.AtEnd ? 0.0
                : Routes.ToCall(coach.RestM, route.RoadM, up, coach.RideSince == coach.Since ? 1.0 : route.Share(at - 1).Up, route.Share(at).Up);
            return new Routes.OnRoad
            {
                Next = at, Free = coach.CanDrive ? math.max(0, m_Seats - aboard) : 0, ToNext = to, Ride = up,
                Leaves = coach.AtEnd ? math.max(0.0, Routes.CallStand - StoodHours(coach, frame)) : to + Routes.CallStand,
            };
        }

        // ---------------------------------------------------------------- the calls

        /// <summary>Where a bus drives next: a stop on the way where people get on or off, else the end of the way. <paramref name="from"/>: the call it is at or
        /// has passed. On the way home everybody aboard gets to his stop, also when that one left the route or the bus has passed it.</summary>
        private Entity NextPlace(Stop stop, Coach coach, bool up, int from, uint frame)
        {
            Route route = stop.Route;
            if (up)
            {
                if (route != null)
                {
                    ReadCalls(route);
                    int next = Routes.NextUp(from, m_ByCall, m_Seats - m_Riders.BusLoad(coach.Vehicle));
                    if (next < route.Calls.Count)
                        return route.Calls[next].Entity;
                }
                return HillPlace(stop, coach, frame);
            }
            m_Riders.GetOffAt(coach.Vehicle, true, m_GetOff);
            if (route != null)
            {
                m_GetOffByCall.Clear();
                foreach (Stop call in route.Calls)
                {
                    m_GetOff.TryGetValue(call.Entity, out int people);
                    m_GetOffByCall.Add(people);
                    m_GetOff.Remove(call.Entity);
                }
                int next = Routes.NextDown(route.Calls.Count, m_GetOffByCall);
                if (next > 0)
                    return route.Calls[next].Entity;
            }
            foreach (Entity other in m_GetOff.Keys)
                if (other != stop.Entity && Alive(other))
                    return other;
            return stop.Entity;
        }

        /// <summary>A bus at a stop on its way: it drives on when the people are off, or on.</summary>
        private void TendCall(Coach coach, Stop stop, uint frame, double hour)
        {
            int at = -1, load = m_Riders.BusLoad(coach.Vehicle);
            SkiBusRideRules.People here = default;
            if (stop.Route != null)
            {
                ReadCalls(stop.Route);
                at = stop.Route.CallOf(coach.Target);
                here = at > 0 && coach.Up ? m_ByCall[at] : here;
            }
            m_Riders.GetOffAt(coach.Vehicle, !coach.Up, m_GetOff);
            m_GetOff.TryGetValue(coach.Target, out int off);
            double stood = StoodHours(coach, frame);
            if (!Routes.LeavesCall(coach.Up, stood, here, load, m_Seats, coach.Up ? 0 : off))
                return;
            coach.CallText = $"stood {stood:F2} h, {math.abs(load - coach.CameWith)} people {(coach.Up ? "got on" : "got off")}";
            coach.CallLeftM = coach.Row.DrivenM;
            DriveOn(coach, stop, at >= 0 ? at : math.max(0, coach.Call - 1), frame, hour, null);
        }

        /// <summary>In the direction it has. Up without a hill end it turns around: the people get off at their stops.</summary>
        private void DriveOn(Coach coach, Stop stop, int from, uint frame, double hour, string why)
        {
            bool up = coach.Up && Alive(stop.End);
            Drive(coach, NextPlace(stop, coach, up, from, frame), up, frame, hour, why);
        }

        /// <summary>Its next place is a stop on its way home.</summary>
        internal bool CallsOnWayHome(Entity vehicle) => m_Coaches.TryGetValue(vehicle, out Coach coach) && coach.Calls && coach.WayKnown && !coach.Up;

        /// <summary>It stands at a stop on its way.</summary>
        private void CameToCall(Coach coach, uint frame)
        {
            coach.AtEnd = true;
            coach.New = false;
            coach.Since = frame;
            coach.CameWith = m_Riders.BusLoad(coach.Vehicle);
        }

        /// <summary>What a call costs, for SkiBusRouteRules.CallHours and CallHomeHours: the time from 100 m before the stop to 100 m after it, less what the bus needs for those
        /// meters at the pace it came with. A line for each of the first calls of a session.</summary>
        private void MeasureCall(Coach coach, in CoachRow row, uint frame)
        {
            if (coach.Calls && !coach.AtEnd && coach.CallText == null && row.RestM <= CallMeasureM && coach.NearSince == 0)
            {
                coach.NearSince = math.max(1u, frame);
                coach.NearM = row.DrivenM;
                float cameM = row.DrivenM - coach.LegFromM;
                coach.PaceHm = cameM > CallMeasureM ? (frame - coach.Since) / SkiDayRules.FramesPerHour / cameM : double.NaN;
            }
            if (coach.CallText == null || row.DrivenM - coach.CallLeftM < CallMeasureM && !row.AtEnd)
                return;
            if (coach.NearSince != 0 && ++m_CallLines <= 60)
            {
                float overM = row.DrivenM - coach.NearM;
                double took = (frame - coach.NearSince) / SkiDayRules.FramesPerHour;
                Mod.Log.Info($"SkiBus [call] {Who(coach)}: {NowText()}, on the way {Way(coach)}: {coach.CallText}; the call cost {took - overM * coach.PaceHm:F2} h, planned {(coach.Up ? Routes.CallHours : Routes.CallHomeHours):F2} h " +
                             $"({took:F2} h for {overM:F0} m, before it {overM * coach.PaceHm:F2} h for that many)");
            }
            coach.CallText = null;
            coach.NearSince = 0;
        }

        // ---------------------------------------------------------------- after a load, and when a stop goes

        /// <summary>The direction of a bus that the session sees for the first time, or whose target the job has changed. A stop on the way says nothing of it: then the
        /// people aboard do, and an empty bus goes home. Until they are known it waits.</summary>
        private void ReadWay(Coach coach)
        {
            coach.WayKnown = true;
            coach.Calls = false;
            coach.Up = coach.Target != coach.Stop;
            if (!coach.Up || !IsStop(coach.Target))
                return;
            int at = m_Views.FindIndex(v => v.Depot == coach.Target);
            if (at >= 0 && m_Views[at].DropOff)
                return;
            coach.WayKnown = at >= 0 && !m_Riders.IsAdopting;
            coach.Calls = true;
            m_Riders.BusLoads(m_Loads);
            m_Loads.TryGetValue(coach.Vehicle, out int2 load);
            coach.Up = load.x > 0;
            if (m_Stops.TryGetValue(coach.Stop, out Stop stop) && stop.Route != null)
                coach.Call = math.max(1, stop.Route.CallOf(coach.Target));
        }

        /// <summary>The stop where the people of a removed stop get off now: the next one of their bus on the way home (SkiBusRouteRules.GetOffAt). Null: none, the
        /// home itself is gone.</summary>
        internal Entity HeirOf(Entity gone)
        {
            for (int hops = 0; hops < Routes.MostStops; hops++)
            {
                if (!m_Heirs.TryGetValue(gone, out Entity heir))
                {
                    Route route = m_Stops.TryGetValue(gone, out Stop stop) ? stop.Home?.Route : null;
                    int at = route == null ? -1 : Routes.GetOffAt(route.CallOf(gone));
                    heir = at >= 0 ? route.Calls[at].Entity : Entity.Null;
                }
                if (heir == Entity.Null || Alive(heir))
                    return heir;
                gone = heir;
            }
            return Entity.Null;
        }
    }
}
