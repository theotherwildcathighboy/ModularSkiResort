// Serializable end of the free grooming and snowmaking of a city that is older than the grooming shed and the pump house, on the CITY
// entity. m_LastFreeKey = the last open season (SnowGunPlumeRules.OpenSeasonKey) that needs neither building; from the next key on they
// are needed (OperationsRules.InForce). A new city holds OperationsRules.NeverFree.
// Absent = a save of 1.0.0 to 1.1.2: SkiOperationsSystem adds it at the first load, with the season of that moment.
// An older build skips this unknown type. Loaded here again, the city starts the grace once more.
// The city entity has no PrefabRef: LeftoverRecords.Query leaves entities with Game.City.City out, or a load would destroy the city.
// Layout v1 (5 bytes): it never changes once released. A new field goes in a new type. Never rename the type or move its namespace
// without [FormerlySerializedAs].

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiOperationsGrace, SkiResortMod")]
    public struct SkiOperationsGrace : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>The last season key without the buildings, or OperationsRules.NeverFree.</summary>
        public int m_LastFreeKey;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public SkiOperationsGrace(int lastFreeKey)
        {
            m_LastFreeKey = lastFreeKey;
            m_Version = CurrentVersion;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_LastFreeKey);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_LastFreeKey);
        }
    }
}
