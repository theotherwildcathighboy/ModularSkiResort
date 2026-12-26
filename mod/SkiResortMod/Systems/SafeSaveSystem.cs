// The safe save: guests in a lift line, on a lift, on a trail or at lunch are written into the save as getting off (creature: Disembarking;
// vehicle: no ride cart tag; citizen: no activity tag). Without this mod the game then walks them off at its next tick, like out of a car.
// SafeSaveSystem changes the city right before the game writes it, SafeSaveUndoSystem puts it back right after, in the same call and with no
// frame between. SafeSaveLoadSystem seats the guests again when such a save is loaded with the mod. No saved type of its own.
// A fault turns it off for the session (SafeSaveBook), nothing else.
// Engine notes: EngineNotes/SafeSaveSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SafeSaveSystem : GameSystemBase, ISafeSaveCity
    {
        private readonly SafeSaveBook m_Book = new SafeSaveBook();
        private EntityQuery m_Riders, m_Marked;
        private ErrorLatch m_Error;
        private double m_MarkMs;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>True while the city holds the save's values.</summary>
        internal bool Pending => m_Book.Pending;

        /// <summary>The Resident flags in the save: getting off (ResidentAISystem.TickInVehicle then calls ExitVehicle).</summary>
        internal static ResidentFlags GettingOff(ResidentFlags f) => f | ResidentFlags.Disembarking;

        /// <summary>The CurrentVehicle flags in the save: in the seat, not on the way in or out.</summary>
        internal static CreatureVehicleFlags InSeat(CreatureVehicleFlags f) =>
            (f | CreatureVehicleFlags.Ready) & ~(CreatureVehicleFlags.Entering | CreatureVehicleFlags.Exiting);

        /// <summary>The residents on any vehicle, and the vehicles of ours. A deleted vehicle counts: its guest is saved.</summary>
        internal static EntityQueryDesc RidersDesc() => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>() },
            None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
        };

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Riders = GetEntityQuery(RidersDesc());
            m_Marked = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>());
            Mod.Log.Info($"{nameof(SafeSaveSystem)} created");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SafeSaveSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            DevBefore();
            long t0 = Stopwatch.GetTimestamp();
            m_Book.Mark(this);
            m_MarkMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>SafeSaveUndoSystem: the running city gets every value back.</summary>
        internal void PutBack()
        {
            if (!m_Book.Pending)
                return;
            long t0 = Stopwatch.GetTimestamp();
            bool fine = !m_Book.Off;
            m_Book.PutBack(this);
            double backMs = SkiFrameCost.Ms(t0);
            DevAfter();
            if (fine && !m_Book.Off)
                Mod.Log.Info($"Safe save: {m_Book.Guests} guest(s) on {m_Book.Vehicles} vehicle(s) written as getting off and put back " +
                             $"({m_MarkMs:F2} + {backMs:F2} ms)");
        }

        // Dev builds only (SafeSaveSystem.Debug.cs): a fault at a named step, and the city compared before and after a save.
        partial void DevThrow(string step);
        partial void DevBefore();
        partial void DevAfter();

        internal static Entity EntityOf(long key) => new Entity { Index = (int)(key >> 32), Version = (int)(uint)key };

        void ISafeSaveCity.Read(List<SafeSaveGuest> into)
        {
            if (m_Marked.IsEmptyIgnoreFilter)
                return;
            EntityManager em = EntityManager;
            using (NativeArray<Entity> bodies = m_Riders.ToEntityArray(Allocator.Temp))
            using (NativeArray<CurrentVehicle> seats = m_Riders.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
            using (NativeArray<Game.Creatures.Resident> residents = m_Riders.ToComponentDataArray<Game.Creatures.Resident>(Allocator.Temp))
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity v = seats[i].m_Vehicle;
                    if (!em.HasComponent<SkiCustodyVehicle>(v))
                        continue;   // a car, a bus, a ride of the game
                    Entity z = residents[i].m_Citizen;
                    SafeSaveValues was = ValuesOf(bodies[i], residents[i], seats[i]);
                    into.Add(new SafeSaveGuest
                    {
                        Body = SkiFaultBook.Key(bodies[i].Index, bodies[i].Version),
                        Vehicle = SkiFaultBook.Key(v.Index, v.Version),
                        Citizen = SkiFaultBook.Key(z.Index, z.Version),
                        Was = was,
                        Saved = SavedOf(was),
                        Cart = em.HasComponent<AmusementRideCart>(v),
                        Engaged = em.HasComponent<EngagedInActivity>(z),
                    });
                }
            }
            DevThrow("read");
        }

        /// <summary>What the save holds: getting off, in the seat, and the walker state that every release of ours sets (SkiCustodyRelease.ResetWalker):
        /// a new path to find and no blocker. A path left Failed or Stuck, or a stale blocker (StuckMovingObjectSystem then sets Stuck, on
        /// seated guests too), would make the game delete the guest at the first step.</summary>
        internal static SafeSaveValues SavedOf(in SafeSaveValues was) => new SafeSaveValues
        {
            BodyFlags = (uint)GettingOff((ResidentFlags)was.BodyFlags),
            SeatFlags = (uint)InSeat((CreatureVehicleFlags)was.SeatFlags),
            PathState = (uint)PathFlags.Obsolete,
        };

        private SafeSaveValues ValuesOf(Entity c, in Game.Creatures.Resident r, in CurrentVehicle s)
        {
            var v = new SafeSaveValues { BodyFlags = (uint)r.m_Flags, SeatFlags = (uint)s.m_Flags, PathState = (uint)PathFlags.Obsolete };
            if (EntityManager.TryGetComponent(c, out PathOwner path))
                v.PathState = (uint)path.m_State;
            if (EntityManager.TryGetComponent(c, out Blocker b))   // main-thread ok: only in the frame of a save, which waits for the jobs anyway
            {
                v.Blocker = SkiFaultBook.Key(b.m_Blocker.Index, b.m_Blocker.Version);
                v.BlockerKind = (uint)b.m_Type << 8 | b.m_MaxSpeed;
            }
            return v;
        }

        void ISafeSaveCity.Write(long body, in SafeSaveValues values)
        {
            EntityManager em = EntityManager;
            Entity c = EntityOf(body);
            Game.Creatures.Resident r = em.GetComponentData<Game.Creatures.Resident>(c);
            r.m_Flags = (ResidentFlags)values.BodyFlags;
            em.SetComponentData(c, r);
            DevThrow("flags");
            CurrentVehicle s = em.GetComponentData<CurrentVehicle>(c);
            s.m_Flags = (CreatureVehicleFlags)values.SeatFlags;
            em.SetComponentData(c, s);
            if (em.TryGetComponent(c, out PathOwner path))
            {
                path.m_State = (PathFlags)values.PathState;
                em.SetComponentData(c, path);
            }
            if (em.HasComponent<Blocker>(c))
                em.SetComponentData(c, new Blocker
                {
                    m_Blocker = EntityOf(values.Blocker), m_Type = (BlockerType)(values.BlockerKind >> 8), m_MaxSpeed = (byte)values.BlockerKind,
                });
        }

        void ISafeSaveCity.TakeTags(List<long> vehicles, List<long> citizens)
        {
            using (NativeArray<Entity> v = Live(vehicles))
                EntityManager.RemoveComponent<AmusementRideCart>(v);
            DevThrow("take");
            using (NativeArray<Entity> z = Live(citizens))
                EntityManager.RemoveComponent<EngagedInActivity>(z);
        }

        void ISafeSaveCity.GiveTags(List<long> vehicles, List<long> citizens)
        {
            using (NativeArray<Entity> v = Live(vehicles))
                EntityManager.AddComponent<AmusementRideCart>(v);
            DevThrow("give");
            using (NativeArray<Entity> z = Live(citizens))
                EntityManager.AddComponent<EngagedInActivity>(z);
        }

        bool ISafeSaveCity.Now(in SafeSaveGuest g, out SafeSaveValues now, out long vehicle, out bool cart, out bool engaged)
        {
            EntityManager em = EntityManager;
            Entity c = EntityOf(g.Body), v = EntityOf(g.Vehicle), z = EntityOf(g.Citizen);
            now = default;
            vehicle = 0;
            cart = engaged = true;
            if (!em.TryGetComponent(c, out CurrentVehicle seat) || !em.TryGetComponent(c, out Game.Creatures.Resident r))
                return false;
            const CreatureVehicleFlags Out = CreatureVehicleFlags.Exiting;
            if ((seat.m_Flags & Out) != 0 && ((CreatureVehicleFlags)g.Was.SeatFlags & Out) == 0)
                return false;   // the game walks it out: a seat flag now would leave it on the vehicle for good
            now = ValuesOf(c, r, seat);
            vehicle = SkiFaultBook.Key(seat.m_Vehicle.Index, seat.m_Vehicle.Version);
            cart = !em.Exists(v) || em.HasComponent<AmusementRideCart>(v);
            engaged = !em.Exists(z) || em.HasComponent<EngagedInActivity>(z);
            return true;
        }

        void ISafeSaveCity.Error(string consequence, Exception e) =>
            m_Error.Fail("Safe save", $" — {consequence}; the safe save is off until the game restarts", e);

        private NativeArray<Entity> Live(List<long> keys)
        {
            using (var list = new NativeList<Entity>(keys.Count, Allocator.Temp))
            {
                foreach (long key in keys)
                    if (EntityManager.Exists(EntityOf(key)))
                        list.Add(EntityOf(key));
                return list.ToArray(Allocator.Temp);
            }
        }
    }

    /// <summary>Right after SerializerSystem (also when that threw: UpdateSystem catches per system), and in PreSimulation, which runs before
    /// the simulation in every frame, paused or not: the backstop for a way back that did not finish.</summary>
    public sealed partial class SafeSaveUndoSystem : GameSystemBase
    {
        private SafeSaveSystem m_Save;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Save = World.GetOrCreateSystemManaged<SafeSaveSystem>();
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SafeSaveUndoSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Save.Pending)
                m_Save.PutBack();
        }
    }

    /// <summary>After the city is read (Deserialize, after the game linked residents and citizens): guests that the save holds as getting off
    /// are seated again, before any tick and before the rider system adopts them. An older save has none.</summary>
    public sealed partial class SafeSaveLoadSystem : GameSystemBase
    {
        private EntityQuery m_Riders, m_Loose;
        private PrefabSystem m_Prefabs;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>Guests seated again and empty boxes deleted at the last load (dev read).</summary>
        internal int SeatedAgain { get; private set; }
        internal int BoxesDeleted { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Riders = GetEntityQuery(SafeSaveSystem.RidersDesc());
            m_Loose = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Stopped>(), ComponentType.ReadOnly<Unspawned>() },
                None = new[]
                {
                    ComponentType.ReadOnly<SkiCustodyVehicle>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            Mod.Log.Info($"{nameof(SafeSaveLoadSystem)} created");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SafeSaveLoadSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            SeatedAgain = 0;
            try
            {
                SeatAgain();
            }
            catch (Exception e)
            {
                m_Error.Fail("Safe save [load]", " — some guests of the save get off where they are", e);
            }
        }

        private void SeatAgain()
        {
            EntityManager em = EntityManager;
            using (NativeArray<Entity> bodies = m_Riders.ToEntityArray(Allocator.Temp))
            using (NativeArray<CurrentVehicle> seats = m_Riders.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity v = seats[i].m_Vehicle;
                    if (!em.HasComponent<SkiCustodyVehicle>(v))
                        continue;
                    Game.Creatures.Resident r = em.GetComponentData<Game.Creatures.Resident>(bodies[i]);
                    if ((r.m_Flags & ResidentFlags.Disembarking) == 0)
                        continue;   // a save from before 1.2, or one written after a fault
                    r.m_Flags &= ~ResidentFlags.Disembarking;
                    em.SetComponentData(bodies[i], r);
                    em.AddComponent<AmusementRideCart>(v);
                    if (em.HasComponent<Citizen>(r.m_Citizen))
                        em.AddComponent<EngagedInActivity>(r.m_Citizen);
                    SeatedAgain++;
                }
            }
            if (SeatedAgain > 0)
                Mod.Log.Info($"Safe save [load]: {SeatedAgain} guest(s) seated again");
        }

        /// <summary>A save made without the mod drops our marker, and the carriers its guests got off come back empty and unknown to every
        /// system. They are deleted here.</summary>
        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            BoxesDeleted = 0;
            Entity carrier = SkiSkierCarrier.Find(m_Prefabs);
            if (mode != GameMode.Game || carrier == Entity.Null)
                return;
            try
            {
                EntityManager em = EntityManager;
                using (NativeArray<Entity> loose = m_Loose.ToEntityArray(Allocator.Temp))
                using (NativeArray<PrefabRef> prefabs = m_Loose.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                using (NativeArray<CurrentVehicle> seats = m_Riders.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                {
                    var taken = new HashSet<Entity>();
                    foreach (CurrentVehicle s in seats)
                        taken.Add(s.m_Vehicle);
                    for (int i = 0; i < loose.Length; i++)
                    {
                        if (prefabs[i].m_Prefab != carrier || taken.Contains(loose[i]))
                            continue;   // never a vehicle that holds somebody
                        em.AddComponent<Deleted>(loose[i]);
                        BoxesDeleted++;
                    }
                }
                if (BoxesDeleted > 0)
                    Mod.Log.Info($"Safe save [load]: {BoxesDeleted} empty carrier(s) of a save made without the mod deleted");
            }
            catch (Exception e)
            {
                m_Error.Fail("Safe save [load]", " — empty carriers of a save made without the mod stay", e);
            }
        }
    }
}
