// Serializable record of an avalanche outside the ski areas, one row per slide in a buffer on the CITY entity (SkiMapSlideSystem). No
// buffer = nothing going on: the system takes it away with its last row. Only vanilla's own data says what a slide did to the city.
// The city entity has no PrefabRef: LeftoverRecords.Query leaves entities with Game.City.City out.
// Layout v1 (39 bytes): frozen once released; a new field goes in a new type. SPARE RULE: a later build gives other m_Flags bits or m_Spare
// a meaning without a version bump, so a writer changes only its own fields of the row there is.
// Never rename the type or move it to another assembly without [FormerlySerializedAs]. Gate: SaveBatch SL-MS.

using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiMapSlide, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiMapSlide : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_State. Unknown values: keep the row, do nothing with it.</summary>
        public const byte Due = 1, Running = 2, Lying = 3;

        /// <summary>m_Flags bit 0: a small slide that reaches nothing.</summary>
        public const int FlagSmall = 1 << 0;

        public byte m_State;
        /// <summary>The avalanche's size, 1 to 5.</summary>
        public byte m_Size;
        public int m_Flags;
        /// <summary>The release point, the path's length crown to toe and the deposit's half width (cm). The path is walked again from it.</summary>
        public int m_ReleaseXCm, m_ReleaseZCm, m_LengthCm, m_HalfWidthCm;
        /// <summary>The frame it starts (Due, Running) and the one until which its debris lies (Lying).</summary>
        public int m_StartFrame, m_UntilFrame;
        /// <summary>How far down its path (cm) a Running slide has hit what stands there.</summary>
        public int m_FrontCm;
        public int m_Spare;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW slide.</summary>
        internal static SkiMapSlide New(byte size, float2 release, float lengthM, float halfM, bool small, int startFrame) => new SkiMapSlide
        {
            m_State = Due, m_Size = size, m_Flags = small ? FlagSmall : 0, m_ReleaseXCm = (int)math.round(release.x * 100f), m_ReleaseZCm = (int)math.round(release.y * 100f),
            m_LengthCm = (int)math.round(lengthM * 100f), m_HalfWidthCm = (int)math.round(halfM * 100f), m_StartFrame = startFrame, m_Version = CurrentVersion,
        };

        public float2 Release => new float2(m_ReleaseXCm, m_ReleaseZCm) / 100f;
        public float LengthM => m_LengthCm / 100f;
        public float HalfWidthM => m_HalfWidthCm / 100f;
        public bool Small => (m_Flags & FlagSmall) != 0;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion, state = m_State, size = m_Size;
            writer.Write(version);
            writer.Write(state);
            writer.Write(size);
            writer.Write(m_Flags);
            writer.Write(m_ReleaseXCm);
            writer.Write(m_ReleaseZCm);
            writer.Write(m_LengthCm);
            writer.Write(m_HalfWidthCm);
            writer.Write(m_StartFrame);
            writer.Write(m_UntilFrame);
            writer.Write(m_FrontCm);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_State);
            reader.Read(out m_Size);
            reader.Read(out m_Flags);
            reader.Read(out m_ReleaseXCm);
            reader.Read(out m_ReleaseZCm);
            reader.Read(out m_LengthCm);
            reader.Read(out m_HalfWidthCm);
            reader.Read(out m_StartFrame);
            reader.Read(out m_UntilFrame);
            reader.Read(out m_FrontCm);
            reader.Read(out m_Spare);
        }
    }
}
