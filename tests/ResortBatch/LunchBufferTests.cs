// Tests for LunchBufferRule (SkiLunchRules.cs, 1.1 T351a, docs/research/1.1/T351-DESIGN.md section 5.1). Where-tags `lunchbuf/LB-n`.
//   LB-1  the table, on: lunching here -> keep (lunch); citizen gone -> remove; not inside -> remove (stale); a claimed skier inside -> its
//         lunch clock; a town visitor inside -> keep. A lunch skier whose citizen is gone is removed too.
//   LB-2  the table, off: a lunch skier is no lunch skier (the switch ended every lunch): its entry is not inside -> removed; a claimed
//         skier inside -> the 1.0.5 flat share; the clock is ignored.
//   LB-3  off with every entry inside and alive equals the 1.0.5 job (remove = claimed && !LunchKeep) on 20,000 hashed entries.
//   LB-4  the adds: a lunch skier not listed is added once per stay; listed, or added for this stay already (vanilla removed it) -> not
//         again; a new stay -> again; off -> never.
//   LB-5  the add-backs: a claimed skier inside that its rule keeps (on: the clock; off: the flat share), not listed, not lunching
//         anywhere, only while a seat is free; seats unknown -> never.
//   LB-6  a pass model of the job (classify, then adds with one ParkVisitorCounter bump each, then add-backs without one) over a stay:
//         one bump per lunch stay, none for an add-back, the entry gone the pass after the lunch ended, the buffer never over the seats
//         through add-backs.
//   LB-7  the switch back (review): on removes the claimed skiers off their clock; the first off pass lists the 1.0.5 share of those
//         still inside again (no bump), capped at the seats; a second off pass changes nothing; off all along adds nobody.
// Oracles are literal hand values.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class LunchBufferTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lb1On();
            Lb2Off();
            Lb3OffEquals105();
            Lb4Adds();
            Lb5AddBack();
            Lb6PassModel();
            Lb7SwitchBack();
            s_Check = null;
        }

        private static LunchBufferAct C(bool on, bool here, bool exists, bool inside, bool claimed, bool clock, bool flat) =>
            LunchBufferRule.Classify(on, here, exists, inside, claimed, clock, flat);

        private static void Lb1On()
        {
            const string W = "lunchbuf/LB-1";
            s_Check(C(true, true, true, false, true, false, false) == LunchBufferAct.KeepLunch, W, "lunching here (not inside: custody)");
            s_Check(C(true, true, true, true, false, false, false) == LunchBufferAct.KeepLunch, W, "lunching here, any flags");
            s_Check(C(true, true, false, false, true, true, true) == LunchBufferAct.RemoveStale, W, "lunching here, citizen gone");
            s_Check(C(true, false, false, true, false, false, false) == LunchBufferAct.RemoveStale, W, "citizen gone");
            s_Check(C(true, false, true, false, false, false, false) == LunchBufferAct.RemoveStale, W, "town visitor not inside");
            s_Check(C(true, false, true, false, true, true, true) == LunchBufferAct.RemoveStale, W, "claimed, not inside (an ended lunch)");
            s_Check(C(true, false, true, true, true, true, false) == LunchBufferAct.KeepSkier, W, "claimed inside, clock at lunch");
            s_Check(C(true, false, true, true, true, false, true) == LunchBufferAct.RemoveSkier, W, "claimed inside, clock not at lunch (flat ignored)");
            s_Check(C(true, false, true, true, false, false, false) == LunchBufferAct.KeepTown, W, "town visitor inside");
            s_Check(C(true, false, true, true, false, true, true) == LunchBufferAct.KeepTown, W, "town visitor inside, clock flags ignored");
            s_Check(LunchBufferRule.Removes(LunchBufferAct.RemoveSkier) && LunchBufferRule.Removes(LunchBufferAct.RemoveStale) &&
                    !LunchBufferRule.Removes(LunchBufferAct.KeepLunch) && !LunchBufferRule.Removes(LunchBufferAct.KeepSkier) &&
                    !LunchBufferRule.Removes(LunchBufferAct.KeepTown), W, "Removes");
        }

        private static void Lb2Off()
        {
            const string W = "lunchbuf/LB-2";
            s_Check(C(false, true, true, false, true, true, true) == LunchBufferAct.RemoveStale, W, "off: a lunch entry (not inside) goes");
            s_Check(C(false, false, true, true, true, true, false) == LunchBufferAct.RemoveSkier, W, "off: clock ignored, flat drops");
            s_Check(C(false, false, true, true, true, false, true) == LunchBufferAct.KeepSkier, W, "off: flat keeps");
            s_Check(C(false, false, true, true, false, false, false) == LunchBufferAct.KeepTown, W, "off: town visitor");
            s_Check(C(false, false, false, true, true, false, true) == LunchBufferAct.RemoveStale, W, "off: citizen gone");
        }

        private static void Lb3OffEquals105()
        {
            const string W = "lunchbuf/LB-3";
            int permille = SkiDayRules.LunchKeepPermille(0.28);
            int diff = 0, kept = 0, claimedN = 0;
            for (int i = 0; i < 20000; i++)
            {
                int index = 5000 + i * 13, version = 1 + i % 4;
                bool claimed = i % 3 != 0;
                bool flat = SkiDayRules.LunchKeep(index, version, permille);
                bool clock = (i & 1) == 0;   // any clock: off ignores it
                LunchBufferAct act = LunchBufferRule.Classify(false, false, true, true, claimed, clock, flat);
                bool removes105 = claimed && !flat;   // the 1.0.5 job: a claimed skier outside the share goes, the rest stays
                if (LunchBufferRule.Removes(act) != removes105)
                    diff++;
                if (claimed)
                {
                    claimedN++;
                    if (!LunchBufferRule.Removes(act))
                        kept++;
                }
            }
            s_Check(diff == 0, W, "off differs from 1.0.5 on " + diff + " entries");
            double share = kept / (double)claimedN;
            s_Check(share > 0.26 && share < 0.30, W, "kept share " + share.ToString("0.000"));
        }

        private static void Lb4Adds()
        {
            const string W = "lunchbuf/LB-4";
            s_Check(LunchBufferRule.AddLunch(true, false, 0u, 777u), W, "first add");
            s_Check(!LunchBufferRule.AddLunch(true, true, 0u, 777u), W, "listed already");
            s_Check(!LunchBufferRule.AddLunch(true, false, 777u, 777u), W, "added for this stay (vanilla removed it)");
            s_Check(LunchBufferRule.AddLunch(true, false, 777u, 900u), W, "a new stay");
            s_Check(!LunchBufferRule.AddLunch(false, false, 0u, 777u), W, "off");
        }

        private static void Lb5AddBack()
        {
            const string W = "lunchbuf/LB-5";
            s_Check(LunchBufferRule.AddBack(true, false, false, true, 9, 10), W, "one seat free");
            s_Check(!LunchBufferRule.AddBack(true, false, false, true, 10, 10), W, "full");
            s_Check(!LunchBufferRule.AddBack(true, false, false, true, 0, 0), W, "seats 0");
            s_Check(!LunchBufferRule.AddBack(true, false, false, true, 0, -1), W, "seats unknown");
            s_Check(!LunchBufferRule.AddBack(true, true, false, true, 0, 10), W, "listed");
            s_Check(!LunchBufferRule.AddBack(true, false, true, true, 0, 10), W, "lunching in custody");
            s_Check(!LunchBufferRule.AddBack(true, false, false, false, 0, 10), W, "its rule does not keep it");
            s_Check(!LunchBufferRule.AddBack(false, false, false, true, 0, 10), W, "not inside");
        }

        // A citizen of the model: whether it exists, whether it is inside this lodge, claimed, and its clock.
        private sealed class Cit
        {
            public int Id;
            public bool Exists = true, Inside, Claimed, Clock;
            public uint LunchStay;   // != 0 while at lunch here (custody)
        }

        private static void Lb6PassModel()
        {
            const string W = "lunchbuf/LB-6";
            const int seats = 6;
            var town = new Cit { Id = 1, Inside = true };
            var luncher = new Cit { Id = 2, Claimed = true };                       // custody: never inside
            var clockSkier = new Cit { Id = 3, Inside = true, Claimed = true };     // a road-lodge skier outside custody
            var all = new List<Cit> { town, luncher, clockSkier };
            for (int k = 0; k < 6; k++)
                all.Add(new Cit { Id = 10 + k, Inside = true, Claimed = true, Clock = true });   // more clock skiers than seats
            var buffer = new List<int> { town.Id, clockSkier.Id };
            var addedStay = new Dictionary<int, uint>();
            int bumps = 0;
            Cit Of(int id) { foreach (Cit c in all) if (c.Id == id) return c; return null; }

            void Pass()
            {
                for (int j = buffer.Count - 1; j >= 0; j--)
                {
                    Cit c = Of(buffer[j]);
                    LunchBufferAct act = LunchBufferRule.Classify(true, c.LunchStay != 0, c.Exists, c.Inside, c.Claimed, c.Clock, false);
                    if (LunchBufferRule.Removes(act))
                        buffer.RemoveAt(j);
                }
                foreach (Cit c in all)
                {
                    if (c.LunchStay == 0)
                        continue;
                    uint a = addedStay.TryGetValue(c.Id, out uint s) ? s : 0u;
                    if (!LunchBufferRule.AddLunch(true, buffer.Contains(c.Id), a, c.LunchStay))
                        continue;
                    buffer.Add(c.Id);
                    addedStay[c.Id] = c.LunchStay;
                    bumps++;
                }
                foreach (Cit c in all)
                {
                    if (LunchBufferRule.AddBack(c.Inside, buffer.Contains(c.Id), c.LunchStay != 0, c.Clock, buffer.Count, seats))
                        buffer.Add(c.Id);   // no bump
                }
                var gone = new List<int>();
                foreach (int id in addedStay.Keys)
                    if (Of(id).LunchStay == 0)
                        gone.Add(id);
                foreach (int id in gone)
                    addedStay.Remove(id);
            }

            Pass();
            s_Check(!buffer.Contains(clockSkier.Id) && buffer.Contains(town.Id), W, "the clock skier off its lunch goes, the town visitor stays");
            s_Check(buffer.Count == seats, W, "add-backs fill to the seats, no more: " + buffer.Count);
            s_Check(bumps == 0, W, "an add-back bumped the counter");
            luncher.LunchStay = 1000u;
            Pass();
            s_Check(buffer.Contains(luncher.Id) && bumps == 1, W, "the lunch skier added with one bump (" + bumps + ")");
            s_Check(buffer.Count == seats + 1, W, "a lunch skier is listed past the add-back cap (the decision checked the seats)");
            Pass();
            s_Check(bumps == 1, W, "a second pass bumped again");
            buffer.Remove(luncher.Id);   // vanilla removed it during the stay (R9 H)
            Pass();
            s_Check(!buffer.Contains(luncher.Id) && bumps == 1, W, "re-added within the same stay");
            luncher.LunchStay = 0;   // the lunch ended
            buffer.Add(luncher.Id);  // say it was still listed
            Pass();
            s_Check(!buffer.Contains(luncher.Id), W, "the ended lunch's entry stayed");
            s_Check(addedStay.Count == 0, W, "the stay key of an ended lunch stayed");
            luncher.LunchStay = 5000u;   // a new stay (another day)
            Pass();
            s_Check(buffer.Contains(luncher.Id) && bumps == 2, W, "a new stay: one more bump (" + bumps + ")");
            luncher.Exists = false;
            Pass();
            s_Check(!buffer.Contains(luncher.Id), W, "a gone citizen's lunch entry stayed");
        }

        private static void Lb7SwitchBack()
        {
            const string W = "lunchbuf/LB-7";
            int permille = SkiDayRules.LunchKeepPermille(0.28);
            // 200 claimed skiers inside, none on its clock lunch; 30 seats
            var ids = new List<int>();
            for (int i = 0; i < 200; i++)
                ids.Add(7000 + i * 11);
            bool Flat(int id) => SkiDayRules.LunchKeep(id, 1, permille);
            int Pass(List<int> buffer, bool on, int seats)
            {
                int adds = 0;
                for (int j = buffer.Count - 1; j >= 0; j--)
                    if (LunchBufferRule.Removes(LunchBufferRule.Classify(on, false, true, true, true, false, Flat(buffer[j]))))
                        buffer.RemoveAt(j);
                foreach (int id in ids)
                    if (LunchBufferRule.AddBack(true, buffer.Contains(id), false, on ? false : Flat(id), buffer.Count, seats))
                    {
                        buffer.Add(id);
                        adds++;
                    }
                return adds;
            }
            int share = 0;
            foreach (int id in ids)
                if (Flat(id))
                    share++;
            var b = new List<int>(ids);
            Pass(b, true, 1000);
            s_Check(b.Count == 0, W, "on: the skiers off their clock stay listed: " + b.Count);
            int back = Pass(b, false, 1000);
            s_Check(back == share && b.Count == share, W, "off: the share back " + b.Count + " of " + share);
            s_Check(Pass(b, false, 1000) == 0 && b.Count == share, W, "a second off pass changed the buffer");
            var capped = new List<int>();
            Pass(capped, false, 30);
            s_Check(capped.Count == System.Math.Min(30, share), W, "the add-back cap: " + capped.Count);
            var always = new List<int>(ids);
            Pass(always, false, 1000);
            int first = always.Count;
            s_Check(first == share, W, "off all along keeps the share: " + first);
            s_Check(Pass(always, false, 1000) == 0, W, "off all along added somebody");
        }
    }
}
