// SkiLogLine: pure builders that keep the counter lines short without hiding a fact.
//   * Compact(head, tail): the head verbatim (field scripts parse it), the tail without its zero clauses. A clause is an item of a ", " /
//     "; " list; it is zero when it carries digits and all of them are 0 (a clock time "hh:mm" and double-quoted names do not count).
//     A kept item keeps its own zeros; its parenthesized lists are compacted the same way, an emptied "( )" goes. A dropped item's label
//     ("boot walks: ...") moves to the next kept item of its ", " list. Text without digits always stays.
//   * Changed: a periodic line goes out only when its text changed (a paused sim repeats it word for word).
//   * NotArmedLine: on the main menu the tools write one folded line per menu visit instead of one line each.
// The test hosts link this file (tests/ResortBatch LogLineTests).

using System.Text;

namespace SkiResortMod.Systems
{
    internal static class SkiLogLine
    {
        private const char HeadMark = '\u0001';

        /// <summary><paramref name="head"/> + <paramref name="tail"/> without the tail's zero clauses. The tail starts with ", " or "; ",
        /// or with a " (...)" group that belongs to the head's last item.</summary>
        public static string Compact(string head, string tail)
        {
            if (string.IsNullOrEmpty(tail))
                return head;
            string list = DropZeros(HeadMark + tail);
            return list == null ? head + tail : head + list.Substring(1);
        }

        /// <summary>The list without its zero items (see the file header); the text unchanged when its parentheses or quotes do not
        /// balance.</summary>
        public static string DropZeros(string list)
        {
            return Balanced(list) ? StripList(list) : list;
        }

        /// <summary>Appends <paramref name="sep"/> + "value what" when the value is not 0.</summary>
        public static void Nonzero(StringBuilder sb, long value, string what, string sep = ", ")
        {
            if (value != 0)
                sb.Append(sep).Append(value).Append(' ').Append(what);
        }

        /// <summary>The nonzero parts as "value what", joined by <paramref name="sep"/> ("" when all are 0).</summary>
        public static string JoinNonzero(string sep, params (long Value, string What)[] parts)
        {
            var sb = new StringBuilder();
            foreach ((long value, string what) in parts)
                Nonzero(sb, value, what, sb.Length > 0 ? sep : "");
            return sb.ToString();
        }

        /// <summary>The text with every entity rendering "index:version" as "#" (a compare key: entity ids move between loads).</summary>
        public static string WithoutEntityIds(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int end = EntityIdEnd(text, i);
                if (end > i)
                {
                    sb.Append('#');
                    i = end;
                }
                else
                    sb.Append(text[i++]);
            }
            return sb.ToString();
        }

        /// <summary>The end of an "index:version" token starting at <paramref name="i"/> (digits, a colon, digits, no digit, letter, dot or
        /// colon on either side), else <paramref name="i"/>.</summary>
        private static int EntityIdEnd(string s, int i)
        {
            if (i > 0 && IsWordish(s[i - 1]))
                return i;
            int j = i;
            while (j < s.Length && char.IsDigit(s[j]))
                j++;
            if (j == i || j >= s.Length || s[j] != ':')
                return i;
            int k = j + 1;
            while (k < s.Length && char.IsDigit(s[k]))
                k++;
            if (k == j + 1 || (k < s.Length && IsWordish(s[k])))
                return i;
            return k;
        }

        private static bool IsWordish(char c) => char.IsLetterOrDigit(c) || c == '.' || c == ':' || c == '_';

        /// <summary>Whether a periodic counter line goes out: only when it differs from the last one written (it then becomes
        /// <paramref name="last"/>). A paused sim keeps every count and the "at frame N" clause, so a repeat says nothing new.</summary>
        public static bool Changed(string line, ref string last)
        {
            if (line == null || line == last)
                return false;
            last = line;
            return true;
        }

        public enum NamedLine : byte { Skip, Wait, Write }

        /// <summary>A line that lists <paramref name="count"/> named things: none skips it, unresolved names wait up to
        /// <paramref name="maxWait"/> passes (then the line goes out with what it has: silence must be impossible).</summary>
        public static NamedLine WaitForNames(int count, bool named, int waited, int maxWait)
        {
            if (count == 0)
                return NamedLine.Skip;
            return named || waited >= maxWait ? NamedLine.Write : NamedLine.Wait;
        }

        // ------------------------------------------------------------------ the main menu's NOT ARMED lines

        private static int s_MenuNotedAtLoad = -1;

        /// <summary>The NOT ARMED line of a system that does not arm in <paramref name="mode"/>, or null. On the main menu only the first
        /// system after a city or Editor load writes, for all of them (<paramref name="loads"/>: SkiLog.Loads).</summary>
        public static string NotArmedLine(string tag, string mode, int loads)
        {
            if (mode != "MainMenu")
                return tag + ": NOT ARMED (mode " + mode + ")";
            if (s_MenuNotedAtLoad == loads)
                return null;
            s_MenuNotedAtLoad = loads;
            return "Main menu: the tools and the lift systems are NOT ARMED until a city or the Editor loads (" + tag + " and the others)";
        }

#if !NETCOREAPP
        /// <summary>Writes the NOT ARMED line of <paramref name="tag"/> (INFO), folded on the main menu (NotArmedLine).</summary>
        public static void NotArmed(string tag, Game.GameMode mode)
        {
            string line = NotArmedLine(tag, mode.ToString(), SkiLog.Loads);
            if (line != null)
                Mod.Log.Info(line);
        }
#endif

