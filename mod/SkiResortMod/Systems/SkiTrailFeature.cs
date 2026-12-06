// Serializable terrain park feature, a buffer element on a park trail (1.1 T355c, T355-DESIGN section 2.1, owner call 1 option B). One element
// per feature the player bought: what (m_Kind, m_Size) and where (the plan position of its takeoff, cm). THE SAVE CONTRACT: a feature
// belongs to exactly the trail that holds it; its pose is derived (TerrainParkRules.Pose: it faces down the spine, its height is the terrain's), so
// orientation and height are never stored. A load and every edit re-project the position onto the spine (TerrainParkRules.Distribute).
// The list holds the player's purchases (like the spine points), not the props: the props stand derived and never saved (ParkFeatureSystem),
// so the PIPELINE rule "a flag on the owner, never a list of the derived objects" holds.
// Layout v1 (23 bytes per feature): m_X, m_Z (i32 cm), m_Kind (u8, TerrainParkRules.Kind*), m_Size (u8, 0 S / 1 M / 2 L for kickers, 0 else), m_Flags
// (i32: bit 0 lateral by hand (Alt), bit 1 mirrored; the rest reserved, kept as read), m_Paid (i32: what this feature paid, the refund; also
// summed into SkiTrail.m_Paid as every edit is), m_Aux (i32, reserved, 0).
// SPARE RULE (layout review P3): keep unknown kinds, flag bits and m_Aux as read (WithPlace). An unknown kind is kept and never stood.
// This layout never changes; a new field is a new type. Never rename the type or move its namespace without [FormerlySerializedAs].
// Gate: SaveBatch SL-TF.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailFeature, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiTrailFeature : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>Plan position of the takeoff in cm (on the feature lane, or off it by hand: FlagLateral).</summary>
        public int m_X;
        public int m_Z;

        /// <summary>TerrainParkRules.Kind*. Unknown values are kept as read and not stood.</summary>
        public byte m_Kind;

        /// <summary>0 S, 1 M, 2 L for a kicker; 0 for a fixed-size feature.</summary>
        public byte m_Size;

        /// <summary>TerrainParkRules.FeatureFlag* bits. Keep unknown bits as read.</summary>
        public int m_Flags;

        /// <summary>What this feature paid (its refund). SkiTrail.m_Paid holds it too.</summary>
        public int m_Paid;

        /// <summary>Reserved, 0 in 1.1. Keep as read.</summary>
        public int m_Aux;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW feature. Over an existing one use WithPlace.</summary>
        public static SkiTrailFeature New(int xCm, int zCm, byte kind, byte size, int flags, int paid)
        {
            return new SkiTrailFeature
            {
                m_X = xCm, m_Z = zCm, m_Kind = kind, m_Size = size, m_Flags = flags, m_Paid = paid, m_Aux = 0, m_Version = CurrentVersion,
            };
        }

        /// <summary>The feature moved (a re-projection after an edit): kind, size, flags, paid and aux as read.</summary>
        public SkiTrailFeature WithPlace(int xCm, int zCm)
        {
            SkiTrailFeature v = this;
            v.m_X = xCm;
            v.m_Z = zCm;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_X);
            writer.Write(m_Z);
            byte kind = m_Kind;
            writer.Write(kind);
            byte size = m_Size;
            writer.Write(size);
            writer.Write(m_Flags);
            writer.Write(m_Paid);
            writer.Write(m_Aux);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_X);
            reader.Read(out m_Z);
            reader.Read(out m_Kind);
            reader.Read(out m_Size);
            reader.Read(out m_Flags);
            reader.Read(out m_Paid);
            reader.Read(out m_Aux);
        }
    }
}
