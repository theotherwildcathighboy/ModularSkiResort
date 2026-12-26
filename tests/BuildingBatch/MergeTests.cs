// Merge an existing building into a ski area (MergeRules, LodgeIdentity). Test groups:
// - MI1-MI4: the identity regression. Every catalog lodge resolves to its own row, tagged or not, exactly as SkiCatalog.LodgeByPrefab.
// - MK1-MK20: the kind classification (MK13-MK20 r79: placeholder lots and industry buildings refused)
// - MS1-MS6: size gates and tier lowering
// - MF1-MF8: cost parity
// - MJ1-MJ5: carried jobs
// - MA1-MA7: the attraction combine and the share term
// - MT1-MT8: states
// - MD1-MD3: the duplicate guard
// - ME1-ME5: the merged building's own efficiency (LackResources ignored)
// - MW1-MW7: would it count (SlopesideIndex); MG81-1..3: the overlay's [cost] line names the first gray lots

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace BuildingBatch
{
    internal static class MergeTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            GrayNames(check);
            WouldCount(check);
            IReadOnlyList<LodgeDef> lodges = SkiCatalog.Lodges;
            check(lodges.Count == 5, "MI0", "the catalog has 5 lodge tiers (" + lodges.Count + ")");

            // MI1-MI4: our own lodges behave exactly as before. The resolver returns the catalog row for our prefab whatever a tag says.
            bool same = true, tagIgnored = true;
            for (int i = 0; i < lodges.Count; i++)
            {
                LodgeDef row = SkiCatalog.LodgeByPrefab(lodges[i].Prefab);
                same &= ReferenceEquals(LodgeIdentity.Resolve(row, false, -1, lodges), row) && row != null && row.Index == i;
                for (int t = -1; t <= lodges.Count; t++)
                    tagIgnored &= ReferenceEquals(LodgeIdentity.Resolve(row, true, t, lodges), row);
            }
            check(same, "MI1", "every catalog lodge resolves to its own row (LodgeByPrefab)");
            check(tagIgnored, "MI2", "a tag on our own lodge never changes its row");
            bool tagged = true;
            for (int t = 0; t < lodges.Count; t++)
                tagged &= ReferenceEquals(LodgeIdentity.Resolve(null, true, t, lodges), lodges[t]);
            check(tagged, "MI3", "a tagged building resolves to the tier it names");
            check(LodgeIdentity.Resolve(null, false, 0, lodges) == null && LodgeIdentity.Resolve(null, true, -1, lodges) == null &&
                  LodgeIdentity.Resolve(null, true, lodges.Count, lodges) == null && SkiCatalog.LodgeByPrefab("CityPark01") == null,
                  "MI4", "untagged, bad tier or a non-catalog prefab resolves to nothing");

            // MK: kinds.
            var basic = new MergeRules.Facts { HasBuilding = true, LotCells = 100 };
            Kind(check, "MK1", "plain decor", basic, MergeRules.Kind.Decor, MergeRules.Refusal.None);
            var f = basic; f.Park = true; f.Service = true;
            Kind(check, "MK2", "P&R park (Park wins over service)", f, MergeRules.Kind.Park, MergeRules.Refusal.None);
            f = basic; f.Signature = true; f.Spawnable = true;
            Kind(check, "MK3", "residential / commercial signature", f, MergeRules.Kind.Signature, MergeRules.Refusal.None);
            f.IndustrialZone = true;
            Kind(check, "MK4", "industrial signature refused", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.Spawnable = true;
            Kind(check, "MK5", "growable refused", f, MergeRules.Kind.None, MergeRules.Refusal.Growable);
            f = basic; f.Service = true;
            Kind(check, "MK6", "other city service refused", f, MergeRules.Kind.None, MergeRules.Refusal.Service);
            f = basic; f.Company = true;
            Kind(check, "MK7", "company / extractor refused", f, MergeRules.Kind.None, MergeRules.Refusal.Company);
            f = basic; f.Park = true; f.HasOwner = true;
            Kind(check, "MK8", "sub-building or upgrade refused", f, MergeRules.Kind.None, MergeRules.Refusal.SubBuilding);
            f = basic; f.Park = true; f.Ours = true;
            Kind(check, "MK9", "our own prefab refused", f, MergeRules.Kind.None, MergeRules.Refusal.Ours);
            f = basic; f.Park = true; f.Transient = true;
            Kind(check, "MK10", "transient state refused", f, MergeRules.Kind.None, MergeRules.Refusal.Transient);
            f = new MergeRules.Facts { LotCells = 100 };
            Kind(check, "MK11", "not a building refused", f, MergeRules.Kind.None, MergeRules.Refusal.NotBuilding);
            f = basic; f.Park = true; f.LotCells = 2;
            Kind(check, "MK12", "a 2x1 pocket park is too small", f, MergeRules.Kind.None, MergeRules.Refusal.TooSmall);
            // r79 (r77 check: "Agriculture Area Placeholder - Grain" / "- Cotton" of an agricultural hub drew green, the card offered a merge)
            f = basic; f.Placeholder = true;
            Kind(check, "MK13", "an extractor area's placeholder lot refused", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.Placeholder = true; f.IndustrialProperty = true; f.LotCells = 2;
            Kind(check, "MK14", "a small placeholder lot is refused, not drawn gray", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.IndustrialProperty = true;
            Kind(check, "MK15", "an industry / extractor / storage building refused", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.Signature = true; f.IndustrialProperty = true;
            Kind(check, "MK16", "a signature with an industry property refused", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.Placeholder = true; f.Park = true;
            Kind(check, "MK17", "a placeholder is refused before the park test", f, MergeRules.Kind.None, MergeRules.Refusal.Industrial);
            f = basic; f.Placeholder = true; f.Ours = true;
            Kind(check, "MK18", "our own prefab keeps its own refusal first", f, MergeRules.Kind.None, MergeRules.Refusal.Ours);
            // MK19: the live facts read the placeholder and the industry properties (source pin)
            string rf = System.IO.File.ReadAllText("mod/SkiResortMod/Systems/SkiMergeSystem.cs");   // Program.ToRepoRoot
            int rfa = rf.IndexOf("internal static MergeRules.Facts ReadFacts(", StringComparison.Ordinal);
            int rfb = rfa < 0 ? -1 : rf.IndexOf("internal static int OwnConstructionCost(", rfa, StringComparison.Ordinal);
            string body = rfa < 0 || rfb < 0 ? "" : rf.Substring(rfa, rfb - rfa);
            check(body.Contains("f.Placeholder = em.HasComponent<PlaceholderBuildingData>(prefab)") &&
                  body.Contains("Game.Buildings.ExtractorProperty") && body.Contains("Game.Buildings.StorageProperty") &&
                  body.Contains("Game.Buildings.IndustrialProperty") && body.Contains("!em.HasComponent<Game.Buildings.OfficeProperty>(building)"),
                  "MK19", "ReadFacts reads the placeholder lot and the industry properties (an office excepted)");
            var lot = new MergeRules.Facts { HasBuilding = true, Placeholder = true, IndustrialProperty = true, LotCells = 100 };
            MergeRules.Kind lotKind = MergeRules.Classify(lot, out MergeRules.Refusal lotWhy);
            check(MergeRules.TintOf(lotKind, lotWhy, false, false) == MergeRules.OverlayTint.None, "MK20", "the overlay draws no placeholder lot (the r77 green candidates)");

            // MS: size gates (aFrame 9, hut 4, mid 16, summit 16, grand 48).
            check(MergeRules.SmallestLot == 4, "MS1", "the smallest lot is the hut's 4 cells");
            check(MergeRules.TierForLot(3) == -1 && MergeRules.TierForLot(4) == 1 && MergeRules.TierForLot(8) == 1, "MS2", "2x2 (Valmerin small): a hut; smaller: none");
            check(MergeRules.TierForLot(9) == 0 && MergeRules.TierForLot(15) == 0, "MS3", "3x3: the A-frame");
            check(MergeRules.TierForLot(16) == 2 && MergeRules.TierForLot(47) == 2, "MS4", "4x4 to 47 cells: the base lodge, never the Summit Lodge");
            check(MergeRules.TierForLot(48) == 4 && MergeRules.TierForLot(26 * 24) == 4, "MS5", "OldCastle01 26x24: the Grand Lodge");
            bool lotFits = true;
            for (int cells = 0; cells <= 700; cells++)
                lotFits &= MergeRules.TierForLot(cells) < 0 ? cells < MergeRules.SmallestLot : MergeRules.TierAllowed(MergeRules.TierForLot(cells), cells);
            check(lotFits, "MS5b", "the size of a lot always fits that lot, and every lot from the smallest up has one");
            check(MergeRules.BestAllowed(4, 25, lodges) == 3 && MergeRules.BestAllowed(2, 9, lodges) == 0 &&
                  MergeRules.BestAllowed(0, 4, lodges) == 1 && MergeRules.BestAllowed(1, 3, lodges) == -1 && MergeRules.BestAllowed(2, 30, lodges) == 2,
                  "MS6", "a lot that shrank lowers the tier to the best one below that fits (Grand on 5x5 -> Summit; Chalet on 3x3 -> A-frame)");

            // MF: cost parity, the research doc's examples.
            LodgeDef aFrame = lodges[0], mid = lodges[2], grand = lodges[4];
            check(MergeRules.MergeFee(aFrame.BuildCost, 0) == 40000 &&
                  MergeRules.MonthlyFee(aFrame.Upkeep, MergeRules.OwnCityUpkeep(MergeRules.Kind.Signature, 5000)) == 1500,
                  "MF1", "a signature as an A-frame: 40,000 once, 1,500 a month (renters pay its own upkeep)");
            check(MergeRules.MergeFee(grand.BuildCost, 4800000) == 0 &&
                  MergeRules.MonthlyFee(grand.Upkeep, MergeRules.OwnCityUpkeep(MergeRules.Kind.Park, 240000)) == 0,
                  "MF2", "OldCastle01 as a Grand lodge: nothing once, nothing a month");
            check(MergeRules.MergeFee(mid.BuildCost, 56000) == 144000 &&
                  MergeRules.MonthlyFee(mid.Upkeep, MergeRules.OwnCityUpkeep(MergeRules.Kind.Park, 12500)) == 0,
                  "MF3", "CityPark04 as a Chalet: 144,000 once, 0 a month");
            check(MergeRules.MergeFee(grand.BuildCost, 42000) == 1158000 &&
                  MergeRules.MonthlyFee(grand.Upkeep, MergeRules.OwnCityUpkeep(MergeRules.Kind.Park, 8500)) == 1500,
                  "MF4", "CityPark03 as a Grand lodge: 1,158,000 once, 1,500 a month");
            check(MergeRules.OwnCityUpkeep(MergeRules.Kind.Decor, 900) == 0, "MF5", "decor costs the city nothing of its own");
            check(MergeRules.MergeFee(40000, -5) == 40000 && MergeRules.MonthlyFee(3000, -1) == 3000, "MF8", "negative own costs read as 0");

            // MJ: carried jobs.
            check(MergeRules.TierJobs(lodges[0]) == 4 && MergeRules.TierJobs(lodges[1]) == 2 && MergeRules.TierJobs(lodges[2]) == 8 &&
                  MergeRules.TierJobs(lodges[3]) == 6 && MergeRules.TierJobs(lodges[4]) == 16, "MJ1", "tier jobs 4, 2, 8, 6, 16");
            check(MergeRules.CarriedJobs(grand, 30) == 0, "MJ2", "OldCastle01 (30 own) as Grand carries 0");
            check(MergeRules.CarriedJobs(aFrame, 0) == 4, "MJ3", "a signature as an A-frame carries 4");
            check(MergeRules.CarriedJobs(mid, 5) == 3, "MJ4", "a park with 5 own jobs as a Chalet carries 3");
            check(MergeRules.CarriedJobs(null, 0) == 0, "MJ5", "no row, no jobs");

            // MA: attraction.
            check(MergeRules.Combine(185, 100) == 210, "MA1", "LandhausDresden 185 with a share of 100 writes 210 (the P0 probe's value)");
            check(MergeRules.Combine(0, 37) == 37 && MergeRules.Combine(37, 0) == 37, "MA2", "either part alone passes through");
            check(MergeRules.Combine(-4, 3) == 3, "MA3", "a negative V reads as 0");
            double v = 185, p = 100, c = MergeRules.Combine(185, 100);
            check(Math.Abs(c * c - (v * v + p * p)) <= 2 * c + 1, "MA4", "a^2 = V^2 + P^2 within rounding: own tourism kept, the share added");
            check(MergeRules.IsOwnSlice(9, 9) && !MergeRules.IsOwnSlice(10, 9), "MA5", "V is read only on the building's own slice");
            check(MergeRules.ShareTerm(100) == 1.0 && MergeRules.ShareTerm(0) == 0.0 && MergeRules.ShareTerm(-3) == 0.0, "MA6",
                  "the share term is P^2 / 10^4, 0 for no write");
            // MA7: a merged park (V 185, P 100) among two other providers (300, 50). The resort's share is P^2 / sum(a^2) of the city's
            // providers with a = its own write. The share term is what the write added to its term, within rounding.
            int a = MergeRules.Combine(185, 100);
            double sAll = (a * (double)a + 300.0 * 300.0 + 50.0 * 50.0) / 10000.0;
            double sharePct = 100.0 * MergeRules.ShareTerm(100) / sAll;
            double expected = 100.0 * 100.0 * 100.0 / (a * (double)a + 300.0 * 300.0 + 50.0 * 50.0);
            double added = (a * (double)a - 185.0 * 185.0) / 10000.0;
            check(Math.Abs(sharePct - expected) < 1e-9 && Math.Abs(added - MergeRules.ShareTerm(100)) <= (2.0 * a + 1.0) / 10000.0, "MA7",
                  "a merged park's share = P^2 / sum(a^2) (" + sharePct.ToString("0.###") + " %); own tourism V stays the city's");

            // MA8 to MA10: a tick of the provider. The area's share goes with the tick on which the building stops to count.
            int maV = 185;
            byte maKnown = 1;
            check(MergeRules.TryProvider(ref maV, ref maKnown, 210, 0, false, false, out int maNow) && maNow == 185 && maV == 185, "MA8",
                  "a building that is not counted any more is back at its own 185 on any tick");
            int ruinV = 185;
            byte ruinKnown = 1;
            bool maSteady = true;
            for (int tick = 0, provider = 210; tick < 5; tick++)
            {
                maSteady &= MergeRules.TryProvider(ref ruinV, ref ruinKnown, provider, 0, true, true, out int ruin) && ruin == 185 && ruinV == 185;
                provider = ruin;
            }
            check(maSteady, "MA9", "a ruin's own slice never takes our 210 for its own value: vanilla writes no ruin");
            int maLost = 0, maFresh = 0;
            byte maLostKnown = 0, maFreshKnown = 0;
            check(MergeRules.TryProvider(ref maLost, ref maLostKnown, 210, 0, true, true, out int maAfter) && maAfter == 0 &&
                  !MergeRules.TryProvider(ref maFresh, ref maFreshKnown, 210, 100, false, false, out _) && maFreshKnown == 0 &&
                  MergeRules.TryProvider(ref maFresh, ref maFreshKnown, 185, 100, true, false, out int maFirst) && maFirst == 210 && maFresh == 185, "MA10",
                  "after a load a ruin counts 0; a building waits for its own slice, then 185 with a share of 100 writes 210");

            // MT: states.
            check(MergeRules.StateOf(false, true, false, false, true, true) == MergeRules.State.Unknown, "MT1", "unknown before the first recompute");
            check(MergeRules.StateOf(true, false, false, false, true, true) == MergeRules.State.AssetMissing, "MT2", "a prefab that no longer qualifies");
            check(MergeRules.StateOf(true, true, true, false, true, true) == MergeRules.State.Destroyed, "MT3", "destroyed");
            check(MergeRules.StateOf(true, true, false, false, false, true) == MergeRules.State.NoArea, "MT4", "no sign within the tether");
            check(MergeRules.StateOf(true, true, false, false, true, false) == MergeRules.State.TooFar, "MT5", "too far from the runs");
            check(MergeRules.StateOf(true, true, false, true, true, true) == MergeRules.State.Inactive, "MT6", "switched off");
            check(MergeRules.StateOf(true, true, false, false, true, true) == MergeRules.State.Counted, "MT7", "counted");
            check(MergeRules.InArea(MergeRules.State.Inactive) && !MergeRules.Billed(MergeRules.State.Inactive) &&
                  MergeRules.Billed(MergeRules.State.Counted) && !MergeRules.InArea(MergeRules.State.TooFar), "MT8",
                  "an Inactive one is listed but not billed; a far one neither");

            // MD: duplicates and serials.
            check(MergeRules.IsDuplicateLoser(new EntityRef(20, 1), new EntityRef(10, 1)) &&
                  !MergeRules.IsDuplicateLoser(new EntityRef(10, 1), new EntityRef(20, 1)), "MD1", "the later entity loses the serial");
            check(MergeRules.NextSerial(0) == 1 && MergeRules.NextSerial(7) == 8, "MD2", "serials count up from 1");
            check(MergeRules.NextSerial(int.MaxValue) == int.MaxValue, "MD3", "the serial saturates");

            // MO: the hub-armed merge overlay (P2.6): tints from the merge card's own classification, and when it disarms / rebuilds.
            MergeRules.OverlayTint TintFor(MergeRules.Facts f, bool merged, bool hotel = false)
            {
                MergeRules.Kind k = MergeRules.Classify(f, out MergeRules.Refusal r);
                return MergeRules.TintOf(k, r, merged, hotel);
            }
            check(TintFor(new MergeRules.Facts { HasBuilding = true, LotCells = 100 }, false) == MergeRules.OverlayTint.Allowed, "MO1",
                  "a decor building with a big lot is green");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Park = true, LotCells = MergeRules.SmallestLot }, false) == MergeRules.OverlayTint.Allowed, "MO2",
                  "a park exactly at the smallest tier's lot is green");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Park = true, LotCells = MergeRules.SmallestLot - 1 }, false) == MergeRules.OverlayTint.TooSmall, "MO3",
                  "a park one cell under every tier is gray");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Signature = true, LotCells = 1 }, false) == MergeRules.OverlayTint.TooSmall, "MO4",
                  "a tiny signature is gray");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Spawnable = true, LotCells = 100 }, false) == MergeRules.OverlayTint.None &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Service = true, LotCells = 100 }, false) == MergeRules.OverlayTint.None &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Ours = true, LotCells = 100 }, false) == MergeRules.OverlayTint.None &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Signature = true, IndustrialZone = true, LotCells = 100 }, false) == MergeRules.OverlayTint.None,
                  "MO5", "growables, services, our own buildings and industrial signatures are never drawn");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Transient = true, LotCells = 100 }, false) == MergeRules.OverlayTint.None &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Spawnable = true, LotCells = 1 }, false) == MergeRules.OverlayTint.None, "MO6",
                  "a transient building, and a small growable (wrong kind before size), are not drawn");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, LotCells = 100 }, true) == MergeRules.OverlayTint.None, "MO7",
                  "an already merged building is not drawn (the Buildings view lists it)");
            check(TintFor(new MergeRules.Facts { HasBuilding = true, Spawnable = true, LotCells = 100 }, false, true) == MergeRules.OverlayTint.Hotel &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Signature = true, LotCells = 1 }, false, true) == MergeRules.OverlayTint.Hotel &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, Signature = true, LotCells = 100 }, false, true) == MergeRules.OverlayTint.Allowed &&
                  TintFor(new MergeRules.Facts { HasBuilding = true, LotCells = 100 }, true, true) == MergeRules.OverlayTint.None, "MO7b",
                  "a hotel of a ski area is blue, a zoned one too; one that can be a lodge is green; one that is a lodge is not drawn");
            check(MergeRules.NextArmed(false, 1, false, false, false, true) && !MergeRules.NextArmed(true, 0, false, false, false, true) &&
                  MergeRules.NextArmed(true, -1, false, false, false, true) && !MergeRules.NextArmed(false, -1, false, false, false, true), "MO8",
                  "the button arms and disarms; no event keeps the state");
            check(!MergeRules.NextArmed(true, -1, true, false, false, true) && !MergeRules.NextArmed(true, -1, false, true, false, true) &&
                  !MergeRules.NextArmed(true, -1, false, false, true, true), "MO9", "Escape, a merge and a load disarm");
            check(!MergeRules.NextArmed(false, 1, true, false, false, true) && !MergeRules.NextArmed(false, 1, false, true, false, true) &&
                  !MergeRules.NextArmed(false, 1, false, false, true, true), "MO10", "a disarm event wins over an arm press in the same frame");
            check(!MergeRules.NextArmed(false, 1, false, false, false, false) && !MergeRules.NextArmed(true, -1, false, false, false, false), "MO11",
                  "no Welcome Sign: never armed");
            check(MergeRules.OverlayRebuild(true, true, 5, 5, 10, 10, false), "MO12", "arming builds the list");
            check(!MergeRules.OverlayRebuild(true, false, 5, 5, 10, 10, false), "MO13", "nothing changed: no rebuild (never every frame)");
            check(MergeRules.OverlayRebuild(true, false, 6, 5, 10, 10, false) && MergeRules.OverlayRebuild(true, false, 5, 5, 11, 10, false) &&
                  MergeRules.OverlayRebuild(true, false, 5, 5, 10, 10, true), "MO14", "the areas, the building count or an unmerge rebuild it");
            check(!MergeRules.OverlayRebuild(false, true, 6, 5, 11, 10, true), "MO15", "never while disarmed");
            check(!MergeRules.MoveRebuildDue(false, 1000), "MO18", "609: no move, no rebuild however long ago the last build was");
            check(!MergeRules.MoveRebuildDue(true, MergeRules.MoveRebuildFrames - 1) && MergeRules.MoveRebuildDue(true, MergeRules.MoveRebuildFrames),
                  "MO19", "609: a move rebuilds once MoveRebuildFrames have passed since the last build (a drag rebuilds twice a second at most)");
            check(MergeRules.FirstMergeTooFar(true, false), "MO20", "617: a building out of reach of existing trails and lift stations is refused (too far)");
            check(!MergeRules.FirstMergeTooFar(true, true), "MO21", "617: a near building is taken");
            check(!MergeRules.FirstMergeTooFar(false, false), "MO22", "617: no slopeside geometry at all (before the first recompute) is not a far refusal");
            // MO16-MO17 (r31): a right click in the world disarms like Escape; a right drag (camera turn) and a press on a panel do not.
            check(MergeRules.RightClickDisarms(true, 0f) && MergeRules.RightClickDisarms(true, MergeRules.RightClickPixels) &&
                  !MergeRules.NextArmed(true, -1, MergeRules.RightClickDisarms(true, 3f), false, false, true), "MO16",
                  "a right click over the world (moved at most 6 px) disarms");
            check(!MergeRules.RightClickDisarms(true, MergeRules.RightClickPixels + 0.5f) && !MergeRules.RightClickDisarms(true, 200f) &&
                  !MergeRules.RightClickDisarms(false, 0f) && MergeRules.NextArmed(true, -1, MergeRules.RightClickDisarms(false, 0f), false, false, true) &&
                  MergeRules.RightClickPixels == 6f, "MO17", "a right drag and a right click on a panel keep the overlay armed");

            // ME1-ME5: a merged building's vanilla LackResources never reaches the area (the off-season 0 % / 99 % flap, Corwen 2026-11-17).
            check(MergeRules.OwnFactor(true, 0f) == 1f && MergeRules.OwnFactor(true, 1f) == 1f, "ME1",
                  "LackResources reads as 1 whatever vanilla wrote (0 on a tick that produced nothing)");
            check(MergeRules.OwnFactor(false, 0f) == 0f && MergeRules.OwnFactor(false, 0.5f) == 0.5f && MergeRules.OwnFactor(false, 1f) == 1f,
                  "ME2", "every other factor counts as read (a power cut or a budget cut still shows)");
            // The off-season fold: the merged building is the only active lodge (5 own lodges closed), so the mean is its value alone.
            // Its buffer: ServiceBudget 1, LackResources 0. The sign: 0.99 with staffing 1 (the pass's log: "sign now 99 %" / "0 %").
            float[] read = { 1f, 0f };                               // as vanilla's buffer holds it
            float[] folded = { MergeRules.OwnFactor(false, 1f), MergeRules.OwnFactor(true, 0f) };
            float before = OffSeasonArea(0.99f, SkiResortScore.SignEfficiency(read, 2), SkiCatalog.Lodges[2].B);
            float after = OffSeasonArea(0.99f, SkiResortScore.SignEfficiency(folded, 2), SkiCatalog.Lodges[2].B);
            check(before == 0f, "ME3", "regression shape: the raw buffer zeroes the area (" + before + ")");
            check(after == 0.99f, "ME4", "with the rule the area keeps the sign's 99 % (" + after + ")");
            // In season the own lodges dilute it, but the flag still moved the mean: with the rule the merged lodge's tick no longer counts.
            float[] withShortage = { MergeRules.OwnFactor(false, 1f), MergeRules.OwnFactor(true, 0f), MergeRules.OwnFactor(false, 0.5f) };
            check(SkiResortScore.SignEfficiency(withShortage, 3) == 0.5f, "ME5",
                  "a real factor (budget 50 %) still lowers the merged lodge next to an ignored LackResources");
        }

        /// <summary>The area efficiency with one carried (merged) lodge in the mean: SchoolLinkRules.AreaEfficiency over
        /// MountainJobsRules.MountainEfficiency, as SkiResortAttractivenessSystem.FoldLodgeEfficiency does it (sign staffing 1).</summary>
        private static float OffSeasonArea(float sign, float own, double weight)
        {
            float signTerm = MountainJobsRules.SignTerm(sign, sign, true);
            double sum = weight * MountainJobsRules.MountainEfficiency(own, 1f);
            return SchoolLinkRules.AreaEfficiency(signTerm, sum, weight);
        }

        private static void Kind(Func<bool, string, string, bool> check, string id, string what, MergeRules.Facts f,
                                 MergeRules.Kind kind, MergeRules.Refusal refusal)
        {
            MergeRules.Kind k = MergeRules.Classify(f, out MergeRules.Refusal r);
            check(k == kind && r == refusal, id, what + " (" + k + ", " + r + ")");
        }

        private static void WouldCount(Func<bool, string, string, bool> check)
        {
            const float tether = 5000f, reach = 800f;
            EntityRef a = new EntityRef(10, 1), b = new EntityRef(20, 1);
            float2[] trailOfB = { new float2(2000f, 0f), new float2(2100f, 0f), new float2(2100f, 900f) };
            SlopesideIndex Areas(EntityRef trailArea)
            {
                var index = new SlopesideIndex();
                index.AddSign(a, new float2(0f, 0f));
                index.AddSign(b, new float2(4000f, 0f));
                index.AddStation(a, new float2(-300f, 0f));
                index.AddOutline(trailArea, trailOfB);
                return index;
            }
            SlopesideIndex two = Areas(b);
            check(!two.WouldCount(new float2(1500f, 0f), tether, reach, out EntityRef joins) && joins == a, "MW1",
                  "sign A is nearer, only area B's trail is in reach: it would not count, and the area it joins is named");
            check(two.WouldCount(new float2(2050f, 100f), tether, reach, out joins) && joins == b, "MW2", "at the trail of the area it joins: it counts");
            check(two.WouldCount(new float2(200f, 0f), tether, reach, out joins) && joins == a, "MW3", "at a lift station of the area it joins: it counts");
            check(!two.WouldCount(new float2(-5001f, 0f), tether, reach, out joins) && joins.IsNull, "MW4", "no sign within the tether: no area");
            check(!new SlopesideIndex().WouldCount(new float2(0f, 0f), tether, reach, out joins) && !new SlopesideIndex().HasGeometry, "MW5",
                  "nothing published yet: no");
            var moved = Areas(b);
            bool same = two.SameAs(moved);
            moved.AddSign(b, new float2(1600f, 0f));
            check(same && !two.SameAs(moved) && !two.SameAs(Areas(a)), "MW6", "a moved sign or a trail that changed its area is a change, the same input is none");
            check(two.TryGetBounds(reach, out float2 min, out float2 max) && math.all(min == new float2(-1100f, -800f)) &&
                  math.all(max == new float2(2900f, 1700f)), "MW7", "the bounds hold every station and outline, grown by the reach");
        }

        // MG81: the r80 check saw "1 gray (lot too small)" and nobody could find the lot
        private static void GrayNames(Func<bool, string, string, bool> check)
        {
            var one = new List<string> { "Hotel01 12345:1 (4x4 cells)" };
            check(MergeRules.GrayNamesText(one, 1) == "; gray: Hotel01 12345:1 (4x4 cells)", "MG81-1", "one gray lot is named: " + MergeRules.GrayNamesText(one, 1));
            var five = new List<string> { "a", "b", "c" };
            check(MergeRules.GrayNamesText(five, 5) == "; gray: a, b, c and 2 more", "MG81-2", "the first " + MergeRules.GrayNamesLogged + " names, then the count left");
            check(MergeRules.GrayNamesText(new List<string>(), 0) == "" && MergeRules.GrayNamesText(null, 3) == "", "MG81-3", "no gray lot: nothing added");
        }
    }
}
