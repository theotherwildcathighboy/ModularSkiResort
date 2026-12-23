// Serializable record of the slide whose debris lies on a trail, on the trail entity beside SkiTrailHazard (which keeps the closure:
// the debris span along the spine and the until frame). The path itself is not saved: SlidePathRules walks it again from the release
// point over the terrain, m_LengthCm long. World coordinates, so a split, a joined or a redrawn trail needs no conversion.
// Valid only while m_UntilFrame equals the hazard's m_DebrisUntilFrame. Absent or not valid = a slide of 1.0.0 to 1.1.3:
// SlidePathRules.Legacy derives a size 3 slide from the saved span. An older build skips this unknown type and draws its own look.
// Layout v1 (27 bytes): frozen once released; a new field goes in a new type. SPARE RULE: a later build gives other m_Flags bits or
// m_Spare a meaning without a version bump, so a writer that changes a record changes only its own fields (Until, As).

using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailSlide, SkiResortMod")]
    public struct SkiTrailSlide : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0: the slide came from another trail and only crosses this one (that trail draws its relief).</summary>
        public const byte FlagCrossed = 1;

        /// <summary>The avalanche's size, 1 to 5.</summary>
        public byte m_Size;
        public byte m_Flags;
        /// <summary>The release point, the path's length crown to toe and the deposit's half width (cm).</summary>
        public int m_ReleaseXCm, m_ReleaseZCm, m_LengthCm, m_HalfWidthCm;
        /// <summary>The debris' until frame this record belongs to.</summary>
        public int m_UntilFrame;
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW slide.</summary>
        public static SkiTrailSlide New(byte size, float2 release, float lengthM, float halfWidthM) => new SkiTrailSlide
        {
            m_Size = size, m_ReleaseXCm = (int)math.round(release.x * 100f), m_ReleaseZCm = (int)math.round(release.y * 100f),
            m_LengthCm = (int)math.round(lengthM * 100f), m_HalfWidthCm = (int)math.round(halfWidthM * 100f), m_Version = CurrentVersion,
        };

        public float2 Release => new float2(m_ReleaseXCm, m_ReleaseZCm) / 100f;
        public float LengthM => m_LengthCm / 100f;
        public float HalfWidthM => m_HalfWidthCm / 100f;
        public bool Crossed => (m_Flags & FlagCrossed) != 0;

        /// <summary>The same slide: one release point and one until frame (on the trail it left and on every trail it crosses).</summary>
        public bool Same(in SkiTrailSlide o) => m_ReleaseXCm == o.m_ReleaseXCm && m_ReleaseZCm == o.m_ReleaseZCm && m_UntilFrame == o.m_UntilFrame;

        /// <summary>The value for the debris that lies until <paramref name="untilFrame"/>; every other field as read.</summary>
        public SkiTrailSlide Until(int untilFrame)
        {
            SkiTrailSlide v = this;
            v.m_UntilFrame = untilFrame;
            return v;
        }

        /// <summary>The value for a trail the slide only crosses, or for the one it left; every other bit and field as read.</summary>
        public SkiTrailSlide As(bool crossed)
        {
            SkiTrailSlide v = this;
            v.m_Flags = (byte)(crossed ? m_Flags | FlagCrossed : m_Flags & ~FlagCrossed);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion, size = m_Size, flags = m_Flags;
            writer.Write(version);
            writer.Write(size);
            writer.Write(flags);
            writer.Write(m_ReleaseXCm);
            writer.Write(m_ReleaseZCm);
            writer.Write(m_LengthCm);
            writer.Write(m_HalfWidthCm);
            writer.Write(m_UntilFrame);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Size);
            reader.Read(out m_Flags);
            reader.Read(out m_ReleaseXCm);
            reader.Read(out m_ReleaseZCm);
            reader.Read(out m_LengthCm);
            reader.Read(out m_HalfWidthCm);
            reader.Read(out m_UntilFrame);
            reader.Read(out m_Spare);
        }
    }
}
