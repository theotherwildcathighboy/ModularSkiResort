// SeasonDressRules (r152): the summer furniture of the season (SkiSummerFurnitureSystem) and the prefab rows an old building lacks
// (SubObjectRetrofitSystem). Test groups:
// - SD1: the season of a building in a ski area, in no area (the whole resort), and while nothing is known (the game's own snow rule)
// - SD2: summer-only props: the game's Snow bit in the forbid flags, other bits not
// - SD3: a rebuild out of season: after a put-away, once per load for a building with summer rows, never twice
// - SD4: the rows that always spawn (probability 100, no group, the building's frame, no requirement, no edge placement)
// - SD5: missing rows: the r136 back roof light on an old gondola base, a variant matched to its placeholder, two lamps on one spot,
//        the plan tolerance, a building with every row
// - SD6: the building frame (a turned building: the world place of a row maps back to its row)
// - SD7: the mirror gate: the gondola base ships the back roof light row (RoofLightRandom01 at (-5, 14.98), probability 100, group 0),
//        and the Grand lodge's parasol and deck chair rows are the vanilla Parasol / DeckChair placeholders the rule puts away
// - SD8: the wiring: both systems at Modification1 in Mod.cs, the furniture rule reads the game's forbid flags, and the season comes from
//        OffSeasonStaffSystem.IsInSeason
// Oracles are literal values.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;
using D = SkiResortMod.Systems.SeasonDressRules;

namespace BuildingBatch
{
    internal static class SeasonDressTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            // SD1: the season
            check(D.StoreSummerFurniture(true, true, true, 0) && !D.StoreSummerFurniture(true, true, false, 3), "SD1",
                  "in an area: the area decides, whatever the resort (in season: put away; off-season: shown)");
            check(!D.StoreSummerFurniture(true, false, false, 3) && !D.StoreSummerFurniture(true, false, true, 3), "SD1b",
                  "in an area whose season is not known yet: the game's own rule (nothing put away)");
            check(D.StoreSummerFurniture(false, false, false, 1) && !D.StoreSummerFurniture(false, false, false, 0), "SD1c",
                  "no area: put away while any known area is in season; none in season (or nothing known): shown");

            // SD2: summer-only props
            check(D.SnowFlag == 4, "SD2", "the Snow bit is ObjectRequirementFlags.Snow = 4 (1.7.0f1)");
            check(D.IsSummerOnly(4) && D.IsSummerOnly(4 | 1 | 0x10) && !D.IsSummerOnly(0) && !D.IsSummerOnly(1 | 2 | 8 | 0x10 | 0x20 | 0x40),
                  "SD2b", "forbids snow: summer-only; renter, children, teens, wealth, dogs, homeless alone: not");

            // SD3: the rebuild out of season
            check(D.AskRebuildOnShow(true, true, true) && D.AskRebuildOnShow(true, false, false), "SD3",
                  "props put away this load: one rebuild when the season ends (whatever the first look did)");
            check(D.AskRebuildOnShow(false, false, true) && !D.AskRebuildOnShow(false, true, true), "SD3b",
                  "the first look out of season after a load asks once for a building with summer rows (a save made in season holds none)");
            check(!D.AskRebuildOnShow(false, false, false), "SD3c", "a building without summer rows that was never put away: no rebuild");

            // SD4: rows that always spawn
            var lamp = new D.Row { Key = 7, Xz = new float2(-5f, 14.98f), Probability = 100, Group = 0, Parent = 0 };
            check(D.AlwaysSpawns(lamp), "SD4", "probability 100, no group, the building's mesh, no requirement: always spawns");
            var lot = lamp;
            lot.Parent = -1;
            check(D.AlwaysSpawns(lot), "SD4b", "a row on the lot (parent -1) always spawns");
            var chance = lamp;
            chance.Probability = 60;
            var grouped = lamp;
            grouped.Group = 2;
            var mesh2 = lamp;
            mesh2.Parent = 3;
            var weather = lamp;
            weather.Conditional = true;
            var net = lamp;
            net.Placement = true;
            check(!D.AlwaysSpawns(chance) && !D.AlwaysSpawns(grouped) && !D.AlwaysSpawns(mesh2) && !D.AlwaysSpawns(weather) && !D.AlwaysSpawns(net),
                  "SD4c", "a chance row, a random group, another mesh, a requirement (snow, wealth, theme), an edge placement: may rightly be absent");

