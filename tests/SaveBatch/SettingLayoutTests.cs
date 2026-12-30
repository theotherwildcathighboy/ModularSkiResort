// SL-ST (1.2): the small settings of a ski area and of the city, one row per value (SkiSetting).
//   SL-ST1 one v1 buffer row of 9 bytes, last of 1.2; the released SkiPassPlan is still 36 bytes; no release before 1.2 names it or one of
//          the five single types it replaced, and none of these is in the table (they live in unreleased test cities only, which drop them).
//   SL-ST2 every row survives save + reload, the version byte first; the self-alias is the stripped saved AQN.
//   SL-ST3 set, change and drop touch their own key only: the rows of a later build stay as read; no row = not set, and a saved 0 or
//          int.MinValue is set.
//   SL-ST4 the keys: every number once, and the listed ones never move. A new key needs no line here until it ships.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;
using Unity.Entities;

namespace SaveBatch
{
    public static class SettingLayoutTests
    {
        private static readonly string[] Replaced = { "MapStyle", "LessonPrice", "SeasonDates", "NoticesClosed", "OperationsGrace" };

        private static readonly (string Name, int Key)[] Keys =
        {
            ("MapStyle", 1), ("LessonPrice", 2), ("SeasonOpenMonth", 3), ("SeasonCloseMonth", 4), ("NoticesClosed", 5), ("OperationsLastFreeKey", 6), ("AvalancheMorning", 7), ("Stars", 8), ("SummerOpen", 9), ("AvalancheMorningOpen", 10), ("StarsKept", 11),
            ("GoalSeason", 12), ("GoalBuild", 13), ("GoalGuests", 14), ("GoalRun", 15), ("LastGoalBuild", 16), ("LastGoalGuests", 17), ("LastGoalRun", 18), ("StarsGood", 19), ("StarsBest", 20), ("RideThrough", 21), ("BusCount", 22),
        };

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSetting");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSeasonMonth"), "SL-ST1", "SkiSetting is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "Setting" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 9 &&
                  row.Current.Appended == "m_Key:i32 m_Value:i32", "SL-ST1", "SkiSetting is not one buffer layout of 9 bytes");
            check(SaveLayouts.All.First(r => r.TypeName == "SkiPassPlan").Current.Bytes == 36, "SL-ST1", "the released SkiPassPlan grew");
            string log = File.ReadAllText(Path.Combine(root, "release", "CHANGELOG.md"));
            foreach (string entry in Regex.Split(log, @"(?m)^(?=## \d+\.\d+\.\d+ \()"))
            {
                Match line = Regex.Match(entry, @"(?m)^- Layout versions: (.+?)\r?$");
                if (!Regex.IsMatch(entry, @"^## \d") || !line.Success)
                    continue;
                string[] names = line.Groups[1].Value.Split(',').Select(x => x.Trim().Split(' ')[0]).ToArray();
                check(entry.StartsWith("## 1.2.") || !names.Contains("Setting"), "SL-ST1", "a release before 1.2 names Setting");
                check(!names.Intersect(Replaced).Any(), "SL-ST1", "a release names a type that SkiSetting replaced: it is in players' saves and needs its row back");
            }
            foreach (string name in Replaced)
                check(SaveLayouts.All.All(r => r.Short != name && r.TypeName != "Ski" + name), "SL-ST1", "Ski" + name + " is saved beside its SkiSetting key");

            foreach (int key in new[] { 1, 6, 4711, int.MaxValue })
                foreach (int value in new[] { 0, 150, -1, int.MinValue, int.MaxValue })
                {
                    var a = new SkiSetting { m_Key = key, m_Value = value, m_Version = SkiSetting.CurrentVersion };
                    SkiSetting back = Reload(a, out int bytes, out byte first);
                    check(bytes == 9 && first == SkiSetting.CurrentVersion && back.Equals(a), "SL-ST2", "setting " + key + " = " + value + " did not come back");
                }
            object[] alias = typeof(SkiSetting).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiSetting, SkiResortMod", "SL-ST2",
                "the self-alias is missing or not the stripped saved AQN");

            var rows = new DynamicBuffer<SkiSetting>(new List<SkiSetting>());
            check(!SkiSettingRows.TryGet(rows, SkiSetting.LessonPrice, out int none) && none == 0, "SL-ST3", "an empty buffer has a lesson price");
            rows.Add(new SkiSetting { m_Key = 4711, m_Value = 77, m_Version = 9 });   // a later build's key
            SkiSettingRows.Set(rows, SkiSetting.LessonPrice, 95);
            SkiSettingRows.Set(rows, SkiSetting.OperationsLastFreeKey, int.MinValue);   // OperationsRules.NeverFree
            SkiSettingRows.Set(rows, SkiSetting.SeasonOpenMonth, 0);
            SkiSettingRows.Set(rows, SkiSetting.LessonPrice, 120);
            var loaded = new DynamicBuffer<SkiSetting>(new List<SkiSetting>());
            for (int i = 0; i < rows.Length; i++)
                loaded.Add(Reload(rows[i], out _, out _));
            check(loaded.Length == 4 && Is(loaded, SkiSetting.LessonPrice, 120) && Is(loaded, SkiSetting.OperationsLastFreeKey, int.MinValue) &&
                  Is(loaded, SkiSetting.SeasonOpenMonth, 0) && Is(loaded, 4711, 77), "SL-ST3", "a set or changed value did not survive the save, or a second row appeared");
            check(!SkiSettingRows.TryGet(loaded, SkiSetting.SeasonCloseMonth, out _), "SL-ST3", "a value that was never set reads as set");
            loaded.Add(new SkiSetting { m_Key = SkiSetting.LessonPrice, m_Value = 5 });   // damaged: a second row
            check(Is(loaded, SkiSetting.LessonPrice, 120), "SL-ST3", "the first row of a key does not count");
            SkiSettingRows.Drop(loaded, SkiSetting.LessonPrice);
            check(!SkiSettingRows.TryGet(loaded, SkiSetting.LessonPrice, out _) && loaded.Length == 3 && loaded[0].m_Key == 4711 && loaded[0].m_Value == 77 &&
                  Is(loaded, SkiSetting.OperationsLastFreeKey, int.MinValue), "SL-ST3", "Drop left its key or changed another one");
            SkiSettingRows.Drop(loaded, 99);
            check(loaded.Length == 3, "SL-ST3", "Drop of a key that is not there changed the rows");

            // The keys are the int constants of the type; Notice... are bits of one value
            Dictionary<string, int> keys = typeof(SkiSetting).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(int) && !(f.Name.StartsWith("Notice") && f.Name != "NoticesClosed"))
                .ToDictionary(f => f.Name, f => (int)f.GetRawConstantValue());
            foreach ((string name, int key) in Keys)
                check(keys.TryGetValue(name, out int k) && k == key, "SL-ST4", "the key " + name + " is gone or no longer " + key + ": saved values would change their meaning");
            check(keys.Values.All(k => k > 0) && keys.Values.Distinct().Count() == keys.Count, "SL-ST4", "two settings share a key, or a key is not above 0");
            check(SkiSetting.NoticeOperationsGrace == 1, "SL-ST4", "the bit of the closed operations notice moved");
            check(SkiSetting.NoticeOpeningGuide == 2, "SL-ST4", "the bit of the opening guide moved");
            Program.Info("SL-ST Setting v1 = 9 B a row, " + keys.Count + " keys");
        }

        private static bool Is(DynamicBuffer<SkiSetting> rows, int key, int value) => SkiSettingRows.TryGet(rows, key, out int v) && v == value;

        private static SkiSetting Reload(SkiSetting v, out int bytes, out byte first)
        {
            var w = new ByteWriter();
            v.Serialize(w);
            bytes = w.Bytes.Count;
            first = w.Bytes[0];
            var back = new SkiSetting();
            back.Deserialize(new ByteReader(w.Bytes));
            return back;
        }
    }
}
