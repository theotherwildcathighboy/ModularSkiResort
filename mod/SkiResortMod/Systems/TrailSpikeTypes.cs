#if SKI_DEV
// T1 spike probe types (round r8/t1-spikes, PLAN-1.1 T1 block). Dev builds only (SKI_DEV): the Release DLL has none of them, they are not in
// SaveLayouts and they never ship. They stand in for the 1.1 rows 17, 18 and 20 (LAYOUT-REVIEW section 6) on a prefab-less probe trail
// entity, so one save answers the trail-entity probe questions:
//   LQ1  what a mod-less load leaves of a prefab-less entity whose every block is skipped, and its cost;
//   LQ3  whether the vanilla NameSystem saves a custom name on a prefab-less entity;
//   LQ4  what 1.0.5 / 1.0.6 do with a glade tree and a gun whose m_Run is this non-area entity.
// Shapes follow the planned rows (the same kinds, a version byte first), names carry "Probe" so a probe save can never be mistaken for a
// 1.1 save. The [FormerlySerializedAs] self-alias follows the SkiRunBinding.cs SELF-ALIAS rule (keys unique across the mod).
// Results: docs/research/1.1/T1-SPIKES.md (main checkout, git-ignored).

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>The probe trail's own component (a subset of planned row 17 SkiTrail): marks the entity as a probe trail.</summary>
    [FormerlySerializedAs("SkiResortMod.Systems.SkiProbeTrail, SkiResortMod")]
    public struct SkiProbeTrail : IComponentData, IQueryTypeParameter, ISerializable
    {
        public const byte CurrentVersion = 1;

        /// <summary>0 bulk filler (LQ1 cost), 1 the probe trail.</summary>
        public byte m_Kind;
        public int m_Flags;
        /// <summary>Planned row 17 P6: the arc length of one snow element, for a Bowl the mask cell size (cm).</summary>
        public int m_StepCm;
        /// <summary>A recognizable value (the sim frame at creation), so a reload can be matched to the created entity.</summary>
        public int m_Created;
        public byte m_Version;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Kind);
            writer.Write(m_Flags);
            writer.Write(m_StepCm);
            writer.Write(m_Created);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Kind);
            reader.Read(out m_Flags);
            reader.Read(out m_StepCm);
            reader.Read(out m_Created);
        }
    }

    /// <summary>Planned row 18 SkiTrailPoint, same fields: position and half-widths in cm, order = skiing direction.</summary>
    [FormerlySerializedAs("SkiResortMod.Systems.SkiProbeTrailPoint, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiProbeTrailPoint : IBufferElementData, ISerializable
    {
        public const byte CurrentVersion = 1;

        public int m_X, m_Z, m_Left, m_Right, m_Flags, m_Aux;
        public byte m_Version;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_X);
            writer.Write(m_Z);
            writer.Write(m_Left);
            writer.Write(m_Right);
            writer.Write(m_Flags);
            writer.Write(m_Aux);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_X);
            reader.Read(out m_Z);
            reader.Read(out m_Left);
            reader.Read(out m_Right);
            reader.Read(out m_Flags);
            reader.Read(out m_Aux);
        }
    }

    /// <summary>Planned row 20 SkiCoverageRow, same fields: the S4 mask store skeleton as rows on the owner entity (no tile entities).
    /// m_Key = row index (high 16 bits) and 64-cell column chunk (low 16 bits); m_C0..m_C7 = 64 u8 coverage cells.</summary>
    [FormerlySerializedAs("SkiResortMod.Systems.SkiProbeCoverageRow, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiProbeCoverageRow : IBufferElementData, ISerializable
    {
        public const byte CurrentVersion = 1;

        public int m_Key;
        public long m_C0, m_C1, m_C2, m_C3, m_C4, m_C5, m_C6, m_C7;
        public byte m_Version;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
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

        /// <summary>A checksum of the 64 cells, so a reload proves the bytes came back.</summary>
        public long Sum() => m_Key ^ m_C0 ^ (m_C1 * 3) ^ (m_C2 * 5) ^ (m_C3 * 7) ^ (m_C4 * 11) ^ (m_C5 * 13) ^ (m_C6 * 17) ^ (m_C7 * 19);
    }
}
#endif
