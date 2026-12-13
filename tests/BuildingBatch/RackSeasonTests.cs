// RackSeasonRules: the summer ski racks (SkiRackSeasonSystem). Test groups:
// - RS1: the loaded rack prefabs by frame (A-frame, wall); the empty racks and other names are None
// - RS2: the empty rack prefab of each frame
// - RS3: the season of a rack in a ski area, and of one in no area (the whole resort)
// - RS4: LoadedNames covers every stem and color once, and every name has a frame
// - RS5: the mirror gate: every loaded rack object prefab in gamedata-mirror has a frame and a name in LoadedNames, and both empty racks
//        ship as object prefabs with a mesh row
// Oracles are literal values.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.RackSeasonRules;

namespace BuildingBatch
{
    internal static class RackSeasonTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            // RS1: frames by name
            check(R.KindOf("SkiDressSkiRack_Red") == RackKind.AFrame && R.KindOf("SkiDressSkiRackV2_Blue") == RackKind.AFrame &&
                  R.KindOf("SkiDressSkiRackV3_Green") == RackKind.AFrame, "RS1", "the three A-frame loadouts are A-frames");
            check(R.KindOf("SkiDressSkiRackWall_Orange") == RackKind.Wall && R.KindOf("SkiDressSkiRackWallV2_Yellow") == RackKind.Wall,
                  "RS1b", "the two wall loadouts are wall racks");
            check(R.KindOf("SkiDressSkiRackEmpty") == RackKind.None && R.KindOf("SkiDressSkiRackWallEmpty") == RackKind.None &&
                  R.KindOf("SkiDressSkiRack") == RackKind.None && R.KindOf("SkiDressSkiRack_") == RackKind.None &&
                  R.KindOf("SkiDressAkja_Red") == RackKind.None && R.KindOf("SkiDressSkiRackB") == RackKind.None &&
                  R.KindOf("") == RackKind.None && R.KindOf(null) == RackKind.None, "RS1c",
                  "the empty racks, a stem without a color, the akja, a mesh name, empty and null: None");

            // RS2: the empty rack of each frame
            check(R.EmptyPrefab(RackKind.AFrame) == "SkiDressSkiRackEmpty" && R.EmptyPrefab(RackKind.Wall) == "SkiDressSkiRackWallEmpty" &&
                  R.EmptyPrefab(RackKind.None) == null, "RS2", "A-frame -> SkiDressSkiRackEmpty, wall -> SkiDressSkiRackWallEmpty, None -> null");

            // RS3: the season
            check(R.ShowEmpty(true, true, 3, 1) && !R.ShowEmpty(true, false, 3, 3), "RS3", "in an area: the area decides, whatever the resort");
            check(!R.ShowEmpty(false, false, 0, 0), "RS3b", "no area and no known area: loaded (the shipped look)");
            check(!R.ShowEmpty(false, false, 3, 2) && R.ShowEmpty(false, false, 3, 3), "RS3c",
                  "no area: empty only when every known area is off-season");

            // RS4: the names the system resolves
            string[] names = R.LoadedNames();
            var set = new HashSet<string>(names);
            bool framed = true;
            foreach (string n in names)
                framed &= R.KindOf(n) != RackKind.None;
            check(names.Length == 25 && set.Count == 25 && framed && set.Contains("SkiDressSkiRackWallV2_Yellow") &&
                  set.Contains("SkiDressSkiRack_Blue"), "RS4", $"25 distinct loaded names (5 stems x 5 colors), each with a frame (got {names.Length})");

            // RS5: the mirror
            string root = Path.Combine("gamedata-mirror", "ImportedData");
            if (!Directory.Exists(root))
            {
                check(false, "RS5", "gamedata-mirror/ImportedData not found");
                return;
            }
            int loaded = 0;
            bool allKnown = true;
            var bad = new List<string>();
            foreach (string d in Directory.GetDirectories(root, "SkiDressSkiRack*"))
            {
                string n = Path.GetFileName(d);
                if (n == R.EmptyAFrame || n == R.EmptyWall || n.EndsWith("B", StringComparison.Ordinal))
                    continue;
                loaded++;
                if (R.KindOf(n) == RackKind.None || !set.Contains(n))
                {
                    allKnown = false;
                    bad.Add(n);
                }
            }
            // 14 shipped: A-frame 4 colors, V2 4, V3 3, wall 1, wall V2 2 (a new color variant raises it)
            check(loaded == 14 && allKnown, "RS5", $"every loaded rack object prefab in the mirror has a frame and is resolved ({loaded} of 14; " +
                  $"unknown: {string.Join(", ", bad)})");
            foreach (string e in new[] { R.EmptyAFrame, R.EmptyWall })
            {
                string pf = Path.Combine(root, e, e + ".Prefab");
                bool ok = File.Exists(pf) && File.Exists(pf + ".cid");
                if (ok)
                {
                    string text = File.ReadAllText(pf);
                    ok = text.Contains("Game.Prefabs.StaticObjectPrefab, Game") && text.Contains($"\"name\": \"{e}\"") &&
                         Regex.IsMatch(text, "\"m_Mesh\": \\$fstrref:\"CID:[0-9a-f]{32}\"");
                }
                check(ok, "RS5b", $"{e}: a StaticObjectPrefab with a .cid and a resolved mesh row in the mirror");
            }
        }
    }
}
