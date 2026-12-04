// The ski carriers' side of the custody core (1.1 S1a): the two ways a skier comes back from SkiCarrierSystem into L1's hands, and the
// read-only lift views S1a needs. Its own file so S1a adds to L1's class without editing SkiRiderSystem.cs (PLAN-1.1 S1a: "the handoffs
// use L1's interface"). Both handbacks take a rider that sits on a ski carrier (CurrentVehicle = that carrier) and is in no table:
//   TakeIntoLine        the rider joins the line anchor of a base station (one Set, WaitingAccess), then boards like any line rider.
//   ReleaseFromCarrier  the vanilla release at the release spot (the station's walk lanes, else the nearest walk lane, else the composed
//                       pose on the terrain), EngagedInActivity removed. Works while L1 is switched off for the load (m_Disabled): a
//                       release must never depend on the rest of custody running.

using System.Collections.Generic;
using Game.Common;
using Game.Creatures;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>Puts a skier from its ski carrier into the line of <paramref name="baseStation"/>'s lift (one Set onto the line anchor,
        /// WaitingAccess). False when the station has no lift of ours, the anchor prefab is not ready, the rider is not on that carrier
        /// or custody is off: the caller releases instead. Main thread.</summary>
        public bool TakeIntoLine(Entity creature, Entity fromCarrier, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !OnCarrier(creature, fromCarrier))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            Rider r = Adopted(creature, fromCarrier, baseStation, CustodyState.Line);
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.WaitingAccess);
            m_Handoffs++;
            return true;
        }

        /// <summary>Releases a skier from its ski carrier the vanilla way (ReleaseRider: the release spot, EngagedInActivity off).
        /// <paramref name="host"/> is the base station whose walk lanes come first (W14: also where a deleted one stood; Null: the nearest
        /// walk lane). False when the rider is not on that carrier (gone or moved: nothing to release). Main thread.</summary>
        public bool ReleaseFromCarrier(Entity creature, Entity carrier, Entity host)
        {
            if (!m_InGame || !OnCarrier(creature, carrier))
                return false;
            Rider r = Adopted(creature, carrier, host, CustodyState.SkiCarrier);
            ReleaseRider(r, null);
            return !EntityManager.HasComponent<CurrentVehicle>(creature);
        }

        /// <summary>The known lifts (base, top, type index), for the ski carriers' bottom pick and lap estimate.</summary>
        internal void CopyLifts(List<RideLoop> into)
        {
            into.Clear();
            into.AddRange(m_Loops);
        }

        /// <summary>Changes whenever the lift list was rebuilt (the chair and tram rider revisions).</summary>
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
            return r;
        }
    }
}