            // SD5: missing rows (the gondola base of the r150 check: built before r136, the back roof light row added since)
            var rows = new List<D.Row>
            {
                new D.Row { Key = 1, Xz = new float2(4f, -12f), Probability = 100 },      // the door light
                new D.Row { Key = 2, Xz = new float2(0f, 3f), Probability = 100 },        // a bench
                lamp,                                                                       // the back roof light (r136)
                chance,                                                                     // a chance row
            };
            var old = new List<D.Have>
            {
                new D.Have { Key = 1, Xz = new float2(4.05f, -11.9f) },
                new D.Have { Key = 2, Xz = new float2(0f, 3f) },
            };
            var missing = new List<int>();
            int n = D.MissingRows(rows, old, missing);
            check(n == 1 && missing.Count == 1 && missing[0] == 2, "SD5", $"an old gondola base lacks only the back roof light (row 2): got {n} [{string.Join(",", missing)}]");
            var rebuilt = new List<D.Have>(old) { new D.Have { Key = 7, Xz = new float2(-5f, 14.98f) } };
            check(D.MissingRows(rows, rebuilt) == 0, "SD5b", "after the rebuild: nothing missing (the next load asks nothing)");
            var far = new List<D.Have>(old) { new D.Have { Key = 7, Xz = new float2(-5f, 14.98f + D.MatchToleranceM + 0.1f) } };
            var near = new List<D.Have>(old) { new D.Have { Key = 7, Xz = new float2(-5f + D.MatchToleranceM * 0.9f, 14.98f) } };
            check(D.MissingRows(rows, far) == 1 && D.MissingRows(rows, near) == 0, "SD5c",
                  $"a sub-object of the row's prefab counts within {D.MatchToleranceM} m in plan, not beyond");
            var twoRows = new List<D.Row> { lamp, lamp };
            var oneLamp = new List<D.Have> { new D.Have { Key = 7, Xz = lamp.Xz } };
            check(D.MissingRows(twoRows, oneLamp) == 1, "SD5d", "two lamp rows on one spot need two lamps (each sub-object answers one row)");
            var wrongKey = new List<D.Have> { new D.Have { Key = 8, Xz = lamp.Xz } };
            check(D.MissingRows(new List<D.Row> { lamp }, wrongKey) == 1, "SD5e", "another prefab on the row's spot does not count");
            check(D.MissingRows(null, old) == 0 && D.MissingRows(rows, null) == 3, "SD5f",
                  "no rows: nothing missing; no sub-objects: every always row missing (3 of 4, the chance row aside)");
            var nan = lamp;
            nan.Xz = new float2(float.NaN, 0f);
            check(D.MissingRows(new List<D.Row> { nan }, null) == 0, "SD5g", "a row with no finite place is skipped");

            // SD6: the building frame
            float3 pos = new float3(1200f, 340f, -800f);
            quaternion rot = quaternion.RotateY(math.radians(130f));
            float3 world = pos + math.mul(rot, new float3(-5f, 2.8f, 14.98f));
            float2 back = D.LocalXz(world, pos, rot);
            check(math.distance(back, new float2(-5f, 14.98f)) < 1e-3f, "SD6", $"a building turned 130 degrees: the lamp maps back to (-5, 14.98), got ({back.x:F3}, {back.y:F3})");

