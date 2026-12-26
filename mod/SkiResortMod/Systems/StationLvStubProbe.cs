// The LV stub and the supply of one base station, read on the main thread: the stub's curve, its wire (StationLvRule.Classify) and
// where the power comes from (StationLvRule.Supply). Every reader of a base station's supply asks here (TrySupply).
// The stub = the station's own LV sub-net (Owner == station, net prefab ElectricityConnectionData.m_Voltage Low,
// Game.Prefabs/ElectricityConnection.cs:13). A foreign LV edge at a stub node = AtNode (a road too: they carry LV); a foreign LV node in the stub edge's
// ConnectedNode buffer (a wire end local-connected onto its middle) = MidStub (the why: the StationLvRule.cs header).
// Reads only: a few component reads per station.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public static class StationLvStubProbe
    {
        /// <summary>The station's supply. False (None) when it has no LV stub edge (a top station).</summary>
        public static bool TrySupply(EntityManager em, Entity station, out StationSupply supply)
        {
            return TrySupply(em, station, out _, out supply, out _, out _, out _);
        }

        /// <summary>The station's supply, and whether what joins its stub is a road only: a street that touches the stub gives power as a wire
        /// does, but the player looks for no wire there.</summary>
        public static bool TrySupply(EntityManager em, Entity station, out StationSupply supply, out bool stubRoad)
        {
            bool found = TryProbe(em, station, out _, out LvStubWire wire, out int atNode, out int mid, out int roads);
            supply = found ? StationLvRule.Supply(wire, RoadCarries(em, station)) : StationSupply.None;
            stubRoad = roads > 0 && roads == atNode + mid;
            return found;
        }

        /// <summary>The station's supply with its stub's curve and wire counts (TryProbe).</summary>
        public static bool TrySupply(EntityManager em, Entity station, out Bezier4x3 curve, out StationSupply supply, out LvStubWire wire,
                                     out int atNode, out int mid)
        {
            bool found = TryProbe(em, station, out curve, out wire, out atNode, out mid, out _);
            supply = found ? StationLvRule.Supply(wire, RoadCarries(em, station)) : StationSupply.None;
            return found;
        }

        /// <summary>The building's road edge is in the electricity graph (DispatchElectricitySystem reads a building without its own connection
        /// from there). Vanilla looks for it up to 8.4 m from the lot front (RoadConnectionSystem.cs, FindRoadConnection). A placing ghost has
        /// one too.</summary>
        public static bool RoadCarries(EntityManager em, Entity building)
        {
            return em.TryGetComponent(building, out Building b) && b.m_RoadEdge != Entity.Null && em.Exists(b.m_RoadEdge) &&
                   !em.HasComponent<Deleted>(b.m_RoadEdge) && em.HasComponent<ElectricityNodeConnection>(b.m_RoadEdge);
        }

        /// <summary>The station's LV stub: <paramref name="curve"/> is its first LV stub edge's curve (world), and the wire state with
        /// its counts (<paramref name="roads"/>: how many of them are roads). False when the station has no LV stub edge (a top station, or a station not built yet).</summary>
        public static bool TryProbe(EntityManager em, Entity station, out Bezier4x3 curve, out LvStubWire wire, out int atNode, out int mid,
                                    out int roads)
        {
            curve = default;
            wire = LvStubWire.None;
            atNode = mid = roads = 0;
            if (!em.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> buffer))
                return false;
            // Copy first: a buffer handle must not be held across other EntityManager reads.
            var subNets = new List<Entity>(buffer.Length);
            for (int i = 0; i < buffer.Length; i++)
                subNets.Add(buffer[i].m_SubNet);
            bool found = false;
            for (int i = 0; i < subNets.Count; i++)
            {
                Entity sub = subNets[i];
                if (!IsLv(em, sub))
                    continue;
                if (em.HasComponent<Edge>(sub))
                {
                    if (!found && em.TryGetComponent(sub, out Curve c))
                    {
                        curve = c.m_Bezier;
                        found = true;
                    }
                    if (!em.TryGetBuffer(sub, isReadOnly: true, out DynamicBuffer<ConnectedNode> nodes))
                        continue;
                    var list = new List<Entity>(nodes.Length);
                    for (int k = 0; k < nodes.Length; k++)
                        list.Add(nodes[k].m_Node);
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (!OwnedBy(em, list[k], station) && IsLv(em, list[k]))
                        {
                            mid++;
                            roads += IsRoad(em, list[k]);
                        }
                    }
                }
                else if (em.TryGetBuffer(sub, isReadOnly: true, out DynamicBuffer<ConnectedEdge> edges))
                {
                    var list = new List<Entity>(edges.Length);
                    for (int k = 0; k < edges.Length; k++)
                        list.Add(edges[k].m_Edge);
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (!OwnedBy(em, list[k], station) && IsLv(em, list[k]))
                        {
                            atNode++;
                            roads += IsRoad(em, list[k]);
                        }
                    }
                }
            }
            mid += MidStationSystem.IsFed(em, station) ? 1 : 0;   // the lower lift of a mid station feeds the stub as a wire does
            wire = StationLvRule.Classify(atNode, mid);
            return found;
        }

        private static bool IsLv(EntityManager em, Entity net)
        {
            return em.TryGetComponent(net, out PrefabRef pr) &&
                   em.TryGetComponent(pr.m_Prefab, out ElectricityConnectionData c) &&
                   c.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low &&
                   !em.HasComponent<Deleted>(net) && !em.HasComponent<Temp>(net);
        }

        private static int IsRoad(EntityManager em, Entity net) => em.HasComponent<RoadData>(em.GetComponentData<PrefabRef>(net).m_Prefab) ? 1 : 0;

        private static bool OwnedBy(EntityManager em, Entity net, Entity station)
        {
            return em.TryGetComponent(net, out Owner owner) && owner.m_Owner == station;
        }
    }
}
