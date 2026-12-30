// Serializable choice of one Ski Bus Stop or Station: whose buses serve it (rules: SkiBusRouteRules.Resolve), on the stop.
// Absent = its own buses, as in every save from before the routes. An older build skips this unknown type, and each stop has its own again.
// It says whose bus comes and nothing of a line, so a later version can bring city buses to a stop beside it.
// Layout v1 (13 bytes): frozen once released; a new field goes in a new type. SPARE RULE: a later build gives other m_Flags bits or
// m_Spare a meaning without a version bump, so a writer changes only its own fields (With).
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-BR.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules: SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiBusRoute, SkiResortMod")]
    public struct SkiBusRoute : IComponentData, IQueryTypeParameter, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags: the player chose this on the card. The game never changes it.</summary>
        public const int FlagChosen = 1 << 0;
        /// <summary>m_Flags: a new stop, and its roads are not measured yet: the game still picks a route for it.</summary>
        public const int FlagUndecided = 1 << 1;
        private const int OwnFlags = FlagChosen | FlagUndecided;

        /// <summary>The stop or station whose buses call here. Null = its own buses, also after a load without that one.</summary>
        public Entity m_Home;
        public int m_Flags;
        public int m_Spare;

        /// <summary>Layout version this value was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>A stop that has none.</summary>
        public static SkiBusRoute New(Entity home, int flags) => new SkiBusRoute { m_Version = CurrentVersion }.With(home, flags);

        public bool IsUndecided => (m_Flags & FlagUndecided) != 0;

        /// <summary>The value with another home and these flags of ours. Every other field as read.</summary>
        public SkiBusRoute With(Entity home, int flags)
        {
            SkiBusRoute v = this;
            v.m_Home = home;
            v.m_Flags = (m_Flags & ~OwnFlags) | (flags & OwnFlags);
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            byte version = CurrentVersion;   // a typed local pins the IWriter.Write(byte) overload
            writer.Write(version);
            writer.Write(m_Home);   // remapped on load (Owner.cs:17)
            writer.Write(m_Flags);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Home);   // -1 or out of range: Entity.Null (Owner.cs:22)
            reader.Read(out m_Flags);
            reader.Read(out m_Spare);
        }
    }
}
