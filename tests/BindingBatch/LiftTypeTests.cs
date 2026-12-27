// LiftTypeTests (r31, contract 95) - the lift tool's type reaches the hub (liftLine.type), so the dock's Type row lights a chip when the
// tool was opened by its key (no preset). LiftLineTypeRule.ShownTypeId against the real SkiCatalog types, and the binding's one shape:
// the C# writer HubLiftLineState writes every field, and bindings.ts LiftLineState and its default name the same fields (a Gameface
// TypeBegin name with differing property sets exits the game silently, DECISIONS 578).

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace BindingBatch
{
    internal static class LiftTypeTests
    {
        internal static void Run(Func<bool, string, string, bool> check)
        {
            LiftTypeDef fixedGrip = SkiCatalog.LiftById("fixedGrip");
            LiftTypeDef gondola = SkiCatalog.LiftById("gondola");
            LiftTypeDef detachable = SkiCatalog.LiftById("detachable");
            if (!check(fixedGrip != null && gondola != null && detachable != null, "LT0", "SkiCatalog has fixedGrip, detachable and gondola"))
                return;
            check(LiftLineTypeRule.ShownTypeId(null, null) == "", "LT1", "the key-opened tool before the first station shows no type");
            check(LiftLineTypeRule.ShownTypeId(null, gondola) == "gondola", "LT2", "a preset tool (a tile, a lift's Edit) shows its preset");
            check(LiftLineTypeRule.ShownTypeId(detachable, null) == "detachable", "LT3", "the key-opened tool shows the base's type once a line starts");
            check(LiftLineTypeRule.ShownTypeId(detachable, fixedGrip) == "detachable", "LT4", "the base's type wins over the preset");
            check(SkiCatalog.Lifts.All(d => LiftLineTypeRule.ShownTypeId(d, null) == d.Id && d.Id.Length > 0), "LT5",
                  "every lift type sends its Id (the UI's buildItems liftType words)");

            string root = FindRoot();
            if (!check(root != null, "LT6", "no repo root with mod/SkiResortUI/src/bindings.ts above " + AppContext.BaseDirectory))
                return;
            string cs = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "SkiResortHubUISystem.cs"));
            string ts = File.ReadAllText(Path.Combine(root, "mod", "SkiResortUI", "src", "bindings.ts"));
            Match w = Regex.Match(cs, @"TypeBegin\(""SkiResortMod\.LiftLineState""\);([\s\S]*?)TypeEnd\(\)");
            string[] written = Regex.Matches(w.Groups[1].Value, @"PropertyName\(""(\w+)""\)").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
            check(string.Join(",", written) == "available,active,state,type,midStation,typeFree", "LT6", "HubLiftLineState writes " + string.Join(",", written));
            Match i = Regex.Match(ts, @"export interface LiftLineState \{([\s\S]*?)\n\}");
            string[] declared = Regex.Matches(i.Groups[1].Value, @"^\s*(\w+):", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
            check(string.Join(",", declared) == "available,active,state,type,midStation,typeFree", "LT7", "bindings.ts LiftLineState declares " + string.Join(",", declared));
            Match d0 = Regex.Match(ts, @"liftLine: \{([^}]*)\} as LiftLineState");
            string[] defaults = Regex.Matches(d0.Groups[1].Value, @"(\w+):").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
            check(string.Join(",", defaults) == "available,active,state,type,midStation,typeFree", "LT8", "the liftLine default names " + string.Join(",", defaults));
            check(Regex.IsMatch(cs, @"new HubLiftLineState\(inGame, t\.IsActive, state, t\.IsActive \? t\.PendingTypeName : """","), "LT9",
                  "LiftLineNow sends the tool's type while it runs, and \"\" while it is off");
        }

        private static string FindRoot()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "mod", "SkiResortUI", "src", "bindings.ts")))
                    return d.FullName;
            return null;
        }
    }
}
