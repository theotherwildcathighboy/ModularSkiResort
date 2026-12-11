// SkiLog: shared helpers that keep the mod's log short without hiding a fact.
//   * Armed(tag, text): the full ARMED text at the first load of the process; a later load writes "<tag>: ARMED (as at load N)" when
//     the text is the same as the last full one, the full text when it differs.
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

        /// <summary>Game or Editor loads in this process (0 before the first).</summary>
        public static int Load
        {
            get { lock (s_Lock) return s_Load; }
        }

        /// <summary>A Game or Editor load begins: counts it and clears the OnChange memory.</summary>
        public static void NewLoad()
        {
            lock (s_Lock)
            {
                s_Load++;
                s_Last.Clear();
            }
        }

        /// <summary>The line Armed writes: <paramref name="text"/> when it is new or differs from the tag's last full text, else the
        /// short "&lt;tag&gt;: ARMED (as at load N)".</summary>
        public static string ArmedLine(string tag, string text)
        {
            lock (s_Lock)
            {
                if (s_Armed.TryGetValue(tag, out ArmedText last) && string.Equals(last.Text, text, StringComparison.Ordinal))
                    return tag + ": ARMED (as at load " + last.Load.ToString(CultureInfo.InvariantCulture) + ")";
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