        /// <summary>Forgets the main menu memory (tests only).</summary>
        internal static void ResetForTests()
        {
            s_MenuNotedAtLoad = -1;
        }

        // ------------------------------------------------------------------ the list parser

        private static bool Balanced(string s)
        {
            int depth = 0;
            bool quote = false;
            foreach (char c in s)
            {
                if (c == '"')
                    quote = !quote;
                else if (quote)
                    continue;
                else if (c == '(')
                    depth++;
                else if (c == ')' && --depth < 0)
                    return false;
            }
            return depth == 0 && !quote;
        }

        private static string StripList(string list)
        {
            var sb = new StringBuilder(list.Length);
            string pendingSep = null;
            string pendingLabel = null;
            int at = 0;
            string sep = "";
            while (at <= list.Length)
            {
                int end = NextSeparator(list, at);
                string item = list.Substring(at, end - at);
                if (sep == "; ")
                    pendingLabel = null;   // a label spans its ", " list only
                if (IsZero(item))
                {
                    string label = LabelOf(item);
                    if (label != null)
                        pendingLabel = label;
                    pendingSep = Stronger(pendingSep, sep);
                }
                else
                {
                    string kept = StripGroups(item);
                    if (pendingLabel != null && LabelOf(kept) == null)
                        kept = pendingLabel + ": " + kept;
                    pendingLabel = null;
                    if (sb.Length > 0)
                        sb.Append(Stronger(pendingSep, sep));
                    sb.Append(kept);
                    pendingSep = null;
                }
                if (end >= list.Length)
                    break;
                sep = list.Substring(end, 2);
                at = end + 2;
            }
            return sb.ToString();
        }

        /// <summary>The index of the next ", " or "; " at depth 0 outside quotes, or the length.</summary>
        private static int NextSeparator(string s, int from)
        {
            int depth = 0;
            bool quote = false;
            for (int i = from; i < s.Length - 1; i++)
            {
                char c = s[i];
                if (c == '"')
                    quote = !quote;
                else if (quote)
                    continue;
                else if (c == '(')
                    depth++;
                else if (c == ')')
                    depth--;
                else if (depth == 0 && (c == ',' || c == ';') && s[i + 1] == ' ')
                    return i;
            }
            return s.Length;
        }

        private static string Stronger(string a, string b)
        {
            if (a == "; " || b == "; ")
                return "; ";
            return a ?? b;
        }

        /// <summary>True when the item carries digits and all of them are 0. The head mark, clock times and quoted text never count as
        /// zero digits.</summary>
        private static bool IsZero(string item)
        {
            bool digit = false;
            bool quote = false;
            for (int i = 0; i < item.Length; i++)
            {
                char c = item[i];
                if (c == HeadMark)
                    return false;
                if (c == '"')
                {
                    quote = !quote;
                    continue;
                }
                if (quote || c < '0' || c > '9')
                    continue;
                if (IsClock(item, i))
                {
                    i += 4;
                    continue;
                }
                if (c != '0')
                    return false;
                digit = true;
            }
            return digit;
        }

        /// <summary>"hh:mm" starts at <paramref name="i"/> (two digits, a colon, two digits, no digit on either side).</summary>
        private static bool IsClock(string s, int i)
        {
            if (i + 5 > s.Length || (i > 0 && char.IsDigit(s[i - 1])) || (i + 5 < s.Length && char.IsDigit(s[i + 5])))
                return false;
            return char.IsDigit(s[i]) && char.IsDigit(s[i + 1]) && s[i + 2] == ':' && char.IsDigit(s[i + 3]) && char.IsDigit(s[i + 4]);
        }

        /// <summary>The text before the item's first ": " at depth 0 when it has no digit ("boot walks"), else null.</summary>
        private static string LabelOf(string item)
        {
            int depth = 0;
            bool quote = false;
            for (int i = 0; i < item.Length - 1; i++)
            {
                char c = item[i];
                if (c == '"')
                    quote = !quote;
                else if (quote)
                    continue;
                else if (c == '(')
                    depth++;
                else if (c == ')')
                    depth--;
                else if (c >= '0' && c <= '9' || c == HeadMark)
                    return null;
                else if (depth == 0 && c == ':' && item[i + 1] == ' ')
                    return i > 0 ? item.Substring(0, i) : null;
            }
            return null;
        }

        /// <summary>The item with each parenthesized list compacted; an emptied group goes with the space before it.</summary>
        private static string StripGroups(string item)
        {
            if (item.IndexOf('(') < 0)
                return item;
            var sb = new StringBuilder(item.Length);
            bool quote = false;
            for (int i = 0; i < item.Length; i++)
            {
                char c = item[i];
                if (c == '"')
                    quote = !quote;
                if (quote || c != '(')
                {
                    sb.Append(c);
                    continue;
                }
                int close = Matching(item, i);
                string inner = StripList(item.Substring(i + 1, close - i - 1));
                if (inner.Length == 0)
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                        sb.Length--;
                }
                else
                    sb.Append('(').Append(inner).Append(')');
                i = close;
            }
            return sb.ToString();
        }

        private static int Matching(string s, int open)
        {
            int depth = 0;
            bool quote = false;
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                    quote = !quote;
                else if (quote)
                    continue;
                else if (c == '(')
                    depth++;
                else if (c == ')' && --depth == 0)
                    return i;
            }
            return s.Length - 1;   // Balanced ran first: not reached
        }
    }
}
