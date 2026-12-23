// SL-LR: every saved type but SkiTrail stands in LeftoverRecords.Query (LeftoverClearSystem.cs), so a record that lost its object is
// cleared at a load. The game never clears it (ClearSystem.cs lists 20 vanilla types), and its count grew with every load (1.1.2).

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace SaveBatch
{
    public static class LeftoverTests
    {
        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            string dir = Path.Combine(root, "mod", "SkiResortMod");
            string path = Path.Combine(dir, "Systems", "LeftoverClearSystem.cs");
            if (!check(File.Exists(path), "SL-LR", "LeftoverClearSystem.cs not found"))
                return;
            string text = File.ReadAllText(path);
            Match any = Regex.Match(text, @"Any = new\[\]\s*\{(.*?)\}", RegexOptions.Singleline);
            Match none = Regex.Match(text, @"None = new\[\]\s*\{(.*?)\}", RegexOptions.Singleline);
            if (!check(any.Success && none.Success, "SL-LR", "the query's Any or None list was not found"))
                return;
            int n = 0;
            foreach (SaveLayouts.Layout row in SaveLayouts.All)
            {
                bool listed = any.Groups[1].Value.Contains("<" + row.TypeName + ">()");
                if (row.TypeName == "SkiTrail")
                {
                    check(!listed, "SL-LR", "SkiTrail is in the Any list: every trail would be destroyed at a load");
                    continue;
                }
                check(listed, "SL-LR", row.TypeName + " is saved but not in LeftoverRecords.Query: a record without its object would multiply");
                n++;
            }
            foreach (string keep in new[] { "PrefabRef", "PrefabData", "SkiTrail", "Game.City.City" })
                check(none.Groups[1].Value.Contains("<" + keep + ">()"), "SL-LR", keep + " is not in the None list: live entities would be destroyed");
            string mod = File.ReadAllText(Path.Combine(dir, "Mod.cs"));
            check(mod.Contains("UpdateBefore<LeftoverClearSystem, Game.Serialization.ClearSystem>") &&
                  mod.Contains("UpdateAfter<LeftoverRepairSystem, Game.Serialization.RequiredComponentSystem>"), "SL-LR",
                  "LeftoverClearSystem / LeftoverRepairSystem are not registered at their Deserialize anchors in Mod.cs");
            Program.Info("SL-LR " + n + " saved types are cleared when their object is gone; trails are left out");
        }
    }
}
