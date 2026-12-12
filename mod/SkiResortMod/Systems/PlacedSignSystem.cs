// Hand-placed trail signs (P14): our sign props, placed by the player through the vanilla object tool (the hub's Safety family arms it,
// SkiResortHubUISystem.Signs.cs). The kinds and their numbers are PlacedSignRules.
//   * Placeable: ObjectToolSystem.TrySetPrefab takes any ObjectPrefab (decompile 1.7.0f1 Game.Tools/ObjectToolSystem.cs:3191-3212), so the
//     existing sign prefabs place as they are. Without PlaceableObjectData a placed object costs nothing (GenerateObjectsSystem.cs:1002-1004
//     reads the Temp cost from it) and gets no ground height (ObjectToolSystem.cs:1661-1665 CalculateHeight returns). So at each Game-mode
//     load this system writes the component vanilla's PlaceableObject would make (Game.Prefabs/PlaceableObject.cs: GetPrefabComponents
//     adds PlaceableObjectData, Initialize sets the cost and PlacementFlags.OnGround) onto each sign prefab ENTITY that lacks one. Prefab
//     data is rebuilt every boot and never saved, so a save gains nothing from this but the placed objects (PrefabRef by prefab name).
//     The automatic signs stand from the same prefabs' archetype (TrailSignSystem) and never read PlaceableObjectData.
//   * The European disc's class color is a color variation (TrailSignRules.EuDiscColors). The hub picks it with the object tool's own
//     color pick, set right after ActivatePrefabTool because the prefab setter resets it (ObjectToolSystem.cs:2505-2520). Vanilla copies
//     that pick into the object definition only in the Editor (ObjectToolBaseSystem.cs:1197-1200, m_EditorMode), so in Game mode the
//     preview got no MeshColorVariation and MeshColorSystem painted a seed-random row (MeshColorSystem.cs:541-549): the disc showed a
//     color, not the chosen one (the bridge's discByColor read -1, D6). This system stamps the pick on the tool's new preview
//     (StampPreviewColors, PlacedSignRules.StampColor) every frame the preview is Created or Updated (GenerateObjectsSystem drops the
//     component when it reuses a Temp without a definition number, :1203-1210); MeshColorSystem.cs:546-549 / TryGetSelectedColor :862-875
//     paints the variation whose m_SourceIndex (the ColorProperties row, ColorProperties.cs:202, :219) is number - 1. ApplyObjectsSystem
//     keeps the preview entity as the placed object (ApplyObjectsSystem.cs:698-715 Create only removes Temp) and MeshColorVariation is
//     ISerializable (Game.Rendering/MeshColorVariation.cs), so a load paints the same color. A disc placed without the stamp keeps its seed row.
//   * Revision counts changes to hand-placed signs (created, moved, deleted: Updated or Deleted without Temp; LivePath excluded, so the
//     automatic signs never count). TrailSignSystem hashes it, so its next check re-plans and the obstacle job (static props >= 0.4 m,
//     TrailSignSystem.Plan.cs AddObject) keeps the automatic signs off the player's own.
// Phase: Modification4B (Mod.cs), before TrailSignSystem. Game mode only.
// Log discipline: one ARMED line per load (prefabs made placeable, missing ones), at most one [placed] line per PlacedLogEveryS of real time
// (the changes since the last), a one-shot "!!!" catch that turns the system off until the next load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class PlacedSignSystem : GameSystemBase
    {
        private const double PlacedLogEveryS = 2.0;

        private PrefabSystem m_Prefabs;
        private EntityQuery m_PrefabScan;
        private EntityQuery m_Changed;
        private EntityQuery m_Previews;
        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private int m_Stamped;

        private bool m_Armed, m_Failed;
        private readonly Dictionary<Entity, int> m_KindOfPrefab = new Dictionary<Entity, int>();   // the first kind of each prefab
        private readonly Dictionary<string, Entity> m_PrefabByName = new Dictionary<string, Entity>(StringComparer.Ordinal);
        private readonly Stopwatch m_Clock = Stopwatch.StartNew();
        private double m_NextPlacedLogS;
        private int m_PendingChanges;

        /// <summary>The live instance (the hub's Signs partial). Null before OnCreate and after OnDestroy.</summary>
        internal static PlacedSignSystem Current { get; private set; }

        /// <summary>Counts changes to hand-placed signs (TrailSignSystem.InputHash). Never reset: only its changes matter.</summary>
        internal static int Revision { get; private set; }

        /// <summary>Tool previews given the disc's picked color this load (dev / bridge).</summary>
        public int ColorsStamped => m_Stamped;

        /// <summary>Hand-placed sign changes this load (dev / bridge).</summary>
        public int ChangesThisLoad { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabScan = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_Changed = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Static>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<LivePath>() },
            });
            m_Previews = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>() },
            });
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            Current = this;
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = false;
            m_Failed = false;
            m_KindOfPrefab.Clear();
            m_PrefabByName.Clear();
            ChangesThisLoad = 0;
            m_PendingChanges = 0;
            m_Stamped = 0;
            if (mode != GameMode.Game)
                return;
            try
            {
                MakePlaceable();
                m_Armed = true;
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error($"PlacedSigns !!! {ex.GetType().Name}: {ex.Message}; hand-placed signs off until the next load\n{ex.StackTrace}");
            }
        }

        /// <summary>Resolves the kinds' prefabs and gives each one without PlaceableObjectData the component vanilla's PlaceableObject makes.
        /// One ARMED line.</summary>
        private void MakePlaceable()
        {
            string[] names = PlacedSignRules.Prefabs;
            Entity[] found = PrefabLookup.Resolve(m_Prefabs, m_PrefabScan, nameof(StaticObjectPrefab), names);
            var missing = new List<string>();
            int made = 0, had = 0;
            for (int n = 0; n < names.Length; n++)
            {
                Entity e = found[n];
                if (e == Entity.Null || !EntityManager.Exists(e))
                {
                    missing.Add(names[n]);
                    continue;
                }
                m_PrefabByName[names[n]] = e;
                int kind = Array.FindIndex(PlacedSignRules.Kinds, k => string.Equals(k.Prefab, names[n], StringComparison.Ordinal));
                m_KindOfPrefab[e] = kind;
                if (EntityManager.HasComponent<PlaceableObjectData>(e))
                {
                    had++;   // a later prefab carries PlaceableObject itself: its own numbers stand
                    continue;
                }
                EntityManager.AddComponentData(e, new PlaceableObjectData
                {
                    m_ConstructionCost = PlacedSignRules.Kinds[kind].Cost,
                    m_Flags = PlacementFlags.OnGround,   // PlaceableObject.Initialize: OnGround unless it floats or hovers
                });
                made++;
            }
            SkiLog.Armed("PlacedSigns", $"PlacedSigns ARMED: {m_PrefabByName.Count} of {names.Length} sign prefabs placeable by the object tool " +
                                        $"({made} given PlaceableObjectData, {had} had it; cost {PlacedSignRules.SignCost}, rope {PlacedSignRules.RopeCost})" +
                                        (missing.Count > 0 ? $"; not loaded (the hub does not offer them): {string.Join(", ", missing)}" : ""));
        }

        /// <summary>The prefab entity of a sign prefab name loaded this load (Entity.Null when missing or not armed).</summary>
        internal Entity PrefabOf(string name) => name != null && m_PrefabByName.TryGetValue(name, out Entity e) ? e : Entity.Null;

        /// <summary>Is the prefab loaded and made placeable this load?</summary>
        internal bool Loaded(string name) => m_Armed && !m_Failed && m_PrefabByName.ContainsKey(name);

        protected override void OnUpdate()
        {
            if (!m_Armed || m_Failed)
                return;
            try
            {
                StampPreviewColors();
                CountChanges();
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error($"PlacedSigns !!! {ex.GetType().Name}: {ex.Message}; hand-placed signs off until the next load\n{ex.StackTrace}");
            }
        }

        /// <summary>The object tool's new previews of a sign prefab with color variations (the European disc) get the tool's color pick as
        /// MeshColorVariation (PlacedSignRules.StampColor): vanilla passes the pick in the Editor only. The first stamp of a load logs once.</summary>
        private void StampPreviewColors()
        {
            if (m_Previews.IsEmptyIgnoreFilter || m_ToolSystem.activeTool != m_ObjectTool)
                return;
            int toolColor = m_ObjectTool.colorVariationNumber;
            if (toolColor <= 0)
                return;
            using (NativeArray<Entity> previews = m_Previews.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in previews)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!m_KindOfPrefab.TryGetValue(prefab, out int kind) || kind < 0)
                        continue;
                    Temp temp = EntityManager.GetComponentData<Temp>(e);
                    bool has = EntityManager.HasComponent<MeshColorVariation>(e);
                    int existing = has ? EntityManager.GetComponentData<MeshColorVariation>(e).m_Number : 0;
                    int stamp = PlacedSignRules.StampColor(PlacedSignRules.Kinds[kind].Variations > 1, (temp.m_Flags & TempFlags.Create) != 0,
                                                           temp.m_Original != Entity.Null, toolColor, existing);
                    if (stamp == 0)
                        continue;
                    if (has)
                        EntityManager.SetComponentData(e, new MeshColorVariation((byte)stamp));
                    else
                        EntityManager.AddComponentData(e, new MeshColorVariation((byte)stamp));
                    if (m_Stamped++ == 0)
                        Mod.Log.Info($"PlacedSigns [color]: the tool's preview of {PlacedSignRules.Kinds[kind].Prefab} carries color {stamp} " +
                                     "(MeshColorVariation; vanilla passes the pick in the Editor only)");
                }
            }
        }

        /// <summary>Hand-placed signs created, moved or deleted this frame bump Revision (one [placed] line per PlacedLogEveryS at most).</summary>
        private void CountChanges()
        {
            if (m_Changed.IsEmptyIgnoreFilter || m_KindOfPrefab.Count == 0)
            {
                LogChanges();
                return;
            }
            int n = 0;
            using (NativeArray<PrefabRef> refs = m_Changed.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                foreach (PrefabRef r in refs)
                    if (m_KindOfPrefab.ContainsKey(r.m_Prefab))
                        n++;
            }
            if (n > 0)
            {
                Revision++;
                ChangesThisLoad += n;
                m_PendingChanges += n;
            }
            LogChanges();
        }

        private void LogChanges()
        {
            if (m_PendingChanges == 0)
                return;
            double now = m_Clock.Elapsed.TotalSeconds;
            if (now < m_NextPlacedLogS)
                return;
            m_NextPlacedLogS = now + PlacedLogEveryS;
            Mod.Log.Info($"PlacedSigns [placed]: {m_PendingChanges} hand-placed sign change(s) (placed, moved or removed), revision {Revision}; " +
                         "the trail signs re-plan around them at their next check");
            m_PendingChanges = 0;
        }
    }
}
