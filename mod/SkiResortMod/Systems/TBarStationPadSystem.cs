// TBarStationPadSystem: level ground at the T-bar's stations. The pad itself is prefab data (BuildingTerraformOverride. The game
// draws it to 8 m past the lot, with a soft edge). This system adds three things. Nothing is saved, and no other building is touched.
// 1. Height: vanilla stands a building on the ground at its lot front. While the object tool holds a T-bar station, the prefab's placement
//    offset brings it to StationAlign.LevelPlane. A station being moved: TBarBareHill.
// 2. Pad: the base stands half on built-up ground, so its pad also fills, and its level part ends at the lot (BuildingTerraformData, in memory).
// 3. Redraw: the game redraws the terrain over the lot only. So a built, moved or deleted station has its whole pad redrawn, once per change.
// Phase ModificationEnd is load-bearing: the frame's preview and the frame's new stations exist, and the tool reads the offset next frame.
// Engine notes: EngineNotes/TBarStationPadSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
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
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TBarStationPadSystem : GameSystemBase
    {
        private const float LotHalfWidthM = 8f;

        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private PrefabSystem m_PrefabSystem;
        private TerrainSystem m_Terrain;
        private LiftCensusSystem m_Census;
        private SkiPrefabCatalogSystem m_Catalog;
        private TBarBareHill m_BareHill;
        private EntityQuery m_TempQuery, m_ChangedQuery, m_StationQuery;
        private readonly Dictionary<Entity, Transform> m_Standing = new Dictionary<Entity, Transform>();
        private Entity m_Held;          // the station prefab whose offset is ours now
        private float m_VanillaOffset;  // its own offset
        private bool m_Armed;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();   // before ours: it forgets the last load's prefabs first
            m_BareHill = new TBarBareHill(World);
            m_TempQuery = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>(),
                                         ComponentType.ReadOnly<Transform>(), ComponentType.Exclude<Deleted>());
            m_StationQuery = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>(),
                                            ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            m_ChangedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(TBarStationPadSystem)} created");
        }

        /// <summary>Before the load draws the terrain. A throw here would turn the system off for good (GameSystemBase.GamePreload).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                if (mode == GameMode.Game)
                    OpenPad(m_Catalog.EntityOf(SkiCatalog.Names.StationTBarBase));
            }
            catch (Exception e)
            {
                m_Error.Fail(nameof(TBarStationPadSystem), " before the load: the base's pad is opened after it", e);
            }
        }

        /// <summary>The base's pad fills as well as it cuts, and its cut is level to the lot edge only: the prefab goes 2.475 m farther, and no rope can
        /// follow the bank behind that. True when this is new: a pad drawn before is still the prefab's. The tool and every new base ask for their own
        /// prefab again, so no base stands raised on a pad that only cuts. A prefab without this data fills (CalculateLotInfo).</summary>
        private bool OpenPad(Entity prefab)
        {
            if (!EntityManager.TryGetComponent(prefab, out BuildingTerraformData pad))
                return false;
            float3 level = StationAlign.LevelInLot(pad.m_FlatZ0, pad.m_Smooth.y);
            if (!pad.m_DontRaise && level.Equals(pad.m_FlatZ0))
                return false;
            pad.m_DontRaise = false;
            pad.m_FlatZ0 = level;
            EntityManager.SetComponentData(prefab, pad);
            return true;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = false;
            m_Standing.Clear();
            try
            {
                Release();
                if (mode != GameMode.Game)
                    return;
                Entity basePrefab = m_Catalog.EntityOf(SkiCatalog.Names.StationTBarBase);
                if (basePrefab == Entity.Null)
                    Mod.Log.Warn($"TBarPad: no prefab {SkiCatalog.Names.StationTBarBase} is loaded, so no T-bar base can be built in this city");
                bool late = OpenPad(basePrefab);
                // the load drew the terrain with every pad: only remember where the stations stand
                using (NativeArray<Entity> all = m_StationQuery.ToEntityArray(Allocator.Temp))
                    foreach (Entity e in all)
                        if (IsOurs(e, out StationDef def))
                        {
                            m_Standing[e] = EntityManager.GetComponentData<Transform>(e);
                            if (late && def.FillsPad)
                                Redraw(def, m_Standing[e], "stood before its pad could fill");
                        }
                m_Armed = true;
                SkiLog.Armed("TBarPad", $"TBarPad: ARMED, {m_Standing.Count} T-bar station(s) stand in this city; a top station is placed as high as " +
                                        $"its rope allows, at most {StationAlign.MaxSinkM:F0} m under the highest, a base station half on built-up ground" +
                                        (late ? " (its pad could fill only after the load)" : ""));
            }
            catch (Exception e)
            {
                m_Error.Fail(nameof(TBarStationPadSystem), " at the load: T-bar stations stand as vanilla places them", e);
            }
        }

        protected override void OnDestroy()
        {
            Release();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TBarStationPadSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed)
                return;
            try
            {
                HoldHeight();
                if (!m_ChangedQuery.IsEmptyIgnoreFilter)
                    RedrawChanged();
            }
            catch (Exception e)
            {
                m_Armed = false;
                m_Error.Fail(nameof(TBarStationPadSystem), ": off until the next load, T-bar stations stand as vanilla places them", e);
                Release();
            }
        }

        // ================================================================ 1. the height in the tool

        private void HoldHeight()
        {
            Entity prefab = Entity.Null;
            StationDef def = null;
            if (m_ToolSystem.activeTool == m_ObjectTool && m_ObjectTool.prefab != null && m_PrefabSystem.TryGetEntity(m_ObjectTool.prefab, out Entity held) &&
                m_Census.TryGetStationDef(held, out def) && def.LiftTypeId == "tbar")
                prefab = held;
            if (prefab != m_Held)
            {
                Release();
                if (prefab != Entity.Null && EntityManager.TryGetComponent(prefab, out PlaceableObjectData own))
                {
                    m_Held = prefab;
                    m_VanillaOffset = own.m_PlacementOffset.y;
                    if (def.FillsPad)
                        OpenPad(prefab);
                }
            }
            if (m_Held == Entity.Null || m_TempQuery.IsEmptyIgnoreFilter || !FindPreview(out Transform at, out Entity original))
                return;
            bool moved = EntityManager.TryGetComponent(original, out Transform stood);
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            float Terrain(float3 p) => TerrainUtils.SampleHeight(ref hd, p);
            Func<float3, float> bare = moved ? m_BareHill.Under(def, original, in stood) : null;
            float Hill(float3 p) => moved ? StationAlign.BareGround(def, stood.m_Position, stood.m_Rotation, p, Terrain, bare) : Terrain(p);
            float3 frontAt = at.m_Position + math.mul(at.m_Rotation, new float3(0f, 0f, def.FrontLocalZ));
            float plane = StationAlign.LevelPlane(def, at.m_Position, at.m_Rotation, Hill);
            float front = Terrain(frontAt);   // the tool reads the terrain as it is drawn, with the old pad
            PlaceableObjectData data = EntityManager.GetComponentData<PlaceableObjectData>(m_Held);
            float now = data.m_PlacementOffset.y, next = StationAlign.HeldOffset(m_VanillaOffset, plane, front, now);
            if (next == now)
                return;
            data.m_PlacementOffset.y = next;
            EntityManager.SetComponentData(m_Held, data);
        }

        /// <summary>The held station's preview: a new one, or the one being moved (<paramref name="original"/> = the standing station).</summary>
        private bool FindPreview(out Transform at, out Entity original)
        {
            using (NativeArray<Entity> temps = m_TempQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in temps)
                    if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == m_Held && (EntityManager.GetComponentData<Temp>(e).m_Flags & TempFlags.Delete) == 0)
                    {
                        at = EntityManager.GetComponentData<Transform>(e);
                        original = EntityManager.GetComponentData<Temp>(e).m_Original;
                        return true;
                    }
            at = default;
            original = Entity.Null;
            return false;
        }

        /// <summary>The held prefab has its own offset again.</summary>
        private void Release()
        {
            if (m_Held != Entity.Null && EntityManager.TryGetComponent(m_Held, out PlaceableObjectData data))
            {
                data.m_PlacementOffset.y = m_VanillaOffset;
                EntityManager.SetComponentData(m_Held, data);
            }
            m_Held = Entity.Null;
            m_BareHill.Forget();
        }

        // ================================================================ 2. the redraw

        private bool IsOurs(Entity station, out StationDef def) =>
            m_Census.TryGetStationDef(EntityManager.GetComponentData<PrefabRef>(station).m_Prefab, out def) && def.LiftTypeId == "tbar";

        private void RedrawChanged()
        {
            using (NativeArray<Entity> changed = m_ChangedQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in changed)
                {
                    if (!IsOurs(e, out StationDef def))
                        continue;
                    bool stood = m_Standing.TryGetValue(e, out Transform was);
                    if (EntityManager.HasComponent<Deleted>(e))
                    {
                        if (m_Standing.Remove(e))
                            Redraw(def, was, "removed");
                        continue;
                    }
                    Transform now = EntityManager.GetComponentData<Transform>(e);
                    if (stood && was.Equals(now))
                        continue;   // updated in place: its pad is drawn
                    m_Standing[e] = now;
                    if (def.FillsPad)
                        OpenPad(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
                    if (stood)
                        Redraw(def, was, "moved away");
                    Redraw(def, now, stood ? "moved here" : "built");
                }
        }

        /// <summary>The pad and its soft edge as one world box.</summary>
        private void Redraw(StationDef def, Transform at, string why)
        {
            float side = LotHalfWidthM + LiftLineInput.PadApronM;
            var box = new Bounds2(new float2(float.MaxValue), new float2(float.MinValue));
            foreach (float z in new[] { def.PadBackLocalZ - LiftLineInput.PadApronM, def.FrontLocalZ + LiftLineInput.PadApronM })
                foreach (float x in new[] { -side, side })
                    box |= (at.m_Position + math.mul(at.m_Rotation, new float3(x, 0f, z))).xz;
            m_Terrain.OnAreaChanged(in box);
            Mod.Log.Info($"TBarPad: {def.Role} station {why} at ({at.m_Position.x:F0}, {at.m_Position.y:F2}, {at.m_Position.z:F0}), its pad redrawn");
        }
    }
}
