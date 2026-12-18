// TramLampBackfillSystem - tram stations placed before 1.1 keep 16 vanilla park lamps until SubObjectSystem rebuilds their
// sub-objects (it reconciles only on Updated / Deleted, a load stamps nothing).
// Once per load this tags each of OUR tram stations Updated when it owns no SkiPisteFloodlightLow yet, a bounded batch per frame.
// A tagged station gets the floodlights from its prefab rows, so the next load finds them and tags nothing: one-time without a saved
// field. The rebuild is the one a player's move or an upgrade makes: the cabins are rebuilt as sub-objects too, TramShuttleSystem's
// change probe and LiftReconnectSystem already handle that.
// Touches only entities whose prefab is one of the two tram station prefabs. It adds one component (Updated) and never writes
// a Transform, deletes or creates anything itself.
// Scheduling (load-bearing): UpdateAt<TramLampBackfillSystem>(Modification1). The tag must land BEFORE SubObjectSystem (Modification2B)
// in the same frame: Updated is cleared at the frame's end, so a later slot would never be seen by it. No anchor to a vanilla system.
// Cost: a query over the tram stations (a handful), one buffer walk of ~30 sub-objects per station, one rebuild per old station.
// Engine notes: EngineNotes/TramLampBackfillSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TramLampBackfillSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_StationQuery;
        private bool m_Pending, m_Collected;
        private ErrorLatch m_Error;
        private readonly List<Entity> m_Todo = new List<Entity>();
        private readonly Dictionary<Entity, bool> m_IsFloodlight = new Dictionary<Entity, bool>(), m_IsStation = new Dictionary<Entity, bool>();
        private int m_Seen, m_Tagged;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_StationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<Game.Objects.SubObject>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            Mod.Log.Info($"{nameof(TramLampBackfillSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending = mode == GameMode.Game;
            m_Collected = false;
            m_Todo.Clear();
            m_IsFloodlight.Clear();
            m_IsStation.Clear();
            m_Seen = m_Tagged = 0;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TramLampBackfillSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Pending)
                return;
            try
            {
                if (!m_Collected)
                {
                    Collect();
                    m_Collected = true;
                    if (m_Todo.Count == 0)
                    {
                        m_Pending = false;
                        Mod.Log.Info($"TramLampBackfill: {m_Seen} tram station(s) placed, none needs a rebuild; nothing to do");
                        return;
                    }
                }
                int take = TramLampBackfillRules.TakeThisFrame(m_Todo.Count);
                for (int i = 0; i < take; i++)
                {
                    Entity e = m_Todo[m_Todo.Count - 1];
                    m_Todo.RemoveAt(m_Todo.Count - 1);
                    if (EntityManager.Exists(e) && !EntityManager.HasComponent<Updated>(e) && !EntityManager.HasComponent<Deleted>(e))
                    {
                        EntityManager.AddComponent<Updated>(e);
                        m_Tagged++;
                    }
                }
                if (m_Todo.Count == 0)
                {
                    m_Pending = false;
                    Mod.Log.Info($"TramLampBackfill: {m_Tagged} of {m_Seen} tram station(s) tagged Updated so the game rebuilds their lamps (once per load)");
                }
            }
            catch (Exception e)
            {
                m_Pending = false;
                m_Error.Fail(nameof(TramLampBackfillSystem), " - tram lamp backfill skipped. Please report this stack", e);
            }
        }

        /// <summary>Fills m_Todo with the placed tram stations that own no floodlight yet. Stations are found by prefab NAME (cached per prefab entity), so a duplicate load of our prefabs (alias) cannot hide one.</summary>
        private void Collect()
        {
            m_Seen = 0;
            using (NativeArray<Entity> all = m_StationQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(all[i]).m_Prefab;
                    if (!IsStationPrefab(prefab))
                        continue;
                    m_Seen++;
                    bool row = HasFloodlight(prefab);
                    int owned = row ? OwnedFloodlights(all[i]) : 0;
                    if (TramLampBackfillRules.NeedsTag(row, owned))
                        m_Todo.Add(all[i]);
                }
            }
        }

        /// <summary>The prefab's own sub-object rows carry the floodlight.</summary>
        private bool HasFloodlight(Entity stationPrefab)
        {
            if (!EntityManager.TryGetBuffer(stationPrefab, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubObject> rows))
                return false;
            for (int i = 0; i < rows.Length; i++)
                if (IsFloodlight(rows[i].m_Prefab))
                    return true;
            return false;
        }

        /// <summary>Sub-objects the placed station owns today that are floodlights.</summary>
        private int OwnedFloodlights(Entity station)
        {
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Objects.SubObject> subs))
                return 0;
            int n = 0;
            for (int i = 0; i < subs.Length; i++)
            {
                Entity so = subs[i].m_SubObject;
                if (EntityManager.Exists(so) && EntityManager.TryGetComponent(so, out PrefabRef pr) && IsFloodlight(pr.m_Prefab))
                    n++;
            }
            return n;
        }

        private bool IsStationPrefab(Entity prefab)
        {
            if (m_IsStation.TryGetValue(prefab, out bool known))
                return known;
            bool yes = m_PrefabSystem.TryGetPrefab(prefab, out PrefabBase pb) && pb != null && TramLampBackfillRules.IsStationName(pb.name);
            m_IsStation[prefab] = yes;
            return yes;
        }

        private bool IsFloodlight(Entity prefab)
        {
            if (m_IsFloodlight.TryGetValue(prefab, out bool known))
                return known;
            bool yes = m_PrefabSystem.TryGetPrefab(prefab, out PrefabBase pb) && pb != null &&
                       string.Equals(pb.name, TramLampBackfillRules.FloodlightName, StringComparison.Ordinal);
            m_IsFloodlight[prefab] = yes;
            return yes;
        }
    }
}
