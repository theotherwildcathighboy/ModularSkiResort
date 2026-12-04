// Serializable per-segment trail snow, a buffer element on the trail entity (1.1, PLAN-1.1 T3; "New persisted types" row 19).
// THE SAVE CONTRACT: one element per TrailRules segment of SkiTrail.m_StepCm along the spine (1000 cm = 10 m in 1.1), from the spine's
// first point in skiing direction. A length mismatch at load (the spine was edited by a build that did not resample, or the step
// changed) resamples by arc length (TrailSnowRules.Resample) and logs; it never errors. The open state is not here: SkiTrail.m_Flags
// bit 7 (TrailRules.FlagOpen). Gun hysteresis and continuity bands are rebuilt at load (they are seconds of state).
// Layout v1 (25 bytes per segment):
//   m_DepthMm (i32, the MADE pack depth in whole mm; the live model keeps a float, natural snow is re-read from the grid at load),
//   m_Wear (i32, traffic wear in permille of a full chop-up; grooming resets it; critique finding 7),
//   m_GroomFrame (i32, the simulation frame of the last grooming pass, 0 = never; a frame stamp, never an age),
//   m_IceFrame (i32, the frame the segment iced over, 0 = not icy; a frame stamp),
//   m_Flags (i32, TrailSnowRules.Seg* bits: guns making, bare; higher bits reserved),
//   m_Aux (i32, the natural depth in whole mm when the segment last froze; the "fresh snow covers the ice" test reads it).
// SPARE RULE (layout review P3): keep unknown flag bits as read (WithFlags). Gate: SaveBatch SL-TS.
// This layout never changes; a new field is a new type (a second, index-aligned buffer, P7). Never rename the type or move its
// namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailSnow, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiTrailSnow : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>Made pack depth in whole mm.</summary>
        public int m_DepthMm;

        /// <summary>Traffic wear, permille (0 = fresh corduroy, 1000 = chopped up).</summary>
        public int m_Wear;

        /// <summary>Simulation frame of the last grooming pass, 0 = never.</summary>
        public int m_GroomFrame;

        /// <summary>Simulation frame the segment iced over, 0 = not icy.</summary>
        public int m_IceFrame;

        /// <summary>TrailSnowRules.Seg* bits. Keep unknown bits as read.</summary>
        public int m_Flags;

        /// <summary>Natural depth in mm when the segment iced (0 otherwise).</summary>
        public int m_Aux;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW segment. Over an existing segment change fields on the value as read.</summary>
        public static SkiTrailSnow New(int depthMm)
        {
            return new SkiTrailSnow { m_DepthMm = depthMm, m_Version = CurrentVersion };
        }

        /// <summary>The segment with only the bits in <paramref name="mask"/> set from <paramref name="bits"/>.</summary>
        public SkiTrailSnow WithFlags(int mask, int bits)
        {
            SkiTrailSnow v = this;
            v.m_Flags = (m_Flags & ~mask) | (bits & mask);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_DepthMm);
            writer.Write(m_Wear);
            writer.Write(m_GroomFrame);
            writer.Write(m_IceFrame);
            writer.Write(m_Flags);
            writer.Write(m_Aux);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_DepthMm);
            reader.Read(out m_Wear);
            reader.Read(out m_GroomFrame);
            reader.Read(out m_IceFrame);
            reader.Read(out m_Flags);
            reader.Read(out m_Aux);
        }
    }
}
