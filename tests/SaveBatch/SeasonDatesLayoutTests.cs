// SL-SD (1.2): a ski area's own season months on the Welcome Sign (SkiSeasonDates).
//   SL-SD1 one v1 component row of 17 bytes, after MapStyle; no released changelog entry names it, so an older save has none (automatic) and
//          an older build skips it.
//   SL-SD2 every field survives save + reload, the version byte first; Own and Automatic keep a spare and flag bits of a later build; the
//          self-alias is the stripped saved AQN.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class SeasonDatesLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiSeasonDates");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiMapStyle"), "SL-SD1", "SkiSeasonDates is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "SeasonDates" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 17 &&
                  row.Current.Appended == "m_Flags:i32 m_OpenMonth:i32 m_CloseMonth:i32 m_Spare:i32", "SL-SD1", "SkiSeasonDates is not one component layout of 17 bytes");
            string log = File.ReadAllText(Path.Combine(root, "release", "CHANGELOG.md"));
            foreach (string entry in Regex.Split(log, @"(?m)^(?=## \d+\.\d+\.\d+ \(PDX version \d)"))
                check(!Regex.IsMatch(entry, @"^## \d") || entry.StartsWith("## 1.2.") || !entry.Contains("SeasonDates"), "SL-SD1", "a release before 1.2 names SeasonDates");

            foreach (var months in new[] { (Open: 8, Close: 4), (Open: 0, Close: 11), (Open: 11, Close: 0), (Open: -7, Close: int.MaxValue) })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    var a = new SkiSeasonDates(months.Open, months.Close) { m_Spare = spare };   // SPARE-OK: test
                    a.m_Flags |= 0x40000000;
                    var w = new ByteWriter();
                    a.Serialize(w);
                    var back = new SkiSeasonDates();
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 17 && w.Bytes[0] == SkiSeasonDates.CurrentVersion && back.Equals(a) && back.IsOwn, "SL-SD2", "months " + months + " did not come back");
                    SkiSeasonDates off = back.Automatic(), on = off.Own(9, 5);
                    check(!off.IsOwn && off.m_Flags == 0x40000000 && off.m_Spare == spare && on.IsOwn && on.m_OpenMonth == 9 && on.m_CloseMonth == 5 &&
                          on.m_Flags == (0x40000000 | 1) && on.m_Spare == spare, "SL-SD2", "Own or Automatic loses a later build's bits or spare");
                    check(!off.IsEmpty && !on.IsEmpty, "SL-SD2", "the way back to automatic removes a value that a later build uses");
                }
            check(!default(SkiSeasonDates).IsOwn, "SL-SD2", "an empty value reads as own months");
            check(new SkiSeasonDates(5, 4).Automatic().IsEmpty && !new SkiSeasonDates(5, 4).IsEmpty, "SL-SD2", "the way back to automatic keeps the value");   // SPARE-OK: test
            object[] alias = typeof(SkiSeasonDates).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiSeasonDates, SkiResortMod", "SL-SD2",
                "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-SD SeasonDates v1 = 17 B");
        }
    }
}
