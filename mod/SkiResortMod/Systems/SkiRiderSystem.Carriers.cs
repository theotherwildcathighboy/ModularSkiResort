// The ski carriers' side of the custody core : the two ways a skier comes back from SkiCarrierSystem into the rider system's hands, and the
// read-only lift views the carriers need. Its own file, so the carriers add to the rider system without editing SkiRiderSystem.cs. Both handbacks take a rider that sits on a ski carrier (CurrentVehicle = that carrier) and is in no table:
//   TakeIntoLine        the rider joins the line anchor of a base station (one Set, WaitingAccess), then boards like any line rider.
//   ReleaseFromCarrier  the vanilla release at the release spot (the station's walk lanes, else the nearest walk lane, else the composed
//                       pose on the terrain), EngagedInActivity removed. Works while the rider system is switched off for the load (m_Disabled): a
//                       release must never depend on the rest of custody running.
// A rider handed to a ski carrier at the top is noted in m_OnCarrier (the lift it came off, and for a day rider its
// lodge and deadline): the hub's "Skiing" count per lift, and TakeIntoLine gives the day back. Memory only: after a load a skier on a run
// is adopted by AdoptDay (its Leisure aims at its lodge) when it comes back into a line.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Creatures;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>A rider on a ski carrier: the base station of the lift it came off and, for a day rider, its day.</summary>
        private struct CarrierDay
        {
            public Entity Base, Lodge, Citizen;
            public uint Deadline;
            public bool Day;
            public bool Outing;   // a day rider on a sightseeing outing (Rider.Outing)
            public bool Walk, Home, NoLunchAsk;   // on a boot walk carrier (Home: to its lodge), SkiRiderSystem.BootWalk.cs
            public bool Lunch;   // on a boot walk to its lunch (SkiRiderSystem.LunchWalk.cs): the lodge, the end of the hidden walk, the lunch's end
            public Entity LunchLodge;
            public uint LunchArrive, LunchEnd;
        }

        private readonly Dictionary<Entity, CarrierDay> m_OnCarrier = new Dictionary<Entity, CarrierDay>();   // creature -> its day

        /// <summary>A rider just handed to a ski carrier at the top of the lift at <paramref name="baseStation"/>.</summary>
        private void NoteOnCarrier(Rider r, Entity baseStation) =>
            m_OnCarrier[r.Body] = new CarrierDay { Base = baseStation, Lodge = r.Lodge, Citizen = r.Citizen, Deadline = r.Deadline, Day = r.Day, Outing = r.Outing };

        /// <summary>A skier the carrier system adopted from a save: m_OnCarrier is memory only, so its day is read back as
        /// AdoptDay reads a line rider's: a claimed ski day when its Leisure aims at the lodge its creature targets (the Leisure's
        /// deadline), else a sightseeing tourist when its outing meeting still heads to that lodge (Outing, a fresh stay from now, never
        /// past the closing: OutingDeadline; counted as adopted in the day's outing line). Neither: nothing noted (it is no day rider). The
        /// lift it came off is unknown after a load, so it counts in no lift's "Skiing" until its next lap. Main thread.</summary>
        internal void NoteAdoptedSkier(Entity creature)
        {
            EntityManager em = EntityManager;
            if (!m_InGame || !Live(creature) || m_Riders.ContainsKey(creature) || !em.HasComponent<Game.Creatures.Resident>(creature) ||
                !em.HasComponent<Target>(creature))
                return;
            Entity citizen = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            Entity lodge = em.GetComponentData<Target>(creature).m_Target;
            if (citizen == Entity.Null || lodge == Entity.Null || !em.Exists(citizen))
                return;
            bool leisureAtLodge = em.TryGetComponent(citizen, out Game.Citizens.Leisure l) && l.m_TargetAgent == lodge;
            bool outing = !leisureAtLodge && AdoptsOuting(citizen, lodge);   // a sightseeing tourist on a run at the load
            if (!leisureAtLodge && !outing)
                return;
            if (outing)
                NoteOutingAdopted(citizen);   // and taken today
            m_OnCarrier[creature] = new CarrierDay
            {
                Base = Entity.Null, Lodge = lodge, Citizen = citizen, Day = true, Outing = outing,
                Deadline = outing ? OutingDeadline(citizen, lodge) : DayDeadline(l.m_LastPossibleFrame),
            };
            m_AdoptedSkiers.Add(creature);   // it joins its household's party when it comes back into a line
            NoteLoadSkier(creature);         // and a later skier of its household finds it (SkiRiderSystem.PartyLine.cs)
            QueueDress(creature);            // a save from before the winter outfits: on a run or a boot walk (SkiRiderSystem.Outfits.cs)
        }

        /// <summary>Whether a noted skier still sits on a vehicle (a ski carrier): released by anyone, it no longer counts.</summary>
        private bool StillOnCarrier(Entity creature) => Live(creature) && EntityManager.HasComponent<CurrentVehicle>(creature);

        /// <summary>Skiers on a ski carrier down a run after the lift at this base station (the hub's "Skiing").</summary>
        private int SkiingFrom(Entity baseStation)
        {
            int n = 0;
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (kv.Value.Base == baseStation && !kv.Value.Walk && Live(kv.Key))   // a boot walker is on the way, not skiing
                    n++;
            return n;
        }

        /// <summary>A guest skis in the ski area of this sign now (Null: in any): on a ski carrier, not on a boot walk and not in a cabin. The
        /// snowcats' start waits for it (SkiGroomerSystem). A skier of an unknown lift (after a load) counts everywhere. Main thread.</summary>
        internal bool AnyGuestSkiing(Entity sign)
        {
            if (!m_InGame || m_Disabled)
                return false;
            foreach (KeyValuePair<Entity, CarrierDay> kv in m_OnCarrier)
                if (!kv.Value.Walk && StillOnCarrier(kv.Key) && (sign == Entity.Null || MayBeIn(kv.Value.Base, sign)))
                    return true;
            return false;
        }

        private bool MayBeIn(Entity baseStation, Entity sign) =>
            m_Charge == null || !TopOf(baseStation, out Entity top) || !m_Charge.TryGetLift(baseStation, top, out SkiLiftChargeSystem.LiftCharge lift) ||
            lift.Sign == Entity.Null || lift.Sign == sign;

        /// <summary>Drops the notes of skiers that left a carrier without a handback (citizen gone, the carrier system switched off).</summary>
        private void PruneOnCarrier()
        {
            EntityManager em = EntityManager;
            m_DayScratchBodies.Clear();
            foreach (Entity body in m_OnCarrier.Keys)
                if (!Live(body) || !em.HasComponent<CurrentVehicle>(body) || m_Riders.ContainsKey(body))
                    m_DayScratchBodies.Add(body);
            foreach (Entity body in m_DayScratchBodies)
                m_OnCarrier.Remove(body);
        }

        private readonly List<Entity> m_DayScratchBodies = new List<Entity>();

        /// <summary>The bottom decision's day side (SkiLiftDayRules.CarrierLapAtBottom): a day rider takes the line of a known lift while its
        /// lodge stands (the lift day reroutes it from a closed lift); another skier only when the lift takes riders, a patroller also when the
        /// lift only rests (RestsForPatrol). A skier with no note (adopted
        /// after a load) is not a known day rider. Main thread.</summary>
        internal bool LapAtBottom(Entity creature, Entity bottom)
        {
            bool known = bottom != Entity.Null && m_BaseLoop.ContainsKey(bottom);
            bool day = m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day;
            bool accepts = known && (AcceptsRiders(bottom) || (!day && SkiPatrolSweepSystem.Current != null &&
                                                               SkiPatrolSweepSystem.Current.IsOnPatrol(creature) && RestsForPatrol(bottom)));
            return SkiLiftDayRules.CarrierLapAtBottom(known, accepts, day, day && LodgeStands(d.Lodge));   // + not destroyed
        }

        /// <summary>Puts a skier from its ski carrier into the line of <paramref name="baseStation"/>'s lift (one Set onto the line anchor,
        /// WaitingAccess). False when the station has no lift of ours, the anchor prefab is not ready, the rider is not on that carrier
        /// or custody is off: the caller releases instead. Main thread.</summary>
        public bool TakeIntoLine(Entity creature, Entity fromCarrier, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !OnCarrier(creature, fromCarrier))
                return false;
            if (!LapAtBottom(creature, baseStation))
                return false;   // a day rider whose lodge is gone, or another skier at a lift that takes no riders: the caller releases it
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            Rider r = Adopted(creature, fromCarrier, baseStation, CustodyState.Line);
            // The day comes back: from the note made at the top, else as at a load (the Leisure aims at the lodge).
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day)
                TakeDayNote(r, d);
            else
                AdoptDay(r);
            m_OnCarrier.Remove(creature);
            if (m_AdoptedSkiers.Remove(creature))
                RejoinParty(r);   // a skier on a run at the load joins its household's party (SkiRiderSystem.PartyLine.cs)
            r.ReadyAt = m_Simulation.frameIndex;   // at the line now: the next line pass lays it out in the corral
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.WaitingAccess);
            m_DirtyLines.Add(baseStation);
            m_Handoffs++;
            return true;
        }

        /// <summary>Releases a skier from its ski carrier the vanilla way (ReleaseRider: the release spot, EngagedInActivity off).
        /// <paramref name="host"/> is the base station whose walk lanes come first (also where a deleted one stood; Null: the nearest
        /// walk lane). False when the rider is not on that carrier (gone or moved: nothing to release). Main thread.</summary>
        public bool ReleaseFromCarrier(Entity creature, Entity carrier, Entity host)
        {
            if (!m_InGame || !OnCarrier(creature, carrier))
                return false;
            // A day skier that ends its day at the run's end (SkiCarrierRules.AtBottom: no lap before the deadline, or no line) goes home
            // from the bottom: it counts as leaving and as released at the end of its day like a rider released at its lodge
            // (`leaving` alone missed them), and past its deadline its visit ends (LeaveNow's rule).
            bool day = m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day;
            m_OnCarrier.Remove(creature);
            Rider r = Adopted(creature, carrier, host, CustodyState.SkiCarrier);
            if (day)
                TakeDayNote(r, d);
            bool endVisit = day && SkiLiftDayRules.AtOrAfter(m_Simulation.frameIndex, d.Deadline);
            ReleaseRider(r, null, endVisit: endVisit);
            if (day)
            {
                m_Leaving++;
                m_LeftDay++;
                m_SkiHome++;
                NoteExit(HomeExit.RunEnd, false);   // no lift base there, or the walk home refused before the corral
            }
            return !EntityManager.HasComponent<CurrentVehicle>(creature);
        }

        /// <summary>The plan spot of a day skier's lodge while it skis (its walk home sets how far it may wander late in the day). False
        /// for a skier with no day note or whose lodge is gone. Read-only. Main thread.</summary>
        internal bool DayLodgeSpot(Entity creature, out float2 spot)
        {
            spot = default;
            if (!m_OnCarrier.TryGetValue(creature, out CarrierDay d) || !d.Day || !Live(d.Lodge) || !EntityManager.HasComponent<Game.Objects.Transform>(d.Lodge))
                return false;
            spot = EntityManager.GetComponentData<Game.Objects.Transform>(d.Lodge).m_Position.xz;
            return true;
        }

        /// <summary>A top transfer may aim at this base station's line: a known lift that takes riders now (running, not held) and is
        /// not closed for riders (Close lift, its area closed). Read-only. Main thread.</summary>
        internal bool TakesTransfer(Entity baseStation) =>
            m_BaseLoop.ContainsKey(baseStation) && AcceptsRiders(baseStation) && (!ClosedForRiders(baseStation) || WaitsAt(baseStation));

        /// <summary>The known lifts (base, top, type index), for the ski carriers' bottom pick and lap estimate.</summary>
        internal void CopyLifts(List<RideLoop> into)
        {
            into.Clear();
            into.AddRange(m_Loops);
        }

        /// <summary>Changes whenever the lift list changed (the chair and tram rider revisions; a rebuild that hands out the same ride
        /// view, such as a watchdog pass with nothing to repair, moves neither).</summary>
        internal int LiftsRevision => unchecked(m_ChairRev * 31 + m_TramRev);

        /// <summary>Where a line forms at this base station (the line anchor's spot): the lead-out's target.</summary>
        internal float3 LineGateOf(Entity baseStation) => AnchorPose(baseStation, SkiCustodyRules.KindLineAnchor).m_Position;

        private bool OnCarrier(Entity creature, Entity carrier)
        {
            EntityManager em = EntityManager;
            return Live(creature) && !m_Riders.ContainsKey(creature) && em.HasComponent<Game.Creatures.Resident>(creature) &&
                   em.HasComponent<CurrentVehicle>(creature) && em.GetComponentData<CurrentVehicle>(creature).m_Vehicle == carrier;
        }

        /// <summary>A table entry for a rider that already sits on <paramref name="vehicle"/> (no boarding: it is seated).</summary>
        private Rider Adopted(Entity creature, Entity vehicle, Entity host, CustodyState state)
        {
            EntityManager em = EntityManager;
            var r = new Rider
            {
                Body = creature, State = state, Vehicle = vehicle, Host = host,
                Citizen = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen,
                Lodge = em.HasComponent<Target>(creature) ? em.GetComponentData<Target>(creature).m_Target : Entity.Null,
                HeldSince = m_Simulation.frameIndex,
            };
            m_Riders[creature] = r;
            m_Load[vehicle] = LoadOf(vehicle) + 1;
            if (state == CustodyState.Line)
                DressAdopted(creature, host);   // into a line: the fallback for a skier the intake did not dress (SkiRiderSystem.Outfits.cs)
            return r;
        }
    }
}
