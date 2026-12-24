// Trails that change their ski area with the lifts they hang on (SkiResortAttractivenessSystem.TwoAreas.cs picks them): only the sign of the
// saved SkiRunBinding changes, the fees and flags stay. No undo step: the sign is a building, which Ctrl+Z does not take back.

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>Binds the runs (trails, or run areas of 1.0) to <paramref name="sign"/>. The trails of one converted network score as one run
        /// and move together, and the old run area behind a trail goes with it. Returns how many runs a player sees moved.</summary>
        internal int MoveToSign(List<Entity> runs, Entity sign)
        {
            int moved = 0;
            var groups = new HashSet<Entity>();
            var sources = new HashSet<Entity>();
            for (int i = 0; i < runs.Count; i++)
            {
                if (!Bind(runs[i], sign))
                    continue;
                moved++;
                if (!EntityManager.TryGetComponent(runs[i], out SkiTrail t))
                    continue;
                if (t.m_Source != Entity.Null)
                    sources.Add(t.m_Source);
                Entity group = GroupOf(t);
                if (group != Entity.Null)
                    groups.Add(group);
            }
            if (groups.Count > 0)
            {
                using (NativeArray<Entity> es = m_Trails.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < es.Length; i++)
                    {
                        if (groups.Contains(GroupOf(EntityManager.GetComponentData<SkiTrail>(es[i]))) && Bind(es[i], sign))
                            moved++;
                    }
                }
            }
            foreach (Entity source in sources)
                Bind(source, sign);
            if (moved > 0)
            {
                Version++;
                m_Ownership.NoteBindingsMoved();
            }
            return moved;
        }

        /// <summary>The converted network a trail scores with (SkiResortAttractivenessSystem.CollectTrailRuns), Null for any other trail.</summary>
        private static Entity GroupOf(in SkiTrail t)
        {
            if ((t.m_Flags & TrailRules.FlagBandPinned) == 0)
                return Entity.Null;
            return t.m_Source != Entity.Null ? t.m_Source : t.m_Link;
        }

        private bool Bind(Entity run, Entity sign)
        {
            if (!EntityManager.TryGetComponent(run, out SkiRunBinding b) || b.m_Gate == sign)
                return false;
            b.m_Gate = sign;
            EntityManager.SetComponentData(run, b);
            return true;
        }
    }
}
