// T355a (TN-1..TN-7): the trail numbers of one ski area (TrailNumberRule.cs, T355-DESIGN section 4). A tiny world of trails stands in for
// the entities: each Pass builds the rule's entries from the world, applies the writes (add or replace the held number) and reads the shown
// numbers, as TrailNumberSystem does.
//   TN-1 lowest free per area; a deleted trail's number is the next one given
//   TN-2 kept through passes and edits; cat tracks and bowls take none; an unlinked piste keeps a held number untouched
//   TN-3 split: the new piece takes the lowest free number
//   TN-4 join: the upper trail keeps its number, the lower one's number is free again
//   TN-5 a trail moved to another area takes the lowest free number there, and its old number is free in the first area
//   TN-6 a clash after a merge of areas: the older trail keeps the number, the other takes the lowest free one
//   TN-7 trails seen together (a conversion, an old save's first load) are numbered highest top first; the label format
//   TN-10 r16 (test slot 10): numbers at load, paused included: the first pass of a load (every trail with its saved number) shows every
//         number and writes nothing; TrailNumberSystem runs at PostTool after TrailSystem (PostTool runs paused), not in GameSimulation

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private sealed class NumTrail
        {
            public int Id;
            public int Sign;          // 0 = unlinked
            public bool Piste = true;
            public int Created;
            public float TopM;
            public bool Has;
            public int HeldSign, Number;
        }

        private static EntityRef NRef(int id) => id == 0 ? EntityRef.Null : new EntityRef(id, 1);

        /// <summary>One system pass over the world: numbers by the rule, writes applied. Returns the shown numbers by trail id.</summary>
        private static Dictionary<int, int> NumPass(List<NumTrail> world)
        {
            var entries = new List<TrailNumberRule.Entry>();
            foreach (NumTrail t in world)
                entries.Add(new TrailNumberRule.Entry
                {
                    Trail = NRef(t.Id), Sign = NRef(t.Sign), Piste = t.Piste, Has = t.Has, HeldSign = NRef(t.HeldSign), Number = t.Number,
                    Created = t.Created, TopM = t.TopM,
                });
            var writes = new List<TrailNumberRule.Write>();
            var shown = new List<int>();
            TrailNumberRule.Assign(entries, writes, shown);
            foreach (TrailNumberRule.Write w in writes)
            {
                NumTrail t = world.Find(x => x.Id == w.Trail.Index);
                t.Has = true;
                t.HeldSign = w.Sign.Index;
                t.Number = w.Number;
            }
            var result = new Dictionary<int, int>();
            for (int i = 0; i < world.Count; i++)
                result[world[i].Id] = shown[i];
            return result;
        }

        private static NumTrail NumAdd(List<NumTrail> world, int id, int sign, int created = 0, float top = 0f)
        {
            var t = new NumTrail { Id = id, Sign = sign, Created = created, TopM = top };
            world.Add(t);
            return t;
        }

        private static void TrailNumberTests()
        {
            // TN-1: one trail at a time, as in play
            var w = new List<NumTrail>();
            Dictionary<int, int> n = null;
            for (int id = 1; id <= 3; id++)
            {
                NumAdd(w, id, 100, id);
                n = NumPass(w);
            }
            NumAdd(w, 11, 200, 4);
            NumAdd(w, 12, 200, 5);
            n = NumPass(w);
            Check(n[1] == 1 && n[2] == 2 && n[3] == 3 && n[11] == 1 && n[12] == 2, "TN-1", "numbers per area: area 100 1..3, area 200 1..2");
            w.RemoveAll(x => x.Id == 2);
            NumAdd(w, 4, 100, 6);
            n = NumPass(w);
            Check(n[4] == 2 && n[1] == 1 && n[3] == 3, "TN-1", "a new trail takes the freed number 2, not 4 (got " + n[4] + ")");
            NumAdd(w, 5, 100, 7);
            n = NumPass(w);
            Check(n[5] == 4, "TN-1", "the next one takes 4 (got " + n[5] + ")");

            // TN-2: kept through passes; no number for a cat track or a bowl; an unlinked piste keeps what it holds
            Dictionary<int, int> before = new Dictionary<int, int>(n);
            for (int i = 0; i < 3; i++)
                n = NumPass(w);
            bool same = true;
            foreach (KeyValuePair<int, int> kv in before)
                same &= n[kv.Key] == kv.Value;
            Check(same, "TN-2", "a repeated pass changed a number");
            NumTrail cat = NumAdd(w, 20, 100, 8);
            cat.Piste = false;
            NumTrail orphan = NumAdd(w, 21, 0, 9);
            n = NumPass(w);
            Check(n[20] == 0 && !cat.Has && n[21] == 0 && !orphan.Has, "TN-2", "a cat track, a bowl or an unlinked piste was given a number");
            NumTrail held = w.Find(x => x.Id == 3);
            int keptSign = held.Sign;
            held.Sign = 0;   // its sign is gone
            n = NumPass(w);
            Check(n[3] == 0 && held.Has && held.Number == 3 && held.HeldSign == keptSign, "TN-2", "an unlinked piste lost its held number");
            held.Sign = keptSign;
            n = NumPass(w);
            Check(n[3] == 3, "TN-2", "a relinked piste in the same area did not keep its number (got " + n[3] + ")");

            // TN-3: split: the new piece (no number yet) takes the lowest free one. Free 6 first? 1,2,3,4 are held; the piece takes 5
            NumAdd(w, 30, 100, 10);
            n = NumPass(w);
            Check(n[30] == 5 && n[1] == 1, "TN-3", "the split piece took " + n[30] + ", want 5; the upper kept 1");
            w.RemoveAll(x => x.Id == 4);   // 2 was already taken again by 4; free it now
            NumAdd(w, 31, 100, 11);
            n = NumPass(w);
            Check(n[31] == 2, "TN-3", "a later piece did not take the freed 2 (got " + n[31] + ")");

            // TN-4: join: the upper keeps its number, the lower is deleted and its number is free again
            int upper = n[1], lower = n[3];
            w.RemoveAll(x => x.Id == 3);
            n = NumPass(w);
            Check(n[1] == upper && !n.ContainsKey(3), "TN-4", "the upper trail's number changed at the join");
            NumAdd(w, 32, 100, 12);
            n = NumPass(w);
            Check(n[32] == lower, "TN-4", "the joined-away number " + lower + " was not reused (got " + n[32] + ")");

            // TN-5: area change
            var m = new List<NumTrail>();
            NumAdd(m, 1, 100, 1); NumAdd(m, 2, 100, 2); NumAdd(m, 3, 100, 3);
            NumAdd(m, 11, 200, 4); NumAdd(m, 12, 200, 5);
            n = NumPass(m);
            m.Find(x => x.Id == 2).Sign = 200;   // relinked to the other area
            n = NumPass(m);
            Check(n[2] == 3 && n[11] == 1 && n[12] == 2, "TN-5", "the moved trail should take 3 in area 200 (got " + n[2] + ")");
            NumAdd(m, 4, 100, 6);
            n = NumPass(m);
            Check(n[4] == 2, "TN-5", "its old number 2 should be free in area 100 (got " + n[4] + ")");

            // TN-6: a clash after a merge of areas keeps the older trail's number
            var c = new List<NumTrail>();
            NumTrail old = NumAdd(c, 9, 100, 5);
            NumTrail young = NumAdd(c, 3, 200, 9);   // the lower entity is the younger trail: the age decides, not the entity
            NumPass(c);
            Check(old.Number == 1 && young.Number == 1, "TN-6", "setup: each area gave its trail 1");
            young.Sign = 100;   // area 200 merged into 100
            n = NumPass(c);
            Check(n[9] == 1 && n[3] == 2, "TN-6", "the older trail should keep 1 and the younger take 2 (got " + n[9] + " / " + n[3] + ")");
            NumAdd(c, 40, 100, 5);   // same day: entity order breaks the tie
            n = NumPass(c);
            Check(n[40] == 3, "TN-6", "a third trail takes 3 (got " + n[40] + ")");

            // TN-7: trails seen together are numbered highest top first
            var t7 = new List<NumTrail>();
            NumAdd(t7, 1, 100, 1, 1200f); NumAdd(t7, 2, 100, 1, 1800f); NumAdd(t7, 3, 100, 1, 1500f); NumAdd(t7, 4, 100, 1, 900f);
            n = NumPass(t7);
            Check(n[2] == 1 && n[3] == 2 && n[1] == 3 && n[4] == 4, "TN-7", "highest top first: 1800 -> 1, 1500 -> 2, 1200 -> 3, 900 -> 4");
            // TN-8 (lead fix 1): a fallback "Trail N" name holds the saved number (no prefix); a pool name or a custom name takes the prefix
            Check(TrailNumberRule.NameHoldsNumber(true, true, false, 2, true) && !TrailNumberRule.NameHoldsNumber(true, false, false, 2, true) &&
                  !TrailNumberRule.NameHoldsNumber(true, true, true, 2, true) && !TrailNumberRule.NameHoldsNumber(true, true, false, 0, true) &&
                  !TrailNumberRule.NameHoldsNumber(true, true, false, 2, false) && !TrailNumberRule.NameHoldsNumber(false, true, false, 2, true),
                  "TN-8", "NameHoldsNumber: only a numbered, generated fallback name with the switch on");

            // TN-9 (lead fix 3): the EU blade text "12 Name" counts its digits in the width plan and never overflows the field it is printed in
            string longest = "Maximiliana Oberhollenzer Bowl";   // the longest harness name (30 chars)
            Func<int, string, int> width = (num, name) => JunctionSignRules.BladeWidth(true, new List<BladeRow> { new BladeRow { Name = name, Number = num } });
            Check(width(0, "Birch Glade") == 16 && width(0, "Meadow Quad") == 16, "TN-9", "short names keep the 1.6 field");
            Check(width(0, "Steep Gully") == 16 && width(12, "Steep Gully") == 20,
                  "TN-9", "two digits and the space widen a 11-char name to the 2.0 blade only when they no longer fit 1.6");
            Check(width(0, "Falcon Plung") == 16 && width(100, "Falcon Plung") == 20, "TN-9", "a 3-digit number pushes a 12-char name onto the 2.0 blade");
            foreach (int num in new[] { 0, 7, 12, 123, 999 })
                foreach (string name in new[] { "Lea", "Birch Glade", "Falcon Plung", "Steep Gullies Run", longest })
                {
                    string text = JunctionSignRules.BladeLabel(num, name);
                    int bw = width(num, name);
                    float field = bw == 20 ? JunctionSignRules.Field20M : JunctionSignRules.Field16M;
                    bool nameFits = name.Length * JunctionSignRules.NameCharM <= field;
                    Check(!nameFits || text.Length * JunctionSignRules.NameCharM <= field + 1e-4f, "TN-9",
                          $"the blade text \"{text}\" ({text.Length} chars) overflows the {bw} field although the name alone fits");
                    Check(text == name || text == TrailNumberRule.Label(num, name), "TN-9", "the blade text is the name or number + space + name");
                }
            Check(JunctionSignRules.BladeLabel(123, longest) == longest && JunctionSignRules.BladeLabel(123, "Lea") == "123 Lea" &&
                  JunctionSignRules.BladeLabel(0, "Lea") == "Lea" && JunctionSignRules.BladeLabel(5, null) == null, "TN-9",
                  "the longest name keeps its name alone under a 3-digit number; a short one takes it; none and null pass through");
            Check(JunctionSignRules.NumberChars(7) == 2 && JunctionSignRules.NumberChars(12) == 3 && JunctionSignRules.NumberChars(123) == 4, "TN-9", "digits plus the space");
            Check(TrailNumberRule.Label(12, "Falcon Plunge") == "12 Falcon Plunge" && TrailNumberRule.Label(0, "Falcon Plunge") == "Falcon Plunge" &&
                  TrailNumberRule.Label(7, "") == "7" && TrailNumberRule.Label(3, null) == "3", "TN-7", "the label format");

            // TN-10 (r16, test slot 10 G note: a paused fresh load showed no trail numbers until the sim ticked). The first pass of a load sees
            // every trail with its saved number: it must show all of them and write none (so it can run on the first frame, paused).
            var saved = new List<NumTrail>();
            for (int id = 1; id <= 5; id++)
                saved.Add(new NumTrail { Id = id, Sign = 100, Created = id, Has = true, HeldSign = 100, Number = id });
            var loadEntries = new List<TrailNumberRule.Entry>();
            foreach (NumTrail t in saved)
                loadEntries.Add(new TrailNumberRule.Entry { Trail = NRef(t.Id), Sign = NRef(t.Sign), Piste = true, Has = true, HeldSign = NRef(t.HeldSign), Number = t.Number, Created = t.Created });
            var loadWrites = new List<TrailNumberRule.Write>();
            var loadShown = new List<int>();
            TrailNumberRule.Assign(loadEntries, loadWrites, loadShown);
            Check(loadWrites.Count == 0 && loadShown.Count == 5 && loadShown[0] == 1 && loadShown[4] == 5, "TN-10",
                  $"the first pass of a load rewrote {loadWrites.Count} saved number(s) or did not show them all");
            string root = FindRepoRoot();
            string modCs = root == null ? "" : File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Mod.cs"));
            string sys = root == null ? "" : File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailNumberSystem.cs"));
            Check(modCs.Contains("updateSystem.UpdateAfter<TrailNumberSystem, TrailSystem>(SystemUpdatePhase.PostTool);") &&
                  !Regex.IsMatch(modCs, @"Update(At|After|Before)<TrailNumberSystem[^>]*>\(SystemUpdatePhase\.GameSimulation\)"), "TN-10",
                  "TrailNumberSystem is not at PostTool after TrailSystem (GameSimulation waits for the first sim tick: no numbers on a paused load)");
            Check(sys.Contains("m_SigVersion = int.MinValue;") && !sys.Contains("SimulationSystem") && !sys.Contains("selectedSpeed"), "TN-10",
                  "TrailNumberSystem no longer passes on the first frame after a load, or it now waits for the simulation");
        }
    }
}
