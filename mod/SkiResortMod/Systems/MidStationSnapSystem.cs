// A gondola station on the object tool snaps front to front with a standing gondola station of the other kind: a mid station.
// The game's tool knows no such snap. So this system turns the tool's definitions of this frame from the cursor's place to the mate's place,
// before anything reads them. The preview, its check and the building all come from these definitions, so what is red is refused and what is
// shown is built. A loose line end in reach of the station wins, and the player's own snap button for existing geometry turns this off.
// The hub's row or a turn of the held station chooses the angle (Bend). An upper base that no gondola could leave is refused (RefusesHere).
// Phase (load-bearing): PostTool, before StationJoinSystem (Mod.cs), which places the stubs by the station's definition.
// Writes the tool's definitions of this frame only, so nothing is saved.
// Engine notes: EngineNotes/MidStationSystem.md

using System;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class MidStationSnapSystem : GameSystemBase
    {
        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private PrefabSystem m_PrefabSystem;
        private TerrainSystem m_Terrain;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private LiftCensusSystem m_Census;
        private MidStationSystem m_Mid;
        private StationJoinSystem m_Join;
        private EntityQuery m_ObjectQuery;   // the tool's objects of this frame
        private EntityQuery m_PartQuery;     // and what belongs to them: nets, surfaces
        private readonly LiftTowerPlanner m_Planner = new LiftTowerPlanner();
        private readonly Predicate<Entity> m_Taken;
        private Entity m_Moved, m_OwnOther;  // the station being moved, and the other end of its lift
        private MidStationRules.Pose m_JudgedAt;
        private bool m_Judged;
        private bool m_EndInReach;          // at the tool's last place: a loose line end is joined there, so no angle
        private MidBend m_LoggedBend;
        private MidStationRules.Pose m_Raw;  // where the tool itself had the station at the last snap
        private float m_TurnedDeg;           // how far the player turned it since the last step of the angle
        private ErrorLatch m_Error;
        private int m_PerfSlot;              // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        public MidStationSnapSystem()
        {
            m_Taken = s => s == m_Moved || s == m_OwnOther || m_Mid.TryGetPartner(s, out Entity p) && p != m_Moved;
        }

        /// <summary>The station on the tool stands front to front with <see cref="Partner"/> now.</summary>
        internal bool Snapped { get; private set; }
        internal Entity Partner { get; private set; }

        /// <summary>The angle of the next mid station, as seen riding up. Straight again when the station is put away.</summary>
        internal MidBend Bend { get; private set; }

        /// <summary>The hub's choice. The tool makes its preview again in its next pass, so the new angle shows with the mouse at rest, and a click
        /// builds what is seen. Setting the snap is the game's own way to ask for that (ObjectToolSystem.selectedSnap).</summary>
        internal void Choose(MidBend bend)
        {
            if (bend == Bend)
                return;
            Bend = bend;
            Snap keep = m_ObjectTool.selectedSnap;
            m_ObjectTool.selectedSnap = keep ^ Snap.ExistingGeometry;
            m_ObjectTool.selectedSnap = keep;
        }

        /// <summary>The hub offers the angle (<see cref="MidStationRules.OffersAngle"/>).</summary>
        internal bool Offers { get; private set; }

        /// <summary>The snapped place is an upper base that no gondola can leave.</summary>
        internal bool TooSteep { get; private set; }

        /// <summary>The snapped place, for the refusal: the preview stands there.</summary>
        internal bool RefusesHere(StationDef def, float3 position) =>
            Snapped && TooSteep && def.Role == StationRole.Base && math.distancesq(position, m_JudgedAt.Position) < 0.01f;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Mid = World.GetOrCreateSystemManaged<MidStationSystem>();
            m_Join = World.GetOrCreateSystemManaged<StationJoinSystem>();
            m_ObjectQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadWrite<ObjectDefinition>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<OwnerDefinition>(), ComponentType.Exclude<Deleted>());
            m_PartQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadWrite<OwnerDefinition>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>());
            Mod.Log.Info($"{nameof(MidStationSnapSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Forget();
            PutAway();
        }

        private void Forget()
        {
            Snapped = TooSteep = m_Judged = false;
            Partner = Entity.Null;
        }

        private void PutAway()
        {
            Bend = MidBend.Straight;
            Offers = m_EndInReach = false;
            m_TurnedDeg = 0f;
            m_Moved = m_OwnOther = Entity.Null;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(MidStationSnapSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped)
                return;
            try
            {
                if (!TryStationOnTool(out Entity prefab, out StationDef def))
                {
                    if (Snapped)
                        Forget();
                    PutAway();
                    return;
                }
                // The tool makes new definitions only when something changed. In between the preview stands as it is, and so does the answer.
                if (!m_ObjectQuery.IsEmptyIgnoreFilter)
                    SnapStation(prefab, def);
                Offers = MidStationRules.OffersAngle(HasFreeHalf(def), m_EndInReach);
            }
            catch (Exception ex)
            {
                Forget();
                PutAway();
                m_Error.Fail(nameof(MidStationSnapSystem), " — a gondola station does not snap to a mid station until the next game load", ex);
            }
        }

        private bool TryStationOnTool(out Entity prefab, out StationDef def)
        {
            prefab = Entity.Null;
            def = null;
            if (m_ToolSystem.activeTool != m_ObjectTool || m_ObjectTool.prefab == null || !m_PrefabCatalog.IsResolved ||
                m_ObjectTool.actualMode != ObjectToolSystem.Mode.Create && m_ObjectTool.actualMode != ObjectToolSystem.Mode.Move)
                return false;
            if (!m_PrefabSystem.TryGetEntity(m_ObjectTool.prefab, out prefab) || !m_PrefabCatalog.TryGetStation(prefab, out def) || !MidStationRules.CanBeHalf(def))
                return false;
            m_ObjectTool.GetAvailableSnapMask(out Snap on, out Snap off);
            return (ToolBaseSystem.GetActualSnap(m_ObjectTool.selectedSnap, on, off) & Snap.ExistingGeometry) != 0;
        }

        private bool HasFreeHalf(StationDef own)
        {
            for (int i = 0; i < m_Mid.Stations.Count; i++)
                if (m_Mid.Stations[i].IsBase != (own.Role == StationRole.Base) && !m_Taken(m_Mid.Stations[i].Id))
                    return true;
            return false;
        }

        /// <summary>The game's own turn of the held station: while it is snapped, it steps the angle. A move of the cursor that turns it (a road's edge) does
        /// not count.</summary>
        private void ReadTurn(in MidStationRules.Pose from)
        {
            if (Snapped && math.distancesq(from.Position.xz, m_Raw.Position.xz) < 1f)
            {
                m_TurnedDeg += YawDeg(math.mul(math.inverse(m_Raw.Rotation), from.Rotation));
                Bend = MidStationRules.Turned(Bend, ref m_TurnedDeg);
            }
            else
            {
                m_TurnedDeg = 0f;
            }
            m_Raw = from;
        }

        private static float YawDeg(quaternion r)
        {
            float3 f = math.mul(r, new float3(0f, 0f, 1f));
            return math.degrees(math.atan2(f.x, f.z));
        }

        private void SnapStation(Entity prefab, StationDef def)
        {
            Entity main = Entity.Null;
            ObjectDefinition at = default;
            Entity moved = Entity.Null;
            using (NativeArray<Entity> entities = m_ObjectQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<CreationDefinition> defs = m_ObjectQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
            {
                for (int i = 0; i < defs.Length; i++)
                {
                    // The station itself, new or moved. A standing building that the tool only updates names no prefab.
                    if (defs[i].m_Prefab != prefab || (defs[i].m_Flags & CreationFlags.Delete) != 0)
                        continue;
                    main = entities[i];
                    moved = defs[i].m_Original;
                    at = EntityManager.GetComponentData<ObjectDefinition>(main);
                }
            }
            if (main == Entity.Null)
            {
                Forget();
                return;
            }
            if (moved != Entity.Null && moved != m_Moved)
                Bend = m_Mid.BendOf(moved);   // a half that moves starts with the angle it has
            m_Moved = moved;
            m_OwnOther = moved != Entity.Null && m_Census.TryGetOppositeStation(moved, out Entity other) ? other : Entity.Null;
            var from = new MidStationRules.Pose { Position = at.m_Position, Rotation = at.m_Rotation };
            ReadTurn(from);
            m_EndInReach = m_Join.HasEndInReach(def, from.Position, from.Rotation);
            if (m_EndInReach ||
                !MidStationRules.TrySnap(def, from.Position.xz, m_Mid.Stations, m_Taken, out MidStationRules.Pose to, out Entity partner, Bend))
            {
                Forget();
                return;
            }
            Place(main, at, from, to);
            Judge(def, to);
            if (!Snapped || Partner != partner || m_LoggedBend != Bend)
                Mod.Log.Info($"MidStation [snap]: {def.Prefab} front to front ({Bend}) with station {SkiLog.Ent(partner)} at ({to.Position.x:F1}, {to.Position.y:F1}, {to.Position.z:F1})" +
                             (TooSteep ? ", REFUSED: no gondola can leave the bank of its cut" : ""));
            Snapped = true;
            Partner = partner;
            m_LoggedBend = Bend;
        }

        /// <summary>The definition of a building on the tool and all of its parts go to the new place together (CannonAimSystem too).</summary>
        internal void Place(Entity main, ObjectDefinition at, in MidStationRules.Pose from, in MidStationRules.Pose to)
        {
            at.m_Position = at.m_LocalPosition = to.Position;   // no owner: local = world, as the game writes it
            at.m_Rotation = at.m_LocalRotation = to.Rotation;
            at.m_Elevation = 0f;
            EntityManager.SetComponentData(main, at);
            TerrainHeightData ground = m_Terrain.GetHeightData();
            using (NativeArray<Entity> parts = m_PartQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    Entity e = parts[i];
                    OwnerDefinition owner = EntityManager.GetComponentData<OwnerDefinition>(e);
                    owner.m_Position = MidStationRules.Carry(owner.m_Position, from, to);
                    owner.m_Rotation = MidStationRules.Carry(owner.m_Rotation, from, to);
                    EntityManager.SetComponentData(e, owner);
                    if (EntityManager.TryGetComponent(e, out ObjectDefinition obj))
                    {
                        obj.m_Position = MidStationRules.Carry(obj.m_Position, from, to);
                        obj.m_Rotation = MidStationRules.Carry(obj.m_Rotation, from, to);
                        EntityManager.SetComponentData(e, obj);
                    }
                    if (EntityManager.TryGetComponent(e, out NetCourse course))
                    {
                        Carry(ref course, from, to, ref ground);
                        EntityManager.SetComponentData(e, course);
                    }
                    if (EntityManager.TryGetBuffer(e, isReadOnly: false, out DynamicBuffer<Game.Areas.Node> nodes))
                        for (int k = 0; k < nodes.Length; k++)
                        {
                            Game.Areas.Node n = nodes[k];
                            n.m_Position = MidStationRules.Carry(n.m_Position, from, to);
                            nodes[k] = n;
                        }
                }
            }
        }

        /// <summary>A part's net. One that hangs on the building's mesh keeps its height there. One on the ground keeps its height over the ground
        /// (ObjectToolBaseSystem.CreateSubNet).</summary>
        private static void Carry(ref NetCourse course, in MidStationRules.Pose from, in MidStationRules.Pose to, ref TerrainHeightData ground)
        {
            bool onMesh = course.m_StartPosition.m_ParentMesh >= 0 && course.m_EndPosition.m_ParentMesh >= 0;
            Bezier4x3 c = course.m_Curve;
            c.a = Point(c.a, onMesh, from, to, ref ground);
            c.b = Point(c.b, onMesh, from, to, ref ground);
            c.c = Point(c.c, onMesh, from, to, ref ground);
            c.d = Point(c.d, onMesh, from, to, ref ground);
            course.m_Curve = c;
            course.m_Length = MathUtils.Length(c);
            course.m_StartPosition.m_Position = MidStationRules.Carry(course.m_StartPosition.m_Position, from, to);
            course.m_StartPosition.m_Rotation = MidStationRules.Carry(course.m_StartPosition.m_Rotation, from, to);
            course.m_EndPosition.m_Position = MidStationRules.Carry(course.m_EndPosition.m_Position, from, to);
            course.m_EndPosition.m_Rotation = MidStationRules.Carry(course.m_EndPosition.m_Rotation, from, to);
        }

        private static float3 Point(float3 p, bool onMesh, in MidStationRules.Pose from, in MidStationRules.Pose to, ref TerrainHeightData ground)
        {
            float3 q = MidStationRules.Carry(p, from, to);
            if (!onMesh && ground.isCreated)
                q.y = p.y + TerrainUtils.SampleHeight(ref ground, q) - TerrainUtils.SampleHeight(ref ground, p);
            return q;
        }

        /// <summary>Whether a gondola can leave an upper base here. One plan per new place.</summary>
        private void Judge(StationDef def, in MidStationRules.Pose to)
        {
            if (def.Role != StationRole.Base)
            {
                TooSteep = m_Judged = false;
                return;
            }
            if (m_Judged && math.distancesq(m_JudgedAt.Position, to.Position) < 1e-4f && math.dot(StationAlign.Axis(m_JudgedAt.Rotation), StationAlign.Axis(to.Rotation)) > 0.99999f)
                return;
            TerrainHeightData ground = m_Terrain.GetHeightData();
            if (!ground.isCreated)
                return;
            float3 o = to.Position;
            quaternion r = to.Rotation;
            TooSteep = !MidStationRules.BaseFits(def, o.y, (z, x) => TerrainUtils.SampleHeight(ref ground, o + math.mul(r, new float3(x, 0f, z))), m_Planner);
            m_JudgedAt = to;
            m_Judged = true;
        }
    }
}
