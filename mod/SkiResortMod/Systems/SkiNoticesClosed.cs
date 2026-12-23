// Serializable marks of the hub notices the player has closed for good, on the CITY entity. A saved component: its type name and layout are
// a save-format contract (SaveLayouts). SkiOperationsSystem writes it. Absent = none closed.
// The city entity has no PrefabRef: LeftoverRecords.Query leaves entities with Game.City.City out.
// Layout v1 (9 bytes): it never changes once released. A new notice takes the next free bit.
// SPARE RULE: a later build gives other bits and m_Spare a meaning WITHOUT a version bump, so a writer only adds its own bit on the value
// as read (With); never `new SkiNoticesClosed(...)` over an existing value. Gate: SaveBatch SL-OP.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiNoticesClosed, SkiResortMod")]
    public struct SkiNoticesClosed : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The notice about the free season before the grooming shed and the pump house are needed.</summary>
        public const int OperationsGrace = 1 << 0;

        public int m_Flags;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiNoticesClosed(int flags)
        {
            m_Flags = flags;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>This value with one more notice closed; the other bits, the spare and the version as read.</summary>
        public SkiNoticesClosed With(int flag)
        {
            SkiNoticesClosed v = this;
            v.m_Flags |= flag;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_Spare);
        }
    }
}
