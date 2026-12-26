// The hints of the hub's Overview that the player hid, as the text one hidden mod setting holds (no save data).
// An entry is "x,z,id,until;": the Welcome Sign's place in whole meters (an entity id changes at every load), the hint's id of the UI
// (letters and digits, WorthALook.tsx) and the month key the ski area opens its next ski season in. From that month on it shows again. A hint
// that counts trails or buildings has a fifth number, the count at the click: the hub shows it again when there are more. An older build leaves
// such an entry out, so it shows the hint.
// Avalanche danger and debris are put aside for one day only: `until` is then minus the day key. A positive one is from a build that hid them for
// the season and hides nothing.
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
        /// <summary>The trails or buildings at the click, below 0 = the hint counts nothing.</summary>
        public int Count;
    }

    internal static class HiddenHintRules
    {
        /// <summary>The oldest entries leave the setting first.</summary>
        public const int MaxEntries = 64;
        public const int MaxIdLength = 16;

        /// <summary>The hub's ids of trails closed for avalanche danger and of trails under debris: "p" and the HubProblemCode (overviewRules.ts hintId).</summary>
        public const string DangerId = "p33", DebrisId = "p34";

        /// <summary>This hint comes back the next day.</summary>
        public static bool ForToday(string id) => id == DangerId || id == DebrisId;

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
                int count = -1;
                if ((f.Length == 4 || (f.Length == 5 && Int(f[4], out count))) && Int(f[0], out int x) && Int(f[1], out int z) && IsId(f[2]) &&
                    Int(f[3], out int until) && into.Count < MaxEntries)
                    into.Add(new HiddenHint { X = x, Z = z, Id = f[2], Until = until, Count = count });
            }
        }

        public static string Format(List<HiddenHint> hints)
        {
            var parts = new List<string>(hints.Count);
            foreach (HiddenHint h in hints)
                parts.Add(string.Format(CultureInfo.InvariantCulture, h.Count < 0 ? "{0},{1},{2},{3}" : "{0},{1},{2},{3},{4}", h.X, h.Z, h.Id, h.Until, h.Count));
            return string.Join(";", parts);
        }

        /// <summary>Shows a hint, or hides it when <paramref name="until"/> lies ahead. The entries that are over leave with it.</summary>
        public static void Set(List<HiddenHint> hints, in HiddenHint hint, int nowKey, int today)
        {
            HiddenHint n = hint;
            hints.RemoveAll(h => !Holds(h, nowKey, today) || (h.X == n.X && h.Z == n.Z && h.Id == n.Id));
            if (!IsId(n.Id) || !Holds(n, nowKey, today))
                return;
            while (hints.Count >= MaxEntries)
                hints.RemoveAt(0);
            hints.Add(n);
        }

        /// <summary>The entry still hides its hint in the month <paramref name="nowKey"/>, on the day <paramref name="today"/>.</summary>
        public static bool Holds(in HiddenHint h, int nowKey, int today) => ForToday(h.Id) ? h.Until == -today : h.Until > nowKey;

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
