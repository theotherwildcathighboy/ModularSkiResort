// SkiCarrierSystem, the world pick's read (SkiWorldPickSystem): the skiers on the slopes a player can see. SkiRiderSystem forgets a rider
// at the top of the lift (HandOff), so its VisibleBodies never holds one of them. The move job keeps each skier's last places
// (WorldPickRules.PickTrail, one per 0.1 s of real time), because a hand clicks where the skier was. Main thread, on a click only.

using System.Collections.Generic;
using Game.Common;
using Game.Objects;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        /// <summary>Real seconds, the clock of the skiers' last places. It runs in a paused game too.</summary>
        internal static float PickClock => UnityEngine.Time.realtimeSinceStartup;

        /// <summary>Appends every visible skier: its body, its drawn pose and its last places. Returns how many skiers were read.</summary>
        internal int SkiersForPick(List<Entity> bodies, List<WorldPickRules.Target> targets)
        {
            m_Job.Complete();
            EntityManager em = EntityManager;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Hidden != 0 || (c.Flags & (FlagGone | FlagLost)) != 0 || !em.Exists(c.Body) || em.HasComponent<Unspawned>(c.Body) ||
                    em.HasComponent<Deleted>(c.Body))
                    continue;
                bodies.Add(c.Body);
                targets?.Add(new WorldPickRules.Target { Feet = c.LastPos, Up = c.LastUp, Skier = true, Trail = c.Trail });
            }
            return m_States.Length;
        }

        /// <summary>The bodies alone (bridge op worldpick, reflection).</summary>
        public int VisibleSkiers(List<Entity> into) => SkiersForPick(into, null);
    }
}
