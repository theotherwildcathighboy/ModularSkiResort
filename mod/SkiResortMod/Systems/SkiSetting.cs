// Serializable small settings, one row per value in a buffer: a ski area's on its Welcome Sign, a lift's on its base station, a trail's on the trail, a Ski Bus Stop's on the stop,
// a city's on the CITY entity. A new setting is a new key below and its reader and writer (EntityManager.TryGetSetting, SetSetting, DropSetting), never a
// new saved type. No row = the default, as in every older save. A key that this build does not know is kept as read; an older build skips the whole type.
// Layout v1 (9 bytes): frozen once released. A key's meaning is frozen too: a new meaning is a new key.
// The city entity has no PrefabRef: LeftoverRecords.Query leaves entities with Game.City.City out.
// Never rename the type or move its namespace without [FormerlySerializedAs]. Gate: SaveBatch SL-ST.

using Colossal.Serialization.Entities;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiSetting, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiSetting : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        // THE KEYS (saved numbers: append only, never renumber or reuse one). SaveBatch SL-ST holds the same list.
        /// <summary>Sign: the art style of the painted trail map (PanoramaStyle). A number this build does not know is painted as Classic.</summary>
        public const int MapStyle = 1;
        /// <summary>Sign: the area's own price of a lesson, in money. No row = the Options multiplier times the area's lift ticket.</summary>
        public const int LessonPrice = 2;
        /// <summary>Sign: the area's own first and last season month (0 = January). One missing or out of range = automatic dates.</summary>
        public const int SeasonOpenMonth = 3, SeasonCloseMonth = 4;
        /// <summary>City: the hub notices closed for good, one bit each (Notice...). A new notice takes the next free bit.</summary>
        public const int NoticesClosed = 5;
        /// <summary>City: the last season key (SeasonWindowRules.Key) that needs neither a grooming shed nor a pump house, or
        /// OperationsRules.NeverFree. No row = a save from before the buildings.</summary>
        public const int OperationsLastFreeKey = 6;
        /// <summary>Sign: the player's choice of the last avalanche morning with its day (AvalancheMorningRules.Pack). No row, or another
        /// day = nobody chose.</summary>
        public const int AvalancheMorning = 7;
        /// <summary>Trail: the frame at which a trail that stays closed by that choice would open without it (AvalancheMorningRules.HeldFrom).
        /// It counts on the morning it was written.</summary>
        public const int AvalancheMorningOpen = 10;
        /// <summary>Sign: the stars the ski area has earned, 1 to 5 (ResortStarSystem). It only goes up. No row = none yet, or a save from before them.</summary>
        public const int Stars = 8;
        /// <summary>Base station of a lift: the stars of its Welcome Sign that was bulldozed (ResortStarRules.KeptRow), until a new sign takes them.</summary>
        public const int StarsKept = 11;
        /// <summary>The records behind the stars of a Welcome Sign that was bulldozed, two numbers (ResortStarRules.PackGood, PackBest). Base station of a lift:
        /// they stand beside StarsKept. Sign: it took them, and its own months count on from there.</summary>
        public const int StarsGood = 19, StarsBest = 20;
        /// <summary>Base station of the lower gondola of a mid station: 1 = the pair runs for sightseers off-season, 0 = it stands. No row = not
        /// chosen yet (MidStationRules.OpensInSummer).</summary>
        public const int SummerOpen = 9;
        /// <summary>Sign: the season year of the season goals with the day of its opening crowd (SeasonGoalRules.PackSeason). No row = no goals yet.</summary>
        public const int GoalSeason = 12;
        /// <summary>Sign: the three goals of that season, one number each (SeasonGoalRules.Pack).</summary>
        public const int GoalBuild = 13, GoalGuests = 14, GoalRun = 15;
        /// <summary>Sign: the goals of the season before. What was reached there is this season's reward.</summary>
        public const int LastGoalBuild = 16, LastGoalGuests = 17, LastGoalRun = 18;
        /// <summary>Base station of the lower gondola of a mid station: 0 = its cabins turn there and the guests change. A save from before cabins ran
        /// through brought the pair. No row = they run through (MidStationSystem.RidesThrough).</summary>
        public const int RideThrough = 21;
        /// <summary>Ski Bus Stop: how many buses it owns, 1 to 4 (SkiBusFleetRules.Owned). No row = the one it was built with, as in every save from
        /// before they could be bought.</summary>
        public const int BusCount = 22;

        /// <summary>NoticesClosed: the notice about the free season before the grooming shed and the pump house are needed.</summary>
        public const int NoticeOperationsGrace = 1 << 0;
        /// <summary>NoticesClosed: the opening guide. The city had its first skier.</summary>
        public const int NoticeOpeningGuide = 1 << 1;

        public int m_Key;
        public int m_Value;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Key);
            writer.Write(m_Value);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Key);
            reader.Read(out m_Value);
        }
    }

    /// <summary>The rows of one owner. The first row of a key counts.</summary>
    public static class SkiSettingRows
    {
        public static bool TryGet(DynamicBuffer<SkiSetting> rows, int key, out int value)
        {
            int i = IndexOf(rows, key);
            value = i < 0 ? 0 : rows[i].m_Value;
            return i >= 0;
        }

        public static void Set(DynamicBuffer<SkiSetting> rows, int key, int value)
        {
            var row = new SkiSetting { m_Key = key, m_Value = value, m_Version = SkiSetting.CurrentVersion };
            int i = IndexOf(rows, key);
            if (i < 0)
                rows.Add(row);
            else
                rows[i] = row;
        }

        /// <summary>Back to the default: every row of the key goes, the others stay in their order.</summary>
        public static void Drop(DynamicBuffer<SkiSetting> rows, int key)
        {
            for (int i = rows.Length - 1; i >= 0; i--)
                if (rows[i].m_Key == key)
                    rows.RemoveAt(i);
        }

        private static int IndexOf(DynamicBuffer<SkiSetting> rows, int key)
        {
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].m_Key == key)
                    return i;
            return -1;
        }
    }
}
