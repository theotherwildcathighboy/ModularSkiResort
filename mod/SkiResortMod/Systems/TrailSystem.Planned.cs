// TrailSystem, the Resort Planner's trails. The planner (QuickRunsToolSystem, ToolUpdate) queues one Planned request
// per trail of a build chunk; this system applies them at its PostTool update, like every other trail request (no entity is made from the
// tool's phase or from UIUpdate):
//   * CreatePlanned: the ordinary Create (the trail rules' refusal, the fee by plan area charged now into m_Paid, the sign link, a name of
//     the pool, the rules stamp), WITHOUT a trail-tool undo step and WITHOUT a trail-tool notice (the planner's batch has its own Undo and
//     its own notice line). The made entity (or Null for a refusal) goes into the outbox under the planner's tag.
//   * TakePlanned: the planner collects the outbox the frame after.
//   * The planner's Undo: RequestDeleteNoUndo (refund, no tool step), then RequestStandTrees. Requests apply in order: the trails are gone by then.
// The outbox is cleared at load (OnGameLoadingComplete clears the requests; a planner build never spans a load: the tool closes).

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSystem
    {
        /// <summary>One planned trail made (or refused: Entity.Null) for the planner's tag.</summary>
        internal struct PlannedOut
        {
            public int Tag;
            public Entity Trail;
            public int Fee;
        }

        private readonly List<PlannedOut> m_PlannedOut = new List<PlannedOut>();
        private bool m_QuietNotices;

        /// <summary>Queues one planner trail. <paramref name="tag"/> comes back with the entity in TakePlanned.</summary>
        internal void RequestPlanned(TrailShape shape, byte kind, int flags, int tag, string source)
        {
            m_Requests.Add(new Request { Op = Op.Planned, Shape = shape, Kind = kind, Flags = flags, Index = tag, Source = source });
        }

        /// <summary>Queues the return of felled trees (StandTreesUp). Queue it after the deletes of the trails that felled them.</summary>
        internal void RequestStandTrees(List<FelledTree> felled, string source)
        {
            if (felled.Count > 0)
                m_Requests.Add(new Request { Op = Op.StandTrees, Trees = felled, Source = source });
        }

        /// <summary>Planned requests still waiting for this system's update.</summary>
        internal int PendingPlanned
        {
            get
            {
                int n = 0;
                foreach (Request r in m_Requests)
                    if (r.Op == Op.Planned)
                        n++;
                return n;
            }
        }

        /// <summary>Moves every made (or refused) planned trail into <paramref name="into"/> and clears the outbox.</summary>
        internal void TakePlanned(List<PlannedOut> into)
        {
            into.AddRange(m_PlannedOut);
            m_PlannedOut.Clear();
        }

        private void CreatePlanned(Request r)
        {
            Entity e;
            int fee = TrailRules.Fee(r.Kind, r.Flags, r.Shape != null && r.Shape.Count >= 2 ? TrailRules.AreaM2(r.Shape) : 0f);
            m_QuietNotices = true;
            try
            {
                e = Create(r.Shape, r.Kind, r.Flags, r.Source, false);
            }
            finally
            {
                m_QuietNotices = false;
            }
            m_PlannedOut.Add(new PlannedOut { Tag = r.Index, Trail = e, Fee = e == Entity.Null ? 0 : fee });
        }
    }
}
