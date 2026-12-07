// The custody side of avalanche injuries (1.1 r21/avaworld, HazardWorldRules "Caught" / "Injure", research B5 "the custody-safe recipe").
// A daytime slide (SkiHazardSystem.Daytime.cs) hands SkiCarrierSystem a catch request; the carrier system picks the skiers in the corridor
// and calls ReleaseHurt here, in its own frame (Modification4B, after this system). ReleaseHurt is the custody core's normal release
// (ReleaseRider: the spot ladder of the host's walk lanes, EngagedInActivity off, the walker reset) with the patrol building or the base
// station as the spot host, so the rider stands at the base of the mountain, never mid-slope. The day ends (the visit's Leisure goes, as at
// a run's end past the deadline). THEN the released creature goes to SkiHurtSystem, which adds vanilla's injury in a LATER frame, once the
// creature sits in no vehicle and in no custody table (HazardWorldRules.Injure). The order release -> injure is the gate INJUREORDER
// (tools/check-custody.js): SkiHurtSystem.NoteReleased is called only from this file, after ReleaseRider in the same method.

using Game.Creatures;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private int m_HurtReleased, m_HurtRefused;

        /// <summary>A skier caught by a daytime slide: released from its ski carrier the custody core's way at <paramref name="spotHost"/>'s
        /// walk lanes (the patrol building or the base station; <paramref name="baseStation"/> is the base lane of the no-lane rule), its day
        /// ended, then handed to SkiHurtSystem for the vanilla injury a frame later. False when the rider is not on that carrier, the spot
        /// host is gone (never a release mid-slope: the caller leaves the skier skiing) or it is still in a vehicle after the release. Main
        /// thread, SkiCarrierSystem's frame.</summary>
        internal bool ReleaseHurt(Entity creature, Entity carrier, Entity spotHost, Entity baseStation)
        {
            if (!m_InGame || !OnCarrier(creature, carrier) || spotHost == Entity.Null || !Live(spotHost))
            {
                m_HurtRefused++;
                return false;
            }
            bool day = m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day;
            m_OnCarrier.Remove(creature);
            Rider r = Adopted(creature, carrier, Live(baseStation) ? baseStation : spotHost, CustodyState.SkiCarrier);
            if (day)
            {
                r.Day = true;
                r.Lodge = d.Lodge;
                r.Deadline = d.Deadline;
            }
            Entity citizen = r.Citizen;
            ReleaseRider(r, "caught by an avalanche", spotHost: spotHost, endVisit: day);
            if (day)
            {
                m_Leaving++;
                m_LeftDay++;
            }
            if (EntityManager.HasComponent<CurrentVehicle>(creature))
            {
                m_HurtRefused++;
                return false;   // the release did not take: no injury on a rider in a vehicle (research B5)
            }
            m_HurtReleased++;
            SkiHurtSystem.Current?.NoteReleased(creature, citizen, m_Simulation.frameIndex);   // after ReleaseRider (gate INJUREORDER)
            return true;
        }

        /// <summary>The creature is in a custody table of ours (a line, a chair, a holding spot, a lunch seat): no injury while it is.</summary>
        internal bool InCustodyTable(Entity creature) => m_Riders.ContainsKey(creature);

        /// <summary>The hurt counters for the bridge and the day line.</summary>
        internal string HurtCountsJson() => $"\"hurtReleased\":{m_HurtReleased},\"hurtRefused\":{m_HurtRefused}";
    }
}
