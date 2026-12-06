// PB-places (T353b, docs research 1.1 T353-DESIGN section 2, T353B-PLACES-CONTRACT): the trail map's places.
// Part 1, the tables (the pure rules of PanoramaPlaces): the role facts, the transit fact, the kept distances (a hotel near a road lodge, a
// restroom near a lodge or the base), the paid rule (half or more), the restroom resolver without the DLC (no prefab = no Restroom bit, a
// throwing lookup = absent, no exception), MergeRows (single linkage, parking only with parking, P$ by the spaces, the anchor, the ranks and
// their order), the map signature (the slot 6 fix: a grading scheme or unit switch changes it) and the panorama's input hash (the T353a gap:
// a road lodge, a place, the base area or the parking totals change it).
// Part 2, the scene: the port paints with the scene's places (extras.json places[]) and the hub's area points; the overlay holds one record
// per place, and the panel's rows start with the base row when the scene has a road lodge near the base.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;
using HWork = SkiResortMod.Systems.PanoramaWork<PanoramaBatch.HFloats, PanoramaBatch.HColors, PanoramaBatch.HItems<SkiResortMod.Systems.PanoTree>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoItem>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoContent>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoTrail>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoLift>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoBuilding>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoStation>,
    PanoramaBatch.HItems<Unity.Mathematics.float2>>;

namespace PanoramaBatch
{
    internal static class PlacesGate
    {
        private const string W = "PB-places";

