// Serializable snow load of one trail's start zone (rules: SlopeLoadRules.cs), on the trail entity beside SkiTrailHazard.
// Absent = load 0 (an older save, a new trail): SkiHazardSystem adds it at its first pass. An older build skips this unknown type.
// Layout v1 (17 bytes): frozen once released; a new field goes in a new type. SPARE RULE: a later build gives other m_Flags bits or
// m_Spare a meaning without a version bump, so a writer changes only its own fields (With).
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-TL.

using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailLoad, SkiResortMod")]
    public struct SkiTrailLoad : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags: the player ordered the large blast, or keeps the trail closed instead.</summary>
        public const int FlagOrdered = 1 << 0, FlagKept = 1 << 1;
        /// <summary>m_Flags: the player let a morning's blast go by ("stay closed"), so the load may pass SlopeLoadRules.HighM.</summary>
        public const int FlagSkipped = 1 << 2;
        private const int OwnFlags = FlagOrdered | FlagKept | FlagSkipped;

        /// <summary>The load in mm of snow as it falls.</summary>
        public int m_LoadMm;
        /// <summary>The hour of the year's table up to which the snow is counted.</summary>
        public int m_Hour;
        public int m_Flags;
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A trail that has none: no load, counted from <paramref name="hour"/> on.</summary>
        public static SkiTrailLoad New(int hour) => new SkiTrailLoad { m_Hour = hour, m_Version = CurrentVersion };

        public float LoadM => m_LoadMm / 1000f;

        /// <summary>The value with another load; <paramref name="flags"/>: the player's choice bits. Every other field as read.</summary>
        public SkiTrailLoad With(float loadM, int hour, int flags)
        {
            SkiTrailLoad v = this;
            v.m_LoadMm = (int)math.round(math.max(0f, loadM) * 1000f);
            v.m_Hour = hour;
            v.m_Flags = (m_Flags & ~OwnFlags) | (flags & OwnFlags);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;   // a typed local pins the IWriter.Write(byte) overload
            writer.Write(version);
            writer.Write(m_LoadMm);
            writer.Write(m_Hour);
            writer.Write(m_Flags);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_LoadMm);
            reader.Read(out m_Hour);
            reader.Read(out m_Flags);
            reader.Read(out m_Spare);
        }
    }
}
