// SL-RC (1.2): the records of a ski area and of the city, a buffer (SkiRecord), and what beats a record (SkiRecordRules).
//   RC1 one v1 row of 35 bytes, the last of the table. RC2 every field and unknown flag bit survives; the self-alias; the numbers of the kinds.
//   RC3 a higher value takes the row; Before stays what stood before the season. RC4 stored months: the days and the seasons, twice the same.
//   RC5 news: a tenth above, none in the first season, once per record and season, the rarest first; the player can close it.
//   RC6 months without an injured skier. RC7 the book of a sign that is gone joins another one.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;
using K = SkiResortMod.Systems.SkiRecordKind;
using R = SkiResortMod.Systems.SkiRecordRules;

namespace SaveBatch
{
    public static class RecordLayoutTests
    {
        private const int First = 7;   // the season runs from July

        public static void Run(Func<bool, string, string, bool> check)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiRecord");
            if (!check(at >= 0 && at == Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiAvalancheCannon") + 1, "SL-RC1", "SkiRecord is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "Record" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 35, "SL-RC1", "SkiRecord is not one buffer layout of 35 bytes");

            Entity lift = E(31), trail = E(41);
            SkiRecord n = SkiRecord.New(K.Avalanche, 24396, 4, 620, trail);   // SPARE-OK: test
            n.m_Flags = 0x81;
            n.m_Before = 3;
            n.m_Since = 24300;
            n.m_Told = 2032;
            n.m_Spare = 0x5A5A1234;
            var w = new ByteWriter();
            n.Serialize(w);
            var back = new SkiRecord();
            back.Deserialize(new ByteReader(w.Bytes));
            check(w.Bytes.Count == 35 && w.Bytes[0] == SkiRecord.CurrentVersion && back.Equals(n), "SL-RC2", "SkiRecord wrote " + w.Bytes.Count + " bytes or a field did not come back");
            object[] alias = typeof(SkiRecord).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiRecord, SkiResortMod", "SL-RC2", "the self-alias is missing or not the stripped saved AQN");
            string kinds = string.Join(" ", Enum.GetValues(typeof(K)).Cast<K>().Select(k => (int)k + ":" + k));
            check(kinds == "0:None 1:BusiestDay 2:Rides 3:Line 4:Vertical 5:SeasonGuests 6:SeasonNet 7:SeasonMonths 8:Depth 9:NewSnow 10:Avalanche 11:AvalanchesDay 12:BuildingsLost 13:NoInjury",
                "SL-RC2", "a saved kind moved: " + kinds);

            int s1 = SeasonReportRules.FirstKey(2030, First), s2 = s1 + 12, s3 = s2 + 12;
            var rows = new List<SkiRecord>();
            check(!R.Raise(rows, K.Line, s1 + 5, First, 0) && !R.Raise(rows, K.Depth, s1 + 5, First, -1) && rows.Count == 0, "SL-RC3", "no value made a record: " + Text(rows));
            bool made = R.Raise(rows, K.Line, s1 + 5, First, 40, 0, lift), less = R.Raise(rows, K.Line, s1 + 6, First, 40, 0, trail), more = R.Raise(rows, K.Line, s1 + 6, First, 60, 0, trail);
            check(made && !less && more && rows.Count == 1 && rows[0].m_Value == 60 && rows[0].m_Subject.Equals(trail) && rows[0].m_Before == 0 && rows[0].m_Since == s1 + 5, "SL-RC3", "in one season: " + Text(rows));
            R.Raise(rows, K.Line, s2 + 5, First, 70);
            R.Raise(rows, K.Line, s2 + 6, First, 80);
            check(rows[0].m_Value == 80 && rows[0].m_Before == 60 && rows[0].m_Month == s2 + 6, "SL-RC3", "the record before the season is lost: " + Text(rows));
            rows.Clear();
            R.Raise(rows, K.Avalanche, s1 + 6, First, 3, 400, trail);
            check(!R.Raise(rows, K.Avalanche, s1 + 7, First, 2, 900) && !R.Raise(rows, K.Avalanche, s1 + 7, First, 3, 400) && R.Raise(rows, K.Avalanche, s1 + 7, First, 3, 500), "SL-RC3", "of one size the longer avalanche is the record: " + Text(rows));

            var months = new List<RecordMonth>
            {
                M(s1 + 4, 0, 0, -9000), M(s1 + 5, 900, 600, 4000, 1500), M(s1 + 6, 1100, 800, 9000, 2100), M(s1 + 7, 500, 300, 1000, 700),
                M(s2 + 5, 700, 500, 2000), M(s2 + 6, 1000, 900, 1000), M(s3 + 5, 2000, 1500, 90000),
            };
            rows.Clear();
            bool seeded = R.FromMonths(rows, months, First, s3 + 6), twice = R.FromMonths(rows, months, First, s3 + 6);
            check(seeded && !twice && Of(rows, K.BusiestDay) == (1500, s3 + 5, 900) && Of(rows, K.Rides) == (2100, s1 + 6, 0) && Of(rows, K.SeasonGuests) == (2500, s1 + 7, 0) &&
                  Of(rows, K.SeasonNet) == (5000, s1 + 7, 0) && Of(rows, K.SeasonMonths) == (3, s1 + 7, 0) && rows.Count == 5, "SL-RC4", "the book of an older city: " + Text(rows));
            check(rows.All(r => r.m_Since == s1 + 5 || r.m_Since == s1 + 7), "SL-RC4", "the first season of an older city's book is not its first stored one");
            check(R.News(rows, s3 + 6, First) < 0, "SL-RC4", "what an older city brings along is news");
            RecordMonth open = months[2];
            open.NetKnown = false;
            months[2] = open;
            rows.Clear();
            R.FromMonths(rows, months, First, s3 + 6);
            check(Of(rows, K.SeasonNet) == (3000, s2 + 6, 0), "SL-RC4", "a season with a month of unknown cost counts by its money: " + Text(rows));
            months.Add(M(s3 + 6, 900, 700, 1));
            check(R.FromMonths(rows, months, First, s3 + 7) && Of(rows, K.SeasonGuests) == (2900, s3 + 6, 2500), "SL-RC4", "the season that runs does not pass the best one: " + Text(rows));

            check(R.Bar(K.BusiestDay, 100) == 111 && R.Bar(K.BusiestDay, 20) == 50 && R.Bar(K.Avalanche, 3) == 4 && R.Bar(K.Rides, int.MaxValue) == int.MaxValue, "SL-RC5", "the bars of the news");
            rows.Clear();
            R.Raise(rows, K.BusiestDay, s1 + 5, First, 200);
            R.Raise(rows, K.BusiestDay, s1 + 6, First, 400);
            check(R.News(rows, s1 + 6, First) < 0 && !R.PastFirstSeason(rows[0], s1 + 6, First), "SL-RC5", "news in the first season");
            R.Raise(rows, K.BusiestDay, s2 + 5, First, 430);
            check(R.News(rows, s2 + 5, First) < 0, "SL-RC5", "less than a tenth above is news");
            R.Raise(rows, K.BusiestDay, s2 + 6, First, 450);
            R.Raise(rows, K.Depth, s1 + 6, First, 150);
            R.Raise(rows, K.Depth, s2 + 6, First, 200);
            int first = R.News(rows, s2 + 6, First);
            check(first >= 0 && rows[first].Kind == K.BusiestDay && R.News(rows, s2 + 7, First) < 0, "SL-RC5", "not the busiest day, on its own day");
            Told(rows, first, 2031);
            int second = R.News(rows, s2 + 6, First);
            check(second >= 0 && rows[second].Kind == K.Depth, "SL-RC5", "a record told this season is told again, or hides the next one");
            Told(rows, second, 2031);
            R.Raise(rows, K.BusiestDay, s2 + 7, First, 900);
            check(R.News(rows, s2 + 7, First) < 0, "SL-RC5", "a record is news twice in one season");
            R.Raise(rows, K.BusiestDay, s3 + 5, First, 1000);
            check(R.News(rows, s3 + 5, First) == first, "SL-RC5", "a record of the next season is no news");
            var news = new List<SkiNews>();
            int key = R.NewsKey(K.BusiestDay, s3 + 5, First);
            SkiNewsRules.Put(news, SkiNews.New(SkiNewsKind.Record, s3 + 5, lift, key, default, 1000));   // SPARE-OK: test
            SkiNewsRules.Put(news, SkiNews.New(SkiNewsKind.Star, s3 + 5, lift, key));   // SPARE-OK: test
            check(key == 2032 * 32 + 1 && !SkiNewsRules.Close(news, trail, key) && SkiNewsRules.Close(news, lift, key) && !SkiNewsRules.Close(news, lift, key) && news.Count == 1 && news[0].Kind == SkiNewsKind.Star,
                "SL-RC5", "the x on a record's line removes another line, or nothing");

            rows.Clear();
            check(!R.Watch(rows, s1) && !R.Injured(rows, s1) && rows.Count == 0, "SL-RC6", "months without an injury count before the first skier");
            R.Raise(rows, K.BusiestDay, s1 + 5, First, 60);
            check(R.Watch(rows, s1 + 5) && !R.Watch(rows, s1 + 6) && R.Injured(rows, s1 + 9) && !R.Injured(rows, s1 + 9) && Run(rows) == (4, s1 + 9, s1 + 9), "SL-RC6", "the first run: " + Text(rows));
            R.Injured(rows, s1 + 11);
            check(Run(rows) == (4, s1 + 9, s1 + 11), "SL-RC6", "a shorter run takes the record: " + Text(rows));
            R.Injured(rows, s2 + 11);
            check(Run(rows) == (12, s2 + 11, s2 + 11), "SL-RC6", "a longer run does not take the record: " + Text(rows));

            var other = new List<SkiRecord>();
            R.Raise(other, K.BusiestDay, s1, First, 50);
            R.Raise(other, K.Rides, s1, First, 700);
            R.Watch(other, s1);
            SkiRecord later = SkiRecord.New((K)200, s1, 7);   // SPARE-OK: test, a later build's kind
            other.Add(later);
            R.Join(rows, other);
            check(rows.Count == 4 && Of(rows, K.BusiestDay) == (60, s1 + 5, 0) && rows[0].m_Since == s1 && Of(rows, K.Rides) == (700, s1, 0) && Run(rows) == (12, s2 + 11, s2 + 11) && rows[3].Equals(later),
                "SL-RC7", "two books do not join: " + Text(rows));
            List<SkiRecord> shorter = new List<SkiRecord>(), longer = new List<SkiRecord>();
            R.Raise(shorter, K.Avalanche, s1, First, 3, 200);
            R.Raise(longer, K.Avalanche, s2, First, 3, 350);
            R.Join(shorter, longer);
            check(shorter.Count == 1 && shorter[0].m_Month == s2 && shorter[0].m_Extra == 350 && shorter[0].m_Since == s1, "SL-RC7", "the longer avalanche of one size does not stay: " + Text(shorter));
            check(R.MonthOfDay(24396, 12) == 24396 && R.MonthOfDay(-1, 12) == -1 && R.MonthOfDay(2033 * 24 + 5, 24) == 2033 * 12 + 2, "SL-RC7", "the month of a day");
            Program.Info("SL-RC Record v1 = 35 B, at most one row per kind");
        }

        private static Entity E(int index) => new Entity { Index = index, Version = 1 };

        private static RecordMonth M(int key, int guests, int skiDays, int net, int rides = -1) => new RecordMonth { Key = key, Guests = guests, SkiDays = skiDays, Net = net, NetKnown = true, Rides = rides };

        private static void Told(List<SkiRecord> rows, int at, int season)
        {
            SkiRecord r = rows[at];
            r.m_Told = season;
            rows[at] = r;
        }

        private static (int Value, int Month, int Before) Of(List<SkiRecord> rows, K kind)
        {
            int at = R.Find(rows, kind);
            return at < 0 ? (-1, -1, -1) : (rows[at].m_Value, rows[at].m_Month, rows[at].m_Before);
        }

        private static (int Value, int Month, int Extra) Run(List<SkiRecord> rows)
        {
            SkiRecord r = rows[R.Find(rows, K.NoInjury)];
            return (r.m_Value, r.m_Month, r.m_Extra);
        }

        private static string Text(List<SkiRecord> rows) => string.Join("; ", rows.Select(r => $"{r.Kind} {r.m_Value} in {r.m_Month}, extra {r.m_Extra}, before {r.m_Before}"));
    }
}
