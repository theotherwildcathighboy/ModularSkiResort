// 1. A player's power line outlives the station it was wired to. Vanilla keeps the station's stub node for the line without its Owner
// (Game.Objects/SubElementDeleteSystem.cs:125-136), with OUR marker prefab still on it. So an unowned marker node with only foreign edges
// becomes a plain node of that line (TrySwap). A node still on one of our lines stays: a lift line's loose end is part of the workflow.
// 2. Once per load: a lift net node without an owner, on which no edge ends, goes with its tower. Older versions could leave one after a
// station was moved, and its tower blocks a new line (EngineNotes/StationJoinSystem.md). What came with the map (Native) stays.
// Scheduling (load-bearing): UpdateBefore<SkiStubCleanupSystem, SubElementDeleteSystem>(PostTool). So the tags reach the
// Modification phases this frame, and PostTool also runs while paused.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Node = Game.Net.Node;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiStubCleanupSystem : GameSystemBase
    {
        private const int EveryFrames = 60;

        private SkiPrefabCatalogSystem m_Catalog;
        private EntityQuery m_Stubs;
        private EntityQuery m_FreeNodes;   // every net node without an owner that did not come with the map, read once per load
        private bool m_SweepDue;
        private int m_Tick;
        private readonly Dictionary<Entity, DeleteAllRules.Target> m_OurNets = new Dictionary<Entity, DeleteAllRules.Target>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Stubs = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Marker>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_FreeNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Updated>(),
                    ComponentType.ReadOnly<Native>() },
            });
            Mod.Log.Info($"{nameof(SkiStubCleanupSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_SweepDue = mode == GameMode.Game;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiStubCleanupSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (++m_Tick % EveryFrames != 0 || (!m_SweepDue && m_Stubs.IsEmptyIgnoreFilter))
                return;
            if (m_OurNets.Count == 0)
                ResolveOurNets();
            if (m_SweepDue && m_Catalog.IsResolved)
            {
                m_SweepDue = false;
                Sweep();
            }
            using (NativeArray<Entity> stubs = m_Stubs.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < stubs.Length; i++)
                    TrySwap(stubs[i]);
            }
        }

        private void ResolveOurNets()
        {
            foreach (DeleteAllRules.Target t in DeleteAllRules.Targets())
            {
                if (DeleteAllRules.IsNetKind(t.Kind) && m_Catalog.TryGetPrefab(t.TypeName, t.Name, out Entity prefab, out PrefabBase _) && prefab != Entity.Null)
                    m_OurNets[prefab] = t;
            }
        }

        /// <summary>Deletes the leftover lift nodes (DeleteAllRules.NodeIsLeftover). The game deletes a tower with its node.</summary>
        private void Sweep()
        {
            using (NativeArray<Entity> nodes = m_FreeNodes.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_FreeNodes.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var leftovers = new NativeList<Entity>(Allocator.Temp))
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    // The query leaves out owned nodes and the map's own.
                    if (m_OurNets.TryGetValue(prefabs[i].m_Prefab, out DeleteAllRules.Target net) &&
                        DeleteAllRules.NodeIsLeftover(DeleteAllRules.SweepsNodesOf(net), false, false, EndsOn(nodes[i])))
                        leftovers.Add(nodes[i]);
                }
                if (leftovers.Length == 0)
                    return;
                RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, leftovers);
                Mod.Log.Info($"Stub [leftover]: {leftovers.Length} lift tower(s) without a line and without a station deleted, first {SkiLog.Ent(leftovers[0])}");
            }
        }

        /// <summary>How many edges end at the node.</summary>
        private int EndsOn(Entity node)
        {
            DynamicBuffer<ConnectedEdge> edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
            int ends = 0;
            for (int i = 0; i < edges.Length; i++)
                if (EntityManager.TryGetComponent(edges[i].m_Edge, out Edge edge) && DeleteAllRules.EndsAt(edge.m_Start, edge.m_End, node))
                    ends++;
            return ends;
        }

        private void TrySwap(Entity node)
        {
            PrefabRef was = EntityManager.GetComponentData<PrefabRef>(node);
            if (!m_OurNets.ContainsKey(was.m_Prefab) || !EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected))
                return;
            int edges = 0, foreign = 0;
            Entity plain = Entity.Null;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (EntityManager.HasComponent<Deleted>(edge) || !EntityManager.TryGetComponent(edge, out PrefabRef edgePrefab))
                    continue;
                edges++;
                if (!m_OurNets.ContainsKey(edgePrefab.m_Prefab))
                {
                    foreign++;
                    if (plain == Entity.Null)
                        plain = edgePrefab.m_Prefab;
                }
            }
            if (!DeleteAllRules.StubBecomesPlain(edges, foreign) ||
                !EntityManager.TryGetComponent(was.m_Prefab, out NetData oldNet) || !EntityManager.TryGetComponent(plain, out NetData newNet))
                return;

            // Only the components on which the two node archetypes disagree (Marker at least). What the simulation added at run time stays.
            using (NativeArray<ComponentType> oldTypes = oldNet.m_NodeArchetype.GetComponentTypes(Allocator.Temp))
            using (NativeArray<ComponentType> newTypes = newNet.m_NodeArchetype.GetComponentTypes(Allocator.Temp))
            {
                for (int i = 0; i < oldTypes.Length; i++)
                {
                    if (!newTypes.Contains(oldTypes[i]) && EntityManager.HasComponent(node, oldTypes[i]))
                        EntityManager.RemoveComponent(node, oldTypes[i]);
                }
                for (int i = 0; i < newTypes.Length; i++)
                {
                    if (!oldTypes.Contains(newTypes[i]) && !EntityManager.HasComponent(node, newTypes[i]))
                        EntityManager.AddComponent(node, newTypes[i]);
                }
            }
            EntityManager.SetComponentData(node, new PrefabRef(plain));
            AddUpdated(node);
            if (EntityManager.TryGetBuffer(node, true, out connected))
            {
                using (NativeArray<ConnectedEdge> copy = connected.ToNativeArray(Allocator.Temp))
                {
                    for (int i = 0; i < copy.Length; i++)
                        AddUpdated(copy[i].m_Edge);
                }
            }
            Mod.Log.Info($"Stub [plain]: node {node.Index}:{node.Version} of a removed station now belongs to the power line it carries " +
                         $"({foreign} edge(s)); the city no longer needs this mod for it");
        }

        private void AddUpdated(Entity e)
        {
            if (!EntityManager.HasComponent<Updated>(e) && !EntityManager.HasComponent<Deleted>(e))
                EntityManager.AddComponent<Updated>(e);
        }
    }
}
