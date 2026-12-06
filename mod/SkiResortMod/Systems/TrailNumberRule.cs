// Pure numbering of the pistes of one ski area (T355-DESIGN section 4): a trail keeps its saved number (SkiTrailNumber) while it exists and
// stays in that area. A piste without one, or one that joined another area, takes the lowest free number of its area. Pistes seen together
// (a converted 1.0 resort, an old save on its first load) take numbers in top-height order, highest top first, then the older trail
// (m_Created), then entity order. A clash (two trails holding one number in one area, after a merge of areas) keeps the number on the older
// trail (m_Created, then entity order); the other takes the lowest free number. Split: the new piece has no number and takes the lowest free
// one. Join: the upper trail survives with its number, the lower one is deleted and its number is free again. Cat tracks and bowls take none
// (Piste false). Unlinked pistes (no sign) get none and keep a held one untouched.
// Pure file: System and System.Collections.Generic only (+ EntityRef). Linked into tests/TrailBatch.

using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class TrailNumberRule
    {
        /// <summary>One live trail of the last pass.</summary>
        public struct Entry
        {
            public EntityRef Trail;
            public EntityRef Sign;       // its published link (SkiRunBinding.m_Gate). Null = not linked (no number given, a held one is kept)
            public bool Piste;           // a groomed or natural trail: the only kinds that carry a number
            public bool Has;             // holds a SkiTrailNumber
            public EntityRef HeldSign;   // the sign that number was given for
            public int Number;           // the held number (1 and up)
            public int Created;          // SkiTrail.m_Created (the day key)
            public float TopM;           // the top height, the order of trails numbered together
        }

        /// <summary>A SkiTrailNumber to write (add or replace).</summary>
        public struct Write
        {
            public EntityRef Trail;
            public EntityRef Sign;
            public int Number;
        }

        /// <summary>Numbers every linked piste per sign. <paramref name="writes"/>: the trails whose SkiTrailNumber must be added or replaced.
        /// <paramref name="shown"/>, aligned with <paramref name="entries"/>: the number of each trail, 0 for a trail that carries none.
        /// Both lists are cleared first.</summary>
        public static void Assign(IReadOnlyList<Entry> entries, List<Write> writes, List<int> shown)
        {
            writes.Clear();
            shown.Clear();
            var order = new List<int>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                shown.Add(0);
                if (entries[i].Piste && !entries[i].Sign.IsNull)
                    order.Add(i);
            }
            order.Sort((a, b) =>
            {
                int c = entries[a].Sign.CompareTo(entries[b].Sign);
                return c != 0 ? c : Older(entries[a], entries[b]);
            });

            var taken = new HashSet<int>();
            var pending = new List<int>(8);
            int start = 0;
            while (start < order.Count)
            {
                EntityRef sign = entries[order[start]].Sign;
                int end = start;
                while (end < order.Count && entries[order[end]].Sign == sign)
                    end++;
                taken.Clear();
                pending.Clear();
                // Held numbers first, the older trail first: it keeps a clashing number.
                for (int k = start; k < end; k++)
                {
                    Entry e = entries[order[k]];
                    if (e.Has && e.Number >= 1 && e.HeldSign == e.Sign && taken.Add(e.Number))
                        shown[order[k]] = e.Number;
                    else
                        pending.Add(order[k]);
                }
                // The rest: highest top first (a conversion's start), then the older one.
                pending.Sort((a, b) =>
                {
                    int c = entries[b].TopM.CompareTo(entries[a].TopM);
                    return c != 0 ? c : Older(entries[a], entries[b]);
                });
                int next = 1;
                for (int p = 0; p < pending.Count; p++)
                {
                    while (taken.Contains(next))
                        next++;
                    taken.Add(next);
                    int i = pending[p];
                    shown[i] = next;
                    writes.Add(new Write { Trail = entries[i].Trail, Sign = entries[i].Sign, Number = next });
                }
                start = end;
            }
        }

        private static int Older(Entry a, Entry b)
        {
            int c = a.Created.CompareTo(b.Created);
            return c != 0 ? c : a.Trail.CompareTo(b.Trail);
        }

        /// <summary>Does a trail's name hold its saved number (the fallback "Trail N" with N = the number)? Only a numbered trail whose name is
        /// the generated ordinal fallback (no pool name, no player name) with Options "Trail numbers" on. Such a trail shows no prefix.
        /// A pool name ("Falcon Plunge") and a player's name take the prefix.</summary>
        public static bool NameHoldsNumber(bool isTrail, bool nameIsOrdinal, bool customName, int number, bool numbersOn)
        {
            return isTrail && nameIsOrdinal && !customName && number >= 1 && numbersOn;
        }

        /// <summary>The label of a numbered trail: "12 Falcon Plunge". A number under 1 gives the name alone.</summary>
        public static string Label(int number, string name)
        {
            if (number < 1)
                return name ?? "";
            return string.IsNullOrEmpty(name) ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : number.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + name;
        }
    }
}
