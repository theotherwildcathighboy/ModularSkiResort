// Serializable month of a season report, one row per calendar month in a buffer, oldest first; the last row is the month that runs. It stands
// on a Welcome Sign (the ski area) and on a lift's base station (that lift, one row per ski area it belonged to in the month).
// SkiSeasonReportSystem is the one writer. No buffer = nothing watched yet, as in every older save. An older build skips this type.
// Layout v1 (49 bytes): it never changes once released; a new field goes in a new type.
// SPARE RULE: a later build gives other m_Flags bits a meaning WITHOUT a version bump, so a writer adds to the row there is.
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-SM.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiSeasonMonth, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiSeasonMonth : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>SkiMoneyRules.MonthKey.</summary>
        public int m_MonthKey;

        /// <summary>Of an area. Bits 0 to 2: the SkiDayLimit that set its room when it was full last (0 = never, or not known). Bit 3: an avalanche or its danger kept
        /// a trail shut in the lift hours. Bit 4: m_GroomDue and m_Groomed hold trails. Bits 8 to 27: the guests that the Ski Bus brought. The other bits: reserved, 0,
        /// keep as read.</summary>
        public int m_Flags;

        private const int FullByMask = 7, AvalancheBit = 1 << 3, GroomBit = 1 << 4, BusShift = 8;
        internal const int BusMost = (1 << 20) - 1;
        internal SkiDayLimit FullBy => (SkiDayLimit)(m_Flags & FullByMask);
        internal bool Avalanche => (m_Flags & AvalancheBit) != 0;
        internal bool GroomKnown => (m_Flags & GroomBit) != 0;
        internal int BusGuests => m_Flags >> BusShift & BusMost;

        /// <summary>Simulated frames in the lift hours while the area's season dates are open.</summary>
        public int m_DayFrames;

        /// <summary>Of these, without an open trail: in the area, or at this lift's top station while the area had one.</summary>
        public int m_SnowFrames;

        /// <summary>Of these, held by a storm and not closed by the player. For an area the share of its lifts that stood.</summary>
        public int m_StormFrames;

        /// <summary>Of these, closed by the player, or without power and no storm held it. For an area the share of its lifts, all without one.</summary>
        public int m_OffFrames;

        /// <summary>A lift: frames billed at its full price, at any hour. An area: the part of m_DayFrames without room for one more guest
        /// (SkiDayRules.AreaState.Full), measured in the hours with open unlit trails (DaylightRules.FullWeight).</summary>
        public int m_FullFrames;

        /// <summary>An area, with GroomBit: the trails whose turn it was, each night of the open season counted at its end. Without the bit it means nothing: a test
        /// save from before 1.2.0 can have the time of a bus depot here.</summary>
        public int m_GroomDue;

        /// <summary>Of m_GroomDue, the trails groomed in full.</summary>
        public int m_Groomed;

        /// <summary>A lift: riders it carried, also those who came on their seat from the lift below. An area: the boardings at its lifts.</summary>
        public int m_Rides;

        /// <summary>A lift: the Welcome Sign it belonged to. An area: Null. Null after a load means that the sign was gone at save time.</summary>
        public Entity m_Area;

        /// <summary>Of m_OffFrames, the part the player had closed.</summary>
        public int m_ClosedFrames;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW month.</summary>
        public static SkiSeasonMonth New(int monthKey, Entity area = default) => new SkiSeasonMonth { m_MonthKey = monthKey, m_Area = area, m_Version = CurrentVersion };

        /// <summary>This row with more on it; every other field as read. A sum never wraps.</summary>
        internal SkiSeasonMonth Plus(in SkiSeasonMonthRow add)
        {
            SkiSeasonMonth m = this;
            m.m_DayFrames = Sum(m_DayFrames, add.Day);
            m.m_SnowFrames = Sum(m_SnowFrames, add.Snow);
            m.m_StormFrames = Sum(m_StormFrames, add.Storm);
            m.m_OffFrames = Sum(m_OffFrames, add.Off);
            m.m_ClosedFrames = Sum(m_ClosedFrames, add.Closed);
            m.m_FullFrames = Sum(m_FullFrames, add.Full);
            if (add.FullBy != SkiDayLimit.None)
                m.m_Flags = m_Flags & ~FullByMask | (int)add.FullBy & FullByMask;
            if (add.Avalanche)
                m.m_Flags |= AvalancheBit;
            if (add.BusGuests > 0)
                m.m_Flags = m.m_Flags & ~(BusMost << BusShift) | System.Math.Min(BusMost, Sum(BusGuests, add.BusGuests)) << BusShift;
            if (add.GroomDue > 0)
            {
                m.m_GroomDue = Sum(GroomKnown ? m_GroomDue : 0, add.GroomDue);
                m.m_Groomed = Sum(GroomKnown ? m_Groomed : 0, add.Groomed);
                m.m_Flags |= GroomBit;
            }
            m.m_Rides = Sum(m_Rides, add.Rides);
            return m;
        }

        private static int Sum(int a, int b) => (int)System.Math.Min((long)a + System.Math.Max(0, b), int.MaxValue);

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_MonthKey);
            writer.Write(m_Flags);
            writer.Write(m_DayFrames);
            writer.Write(m_SnowFrames);
            writer.Write(m_StormFrames);
            writer.Write(m_OffFrames);
            writer.Write(m_FullFrames);
            writer.Write(m_GroomDue);
            writer.Write(m_Groomed);
            writer.Write(m_Rides);
            writer.Write(m_Area);     // remapped on load
            writer.Write(m_ClosedFrames);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_MonthKey);
            reader.Read(out m_Flags);
            reader.Read(out m_DayFrames);
            reader.Read(out m_SnowFrames);
            reader.Read(out m_StormFrames);
            reader.Read(out m_OffFrames);
            reader.Read(out m_FullFrames);
            reader.Read(out m_GroomDue);
            reader.Read(out m_Groomed);
            reader.Read(out m_Rides);
            reader.Read(out m_Area);  // -1 / out of range -> Entity.Null
            reader.Read(out m_ClosedFrames);
        }
    }
}
