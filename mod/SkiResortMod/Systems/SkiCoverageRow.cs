// Serializable bowl coverage row, a buffer element on a Bowl-kind trail entity (1.1, PLAN-1.1 T4; LAYOUT-REVIEW 3.6, "New persisted types"
// row 20; PLAN-1.1-CRITIQUE finding 7: the coverage has an owner, the trail).
// THE SAVE CONTRACT: one element holds 64 cells of one row of a WORLD-ALIGNED grid whose cell is the owning trail's SkiTrail.m_StepCm
// (P6: the cell size is stored once, on the owner). Cell (cx, cz) covers x in [cx, cx + 1) x step, z in [cz, cz + 1) x step (cm);
// m_Key = (cz << 16) | (cx >> 6 & 0xFFFF): the row in the high 16 bits and the 64-cell column chunk in the low 16 bits, both signed
// 16-bit (CoverageMask.Key / RowOf / ChunkOf). Cell 8j + b of the chunk is byte b (little end first) of m_Cj. One u8 per cell: 0 = not in
// the bowl, 255 = fully in it, values between = the feathered edge. The bowl's mask is the truth (brushed, holes allowed: a tree island is
// a hole); the trail's SkiTrailPoint buffer is only its generated main fall line (CoverageRules.FallLines), which a later build may
// regenerate at will. Elements are written sorted by (row, chunk) and an all-zero chunk is never written; a reader must not depend on
// either (CoverageRules.FromRows takes any order; a duplicate key: the later one wins, logged by the caller).
// Layout v1 (69 bytes per element): the version byte, m_Key (i32), m_C0..m_C7 (i64). No spare: every byte is data. A new field is a new
// type (an index-aligned companion buffer, P7). Never rename the type or move its namespace without [FormerlySerializedAs].
// It lives and dies with the trail entity: no tile entities, no owner link, no orphan sweep (LAYOUT-REVIEW 3.6). Mod-less or 1.0.x, the block
// is skipped as an unknown type (T1 S4: one "Not serializable type" line, 0 errors).

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiCoverageRow, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiCoverageRow : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>(row &lt;&lt; 16) | (chunk &amp; 0xFFFF), both signed 16-bit (CoverageMask.Key).</summary>
        public int m_Key;

        /// <summary>Eight cells each, one byte per cell, cell 8j + b in byte b of m_Cj.</summary>
        public long m_C0, m_C1, m_C2, m_C3, m_C4, m_C5, m_C6, m_C7;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>The element of a plain mask row.</summary>
        public static SkiCoverageRow Of(MaskRow r) => new SkiCoverageRow
        {
            m_Key = r.Key,
            m_C0 = r.C0, m_C1 = r.C1, m_C2 = r.C2, m_C3 = r.C3, m_C4 = r.C4, m_C5 = r.C5, m_C6 = r.C6, m_C7 = r.C7,
            m_Version = CurrentVersion,
        };

        /// <summary>The plain mask row of this element (CoverageRules reads these).</summary>
        public MaskRow ToMaskRow() => new MaskRow
        {
            Key = m_Key,
            C0 = m_C0, C1 = m_C1, C2 = m_C2, C3 = m_C3, C4 = m_C4, C5 = m_C5, C6 = m_C6, C7 = m_C7,
        };

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Key);
            writer.Write(m_C0);
            writer.Write(m_C1);
            writer.Write(m_C2);
            writer.Write(m_C3);
            writer.Write(m_C4);
            writer.Write(m_C5);
            writer.Write(m_C6);
            writer.Write(m_C7);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Key);
            reader.Read(out m_C0);
            reader.Read(out m_C1);
            reader.Read(out m_C2);
            reader.Read(out m_C3);
            reader.Read(out m_C4);
            reader.Read(out m_C5);
            reader.Read(out m_C6);
            reader.Read(out m_C7);
        }
    }
}
