// SkiRiderSystem.Bus: the Ski Bus's guests on the way up (planned by SkiDaySystem.Bus.cs, driven by SkiCoachSystem). Way home: BusHome.cs.
//   waits    at the stop's door he comes into custody, before the game lets him into the building: hidden, on a holding anchor at the stop
//   rides    hidden, on a holding anchor whose host is the coach and that moves with it
//   gets off at the hill: his Leisure, his Target and his claim now aim at the lodge, and he walks to its door like any guest, from the drop-off too
// They have a table of their own (m_BusRiders): no lift line, no ski day and no hold window sees them.
// Nothing new is saved: the anchor's m_Host tells a load who waits and who rides. Main thread. Notes: EngineNotes/SkiRiderSystem.md.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using BusView = SkiResortMod.Systems.SkiCoachSystem.BusView;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>People who get off in one step (every ProximityEvery frames).</summary>
        private const int BusOffPerStep = 4;

        /// <summary>A stop without a run for this long sends its waiting people home. After a load the first ski-day pass must come first.</summary>
        private const uint BusOverFrames = 2048;

        /// <summary>A walker whose trip has not begun, or who is inside something, is looked at again after this.</summary>
        private const uint BusLookFrames = 256;

        /// <summary>A guest on foot who gets a place at a door: at the stop's on the way up, at the lodge's on the way home.</summary>
        private sealed class BusWalker
        {
            public Entity Citizen, Stop, Creature;
            public Entity Door;    // the building he is taken at
            public bool Home;
            public uint OffAt;     // Home: the frame he got off at the hill, 0 = before the load
            public uint CalledAt;  // Home: his day was ended for the coach, 0 = it was not
            public uint Until;     // Home: his ski day ends by this frame
            public float2 Mark;
            public uint MarkAt, SeenAt, LookAt;   // SeenAt 0: not near the door yet
            public uint InsideSince;              // Home: he is in another building next to the lodge since, 0 = he is not
            public string Way, Errand;            // Home, for the log: how he left without the coach, and what the game had planned for him
            public Entity Where;                  // with Way: the building he is in then
            public bool BayAsked;                 // the search for a way to the bay of his bus was made (BusBay.cs)
            public uint BayLookAt;
            public float RestM;                   // up, on foot: straight to the stop at the last look
            public float OnM;                     // and how much more his way to the platform of his bus is (SkiBusStationPlan.OnM)
            public uint RestAt;                   // that look, 0: he is in a car, in a building or not out of the door yet

            /// <summary>Up: the hours until he is at the stop. Infinite: nobody can tell.</summary>
            public double ComesIn(uint now) => RestAt == 0 ? double.PositiveInfinity : SkiBusPlanRules.ComesIn(RestM, (now - RestAt) / SkiDayRules.FramesPerHour, OnM);
        }

        /// <summary>A stop's people, for its coach.</summary>
        internal struct BusCount
        {
            public int Waiting, Coming, Aboard;                         // up: at the stop, on the way there, in the coach
            public List<double> Comes;                                  // of Coming: the hours until each is there, until the next count. Null: nobody comes
            public int Skiing, HomeWaiting, HomeLoaded, HomeRiding;     // home: still busy at the hill, at the lodge, in the coach there, on the road
            public int HomeComing;                                      // of HomeWaiting: on the way to the coach at the drop-off
            public double Longest;                                      // hours the first of HomeWaiting and HomeLoaded has been ready
            public List<double> Ends;                                   // of Skiing: the hours until each day ends as planned, until the next count. Null: nobody skis
            public double FirstIn, LastIn;                              // hours until the first and the last of Skiing can end their day as planned (SkiBusRideRules.Home)
        }

        private readonly Dictionary<Entity, Rider> m_BusRiders = new Dictionary<Entity, Rider>();
        private readonly HashSet<Entity> m_BusAboard = new HashSet<Entity>();   // the citizens of m_BusRiders
        private readonly List<BusWalker> m_BusWalkers = new List<BusWalker>();
        private readonly Dictionary<Entity, List<double>> m_BusComes = new Dictionary<Entity, List<double>>();   // stop -> BusCount.Comes
        private readonly Dictionary<Entity, List<double>> m_BusEnds = new Dictionary<Entity, List<double>>();    // stop -> BusCount.Ends
        private readonly Dictionary<Entity, Entity> m_BusGoing = new Dictionary<Entity, Entity>();   // citizen -> its stop
        private readonly Dictionary<Entity, float2[]> m_StopDoors = new Dictionary<Entity, float2[]>();
        private readonly Dictionary<Entity, double> m_BusWaited = new Dictionary<Entity, double>();   // coach -> the longest wait of its people, hours
        private readonly Dictionary<Entity, uint> m_BusOver = new Dictionary<Entity, uint>();         // stop -> no run up since
        private readonly List<Rider> m_BusScratch = new List<Rider>();
        private readonly List<Entity> m_BusHostsUp = new List<Entity>();   // this frame's (IsUp)
        private int m_BusGuestsRevision = -1;
        private EntityQuery m_BusLinks;   // SkiBusRoute
        private SkiCoachSystem m_Coaches;

        /// <summary>A load: who sits in which coach is not read yet.</summary>
        internal bool IsAdopting => m_InGame && !m_Disabled && m_AdoptPending;

        /// <summary>Custody is off after an error: nobody is taken in at a stop.</summary>
        internal bool CustodyOff => m_Disabled;

        /// <summary>The SkiDaySystem.BusGuestsRevision that CountBuses knows.</summary>
        internal int BusGuestsRead => m_BusGuestsRevision;

        /// <summary>The table a rider is in.</summary>
        private Dictionary<Entity, Rider> TableOf(Rider r) => r.State == CustodyState.Bus ? m_BusRiders : m_Riders;

        private bool TryRider(Entity body, out Rider r) => m_Riders.TryGetValue(body, out r) || m_BusRiders.TryGetValue(body, out r);

        private void ForgetBus()
        {
            SayBusWalks(0u, all: true);
            m_BusRiders.Clear();
            m_BusAboard.Clear();
            m_BusWalkers.Clear();
            m_BusComes.Clear();
            m_BusEnds.Clear();
            m_BusGoing.Clear();
            m_StopDoors.Clear();
            m_BusWaited.Clear();
            m_BusOver.Clear();
            ForgetBusHome();
            ForgetBays();
            m_BusGuestsRevision = -1;
        }

        /// <summary>The people of every stop, by stop. A stop without any is not in it.</summary>
        internal void CountBuses(Dictionary<Entity, BusCount> into)
        {
            into.Clear();
            uint now = m_Simulation.frameIndex;
            foreach (Rider r in m_BusRiders.Values)
            {
                into.TryGetValue(r.Host, out BusCount count);
                if (!r.Home)
                {
                    if (r.Riding)
                        count.Aboard++;
                    else
                        count.Waiting++;
                    into[r.Host] = count;
                    continue;
                }
                bool atHill = !r.Riding;
                if (r.Riding)
                    CoachOf(r, out _, out atHill, out _);
                if (!r.Riding)
                {
                    count.HomeWaiting++;
                    count.HomeComing += r.WalksTo != Entity.Null ? 1 : 0;
                }
                else if (atHill)
                    count.HomeLoaded++;
                else
                    count.HomeRiding++;
                if (atHill)
                    count.Longest = math.max(count.Longest, (now - r.ReadyAt) / SkiDayRules.FramesPerHour);
                into[r.Host] = count;
            }
            foreach (List<double> comes in m_BusComes.Values)
                comes.Clear();
            foreach (List<double> ends in m_BusEnds.Values)
                ends.Clear();
            foreach (BusWalker w in m_BusWalkers)
            {
                into.TryGetValue(w.Stop, out BusCount count);
                count.Coming++;
                if (count.Comes == null && !m_BusComes.TryGetValue(w.Stop, out count.Comes))
                    m_BusComes[w.Stop] = count.Comes = new List<double>();
                count.Comes.Add(w.ComesIn(now));
                into[w.Stop] = count;
            }
            foreach (BusWalker w in m_BusUp.Values)
            {
                if (HoursInside(w, now) >= SkiBusRideRules.InsideHold || w.CalledAt != 0 && (now - w.CalledAt) / SkiDayRules.FramesPerHour >= SkiBusRideRules.CallHold)
                    continue;   // the buses no longer wait for him
                into.TryGetValue(w.Stop, out BusCount count);
                double left = w.CalledAt != 0 ? SkiBusRideRules.CallHold - (now - w.CalledAt) / SkiDayRules.FramesPerHour : (int)(w.Until - now) / SkiDayRules.FramesPerHour;
                left = math.max(0.0, left - SkiBusRideRules.EndsWithin);
                if (count.Ends == null && !m_BusEnds.TryGetValue(w.Stop, out count.Ends))
                    m_BusEnds[w.Stop] = count.Ends = new List<double>();
                count.Ends.Add(left);
                count.FirstIn = SkiBusRideRules.Sooner(count.FirstIn, left);
                count.LastIn = math.max(count.LastIn, left);
                count.Skiing++;
                into[w.Stop] = count;
            }
        }

        /// <summary>The people in each coach, by their direction: x up to the hill, y home.</summary>
        internal void BusLoads(Dictionary<Entity, int2> into)
        {
            into.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if (r.Riding && m_Anchors.TryGetValue(r.Vehicle, out Anchor a))
                {
                    into.TryGetValue(a.Host, out int2 load);
                    into[a.Host] = load + (r.Home ? new int2(0, 1) : new int2(1, 0));
                }
        }

        /// <summary>The people in this coach who go home, by the stop where they get off. <paramref name="all"/>: also those who wanted to go up. The coach has turned
        /// around, and at a stop on its way home they get off too.</summary>
        internal void GetOffAt(Entity coach, bool all, Dictionary<Entity, int> into)
        {
            into.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if (r.Riding && (r.Home || all) && r.Host != Entity.Null && AnchorHost(r) == coach)
                {
                    into.TryGetValue(r.Host, out int people);
                    into[r.Host] = people + 1;
                }
        }

        /// <summary>Somebody in this coach goes home and gets off at this stop.</summary>
        internal bool GetsOffAt(Entity coach, Entity stop)
        {
            foreach (Rider r in m_BusRiders.Values)
                if (r.Riding && r.Home && r.Host == stop && AnchorHost(r) == coach)
                    return true;
            return false;
        }

        /// <summary>The people in this coach.</summary>
        internal int BusLoad(Entity coach) => m_HoldAnchors.TryGetValue(coach, out Anchor a) ? LoadOf(a.Entity) : 0;

        /// <summary>For the line of a ride that ends now: who sits in it and the longest wait among them.</summary>
        internal string BusRunText(Entity coach)
        {
            int people = BusLoad(coach);
            m_BusWaited.TryGetValue(coach, out double hours);
            m_BusWaited.Remove(coach);
            return people == 0 ? ", empty" : $", {people} people, the longest wait for it {hours:F1} h";
        }

        /// <summary>Where the coach is that he sits in, and at which building. Both false: on the road.</summary>
        private void CoachOf(Rider r, out bool atStop, out bool atHill, out Entity building)
        {
            atStop = atHill = false;
            building = Entity.Null;
            if (m_Coaches != null && m_Anchors.TryGetValue(r.Vehicle, out Anchor a))
                m_Coaches.CoachAt(a.Host, out atStop, out atHill, out building);
        }

        /// <summary>Every frame, before the sweep and the heal: nobody stays on an anchor whose coach, stop or lodge is gone. On the way up he waits
        /// at his stop again. On the way home he gets off at his stop. Who waits at the lodge waits at the new one. Without that he walks. When only his stop is
        /// gone, and it was on a route, he gets off at the next one of the bus (SkiCoachSystem.HeirOf).</summary>
        private void BusHosts()
        {
            MoveToHeirs();
            if (m_BusRiders.Count == 0)
                return;
            m_BusScratch.Clear();
            m_BusHostsUp.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if (!IsUp(r.Host) && !SeeksStop(r) && !TakesOwner(r) || !m_Anchors.TryGetValue(r.Vehicle, out Anchor a) || !IsUp(a.Host))
                    m_BusScratch.Add(r);
            int back = 0, home = 0;
            foreach (Rider r in m_BusScratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    bool waits = Live(r.Host) && (!r.Home ? WaitAt(r, r.Host) : !r.Riding && LodgeOf(r.Host, out Entity lodge) && WaitAt(r, lodge));
                    if (waits)
                    {
                        back++;
                        continue;
                    }
                    DayOfStop(r.Host).Lost++;
                    SendHome(r, r.Home && !r.Riding ? AnchorHost(r) : r.Host);
                    home++;
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "ski bus", e))
                        throw;
                }
            }
            if (back + home > 0)
                Mod.Log.Info($"SkiBus [people] a coach, a stop or a lodge is gone: {back} wait at their stop or lodge again, {home} walk home, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>Who rides, waits for a ride home or still skis changes from a stop that is gone to the next one of its bus. Who waits at such a stop does not.</summary>
        private void MoveToHeirs()
        {
            if (m_Coaches == null)
                return;
            m_EntityScratch.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if ((r.Riding || r.Home) && r.Host != Entity.Null && !Live(r.Host) && !m_EntityScratch.Contains(r.Host))
                    m_EntityScratch.Add(r.Host);
            foreach (BusWalker w in m_BusUp.Values)
                if (w.Stop != Entity.Null && !Live(w.Stop) && !m_EntityScratch.Contains(w.Stop))
                    m_EntityScratch.Add(w.Stop);
            EntityManager em = EntityManager;
            foreach (Entity gone in m_EntityScratch)
            {
                Entity heir = m_Coaches.HeirOf(gone);
                if (heir == Entity.Null)
                    continue;
                int people = 0;
                foreach (Rider r in m_BusRiders.Values)
                {
                    if (r.Host != gone || !r.Riding && !r.Home)
                        continue;
                    r.Host = heir;
                    people++;
                    if (em.TryGetComponent(r.Citizen, out Leisure leisure) && leisure.m_TargetAgent == gone)
                    {
                        leisure.m_TargetAgent = heir;
                        em.SetComponentData(r.Citizen, leisure);
                    }
                    if (em.TryGetComponent(r.Body, out Target target) && target.m_Target == gone)
                        em.SetComponentData(r.Body, new Target(heir));
                }
                foreach (BusWalker w in m_BusUp.Values)
                    if (w.Stop == gone)
                    {
                        w.Stop = heir;
                        people++;
                    }
                Mod.Log.Info($"SkiBus [people] stop {SkiLog.Ent(gone)} is gone: {people} guests of it go home with the same bus and get off at stop {SkiLog.Ent(heir)}, at frame {m_Simulation.frameIndex}");
            }
        }

        /// <summary>Live, asked once per building or coach and frame: a hundred people share two or three.</summary>
        private bool IsUp(Entity host)
        {
            for (int i = 0; i < m_BusHostsUp.Count; i++)
                if (m_BusHostsUp[i] == host)
                    return true;
            if (!Live(host))
                return false;
            m_BusHostsUp.Add(host);
            return true;
        }

        /// <summary>From the coach (or from an anchor that is gone) to a place at this building. False: no anchor to put him on.</summary>
        private bool WaitAt(Rider r, Entity building)
        {
            Anchor a = AnchorAt(building, SkiCustodyRules.KindHoldingAnchor);
            if (a == null)
                return false;
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.Standing);
            r.Riding = false;
            r.HeldSince = m_Simulation.frameIndex;
            return true;
        }

        /// <summary>Out of custody beside his bus (BesideBus), else at the walk lanes of <paramref name="at"/> (gone: where he is). Without a Target the game sends him home, on foot, by
        /// public transport or by taxi (ResidentAISystem.TickWalking, 1.7.0f1).</summary>
        private void SendHome(Rider r, Entity at)
        {
            if (EntityManager.HasComponent<Target>(r.Body))
                EntityManager.SetComponentData(r.Body, default(Target));
            if (at != r.Host)
                r.Host = Entity.Null;   // not at his stop: without a walk lane there he must not come out at the stop, kilometers away
            ReleaseRider(r, null, spotHost: at, endVisit: true, stand: BesideBus(r, at));
        }

        /// <summary>On Proximity's frames, after it (its Transform sync).</summary>
        private void BusStep()
        {
            m_Coaches ??= World.GetExistingSystemManaged<SkiCoachSystem>();
            if (m_SkiDays == null || m_Coaches == null || m_AdoptPending)
                return;
            m_Time ??= World.GetOrCreateSystemManaged<TimeSystem>();
            uint now = m_Simulation.frameIndex;
            if (m_BusSince == 0)
                m_BusSince = math.max(1u, now);
            SayBusDays();
            SayBusWalks(now, all: false);
            if (m_BusGuestsRevision != m_SkiDays.BusGuestsRevision)
                ReadBusWalkers();
            int asked = 0;
            for (int i = m_BusWalkers.Count - 1; i >= 0; i--)
                if (WalkToStop(m_BusWalkers[i], now, ref asked))
                    m_BusWalkers.RemoveAt(i);
            ReadBayWays(now);
            LookAtGuests(now);
            LookAtCars(now);
            if (m_BusRiders.Count == 0)
                return;
            m_BusScratch.Clear();
            m_BusScratch.AddRange(m_BusRiders.Values);
            CountHomeWalks();
            CountFirst();
            int off = 0;
            foreach (Rider r in m_BusScratch)
            {
                try
                {
                    if (!RiderLive(r) || SeeksStop(r) && !FindHisStop(r))
                        continue;
                    if (r.Host == Entity.Null)
                        continue;   // in a coach of the save, his stop is not known yet
                    BusView view = ViewOf(r.Host);
                    if (r.Riding)
                        RideStep(r, view, now, ref off);
                    else if (r.Home)
                        HomeStep(r, view, now);
                    else if (view.UpCoach != Entity.Null && view.Open)
                    {
                        if (IsHisTurn(r, view.UpCoach, view.UpSeats))
                            GetOn(r, view.UpCoach, view.UpSeats, now);
                        else
                            Hide(r);
                    }
                    else if (IsOver(m_BusOver, r.Host, view.Open, now) || view.Late && now - r.HeldSince > (uint)(SkiBusPlanRules.MostStopWait * SkiDayRules.FramesPerHour))
                    {
                        Entity stop = r.Host;
                        SendHome(r, stop);
                        m_SkiDays.BusLeft(stop);
                        WalksOf(stop, now).FromStop++;
                    }
                    else
                        Hide(r);
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "ski bus", e))
                        throw;
                }
            }
            MoveCoachAnchors();
        }

        /// <summary>In the coach: off at the hill on the way up, off at his stop on the way home, a few per step. At another stop of the route he stays in.</summary>
        private void RideStep(Rider r, in BusView view, uint now, ref int off)
        {
            CoachOf(r, out bool atStop, out bool atHill, out Entity building);
            Entity hill = building == view.DropOff && building != Entity.Null ? building : view.Lodge;   // where he gets off there
            double waited = (now - (r.Home ? r.ReadyAt : r.HeldSince)) / SkiDayRules.FramesPerHour;
            bool tooLong = waited >= SkiBusRideRules.MostHomeWait;
            if (atStop && (building == r.Host && (r.Home || view.Closed || m_Coaches.CallsOnWayHome(AnchorHost(r))) || tooLong))
            {
                if (off >= BusOffPerStep)
                    return;
                off++;
                if (r.Home)
                    DayOfStop(r.Host).ByCoach++;
                SendHome(r, building);
            }
            else if (atHill && !r.Home && off < BusOffPerStep && (view.Settled || now - m_BusSince >= BusOverFrames))
            {
                off++;
                GetOff(r, view, hill, now);
            }
            else if (atHill && r.Home && SkiBusRideRules.EndsWait(waited, true, m_Coaches.CanDrive(AnchorHost(r))))
            {
                WalksOf(r.Host, now).FromHill++;
                DayOfStop(r.Host).Missed++;
                SendHome(r, hill);
            }
        }

        private BusView ViewOf(Entity stop)
        {
            List<BusView> views = m_Coaches.Views;
            for (int i = 0; i < views.Count; i++)
                if (views[i].Stop == stop)
                    return views[i];
            return default;
        }

        /// <summary>This stop has had no coach to wait for (<paramref name="runs"/>) for BusOverFrames.</summary>
        private static bool IsOver(Dictionary<Entity, uint> over, Entity stop, bool runs, uint now)
        {
            if (runs)
            {
                over.Remove(stop);
                return false;
            }
            if (!over.TryGetValue(stop, out uint since))
                over[stop] = since = now;
            return now - since >= BusOverFrames;
        }

        private void ReadBusWalkers()
        {
            m_BusGuestsRevision = m_SkiDays.BusGuestsRevision;
            m_BusGoing.Clear();
            foreach (KeyValuePair<Entity, Entity> guest in m_SkiDays.BusGuests)
                m_BusGoing[guest.Key] = guest.Value;
            for (int i = m_BusWalkers.Count - 1; i >= 0; i--)
                if (!m_BusGoing.TryGetValue(m_BusWalkers[i].Citizen, out Entity stop) || stop != m_BusWalkers[i].Stop || m_BusAboard.Contains(m_BusWalkers[i].Citizen))
                    m_BusWalkers.RemoveAt(i);
            m_EntityScratch.Clear();
            foreach (BusWalker w in m_BusWalkers)
                m_EntityScratch.Add(w.Citizen);
            foreach (KeyValuePair<Entity, Entity> guest in m_BusGoing)
                if (!m_BusAboard.Contains(guest.Key) && !m_EntityScratch.Contains(guest.Key))
                    m_BusWalkers.Add(new BusWalker { Citizen = guest.Key, Stop = guest.Value, Door = guest.Value });
        }

        /// <summary>One walker now: at the stop's door he is taken in. True: off the list.</summary>
        private bool WalkToStop(BusWalker w, uint now, ref int asked)
        {
            if ((int)(now - w.LookAt) < 0)
                return false;
            EntityManager em = EntityManager;
            if (m_BusAboard.Contains(w.Citizen))
                return true;   // taken with his family
            if (!Live(w.Stop) || !em.Exists(w.Citizen) || !em.HasComponent<Transform>(w.Stop))
                return true;
            if (!Live(w.Creature))
                w.Creature = em.TryGetComponent(w.Citizen, out CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
            Entity c = w.Creature;
            if (!Live(c) || !em.HasComponent<HumanCurrentLane>(c) || em.HasComponent<CurrentVehicle>(c) || em.HasComponent<Unspawned>(c) || em.HasComponent<Temp>(c) ||
                !em.HasComponent<Transform>(c))
            {
                w.LookAt = now + BusLookFrames;
                w.RestAt = 0;
                return false;
            }
            float2 at = em.GetComponentData<Transform>(c).m_Position.xz;
            Transform its = em.GetComponentData<Transform>(w.Stop);
            float toStop = math.distance(at, its.m_Position.xz);
            float2 onLot = math.rotate(math.inverse(its.m_Rotation), new float3(at.x - its.m_Position.x, 0f, at.y - its.m_Position.z)).xz;
            w.RestM = toStop;
            w.OnM = SkiBusStationPlan.OnM(onLot.x, onLot.y, ViewOf(w.Stop).UpBay);
            w.RestAt = math.max(1u, now);
            if (toStop > SkiLiftDayRules.InterceptRadiusM)
            {
                w.SeenAt = 0;
                // he may be on the way to his car: looked at again before a drive can be over
                w.LookAt = now + math.min(4u * BusLookFrames, SkiLiftDayRules.WalkFrames(toStop - SkiLiftDayRules.InterceptRadiusM) / 2u);
                return false;
            }
            if (w.SeenAt == 0)
            {
                w.SeenAt = math.max(1u, now);
                w.Mark = at;
                w.MarkAt = now;
            }
            DoorStep step = SkiLiftDayRules.DoorStepOf(toStop, StopDoorDistance(w.Stop, c, at), ArrivedAt(w.Citizen, w.Stop), at, w.SeenAt, now, ref w.Mark, ref w.MarkAt);
            if (step == DoorStep.Wait)
            {
                AskForBay(w, c, now, ref asked);
                return false;
            }
            if (step == DoorStep.Stalled && now - w.SeenAt < SkiLiftDayRules.DoorWatchFrames && WaitsOnTheWay(c))
            {
                w.MarkAt = now;
                return false;
            }
            try
            {
                return TakeAtDoor(w, now);
            }
            catch (Exception e)
            {
                if (!PutOut(c, "ski bus", e))
                    throw;
                return true;
            }
        }

        /// <summary>Meters to the nearest walk-in spot of the stop. The Ski Bus Station has none, only areas to stand in: there the guest is at the door when
        /// the game leads him over the last meters of his way.</summary>
        private float StopDoorDistance(Entity stop, Entity creature, float2 at)
        {
            if (!m_StopDoors.TryGetValue(stop, out float2[] doors))
            {
                m_DoorScratch.Clear();
                AddWalkInSpots(stop, m_DoorScratch);
                m_StopDoors[stop] = doors = m_DoorScratch.ToArray();
            }
            if (doors.Length == 0)
                return EndsHisWay(creature, stop) ? 0f : float.MaxValue;
            float best = float.MaxValue;
            foreach (float2 d in doors)
                best = math.min(best, math.distance(d, at));
            return best;
        }

        /// <summary>He, or the leader of his walking group, is about 2 m from the end of a way to this stop, or there (HumanNavigationSystem :960-977,
        /// 1.7.0f1).</summary>
        private bool EndsHisWay(Entity creature, Entity stop)
        {
            EntityManager em = EntityManager;
            Entity first = GroupLeaderOf(em, creature);
            return Live(first) && em.TryGetComponent(first, out Target target) && target.m_Target == stop &&
                   em.TryGetComponent(first, out HumanCurrentLane lane) && (lane.m_Flags & CreatureLaneFlags.EndOfPath) != 0;
        }

        /// <summary>At the door of the stop, or on the way home on his first steps at the hill. False: looked at again (his family's record is not whole
        /// yet). A guest whom nobody takes in goes on as the game leads him: into the stop, where the game finds him something else to do, or home.</summary>
        private bool TakeAtDoor(BusWalker w, uint now)
        {
            EntityManager em = EntityManager;
            Entity c = w.Creature;
            BusView view = ViewOf(w.Stop);
            Entity place = w.Home ? view.Lodge : w.Stop;
            if (!WantsBus(c, w) || !(w.Home ? view.Drives : view.Open) || !Live(place))
            {
                if (!w.Home && view.Stop == w.Stop && !view.Open && WantsBus(c, w))
                    m_SkiDays.BusMissed(w.Stop, w.Citizen);
                return true;
            }
            m_SplitSkiers.Clear();
            if (!InWalkingGroup(em, c))
                m_SplitSkiers.Add(c);
            else if (!SplitAtDoor(w, now, out Entity leader, out PartySplit split))
                return split == PartySplit.None;
            else if (split == PartySplit.Cut)
            {
                m_SplitCuts.Clear();
                foreach (Entity m in m_SplitSkiers)
                    m_SplitCuts.Add(new GroupCut { Follower = m, Leader = leader });
                CutFromGroups(m_SplitCuts);
            }
            else if (DissolveGroup(leader, m_GroupMembers) != DissolveRefusal.None)
                return true;
            Anchor a = AnchorAt(place, SkiCustodyRules.KindHoldingAnchor);
            foreach (Entity m in m_SplitSkiers)
            {
                try
                {
                    if (a == null || !CanSeat(m))
                        continue;
                    var r = new Rider { Body = m, State = CustodyState.Bus, Vehicle = a.Entity, Host = w.Stop, Home = w.Home, HeldSince = now, ReadyAt = now };
                    Board(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.Standing);
                    m_BusAboard.Add(r.Citizen);
                    if (w.Home)
                        EndsHisDay(r.Citizen, now);
                    else
                        m_SkiDays.BusAtStop(r.Host, r.Citizen);
                    // Arrived by the game's rule he is already "in" the stop: out of it again, as the game's own rides do (AmusementRideReleaseUtils)
                    if (em.Exists(r.Citizen) && em.HasComponent<CurrentBuilding>(r.Citizen))
                        em.RemoveComponent<CurrentBuilding>(r.Citizen);   // perf-sync-ok: right after Board, a structural change too
                    if (w.Home && em.Exists(r.Citizen) && em.HasComponent<Leisure>(r.Citizen))
                        em.RemoveComponent<Leisure>(r.Citizen);   // perf-sync-ok: the same. The game had found him something else to do: not now
                    Hide(r);
                }
                catch (Exception e)
                {
                    if (!PutOut(m, "ski bus", e))
                        throw;
                }
            }
            return true;
        }

        /// <summary>Into m_SplitSkiers: those of the walking group who want this bus. False with None: nobody is taken out of it. False otherwise: its
        /// record is not whole yet, or someone is still far, and it is looked at again.</summary>
        private bool SplitAtDoor(BusWalker w, uint now, out Entity leader, out PartySplit split)
        {
            EntityManager em = EntityManager;
            split = PartySplit.None;
            leader = GroupLeaderOf(em, w.Creature);
            if (!GroupMembersOf(leader))
                return false;
            // all who want this bus and are near, in one frame. Who does not, and a pet with its leader, goes on as the game leads them
            m_SplitFacts.Clear();
            bool whole = true;
            foreach (Entity m in m_GroupMembers)
            {
                bool pet = Live(m) && !em.HasComponent<Game.Creatures.Resident>(m);
                bool skis = !pet && WantsBus(m, w);
                whole &= Live(m) && !em.HasComponent<TripSource>(m) && (m == leader || em.TryGetComponent(m, out GroupMember gm) && gm.m_Leader == leader);
                if (skis)
                    whole &= em.HasComponent<HumanCurrentLane>(m) && !em.HasComponent<CurrentVehicle>(m) && !em.HasComponent<Unspawned>(m) &&
                             math.distance(em.GetComponentData<Transform>(m).m_Position.xz, em.GetComponentData<Transform>(w.Home ? w.Creature : w.Door).m_Position.xz) <= SkiLiftDayRules.InterceptRadiusM;
                m_SplitFacts.Add((pet, skis));
            }
            if (!whole)
            {
                w.LookAt = now + BusLookFrames / 4u;
                if (!ArrivedAt(w.Citizen, w.Door) || now - w.SeenAt < SkiLiftDayRules.DoorWatchFrames)
                    split = PartySplit.Cut;
                return false;
            }
            split = SkiPartyRules.PlanSplit(m_SplitFacts, m_SplitScratch);
            foreach (int i in m_SplitScratch)
                m_SplitSkiers.Add(m_GroupMembers[i]);
            return split != PartySplit.None;
        }

        private bool WantsBus(Entity creature, BusWalker w) => w.Home ? GoesHome(creature, w.Stop) : GoesToStop(creature, w.Stop);

        /// <summary>Planned for this stop, and his Leisure and his way still aim at it.</summary>
        private bool GoesToStop(Entity creature, Entity stop)
        {
            EntityManager em = EntityManager;
            if (!Live(creature) || !em.TryGetComponent(creature, out Game.Creatures.Resident res) || res.m_Citizen == Entity.Null ||
                !m_BusGoing.TryGetValue(res.m_Citizen, out Entity his) || his != stop)
                return false;
            return em.TryGetComponent(res.m_Citizen, out Leisure leisure) && leisure.m_TargetAgent == stop &&
                   em.TryGetComponent(creature, out Target target) && target.m_Target == stop;
        }

        private readonly Dictionary<Entity, int> m_BusFirst = new Dictionary<Entity, int>();   // a bus -> the guests who wait for it and could not have driven

        private void CountFirst()
        {
            m_BusFirst.Clear();
            if (!m_SkiDays.AnyChoseBus)
                return;
            foreach (Rider r in m_BusScratch)
            {
                if (r.Riding || r.Host == Entity.Null || r.WalksTo != Entity.Null || !RiderLive(r) || m_SkiDays.ChoseBus(r.Citizen))
                    continue;
                BusView view = ViewOf(r.Host);
                Entity bus = r.Home ? view.HomeCoach : view.Open ? view.UpCoach : Entity.Null;
                if (bus == Entity.Null)
                    continue;
                m_BusFirst.TryGetValue(bus, out int n);
                m_BusFirst[bus] = n + 1;
            }
        }

        /// <summary>CountFirst counted him, and he waits no more.</summary>
        private void HasSeat(Rider r, Entity bus)
        {
            if (m_BusFirst.TryGetValue(bus, out int others) && !m_SkiDays.ChoseBus(r.Citizen))
                m_BusFirst[bus] = others - 1;
        }

        /// <summary>Who could have driven to the hill leaves the seats to the others who wait there. <paramref name="seats"/>: free or taken, less those promised to
        /// guests on the walk to it.</summary>
        private bool IsHisTurn(Rider r, Entity bus, int seats) =>
            !m_SkiDays.ChoseBus(r.Citizen) || !m_BusFirst.TryGetValue(bus, out int others) || SkiBusParkRules.GetsOn(seats - BusLoad(bus), others);

        private void GetOn(Rider r, Entity bus, int seats, uint now)
        {
            Anchor coach = Live(bus) ? AnchorAt(bus, SkiCustodyRules.KindHoldingAnchor) : null;
            if (coach == null || LoadOf(coach.Entity) >= seats)
                return;
            Hand(r, coach.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            r.Riding = true;
            if (r.WalksTo == Entity.Null)
                HasSeat(r, bus);
            r.WalksTo = Entity.Null;
            double waited = (now - r.HeldSince) / SkiDayRules.FramesPerHour;
            m_BusWaited.TryGetValue(bus, out double most);
            m_BusWaited[bus] = math.max(most, waited);
            r.HeldSince = now;   // from here on: when he boarded
            if (!r.Home)
                m_SkiDays.BusBoarded(r.Host);
        }

        /// <summary>Off the coach. From here on it is an ordinary ski day at the lodge: vanilla walks him to its door, the arrival intercept takes him there,
        /// and he counts and pays once. He may ski two hours, however late the coach was. A lodge without a road has no way on foot from the coach:
        /// he goes to its lift's line at once. When the skiing is over he keeps his seat for the ride back, and pays nothing. <paramref name="at"/>: the lodge, or
        /// the drop-off, from where he has a longer walk.</summary>
        private void GetOff(Rider r, in BusView view, Entity at, uint now)
        {
            double walkH = at == view.DropOff ? view.WalkH : 0.0;
            EntityManager em = EntityManager;
            Entity stop = r.Host, citizen = r.Citizen;
            if (view.Closed || view.Settled && !SkiBusRideRules.SkisStill(SkiDayRules.HourOf(m_Time.normalizedTime) + walkH, view.Closes) || !LodgeStands(view.Lodge) ||
                !em.Exists(citizen) || !em.TryGetComponent(citizen, out Leisure leisure) || leisure.m_TargetAgent != stop || !em.HasComponent<Target>(r.Body))
            {
                if (em.TryGetComponent(citizen, out Leisure over) && over.m_TargetAgent == stop)
                    em.RemoveComponent<Leisure>(citizen);   // perf-sync-ok: once per guest who comes too late to ski, 4 per step
                r.Home = true;
                r.ReadyAt = r.HeldSince = now;
                DayOfStop(stop).TooLate++;
                return;
            }
            uint least = now + (uint)((SkiDayRules.MinStayHours + walkH) * SkiDayRules.FramesPerHour);
            leisure.m_TargetAgent = view.Lodge;
            leisure.m_LastPossibleFrame = SkiLiftDayRules.AtOrAfter(leisure.m_LastPossibleFrame, least) ? leisure.m_LastPossibleFrame : least;
            leisure.m_LastPossibleFrameSkippingWork = leisure.m_LastPossibleFrame;
            em.SetComponentData(citizen, leisure);
            em.SetComponentData(r.Body, new Target(view.Lodge));
            r.Lodge = view.Lodge;
            m_SkiDays.BusArrived(new SkiDaySystem.BusArrival
            {
                Citizen = citizen, Stop = stop, Lodge = view.Lodge, Sign = view.Sign, LodgeXz = view.LodgeXz, Deadline = leisure.m_LastPossibleFrame, RideFrom = r.HeldSince,
            });
            m_BusUp[citizen] = new BusWalker { Citizen = citizen, Stop = stop, Door = view.Lodge, Home = true, OffAt = math.max(1u, now), Until = leisure.m_LastPossibleFrame, LookAt = now + BusLookFrames };
            DayOfStop(stop).Up++;
            if (view.LodgeHasRoad || !IntoLine(r, view.Lodge, walkH, DayDeadline(leisure.m_LastPossibleFrame), now))
            {
                r.Host = Entity.Null;   // as in SendHome: without a walk lane at the lodge the nearest lift's, never the stop's
                ReleaseRider(r, null, spotHost: at, stand: BesideBus(r, at));
            }
        }

        /// <summary>From the coach to the line of the lift nearest the lodge, hidden on the way, as TakeSolo takes a walker.</summary>
        private bool IntoLine(Rider r, Entity lodge, double walkH, uint deadline, uint now)
        {
            Entity lift = NearestOpenLift(lodge, Entity.Null);
            if (lift == Entity.Null)
                return false;
            uint walk = SkiLiftDayRules.WalkFrames(DistanceTo(lodge, lift)) + (uint)(walkH * SkiDayRules.FramesPerHour);
            uint ready = SkiLiftDayRules.IntakeReadyAt(now, walk, SkiDayRules.HourOf(m_Time.normalizedTime));
            Anchor line = SkiLiftDayRules.MayBoard(ready, deadline, RideFramesAt(lift)) ? AnchorAt(lift, SkiCustodyRules.KindLineAnchor) : null;
            if (line == null)
                return false;
            Hand(r, line.Entity, float3.zero, ActivityType.Standing);
            m_BusRiders.Remove(r.Body);
            m_BusAboard.Remove(r.Citizen);
            r.State = CustodyState.Line;
            r.Riding = false;
            r.Host = lift;
            r.HeldSince = now;
            r.Day = true;
            r.Deadline = deadline;
            r.ReadyAt = ready;
            m_Riders[r.Body] = r;
            m_DirtyLines.Add(lift);
            m_Intercepted++;
            BookGuest(r.Citizen, lodge, lift);
            return true;
        }

        /// <summary>The anchors with people aboard follow their coaches, so a release or a save has them where the coach is.</summary>
        private void MoveCoachAnchors()
        {
            EntityManager em = EntityManager;
            foreach (Anchor a in m_HoldAnchors.Values)
            {
                if (LoadOf(a.Entity) == 0 || !Live(a.Host) || !em.HasComponent<Game.Vehicles.PublicTransport>(a.Host) || !Live(a.Entity) ||
                    !em.TryGetComponent(a.Host, out Transform at) || !em.HasComponent<Transform>(a.Entity))
                    continue;
                em.SetComponentData(a.Entity, at);
                if (em.HasComponent<InterpolatedTransform>(a.Entity))
                    em.SetComponentData(a.Entity, new InterpolatedTransform(at));
            }
        }

        /// <summary>Riders the game removed: out of the table with the sweep.</summary>
        private void SweepBus()
        {
            if (m_BusRiders.Count == 0)
                return;
            m_BusScratch.Clear();
            m_BusScratch.AddRange(m_BusRiders.Values);
            foreach (Rider r in m_BusScratch)
                RiderLive(r);
        }

        /// <summary>A load: a holding anchor at a Ski Bus Stop or Station, on a coach or at a lodge holds bus guests. In the coach his Leisure tells the way: it aims
        /// at his stop until he gets off at the hill. On the way home nothing saved says which stop of a route is his, so FindHisStop looks for it. At a lodge he waits
        /// for the coach home (the lifts hold at stations only).</summary>
        private bool AdoptsBus(Rider r, Entity host)
        {
            EntityManager em = EntityManager;
            if (r.State != CustodyState.Holding || !Live(host))
                return false;
            bool riding = em.HasComponent<Game.Vehicles.PublicTransport>(host) && em.HasComponent<Owner>(host);
            Entity stop = riding ? em.GetComponentData<Owner>(host).m_Owner : host;
            if (!riding && IsOutingLodge(host))
            {
                stop = Entity.Null;   // looked for when the stops are known (FindHisStop)
                r.Home = true;
            }
            else if (!IsBusStop(stop))
                return false;
            r.Riding = riding;
            if (riding)
            {
                bool up = em.TryGetComponent(r.Citizen, out Leisure leisure) && IsBusStop(leisure.m_TargetAgent);
                r.Home |= !up;
                stop = up ? leisure.m_TargetAgent : IsShared(stop) ? Entity.Null : stop;
            }
            r.State = CustodyState.Bus;
            r.Host = stop;
            m_BusAboard.Add(r.Citizen);
            return true;
        }

        private bool IsBusStop(Entity e) => Live(e) && EntityManager.TryGetComponent(e, out PrefabRef its) && its.m_Prefab != Entity.Null &&
            (its.m_Prefab == m_Catalog.EntityOf(SkiCatalog.Names.BusDepot) || its.m_Prefab == m_Catalog.EntityOf(SkiCatalog.Names.BusStation));

        /// <summary>Other stops ride along with the buses of this one, as the save says it.</summary>
        private bool IsShared(Entity stop)
        {
            using (NativeArray<SkiBusRoute> links = m_BusLinks.ToComponentDataArray<SkiBusRoute>(Allocator.Temp))
                for (int i = 0; i < links.Length; i++)
                    if (links[i].m_Home == stop)
                        return true;
            return false;
        }
    }
}
