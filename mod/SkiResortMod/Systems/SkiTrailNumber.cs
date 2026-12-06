// Serializable number of a piste among the pistes of its ski area ("12 Falcon Plunge"). A persisted component on the trail entity: its type
// name and Serialize layout are a save-format contract (see SaveLayouts). TrailNumberSystem (TrailNumberRule) adds and replaces it. One saved
// number per trail, shared by the hub rows, the Plan labels, the EU signs and the trail map pictures (T355-DESIGN section 4). It lives on
// the trail, so a deleted trail frees its number with it. Cat tracks and bowls carry none.
// Layout v1 (13 bytes): after the 1.1 freeze it never changes (no payload length is written). New fields go in a new type.
// SPARE RULE (layout review P3): a later build gives m_Spare a meaning WITHOUT a version bump, so every writer reads the whole value and
// changes only its own field (WithNumber); never `new SkiTrailNumber(...)` over an existing value. Gate: SaveBatch SL-TN.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailNumber, SkiResortMod")]
    public struct SkiTrailNumber : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The Welcome Sign this number was given for. Null after a load means the sign was gone at save time. A trail linked to
        /// another sign than this one is numbered again there.</summary>
        public Entity m_Sign;

        /// <summary>1 and up, unique per sign among the pistes.</summary>
        public int m_Number;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this number was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiTrailNumber(Entity sign, int number)
        {
            m_Sign = sign;
            m_Number = number;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>This value with another sign and number; the spare and the version as read.</summary>
        public SkiTrailNumber WithNumber(Entity sign, int number)
        {
            SkiTrailNumber v = this;
            v.m_Sign = sign;
            v.m_Number = number;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Sign);     // remapped on load (Owner.cs:17)
            writer.Write(m_Number);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Sign);  // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_Number);
            reader.Read(out m_Spare);
        }
    }
}
