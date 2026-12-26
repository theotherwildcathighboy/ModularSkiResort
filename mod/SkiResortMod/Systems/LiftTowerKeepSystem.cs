// The towers of a standing lift line stay when a station joins its end. The game previews the first two spans again then, and
// NodeReductionSystem merges two spans that run nearly straight into one. The first tower was gone after the join.
// This system marks the preview nodes of standing lift line towers as fixed. NodeReductionSystem leaves fixed nodes alone (:1001).
// Phase (load-bearing): Modification2B, before NodeReductionSystem (Mod.cs). Writes preview (Temp) nodes only. The apply does not copy
// the mark to the standing node, so nothing is saved.
// Engine notes: EngineNotes/StationJoinSystem.md

using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftTowerKeepSystem : GameSystemBase
    {
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private EntityQuery m_NodeQuery;   // the nodes NodeReductionSystem looks at, less those with an owner
        private ErrorLatch m_Error;        // tripped = off until the next load
        private int m_PerfSlot;            // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_NodeQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Fixed>(), ComponentType.Exclude<Owner>());
            RequireForUpdate(m_NodeQuery);
            Mod.Log.Info($"{nameof(LiftTowerKeepSystem)} created");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftTowerKeepSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_PrefabCatalog.IsResolved)
                return;
            try
            {
                IReadOnlyDictionary<Entity, LiftTypeDef> lines = m_PrefabCatalog.LiftLineTypes;
                using (NativeArray<Entity> nodes = m_NodeQuery.ToEntityArray(Allocator.Temp))
                using (NativeArray<PrefabRef> prefabs = m_NodeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                using (NativeArray<Temp> temps = m_NodeQuery.ToComponentDataArray<Temp>(Allocator.Temp))
                using (var keep = new NativeList<Entity>(nodes.Length, Allocator.Temp))
                {
                    for (int i = 0; i < nodes.Length; i++)
                        if (StationJoinRules.KeepsTower(lines.ContainsKey(prefabs[i].m_Prefab), temps[i].m_Original != Entity.Null,
                                (temps[i].m_Flags & (TempFlags.Delete | TempFlags.Replace)) != 0))
                            keep.Add(nodes[i]);
                    if (keep.Length > 0)
                        EntityManager.AddComponent<Fixed>(keep.AsArray());   // perf-sync-ok: one batched call, only while a tool previews a lift line
                }
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(LiftTowerKeepSystem), " — a station placed at a line's end can remove the first tower until the next game load", ex);
            }
        }
    }
}
