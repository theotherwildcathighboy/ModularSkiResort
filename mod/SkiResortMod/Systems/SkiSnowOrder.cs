// Serializable place of a gun trail in the player's snowmaking order, on the trail entity. A saved component: its type name and layout are
// a save-format contract (SaveLayouts). SkiOperationsSystem writes it when the player moves a trail in the hub. Absent = the player never
// ordered this trail: it comes after every ordered one, in the default order (SnowCapacityRules.Queue).
// Layout v1 (9 bytes): it never changes once released. A new field goes in a new type.
// SPARE RULE: a later build gives m_Spare a meaning WITHOUT a version bump, so a writer changes only its own field on the value as read
// (WithRank); never `new SkiSnowOrder(...)` over an existing value. Gate: SaveBatch SL-OP.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiSnowOrder, SkiResortMod")]
    public struct SkiSnowOrder : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>1 and up, the lower first. 0 or less counts as not ordered.</summary>
        public int m_Rank;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiSnowOrder(int rank)
        {
            m_Rank = rank;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>This value with another rank; the spare and the version as read.</summary>
        public SkiSnowOrder WithRank(int rank)
        {
            SkiSnowOrder v = this;
            v.m_Rank = rank;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Rank);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Rank);
            reader.Read(out m_Spare);
        }
    }
}
