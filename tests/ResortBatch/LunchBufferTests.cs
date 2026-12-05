// Tests for LunchBufferRule (SkiLunchRules.cs, 1.1 T351a, docs/research/1.1/T351-DESIGN.md section 5.1). Where-tags `lunchbuf/LB-n`.
//   LB-1  the table, on: lunching here -> keep (lunch); the mod's own entry -> removed (ended); a foreign entry goes only by vanilla's
//         rule (citizen gone, or inside another building); a claimed skier inside -> its lunch clock; a town visitor inside -> keep.
//   LB-2  the table, off: a lunch skier is no lunch skier (the switch ended every lunch): its own entry is removed (ended); a claimed
//         skier inside -> the 1.0.5 flat share; the clock is ignored; a foreign entry is never removed as stale.
//   LB-3  off with every entry foreign equals the 1.0.5 job (remove = claimed && !LunchKeep) on 20,000 hashed entries, with any
//         CurrentBuilding state (inside, elsewhere, none, citizen gone).
//   LB-4  the adds: a lunch skier not listed is added once per stay; listed, or added for this stay already (vanilla removed it) -> not
//         again; a new stay -> again; off -> never.
//   LB-5  the add-backs: a claimed skier inside that its rule keeps (on: the clock; restore: the flat share), not listed, not lunching
//         anywhere, only while a seat is free; seats unknown -> never. AddsBack: on, or the first off pass after an on pass.
//   LB-6  a pass model of the job (classify with the own-entry key, then adds with one ParkVisitorCounter bump each, then add-backs
//         without one) over a stay: one bump per lunch stay, none for an add-back, the entry gone the pass after the lunch ended (as
//         Ended, never as Stale), the buffer never over the seats through add-backs.
//   LB-7  the switch back (review, critique M2): on removes the claimed skiers off their clock; the first off pass (restore) lists the
//         1.0.5 share of those still inside again (no bump), capped at the seats; a second off pass changes nothing; off all along adds
//         nobody (1.0.5 never adds).
//   LB-8  critique M2/M3: town visitors and foreign entries. Off: a foreign entry not inside, with no building or gone, is kept (1.0.5).
//         On: removed only when its citizen is gone or inside another building; no CurrentBuilding (vanilla's load cleanup keeps that) is
//         kept. The mod's own entry is removed as Ended in both modes; the counters split (Ended vs Stale).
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
            Lb8Foreign();
            s_Check = null;
        }

        // on, lunching here, ours, citizen exists, has a CurrentBuilding, inside (that building is this lodge), claimed, clock, flat
        private static LunchBufferAct C(bool on, bool here, bool ours, bool exists, bool hasCb, bool inside, bool claimed, bool clock, bool flat) =>
            LunchBufferRule.Classify(on, here, ours, exists, hasCb, inside, claimed, clock, flat);

        private static void Lb1On()
        {
            const string W = "lunchbuf/LB-1";
            s_Check(C(true, true, false, true, false, false, true, false, false) == LunchBufferAct.KeepLunch, W, "lunching here (no building: custody)");
            s_Check(C(true, true, false, true, true, true, false, false, false) == LunchBufferAct.KeepLunch, W, "lunching here, any flags");
            s_Check(C(true, true, false, false, false, false, true, true, true) == LunchBufferAct.RemoveStale, W, "lunching here, citizen gone");
            s_Check(C(true, false, true, true, false, false, true, true, true) == LunchBufferAct.RemoveEnded, W, "own entry, lunch over");
            s_Check(C(true, false, true, false, false, false, true, true, true) == LunchBufferAct.RemoveEnded, W, "own entry, citizen gone: ended");
            s_Check(C(true, false, false, false, true, true, false, false, false) == LunchBufferAct.RemoveStale, W, "foreign, citizen gone");
            s_Check(C(true, false, false, true, true, false, false, false, false) == LunchBufferAct.RemoveStale, W, "town visitor in another building");
            s_Check(C(true, false, false, true, false, false, false, false, false) == LunchBufferAct.KeepTown, W, "town visitor, no building: kept (M2)");
            s_Check(C(true, false, false, true, true, true, true, true, false) == LunchBufferAct.KeepSkier, W, "claimed inside, clock at lunch");
            s_Check(C(true, false, false, true, true, true, true, false, true) == LunchBufferAct.RemoveSkier, W, "claimed inside, clock not at lunch (flat ignored)");
            s_Check(C(true, false, false, true, true, true, false, false, false) == LunchBufferAct.KeepTown, W, "town visitor inside");
            s_Check(C(true, false, false, true, true, true, false, true, true) == LunchBufferAct.KeepTown, W, "town visitor inside, clock flags ignored");
            s_Check(LunchBufferRule.Removes(LunchBufferAct.RemoveSkier) && LunchBufferRule.Removes(LunchBufferAct.RemoveStale) &&
                    LunchBufferRule.Removes(LunchBufferAct.RemoveEnded) &&
                    !LunchBufferRule.Removes(LunchBufferAct.KeepLunch) && !LunchBufferRule.Removes(LunchBufferAct.KeepSkier) &&
                    !LunchBufferRule.Removes(LunchBufferAct.KeepTown), W, "Removes");
        }

        private static void Lb2Off()
        {
            const string W = "lunchbuf/LB-2";
            s_Check(C(false, false, true, true, false, false, true, true, true) == LunchBufferAct.RemoveEnded, W, "off: an own lunch entry goes (ended)");
            s_Check(C(false, true, false, true, false, false, true, true, true) == LunchBufferAct.KeepSkier, W, "off: lunching flag ignored, flat keeps");
            s_Check(C(false, false, false, true, true, true, true, true, false) == LunchBufferAct.RemoveSkier, W, "off: clock ignored, flat drops");
            s_Check(C(false, false, false, true, true, true, true, false, true) == LunchBufferAct.KeepSkier, W, "off: flat keeps");
            s_Check(C(false, false, false, true, true, true, false, false, false) == LunchBufferAct.KeepTown, W, "off: town visitor");
            s_Check(C(false, false, false, false, false, false, false, false, false) == LunchBufferAct.KeepTown, W, "off: town citizen gone: 1.0.5 keeps");
            s_Check(C(false, false, false, false, false, false, true, false, true) == LunchBufferAct.KeepSkier, W, "off: claimed gone, flat keeps (1.0.5)");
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
                bool exists = i % 7 != 0, hasCb = i % 5 != 0, inside = hasCb && i % 11 != 0;   // every foreign state
                LunchBufferAct act = LunchBufferRule.Classify(false, false, false, exists, hasCb, inside, claimed, clock, flat);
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
            s_Check(LunchBufferRule.AddsBack(true, false) && LunchBufferRule.AddsBack(true, true), W, "AddsBack: on");
            s_Check(LunchBufferRule.AddsBack(false, true), W, "AddsBack: the first off pass after on (restore)");
            s_Check(!LunchBufferRule.AddsBack(false, false), W, "AddsBack: off all along never");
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
            var luncher = new Cit { Id = 2, Claimed = true };                       // custody: never inside, no building
            var clockSkier = new Cit { Id = 3, Inside = true, Claimed = true };     // a road-lodge skier outside custody
            var all = new List<Cit> { town, luncher, clockSkier };
            for (int k = 0; k < 6; k++)
                all.Add(new Cit { Id = 10 + k, Inside = true, Claimed = true, Clock = true });   // more clock skiers than seats
            var buffer = new List<int> { town.Id, clockSkier.Id };
            var addedStay = new Dictionary<int, uint>();   // the job's own-entry key: kept until the entry is gone
            int bumps = 0, ended = 0, stale = 0;
            Cit Of(int id) { foreach (Cit c in all) if (c.Id == id) return c; return null; }

            void Pass()
            {
                for (int j = buffer.Count - 1; j >= 0; j--)
                {
                    Cit c = Of(buffer[j]);
                    bool here = c.LunchStay != 0;
                    bool ours = !here && addedStay.ContainsKey(c.Id);
                    LunchBufferAct act = LunchBufferRule.Classify(true, here, ours, c.Exists, c.Inside, c.Inside, c.Claimed, c.Clock, false);
                    if (act == LunchBufferAct.RemoveEnded)
                    {
                        ended++;
                        addedStay.Remove(c.Id);
                    }
                    else if (act == LunchBufferAct.RemoveStale)
                        stale++;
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
                // the job's prune: a key whose lunch is over goes after its lodge was swept (its entry, if any, removed above)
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
            luncher.LunchStay = 5000u;   // a new stay (another day)
            Pass();
            s_Check(buffer.Contains(luncher.Id) && bumps == 2, W, "a new stay: one more bump (" + bumps + ")");
            luncher.LunchStay = 0;   // the lunch ended, its entry still listed
            Pass();
            s_Check(!buffer.Contains(luncher.Id), W, "the ended lunch's entry stayed");
            s_Check(ended == 1 && stale == 0, W, "the ended lunch counted as Ended, not Stale: ended " + ended + ", stale " + stale);
            s_Check(addedStay.Count == 0, W, "the stay key of an ended lunch stayed");
            luncher.LunchStay = 7000u;
            Pass();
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
            bool lastOn = false;
            int Pass(List<int> buffer, bool on, int seats)
            {
                int adds = 0;
                bool addsBack = LunchBufferRule.AddsBack(on, lastOn);
                lastOn = on;
                for (int j = buffer.Count - 1; j >= 0; j--)
                    if (LunchBufferRule.Removes(LunchBufferRule.Classify(on, false, false, true, true, true, true, false, Flat(buffer[j]))))
                        buffer.RemoveAt(j);
                if (!addsBack)
                    return 0;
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
            s_Check(back == share && b.Count == share, W, "off (restore): the share back " + b.Count + " of " + share);
            s_Check(Pass(b, false, 1000) == 0 && b.Count == share, W, "a second off pass changed the buffer");
            lastOn = true;
            var capped = new List<int>();
            Pass(capped, false, 30);
            s_Check(capped.Count == System.Math.Min(30, share), W, "the add-back cap: " + capped.Count);
            lastOn = false;
            var always = new List<int>(ids);
            Pass(always, false, 1000);
            int first = always.Count;
            s_Check(first == share, W, "off all along keeps the share: " + first);
            s_Check(Pass(always, false, 1000) == 0, W, "off all along added somebody");
            var empty = new List<int>();
            s_Check(Pass(empty, false, 1000) == 0 && empty.Count == 0, W, "off all along listed a skier vanilla did not (1.0.5 never adds)");
        }

        private static void Lb8Foreign()
        {
            const string W = "lunchbuf/LB-8";
            // a town visitor (not claimed) that is not inside this lodge, in every CurrentBuilding state
            s_Check(C(false, false, false, true, false, false, false, false, false) == LunchBufferAct.KeepTown, W, "off: no building, kept");
            s_Check(C(false, false, false, true, true, false, false, false, false) == LunchBufferAct.KeepTown, W, "off: another building, kept (1.0.5)");
            s_Check(C(false, false, false, false, false, false, false, false, false) == LunchBufferAct.KeepTown, W, "off: citizen gone, kept (1.0.5)");
            s_Check(C(true, false, false, true, false, false, false, false, false) == LunchBufferAct.KeepTown, W, "on: no building, kept (vanilla keeps it)");
            s_Check(C(true, false, false, true, true, false, false, false, false) == LunchBufferAct.RemoveStale, W, "on: another building, stale");
            s_Check(C(true, false, false, false, false, false, false, false, false) == LunchBufferAct.RemoveStale, W, "on: citizen gone, stale");
            // a claimed skier not inside and not ours (a road-lodge skier between buildings): its clock, not a stale removal
            s_Check(C(true, false, false, true, false, false, true, true, false) == LunchBufferAct.KeepSkier, W, "on: claimed, no building, clock keeps");
            // the mod's own entry: removed as Ended in both modes, whatever its building
            for (int m = 0; m < 16; m++)
            {
                bool on = (m & 1) != 0, hasCb = (m & 2) != 0, inside = hasCb && (m & 4) != 0, claimed = (m & 8) != 0;
                s_Check(C(on, false, true, true, hasCb, inside, claimed, true, true) == LunchBufferAct.RemoveEnded, W,
                        "own entry not Ended: on " + on + ", hasCb " + hasCb + ", inside " + inside + ", claimed " + claimed);
            }
        }
    }
}
