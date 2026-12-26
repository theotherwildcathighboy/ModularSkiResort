// SL-SM (1.2): the season report's months, a buffer on the Welcome Sign and on a lift's base station (SkiSeasonMonth).
//   SL-SM1 one v1 buffer row of 49 bytes after SeasonDates.
//   SL-SM2 every field survives save + reload, the version byte first; Plus adds, never wraps, and keeps a later build's bits and spare; the
//          self-alias is the stripped saved AQN.

using System;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class SeasonMonthLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSeasonMonth");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiMapSlide"), "SL-SM1", "SkiSeasonMonth is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "SeasonMonth" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 49, "SL-SM1", "SkiSeasonMonth is not one buffer layout of 49 bytes");

            SkiSeasonMonth a = SkiSeasonMonth.New(24336, new Entity { Index = 4711, Version = 1 })   // SPARE-OK: test
                .Plus(new SkiSeasonMonthRow { Day = 512, Snow = 256, Storm = 128, Off = 32, Closed = 16, Full = 1024, Depot = 64, DepotCents = 1367, Rides = 7 });
            a.m_Flags = 0x40000000;
            var w = new ByteWriter();
            a.Serialize(w);
            var back = new SkiSeasonMonth();
            back.Deserialize(new ByteReader(w.Bytes));
            check(w.Bytes.Count == 49 && w.Bytes[0] == SkiSeasonMonth.CurrentVersion && back.Equals(a), "SL-SM2", "SkiSeasonMonth wrote " + w.Bytes.Count + " bytes or a field did not come back");
            check(back.m_MonthKey == 24336 && back.m_DayFrames == 512 && back.m_SnowFrames == 256 && back.m_StormFrames == 128 && back.m_OffFrames == 32 && back.m_ClosedFrames == 16 && back.m_FullFrames == 1024 && back.m_DepotFrames == 64 &&
                  back.m_DepotCents == 1367 && back.m_Rides == 7, "SL-SM2", "Plus put a number on the wrong field");
            SkiSeasonMonth more = back.Plus(new SkiSeasonMonthRow { Key = 5, Day = 1, Snow = 2, Storm = 3, Off = 5, Closed = 4, Full = 4, Depot = int.MaxValue, DepotCents = int.MaxValue, Rides = -9 });
            check(more.m_DayFrames == 513 && more.m_SnowFrames == 258 && more.m_StormFrames == 131 && more.m_OffFrames == 37 && more.m_ClosedFrames == 20 && more.m_DepotCents == int.MaxValue && more.m_FullFrames == 1028 && more.m_DepotFrames == int.MaxValue && more.m_Rides == 7 &&
                  more.m_Flags == 0x40000000 && more.m_MonthKey == 24336 && more.m_Area.Index == 4711, "SL-SM2", "Plus wraps, takes away, or loses a later build's bits");
            SkiSeasonMonth full = more.Plus(new SkiSeasonMonthRow { Full = 1, FullBy = SkiDayLimit.Lifts }).Plus(new SkiSeasonMonthRow { Full = 1, FullBy = SkiDayLimit.Runs });
            check(more.FullBy == SkiDayLimit.None && full.FullBy == SkiDayLimit.Runs && full.Plus(new SkiSeasonMonthRow { Day = 1 }).FullBy == SkiDayLimit.Runs && full.m_Flags == (0x40000000 | 1), "SL-SM2", "what set the room last is lost, or takes a later build's bits");
            object[] alias = typeof(SkiSeasonMonth).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiSeasonMonth, SkiResortMod", "SL-SM2",
                "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-SM SeasonMonth v1 = 49 B");
        }
    }
}
