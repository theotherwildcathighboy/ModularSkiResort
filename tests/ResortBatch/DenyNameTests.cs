// r48: tests for the test bridge's deny-name matching (tools/testbridge/DenyNameRules.cs), the check before a photo that shows citizen
// names. Oracles are hand values. The names here are made up; real names belong only in the untracked local list.

using System;
using System.Collections.Generic;
using SkiTestBridge;

namespace ResortBatch
{
    public static class DenyNameTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "DenyNames";
            List<string> words = DenyNameRules.Words("O'Neil-Ray  Vance");
            check(words.Count == 4 && words[0] == "O" && words[1] == "NEIL" && words[2] == "RAY" && words[3] == "VANCE", W, "words are letter runs, upper-cased");
            check(DenyNameRules.Words(null).Count == 0 && DenyNameRules.Words("").Count == 0, W, "no text, no words");
            check(DenyNameRules.Words("Zoë Ångström")[0] == "ZOË", W, "letters beyond ASCII stay in the word");

            HashSet<string> deny = DenyNameRules.DenyWords(new[] { "Quill", "  bramble  # a comment", "# Hidden", "", null, "Tamsin Okoro", "J" });
            check(deny.Count == 4 && deny.Contains("QUILL") && deny.Contains("BRAMBLE") && deny.Contains("TAMSIN") && deny.Contains("OKORO"), W, "every word of a line, comments and blank lines dropped");
            check(!deny.Contains("J") && !deny.Contains("HIDDEN") && !deny.Contains("A"), W, "a lone initial and comment words are not denied");

            check(DenyNameRules.FirstMatch("Arlo Quill", deny) == "QUILL", W, "a surname matches");
            check(DenyNameRules.FirstMatch("tamsin Hale", deny) == "TAMSIN", W, "a first name matches, any case");
            check(DenyNameRules.FirstMatch("Quillon Brook", deny) == null, W, "a longer word that starts with a deny name does not match");
            check(DenyNameRules.FirstMatch("Bramble-Hale", deny) == "BRAMBLE", W, "a double-barreled name matches its part");
            check(DenyNameRules.FirstMatch("Gully Express: 4 trails", deny) == null, W, "ordinary hub text does not match");
            check(DenyNameRules.FirstMatch("Arlo Quill", new HashSet<string>()) == null && DenyNameRules.FirstMatch("Arlo Quill", null) == null, W, "an empty list matches nothing");
            check(DenyNameRules.DenyWords(null).Count == 0, W, "no lines, no deny words");
        }
    }
}
