// SeasonDressRules: the season dress (SkiSeasonDressSystem: the held roof snow) and the prefab rows an old building lacks
// (SubObjectRetrofitSystem). Test groups:
// - SD1: the season of a building in a ski area, in no area (the whole resort), and while nothing is known (the weather); the load
//        waits for the areas' seasons before it decides (SD1d-f), and only simulated passes count toward the cap (SD1g)
// - SD2: the snow gate of a prop: requires, forbids, neither (other bits alone are not snow)
// - SD3: the held roof snow: raised to HoldSnow, never lowered, the flag turning on; HoldSnow survives one WetnessSystem tick at 50 C
// - SD9: a mismatch (a prop the flag of now would not place) and the ask once per flag state
// - SD4: the rows that always spawn (probability 100, no group, the building's frame, no requirement, no edge placement, a placeable
//        variant: the trash bins only with a GarbageProducer)
// - SD5: missing rows: the back roof light on an old gondola base, a variant matched to its placeholder, a variant placed by a direct
//        row (the school's WallLight03), two lamps on one spot, the plan tolerance, a building with every row, the tram base's moved
//        cabins and carriages (matched by prefab, SD5j-m), the gondola base's nine roof lamps (SD5n)
// - SD10: our prefabs only (a vanilla building linked to the resort is not ours)
// - SD11: patio furniture all year (parasols and deck chairs on our buildings in winter are intended, never a defect): the
//        props that stay out, the row's place in the forbid-snow group, the game's check on our building and on a vanilla building with
//        and without snow (the heaters still follow the snow), the one rebuild per load for a bare deck, the wiring
// - SD6: the building frame (a turned building: the world place of a row maps back to its row)
// - SD7: the mirror gate: the gondola base ships the back roof light row (RoofLightRandom01 at (-5.325, 14.98), probability 100, group 0),
//        and the Grand lodge's parasol and deck chair rows are the vanilla Parasol / DeckChair placeholders the patio patch keeps out
// - SD8: the wiring: both systems at Modification1 in Mod.cs, the dress writes the roof snow (never Deleted, never Hidden), the season
//        comes from OffSeasonStaffSystem.IsInSeason, the old delete and hide systems are gone, the retrofit filters our prefabs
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
            check(D.HoldWinterDress(true, true, true, 0) && !D.HoldWinterDress(true, true, false, 3), "SD1",
                  "in an area: the area decides, whatever the resort (in season: held snowy; off-season: the weather)");
            check(!D.HoldWinterDress(true, false, false, 3) && !D.HoldWinterDress(true, false, true, 3), "SD1b",
                  "in an area whose season is not known yet: the weather (nothing held)");
            check(D.HoldWinterDress(false, false, false, 1) && !D.HoldWinterDress(false, false, false, 0), "SD1c",
                  "no area: held while any known area is in season; none in season (or nothing known): the weather");
            // SD1d: at a load nothing is decided before the season is known (no summer dress, then winter seconds later)
            check(!D.Decides(true, false, 1, false) && D.Decides(true, true, 1, false) && D.Decides(true, false, 1, true), "SD1d",
                  "in an area: no decision while its season is unknown; once known it decides; after the wait cap it falls back to the weather");
            check(!D.Decides(false, false, 1, false) && D.Decides(false, false, 0, false) && D.Decides(false, false, 2, true), "SD1e",
                  "no area: waits while any linked area is unknown; none unknown (or no area at all) decides; the cap ends the wait");
            check(D.SeasonWaitPasses * 32 >= 1800 && D.SeasonWaitPasses * 32 <= 7200, "SD1f",
                  $"the wait cap is 30 s to 2 min at 60 fps ({D.SeasonWaitPasses} passes of 32 frames)");
            // SD1g: the wait counts only passes the simulation ran through: a pause after the load never ends it
            int passes = 0;
            bool have = false;
            uint last = 0, sim = 5000;
            for (int i = 0; i < 10 * D.SeasonWaitPasses; i++)   // a long pause: the frame stands still
            {
                if (D.WaitPassCounts(have, last, sim))
                    passes++;
                last = sim;
                have = true;
            }
            int paused = passes;
            for (int i = 0; i < D.SeasonWaitPasses + 1; i++)   // unpaused: the frame moves every pass
            {
                sim += 32;
                if (D.WaitPassCounts(have, last, sim))
                    passes++;
                last = sim;
            }
            check(paused == 0 && passes == D.SeasonWaitPasses + 1 && !D.WaitPassCounts(false, 0, 99), "SD1g",
                  $"a pause of {10 * D.SeasonWaitPasses} passes counts nothing ({paused}); running passes count ({passes}); the first pass of a load only records the frame");

            // SD2: the snow gate
            check(D.SnowFlag == 4, "SD2", "the Snow bit is ObjectRequirementFlags.Snow = 4 (1.7.0f1)");
            check(D.SnowGate(4, 0) == 1 && D.SnowGate(0, 4) == -1 && D.SnowGate(4 | 1, 0x10) == 1 && D.SnowGate(0x10, 4 | 2) == -1, "SD2b",
                  "requires snow: +1 (the gas heaters, a loaded rack); forbids it: -1 (parasols, deck chairs, an empty rack)");
            check(D.SnowGate(0, 0) == 0 && D.SnowGate(1 | 2 | 8 | 0x10 | 0x20 | 0x40, 1 | 2 | 8) == 0 && D.SnowGate(4, 4) == 0, "SD2c",
                  "no snow bit (renter, children, teens, wealth, dogs, homeless alone): 0; both bits (never placed): 0");

            // SD3: the held roof snow
            check(D.GameSnowLimit == 15 && D.HoldSnow == 30, "SD3", "the game's limit 15 (WetnessSystem.SNOW_REQUIREMENT_LIMIT), the hold 30");
            int h = D.Held(0, out bool on0);
            int hk = D.Held(14, out bool on14);
            int hs = D.Held(15, out bool on15);
            int hw = D.Held(200, out bool on200);
            check(h == 30 && on0 && hk == 30 && on14, "SD3b", $"a bare roof (0, 14) is raised to 30 and the flag turns on (got {h}/{on0}, {hk}/{on14})");
            check(hs == 30 && !on15 && hw == 200 && !on200, "SD3c", $"a roof already snowy (15, 200) keeps its flag; 200 is never lowered (got {hs}/{on15}, {hw}/{on200})");
            check(D.Held(-5, out bool _) == 30 && D.Held(400, out bool _) == 255, "SD3d", "out of range values clamp to 0..255 first");
            // the worst dry tick: ceil(255 x 0.001 x 50) = 13 (WetnessSystem.cs:75, :182), one tick between two passes
            check(D.HoldSnow - (int)Math.Ceiling(255 * 0.001 * 50) >= D.GameSnowLimit && D.SnowFlagOn(D.GameSnowLimit) && !D.SnowFlagOn(D.GameSnowLimit - 1),
                  "SD3e", "one tick on a 50 C dry day leaves 17: the flag never drops between two passes");

            // SD9: mismatch and the ask once per flag state
            check(D.Mismatch(-1, true) && D.Mismatch(1, false) && !D.Mismatch(-1, false) && !D.Mismatch(1, true) && !D.Mismatch(0, true) &&
                  !D.Mismatch(0, false), "SD9", "a parasol with snow, a loaded rack without: mismatch; a matching or ungated prop: none");
            check(D.AskAgain(false, false, true) && D.AskAgain(true, false, true) && !D.AskAgain(true, true, true) && !D.AskAgain(true, false, false),
                  "SD9b", "first mismatch: ask; the flag changed since the ask: ask again; the same flag: never again (no loop)");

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
            var bins = lamp;
            bins.Gate = D.RowGate.Garbage;
            var never = lamp;
            never.Gate = D.RowGate.Never;
            check(!D.AlwaysSpawns(bins, false) && D.AlwaysSpawns(bins, true) && !D.AlwaysSpawns(never, true) && D.AlwaysSpawns(lamp, false), "SD4d",
                  "trash bins (garbage-only variants) count only on a building with a GarbageProducer; a row with no placeable variant never");
            check(D.GateOf(true, true) == D.RowGate.Any && D.GateOf(false, true) == D.RowGate.Garbage && D.GateOf(false, false) == D.RowGate.Never,
                  "SD4e", "a free variant: Any; only garbage variants: Garbage; none placeable: Never");

            // SD5: missing rows (a gondola base built before its back roof light row)
            var rows = new List<D.Row>
            {
                new D.Row { Key = 1, Xz = new float2(4f, -12f), Probability = 100 },      // the door light
                new D.Row { Key = 2, Xz = new float2(0f, 3f), Probability = 100 },        // a bench
                lamp,                                                                       // the back roof light (r136)
                chance,                                                                     // a chance row
            };
            var old = new List<D.Have>
            {
                new D.Have { Key = 1, Alt = D.NoKey, Xz = new float2(4.05f, -11.9f) },
                new D.Have { Key = 2, Alt = D.NoKey, Xz = new float2(0f, 3f) },
            };
            var missing = new List<int>();
            int n = D.MissingRows(rows, old, missing);
            check(n == 1 && missing.Count == 1 && missing[0] == 2, "SD5", $"an old gondola base lacks only the back roof light (row 2): got {n} [{string.Join(",", missing)}]");
            var rebuilt = new List<D.Have>(old) { new D.Have { Key = 70, Alt = 7, Xz = new float2(-5f, 14.98f) } };   // a variant of the placeholder row 7
            check(D.MissingRows(rows, rebuilt) == 0, "SD5b", "after the rebuild: nothing missing (the next load asks nothing)");
            var far = new List<D.Have>(old) { new D.Have { Key = 7, Alt = D.NoKey, Xz = new float2(-5f, 14.98f + D.MatchToleranceM + 0.1f) } };
            var near = new List<D.Have>(old) { new D.Have { Key = 7, Alt = D.NoKey, Xz = new float2(-5f + D.MatchToleranceM * 0.9f, 14.98f) } };
            check(D.MissingRows(rows, far) == 1 && D.MissingRows(rows, near) == 0, "SD5c",
                  $"a sub-object of the row's prefab counts within {D.MatchToleranceM} m in plan, not beyond");
            var twoRows = new List<D.Row> { lamp, lamp };
            var oneLamp = new List<D.Have> { new D.Have { Key = 7, Alt = D.NoKey, Xz = lamp.Xz } };
            check(D.MissingRows(twoRows, oneLamp) == 1, "SD5d", "two lamp rows on one spot need two lamps (each sub-object answers one row)");
            var wrongKey = new List<D.Have> { new D.Have { Key = 8, Alt = D.NoKey, Xz = lamp.Xz } };
            check(D.MissingRows(new List<D.Row> { lamp }, wrongKey) == 1, "SD5e", "another prefab on the row's spot does not count");
            // the school: WallLight03 (key 31) is a direct row and also a variant of its WallLight placeholder rows (key 30)
            var school = new List<D.Row>
            {
                new D.Row { Key = 31, Xz = new float2(0.4f, 16f), Probability = 100 },
                new D.Row { Key = 30, Xz = new float2(-6.5f, 17f), Probability = 100 },
            };
            var schoolHas = new List<D.Have>
            {
                new D.Have { Key = 31, Alt = 30, Xz = new float2(0.4f, 16f) },     // placed by the direct row, keyed to its placeholder too
                new D.Have { Key = 32, Alt = 30, Xz = new float2(-6.5f, 17f) },    // another variant placed by the placeholder row
            };
            check(D.MissingRows(school, schoolHas) == 0, "SD5h",
                  "a variant placed by a direct row answers the direct row (the school's WallLight03 asked every load before)");
            var trash = new D.Row { Key = 40, Xz = new float2(-2.7f, 5.6f), Probability = 100, Gate = D.RowGate.Garbage };
            check(D.MissingRows(new List<D.Row> { trash }, null, null, false) == 0 && D.MissingRows(new List<D.Row> { trash }, null, null, true) == 1,
                  "SD5i", "a station without garbage lacks no trash bin; one with a GarbageProducer does");
            check(D.MissingRows(null, old) == 0 && D.MissingRows(rows, null) == 3, "SD5f",
                  "no rows: nothing missing; no sub-objects: every always row missing (3 of 4, the chance row aside)");
            // SD5j: the tram base hosts two cabins and two carriages as rows; the shuttle moves them along the rope
            var tram = new List<D.Row>
            {
                new D.Row { Key = 50, Xz = new float2(9.5f, -5.5f), Probability = 100, Mover = true },    // SkiTramCabin
                new D.Row { Key = 50, Xz = new float2(-1.5f, -5.5f), Probability = 100, Mover = true },
                new D.Row { Key = 51, Xz = new float2(9.5f, -5.5f), Probability = 100, Mover = true },    // SkiTramCarriage
                new D.Row { Key = 51, Xz = new float2(-1.5f, -5.5f), Probability = 100, Mover = true },
            };
            var moved = new List<D.Have>
            {
                new D.Have { Key = 50, Alt = D.NoKey, Xz = new float2(40f, 310f) },     // cabin A up the rope
                new D.Have { Key = 50, Alt = D.NoKey, Xz = new float2(-30f, 650f) },    // cabin B at the top
                new D.Have { Key = 51, Alt = D.NoKey, Xz = new float2(40f, 310f) },
                new D.Have { Key = 51, Alt = D.NoKey, Xz = new float2(-30f, 650f) },
            };
            // SD5n: the gondola base's nine RoofLightRandom01 rows (key 9; the real places), each lamp a variant keyed to the placeholder
            var gondola = new List<D.Row>();
            foreach (float2 p in new[] { new float2(-7.2f, 6.4f), new float2(-5.15f, -5.5f), new float2(-5.15f, 0.7f), new float2(-5.15f, 6.4f),
                                         new float2(7.2f, 6.4f), new float2(5.15f, -5.5f), new float2(5.15f, 0.7f), new float2(5.15f, 6.4f),
                                         new float2(-5f, 14.98f) })
                gondola.Add(new D.Row { Key = 9, Xz = p, Probability = 100 });
            var lamps = new List<D.Have>();
            foreach (D.Row r in gondola)
                lamps.Add(new D.Have { Key = 94, Alt = 9, Xz = r.Xz + new float2(0.01f, 0.02f) });   // RoofLight04 where the game put it
            var gondolaMissing = new List<int>();
            check(D.MissingRows(gondola, lamps) == 0 && D.MissingRows(gondola, lamps.GetRange(0, 8), gondolaMissing) == 1 && gondolaMissing[0] == 8,
                  "SD5n", "a rebuilt gondola base (RoofLight04 on all nine rows) lacks nothing; an old one (eight lamps) lacks only the back light at (-5, 14.98)");
            check(D.MissingRows(tram, moved) == 0, "SD5j", "a tram base whose cabins and carriages the shuttle moved reports nothing missing");
            check(D.MissingRows(tram, moved.GetRange(1, 3)) == 1 && D.MissingRows(tram, null) == 4, "SD5k",
                  "a tram base that really lacks a cabin still reports it (two cabin rows need two cabins; none: all 4)");
            var fixedRow = tram[0];
            fixedRow.Mover = false;
            check(D.MissingRows(new List<D.Row> { fixedRow }, moved) == 1, "SD5l", "a non-mover row still matches by place (a fixed lamp)");
            check(D.IsMoverPrefab("SkiTramCabin") && D.IsMoverPrefab("SkiTramCarriage") && D.IsMoverPrefab("SkiGondolaCabin8") &&
                  D.IsMoverPrefab("SkiLiftChair4Grip") && !D.IsMoverPrefab("RoofLightRandom01") && !D.IsMoverPrefab("SkiTramBaseStationBuilding") &&
                  !D.IsMoverPrefab(null), "SD5m", "carriers and grips of every lift type are mover prefabs; a lamp, a station and null are not");
            var nan = lamp;
            nan.Xz = new float2(float.NaN, 0f);
            check(D.MissingRows(new List<D.Row> { nan }, null) == 0, "SD5g", "a row with no finite place is skipped");

            // SD10: our prefabs only
            check(D.IsOwnPrefab("SkiLodgeHut") && D.IsOwnPrefab("SkiGondolaBaseStationBuilding") && !D.IsOwnPrefab("CCP6_CommercialHighSignature01") &&
                  !D.IsOwnPrefab("skiLodge") && !D.IsOwnPrefab("") && !D.IsOwnPrefab(null), "SD10",
                  "Ski* prefabs are ours; a vanilla signature building, a lower-case name, empty and null are not");
            OwnNames(check);

            // SD6: the building frame
            float3 pos = new float3(1200f, 340f, -800f);
            quaternion rot = quaternion.RotateY(math.radians(130f));
            float3 world = pos + math.mul(rot, new float3(-5f, 2.8f, 14.98f));
            float2 back = D.LocalXz(world, pos, rot);
            check(math.distance(back, new float2(-5f, 14.98f)) < 1e-3f, "SD6", $"a building turned 130 degrees: the lamp maps back to (-5, 14.98), got ({back.x:F3}, {back.y:F3})");

            Patio(check);
            Mirror(check);
            Wiring(check);
        }

        /// <summary>SD11: patio furniture all year on our buildings. Critic rule: winter patio furniture is intended (the lunch decks).</summary>
        private static void Patio(Func<bool, string, string, bool> check)
        {
            check(D.AllYear(-1, false) && !D.AllYear(-1, true) && !D.AllYear(1, false) && !D.AllYear(0, false), "SD11",
                  "a snow-forbidding prop stays out all year (a parasol, a deck chair); an empty rack twin keeps its forbid (the rack swap), a heater " +
                  "and a table are not touched");
            check(D.GroupEnd(new List<int> { 0, 1, 1, 2 }, 1) == 3 && D.GroupEnd(new List<int> { 0, 1, 1, 2 }, 0) == 1 &&
                  D.GroupEnd(new List<int> { 0, 1, 1, 2 }, 3) == 4 && D.GroupEnd(new List<int> { 5 }, 0) == 1, "SD11b",
                  "the new row goes after the last consecutive row of the forbid-snow row's group");

            const int Snow = D.SnowFlag, Ours = 7, Theme = 99;
            var flagRow = new D.ReqRow { Forbid = Snow, Group = 0 };
            var parasol = new List<D.ReqRow> { flagRow };
            var patched = new List<D.ReqRow> { flagRow, new D.ReqRow { Requirement = Ours, Group = 0 } };
            var ours = new HashSet<int> { Ours, Theme };
            var vanilla = new HashSet<int> { Theme };
            check(!D.RowsPass(parasol, Snow, ours) && D.RowsPass(parasol, 0, ours), "SD11c",
                  "unpatched (the shipped 1.0 look): the game takes the parasol away from a snowy roof, places it on a dry one");
            check(D.RowsPass(patched, Snow, ours) && D.RowsPass(patched, 0, ours), "SD11d",
                  "patched, on our building (it names itself with its SelectOnly row): the parasol stands with snow and without");
            check(!D.RowsPass(patched, Snow, vanilla) && D.RowsPass(patched, 0, vanilla), "SD11e",
                  "patched, on a vanilla building (it never names our prefab): the parasol still goes away in snow, vanilla keeps its look");

            var twoGroups = new List<D.ReqRow> { flagRow, new D.ReqRow { Requirement = Ours, Group = 0 }, new D.ReqRow { Requirement = Theme, Group = 1 } };
            var appended = new List<D.ReqRow> { flagRow, new D.ReqRow { Requirement = Theme, Group = 1 }, new D.ReqRow { Requirement = Ours, Group = 0 } };
            check(D.RowsPass(twoGroups, Snow, ours) && !D.RowsPass(appended, Snow, ours), "SD11f",
                  "with a second group the row must sit inside the forbid-snow group (GroupEnd); appended after the other group it would " +
                  "start a group of its own and the snowy parasol would still fail");

            var heater = new List<D.ReqRow> { new D.ReqRow { Require = Snow, Group = 0 } };
            var selectOnly = new List<D.ReqRow> { new D.ReqRow { Requirement = Ours, Group = 3, SelectOnly = true }, new D.ReqRow { Require = Snow, Group = 0 } };
            check(D.RowsPass(heater, Snow, ours) && !D.RowsPass(heater, 0, ours) && !D.RowsPass(selectOnly, 0, ours), "SD11g",
                  "the gas heaters still follow the snow (out in winter, in in summer); a SelectOnly row never passes a check by itself");

            check(D.PatioRestore(true, 0, false) && !D.PatioRestore(true, 0, true) && !D.PatioRestore(true, 4, false) && !D.PatioRestore(false, 0, false),
                  "SD11h", "a deck the snow left bare (an old save) gets one rebuild per load; a deck with furniture, a second ask, a building " +
                  "without patio rows get none");

            string sys = Read("mod/SkiResortMod/Systems/SkiSeasonDressSystem.cs");
            string rules = Read("mod/SkiResortMod/Systems/SeasonDressRules.cs");
            check(sys != null && rules != null && sys.Contains("PatchPatio();") && sys.Contains("UnpatchPatio();") &&
                  sys.Contains("new ObjectRequirementElement(buildingPrefab, maxGroup + 1, ObjectRequirementType.SelectOnly)") &&
                  sys.Contains("SeasonDressRules.GroupEnd(groups, at)") && sys.Contains("SeasonDressRules.IsOwnPrefab(pb.name)") &&
                  sys.Contains(PatioRule) && rules.Contains(PatioRule), "SD11i",
                  "the wiring: the patio patch at each game load on our building prefabs only, taken back out of game mode, and the rule " +
                  "(winter patio furniture is intended) in both file headers");
        }

        /// <summary>The rule both season-dress headers state, so a reviewer of a winter shot does not flag the deck furniture.</summary>
        private const string PatioRule = "// Patio furniture stays out all year on purpose: guests eat lunch on the decks in winter";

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
                ok = row.Contains("\"x\": -5.325,") && row.Contains("\"z\": 14.98") && row.Contains("\"m_GroupIndex\": 0") && row.Contains("\"m_Probability\": 100");
                at = text.IndexOf("\"m_Object\": $fstrref:\"UnityGUID:b0ea4a4915b28f14a826bb809e02db7a\"", at + 1, StringComparison.Ordinal);
            }
            check(ok, "SD7", "the gondola base ships the back roof light row (RoofLightRandom01 at (-5.325, 14.98), group 0, probability 100)");

            string lodge = Path.Combine(root, "SkiLodgeGrand", "SkiLodgeGrand.Prefab");
            if (!File.Exists(lodge))
            {
                check(false, "SD7b", lodge + " not found");
                return;
            }
            string l = File.ReadAllText(lodge, Encoding.UTF8);
            int parasols = Count(l, "UnityGUID:b7e2343f"), chairs = Count(l, "UnityGUID:63c46490"), heaters = Count(l, "UnityGUID:0bbcb062");
            check(parasols == 9 && chairs == 11 && heaters == 3, "SD7b",
                  $"the Grand lodge rows: 9 parasols and 11 deck chairs (out all year), 3 gas heaters (placed with the snow); got {parasols}, {chairs}, {heaters}");
        }

        /// <summary>SD10b: every shipped prefab name is one IsOwnPrefab accepts (tools/shipped-prefabs.json).</summary>
        private static void OwnNames(Func<bool, string, string, bool> check)
        {
            string path = Path.Combine("tools", "shipped-prefabs.json");
            if (!File.Exists(path))
            {
                check(false, "SD10b", path + " not found");
                return;
            }
            string text = File.ReadAllText(path, Encoding.UTF8);
            int total = 0;
            var bad = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "\"name\":\\s*\"([^\"]+)\""))
            {
                total++;
                if (!D.IsOwnPrefab(m.Groups[1].Value))
                    bad.Add(m.Groups[1].Value);
            }
            check(total >= 300 && bad.Count == 0, "SD10b", $"every shipped prefab name is ours by IsOwnPrefab ({total} names; not: {string.Join(", ", bad)})");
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
            string sys = Read("mod/SkiResortMod/Systems/SkiSeasonDressSystem.cs");
            string retro = Read("mod/SkiResortMod/Systems/SubObjectRetrofitSystem.cs");
            if (mod == null || sys == null || retro == null)
            {
                check(false, "SD8", "Mod.cs, SkiSeasonDressSystem.cs or SubObjectRetrofitSystem.cs not found");
                return;
            }
            check(mod.Contains("updateSystem.UpdateAt<SubObjectRetrofitSystem>(SystemUpdatePhase.Modification1);") &&
                  mod.Contains("updateSystem.UpdateAt<SkiSeasonDressSystem>(SystemUpdatePhase.Modification1);") &&
                  !mod.Contains("SkiSummerFurnitureSystem") && !mod.Contains("SkiRackSeasonSystem") &&
                  !File.Exists("mod/SkiResortMod/Systems/SkiSummerFurnitureSystem.cs") && !File.Exists("mod/SkiResortMod/Systems/SkiRackSeasonSystem.cs"),
                  "SD8", "both systems run at Modification1 (before SubObjectSystem at 2B); the delete and the Hidden swap systems are gone");
            check(sys.Contains("SeasonDressRules.Held(surface.m_AccumulatedSnow, out turnsOn)") && sys.Contains("EntityManager.SetComponentData(b, surface);") &&
                  sys.Contains("m_OffSeason.IsInSeason(") && !sys.Contains("AddComponent<Deleted>") && !sys.Contains("AddComponent<Hidden>"), "SD8b",
                  "the dress holds the roof snow the game's rule reads, takes the season from OffSeasonStaffSystem, and never deletes or hides " +
                  "(the game re-creates a deleted prop; SubObjectHiddenSystem strips Hidden from owned objects)");
            check(retro.Contains("SeasonDressRules.MissingRows(rows.Rows, m_Have, m_Missing, garbage)") && retro.Contains("SubObjectRebuild.Ask(EntityManager, m_EventArchetype, b);") &&
                  sys.Contains("SubObjectRebuild.Ask(events, m_EventArchetype, b);") && sys.Contains("m_EventBarrier.CreateCommandBuffer()") && sys.Contains("World.GetOrCreateSystemManaged<ModificationBarrier1>()") && !sys.Contains("EndFrameBarrier>()") &&
                  (Read("mod/SkiResortMod/Systems/SubObjectRebuild.cs") ?? "").Contains("new SubObjectsUpdated(owner)") && retro.Contains("SeasonDressRules.IsOwnPrefab(pb.name)") &&
                  retro.Contains("SkiSyncCatalog.VariantPlaceable("), "SD8c",
                  "both systems ask the game for the rebuild with a SubObjectsUpdated event (the dress through a ModificationBarrier1 buffer, which is open in Modification1; EndFrameBarrier throws there); the retrofit looks at our prefabs only and models the bins");
            check(sys.Contains("buf.Add(new ObjectRequirementElement(require, forbid, buf.Length));") && sys.Contains("RackSeasonRules.TwinsToAdd(rackRows, add)") &&
                  sys.Contains("UnpatchRacks();"), "SD8d",
                  "the racks get the WeatherObject idiom's requirement row and their empty twins, taken back out of game mode");
        }

        private static string Read(string rel)
        {
            return File.Exists(rel) ? File.ReadAllText(rel, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }
    }
}
