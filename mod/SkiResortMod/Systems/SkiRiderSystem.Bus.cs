// SkiRiderSystem.Bus: the Ski Bus's guests (planned by SkiDaySystem.Bus.cs, driven by SkiCoachSystem).
//   walks    vanilla walks the guest to the stop. At its door he comes into custody, before the game lets him into the building
//   waits    hidden, on a holding anchor whose host is the stop
//   rides    hidden, on a holding anchor whose host is the coach and that moves with it
//   gets off at the hill: his Leisure, his Target and his claim now aim at the lodge, and he walks to its door like any guest
// Coach gone: its people wait at the stop again. No more run today, or the stop gone: released there, the game sends them home.
// They have a table of their own (m_BusRiders): no lift line, no ski day and no hold window sees them before the hill.
// Nothing new is saved: the anchor's m_Host tells a load who waits and who rides. Main thread.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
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

        private sealed class BusWalker
        {
            public Entity Citizen, Stop, Creature;
            public float2 Mark;
            public uint MarkAt, SeenAt, LookAt;   // SeenAt 0: not near the stop yet
        }

        private readonly Dictionary<Entity, Rider> m_BusRiders = new Dictionary<Entity, Rider>();
        private readonly HashSet<Entity> m_BusAboard = new HashSet<Entity>();   // the citizens of m_BusRiders
        private readonly List<BusWalker> m_BusWalkers = new List<BusWalker>();
        private readonly Dictionary<Entity, Entity> m_BusGoing = new Dictionary<Entity, Entity>();   // citizen -> its stop
        private readonly Dictionary<Entity, float2[]> m_StopDoors = new Dictionary<Entity, float2[]>();
        private readonly Dictionary<Entity, double> m_BusWaited = new Dictionary<Entity, double>();   // stop -> the longest wait of the last run, hours
        private readonly Dictionary<Entity, uint> m_BusOver = new Dictionary<Entity, uint>();         // stop -> no run since
        private readonly List<Rider> m_BusScratch = new List<Rider>();
        private int m_BusGuestsRevision = -1;
        private SkiCoachSystem m_Coaches;

        /// <summary>A load: who sits in which coach is not read yet.</summary>
        internal bool IsAdopting => m_InGame && !m_Disabled && m_AdoptPending;

        /// <summary>The table a rider is in.</summary>
        private Dictionary<Entity, Rider> TableOf(Rider r) => r.State == CustodyState.Bus ? m_BusRiders : m_Riders;

        private bool TryRider(Entity body, out Rider r) => m_Riders.TryGetValue(body, out r) || m_BusRiders.TryGetValue(body, out r);

        private void ForgetBus()
        {
            m_BusRiders.Clear();
            m_BusAboard.Clear();
            m_BusWalkers.Clear();
            m_BusGoing.Clear();
            m_StopDoors.Clear();
            m_BusWaited.Clear();
            m_BusOver.Clear();
            m_BusGuestsRevision = -1;
        }

        /// <summary>A stop's people for its coach: at the stop, on the way there, in the coach.</summary>
        internal void BusPeople(Entity stop, out int waiting, out int coming, out int aboard)
        {
            waiting = coming = aboard = 0;
            foreach (Rider r in m_BusRiders.Values)
                if (r.Host == stop)
                {
                    if (r.Riding)
                        aboard++;
                    else
                        waiting++;
                }
            for (int i = 0; i < m_BusWalkers.Count; i++)
                coming += m_BusWalkers[i].Stop == stop ? 1 : 0;
        }

        /// <summary>The longest wait of the people who boarded since the last call, hours.</summary>
        internal double TakeBusWait(Entity stop)
        {
            m_BusWaited.TryGetValue(stop, out double hours);
            m_BusWaited.Remove(stop);
            return hours;
        }

        /// <summary>Every frame, before the sweep and the heal: nobody stays on an anchor whose coach or stop is gone.</summary>
        private void BusHosts()
        {
            if (m_BusRiders.Count == 0)
                return;
            m_BusScratch.Clear();
            foreach (Rider r in m_BusRiders.Values)
                if (!Live(r.Host) || !m_Anchors.TryGetValue(r.Vehicle, out Anchor a) || !Live(a.Host))
                    m_BusScratch.Add(r);
            int back = 0, home = 0;
            foreach (Rider r in m_BusScratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    if (Live(r.Host) && WaitAtStop(r))
                        back++;
                    else
                    {
                        SendHome(r);
                        home++;
                    }
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "ski bus", e))
                        throw;
                }
            }
            if (back + home > 0)
                Mod.Log.Info($"SkiBus [people] a coach or a stop is gone: {back} wait at their stop again, {home} walk home, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>From the coach (or from an anchor that is gone) back to the stop. False: no anchor to put him on.</summary>
        private bool WaitAtStop(Rider r)
        {
            Anchor stop = AnchorAt(r.Host, SkiCustodyRules.KindHoldingAnchor);
            if (stop == null)
                return false;
            Hand(r, stop.Entity, SkiCustodyRules.SlotOffset(stop.NextSlot++), ActivityType.Standing);
            r.Riding = false;
            r.HeldSince = m_Simulation.frameIndex;
            return true;
        }

        /// <summary>His day is over before the hill. Without a Target the game sends him home (ResidentAISystem.TickWalking, 1.7.0f1).</summary>
        private void SendHome(Rider r)
        {
            if (EntityManager.HasComponent<Target>(r.Body))
                EntityManager.SetComponentData(r.Body, default(Target));
            ReleaseRider(r, null, spotHost: r.Host, endVisit: true);
        }

        /// <summary>On Proximity's frames, after it (its Transform sync).</summary>
        private void BusStep()
        {
            m_Coaches ??= World.GetExistingSystemManaged<SkiCoachSystem>();
            if (m_SkiDays == null || m_Coaches == null || m_AdoptPending)
                return;
            uint now = m_Simulation.frameIndex;
            if (m_BusGuestsRevision != m_SkiDays.BusGuestsRevision)
                ReadBusWalkers();
            if (m_BusWalkers.Count == 0 && m_BusRiders.Count == 0)
                return;
            for (int i = m_BusWalkers.Count - 1; i >= 0; i--)
                if (WalkToStop(m_BusWalkers[i], now))
                    m_BusWalkers.RemoveAt(i);
            if (m_BusRiders.Count == 0)
                return;
            m_BusScratch.Clear();
            m_BusScratch.AddRange(m_BusRiders.Values);
            int off = 0, left = 0;
            foreach (Rider r in m_BusScratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    BusView view = ViewOf(r.Host);
                    if (r.Riding)
                    {
                        if (view.AtHill && off < BusOffPerStep)
                        {
                            GetOff(r, view, now);
                            off++;
                        }
                    }
                    else if (view.AtStop && view.Open)
                        GetOn(r, view, now);
                    else if (IsBusOver(r.Host, view, now) || view.Late && now - r.HeldSince > (uint)(SkiBusPlanRules.MostStopWait * SkiDayRules.FramesPerHour))
                    {
                        SendHome(r);
                        m_SkiDays.BusLeft(r.Host);
                        left++;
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
            if (left > 0)
                Mod.Log.Info($"SkiBus [people] {left} walk home from the stop: no coach comes, or none within {SkiBusPlanRules.MostStopWait:F0} h, at frame {now}");
            MoveCoachAnchors();
        }

        private BusView ViewOf(Entity stop)
        {
            List<BusView> views = m_Coaches.Views;
            for (int i = 0; i < views.Count; i++)
                if (views[i].Stop == stop)
                    return views[i];
            return default;
        }

        private bool IsBusOver(Entity stop, in BusView view, uint now)
        {
            if (view.Open)
            {
                m_BusOver.Remove(stop);
                return false;
            }
            if (!m_BusOver.TryGetValue(stop, out uint since))
                m_BusOver[stop] = since = now;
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
                    m_BusWalkers.Add(new BusWalker { Citizen = guest.Key, Stop = guest.Value });
        }

        /// <summary>One walker now: at the stop's door he is taken in. True: off the list.</summary>
        private bool WalkToStop(BusWalker w, uint now)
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
                return false;
            }
            float2 at = em.GetComponentData<Transform>(c).m_Position.xz;
            float toStop = math.distance(at, em.GetComponentData<Transform>(w.Stop).m_Position.xz);
            if (toStop > SkiLiftDayRules.InterceptRadiusM)
            {
                w.SeenAt = 0;
                w.LookAt = now + SkiLiftDayRules.WalkFrames(toStop - SkiLiftDayRules.InterceptRadiusM) / 2u;
                return false;
            }
            if (w.SeenAt == 0)
            {
                w.SeenAt = math.max(1u, now);
                w.Mark = at;
                w.MarkAt = now;
            }
            DoorStep step = SkiLiftDayRules.DoorStepOf(toStop, StopDoorDistance(w.Stop, at), ArrivedAt(w.Citizen, w.Stop), at, w.SeenAt, now, ref w.Mark, ref w.MarkAt);
            if (step == DoorStep.Wait)
                return false;
            if (step == DoorStep.Stalled && now - w.SeenAt < SkiLiftDayRules.DoorWatchFrames && WaitsOnTheWay(c))
            {
                w.MarkAt = now;
                return false;
            }
            try
            {
                return TakeAtStop(w, now);
            }
            catch (Exception e)
            {
                if (!PutOut(c, "ski bus", e))
                    throw;
                return true;
            }
        }

        private float StopDoorDistance(Entity stop, float2 at)
        {
            if (!m_StopDoors.TryGetValue(stop, out float2[] doors))
            {
                m_DoorScratch.Clear();
                AddWalkInSpots(stop, m_DoorScratch);
                m_StopDoors[stop] = doors = m_DoorScratch.ToArray();
            }
            float best = float.MaxValue;
            foreach (float2 d in doors)
                best = math.min(best, math.distance(d, at));
            return best;
        }

        /// <summary>At the door of the stop. False: looked at again (his family's record is not whole yet). A guest whom nobody takes in goes into the
        /// building as the game leads him, and from there the game finds him something else to do.</summary>
        private bool TakeAtStop(BusWalker w, uint now)
        {
            EntityManager em = EntityManager;
            Entity c = w.Creature;
            if (!GoesToStop(c, w.Stop) || !ViewOf(w.Stop).Open)
                return true;
            m_SplitSkiers.Clear();
            if (!InWalkingGroup(em, c))
                m_SplitSkiers.Add(c);
            else if (!SplitAtStop(w, now, out Entity leader, out PartySplit split))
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
            Anchor a = AnchorAt(w.Stop, SkiCustodyRules.KindHoldingAnchor);
            foreach (Entity m in m_SplitSkiers)
            {
                try
                {
                    if (a == null || !CanSeat(m))
                        continue;
                    var r = new Rider { Body = m, State = CustodyState.Bus, Vehicle = a.Entity, Host = w.Stop, HeldSince = now, ReadyAt = now };
                    Board(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.Standing);
                    m_BusAboard.Add(r.Citizen);
                    m_SkiDays.BusAtStop(r.Host);
                    // Arrived by the game's rule he is already "in" the stop: out of it again, as the game's own rides do (AmusementRideReleaseUtils)
                    if (em.Exists(r.Citizen) && em.HasComponent<CurrentBuilding>(r.Citizen))
                        em.RemoveComponent<CurrentBuilding>(r.Citizen);   // perf-sync-ok: right after Board, a structural change too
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
        private bool SplitAtStop(BusWalker w, uint now, out Entity leader, out PartySplit split)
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
                bool skis = !pet && GoesToStop(m, w.Stop);
                whole &= Live(m) && !em.HasComponent<TripSource>(m) && (m == leader || em.TryGetComponent(m, out GroupMember gm) && gm.m_Leader == leader);
                if (skis)
                    whole &= em.HasComponent<HumanCurrentLane>(m) && !em.HasComponent<CurrentVehicle>(m) && !em.HasComponent<Unspawned>(m) &&
                             math.distance(em.GetComponentData<Transform>(m).m_Position.xz, em.GetComponentData<Transform>(w.Stop).m_Position.xz) <= SkiLiftDayRules.InterceptRadiusM;
                m_SplitFacts.Add((pet, skis));
            }
            if (!whole)
            {
                w.LookAt = now + BusLookFrames / 4u;
                if (!ArrivedAt(w.Citizen, w.Stop) || now - w.SeenAt < SkiLiftDayRules.DoorWatchFrames)
                    split = PartySplit.Cut;
                return false;
            }
            split = SkiPartyRules.PlanSplit(m_SplitFacts, m_SplitScratch);
            foreach (int i in m_SplitScratch)
                m_SplitSkiers.Add(m_GroupMembers[i]);
            return split != PartySplit.None;
        }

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

        private void GetOn(Rider r, in BusView view, uint now)
        {
            Anchor coach = Live(view.Coach) ? AnchorAt(view.Coach, SkiCustodyRules.KindHoldingAnchor) : null;
            if (coach == null || LoadOf(coach.Entity) >= view.Seats)
                return;
            Hand(r, coach.Entity, float3.zero, ActivityType.Standing);
            Hide(r);
            r.Riding = true;
            double waited = (now - r.HeldSince) / SkiDayRules.FramesPerHour;
            m_BusWaited.TryGetValue(r.Host, out double most);
            m_BusWaited[r.Host] = math.max(most, waited);
            r.HeldSince = now;   // from here on: when he boarded
            m_SkiDays.BusBoarded(r.Host);
        }

        /// <summary>Off the coach. From here on it is an ordinary ski day at the lodge: vanilla walks him to its door, the arrival intercept takes him there,
        /// and he counts and pays once. He skis two hours at least, however late the coach was. A lodge without a road has no way on foot from
        /// the coach: he goes to its lift's line at once.</summary>
        private void GetOff(Rider r, in BusView view, uint now)
        {
            EntityManager em = EntityManager;
            Entity stop = r.Host, citizen = r.Citizen;
            if (!LodgeStands(view.Lodge) || !em.Exists(citizen) || !em.TryGetComponent(citizen, out Leisure leisure) || leisure.m_TargetAgent != stop ||
                !em.HasComponent<Target>(r.Body))
            {
                SendHome(r);
                return;
            }
            uint least = now + (uint)(SkiDayRules.MinStayHours * SkiDayRules.FramesPerHour);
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
            if (view.LodgeHasRoad || !IntoLine(r, view.Lodge, DayDeadline(leisure.m_LastPossibleFrame), now))
                ReleaseRider(r, null, spotHost: view.Lodge);
        }

        /// <summary>From the coach to the line of the lift nearest the lodge, hidden on the way, as TakeSolo takes a walker.</summary>
        private bool IntoLine(Rider r, Entity lodge, uint deadline, uint now)
        {
            Entity lift = NearestOpenLift(lodge, Entity.Null);
            if (lift == Entity.Null)
                return false;
            uint walk = SkiLiftDayRules.WalkFrames(DistanceTo(lodge, lift));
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
            foreach (BusView view in m_Coaches.Views)
            {
                if (!Live(view.Coach) || !m_HoldAnchors.TryGetValue(view.Coach, out Anchor a) || LoadOf(a.Entity) == 0 || !Live(a.Entity) ||
                    !em.TryGetComponent(view.Coach, out Transform at) || !em.HasComponent<Transform>(a.Entity))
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

        /// <summary>A load: a holding anchor at a Ski Bus Stop or on a coach holds bus guests.</summary>
        private bool AdoptsBus(Rider r, Entity host)
        {
            EntityManager em = EntityManager;
            if (r.State != CustodyState.Holding || !Live(host))
                return false;
            r.Riding = em.HasComponent<Game.Vehicles.PublicTransport>(host) && em.HasComponent<Owner>(host);
            Entity stop = r.Riding ? em.GetComponentData<Owner>(host).m_Owner : host;
            Entity prefab = m_Catalog.EntityOf(SkiCatalog.Names.BusDepot);
            if (!Live(stop) || prefab == Entity.Null || !em.TryGetComponent(stop, out PrefabRef its) || its.m_Prefab != prefab)
            {
                r.Riding = false;
                return false;
            }
            r.State = CustodyState.Bus;
            r.Host = stop;
            m_BusAboard.Add(r.Citizen);
            return true;
        }
    }
}
