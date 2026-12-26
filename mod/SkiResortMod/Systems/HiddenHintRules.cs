// The hints of the hub's Overview that the player hid, as the text one hidden mod setting holds (no save data).
// An entry is "x,z,id,until;": the Welcome Sign's place in whole meters (an entity id changes at every load), the hint's id of the UI
// (letters and digits, WorthALook.tsx) and the month key the ski area opens its next ski season in. From that month on it shows again.
// Pure: ResortBatch HiddenHintTests.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace SkiResortMod.Systems
{
    internal struct HiddenHint
    {
        public int X, Z;
        public string Id;
        public int Until;
    }

    internal static class HiddenHintRules
    {
        /// <summary>The oldest entries leave the setting first.</summary>
        public const int MaxEntries = 64;
        public const int MaxIdLength = 16;

        public static bool IsId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength)
                return false;
            foreach (char c in id)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z')))
                    return false;
            return true;
        }

        /// <summary>The setting's entries. A part that is no whole entry is left out: a player can edit the options file.</summary>
        public static void Parse(string text, List<HiddenHint> into)
        {
            into.Clear();
            if (string.IsNullOrEmpty(text))
                return;
            foreach (string part in text.Split(';'))
            {
                string[] f = part.Split(',');
                if (f.Length == 4 && Int(f[0], out int x) && Int(f[1], out int z) && IsId(f[2]) && Int(f[3], out int until) && into.Count < MaxEntries)
                    into.Add(new HiddenHint { X = x, Z = z, Id = f[2], Until = until });
            }
        }

        public static string Format(List<HiddenHint> hints)
        {
            var parts = new List<string>(hints.Count);
            foreach (HiddenHint h in hints)
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", h.X, h.Z, h.Id, h.Until));
            return string.Join(";", parts);
        }

        /// <summary>Hides (<paramref name="until"/> after now) or shows a hint. The entries that are over leave with it.</summary>
        public static void Set(List<HiddenHint> hints, int x, int z, string id, int until, int nowKey)
        {
            hints.RemoveAll(h => h.Until <= nowKey || (h.X == x && h.Z == z && h.Id == id));
            if (until <= nowKey || !IsId(id))
                return;
            while (hints.Count >= MaxEntries)
                hints.RemoveAt(0);
            hints.Add(new HiddenHint { X = x, Z = z, Id = id, Until = until });
        }

        public static bool Hides(in HiddenHint h, int x, int z, int nowKey) => h.Until > nowKey && h.X == x && h.Z == z;

        /// <summary>The next month after <paramref name="nowKey"/> the ski season opens in (<paramref name="openMonth"/> 0..11, below 0 = the
        /// season runs all year or never: twelve months).</summary>
        public static int NextOpening(int nowKey, int openMonth)
        {
            if (openMonth < 0 || openMonth > 11)
                return nowKey + 12;
            int ahead = ((openMonth - nowKey) % 12 + 12) % 12;
            return nowKey + (ahead == 0 ? 12 : ahead);
        }

        private static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);
    }
}
