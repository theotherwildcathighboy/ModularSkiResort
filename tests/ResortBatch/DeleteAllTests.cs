// The Options button "Delete all ski resort content" (DeleteAllRules.cs, SkiDeleteAllSystem). `public static class` with
// `Run(Func<bool, string, string, bool> check)`. Main passes its Check. Run from the ModularSkiResort root (reads tools/ and
// gamedata-mirror/).
// DA-1 the target set: every NAMES row but the carriers and their grips (the carrier grip round), plus the LV marker extra.
// DA-2 ours only: every target is a shipped prefab of ours with the same PrefabID type (tools/shipped-prefabs.json, the SHIPPED gate's
// list), no vanilla name.
// DA-3 the target set misses nothing placeable: every gamedata-mirror prefab with a UIObject (what a player can place) is a target.
//      Every target but the markers has a UIObject.
// DA-4 the node verdict never deletes a node a foreign edge still uses.
// DA-5 the button gate.
// DA-6 the kind maps.
// DA-7 the summary line.
// Plan: docs/research/delete-all-2026-10-29.md.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class DeleteAllTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            TargetSet();
            OursOnly();
            PlaceablesCovered();
            FencesAlike();
            NodeVerdicts();
            ButtonGate();
            KindMaps();
            SummaryLine();
        }

        private static Dictionary<string, string> TargetTypes()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DeleteAllRules.Target t in DeleteAllRules.Targets())
                map[t.Name] = t.TypeName;
            return map;
        }

        private static void TargetSet()
        {
            List<DeleteAllRules.Target> targets = DeleteAllRules.Targets();
            int names = 0, carriers = 0, grips = 0;
            foreach (CatalogName n in SkiCatalog.AllPrefabNames())
            {
                names++;
                if (n.Kind == CatalogKind.Carrier)
                    carriers++;
                else if (n.Kind == CatalogKind.Grip)
                    grips++;
            }
            s_Check(targets.Count == names - carriers - grips + 1, "DA-1a",
                    $"targets = NAMES {names} - carriers {carriers} - grips {grips} + LV marker = {targets.Count}");
            bool noCarrier = true, uniq = true;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (DeleteAllRules.Target t in targets)
            {
                if (t.Kind == CatalogKind.Carrier || t.Kind == CatalogKind.Grip)
                    noCarrier = false;
                if (!seen.Add(t.Name))
                    uniq = false;
            }
            s_Check(noCarrier, "DA-1b", "no carrier or grip is a target (they go with their line / station)");
            s_Check(uniq, "DA-1c", "each target once");
            Dictionary<string, string> map = TargetTypes();
            s_Check(map.TryGetValue("SkiLiftMarkerLV", out string lv) && lv == "PowerLinePrefab", "DA-1d", "SkiLiftMarkerLV is a PowerLinePrefab target");
            // Literal oracles: one of each kind
            string[] must = { "SkiChairliftHV", "SkiTramHV", "SkiLiftMarker", "SkiBaseStationBuilding", "SkiTramTopStationBuilding",
                              "SkiLodgeGrand", "SkiSchool", "SkiPatrolHQ", "SkiResortGate", "SkiRunCatTrackA",
                              "SkiRunNightA", "SkiSafetyFence", "SkiRopeLine", "SkiSnowShed08", "SkiSnowShed24" };
            foreach (string m in must)
                s_Check(map.ContainsKey(m), "DA-1e", "target " + m);
            s_Check(!map.ContainsKey("SkiLiftChair4") && !map.ContainsKey("SkiTramCabin"), "DA-1f", "carriers SkiLiftChair4 / SkiTramCabin are not targets");
            s_Check(!map.ContainsKey("SkiLiftChair4Grip") && !map.ContainsKey("SkiTramCarriage"), "DA-1f", "grips SkiLiftChair4Grip / SkiTramCarriage are not targets");
        }

        private static void OursOnly()
        {
            string path = Path.Combine("tools", "shipped-prefabs.json");
            if (!s_Check(File.Exists(path), "DA-2a", path + " exists (run from the repo root)"))
                return;
            var shipped = new Dictionary<string, string>(StringComparer.Ordinal);
            var rx = new Regex("\"name\"\\s*:\\s*\"([^\"]+)\"\\s*,\\s*\"type\"\\s*:\\s*\"([^\"]+)\"");
            foreach (Match m in rx.Matches(File.ReadAllText(path)))
                shipped[m.Groups[1].Value] = m.Groups[2].Value;
            s_Check(shipped.Count > 100, "DA-2b", $"shipped list parsed ({shipped.Count} prefabs)");
            // In the catalog, not frozen in the shipped list yet. A name leaves this set when tools/freeze-shipped.ps1 adds it (DA-2d fails then).
            var unshipped = new HashSet<string>(StringComparer.Ordinal);
            // The prefabs of a type that only developer builds offer, and single objects that are not released: tools/unreleased-prefabs.json (gate tools/check-unreleased.js).
            Match list = Regex.Match(File.ReadAllText(Path.Combine("tools", "unreleased-prefabs.json")), "\"prefixes\"\\s*:\\s*\\[([^\\]]*)\\]\\s*,\\s*\"objects\"\\s*:\\s*\\[([^\\]]*)\\]");
            s_Check(list.Success, "DA-2e", "the prefixes and objects of unreleased-prefabs.json are read");
            foreach (KeyValuePair<string, string> t in TargetTypes())
                foreach (Match p in Regex.Matches(list.Groups[1].Value + list.Groups[2].Value, "\"([^\"]+)\""))
                    if (t.Key.StartsWith(p.Groups[1].Value, StringComparison.Ordinal))
                        unshipped.Add(t.Key);
            foreach (KeyValuePair<string, string> t in TargetTypes())
            {
                if (unshipped.Contains(t.Key))
                {
                    s_Check(!shipped.ContainsKey(t.Key), "DA-2d", $"target {t.Key} is not in the shipped list yet (else take it out of `unshipped`)");
                    continue;
                }
                bool ok = shipped.TryGetValue(t.Key, out string type) && type == t.Value;
                s_Check(ok, "DA-2c", $"target {t.Key} ({t.Value}) is a shipped prefab of ours" + (ok ? "" : $" (shipped type: {type ?? "none"})"));
            }
        }

        private static void PlaceablesCovered()
        {
            string root = Path.Combine("gamedata-mirror", "ImportedData");
            if (!s_Check(Directory.Exists(root), "DA-3a", root + " exists"))
                return;
            Dictionary<string, string> map = TargetTypes();
            var placeable = new HashSet<string>(StringComparer.Ordinal);
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                string name = Path.GetFileName(dir);
                string file = Path.Combine(dir, name + ".Prefab");
                if (!File.Exists(file))
                    continue;
                string text = File.ReadAllText(file);
                // A vehicle's UIObject is only its selected-object icon: SkiCoachSystem spawns the coach and removes it with its depot.
                if (Regex.IsMatch(text, "\\|Game\\.Prefabs\\.UIObject\\b") && !Regex.IsMatch(text, "\\|Game\\.Prefabs\\.CarPrefab\\b"))
                    placeable.Add(name);
            }
            s_Check(placeable.Count >= 27, "DA-3b", $"{placeable.Count} placeable prefabs in the mirror (27 on 2026-10-30)");
            foreach (string p in placeable)
                s_Check(map.ContainsKey(p), "DA-3c", $"placeable {p} is a target");
            foreach (KeyValuePair<string, string> t in map)
            {
                if (t.Key == "SkiLiftMarker" || t.Key == DeleteAllRules.ExtraMarkerLV)
                    continue;
                // The snow sheds have no UIObject on purpose: the hub's Build strip is their only menu (no vanilla menu entry)
                if (SkiCatalog.TryGetName(t.Key, out CatalogName shed) && shed.Kind == CatalogKind.Shed)
                {
                    s_Check(!placeable.Contains(t.Key), "DA-3e", $"snow shed {t.Key} has no UIObject (placed from the hub only)");
                    continue;
                }
                if (!placeable.Contains(t.Key) && SkiCatalog.TryGetName(t.Key, out CatalogName pending) && !pending.Expected)
                    continue;   // not imported yet
                s_Check(placeable.Contains(t.Key), "DA-3d", $"target {t.Key} is placeable (else it is a sub-element vanilla deletes)");
            }
        }

        /// <summary>The fences (the safety net, the rope line) go through the same code by their kind: no menu group of their own in vanilla,
        /// the terrain and placement patch over every fence name, no name in the code but the catalog's.</summary>
        private static void FencesAlike()
        {
            var fences = new List<string>();
            foreach (CatalogName n in SkiCatalog.AllPrefabNames())
                if (n.Kind == CatalogKind.Fence)
                    fences.Add(n.Name);
            s_Check(string.Join(",", fences) == "SkiSafetyFence,SkiRopeLine", "DA-7a", "the fences: " + string.Join(",", fences));
            foreach (string f in fences)
            {
                s_Check(DeleteAllRules.IsNetKind(CatalogKind.Fence) && TargetTypes().TryGetValue(f, out string type) && type == SkiCatalog.TypeFence, "DA-7b",
                        f + " is a NetFencePrefab target, its edges and nodes go");
                string file = Path.Combine("gamedata-mirror", "ImportedData", f, f + ".Prefab");
                bool there = File.Exists(file);
                s_Check(there || (SkiCatalog.TryGetName(f, out CatalogName n) && !n.Expected), "DA-7c", f + " is in the mirror, or pending");
                if (there)
                    s_Check(Regex.IsMatch(File.ReadAllText(file), "\"m_Group\": null"), "DA-7d", f + " is in no vanilla menu (UIObject.m_Group null)");
            }
            string aim = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "CursorAimSystem.cs"));
            s_Check(Regex.IsMatch(aim, "foreach \\(CatalogName name in SkiCatalog\\.AllPrefabNames\\(\\)\\)\\s+if \\(name\\.Kind == CatalogKind\\.Fence\\)\\s+PatchFenceTerrain\\(name\\);") &&
                    !aim.Contains("Names.SafetyFence"), "DA-7e", "the terrain and placement patch runs over every fence of the catalog");
        }

        private static void NodeVerdicts()
        {
            s_Check(DeleteAllRules.NodeVerdict(false, false, 2, 2) == DeleteNodeVerdict.Skip, "DA-4a", "a vanilla node is never deleted, even with all edges going");
            s_Check(DeleteAllRules.NodeVerdict(true, true, 1, 1) == DeleteNodeVerdict.Skip, "DA-4b", "an owned stub node is left to vanilla");
            s_Check(DeleteAllRules.NodeVerdict(true, false, 0, 0) == DeleteNodeVerdict.Delete, "DA-4c", "a loose node of ours goes");
            s_Check(DeleteAllRules.NodeVerdict(true, false, 2, 2) == DeleteNodeVerdict.Delete, "DA-4d", "a node of ours with only our edges goes");
            s_Check(DeleteAllRules.NodeVerdict(true, false, 2, 1) == DeleteNodeVerdict.KeepShared, "DA-4e", "a node of ours a vanilla edge still uses is kept");
            s_Check(DeleteAllRules.NodeVerdict(true, false, 1, 0) == DeleteNodeVerdict.KeepShared, "DA-4f", "a node of ours on a foreign edge only is kept");
            s_Check(DeleteAllRules.StubBecomesPlain(2, 2), "DA-4g", "a stub with only foreign edges becomes a plain node");
            s_Check(!DeleteAllRules.StubBecomesPlain(2, 1), "DA-4h", "one of our edges on it keeps it ours (a lift line's loose end)");
            s_Check(!DeleteAllRules.StubBecomesPlain(0, 0), "DA-4i", "no edges: nothing to become");
            s_Check(DeleteAllRules.NodeIsLeftover(true, false, false, 0), "DA-4j", "a lift node without a station and without an edge is a leftover");
            s_Check(!DeleteAllRules.NodeIsLeftover(true, false, false, 1) && !DeleteAllRules.NodeIsLeftover(true, true, false, 0) &&
                    !DeleteAllRules.NodeIsLeftover(true, false, true, 0) && !DeleteAllRules.NodeIsLeftover(false, false, false, 0),
                "DA-4k", "the loose end of a line, a station's own stub node, a map maker's lone tower and a node of another net stay");
            int lines = 0, stubs = 0;
            foreach (DeleteAllRules.Target t in DeleteAllRules.Targets())
            {
                bool swept = DeleteAllRules.SweepsNodesOf(t);
                lines += swept && t.Kind == CatalogKind.Line ? 1 : 0;
                stubs += swept && t.Kind == CatalogKind.Marker ? 1 : 0;
                s_Check(swept == (t.Kind == CatalogKind.Line || t.Name == SkiCatalog.MarkerPrefab), "DA-4l", t.Name + (swept ? " is swept" : " is not swept"));
            }
            s_Check(lines == SkiCatalog.Lifts.Count && stubs == 1, "DA-4l", lines + " lines and " + stubs + " stubs are swept");
            // The game's list of a node's edges: one that ends there, one that starts there, one that passes it.
            s_Check(DeleteAllRules.EndsAt(7, 3, 7) && DeleteAllRules.EndsAt(3, 7, 7) && !DeleteAllRules.EndsAt(3, 4, 7), "DA-4m",
                "an edge that only passes a node counts as its edge");
        }

        private static void ButtonGate()
        {
            s_Check(DeleteAllRules.ButtonEnabled(true, false), "DA-5a", "enabled in a loaded Game-mode city");
            s_Check(!DeleteAllRules.ButtonEnabled(false, false), "DA-5b", "disabled in the main menu / Editor");
            s_Check(!DeleteAllRules.ButtonEnabled(true, true), "DA-5c", "disabled while a city loads");
        }

        private static void KindMaps()
        {
            CatalogKind[] buildings = { CatalogKind.Station, CatalogKind.Lodge, CatalogKind.School, CatalogKind.Patrol, CatalogKind.Sign, CatalogKind.Depot,
                                        CatalogKind.Operations, CatalogKind.Cannon };
            foreach (CatalogKind k in buildings)
                s_Check(DeleteAllRules.BuildingKindOf(k, out DeleteKind _) && !DeleteAllRules.IsNetKind(k), "DA-6a", $"{k} is a building kind");
            foreach (CatalogKind k in new[] { CatalogKind.Line, CatalogKind.Marker, CatalogKind.Fence, CatalogKind.Shed })
                s_Check(DeleteAllRules.IsNetKind(k) && !DeleteAllRules.BuildingKindOf(k, out DeleteKind _), "DA-6b", $"{k} is a net kind");
            s_Check(DeleteAllRules.IsFenceCount(CatalogKind.Fence) && DeleteAllRules.IsFenceCount(CatalogKind.Shed) &&
                    !DeleteAllRules.IsFenceCount(CatalogKind.Line) && !DeleteAllRules.IsFenceCount(CatalogKind.Marker), "DA-6g",
                    "the fence and the snow sheds count as fence edges / nodes, lift lines and markers as lift edges / nodes");
            s_Check(!DeleteAllRules.IsNetKind(CatalogKind.Run) && !DeleteAllRules.BuildingKindOf(CatalogKind.Run, out DeleteKind _), "DA-6c", "Run is an area kind");
            s_Check(!DeleteAllRules.IsNetKind(CatalogKind.Carrier) && !DeleteAllRules.BuildingKindOf(CatalogKind.Carrier, out DeleteKind _), "DA-6d", "Carrier is no kind");
            s_Check(Enum.GetValues(typeof(DeleteKind)).Length == DeleteAllRules.KindCount, "DA-6e", "KindCount == DeleteKind values");
            s_Check(DeleteAllRules.BuildingKindOf(CatalogKind.Depot, out DeleteKind depot) && depot == DeleteKind.Depots, "DA-6f", "a bus depot counts as a bus depot, in no lodge count");
            s_Check(DeleteAllRules.BuildingKindOf(CatalogKind.Operations, out DeleteKind operations) && operations == DeleteKind.Operations, "DA-6h",
                    "the grooming shed and the pump house have their own count");
            s_Check(DeleteAllRules.BuildingKindOf(CatalogKind.Cannon, out DeleteKind cannon) && cannon == DeleteKind.Operations, "DA-6i", "an avalanche cannon counts with them");
        }

        private static void SummaryLine()
        {
            string zero = DeleteAllRules.Summary(new int[DeleteAllRules.KindCount]);
            s_Check(zero.StartsWith("DeleteAll: done — 0 lift edges, 0 lift nodes, 0 stations", StringComparison.Ordinal) && zero.EndsWith("(deleted 0)", StringComparison.Ordinal),
                    "DA-7a", "zero line: " + zero);
            var c = new int[DeleteAllRules.KindCount];
            c[(int)DeleteKind.LiftEdges] = 12;
            c[(int)DeleteKind.Runs] = 5;
            c[(int)DeleteKind.SeasonPasses] = 300;
            c[(int)DeleteKind.KeptSharedNodes] = 1;
            string s = DeleteAllRules.Summary(c);
            s_Check(s.Contains("12 lift edges") && s.Contains("5 runs") && s.Contains("300 season passes removed") && s.Contains("1 shared nodes kept") &&
                    s.EndsWith("(deleted 17)", StringComparison.Ordinal), "DA-7b", "counts and total (passes / kept not deleted): " + s);
            s_Check(DeleteAllRules.Summary(null).EndsWith("(deleted 0)", StringComparison.Ordinal), "DA-7c", "null counts read as zero");
            var d = new int[DeleteAllRules.KindCount];
            d[(int)DeleteKind.Depots] = 2;
            string ds = DeleteAllRules.Summary(d);
            s_Check(ds.Contains("2 bus depots") && ds.EndsWith("(deleted 2)", StringComparison.Ordinal), "DA-7d", "depots are counted and removed: " + ds);
            var t = new int[DeleteAllRules.KindCount];
            t[(int)DeleteKind.Trails] = 3;
            string ts = DeleteAllRules.Summary(t);
            s_Check(ts.Contains(", 3 trails, ") && ts.EndsWith("(deleted 3)", StringComparison.Ordinal), "DA-7e", "1.1 trails are counted and deleted: " + ts);
            var o = new int[DeleteAllRules.KindCount];
            o[(int)DeleteKind.Operations] = 2;
            string os = DeleteAllRules.Summary(o);
            s_Check(os.EndsWith("2 operations buildings (deleted 2)", StringComparison.Ordinal), "DA-7f", "operations buildings are counted and deleted (last kind): " + os);
        }
    }
}
