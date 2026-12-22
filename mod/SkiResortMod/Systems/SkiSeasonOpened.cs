// Serializable mark on a Welcome Sign: the open season (SnowGunPlumeRules.OpenSeasonKey) in which its ski area last had an open run. An area
// that has opened this season stays in season until the calendar's open season ends (OffSeasonRules.StaysInSeason), so a save made while
// every trail is closed by a thaw loads with its staff and lodges as they were. OffSeasonStaffSystem is the one writer and reader.
// Absent = a save made before this type existed, or a sign not looked at yet (OffSeasonRules.OpenedBySavedBuildings decides).
// An older build skips this unknown type (ComponentSerializer.cs:51-73): its 12-hour rule then applies.
// Layout v1 (5 bytes): it never changes. A new field goes in a new type. Never rename the type or move its namespace without
// [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiSeasonOpened, SkiResortMod")]
    public struct SkiSeasonOpened : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>SnowGunPlumeRules.OpenSeasonKey of the last season with an open run, or OffSeasonRules.NeverOpened.</summary>
        public int m_OpenKey;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiSeasonOpened(int openKey)
        {
            m_OpenKey = openKey;
            m_Version = CurrentVersion;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_OpenKey);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_OpenKey);
        }
    }
}
