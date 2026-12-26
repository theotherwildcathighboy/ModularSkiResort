// The avalanche cannon in the player's hand turns its pipe down the slope by itself, and the ground under it is judged.
// The object tool knows no such snap. So this system turns the tool's definitions of this frame, before anything reads them: the preview,
// its check and the building all come from them (the way of MidStationSnapSystem). The tool keeps the player's own turn, and that turn counts
// while the tool's road side snap is off.
// Too steep a place is refused (StationFacingRefusalSystem reads RefusesHere). RefusalTooltipSystem says what is wrong.
// Phase (load-bearing): PostTool, before StationJoinSystem (Mod.cs). Writes definitions of this frame only, so nothing is saved.
// Engine notes: EngineNotes/CannonAimSystem.md

using System;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class CannonAimSystem : GameSystemBase
    {
        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private PrefabSystem m_PrefabSystem;
        private TerrainSystem m_Terrain;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private MidStationSnapSystem m_Mover;
        private EntityQuery m_ObjectQuery;   // the tool's objects of this frame
        private float2 m_JudgedAt;
        private ErrorLatch m_Error;          // tripped = off until the next load
        private int m_PerfSlot;              // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>The ground under the cannon in the hand. None = no cannon in the hand.</summary>
        internal CannonSpot Spot { get; private set; }

        /// <summary>The preview at <paramref name="position"/> is the cannon in the hand, and the ground is too steep for it.</summary>
        internal bool RefusesHere(float3 position) => Spot == CannonSpot.Steep && math.distancesq(position.xz, m_JudgedAt) < 0.01f;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Mover = World.GetOrCreateSystemManaged<MidStationSnapSystem>();
            m_ObjectQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadWrite<ObjectDefinition>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<OwnerDefinition>(), ComponentType.Exclude<Deleted>());
            Mod.Log.Info($"{nameof(CannonAimSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Spot = CannonSpot.None;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(CannonAimSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped)
                return;
            try
            {
                if (!TryCannonOnTool(out Entity prefab))
                {
                    Spot = CannonSpot.None;
                    return;
                }
                // The tool makes new definitions only when something changed. In between the preview stands as it is, and so does the answer.
                if (!m_ObjectQuery.IsEmptyIgnoreFilter)
                    Aim(prefab);
            }
            catch (Exception ex)
            {
                Spot = CannonSpot.None;
                m_Error.Fail(nameof(CannonAimSystem), " — an avalanche cannon does not turn down the slope by itself until the next game load", ex);
            }
        }

        private bool TryCannonOnTool(out Entity prefab)
        {
            prefab = Entity.Null;
            return m_ToolSystem.activeTool == m_ObjectTool && m_ObjectTool.prefab != null && m_PrefabCatalog.IsResolved &&
                   (m_ObjectTool.actualMode == ObjectToolSystem.Mode.Create || m_ObjectTool.actualMode == ObjectToolSystem.Mode.Move) &&
                   m_PrefabSystem.TryGetEntity(m_ObjectTool.prefab, out prefab) && m_PrefabCatalog.CannonPrefabSet.Contains(prefab);
        }

        private void Aim(Entity prefab)
        {
            Entity main = Entity.Null;
            using (NativeArray<Entity> entities = m_ObjectQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<CreationDefinition> defs = m_ObjectQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
                for (int i = 0; i < defs.Length; i++)
                    if (defs[i].m_Prefab == prefab && (defs[i].m_Flags & CreationFlags.Delete) == 0)
                        main = entities[i];   // new or moved; a standing building that the tool only updates names no prefab
            TerrainHeightData ground = m_Terrain.GetHeightData();
            if (main == Entity.Null || !ground.isCreated)
            {
                Spot = CannonSpot.None;
                return;
            }
            ObjectDefinition at = EntityManager.GetComponentData<ObjectDefinition>(main);
            float slopeDeg = AvalancheCannonRules.SlopeDeg(p => TerrainUtils.SampleHeight(ref ground, new float3(p.x, 0f, p.y)), at.m_Position.xz, out float2 down);
            m_ObjectTool.GetAvailableSnapMask(out Snap on, out Snap off);
            bool snaps = (on & Snap.NetSide) == 0 || (ToolBaseSystem.GetActualSnap(m_ObjectTool.selectedSnap, on, off) & Snap.NetSide) != 0;
            if (snaps && slopeDeg >= AvalancheCannonRules.LevelDeg)
            {
                var from = new MidStationRules.Pose { Position = at.m_Position, Rotation = at.m_Rotation };
                var to = new MidStationRules.Pose { Position = at.m_Position, Rotation = quaternion.LookRotationSafe(new float3(down.x, 0f, down.y), math.up()) };
                // the game takes a building's height at the front edge of its lot, and that edge moves with the turn
                int depth = EntityManager.TryGetComponent(prefab, out BuildingData lot) ? lot.m_LotSize.y : 1;
                to.Position.y += Front(ref ground, to, depth) - Front(ref ground, from, depth);
                m_Mover.Place(main, at, from, to);
                at.m_Rotation = to.Rotation;
            }
            Spot = AvalancheCannonRules.Judge(slopeDeg, down, math.forward(at.m_Rotation).xz);
            m_JudgedAt = at.m_Position.xz;
        }

        private static float Front(ref TerrainHeightData ground, in MidStationRules.Pose at, int depth) =>
            TerrainUtils.SampleHeight(ref ground, BuildingUtils.CalculateFrontPosition(new Game.Objects.Transform(at.Position, at.Rotation), depth));
    }
}
