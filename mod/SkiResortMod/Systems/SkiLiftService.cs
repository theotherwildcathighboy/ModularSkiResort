// Serializable service choice of one lift, on its base station building (1.1 L2; PLAN-1.1 "New persisted types" row 16, layout review
// LAYOUT-REVIEW.md P1-P7). Only the player's choice is saved: m_Flags bit 0 = Close lift requested (SkiLiftDayRules.FlagCloseRequested).
// The line, the counts and the wait are rebuilt at load (SkiRiderSystem). A station without the component is open.
// LQ6 (L2-REPORT.md): a base station can serve two lifts (LiftCensus keeps a shared station as two rows, EngineNotes/LiftCensus.md rule
// 3; our line tool refuses it, other tools may not). The flag stays on the base station and means "every lift loading at this station":
// they share the station's line, so they close together.
// A NEW type with a new SaveLayouts row. A build that does not know it skips the unknown type cleanly (ComponentSerializer.cs:51-73, the
// SkiTrackPack precedent of 1.0.1): the lift loads open.
// Layout v1 (13 bytes): version (u8), m_Flags (i32), m_Spare0 (i32), m_Spare1 (i32, reserved, 0).
// 1.1 T354b (spare rule, no layout change): m_Flags bit 1 = a slide's debris closed the lift (HazardRules.LiftFlagDebrisClosed), m_Spare0 =
// its until frame (i32 frame stamp, 0 = none). Written only by SkiHazardSystem (WithDebrisClose / WithoutDebrisClose); bit 0 stays the
// player's Close lift. Gate: SaveBatch SL-LS2 / SL-LS4.
// SPARE RULE (layout review P3): a later build gives other m_Flags bits or a spare a meaning WITHOUT a version bump. So every writer changes
// only its own bits (WithCloseRequested below, read-modify-write) and keeps the rest as read; never `new SkiLiftService(...)` over an
// existing value. Gate: SaveBatch SL-LS. This layout never changes; a new field is a new type. Never rename the type or move its namespace
// without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiLiftService, SkiResortMod")]
    public struct SkiLiftService : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>1.1 T354b: bit 1, a slide's debris closed the lift until m_Spare0 (HazardRules.LiftFlagDebrisClosed).</summary>
        public const int FlagDebrisClosed = 1 << 1;

        /// <summary>Bit 0: Close lift requested. Bit 1: debris closed (T354b). Other bits reserved: keep them as read.</summary>
        public int m_Flags;

        /// <summary>m_Spare0: the debris close's until frame (T354b, with bit 1; 0 = none). m_Spare1: reserved, 0 in 1.1.0. Keep as read.</summary>
        public int m_Spare0, m_Spare1;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A NEW value (a station that has none). Over an existing value use WithCloseRequested.</summary>
        public SkiLiftService(int flags)
        {
            m_Flags = flags;
            m_Spare0 = 0;
            m_Spare1 = 0;
            m_Version = CurrentVersion;
        }

        public bool CloseRequested => SkiLiftDayRules.CloseRequested(m_Flags);

        /// <summary>The value with only bit 0 of m_Flags changed (spare rule: other bits and the spares kept as read).</summary>
        public SkiLiftService WithCloseRequested(bool close)
        {
            SkiLiftService v = this;
            v.m_Flags = SkiLiftDayRules.ApplyRequest(m_Flags, close);
            return v;
        }

        /// <summary>1.1 T354b: bit 1 is set (the until frame may have passed: HazardRules.LiftDebrisClosed reads both).</summary>
        public bool DebrisFlag => (m_Flags & FlagDebrisClosed) != 0;

        /// <summary>1.1 T354b: the value with bit 1 set and m_Spare0 = <paramref name="untilFrame"/>; bit 0, the other bits and m_Spare1 as
        /// read (spare rule).</summary>
        public SkiLiftService WithDebrisClose(int untilFrame)
        {
            SkiLiftService v = this;
            v.m_Flags = m_Flags | FlagDebrisClosed;
            v.m_Spare0 = untilFrame;
            return v;
        }

        /// <summary>1.1 T354b: the value with bit 1 cleared and m_Spare0 = 0 (the debris close ended); everything else as read.</summary>
        public SkiLiftService WithoutDebrisClose()
        {
            SkiLiftService v = this;
            v.m_Flags = m_Flags & ~FlagDebrisClosed;
            v.m_Spare0 = 0;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Flags);
            writer.Write(m_Spare0);
            writer.Write(m_Spare1);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Flags);
            reader.Read(out m_Spare0);
            reader.Read(out m_Spare1);
        }
    }
}
