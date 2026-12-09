// tools/testbridge/TestBridgeSystem.DenyNames.cs - the `denyNames` op (r48): a name check before a photo. The game gives citizens
// generated names, and one can match a real person's (r45: a hub frame listed a rider with a tester's surname). The page helper
// __denyCheck (helpers.js) sends the hub's visible rider names and the page's visible text leaves; this op compares every word of them,
// case-insensitive, with a deny list and replies the matches.
// The deny list is local and untracked: %LOCALAPPDATA%\SkiTestBridge\deny-names.txt, one name per line (a line with several words denies
// each word; '#' starts a comment). Never put a real name in a tracked file. `extra` adds names for one call. The reply never lists the
// deny entries, only how many there are and which visible names matched. With no entry at all the check cannot pass (`pass` false).
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject DenyNamesCommand(JObject args)
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string file = Path.Combine(Path.Combine(dir, "SkiTestBridge"), DenyNameRules.FileName);
            bool found = File.Exists(file);
            var lines = new List<string>();
            if (found)
                lines.AddRange(File.ReadAllLines(file));
            if (args["extra"] is JArray extra)
            {
                foreach (JToken t in extra)
                    lines.Add((string)t);
            }
            HashSet<string> deny = DenyNameRules.DenyWords(lines);

            var riders = new JArray();
            var flaggedRiders = new JArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (args["names"] is JArray names)
            {
                foreach (JToken t in names)
                {
                    string name = (string)t;
                    if (string.IsNullOrEmpty(name))
                        continue;
                    riders.Add(name);
                    seen.Add(name);
                    string hit = DenyNameRules.FirstMatch(name, deny);
                    if (hit != null)
                        flaggedRiders.Add(new JObject { ["name"] = name, ["word"] = hit });
                }
            }
            var flaggedTexts = new JArray();
            int texts = 0;
            if (args["texts"] is JArray all)
            {
                foreach (JToken t in all)
                {
                    string text = (string)t;
                    if (string.IsNullOrEmpty(text) || seen.Contains(text))
                        continue;
                    texts++;
                    string hit = DenyNameRules.FirstMatch(text, deny);
                    if (hit != null && flaggedTexts.Count < 50)
                        flaggedTexts.Add(new JObject { ["text"] = text.Length > 120 ? text.Substring(0, 120) : text, ["word"] = hit });
                }
            }
            bool pass = deny.Count > 0 && flaggedRiders.Count == 0 && flaggedTexts.Count == 0;
            var result = new JObject
            {
                ["pass"] = pass,
                ["listFile"] = DenyNameRules.FileShown,
                ["listFound"] = found,
                ["denyWords"] = deny.Count,
                ["riders"] = riders,
                ["flaggedRiders"] = flaggedRiders,
                ["textsChecked"] = texts,
                ["flaggedTexts"] = flaggedTexts,
            };
            if (deny.Count == 0)
                result["why"] = $"no deny names: write them to {DenyNameRules.FileShown} (one per line) or pass extra; the check cannot pass without them";
            else if (!pass)
                result["why"] = "a visible name matches the deny list: change the frame (another lift, another moment) before the photo";
            return result;
        }
    }
}
