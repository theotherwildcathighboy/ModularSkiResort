// PanoramaPlaces.cs - the trail map's places (1.1 T353b; docs research 1.1 T353-DESIGN sections 2-3, T353B-PLACES-CONTRACT): the resort's
// buildings, the vanilla hotels, clinics, restrooms and transit stops near it, and its parking lots, as fact bits for the pictogram rows of
// the poster, the panorama panel and the Plan (T353c draws them).
// Pure and Burst-safe (Unity.Mathematics only, struct generics over PanoramaPasses.IFloats, no allocation): the game (the snapshot job, the
// Plan's places job, the hub) and the host tests/PanoramaBatch run the same code.
// Records (contract doc sections 2-4): world places (PlaceStride), overlay places (OvStride, PanoramaWork.Overlay), merged rows (RowStride).
// Never saved: nothing here reads or writes save data.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaPlaces
    {
        // ---- fact bits: one icon each, the bit order is the icon order ---------------------------------------------------------------

        public const int FactTickets = 1, FactFood = 2, FactSchool = 4, FactFirstAid = 8, FactRestroom = 16, FactLodging = 32, FactMedical = 64,
            FactBus = 128, FactTrain = 256, FactParking = 512, FactPaid = 1024;
        /// <summary>The facts of a building row (no parking bits).</summary>
        public const int RowFacts = FactTickets | FactFood | FactSchool | FactFirstAid | FactRestroom | FactLodging | FactMedical | FactBus | FactTrain;

        // ---- kinds -----------------------------------------------------------------------------------------------------------------

        /// <summary>A place's source: one of our buildings, a vanilla building (hotel, medical, restroom), a transit stop, a lot or garage group.</summary>
        public const int KindResort = 0, KindVanilla = 1, KindTransit = 2, KindParking = 3;
        /// <summary>A resort building's role (the catalog sets): lodge (any tier), the Ski School, a patrol hut, the bus depot.</summary>
        public const int RoleNone = 0, RoleLodge = 1, RoleSchool = 2, RolePatrol = 3, RoleDepot = 4;

        // ---- records -------------------------------------------------------------------------------------------------------------------

        /// <summary>World place: kind, x, z (m), facts, spaces, heightM (0 = a ground point).</summary>
        public const int PlaceStride = 6;
        /// <summary>Overlay place: kind, x, y (map units over the painting), facts, spaces, visible 0/1, baseDistM (-1 = no base).</summary>
        public const int OvStride = 7;
        /// <summary>Merged row: x, y, facts, spaces, members, kind, baseDistM, rank.</summary>
        public const int RowStride = 8;

        /// <summary>Row ranks (the priority order of design 2.4).</summary>
        public const int RankBase = 0, RankParkingTop = 1, RankFood = 2, RankFirstAid = 3, RankTransit = 4, RankLodgingMedical = 5, RankParkingOther = 6,
            RankOther = 7;

        // ---- constants -------------------------------------------------------------------------------------------------------------------

        /// <summary>Vanilla hotels, clinics and stops count within VanillaNearM of a road lodge (the parking census's walk,
        /// SkiParkingRules.RadiusM = 600 m); a restroom within RestroomNearM of any lodge or of the base anchor (DECISIONS 803).</summary>
        public const float VanillaNearM = 600f, RestroomNearM = 300f;
        /// <summary>The base row: the row nearest the base anchor, when it lies within BaseRowM (TrailMapRules.BaseClusterM).</summary>
        public const float BaseRowM = 250f;
        /// <summary>Stops of one fact within StopDedupeM are one place (a station's platforms, the two sides of a street).</summary>
        public const float StopDedupeM = 40f;
        /// <summary>A place of height &gt; 0 anchors on the roof of the painted building whose center lies within PlaceMatchM.</summary>
        public const float PlaceMatchM = 4f;
        /// <summary>A lot or garage group shows a P badge from MinLotSpaces car spaces (SkiParkingRules.MinLotSpaces).</summary>
        public const int MinLotSpaces = 10;
        /// <summary>At most MaxPlaces world records per scan (the merge is quadratic).</summary>
        public const int MaxPlaces = 256;
        /// <summary>The TopParking largest P badges rank right after the base row.</summary>
        public const int TopParking = 3;
        /// <summary>Merge radius = MergeShare x the pictogram size (design 2.4). The panel: PanelPictoRem on a PanelPictureRem picture (keep equal
        /// to trailMapRules.ts PICTO_PANEL_REM, test-hub-rules T353b.5); the Plan: PlanMergeUnits (design 2.5).</summary>
        public const float MergeShare = 2.5f, PanelPictoRem = 16f, PanelPictureRem = 520f, PlanMergeUnits = 40f;
        public const float PanelMergeUnits = MergeShare * PanelPictoRem / PanelPictureRem * TrailMapRules.MapUnits;

        /// <summary>Game.Prefabs.TransportType values (the game-surface lock pins the enum: a changed value fails preflight GAMESURFACE).</summary>
        public const int TransportBus = 0, TransportTrain = 1, TransportTram = 3, TransportSubway = 8;

        /// <summary>The vanilla restroom buildings (BuildingPrefab names; Park Adventures DLC, read from the installed game's resources.assets
        /// 1.7.0f1). Each carries LeisureProvider Amenities, as do ParkFirstAidStation01 and ParkInfoBooth01/02: no component marks a restroom
        /// alone, so the names are the key. Without the DLC none of them loads and no place gets FactRestroom.</summary>
        public static readonly string[] RestroomPrefabs = { "ParkPublicRestroom01", "ParkDryToilet01", "ParkDryToilet02", "ParkPortableToilets01", "ParkPortableToilets02" };

        // ---- facts ---------------------------------------------------------------------------------------------------------------------

        /// <summary>The facts of one of our buildings: a lodge serves food (a road lodge also sells the ticket), the school teaches, a patrol hut
        /// gives first aid, the depot is a bus stop for skiers.</summary>
        public static int FactsOfRole(int role, bool roadLodge)
        {
            switch (role)
            {
                case RoleLodge: return FactFood | (roadLodge ? FactTickets : 0);
                case RoleSchool: return FactSchool;
                case RolePatrol: return FactFirstAid;
                case RoleDepot: return FactBus;
                default: return 0;
            }
        }

        /// <summary>A vanilla building's facts from its components: Hospital, a renter with LodgingProvider, a restroom prefab.</summary>
        public static int VanillaFacts(bool hospital, bool lodging, bool restroom) =>
            (hospital ? FactMedical : 0) | (lodging ? FactLodging : 0) | (restroom ? FactRestroom : 0);

        /// <summary>A passenger stop's fact: bus, or rail (train, tram, subway); 0 for any other stop (taxi, cargo, ship, air).</summary>
        public static int TransitFact(int transportType, bool passenger)
        {
            if (!passenger)
                return 0;
            if (transportType == TransportBus)
                return FactBus;
            return transportType == TransportTrain || transportType == TransportTram || transportType == TransportSubway ? FactTrain : 0;
        }

        /// <summary>The facts a vanilla place keeps at its distances: hotels, clinics and stops near a road lodge; a restroom near any lodge or the
        /// base. 0 = the place is dropped.</summary>
        public static int KeptFacts(int facts, float dRoadLodgeM, float dLodgeOrBaseM)
        {
            int kept = 0;
            if ((facts & ~FactRestroom) != 0 && dRoadLodgeM <= VanillaNearM)
                kept |= facts & ~FactRestroom;
            if ((facts & FactRestroom) != 0 && dLodgeOrBaseM <= RestroomNearM)
                kept |= FactRestroom;
            return kept;
        }

        /// <summary>The distances of <paramref name="p"/> to the nearest road lodge (a resort place with FactTickets) and to the nearest lodge
        /// (FactFood) or the base anchor (<paramref name="baseAt"/>.w &gt; 0) among the first <paramref name="count"/> records.</summary>
        public static void NearDistances<TF>(ref TF places, int count, float2 p, float4 baseAt, out float dRoadLodgeM, out float dLodgeOrBaseM)
            where TF : struct, PanoramaPasses.IFloats
        {
            dRoadLodgeM = float.MaxValue;
            dLodgeOrBaseM = baseAt.w > 0f ? math.distance(p, baseAt.xy) : float.MaxValue;
            int n = math.min(count, places.Count / PlaceStride);
            for (int i = 0; i < n; i++)
            {
                int at = i * PlaceStride;
                if ((int)places.Get(at) != KindResort)
                    continue;
                int facts = (int)places.Get(at + 3);
                float d = math.distance(p, new float2(places.Get(at + 1), places.Get(at + 2)));
                if ((facts & FactTickets) != 0)
                    dRoadLodgeM = math.min(dRoadLodgeM, d);
                if ((facts & FactFood) != 0)
                    dLodgeOrBaseM = math.min(dLodgeOrBaseM, d);
            }
        }

        /// <summary>The box (min x, min z, max x, max z) a scan must search: every road lodge + VanillaNearM, every lodge and the base +
        /// RestroomNearM. False when there is no lodge and no base (nothing to search).</summary>
        public static bool ScanBox<TF>(ref TF places, int count, float4 baseAt, out float4 box) where TF : struct, PanoramaPasses.IFloats
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            if (baseAt.w > 0f)
            {
                lo = baseAt.xy - RestroomNearM;
                hi = baseAt.xy + RestroomNearM;
            }
            int n = math.min(count, places.Count / PlaceStride);
            for (int i = 0; i < n; i++)
            {
                int at = i * PlaceStride;
                if ((int)places.Get(at) != KindResort)
                    continue;
                int facts = (int)places.Get(at + 3);
                float2 p = new float2(places.Get(at + 1), places.Get(at + 2));
                float r = (facts & FactTickets) != 0 ? VanillaNearM : (facts & FactFood) != 0 ? RestroomNearM : -1f;
                if (r < 0f)
                    continue;
                lo = math.min(lo, p - r);
                hi = math.max(hi, p + r);
            }
            box = new float4(lo, hi);
            return lo.x <= hi.x && lo.y <= hi.y;
        }

        /// <summary>Appends one world record. False when the list is full (MaxPlaces past <paramref name="first"/>).</summary>
        public static bool AddPlace<TF>(ref TF places, int first, int kind, float2 p, int facts, int spaces, float heightM) where TF : struct, PanoramaPasses.IFloats
        {
            if (places.Count / PlaceStride - first >= MaxPlaces)
                return false;
            places.Add(kind);
            places.Add(p.x);
            places.Add(p.y);
            places.Add(facts);
            places.Add(spaces);
            places.Add(heightM);
            return true;
        }

        /// <summary>A transit stop within StopDedupeM of a kept transit record of the same fact (from record <paramref name="first"/> on) joins it.</summary>
        public static bool StopKnown<TF>(ref TF places, int first, float2 p, int fact) where TF : struct, PanoramaPasses.IFloats
        {
            int n = places.Count / PlaceStride;
            for (int i = first; i < n; i++)
            {
                int at = i * PlaceStride;
                if ((int)places.Get(at) == KindTransit && ((int)places.Get(at + 3) & fact) != 0 &&
                    math.distancesq(p, new float2(places.Get(at + 1), places.Get(at + 2))) <= StopDedupeM * StopDedupeM)
                    return true;
            }
            return false;
        }

        /// <summary>The restroom prefabs that loaded: <paramref name="tryAdd"/> looks one name up (the game: PrefabSystem.TryGetPrefab, the
        /// Amenities check, the set) and says whether it was added. A missing DLC gives 0 and no error: a lookup that throws counts as absent.</summary>
        public static int ResolveRestrooms(Func<string, bool> tryAdd)
        {
            int found = 0;
            if (tryAdd == null)
                return 0;
            foreach (string name in RestroomPrefabs)
            {
                bool ok;
                try
                {
                    ok = tryAdd(name);
                }
                catch (Exception)
                {
                    ok = false;
                }
                if (ok)
                    found++;
            }
            return found;
        }

        // ---- the merge ---------------------------------------------------------------------------------------------------------------------

        private static int Find<TF>(ref TF s, int i) where TF : struct, PanoramaPasses.IFloats
        {
            while ((int)s.Get(i) != i)
            {
                int p = (int)s.Get(i);
                s.Set(i, s.Get(p));   // path halving
                i = p;
            }
            return i;
        }

        private static float RowGet<TF>(ref TF rows, int r, int k) where TF : struct, PanoramaPasses.IFloats => rows.Get(r * RowStride + k);

        /// <summary>The visible overlay places (<paramref name="ov"/>, OvStride records) merged into rows (<paramref name="rows"/>, cleared,
        /// RowStride records in priority order). <paramref name="sx"/>, <paramref name="sy"/>: map units to px; <paramref name="radius"/> in
        /// those px. Buildings, stops and restrooms merge by single linkage; a parking record merges only with parking records (one P badge,
        /// spaces summed, P$ when the paid groups hold half or more). <paramref name="scratch"/>: any buffer (cleared).</summary>
        public static void MergeRows<TF>(ref TF ov, float sx, float sy, float radius, ref TF rows, ref TF scratch) where TF : struct, PanoramaPasses.IFloats
        {
            rows.Clear();
            int n = math.min(ov.Count / OvStride, MaxPlaces * 2);
            if (n == 0)
                return;
            // scratch: [0, n) the union-find parent, [n, 2n) the row of a root, [2n, 3n) a row's paid spaces, [3n, 4n) the order
            scratch.Resize(4 * n);
            for (int i = 0; i < n; i++)
            {
                scratch.Set(i, i);
                scratch.Set(n + i, -1f);
                scratch.Set(2 * n + i, 0f);
            }
            float r2 = radius * radius;
            for (int i = 0; i < n; i++)
            {
                int a = i * OvStride;
                if (ov.Get(a + 5) < 0.5f)
                    continue;
                bool pa = (int)ov.Get(a) == KindParking;
                float2 qa = new float2(ov.Get(a + 1) * sx, ov.Get(a + 2) * sy);
                for (int j = i + 1; j < n; j++)
                {
                    int b = j * OvStride;
                    if (ov.Get(b + 5) < 0.5f || ((int)ov.Get(b) == KindParking) != pa)
                        continue;
                    float2 qb = new float2(ov.Get(b + 1) * sx, ov.Get(b + 2) * sy);
                    if (math.distancesq(qa, qb) > r2)
                        continue;
                    int ra = Find(ref scratch, i), rb = Find(ref scratch, j);
                    if (ra != rb)
                        scratch.Set(math.max(ra, rb), math.min(ra, rb));
                }
            }
            int nr = 0;
            for (int i = 0; i < n; i++)
            {
                int a = i * OvStride;
                if (ov.Get(a + 5) < 0.5f)
                    continue;
                int root = Find(ref scratch, i);
                int row = (int)scratch.Get(n + root);
                int kind = (int)ov.Get(a), facts = (int)ov.Get(a + 3);
                float spaces = ov.Get(a + 4), y = ov.Get(a + 2), bd = ov.Get(a + 6);
                float paid = kind == KindParking && (facts & FactPaid) != 0 ? spaces : 0f;
                if (row < 0)
                {
                    row = nr++;
                    scratch.Set(n + root, row);
                    rows.Add(ov.Get(a + 1));
                    rows.Add(y);
                    rows.Add(facts & (kind == KindParking ? FactParking : RowFacts));
                    rows.Add(kind == KindParking ? spaces : 0f);
                    rows.Add(1f);
                    rows.Add(kind);
                    rows.Add(bd);
                    rows.Add(RankOther);
                    scratch.Set(2 * n + row, paid);
                    continue;
                }
                int at = row * RowStride;
                if (y < rows.Get(at + 1))
                {
                    rows.Set(at, ov.Get(a + 1));
                    rows.Set(at + 1, y);
                }
                rows.Set(at + 2, (int)rows.Get(at + 2) | (facts & (kind == KindParking ? FactParking : RowFacts)));
                if (kind == KindParking)
                    rows.Set(at + 3, rows.Get(at + 3) + spaces);
                rows.Set(at + 4, rows.Get(at + 4) + 1f);
                rows.Set(at + 5, math.min(rows.Get(at + 5), kind));
                float old = rows.Get(at + 6);
                rows.Set(at + 6, old < 0f ? bd : bd < 0f ? old : math.min(old, bd));
                scratch.Set(2 * n + row, scratch.Get(2 * n + row) + paid);
            }
            // P$ by the spaces; ranks
            int baseRow = -1;
            float baseBest = BaseRowM;
            for (int r = 0; r < nr; r++)
            {
                int at = r * RowStride;
                if ((int)rows.Get(at + 5) == KindParking)
                {
                    if (IsPaid(scratch.Get(2 * n + r), rows.Get(at + 3)))
                        rows.Set(at + 2, (int)rows.Get(at + 2) | FactPaid);
                    continue;
                }
                float bd = rows.Get(at + 6);
                if (bd >= 0f && bd <= baseBest)
                {
                    baseBest = bd;
                    baseRow = r;
                }
            }
            for (int r = 0; r < nr; r++)
            {
                int at = r * RowStride;
                int facts = (int)rows.Get(at + 2);
                int rank;
                if ((int)rows.Get(at + 5) == KindParking)
                {
                    int bigger = 0;
                    for (int o = 0; o < nr; o++)
                        if (o != r && (int)RowGet(ref rows, o, 5) == KindParking &&
                            (RowGet(ref rows, o, 3) > rows.Get(at + 3) || (RowGet(ref rows, o, 3) == rows.Get(at + 3) && o < r)))
                            bigger++;
                    rank = bigger < TopParking ? RankParkingTop : RankParkingOther;
                }
                else if (r == baseRow)
                    rank = RankBase;
                else if ((facts & FactFood) != 0)
                    rank = RankFood;
                else if ((facts & FactFirstAid) != 0)
                    rank = RankFirstAid;
                else if ((facts & (FactBus | FactTrain)) != 0)
                    rank = RankTransit;
                else if ((facts & (FactLodging | FactMedical | FactRestroom)) != 0)
                    rank = RankLodgingMedical;
                else
                    rank = RankOther;
                rows.Set(at + 7, rank);
            }
            // the order (insertion sort over row indices: rank, more spaces, nearer the base, input order), then the rows rewritten in it
            for (int r = 0; r < nr; r++)
                scratch.Set(3 * n + r, r);
            for (int k = 1; k < nr; k++)
            {
                int cur = (int)scratch.Get(3 * n + k);
                int m = k - 1;
                while (m >= 0 && Before(ref rows, cur, (int)scratch.Get(3 * n + m)))
                {
                    scratch.Set(3 * n + m + 1, scratch.Get(3 * n + m));
                    m--;
                }
                scratch.Set(3 * n + m + 1, cur);
            }
            int copy = scratch.Count;
            scratch.Resize(copy + nr * RowStride);
            for (int i = 0; i < nr * RowStride; i++)
                scratch.Set(copy + i, rows.Get(i));
            for (int k = 0; k < nr; k++)
            {
                int src = (int)scratch.Get(3 * n + k);
                for (int f = 0; f < RowStride; f++)
                    rows.Set(k * RowStride + f, scratch.Get(copy + src * RowStride + f));
            }
            scratch.Clear();
        }

        private static bool Before<TF>(ref TF rows, int a, int b) where TF : struct, PanoramaPasses.IFloats
        {
            float ra = RowGet(ref rows, a, 7), rb = RowGet(ref rows, b, 7);
            if (ra != rb)
                return ra < rb;
            float sa = RowGet(ref rows, a, 3), sb = RowGet(ref rows, b, 3);
            if (sa != sb)
                return sa > sb;
            float da = RowGet(ref rows, a, 6), db = RowGet(ref rows, b, 6);
            da = da < 0f ? float.MaxValue : da;
            db = db < 0f ? float.MaxValue : db;
            if (da != db)
                return da < db;
            return a < b;
        }

        /// <summary>P$: the paid spaces are half or more of the group's spaces (SkiParkingRules.IsPaid is the same rule for the census; ResortBatch
        /// PT-park and PanoramaBatch PB-places test the same table).</summary>
        public static bool IsPaid(float paidSpaces, float spaces) => spaces > 0f && paidSpaces * 2f >= spaces;

        // ---- the panorama's input hash (T353b: the overlay rebuilds on a lodge, place or area point change) --------------------------------

        public static long Mix(long h, float v)
        {
            unchecked
            {
                return (h ^ math.asint(v)) * 1099511628211L;
            }
        }

        public const long HashSeed = 1469598103934665603L;

        /// <summary>The input hash of a panorama request: the box, the trails (kind, band, loop, width, count, ink, points), the lifts, the names,
        /// T353b: the area points (summit, base area, lowest point, peaks: where they sit and their values), the world places the hub gives
        /// (our buildings with their road-lodge state, the lot groups) and the parking totals. A change of any of them rebuilds the panorama.</summary>
        public static long InputHash(float2 boxMin, float boxSize, IReadOnlyList<PanoTrail> trails, IReadOnlyList<float2> pts, IReadOnlyList<PanoLift> lifts,
            IReadOnlyList<string> trailNames, IReadOnlyList<string> liftNames, float4 summit, float4 baseAt, float4 low, float4 peakA, float4 peakB,
            IReadOnlyList<float> places, int lotSpaces, int streetSpaces)
        {
            long h = HashSeed;
            h = Mix(h, boxMin.x);
            h = Mix(h, boxMin.y);
            h = Mix(h, boxSize);
            foreach (PanoTrail t in trails)
            {
                h = Mix(h, t.Kind);
                h = Mix(h, t.Band);
                h = Mix(h, t.Loop);
                h = Mix(h, t.WidthM);
                h = Mix(h, t.Count);
                h = Mix(h, t.Ink);   // T352c: a grading scheme switch repaints the lines
            }
            foreach (float2 p in pts)
            {
                h = Mix(h, p.x);
                h = Mix(h, p.y);
            }
            foreach (PanoLift l in lifts)
            {
                h = Mix(h, l.Base.x);
                h = Mix(h, l.Base.y);
                h = Mix(h, l.Top.x);
                h = Mix(h, l.Top.y);
            }
            foreach (string s in trailNames)
                h = Mix(h, (s ?? "").GetHashCode());
            foreach (string s in liftNames)
                h = Mix(h, (s ?? "").GetHashCode());
            h = Mix4(Mix4(Mix4(Mix4(Mix4(h, summit), baseAt), low), peakA), peakB);
            if (places != null)
                foreach (float v in places)
                    h = Mix(h, v);
            h = Mix(h, lotSpaces);
            return Mix(h, streetSpaces);
        }

        /// <summary>The hub's trail map signature (SkiResortHubUISystem.PushTrailMap: a change rebuilds the map and repushes the binding).
        /// T353b slot 6 fix: the grading scheme and the unit setting are in it, so a switch with the map open repaints the panel's lines and
        /// heights; so are the places scan and the parking groups. Every input mixed in by value (FNV): no two of them cancel.</summary>
        public static long MapSignature(int runsRevision, int runLiveRevision, int liftsRevision, int trailsVersion, int areaIndex, int areaVersion,
            int scheme, int units, int placesRevision, int parkingRevision)
        {
            long h = HashSeed;
            h = MixInt(h, runsRevision);
            h = MixInt(h, runLiveRevision);
            h = MixInt(h, liftsRevision);
            h = MixInt(h, trailsVersion);
            h = MixInt(h, areaIndex);
            h = MixInt(h, areaVersion);
            h = MixInt(h, scheme);
            h = MixInt(h, units);
            h = MixInt(h, placesRevision);
            return MixInt(h, parkingRevision);
        }

        private static long MixInt(long h, int v)
        {
            unchecked
            {
                return (h ^ (uint)v) * 1099511628211L;
            }
        }

        private static long Mix4(long h, float4 v) => Mix(Mix(Mix(Mix(h, v.x), v.y), v.z), v.w);
    }

    /// <summary>A managed float list as PanoramaPasses.IFloats (the hub's merges on the main thread; never in a job).</summary>
    public struct PlaceFloats : PanoramaPasses.IFloats
    {
        public List<float> L;
        public float Get(int i) => L[i];
        public void Set(int i, float v) => L[i] = v;
        public int Count => L.Count;
        public void Add(float v) => L.Add(v);
        public void Clear() => L.Clear();

        public void Resize(int n)
        {
            if (n < L.Count)
                L.RemoveRange(n, L.Count - n);
            while (L.Count < n)
                L.Add(0f);
        }

        public void Release() => L.Clear();
    }
}
