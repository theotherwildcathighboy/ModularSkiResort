// A lift station moved a little joins the same end of its line again. The game takes the station away from the preview of that end node,
// because the node belongs to the station that moves (GenerateNodesSystem :1365-1380). Without an owner the validation tests the line's end
// against the station's own building, and the apply takes the standing node from the station.
// This system gives the preview node the preview station as its owner, as in a first placement. The apply then keeps the owner, or gives it back
// to an end that lost it in a move before 1.2. Only for an end that StationJoinSystem joins (Joins).
// Phase (load-bearing): Modification2B, right after FindOwnersSystem2 (Mod.cs). Writes preview (Temp) entities only, so nothing is saved.
// Engine notes: EngineNotes/StationJoinSystem.md

using System;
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
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class StationMoveNodeSystem : GameSystemBase
    {
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private EntityQuery m_StubQuery;   // preview edges with an owner
        private ErrorLatch m_Error;        // tripped = off until the next load
        private readonly List<StationJoinRules.EndEdge<Entity>> m_AtEnd = new List<StationJoinRules.EndEdge<Entity>>(4);   // TryHolder scratch
        private Entity m_SaidNode;         // the last line end that got a log line
        private int m_PerfSlot;            // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_StubQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Owner>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>());
            RequireForUpdate(m_StubQuery);
            Mod.Log.Info($"{nameof(StationMoveNodeSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_SaidNode = Entity.Null;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationMoveNodeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_PrefabCatalog.IsResolved)
                return;
            try
            {
                Entity marker = m_PrefabCatalog.MarkerEntity;
                if (marker == Entity.Null)
                    return;
                using (NativeArray<Entity> stubs = m_StubQuery.ToEntityArray(Allocator.Temp))
                    for (int i = 0; i < stubs.Length; i++)
                    {
                        if (EntityManager.GetComponentData<PrefabRef>(stubs[i]).m_Prefab != marker)
                            continue;
                        Entity station = EntityManager.GetComponentData<Owner>(stubs[i]).m_Owner;
                        if (!EntityManager.TryGetComponent(station, out Temp moved) || moved.m_Original == Entity.Null ||
                            !EntityManager.TryGetComponent(station, out PrefabRef prefab) || !m_PrefabCatalog.TryGetStation(prefab.m_Prefab, out StationDef def) || def == null ||
                            !EntityManager.TryGetComponent(station, out Game.Objects.Transform at))
                            continue;
                        Edge stub = EntityManager.GetComponentData<Edge>(stubs[i]);
                        bool goes = ((EntityManager.GetComponentData<Temp>(stubs[i]).m_Flags | moved.m_Flags) & TempFlags.Delete) != 0;
                        Keep(stub.m_Start, station, moved.m_Original, marker, goes, def, at);
                        Keep(stub.m_End, station, moved.m_Original, marker, goes, def, at);
                    }
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(StationMoveNodeSystem), " — a lift station with its line cannot be moved by a few meters until the next game load", ex);
            }
        }

        /// <summary>Gives the preview node <paramref name="node"/> the preview station as its owner, when the standing node belongs to the standing
        /// station (StationJoinRules.EndIsStations), is an end that StationJoinSystem joins from the station's new place, and the preview node
        /// has no owner.</summary>
        private void Keep(Entity node, Entity station, Entity standing, Entity marker, bool stubGoes, StationDef def, Game.Objects.Transform at)
        {
            if (!EntityManager.TryGetComponent(node, out Temp temp) || temp.m_Original == Entity.Null)
                return;
            bool owned = EntityManager.TryGetComponent(temp.m_Original, out Owner owner);
            bool holds = StationJoinSystem.TryHolder(EntityManager, marker, temp.m_Original, m_AtEnd, out Entity holder) && holder == standing;
            if (!StationJoinRules.TakesOwner(EntityManager.HasComponent<Owner>(node), (temp.m_Flags & TempFlags.Delete) != 0, stubGoes,
                    StationJoinRules.EndIsStations(owned, owner.m_Owner == standing, holds)) || !EntityManager.TryGetComponent(temp.m_Original, out Node end) ||
                !EntityManager.TryGetComponent(standing, out Game.Objects.Transform was) || !Joins(def, at, was, end.m_Position))
                return;
            EntityManager.AddComponentData(node, new Owner(station));   // perf-sync-ok: one node, only while a station moves along its own line
            if (m_SaidNode == temp.m_Original)
                return;
            m_SaidNode = temp.m_Original;
            Mod.Log.Info($"StationJoin: moved station {SkiLog.Ent(standing)} keeps its line end {SkiLog.Ent(temp.m_Original)}");
        }

        /// <summary>The same reach as StationJoinSystem's join by name, for a station that moves from <paramref name="was"/> to <paramref name="at"/>.</summary>
        private static bool Joins(StationDef def, Game.Objects.Transform at, Game.Objects.Transform was, float3 end) =>
            StationJoinRules.Reaches(StationAlign.StubTip(at.m_Position, at.m_Rotation, def.StubTipLocalZ, def.StubTipLocalX).xz,
                StationAlign.Axis(at.m_Rotation), end.xz, StationJoinRules.Ahead(def, was.m_Position, was.m_Rotation, end.xz)) &&
            StationJoinRules.InReach(at.m_Position.y - end.y, StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ));
    }
}
