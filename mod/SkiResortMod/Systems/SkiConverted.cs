// Serializable conversion mark of one OLD run area (1.1, PLAN-1.1 T5; "New persisted types" row 21). TrailConvertSystem writes it in the
// frame that creates the area's trails (or plans it as lost). The area then stays in the save, out of service, until the player chooses
// "Keep trails" (the area is deleted) or "Undo conversion" (the mark and the trails go, the area is a run again).
// This mark is the only truth for "converted" (TrailSystem.IsShadowedArea). Why a saved mark and not only "the m_Source of a live trail":
// a lost run has no trail. Why not Game.Tools.Hidden: it is not saved (IComponentData without ISerializable, 1.7.0f1), vanilla tools add
// and strip it on any hover, and no render, raycast or search system reads it on an area. TrailConvertSystem keeps Hidden on marked areas
// for the name and the overlap check only.
// A build that does not know the type skips it cleanly (ComponentSerializer.cs:51-73, the SkiTrackPack precedent): in 1.0.x the area
// loads as a normal, visible run again. That is the rollback path (G-M D).
// Layout v1 (13 bytes): version (u8), m_Flags (i32: low byte = ConvertClass; other bits reserved), m_Trail (entity: the first trail made
// from the area, Null for a lost run; information only, the trails' m_Source is the link the code follows), m_Spare (i32, reserved, 0).
// SPARE RULE (layout review P3): a later build gives other m_Flags bits or m_Spare a meaning WITHOUT a version bump. So every writer reads
// the whole value and changes only its own bits; never `new SkiConverted(...)` over an existing value. Gate: SaveBatch SL-CN.
// This layout never changes; a new field is a new type. Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>The conversion class of one old run (SkiConverted.m_Flags' low byte; TrailConvertRules routes a run to one). Saved: never
    /// renumber.</summary>
    public enum ConvertClass : byte
    {
        None = 0,
        Corridor = 1,
        Network = 2,
        Bowl = 3,
        Lost = 4,
    }

    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiConverted, SkiResortMod")]
    public struct SkiConverted : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The bits of m_Flags that hold the ConvertClass.</summary>
        public const int ClassMask = 0xFF;

        /// <summary>Low byte: the ConvertClass. Other bits reserved: keep them as read.</summary>
        public int m_Flags;

        /// <summary>The first trail made from this area (Null for a lost run). Information only.</summary>
        public Entity m_Trail;

        /// <summary>Reserved, 0 in 1.1. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW mark (an area that has none).</summary>
        public static SkiConverted New(ConvertClass cls, Entity trail)
        {
            return new SkiConverted
            {
                m_Flags = (int)cls & ClassMask,
                m_Trail = trail,
                m_Spare = 0,
                m_Version = CurrentVersion,
            };
        }

        public ConvertClass Class => (ConvertClass)(m_Flags & ClassMask);

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_Trail);   // remapped on load (Owner.cs:17)
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_Trail);   // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_Spare);
        }
    }
}
