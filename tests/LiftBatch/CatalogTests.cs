// CatalogTests - the pure prefab catalog SkiCatalog.cs (where-tags `catalog-...`, CT-1..CT-19, CT-17 = the grips and pivots, CT-18 = the rider
// datums derived from the chair / cabin generators, CT-19 = every rider inside its carrier's room). The tests cover:
// - row, name and station oracles as literals
// - the NAMES / BUILD-ITEMS blocks read as TEXT with tools/preflight.ps1 section 7's regex
// - catalog/carriers.json and gamedata-mirror drift
// - the resolver-lifetime decision table (NextAction)
// - the static sanity rules (CheckRows) on a hand-made twin.
// CT-4 is the FROZEN-NAME ORACLE: every name is a literal because names are save identity (PrefabSystem.Serialize writes type + name,
// PrefabSystem.cs:827-865). So a rename fails here first. EvenSpacingCount oracles follow SubObjectSystem.cs:1743.
// Not covered: the resolver's per-load + per-frame lifetime (SkiPrefabCatalogSystem.EnsureFresh) needs Game types (PrefabSystem,
// EntityManager). The smoke sheet's second load in one session proves it (two "PrefabCatalog [arm] load 1 / load 2" lines).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static LiftBatch.Tolerance;

namespace LiftBatch
{
    public static class CatalogTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            ProblemsEmpty();
            NameList();
            StationsPerType();
            FrozenNames();
            LiftRows();
            StationRows();
            BuildItems();
            NamesBlockText();
            BuildItemsBlockText();
            NextActionTable();
            CarriersJson();
            MirrorDrift();
            PendingTokens();
            ItemsPerType();
            Arithmetic();
            SanityTwin();
            GripRows();
            RiderDatums();
            RiderRooms();
        }

        private static bool Check(bool cond, string where, string msg)
        {
            return s_Check(cond, where, msg);
        }

        private static void Eq<T>(T expected, T actual, string where, string what)
        {
            Check(EqualityComparer<T>.Default.Equals(expected, actual), where, what + ": expected " + expected + ", got " + actual);
        }

        // ================================================================== the frozen oracle (CT-2, CT-4, CT-8, CT-13)

        private sealed class NameOracle
        {
            public string Name, Type, Item;
            public CatalogKind Kind;
            public bool Expected;

            public NameOracle(string name, string type, CatalogKind kind, string item, bool expected)
            {
                Name = name;
                Type = type;
                Kind = kind;
                Item = item;
                Expected = expected;
            }
        }

        private const string L = "PowerLinePrefab", O = "StaticObjectPrefab", B = "BuildingPrefab", S = "SurfacePrefab", F = "NetFencePrefab",
                             H = "FencePrefab";

        /// <summary>LITERALS, NAMES-block order. Save identity: never edit a Name. Every name but the rope line is Expected (the four grips since the carrier
        /// grip surgery, 2026-11-03: the NAMES token and the row flag flipped in one edit).</summary>
        private static readonly NameOracle[] Frozen =
        {
            new NameOracle("SkiChairliftHV", L, CatalogKind.Line, "lift", true),
            new NameOracle("SkiLiftChair4", O, CatalogKind.Carrier, null, true),
            new NameOracle("SkiLiftChair4Grip", O, CatalogKind.Grip, null, true),    // the carrier grip round: made by the 2026-11-03 surgery
            new NameOracle("SkiDetachableHV", L, CatalogKind.Line, "liftDetachable", true),
            new NameOracle("SkiLiftChairDQ4", O, CatalogKind.Carrier, null, true),
            new NameOracle("SkiLiftChairDQ4Grip", O, CatalogKind.Grip, null, true),
            new NameOracle("SkiGondolaHV", L, CatalogKind.Line, "liftGondola", true),
            new NameOracle("SkiGondolaCabin8", O, CatalogKind.Carrier, null, true),
            new NameOracle("SkiGondolaCabin8Grip", O, CatalogKind.Grip, null, true),
            new NameOracle("SkiTramHV", L, CatalogKind.Line, "liftTram", true),
            new NameOracle("SkiTramCabin", O, CatalogKind.Carrier, null, true),
            new NameOracle("SkiTramCarriage", O, CatalogKind.Grip, null, true),
            new NameOracle("SkiTBarHV", L, CatalogKind.Line, "liftTbar", true),
            new NameOracle("SkiTBarStickA", O, CatalogKind.Carrier, null, true),
            new NameOracle("SkiTBarHangerA", O, CatalogKind.Grip, null, true),
            new NameOracle("SkiLiftMarker", L, CatalogKind.Marker, null, true),
            new NameOracle("SkiBaseStationBuilding", B, CatalogKind.Station, "baseStation", true),
            new NameOracle("SkiTopStationBuilding", B, CatalogKind.Station, "topStation", true),
            new NameOracle("SkiDQBaseStationBuilding", B, CatalogKind.Station, "baseStationDetachable", true),
            new NameOracle("SkiDQTopStationBuilding", B, CatalogKind.Station, "topStationDetachable", true),
            new NameOracle("SkiGondolaBaseStationBuilding", B, CatalogKind.Station, "baseStationGondola", true),
            new NameOracle("SkiGondolaTopStationBuilding", B, CatalogKind.Station, "topStationGondola", true),
            new NameOracle("SkiTramBaseStationBuilding", B, CatalogKind.Station, "baseStationTram", true),
            new NameOracle("SkiTramTopStationBuilding", B, CatalogKind.Station, "topStationTram", true),
            new NameOracle("SkiTBarBaseStationBuilding", B, CatalogKind.Station, "baseStationTbar", true),
            new NameOracle("SkiTBarTopStationBuilding", B, CatalogKind.Station, "topStationTbar", true),
            new NameOracle("SkiAFrameDayLodge", B, CatalogKind.Lodge, "lodge", true),
            new NameOracle("SkiLodgeHut", B, CatalogKind.Lodge, "lodgeHut", true),
            new NameOracle("SkiLodgeMid", B, CatalogKind.Lodge, "lodgeMid", true),
            new NameOracle("SkiLodgeSummit", B, CatalogKind.Lodge, "lodgeSummit", true),
            new NameOracle("SkiLodgeGrand", B, CatalogKind.Lodge, "lodgeGrand", true),
            new NameOracle("SkiBusDepot", B, CatalogKind.Depot, "busDepot", true),
            new NameOracle("SkiBusStation", B, CatalogKind.Depot, "busStation", false),  // pending: its model is not approved yet
            new NameOracle("SkiSchool", B, CatalogKind.School, "school", true),
            new NameOracle("SkiPatrolHut", B, CatalogKind.Patrol, "patrolHut", true),
            new NameOracle("SkiPatrolHQ", B, CatalogKind.Patrol, "patrolHQ", true),
            new NameOracle("SkiResortGate", B, CatalogKind.Sign, "sign", true),
            new NameOracle("SkiRunNaturalA", S, CatalogKind.Run, "runNatural", true),
            new NameOracle("SkiRunGroomedA", S, CatalogKind.Run, "runGroomed", true),
            new NameOracle("SkiRunSnowmakingA", S, CatalogKind.Run, "runSnowmaking", true),
            new NameOracle("SkiRunNightA", S, CatalogKind.Run, "runNight", true),
            new NameOracle("SkiRunCatTrackA", S, CatalogKind.Run, "runCatTrack", true),
            new NameOracle("SkiSafetyFence", F, CatalogKind.Fence, "safetyFence", true),
            new NameOracle("SkiRopeLine", F, CatalogKind.Fence, "ropeLine", true),
            new NameOracle("SkiSnowShed08", H, CatalogKind.Shed, "snowShed08", true),  // the snow sheds (r24): hub-only nets
            new NameOracle("SkiSnowShed16", H, CatalogKind.Shed, "snowShed16", true),
            new NameOracle("SkiSnowShed24", H, CatalogKind.Shed, "snowShed24", true),
            new NameOracle("SkiGroomingShed", B, CatalogKind.Operations, "groomingShed", true),
            new NameOracle("SkiPumpHouse", B, CatalogKind.Operations, "pumpHouse", true),
            new NameOracle("SkiAvalancheCannon", B, CatalogKind.Cannon, "avalancheCannon", true),  // 50 names, 39 items
        };

        // ================================================================== CT-1

        private static void ProblemsEmpty()
        {
            const string W = "catalog-problems";
            IReadOnlyList<string> p = SkiCatalog.Problems;
            Check(p != null, W, "Problems is null");
            if (p == null)
                return;
            Check(p.Count == 0, W, p.Count + " problem(s)");
            for (int i = 0; i < p.Count; i++)
                Check(false, W, p[i]);
        }

        // ================================================================== CT-2

        private static void NameList()
        {
            const string W = "catalog-names";
            IReadOnlyList<CatalogName> all = SkiCatalog.AllPrefabNames();
            Eq(50, all.Count, W, "AllPrefabNames().Count"); // 30 + SkiRunCatTrackA + SkiSafetyFence + SkiRopeLine + SkiBusDepot + SkiBusStation + 4 grips + 3 sheds + 2 operations + 5 T-bar + the cannon
            Check(ReferenceEquals(all, SkiCatalog.AllPrefabNames()), W, "AllPrefabNames() is not the cached list (allocates per call)");
            var names = new HashSet<string>(StringComparer.Ordinal);
            var items = new HashSet<string>(StringComparer.Ordinal);
            int withItem = 0, expected = 0;
            for (int i = 0; i < all.Count; i++)
            {
                CatalogName n = all[i];
                string at = "entry " + i + " '" + n.Name + "'";
                Check(!string.IsNullOrEmpty(n.Name) && names.Add(n.Name), W, at + ": empty or duplicate name");
                Check(n.Name != null && n.Name.StartsWith("Ski", StringComparison.Ordinal), W, at + ": does not start with \"Ski\"");
                string want;
                switch (n.Kind)
                {
                    case CatalogKind.Line:
                    case CatalogKind.Marker:
                        want = "PowerLinePrefab";
                        break;
                    case CatalogKind.Carrier:
                    case CatalogKind.Grip:
                        want = "StaticObjectPrefab";
                        break;
                    case CatalogKind.Station:
                    case CatalogKind.Lodge:
                    case CatalogKind.Sign:
                    case CatalogKind.School:
                    case CatalogKind.Patrol:
                    case CatalogKind.Depot:
                    case CatalogKind.Operations:
                    case CatalogKind.Cannon:
                        want = "BuildingPrefab";
                        break;
                    case CatalogKind.Run:
                        want = "SurfacePrefab";
                        break;
                    case CatalogKind.Fence:
                        want = "NetFencePrefab";
                        break;
                    case CatalogKind.Shed:
                        want = "FencePrefab";
                        break;
                    default:
                        want = "?";
                        break;
                }
                Check(n.TypeName == want, W, at + ": kind " + n.Kind + " has type " + n.TypeName + ", want " + want);
                Check(n.TypeName == SkiCatalog.TypeLine || n.TypeName == SkiCatalog.TypeCarrier ||
                      n.TypeName == SkiCatalog.TypeBuilding || n.TypeName == SkiCatalog.TypeSurface || n.TypeName == SkiCatalog.TypeFence ||
                      n.TypeName == SkiCatalog.TypeShed, W,
                      at + ": type " + n.TypeName + " is not one of the six");
                if (n.BuildItemId != null)
                {
                    withItem++;
                    Check(items.Add(n.BuildItemId), W, at + ": duplicate build item id " + n.BuildItemId);
                }
                if (n.Expected)
                    expected++;
            }
            Eq(39, withItem, W, "names with a build item id (the 39 strip items: 25 + runCatTrack + safetyFence + ropeLine + busDepot + busStation + 3 sheds + 2 operations + 3 T-bar + the cannon)");
            Eq(49, expected, W, "expected names");
            Eq(1, all.Count - expected, W, "pending names (SkiBusStation)");
            Eq(49, SkiCatalog.ExpectedNameCount, W, "ExpectedNameCount");
            Eq(1, SkiCatalog.PendingNameCount, W, "PendingNameCount");
            // The four type constants are the Game type names (the system asserts nameof() at OnCreate. They are literal here).
            Eq("PowerLinePrefab", SkiCatalog.TypeLine, W, "TypeLine");
            Eq("StaticObjectPrefab", SkiCatalog.TypeCarrier, W, "TypeCarrier");
            Eq("BuildingPrefab", SkiCatalog.TypeBuilding, W, "TypeBuilding");
            Eq("SurfacePrefab", SkiCatalog.TypeSurface, W, "TypeSurface");
            Eq("NetFencePrefab", SkiCatalog.TypeFence, W, "TypeFence");
            Eq("FencePrefab", SkiCatalog.TypeShed, W, "TypeShed");
            // Append-only enums.
            Eq((byte)7, (byte)CatalogKind.School, W, "CatalogKind.School (append-only)");
            Eq((byte)8, (byte)CatalogKind.Patrol, W, "CatalogKind.Patrol (append-only)");
            Eq((byte)6, (byte)CatalogKind.Run, W, "CatalogKind.Run (append-only)");
            Eq((byte)9, (byte)CatalogKind.Fence, W, "CatalogKind.Fence (append-only)");
            Eq((byte)7, (byte)BuildItemKind.Fence, W, "BuildItemKind.Fence (append-only)");
            Eq((byte)10, (byte)CatalogKind.Depot, W, "CatalogKind.Depot (append-only)");
            Eq((byte)11, (byte)CatalogKind.Grip, W, "CatalogKind.Grip (append-only)");
            Eq((byte)8, (byte)BuildItemKind.Depot, W, "BuildItemKind.Depot (append-only)");
            Eq((byte)12, (byte)CatalogKind.Shed, W, "CatalogKind.Shed (append-only)");
            Eq((byte)9, (byte)BuildItemKind.Shed, W, "BuildItemKind.Shed (append-only)");
            Eq((byte)13, (byte)CatalogKind.Operations, W, "CatalogKind.Operations (append-only)");
            Eq((byte)10, (byte)BuildItemKind.Operations, W, "BuildItemKind.Operations (append-only)");
            Eq((byte)14, (byte)CatalogKind.Cannon, W, "CatalogKind.Cannon (append-only)");
            Eq((byte)11, (byte)BuildItemKind.Cannon, W, "BuildItemKind.Cannon (append-only)");
            Eq((byte)1, (byte)MoverKind.Shuttle, W, "MoverKind.Shuttle");
            Eq((byte)1, (byte)ServeRuleKind.TerminalsOnly, W, "ServeRuleKind.TerminalsOnly");
            Eq((byte)2, (byte)LodgeRoadRule.None, W, "LodgeRoadRule.None");
            Eq((byte)3, (byte)LodgeRoadRule.RoadOptional, W, "LodgeRoadRule.RoadOptional");
            Eq((byte)6, (byte)BuildItemKind.Run, W, "BuildItemKind.Run (append-only)");
        }

        // ================================================================== CT-3

        private static void StationsPerType()
        {
            const string W = "catalog-types";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var carrierOwners = new Dictionary<string, int>(StringComparer.Ordinal);
            Eq(5, SkiCatalog.Lifts.Count, W, "Lifts.Count");
            for (int l = 0; l < SkiCatalog.Lifts.Count; l++)
            {
                LiftTypeDef d = SkiCatalog.Lifts[l];
                Check(!string.IsNullOrEmpty(d.Id) && ids.Add(d.Id), W, "lift type " + l + ": empty or duplicate Id '" + d.Id + "'");
                Eq(l, d.Index, W, "lift type '" + d.Id + "' Index (append-only)");
                Check(ReferenceEquals(d, SkiCatalog.LiftByIndex(l)), W, "LiftByIndex(" + l + ") is not row " + l);
                int bases = 0, tops = 0;
                for (int s = 0; s < SkiCatalog.Stations.Count; s++)
                {
                    StationDef st = SkiCatalog.Stations[s];
                    if (st.LiftTypeId != d.Id)
                        continue;
                    if (st.Role == StationRole.Base)
                        bases++;
                    else if (st.Role == StationRole.Top)
                        tops++;
                }
                Check(bases == 1 && tops == 1, W, "lift type '" + d.Id + "': " + bases + " Base and " + tops + " Top, want 1 / 1");
                StationDef sb = SkiCatalog.StationOf(l, StationRole.Base), stt = SkiCatalog.StationOf(l, StationRole.Top);
                Check(sb != null && sb.Role == StationRole.Base && sb.LiftTypeId == d.Id, W, "StationOf(" + l + ", Base) wrong");
                Check(stt != null && stt.Role == StationRole.Top && stt.LiftTypeId == d.Id, W, "StationOf(" + l + ", Top) wrong");
                Check(d.Carriers.Count == d.CarrierPrefabs.Count, W, "lift type '" + d.Id + "': Carriers / CarrierPrefabs differ in count");
                for (int c = 0; c < d.CarrierPrefabs.Count; c++)
                {
                    carrierOwners.TryGetValue(d.CarrierPrefabs[c], out int owners);
                    carrierOwners[d.CarrierPrefabs[c]] = owners + 1;
                    if (c < d.Carriers.Count)
                    {
                        CarrierDef cd = d.Carriers[c];
                        Check(cd.Prefab == d.CarrierPrefabs[c] && cd.LiftTypeId == d.Id && cd.LiftTypeIndex == l &&
                              cd.Seats == d.SeatsPerCarrier && cd.HangM == d.HangM && cd.GripTopAboveRopeM == d.GripTopAboveRopeM, W,
                              "lift type '" + d.Id + "' carrier " + c + " does not mirror its row");
                    }
                }
                Check(d.CarrierPrefabs.Count > 0, W, "lift type '" + d.Id + "' has no carrier");
            }
            foreach (KeyValuePair<string, int> kv in carrierOwners)
                Check(kv.Value == 1, W, "carrier '" + kv.Key + "' belongs to " + kv.Value + " lift types");
            for (int s = 0; s < SkiCatalog.Stations.Count; s++)
            {
                StationDef st = SkiCatalog.Stations[s];
                LiftTypeDef t = SkiCatalog.LiftById(st.LiftTypeId);
                Check(t != null, W, "station '" + st.Prefab + "' names unknown lift type '" + st.LiftTypeId + "'");
                Check(t != null && st.LiftTypeIndex == t.Index, W, "station '" + st.Prefab + "' LiftTypeIndex " + st.LiftTypeIndex);
            }
            Check(SkiCatalog.StationOf(-1, StationRole.Base) == null && SkiCatalog.StationOf(5, StationRole.Top) == null &&
                  SkiCatalog.StationOf(255, StationRole.Base) == null, W, "StationOf out of range answered");
            Check(SkiCatalog.LiftByIndex(-1) == null && SkiCatalog.LiftByIndex(5) == null && SkiCatalog.LiftByIndex(255) == null, W,
                  "LiftByIndex out of range answered (LiftCensus.NoType 255 must read null)");
            Eq((byte)0, (byte)StationRole.Base, W, "StationRole.Base (append-only enum)");
            Eq((byte)1, (byte)StationRole.Top, W, "StationRole.Top (append-only enum)");
        }

        // ================================================================== CT-4

        private static void FrozenNames()
        {
            const string W = "catalog-frozen";
            IReadOnlyList<CatalogName> all = SkiCatalog.AllPrefabNames();
            Eq(Frozen.Length, all.Count, W, "names (frozen oracle length)");
            for (int i = 0; i < Frozen.Length && i < all.Count; i++)
            {
                NameOracle f = Frozen[i];
                CatalogName n = all[i];
                string at = "entry " + i + " '" + f.Name + "'";
                Eq(f.Name, n.Name, W, at + " name (NAMES-block order, save identity)");
                Eq(f.Type, n.TypeName, W, at + " type");
                Eq(f.Kind, n.Kind, W, at + " kind");
                Eq(f.Item, n.BuildItemId, W, at + " item");
                Eq(f.Expected, n.Expected, W, at + " expected");
                Check(SkiCatalog.TryGetName(f.Name, out CatalogName byName) && byName.Name == f.Name && byName.Expected == f.Expected, W,
                      at + ": TryGetName");
                Eq(f.Expected, SkiCatalog.IsExpected(f.Name), W, at + ": IsExpected");
            }

            // Lines and carriers → their type (the census tells the stub from a line by ByLinePrefab).
            LineIs("SkiChairliftHV", "fixedGrip", W);
            LineIs("SkiDetachableHV", "detachable", W);
            LineIs("SkiGondolaHV", "gondola", W);
            LineIs("SkiTramHV", "tram", W);
            LineIs("SkiTBarHV", "tbar", W);
            CarrierIs("SkiLiftChair4", "fixedGrip", W);
            CarrierIs("SkiLiftChairDQ4", "detachable", W);
            CarrierIs("SkiGondolaCabin8", "gondola", W);
            CarrierIs("SkiTramCabin", "tram", W);
            CarrierIs("SkiTBarStickA", "tbar", W);
            LiftTypeDef fg = SkiCatalog.ByLinePrefab("SkiChairliftHV");
            Check(ReferenceEquals(fg, SkiCatalog.ByCarrierPrefab("SkiLiftChair4")) && ReferenceEquals(fg, SkiCatalog.LiftById("fixedGrip")) &&
                  ReferenceEquals(fg, SkiCatalog.Lifts[0]), W, "line, carrier, Id and index lookups do not answer the same FG row");
            StationIs("SkiBaseStationBuilding", StationRole.Base, "fixedGrip", W);
            StationIs("SkiTopStationBuilding", StationRole.Top, "fixedGrip", W);
            StationIs("SkiDQBaseStationBuilding", StationRole.Base, "detachable", W);
            StationIs("SkiDQTopStationBuilding", StationRole.Top, "detachable", W);
            StationIs("SkiGondolaBaseStationBuilding", StationRole.Base, "gondola", W);
            StationIs("SkiGondolaTopStationBuilding", StationRole.Top, "gondola", W);
            StationIs("SkiTramBaseStationBuilding", StationRole.Base, "tram", W);
            StationIs("SkiTramTopStationBuilding", StationRole.Top, "tram", W);
            StationIs("SkiTBarBaseStationBuilding", StationRole.Base, "tbar", W);
            StationIs("SkiTBarTopStationBuilding", StationRole.Top, "tbar", W);
            LodgeIs("SkiAFrameDayLodge", "aFrame", 0, W);
            LodgeIs("SkiLodgeHut", "hut", 1, W);
            LodgeIs("SkiLodgeMid", "mid", 2, W);
            LodgeIs("SkiLodgeSummit", "summit", 3, W);
            LodgeIs("SkiLodgeGrand", "grand", 4, W);
            Check(SkiCatalog.SchoolByPrefab("SkiSchool") != null, W, "SkiSchool is not the school");
            Check(SkiCatalog.PatrolByPrefab("SkiPatrolHut") != null && SkiCatalog.PatrolByPrefab("SkiPatrolHQ") != null, W,
                  "SkiPatrolHut / SkiPatrolHQ are not patrol rows");
            Check(SkiCatalog.IsSign("SkiResortGate"), W, "SkiResortGate is not the sign");
            Eq("SkiLiftMarker", SkiCatalog.MarkerPrefab, W, "MarkerPrefab");
            Eq("SkiChairliftHV", SkiCatalog.Names.LineFixedGrip, W, "Names.LineFixedGrip");
            Eq("SkiTramHV", SkiCatalog.Names.LineTram, W, "Names.LineTram");
            RunIs("SkiRunNaturalA", RunKind.Natural, 3, W);
            RunIs("SkiRunGroomedA", RunKind.Groomed, 0, W);
            RunIs("SkiRunSnowmakingA", RunKind.Snowmaking, 1, W);
            RunIs("SkiRunNightA", RunKind.Night, 2, W);
            RunIs("SkiRunCatTrackA", RunKind.CatTrack, 4, W);
            foreach (string up in new[] { "SkiAFrameDayLodge", "SkiLodgeHut", "SkiLodgeMid", "SkiLodgeSummit", "SkiLodgeGrand",
                                          "SkiBusDepot", "SkiSchool", "SkiPatrolHut", "SkiPatrolHQ" })
                Check(SkiCatalog.IsUpgradeBuilding(up), W, up + " is not an upgrade building");
            foreach (string notUp in new[] { "SkiResortGate", "SkiBaseStationBuilding", "SkiChairliftHV", "SkiRunGroomedA", null, "" })
                Check(!SkiCatalog.IsUpgradeBuilding(notUp), W, (notUp ?? "null") + " reads as an upgrade building");

            // Negatives (the marker is NOT a line, and kinds never cross).
            Check(SkiCatalog.ByLinePrefab("SkiLiftMarker") == null, W, "the marker reads as a lift line");
            Check(SkiCatalog.ByLinePrefab(null) == null && SkiCatalog.ByLinePrefab("") == null, W, "null / empty is a line");
            Check(SkiCatalog.ByLinePrefab("SkiTramHVProto") == null, W, "the R16 prototype name reads as a catalog line (MUST 5)");
            Check(SkiCatalog.ByCarrierPrefab(null) == null && SkiCatalog.ByCarrierPrefab("SkiChairliftHV") == null, W,
                  "null or the line is a carrier");
            Check(SkiCatalog.StationByPrefab("SkiAFrameDayLodge") == null && SkiCatalog.StationByPrefab(null) == null, W,
                  "the lodge or null is a station");
            // The depot stands outside every lodge count: never a lodge row, a school or a patrol hut, and it answers only its own lookup.
            Check(!SkiCatalog.IsLodge("SkiBusDepot") && SkiCatalog.LodgeByPrefab("SkiBusDepot") == null, W, "the bus depot reads as a lodge");
            Check(SkiCatalog.SchoolByPrefab("SkiBusDepot") == null && SkiCatalog.PatrolByPrefab("SkiBusDepot") == null, W, "the bus depot reads as a school or patrol hut");
            Check(SkiCatalog.DepotByPrefab("SkiBusDepot") != null && SkiCatalog.DepotByPrefab("SkiLodgeMid") == null && SkiCatalog.DepotByPrefab(null) == null, W, "the depot lookup");
            Check(!SkiCatalog.IsLodge("SkiResortGate") && !SkiCatalog.IsLodge("SkiSchool") && !SkiCatalog.IsLodge(null) &&
                  !SkiCatalog.IsLodge(""), W, "the sign, the school, null or empty is a lodge");
            Check(SkiCatalog.SchoolByPrefab("SkiPatrolHut") == null && SkiCatalog.PatrolByPrefab("SkiSchool") == null &&
                  SkiCatalog.SchoolByPrefab(null) == null && SkiCatalog.PatrolByPrefab("") == null, W, "school / patrol lookups cross");
            Check(!SkiCatalog.IsSign("SkiAFrameDayLodge") && !SkiCatalog.IsSign(null), W, "the lodge or null is the sign");
            Check(SkiCatalog.RunByPrefab("SkiChairliftHV") == null && SkiCatalog.RunByPrefab(null) == null, W,
                  "the line or null is a run");
            Check(SkiCatalog.LiftById(null) == null && SkiCatalog.LiftById("quad") == null, W, "null / unknown Id resolves");
            Check(SkiCatalog.ByLinePrefab("skichairlifthv") == null, W, "lookups are not Ordinal (case-folded hit)");
            Check(!SkiCatalog.TryGetName("SkiNope", out CatalogName none) && none.Name == null && !SkiCatalog.IsExpected("SkiNope") &&
                  !SkiCatalog.IsExpected(null), W, "an unknown name answered");
        }

        private static void LineIs(string name, string id, string w)
        {
            LiftTypeDef d = SkiCatalog.ByLinePrefab(name);
            Check(d != null && d.Id == id && d.LinePrefab == name, w, "ByLinePrefab(\"" + name + "\") is not " + id);
        }

        private static void CarrierIs(string name, string id, string w)
        {
            LiftTypeDef d = SkiCatalog.ByCarrierPrefab(name);
            Check(d != null && d.Id == id, w, "ByCarrierPrefab(\"" + name + "\") is not " + id);
        }

        private static void StationIs(string name, StationRole role, string id, string w)
        {
            StationDef s = SkiCatalog.StationByPrefab(name);
            Check(s != null && s.Role == role && s.LiftTypeId == id, w, name + " is not the " + role + " of " + id);
        }

        private static void LodgeIs(string name, string id, int index, string w)
        {
            LodgeDef d = SkiCatalog.LodgeByPrefab(name);
            Check(d != null && d.Id == id && d.Index == index && SkiCatalog.IsLodge(name) && ReferenceEquals(d, SkiCatalog.Lodges[index]), w,
                  name + " is not lodge row " + index + " '" + id + "'");
        }

        private static void RunIs(string name, RunKind kind, int value, string w)
        {
            RunDef r = SkiCatalog.RunByPrefab(name);
            Check(r != null && r.Kind == kind && (int)r.Kind == value, w, name + ": kind " + (r != null ? r.Kind.ToString() : "null") +
                  ", want " + kind + " (" + value + ")");
        }

        // ================================================================== CT-5

        private sealed class LiftOracle
        {
            public string Id, Line, Piece, Item, Carrier;
            public MoverKind Mover;
            public int Seats;
            public float Speed, Gauge, Hang, Grip, Axle, Aim, Spacing, Design, Radius, Margin, Fixed, PerKm;
            public ServeRuleKind Rule;
            public int Build8, Elev10, StBase, StTop, LinePerKm;
            public double Ceiling, Value, Summer;
            public float MaxPylon, Slope, NetH, LaneH, HMin, ElevMax;
            public bool Expected;
            public float Accel, Dwell; // 0 / 0 on Loop types
            public bool ParkLift, DevOnly;
        }

        /// <summary>Literal (the table's numbers, not the catalog's). Expected: every row.</summary>
        private static readonly LiftOracle[] LiftOracles =
        {
            new LiftOracle { Id = "fixedGrip", Line = "SkiChairliftHV", Piece = "SkiChairliftPiece", Item = "lift", Carrier = "SkiLiftChair4",
                Mover = MoverKind.Loop, Seats = 3, Speed = 2.5f, Gauge = 1.8f, Hang = 2.4f, Grip = 0.08f, Axle = 7.04f, Aim = 8.0f,
                Spacing = 11f, Design = 15f, Rule = ServeRuleKind.AlongLine, Radius = 150f, Margin = 15f, Fixed = 1250f, PerKm = 500f,
                Build8 = 60, Elev10 = 5, StBase = 60000, StTop = 30000, LinePerKm = 7500, Ceiling = 4.0, Value = 6, Summer = 0.25,
                MaxPylon = 60f, Slope = 0.8f, NetH = 0.02f, LaneH = 0.02f, HMin = 4f, ElevMax = 16f, Expected = true },
                // ElevMax 16: SkiCatalog FixedGrip Envelope and SkiChairliftHV.Prefab:19 m_ElevationRange.max 16 landed together (the only
                // departure from the original table).
            new LiftOracle { Id = "detachable", Line = "SkiDetachableHV", Piece = "SkiDetachablePiece", Item = "liftDetachable", Carrier = "SkiLiftChairDQ4",
                Mover = MoverKind.Loop, Seats = 4, Speed = 5.0f, Gauge = 2.6f, Hang = 3.3f, Grip = 0.22f, Axle = 8.0f, Aim = 9.0f,
                Spacing = 22.5f, Design = 30f, Rule = ServeRuleKind.AlongLine, Radius = 150f, Margin = 15f, Fixed = 2500f, PerKm = 1000f,
                Build8 = 120, Elev10 = 10, StBase = 125000, StTop = 65000, LinePerKm = 15000, Ceiling = 4.8, Value = 15, Summer = 0.25,
                MaxPylon = 90f, Slope = 0.9f, NetH = 0.025f, LaneH = 0.025f, HMin = 3.8f, ElevMax = 11f, Expected = true },   // 11 with SkiDetachableHV (art-601: DQ20 Hold E 10.52)
            new LiftOracle { Id = "gondola", Line = "SkiGondolaHV", Piece = "SkiGondolaPiece", Item = "liftGondola", Carrier = "SkiGondolaCabin8",
                Mover = MoverKind.Loop, Seats = 8, Speed = 5.5f, Gauge = 3.0f, Hang = 4.5f, Grip = 0.08f, Axle = 10.0f, Aim = 11.0f,
                Spacing = 40f /* T43 2026-10-16: was 45f */, Design = 60f, Rule = ServeRuleKind.AlongLine, Radius = 150f, Margin = 15f, Fixed = 4000f, PerKm = 1500f,
                Build8 = 175, Elev10 = 15, StBase = 190000, StTop = 110000, LinePerKm = 21875, Ceiling = 6.0, Value = 25, Summer = 0.25,
                MaxPylon = 250f, Slope = 1.2f, NetH = 0.025f, LaneH = 0.025f, HMin = 4f, ElevMax = 28f, Expected = true },
            new LiftOracle { Id = "tram", Line = "SkiTramHV", Piece = "SkiTramPiece", Item = "liftTram", Carrier = "SkiTramCabin",
                Mover = MoverKind.Shuttle, Seats = 100, Speed = 10.0f, Gauge = 5.5f, Hang = 10.5f, Grip = 0.5f, Axle = 26.25f, Aim = 26.25f,
                Spacing = 0f, Design = 0f, Rule = ServeRuleKind.TerminalsOnly, Radius = 300f, Margin = 15f, Fixed = 5500f, PerKm = 2250f,
                Build8 = 270, Elev10 = 25, StBase = 300000, StTop = 190000, LinePerKm = 33750, Ceiling = 12.0, Value = 30, Summer = 1.0,
                MaxPylon = 1000f, Slope = 2.5f, NetH = 0.04f, LaneH = 0.04f, HMin = 11.75f, ElevMax = 30f, Expected = true,
                Accel = 0.8f, Dwell = 60f },
            // Half a fixed-grip in price and score, no summer riders. It serves parks.
            new LiftOracle { Id = "tbar", Line = "SkiTBarHV", Piece = "SkiTBarPiece", Item = "liftTbar", Carrier = "SkiTBarStickA",
                Mover = MoverKind.Loop, Seats = 2, Speed = 2.5f, Gauge = 1.5f, Hang = 2.6f, Grip = 0f, Axle = 3.8674f, Aim = 3.4f,
                Spacing = 10.9f, Design = 15f, Rule = ServeRuleKind.AlongLine, Radius = 150f, Margin = 15f, Fixed = 650f, PerKm = 250f,
                Build8 = 30, Elev10 = 3, StBase = 30000, StTop = 15000, LinePerKm = 3750, Ceiling = 4.1, Value = 3, Summer = 0.0,
                MaxPylon = 50f, Slope = 0.6f, NetH = 0.01f, LaneH = 0.01f, HMin = 1f, ElevMax = 1f, Expected = true,
                ParkLift = true },
        };

        private static void LiftRows()
        {
            const string W = "catalog-lift-rows";
            Eq(LiftOracles.Length, SkiCatalog.Lifts.Count, W, "Lifts.Count");
            for (int i = 0; i < LiftOracles.Length && i < SkiCatalog.Lifts.Count; i++)
            {
                LiftOracle o = LiftOracles[i];
                LiftTypeDef r = SkiCatalog.Lifts[i];
                string at = "row " + i + " '" + o.Id + "' ";
                Eq(o.Id, r.Id, W, at + "Id");
                Eq(o.Line, r.LinePrefab, W, at + "LinePrefab");
                Eq(o.Piece, r.PiecePrefab, W, at + "PiecePrefab");
                Eq(o.Item, r.BuildItemId, W, at + "BuildItemId (the LINE item)");
                Check(r.CarrierPrefabs.Count == 1 && r.CarrierPrefabs[0] == o.Carrier, W, at + "CarrierPrefabs != { \"" + o.Carrier + "\" }");
                Check(!(r.CarrierPrefabs is string[]), W, at + "CarrierPrefabs is a writable array");
                Eq(o.Mover, r.Mover, W, at + "Mover");
                Eq(o.Seats, r.SeatsPerCarrier, W, at + "SeatsPerCarrier");
                Eq(o.Speed, r.SpeedMps, W, at + "SpeedMps");
                Eq(o.Gauge, r.GaugeHalfM, W, at + "GaugeHalfM");
                Eq(o.Hang, r.HangM, W, at + "HangM");
                Eq(o.Grip, r.GripTopAboveRopeM, W, at + "GripTopAboveRopeM");
                Eq(o.Axle, r.AxleM, W, at + "AxleM");
                Eq(o.Aim, r.AimHeightM, W, at + "AimHeightM");
                Eq(o.Spacing, r.SpacingM, W, at + "SpacingM");
                Eq(o.Design, r.DesignSpacingM, W, at + "DesignSpacingM");
                Eq(o.Rule, r.ServeRule, W, at + "ServeRule");
                Eq(o.Radius, r.ServeRadiusM, W, at + "ServeRadiusM");
                Eq(o.Margin, r.TopMarginM, W, at + "TopMarginM");
                Eq(o.Fixed, r.FixedPerMonth, W, at + "FixedPerMonth");
                Eq(o.PerKm, r.PerKmPerMonth, W, at + "PerKmPerMonth");
                Eq(o.Build8, r.LineBuildPer8m, W, at + "LineBuildPer8m");
                Eq(o.Elev10, r.ElevationCostPer10m, W, at + "ElevationCostPer10m");
                Eq(o.StBase, r.StationCostBase, W, at + "StationCostBase");
                Eq(o.StTop, r.StationCostTop, W, at + "StationCostTop");
                Eq(o.LinePerKm, r.LinePerKm, W, at + "LinePerKm (computed)");
                Eq(r.LineBuildPer8m * 125, r.LinePerKm, W, at + "LinePerKm == LineBuildPer8m × 125");
                CheckNear(Check, o.Ceiling, r.ApproachPinCeilingM, 1e-5, W, at + "ApproachPinCeilingM (computed)");
                Eq(o.Value, r.ScoreValue, W, at + "ScoreValue");
                Eq(o.Summer, r.SummerShare, W, at + "SummerShare");
                Eq(o.MaxPylon, r.Envelope.MaxPylonM, W, at + "Envelope.MaxPylonM");
                Eq(o.Slope, r.Envelope.SlopeMax, W, at + "Envelope.SlopeMax");
                Eq(o.NetH, r.Envelope.NetHanging, W, at + "Envelope.NetHanging");
                Eq(o.LaneH, r.Envelope.LaneHanging, W, at + "Envelope.LaneHanging");
                Eq(o.HMin, r.Envelope.HeightRangeMinM, W, at + "Envelope.HeightRangeMinM");
                Eq(o.ElevMax, r.Envelope.ElevationMaxM, W, at + "Envelope.ElevationMaxM");
                Eq(true, r.CloseElectricityView, W, at + "CloseElectricityView");
                Eq(o.Expected, r.Expected, W, at + "Expected (derived)");
                Eq(o.Expected, r.LineExpected, W, at + "LineExpected");
                Eq(o.Accel, r.AccelMps2, W, at + "AccelMps2 (Catalog Phase C)");
                Eq(o.Dwell, r.DwellS, W, at + "DwellS (Catalog Phase C)");
                Eq(o.ParkLift, r.ParkLift, W, at + "ParkLift");
                Eq(o.DevOnly, r.DevOnly, W, at + "DevOnly");
                Check(r.Expected || r.DevOnly, W, at + "is pending and offered to players");
            }

            // Row 0 == the FixedGrip consts (the aliases' source, ResortBatch CG-1 checks the aliases).
            LiftTypeDef f = SkiCatalog.Lifts[0];
            Eq(SkiCatalog.FixedGrip.Id, f.Id, W, "FG Id == const");
            Eq(SkiCatalog.FixedGrip.SeatsPerCarrier, f.SeatsPerCarrier, W, "FG seats == const");
            Eq(SkiCatalog.FixedGrip.SpeedMps, f.SpeedMps, W, "FG speed == const");
            Eq(SkiCatalog.FixedGrip.AimHeightM, f.AimHeightM, W, "FG aim == const");
            Eq(SkiCatalog.FixedGrip.ServeRadiusM, f.ServeRadiusM, W, "FG serve radius == const");
            Eq(SkiCatalog.FixedGrip.TopMarginM, f.TopMarginM, W, "FG top margin == const");
            Eq(SkiCatalog.FixedGrip.FixedPerMonth, f.FixedPerMonth, W, "FG fixed == const");
            Eq(SkiCatalog.FixedGrip.PerKmPerMonth, f.PerKmPerMonth, W, "FG per km == const");
            Eq(SkiCatalog.FixedGrip.ScoreValue, f.ScoreValue, W, "FG value == const");
            Eq(SkiCatalog.FixedGrip.BuildItemId, f.BuildItemId, W, "FG item == const");
            Eq(SkiCatalog.FixedGrip.CloseElectricityView, f.CloseElectricityView, W, "FG Electricity view == const");
            Eq(SkiCatalog.FixedGrip.LinePerKm, f.LinePerKm, W, "FG LinePerKm == const (the D24 hand copy)");
            Eq(SkiCatalog.FixedGrip.LineBuildPer8m * SkiCatalog.PiecesPerKm, SkiCatalog.FixedGrip.LinePerKm, W,
               "FixedGrip.LinePerKm == LineBuildPer8m × PiecesPerKm");
            Eq(SkiCatalog.FixedGrip.ApproachPinCeilingM, f.ApproachPinCeilingM, W, "FG ceiling == const (max(4, 3.9) = 4 exactly)");
            Eq(SkiCatalog.FixedGrip.SpacingM, f.SpacingM, W, "FG spacing == const");
            Eq(SkiCatalog.FixedGrip.DesignSpacingM, f.DesignSpacingM, W, "FG design spacing == const");
            Eq(SkiCatalog.FixedGrip.HangM, f.HangM, W, "FG hang == const");
            Eq(SkiCatalog.FixedGrip.GripTopAboveRopeM, f.GripTopAboveRopeM, W, "FG grip == const");
            Eq(SkiCatalog.FixedGrip.GaugeHalfM, f.GaugeHalfM, W, "FG gauge == const");
            Eq(SkiCatalog.FixedGrip.AxleM, f.AxleM, W, "FG axle == const");
            Eq(SkiCatalog.FixedGrip.SummerShare, f.SummerShare, W, "FG λ == const");
            Eq(SkiCatalog.FixedGrip.LineBuildPer8m, f.LineBuildPer8m, W, "FG line per 8 m == const");
            Eq(360.0, SkiCatalog.AFrameLodge.SkiersPerDay, W, "AFrameLodge.SkiersPerDay");
            Eq(24.0, SkiCatalog.Ladder.ExtraCap, W, "Ladder.ExtraCap (R11)");
            // Ladder.LuxuryPerArea (one luxury lodge per area) was removed. There is no limit on lodges. ExtraCap above is the only limiter.
            Eq(300f, SkiCatalog.Ladder.SummitServedRadiusM, W, "Ladder.SummitServedRadiusM (R11 / D11)");
            Eq(12.0, SkiCatalog.School.ScoreValue, W, "School.ScoreValue (R13)");
            Eq(1.2, SkiCatalog.School.DemandFactor, W, "School.DemandFactor (R13)");
            Eq(1000f, SkiCatalog.Patrol.RadiusM, W, "Patrol.RadiusM (R13)");
            Eq(1.15, SkiCatalog.Patrol.ExpertFactor, W, "Patrol.ExpertFactor (R13)");
            Eq(0.70, SkiCatalog.Patrol.BackcountryServedMin, W, "Patrol.BackcountryServedMin (R13)");
            Eq(80, SkiCatalog.LodgeSpend.Default, W, "LodgeSpend.Default (80: the staff of a small and a mid-size resort is paid for)");
            Eq(200, SkiCatalog.LodgeSpend.Max, W, "LodgeSpend.Max");
            Eq(40, SkiCatalog.LodgeSpend.LunchPercent, W, "LodgeSpend.LunchPercent (r44: the lunch part, booked at the lunch lodge)");
            Eq(5, SkiCatalog.LodgeSpend.Step, W, "LodgeSpend.Step");
            Eq(4.0f, SkiCatalog.ApproachPinCeilingFloorM, W, "ApproachPinCeilingFloorM (D9)");

            // The constructor copies the spec's arrays: a later write to them cannot change the row.
            string[] src = { "A", "B" };
            bool[] flags = { true, false };
            var spec = new LiftTypeSpec { Id = "t", LinePrefab = "L", CarrierPrefabs = src, CarrierExpected = flags, LineExpected = true,
                                          HangM = 3.3f };
            var copy = new LiftTypeDef(0, spec);
            src[0] = "Z";
            flags[1] = true;
            Check(copy.CarrierPrefabs.Count == 2 && copy.CarrierPrefabs[0] == "A" && copy.Carriers[0].Prefab == "A", W,
                  "LiftTypeDef shares the spec's carrier array");
            Check(copy.Carriers[0].Expected && !copy.Carriers[1].Expected && copy.LineExpected && !copy.Expected, W,
                  "per-name flags: line expected, carrier B pending → row Expected false (MUST 5)");
            CheckNear(Check, 4.8, copy.ApproachPinCeilingM, 1e-5, W, "spec HangM 3.3 → ceiling 4.8");
            var profiled = new LiftTypeDef(0, new LiftTypeSpec { Id = "s", LinePrefab = "L", AccelMps2 = 0.5f, DwellS = 30f });
            Check(profiled.AccelMps2 == 0.5f && profiled.DwellS == 30f, W, "LiftTypeDef does not copy AccelMps2 / DwellS (Catalog Phase C)");
            var none = new LiftTypeDef(0, new LiftTypeSpec { Id = "t", LinePrefab = "L", LineExpected = true });
            Check(none.CarrierPrefabs != null && none.CarrierPrefabs.Count == 0 && none.Carriers.Count == 0 && none.Expected, W,
                  "a null carrier array is not empty (or the row is not expected)");

            LodgeRows();
            BuildingRows();
        }

        private static void LodgeRows()
        {
            const string W = "catalog-lodge-rows";
            // Idx, Id, Prefab, item, B, E, μ, μs, capacity, tolerance, jobs, build, upkeep, ForbidMultiple, luxury, spend ×, road, expected.
            // ForbidMultiple is false on EVERY lodge tier, and the "exclusive group" column is the plain `Luxury` label (a tip / log tag).
            // There is no limit on how many lodges a player builds. Every tier is imported, so every row is Expected.
            object[][] rows =
            {
                new object[] { "aFrame", "SkiAFrameDayLodge", "lodge", 20.0, 4.0, 0.5, 0.5, 360, 0, 4, 40000, 1500, false, false, 1.0f, LodgeRoadRule.RoadOptional, true },
                new object[] { "hut", "SkiLodgeHut", "lodgeHut", 16.0, 4.0, 0.5, 0.75, 200, 0, 0, 50000, 1500, false, false, 1.0f, LodgeRoadRule.Mountain, true }, // jobs 0: roadless
                new object[] { "mid", "SkiLodgeMid", "lodgeMid", 30.0, 8.0, 0.5, 0.5, 720, 20, 8, 200000, 4000, false, false, 1.25f, LodgeRoadRule.RoadOptional, true },
                new object[] { "summit", "SkiLodgeSummit", "lodgeSummit", 40.0, 12.0, 0.5, 1.0, 480, 40, 0, 1500000, 8000, false, true, 1.75f, LodgeRoadRule.Mountain, true }, // jobs 0: roadless
                new object[] { "grand", "SkiLodgeGrand", "lodgeGrand", 40.0, 12.0, 0.6, 0.6, 1080, 40, 16, 1200000, 10000, false, true, 1.75f, LodgeRoadRule.RoadOptional, true },
            };
            Eq(rows.Length, SkiCatalog.Lodges.Count, W, "Lodges.Count");
            for (int i = 0; i < rows.Length && i < SkiCatalog.Lodges.Count; i++)
            {
                object[] o = rows[i];
                LodgeDef d = SkiCatalog.Lodges[i];
                string at = "lodge " + i + " '" + o[0] + "' ";
                Eq(i, d.Index, W, at + "Index");
                Eq((string)o[0], d.Id, W, at + "Id");
                Eq((string)o[1], d.Prefab, W, at + "Prefab");
                Eq((string)o[2], d.BuildItemId, W, at + "BuildItemId");
                Eq((double)o[3], d.B, W, at + "B");
                Eq((double)o[4], d.E, W, at + "E");
                Eq((double)o[5], d.Mu, W, at + "Mu");
                Eq((double)o[6], d.MuSummit, W, at + "MuSummit");
                Eq((int)o[7], d.Capacity, W, at + "Capacity");
                Eq((double)(int)o[7], d.SkiersPerDay, W, at + "SkiersPerDay (Phase A name) == Capacity");
                Eq((int)o[8], d.PriceTolerance, W, at + "PriceTolerance");
                Eq((int)o[9], d.Jobs, W, at + "Jobs (complexity 1, R21)");
                Eq((int)o[10], d.BuildCost, W, at + "BuildCost");
                Eq((int)o[11], d.Upkeep, W, at + "Upkeep");
                Eq((bool)o[12], d.ForbidMultiple, W, at + "ForbidMultiple");
                Eq((bool)o[13], d.Luxury, W, at + "Luxury (label only)");
                Check(!d.ForbidMultiple, W, at + "no lodge tier forbids a second one on the sign (no count limit, 2026-10-11)");
                Eq((float)o[14], d.SpendMultiplier, W, at + "SpendMultiplier");
                Eq((LodgeRoadRule)o[15], d.RoadRule, W, at + "RoadRule");
                Eq((bool)o[16], d.Expected, W, at + "Expected");
            }
        }

        private static void BuildingRows()
        {
            const string W = "catalog-building-rows";
            Eq(1, SkiCatalog.Schools.Count, W, "Schools.Count");
            if (SkiCatalog.Schools.Count > 0)
            {
                SchoolDef s = SkiCatalog.Schools[0];
                Eq("SkiSchool", s.Prefab, W, "school Prefab");
                Eq("school", s.BuildItemId, W, "school item");
                Eq(12.0, s.ScoreValue, W, "school ScoreValue");
                Eq(1.2, s.DemandFactor, W, "school DemandFactor");
                Eq(6, s.Jobs, W, "school Jobs (instructors; r257, was 4)");
                Eq(4, s.PrefabJobs, W, "school PrefabJobs (the file; the running jobs are written at load)");
                Eq(80000, s.BuildCost, W, "school BuildCost");
                Eq(3000, s.Upkeep, W, "school Upkeep (T137 C1, was 4000; econ-2 round 2, was 6000)");
                Eq(true, s.ForbidMultiple, W, "school ForbidMultiple");
                Eq(LodgeRoadRule.Base, s.RoadRule, W, "school RoadRule (R9)");
                Eq(true, s.Expected, W, "school Expected (S1 import flip, 2026-10-13)");
            }
            Eq(2, SkiCatalog.Depots.Count, W, "Depots.Count");
            if (SkiCatalog.Depots.Count > 0)
            {
                DepotDef depot = SkiCatalog.Depots[0];
                Eq("SkiBusDepot", depot.Prefab, W, "depot Prefab (save identity, never rename)");
                Eq("busDepot", depot.BuildItemId, W, "depot item");
                Eq(60000, depot.BuildCost, W, "depot BuildCost");
                Eq(2000, depot.Upkeep, W, "depot Upkeep");
                Eq(LodgeRoadRule.Base, depot.RoadRule, W, "depot RoadRule (it needs its own road)");
                Eq(true, depot.Expected, W, "depot Expected");
            }
            if (SkiCatalog.Depots.Count > 1)
            {
                DepotDef station = SkiCatalog.Depots[1];
                Check(station.Prefab == "SkiBusStation" && station.BuildItemId == "busStation" && station.RoadRule == LodgeRoadRule.Base && !station.Expected, W, "the bus station's row");
                Eq(100000, station.BuildCost, W, "station BuildCost");
                Eq(6000, station.Upkeep, W, "station Upkeep (its first bus included)");
            }
            Eq(2, SkiCatalog.Operations.Count, W, "Operations.Count");
            string[] opNames = { "SkiGroomingShed", "SkiPumpHouse" }, opItems = { "groomingShed", "pumpHouse" };
            int[] opCosts = { 60000, 45000 };
            for (int i = 0; i < 2 && i < SkiCatalog.Operations.Count; i++)
            {
                OperationsDef o = SkiCatalog.Operations[i];
                string at = "operations " + i + " ";
                Eq(opNames[i], o.Prefab, W, at + "Prefab");
                Eq(opItems[i], o.BuildItemId, W, at + "item");
                Eq(opCosts[i], o.BuildCost, W, at + "BuildCost");
                Eq(1500, o.Upkeep, W, at + "Upkeep");
                Eq(true, o.Expected, W, at + "Expected");
                Check(ReferenceEquals(o, SkiCatalog.OperationsByPrefab(opNames[i])), W, at + "OperationsByPrefab");
                Check(!SkiCatalog.IsUpgradeBuilding(opNames[i]), W, at + "is no upgrade building (no sign link)");
            }
            Check(SkiCatalog.Cannon.Prefab == "SkiAvalancheCannon" && SkiCatalog.Cannon.BuildItemId == "avalancheCannon" && SkiCatalog.Cannon.BuildCost == 25000 && SkiCatalog.Cannon.Upkeep == 0 &&
                  SkiCatalog.OperationsByPrefab("SkiAvalancheCannon") == null && !SkiCatalog.IsUpgradeBuilding("SkiAvalancheCannon"), W, "the avalanche cannon: no operations building, no sign link");
            Check(SkiCatalog.OperationsByPrefab("SkiPatrolHut") == null && SkiCatalog.OperationsByPrefab(null) == null, W, "OperationsByPrefab of others");
            Eq(2, SkiCatalog.Patrols.Count, W, "Patrols.Count");
            string[] patrolNames = { "SkiPatrolHut", "SkiPatrolHQ" }, patrolItems = { "patrolHut", "patrolHQ" };
            for (int i = 0; i < 2 && i < SkiCatalog.Patrols.Count; i++)
            {
                PatrolDef p = SkiCatalog.Patrols[i];
                string at = "patrol " + i + " ";
                Eq(patrolNames[i], p.Prefab, W, at + "Prefab");
                Eq(patrolItems[i], p.BuildItemId, W, at + "item");
                Eq(1000f, p.RadiusM, W, at + "RadiusM");
                Eq(1.15, p.ExpertFactor, W, at + "ExpertFactor");
                Eq(0.70, p.BackcountryServedMin, W, at + "BackcountryServedMin");
                Eq(0, p.Jobs, W, at + "Jobs (T113: roadless, demands nothing, was 2)");
                Eq(15000, p.BuildCost, W, at + "BuildCost");
                Eq(1500, p.Upkeep, W, at + "Upkeep");
                Eq(false, p.ForbidMultiple, W, at + "ForbidMultiple");
                Eq(LodgeRoadRule.None, p.RoadRule, W, at + "RoadRule (roadless, R9)");
                Eq(true, p.Expected, W, at + "Expected (S1 import flip, 2026-10-13)");
            }
            Eq(1, SkiCatalog.Signs.Count, W, "Signs.Count (one sign, DECISIONS 465)");
            string[] signPrefabs = { "SkiResortGate" }, signItems = { "sign" };
            for (int s = 0; s < SkiCatalog.Signs.Count && s < signPrefabs.Length; s++)
            {
                SignDef g = SkiCatalog.Signs[s];
                string at = "sign " + s + ": ";
                Eq(signPrefabs[s], g.Prefab, W, at + "Prefab");
                Eq(signItems[s], g.BuildItemId, W, at + "item");
                // The shipped cost (SkiResortGate.Prefab:25). SignDef and the prefab both read 12,000.
                Eq(12000, g.BuildCost, W, at + "BuildCost (R14's 12,000 since the S1 sign surgery, MUST 7)");
                Eq(true, g.Expected, W, at + "Expected");
            }
        }

        // ================================================================== CT-6

        private static void StationRows()
        {
            const string W = "catalog-stations";
            // prefab, role, type, wheel (x, y, z) or NaN, stub z, cost, item, expected (every station Expected).
            object[][] rows =
            {
                new object[] { "SkiBaseStationBuilding", StationRole.Base, "fixedGrip", 0f, 3.55f, 0.2f, -12f, 60000, "baseStation", true },
                new object[] { "SkiTopStationBuilding", StationRole.Top, "fixedGrip", 0f, 3.75f, 0f, -12f, 30000, "topStation", true },
                new object[] { "SkiDQBaseStationBuilding", StationRole.Base, "detachable", 0f, 3.70f, 9.60f, -16f, 125000, "baseStationDetachable", true },
                new object[] { "SkiDQTopStationBuilding", StationRole.Top, "detachable", 0f, 3.70f, 5.60f, -16f, 65000, "topStationDetachable", true },
                new object[] { "SkiGondolaBaseStationBuilding", StationRole.Base, "gondola", 0f, 4.85f, 9.40f, -16f, 190000, "baseStationGondola", true },
                new object[] { "SkiGondolaTopStationBuilding", StationRole.Top, "gondola", 0f, 4.85f, 5.40f, -16f, 110000, "topStationGondola", true },
                new object[] { "SkiTramBaseStationBuilding", StationRole.Base, "tram", float.NaN, float.NaN, float.NaN, -12f, 300000, "baseStationTram", true },
                new object[] { "SkiTramTopStationBuilding", StationRole.Top, "tram", float.NaN, float.NaN, float.NaN, -12f, 190000, "topStationTram", true },
                new object[] { "SkiTBarBaseStationBuilding", StationRole.Base, "tbar", 0f, 3.40f, 0f, -8f, 30000, "baseStationTbar", true },
                new object[] { "SkiTBarTopStationBuilding", StationRole.Top, "tbar", 0f, 3.40f, 0f, -8f, 15000, "topStationTbar", true },
            };
            Eq(rows.Length, SkiCatalog.Stations.Count, W, "Stations.Count");
            for (int i = 0; i < rows.Length && i < SkiCatalog.Stations.Count; i++)
            {
                object[] o = rows[i];
                StationDef s = SkiCatalog.Stations[i];
                string at = "station " + i + " '" + o[0] + "' ";
                Eq((string)o[0], s.Prefab, W, at + "Prefab");
                Eq((StationRole)o[1], s.Role, W, at + "Role");
                Eq((string)o[2], s.LiftTypeId, W, at + "LiftTypeId");
                float x = (float)o[3], y = (float)o[4], z = (float)o[5];
                if (float.IsNaN(x))
                    Check(float.IsNaN(s.WheelLocal.x) && float.IsNaN(s.WheelLocal.y) && float.IsNaN(s.WheelLocal.z), W,
                          at + "wheel " + s.WheelLocal + ", want NaN (Shuttle: no bullwheel arc)");
                else
                    Check(s.WheelLocal.x == x && s.WheelLocal.y == y && s.WheelLocal.z == z && math.all(math.isfinite(s.WheelLocal)), W,
                          at + "wheel " + s.WheelLocal + ", want (" + x + ", " + y + ", " + z + ")");
                Eq((float)o[6], s.StubTipLocalZ, W, at + "StubTipLocalZ");
                Eq((int)o[7], s.BuildCost, W, at + "BuildCost");
                LiftTypeDef t = SkiCatalog.LiftById(s.LiftTypeId);
                if (t != null)
                    Eq(s.Role == StationRole.Base ? t.StationCostBase : t.StationCostTop, s.BuildCost, W, at + "BuildCost == its type's StationCost");
                Eq((string)o[8], s.BuildItemId, W, at + "BuildItemId");
                Eq((bool)o[9], s.Expected, W, at + "Expected");
            }
            Eq(-12f, SkiCatalog.StubTipLocalZ, W, "SkiCatalog.StubTipLocalZ (the fixed-grip value, kept)");
            Eq(SkiCatalog.StubTipLocalZ, StationAlign.StubTipLocalZ, W, "StationAlign.StubTipLocalZ == SkiCatalog.StubTipLocalZ");
            Eq(SkiCatalog.StubTipLocalZ, SkiCatalog.StationOf(0, StationRole.Base).StubTipLocalZ, W, "FG base stub == SkiCatalog.StubTipLocalZ");
            Eq(SkiCatalog.StubTipLocalZ, SkiCatalog.StationOf(0, StationRole.Top).StubTipLocalZ, W, "FG top stub == SkiCatalog.StubTipLocalZ");
            StationDocks();
        }

        private static void StationDocks()
        {
            const string W = "catalog-stations";
            // The docks at the track rope (SkiTram{Base,Top}StationA .manifest.json prefab_contract.docks[0..1].rope) and the carrier host
            // (the tram base only). Literal oracle.
            const float N = float.NaN;
            object[][] docks =
            {
                // prefab, DockLocalA (x, y, z), DockLocalB (x, y, z), HostsCarriers
                new object[] { "SkiBaseStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiTopStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiDQBaseStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiDQTopStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiGondolaBaseStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiGondolaTopStationBuilding", N, N, N, N, N, N, false },
                // The base's 6 x 3 lot puts its axis at x +4.00 (the game negates FBX x): A = +X bay, B = -X bay
                new object[] { "SkiTramBaseStationBuilding", 9.50f, 16.00f, -5.50f, -1.50f, 16.00f, -5.50f, true },
                new object[] { "SkiTramTopStationBuilding", -5.50f, 16.00f, -5.50f, 5.50f, 16.00f, -5.50f, false },
                new object[] { "SkiTBarBaseStationBuilding", N, N, N, N, N, N, false },
                new object[] { "SkiTBarTopStationBuilding", N, N, N, N, N, N, false },
            };
            Eq(docks.Length, SkiCatalog.Stations.Count, W, "Stations.Count (dock oracle)");
            for (int i = 0; i < docks.Length && i < SkiCatalog.Stations.Count; i++)
            {
                object[] o = docks[i];
                StationDef s = SkiCatalog.Stations[i];
                string at = "station " + i + " '" + o[0] + "' ";
                Eq((string)o[0], s.Prefab, W, at + "Prefab (dock oracle order)");
                Check(SameOrNaN(new float3((float)o[1], (float)o[2], (float)o[3]), s.DockLocalA), W,
                      at + "DockLocalA " + s.DockLocalA + ", want (" + o[1] + ", " + o[2] + ", " + o[3] + ")");
                Check(SameOrNaN(new float3((float)o[4], (float)o[5], (float)o[6]), s.DockLocalB), W,
                      at + "DockLocalB " + s.DockLocalB + ", want (" + o[4] + ", " + o[5] + ", " + o[6] + ")");
                Eq((bool)o[7], s.HostsCarriers, W, at + "HostsCarriers");
            }
            // The hand-made-row constructors keep "no docks, no host" (tests and CT-16's twin build rows with them).
            var legacy = new StationDef("X", StationRole.Base, "fixedGrip", new float3(0f), -12f, 0, "x", true, 0);
            Check(float.IsNaN(legacy.DockLocalA.x) && float.IsNaN(legacy.DockLocalB.z) && !legacy.HostsCarriers, W,
                  "the 9-argument StationDef constructor does not default to NaN docks / no host");
            // The base's two docks are the bays' rope points. The hosted cabin pivots (∓5.50, 6.00, −5.50) sit 10.00 below
            // (grip top 10.50 = 0.50 above the rope, the mover's drop), on the same x / z.
            StationDef tramBase = SkiCatalog.StationOf(3, StationRole.Base);
            LiftTypeDef tram = SkiCatalog.LiftById("tram");
            if (tramBase != null && tram != null)
                CheckNear(Check, 6.00, tramBase.DockLocalA.y - (tram.HangM - tram.GripTopAboveRopeM), 1e-5, W,
                     "tram base DockLocalA.y − (HangM − GripTopAboveRopeM) = the hosted pivot y 6.00");
            // The line axis per row (StubTipLocalX), literal oracle: +4.00 on the tram base (its 6 x 3 lot), 0 elsewhere. A Shuttle
            // station's docks sit +-lane about it (2 x 5.50 apart, centered on the axis). The legacy constructors give 0.
            for (int i = 0; i < SkiCatalog.Stations.Count; i++)
            {
                StationDef s = SkiCatalog.Stations[i];
                float want = s.Prefab == "SkiTramBaseStationBuilding" ? 4.00f : 0f;
                Eq(want, s.StubTipLocalX, W, "station '" + s.Prefab + "' StubTipLocalX (the line axis)");
                if (math.all(math.isfinite(s.DockLocalA)) && math.all(math.isfinite(s.DockLocalB)))
                {
                    CheckNear(Check, s.StubTipLocalX, (s.DockLocalA.x + s.DockLocalB.x) * 0.5, 1e-5, W,
                         "station '" + s.Prefab + "' docks centered on its line axis");
                    // the tram base's A is the +X bay, so B.x - A.x = -11 there (+11 on the top)
                    CheckNear(Check, s.Prefab == "SkiTramBaseStationBuilding" ? -11.0 : 11.0, s.DockLocalB.x - s.DockLocalA.x, 1e-5, W,
                         "station '" + s.Prefab + "' docks 2 x 5.50 apart (the lane gauge, unchanged by the shift)");
                }
            }
            Check(legacy.StubTipLocalX == 0f && new StationDef("Y", StationRole.Base, "tram", new float3(float.NaN), -12f, 0, "y",
                      true, 3, new float3(-5.5f, 16f, -5.5f), new float3(5.5f, 16f, -5.5f), true).StubTipLocalX == 0f, W,
                  "the 9- and 12-argument StationDef constructors keep the line axis at x 0");
        }

        private static bool SameOrNaN(float3 want, float3 got)
        {
            for (int k = 0; k < 3; k++)
            {
                float w = want[k], g = got[k];
                if (float.IsNaN(w) ? !float.IsNaN(g) : w != g)
                    return false;
            }
            return true;
        }

        // ================================================================== CT-7

        private static readonly object[][] ItemOracle =
        {
            // id, prefab, kind, lift type, run kind, strip order.
            new object[] { "sign", "SkiResortGate", BuildItemKind.Sign, "", -1 },
            new object[] { "lodge", "SkiAFrameDayLodge", BuildItemKind.Lodge, "", -1 },
            new object[] { "lodgeHut", "SkiLodgeHut", BuildItemKind.Lodge, "", -1 },
            new object[] { "lodgeMid", "SkiLodgeMid", BuildItemKind.Lodge, "", -1 },
            new object[] { "lodgeSummit", "SkiLodgeSummit", BuildItemKind.Lodge, "", -1 },
            new object[] { "lodgeGrand", "SkiLodgeGrand", BuildItemKind.Lodge, "", -1 },
            new object[] { "busDepot", "SkiBusDepot", BuildItemKind.Depot, "", -1 },
            new object[] { "busStation", "SkiBusStation", BuildItemKind.Depot, "", -1 },
            new object[] { "school", "SkiSchool", BuildItemKind.School, "", -1 },
            new object[] { "patrolHut", "SkiPatrolHut", BuildItemKind.Patrol, "", -1 },
            new object[] { "patrolHQ", "SkiPatrolHQ", BuildItemKind.Patrol, "", -1 },
            new object[] { "baseStation", "SkiBaseStationBuilding", BuildItemKind.Station, "fixedGrip", -1 },
            new object[] { "topStation", "SkiTopStationBuilding", BuildItemKind.Station, "fixedGrip", -1 },
            new object[] { "lift", "SkiChairliftHV", BuildItemKind.Line, "fixedGrip", -1 },
            new object[] { "baseStationDetachable", "SkiDQBaseStationBuilding", BuildItemKind.Station, "detachable", -1 },
            new object[] { "topStationDetachable", "SkiDQTopStationBuilding", BuildItemKind.Station, "detachable", -1 },
            new object[] { "liftDetachable", "SkiDetachableHV", BuildItemKind.Line, "detachable", -1 },
            new object[] { "baseStationGondola", "SkiGondolaBaseStationBuilding", BuildItemKind.Station, "gondola", -1 },
            new object[] { "topStationGondola", "SkiGondolaTopStationBuilding", BuildItemKind.Station, "gondola", -1 },
            new object[] { "liftGondola", "SkiGondolaHV", BuildItemKind.Line, "gondola", -1 },
            new object[] { "baseStationTram", "SkiTramBaseStationBuilding", BuildItemKind.Station, "tram", -1 },
            new object[] { "topStationTram", "SkiTramTopStationBuilding", BuildItemKind.Station, "tram", -1 },
            new object[] { "liftTram", "SkiTramHV", BuildItemKind.Line, "tram", -1 },
            new object[] { "baseStationTbar", "SkiTBarBaseStationBuilding", BuildItemKind.Station, "tbar", -1 },
            new object[] { "topStationTbar", "SkiTBarTopStationBuilding", BuildItemKind.Station, "tbar", -1 },
            new object[] { "liftTbar", "SkiTBarHV", BuildItemKind.Line, "tbar", -1 },
            new object[] { "runNatural", "SkiRunNaturalA", BuildItemKind.Run, "", 3 },
            new object[] { "runGroomed", "SkiRunGroomedA", BuildItemKind.Run, "", 0 },
            new object[] { "runSnowmaking", "SkiRunSnowmakingA", BuildItemKind.Run, "", 1 },
            new object[] { "runNight", "SkiRunNightA", BuildItemKind.Run, "", 2 },
            new object[] { "runCatTrack", "SkiRunCatTrackA", BuildItemKind.Run, "", 4 },
            new object[] { "safetyFence", "SkiSafetyFence", BuildItemKind.Fence, "", -1 },
            new object[] { "ropeLine", "SkiRopeLine", BuildItemKind.Fence, "", -1 },
            new object[] { "snowShed08", "SkiSnowShed08", BuildItemKind.Shed, "", -1 },
            new object[] { "snowShed16", "SkiSnowShed16", BuildItemKind.Shed, "", -1 },
            new object[] { "snowShed24", "SkiSnowShed24", BuildItemKind.Shed, "", -1 },
            new object[] { "groomingShed", "SkiGroomingShed", BuildItemKind.Operations, "", -1 },
            new object[] { "pumpHouse", "SkiPumpHouse", BuildItemKind.Operations, "", -1 },
            new object[] { "avalancheCannon", "SkiAvalancheCannon", BuildItemKind.Cannon, "", -1 },
        };

        private static void BuildItems()
        {
            const string W = "catalog-items";
            Eq(ItemOracle.Length, SkiCatalog.BuildItems.Count, W, "BuildItems.Count");
            for (int i = 0; i < ItemOracle.Length && i < SkiCatalog.BuildItems.Count; i++)
            {
                object[] o = ItemOracle[i];
                BuildItemDef it = SkiCatalog.BuildItems[i];
                string id = (string)o[0];
                string at = "item " + i + " '" + id + "' ";
                Eq(id, it.Id, W, at + "id (strip order)");
                Eq((string)o[1], it.Prefab, W, at + "prefab");
                Eq((BuildItemKind)o[2], it.Kind, W, at + "kind");
                Eq((string)o[3], it.LiftTypeId, W, at + "lift type");
                Eq((int)o[4], (int)it.RunKind, W, at + "run kind");
                Eq(it.Kind == BuildItemKind.Lodge || it.Kind == BuildItemKind.School || it.Kind == BuildItemKind.Patrol || it.Kind == BuildItemKind.Depot, it.IsUpgrade, W, at + "IsUpgrade");
                if (Check(SkiCatalog.TryGetBuildItemDef(id, out BuildItemDef byId), W, at + "TryGetBuildItemDef missed"))
                    Check(byId.Prefab == it.Prefab && byId.Kind == it.Kind, W, at + "TryGetBuildItemDef answered another row");
                if (Check(SkiCatalog.TryGetBuildItem(id, out CatalogName n, out int kind), W, at + "TryGetBuildItem missed"))
                {
                    Eq((string)o[1], n.Name, W, at + "TryGetBuildItem name");
                    Eq(SkiCatalog.TypeNameOf(it.Kind), n.TypeName, W, at + "TryGetBuildItem type");
                    Eq((int)o[4], kind, W, at + "TryGetBuildItem run kind");
                    Eq(id, n.BuildItemId, W, at + "id round trip");
                }
            }
            Check(!SkiCatalog.TryGetBuildItem("nope", out CatalogName none, out int noneKind) && noneKind == -1 && none.Name == null, W,
                  "TryGetBuildItem(\"nope\") answered");
            Check(!SkiCatalog.TryGetBuildItem(null, out _, out _) && !SkiCatalog.TryGetBuildItem("", out _, out _), W,
                  "TryGetBuildItem(null / \"\") answered");
            Check(!SkiCatalog.TryGetBuildItemDef("nope", out BuildItemDef noDef) && noDef.Id == null, W, "TryGetBuildItemDef(\"nope\") answered");
            Eq(5, SkiCatalog.Runs.Count, W, "Runs.Count"); // includes the cat track
            for (int i = 0; i < SkiCatalog.Runs.Count; i++)
            {
                RunDef r = SkiCatalog.Runs[i];
                Check(SkiCatalog.TryGetBuildItem(r.BuildItemId, out CatalogName rn, out int rk) && rk == (int)r.Kind && rn.Name == r.Prefab, W,
                      "run row " + r.Prefab + ": item / kind round trip");
            }
            Eq((byte)0, (byte)RunKind.Groomed, W, "RunKind.Groomed");
            Eq((byte)1, (byte)RunKind.Snowmaking, W, "RunKind.Snowmaking");
            Eq((byte)2, (byte)RunKind.Night, W, "RunKind.Night");
            Eq((byte)3, (byte)RunKind.Natural, W, "RunKind.Natural");
            Eq((byte)4, (byte)RunKind.CatTrack, W, "RunKind.CatTrack");
        }

        // ================================================================== CT-8

        // tools/preflight.ps1 section 7 NAMES, copied verbatim (the ", pending" group 4). PowerShell
        // runs it through [regex]::Match (case-sensitive), like this copy.
        private const string NamesLinePattern =
            @"^\s*public const string \w+\s*=\s*""([^""]+)"";\s*//\s*(\w+Prefab)(?:,\s*item\s+(\w+))?(?:,\s*(pending))?\s*$";
        // The same line with the identifier captured (CT-9 maps `Names.X` to its value).
        private const string NamesIdentPattern =
            @"^\s*public const string (\w+)\s*=\s*""([^""]+)"";\s*//\s*(\w+Prefab)(?:,\s*item\s+(\w+))?(?:,\s*(pending))?\s*$";

        private sealed class NamesLine
        {
            public int LineNo;
            public string Ident, Name, Type, Item;
            public bool Pending;
        }

        private static List<NamesLine> ReadNamesBlock(string w)
        {
            string[] lines = CatalogSource(w);
            if (lines == null)
                return null;
            if (!Markers(lines, "// NAMES-BEGIN", "// NAMES-END", w, out int begin, out int end))
                return null;
            var rx = new Regex(NamesIdentPattern);
            var outList = new List<NamesLine>();
            for (int i = begin + 1; i < end; i++)
            {
                Match m = rx.Match(lines[i]);
                if (!Check(m.Success, w, "line " + (i + 1) + " does not match the NAMES format: " + lines[i].Trim()))
                    continue;
                outList.Add(new NamesLine
                {
                    LineNo = i + 1,
                    Ident = m.Groups[1].Value,
                    Name = m.Groups[2].Value,
                    Type = m.Groups[3].Value,
                    Item = m.Groups[4].Success ? m.Groups[4].Value : null,
                    Pending = m.Groups[5].Success,
                });
            }
            return outList;
        }

        private static void NamesBlockText()
        {
            const string W = "catalog-names-block";
            string[] lines = CatalogSource(W);
            if (lines == null || !Markers(lines, "// NAMES-BEGIN", "// NAMES-END", W, out int begin, out int end))
                return;
            var rx = new Regex(NamesLinePattern);
            var parsed = new List<string>();
            for (int i = begin + 1; i < end; i++)
            {
                Match m = rx.Match(lines[i]);
                if (!Check(m.Success, W, "line " + (i + 1) + " does not match the NAMES format: " + lines[i].Trim()))
                    continue;
                parsed.Add(m.Groups[1].Value + "|" + m.Groups[2].Value + "|" + (m.Groups[3].Success ? m.Groups[3].Value : "") + "|" +
                           (m.Groups[4].Success ? "pending" : ""));
            }
            Eq(50, parsed.Count, W, "names between the markers");
            IReadOnlyList<CatalogName> all = SkiCatalog.AllPrefabNames();
            var expected = new List<string>();
            for (int i = 0; i < all.Count; i++)
                expected.Add(all[i].Name + "|" + all[i].TypeName + "|" + (all[i].BuildItemId ?? "") + "|" + (all[i].Expected ? "" : "pending"));
            Check(string.Join(", ", parsed) == string.Join(", ", expected), W,
                  "NAMES block [" + string.Join(", ", parsed) + "] != AllPrefabNames() in order [" + string.Join(", ", expected) + "]");
        }

        // ================================================================== CT-9

        // One row per line between the markers (check-bundle.js R16 uses the same).
        private const string ItemLinePattern =
            @"^\s*new BuildItemDef\(""(\w+)"",\s*Names\.(\w+),\s*BuildItemKind\.(\w+),\s*""(\w*)"",\s*(-?\d+)\),\s*$";

        private static void BuildItemsBlockText()
        {
            const string W = "catalog-items-block";
            string[] lines = CatalogSource(W);
            if (lines == null || !Markers(lines, "// BUILD-ITEMS-BEGIN", "// BUILD-ITEMS-END", W, out int begin, out int end))
                return;
            // The markers sit INSIDE the braces — the line before BEGIN ends the `= {` opener, the line after END closes.
            Check(lines[begin - 1].Trim() == "{" && lines[end + 1].Trim() == "};", W,
                  "the BUILD-ITEMS markers are not directly inside `{` … `};` (skeptic MUST 8: every line between them is a row)");
            List<NamesLine> names = ReadNamesBlock(W);
            if (names == null)
                return;
            var valueOf = new Dictionary<string, NamesLine>(StringComparer.Ordinal);
            foreach (NamesLine n in names)
                valueOf[n.Ident] = n;
            var rx = new Regex(ItemLinePattern);
            var rows = new List<string[]>();
            for (int i = begin + 1; i < end; i++)
            {
                Match m = rx.Match(lines[i]);
                if (!Check(m.Success, W, "line " + (i + 1) + " inside the BUILD-ITEMS block is not a row: " + lines[i].Trim()))
                    continue;
                rows.Add(new[] { m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value });
            }
            Check(rows.Count > 0, W, "an empty BUILD-ITEMS table");
            Eq(SkiCatalog.BuildItems.Count, rows.Count, W, "text rows vs BuildItems.Count");
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count && i < SkiCatalog.BuildItems.Count; i++)
            {
                string[] r = rows[i];
                BuildItemDef it = SkiCatalog.BuildItems[i];
                string at = "text row " + i + " '" + r[0] + "' ";
                Check(!ids.ContainsKey(r[0]), W, at + "duplicate id");
                ids[r[0]] = i;
                Eq(it.Id, r[0], W, at + "id vs BuildItems[" + i + "]");
                if (Check(valueOf.TryGetValue(r[1], out NamesLine nl), W, at + "Names." + r[1] + " is not a NAMES entry"))
                {
                    Eq(it.Prefab, nl.Name, W, at + "Names." + r[1] + " value vs BuildItems[" + i + "].Prefab");
                    Eq(r[0], nl.Item, W, at + "the NAMES line of Names." + r[1] + " carries item token");
                }
                Eq(it.Kind.ToString(), r[2], W, at + "kind");
                Eq(it.LiftTypeId, r[3], W, at + "lift type");
                Eq(((int)it.RunKind).ToString(CultureInfo.InvariantCulture), r[4], W, at + "run kind");
            }
            foreach (NamesLine n in names)
            {
                if (n.Item == null)
                    continue;
                int count = 0;
                foreach (string[] r in rows)
                {
                    if (r[0] == n.Item)
                    {
                        count++;
                        Check(valueOf.TryGetValue(r[1], out NamesLine target) && target.Name == n.Name, W,
                              "item '" + n.Item + "': row names Names." + r[1] + ", its NAMES token is on '" + n.Name + "'");
                    }
                }
                Eq(1, count, W, "NAMES item token '" + n.Item + "' (" + n.Name + "): table rows with that id");
            }
        }

        // ================================================================== CT-10

        private static void NextActionTable()
        {
            const string W = "catalog-lifetime";
            Act(true, false, 5, 5, CatalogAction.Resolve, W, "dirty resolves, even in a validated frame");
            Act(true, true, 5, 6, CatalogAction.Resolve, W, "a new load retries after a failure");
            Act(false, true, 5, 6, CatalogAction.Serve, W, "no retry storm in a failed load");
            Act(false, false, 5, 5, CatalogAction.Serve, W, "validated this frame");
            Act(false, false, 5, 6, CatalogAction.Validate, W, "first query of a new frame validates");
            Act(false, false, -1, 0, CatalogAction.Validate, W, "initial state (M1): validates zero entities, writes nothing");
            // M2: the system clears dirty and sets validatedFrame BEFORE resolving. So after a failed resolution the
            // state is (dirty F, failed T, v, f). The action is Serve for ANY frame until the next Game / Editor preload.
            Act(false, true, 7, 7, CatalogAction.Serve, W, "M2: failed, same frame");
            Act(false, true, 7, 8, CatalogAction.Serve, W, "M2: failed, next frame");
            Act(false, true, 7, 100000, CatalogAction.Serve, W, "M2: failed, much later");
            Act(false, true, -1, 0, CatalogAction.Serve, W, "M2: failed before any validation");
            Eq((byte)0, (byte)CatalogAction.Serve, W, "CatalogAction.Serve");
            Eq((byte)1, (byte)CatalogAction.Validate, W, "CatalogAction.Validate");
            Eq((byte)2, (byte)CatalogAction.Resolve, W, "CatalogAction.Resolve");
        }

        private static void Act(bool dirty, bool failed, int validated, int frame, CatalogAction want, string w, string what)
        {
            CatalogAction got = SkiCatalog.NextAction(dirty, failed, validated, frame);
            Check(got == want, w, "NextAction(" + dirty + ", " + failed + ", " + validated + ", " + frame + ") = " + got +
                  ", want " + want + " (" + what + ")");
        }

        // ================================================================== CT-11

        /// <summary>catalog/carriers.json (schema 1, the new fields additive). Rows
        /// map to lift types by object_prefab (ByCarrierPrefab). The test compares lift_type and line_prefab when present
        /// (rows gd8 / tram are the cabin lens's: an exact-equality asset gate, test_gondola_tram_seams S11, keeps them as
        /// lift_cabin.CARRIERS writes them, so their line_prefab is the "&lt;line lens&gt;" placeholder or absent).</summary>
        private static void CarriersJson()
        {
            const string W = "catalog-carriers-json";
            string path = CatalogTests.RepoFile("catalog/carriers.json");
            if (!Check(path != null, W, "catalog/carriers.json not found from " + Directory.GetCurrentDirectory() + " or above " +
                                        AppContext.BaseDirectory))
                return;
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception e)
            {
                Check(false, W, "carriers.json does not parse: " + e.GetType().Name + ": " + e.Message);
                return;
            }
            using (doc)
            {
                JsonElement root = doc.RootElement;
                Check(root.TryGetProperty("schema", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number &&
                      schema.GetInt32() == 1, W, "schema is not 1 (MUST 2: lift_chair.py:101-102 rejects any other at import)");
                if (!Check(root.TryGetProperty("carriers", out JsonElement carriers) && carriers.ValueKind == JsonValueKind.Object, W,
                           "no \"carriers\" object"))
                    return;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var notes = new List<string>();
                foreach (JsonProperty row in carriers.EnumerateObject())
                {
                    string at = "row '" + row.Name + "' ";
                    JsonElement r = row.Value;
                    string prefab = Str(r, "object_prefab");
                    LiftTypeDef d = SkiCatalog.ByCarrierPrefab(prefab);
                    if (!Check(d != null, W, at + "object_prefab '" + prefab + "' is no catalog carrier"))
                        continue;
                    Check(seen.Add(d.Id), W, at + "is a second json row for lift type '" + d.Id + "'");
                    string liftType = Str(r, "lift_type");
                    if (liftType != null)
                        Eq(d.Id, liftType, W, at + "lift_type");
                    else
                        notes.Add(row.Name + ": no lift_type (mapped by object_prefab to " + d.Id + ")");
                    string line = Str(r, "line_prefab");
                    if (line != null && !line.StartsWith("<", StringComparison.Ordinal))
                        Eq(d.LinePrefab, line, W, at + "line_prefab");
                    else
                        notes.Add(row.Name + ": line_prefab " + (line ?? "absent") + " (catalog: " + d.LinePrefab + ")");
                    NumEq(r, "seats", d.SeatsPerCarrier, true, W, at);
                    NumEq(r, "speed_mps", d.SpeedMps, false, W, at);
                    NumEq(r, "hang_m", d.HangM, true, W, at);
                    NumEq(r, "grip_top_above_rope_m", d.GripTopAboveRopeM, true, W, at);
                    NumEq(r, "lane_x_m", d.GaugeHalfM, true, W, at);
                    NumEq(r, "seat_top_m", d.SeatTopM, true, W, at);   // the rider datum (CT-18 derives it from the generators)
                    NumEq(r, "seat_z_m", d.SeatZM, true, W, at);
                    // the carrier's half width across the line (the lift tree corridor, 601 e): bench_m / 2 (chairs), max |bounds_lat_m|
                    // (gondola), bounds_lat_half_m (tram). Each row has exactly one of them
                    double halfW = double.NaN;
                    int halfSources = 0;
                    if (Num(r, "bench_m", out double bench)) { halfW = bench / 2.0; halfSources++; }
                    if (r.TryGetProperty("bounds_lat_m", out JsonElement lat) && lat.ValueKind == JsonValueKind.Array && lat.GetArrayLength() == 2)
                    {
                        halfW = Math.Max(Math.Abs(lat[0].GetDouble()), Math.Abs(lat[1].GetDouble()));
                        halfSources++;
                    }
                    if (Num(r, "bounds_lat_half_m", out double latHalf)) { halfW = latHalf; halfSources++; }
                    if (Check(halfSources == 1, W, at + "names its width " + halfSources + " ways (bench_m, bounds_lat_m, bounds_lat_half_m: want one)"))
                        CheckNear(Check, halfW, d.CarrierHalfWidthM, 1e-6, W, at + "carrier half width (json) vs SkiCatalog CarrierHalfWidthM");
                    NumEq(r, "axle_m", d.AxleM, false, W, at);
                    NumEq(r, "spacing_m", d.DesignSpacingM, false, W, at);
                    Check(Num(r, "speed_mps", out _), W, at + "has no speed_mps (round-2-contract §10.2)");
                    // dwell_s == DwellS when present (tram 60). A Shuttle row must carry it (the mover's station stop has one source of truth).
                    NumEq(r, "dwell_s", d.DwellS, d.Mover == MoverKind.Shuttle, W, at);
                    // the split pivots (the doc string's "CT-11 compares the two" covers them too): every row splits, each vector = CarrierPivots
                    if (Check(r.TryGetProperty("split", out JsonElement split) && split.ValueKind == JsonValueKind.Object, W, at + "has no split object"))
                    {
                        VecEq(split, "grip_rope_m", d.Pivots.GripRope, W, at);
                        VecEq(split, "grip_pin_m", d.Pivots.GripPin, W, at);
                        VecEq(split, "body_pin_m", d.Pivots.BodyPin, W, at);
                        Check(Str(split, "body_mesh") != null && Str(split, "grip_mesh") != null, W, at + "split names no body / grip mesh");
                    }
                }
                for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
                    Check(seen.Contains(SkiCatalog.Lifts[i].Id), W, "lift type '" + SkiCatalog.Lifts[i].Id + "' has no carriers.json row");
                if (notes.Count > 0)
                    Console.WriteLine("INFO  " + W + ": " + string.Join("; ", notes));
            }
        }

        private static string Str(JsonElement r, string name)
        {
            return r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static bool Num(JsonElement r, string name, out double value)
        {
            if (r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number)
            {
                value = v.GetDouble();
                return true;
            }
            value = double.NaN;
            return false;
        }

        private static void NumEq(JsonElement r, string name, double want, bool required, string w, string at)
        {
            if (!Num(r, name, out double got))
            {
                Check(!required, w, at + "has no numeric " + name);
                return;
            }
            CheckNear(Check, want, got, 1e-6, w, at + name + " (json) vs SkiCatalog");
        }

        /// <summary>A 3-number json array equals <paramref name="want"/> (float literals, 1e-6).</summary>
        private static void VecEq(JsonElement r, string name, float3 want, string w, string at)
        {
            if (!Check(r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3, w,
                       at + "split." + name + " is not a 3-number array"))
                return;
            for (int i = 0; i < 3; i++)
                CheckNear(Check, want[i], v[i].GetDouble(), 1e-6, w, at + "split." + name + "[" + i + "] (json) vs SkiCatalog Pivots");
        }

        // ================================================================== CT-18

        /// <summary>CT-18 the rider datums (r109): SkiCatalog SeatTopM / SeatZM per lift type, derived from the generators' named
        /// constants read as text (assets/blender/lift_chair.py, lift_cabin.py), so a chair or cabin rebuild that moves the seat fails here.
        /// Literals the generators keep inline are pinned with their line: the tr cushion's 0.09 front (lift_chair.py:968) and its
        /// seat_cx + 0.03 (:971) from back_x -0.45 and seat_depth 0.52 (:861-862, ChairParams), the dq pan (:1113) and cushion (:1255).
        /// Also: the seat this gives sits the sitting clip ON the cushion (SkiCustodyRules.SeatOffset y + SitDatumM = SeatTopM), a cabin
        /// rider stands on the floor, and the pre-r109 offset (y 0, z 0.1) is what the dq datum gives.</summary>
        private static void RiderDatums()
        {
            const string W = "catalog-rider-datum";
            string chair = ReadRepo("assets/blender/lift_chair.py", W), cabin = ReadRepo("assets/blender/lift_cabin.py", W);
            if (chair == null || cabin == null)
                return;
            double lowest = PyNum(chair, "LOWEST_Z", W), hanger = PyNum(chair, "TR_HANGER_LEN", W), thick = PyNum(chair, "TR_SEAT_THICK", W);
            double dqTop = PyNum(chair, "DQ_SEAT_TOP", W);
            // tr: the plank bottom is the lowest point (the generator raises otherwise), its top TR_SEAT_THICK over it, the cushion on it
            CheckNear(Check, lowest, -(hanger + thick / 2.0), 1e-9, W, "lift_chair.py: the tr plank bottom is LOWEST_Z (:191)");
            Check(chair.Contains("prof = cushion_profile(cush_d, 0.09, 0.05, xs=cush_d / 0.50)"), W, "the tr cushion is no longer 0.09 thick at the front (:968)");
            Check(chair.Contains("P(seat_cx + 0.03, m * pitch, seat_top)") && chair.Contains("back_x = -0.45") && chair.Contains("seat_depth: float = 0.52"),
                  W, "the tr cushion center moved (:861-862 back_x / seat_depth, :971 seat_cx + 0.03)");
            LiftTypeDef fg = SkiCatalog.ByCarrierPrefab(SkiCatalog.Names.CarrierFixedGrip);
            CheckNear(Check, thick + 0.09, fg.SeatTopM, 1e-6, W, "fixedGrip SeatTopM = plank top + cushion front");
            CheckNear(Check, -0.45 + 0.52 / 2.0 + 0.03, fg.SeatZM, 1e-6, W, "fixedGrip SeatZM = the cushion center");
            CheckNear(Check, SkiCatalog.FixedGrip.SeatTopM, fg.SeatTopM, 0.0, W, "FixedGrip.SeatTopM alias");
            // dq: DQ_SEAT_TOP is the cushion top = pan top 0.290 + the cushion's 0.110 front; the pan center x 0.073
            Check(chair.Contains("\"seat_top\": DQ_SEAT_TOP, \"pan\": (0.073, 0.262)") && chair.Contains("cushion_profile(0.50, 0.110, 0.067)"),
                  W, "the dq pan or cushion moved (lift_chair.py:1113, :1255)");
            CheckNear(Check, 0.262 + 0.056 / 2.0 + 0.110, dqTop, 1e-9, W, "DQ_SEAT_TOP = pan top + cushion front");
            LiftTypeDef dq = SkiCatalog.LiftById("detachable");
            CheckNear(Check, dqTop, dq.SeatTopM, 1e-6, W, "detachable SeatTopM");
            CheckNear(Check, 0.073, dq.SeatZM, 1e-6, W, "detachable SeatZM");
            // gondola: floor = the lowest point (lift_terminal_detach.py CARRIER_FALLBACK gd8 seat_top_m 0.0); tram: the interior floor
            LiftTypeDef gd = SkiCatalog.LiftById("gondola"), tram = SkiCatalog.LiftById("tram");
            CheckNear(Check, 0.0, gd.SeatTopM, 0.0, W, "gondola SeatTopM");
            Match m = Regex.Match(cabin, @"TRAM_STATION = \{""deck_y"": ([0-9.]+), ""dock_z"": [-0-9.]+, ""track_y"": ([0-9.]+)");
            if (Check(m.Success, W, "lift_cabin.py: TRAM_STATION not found"))
            {
                double deck = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), track = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                CheckNear(Check, deck - (track - (tram.HangM - tram.GripTopAboveRopeM)), tram.SeatTopM, 1e-5, W, "tram SeatTopM = the interior floor (lift_cabin.py:3053)");
            }
            CheckNear(Check, 0.0, gd.SeatZM, 0.0, W, "gondola SeatZM");
            CheckNear(Check, 0.0, tram.SeatZM, 0.0, W, "tram SeatZM");
            // T-bar: the skis on the snow, under and ahead of the crossbar (TBarRules)
            LiftTypeDef tbar = SkiCatalog.LiftById("tbar");
            CheckNear(Check, TBarRules.BarPivot.y - TBarRules.CrossbarM, tbar.SeatTopM, 1e-6, W, "tbar SeatTopM = the skis under the crossbar");
            CheckNear(Check, TBarRules.FeetAheadM, tbar.SeatZM, 1e-6, W, "tbar SeatZM = the skis ahead of the crossbar");
            CheckNear(Check, TBarRules.RestReachM, tbar.HangM, 1e-6, W, "tbar HangM = the reach at rest");
            CheckNear(Check, TBarRules.SpeedMps, tbar.SpeedMps, 0.0, W, "tbar SpeedMps");
            CheckNear(Check, TBarRules.HalfGaugeM, tbar.GaugeHalfM, 0.0, W, "tbar GaugeHalfM");
            CheckNear(Check, TBarRules.StationRopeM, tbar.AimHeightM, 0.0, W, "tbar AimHeightM = the station rope");
            CheckNear(Check, TBarRules.TowerRopeM(TBarRules.Tower41), tbar.AxleM + tbar.RopeSeatM, 1e-5, W, "tbar axle + rope seat = the lowest tower's rope");
            CheckNear(Check, TBarRules.SpanMaxM, tbar.Envelope.MaxPylonM, 0.0, W, "tbar MaxPylonM = the longest span");
            // the seat: the sitting clip on the cushion, the pre-r109 offset from the dq datum, cabins on the floor
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                SkiCustodyRules.SeatLook look = SkiCustodyRules.LookOf(CustodyKindOf(d), d.Id);
                float3 s = SkiCustodyRules.SeatOffset(0, d.SeatsPerCarrier, look, d.SeatTopM, d.SeatZM);
                if (look == SkiCustodyRules.SeatLook.Bar)
                {
                    for (int seat = 0; seat < d.SeatsPerCarrier; seat++)
                    {
                        TBarRules.RiderSeat(seat, out float3 want, out quaternion turn);
                        Check(math.distance(want, SkiCustodyRules.SeatOffset(seat, d.SeatsPerCarrier, look, d.SeatTopM, d.SeatZM)) < 1e-5f &&
                              math.abs(math.dot(turn, SkiCustodyRules.SeatRotation(look))) > 0.999999f, W, d.Id + ": seat " + seat + " is not the place on a pulling bar");
                    }
                    continue;
                }
                Check(SkiCustodyRules.SeatRotation(look).Equals(quaternion.identity), W, d.Id + ": the seat is turned");
                CheckNear(Check, d.SeatTopM, s.y + (look == SkiCustodyRules.SeatLook.Bench ? SkiCustodyRules.SitDatumM : 0f), 1e-6, W, d.Id + ": the rider's seat height");
            }
            float3 legacy = SkiCustodyRules.SeatOffset(1, 4, true), dqSeat = SkiCustodyRules.SeatOffset(1, 4, true, dq.SeatTopM, dq.SeatZM);
            CheckNear(Check, 0.0, legacy.y, 1e-6, W, "pre-r109 seat y");
            CheckNear(Check, 0.1, legacy.z, 1e-6, W, "pre-r109 seat z");
            Check(math.all(math.abs(legacy - dqSeat) < 1e-6f), W, "the dq datum gives the pre-r109 seat (the calibration)");
            float3 fgSeat = SkiCustodyRules.SeatOffset(0, 3, true, fg.SeatTopM, fg.SeatZM);
            Console.WriteLine(FormattableString.Invariant($"INFO  {W}: FG seat y {fgSeat.y:0.000} z {fgSeat.z:0.000} (was 0 / 0.1); DQ y {dqSeat.y:0.000} z {dqSeat.z:0.000}; tram floor {tram.SeatTopM:0.00}"));
        }

        /// <summary>The custody kind of a lift type's carrier, as SkiRiderSystem saves it.</summary>
        private static byte CustodyKindOf(LiftTypeDef d) =>
            d.Mover == MoverKind.Shuttle ? SkiCustodyRules.KindCarriage : d.Id == "gondola" ? SkiCustodyRules.KindCabin : SkiCustodyRules.KindChair;

        /// <summary>CT-19 the riders' room (a tram crowd must not stand through its long walls, x 1.8 against a 1.85 hull). Every
        /// seat SkiCustodyRules.SeatOffset gives, its body included (BodyHalfXM across, BodyHalfZM along; a sitting rider's pelvis), lies
        /// inside the lift type's RoomHalfXM / RoomHalfZM around (0, SeatZM); the rooms lie inside the hulls: the tram's from the T profile's
        /// floor knot (lift_cabin.py), the gondola's from carriers.json gd8 bounds.</summary>
        private static void RiderRooms()
        {
            const string W = "catalog-rider-room";
            const float BodyHalfXM = 0.25f, BodyHalfZM = 0.15f, WallM = 0.05f;
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                SkiCustodyRules.SeatLook look = SkiCustodyRules.LookOf(CustodyKindOf(d), d.Id);
                bool bench = look == SkiCustodyRules.SeatLook.Bench;
                Eq((byte)(d.Id == "fixedGrip" || d.Id == "detachable" ? SkiCustodyRules.SeatLook.Bench : d.Id == "tbar" ? SkiCustodyRules.SeatLook.Bar : SkiCustodyRules.SeatLook.Floor), (byte)look, W, d.Id + " seat look");
                Check(d.RoomHalfXM > 0f && d.RoomHalfZM > 0f, W, d.Id + ": no room set");
                int n = d.SeatsPerCarrier, bad = 0;
                float worstX = 0f, worstZ = 0f;
                for (int i = 0; i < n; i++)
                {
                    float3 s = SkiCustodyRules.SeatOffset(i, n, look, d.SeatTopM, d.SeatZM);
                    float x = math.abs(s.x) + BodyHalfXM, z = math.abs(s.z - d.SeatZM) + (bench ? 0f : BodyHalfZM);
                    worstX = math.max(worstX, x);
                    worstZ = math.max(worstZ, z);
                    if (x > d.RoomHalfXM + 1e-4f || z > d.RoomHalfZM + 1e-4f)
                        bad++;
                }
                Check(bad == 0, W, FormattableString.Invariant($"{d.Id}: {bad} of {n} riders reach out of the room (worst {worstX:0.00} x {worstZ:0.00} m, room {d.RoomHalfXM:0.00} x {d.RoomHalfZM:0.00})"));
                Console.WriteLine(FormattableString.Invariant($"INFO  {W}: {d.Id} {n} riders reach {worstX:0.00} x {worstZ:0.00} m of {d.RoomHalfXM:0.00} x {d.RoomHalfZM:0.00}"));
            }
            string cabin = ReadRepo("assets/blender/lift_cabin.py", W), carriers = ReadRepo("catalog/carriers.json", W);
            if (cabin == null || carriers == null)
                return;
            // the tram hull at its floor: the profile's second knot (z, travel half, lateral half) = the band foot (7.70 x 3.70)
            Match m = Regex.Match(cabin, @"profile=\(\(0\.00, [0-9.]+, [0-9.]+\), \(([0-9.]+), ([0-9.]+), ([0-9.]+)\)");
            if (Check(m.Success, W, "lift_cabin.py: the tram T profile not found"))
            {
                double along = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), across = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                LiftTypeDef tram = SkiCatalog.LiftById("tram");
                Check(tram.RoomHalfXM <= across - WallM && tram.RoomHalfZM <= along - WallM, W,
                      FormattableString.Invariant($"tram room {tram.RoomHalfXM:0.00} x {tram.RoomHalfZM:0.00} not inside the hull {across:0.00} x {along:0.00} less the wall"));
            }
            Match g = Regex.Match(carriers, @"""gd8"":[^}]*?""bounds_lat_m"":\s*\[(-?[0-9.]+),\s*(-?[0-9.]+)\],\s*""bounds_travel_half_m"":\s*([0-9.]+)", RegexOptions.Singleline);
            if (Check(g.Success, W, "carriers.json: gd8 bounds not found"))
            {
                double lat = math.min(-double.Parse(g.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(g.Groups[2].Value, CultureInfo.InvariantCulture));
                double trav = double.Parse(g.Groups[3].Value, CultureInfo.InvariantCulture);
                LiftTypeDef gd = SkiCatalog.LiftById("gondola");
                Check(gd.RoomHalfXM <= lat - WallM && gd.RoomHalfZM <= trav - WallM, W,
                      FormattableString.Invariant($"gondola room {gd.RoomHalfXM:0.00} x {gd.RoomHalfZM:0.00} not inside the bounds {lat:0.00} x {trav:0.00} less the wall"));
            }
        }

        private static string ReadRepo(string rel, string w)
        {
            string p = RepoFile(rel);
            return Check(p != null, w, rel + " not found") ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }

        /// <summary>A top-level python constant <c>NAME = number</c> read from the generator text.</summary>
        private static double PyNum(string py, string name, string w)
        {
            Match m = Regex.Match(py, "(?m)^" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)");
            Check(m.Success, w, "python constant " + name + " not found");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN;
        }

        // ================================================================== CT-12

        /// <summary>gamedata-mirror drift, Expected names, and pending names whose file is already in the mirror (the sign stays at its shipped
        /// cost, so there is no allow-list). The mirror's .Prefab text is positional JSON (unquoted $fstrref
        /// values), so the test reads fields with a regex on the text (UTF-8, no BOM). A mirror file that is not found gives one FAIL.</summary>
        private static void MirrorDrift()
        {
            const string W = "catalog-mirror";
            int compared = 0, skipped = 0;
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                if (!d.LineExpected && !InMirror(d.LinePrefab))
                {
                    skipped++;
                    continue;
                }
                string line = Mirror(d.LinePrefab, W);
                if (line != null)
                {
                    compared++;
                    MirrorNum(line, RootField("m_MaxPylonDistance"), d.Envelope.MaxPylonM, W, d.LinePrefab + " m_MaxPylonDistance");
                    MirrorNum(line, RootField("m_MaxSlopeSteepness"), d.Envelope.SlopeMax, W, d.LinePrefab + " m_MaxSlopeSteepness");
                    MirrorNum(line, RootField("m_Hanging"), d.Envelope.NetHanging, W, d.LinePrefab + " m_Hanging");
                    // The rope lanes sag as the net does: the engine cuts the terrain to the net's curve (+ HeightRange.min - 2). So
                    // equal sag keeps every carrier above the cut on any span (the CT-15 clearance bound with no sag difference).
                    CheckNear(Check, d.Envelope.NetHanging, d.Envelope.LaneHanging, 1e-6, W, d.Id + " rope lane m_Hanging == net m_Hanging");
                    foreach (string lane in RopeLanes(d.Id))
                    {
                        string laneText = Mirror(lane, W);
                        if (laneText != null)
                            MirrorNum(laneText, @"""m_Hanging"":\s*(-?[0-9.]+)", d.Envelope.LaneHanging, W, lane + " m_Hanging");
                    }
                    MirrorNum(line, @"""m_ElevationRange"":\s*\{[^{}]*?""max"":\s*(-?[0-9.]+)", d.Envelope.ElevationMaxM, W,
                              d.LinePrefab + " PlaceableNet m_ElevationRange.max");
                    int spaced = 0;
                    foreach (Match m in Regex.Matches(line, @"""m_Spacing"":\s*(-?[0-9.]+)"))
                    {
                        double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (v <= 0)
                            continue;
                        spaced++;
                        CheckNear(Check, d.SpacingM, v, 1e-6, W, d.LinePrefab + " NetSubObjects m_Spacing (D1: the catalog's SpacingM)");
                    }
                    Check(d.Mover != MoverKind.Loop || spaced > 0, W, d.LinePrefab + ": no NetSubObjects row with m_Spacing > 0 (a Loop line spawns its carriers)");
                }
                string piece = Mirror(d.PiecePrefab, W);
                if (piece != null)
                {
                    compared++;
                    MirrorNum(piece, @"""m_ConstructionCost"":\s*(-?[0-9.]+)", d.LineBuildPer8m, W, d.PiecePrefab + " m_ConstructionCost");
                    MirrorNum(piece, @"""m_ElevationCost"":\s*(-?[0-9.]+)", d.ElevationCostPer10m, W, d.PiecePrefab + " m_ElevationCost");
                    MirrorNum(piece, @"""m_HeightRange"":\s*\{[^{}]*?""min"":\s*(-?[0-9.]+)", d.Envelope.HeightRangeMinM, W,
                              d.PiecePrefab + " m_HeightRange.min");
                    // The collision box follows the hardware (2026-11-05): the planner's crossing rule reads NetHeightRange, and the game
                    // reads the piece. Both ends must agree. The box must cover the rope and reach under the carriers. The terrain cut
                    // ceiling (min + m_MinHeightOffset.y) stays where the old 6..20 / -2 pieces had it.
                    LiftTowerPlanConstants.NetHeightRange(d.Id, out float boxMin, out float boxMax);
                    MirrorNum(piece, @"""m_HeightRange"":\s*\{[^{}]*?""max"":\s*(-?[0-9.]+)", boxMax, W, d.PiecePrefab + " m_HeightRange.max (NetHeightRange)");
                    CheckNear(Check, d.Envelope.HeightRangeMinM, boxMin, 1e-5, W, d.Id + " HeightRangeMinM == NetHeightRange min");
                    MirrorNum(piece, @"""m_MinHeightOffset"":\s*\{[^{}]*?""y"":\s*(-?[0-9.]+)", LiftTowerEdit.PieceMinHeightOffsetM, W,
                              d.PiecePrefab + " m_MinHeightOffset.y (PieceMinHeightOffsetM)");
                    double rope = d.AxleM + d.RopeSeatM, carrierBottom = rope - (d.Mover == MoverKind.Loop ? d.HangM : d.HangM - d.GripTopAboveRopeM);
                    Check(boxMax >= rope + 0.5, W, d.Id + " box max " + boxMax + " under the rope + 0.5 (" + rope.ToString("0.##", CultureInfo.InvariantCulture) + ")");
                    Check(boxMin <= carrierBottom - 0.5, W, d.Id + " box min " + boxMin + " over the carrier bottom - 0.5 (" +
                          carrierBottom.ToString("0.##", CultureInfo.InvariantCulture) + ")");
                    double cut = boxMin + LiftTowerEdit.PieceMinHeightOffsetM, cutWas = (d.Id == "detachable" ? 5.8 : d.Id == "tram" ? 13.75 : d.Id == "tbar" ? 3.0 : 6.0) - 2.0;   // the T-bar's rope hangs lower than 4 m
                    CheckNear(Check, cutWas, cut, 1e-4, W, d.Id + " terrain cut ceiling (box min + m_MinHeightOffset) unchanged");
                }
            }
            foreach (StationDef s in SkiCatalog.Stations)
            {
                if (!s.Expected && !InMirror(s.Prefab))
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(s.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                MirrorNum(text, PlaceableCost, s.BuildCost, W, s.Prefab + " PlaceableObject m_ConstructionCost");
            }
            foreach (LodgeDef d in SkiCatalog.Lodges)
            {
                if (!d.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(d.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                UpgradeFields(text, d.Prefab, d.BuildCost, d.ForbidMultiple, d.PrefabJobs, d.PrefabUpkeep, W);   // the file; Jobs / Upkeep run in game
            }
            foreach (SchoolDef d in SkiCatalog.Schools)
            {
                if (!d.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(d.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                UpgradeFields(text, d.Prefab, d.BuildCost, d.ForbidMultiple, d.PrefabJobs, d.Upkeep, W);   // the file; Jobs run in game
            }
            foreach (DepotDef d in SkiCatalog.Depots)
            {
                if (!d.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(d.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                UpgradeFields(text, d.Prefab, d.BuildCost, false, 0, d.Upkeep, W);
            }
            foreach (OperationsDef d in SkiCatalog.Operations)
            {
                if (!d.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(d.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                UpgradeFields(text, d.Prefab, d.BuildCost, false, 0, d.Upkeep, W);
            }
            foreach (PatrolDef d in SkiCatalog.Patrols)
            {
                if (!d.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(d.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                UpgradeFields(text, d.Prefab, d.BuildCost, d.ForbidMultiple, d.Jobs, d.Upkeep, W);
            }
            foreach (SignDef g in SkiCatalog.Signs)
            {
                if (!g.Expected)
                {
                    skipped++;
                    continue;
                }
                string text = Mirror(g.Prefab, W);
                if (text == null)
                    continue;
                compared++;
                MirrorNum(text, PlaceableCost, g.BuildCost, W, g.Prefab + " PlaceableObject m_ConstructionCost");
            }
            Check(compared >= 6, W, "only " + compared + " mirror file(s) compared (want the FG line, piece, 2 stations, the A-frame, the sign)");
            Console.WriteLine("INFO  " + W + ": " + compared + " mirror prefab(s) compared, " + skipped + " pending row(s) skipped");
        }

        private const string PlaceableCost = @"\|Game\.Prefabs\.PlaceableObject, Game""[^{}]*?""m_ConstructionCost"":\s*(-?[0-9.]+)";

        /// <summary>The own rope lanes of a lift type (PIPELINE constants table). Each sags Envelope.LaneHanging.</summary>
        private static string[] RopeLanes(string typeId)
        {
            switch (typeId)
            {
                case "fixedGrip": return new[] { "SkiFixedGripHaulRope" };
                case "detachable": return new[] { "SkiDetachableHaulRope" };
                case "gondola": return new[] { "SkiGondolaHaulRope" };
                case "tram": return new[] { "SkiTramTrackRope", "SkiTramHaulRope" };
                case "tbar": return new[] { "SkiTBarHaulRope" };
                default: return new string[0];
            }
        }

        private static string RootField(string name)
        {
            return @"(?m)^ {4}""" + name + @""":\s*(-?[0-9.]+)";
        }

        private static void UpgradeFields(string text, string prefab, int cost, bool forbid, int jobs, int upkeep, string w)
        {
            // A converted top-level row has no ServiceUpgrade block; its cost sits on PlaceableObject and
            // the engine's ForbidMultiple is gone (the hub keeps a soft lock). The row constants are unchanged.
            bool topLevel = !text.Contains("Game.Prefabs.ServiceUpgrade, Game");
            MirrorNum(text, topLevel ? PlaceableCost : @"""m_UpgradeCost"":\s*(-?[0-9.]+)", cost, w,
                      prefab + (topLevel ? " PlaceableObject m_ConstructionCost (top-level, T100)" : " ServiceUpgrade m_UpgradeCost"));
            if (!topLevel)
            {
                Match fm = Regex.Match(text, @"""m_ForbidMultiple"":\s*(true|false)");
                if (Check(fm.Success, w, prefab + ": no m_ForbidMultiple in the mirror"))
                    Eq(forbid ? "true" : "false", fm.Groups[1].Value, w, prefab + " m_ForbidMultiple");
            }
            // A roadless mountain row (jobs 0) carries no Workplace at all; the rest keep theirs.
            if (jobs == 0)
                Check(!text.Contains("Game.Prefabs.Workplace, Game"), w, prefab + ": jobs 0 in SkiCatalog but a Workplace in the mirror");
            else
                MirrorNum(text, @"""m_Workplaces"":\s*(-?[0-9.]+)", jobs, w, prefab + " Workplace m_Workplaces");
            MirrorNum(text, @"""m_Upkeep"":\s*(-?[0-9.]+)", upkeep, w, prefab + " ServiceConsumption m_Upkeep");
            if (topLevel)
            {
                // The top-level idiom: billed (CityServiceBuilding) Parks and Recreation (ServiceObject).
                Check(text.Contains("Game.Prefabs.CityServiceBuilding, Game"), w, prefab + ": top-level without CityServiceBuilding (upkeep never billed)");
                Check(text.Contains("5c1f656a5ea20284197a71e4997b4187"), w, prefab + ": top-level without ServiceObject Parks and Recreation");
            }
        }

        private static void MirrorNum(string text, string pattern, double want, string w, string what)
        {
            Match m = Regex.Match(text, pattern);
            if (!Check(m.Success, w, what + ": field not found in the mirror"))
                return;
            double got = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            CheckNear(Check, want, got, 1e-6, w, what + " (mirror) vs SkiCatalog");
        }

        private static bool InMirror(string name) => RepoFile("gamedata-mirror/ImportedData/" + name + "/" + name + ".Prefab") != null;

        private static string Mirror(string name, string w)
        {
            string path = RepoFile("gamedata-mirror/ImportedData/" + name + "/" + name + ".Prefab");
            if (!Check(path != null, w, "gamedata-mirror/ImportedData/" + name + "/" + name + ".Prefab not found (an Expected row needs its mirror)"))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            Check(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), w, name + ".Prefab has a UTF-8 BOM");
            return new UTF8Encoding(false).GetString(bytes);
        }

        // ================================================================== CT-13

        private static void PendingTokens()
        {
            const string W = "catalog-pending";
            List<NamesLine> names = ReadNamesBlock(W);
            if (names == null)
                return;
            int pending = 0;
            foreach (NamesLine n in names)
            {
                if (n.Pending)
                    pending++;
                if (Check(SkiCatalog.TryGetName(n.Name, out CatalogName entry), W, "NAMES line " + n.LineNo + " '" + n.Name + "' is no catalog name"))
                    Check(n.Pending == !entry.Expected, W, "'" + n.Name + "': NAMES token " + (n.Pending ? "pending" : "(none)") +
                          " but its row flag says Expected = " + entry.Expected + " (flip both in one edit)");
            }
            Eq(1, pending, W, "pending tokens in the NAMES block (a type that is not imported yet has them)");
            // Each row's Expected is derived from its names.
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                bool all = d.LineExpected;
                foreach (CarrierDef c in d.Carriers)
                {
                    Eq(SkiCatalog.IsExpected(c.Prefab), c.Expected, W, "carrier '" + c.Prefab + "' flag vs its name");
                    all &= c.Expected;
                }
                Eq(SkiCatalog.IsExpected(d.LinePrefab), d.LineExpected, W, "lift type '" + d.Id + "' LineExpected vs its line name");
                if (d.GripPrefab != null)
                    Eq(SkiCatalog.IsExpected(d.GripPrefab), d.GripExpected, W, "lift type '" + d.Id + "' GripExpected vs its grip name");
                Eq(all, d.Expected, W, "lift type '" + d.Id + "' Expected == line and every carrier expected");
            }
            foreach (StationDef s in SkiCatalog.Stations)
                Eq(SkiCatalog.IsExpected(s.Prefab), s.Expected, W, "station '" + s.Prefab + "' flag vs its name");
            foreach (LodgeDef d in SkiCatalog.Lodges)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "lodge '" + d.Prefab + "' flag vs its name");
            foreach (SchoolDef d in SkiCatalog.Schools)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "school '" + d.Prefab + "' flag vs its name");
            foreach (PatrolDef d in SkiCatalog.Patrols)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "patrol '" + d.Prefab + "' flag vs its name");
            foreach (DepotDef d in SkiCatalog.Depots)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "depot '" + d.Prefab + "' flag vs its name");
            foreach (OperationsDef d in SkiCatalog.Operations)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "operations '" + d.Prefab + "' flag vs its name");
            foreach (SignDef d in SkiCatalog.Signs)
                Eq(SkiCatalog.IsExpected(d.Prefab), d.Expected, W, "sign '" + d.Prefab + "' flag vs its name");
            foreach (RunDef r in SkiCatalog.Runs)
                Check(SkiCatalog.IsExpected(r.Prefab), W, "run '" + r.Prefab + "' is pending (every run is shipped)");
            Check(SkiCatalog.IsExpected(SkiCatalog.MarkerPrefab), W, "the marker is pending");
        }

        // ================================================================== CT-14

        private static void ItemsPerType()
        {
            const string W = "catalog-items-per-type";
            for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
            {
                LiftTypeDef d = SkiCatalog.Lifts[i];
                string suffix = d.Id == "fixedGrip" ? "" : char.ToUpperInvariant(d.Id[0]) + d.Id.Substring(1);
                Eq("lift" + suffix, SkiCatalog.LineItemOf(i), W, d.Id + " LineItemOf");
                Eq("baseStation" + suffix, SkiCatalog.StationItemOf(i, StationRole.Base), W, d.Id + " StationItemOf(Base)");
                Eq("topStation" + suffix, SkiCatalog.StationItemOf(i, StationRole.Top), W, d.Id + " StationItemOf(Top)");
                int bases = 0, tops = 0, lines = 0;
                foreach (BuildItemDef it in SkiCatalog.BuildItems)
                {
                    if (it.LiftTypeId != d.Id)
                        continue;
                    if (it.Kind == BuildItemKind.Line)
                    {
                        lines++;
                        Eq(d.LinePrefab, it.Prefab, W, d.Id + " line item prefab");
                        Eq(d.BuildItemId, it.Id, W, d.Id + " line item id");
                    }
                    else if (it.Kind == BuildItemKind.Station)
                    {
                        StationDef st = SkiCatalog.StationByPrefab(it.Prefab);
                        if (!Check(st != null && st.LiftTypeId == d.Id, W, d.Id + " station item '" + it.Id + "' is not its station"))
                            continue;
                        if (st.Role == StationRole.Base)
                            bases++;
                        else
                            tops++;
                        Eq(st.BuildItemId, it.Id, W, d.Id + " station item id vs the StationDef");
                    }
                    else
                    {
                        Check(false, W, "item '" + it.Id + "' of kind " + it.Kind + " carries lift type '" + it.LiftTypeId + "'");
                    }
                }
                Check(bases == 1 && tops == 1 && lines == 1, W, d.Id + ": " + bases + " base, " + tops + " top, " + lines + " line item(s), want 1 / 1 / 1");
            }
            Check(SkiCatalog.LineItemOf(-1) == null && SkiCatalog.LineItemOf(5) == null && SkiCatalog.LineItemOf(255) == null, W,
                  "LineItemOf out of range answered");
            Check(SkiCatalog.StationItemOf(-1, StationRole.Base) == null && SkiCatalog.StationItemOf(5, StationRole.Top) == null, W,
                  "StationItemOf out of range answered");
            Eq("PowerLinePrefab", SkiCatalog.TypeNameOf(BuildItemKind.Line), W, "TypeNameOf(Line)");
            Eq("SurfacePrefab", SkiCatalog.TypeNameOf(BuildItemKind.Run), W, "TypeNameOf(Run)");
            Eq("NetFencePrefab", SkiCatalog.TypeNameOf(BuildItemKind.Fence), W, "TypeNameOf(Fence)");
            Eq("FencePrefab", SkiCatalog.TypeNameOf(BuildItemKind.Shed), W, "TypeNameOf(Shed)");
            foreach (BuildItemKind k in new[] { BuildItemKind.Sign, BuildItemKind.Lodge, BuildItemKind.School, BuildItemKind.Patrol, BuildItemKind.Station, BuildItemKind.Depot, BuildItemKind.Operations, BuildItemKind.Cannon })
                Eq("BuildingPrefab", SkiCatalog.TypeNameOf(k), W, "TypeNameOf(" + k + ")");
            foreach (BuildItemDef it in SkiCatalog.BuildItems)
            {
                Check((it.Kind == BuildItemKind.Run) == it.Id.StartsWith("run", StringComparison.Ordinal), W,
                      "item '" + it.Id + "': Run items and only they start with \"run\"");
                Check((it.Kind == BuildItemKind.Station || it.Kind == BuildItemKind.Line) == (it.LiftTypeId.Length > 0), W,
                      "item '" + it.Id + "': a lift type exactly on Station / Line items");
            }
        }

        // ================================================================== CT-15

        private static void Arithmetic()
        {
            const string W = "catalog-arithmetic";
            // SubObjectSystem.cs:1743 (1.6.0f1): n = (int)(L / max(1, s) − 0.5f), in float.
            Eq(4, SkiCatalog.EvenSpacingCount(60f, 12f), W, "EvenSpacingCount(60, 12)");
            Eq(3, SkiCatalog.EvenSpacingCount(60f, 15f), W, "EvenSpacingCount(60, 15)");
            Eq(6, SkiCatalog.EvenSpacingCount(57.142857f, 8f), W, "EvenSpacingCount(57.142857, 8)");
            Eq(3, SkiCatalog.EvenSpacingCount(90f, 22.5f), W, "EvenSpacingCount(90, 22.5)");
            Eq(2, SkiCatalog.EvenSpacingCount(90f, 30f), W, "EvenSpacingCount(90, 30)");
            Eq(5, SkiCatalog.EvenSpacingCount(250f, 45f), W, "EvenSpacingCount(250, 45)");
            Eq(3, SkiCatalog.EvenSpacingCount(250f, 60f), W, "EvenSpacingCount(250, 60)");
            Eq(0, SkiCatalog.EvenSpacingCount(29.9f, 30f), W, "EvenSpacingCount(29.9, 30)");
            Eq(0, SkiCatalog.EvenSpacingCount(10f, 30f), W, "EvenSpacingCount(10, 30) (int truncates −0.17 to 0)");
            Eq(7, SkiCatalog.EvenSpacingCount(60f, 8f), W, "EvenSpacingCount(60, 8) (a 60 m edge at 8 m)");
            Eq(9, SkiCatalog.EvenSpacingCount(10f, 0.5f), W, "EvenSpacingCount(10, 0.5) (max(1, s): spacing below 1 m reads as 1)");
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -5f })
            {
                Eq(0, SkiCatalog.EvenSpacingCount(bad, 10f), W, "EvenSpacingCount(" + bad + ", 10)");
                Eq(0, SkiCatalog.EvenSpacingCount(100f, bad), W, "EvenSpacingCount(100, " + bad + ")");
            }

            // The bound: with the prefab at SpacingM a straight course never spawns MORE than
            // floor(loop / SpacingM) − 1 carriers. Course split k = ceil((L − 0.16) / MaxPylon) equal edges
            // (CourseSplitSystem.cs:3493), two rows (both lanes) per edge, loop = 2 × line + 2π × gauge + 2 × (base run +
            // top run). Terminal runs anchor → wheel: FG 7.2 + 5.0, DQ 20.6 + 17.6 (SkiDQ*StationA manifests), gondola
            // 20.4 + 17.4, T-bar 3.26 + 2.28.
            var rng = new System.Random(20261011);
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                if (d.Mover != MoverKind.Loop)
                    continue;
                double runs, lo, hi;
                switch (d.Id)
                {
                    case "fixedGrip": runs = 7.2 + 5.0; lo = 120; hi = 1500; break;
                    case "detachable": runs = 20.6 + 17.6; lo = 180; hi = 2500; break;
                    case "gondola": runs = 20.4 + 17.4; lo = 500; hi = 3500; break;
                    case "tbar": runs = 3.26 + 2.28; lo = TBarRules.MinLengthM; hi = TBarRules.MaxLengthM; break;
                    default: Check(false, W, "no course table for Loop type '" + d.Id + "'"); continue;
                }
                int worstSlack = int.MaxValue;
                for (int t = 0; t < 1000; t++)
                {
                    double lengthM = lo + rng.NextDouble() * (hi - lo);
                    int k = (int)Math.Ceiling((lengthM - 0.16) / d.Envelope.MaxPylonM);
                    float edge = (float)(lengthM / k);
                    int carriers = 2 * k * SkiCatalog.EvenSpacingCount(edge, d.SpacingM);
                    double loop = 2.0 * lengthM + 2.0 * Math.PI * d.GaugeHalfM + 2.0 * runs;
                    int bound = (int)Math.Floor(loop / d.SpacingM) - 1;
                    worstSlack = Math.Min(worstSlack, bound - carriers);
                    if (carriers > bound)
                    {
                        Check(false, W, d.Id + " course " + lengthM.ToString("0.###", CultureInfo.InvariantCulture) + " m: " + carriers +
                              " carriers > floor(loop / " + d.SpacingM + ") − 1 = " + bound);
                        break;
                    }
                }
                Check(worstSlack >= 0, W, d.Id + ": the bound property failed (worst slack " + worstSlack + ")");
            }

            // ApproachPinCeilingM = max(4, HangM + 1.5); HeightRange.min under the clearance bound
            // AxleM − drop − MaxPylon × (laneHanging − netHanging) + 2 − 0.5, drop = HangM (Loop) / HangM − GripTop (Shuttle).
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
            {
                CheckNear(Check, Math.Max(4.0, d.HangM + 1.5), d.ApproachPinCeilingM, 1e-5, W, d.Id + " ApproachPinCeilingM == max(4, HangM + 1.5)");
                double drop = d.Mover == MoverKind.Loop ? d.HangM : d.HangM - d.GripTopAboveRopeM;
                double bound = d.AxleM - drop - d.Envelope.MaxPylonM * (d.Envelope.LaneHanging - d.Envelope.NetHanging) + 2.0 - 0.5;
                Check(d.Envelope.HeightRangeMinM <= bound + 1e-3, W, d.Id + " HeightRangeMinM " + d.Envelope.HeightRangeMinM +
                      " above the §3.3 clearance bound " + bound.ToString("0.###", CultureInfo.InvariantCulture));
            }
        }

        // ================================================================== CT-16

        private static void SanityTwin()
        {
            const string W = "catalog-sanity-twin";
            List<string> clean = Twin(TwinFault.None);
            Check(clean.Count == 0, W, "the clean twin has " + clean.Count + " finding(s): " + string.Join(" | ", clean));
            // The faulty twin also carries a Shuttle row with AccelMps2 0 → 4.
            List<string> bad = Twin(TwinFault.PhaseB);
            Eq(4, bad.Count, W, "findings on the twin with four faults (" + string.Join(" | ", bad) + ")");
            Check(bad.Exists(p => p.Contains("duplicate build item id 'line'")), W, "no duplicate-item-id finding");
            Check(bad.Exists(p => p.Contains("Loop lift type 'a' has SpacingM 0")), W, "no Loop-SpacingM-0 finding");
            Check(bad.Exists(p => p.Contains("station 'TX' names an unknown lift type 'zzz'")), W, "no unknown-type station finding");
            Check(bad.Exists(p => p.Contains("Shuttle lift type 'b' has AccelMps2 0")), W, "no Shuttle-AccelMps2-0 finding");

            // Each shuttle / loop rule alone gives exactly one finding.
            object[][] single =
            {
                new object[] { TwinFault.ShuttleDwellNegative, "Shuttle lift type 'b' has DwellS -1" },
                new object[] { TwinFault.ShuttleNoHost, "Shuttle lift type 'b' has 0 Base station(s) that HostsCarriers" },
                new object[] { TwinFault.ShuttleTopHosts, "station 'ST' of Shuttle type 'b' is a Top station that HostsCarriers" },
                new object[] { TwinFault.ShuttleNaNDock, "station 'ST' of Shuttle type 'b' has DockLocalA" },
                new object[] { TwinFault.LoopDock, "station 'TB' of Loop type 'a' has a dock" },
                new object[] { TwinFault.LoopHosts, "station 'TT' of Loop type 'a' HostsCarriers" },
                new object[] { TwinFault.LoopDwell, "Loop lift type 'a' has AccelMps2 0 / DwellS 5" },
            };
            foreach (object[] s in single)
            {
                List<string> found = Twin((TwinFault)s[0]);
                string want = (string)s[1];
                Check(found.Count == 1 && found[0].Contains(want), W, s[0] + ": want exactly one finding containing \"" + want +
                      "\", got " + found.Count + " (" + string.Join(" | ", found) + ")");
            }
        }

        private enum TwinFault { None, PhaseB, ShuttleDwellNegative, ShuttleNoHost, ShuttleTopHosts, ShuttleNaNDock, LoopDock, LoopHosts, LoopDwell }

        private static List<string> Twin(TwinFault fault)
        {
            bool faults = fault == TwinFault.PhaseB;
            var spec = new LiftTypeSpec
            {
                Id = "a", LinePrefab = "TL", PiecePrefab = "TP", LineItemId = "line", CarrierPrefabs = new[] { "TC" },
                Mover = MoverKind.Loop, Jobs = 1, SeatsPerCarrier = 1, SpeedMps = 1f, GaugeHalfM = 1f, CarrierHalfWidthM = 0.5f, HangM = 1f, SpacingM = faults ? 0f : 8f,
                StationCostBase = 10, StationCostTop = 5, ScoreValue = 1.0, SummerShare = 0.5, LineExpected = true,
                DwellS = fault == TwinFault.LoopDwell ? 5f : 0f,
            };
            // A Shuttle row (the tram's shape) — clean unless a fault names it.
            var shuttle = new LiftTypeSpec
            {
                Id = "b", LinePrefab = "SL", PiecePrefab = "SP", LineItemId = "lineB", CarrierPrefabs = new[] { "SC" },
                Mover = MoverKind.Shuttle, Jobs = 3, SeatsPerCarrier = 100, SpeedMps = 10f, GaugeHalfM = 5.5f, CarrierHalfWidthM = 1.9f, HangM = 10.5f, SpacingM = 0f,
                StationCostBase = 20, StationCostTop = 15, ScoreValue = 1.0, SummerShare = 1.0, LineExpected = true,
                AccelMps2 = faults ? 0f : 0.8f, DwellS = fault == TwinFault.ShuttleDwellNegative ? -1f : 60f,
            };
            var lifts = new List<LiftTypeDef> { new LiftTypeDef(0, spec), new LiftTypeDef(1, shuttle) };
            float3 nan = new float3(float.NaN), dockA = new float3(-5.5f, 16f, -5.5f), dockB = new float3(5.5f, 16f, -5.5f);
            var stations = new List<StationDef>
            {
                fault == TwinFault.LoopDock
                    ? new StationDef("TB", StationRole.Base, "a", new float3(0f, 1f, 0f), -12f, 10, "base", true, 0, dockA, dockB, false)
                    : new StationDef("TB", StationRole.Base, "a", new float3(0f, 1f, 0f), -12f, 10, "base", true, 0),
                new StationDef("TT", StationRole.Top, "a", new float3(0f, 1f, 0f), -12f, 5, "top", true, 0, nan, nan,
                               fault == TwinFault.LoopHosts),
                new StationDef("SB", StationRole.Base, "b", nan, -12f, 20, "baseB", true, 1, dockA, dockB,
                               fault != TwinFault.ShuttleNoHost),
                new StationDef("ST", StationRole.Top, "b", nan, -12f, 15, "topB", true, 1,
                               fault == TwinFault.ShuttleNaNDock ? nan : dockA, dockB, fault == TwinFault.ShuttleTopHosts),
            };
            if (faults)
                stations.Add(new StationDef("TX", StationRole.Base, "zzz", new float3(0f, 1f, 0f), -12f, 0, null, true));
            var items = new List<BuildItemDef>
            {
                new BuildItemDef("base", "TB", BuildItemKind.Station, "a", -1),
                new BuildItemDef("top", "TT", BuildItemKind.Station, "a", -1),
                new BuildItemDef("line", "TL", BuildItemKind.Line, "a", -1),
                new BuildItemDef("baseB", "SB", BuildItemKind.Station, "b", -1),
                new BuildItemDef("topB", "ST", BuildItemKind.Station, "b", -1),
                new BuildItemDef("lineB", "SL", BuildItemKind.Line, "b", -1),
            };
            if (faults)
                items.Add(new BuildItemDef("line", "TL", BuildItemKind.Line, "a", -1));
            var lodges = new List<LodgeDef>();
            var schools = new List<SchoolDef>();
            var patrols = new List<PatrolDef>();
            var signs = new List<SignDef>();
            var runs = new List<RunDef>();
            List<CatalogName> names = SkiCatalog.NameList(lifts, null, stations, lodges, schools, patrols, signs, runs);
            var problems = new List<string>();
            SkiCatalog.CheckRows(problems, lifts, stations, lodges, schools, patrols, signs, runs, items, names);
            return problems;
        }


        private static string[] CatalogSource(string w)
        {
            string path = RepoFile("mod/SkiResortMod/Systems/SkiCatalog.cs");
            if (!Check(path != null, w, "mod/SkiResortMod/Systems/SkiCatalog.cs not found from " + Directory.GetCurrentDirectory() +
                                        " or above " + AppContext.BaseDirectory))
                return null;
            return File.ReadAllLines(path);
        }

        private static bool Markers(string[] lines, string beginMarker, string endMarker, string w, out int begin, out int end)
        {
            begin = -1;
            end = -1;
            int begins = 0, ends = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string tl = lines[i].Trim();
                if (tl == beginMarker)
                {
                    begins++;
                    begin = i;
                }
                else if (tl == endMarker)
                {
                    ends++;
                    end = i;
                }
            }
            return Check(begins == 1 && ends == 1 && begin < end && begin > 0 && end < lines.Length - 1, w,
                         "markers: " + begins + " " + beginMarker + ", " + ends + " " + endMarker);
        }

        /// <summary>A repo file: the current directory first (the documented run is from the ModularSkiResort root), then
        /// walking up from AppContext.BaseDirectory (tests/LiftBatch/bin/&lt;cfg&gt;/net8.0/; the SlopeBatch
        /// Program.cs:4889-4898 precedent). null when not found (the caller writes ONE FAIL).</summary>
        internal static string RepoFile(string rel)
        {
            string native = rel.Replace('/', Path.DirectorySeparatorChar);
            string p = Path.Combine(Directory.GetCurrentDirectory(), native);
            if (File.Exists(p))
                return p;
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                p = Path.Combine(d.FullName, native);
                if (File.Exists(p))
                    return p;
            }
            return null;
        }

        /// <summary>C# source with comments removed (strings, verbatim strings and interpolation holes respected): a port
        /// of mod/SkiResortUI/tools/check-bundle.js stripCsComments (:796-845). Kept for the hub group's R16 twin checks.</summary>
        internal static string StripCsComments(string src)
        {
            int n = src.Length;
            var sb = new StringBuilder(n);
            int i = 0;
            while (i < n)
            {
                char c = src[i];
                if (c == '/' && At(src, i + 1) == '/')
                {
                    while (i < n && src[i] != '\n')
                        i++;
                    continue;
                }
                if (c == '/' && At(src, i + 1) == '*')
                {
                    int e = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    int stop = e < 0 ? n : e + 2;
                    for (int k = i; k < stop; k++)
                        sb.Append(src[k] == '\n' ? '\n' : ' ');   // keep line numbers
                    i = stop;
                    continue;
                }
                if (IsStrStart(src, i))
                {
                    int e = ReadString(src, i);
                    sb.Append(src, i, e - i);
                    i = e;
                    continue;
                }
                if (c == '\'')
                {
                    int e = ReadChar(src, i);
                    sb.Append(src, i, e - i);
                    i = e;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static char At(string s, int j)
        {
            return j >= 0 && j < s.Length ? s[j] : '\0';
        }

        private static bool IsStrStart(string s, int j)
        {
            char a = At(s, j), b = At(s, j + 1);
            return a == '"' || ((a == '$' || a == '@') && (b == '"' || ((b == '$' || b == '@') && At(s, j + 2) == '"')));
        }

        private static int ReadChar(string s, int j)   // 'x' / '\n' / '\''
        {
            int k = j + 1;
            while (k < s.Length && s[k] != '\'' && s[k] != '\n')
                k += s[k] == '\\' ? 2 : 1;
            return Math.Min(k + 1, s.Length);
        }

        private static int ReadString(string s, int j)   // the index just past the string starting at j
        {
            bool verbatim = false, interp = false;
            while (At(s, j) == '$' || At(s, j) == '@')
            {
                if (s[j] == '$')
                    interp = true;
                else
                    verbatim = true;
                j++;
            }
            j++;
            int depth = 0;
            while (j < s.Length)
            {
                char c = s[j];
                if (depth == 0)
                {
                    if (!verbatim && c == '\\')
                    {
                        j += 2;
                        continue;
                    }
                    if (c == '"')
                    {
                        if (verbatim && At(s, j + 1) == '"')
                        {
                            j += 2;
                            continue;
                        }
                        return j + 1;
                    }
                    if (interp && c == '{')
                    {
                        if (At(s, j + 1) == '{')
                        {
                            j += 2;
                            continue;
                        }
                        depth = 1;
                        j++;
                        continue;
                    }
                    j++;
                }
                else
                {
                    if (IsStrStart(s, j))
                    {
                        j = ReadString(s, j);
                        continue;
                    }
                    if (c == '\'')
                    {
                        j = ReadChar(s, j);
                        continue;
                    }
                    if (c == '{')
                        depth++;
                    else if (c == '}')
                        depth--;
                    j++;
                }
            }
            return Math.Min(j, s.Length);
        }

        // ================================================================== CT-17

        /// <summary>The carrier grip round (2026-11-03): every lift type names its grip (Expected since the prefab surgery made the four
        /// grips, flagged like a NAMES token), the grip resolves back to its type and is no carrier, and the pivots are a valid base-pivot set whose
        /// rigid offset is (0, HangM - GripTopAboveRopeM, 0): zero pitch and zero swing put the split carrier exactly where the
        /// one-piece carrier stood. The numbers are PROVISIONAL until the asset build report; this row then pins the reported ones.</summary>
        private static void GripRows()
        {
            const string W = "catalog-grips";
            string[] grips = { "SkiLiftChair4Grip", "SkiLiftChairDQ4Grip", "SkiGondolaCabin8Grip", "SkiTramCarriage", "SkiTBarHangerA" };
            Eq(grips.Length, SkiCatalog.Lifts.Count, W, "one grip per lift type");
            for (int i = 0; i < SkiCatalog.Lifts.Count && i < grips.Length; i++)
            {
                LiftTypeDef d = SkiCatalog.Lifts[i];
                string at = "type '" + d.Id + "'";
                bool tbar = d.Id == "tbar";   // both its parts have their frame at the lowest point of a long bar
                Eq(grips[i], d.GripPrefab, W, at + " GripPrefab");
                Check(ReferenceEquals(d, SkiCatalog.ByGripPrefab(grips[i])), W, at + ": ByGripPrefab does not answer the row");
                Check(SkiCatalog.ByCarrierPrefab(grips[i]) == null, W, at + ": the grip resolves as a carrier (grips are no carriers)");
                Check(d.GripExpected && SkiCatalog.IsExpected(grips[i]), W, at + ": the grip's expected flag");
                Check(SkiCatalog.TryGetName(grips[i], out CatalogName n) && n.Kind == CatalogKind.Grip && n.TypeName == SkiCatalog.TypeCarrier,
                      W, at + ": the grip's catalog name is not a StaticObjectPrefab of kind Grip");
                // The derived row flag (the grip is not part of it).
                Check(d.Expected, W, at + ": the row is not Expected");

                CarrierPivots p = d.Pivots;
                float3 rigid = p.RigidOffset;
                // The T-bar's HangM ends at the crossbar's center, and the stick's lowest vertex is under it.
                float drop = d.HangM - d.GripTopAboveRopeM + (tbar ? TBarRules.BarPivot.y : 0f);
                CheckNear(Check, 0.0, rigid.x, 1e-3, W, at + " rigid offset x (the rope point straight above the body origin)");
                CheckNear(Check, 0.0, rigid.z, 1e-3, W, at + " rigid offset z");
                CheckNear(Check, drop, rigid.y, 1e-3, W, at + " rigid offset y = HangM - GripTopAboveRopeM");
                CheckNear(Check, drop, p.RigidDrop, 1e-3, W, at + " RigidDrop");
                // Base-pivot meshes: nothing below the origin, so the rope point, the pin and the body pin are at y >= 0; the body pin
                // is the body's top region (well above half the drop); the grip is small (its rope point and pin within 1 m of its base).
                Check(p.GripRope.y >= 0f && p.GripPin.y >= 0f && p.BodyPin.y > 0.5f * drop, W,
                      at + ": a pivot below its mesh's base (GripRope.y " + p.GripRope.y + ", GripPin.y " + p.GripPin.y + ", BodyPin.y " + p.BodyPin.y + ")");
                Check(tbar ? math.all(p.GripRope == TBarRules.GripRope) : p.GripRope.y <= 1f && p.GripPin.y <= 1f, W, at + ": a grip pivot more than 1 m above the grip's base");
                // The pendulum frequency stays in the range a hanging carrier has (0.5 to 4 rad/s).
                float omega = CarrierPose.Omega(p.BodyPin.y);
                Check(omega > 0.5f && omega < 4f, W, at + ": omega " + omega + " rad/s");
            }
        }
    }
}
