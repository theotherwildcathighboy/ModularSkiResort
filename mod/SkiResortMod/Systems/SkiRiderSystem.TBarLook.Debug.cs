#if SKI_DEV
// Dev builds only (SKI_DEV, SkiResortMod.csproj): the published Release DLL does not contain this file.
// The two custody calls of the T-bar look test (TBarLookSystem.Debug.cs): its riders board and leave the way every rider of ours does
// (Board, ReleaseFromCarrier), so the winter outfit, the exit flags, the lane buffers and the walker reset are the working ones.

using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>Seats a walking resident on a carrier of the look test, at a fixed place in the carrier's frame. The rider is not in this
        /// system's table afterwards (as a skier on its ski carrier): nothing of the lift day touches it. False when it cannot be
        /// seated. Modification4B, main thread.</summary>
        internal bool LookSeat(Entity creature, Entity carrier, float3 pos, quaternion rot, ActivityType activity)
        {
            if (!m_InGame || m_Disabled || !CanSeat(creature) || !Live(carrier))
                return false;
            var r = new Rider { Body = creature, State = CustodyState.SkiCarrier, Vehicle = carrier };
            Board(r, carrier, pos, activity);
            Relative rel = EntityManager.GetComponentData<Relative>(creature);
            rel.m_Rotation = rot;
            EntityManager.SetComponentData(creature, rel);
            Forget(r);
            return true;
        }

        /// <summary>Releases a rider of the look test the vanilla way (the nearest walk lane, else on the terrain). True when it no longer sits
        /// on <paramref name="carrier"/>, also when the game took it meanwhile.</summary>
        internal bool LookRelease(Entity creature, Entity carrier) =>
            !OnCarrier(creature, carrier) || ReleaseFromCarrier(creature, carrier, Entity.Null);
    }
}
#endif
