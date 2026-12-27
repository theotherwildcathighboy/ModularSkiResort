// Stand-ins for what SkiRiderSystem.Through.cs uses of the engine and of the rest of SkiRiderSystem: the same names and shapes, on plain
// tables. Hand, Unload and RiderLive do what the real ones do to the guest and to the loads.

using System;
using System.Collections.Generic;
using Game.Objects;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace Unity.Entities
{
    public struct Entity : IEquatable<Entity>
    {
        public int Index, Version;
        public static Entity Null => default;
        public bool Equals(Entity o) => Index == o.Index && Version == o.Version;
        public override bool Equals(object o) => o is Entity e && Equals(e);
        public override int GetHashCode() => Index;
        public static bool operator ==(Entity a, Entity b) => a.Equals(b);
        public static bool operator !=(Entity a, Entity b) => !a.Equals(b);
    }

    public struct EntityManager
    {
        public Dictionary<Entity, Relative> Seats;
        public bool Exists(Entity e) => Seats.ContainsKey(e);
        public bool HasComponent<T>(Entity e) => Seats.ContainsKey(e);
        public T GetComponentData<T>(Entity e) => (T)(object)Seats[e];
    }
}

namespace Game.Objects
{
    public struct Relative
    {
        public float3 m_Position;
    }
}

namespace Game.Prefabs
{
    public enum ActivityType { Standing }
}

namespace SkiResortMod.Systems
{
    internal struct RideLoop
    {
        public Entity Base, Top;
        public int TypeIndex;
        public float SpeedMps;
    }

    internal sealed class SkiResortDaySystem
    {
        public static SkiResortDaySystem Current;
        public int RodeOn;
        public bool Throws;
        public float RiseOf(Entity b) => 100f * b.Index;
        public void NoteSkierVertical(Entity b, Entity citizen, float dayM) { }
        public void NoteRodeOn(Entity b, int count)
        {
            if (Throws)
                throw new InvalidOperationException("day");
            RodeOn += count;
        }
    }

    internal sealed class SkiSeasonReportSystem
    {
        public static SkiSeasonReportSystem Current;
        public int RodeOn;
        public void NoteRodeOn(Entity b, int count) => RodeOn += count;
    }

    /// <summary>The seams as the guests ask for them. LiftLoopSeam itself runs in tests/MoverBench (B-10).</summary>
    internal sealed class ChairPinStub
    {
        public readonly HashSet<Entity> Ahead = new HashSet<Entity>(), JustBehind = new HashSet<Entity>();
        public bool Part;
        public bool SeamAhead(Entity cabin, Entity from, Entity to) => !Part && Ahead.Contains(cabin);
        public bool SeamStillAhead(Entity cabin) => Ahead.Contains(cabin);
        public bool SeamJustBehind(Entity cabin) => JustBehind.Contains(cabin);
    }

    internal sealed class SimulationStub
    {
        public uint frameIndex = 1000;
    }

    public sealed partial class SkiRiderSystem
    {
        internal sealed class Rider
        {
            public Entity Body, Vehicle, Host, Citizen, Lodge;
            public CustodyState State = CustodyState.Chair;
            public bool Day = true, Down, DownHome, RideOn, Through;
            public byte Leg;
            public uint BoardedAt;
        }

        internal readonly Dictionary<Entity, Rider> m_Riders = new Dictionary<Entity, Rider>();
        internal readonly Dictionary<Entity, int> m_VehicleLoop = new Dictionary<Entity, int>(), m_Load = new Dictionary<Entity, int>();
        internal readonly List<RideLoop> m_Loops = new List<RideLoop>();
        internal readonly HashSet<Entity> m_DownCabins = new HashSet<Entity>(), Closed = new HashSet<Entity>(), ThrowsAt = new HashSet<Entity>(), Dead = new HashSet<Entity>();
        internal readonly ChairPinStub m_ChairPin = new ChairPinStub();
        internal readonly SimulationStub m_Simulation = new SimulationStub();
        internal readonly SkierDayBook<Entity> m_CardBook = new SkierDayBook<Entity>();
        internal readonly List<string> Out = new List<string>();
        internal bool m_InGame = true, m_Disabled, PutsOut = true, TakesDown = true;
        internal int Stops, Observed;
        internal EntityManager EntityManager = new EntityManager { Seats = new Dictionary<Entity, Relative>() };

        internal void StopCustody(Exception e)
        {
            m_Disabled = true;
            Stops++;
        }

        internal bool PutOut(Entity body, string site, Exception e)
        {
            Out.Add(site);
            return PutsOut;
        }

        internal bool RiderLive(Rider r) => !Dead.Contains(r.Body);
        private bool ClosedForRiders(Entity b) => Closed.Contains(b);
        private void NoteRide(Entity b, uint boardedAt) => Observed++;
        private int LoadOf(Entity v) => m_Load.TryGetValue(v, out int n) ? n : 0;
        private bool EnsureTagged(Entity v, byte kind) => false;
        private byte KindOf(in RideLoop loop) => SkiCustodyRules.KindCabin;
        private SkiCustodyRules.SeatLook LookOf(in RideLoop loop) => SkiCustodyRules.SeatLook.Floor;
        internal static int SeatsOf(in RideLoop loop) => SkiCatalog.Lifts[loop.TypeIndex].SeatsPerCarrier;
        internal static float3 SeatAt(in RideLoop loop, int seat) =>
            SkiCustodyRules.SeatOffset(seat, SeatsOf(loop), SkiCustodyRules.SeatLook.Floor, SkiCatalog.Lifts[loop.TypeIndex].SeatTopM, SkiCatalog.Lifts[loop.TypeIndex].SeatZM);
        private ActivityType ActivityOf(in RideLoop loop) => ActivityType.Standing;
        private quaternion SeatTurn(in RideLoop loop) => quaternion.identity;

        private bool GoesOnDown(Entity body, Entity lodge, Entity upperBase, bool leaving, out RideLoop lower)
        {
            lower = m_Loops[0];
            return TakesDown && upperBase == m_Loops[1].Base;
        }

        private void Hand(Rider r, Entity vehicle, float3 offset, ActivityType activity, quaternion turn)
        {
            if (ThrowsAt.Contains(r.Body))
                throw new InvalidOperationException("hand");
            r.Through = false;
            r.Leg = 0;
            EntityManager.Seats[r.Body] = new Relative { m_Position = offset };
            m_Load[r.Vehicle] = LoadOf(r.Vehicle) - 1;
            r.Vehicle = vehicle;
            m_Load[vehicle] = LoadOf(vehicle) + 1;
        }
    }
}
