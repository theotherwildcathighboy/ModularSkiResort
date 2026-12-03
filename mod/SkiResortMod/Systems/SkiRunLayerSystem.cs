// SkiRunLayerSystem: the run draw order on game 1.7 (1.0.5 hotfix, AUDIT row 6; decompile 1.7.0f1).
//
// Why: 1.7 tiers the area renderer. AreaBatchSystem.GetRendererPriority (AreaBatchSystem.cs:2309-2336) clamps the authored
// RenderedArea.m_RendererPriority to [-199, -1] and offsets it by the area's SurfaceLayer: Above +0, None (Default) -200, Below -400.
// An Owner area always takes the Default tier. The tier is picked per area in PassedCulling (:759-797) from its SurfaceLayerData.
// Our authored 10 / 11 / 12 (natural + groomed / snowmaking + cat track / night) all clamp to -1, so the order between run types is
// lost. The vanilla area tool stamps SurfaceLayer.Below (AreaToolSystem.cs:2866, :1584-1587); our emits and old saves get None
// (SurfacePrefab archetype default, SurfacePrefab.cs:22; RequiredComponentSystem.cs:1348-1350 adds it to old saves). So runs mixed
// tiers: a hand-drawn run went under older runs and under building lot surfaces.
// 1.6.4 look: every run above every vanilla surface (vanilla authors -100..-95, the golf fairway 1), cat track over runs, snowmaking
// over groomed, night over snowmaking.
//
// What:
// 1. Priorities: before AreaBatchSystem builds a prefab's batches (UpdatePrefabs, :2186-2258, once per prefab Created), the managed
//    RenderedArea.m_RendererPriority of our run prefabs is set to the distinct negatives in Order (inside the clamp, order kept, -1 left
//    for others). Runs in PreCulling BEFORE AreaBatchSystem, so the write lands in the same update that builds the batch. One
//    "RunLayer [priority]" line per load reads the built Above batch back (AreaBatchSystem.GetAreaBatch rendererPriority) as proof.
// 2. Layer: every run / cat track area (not Owner) is SurfaceLayer.Above. New and changed areas (Created / Updated, Temp previews
//    included) are set here, before AreaBatchSystem culls them this frame (its update query is Updated / Deleted, :1603-1612, and
//    PassedCulling reads the layer then). The cat track needs this path: GenerateAreasSystem copies a definition's layer only for an
//    AreaType.Surface prefab (GenerateAreasSystem.cs:291-294) and the cat track is forged to Space (SkiRunAreaTypeSystem).
// 3. Old saves: SkiRunLayerMigrationSystem sets the layer once per load in Deserialize, right after RequiredComponentSystem has added
//    SurfaceLayerData, before any culling. SurfaceLayerData is vanilla's own serialized component: no SaveLayouts entry, no new data.
//    A save written with this build loads the same; a save loaded without the mod drops the runs with their prefabs anyway.
// The vanilla area tool still shows its Above / Below toggle for our runs; the layer is forced to Above either way (1.0.4 had no
// toggle and drew runs on top).
// Log discipline: "RunLayer [priority]" once per load (or a WARN when the batch did not take the value), "RunLayer [migrate]" once per
// load, "RunLayer [set]" first SetLogMax per load plus the per-load count in Describe(). An exception disables the system until the next
// load with one "!!!" line.
// Mod.cs: UpdateBefore<SkiRunLayerSystem, AreaBatchSystem>(PreCulling); UpdateAfter<SkiRunLayerMigrationSystem,
// RequiredComponentSystem>(Deserialize).