        public static void Tables(Action<bool, string, string> check)
        {
            // the facts of our buildings and of a stop
            check(PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleLodge, true) == (PanoramaPlaces.FactTickets | PanoramaPlaces.FactFood)
                  && PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleLodge, false) == PanoramaPlaces.FactFood
                  && PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleSchool, true) == PanoramaPlaces.FactSchool
                  && PanoramaPlaces.FactsOfRole(PanoramaPlaces.RolePatrol, false) == PanoramaPlaces.FactFirstAid
                  && PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleDepot, false) == PanoramaPlaces.FactBus
                  && PanoramaPlaces.FactsOfRole(PanoramaPlaces.RoleNone, true) == 0,
                  W, "role facts: a road lodge Tickets + Food, any lodge Food, the school, patrol First aid, the depot Bus, nothing else");
            check(PanoramaPlaces.TransitFact(PanoramaPlaces.TransportBus, true) == PanoramaPlaces.FactBus
                  && PanoramaPlaces.TransitFact(PanoramaPlaces.TransportTrain, true) == PanoramaPlaces.FactTrain
                  && PanoramaPlaces.TransitFact(PanoramaPlaces.TransportTram, true) == PanoramaPlaces.FactTrain
                  && PanoramaPlaces.TransitFact(PanoramaPlaces.TransportSubway, true) == PanoramaPlaces.FactTrain
                  && PanoramaPlaces.TransitFact(2, true) == 0 && PanoramaPlaces.TransitFact(PanoramaPlaces.TransportBus, false) == 0,
                  W, "transit: a passenger bus stop Bus; train, tram and subway Train; a taxi stand or a cargo stop nothing");
            check(PanoramaPlaces.KeptFacts(PanoramaPlaces.FactLodging, 590f, 9999f) == PanoramaPlaces.FactLodging
                  && PanoramaPlaces.KeptFacts(PanoramaPlaces.FactLodging, 610f, 10f) == 0
                  && PanoramaPlaces.KeptFacts(PanoramaPlaces.FactRestroom, 9999f, 290f) == PanoramaPlaces.FactRestroom
                  && PanoramaPlaces.KeptFacts(PanoramaPlaces.FactRestroom, 100f, 310f) == 0
                  && PanoramaPlaces.KeptFacts(PanoramaPlaces.FactMedical | PanoramaPlaces.FactRestroom, 100f, 400f) == PanoramaPlaces.FactMedical,
                  W, "kept: a hotel within 600 m of a road lodge, a restroom within 300 m of a lodge or the base; each fact by its own distance");
            check(!PanoramaPlaces.IsPaid(0f, 10f) && PanoramaPlaces.IsPaid(5f, 10f) && !PanoramaPlaces.IsPaid(4f, 10f) && !PanoramaPlaces.IsPaid(0f, 0f)
                  && PanoramaPlaces.MinLotSpaces == 10, W, "P$ from half the spaces with a fee (5 of 10 yes, 4 of 10 no, an empty group no); a badge from 10 spaces");
            // the restrooms without the Park Adventures DLC: no prefab, no bit, no exception
            int none = PanoramaPlaces.ResolveRestrooms(_ => false), thrown = -1, nul = PanoramaPlaces.ResolveRestrooms(null), all = PanoramaPlaces.ResolveRestrooms(_ => true);
            try
            {
                thrown = PanoramaPlaces.ResolveRestrooms(_ => throw new InvalidOperationException("no DLC"));
            }
            catch (Exception)
            {
                thrown = -2;
            }
            check(none == 0 && thrown == 0 && nul == 0 && all == PanoramaPlaces.RestroomPrefabs.Length && all == 5
                  && PanoramaPlaces.VanillaFacts(false, false, false) == 0,
                  W, $"restrooms: none resolved = 0 kinds ({none}), a throwing lookup = absent, no exception ({thrown}), five names ({all}); a building with no fact is no place");
            MergeTable(check);
            Signatures(check);
        }

        private static void Ov(List<float> ov, int kind, float x, float y, int facts, int spaces, bool vis, float baseM)
        {
            ov.Add(kind); ov.Add(x); ov.Add(y); ov.Add(facts); ov.Add(spaces); ov.Add(vis ? 1f : 0f); ov.Add(baseM);
        }

        private static void MergeTable(Action<bool, string, string> check)
        {
            var ov = new List<float>();
            Ov(ov, PanoramaPlaces.KindResort, 500, 800, 3, 0, true, 20f);        // the base lodge (road: Tickets + Food)
            Ov(ov, PanoramaPlaces.KindVanilla, 510, 795, 16, 0, true, 30f);      // a restroom beside it: one row, anchor the higher member
            Ov(ov, PanoramaPlaces.KindParking, 505, 810, 512, 50, true, 25f);    // a free lot beside the lodge: not merged into the building row
            Ov(ov, PanoramaPlaces.KindParking, 520, 812, 512 | 1024, 60, true, 40f);   // a paid lot beside it: one P badge, 110 spaces, P$ (60 of 110)
            Ov(ov, PanoramaPlaces.KindTransit, 900, 900, 128, 0, true, 500f);   // a bus stop far off
            Ov(ov, PanoramaPlaces.KindResort, 300, 300, 2, 0, false, 900f);     // a hidden lodge: no row
            Ov(ov, PanoramaPlaces.KindResort, 300, 100, 2, 0, true, 900f);      // a mountain lodge
            Ov(ov, PanoramaPlaces.KindResort, 600, 100, 8, 0, true, 950f);      // a patrol hut
            Ov(ov, PanoramaPlaces.KindParking, 700, 820, 512, 12, true, 200f);  // a small lot apart
            var rows = new List<float>();
            var scratch = new List<float>();
            var o = new PlaceFloats { L = ov };
            var r = new PlaceFloats { L = rows };
            var s = new PlaceFloats { L = scratch };
            PanoramaPlaces.MergeRows(ref o, 1f, 1f, 40f, ref r, ref s);
            int n = rows.Count / PanoramaPlaces.RowStride;
            float F(int row, int k) => rows[row * PanoramaPlaces.RowStride + k];
            string got = "";
            for (int i = 0; i < n; i++)
                got += $"[{F(i, 0)},{F(i, 1)} f{F(i, 2)} s{F(i, 3)} m{F(i, 4)} k{F(i, 5)} r{F(i, 7)}] ";
            bool order = n == 6
                && F(0, 7) == PanoramaPlaces.RankBase && F(0, 2) == 19 && F(0, 4) == 2 && F(0, 5) == PanoramaPlaces.KindResort && F(0, 0) == 510 && F(0, 1) == 795
                && F(1, 7) == PanoramaPlaces.RankParkingTop && F(1, 3) == 110 && F(1, 2) == (512 | 1024) && F(1, 4) == 2
                && F(2, 7) == PanoramaPlaces.RankParkingTop && F(2, 3) == 12 && F(2, 2) == 512
                && F(3, 7) == PanoramaPlaces.RankFood && F(3, 0) == 300
                && F(4, 7) == PanoramaPlaces.RankFirstAid
                && F(5, 7) == PanoramaPlaces.RankTransit && F(5, 5) == PanoramaPlaces.KindTransit;
            check(order, W, "merge: base row (lodge + restroom, anchor the higher member), P$ badge 110 (lots merge only with lots), the small P, " +
                            "the mountain lodge, the patrol hut, the bus stop; the hidden lodge has no row; got " + got);
            // four badges: the three largest are ParkingTop, the fourth ParkingOther; a lone restroom ranks with lodging and medical
            ov.Clear();
            Ov(ov, PanoramaPlaces.KindParking, 100, 100, 512, 20, true, -1f);
            Ov(ov, PanoramaPlaces.KindParking, 300, 100, 512, 80, true, -1f);
            Ov(ov, PanoramaPlaces.KindParking, 500, 100, 512, 40, true, -1f);
            Ov(ov, PanoramaPlaces.KindParking, 700, 100, 512, 60, true, -1f);
            Ov(ov, PanoramaPlaces.KindVanilla, 900, 900, 16, 0, true, -1f);
            PanoramaPlaces.MergeRows(ref o, 1f, 1f, 40f, ref r, ref s);
            n = rows.Count / PanoramaPlaces.RowStride;
            check(n == 5 && F(0, 3) == 80 && F(1, 3) == 60 && F(2, 3) == 40 && F(0, 7) == PanoramaPlaces.RankParkingTop && F(2, 7) == PanoramaPlaces.RankParkingTop
                  && F(3, 7) == PanoramaPlaces.RankLodgingMedical && F(4, 7) == PanoramaPlaces.RankParkingOther && F(4, 3) == 20,
                  W, "badges: the three largest first (80, 60, 40), a lone restroom ranks with lodging, the fourth badge (20) after it; no base row without a base");
            // sx, sy: the poster's scale merges by px, not map units
            ov.Clear();
            Ov(ov, PanoramaPlaces.KindResort, 100, 100, 2, 0, true, -1f);
            Ov(ov, PanoramaPlaces.KindVanilla, 130, 100, 32, 0, true, -1f);
            PanoramaPlaces.MergeRows(ref o, 1f, 1f, 40f, ref r, ref s);
            int at1 = rows.Count / PanoramaPlaces.RowStride;
            PanoramaPlaces.MergeRows(ref o, 2f, 2f, 40f, ref r, ref s);
            int at2 = rows.Count / PanoramaPlaces.RowStride;
            check(at1 == 1 && at2 == 2 && math.abs(PanoramaPlaces.PanelMergeUnits - 2.5f * 16f / 520f * 1000f) < 0.01f, W, $"the radius is in px after sx, sy (30 units apart: one row at 1x, two at 2x; got {at1}, {at2}); panel radius {PanoramaPlaces.PanelMergeUnits:F1} units (2.5 x 16 rem)");
        }

        private static void Signatures(Action<bool, string, string> check)
        {
            long S(int scheme, int units, int places, int parking) => PanoramaPlaces.MapSignature(3, 4, 5, 6, 7, 1, scheme, units, places, parking);
            long b = S(0, 0, 0, 0);
            check(b == S(0, 0, 0, 0) && b != S(1, 0, 0, 0) && b != S(0, 1, 0, 0) && b != S(0, 0, 1, 0) && b != S(0, 0, 0, 1) && S(1, 0, 0, 0) != S(0, 1, 0, 0),
                  W, "slot 6: the map signature changes with the grading scheme, the unit setting, the places scan and the parking groups (and is stable)");
            var trails = new List<PanoTrail> { new PanoTrail { First = 0, Count = 2, Kind = 0, Band = 2, WidthM = 30f, Ink = 2 } };
            var pts = new List<float2> { new float2(0, 0), new float2(100, 200) };
            var lifts = new List<PanoLift> { new PanoLift { Base = new float2(0, 0), Top = new float2(50, 300) } };
            var names = new List<string> { "A" };
            var lnames = new List<string> { "L" };
            var places = new List<float>();
            var pf = new PlaceFloats { L = places };
            PanoramaPlaces.AddPlace(ref pf, 0, PanoramaPlaces.KindResort, new float2(10, 10), PanoramaPlaces.FactTickets | PanoramaPlaces.FactFood, 0, 10f);
            float4 baseAt = new float4(10, 10, 1200, 1);
            long H(List<float> pl, float4 bs, int lot) => PanoramaPlaces.InputHash(new float2(-100, -100), 500f, trails, pts, lifts, names, lnames, default, bs, default, default, default, pl, lot, 0);
            long h0 = H(places, baseAt, 0);
            var road = new List<float>(places);
            road[3] = PanoramaPlaces.FactFood;   // the lodge lost its road: no Tickets
            var moved = new List<float>(places);
            moved[1] += 5f;
            check(h0 == H(new List<float>(places), baseAt, 0) && h0 != H(road, baseAt, 0) && h0 != H(moved, baseAt, 0)
                  && h0 != H(places, new float4(40, 10, 1200, 1), 0) && h0 != H(places, baseAt, 12),
                  W, "the T353a gap: the panorama's input hash changes with a road-lodge change alone, a moved place, a moved base area, the parking total");
        }

        /// <summary>The panel's rows of a painted work (the shown build): the overlay places with the base distance from the scene's base area.</summary>
        public static List<float> PanelRows(HWork wk, Scene scene)
        {
            AreaPoints ap = AreaPoints.Of(scene);
            var ov = new List<float>();
            for (int i = 0; i < wk.OvPlaces.Count; i++)
                ov.Add(wk.OvPlaces.Get(i));
            for (int i = 0; i * PanoramaPlaces.OvStride < ov.Count && (i + 1) * PanoramaPlaces.PlaceStride <= scene.Places.Count; i++)
            {
                float2 p = new float2(scene.Places[i * PanoramaPlaces.PlaceStride + 1], scene.Places[i * PanoramaPlaces.PlaceStride + 2]);
                ov[i * PanoramaPlaces.OvStride + 6] = ap.Base.w > 0f ? math.distance(p, ap.Base.xy) : -1f;
            }
            var rows = new List<float>();
            var scratch = new List<float>();
            var o = new PlaceFloats { L = ov };
            var r = new PlaceFloats { L = rows };
            var s = new PlaceFloats { L = scratch };
            PanoramaPlaces.MergeRows(ref o, 1f, 1f, PanoramaPlaces.PanelMergeUnits, ref r, ref s);
            return rows;
        }

        public static void SceneChecks(Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            AreaPoints ap = AreaPoints.Of(scene);
            float az = Poster.GameAzimuth(scene);
            HWork wk = Parity.Work(scene);
            Parity.Run(ref wk, az, 512, 512, ap.Summit.w > 0f ? 1 : 0, ap.Summit, ap.Base, ap.Low, ap.PeakA, ap.PeakB);
            int n = scene.Places.Count / PanoramaPlaces.PlaceStride;
            check(wk.OvPlaces.Count == n * PanoramaPlaces.OvStride, W, $"{tag}: one overlay record per place ({wk.OvPlaces.Count / PanoramaPlaces.OvStride} of {n})");
            int vis = 0;
            for (int i = 0; i < n && (i + 1) * PanoramaPlaces.OvStride <= wk.OvPlaces.Count; i++)
                if (wk.OvPlaces.Get(i * PanoramaPlaces.OvStride + 5) > 0.5f)
                    vis++;
            var ov = new List<float>();
            for (int i = 0; i < wk.OvPlaces.Count; i++)
                ov.Add(wk.OvPlaces.Get(i));
            var rows = new List<float>();
            var scratch = new List<float>();
            var o = new PlaceFloats { L = ov };
            var r = new PlaceFloats { L = rows };
            var s = new PlaceFloats { L = scratch };
            PanoramaPlaces.MergeRows(ref o, 1f, 1f, PanoramaPlaces.PanelMergeUnits, ref r, ref s);
            int nr = rows.Count / PanoramaPlaces.RowStride;
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < nr; i++)
                line.Append($" [r{rows[i * 8 + 7]} k{rows[i * 8 + 5]} f{rows[i * 8 + 2]} s{rows[i * 8 + 3]} m{rows[i * 8 + 4]}]");
            info($"PB-places {tag}: {n} places, {vis} visible, {nr} panel rows:{line}");
            // a road lodge within BaseRowM of the base area: the panel's first row is the base row with the ticket bit
            bool roadNearBase = false;
            for (int i = 0; i < n; i++)
            {
                int at = i * PanoramaPlaces.PlaceStride;
                if ((int)scene.Places[at] == PanoramaPlaces.KindResort && ((int)scene.Places[at + 3] & PanoramaPlaces.FactTickets) != 0 && ap.Base.w > 0f
                    && math.distance(new float2(scene.Places[at + 1], scene.Places[at + 2]), ap.Base.xy) <= PanoramaPlaces.BaseRowM
                    && wk.OvPlaces.Get(i * PanoramaPlaces.OvStride + 5) > 0.5f)
                    roadNearBase = true;
            }
            if (roadNearBase)
                check(nr > 0 && rows[7] == PanoramaPlaces.RankBase && ((int)rows[2] & PanoramaPlaces.FactTickets) != 0,
                      W, $"{tag}: the first panel row is the base row and sells the ticket");
            if (tag == "ashflat")
                check(n == Fixture.Places.Length && vis >= n / 2, W, $"ashflat: the fixture's {Fixture.Places.Length} places read back, at least half visible ({vis})");
        }
    }
}
