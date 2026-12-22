// LodgeWalkSystem - gives the Grand Lodge's front guest area its walk toward the street, so people can reach the lodge.
// Once per load: (1) the prefab's area rows, for lodges placed from now on; (2) the area of each placed lodge with the 1.1.0 shape.
// It rewrites that one area and tags it and the lodge's access markers Updated. The game then rebuilds triangles, lanes and links.
// The markers need their own tag: the game re-links only markers that were linked to the area's old lanes.
// Scheduling (load-bearing): UpdateAt<LodgeWalkSystem>(Modification1). Updated is cleared at the frame's end, and Areas.GeometrySystem
// (2B), AreaConnectionSystem (4B) and WaypointConnectionSystem read it later in the same frame. No anchor to a vanilla system.
// Cost: one query over buildings with areas per load, then nothing.
// Engine notes: EngineNotes/LodgeWalkSystem.md

using System;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LodgeWalkSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_PrefabQuery, m_LodgeQuery;
        private bool m_Pending;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadWrite<SubArea>(), ComponentType.ReadWrite<SubAreaNode>());
            m_LodgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<Game.Areas.SubArea>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            Mod.Log.Info($"{nameof(LodgeWalkSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending = mode == GameMode.Game;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LodgeWalkSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Pending)
                return;
            m_Pending = false;
            try
            {
                int rows = FixPrefabs();
                int seen = FixPlaced(out int repaired);
                Mod.Log.Info($"LodgeWalk: prefab area rows given the walk {rows}; {repaired} of {seen} placed Grand Lodge(s) repaired");
            }
            catch (Exception e)
            {
                m_Error.Fail(nameof(LodgeWalkSystem), " - Grand Lodge walk skipped. Please report this stack", e);
            }
        }

        private bool IsLodge(Entity prefab) =>
            m_PrefabSystem.TryGetPrefab(prefab, out PrefabBase pb) && pb != null && string.Equals(pb.name, LodgeWalkRules.LodgeName, StringComparison.Ordinal);

        /// <summary>The area rows of every loaded Grand Lodge prefab. New nodes go at the end, so no other row's range moves.</summary>
        private int FixPrefabs()
        {
            int done = 0;
            using NativeArray<Entity> prefabs = m_PrefabQuery.ToEntityArray(Allocator.Temp);
            foreach (Entity prefab in prefabs)
            {
                if (!IsLodge(prefab))
                    continue;
                DynamicBuffer<SubArea> areas = EntityManager.GetBuffer<SubArea>(prefab);
                DynamicBuffer<SubAreaNode> nodes = EntityManager.GetBuffer<SubAreaNode>(prefab);
                for (int i = 0; i < areas.Length; i++)
                {
                    SubArea area = areas[i];
                    int count = area.m_NodeRange.y - area.m_NodeRange.x;
                    if (count != 4 || area.m_NodeRange.x < 0 || area.m_NodeRange.y > nodes.Length)
                        continue;
                    float3[] shape = new float3[count];
                    for (int n = 0; n < count; n++)
                        shape[n] = nodes[area.m_NodeRange.x + n].m_Position;
                    if (!LodgeWalkRules.IsCutOffFront(shape))
                        continue;
                    int parentMesh = nodes[area.m_NodeRange.x].m_ParentMesh, start = nodes.Length;
                    foreach (float3 p in LodgeWalkRules.WithWalk(shape[0].y))
                        nodes.Add(new SubAreaNode(p, parentMesh));
                    area.m_NodeRange = new int2(start, nodes.Length);
                    areas[i] = area;
                    done++;
                }
            }
            return done;
        }

        private int FixPlaced(out int repaired)
        {
            repaired = 0;
            int seen = 0;
            using NativeArray<Entity> buildings = m_LodgeQuery.ToEntityArray(Allocator.Temp);
            using var tag = new NativeList<Entity>(16, Allocator.Temp);
            foreach (Entity lodge in buildings)
            {
                if (!IsLodge(EntityManager.GetComponentData<PrefabRef>(lodge).m_Prefab))
                    continue;
                seen++;
                if (!FixAreas(lodge, tag))
                    continue;
                repaired++;
                if (EntityManager.TryGetBuffer(lodge, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                    foreach (Game.Objects.SubObject sub in subs)
                        if (EntityManager.HasComponent<Game.Routes.AccessLane>(sub.m_SubObject))
                            tag.Add(sub.m_SubObject);
            }
            if (tag.Length > 0)
                EntityManager.AddComponent<Updated>(tag.AsArray());   // perf-sync-ok: one batched call, once per load
            return seen;
        }

        private bool FixAreas(Entity lodge, NativeList<Entity> tag)
        {
            Game.Objects.Transform t = EntityManager.GetComponentData<Game.Objects.Transform>(lodge);
            quaternion toLocal = math.inverse(t.m_Rotation);
            bool any = false;
            foreach (Game.Areas.SubArea sub in EntityManager.GetBuffer<Game.Areas.SubArea>(lodge, isReadOnly: true))
            {
                if (!EntityManager.HasComponent<Game.Areas.HangaroundLocation>(sub.m_Area) ||
                    !EntityManager.TryGetBuffer(sub.m_Area, isReadOnly: false, out DynamicBuffer<Game.Areas.Node> nodes) || nodes.Length != 4)
                    continue;
                float3[] shape = new float3[nodes.Length];
                for (int i = 0; i < shape.Length; i++)
                    shape[i] = math.rotate(toLocal, nodes[i].m_Position - t.m_Position);
                if (!LodgeWalkRules.IsCutOffFront(shape))
                    continue;
                float elevation = nodes[0].m_Elevation;
                nodes.Clear();
                foreach (float3 p in LodgeWalkRules.WithWalk(shape[0].y))
                    nodes.Add(new Game.Areas.Node(t.m_Position + math.rotate(t.m_Rotation, p), elevation));
                tag.Add(sub.m_Area);
                any = true;
            }
            return any;
        }
    }
}
