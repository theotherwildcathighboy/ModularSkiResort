// The digits on the departure board of every Ski Bus Station (SkiBusBoard). Each digit is a flat vanilla object of the station: Owner, Secondary,
// Elevation, made like the numbers of the lift towers (EngineNotes/TowerNumberTileSystem.md). A changed digit is a new object, the old one is deleted.
// The text comes from the bus system (SkiCoachSystem.Boards) every LookFrames, and the digits change only with the text.
// The game removes such objects when it updates their building, and it keeps them in a save. So the pass compares with what is there.
// Without the digit prefabs it writes nothing and says so once per load. An exception switches it off until the next load.
// Phase Modification4B, before the game files new objects into their owner's list at Modification5. Game mode only.
// Engine notes: EngineNotes/SkiCoachSystem.md, "The departure board"

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBusBoardSystem : GameSystemBase
    {
        private const int LookFrames = 30;

        /// <summary>The game's removal after an update of the building is done by then.</summary>
        private const int SettleFrames = 2;

        private SkiCoachSystem m_Coaches;
        private PrefabSystem m_PrefabSystem;
        private TimeSystem m_Time;
        private EntityQuery m_UpdatedBuildings, m_ObjectPrefabs;
        private readonly Entity[] m_Tiles = new Entity[SkiBusBoard.Sizes.Length * 10];
        private readonly Dictionary<Entity, int> m_KeyOf = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, SkiBusBoard.Next> m_Next = new Dictionary<Entity, SkiBusBoard.Next>();
        private readonly Dictionary<Entity, SkiBusBoard.Shown> m_Shown = new Dictionary<Entity, SkiBusBoard.Shown>();
        private readonly List<Entity> m_Dirty = new List<Entity>(), m_There = new List<Entity>();
        private readonly List<TowerNumberTiles.TileSpec> m_Wanted = new List<TowerNumberTiles.TileSpec>();
        private readonly List<TowerNumberTiles.Existing> m_Existing = new List<TowerNumberTiles.Existing>();
        private readonly List<int> m_Delete = new List<int>(), m_Create = new List<int>();
        private readonly int[] m_Digits = new int[SkiBusBoard.Fields];
        private bool m_Armed, m_Looked, m_Ready;
        private int m_Frame, m_DirtyAt;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Coaches = World.GetOrCreateSystemManaged<SkiCoachSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_ObjectPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_UpdatedBuildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<SubObject>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            Mod.Log.Info($"{nameof(SkiBusBoardSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Looked = m_Ready = false;
            m_Frame = 0;
            m_KeyOf.Clear();
            m_Next.Clear();
            m_Shown.Clear();
            m_Dirty.Clear();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusBoardSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Looked && !m_Ready)
                return;
            m_Frame++;
            try
            {
                if (m_Shown.Count > 0 && !m_UpdatedBuildings.IsEmptyIgnoreFilter)
                    SeeUpdates();
                if (m_Frame % LookFrames == 0)
                    Look();
                if (m_Dirty.Count == 0 || m_Frame - m_DirtyAt < SettleFrames)
                    return;
                foreach (Entity station in m_Dirty)
                    Place(station);
                m_Dirty.Clear();
            }
            catch (Exception e)
            {
                m_Armed = false;
                m_Error.Fail(nameof(SkiBusBoardSystem), " — the boards of the Ski Bus Stations keep their digits until the next game load", e);
            }
        }

        private void MarkDirty(Entity station)
        {
            m_DirtyAt = m_Frame;
            if (!m_Dirty.Contains(station))
                m_Dirty.Add(station);
        }

        private void SeeUpdates()
        {
            NativeArray<Entity> updated = m_UpdatedBuildings.ToEntityArray(Allocator.Temp);
            foreach (Entity building in updated)
                if (m_Shown.ContainsKey(building))
                    MarkDirty(building);
            updated.Dispose();
        }

        private void Look()
        {
            m_Coaches.Boards(m_Next);
            if (m_Next.Count == 0)
                return;
            if (!m_Looked)
                FindTiles();
            if (!m_Ready)
                return;
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            foreach (KeyValuePair<Entity, SkiBusBoard.Next> its in m_Next)
            {
                bool first = !m_Shown.TryGetValue(its.Key, out SkiBusBoard.Shown shown);
                int was = shown.Minute;
                if (!shown.Take(its.Value, hour))
                    continue;
                if (first || was != shown.Minute)
                    Mod.Log.Info($"SkiBus [board] station {SkiLog.Ent(its.Key)}: {HourText(shown.Minute)}{(shown.Minute < 0 ? "" : $", {shown.Seats} free seats")}; at {SkiBusRideRules.Clock(hour)}{(first ? "" : $", before: {HourText(was)}")}");
                m_Shown[its.Key] = shown;
                MarkDirty(its.Key);
            }
        }

        private static string HourText(int minute) => minute < 0 ? "dark, no bus" : SkiBusRideRules.Clock(minute / 60.0);

        private void FindTiles()
        {
            m_Looked = true;
            var names = new string[m_Tiles.Length];
            for (int key = 0; key < names.Length; key++)
                names[key] = SkiBusBoard.PrefabName(key / 10, key % 10);
            int missing = 0;
            Entity[] found = PrefabLookup.Resolve(m_PrefabSystem, m_ObjectPrefabs, nameof(StaticObjectPrefab), names);
            for (int key = 0; key < found.Length; key++)
            {
                m_Tiles[key] = found[key];
                if (EntityManager.TryGetComponent(found[key], out ObjectData data) && data.m_Archetype.Valid)
                    m_KeyOf[found[key]] = key;
                else
                    missing++;
            }
            m_Ready = missing == 0;
            Mod.Log.Info(m_Ready ? "SkiBus [board] armed: the stations show their next bus" : $"SkiBus [board] off: {missing} of {m_Tiles.Length} digit prefabs are not loaded, the boards stay dark");
        }

        /// <summary>The digits that this station shows, against those that are there.</summary>
        private void Place(Entity station)
        {
            EntityManager em = EntityManager;
            if (!m_Shown.TryGetValue(station, out SkiBusBoard.Shown shown))
                return;
            if (!em.Exists(station) || em.HasComponent<Deleted>(station) || !em.TryGetComponent(station, out Transform at))
            {
                m_Shown.Remove(station);   // its digits go with it
                return;
            }
            SkiBusBoard.Digits(shown.Minute, shown.Seats, m_Digits);
            m_Wanted.Clear();
            foreach (SkiBusBoard.Face face in SkiBusBoard.Faces)
                for (int i = 0; i < SkiBusBoard.Fields; i++)
                {
                    if (m_Digits[i] < 0)
                        continue;
                    face.At(i, out float x, out float y, out float z);
                    m_Wanted.Add(new TowerNumberTiles.TileSpec { Key = face.Size * 10 + m_Digits[i], LocalPos = new float3(x, y, z), LocalRot = quaternion.RotateY(math.radians(face.Yaw)) });
                }
            TowerNumberTileSystem.ReadTiles(em, station, at, m_KeyOf, m_Existing, m_There);
            TowerNumberTiles.Reconcile(m_Existing, m_Wanted, m_Delete, m_Create);
            foreach (int i in m_Delete)
                em.AddComponent<Deleted>(m_There[i]);
            if (m_Create.Count > 0 && !em.HasBuffer<SubObject>(station))
                em.AddBuffer<SubObject>(station);
            foreach (int i in m_Create)
                TowerNumberTileSystem.CreateTile(em, station, at, m_Tiles[m_Wanted[i].Key], m_Wanted[i]);
        }
    }
}
