// Serializable count of an avalanche cannon's shots in one season, on the building. A saved component: its type name and layout are a
// save-format contract (SaveLayouts). SkiAvalancheCannonSystem writes it when the cannon fires. Absent = it has never fired.
// An older build skips this unknown type and loses the count.
// Layout v1 (13 bytes): it never changes once released. A new field goes in a new type.
// SPARE RULE: a later build gives m_Spare a meaning WITHOUT a version bump, so a writer changes only its own fields on the value as read
// (WithShots); never `new SkiAvalancheCannon(...)` over an existing value. Gate: SaveBatch SL-AK.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiAvalancheCannon, SkiResortMod")]
    public struct SkiAvalancheCannon : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The season of m_Shots (SkiSeasonSystem.KeyOf). Another season = no shots yet.</summary>
        public int m_SeasonKey;

        public int m_Shots;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiAvalancheCannon(int seasonKey, int shots)
        {
            m_SeasonKey = seasonKey;
            m_Shots = shots;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        public int ShotsIn(int seasonKey) => m_SeasonKey == seasonKey ? m_Shots : 0;

        /// <summary>This value with <paramref name="shots"/> more in <paramref name="seasonKey"/>; the spare and the version as read.</summary>
        public SkiAvalancheCannon WithShots(int seasonKey, int shots)
        {
            SkiAvalancheCannon v = this;
            v.m_Shots = ShotsIn(seasonKey) + shots;
            v.m_SeasonKey = seasonKey;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_SeasonKey);
            writer.Write(m_Shots);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_SeasonKey);
            reader.Read(out m_Shots);
            reader.Read(out m_Spare);
        }
    }
}
