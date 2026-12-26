// SL-NW (1.2): the hub's news, a buffer on the city entity (SkiNews), and which entries join (SkiNewsRules).
//   NW1 one v1 row of 35 bytes, the last of the table. NW2 every field and unknown flag bit survives; the self-alias; the numbers of the kinds.
//   NW3 joining: a goal more, a worse avalanche of the day, a day more with closed trails; the same thing twice is one entry.
//   NW4 a full list loses the oldest record, then the oldest entry that is no star, first ride or season result; MarkRead ends "new" and nothing else.
//   NW5 one entry without power per area and season: the worst lift, its hours, the number of months.
//   NW6 a season's result comes at the first look after its last month, also after the dates changed, and once.
//   NW7 a bulldozed sign leaves its entries at a lift without the season results, and the next sign takes them.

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
            check(kinds == "0:None 1:SeasonResult 2:Star 3:Goals 4:FirstRide 5:Avalanche 6:Danger 7:NoPower 8:BuildingsNeeded 9:TrailsLost 10:Record", "SL-NW2", "a saved kind moved: " + kinds);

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
            Put(rows, SkiNewsKind.FirstRide, 90, default, 0, 0, lift);
            Put(rows, SkiNewsKind.Star, 91, a, 2, 0);
            Put(rows, SkiNewsKind.SeasonResult, 92, a, 2031, 0);
            for (int i = 0; i < SkiNewsRules.Max; i++)
                Put(rows, SkiNewsKind.Avalanche, 100 + i, a, 100 + i, 3, lift);
            check(rows.Count == SkiNewsRules.Max && string.Join(" ", rows.Take(4).Select(r => r.m_Month)) == "90 91 92 103" && rows[rows.Count - 1].m_Month == 99 + SkiNewsRules.Max,
                "SL-NW4", "not the oldest entry that is no star, first ride or season result leaves first: " + Text(rows));
            var results = new List<SkiNews>();
            for (int i = 0; i < SkiNewsRules.Max + 2; i++)
                Put(results, SkiNewsKind.SeasonResult, 100 + i, a, 2000 + i, 0);
            Put(results, SkiNewsKind.Avalanche, 200, a, 1, 2, lift);
            check(results.Count == SkiNewsRules.Max && results[0].m_Month == 103 && results[results.Count - 1].Kind == SkiNewsKind.Avalanche, "SL-NW4",
                "a full list of season results loses the newest entry, not the oldest: " + Text(results));
            var full = new List<SkiNews>();
            Put(full, SkiNewsKind.NoPower, 100, a, 1, 0);
            Put(full, SkiNewsKind.Record, 101, a, 1, 0);
            Put(full, SkiNewsKind.Record, 102, a, 2, 0);
            for (int i = 3; i < SkiNewsRules.Max; i++)
                Put(full, SkiNewsKind.Star, 100 + i, a, i, 0);
            Put(full, SkiNewsKind.Avalanche, 200, a, 1, 0);
            Put(full, SkiNewsKind.Danger, 201, a, 1, 0);
            check(full.Count == SkiNewsRules.Max && full[0].Kind == SkiNewsKind.NoPower && full.All(r => r.Kind != SkiNewsKind.Record), "SL-NW4", "a record's line stays longer than an older entry: " + Text(full));
            bool record3 = Put(full, SkiNewsKind.Record, 202, a, 3, 0), record4 = Put(full, SkiNewsKind.Record, 203, a, 4, 0);
            check(record3 && record4 && full.Count == SkiNewsRules.Max && full.Count(r => r.Kind == SkiNewsKind.Record) == 1 && full[full.Count - 1].m_Key == 4 && full[0].Kind == SkiNewsKind.Star,
                "SL-NW4", "in a full list a new record does not replace the older one: " + Text(full));
            var stars = new List<SkiNews>();
            for (int i = 0; i < SkiNewsRules.Max; i++)
                Put(stars, SkiNewsKind.Star, 100 + i, a, i, 0);
            check(!Put(stars, SkiNewsKind.Record, 200, a, 1, 0) && stars.Count == SkiNewsRules.Max && stars.All(r => r.Kind == SkiNewsKind.Star), "SL-NW4", "a record drives out a star: " + Text(stars));
            SkiNews later = rows[0];
            later.m_Flags = 0x81;
            rows[0] = later;
            check(SkiNewsRules.MarkRead(rows) && New(rows) == 0 && rows[0].m_Flags == 0x80 && !SkiNewsRules.MarkRead(rows), "SL-NW4", "closing the hub does not end new, or it touches other bits");

            rows.Clear();
            bool p1 = SkiNewsRules.Power(rows, a, 100, 2032, lift, 3), p1Again = SkiNewsRules.Power(rows, a, 100, 2032, trail, 9), calm = SkiNewsRules.Power(rows, a, 101, 2032, lift, 0);
            SkiNewsRules.MarkRead(rows);
            bool p2 = SkiNewsRules.Power(rows, a, 102, 2032, trail, 5), p3 = SkiNewsRules.Power(rows, a, 103, 2032, lift, 2);
            check(p1 && !p1Again && !calm && p2 && p3 && rows.Count == 1 && rows[0].m_Count == 5 && rows[0].m_Subject.Equals(trail) && rows[0].m_Total == 3 && rows[0].m_Key == 2032 &&
                  rows[0].m_Day == 103 && rows[0].m_Month == 103 && New(rows) == 1, "SL-NW5", "not one entry of 3 months with the worst lift: " + Text(rows));
            check(SkiNewsRules.Power(rows, b, 103, 2032, lift, 1) && SkiNewsRules.Power(rows, a, 112, 2033, lift, 1) && rows.Count == 3, "SL-NW5", "another area or season joined: " + Text(rows));

            // Season 2032 from July (first month 7), dates November to April, later December to March
            const int first = 7, nov = 10, apr = 3, dec = 11, mar = 2;
            int july = SeasonReportRules.FirstKey(2032, first);
            rows.Clear();
            bool running = SkiNewsRules.Result(rows, a, july + 9, first, nov, apr, s => s == 2032), over = SkiNewsRules.Result(rows, a, july + 10, first, nov, apr, s => s == 2032);
            check(!running && over && rows.Count == 1 && rows[0].m_Key == 2032 && rows[0].m_Month == july + 9 && !SkiNewsRules.Result(rows, a, july + 11, first, nov, apr, s => true) && rows.Count == 1,
                "SL-NW6", "the result does not come once, in the month after the dates: " + Text(rows));
            rows.Clear();
            bool shorter = SkiNewsRules.Result(rows, a, july + 9, first, dec, mar, s => s == 2032), longer = SkiNewsRules.Result(rows, a, july + 10, first, nov, apr, s => true);
            check(shorter && !longer && rows.Count == 1 && rows[0].m_Month == july + 8, "SL-NW6", "the dates changed in the season's last month and its result is missing or there twice: " + Text(rows));
            check(!SkiNewsRules.Result(rows, b, july + 10, first, nov, apr, s => false) && rows.Count == 1, "SL-NW6", "an area without skiers has a season result");

            rows.Clear();
            Put(rows, SkiNewsKind.Star, 100, a, 2, 0);
            Put(rows, SkiNewsKind.SeasonResult, 101, a, 2031, 0);
            Put(rows, SkiNewsKind.Star, 102, b, 2, 0);
            Put(rows, SkiNewsKind.FirstRide, 103, default, 0, 0, lift);
            bool gone = SkiNewsRules.AreaGone(rows, a, lift);
            check(gone && rows.Count == 3 && rows[0].m_Area.Equals(lift) && rows[1].m_Area.Equals(b) && rows[2].Kind == SkiNewsKind.FirstRide && rows[2].m_Area.Equals(Entity.Null),
                "SL-NW7", "a bulldozed sign does not leave its star at its lift: " + Text(rows));
            Entity c = E(9);
            Put(rows, SkiNewsKind.Star, 104, c, 2, 0);
            Put(rows, SkiNewsKind.Danger, 104, lift, 2032, 1);
            check(SkiNewsRules.MoveArea(rows, lift, c) && !SkiNewsRules.MoveArea(rows, lift, c) && rows.Count == 4 && rows.Count(r => r.m_Area.Equals(c)) == 2 && rows.Count(r => r.Kind == SkiNewsKind.Star) == 2,
                "SL-NW7", "the new sign does not take the entries once: " + Text(rows));
            check(SkiNewsRules.AreaGone(rows, c, Entity.Null) && rows.Count == 2, "SL-NW7", "without a lift the entries of a bulldozed sign stay: " + Text(rows));
            Program.Info("SL-NW News v1 = 35 B, at most " + SkiNewsRules.Max + " rows");
        }

        private static Entity E(int index) => new Entity { Index = index, Version = 1 };

        private static bool Put(List<SkiNews> rows, SkiNewsKind kind, int month, Entity area, int key, int count, Entity subject = default)
            => SkiNewsRules.Put(rows, SkiNews.New(kind, month, area, key, subject, count));   // SPARE-OK: test

        private static int New(List<SkiNews> rows) => rows.Count(r => (r.m_Flags & SkiNews.FlagNew) != 0);

        private static string Text(List<SkiNews> rows) => string.Join("; ", rows.Select(r => $"{r.Kind} {r.m_Month} {r.m_Count}/{r.m_Total}"));
    }
}
