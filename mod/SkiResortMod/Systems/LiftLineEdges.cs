// LiftLineEdges / LiftRopeLanes: two reads the lift systems share on the main thread.
//   LiftLineEdges.At: a node's live lift-line edges (LiftLineToolSystem, TowerLeanSystem).
//   LiftRopeLanes.Curves: an edge's lift rope lanes, the HV utility lanes LaneSystem builds on it (CableLanePrefabs.IsHighVoltage:
//   UtilityTypes.HighVoltageLine, every carrier rope of the four lines; the tram's LV haul rope carries no cabin). LiftTowerFitSystem,
//   TowerLeanSystem and TrainPitchSystem pick their own ends from them.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class LiftLineEdges
    {
        /// <summary>The node's lift-line edges in ConnectedEdge order: not Deleted, not Temp, a lift-line prefab (lines), and with skipOwned
        /// not owned (a station's stub sub-net). types gets each edge's type. False when the node has no ConnectedEdge buffer.</summary>
        public static bool At(EntityManager em, Entity node, IReadOnlyDictionary<Entity, LiftTypeDef> lines, bool skipOwned, List<Entity> edges,
            List<LiftTypeDef> types)
        {
            edges.Clear();
            types.Clear();
            if (!em.TryGetBuffer(node, true, out DynamicBuffer<Game.Net.ConnectedEdge> connected))
                return false;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity e = connected[i].m_Edge;
                if ((skipOwned && em.HasComponent<Owner>(e)) || em.HasComponent<Deleted>(e) || em.HasComponent<Temp>(e) ||
                    !em.TryGetComponent(e, out PrefabRef pr) || !lines.TryGetValue(pr.m_Prefab, out LiftTypeDef def))
                    continue;
                edges.Add(e);
                types.Add(def);
            }
            return true;
        }

        /// <summary>True when every entry of types is the first one (an empty list is uniform).</summary>
        public static bool OneType(List<LiftTypeDef> types)
        {
            for (int i = 1; i < types.Count; i++)
                if (types[i] != types[0])
                    return false;
            return true;
        }
    }

    internal static class LiftRopeLanes
    {
        /// <summary>The edge's lift rope lanes (HV utility lane prefab, with a Curve) in SubLane order into curves. utilityLaneOnly also
        /// requires the lane's Game.Net.UtilityLane component. False when the edge is null or has no SubLane buffer.</summary>
        public static bool Curves(EntityManager em, Entity edge, List<Game.Net.Curve> curves, bool utilityLaneOnly = false)
        {
            curves.Clear();
            if (edge == Entity.Null || !em.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return false;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if ((utilityLaneOnly && !em.HasComponent<Game.Net.UtilityLane>(lane)) || !em.TryGetComponent(lane, out PrefabRef lp) ||
                    !CableLanePrefabs.IsHighVoltage(em, lp.m_Prefab) || !em.TryGetComponent(lane, out Game.Net.Curve c))
                    continue;
                curves.Add(c);
            }
            return true;
        }
    }
}
