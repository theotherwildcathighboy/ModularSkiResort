// Pure numbering of the lifts of one ski area ("Lift 4"): a lift keeps its saved number (SkiLiftNumber on both stations) while it exists, also
// when a station is built again. A lift without one takes the lowest free number of its area. Lifts seen together (an old save's first load)
// take numbers in the hub's old rank order: highest top station first, lifts without a top last, then entity order.
// Pure file: System.Collections.Generic only (+ EntityRef, SkiMath). Linked into tests/ResortBatch.
// Engine notes (relink, clash, shared and lone stations, no sign): EngineNotes/LiftNumberSystem.md

using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class LiftNumberRule
    {
        /// <summary>A station's saved SkiLiftNumber.</summary>
        public struct Hold
        {
            public bool Has;
            public EntityRef Sign, Partner;
            public int Number;
            public bool Complete;
        }

        /// <summary>One lift: a census row, or a lone base and a lone top that the hub shows as one row.</summary>
        public struct Entry
        {
            public EntityRef Id;            // the order of lifts numbered together (after the top height)
            public EntityRef Sign;          // its area. Null = not linked
            public EntityRef Base, Top;     // live stations only, else Null
            public bool BaseShared, TopShared;   // another lift uses that station too
            public bool Complete;
            public float TopTipY;           // NaN without a top station
            public Hold BaseHold, TopHold;
        }

        /// <summary>A SkiLiftNumber to write on a station (add or replace).</summary>
        public struct Write
        {
            public EntityRef Station, Sign, Partner;
            public int Number;
            public bool Complete;
        }

        private struct Claim
        {
            public int Entry, Number, Score;
        }

        private const int ScoreSameSign = 8, ScorePartner = 4, ScoreComplete = 2;

        /// <summary>Numbers every lift per sign. <paramref name="numbers"/>, aligned with <paramref name="entries"/>: the number of each lift
        /// (1 and up, unique per sign; the lifts on no sign are a group of their own). <paramref name="writes"/>: the stations whose
        /// SkiLiftNumber must be added or replaced. Both lists are cleared first.</summary>
        public static void Assign(IReadOnlyList<Entry> entries, List<Write> writes, List<int> numbers)
        {
            writes.Clear();
            numbers.Clear();
            var claims = new List<Claim>(entries.Count * 2);
            var order = new List<int>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                numbers.Add(0);
                order.Add(i);
                Entry e = entries[i];
                AddClaim(claims, i, e.Sign, e.BaseHold, e.Base, e.Top);
                AddClaim(claims, i, e.Sign, e.TopHold, e.Top, e.Base);
            }
            order.Sort((a, b) => Compare(entries[a], entries[b]));
            claims.Sort((a, b) =>
            {
                int c = b.Score.CompareTo(a.Score);
                if (c == 0)
                    c = a.Number.CompareTo(b.Number);
                if (c == 0 && a.Entry != b.Entry)
                    c = Compare(entries[a.Entry], entries[b.Entry]);
                return c != 0 ? c : a.Entry.CompareTo(b.Entry);
            });

            var taken = new HashSet<(EntityRef, int)>();
            for (int k = 0; k < claims.Count; k++)
            {
                Claim c = claims[k];
                if (numbers[c.Entry] == 0 && taken.Add((entries[c.Entry].Sign, c.Number)))
                    numbers[c.Entry] = c.Number;
            }
            // New lifts: the lowest free number, first those a station can hold
            for (int pass = 0; pass < 2; pass++)
            {
                for (int p = 0; p < order.Count; p++)
                {
                    int i = order[p];
                    if (numbers[i] != 0 || Holdable(entries[i]) != (pass == 0))
                        continue;
                    int n = 1;
                    while (!taken.Add((entries[i].Sign, n)))
                        n++;
                    numbers[i] = n;
                }
            }
            for (int i = 0; i < entries.Count; i++)
                AddWrites(entries[i], numbers[i], writes);
        }

        private static bool Holdable(Entry e)
        {
            return (!e.Base.IsNull && !e.BaseShared) || (!e.Top.IsNull && !e.TopShared);
        }

        private static void AddClaim(List<Claim> claims, int entry, EntityRef sign, Hold h, EntityRef station, EntityRef other)
        {
            if (station.IsNull || !h.Has || h.Number < 1)
                return;
            bool partner = !other.IsNull && h.Partner == other;
            claims.Add(new Claim
            {
                Entry = entry, Number = h.Number,
                Score = (h.Sign == sign ? ScoreSameSign : 0) + (partner ? ScorePartner : 0) + (h.Complete ? ScoreComplete : 0),
            });
        }

        private static void AddWrites(Entry e, int number, List<Write> writes)
        {
            if (e.Sign.IsNull)
            {
                // On no sign: only a lift that was never on one is saved, and its number is not replaced
                bool any = e.BaseHold.Has || e.TopHold.Has;
                bool kept = (e.BaseHold.Has && e.BaseHold.Number == number) || (e.TopHold.Has && e.TopHold.Number == number);
                if ((e.BaseHold.Has && !e.BaseHold.Sign.IsNull) || (e.TopHold.Has && !e.TopHold.Sign.IsNull) || (any && !kept))
                    return;
            }
            AddWrite(e, e.Base, e.Top, e.BaseShared, e.BaseHold, number, writes);
            AddWrite(e, e.Top, e.Base, e.TopShared, e.TopHold, number, writes);
        }

        private static void AddWrite(Entry e, EntityRef station, EntityRef other, bool shared, Hold h, int number, List<Write> writes)
        {
            if (station.IsNull || (shared && (!h.Has || other.IsNull || h.Partner != other)))
                return;
            bool same = h.Has && h.Number == number;
            bool left = h.Has && h.Complete && !e.Complete;   // a complete lift's number under an unfinished one: only its area may follow
            if (left && !same)
                return;
            // A bulldozed partner stays named until a complete lift brings a new one
            EntityRef partner = left || (other.IsNull && same) ? h.Partner : other;
            bool complete = e.Complete || (same && h.Complete);
            if (same && h.Sign == e.Sign && h.Partner == partner && h.Complete == complete)
                return;
            writes.Add(new Write { Station = station, Sign = e.Sign, Partner = partner, Number = number, Complete = complete });
        }

        /// <summary>SkiResortAggregate.LiftOrdinals' order inside one area.</summary>
        private static int Compare(Entry a, Entry b)
        {
            bool ha = SkiMath.IsFinite(a.TopTipY), hb = SkiMath.IsFinite(b.TopTipY);
            if (ha != hb)
                return ha ? -1 : 1;
            if (ha && a.TopTipY != b.TopTipY)
                return a.TopTipY > b.TopTipY ? -1 : 1;
            return a.Id.CompareTo(b.Id);
        }
    }
}
