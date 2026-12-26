// SL-NW (1.2): the hub's news, a buffer on the city entity (SkiNews), and which entries join (SkiNewsRules).
//   SL-NW1 one v1 buffer row of 35 bytes, the last row of the table.
//   SL-NW2 every field survives save + reload, the version byte first, a spare and unknown flag bits that a later build wrote too; the self-alias
//          is the stripped saved AQN; the saved numbers of the kinds stand.
//   SL-NW3 joining: a goal more, a worse avalanche of the day, a day more with closed trails; the same thing twice is one entry.
//   SL-NW4 the oldest entry leaves first; closing the hub ends "new" and nothing else.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class NewsLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiNews");
            if (!check(at == Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSetting") + 1, "SL-NW1", "SkiNews is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "News" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 35, "SL-NW1", "SkiNews is not one buffer layout of 35 bytes");

            Entity a = E(7), b = E(8), lift = E(31), trail = E(41);
            SkiNews n = SkiNews.New(SkiNewsKind.NoPower, 24396, a, 24396, lift, 5, 9);   // SPARE-OK: test
            n.m_Flags |= 0x80;
            n.m_Day = -3;
            n.m_Spare = 0x5A5A1234;
            var w = new ByteWriter();
            n.Serialize(w);
            var back = new SkiNews();
            back.Deserialize(new ByteReader(w.Bytes));
            check(w.Bytes.Count == 35 && w.Bytes[0] == SkiNews.CurrentVersion && back.Equals(n), "SL-NW2", "SkiNews wrote " + w.Bytes.Count + " bytes or a field did not come back");
            object[] alias = typeof(SkiNews).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiNews, SkiResortMod", "SL-NW2", "the self-alias is missing or not the stripped saved AQN");
            string kinds = string.Join(" ", Enum.GetValues(typeof(SkiNewsKind)).Cast<SkiNewsKind>().Select(k => (int)k + ":" + k));
            check(kinds == "0:None 1:SeasonResult 2:Star 3:Goals 4:FirstRide 5:Avalanche 6:Danger 7:NoPower 8:BuildingsNeeded 9:TrailsLost", "SL-NW2", "a saved kind moved: " + kinds);

            var rows = new List<SkiNews>();
            bool goal1 = Put(rows, SkiNewsKind.Goals, 100, a, 2032, 1), other = Put(rows, SkiNewsKind.Goals, 100, b, 2032, 1), star = Put(rows, SkiNewsKind.Star, 100, a, 3, 0);
            SkiNewsRules.MarkRead(rows);
            bool goal2 = Put(rows, SkiNewsKind.Goals, 102, a, 2032, 2), same = Put(rows, SkiNewsKind.Goals, 103, a, 2032, 2), starAgain = Put(rows, SkiNewsKind.Star, 104, a, 3, 0);
            check(goal1 && other && star && goal2 && !same && !starAgain && rows.Count == 3 && rows[2].Kind == SkiNewsKind.Goals && rows[2].m_Count == 2 && rows[2].m_Month == 102 && New(rows) == 1,
                "SL-NW3", "a second goal does not join its season's entry: " + Text(rows));
            check(Put(rows, SkiNewsKind.Goals, 110, a, 2033, 1) && rows.Count == 4, "SL-NW3", "the next season's goals joined the old entry");

            rows.Clear();
            Put(rows, SkiNewsKind.Avalanche, 100, a, 500, 0, trail);
            bool worse = Put(rows, SkiNewsKind.Avalanche, 100, a, 500, 2, lift), less = Put(rows, SkiNewsKind.Avalanche, 100, a, 500, 1, trail), next = Put(rows, SkiNewsKind.Avalanche, 100, a, 501, 0, trail);
            check(worse && !less && next && rows.Count == 2 && rows[0].m_Count == 2 && rows[0].m_Subject.Equals(lift), "SL-NW3", "not the worst avalanche of each day: " + Text(rows));

            rows.Clear();
            bool d1 = SkiNewsRules.Danger(rows, a, 100, 2032, 500, 2), again = SkiNewsRules.Danger(rows, a, 100, 2032, 500, 1), more = SkiNewsRules.Danger(rows, a, 100, 2032, 500, 5);
            SkiNewsRules.MarkRead(rows);
            bool d2 = SkiNewsRules.Danger(rows, a, 101, 2032, 501, 1), none = SkiNewsRules.Danger(rows, a, 101, 2032, 502, 0);
            check(d1 && !again && more && d2 && !none && rows.Count == 1 && rows[0].m_Count == 2 && rows[0].m_Total == 5 && rows[0].m_Month == 101 && New(rows) == 1,
                "SL-NW3", "avalanche danger: not 2 days with 5 trails on the worst one: " + Text(rows));
            check(SkiNewsRules.HoursOff(262144, 0) == 24 && SkiNewsRules.HoursOff(60000, 55000) == 0 && SkiNewsRules.HoursOff(5000, 9000) == 0, "SL-NW3", "hours without power");

            rows.Clear();
            for (int i = 0; i < SkiNewsRules.Max + 4; i++)
                Put(rows, SkiNewsKind.NoPower, 100 + i, a, 100 + i, 3, lift);
            check(rows.Count == SkiNewsRules.Max && rows[0].m_Month == 104, "SL-NW4", "the oldest entries do not leave first");
            SkiNews later = rows[0];
            later.m_Flags = 0x81;
            rows[0] = later;
            check(SkiNewsRules.MarkRead(rows) && New(rows) == 0 && rows[0].m_Flags == 0x80 && !SkiNewsRules.MarkRead(rows), "SL-NW4", "closing the hub does not end new, or it touches other bits");
            Program.Info("SL-NW News v1 = 35 B, at most " + SkiNewsRules.Max + " rows");
        }

        private static Entity E(int index) => new Entity { Index = index, Version = 1 };

        private static bool Put(List<SkiNews> rows, SkiNewsKind kind, int month, Entity area, int key, int count, Entity subject = default)
            => SkiNewsRules.Put(rows, SkiNews.New(kind, month, area, key, subject, count));   // SPARE-OK: test

        private static int New(List<SkiNews> rows) => rows.Count(r => (r.m_Flags & SkiNews.FlagNew) != 0);

        private static string Text(List<SkiNews> rows) => string.Join("; ", rows.Select(r => $"{r.Kind} {r.m_Month} {r.m_Count}/{r.m_Total}"));
    }
}
