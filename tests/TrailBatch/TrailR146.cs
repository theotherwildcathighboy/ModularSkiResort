// the PIPELINE idiom "Runtime snow renderers get ambient light. Use SetupSnowRenderer" as a source gate.
//   TB-R146a  mod code writes `lightProbeUsage =` in TrailRibbonSystem.Render.cs only (SetupSnowRenderer); any other runtime renderer
//             that set its own probe usage (Off) would light its snow by the sun alone again (tan at dusk, dark at night, r144)
//   TB-R146b  that one write exists (the gate is not vacuous)

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void R146ProbeGateTests()
        {
            string root = FindRepoRoot();
            string mod = Path.Combine(root, "mod", "SkiResortMod");
            var write = new Regex(@"\blightProbeUsage\s*=(?!=)", RegexOptions.CultureInvariant);
            var outside = new List<string>();
            int inRender = 0;
            foreach (string f in Directory.GetFiles(mod, "*.cs", SearchOption.AllDirectories))
            {
                string rel = f.Substring(mod.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal))
                    continue;
                string[] lines = File.ReadAllLines(f);
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i];
                    int cut = code.IndexOf("//", StringComparison.Ordinal);
                    if (cut >= 0)
                        code = code.Substring(0, cut);
                    if (!write.IsMatch(code))
                        continue;
                    if (rel == "Systems/TrailRibbonSystem.Render.cs")
                        inRender++;
                    else
                        outside.Add(rel + ":" + (i + 1));
                }
            }
            Check(outside.Count == 0, "TB-R146a",
                  "no `lightProbeUsage =` write in mod code outside TrailRibbonSystem.Render.cs (use SetupSnowRenderer)" +
                  (outside.Count > 0 ? ": " + string.Join(", ", outside) : ""));
            Check(inRender >= 1, "TB-R146b", $"SetupSnowRenderer's own write is there ({inRender} in TrailRibbonSystem.Render.cs)");
        }
    }
}
