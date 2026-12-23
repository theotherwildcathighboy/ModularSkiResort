// The panorama's input scene and its file format (spike P0). The fixture writer (Fixture.cs) and the Corwen export (bridge ops
// heightsfile / treesfile + a cdp-eval of TrailMapState, a later slot) write the same files; Scene.Load reads both unchanged.
// A scene folder holds:
//   heights.json   {"format":"msr-heights-1","main":{grid},"backdrop":{grid}|null}; grid = {"file","minX","minZ","cellM","cols","rows",
//                  "scale","offset"}: a raw little-endian ushort file, rows from the south (z ascending), columns from the west (x
//                  ascending), height m = offset + scale x value (the game: TerrainHeightData scale / offset). "main" is the playable
//                  ground around the resort at full resolution (3.5 m); "backdrop" a coarse wide grid (the game's backdrop heights).
//                  T352c: optional "water": {"main": {"file","cols","rows"}, "backdrop": {...}|null}: raw little-endian float32 per height
//                  cell, the water code (PanoramaRules.WaterCode: + still depth m, - open depth m, 0 dry); the loader raises the heights
//                  to the water surface where wet (the game's HeightsJob: terrain + depth).
//   trees.csv      header x,z,y,crownW,height,state,kind; one row per tree: plan point (m), ground height (m), crown width and tree height
//                  (m, the static search tree's Bounds3), Tree.m_State bits (Stump 0x10 and Collected 0x20 are skipped), kind c conifer,
//                  b broadleaf, empty = guess by aspect (crown / height over 0.7 = broadleaf).
//   state.json     TrailMapState as the hub binds it (contract 75): minX, minZ, sizeM, trails[] {name, band, trailKind, loop, widthM,
//                  pts (map units, x right, y down, north up)}, lifts[] {name, x0, y0, x1, y1}. Other fields are ignored.
//   extras.json    optional: title (the resort's name for the map's cartouche), buildings[] {name, kind lodge|station|hut|shop, x, z, w, d, h, angleDeg} (world m), trails[] with world
//                  points {name, kind groomed|natural|glade|cattrack|bowl, band, widthM, loop, pts [x, z, ...]}, lifts[] {name, towers
//                  [x, z, ...], type} (tower plan points by lift name, synthesized when absent; T346: the lift type id, LiftTypeDef.Id
//                  fixedGrip / detachable / gondola / tram), roads[] {widthM, highway, pts [x, z, ...]} (T344: the major roads, plan
//                  points, on the ground), capacityPerHour and snowmakingPct (T346: the area's uphill capacity and snowmaking share as
//                  the hub's frame shows them; absent = no value), places[] {kind, x, z, facts, spaces, heightM} (T353b: the trail map's
//                  places as PanoramaPlaces world records, docs research 1.1 T353B-PLACES-CONTRACT section 6).
// World axes are the game's: x east, z north, y up.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal sealed class HeightGrid
    {
        public float MinX, MinZ, CellM;
        public int Cols, Rows;
        public float[] H;
        /// <summary>T352c: the water code per cell (PanoramaRules.WaterCode: + still depth, - open depth, 0 dry; null = no water). H is
        /// the water SURFACE where wet (terrain + depth), as the game's HeightsJob writes it.</summary>
        public float[] W;

        public float MaxX => MinX + (Cols - 1) * CellM;
        public float MaxZ => MinZ + (Rows - 1) * CellM;
    }

    internal struct TreeRow
    {
        public float X, Z, Y, CrownW, HeightM;
        public int State;
        public bool Broadleaf;
        public bool Fg;   // a view-only foreground framing tree (Renderer.ForegroundGroups)
    }

    internal sealed class TrailIn
    {
        public string Name;
        public bool Pale;   // a trail of another part (PanoTrail.Pale)
        public byte Kind;   // PanoramaRules.Kind*
        public int Band;    // 1 green .. 4 double black
        public float WidthM;
        public bool Loop;
        public float2[] Pts;   // world plan points
        public float GradePct; // T352c: the crux grade in percent (state.json gradePct; 0 = none): the European class (DisplayUnits.EuClassOf)
        public int Ink;        // T352c: the line ink in the scheme in use (PanoramaPasses.TrailInkOf); 0 = the band's North American ink
        public int Number = -1;     // the number on the picture: the game's own (state.json number, 0 = the trail has none), -1 = not known: index + 1
    }

    internal sealed class LiftIn
    {
        public string Name;
        public int Shows;   // PanoLift.Shows
        public float2 Base, Top;
        public float2[] Towers;   // null = synthesize
        public string Type;       // T346: LiftTypeDef.Id, null = not known
    }

    /// <summary>T344 (P3a): a major road: world points (x, ground or deck height, z), its width (m), highway rules.</summary>
    internal sealed class RoadIn
    {
        public float WidthM;
        public bool Highway;
        public float3[] Pts;
        /// <summary>T352d: PanoramaRoads.Kind* and the name's index in Scene.RoadNames (-1: none), as the game's snapshot gives them.</summary>
        public int Kind = PanoramaRoads.KindMajor, Name = -1;
    }

    internal sealed class BuildingIn
    {
        public string Name, Kind;
        public float X, Z, W, D, H, AngleDeg;
        public int Shape;   // PanoramaShapes
    }

    /// <summary>Heights for the rules: the main grid (bilinear), the backdrop outside it, a blend over FadeM at the main grid's edge.</summary>
    internal struct Field : PanoramaRules.IHeightField
    {
        public float[] M;
        public float MMinX, MMinZ, MInv, MCell;
        public int MCols, MRows;
        public float[] B;
        public float BMinX, BMinZ, BInv;
        public int BCols, BRows;
        public float FadeM;
        /// <summary>T352c: the water codes on the main and the backdrop grid (HeightGrid.W), HasW false = no water (PanoField.HasW 0).</summary>
        public float[] WM, WB;
        public bool HasW;

        public static Field Of(HeightGrid main, HeightGrid back)
        {
            var f = new Field { FadeM = 200f };
            if (main != null)
            {
                f.M = main.H; f.MMinX = main.MinX; f.MMinZ = main.MinZ; f.MCell = main.CellM; f.MInv = 1f / main.CellM; f.MCols = main.Cols; f.MRows = main.Rows;
                f.WM = main.W;
            }
            if (back != null)
            {
                f.B = back.H; f.BMinX = back.MinX; f.BMinZ = back.MinZ; f.BInv = 1f / back.CellM; f.BCols = back.Cols; f.BRows = back.Rows;
                f.WB = back.W;
            }
            f.HasW = f.WM != null || f.WB != null;
            if (f.HasW)
            {
                // the game sizes both water grids with the height grids (PanoramaSystem.ScheduleFront): a missing one is dry
                if (f.M != null && f.WM == null) f.WM = new float[f.M.Length];
                if (f.B != null && f.WB == null) f.WB = new float[f.B.Length];
            }
            return f;
        }

        // ---- T352c: water (the twin of PanoField.Water) ------------------------------------------------------------------------------

        private static float2 WaterBilin(float[] a, int cols, int rows, float gx, float gz)
        {
            gx = gx < 0f ? 0f : gx > cols - 1.001f ? cols - 1.001f : gx;
            gz = gz < 0f ? 0f : gz > rows - 1.001f ? rows - 1.001f : gz;
            int x0 = (int)gx, z0 = (int)gz;
            int i = z0 * cols + x0;
            return PanoramaRules.WaterBilin(a[i], a[i + 1], a[i + cols], a[i + cols + 1], gx - x0, gz - z0);
        }

        private float2 WaterBack(float x, float z) => B == null ? float2.zero : WaterBilin(WB, BCols, BRows, (x - BMinX) * BInv, (z - BMinZ) * BInv);

        /// <summary>Water at a plan point: x = depth (m), y = its open part (PanoramaRules.WaterBilin); PanoField.Water exactly.</summary>
        public float2 Water(float x, float z)
        {
            if (!HasW)
                return float2.zero;
            if (M == null)
                return WaterBack(x, z);
            float gx = (x - MMinX) * MInv, gz = (z - MMinZ) * MInv;
            if (gx < 0f || gz < 0f || gx > MCols - 1 || gz > MRows - 1)
                return B == null ? WaterBilin(WM, MCols, MRows, gx, gz) : WaterBack(x, z);
            float2 wm = WaterBilin(WM, MCols, MRows, gx, gz);
            if (B == null)
                return wm;
            float edge = math.min(math.min(gx, gz), math.min(MCols - 1 - gx, MRows - 1 - gz)) * MCell;
            if (edge >= FadeM)
                return wm;
            return math.lerp(WaterBack(x, z), wm, math.smoothstep(0f, FadeM, edge));
        }

        /// <summary>The water coverage 0..1 at a plan point (PanoField.WaterCoverAt).</summary>
        public float WaterCoverAt(float x, float z) => !HasW ? 0f : PanoramaRules.WaterCover(Water(x, z).x);

        private static float Bilin(float[] a, int cols, int rows, float gx, float gz)
        {
            gx = gx < 0f ? 0f : gx > cols - 1.001f ? cols - 1.001f : gx;
            gz = gz < 0f ? 0f : gz > rows - 1.001f ? rows - 1.001f : gz;
            int x0 = (int)gx, z0 = (int)gz;
            float tx = gx - x0, tz = gz - z0;
            int i = z0 * cols + x0;
            float a0 = a[i] + (a[i + 1] - a[i]) * tx;
            float a1 = a[i + cols] + (a[i + cols + 1] - a[i + cols]) * tx;
            return a0 + (a1 - a0) * tz;
        }

        public float Backdrop(float x, float z) => B == null ? 0f : Bilin(B, BCols, BRows, (x - BMinX) * BInv, (z - BMinZ) * BInv);

        public float Height(float x, float z)
        {
            if (M == null)
                return Backdrop(x, z);
            float gx = (x - MMinX) * MInv, gz = (z - MMinZ) * MInv;
            if (gx < 0f || gz < 0f || gx > MCols - 1 || gz > MRows - 1)
                return B == null ? Bilin(M, MCols, MRows, gx, gz) : Backdrop(x, z);
            float hm = Bilin(M, MCols, MRows, gx, gz);
            if (B == null)
                return hm;
            float edge = math.min(math.min(gx, gz), math.min(MCols - 1 - gx, MRows - 1 - gz)) * MCell;
            if (edge >= FadeM)
                return hm;
            return math.lerp(Backdrop(x, z), hm, math.smoothstep(0f, FadeM, edge));
        }

        /// <summary>True inside the main grid (where the tree data and the fine light map live).</summary>
        public bool InMain(float x, float z) => M != null && x >= MMinX && z >= MMinZ && x <= MMinX + (MCols - 1) * MCell && z <= MMinZ + (MRows - 1) * MCell;
    }

    internal sealed class Scene
    {
        public string Name;
        public bool Part;   // the picture of one part (PanoramaState.Part)
        public string Title;   // the resort's name (extras.json title), null = none
        public float CapacityPerHour = -1f, SnowmakingPct = -1f;   // T346 (extras.json), -1 = no value
        /// <summary>r12: the poster as the game wrote it: heights in feet (extras.json "imperial": true) and the key's service lines
        /// (extras.json "services": ["Lodges: 6", ...]; absent = the host's "Lodges: 2").</summary>
        public bool Imperial;
        public readonly List<string> Services = new List<string>();
        public HeightGrid Main, Back;
        public float2 BoxMin;
        public float BoxSize;
        public readonly List<TreeRow> Trees = new List<TreeRow>();
        public readonly List<TrailIn> Trails = new List<TrailIn>();
        public readonly List<LiftIn> Lifts = new List<LiftIn>();
        /// <summary>The base areas with a name (the game's, else derived: PrintHost.Bases): name, plan point, height.</summary>
        public readonly List<(string Name, float2[] Ring)> BaseRings = new List<(string, float2[])>();
        public readonly List<(string Name, float2 At, float M)> Bases = new List<(string, float2, float)>();
        public readonly List<BuildingIn> Buildings = new List<BuildingIn>();
        /// <summary>T353b: the world places (PanoramaPlaces.PlaceStride records; extras.json places[]).</summary>
        public readonly List<float> Places = new List<float>();
        /// <summary>T356: road edges whose kind came from the game's speed (extras.json speedMps; a captured scene).</summary>
        public int RoadSpeeds;
        public readonly List<RoadIn> Roads = new List<RoadIn>();
        /// <summary>T352d: the road names by name index (the game's aggregate names, NameSystem); the fixture's "name" fields.</summary>
        public readonly List<string> RoadNames = new List<string>();
        /// <summary>T352d: the roads of the scene file before the selection (PanoramaRoads.SelectRoads), for the RD gates.</summary>
        public int RoadsIn;
        public int TreesSkipped;

        public Field Field() => PanoramaBatch.Field.Of(Main, Back);

        /// <summary>The trails' points before T344 smoothing (null before SmoothTrails), for the smoothing gate.</summary>
        public List<float2[]> RawTrailPts;

        /// <summary>T344 (P3a): every trail's points smoothed once (PanoramaPasses.SmoothSpine, the game's PanoramaWork.SmoothTrails).</summary>
        public void SmoothTrails()
        {
            if (RawTrailPts != null)
                return;
            RawTrailPts = new List<float2[]>();
            // T352b: all trails at once (PanoramaPasses.SmoothAll: the junction ends need the other trails), as the game's PrepareJob
            HFloats a = HFloats.New(), b = HFloats.New(), joins = HFloats.New();
            HItems<float2> pts = HItems<float2>.New();
            HItems<PanoTrail> trs = HItems<PanoTrail>.New();
            foreach (TrailIn tr in Trails)
            {
                RawTrailPts.Add(tr.Pts);
                trs.Add(new PanoTrail { First = pts.Count, Count = tr.Pts.Length, Kind = tr.Kind, Band = tr.Band, Loop = tr.Loop ? 1 : 0, WidthM = tr.WidthM, Ink = tr.Ink });
                foreach (float2 q in tr.Pts)
                    pts.Add(q);
            }
            PanoramaPasses.SmoothAll(ref pts, ref trs, ref a, ref b, ref joins);
            JoinTo = new int[2 * Trails.Count];
            for (int t = 0; t < Trails.Count; t++)
            {
                PanoTrail pt = trs.Get(t);
                var outPts = new float2[pt.Count];
                for (int i = 0; i < pt.Count; i++)
                    outPts[i] = pts.Get(pt.First + i);
                Trails[t].Pts = outPts;
                JoinTo[2 * t] = (int)joins.Get(2 * t * PanoramaPasses.JoinStride);
                JoinTo[2 * t + 1] = (int)joins.Get((2 * t + 1) * PanoramaPasses.JoinStride);
            }
        }

        /// <summary>T352b: per trail end (2t + e) the trail it joined (SmoothAll), -1 none.</summary>
        public int[] JoinTo;

        /// <summary>T352f step 3: the back set's scene (the game's back input: PanoramaSystem.SubsetOf): the terrain, trees, buildings, roads and
        /// places shared, only the trails and lifts flagged, the trails from their raw points (smoothed again among themselves, as the game's
        /// PrepareJob smooths its input). <paramref name="trailMap"/> gets each kept trail's index in this scene.</summary>
        public Scene Subset(bool[] trails, bool[] lifts, List<int> trailMap)
        {
            var s = new Scene
            {
                Name = Name + "-back", Title = Title, CapacityPerHour = CapacityPerHour, SnowmakingPct = SnowmakingPct, Imperial = Imperial,
                Main = Main, Back = Back, BoxMin = BoxMin, BoxSize = BoxSize, RoadSpeeds = RoadSpeeds, RoadsIn = RoadsIn, TreesSkipped = TreesSkipped,
            };
            s.Services.AddRange(Services);
            s.Bases.AddRange(Bases);
            s.Trees.AddRange(Trees);
            s.Buildings.AddRange(Buildings);
            s.Places.AddRange(Places);
            s.Roads.AddRange(Roads);
            s.RoadNames.AddRange(RoadNames);
            for (int t = 0; t < Trails.Count; t++)
            {
                if (t >= trails.Length || !trails[t])
                    continue;
                TrailIn o = Trails[t];
                trailMap?.Add(t);
                s.Trails.Add(new TrailIn
                {
                    Name = o.Name, Kind = o.Kind, Band = o.Band, WidthM = o.WidthM, Loop = o.Loop, GradePct = o.GradePct, Ink = o.Ink, Number = o.Number >= 0 ? o.Number : t + 1,
                    Pts = RawTrailPts != null ? RawTrailPts[t] : o.Pts,
                });
            }
            for (int l = 0; l < Lifts.Count; l++)
                if (l < lifts.Length && lifts[l])
                    s.Lifts.Add(Lifts[l]);
            s.SmoothTrails();
            return s;
        }

        /// <summary>The scene of one part's picture (PanoramaParts): every trail and lift stays, those of the other parts pale. A link lift
        /// belongs to both of its parts.</summary>
        public Scene PartOf(int part, int[] trail, int[] liftBase, int[] liftTop)
        {
            var all = new bool[math.max(Trails.Count, Lifts.Count)];
            for (int i = 0; i < all.Length; i++)
                all[i] = true;
            Scene s = Subset(all, all, null);
            s.Name = Name + "-part" + part;
            s.Part = true;
            for (int t = 0; t < s.Trails.Count; t++)
                s.Trails[t].Pale = trail[t] != part;
            for (int l = 0; l < s.Lifts.Count; l++)
            {
                LiftIn o = s.Lifts[l];
                s.Lifts[l] = new LiftIn { Name = o.Name, Base = o.Base, Top = o.Top, Towers = o.Towers, Type = o.Type, Shows = PanoramaParts.ShowsOf(liftBase[l] == part, liftTop[l] == part) };
            }
            return s;
        }

        // ---- load --------------------------------------------------------------------------------------------------------------------

        public static Scene Load(string dir)
        {
            var s = new Scene { Name = Path.GetFileName(dir.TrimEnd('/', '\\')) };
            using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "heights.json"))))
            {
                JsonElement root = doc.RootElement;
                if (root.GetProperty("format").GetString() != "msr-heights-1")
                    throw new InvalidDataException("heights.json: format is not msr-heights-1");
                s.Main = ReadGrid(dir, root.GetProperty("main"));
                if (root.TryGetProperty("backdrop", out JsonElement b) && b.ValueKind == JsonValueKind.Object)
                    s.Back = ReadGrid(dir, b);
                // T352c: optional water codes, one per height cell: "water": {"main": {"file","cols","rows"}, "backdrop": {...}|null}
                if (root.TryGetProperty("water", out JsonElement w) && w.ValueKind == JsonValueKind.Object)
                {
                    ReadWater(dir, w, "main", s.Main);
                    ReadWater(dir, w, "backdrop", s.Back);
                }
            }
            ReadTrees(Path.Combine(dir, "trees.csv"), s);
            ReadState(Path.Combine(dir, "state.json"), s);
            string extras = Path.Combine(dir, "extras.json");
            if (File.Exists(extras))
                ReadExtras(extras, s);
            Field f = s.Field();
            foreach (RoadIn rd in s.Roads)
            {
                // the export has plan points: the road on the ground, sampled about every RoadStepM as the game's snapshot samples a curve
                var dense = new List<float3>();
                for (int i = 0; i + 1 < rd.Pts.Length; i++)
                {
                    float3 a = rd.Pts[i], b = rd.Pts[i + 1];
                    int k = math.max(1, (int)math.ceil(math.distance(a.xz, b.xz) / PanoramaPasses.RoadStepM));
                    for (int j = 0; j < k; j++)
                        dense.Add(math.lerp(a, b, j / (float)k));
                }
                dense.Add(rd.Pts[rd.Pts.Length - 1]);
                for (int i = 0; i < dense.Count; i++)
                    dense[i] = new float3(dense[i].x, f.Height(dense[i].x, dense[i].z), dense[i].z);
                rd.Pts = dense.ToArray();
            }
            ReadBuildings(s, Reach);
            SelectRoads(s);
            return s;
        }

        /// <summary>How far the buildings are read: x = every one (m), y = the bigger ones (m), z = their side (m), w = at most this many.</summary>
        internal static float4 Reach = new float4(PanoramaReach.NearM, PanoramaReach.TownM, PanoramaReach.TownSideM, PanoramaReach.MostBuildings);
        public int BuildingsIn;

        /// <summary>The game snapshot's choice of buildings (PanoramaSystem.ObjectCollector) on the scene's.</summary>
        internal static void ReadBuildings(Scene s, float4 reach)
        {
            s.BuildingsIn = s.Buildings.Count;
            float[] all = Distances(s);
            HFloats far = HFloats.New();
            var found = new List<BuildingIn>();
            for (int i = 0; i < all.Length; i++)
            {
                BuildingIn b = s.Buildings[i];
                math.sincos(math.radians(b.AngleDeg), out float sin, out float cos);
                float side = math.max(math.abs(cos) * b.W + math.abs(sin) * b.D, math.abs(sin) * b.W + math.abs(cos) * b.D);
                if (!PanoramaReach.Reads(all[i], side, reach.x, reach.y, reach.z))
                    continue;
                found.Add(b);
                far.Add(all[i]);
            }
            PanoramaReach.Nearest(ref far, (int)reach.w);
            s.Buildings.Clear();
            for (int i = 0; i < found.Count; i++)
                if (far.Get(i) > 0.5f)
                    s.Buildings.Add(found[i]);
        }

        /// <summary>The distance (m) of each building to the resort, from the grid of the game's search.</summary>
        internal static float[] Distances(Scene s) => Distances(s, s.Buildings.Select(b => new float2(b.X, b.Z)));

        internal static float[] Distances(Scene s, IEnumerable<float2> at)
        {
            var main = new PanoGrid { MinX = s.Main.MinX, MinZ = s.Main.MinZ, Cell = s.Main.CellM, Cols = s.Main.Cols, Rows = s.Main.Rows };
            HItems<PanoTrail> trails = HItems<PanoTrail>.New();
            HItems<float2> pts = HItems<float2>.New();
            HItems<PanoLift> lifts = HItems<PanoLift>.New();
            HFloats places = HFloats.New(), grid = HFloats.New();
            foreach (TrailIn t in s.Trails)
            {
                trails.Add(new PanoTrail { First = pts.Count, Count = t.Pts.Length, Loop = t.Loop ? 1 : 0 });
                foreach (float2 p in t.Pts)
                    pts.Add(p);
            }
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base, Top = l.Top });
            foreach (float v in s.Places)
                places.Add(v);
            PanoramaReach.Fill(ref grid, main, ref trails, ref pts, ref lifts, ref places);
            return at.Select(p => PanoramaReach.Distance(ref grid, main, PanoramaReach.Size(main), p)).ToArray();
        }

        /// <summary>T352d: the game snapshot's road step on the scene's roads: each road of the file is one edge candidate (a small one only
        /// within PanoramaRoads.AccessReachM of the base anchor), PanoramaRoads.SelectRoads keeps and joins them; Roads becomes its output.</summary>
        internal static void SelectRoads(Scene s)
        {
            s.RoadsIn = s.Roads.Count;
            var lifts = HItems<PanoLift>.New();
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base });
            var buildings = HItems<PanoBuilding>.New();
            foreach (BuildingIn b in s.Buildings)
                buildings.Add(new PanoBuilding { X = b.X, Z = b.Z, W = b.W, D = b.D, H = b.H, AngleDeg = b.AngleDeg, Lodge = b.Kind == "lodge" ? 1 : 0 });
            HFloats anchors = HFloats.New(), cand = HFloats.New(), work = HFloats.New(), chain = HFloats.New(), outRoads = HFloats.New();
            PanoramaRoads.Anchors(ref lifts, ref buildings, ref anchors);
            bool hasBase = PanoramaRoads.BaseAnchor(ref lifts, ref buildings, out float2 baseAt);
            foreach (RoadIn rd in s.Roads)
            {
                if (rd.Pts.Length < 2)
                    continue;
                if (rd.Kind == PanoramaRoads.KindSmall && (!hasBase || math.min(math.distance(rd.Pts[0].xz, baseAt), math.distance(rd.Pts[rd.Pts.Length - 1].xz, baseAt)) > PanoramaRoads.AccessReachM))
                    continue;
                if (cand.Count + PanoramaRoads.Head + 3 * rd.Pts.Length > PanoramaRoads.CandMaxFloats)
                    continue;
                cand.Add(rd.Pts.Length);
                cand.Add(rd.WidthM);
                cand.Add(rd.Kind);
                cand.Add(rd.Name);
                foreach (float3 q in rd.Pts)
                {
                    cand.Add(q.x);
                    cand.Add(q.y);
                    cand.Add(q.z);
                }
            }
            PanoramaRoads.SelectRoads(ref cand, ref anchors, baseAt, hasBase, ref work, ref chain, ref outRoads, PanoramaPasses.RoadMaxFloats);
            s.Roads.Clear();
            for (int at = 0; at + PanoramaRoads.Head <= outRoads.Count; at = PanoramaRoads.Next(ref outRoads, at))
            {
                int n = PanoramaRoads.Count(ref outRoads, at);
                var pts = new float3[n];
                for (int i = 0; i < n; i++)
                    pts[i] = PanoramaRoads.Pt(ref outRoads, at, i);
                int kind = (int)outRoads.Get(at + 2);
                s.Roads.Add(new RoadIn { WidthM = outRoads.Get(at + 1), Kind = kind, Highway = kind == PanoramaRoads.KindHighway, Name = (int)outRoads.Get(at + 3), Pts = pts });
            }
        }

        /// <summary>T352c: one grid's water codes (raw little-endian float32, the height grid's cells and order); the heights become the
        /// water surface (terrain + depth) where wet, as the game's HeightsJob.</summary>
        private static void ReadWater(string dir, JsonElement w, string key, HeightGrid g)
        {
            if (g == null || !w.TryGetProperty(key, out JsonElement e) || e.ValueKind != JsonValueKind.Object)
                return;
            string file = e.GetProperty("file").GetString();
            if (e.GetProperty("cols").GetInt32() != g.Cols || e.GetProperty("rows").GetInt32() != g.Rows)
                throw new InvalidDataException($"{file}: the water grid does not match the {key} height grid");
            byte[] raw = File.ReadAllBytes(Path.Combine(dir, file));
            if (raw.Length != g.Cols * g.Rows * 4)
                throw new InvalidDataException($"{file}: {raw.Length} bytes, expected {g.Cols * g.Rows * 4}");
            g.W = new float[g.Cols * g.Rows];
            for (int i = 0; i < g.W.Length; i++)
            {
                g.W[i] = BitConverter.ToSingle(raw, 4 * i);
                g.H[i] += math.abs(g.W[i]);
            }
        }

        /// <summary>Fills the capture's basins with open water up to a level (m): a capture taken without water gets its lake back.</summary>
        public void Flood(float level)
        {
            foreach (HeightGrid g in new[] { Main, Back })
            {
                if (g == null)
                    continue;
                g.W ??= new float[g.H.Length];
                for (int i = 0; i < g.H.Length; i++)
                    if (level - g.H[i] > PanoramaRules.WaterMinDepthM)
                    {
                        g.W[i] = PanoramaRules.WaterCode(level - g.H[i], 1f, level, 0f, false);
                        g.H[i] = level;
                    }
            }
        }

        /// <summary>T352c: writes one grid's water codes (ReadWater's format) and its JSON entry.</summary>
        public static void WriteWater(string dir, string file, HeightGrid g, Utf8JsonWriter j)
        {
            var raw = new byte[g.W.Length * 4];
            for (int i = 0; i < g.W.Length; i++)
                BitConverter.GetBytes(g.W[i]).CopyTo(raw, 4 * i);
            File.WriteAllBytes(Path.Combine(dir, file), raw);
            j.WriteStartObject();
            j.WriteString("file", file);
            j.WriteNumber("cols", g.Cols);
            j.WriteNumber("rows", g.Rows);
            j.WriteEndObject();
        }

        private static HeightGrid ReadGrid(string dir, JsonElement e)
        {
            var g = new HeightGrid
            {
                MinX = e.GetProperty("minX").GetSingle(),
                MinZ = e.GetProperty("minZ").GetSingle(),
                CellM = e.GetProperty("cellM").GetSingle(),
                Cols = e.GetProperty("cols").GetInt32(),
                Rows = e.GetProperty("rows").GetInt32(),
            };
            float scale = e.GetProperty("scale").GetSingle(), offset = e.GetProperty("offset").GetSingle();
            byte[] raw = File.ReadAllBytes(Path.Combine(dir, e.GetProperty("file").GetString()));
            if (raw.Length != g.Cols * g.Rows * 2)
                throw new InvalidDataException($"{e.GetProperty("file").GetString()}: {raw.Length} bytes, expected {g.Cols * g.Rows * 2}");
            g.H = new float[g.Cols * g.Rows];
            for (int i = 0; i < g.H.Length; i++)
                g.H[i] = offset + scale * (ushort)(raw[2 * i] | raw[2 * i + 1] << 8);
            return g;
        }

        private static void ReadTrees(string path, Scene s)
        {
            string[] lines = File.ReadAllLines(path);
            string[] head = lines[0].Split(',');
            int Col(string n) => Array.IndexOf(head, n);
            int cx = Col("x"), cz = Col("z"), cy = Col("y"), cw = Col("crownW"), ch = Col("height"), cs = Col("state"), ck = Col("kind");
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0)
                    continue;
                string[] p = lines[i].Split(',');
                float F(int c) => float.Parse(p[c], CultureInfo.InvariantCulture);
                var t = new TreeRow { X = F(cx), Z = F(cz), Y = F(cy), CrownW = F(cw), HeightM = F(ch), State = cs >= 0 ? int.Parse(p[cs], CultureInfo.InvariantCulture) : 2 };
                if ((t.State & 0x30) != 0 || !(t.HeightM > 0.5f))
                {
                    s.TreesSkipped++;
                    continue;
                }
                string kind = ck >= 0 && ck < p.Length ? p[ck].Trim() : "";
                t.Broadleaf = kind == "b" || (kind != "c" && t.CrownW / t.HeightM > 0.7f);
                s.Trees.Add(t);
            }
        }

        private static byte KindOfTrailKind(int k) => k switch
        {
            1 => PanoramaRules.SwathGroomed,
            2 => PanoramaRules.SwathNatural,
            3 => PanoramaRules.SwathCatTrack,
            4 => PanoramaRules.SwathBowl,
            _ => PanoramaRules.SwathGroomed,   // a 1.0.x run area (0): groomed by default
        };

        private static byte KindOfName(string k) => k switch
        {
            "groomed" => PanoramaRules.SwathGroomed,
            "natural" => PanoramaRules.SwathNatural,
            "glade" => PanoramaRules.SwathGlade,
            "cattrack" => PanoramaRules.SwathCatTrack,
            "bowl" => PanoramaRules.SwathBowl,
            _ => PanoramaRules.SwathGroomed,
        };

        /// <summary>A TrailMapState point (map units, y down) to the world (TrailMapRules.ToMap inverted).</summary>
        public static float2 FromMap(float u, float v, float2 min, float size) =>
            new float2(min.x + u / TrailMapRules.MapUnits * size, min.y + (1f - v / TrailMapRules.MapUnits) * size);

        private static void ReadState(string path, Scene s)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement r = doc.RootElement;
            s.BoxMin = new float2(r.GetProperty("minX").GetSingle(), r.GetProperty("minZ").GetSingle());
            s.BoxSize = r.GetProperty("sizeM").GetSingle();
            foreach (JsonElement t in r.GetProperty("trails").EnumerateArray())
            {
                var pts = new List<float2>();
                JsonElement[] a = ToArray(t.GetProperty("pts"));
                for (int i = 0; i + 1 < a.Length; i += 2)
                    pts.Add(FromMap(a[i].GetSingle(), a[i + 1].GetSingle(), s.BoxMin, s.BoxSize));
                s.Trails.Add(new TrailIn
                {
                    Name = t.GetProperty("name").GetString(),
                    Kind = KindOfTrailKind(t.TryGetProperty("trailKind", out JsonElement tk) ? tk.GetInt32() : 0),
                    Band = t.GetProperty("band").GetInt32(),
                    WidthM = t.TryGetProperty("widthM", out JsonElement w) ? w.GetSingle() : 30f,
                    Loop = t.TryGetProperty("loop", out JsonElement lp) && lp.GetBoolean(),
                    Number = t.TryGetProperty("number", out JsonElement nr) ? nr.GetInt32() : -1,
                    GradePct = t.TryGetProperty("gradePct", out JsonElement gp) && gp.ValueKind == JsonValueKind.Number ? gp.GetSingle() : 0f,
                    Pts = pts.ToArray(),
                });
            }
            if (r.TryGetProperty("bases", out JsonElement bases))
                foreach (JsonElement b in bases.EnumerateArray())
                {
                    var at = new List<float2>();
                    foreach (JsonElement line in b.GetProperty("lines").EnumerateArray())
                    {
                        JsonElement[] a = ToArray(line);
                        for (int i = 0; i + 1 < a.Length; i += 2)
                            at.Add(FromMap(a[i].GetSingle(), a[i + 1].GetSingle(), s.BoxMin, s.BoxSize));
                    }
                    s.BaseRings.Add((b.GetProperty("name").GetString(), at.ToArray()));
                }
            foreach (JsonElement l in r.GetProperty("lifts").EnumerateArray())
                s.Lifts.Add(new LiftIn
                {
                    Name = l.GetProperty("name").GetString(),
                    Base = FromMap(l.GetProperty("x0").GetSingle(), l.GetProperty("y0").GetSingle(), s.BoxMin, s.BoxSize),
                    Top = FromMap(l.GetProperty("x1").GetSingle(), l.GetProperty("y1").GetSingle(), s.BoxMin, s.BoxSize),
                });
        }

        private static JsonElement[] ToArray(JsonElement e)
        {
            var list = new List<JsonElement>();
            foreach (JsonElement x in e.EnumerateArray())
                list.Add(x);
            return list.ToArray();
        }

        private static float2[] Pairs(JsonElement e)
        {
            JsonElement[] a = ToArray(e);
            var p = new float2[a.Length / 2];
            for (int i = 0; i < p.Length; i++)
                p[i] = new float2(a[2 * i].GetSingle(), a[2 * i + 1].GetSingle());
            return p;
        }

        private static void ReadExtras(string path, Scene s)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement r = doc.RootElement;
            if (r.TryGetProperty("title", out JsonElement title) && title.ValueKind == JsonValueKind.String)
                s.Title = title.GetString();
            if (r.TryGetProperty("imperial", out JsonElement imp) && imp.ValueKind == JsonValueKind.True)
                s.Imperial = true;
            if (r.TryGetProperty("services", out JsonElement svs) && svs.ValueKind == JsonValueKind.Array)
                foreach (JsonElement sv in svs.EnumerateArray())
                    s.Services.Add(sv.GetString());
            if (r.TryGetProperty("buildings", out JsonElement bs))
                foreach (JsonElement b in bs.EnumerateArray())
                    s.Buildings.Add(new BuildingIn
                    {
                        Name = b.GetProperty("name").GetString(),
                        Kind = b.GetProperty("kind").GetString(),
                        X = b.GetProperty("x").GetSingle(),
                        Z = b.GetProperty("z").GetSingle(),
                        W = b.GetProperty("w").GetSingle(),
                        D = b.GetProperty("d").GetSingle(),
                        H = b.GetProperty("h").GetSingle(),
                        AngleDeg = b.TryGetProperty("angleDeg", out JsonElement a) ? a.GetSingle() : 0f,
                        Shape = b.TryGetProperty("shape", out JsonElement sh) ? sh.GetInt32() : 0,
                    });
            if (r.TryGetProperty("roads", out JsonElement rs))
                foreach (JsonElement rd in rs.EnumerateArray())
                {
                    float2[] p = Pairs(rd.GetProperty("pts"));
                    var q = new float3[p.Length];
                    for (int i = 0; i < p.Length; i++)
                        q[i] = new float3(p[i].x, 0f, p[i].y);
                    bool highway = rd.TryGetProperty("highway", out JsonElement hw) && hw.GetBoolean();
                    // T352d: the kind ("highway", "major", "small"; an older scene: highway or major) and the name (one index per distinct name)
                    string kindName = rd.TryGetProperty("kind", out JsonElement kn) ? kn.GetString() : highway ? "highway" : "major";
                    int kind = kindName == "highway" ? PanoramaRoads.KindHighway : kindName == "small" ? PanoramaRoads.KindSmall : PanoramaRoads.KindMajor;
                    // T356: a captured edge with its speed (the slot 7 roads op) takes the game's rule, not the capture's kind string
                    if (rd.TryGetProperty("speedMps", out JsonElement sp))
                    {
                        kind = PanoramaRoads.KindOf(highway, sp.GetSingle());
                        s.RoadSpeeds++;
                    }
                    int name = -1;
                    if (rd.TryGetProperty("name", out JsonElement nm) && !string.IsNullOrEmpty(nm.GetString()))
                    {
                        name = s.RoadNames.IndexOf(nm.GetString());
                        if (name < 0)
                        {
                            name = s.RoadNames.Count;
                            s.RoadNames.Add(nm.GetString());
                        }
                    }
                    s.Roads.Add(new RoadIn { WidthM = rd.GetProperty("widthM").GetSingle(), Highway = kind == PanoramaRoads.KindHighway, Kind = kind, Name = name, Pts = q });
                }
            if (r.TryGetProperty("trails", out JsonElement ts))
                foreach (JsonElement t in ts.EnumerateArray())
                    s.Trails.Add(new TrailIn
                    {
                        Name = t.GetProperty("name").GetString(),
                        Kind = KindOfName(t.GetProperty("kind").GetString()),
                        Band = t.GetProperty("band").GetInt32(),
                        WidthM = t.GetProperty("widthM").GetSingle(),
                        Loop = t.TryGetProperty("loop", out JsonElement lp) && lp.GetBoolean(),
                        Pts = Pairs(t.GetProperty("pts")),
                    });
            if (r.TryGetProperty("lifts", out JsonElement ls))
                foreach (JsonElement l in ls.EnumerateArray())
                {
                    string name = l.GetProperty("name").GetString();
                    LiftIn lift = s.Lifts.Find(x => x.Name == name);
                    if (lift != null && l.TryGetProperty("towers", out JsonElement tw))
                        lift.Towers = Pairs(tw);
                    if (lift != null && l.TryGetProperty("type", out JsonElement ty) && ty.ValueKind == JsonValueKind.String)
                        lift.Type = ty.GetString();
                }
            if (r.TryGetProperty("places", out JsonElement ps))   // T353b
                foreach (JsonElement p in ps.EnumerateArray())
                {
                    s.Places.Add(p.GetProperty("kind").GetInt32());
                    s.Places.Add(p.GetProperty("x").GetSingle());
                    s.Places.Add(p.GetProperty("z").GetSingle());
                    s.Places.Add(p.GetProperty("facts").GetInt32());
                    s.Places.Add(p.TryGetProperty("spaces", out JsonElement sp) ? sp.GetInt32() : 0);
                    s.Places.Add(p.TryGetProperty("heightM", out JsonElement hm) ? hm.GetSingle() : 0f);
                }
            if (r.TryGetProperty("capacityPerHour", out JsonElement cap) && cap.ValueKind == JsonValueKind.Number)
                s.CapacityPerHour = cap.GetSingle();
            if (r.TryGetProperty("snowmakingPct", out JsonElement snow) && snow.ValueKind == JsonValueKind.Number)
                s.SnowmakingPct = snow.GetSingle();
        }

        // ---- write (the fixture uses the same format the export will) -----------------------------------------------------------------

        public static void WriteGrid(string dir, string file, HeightGrid g, float offset, float scale, Utf8JsonWriter j)
        {
            var raw = new byte[g.H.Length * 2];
            for (int i = 0; i < g.H.Length; i++)
            {
                int v = (int)math.round((g.H[i] - offset) / scale);
                ushort u = (ushort)math.clamp(v, 0, 65535);
                raw[2 * i] = (byte)u;
                raw[2 * i + 1] = (byte)(u >> 8);
            }
            File.WriteAllBytes(Path.Combine(dir, file), raw);
            j.WriteStartObject();
            j.WriteString("file", file);
            j.WriteNumber("minX", g.MinX);
            j.WriteNumber("minZ", g.MinZ);
            j.WriteNumber("cellM", g.CellM);
            j.WriteNumber("cols", g.Cols);
            j.WriteNumber("rows", g.Rows);
            j.WriteNumber("scale", scale);
            j.WriteNumber("offset", offset);
            j.WriteEndObject();
        }
    }
}