using System;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>The run prefabs and their draw order (pure data, shared by both systems).</summary>
    internal static class SkiRunLayerRules
    {
        /// <summary>The layer every run and cat track area takes (the 1.6.4 look: over every vanilla surface).</summary>
        public const SurfaceLayer RunLayer = SurfaceLayer.Above;

        /// <summary>Authored priorities in the Above tier (clamped to [-199, -1] by AreaBatchSystem.cs:2329). Higher draws on top. The
        /// 1.6.4 values were natural / groomed 10, snowmaking 11, cat track 11, night 12. The snowmaking / cat track tie becomes cat
        /// track on top (the cat track crosses every run type, cat-track-run.md). -1 stays free for other surfaces.</summary>
        public static readonly (string Name, int Priority)[] Order =
        {
            (SkiCatalog.Names.RunNatural, -5),
            (SkiCatalog.Names.RunGroomed, -5),
            (SkiCatalog.Names.RunSnowmaking, -4),
            (SkiCatalog.Names.RunNight, -3),
            (SkiCatalog.Names.RunCatTrack, -2),
        };

        /// <summary>Resolves the run prefabs (Entity.Null for a missing one). PrefabSystem only, valid in any phase after the prefabs load.
        /// The run surfaces are Editor-saved (version 1), so their ids carry an asset hash (PrefabID.cs:15-36) and the name-only key
        /// misses them on the pack and on a dev world alike (PIPELINE.md "Code mod: finding our prefabs by name"); the scan over
        /// surfacePrefabs (PrefabData + SurfaceData) by name finds them. In-game proof 2026-12-02: without the scan, 0 runs were found
        /// on the 1.0.4 pack.</summary>
        public static Entity[] Resolve(PrefabSystem prefabs, EntityQuery surfacePrefabs, out SurfacePrefab[] bases)
        {
            var entities = new Entity[Order.Length];
            bases = new SurfacePrefab[Order.Length];
            int missing = 0;
            for (int i = 0; i < Order.Length; i++)
            {
                if (prefabs.TryGetPrefab(new PrefabID(nameof(SurfacePrefab), Order[i].Name), out PrefabBase p) && p is SurfacePrefab s &&
                    prefabs.TryGetEntity(s, out Entity e))
                {
                    entities[i] = e;
                    bases[i] = s;
                }
                else
                    missing++;
            }
            if (missing == 0)
                return entities;
            using (NativeArray<Entity> candidates = surfacePrefabs.ToEntityArray(Allocator.Temp))
            {
                for (int c = 0; c < candidates.Length && missing > 0; c++)
                {
                    string name = prefabs.GetPrefabName(candidates[c]);
                    for (int i = 0; i < Order.Length; i++)
                    {
                        if (entities[i] != Entity.Null || name != Order[i].Name)
                            continue;
                        if (prefabs.TryGetPrefab(candidates[c], out PrefabBase scanned) && scanned is SurfacePrefab ss)
                        {
                            entities[i] = candidates[c];
                            bases[i] = ss;
                            missing--;
                        }
                        break;
                    }
                }
            }
            return entities;
        }

        /// <summary>The query Resolve scans when the PrefabID path misses.</summary>
        public static EntityQuery SurfacePrefabQuery(ComponentSystemBase system) =>
            system.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<SurfaceData>());

        /// <summary>Index of prefab in entities, -1 when not a run prefab.</summary>
        public static int IndexOf(Entity[] entities, Entity prefab)
        {
            if (prefab == Entity.Null)
                return -1;
            for (int i = 0; i < entities.Length; i++)
                if (entities[i] == prefab)
                    return i;
            return -1;
        }
    }

    public sealed partial class SkiRunLayerSystem : GameSystemBase
    {
        /// <summary>"RunLayer [set]" lines per load. The rest are counted.</summary>
        public const int SetLogMax = 6;

        private PrefabSystem m_PrefabSystem;
        private AreaBatchSystem m_AreaBatch;
        private EntityQuery m_ChangedQuery;
        private EntityQuery m_SurfacePrefabs;
        private Entity[] m_Prefabs;
        private SurfacePrefab[] m_Bases;
        private bool m_PrioritiesWritten;
        private bool m_Verified;
        private bool m_Disabled;
        private int m_SetLogs;

        /// <summary>Areas set to Above by the per-frame path since the load (bridge / tests).</summary>
        internal int SetThisLoad { get; private set; }
        /// <summary>The last "[priority]" verdict (bridge / tests).</summary>
        internal string PriorityState { get; private set; } = "not checked";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SurfacePrefabs = SkiRunLayerRules.SurfacePrefabQuery(this);
            m_AreaBatch = World.GetOrCreateSystemManaged<AreaBatchSystem>();
            m_ChangedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<SurfaceLayerData>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>() },
            });
            Mod.Log.Info("RunLayer: system created (runs and cat tracks draw in the Above surface layer with distinct priorities, game 1.7)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            m_Verified = false;
            m_SetLogs = 0;
            SetThisLoad = 0;
        }

        internal string Describe()
        {
            return $"RunLayer: priorities {(m_PrioritiesWritten ? "written" : "pending")}, {PriorityState}; set this load {SetThisLoad}" +
                   (m_Disabled ? " (DISABLED after an exception)" : "");
        }

        protected override void OnUpdate()
        {
            if (m_Disabled)
                return;
            try
            {
                if (!m_PrioritiesWritten)
                    WritePriorities();
                if (!m_ChangedQuery.IsEmptyIgnoreFilter)
                    SetLayers();
                if (!m_Verified && m_PrioritiesWritten)
                    Verify();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! RunLayer EXCEPTION — run draw order not enforced until the next load:\n{e}");
            }
        }

        /// <summary>Sets the authored priorities on the managed RenderedArea of each run prefab. Done once all five resolve (prefab objects
        /// live for the session).</summary>
        private void WritePriorities()
        {
            m_Prefabs = SkiRunLayerRules.Resolve(m_PrefabSystem, m_SurfacePrefabs, out m_Bases);
            int found = 0;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < m_Prefabs.Length; i++)
            {
                if (m_Bases[i] == null)
                    continue;
                found++;
                RenderedArea r = m_Bases[i].GetComponent<RenderedArea>();
                if (r == null)
                    continue;
                int want = SkiRunLayerRules.Order[i].Priority;
                if (r.m_RendererPriority != want)
                {
                    sb.Append(sb.Length > 0 ? ", " : "").Append($"{SkiRunLayerRules.Order[i].Name} {r.m_RendererPriority} -> {want}");
                    r.m_RendererPriority = want;
                }
            }
            if (found < m_Prefabs.Length)
                return;   // not all loaded yet: try next frame (nothing is batched without its prefab)
            m_PrioritiesWritten = true;
            Mod.Log.Info($"RunLayer [priority]: authored priorities {(sb.Length > 0 ? sb.ToString() : "already set")} (frame {UnityEngine.Time.frameCount})");
        }

        /// <summary>Every new or changed run area (Temp previews included) takes the run layer before AreaBatchSystem culls it.</summary>
        private void SetLayers()
        {
            if (m_Prefabs == null)
                m_Prefabs = SkiRunLayerRules.Resolve(m_PrefabSystem, m_SurfacePrefabs, out m_Bases);
            CompleteDependency();
            using (NativeArray<Entity> entities = m_ChangedQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity e = entities[i];
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    int k = SkiRunLayerRules.IndexOf(m_Prefabs, prefab);
                    if (k < 0)
                        continue;
                    SurfaceLayerData layer = EntityManager.GetComponentData<SurfaceLayerData>(e);
                    if (layer.m_Layer == SkiRunLayerRules.RunLayer)
                        continue;
                    EntityManager.SetComponentData(e, new SurfaceLayerData(SkiRunLayerRules.RunLayer));
                    bool temp = EntityManager.HasComponent<Temp>(e);
                    if (!temp)
                        SetThisLoad++;
                    if (!temp && m_SetLogs < SetLogMax)
                    {
                        m_SetLogs++;
                        Mod.Log.Info($"RunLayer [set]: {SkiRunLayerRules.Order[k].Name} {e.Index}:{e.Version} layer {layer.m_Layer} -> " +
                                     $"{SkiRunLayerRules.RunLayer}");
                    }
                }
            }
        }

        /// <summary>Once per load: read each run prefab's built Above batch back. Proof that the batch took our priority (a batch built
        /// before the write keeps the clamped -1 until the game restarts: WARN).</summary>
        private void Verify()
        {
            int batches = m_AreaBatch.GetBatchCount();
            var sb = new System.Text.StringBuilder();
            bool bad = false;
            for (int i = 0; i < m_Prefabs.Length; i++)
            {
                if (m_Prefabs[i] == Entity.Null || !EntityManager.TryGetComponent(m_Prefabs[i], out RenderedAreaData rad))
                    continue;
                if (rad.m_AboveBatchIndex < 0 || rad.m_AboveBatchIndex >= batches)
                    return;   // not batched yet
                m_AreaBatch.GetAreaBatch(rad.m_AboveBatchIndex, out _, out _, out _, out _, out _, out _, out int priority);
                int want = SkiRunLayerRules.Order[i].Priority;
                bool separate = rad.m_AboveBatchIndex != rad.m_BatchIndex;
                if (priority != want || !separate)
                    bad = true;
                sb.Append(sb.Length > 0 ? ", " : "").Append($"{SkiRunLayerRules.Order[i].Name} {priority}" +
                                                            (separate ? "" : " (NO Above batch)"));
            }
            m_Verified = true;
            PriorityState = (bad ? "WRONG: " : "ok: ") + sb;
            if (bad)
                Mod.Log.Warn($"RunLayer [priority]: the Above batches did not take the run order ({sb}); runs keep the game's clamped " +
                             "order this session (the batches were built before the write)");
            else
                Mod.Log.Info($"RunLayer [priority]: Above batches {sb} (cat track over night over snowmaking over groomed, all over " +
                             "vanilla surfaces)");
        }
    }

    /// <summary>The old-save migration: once per load in Deserialize, every run / cat track area (not Owner) takes the run layer. See
    /// SkiRunLayerSystem.</summary>
    public sealed partial class SkiRunLayerMigrationSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_Query;
        private EntityQuery m_SurfacePrefabs;

        /// <summary>Areas set at the last load (bridge / tests).</summary>
        internal int LastMigrated { get; private set; } = -1;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SurfacePrefabs = SkiRunLayerRules.SurfacePrefabQuery(this);
            m_Query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Area>(), ComponentType.ReadOnly<SurfaceLayerData>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnUpdate()
        {
            try
            {
                Entity[] prefabs = SkiRunLayerRules.Resolve(m_PrefabSystem, m_SurfacePrefabs, out _);
                var perKind = new int[prefabs.Length];
                int total = 0, already = 0;
                CompleteDependency();
                using (NativeArray<Entity> entities = m_Query.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity e = entities[i];
                        int k = SkiRunLayerRules.IndexOf(prefabs, EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
                        if (k < 0)
                            continue;
                        if (EntityManager.GetComponentData<SurfaceLayerData>(e).m_Layer == SkiRunLayerRules.RunLayer)
                        {
                            already++;
                            continue;
                        }
                        EntityManager.SetComponentData(e, new SurfaceLayerData(SkiRunLayerRules.RunLayer));
                        perKind[k]++;
                        total++;
                    }
                }
                LastMigrated = total;
                var sb = new System.Text.StringBuilder();
                for (int k = 0; k < prefabs.Length; k++)
                    if (perKind[k] > 0)
                        sb.Append(sb.Length > 0 ? ", " : "").Append($"{SkiRunLayerRules.Order[k].Name} {perKind[k]}");
                Mod.Log.Info($"RunLayer [migrate]: {total} run area(s) set to {SkiRunLayerRules.RunLayer}" +
                             (sb.Length > 0 ? $" ({sb})" : "") + $", {already} already {SkiRunLayerRules.RunLayer}; " +
                             $"{Array.FindAll(prefabs, p => p != Entity.Null).Length}/{prefabs.Length} run prefabs resolved");
            }
            catch (Exception e)
            {
                LastMigrated = -1;
                Mod.Log.Error($"!!! RunLayer [migrate] EXCEPTION — old runs keep their layer this load (the per-frame path still fixes " +
                              $"any run that changes):\n{e}");
            }
        }
    }
}
