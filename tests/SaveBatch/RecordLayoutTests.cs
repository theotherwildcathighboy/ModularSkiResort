// SL-RC (1.2): the records of a ski area and of the city, a buffer (SkiRecord), and what beats a record (SkiRecordRules).
//   RC1 one v1 row of 35 bytes, the last of the table. RC2 every field and unknown flag bit survives; the self-alias; the numbers of the kinds.
//   RC3 a higher value takes the row; Before stays what stood before the season. RC4 stored months: the days and the seasons, twice the same.
//   RC5 news: a tenth above, none in the first season, once per record and season, one a day in the city; the player can close it.
//   RC6 months without an injured skier. RC7 the book of a sign that is gone joins another one. RC8 which stored months had skiers.
//   RC9 of two avalanches the one with more snow; a row of a book without volumes; what is a close call.
//   RC10 the skier with the most vertical: an equal height changes nobody, a greater one does; saved, and Null when gone.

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
            check(kinds == "0:None 1:BusiestDay 2:Rides 3:Line 4:Vertical 5:SeasonGuests 6:SeasonNet 7:SeasonMonths 8:Depth 9:NewSnow 10:Avalanche 11:AvalanchesDay 12:BuildingsLost 13:NoInjury 14:TreesLost 15:AvalancheCost 16:BlastedAvalanche 17:CloseCall",
                "SL-RC2", "a saved kind moved: " + kinds);

            int s1 = SeasonReportRules.FirstKey(2030, First), s2 = s1 + 12, s3 = s2 + 12;
            var rows = new List<SkiRecord>();
            check(!R.Raise(rows, K.Line, s1 + 5, First, 0) && !R.Raise(rows, K.Depth, s1 + 5, First, -1) && rows.Count == 0, "SL-RC3", "no value made a record: " + Text(rows));
            bool made = R.Raise(rows, K.Line, s1 + 5, First, 40, 0, lift), less = R.Raise(rows, K.Line, s1 + 6, First, 40, 0, trail), more = R.Raise(rows, K.Line, s1 + 6, First, 60, 0, trail);
            check(made && !less && more && rows.Count == 1 && rows[0].m_Value == 60 && rows[0].m_Subject.Equals(trail) && rows[0].m_Before == 0 && rows[0].m_Since == s1 + 5, "SL-RC3", "in one season: " + Text(rows));
            // Who holds the most vertical: the value of the day comes in again and again with the day's best skier
            Entity ann = E(91), ben = E(92);
            var tall = new List<SkiRecord>();
            R.Raise(tall, K.Line, s1 + 5, First, 60, 0, lift);
            R.Raise(tall, K.Avalanche, s1 + 5, First, 3, 400, trail, 9000);
            bool first1 = R.Raise(tall, K.Vertical, s1 + 5, First, 1300, 0, ann), again = R.Raise(tall, K.Vertical, s1 + 5, First, 1300, 0, ann), equal = R.Raise(tall, K.Vertical, s1 + 6, First, 1300, 0, ben);
            SkiRecord kept = tall[R.Find(tall, K.Vertical)];
            check(first1 && !again && !equal && kept.m_Subject.Equals(ann) && kept.m_Month == s1 + 5, "SL-RC10", "an equal height takes the record from its skier: " + Text(tall));
            bool own = R.Raise(tall, K.Vertical, s1 + 6, First, 1500, 0, ann), byBen = R.Raise(tall, K.Vertical, s1 + 7, First, 1900, 0, ben);
            kept = tall[R.Find(tall, K.Vertical)];
            check(own && byBen && kept.m_Subject.Equals(ben) && kept.m_Value == 1900 && tall.Count == 3 && tall[R.Find(tall, K.Line)].m_Subject.Equals(lift) && tall[R.Find(tall, K.Avalanche)].m_Subject.Equals(trail),
                "SL-RC10", "a greater height does not change the skier, or changes the lift or the trail of another record: " + Text(tall));
            // In the save: the citizen comes back. One who is gone is Null (the entity table has no index for it), and the record stays
            foreach (Entity who in new[] { ben, new Entity { Index = -1 } })
            {
                kept.m_Subject = who;
                var bytes = new ByteWriter();
                kept.Serialize(bytes);
                var loaded = new SkiRecord();
                loaded.Deserialize(new ByteReader(bytes.Bytes));
                check(bytes.Bytes.Count == 35 && loaded.m_Subject.Equals(who.Index < 0 ? Entity.Null : ben) && loaded.m_Value == 1900 && loaded.m_Month == s1 + 7 && loaded.Kind == K.Vertical, "SL-RC10", "the skier of a record after a load");
            }
            R.Raise(rows, K.Line, s2 + 5, First, 70);
            R.Raise(rows, K.Line, s2 + 6, First, 80);
            check(rows[0].m_Value == 80 && rows[0].m_Before == 60 && rows[0].m_Month == s2 + 6, "SL-RC3", "the record before the season is lost: " + Text(rows));
            rows.Clear();
            foreach (K kind in new[] { K.Avalanche, K.BlastedAvalanche, K.CloseCall })
            {
                rows.Clear();
                R.Raise(rows, kind, s1 + 6, First, 4, 400, trail, 9000);
                check(!R.Raise(rows, kind, s1 + 7, First, 4, 450, lift, 9000) && !R.Raise(rows, kind, s1 + 7, First, 5, 700, lift, 8999) && R.Raise(rows, kind, s1 + 7, First, 3, 250, lift, 9001) &&
                      rows.Count == 1 && rows[0].m_Value == 3 && rows[0].m_Extra == 250 && rows[0].m_Spare == 9001 && rows[0].m_Subject.Equals(lift) && R.Raise(rows, kind, s1 + 8, First, 4, 300, trail, 9001),
                    "SL-RC9", kind + ": the avalanche with the most snow is not the record: " + Text(rows));
            }
            // A row as the build before the volumes wrote it: 35 bytes of v1, zeros at the end
            var oldBytes = new ByteWriter();
            SkiRecord.New(K.Avalanche, s1 + 6, 4, 620, trail).Serialize(oldBytes);   // SPARE-OK: test
            var oldRow = new SkiRecord();
            oldRow.Deserialize(new ByteReader(oldBytes.Bytes));
            bool AfterOld(int size, int volume) => R.Raise(new List<SkiRecord> { oldRow }, K.Avalanche, s1 + 7, First, size, 300, lift, volume);
            check(oldBytes.Bytes.Count == 35 && oldBytes.Bytes.Skip(31).All(b => b == 0) && oldRow.m_Spare == 0 && oldRow.m_Value == 4 && oldRow.m_Extra == 620 && !AfterOld(3, 90000) && AfterOld(4, 1) && AfterOld(5, 1),
                "SL-RC9", "an avalanche without a volume does not give way to the next one of its size, or gives way to a smaller one");
            check(R.CloseCall(3, 0, 0) && R.CloseCall(5, 0, 0) && !R.CloseCall(2, 0, 0) && !R.CloseCall(5, 1, 0) && !R.CloseCall(5, 0, 1), "SL-RC9", "what is a close call");

            var months = new List<RecordMonth>
            {
                M(s1 + 4, 0, 0, -9000), M(s1 + 5, 900, 600, 4000, 1500), M(s1 + 6, 1100, 800, 9000, 2100), M(s1 + 7, 500, 300, 1000, 700),
                M(s2 + 5, 700, 500, 2000), M(s2 + 6, 1000, 900, 1000), M(s3 + 5, 2000, 1500, 90000),
            };
            rows.Clear();
            bool seeded = R.FromMonths(rows, months, First, s3 + 6), twice = R.FromMonths(rows, months, First, s3 + 6);
            check(seeded && !twice && Of(rows, K.BusiestDay) == (1500, s3 + 5, 900) && Of(rows, K.Rides) == (2100, s1 + 6, 0) && Of(rows, K.SeasonGuests) == (2500, s1 + 7, 0) &&
                  Of(rows, K.SeasonMonths) == (3, s1 + 7, 0) && rows.Count == 4, "SL-RC4", "the book of an older city, no season of it with all its months: " + Text(rows));
            check(rows.All(r => r.m_Since == s1 + 5 || r.m_Since == s1 + 7), "SL-RC4", "the first season of an older city's book is not its first stored one");
            check(R.News(rows, s3 + 6, First) < 0, "SL-RC4", "what an older city brings along is news");
            var whole = new List<RecordMonth>();
            for (int i = 0; i < 24; i++)
                whole.Add(M(s1 + i, i % 12 < 5 ? 0 : 100, i % 12 < 5 ? 0 : 80, i % 12 < 5 ? -500 : i < 12 ? 1000 : 2000));
            rows.Clear();
            R.FromMonths(rows, whole.GetRange(1, 23), First, s3);
            check(Of(rows, K.SeasonNet) == (11500, s2 + 11, 0) && rows[R.Find(rows, K.SeasonNet)].m_Since == s2 + 11, "SL-RC4", "a season without its first month counts by its money: " + Text(rows));
            rows.Clear();
            R.FromMonths(rows, whole, First, s3);
            check(Of(rows, K.SeasonNet) == (11500, s2 + 11, 4500), "SL-RC4", "two whole seasons: " + Text(rows));
            rows.Clear();
            R.FromMonths(rows, whole, First, s2 + 11);
            check(Of(rows, K.SeasonNet) == (4500, s1 + 11, 0), "SL-RC4", "a season that runs counts by its money: " + Text(rows));
            RecordMonth open = whole[3];
            open.NetKnown = false;
            whole[3] = open;
            rows.Clear();
            R.FromMonths(rows, whole, First, s2 + 11);
            check(R.Find(rows, K.SeasonNet) < 0, "SL-RC4", "a season with a month of unknown cost counts by its money: " + Text(rows));
            rows.Clear();
            R.FromMonths(rows, months, First, s3 + 6);
            months.Add(M(s3 + 6, 900, 700, 1));
            check(R.FromMonths(rows, months, First, s3 + 7) && Of(rows, K.SeasonGuests) == (2900, s3 + 6, 2500), "SL-RC4", "the season that runs does not pass the best one: " + Text(rows));

            check(R.Bar(K.BusiestDay, 100) == 111 && R.Bar(K.BusiestDay, 20) == 50 && R.Bar(K.Avalanche, 3) == 3 && R.Bar(K.AvalanchesDay, 3) == 4 && R.Bar(K.Avalanche, 1) == 3 && R.Bar(K.AvalanchesDay, 1) == 3 && R.Bar(K.Rides, int.MaxValue) == int.MaxValue, "SL-RC5", "the bars of the news");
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
            var slides = new List<SkiRecord>();
            foreach ((K kind, int before, int now) in new[] { (K.Line, 40, 400), (K.BuildingsLost, 1, 5), (K.AvalanchesDay, 1, 2), (K.Avalanche, 1, 2) })
            {
                R.Raise(slides, kind, s1 + 5, First, before, 100);
                R.Raise(slides, kind, s2 + 5, First, now, 200);
            }
            check(R.News(slides, s2 + 5, First) < 0, "SL-RC5", "a line, lost buildings or small avalanches are news: " + Text(slides));
            R.Raise(slides, K.Avalanche, s2 + 5, First, 4, 500);
            int slide = R.News(slides, s2 + 5, First);
            check(slide >= 0 && slides[slide].Kind == K.Avalanche, "SL-RC5", "an avalanche of size 4 is no news");
            var snow = new List<SkiRecord>();
            R.Raise(snow, K.Avalanche, s1 + 5, First, 5, 700, default, 9000);
            R.Raise(snow, K.Avalanche, s2 + 5, First, 4, 500, default, 12000);
            check(R.News(snow, s2 + 5, First) == 0 && snow[0].m_Value == 4, "SL-RC5", "the avalanche with the most snow is no news when its size is not larger: " + Text(snow));
            R.Raise(slides, K.Rides, s1 + 5, First, 300);
            R.Raise(slides, K.Rides, s2 + 5, First, 900);
            int skiers = R.News(slides, s2 + 5, First);
            check(skiers >= 0 && slides[skiers].Kind == K.Rides, "SL-RC5", "an avalanche goes before a record of the skiers");
            var found = new List<(Entity Sign, SkiRecord Row)>();
            check(R.Best(found) == -1, "SL-RC5", "news without a record");
            foreach ((K kind, int value, int volume) in new[] { (K.Avalanche, 4, 5000), (K.Avalanche, 4, 7000), (K.Rides, 900, 0), (K.Rides, 1200, 0), (K.Rides, 1100, 0) })
                found.Add((E(50 + found.Count), SkiRecord.New(kind, s2, value, 0, default, volume)));   // SPARE-OK: test
            check(R.Best(found) == 3 && R.Best(found.GetRange(0, 2)) == 1, "SL-RC5", "of the areas not the best record of the day is the city's news");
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

            check(R.Pause(rows, 5) && !R.Pause(rows, 0) && Run(rows) == (12, s2 + 11, s2 + 16) && !R.Injured(rows, s2 + 16) && Run(rows) == (12, s2 + 11, s2 + 16), "SL-RC6",
                "months in which nobody can be injured count: " + Text(rows));
            var none = new List<SkiRecord>();
            check(!R.Pause(none, 3) && none.Count == 0, "SL-RC6", "a pause made a record");
            R.Raise(none, K.Rides, s1, First, 40);
            check(R.Watch(none, s1) && R.Injured(none, s1) && !R.Injured(none, s1) && Run(none) == (0, s1, s1), "SL-RC6", "an injury in the first month: " + Text(none));

            var other = new List<SkiRecord>();
            R.Raise(other, K.BusiestDay, s1, First, 50);
            R.Raise(other, K.Rides, s1, First, 700);
            R.Watch(other, s1);
            SkiRecord later = SkiRecord.New((K)200, s1, 7);   // SPARE-OK: test, a later build's kind
            other.Add(later);
            R.Join(rows, other, s2 + 11);
            check(rows.Count == 4 && Of(rows, K.BusiestDay) == (60, s1 + 5, 0) && rows[0].m_Since == s1 && Of(rows, K.Rides) == (700, s1, 0) && Run(rows) == (23, s2 + 11, s2 + 16) && rows[3].Equals(later),
                "SL-RC7", "two books do not join: " + Text(rows));
            List<SkiRecord> shorter = new List<SkiRecord>(), longer = new List<SkiRecord>();
            R.Raise(shorter, K.Avalanche, s1, First, 3, 200, trail, 2000);
            R.Raise(longer, K.Avalanche, s2, First, 3, 350, lift, 3500);
            check(Joined(s1, false, s1 + 20, false, s1 + 21) == (0, s1), "SL-RC7", "a sign built again without an injury since loses the older start");
            check(Joined(s1, true, s1 + 20, false, s1 + 21) == (0, s1), "SL-RC7", "a sign built again after an old injury loses the older start");
            check(Joined(s1, false, s1 + 20, true, s1 + 21) == (21, s1 + 20) && Joined(s1 + 20, true, s1, false, s1 + 21) == (21, s1 + 20), "SL-RC7", "the longer run is lost when the other book had an injury");
            R.Join(shorter, longer, s2);
            check(shorter.Count == 1 && shorter[0].m_Month == s2 && shorter[0].m_Extra == 350 && shorter[0].m_Spare == 3500 && shorter[0].m_Since == s1, "SL-RC7", "the larger avalanche of one size does not stay: " + Text(shorter));
            check(R.MonthOfDay(24396, 12) == 24396 && R.MonthOfDay(-1, 12) == -1 && R.MonthOfDay(2033 * 24 + 5, 24) == 2033 * 12 + 2, "SL-RC7", "the month of a day");

            // A summer of a pass holder's visits: every month with a load in it does not know its ski days (-1)
            var stored = new List<StarMonth>();
            var watched = new List<SkiSeasonMonthRow>();
            for (int i = 0; i < 12; i++)
            {
                bool winter = i >= 5 && i <= 9;
                stored.Add(new StarMonth { Key = s2 + i, Guests = 50, Net = 10, Known = true, SkiDays = winter && i != 6 ? 40 : -1 });
                if (i != 1)   // a month nobody saw a lift in has no row
                    watched.Add(new SkiSeasonMonthRow { Key = s2 + i, Day = winter ? 9000 : 0, Rides = winter ? 70 : 0 });
            }
            var read = new List<RecordMonth>();
            R.Months(stored, watched, true, read);
            rows.Clear();
            R.FromMonths(rows, read, First, s3);
            check(Of(rows, K.SeasonMonths) == (5, s2 + 9, 0) && Of(rows, K.SeasonNet) == (120, s2 + 9, 0) && Of(rows, K.Rides).Value == 70, "SL-RC8", "summer months with a load in them are months of the ski season: " + Text(rows));
            R.Months(stored, new List<SkiSeasonMonthRow>(), true, read);
            check(read.All(m => m.Skied), "SL-RC8", "guests of a month from before the watch are no skiers");
            R.Months(stored, watched, false, read);
            rows.Clear();
            R.FromMonths(rows, read, First, s3);
            check(R.Find(rows, K.BusiestDay) < 0 && R.Find(rows, K.Rides) < 0 && Of(rows, K.SeasonMonths).Value == 5, "SL-RC8", "with more than 12 days a year a month is a record of a day: " + Text(rows));
            Program.Info("SL-RC Record v1 = 35 B, at most one row per kind");
        }

        private static Entity E(int index) => new Entity { Index = index, Version = 1 };

        private static RecordMonth M(int key, int guests, int skiDays, int net, int rides = -1) => new RecordMonth { Key = key, Guests = guests, SkiDays = skiDays, Net = net, NetKnown = true, Skied = skiDays > 0, Rides = rides };

        /// <summary>The finished and the running run of two joined books.</summary>
        private static (int Value, int Extra) Joined(int start, bool hurt, int otherStart, bool otherHurt, int month)
        {
            List<SkiRecord> a = One(start, hurt), b = One(otherStart, otherHurt);
            R.Join(a, b, month);
            return (a[0].m_Value, a[0].m_Extra);
        }

        private static List<SkiRecord> One(int start, bool hurt)
        {
            SkiRecord r = SkiRecord.New(K.NoInjury, start, 0, start);   // SPARE-OK: test
            r.m_Flags = hurt ? SkiRecord.FlagAfterInjury : (byte)0;
            return new List<SkiRecord> { r };
        }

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

        private static string Text(List<SkiRecord> rows) => string.Join("; ", rows.Select(r => $"{r.Kind} {r.m_Value} in {r.m_Month}, extra {r.m_Extra}, volume {r.m_Spare}, before {r.m_Before}"));
    }
}
