// Serializable news entry of the hub: something that is over (a season's result, a star, a lift without power), one row per entry in a buffer on
// the CITY entity, the oldest first. SkiNewsSystem is the one writer, SkiNewsRules says which entries join. No buffer = a save from before the news.
// An older build skips this type. The city entity has no PrefabRef: LeftoverRecords.Query leaves entities with Game.City.City out.
// Layout v1 (35 bytes): frozen once released; a new field goes in a new type. A kind's meaning is frozen too: a new meaning is a new kind.
// SPARE RULE: a later build gives other m_Flags bits or m_Spare a meaning without a version bump, so a writer changes only its own fields of
// the row there is. A row of an unknown kind stays as read and the hub does not draw it.
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-NW.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts NEWS. Saved numbers: append only, never renumber or reuse one.</summary>
    public enum SkiNewsKind : byte
    {
        None = 0,
        /// <summary>The dates of the season m_Key are over. Its guests and money are the history's.</summary>
        SeasonResult = 1,
        /// <summary>The ski area earned its star m_Key.</summary>
        Star = 2,
        /// <summary>m_Count of the m_Total goals of the season m_Key are reached.</summary>
        Goals = 3,
        /// <summary>The city's first skier rode the lift m_Subject.</summary>
        FirstRide = 4,
        /// <summary>An avalanche on the trail m_Subject injured m_Count skiers on the ski day m_Key, or did damage (0). One a day: the worst.</summary>
        Avalanche = 5,
        /// <summary>Avalanche danger closed trails on m_Count days of the season m_Key, m_Total of them on the worst one. m_Day = the last such day.</summary>
        Danger = 6,
        /// <summary>Lifts of the area had no power in m_Total months of the season m_Key. The worst: the lift m_Subject for m_Count hours of a month.
        /// m_Day = the last such month.</summary>
        NoPower = 7,
        /// <summary>The player closed the notice that a grooming shed and a pump house are needed from the month m_Key on.</summary>
        BuildingsNeeded = 8,
        /// <summary>The player closed the notice that a load by an older version lost m_Count trails.</summary>
        TrailsLost = 9,
        /// <summary>The ski area broke a record on a day of m_Month: m_Count = SkiRecord.m_Value, m_Total = its m_Extra, m_Subject = its own. m_Key = the season
        /// times 32 plus the SkiRecordKind. The player can close it.</summary>
        Record = 10,
    }

    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiNews, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiNews : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0: written since the player last closed the hub.</summary>
        public const byte FlagNew = 1 << 0;

        /// <summary>SkiNewsKind.</summary>
        public byte m_Kind;
        public byte m_Flags;
        /// <summary>SkiMoneyRules.MonthKey of the (last) event.</summary>
        public int m_Month;
        /// <summary>The Welcome Sign, Null = the city. After the sign is bulldozed: one of its lifts, until a new sign takes that lift.</summary>
        public Entity m_Area;
        /// <summary>The lift's base station or the trail. Null after a load = it was gone at save time.</summary>
        public Entity m_Subject;
        public int m_Count, m_Total;
        /// <summary>What the entry is about, by kind: the season, the star, the ski day or the month. A later event of the same joins it.</summary>
        public int m_Key;
        /// <summary>Danger: the last ski day counted (SkiDayRules.LearnDayKey). NoPower: the last month counted.</summary>
        public int m_Day;
        public int m_Spare;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW entry.</summary>
        internal static SkiNews New(SkiNewsKind kind, int month, Entity area, int key, Entity subject = default, int count = 0, int total = 0) => new SkiNews
        {
            m_Kind = (byte)kind, m_Flags = FlagNew, m_Month = month, m_Area = area, m_Key = key, m_Subject = subject, m_Count = count, m_Total = total,
            m_Version = CurrentVersion,
        };

        internal SkiNewsKind Kind => (SkiNewsKind)m_Kind;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion, kind = m_Kind, flags = m_Flags;
            writer.Write(version);
            writer.Write(kind);
            writer.Write(flags);
            writer.Write(m_Month);
            writer.Write(m_Area);
            writer.Write(m_Subject);
            writer.Write(m_Count);
            writer.Write(m_Total);
            writer.Write(m_Key);
            writer.Write(m_Day);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Kind);
            reader.Read(out m_Flags);
            reader.Read(out m_Month);
            reader.Read(out m_Area);
            reader.Read(out m_Subject);
            reader.Read(out m_Count);
            reader.Read(out m_Total);
            reader.Read(out m_Key);
            reader.Read(out m_Day);
            reader.Read(out m_Spare);
        }
    }
}
