// Serializable season dates of a ski area, on its Welcome Sign beside SkiPassPlan. A saved component: its type name and layout are a
// save-format contract (SaveLayouts). SkiSeasonSystem.Edit is the one writer. Absent, without the own flag or with a month out of range =
// automatic, as in every older save. An older build skips this unknown type (ComponentSerializer.cs:51-73).
// Layout v1 (17 bytes): it never changes once released.
// SPARE RULE: a later build gives other bits and m_Spare a meaning WITHOUT a version bump, so a writer changes the value as read (Own,
// Automatic); never `new SkiSeasonDates(...)` over an existing value. Gate: SaveBatch SL-SD.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiSeasonDates, SkiResortMod")]
    public struct SkiSeasonDates : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The area has its own months, else automatic.</summary>
        public const int FlagOwn = 1 << 0;

        public int m_Flags;

        /// <summary>The first and the last month of the season (0 = January; read with FlagOwn only).</summary>
        public int m_OpenMonth;
        public int m_CloseMonth;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiSeasonDates(int openMonth, int closeMonth)
        {
            m_Flags = FlagOwn;
            m_OpenMonth = openMonth;
            m_CloseMonth = closeMonth;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        public bool IsOwn => (m_Flags & FlagOwn) != 0;

        /// <summary>This value with own months; the other bits, the spare and the version as read.</summary>
        public SkiSeasonDates Own(int openMonth, int closeMonth)
        {
            SkiSeasonDates v = this;
            v.m_Flags |= FlagOwn;
            v.m_OpenMonth = openMonth;
            v.m_CloseMonth = closeMonth;
            return v;
        }

        /// <summary>Nothing in it that this or a later build reads: the sign needs no such value.</summary>
        public bool IsEmpty => m_Flags == 0 && m_Spare == 0;

        /// <summary>This value back on the automatic dates; everything else as read.</summary>
        public SkiSeasonDates Automatic()
        {
            SkiSeasonDates v = this;
            v.m_Flags &= ~FlagOwn;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_OpenMonth);
            writer.Write(m_CloseMonth);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_OpenMonth);
            reader.Read(out m_CloseMonth);
            reader.Read(out m_Spare);
        }
    }
}
