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
//     color pick, set right after ActivatePrefabTool because the prefab setter resets it (ObjectToolSystem.cs:2505-2520; the vanilla
//     ToolUISystem.cs:331-336 binds the same number): GenerateObjectsSystem.cs:1460-1466 adds MeshColorVariation to the preview,
//     MeshColorSystem.cs:546-549 / TryGetSelectedColor :862-875 paints the variation whose m_SourceIndex (the ColorProperties row,
//     ColorProperties.cs:202, :219) is number - 1. ApplyObjectsSystem keeps the preview entity as the placed object (ApplyObjectsSystem.cs:
//     698-715 Create only removes Temp) and vanilla saves MeshColorVariation, so a load paints the same color. Nothing of ours in that path.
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
                CountChanges();
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error($"PlacedSigns !!! {ex.GetType().Name}: {ex.Message}; hand-placed signs off until the next load\n{ex.StackTrace}");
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
