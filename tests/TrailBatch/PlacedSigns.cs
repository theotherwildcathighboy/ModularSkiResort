// P14 (r114): the hand-placed trail signs' pure rules (PlacedSignRules.cs). Cases PS-1..PS-8:
// - PS-1 the kinds table: 13 kinds, unique ids, the hub's order (North American markers, European discs, hazard signs); a cost on each
// - PS-2 every kind's prefab is one the automatic signs already stand (TrailSignRules.AllPrefabs + DerivedPrefabs): no new art, no new name
// - PS-3 a marker kind places the same prefab and color row as the automatic marker of that look (TrailSignRules.PrefabOf); the hazard
//        kinds the derived signs' prefabs; the rope is the 12 m rope line
// - PS-4 Prefabs: distinct, in Kinds order, the disc once
// - PS-5 Offered: North American grading offers the four NA markers and the hazards, European the five discs and the hazards; neither the 12 m rope
// - PS-6 OfferedKinds drops a kind whose prefab is not loaded (a missing disc drops all five discs), keeps the order; null = all loaded
// - PS-7 IndexOf: known ids, unknown and empty = -1
// - PS-8 ColorNumberOf (the object tool's color pick) = the row + 1 for a disc, 0 for a one-look kind; ActiveKind maps back (prefab +
//        number to the kind; the game's own pick 0 on a disc reads as the first disc kind; a prefab not ours = -1)
// - PS-9 StampColor (the disc's color on the tool preview, D6: vanilla passes the pick in the Editor only): a new disc gets the pick; a
//        moved one (an original), a one-look kind, no pick, a pick past a byte, or a preview that has it already get no write

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void PlacedSignTests()
        {
            PlacedSignKind[] kinds = PlacedSignRules.Kinds;

            // PS-1
            Check(kinds.Length == 13, "PS-1", $"13 kinds, got {kinds.Length}");
            Check(kinds.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count() == kinds.Length, "PS-1", "the kind ids are unique");
            string order = string.Join(",", kinds.Select(k => k.Id));
            Check(order == "naGreen,naBlue,naBlack,naDouble,euGreen,euBlue,euRed,euBlack,euRoute,caution,slow,merge,rope", "PS-1", $"the hub's order, got {order}");
            Check(kinds.All(k => k.Cost > 0), "PS-1", "every kind costs something (vanilla-like, a bulldoze refunds it)");
            Check(kinds.Count(k => k.Difficulty) == 9, "PS-1", "nine difficulty markers");
            Check(kinds.Where(k => !k.Difficulty).All(k => k.Scheme == PlacedSignScheme.Any), "PS-1", "hazard signs read the same in both schemes");

            // PS-2
            var standing = new HashSet<string>(TrailSignRules.AllPrefabs.Concat(TrailSignRules.DerivedPrefabs), StringComparer.Ordinal);
            foreach (PlacedSignKind k in kinds)
                Check(standing.Contains(k.Prefab), "PS-2", $"{k.Id}: prefab {k.Prefab} is one the automatic signs stand");

            // PS-3
            var looks = new Dictionary<string, SignStyle>
            {
                ["naGreen"] = SignStyle.NaGreen, ["naBlue"] = SignStyle.NaBlue, ["naBlack"] = SignStyle.NaBlack, ["naDouble"] = SignStyle.NaDouble,
                ["euGreen"] = SignStyle.EuGreen, ["euBlue"] = SignStyle.EuBlue, ["euRed"] = SignStyle.EuRed, ["euBlack"] = SignStyle.EuBlack,
                ["euRoute"] = SignStyle.EuRoute,
            };
            foreach (PlacedSignKind k in kinds.Where(x => x.Difficulty))
            {
                string prefab = TrailSignRules.PrefabOf(SignKind.Difficulty, looks[k.Id], out int row, out int rows);
                Check(prefab == k.Prefab && row == k.Variation && rows == k.Variations, "PS-3",
                      $"{k.Id}: the automatic marker's look {prefab} row {row}/{rows}, the kind {k.Prefab} row {k.Variation}/{k.Variations}");
            }
            Check(kinds[PlacedSignRules.IndexOf("caution")].Prefab == TrailSignRules.PrefabOf(SignKind.Caution, default, out _, out _), "PS-3", "caution");
            Check(kinds[PlacedSignRules.IndexOf("slow")].Prefab == TrailSignRules.PrefabOf(SignKind.Slow, default, out _, out _), "PS-3", "slow");
            Check(kinds[PlacedSignRules.IndexOf("merge")].Prefab == TrailSignRules.PrefabOf(SignKind.Merge, default, out _, out _), "PS-3", "merge");
            Check(kinds[PlacedSignRules.IndexOf("rope")].Prefab == TrailSignRules.Rope12, "PS-3", "the rope kind is the 12 m rope (it stands in saves)");
            Check(kinds[PlacedSignRules.IndexOf("rope")].Cost > PlacedSignRules.SignCost, "PS-3", "the 12 m rope costs more than a sign");

            // PS-4
            string[] prefabs = PlacedSignRules.Prefabs;
            Check(prefabs.Distinct(StringComparer.Ordinal).Count() == prefabs.Length, "PS-4", "distinct prefab names");
            Check(prefabs.Length == 9, "PS-4", $"9 prefabs (the disc once), got {prefabs.Length}");
            Check(prefabs.Count(p => p == TrailSignRules.MarkerDisc) == 1, "PS-4", "the disc once");
            Check(prefabs[0] == TrailSignRules.MarkerCircle && prefabs[prefabs.Length - 1] == TrailSignRules.Rope12, "PS-4", "Kinds order");

            // PS-5
            string Ids(List<int> idx) => string.Join(",", idx.Select(i => kinds[i].Id));
            string na = Ids(PlacedSignRules.OfferedKinds(GradeScheme.NorthAmerican, null));
            string eu = Ids(PlacedSignRules.OfferedKinds(GradeScheme.European, null));
            Check(na == "naGreen,naBlue,naBlack,naDouble,caution,slow,merge", "PS-5", $"North American offer, got {na}");
            Check(eu == "euGreen,euBlue,euRed,euBlack,euRoute,caution,slow,merge", "PS-5", $"European offer, got {eu}");

            // PS-6
            string noDisc = Ids(PlacedSignRules.OfferedKinds(GradeScheme.European, p => p != TrailSignRules.MarkerDisc));
            Check(noDisc == "caution,slow,merge", "PS-6", $"no disc prefab drops all five discs, got {noDisc}");
            string noSlow = Ids(PlacedSignRules.OfferedKinds(GradeScheme.NorthAmerican, p => p != TrailSignRules.SlowPrefab));
            Check(noSlow == "naGreen,naBlue,naBlack,naDouble,caution,merge", "PS-6", $"no slow banner, got {noSlow}");
            Check(PlacedSignRules.OfferedKinds(GradeScheme.NorthAmerican, p => false).Count == 0, "PS-6", "nothing loaded, nothing offered");

            // PS-7
            Check(PlacedSignRules.IndexOf("naGreen") == 0 && PlacedSignRules.IndexOf("rope") == 12, "PS-7", "known ids");
            Check(PlacedSignRules.IndexOf("") == -1 && PlacedSignRules.IndexOf(null) == -1 && PlacedSignRules.IndexOf("NAGREEN") == -1, "PS-7",
                  "empty, null and a wrong case are unknown");

            // PS-8
            for (int i = 0; i < kinds.Length; i++)
            {
                PlacedSignKind k = kinds[i];
                int number = PlacedSignRules.ColorNumberOf(k);
                if (k.Prefab == TrailSignRules.MarkerDisc)
                    Check(number == Array.IndexOf(TrailSignRules.EuDiscColors, looks[k.Id]) + 1, "PS-8", $"{k.Id}: color number = its row + 1, got {number}");
                else
                    Check(number == 0, "PS-8", $"{k.Id}: one look, color number 0, got {number}");
                Check(PlacedSignRules.ActiveKind(k.Prefab, number) == i, "PS-8", $"{k.Id}: ActiveKind maps back");
            }
            Check(PlacedSignRules.ActiveKind(TrailSignRules.MarkerDisc, 0) == PlacedSignRules.IndexOf("euGreen"), "PS-8",
                  "a disc with the game's own pick reads as the first disc kind");
            Check(PlacedSignRules.ActiveKind(TrailSignRules.MarkerDisc, 9) == PlacedSignRules.IndexOf("euGreen"), "PS-8",
                  "a disc with a number past the rows reads as the first disc kind");
            Check(PlacedSignRules.ActiveKind("EU_BusStop01", 0) == -1 && PlacedSignRules.ActiveKind(null, 0) == -1, "PS-8", "a prefab not ours = -1");

            // PS-9
            foreach (PlacedSignKind k in kinds)
            {
                int number = PlacedSignRules.ColorNumberOf(k);
                bool variations = k.Variations > 1;
                int stamp = PlacedSignRules.StampColor(variations, true, false, number, 0);
                Check(stamp == (variations ? number : 0), "PS-9", $"{k.Id}: a new preview gets {(variations ? "the pick " + number : "nothing")}, got {stamp}");
            }
            Check(PlacedSignRules.StampColor(true, true, true, 3, 0) == 0, "PS-9", "a moved disc keeps its own color");
            Check(PlacedSignRules.StampColor(true, false, false, 3, 0) == 0, "PS-9", "not a Create preview: no write");
            Check(PlacedSignRules.StampColor(true, true, false, 0, 0) == 0, "PS-9", "no pick (the game's own): no write");
            Check(PlacedSignRules.StampColor(true, true, false, 3, 3) == 0, "PS-9", "the preview has it already: no write");
            Check(PlacedSignRules.StampColor(true, true, false, 4, 3) == 4, "PS-9", "the pick changed: rewrite");
            Check(PlacedSignRules.StampColor(true, true, false, 300, 0) == 0, "PS-9", "a pick past a byte: no write");
        }
    }
}
