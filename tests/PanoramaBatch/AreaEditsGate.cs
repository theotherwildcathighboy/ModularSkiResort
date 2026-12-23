// AreaEditsGate.cs - AE: the player's changes to the trail map's areas outlive lifts and trails that come and go. Scenes are the captured
// lines of data/parts-*.txt with the split of PanoramaParts, plus small invented ones.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class AreaEditsGate
    {
        internal sealed class Hill
        {
            public Scene S;
            public Parts.Split Auto;
            public List<PanoramaAreaEdits.LiftNow> Lifts;
            public List<PanoramaAreaEdits.TrailNow> Trails;
            public int Lift(string name) => S.Lifts.FindIndex(l => l.Name == name);
        }

        /// <summary>What the game would hand over: the lifts with their station's key, the trails, the automatic split of the hill as it is now.</summary>
        private static Hill Now(Scene s, Dictionary<LiftIn, long> keys)
        {
            foreach (LiftIn l in s.Lifts)
                if (!keys.ContainsKey(l))
                    keys[l] = 1000 + 7 * keys.Count;
            Parts.Split p = Parts.Of(s);
            Field f = s.Field();
            return new Hill
            {
                S = s, Auto = p,
                Lifts = s.Lifts.Select((l, i) => new PanoramaAreaEdits.LiftNow { Key = keys[l], Base = l.Base, Top = l.Top, AutoBase = p.LiftBase[i], AutoTop = p.LiftTop[i] }).ToList(),
                Trails = s.Trails.Select((t, i) =>
                {
                    float2 a = t.Pts[0], b = t.Pts[t.Pts.Length - 1];
                    bool down = f.Height(a.x, a.y) >= f.Height(b.x, b.y);
                    return new PanoramaAreaEdits.TrailNow { Top = down ? a : b, Bottom = down ? b : a, Auto = p.Trail[i] };
                }).ToList(),
            };
        }

        private static Scene With(Scene s, Action<Scene> change)
        {
            var r = new Scene { Name = s.Name, Main = s.Main, Back = s.Back };
            r.Trails.AddRange(s.Trails);
            r.Lifts.AddRange(s.Lifts);
            change(r);
            return r;
        }

        /// <summary>PanoramaAreaMap over a scene, as the painting's thread builds it.</summary>
        internal static PanoramaAreaMap MapOf(Hill h, PanoramaAreaEdits e)
        {
            var s = new PanoramaSplit { Parts = h.Auto.Count, Own = h.Auto.Own, Names = h.Auto.NameRows };
            Field f = h.S.Field();
            var pts = new List<float2>();
            var trails = new List<PanoTrail>();
            foreach (TrailIn t in h.S.Trails)
            {
                trails.Add(new PanoTrail { First = pts.Count, Count = t.Pts.Length });
                pts.AddRange(t.Pts);
            }
            var lifts = new List<PanoramaAreaEdits.LiftNow>();
            var rows = new List<PanoramaAreaEdits.TrailNow>();
            PanoramaAreaMap.Rows(s, h.Lifts.Select(l => l.Key).ToList(), h.S.Lifts.Select(l => new PanoLift { Base = l.Base, Top = l.Top }).ToList(), trails, pts, p => f.Height(p.x, p.y), lifts, rows);
            return PanoramaAreaMap.Of(s, e, lifts, rows, (own, n) => Parts.NameAgain(h.S, own, n));
        }

        private static string NamesOf(PanoramaAreaMap m) => string.Join(", ", m.Areas.Select(a => (a.Name ?? Parts.NameText(a.Auto, a.Number)) + " " + a.Ends));

        private static void Map(Hill h, Action<bool, string, string> check, Action<string> info)
        {
            var e = new PanoramaAreaEdits();
            PanoramaAreaMap auto = MapOf(h, e);
            check(auto.Areas.Select(a => Parts.NameText(a.Auto, a.Number)).SequenceEqual(h.Auto.Names) && auto.Trail.SequenceEqual(h.Auto.Trail) && auto.Shown == h.Auto.Count && !auto.Edited && auto.PictureOf(2) == 1 && auto.PictureOf(9) == -1,
                "AE-map", "without an edit the pictures are the split's: " + NamesOf(auto));
            // the second area's lifts all go to the first: the area stays, without a picture
            int second = auto.Areas[1].Id;
            e.Rename(h.Lifts, h.Auto.Count, second, "Pine Ridge");
            e.SetPicture(h.Lifts, h.Auto.Count, second, false);
            for (int l = 0; l < h.Lifts.Count; l++)
                if (auto.LiftBase[l] == 1 || auto.LiftTop[l] == 1)
                    e.Move(h.Lifts, h.Auto.Count, h.Lifts[l].Key, auto.Areas[0].Id);
            PanoramaAreaMap one = MapOf(h, e);
            check(one.Edited && one.Areas.Count == h.Auto.Count && one.Areas[1].Name == "Pine Ridge" && one.Areas[1].PictureOff && one.Areas[1].Ends == 0 && one.PictureOf(second) == -1 && one.Shown == h.Auto.Count - 1 && one.KeyOf(0) != auto.KeyOf(0),
                "AE-map", "an emptied area keeps its row and has no picture: " + NamesOf(one));
            // the names go by what is in the areas now, one main area always
            var none = new PanoramaAreaEdits();
            none.Move(h.Lifts, h.Auto.Count, h.Lifts[0].Key, auto.Areas[auto.LiftBase[0] == 0 ? 1 : 0].Id);
            PanoramaAreaMap moved = MapOf(h, none);
            check(moved.Areas.Count(a => a.Auto == PartName.Main) == 1 && moved.Areas.Select(a => (a.Auto, a.Number)).Distinct().Count() == moved.Areas.Count, "AE-map", "after a moved lift every area has its own name: " + NamesOf(moved));
            var kept = new PanoramaSplit { Trails = new long[] { 5, 6 }, Lifts = new long[] { 8 }, Own = new float[] { 1, 0, 1, 2 } };
            check(kept.KeptFor(new long[] { 6, 7, 5 }, new long[] { 9, 8 }).SequenceEqual(new float[] { 0, -1, 1, -1, -1, 1, 2 }), "AE-map", "an earlier split is found again by the keys of its trails and lifts");
        }

        public static void Run(string dataDir, Action<bool, string, string> check, Action<string> info)
        {
            Scene tappan = PartsGate.ReadLines(Path.Combine(dataDir, "parts-tappan.txt"));
            var keys = new Dictionary<LiftIn, long>();
            Hill h = Now(tappan, keys);
            Map(h, check, info);
            var e = new PanoramaAreaEdits();
            PanoramaAreaEdits.Resolved r = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            check(!e.Any && r.Areas.Count == h.Auto.Count && r.Trail.SequenceEqual(h.Auto.Trail) && r.LiftBase.SequenceEqual(h.Auto.LiftBase) && r.LiftTop.SequenceEqual(h.Auto.LiftTop),
                "AE-auto", $"without an edit the areas are the automatic split ({r.Areas.Count} areas)");

            // a name alone moves nothing
            int second = r.Areas[1].Id;
            e.Rename(h.Lifts, h.Auto.Count, second, "  Pine Ridge ");
            PanoramaAreaEdits.Resolved named = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            int moved = Enumerable.Range(0, h.Trails.Count).Count(i => named.Trail[i] != h.Auto.Trail[i]);
            string who = string.Join(", ", Enumerable.Range(0, h.Trails.Count).Where(i => named.Trail[i] != h.Auto.Trail[i]).Select(i => tappan.Trails[i].Name));
            check(named.Areas[1].Name == "Pine Ridge" && named.LiftBase.SequenceEqual(h.Auto.LiftBase) && named.LiftTop.SequenceEqual(h.Auto.LiftTop) && moved == 0,
                "AE-rename", $"a new name changes the name only ({moved} trails in another area {who})");
            e.Rename(h.Lifts, h.Auto.Count, second, " ");
            check(e.Areas[1].Name == null, "AE-rename", "an empty name gives the automatic one back");
            string wide = PanoramaAreaEdits.Fit(string.Concat(Enumerable.Repeat("\U0001F3BF", 30)));
            check(System.Text.Encoding.UTF8.GetByteCount(wide) == PanoramaAreaEdits.NameBytes && !char.IsHighSurrogate(wide[wide.Length - 1]), "AE-rename", "a long name is cut at a whole character");
            check(!e.Rename(h.Lifts, h.Auto.Count, 99, "Nowhere") && !e.Move(h.Lifts, h.Auto.Count, 5, second), "AE-rename", "an unknown area or lift is refused");
            e.Rename(h.Lifts, h.Auto.Count, second, "Pine Ridge");

            // picture off, the view turned
            e.SetPicture(h.Lifts, h.Auto.Count, second, false);
            e.Turn(h.Lifts, h.Auto.Count, second, 0, -1);
            r = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            check(!r.Pictured(1) && r.Pictured(0) && r.Areas[1].View == PanoramaParts.Views - 1, "AE-view", "the picture is off and the view stands one step to the left");
            e.SetPicture(h.Lifts, h.Auto.Count, second, true);

            // a lift moves, its trails follow, the others stay
            var byLift = Enumerable.Range(0, tappan.Lifts.Count).Where(l => h.Auto.LiftBase[l] == 0 && h.Auto.LiftTop[l] == 0)
                .Select(l => (l, own: Followers(h, l))).OrderByDescending(q => q.own.Count).First();
            PanoramaAreaEdits.Resolved before = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            check(e.Move(h.Lifts, h.Auto.Count, h.Lifts[byLift.l].Key, second), "AE-move", $"{tappan.Lifts[byLift.l].Name} moves to another area");
            r = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            int strays = Enumerable.Range(0, h.Trails.Count).Count(i => r.Trail[i] != (byLift.own.Contains(i) ? 1 : before.Trail[i]));
            check(byLift.own.Count > 0 && strays == 0 && r.LiftBase[byLift.l] == 1 && r.LiftTop[byLift.l] == 1, "AE-move",
                $"its {byLift.own.Count} trails follow ({string.Join(", ", byLift.own.Select(i => tappan.Trails[i].Name))}), {strays} others move");

            // new trails: no lift and no older trail changes its area
            int changed = 0;
            for (int k = 0; k < 12; k++)
            {
                Hill more = Now(PartsGate.WithTrail(tappan, 300 + k, out _), keys);
                PanoramaAreaEdits.Resolved q = Copy(e).Resolve(more.Lifts, more.Trails, more.Auto.Count);
                changed += Enumerable.Range(0, r.LiftBase.Length).Count(i => q.LiftBase[i] != r.LiftBase[i] || q.LiftTop[i] != r.LiftTop[i]);
                if (q.Areas.Count != r.Areas.Count || q.Areas[1].Name != "Pine Ridge")
                    changed++;
            }
            check(changed == 0, "AE-trails", $"12 new trails, one at a time: {changed} lifts or areas change");

            // the moved lift is deleted, then built again a little beside its old place under a new key
            LiftIn old = tappan.Lifts[byLift.l];
            var gone = Copy(e);
            Hill less = Now(With(tappan, s => s.Lifts.Remove(old)), keys);
            PanoramaAreaEdits.Resolved without = gone.Resolve(less.Lifts, less.Trails, less.Auto.Count);
            int shifted = Enumerable.Range(0, less.Lifts.Count).Count(i => without.LiftBase[i] != r.LiftBase[i < byLift.l ? i : i + 1]);
            check(shifted == 0 && without.Areas[1].Name == "Pine Ridge", "AE-delete", $"a deleted lift takes nothing along ({shifted} lifts change)");
            var anew = new LiftIn { Name = "Rebuilt", Base = old.Base + new float2(25f, -20f), Top = old.Top + new float2(-15f, 30f) };
            Hill back = Now(With(tappan, s => s.Lifts[byLift.l] = anew), keys);
            PanoramaAreaEdits.Resolved again = gone.Resolve(back.Lifts, back.Trails, back.Auto.Count);
            check(again.LiftBase[byLift.l] == 1 && again.LiftTop[byLift.l] == 1 && gone.Lifts.Count(q => q.Gone) == 0, "AE-rebuild", "a lift built again in its old place is back in the area it was moved to");
            var swap = Copy(e);
            again = swap.Resolve(back.Lifts, back.Trails, back.Auto.Count);
            check(again.LiftBase[byLift.l] == 1 && swap.Lifts.Count == tappan.Lifts.Count, "AE-rebuild", "the same when the old lift goes and the new one comes at once");

            // a new lift beside others joins their area
            var near = new LiftIn { Name = "Beside", Base = old.Base + new float2(-12f, 8f), Top = old.Top + new float2(-60f, 80f) };
            Hill wider = Now(With(tappan, s => s.Lifts.Add(near)), keys);
            var add = Copy(e);
            PanoramaAreaEdits.Resolved joined = add.Resolve(wider.Lifts, wider.Trails, wider.Auto.Count);
            check(joined.LiftBase.Last() == 1 && joined.LiftTop.Last() == 1 && joined.Areas.Count == r.Areas.Count && Enumerable.Range(0, tappan.Lifts.Count).All(i => joined.LiftBase[i] == r.LiftBase[i]),
                "AE-add", "a new lift beside the moved one joins its area, nothing else changes");

            // every lift of a named area goes: no picture, the name waits; an unnamed area goes when nothing waits for it
            var empty = Copy(e);
            Hill bare = Now(With(tappan, s => { for (int l = s.Lifts.Count - 1; l >= 0; l--) if (r.LiftBase[l] == 1 || r.LiftTop[l] == 1) s.Lifts.RemoveAt(l); }), keys);
            PanoramaAreaEdits.Resolved none = empty.Resolve(bare.Lifts, bare.Trails, bare.Auto.Count);
            int pine = none.Areas.FindIndex(a => a.Name == "Pine Ridge");
            check(pine >= 0 && none.Ends[pine] == 0 && !none.Pictured(pine) && !none.Trail.Contains(pine), "AE-empty", "an area without a lift has no picture and no trails; its name waits");
            PanoramaAreaEdits.Resolved full = empty.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            check(full.LiftBase.SequenceEqual(r.LiftBase) && full.Trail.SequenceEqual(r.Trail) && full.Areas.Any(a => a.Name == "Pine Ridge"), "AE-empty", "with its lifts back the area is as it was");
            Unnamed(check);

            var no = new List<PanoramaAreaEdits.LiftNow>();
            Hill dry = Now(With(tappan, s => s.Lifts.Clear()), keys);
            none = Copy(e).Resolve(no, dry.Trails, dry.Auto.Count);
            check(none.Trail.All(t => t == 0) && none.Ends.All(n => n == 0), "AE-empty", "an area without any lift does not fail");

            e.Reset();
            r = e.Resolve(h.Lifts, h.Trails, h.Auto.Count);
            check(!e.Any && r.Trail.SequenceEqual(h.Auto.Trail) && r.Areas.All(a => a.Name == null), "AE-reset", "a reset gives the automatic split and names back");
            Random(check);
        }

        /// <summary>The trails whose nearest lift end in their automatic part is lift <paramref name="lift"/>'s.</summary>
        private static List<int> Followers(Hill h, int lift) => Enumerable.Range(0, h.Trails.Count).Where(t =>
        {
            float Near(int l) => math.min(h.Lifts[l].AutoTop == h.Trails[t].Auto ? math.distance(h.Lifts[l].Top, h.Trails[t].Top) : 1e9f,
                h.Lifts[l].AutoBase == h.Trails[t].Auto ? math.distance(h.Lifts[l].Base, h.Trails[t].Bottom) : 1e9f);
            return Enumerable.Range(0, h.Lifts.Count).OrderBy(Near).First() == lift;
        }).ToList();

        private static PanoramaAreaEdits Copy(PanoramaAreaEdits e)
        {
            var c = new PanoramaAreaEdits();
            c.Lifts.AddRange(e.Lifts);
            c.Areas.AddRange(e.Areas.Select(a => new PanoramaAreaEdits.AreaRow { Id = a.Id, Name = a.Name, PictureOff = a.PictureOff, View = a.View }));
            return c;
        }

        private static PanoramaAreaEdits.LiftNow L(long key, float x, int part) => new PanoramaAreaEdits.LiftNow { Key = key, Base = new float2(x, 0f), Top = new float2(x, 800f), AutoBase = part, AutoTop = part };

        private static void Unnamed(Action<bool, string, string> check)
        {
            var e = new PanoramaAreaEdits();
            var two = new List<PanoramaAreaEdits.LiftNow> { L(1, 0f, 0), L(2, 3000f, 1) };
            var trails = new List<PanoramaAreaEdits.TrailNow>();
            e.Move(two, 2, 2, 1);   // lift 2 to area 1: area 2 stands empty
            check(e.Resolve(two, trails, 2).Areas.Count == 2, "AE-empty", "an area emptied by a move stays, so the lift can go back");
            two.Add(L(3, 200f, 0));
            check(e.Resolve(two, trails, 2).Areas.Count == 1, "AE-empty", "it goes with the next change to the lifts");
            // a new face of the mountain, apart from every known lift, is an area of its own
            two.Add(L(4, 9000f, 2));
            PanoramaAreaEdits.Resolved r = e.Resolve(two, trails, 3);
            check(r.Areas.Count == 2 && r.LiftBase[3] == 1 && r.LiftBase[1] == 0, "AE-add", "a new lift on a new side of the mountain gets an area of its own");
        }

        /// <summary>Random edits and changes: every lift and trail always has an area, a name never leaves its area, and nothing grows without end.</summary>
        private static void Random(Action<bool, string, string> check)
        {
            int bad = 0, steps = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var rnd = new System.Random(seed);
                var e = new PanoramaAreaEdits();
                var lifts = new List<PanoramaAreaEdits.LiftNow>();
                long key = 1;
                for (int step = 0; step < 120; step++, steps++)
                {
                    int parts = 1 + rnd.Next(PanoramaParts.MaxParts), what = rnd.Next(7);
                    if (what < 2 || lifts.Count == 0)
                        lifts.Add(new PanoramaAreaEdits.LiftNow { Key = key++, Base = new float2(rnd.Next(6000), rnd.Next(6000)), Top = new float2(rnd.Next(6000), rnd.Next(6000)) });
                    else if (what == 2)
                        lifts.RemoveAt(rnd.Next(lifts.Count));
                    for (int i = 0; i < lifts.Count; i++)
                    {
                        PanoramaAreaEdits.LiftNow l = lifts[i];
                        l.AutoBase = rnd.Next(parts);
                        l.AutoTop = rnd.Next(parts);
                        lifts[i] = l;
                    }
                    var trails = Enumerable.Range(0, rnd.Next(6)).Select(_ => new PanoramaAreaEdits.TrailNow { Top = new float2(rnd.Next(6000), 0f), Bottom = new float2(rnd.Next(6000), 900f), Auto = rnd.Next(parts) }).ToList();
                    PanoramaAreaEdits.Resolved r = e.Resolve(lifts, trails, parts);
                    int area = r.Areas[rnd.Next(r.Areas.Count)].Id;
                    if (what == 3)
                        e.Rename(lifts, parts, area, "Area " + area);
                    else if (what == 4 && lifts.Count > 0)
                        e.Move(lifts, parts, lifts[rnd.Next(lifts.Count)].Key, area);
                    r = e.Resolve(lifts, trails, parts);
                    int n = r.Areas.Count;
                    if (r.LiftBase.Concat(r.LiftTop).Concat(r.Trail).Any(a => a < 0 || a >= n) || r.Areas.Any(a => a.Name != null && a.Name != "Area " + a.Id) ||
                        r.Areas.Select(a => a.Id).Distinct().Count() != n || e.Lifts.Count(l => l.Gone) > PanoramaAreaEdits.MaxGone || (e.Any && e.Lifts.Count(l => !l.Gone) != lifts.Count))
                        bad++;
                }
            }
            check(bad == 0, "AE-random", $"{steps} random edits and changes: {bad} leave a lift or trail without an area, a name on the wrong area or a stray row");
        }
    }
}
