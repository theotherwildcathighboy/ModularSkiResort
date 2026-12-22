// Serializable number of a lift among the lifts of its ski area ("Lift 4"), a persisted component on both of its station buildings. Its type
// name and layout v1 (21 bytes) are a save-format contract (SaveLayouts): a released layout never changes, new fields go in a new type.
// SPARE RULE: a later build gives m_Spare or another m_Flags bit a meaning WITHOUT a version bump, so every writer reads the whole value and
// changes only its own fields (WithNumber); never `new SkiLiftNumber(...)` over an existing value. Gate: SaveBatch SL-LN.
// Never rename the type or move its namespace without [FormerlySerializedAs].
// Engine notes: EngineNotes/LiftNumberSystem.md

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiLiftNumber, SkiResortMod")]
    public struct SkiLiftNumber : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0: a complete lift had this number (a station that never carried one gives way to it).</summary>
        public const int FlagComplete = 1 << 0;

        /// <summary>The Welcome Sign this number was given for. Null: given to a lift on no sign, or the sign was gone at save time.</summary>
        public Entity m_Sign;

        /// <summary>1 and up, unique per sign among the lifts.</summary>
        public int m_Number;

        /// <summary>The lift's other station when the number was written (a station two lifts share, and a copied station, are told apart by
        /// it). Null: none yet, or it was gone at save time.</summary>
        public Entity m_Partner;

        /// <summary>FlagComplete. Other bits reserved: keep as read.</summary>
        public int m_Flags;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this number was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW value (a station that has none). Over an existing value use WithNumber.</summary>
        public SkiLiftNumber(Entity sign, int number, Entity partner, bool complete)
        {
            m_Sign = sign;
            m_Number = number;
            m_Partner = partner;
            m_Flags = complete ? FlagComplete : 0;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        public bool Complete => (m_Flags & FlagComplete) != 0;

        /// <summary>This value with another sign, number, partner and complete bit; the other bits, the spare and the version as
        /// read.</summary>
        public SkiLiftNumber WithNumber(Entity sign, int number, Entity partner, bool complete)
        {
            SkiLiftNumber v = this;
            v.m_Sign = sign;
            v.m_Number = number;
            v.m_Partner = partner;
            v.m_Flags = complete ? m_Flags | FlagComplete : m_Flags & ~FlagComplete;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Sign);     // remapped on load (Owner.cs:17)
            writer.Write(m_Number);
            writer.Write(m_Partner);
            writer.Write(m_Flags);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Sign);  // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_Number);
            reader.Read(out m_Partner);
            reader.Read(out m_Flags);
            reader.Read(out m_Spare);
        }
    }
}
