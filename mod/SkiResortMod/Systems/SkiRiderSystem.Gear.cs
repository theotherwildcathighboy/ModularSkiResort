// SkiRiderSystem.Gear.cs: which riders in custody wear their gear off the runs, for SkiRiderGearSystem (RiderGearRules.ModeFor):
// a visible rider on a fixed-grip or detachable chair, a visible rider standing in a lift line; never in a cabin or the tram, on the hold
// anchor, on a lunch seat, hidden, leaving, or at a lift closed for the season. Main thread.

using System.Collections.Generic;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>A rider that wears gear now (SkiRiderSystem.CopyGearRiders).</summary>
    internal struct GearRider
    {
        public Entity Body, Vehicle, Citizen;
        public byte Mode;     // RiderGearRules.Mode*
        public bool Patrol;   // a patroller skis
    }

    public sealed partial class SkiRiderSystem
    {
        /// <summary>Every rider that wears gear now (the full check: the season and leaving included), appended to <paramref name="into"/>.</summary>
        internal void CopyGearRiders(List<GearRider> into)
        {
            foreach (KeyValuePair<Entity, Rider> kv in m_Riders)
            {
                Rider r = kv.Value;
                byte mode = GearModeOf(r, true);
                if (mode != RiderGearRules.ModeNone)
                    into.Add(new GearRider { Body = r.Body, Vehicle = r.Vehicle, Citizen = r.Citizen, Mode = mode, Patrol = r.Patrol });
            }
        }

        /// <summary>The per-frame check of a rider that wears gear: the mode it would wear now on <paramref name="vehicle"/> (ModeNone once it
        /// left custody, that carrier or anchor, or went hidden). The season and leaving are left to CopyGearRiders' pass.</summary>
        internal byte GearModeNow(Entity body, Entity vehicle)
        {
            if (!m_Riders.TryGetValue(body, out Rider r) || r.Vehicle != vehicle)
                return RiderGearRules.ModeNone;
            return GearModeOf(r, false);
        }

        /// <summary>The full check of one rider (CopyGearRiders' rule): false when it wears no gear now.</summary>
        internal bool GearRiderOf(Entity body, out GearRider rider)
        {
            rider = default;
            if (!m_Riders.TryGetValue(body, out Rider r))
                return false;
            byte mode = GearModeOf(r, true);
            if (mode == RiderGearRules.ModeNone)
                return false;
            rider = new GearRider { Body = r.Body, Vehicle = r.Vehicle, Citizen = r.Citizen, Mode = mode, Patrol = r.Patrol };
            return true;
        }

        private byte GearModeOf(Rider r, bool full)
        {
            EntityManager em = EntityManager;
            Entity body = r.Body;
            // the body sits on this very carrier or anchor (a boot walk's ski carrier holds it otherwise) and is drawn
            if (!em.Exists(body) || em.HasComponent<Deleted>(body) || !em.HasComponent<CurrentVehicle>(body) ||
                em.GetComponentData<CurrentVehicle>(body).m_Vehicle != r.Vehicle || !em.HasComponent<Relative>(body))
                return RiderGearRules.ModeNone;
            bool hidden = em.HasComponent<Unspawned>(body);
            if (r.State == CustodyState.Chair)
            {
                if (!m_VehicleLoop.TryGetValue(r.Vehicle, out int l) || l < 0 || l >= m_Loops.Count)
                    return RiderGearRules.ModeNone;
                RideLoop loop = m_Loops[l];
                byte kind = KindOf(loop);
                if (kind != SkiCustodyRules.KindChair)
                    return RiderGearRules.ModeNone;
                string id = loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[loop.TypeIndex].Id : null;
                return RiderGearRules.ModeFor(kind, id, hidden, full && SeasonClosedAt(loop), false);
            }
            if (r.State == CustodyState.Line)
                return RiderGearRules.ModeFor(SkiCustodyRules.KindLineAnchor, null, hidden, full && SeasonClosedStation(r.Host), r.Leaving);
            return RiderGearRules.ModeNone;
        }
    }
}
