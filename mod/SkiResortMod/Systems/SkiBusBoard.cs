// The departure board of the Ski Bus Station: six digits on each of ten faces, two on the pylon and eight on the hanging screens.
// Four digits are the hour at which the next bus leaves, two are its free seats. The colon and the pictures belong to the model.
// In town it is the next bus to the hill, at a drop-off the next bus home. No bus today or tomorrow: no digits.
// - Faces: where each digit sits, in the coordinates of the prefab. Same numbers as "board" in assets/blender/ski_bus_station.data.json.
// - Digits: what the six fields show. Shown.Take: when a new text replaces the old one, so the digits do not change all the time.
// Pure file: System only (tests/ResortBatch "bus board"). The system that places the digits: SkiBusBoardSystem.

using System;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts BUS_TRIP: what one bus of a stop does, in the hub (SkiBusTripRules). APPEND ONLY.</summary>
    public enum BusTripState : byte
    {
        Leaves = 0,       // at Hour, for the hill
        WithGuests = 1,   // no hour: it leaves when guests come
        InTown = 2,       // the other ones have no run to come today, or nobody can tell its hour
        ToHill = 3,
        AtHill = 4,
        ToTown = 5,
    }

    /// <summary>One row of the board in the hub. Hour as SkiBusBoard.Next, over 24 = tomorrow.</summary>
    public struct BusTrip
    {
        public BusTripState State;
        public double Hour;
        public int Free, Aboard;
        /// <summary>It is in a traffic jam.</summary>
        public bool Stuck;
    }

    /// <summary>The buses at one place (InTown, ToHill, AtHill, ToTown) and the people aboard.</summary>
    public struct BusSpot
    {
        public BusTripState At;
        public int Buses, Aboard;
        public bool Stuck;
    }

    public static class SkiBusBoard
    {
        public const int Fields = 6;

        /// <summary>The minutes a shown time is rounded to, here and on the hub's card.</summary>
        public const int StepMin = 5;

        /// <summary>A clock hour as minutes since midnight, rounded to StepMin. -1 = not known.</summary>
        public static int MinuteOf(double hour) =>
            !(hour >= 0.0) || hour > 72.0 ? -1 : (int)Math.Round(hour * 60.0 / StepMin, MidpointRounding.AwayFromZero) * StepMin % 1440;

        /// <summary>The full StepMin at or after an hour. The board at the hill names no hour before the one at which the bus can leave.</summary>
        public static double NoSooner(double hour) => Math.Ceiling(hour * 60.0 / StepMin - 0.01) * StepMin / 60.0;

        /// <summary>The full StepMin at or before an hour. The board in town names no hour after the one by which the bus leaves.</summary>
        public static double NoLater(double hour) => Math.Floor(hour * 60.0 / StepMin + 0.01) * StepMin / 60.0;

        /// <summary>The tile prefabs: SkiNumTile, the size, N and the digit.</summary>
        public static readonly string[] Sizes = { "T6", "T7" };

        public static string PrefabName(int size, int digit) => $"SkiNumTile{Sizes[size]}N{digit}";

        /// <summary>One face. The tiles look along their own +Z, turned by Yaw. The fields lie side by side on x (yaw 0, 180) or z (yaw 90, 270).</summary>
        public sealed class Face
        {
            public readonly int Size, Yaw;
            private readonly float m_Plane, m_TimeY, m_SeatsY;
            private readonly float[] m_Along;

            public Face(int size, int yaw, float plane, float timeY, float seatsY, params float[] along)
            {
                Size = size;
                Yaw = yaw;
                m_Plane = plane;
                m_TimeY = timeY;
                m_SeatsY = seatsY;
                m_Along = along;
            }

            public void At(int field, out float x, out float y, out float z)
            {
                bool alongX = Yaw % 180 == 0;
                x = alongX ? m_Along[field] : m_Plane;
                y = field < 4 ? m_TimeY : m_SeatsY;
                z = alongX ? m_Plane : m_Along[field];
            }
        }

        public static readonly Face[] Faces =
        {
            new Face(0, 0, 17.928f, 5.02f, 4.22f, 10.777f, 10.4f, 9.911f, 9.534f, 9.911f, 9.534f),   // pylon, to the street
            new Face(0, 180, 17.472f, 5.02f, 4.22f, 9.823f, 10.2f, 10.688f, 11.066f, 10.688f, 11.066f),   // pylon, to the plaza
            new Face(1, 0, 12.453f, 2.66f, 2.66f, -1.287f, -1.399f, -1.536f, -1.648f, -1.939f, -2.051f),   // main shelter
            new Face(1, 180, 12.347f, 2.66f, 2.66f, -1.913f, -1.801f, -1.664f, -1.552f, -1.261f, -1.15f),
            new Face(1, 270, -4.103f, 2.59f, 2.59f, 2.246f, 2.15f, 2.03f, 1.934f, 1.681f, 1.584f),   // bay 2
            new Face(1, 90, -3.997f, 2.59f, 2.59f, 1.704f, 1.8f, 1.92f, 2.016f, 2.269f, 2.366f),
            new Face(1, 270, -0.603f, 2.59f, 2.59f, -4.954f, -5.05f, -5.17f, -5.266f, -5.519f, -5.616f),   // bay 3
            new Face(1, 90, -0.497f, 2.59f, 2.59f, -5.496f, -5.4f, -5.28f, -5.184f, -4.931f, -4.834f),
            new Face(1, 270, -4.103f, 2.59f, 2.59f, -12.154f, -12.25f, -12.37f, -12.466f, -12.719f, -12.816f),   // bay 4
            new Face(1, 90, -3.997f, 2.59f, 2.59f, -12.696f, -12.6f, -12.48f, -12.384f, -12.131f, -12.034f),
        };

        /// <summary>The digit of each field, left to right. <paramref name="minute"/> since midnight, below 0: no bus, every field is dark (-1).</summary>
        public static void Digits(int minute, int seats, int[] into)
        {
            int free = Math.Max(0, Math.Min(99, seats));
            for (int i = 0; i < Fields; i++)
                into[i] = -1;
            if (minute < 0)
                return;
            into[0] = minute / 60 % 24 / 10;
            into[1] = minute / 60 % 24 % 10;
            into[2] = minute % 60 / 10;
            into[3] = minute % 60 % 10;
            into[4] = free >= 10 ? free / 10 : -1;
            into[5] = free % 10;
        }

        /// <summary>What the bus system says about one station. Hour as in SkiBusCard.NextUpHour, below 0: no bus, or nobody can tell.</summary>
        public struct Next
        {
            public double Hour;
            public int Seats;
            public bool Stands;   // at a drop-off: this bus stands there

            /// <summary>The one that a drop-off for several stops shows. A bus that stands there has a promise, the others have a guess that can move: they show only when none stands
            /// there with an hour. Of the same kind the first one.</summary>
            public static Next First(in Next a, in Next b) =>
                b.Hour < 0.0 ? a : a.Hour < 0.0 ? b : a.Stands != b.Stands ? a.Stands ? a : b : b.Hour < a.Hour ? b : a;
        }

        /// <summary>What a drop-off knows of the stops whose buses end there. The board and the hub's card read the same one.</summary>
        public struct Hill
        {
            /// <summary>The stops that send their people here, with their own buses or on another stop's route.</summary>
            public int Stops;
            /// <summary>Buses of at least one of them run today.</summary>
            public bool Runs;
            /// <summary>The hour of the latest last bus home. Below 0: none runs.</summary>
            public double LastBus;
            public Next Next;

            public static Hill None => new Hill { LastBus = -1.0, Next = new Next { Hour = -1.0 } };

            /// <summary>One stop with its own buses. <paramref name="runs"/>: they run today, and the hours are known. A stop that has closed can still have a bus here that takes
            /// people home.</summary>
            public void Add(in Next home, bool runs, double lastBus)
            {
                Next = Next.First(Next, home);
                Runs |= runs;
                if (runs && lastBus > LastBus)
                    LastBus = lastBus;
            }
        }

        /// <summary>The hour that a board has named for the bus that stands there. It stays until the bus has left, or goes to an earlier one, or has passed for longer than Past. Before it the bus leaves only when
        /// it is full or has all its guests (SkiBusRideRules.GoesHome, AtStop).</summary>
        public struct Kept
        {
            /// <summary>An earlier hour is at least this far away: a guest who has read the later one can still walk to the bus.</summary>
            public const double Notice = 0.5;
            /// <summary>With no bus there the hour is a guess. A smaller change does not show.</summary>
            public const double Drift = 0.25;

            /// <summary>An hour that has passed stays this long while the bus still stands there. Then the board shows what is planned now.</summary>
            public const double Past = 0.25;

            private double m_Hour, m_At;
            private int m_Bus;
            private bool m_Set;

            /// <summary>The hour to show. <paramref name="bus"/>: which one stands there and takes people, 0 = none. <paramref name="ready"/>: a guest is ready for it.
            /// The hour of a bus without one passes, and nothing is named. <paramref name="can"/>: from this hour on the bus can leave. A bus that has just come keeps the
            /// hour that was shown for it then, unless that was more than Drift too early. <paramref name="past"/>: as Past, longer where a bus may wait longer.
            /// <paramref name="drift"/>: as Drift, for a guess.</summary>
            public Next Say(Next next, double hour, int bus, bool ready, double can = double.PositiveInfinity, double past = Past, double drift = Drift)
            {
                if (m_Set && m_At - hour > 12.0)
                    m_Hour -= 24.0;   // midnight
                m_At = hour;
                if (m_Set && m_Bus == 0 && bus != 0 && m_Hour >= can && (next.Hour < 0.0 || next.Hour > m_Hour && next.Hour - m_Hour < Drift))
                    next.Hour = m_Hour;
                if (m_Set && bus == m_Bus && (m_Hour > hour || bus != 0 && ready && hour - m_Hour <= past))
                {
                    if (bus != 0)
                        next.Hour = next.Hour < 0.0 ? m_Hour : Math.Min(m_Hour, Math.Max(next.Hour, NoSooner(hour + Notice)));
                    else if (next.Hour >= 0.0 && Math.Abs(next.Hour - m_Hour) < drift)
                        next.Hour = m_Hour;
                    m_Set = bus != 0 || next.Hour >= 0.0;
                }
                else
                    m_Set = next.Hour >= 0.0;
                m_Hour = next.Hour;
                m_Bus = bus;
                if (m_Set && next.Hour < 0.0)
                    next.Hour += 24.0;   // named before midnight
                return next;
            }

            /// <summary>The hour on the clock at which this bus leaves as named. 0: none.</summary>
            public double For(double hour, int bus) => m_Set && bus != 0 && bus == m_Bus ? m_Hour - (m_At - hour > 12.0 ? 24.0 : 0.0) : 0.0;

            /// <summary>The hours until this bus leaves as named. 0: the hour has come (<paramref name="due"/>), or there is none.</summary>
            public double Left(double hour, int bus, out bool due)
            {
                double left = m_Set && bus != 0 && bus == m_Bus ? m_Hour - (m_At - hour > 12.0 ? 24.0 : 0.0) - hour : double.PositiveInfinity;
                due = left <= 0.0;
                return due || double.IsInfinity(left) ? 0.0 : left;
            }
        }

        /// <summary>What a board shows now.</summary>
        public struct Shown
        {
            /// <summary>The same bus gets a new number of free seats this often, hours on the clock.</summary>
            public const double SeatsEvery = 0.25;

            public int Minute, Seats;
            private double m_SeatsAt;
            private bool m_Set;

            /// <summary>True: the digits change now. <paramref name="hour"/>: the clock. "Full" shows at once.</summary>
            public bool Take(in Next next, double hour)
            {
                int minute = MinuteOf(next.Hour), seats = minute < 0 ? 0 : Math.Max(0, Math.Min(99, next.Seats));
                bool wait = hour >= m_SeatsAt && hour - m_SeatsAt < SeatsEvery;
                if (m_Set && minute == Minute && (seats == Seats || wait && seats > 0))
                    return false;
                m_Set = true;
                m_SeatsAt = hour;
                Minute = minute;
                Seats = seats;
                return true;
            }
        }
    }
}
