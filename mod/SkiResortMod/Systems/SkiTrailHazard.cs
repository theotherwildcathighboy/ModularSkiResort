// Serializable hazard state of one trail (1.1 T354a, T354-DESIGN section 2.5), on the trail entity beside SkiTrail. A NEW type with a new
// SaveLayouts row (the row after SkiAbility). Only what cannot be recomputed from the date is saved: the danger, the coverage and the morning
// decision's inputs are pure functions of the weather table, the trails and the buildings (AvalancheRules, PatrolCoverageRules).
// Absent = no hazard state yet: SkiHazardSystem adds it at its first pass with m_ArmFrame = that frame (old saves and new trails start at
// danger 0 and build from the next snowfall). A build without T354 skips the unknown type (ComponentSerializer.cs:51-73, the SkiTrackPack
// precedent): trails load open.
// Layout v1 (37 bytes): version (u8), m_Flags (i32, AvalancheRules.Flag*: bit 0 risk closed, bit 1 debris (T354b), bit 2 control today,
// bit 3 rise closure today; the rest reserved, 0), m_ArmFrame (i32, snow before it never counts), m_UntilFrame (i32, control / rise closure end, 0 = none),
// m_DayKey (i32, the day of the last morning decision, SkiDayRules.DayKey; int.MinValue = none), m_DebrisFromCm and m_DebrisToCm (i32, the
// debris span along the spine, T354b), m_DebrisUntilFrame (i32, T354b), m_Spare and m_Spare2 (i32, reserved, 0;
// the second added before release for T354b's slide-roll marker, critique L1). Frame stamps as i32, as m_GroomFrame.
// 1.1 T354b (no layout change, the spare rule): m_Flags bit 1 FlagDebris with m_DebrisFromCm..m_DebrisToCm (the debris span along the spine)
// and m_DebrisUntilFrame (WithDebris / WithoutDebris); m_Flags bit 4 FlagSlideRolled with m_Spare = the day key of the last slide decision
// (WithSlideDecision: one decision a day, a reload never rolls twice). m_Spare2 stays reserved. A trail piece made by a split or a cut,
// and a trail an undo re-creates, carry the state (ForPiece, TrailSystem's snapshot: fix-check L2).
// SPARE RULE (layout review P3): a later build gives other m_Flags bits or m_Spare a meaning WITHOUT a version bump. So every writer changes
// only its own fields (WithState below, read-modify-write) and keeps the rest as read; never `new SkiTrailHazard(...)` over an existing value.
// Gate: SaveBatch SL-HZ. This layout never changes; a new field is a new type. Never rename the type or move its namespace without
// [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiTrailHazard, SkiResortMod")]
    public struct SkiTrailHazard : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        public int m_Flags;
        public int m_ArmFrame;
        public int m_UntilFrame;
        public int m_DayKey;
        public int m_DebrisFromCm, m_DebrisToCm, m_DebrisUntilFrame;
        public int m_Spare;
        public int m_Spare2;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW value (a trail that has none): armed at <paramref name="armFrame"/>, nothing closed.</summary>
        public static SkiTrailHazard New(int armFrame) =>
            new SkiTrailHazard { m_ArmFrame = armFrame, m_DayKey = int.MinValue, m_Version = CurrentVersion };

        /// <summary>The rules' view of the saved fields.</summary>
        public HazardState State => new HazardState
        {
            Flags = m_Flags, ArmFrame = m_ArmFrame, UntilFrame = m_UntilFrame, DayKey = m_DayKey, DebrisUntilFrame = m_DebrisUntilFrame,
        };

        /// <summary>The value with AvalancheRules.Step's fields written back: its own flag bits (OwnMask), m_UntilFrame and m_DayKey. Every
        /// other bit, the debris fields, m_Spare and m_Spare2 stay as read (spare rule).</summary>
        public SkiTrailHazard WithState(in HazardState s)
        {
            SkiTrailHazard v = this;
            v.m_Flags = (m_Flags & ~AvalancheRules.OwnMask) | (s.Flags & AvalancheRules.OwnMask);
            v.m_UntilFrame = s.UntilFrame;
            v.m_DayKey = s.DayKey;
            return v;
        }

        // ------------------------------------------------------------------------------------------------ 1.1 T354b

        /// <summary>The slide decision of <paramref name="dayKey"/> is made (FlagSlideRolled with m_Spare = that day).</summary>
        public bool SlideDecidedOn(int dayKey) => (m_Flags & AvalancheRules.FlagSlideRolled) != 0 && m_Spare == dayKey;

        /// <summary>The value with the day's slide decision marked (bit 4 + m_Spare); every other field as read (spare rule).</summary>
        public SkiTrailHazard WithSlideDecision(int dayKey)
        {
            SkiTrailHazard v = this;
            v.m_Flags = m_Flags | AvalancheRules.FlagSlideRolled;
            v.m_Spare = dayKey;
            return v;
        }

        /// <summary>The value with a slide's debris: bit 1, the span (cm along the spine) and the until frame; every other field as read.</summary>
        public SkiTrailHazard WithDebris(int fromCm, int toCm, int untilFrame)
        {
            SkiTrailHazard v = this;
            v.m_Flags = m_Flags | AvalancheRules.FlagDebris;
            v.m_DebrisFromCm = fromCm;
            v.m_DebrisToCm = toCm;
            v.m_DebrisUntilFrame = untilFrame;
            return v;
        }

        /// <summary>The value with the debris cleared (bit 1, span and until frame 0); every other field as read.</summary>
        public SkiTrailHazard WithoutDebris()
        {
            SkiTrailHazard v = this;
            v.m_Flags = m_Flags & ~AvalancheRules.FlagDebris;
            v.m_DebrisFromCm = v.m_DebrisToCm = v.m_DebrisUntilFrame = 0;
            return v;
        }

        /// <summary>Fix-check L2: the state of a trail piece that starts <paramref name="offsetCm"/> along this trail's spine and is
        /// <paramref name="lengthCm"/> long (a split's or a cut's lower piece: offset = where it starts; the upper piece: offset 0). Arm,
        /// closures, control times, the day's decisions and the spares carry as read, so a redraw never re-arms a trail at danger 0 or
        /// opens a risk closure. The debris span is shifted into the piece and clipped to it; a piece the debris does not reach has none.</summary>
        public SkiTrailHazard ForPiece(int offsetCm, int lengthCm)
        {
            SkiTrailHazard v = this;
            if ((m_Flags & AvalancheRules.FlagDebris) == 0)
                return v;
            long from = (long)m_DebrisFromCm - offsetCm, to = (long)m_DebrisToCm - offsetCm;
            long a = from < 0 ? 0 : from, b = to > lengthCm ? lengthCm : to;
            if (lengthCm <= 0 || b <= a)
                return v.WithoutDebris();
            v.m_DebrisFromCm = (int)a;
            v.m_DebrisToCm = (int)b;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_ArmFrame);
            writer.Write(m_UntilFrame);
            writer.Write(m_DayKey);
            writer.Write(m_DebrisFromCm);
            writer.Write(m_DebrisToCm);
            writer.Write(m_DebrisUntilFrame);
            writer.Write(m_Spare);
            writer.Write(m_Spare2);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_ArmFrame);
            reader.Read(out m_UntilFrame);
            reader.Read(out m_DayKey);
            reader.Read(out m_DebrisFromCm);
            reader.Read(out m_DebrisToCm);
            reader.Read(out m_DebrisUntilFrame);
            reader.Read(out m_Spare);
            reader.Read(out m_Spare2);
        }
    }
}
