// HubTriggerTests - the hub triggers' argument TYPES agree between C# and TS (r29 objectactions, contract 94). tools/check-bundle.js R1 checks
// the names and the arity of every trigger; this host adds the types: each `new TriggerBinding<A, B>(Group, "name", ...)` in the hub system's
// files against bindings.ts `name: (a: TA, b: TB): void => fire(TRIGGER.name, ...)`, with Entity = Entity, bool = boolean, int / float =
// number, string = string. A bool sent where C# reads an Entity binds nothing in game and logs nothing (the Gameface trigger is silent).
// The r29 triggers are named: editLift (Entity, Entity) and setTrailClosed (Entity, bool); both are in NeedsEntity (a trail or a lift gone
// since the push is refused at trigger time) and in the Apply dispatch.
// The files are read from the repo (the first parent of the test's folder that holds mod/SkiResortUI/src/bindings.ts).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace BindingBatch
{
    internal static class HubTriggerTests
    {
        internal static void Run(Func<bool, string, string, bool> check)
        {
            string root = FindRoot();
            if (!check(root != null, "trigger types", "no repo root with mod/SkiResortUI/src/bindings.ts above " + AppContext.BaseDirectory))
                return;
            string ts = File.ReadAllText(Path.Combine(root, "mod", "SkiResortUI", "src", "bindings.ts"));
            string sysDir = Path.Combine(root, "mod", "SkiResortMod", "Systems");
            string hubCs = string.Join("\n", Directory.GetFiles(sysDir, "SkiResortHubUISystem*.cs").OrderBy(f => f, StringComparer.Ordinal).Select(File.ReadAllText));

            // C#: name -> generic arguments
            var cs = new Dictionary<string, string[]>();
            foreach (Match m in Regex.Matches(hubCs, @"new\s+TriggerBinding\s*(?:<([^>]*)>)?\s*\(\s*Group\s*,\s*""(\w+)"""))
                cs[m.Groups[2].Value] = m.Groups[1].Success ? m.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray() : new string[0];
            // TS: name -> parameter types
            var tsArgs = new Dictionary<string, string[]>();
            foreach (Match m in Regex.Matches(ts, @"^\s*(\w+):\s*\(([^)]*)\)\s*:\s*void\s*=>\s*fire\(TRIGGER\.(\w+)", RegexOptions.Multiline))
            {
                string[] parts = m.Groups[2].Value.Trim().Length == 0 ? new string[0]
                    : m.Groups[2].Value.Split(',').Select(p => p.Trim()).Select(p => Wire(ts, p.Substring(p.IndexOf(':') + 1).Trim(), 0)).ToArray();
                tsArgs[m.Groups[3].Value] = parts;
            }
            check(cs.Count >= 40 && tsArgs.Count >= 40, "trigger types", $"parsed {cs.Count} C# and {tsArgs.Count} TS triggers, want at least 40 each");

            int compared = 0;
            foreach (KeyValuePair<string, string[]> kv in cs)
            {
                if (!tsArgs.TryGetValue(kv.Key, out string[] want))
                    continue;   // a trigger without a hubTriggers wrapper (R1 checks the name)
                compared++;
                string got = string.Join(", ", kv.Value.Select(TsOf));
                check(got == string.Join(", ", want), "trigger types " + kv.Key, $"C# <{string.Join(", ", kv.Value)}> reads as ({got}), TS sends ({string.Join(", ", want)})");
            }
            check(compared >= 40, "trigger types", $"only {compared} trigger(s) compared");

            // r29: the two new triggers, their shapes, the entity check and the dispatch
            check(cs.TryGetValue("editLift", out string[] el) && string.Join(",", el) == "Entity,Entity", "r29 editLift", "C# editLift is not TriggerBinding<Entity, Entity>");
            check(tsArgs.TryGetValue("editLift", out string[] elTs) && string.Join(",", elTs) == "Entity,Entity", "r29 editLift", "TS editLift is not (lift: Entity, top: Entity)");
            check(cs.TryGetValue("setTrailClosed", out string[] sc) && string.Join(",", sc) == "Entity,bool", "r29 setTrailClosed", "C# setTrailClosed is not TriggerBinding<Entity, bool>");
            check(tsArgs.TryGetValue("setTrailClosed", out string[] scTs) && string.Join(",", scTs) == "Entity,boolean", "r29 setTrailClosed",
                "TS setTrailClosed is not (trail: Entity, closed: boolean)");
            Match needs = Regex.Match(hubCs, @"private static bool NeedsEntity\(RequestKind kind, Entity entity\)[\s\S]*?return true;");
            check(needs.Success && needs.Value.Contains("case RequestKind.EditLift:") && needs.Value.Contains("case RequestKind.SetTrailClosed:"), "r29 NeedsEntity",
                "EditLift and SetTrailClosed must refuse a dead entity at trigger time (NeedsEntity)");
            check(Regex.IsMatch(hubCs, @"case RequestKind\.EditLift:\s*ApplyEditLift\(r\.Entity, r\.Entity2, r\.Source\);"), "r29 dispatch", "EditLift is not dispatched to ApplyEditLift");
            check(Regex.IsMatch(hubCs, @"case RequestKind\.SetTrailClosed:\s*ApplyTrailRequest\(r\);"), "r29 dispatch", "SetTrailClosed is not dispatched to ApplyTrailRequest");
            check(Regex.IsMatch(hubCs, @"trails\.RequestClosed\(r\.Entity, r\.Bool, source\)"), "r29 writer", "SetTrailClosed does not call TrailSystem.RequestClosed");
            check(Regex.IsMatch(hubCs, @"m_LiftLineTool\.TryActivate\(""hub edit"""), "r29 edit entry", "editLift does not open the lift tool through its own TryActivate entry");
        }

        /// <summary>What a TS parameter type sends on the wire: a string literal union or an alias of one = string, a number literal union =
        /// number; Entity, boolean, number and string as written. An alias is looked up as `export type Name = ...;` in bindings.ts.</summary>
        private static string Wire(string ts, string type, int depth)
        {
            type = type.Trim();
            if (type == "Entity" || type == "boolean" || type == "number" || type == "string")
                return type;
            if (Regex.IsMatch(type, @"^\|?\s*""[^""]*""(\s*\|\s*""[^""]*"")*$"))
                return "string";
            if (Regex.IsMatch(type, @"^\|?\s*\d+(\s*\|\s*\d+)*$"))
                return "number";
            if (depth < 3 && Regex.IsMatch(type, @"^\w+$"))
            {
                Match a = Regex.Match(ts, @"export\s+type\s+" + type + @"\s*=\s*([^;]*);");
                if (a.Success)
                    return Wire(ts, Regex.Replace(a.Groups[1].Value, @"\s+", " ").Trim(), depth + 1);
            }
            return type;
        }

        /// <summary>The TS type a C# trigger argument binds as.</summary>
        private static string TsOf(string cs)
        {
            switch (cs)
            {
                case "Entity": return "Entity";
                case "bool": return "boolean";
                case "int": case "float": case "double": case "uint": return "number";
                case "string": return "string";
                default: return "?" + cs;
            }
        }

        internal static string FindRoot()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "mod", "SkiResortUI", "src", "bindings.ts")))
                    return d.FullName;
            return null;
        }
    }
}
