// tools/testbridge/DenyNameRules.cs - r48: the pure word matching of the bridge's denyNames op (TestBridgeSystem.DenyNames.cs).
// Pure file: System, System.Collections.Generic and System.Text only (tests/ResortBatch links it: DenyNameTests).
using System;
using System.Collections.Generic;
using System.Text;

namespace SkiTestBridge
{
    /// <summary>Pure word matching of the deny-name check.</summary>
    public static class DenyNameRules
    {
        public const string FileName = "deny-names.txt";
        public const string FileShown = "%LOCALAPPDATA%\\SkiTestBridge\\" + FileName;   // the form replies show (no home path)

        /// <summary>The words of a text: runs of letters, upper-cased (invariant). "O'Neil-Ray" gives O, NEIL, RAY.</summary>
        public static List<string> Words(string text)
        {
            var words = new List<string>();
            if (string.IsNullOrEmpty(text))
                return words;
            var sb = new StringBuilder();
            foreach (char c in text)
            {
                if (char.IsLetter(c))
                {
                    sb.Append(char.ToUpperInvariant(c));
                    continue;
                }
                if (sb.Length > 0)
                {
                    words.Add(sb.ToString());
                    sb.Length = 0;
                }
            }
            if (sb.Length > 0)
                words.Add(sb.ToString());
            return words;
        }

        /// <summary>The deny words of the list file's lines and the extra names: every word of each line, '#' comments and words under 2
        /// letters dropped (a lone initial would match too much).</summary>
        public static HashSet<string> DenyWords(IEnumerable<string> lines)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (lines == null)
                return set;
            foreach (string raw in lines)
            {
                if (raw == null)
                    continue;
                int hash = raw.IndexOf('#');
                foreach (string w in Words(hash >= 0 ? raw.Substring(0, hash) : raw))
                {
                    if (w.Length >= 2)
                        set.Add(w);
                }
            }
            return set;
        }

        /// <summary>The first word of `text` that is on the deny list, or null.</summary>
        public static string FirstMatch(string text, HashSet<string> deny)
        {
            if (deny == null || deny.Count == 0)
                return null;
            foreach (string w in Words(text))
            {
                if (deny.Contains(w))
                    return w;
            }
            return null;
        }
    }
}
