// Serializable art style of a ski area's painted trail map, on its Welcome Sign beside SkiMapArea. A saved component: its type name and layout
// are a save-format contract (SaveLayouts). The hub writes it when the player picks a style (SkiResortHubUISystem.TrailMapAreas.cs). Absent =
// Classic (0); a number this build does not know is painted as Classic and stays saved.
// Layout v1 (9 bytes): it never changes once released. A new field goes in a new type.
// SPARE RULE: a later build gives m_Spare a meaning WITHOUT a version bump, so a writer changes only its own field on the value as read
// (WithStyle); never `new SkiMapStyle(...)` over an existing value. Gate: SaveBatch SL-MA7.
// Never rename the type or move its namespace without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiMapStyle, SkiResortMod")]
    public struct SkiMapStyle : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>PanoramaStyle.Classic, Alpine or Watercolor.</summary>
        public int m_Style;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiMapStyle(int style)
        {
            m_Style = style;
            m_Spare = 0;
            m_Version = CurrentVersion;
        }

        /// <summary>This value with another style; the spare and the version as read.</summary>
        public SkiMapStyle WithStyle(int style)
        {
            SkiMapStyle v = this;
            v.m_Style = style;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Style);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Style);
            reader.Read(out m_Spare);
        }
    }
}
