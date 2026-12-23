// Serializable lesson price of a ski area, on its Welcome Sign beside SkiPassPlan. A saved component: its type name and layout are a
// save-format contract (SaveLayouts). SkiLiftTicketSystem.EditArea writes it. Absent, or without the own flag, = the default: the Options
// value LessonMultiplier times the area's lift ticket, as in every older save. An older build skips this unknown type.
// Layout v1 (13 bytes): it never changes once released.
// SPARE RULE: a later build gives other bits and m_Spare a meaning WITHOUT a version bump, so a writer changes the value as read (Own,
// Default); never `new SkiLessonPrice(...)` over an existing value. Gate: SaveBatch SL-LP.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiLessonPrice, SkiResortMod")]
    public struct SkiLessonPrice : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The area has its own price (m_Price), else the default.</summary>
        public const int FlagOwn = 1 << 0;

        public int m_Flags;

        /// <summary>The area's own price of a lesson, in money (read with FlagOwn only).</summary>
        public int m_Price;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiLessonPrice(int price)
        {
            m_Flags = FlagOwn;
            m_Price = price;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        public bool IsOwn => (m_Flags & FlagOwn) != 0;

        /// <summary>This value with an own price; the other bits, the spare and the version as read.</summary>
        public SkiLessonPrice Own(int price)
        {
            SkiLessonPrice v = this;
            v.m_Flags |= FlagOwn;
            v.m_Price = price;
            return v;
        }

        /// <summary>This value back on the default price; everything else as read.</summary>
        public SkiLessonPrice Default()
        {
            SkiLessonPrice v = this;
            v.m_Flags &= ~FlagOwn;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_Price);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_Price);
            reader.Read(out m_Spare);
        }
    }
}