            Mirror(check);
            Wiring(check);
        }

        private static void Mirror(Func<bool, string, string, bool> check)
        {
            string root = Path.Combine("gamedata-mirror", "ImportedData");
            string station = Path.Combine(root, "SkiGondolaBaseStationBuilding", "SkiGondolaBaseStationBuilding.Prefab");
            if (!File.Exists(station))
            {
                check(false, "SD7", station + " not found");
                return;
            }
            string text = File.ReadAllText(station, Encoding.UTF8).Replace("\r\n", "\n");
            int at = text.IndexOf("\"m_Object\": $fstrref:\"UnityGUID:b0ea4a4915b28f14a826bb809e02db7a\"", StringComparison.Ordinal);
            bool ok = false;
            while (at >= 0 && !ok)
            {
                int end = text.IndexOf("\"m_Probability\"", at, StringComparison.Ordinal);
                string row = end > at ? text.Substring(at, Math.Min(text.Length - at, end - at + 24)) : string.Empty;
                ok = row.Contains("\"x\": -5,") && row.Contains("\"z\": 14.98") && row.Contains("\"m_GroupIndex\": 0") && row.Contains("\"m_Probability\": 100");
                at = text.IndexOf("\"m_Object\": $fstrref:\"UnityGUID:b0ea4a4915b28f14a826bb809e02db7a\"", at + 1, StringComparison.Ordinal);
            }
            check(ok, "SD7", "the gondola base ships the back roof light row (RoofLightRandom01 at (-5, 14.98), group 0, probability 100)");

            string lodge = Path.Combine(root, "SkiLodgeGrand", "SkiLodgeGrand.Prefab");
            if (!File.Exists(lodge))
            {
                check(false, "SD7b", lodge + " not found");
                return;
            }
            string l = File.ReadAllText(lodge, Encoding.UTF8);
            int parasols = Count(l, "UnityGUID:b7e2343f"), chairs = Count(l, "UnityGUID:63c46490"), heaters = Count(l, "UnityGUID:0bbcb062");
            check(parasols == 9 && chairs == 11 && heaters == 3, "SD7b",
                  $"the Grand lodge rows: 9 parasols and 11 deck chairs (put away in season), 3 gas heaters (kept); got {parasols}, {chairs}, {heaters}");
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + 1, StringComparison.Ordinal))
                n++;
            return n;
        }

        private static void Wiring(Func<bool, string, string, bool> check)
        {
            string mod = Read("mod/SkiResortMod/Mod.cs");
            string sys = Read("mod/SkiResortMod/Systems/SkiSummerFurnitureSystem.cs");
            string retro = Read("mod/SkiResortMod/Systems/SubObjectRetrofitSystem.cs");
            if (mod == null || sys == null || retro == null)
            {
                check(false, "SD8", "Mod.cs, SkiSummerFurnitureSystem.cs or SubObjectRetrofitSystem.cs not found");
                return;
            }
            check(mod.Contains("updateSystem.UpdateAt<SubObjectRetrofitSystem>(SystemUpdatePhase.Modification1);") &&
                  mod.Contains("updateSystem.UpdateAt<SkiSummerFurnitureSystem>(SystemUpdatePhase.Modification1);"), "SD8",
                  "both systems run at Modification1 (before SubObjectSystem at 2B and SubObjectReferencesSystem at 3)");
            check(sys.Contains("forbid |= (int)req[i].m_ForbidFlags;") && sys.Contains("SeasonDressRules.IsSummerOnly(forbid)") &&
                  sys.Contains("m_OffSeason.IsInSeason(") && sys.Contains("EntityManager.AddComponent<Deleted>(s);") &&
                  !sys.Contains("AddComponent<Hidden>"), "SD8b",
                  "the furniture rule reads the game's forbid flags, takes the season from OffSeasonStaffSystem, and deletes (never hides: " +
                  "SubObjectHiddenSystem strips Hidden from owned objects)");
            check(retro.Contains("SeasonDressRules.MissingRows(rows.Rows, m_Have, m_Missing)") && retro.Contains("new SubObjectsUpdated(building)") &&
                  sys.Contains("new SubObjectsUpdated(building)"), "SD8c", "both systems ask the game for the rebuild with a SubObjectsUpdated event");
        }

        private static string Read(string rel)
        {
            return File.Exists(rel) ? File.ReadAllText(rel, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }
    }
}
