// SkiRiderSystem, the world pick's read (SkiWorldPickSystem): the riders a player can see, for a click on a cim. Riders in custody
// left the moving search tree (LeaveWalkPlace), so vanilla's raycast never hits one; this list is what the pick tests instead. Visible =
// the body lives and carries no Unspawned (Hide / Show, SkiRiderSystem.Day.cs: a rider on the way, leaving or inside a lodge is hidden).
// Every state of this table counts: on a chair or cabin, held, in line, on a deck seat. The skiers on the slopes are not in it (HandOff
// takes them out): SkiCarrierSystem.Pick.cs has those. Main thread; one pass over the rider table,
// on a click only.

using System.Collections.Generic;
using Game.Common;
using Game.Objects;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>Appends the body of every visible rider (live, not Unspawned, not Deleted). Returns how many riders were read.</summary>
        public int VisibleBodies(List<Entity> into)
        {
            EntityManager em = EntityManager;
            foreach (Rider r in m_Riders.Values)
            {
                if (!Live(r.Body) || em.HasComponent<Unspawned>(r.Body) || em.HasComponent<Deleted>(r.Body))
                    continue;
                into.Add(r.Body);
            }
            return m_Riders.Count;
        }

        /// <summary>The world pose of a body as every position read composes it (vehicle Transform x Relative), for the pick.</summary>
        internal Transform ComposedPose(Entity body) => Compose(EntityManager, body);
    }
}
