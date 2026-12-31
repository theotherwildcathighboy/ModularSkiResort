// SkiCoachSystem.Preview: what a Ski Bus Stop on the cursor would do, new or being moved (rules: SkiBusPreviewRules).
// It is a Stop without an entity that no list holds. Its roads are searched from the street in front of it, one batch at a time: to the hill, and to
// each stop of the routes that are nearest by the straight line. The answer is DecideRoutes' own (MayJoin), so the lines at the cursor
// say what will happen. SkiBusRidePreviewSystem calls it in each frame, paused or not. The path search runs while the game is paused.
// Main thread only. Engine notes: EngineNotes/SkiCoachSystem.md

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Preview = SkiResortMod.Systems.SkiBusPreviewRules;
using Routes = SkiResortMod.Systems.SkiBusRouteRules;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>The place on the cursor. Road: the street in front of it. Moved: the standing stop that is being moved, else Null.</summary>
        internal struct PreviewSpot
        {
            public Entity Sign, Road, Moved;
            public float2 At;
            public bool Station;   // a Ski Bus Station
        }

        private struct Asked
        {
            public Leg Leg;
            public Entity Probe;
        }

        private const int PreviewLines = 40;

        private readonly Stop m_Ghost = new Stop();
        private readonly List<Leg> m_GhostLegs = new List<Leg>(Preview.MostSearches);
        private readonly List<Asked> m_Asked = new List<Asked>(Preview.MostSearches);
        private readonly List<Stop> m_GhostHomes = new List<Stop>(Preview.MostRoutes);
        private readonly List<int> m_Nearest = new List<int>(4);
        private PreviewSpot m_Spot;        // of the last batch
        private float2 m_SpotXz;           // where the stop was seen last
        private float m_SpotRests;         // since then it has not moved
        private int m_SpotRoutes, m_PreviewLines;
        private uint m_AskedFrame;
        private bool m_Spotted;

        /// <summary>The last answer. It stays until the next one is there.</summary>
        internal Preview.Answer PreviewAnswer { get; private set; }

        /// <summary>With Line.Shares: the stop whose buses it would share.</summary>
        internal Entity PreviewHome { get; private set; }

        /// <summary>No stop is on the cursor any more.</summary>
        internal void EndPreview()
        {
            DropAsked();
            m_GhostLegs.Clear();
            m_GhostHomes.Clear();
            m_Spotted = false;
            PreviewAnswer = default;
            PreviewHome = Entity.Null;
        }

        private int DropAsked()
        {
            int dropped = 0;
            foreach (Asked asked in m_Asked)
            {
                Entity probe = asked.Probe;
                dropped += DropProbe(ref probe) ? 1 : 0;
            }
            m_Asked.Clear();
            return dropped;
        }

        /// <summary>Once a frame while a stop is on the cursor at a street. <paramref name="now"/>: real seconds.</summary>
        internal void TendPreview(in PreviewSpot spot, float now)
        {
            if (!m_Armed || m_Disabled || m_BusPrefab == Entity.Null)
                return;
            uint frame = m_SimulationSystem.frameIndex;
            if (math.distance(spot.At, m_SpotXz) > 1f || !m_Spotted && m_Asked.Count == 0)
            {
                m_SpotXz = spot.At;
                m_SpotRests = now;
            }
            if (m_Asked.Count > 0 && ReadAsked(frame))
                Answer();
            int routes = RoutesNow(spot.Sign);
            bool same = m_Spotted && spot.Road == m_Spot.Road && spot.Sign == m_Spot.Sign && spot.Moved == m_Spot.Moved && spot.Station == m_Spot.Station && routes == m_SpotRoutes;
            if (!Preview.SearchDue(m_Asked.Count > 0, same, m_Spotted, math.distance(spot.At, m_Spot.At), now - m_SpotRests))
                return;
            m_Spot = spot;
            m_SpotRoutes = routes;
            m_Spotted = true;
            Ask(frame);
        }

        /// <summary>A number that changes with the routes of this ski area and with the roads between their stops.</summary>
        private int RoutesNow(Entity sign)
        {
            int sum = m_LegRevision + (m_SkiDays.HillsKnown ? 1 : 0);
            foreach (Stop stop in m_Stops.Values)
                if (stop.Sign == sign && stop.Working)
                    sum += 7919 * stop.Entity.Index + 31 * (stop.Home?.Entity.Index ?? 0) + (stop.DirectH > 0.0 ? 1 : 0);
            return sum;
        }

        private void Ask(uint frame)
        {
            m_GhostLegs.Clear();
            m_GhostHomes.Clear();
            if (!m_SkiDays.HillsKnown)
            {
                Say(Preview.Line.Waits, 0.0);
                return;
            }
            var view = new SkiDaySystem.DepotView { Sign = m_Spot.Sign, Xz = m_Spot.At };
            view.HillLodge = m_SkiDays.HillFor(view.Sign, view.Xz, out view.CoachLodge, out view.DistanceM);
            if (view.HillLodge == Entity.Null)
            {
                Say(Preview.Line.None, 0.0);
                return;
            }
            Entity end = EndOf(m_Ghost, view, frame);
            if (end == Entity.Null)
            {
                Say(Preview.Line.NoRoad, 0.0);   // to no lodge
                return;
            }
            m_Ghost.Sign = view.Sign;
            m_Ghost.End = end;
            m_Ghost.EndXz = Place(end).m_Position.xz;
            m_Ghost.DirectH = 0.0;
            PickHomes();
            m_AskedFrame = frame;
            AskRoad(end, m_Ghost.EndXz);
            foreach (Stop home in m_GhostHomes)
                AskRoute(home);
            if (MovedHome(out Stop moved))
                AskRoute(moved);
            if (PreviewAnswer.Line == Preview.Line.None)
                Say(Preview.Line.Measuring, 0.0);
        }

        /// <summary>The stop that is being moved is one that others ride along with.</summary>
        private bool MovedHome(out Stop moved) => m_Stops.TryGetValue(m_Spot.Moved, out moved) && moved.Route != null;

        /// <summary>The routes that it could share. A stop that is being moved keeps the one that it has, or its own buses. A new station has its own
        /// (FindNewStops).</summary>
        private void PickHomes()
        {
            if (m_Stops.TryGetValue(m_Spot.Moved, out Stop moved) && !IsUndecided(m_Spot.Moved))
            {
                if (moved.Home != null)
                    m_GhostHomes.Add(moved.Home);
                return;
            }
            if (m_Spot.Station)
                return;
            var homes = new List<Stop>();
            var growth = new List<double>();
            foreach (Stop home in m_Stops.Values)
            {
                if (home.Entity == m_Spot.Moved || !IsChoice(m_Ghost, home))
                    continue;
                Ways(m_Ghost, home, out int stops, out double was, out double grown, out _);
                homes.Add(home);
                growth.Add(stops < Routes.MostStops ? grown - was : double.NaN);
            }
            Preview.Nearest(growth, m_Nearest);
            foreach (int i in m_Nearest)
                m_GhostHomes.Add(homes[i]);
        }

        private void AskRoute(Stop home)
        {
            if (home.Entity != m_Spot.Moved)
                AskRoad(home.Entity, Place(home.Entity).m_Position.xz);
            if (home.Route == null)
                return;
            for (int i = 1; i < home.Route.Calls.Count; i++)
                if (home.Route.Calls[i].Entity != m_Spot.Moved && Alive(home.Route.Calls[i].Entity))
                    AskRoad(home.Route.Calls[i].Entity, Place(home.Route.Calls[i].Entity).m_Position.xz);
        }

        private void AskRoad(Entity from, float2 fromXz)
        {
            var leg = new Leg { From = from, FromXz = fromXz, ToXz = m_Spot.At };   // To Null: the stop on the cursor
            m_GhostLegs.Add(leg);
            m_Asked.Add(new Asked { Leg = leg, Probe = SearchRoad(from, m_Spot.Road) });
        }

        /// <summary>True: all roads have their answer. One that is lost ends the batch, and the place is searched again.</summary>
        private bool ReadAsked(uint frame)
        {
            foreach (Asked asked in m_Asked)
            {
                Search answer = ReadSearch(asked.Probe, m_AskedFrame, frame, out Game.Pathfind.PathInformation info);
                if (answer == Search.Runs)
                    return false;
                if (answer == Search.Lost)
                {
                    DropAsked();
                    m_Spotted = false;
                    return false;
                }
                asked.Leg.Known = true;
                asked.Leg.Hours = answer == Search.Found ? info.m_Duration / SkiBusRideRules.DriveSecondsPerHour : double.PositiveInfinity;
                asked.Leg.M = info.m_Distance;
            }
            DropAsked();
            return true;
        }

        /// <summary>The same decision as DecideRoutes, with the roads that were just searched.</summary>
        private void Answer()
        {
            m_Ghost.DirectH = math.max(1e-6, m_GhostLegs[0].Hours);
            m_Ghost.DirectM = m_GhostLegs[0].M;
            bool standing = m_Stops.TryGetValue(m_Spot.Moved, out Stop moved) && moved.Home != null && !IsUndecided(m_Spot.Moved), waits = false;
            Stop best = null;
            double least = double.PositiveInfinity, bestWas = 0.0;
            foreach (Stop home in m_GhostHomes)
            {
                if (!Alive(home.Entity) || home.Home != null)
                    continue;
                Ways(m_Ghost, home, out int stops, out double was, out double grown, out bool known);
                waits |= !known && !home.Roads.None;
                Routes.Joining may = Judge(home, standing, stops, was, grown);
                if (known && standing && may != Routes.Joining.Joins)
                {
                    Say(double.IsInfinity(grown) ? Preview.Line.NoRoad : Preview.Line.TooLong, grown * LearnedOf(home));
                    return;
                }
                if (!known || may != Routes.Joining.Joins || !(grown - was < least))
                    continue;
                least = grown - was;
                bestWas = was;
                best = home;
            }
            if (waits)
            {
                Say(Preview.Line.Waits, 0.0);
                return;
            }
            if (best != null)
            {
                Say(Preview.Line.Shares, least * LearnedOf(best), best, RunsOf(best, bestWas + least), RunsOf(best, bestWas));
                return;
            }
            double way = m_Ghost.DirectH;
            if (MovedHome(out Stop home2))
            {
                m_Others.Clear();
                for (int i = 1; i < home2.Route.Calls.Count; i++)
                    m_Others.Add(home2.Route.Calls[i]);
                way = WayOf(m_Ghost, m_Others, out bool known);
                if (!known)
                {
                    Say(Preview.Line.Waits, 0.0);
                    return;
                }
            }
            if (double.IsInfinity(way))
            {
                Say(Preview.Line.NoRoad, 0.0);
                return;
            }
            SkiBusRideRules.RideTimes times = SkiBusRideRules.FromRoad(way * SkiBusRideRules.DriveSecondsPerHour);
            Say(SkiBusRideRules.DayOf(true, SkiDayRules.LiftsOpenHour, SkiDayRules.CloseHour, times, true).Runs ? Preview.Line.Own : Preview.Line.TooLong, way);
        }

        /// <summary>What the rides of this stop's buses have taught: how much longer than by the road search one takes.</summary>
        private static double LearnedOf(Stop home) => home.WayH > 0.0 && home.Times.Known ? home.Times.UpMorning / home.WayH : 1.0;

        /// <summary>The runs to the hill that one bus of this stop can make in a day when its way takes so many hours by the road search.</summary>
        private static int RunsOf(Stop home, double way)
        {
            SkiBusRideRules.RideTimes times = home.WayH > 0.0 ? Routes.Scaled(home.Times, way / home.WayH) : home.Times;
            return SkiBusRideRules.RunsUp(SkiBusRideRules.DayOf(true, SkiDayRules.LiftsOpenHour, ClosesOf(home), times, true), times);
        }

        private void Say(Preview.Line line, double hours, Stop home = null, int runs = 0, int runsBefore = 0)
        {
            PreviewAnswer = new Preview.Answer { Line = line, Minutes = Preview.Minutes(hours), Runs = runs, RunsBefore = runsBefore };
            PreviewHome = home?.Entity ?? Entity.Null;
            if (line > Preview.Line.Measuring && ++m_PreviewLines <= PreviewLines)
                Mod.Log.Info($"SkiBus [preview] at {m_Spot.At.x:F0}, {m_Spot.At.y:F0}: {line}, {hours:F2} h{(home == null ? "" : $" more for the buses of stop {SkiLog.Ent(home.Entity)}, {runs} run(s) a day instead of {runsBefore}")}");
        }
    }
}
