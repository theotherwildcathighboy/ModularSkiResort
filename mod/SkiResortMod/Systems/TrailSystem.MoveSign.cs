// Trails that change their ski area with the lifts they hang on (SkiResortAttractivenessSystem.TwoAreas.cs picks them, when a
// sign is placed or bulldozed): only the sign of the saved SkiRunBinding changes, the fees and flags stay. No undo step: the sign is a
// building, which Ctrl+Z does not take back.

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>Binds the runs (trails, or run areas of 1.0) and what moves with them (WithTheirGroups) to <paramref name="sign"/>. Returns
        /// how many runs a player sees moved.</summary>
        internal int MoveToSign(List<Entity> runs, Entity sign)
        {
            var all = new HashSet<Entity>();
            var sources = new HashSet<Entity>();
            WithTheirGroups(runs, all, sources);
            int moved = 0;
            foreach (Entity run in all)
            {
                if (Bind(run, sign))
                    moved++;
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

        /// <summary>The trails of one converted network score as one run and move together (<paramref name="all"/>, the runs included), and the old
        /// run area behind a trail goes with it (<paramref name="sources"/>). Both sets are added to.</summary>
        private void WithTheirGroups(List<Entity> runs, HashSet<Entity> all, HashSet<Entity> sources)
        {
            var groups = new HashSet<Entity>();
            for (int i = 0; i < runs.Count; i++)
            {
                all.Add(runs[i]);
                if (!EntityManager.TryGetComponent(runs[i], out SkiTrail t))
                    continue;
                if (t.m_Source != Entity.Null)
                    sources.Add(t.m_Source);
                Entity group = GroupOf(t);
                if (group != Entity.Null)
                    groups.Add(group);
            }
            if (groups.Count == 0)
                return;
            using (NativeArray<Entity> es = m_Trails.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    if (groups.Contains(GroupOf(EntityManager.GetComponentData<SkiTrail>(es[i]))))
                        all.Add(es[i]);
                }
            }
        }

        /// <summary>GroupOf for any run: Null for a run area too.</summary>
        internal Entity NetworkOf(Entity run) => EntityManager.TryGetComponent(run, out SkiTrail t) ? GroupOf(t) : Entity.Null;

        /// <summary>The point the ski area radius is measured from: the middle of a trail's line, the center of a run area.</summary>
        internal bool TryTetherPoint(Entity run, out float2 at)
        {
            if (EntityManager.HasBuffer<SkiTrailPoint>(run))
                return TryMiddle(ShapeOf(run), out at);
            bool area = EntityManager.TryGetComponent(run, out Game.Areas.Geometry g);
            at = area ? g.m_CenterPosition.xz : default;
            return area;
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
