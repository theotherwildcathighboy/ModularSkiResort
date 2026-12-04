// Serializable trail point, a buffer element on the trail entity (1.1, PLAN-1.1 T2a; "New persisted types" row 18, W16).
// THE SAVE CONTRACT: the spine is the polyline through these points, in order (= skiing direction). Positions and the full width are in
// cm; the spine is centered between the two walls (one width per point, T0 S1: two half-widths fit no better). Height is never stored:
// the terrain is the truth. The smoothing that produced the points is not part of the contract (TrailRules header).
// Layout v1 (21 bytes per point): m_X, m_Z (i32 cm), m_Width (i32 cm, full width), m_Flags (i32, TrailRules.Point*: control node, hard
// corner, width by hand; bits 3-4 reserved for "no sign here" and rope line), m_Aux (i32, reserved, 0; a candidate is a height offset).
// SPARE RULE (layout review P3): keep unknown flag bits and m_Aux as read (WithFlags / WithPlace / WithWidth). Gate: SaveBatch SL-TR.
// This layout never changes; a new field is a new type (a second, index-aligned buffer, P7). Never rename the type or move its
// namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailPoint, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiTrailPoint : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>Plan position in cm.</summary>
        public int m_X;
        public int m_Z;

        /// <summary>Full width in cm, centered on the spine.</summary>
        public int m_Width;

        /// <summary>TrailRules.Point* bits. Keep unknown bits as read.</summary>
        public int m_Flags;

        /// <summary>Reserved, 0 in 1.1. Keep as read.</summary>
        public int m_Aux;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW point. Over an existing point use the With* helpers.</summary>
        public static SkiTrailPoint New(int xCm, int zCm, int widthCm, int flags)
        {
            return new SkiTrailPoint { m_X = xCm, m_Z = zCm, m_Width = widthCm, m_Flags = flags, m_Aux = 0, m_Version = CurrentVersion };
        }

        /// <summary>The point with only the bits in <paramref name="mask"/> set from <paramref name="bits"/>.</summary>
        public SkiTrailPoint WithFlags(int mask, int bits)
        {
            SkiTrailPoint v = this;
            v.m_Flags = (m_Flags & ~mask) | (bits & mask);
            return v;
        }

        /// <summary>The point moved (flags and aux as read).</summary>
        public SkiTrailPoint WithPlace(int xCm, int zCm)
        {
            SkiTrailPoint v = this;
            v.m_X = xCm;
            v.m_Z = zCm;
            return v;
        }

        /// <summary>The point with only the width changed.</summary>
        public SkiTrailPoint WithWidth(int widthCm)
        {
            SkiTrailPoint v = this;
            v.m_Width = widthCm;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_X);
            writer.Write(m_Z);
            writer.Write(m_Width);
            writer.Write(m_Flags);
            writer.Write(m_Aux);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_X);
            reader.Read(out m_Z);
            reader.Read(out m_Width);
            reader.Read(out m_Flags);
            reader.Read(out m_Aux);
        }
    }
}
