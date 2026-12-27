// SkiRiderSystem, the snowboarders on a T-bar: they ride sideways, the front foot uphill, in the boarders' stance of the trails
// (SkiStance). The turn stands in the rider's Relative. SkiRiderComposeSystem leans the body with its board, so both feet stay on it,
// and SkiRiderGearSystem lays the board under the feet. Without the stance's clip a boarder stands as a skier does.

using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public partial class SkiRiderSystem
    {
        private static readonly Rider s_NoRider = new Rider();   // adoption: the rider's row does not exist yet
        private readonly System.Collections.Generic.List<Rider> m_Sideways = new System.Collections.Generic.List<Rider>();

        /// <summary>The turn and the activity of a rider on a carrier of this loop. true = a boarder that rides a T-bar sideways.</summary>
        private bool StandOn(in RideLoop loop, Rider r, Entity citizen, out ActivityType activity, out quaternion turn)
        {
            activity = ActivityOf(loop);
            turn = SeatTurn(loop);
            if (LookOf(loop) != SkiCustodyRules.SeatLook.Bar || r.Patrol || citizen == Entity.Null || !EntityManager.Exists(citizen) ||
                SkiStance.BoardActivity == (byte)ActivityType.None)
                return false;
            byte board = SkiCarrierRules.BoardOf(CitizenHash(citizen));
            if (board == SkiCarrierRules.BoardNone)
                return false;
            activity = SkiStance.ActivityFor(board);
            turn = math.mul(turn, quaternion.RotateY(SkiCarrierRules.BoardYawRad(board, SkiStance.BoardYawDeg)));
            return true;
        }

        /// <summary>The riders on carriers for the draw pass, the sideways boarders last. Returns their number.</summary>
        internal int CopySeated(NativeList<Entity> bodies, NativeList<Entity> vehicles)
        {
            m_Sideways.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Sideways)
                {
                    m_Sideways.Add(r);
                    continue;
                }
                bodies.Add(r.Body);
                vehicles.Add(r.Vehicle);
            }
            foreach (Rider r in m_Sideways)
            {
                bodies.Add(r.Body);
                vehicles.Add(r.Vehicle);
            }
            return m_Sideways.Count;
        }
    }
}
