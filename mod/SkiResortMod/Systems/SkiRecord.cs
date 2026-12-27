// Serializable record of a ski area or of the city ("busiest day", "largest avalanche"): one row per kind in a buffer on the Welcome Sign, and on the
// CITY entity for the avalanches outside the ski areas. After the sign is bulldozed the buffer waits at one of its lifts. SkiRecordSystem is the one
// writer, SkiRecordRules says what beats a record. No buffer = a save from before the records. An older build skips this type.
// Layout v1 (35 bytes): frozen once released; a new field goes in a new type. A kind's meaning is frozen too: a new meaning is a new kind.
// SPARE RULE: a later build gives another bit of m_Flags, or m_Spare of another kind, a meaning without a version bump, so a writer changes only its
// own fields of the row there is. A row of an unknown kind stays as read and the hub does not draw it.
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-RC.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts RECORD. Saved numbers: append only, never renumber or reuse one. A day's date is its month.</summary>
    public enum SkiRecordKind : byte
    {
        None = 0,
        /// <summary>Skiers who arrived in one day.</summary>
        BusiestDay = 1,
        /// <summary>Lift rides in one day.</summary>
        Rides = 2,
        /// <summary>People in one line, at the lift m_Subject.</summary>
        Line = 3,
        /// <summary>Meters of lift rise the citizen m_Subject skied down in one day.</summary>
        Vertical = 4,
        /// <summary>Guests in one season; m_Month = its last month with guests.</summary>
        SeasonGuests = 5,
        /// <summary>Income minus costs of one season that is over; m_Month = its last month with guests.</summary>
        SeasonNet = 6,
        /// <summary>Months with skiers in one season; m_Month = the last one.</summary>
        SeasonMonths = 7,
        /// <summary>Snow depth at the top, cm.</summary>
        Depth = 8,
        /// <summary>New snow at the top in 24 hours, cm.</summary>
        NewSnow = 9,
        /// <summary>Avalanche size 1 to 5, m_Extra = its length in m, VolumeM3 = its snow, on the trail m_Subject (city: the place it hit, or nothing).</summary>
        Avalanche = 10,
        /// <summary>Avalanches in one day.</summary>
        AvalanchesDay = 11,
        /// <summary>Buildings one avalanche destroyed, on the trail m_Subject (city: the place it hit).</summary>
        BuildingsLost = 12,
        /// <summary>Months without an injured skier: the longest run that is over (it ended in m_Month). m_Extra = the month in which the run of now began,
        /// moved on by every month in which no avalanche could injure anybody.</summary>
        NoInjury = 13,
        /// <summary>Wild trees one avalanche broke, on the trail m_Subject.</summary>
        TreesLost = 14,
        /// <summary>Build price of the buildings one avalanche destroyed, on the trail m_Subject.</summary>
        AvalancheCost = 15,
        /// <summary>As Avalanche: one that the patrol or a cannon started. No other avalanche kind counts those.</summary>
        BlastedAvalanche = 16,
        /// <summary>As Avalanche, from size 3 on: it injured nobody and destroyed no building.</summary>
        CloseCall = 17,
    }

    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiRecord, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiRecord : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0, NoInjury: the run of now began with an injury, not with the area's first skier.</summary>
        public const byte FlagAfterInjury = 1 << 0;

        /// <summary>SkiRecordKind.</summary>
        public byte m_Kind;
        public byte m_Flags;
        /// <summary>SkiMoneyRules.MonthKey of the record.</summary>
        public int m_Month;
        public int m_Value;
        public int m_Extra;
        /// <summary>The record as it stood before the season of m_Month. 0 = there was none.</summary>
        public int m_Before;
        /// <summary>The month of the first value of this kind. No news in its season.</summary>
        public int m_Since;
        /// <summary>The last season (SeasonReportRules.SeasonOfKey) in which the news told of this record. 0 = never.</summary>
        public int m_Told;
        /// <summary>The lift's base station, the trail, the citizen or the place. Null after a load = it was gone at save time.</summary>
        public Entity m_Subject;
        /// <summary>The kinds of SkiRecordRules.ByVolume: the snow in m³, 0 = not known. Else 0.</summary>
        public int m_Spare;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW row.</summary>
        internal static SkiRecord New(SkiRecordKind kind, int month, int value, int extra = 0, Entity subject = default, int volumeM3 = 0) => new SkiRecord
        {
            m_Kind = (byte)kind, m_Month = month, m_Value = value, m_Extra = extra, m_Since = month, m_Subject = subject, m_Spare = volumeM3, m_Version = CurrentVersion,
        };

        internal SkiRecordKind Kind => (SkiRecordKind)m_Kind;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion, kind = m_Kind, flags = m_Flags;
            writer.Write(version);
            writer.Write(kind);
            writer.Write(flags);
            writer.Write(m_Month);
            writer.Write(m_Value);
            writer.Write(m_Extra);
            writer.Write(m_Before);
            writer.Write(m_Since);
            writer.Write(m_Told);
            writer.Write(m_Subject);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Kind);
            reader.Read(out m_Flags);
            reader.Read(out m_Month);
            reader.Read(out m_Value);
            reader.Read(out m_Extra);
            reader.Read(out m_Before);
            reader.Read(out m_Since);
            reader.Read(out m_Told);
            reader.Read(out m_Subject);
            reader.Read(out m_Spare);
        }
    }
}
