// SL-LP (1.2): a ski area's own lesson price on the Welcome Sign (SkiLessonPrice).
//   SL-LP1 one v1 component row of 13 bytes, after MapSlide; the released SkiPassPlan beside it is still 36 bytes; no released changelog
//          entry names it, so an older save has none and an older build skips it.
//   SL-LP2 every field survives save + reload, the version byte first; Own and Default keep a spare and flag bits of a later build; the
//          self-alias is the stripped saved AQN.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Colossal.Serialization.Entities;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class LessonPriceLayoutTests
    {
        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            int at = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiLessonPrice");
            if (!check(at > Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiMapSlide"), "SL-LP1", "SkiLessonPrice is missing from SaveLayouts.All or out of order"))
                return;
            SaveLayouts.Layout row = SaveLayouts.All[at];
            check(row.Short == "LessonPrice" && row.Kind == SaveLayouts.KindComponent && row.Versions.Length == 1 && row.Current.Bytes == 13 &&
                  row.Current.Appended == "m_Flags:i32 m_Price:i32 m_Spare:i32", "SL-LP1", "SkiLessonPrice is not one component layout of 13 bytes");
            check(SaveLayouts.All.First(r => r.TypeName == "SkiPassPlan").Current.Bytes == 36, "SL-LP1", "the released SkiPassPlan grew");
            string log = File.ReadAllText(Path.Combine(root, "release", "CHANGELOG.md"));
            foreach (string entry in Regex.Split(log, @"(?m)^(?=## \d+\.\d+\.\d+ \(PDX version \d)"))
                check(!Regex.IsMatch(entry, @"^## \d") || entry.StartsWith("## 1.2.") || !entry.Contains("LessonPrice"), "SL-LP1", "a release before 1.2 names LessonPrice");

            foreach (int price in new[] { 5, 150, 600, int.MinValue })
                foreach (int spare in new[] { 0, 77, int.MinValue })
                {
                    var a = new SkiLessonPrice(price) { m_Spare = spare };   // SPARE-OK: test
                    a.m_Flags |= 0x40000000;
                    var w = new ByteWriter();
                    a.Serialize(w);
                    var back = new SkiLessonPrice();
                    back.Deserialize(new ByteReader(w.Bytes));
                    check(w.Bytes.Count == 13 && w.Bytes[0] == SkiLessonPrice.CurrentVersion && back.Equals(a) && back.IsOwn, "SL-LP2", "a lesson price of " + price + " did not come back");
                    SkiLessonPrice off = back.Default(), on = off.Own(95);
                    check(!off.IsOwn && off.m_Flags == 0x40000000 && off.m_Spare == spare && on.IsOwn && on.m_Price == 95 && on.m_Flags == (0x40000000 | 1) && on.m_Spare == spare,
                        "SL-LP2", "Own or Default loses a later build's bits or spare");
                }
            check(!default(SkiLessonPrice).IsOwn, "SL-LP2", "a sign without the component reads as an own price");
            object[] alias = typeof(SkiLessonPrice).GetCustomAttributes(typeof(FormerlySerializedAsAttribute), false);
            check(alias.Length == 1 && ((FormerlySerializedAsAttribute)alias[0]).oldName == "SkiResortMod.Systems.SkiLessonPrice, SkiResortMod", "SL-LP2",
                "the self-alias is missing or not the stripped saved AQN");
            Program.Info("SL-LP LessonPrice v1 = 13 B");
        }
    }
}
