// Serializable number of pumps a pump house has, on the building. A saved component: its type name and layout are a save-format
// contract (SaveLayouts). SkiOperationsSystem writes it when the player buys or sells a pump. Absent = 1, the one that comes with it.
// An older build skips this unknown type and loses the bought pumps (its own rules do not ask for a pump house).
// Layout v1 (6 bytes): it never changes once released. A new field goes in a new type.
// SPARE RULE: a later build gives m_Spare a meaning WITHOUT a version bump, so a writer changes only its own field on the value as read
// (WithPumps); never `new SkiPumpHouse(...)` over an existing value. Gate: SaveBatch SL-OP.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiPumpHouse, SkiResortMod")]
    public struct SkiPumpHouse : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>1 to 4 (SnowCapacityRules.ClampPumps holds a value outside).</summary>
        public byte m_Pumps;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiPumpHouse(byte pumps)
        {
            m_Pumps = pumps;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>This value with another number of pumps; the spare and the version as read.</summary>
        public SkiPumpHouse WithPumps(byte pumps)
        {
            SkiPumpHouse v = this;
            v.m_Pumps = pumps;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Pumps);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Pumps);
            reader.Read(out m_Spare);
        }
    }
}
