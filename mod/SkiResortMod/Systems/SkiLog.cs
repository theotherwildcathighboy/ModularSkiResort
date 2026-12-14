// SkiLog: shared helpers that keep the mod's log short without hiding a fact.
//   * Armed(tag, text): the full ARMED text at the first load of the process; a later load writes "<tag>: same as at load N" when
//     the text is the same as the last full one, the full text when it differs. A text that names a problem state (inert, inactive,
//     MISSING, NOT FOUND, NOT registered, refused, "!!!") is always written in full, so a later load never hides it.
//   * OnChange(key, text): writes the text only when it differs from the last one written under the key in this load.
//   * Ent(entity): the one log rendering of an entity, "index:version", Entity.Null as "-".
// The memory is process-wide. NewLoad (SkiPrefabCatalogSystem.OnGamePreload, Game or Editor) counts loads and clears the OnChange
// memory, so every load writes each OnChange line at least once. The decision part is pure (tests/ResortBatch links this file).

using System;
using System.Collections.Generic;
using System.Globalization;
#if !NETCOREAPP
using Unity.Entities;
#endif

namespace SkiResortMod.Systems
{
    internal static class SkiLog
    {
        private struct ArmedText
        {
            public string Text;
            public int Load;
        }

        private static readonly object s_Lock = new object();
        private static readonly Dictionary<string, ArmedText> s_Armed = new Dictionary<string, ArmedText>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> s_Last = new Dictionary<string, string>(StringComparer.Ordinal);
        private static int s_Load;
        // Problem states an ARMED text can carry: such a text is never shortened. "MISSING: none" (the catalog's empty list) is not one.
        private static readonly string[] s_ProblemWords = { "NOT FOUND", "NOT registered", "NOT REGISTERED", "INERT", "!!!" };
        // These count only as a state token ("Glade: refused", "Editor — inactive", "placer inert —", "inert until"), not in a
        // description of what a tool does ("(inert while the option is off)", "refused when the city cannot pay", "under 30 m refused,").
        private static readonly string[] s_StateWords = { "inert", "inactive", "refused" };
        private static readonly string[] s_StateBefore = { ": ", "— ", "- ", "] " };
        private static readonly string[] s_StateAfter = { ":", " —", " -", " (", " until", " this load" };

        /// <summary>A Game or Editor load begins: counts it and clears the OnChange memory.</summary>
        public static void NewLoad()
        {
            lock (s_Lock)
            {
                s_Load++;
                s_Last.Clear();
            }
        }

        /// <summary>The Game and Editor loads of this process so far.</summary>
        public static int Loads
        {
            get
            {
                lock (s_Lock)
                    return s_Load;
            }
        }

        /// <summary>True when <paramref name="text"/> names a problem state (s_ProblemWords, a state token of s_StateWords, or MISSING other
        /// than "MISSING: none").</summary>
        public static bool NamesProblem(string text)
        {
            for (int i = 0; i < s_ProblemWords.Length; i++)
            {
                if (text.IndexOf(s_ProblemWords[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            foreach (string word in s_StateWords)
            {
                for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
                {
                    if (IsStateToken(text, at, at + word.Length))
                        return true;
                }
            }
            for (int at = text.IndexOf("MISSING", StringComparison.Ordinal); at >= 0; at = text.IndexOf("MISSING", at + 7, StringComparison.Ordinal))
            {
                if (string.CompareOrdinal(text, at, "MISSING: none", 0, 13) != 0)
                    return true;
            }
            return false;
        }

        /// <summary>The word at [<paramref name="at"/>, <paramref name="end"/>) is a whole word that starts or ends the text, follows a
        /// separator (s_StateBefore) or is followed by one (s_StateAfter).</summary>
        private static bool IsStateToken(string text, int at, int end)
        {
            if ((at > 0 && char.IsLetter(text[at - 1])) || (end < text.Length && char.IsLetter(text[end])))
                return false;
            if (at == 0 || end == text.Length)
                return true;
            foreach (string b in s_StateBefore)
            {
                if (at >= b.Length && string.CompareOrdinal(text, at - b.Length, b, 0, b.Length) == 0)
                    return true;
            }
            foreach (string a in s_StateAfter)
            {
                if (end + a.Length <= text.Length && string.CompareOrdinal(text, end, a, 0, a.Length) == 0)
                    return true;
            }
            return false;
        }

        /// <summary>The line Armed writes: <paramref name="text"/> when it is new, differs from the tag's last full text or names a problem
        /// state, else the short "&lt;tag&gt;: same as at load N".</summary>
        public static string ArmedLine(string tag, string text)
        {
            lock (s_Lock)
            {
                if (s_Armed.TryGetValue(tag, out ArmedText last) && string.Equals(last.Text, text, StringComparison.Ordinal) && !NamesProblem(text))
                    return tag + ": same as at load " + last.Load.ToString(CultureInfo.InvariantCulture);
                s_Armed[tag] = new ArmedText { Text = text, Load = s_Load };
                return text;
            }
        }

        /// <summary>True (and remembered) when <paramref name="text"/> differs from the last text under <paramref name="key"/> this load.</summary>
        public static bool Changed(string key, string text)
        {
            lock (s_Lock)
            {
                if (s_Last.TryGetValue(key, out string last) && string.Equals(last, text, StringComparison.Ordinal))
                    return false;
                s_Last[key] = text;
                return true;
            }
        }

        /// <summary>Forgets everything (tests only).</summary>
        internal static void ResetForTests()
        {
            lock (s_Lock)
            {
                s_Armed.Clear();
                s_Last.Clear();
                s_Load = 0;
            }
        }

        /// <summary>"index:version", the null entity as "-".</summary>
        public static string Ent(EntityRef e)
        {
            return Ent(e.Index, e.Version);
        }

        private static string Ent(int index, int version)
        {
            return index == 0 && version == 0
                ? "-"
                : index.ToString(CultureInfo.InvariantCulture) + ":" + version.ToString(CultureInfo.InvariantCulture);
        }

#if !NETCOREAPP
        /// <summary>"index:version", Entity.Null as "-".</summary>
        public static string Ent(Entity e)
        {
            return Ent(e.Index, e.Version);
        }

        /// <summary>Writes the ARMED text (INFO): in full the first time, short when a later load arms with the same text.</summary>
        public static void Armed(string tag, string text)
        {
            Mod.Log.Info(ArmedLine(tag, text));
        }

        /// <summary>Writes <paramref name="text"/> (INFO) when it differs from the last text under <paramref name="key"/> this load.
        /// Returns whether it wrote.</summary>
        public static bool OnChange(string key, string text)
        {
            if (!Changed(key, text))
                return false;
            Mod.Log.Info(text);
            return true;
        }
#endif
    }
}
