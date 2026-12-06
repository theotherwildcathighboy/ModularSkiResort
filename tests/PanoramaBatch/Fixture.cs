// The Ash Flat fixture in the panorama's input format (Scene.cs): the harness mountain of the relief tests (scenarios.js heightAt,
// TrailBatch Relief.cs AshFlatHeight: the same numbers), the trailMapOpen scenario's trails and lifts as a TrailMapState JSON, and a
// synthetic forest and buildings. Outside the harness box the terrain is invented (stated in the report): the ridge closes 650 m north of
// the box so the box holds a summit, and a ring of ranges 2-8 km out stands in for the game's backdrop heights.
// The forest imitates a game forest, not a grid: random trees in 8 m sites, closed stands below a ragged tree line with a density
// gradient (thinner and smaller higher up), scattered krummholz above, meadows and copses on the plain, a few broadleaves low down, every
// trail, lift line and building cut out with a ragged edge (as the mod's run corridors and the glade tool do in the game).
// T352c: two water variants of the same fixture (WaterLake, WaterRiver): a still lake on the plain east of Lift 2's base (frozen in
// the painting) and an open river running north-south over the plain west of the resort (both in the auto view). The water grid holds the game's water code
// (PanoramaRules.WaterCode); the height files hold the lake / river bed (the terrain), the loader raises it to the flat water surface.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class Fixture
    {
        public const float BoxMin = -800f, BoxSize = 1600f;

        private static double Smooth(double e0, double e1, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - e0) / (e1 - e0)));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>scenarios.js heightAt / Relief.cs AshFlatHeight: xm east, zm from the north edge of the 1,600 m box.</summary>
        public static double AshFlat(double xm, double zm)
        {
            const double box = 1600.0;
            double u = xm / box, v = zm / box;
            double ridge = 420.0 * Math.Exp(-Math.Pow((u - 0.52 + 0.04 * Math.Sin(v * 7.0)) / 0.17, 2.0));
            double shoulder = 160.0 * Math.Exp(-Math.Pow((u - 0.82) / 0.2, 2.0)) * Math.Exp(-Math.Pow((v - 0.3) / 0.25, 2.0));
            double s = Math.Max(0.0, Math.Min(1.0, (0.68 - v) / 0.45));
            double fall = s * s * (3.0 - 2.0 * s);
            return fall * fall * (ridge + shoulder) + 3.0 * Math.Sin(u * 40.0) * Math.Sin(v * 33.0) * 0.1;
        }

        private static double Ridged(double x, double z)
        {
            double r = 0, amp = 1, f = 1;
            for (int o = 0; o < 5; o++)
            {
                double n = PanoramaRules.Noise((float)(x * f + 11.0 * o), (float)(z * f + 3.0 * o), 77u);
                r += amp * (1.0 - Math.Abs(n * 2.0 - 1.0));
                amp *= 0.5;
                f *= 2.03;
            }
            return r / 1.9375;
        }

        /// <summary>World height (x east, z north): the harness box, its ridge closed north of the box, and the backdrop ring.</summary>
        public static float Height(double x, double z)
        {
            double xm = x - BoxMin, zmN = BoxMin + BoxSize - z, n = z - BoxMin;
            double h = AshFlat(xm, zmN);
            if (n > BoxSize)
                h *= Smooth(BoxSize + 650.0, BoxSize, n);
            double r = Math.Sqrt(x * x + (z - 300.0) * (z - 300.0));
            double ring = Smooth(2200.0, 4600.0, r);
            if (ring > 0.0)
                h += ring * (180.0 + 1050.0 * Math.Pow(Ridged(x / 1500.0, z / 1500.0), 1.6));
            return (float)h;
        }

        private static float2 M(float u, float v) => Scene.FromMap(u, v, new float2(BoxMin, BoxMin), BoxSize);

        // the trailMapOpen scenario (scenarios.js), as TrailMapState: name, band, trailKind, loop, widthM, pts (map units)
        private static readonly (string name, int band, int kind, bool loop, float w, float[] pts)[] Trails =
        {
            ("Ash Flat Meadow", 1, 1, false, 40f, new float[] { 180, 120, 230, 260, 300, 420, 320, 600, 360, 820 }),
            ("Trail 2", 2, 1, false, 30f, new float[] { 520, 100, 560, 300, 640, 480, 700, 700, 760, 880 }),
            ("North Face", 3, 2, false, 25f, new float[] { 820, 90, 860, 250, 900, 420 }),
            ("Cat Track", 1, 3, false, 8f, new float[] { 150, 900, 400, 930, 650, 920, 900, 900 }),
            ("Steep Gullies", 3, 2, false, 240f, new float[] { 610, 120, 640, 300, 600, 460 }),
            ("Old Sawmill Run", 2, 1, false, 30f, new float[] { 60, 160, 90, 340, 130, 520, 110, 700 }),
            ("Maximiliana Oberhollenzer Bowl", 4, 4, true, 0f, new float[] { 420, 520, 520, 500, 560, 600, 500, 680, 410, 640 }),
        };

        private static readonly (string name, float x0, float y0, float x1, float y1)[] Lifts =
        {
            ("Meadow Quad", 340, 860, 230, 110),
            ("Lift 2", 780, 880, 560, 90),
        };

        /// <summary>Fixture extras: a glade (world points) and the buildings (world m, before the renderer's exaggeration).</summary>
        private static readonly (string name, string kind, float u, float v, float w, float d, float h, float ang)[] Buildings =
        {
            ("Ash Flat Lodge", "lodge", 560, 952, 46, 20, 10, 0),
            ("Rental", "shop", 470, 962, 22, 13, 7, 8),
            ("Tickets", "hut", 640, 948, 10, 8, 5, -6),
            ("Midway Hut", "lodge", 462, 452, 26, 14, 8, 18),
            ("Summit Patrol", "hut", 600, 64, 11, 9, 6, 30),
        };

        /// <summary>T353b: the fixture's places (map units; docs research 1.1 T353B-PLACES-CONTRACT section 6) as the hub would send them: our
        /// base lodge (a road lodge: Tickets and Food), the mid hut (Food), the patrol hut (First aid), a vanilla hotel and clinic beside the
        /// base, a bus stop, a free lot and a paid lot (the hub writes a lot only from SkiParkingRules.MinLotSpaces: a 6-space lot is never
        /// written) and a restroom near the lodge (the Park Adventures DLC's).</summary>
        internal static readonly (int kind, float u, float v, int facts, int spaces, float h)[] Places =
        {
            (PanoramaPlaces.KindResort, 560, 952, PanoramaPlaces.FactTickets | PanoramaPlaces.FactFood, 0, 10),
            (PanoramaPlaces.KindResort, 462, 452, PanoramaPlaces.FactFood, 0, 8),
            (PanoramaPlaces.KindResort, 600, 64, PanoramaPlaces.FactFirstAid, 0, 6),
            (PanoramaPlaces.KindVanilla, 720, 985, PanoramaPlaces.FactLodging, 0, 14),
            (PanoramaPlaces.KindVanilla, 735, 1000, PanoramaPlaces.FactMedical, 0, 8),
            (PanoramaPlaces.KindTransit, 505, 995, PanoramaPlaces.FactBus, 0, 0),
            (PanoramaPlaces.KindParking, 420, 985, PanoramaPlaces.FactParking, 48, 0),
            (PanoramaPlaces.KindParking, 650, 1000, PanoramaPlaces.FactParking | PanoramaPlaces.FactPaid, 120, 0),
            (PanoramaPlaces.KindVanilla, 595, 965, PanoramaPlaces.FactRestroom, 0, 3),
        };

        /// <summary>T344 (P3a): synthetic roads in map units (the fixture is invented, so a road is too): the valley road in front of the base
        /// with a spur to the lodge, and a highway farther down the valley. T352d: named as the game names them (one name per road), the
        /// valley road in two edges that meet the spur at its node, the spur a small road (the access road: PanoramaRoads.SelectRoads finds it
        /// from the lodge to the first major road), and a small road far from the resort that the selection drops.</summary>
        private static readonly (float w, string kind, string name, float[] pts)[] Roads =
        {
            (18f, "major", "Valley Road", new float[] { -260, 1070, 40, 1052, 300, 1022, 470, 1004 }),
            (18f, "major", "Valley Road", new float[] { 470, 1004, 640, 1008, 860, 1030, 1120, 1058, 1400, 1090 }),
            (12f, "small", "Lodge Road", new float[] { 470, 1004, 520, 985, 555, 972 }),
            (26f, "highway", "Route 9", new float[] { -500, 1290, -100, 1262, 300, 1238, 700, 1232, 1100, 1246, 1500, 1272 }),
            (10f, "small", "Mill Lane", new float[] { 1240, 1150, 1330, 1168, 1460, 1176 }),
        };

        private static readonly float[] GladeMap = { 160, 250, 172, 400, 196, 560 };

        /// <summary>T352c: the water variants (Write's <c>water</c>): none, the still lake, the open river.</summary>
        public const int WaterNone = 0, WaterLake = 1, WaterRiver = 2;

        /// <summary>T352c: the water surface (m): under the plain's ground (0 +- 0.3 m) so only the dug bed holds water.</summary>
        public const float WaterSurfaceM = -0.5f;

        /// <summary>T352c: the lake (center x, z; radii m; deepest m) and the river (center line x at z, half width m, deepest m).</summary>
        public static readonly float2 LakeCenter = new float2(780f, -480f), LakeRadii = new float2(180f, 110f);
        public const float LakeDeepM = 6f, RiverHalfM = 28f, RiverDeepM = 3.5f;

        public static float RiverX(float z) => -870f + 40f * math.sin(z / 230f);

        /// <summary>T352c: the bed's depth below the surface at a point (m; negative outside: the bank rises into the ground).</summary>
        public static float Bed(int water, float x, float z)
        {
            if (water == WaterLake)
            {
                float2 d = (new float2(x, z) - LakeCenter) / LakeRadii;
                float e = math.length(d) * (1f + 0.14f * (PanoramaRules.Noise(x / 90f, z / 90f, 71u) - 0.5f));
                return LakeDeepM * (1f - e * e);
            }
            if (water == WaterRiver)
            {
                float q = math.abs(x - RiverX(z)) / RiverHalfM;
                return RiverDeepM * (1f - q * q);
            }
            return -1e9f;
        }

        /// <summary>T352c: the depth of water at a point (m), as the game's WaterUtils.SampleDepth would read it on this fixture.</summary>
        public static float DepthAt(int water, float x, float z) => water == WaterNone ? 0f : math.max(0f, WaterSurfaceM - math.min(Height(x, z), WaterSurfaceM - Bed(water, x, z)));

        public static void Write(string dir, int water = WaterNone)
        {
            Directory.CreateDirectory(dir);
            // heights: main 4 m over +-1,800 m, backdrop 32 m over +-8,000 m (u16, scale 1/16 m, offset -50 m)
            const float scale = 0.0625f, offset = -50f;
            HeightGrid main = Grid(-1800f, -1800f, 4f, 901), back = Grid(-8000f, -8000f, 32f, 501);
            if (water != WaterNone)
            {
                Dig(main, water, offset, scale);
                Dig(back, water, offset, scale);
            }
            using (var ms = new MemoryStream())
            {
                using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    j.WriteStartObject();
                    j.WriteString("format", "msr-heights-1");
                    j.WritePropertyName("main");
                    Scene.WriteGrid(dir, "heights-main.u16", main, offset, scale, j);
                    j.WritePropertyName("backdrop");
                    Scene.WriteGrid(dir, "heights-backdrop.u16", back, offset, scale, j);
                    if (water != WaterNone)
                    {
                        j.WritePropertyName("water");
                        j.WriteStartObject();
                        j.WritePropertyName("main");
                        Scene.WriteWater(dir, "water-main.f32", main, j);
                        j.WritePropertyName("backdrop");
                        Scene.WriteWater(dir, "water-backdrop.f32", back, j);
                        j.WriteEndObject();
                    }
                    j.WriteEndObject();
                }
                File.WriteAllBytes(Path.Combine(dir, "heights.json"), ms.ToArray());
            }
            WriteState(dir);
            WriteExtras(dir);
            WriteTrees(dir, water);
        }

        /// <summary>T352c: digs the bed into a grid (the heights the u16 file will hold: the step applied here, so the loader's surface,
        /// bed + depth, is WaterSurfaceM exactly) and sets its water codes: still for the lake, open for the river; a depth under
        /// WaterMinDepthM is dry ground (the game's HeightsJob rule).</summary>
        private static void Dig(HeightGrid g, int water, float offset, float scale)
        {
            g.W = new float[g.H.Length];
            for (int r = 0; r < g.Rows; r++)
                for (int c = 0; c < g.Cols; c++)
                {
                    int i = r * g.Cols + c;
                    float x = g.MinX + c * g.CellM, z = g.MinZ + r * g.CellM;
                    float bed = math.min(g.H[i], WaterSurfaceM - Bed(water, x, z));
                    bed = offset + scale * math.clamp(math.round((bed - offset) / scale), 0f, 65535f);
                    float depth = WaterSurfaceM - bed;
                    g.H[i] = bed;
                    g.W[i] = depth > PanoramaRules.WaterMinDepthM ? PanoramaRules.WaterCode(depth, water == WaterRiver ? 1f : 0f, WaterSurfaceM, 0f, false) : 0f;
                }
        }

        private static HeightGrid Grid(float minX, float minZ, float cellM, int n)
        {
            var g = new HeightGrid { MinX = minX, MinZ = minZ, CellM = cellM, Cols = n, Rows = n, H = new float[n * n] };
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    g.H[r * n + c] = Height(minX + c * cellM, minZ + r * cellM);
            return g;
        }

        private static void WriteState(string dir)
        {
            using var ms = new MemoryStream();
            using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                j.WriteStartObject();
                j.WriteBoolean("open", true);
                j.WriteBoolean("ready", true);
                j.WriteNumber("minX", BoxMin);
                j.WriteNumber("minZ", BoxMin);
                j.WriteNumber("sizeM", BoxSize);
                j.WriteStartArray("trails");
                foreach (var t in Trails)
                {
                    j.WriteStartObject();
                    j.WriteString("name", t.name);
                    j.WriteNumber("band", t.band);
                    j.WriteNumber("trailKind", t.kind);
                    j.WriteBoolean("loop", t.loop);
                    j.WriteNumber("widthM", t.w);
                    j.WriteStartArray("pts");
                    foreach (float p in t.pts)
                        j.WriteNumberValue(p);
                    j.WriteEndArray();
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteStartArray("lifts");
                foreach (var l in Lifts)
                {
                    j.WriteStartObject();
                    j.WriteString("name", l.name);
                    j.WriteNumber("x0", l.x0);
                    j.WriteNumber("y0", l.y0);
                    j.WriteNumber("x1", l.x1);
                    j.WriteNumber("y1", l.y1);
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteEndObject();
            }
            File.WriteAllBytes(Path.Combine(dir, "state.json"), ms.ToArray());
        }

        private static void WriteExtras(string dir)
        {
            using var ms = new MemoryStream();
            using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                j.WriteStartObject();
                j.WriteString("title", "Ash Flat");
                j.WriteStartArray("buildings");
                foreach (var b in Buildings)
                {
                    float2 p = M(b.u, b.v);
                    j.WriteStartObject();
                    j.WriteString("name", b.name);
                    j.WriteString("kind", b.kind);
                    j.WriteNumber("x", p.x);
                    j.WriteNumber("z", p.y);
                    j.WriteNumber("w", b.w);
                    j.WriteNumber("d", b.d);
                    j.WriteNumber("h", b.h);
                    j.WriteNumber("angleDeg", b.ang);
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteStartArray("roads");
                foreach (var rd in Roads)
                {
                    j.WriteStartObject();
                    j.WriteNumber("widthM", rd.w);
                    j.WriteBoolean("highway", rd.kind == "highway");
                    j.WriteString("kind", rd.kind);   // T352d
                    j.WriteString("name", rd.name);
                    j.WriteStartArray("pts");
                    for (int i = 0; i + 1 < rd.pts.Length; i += 2)
                    {
                        float2 p = M(rd.pts[i], rd.pts[i + 1]);
                        j.WriteNumberValue(p.x);
                        j.WriteNumberValue(p.y);
                    }
                    j.WriteEndArray();
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteStartArray("trails");
                j.WriteStartObject();
                j.WriteString("name", "Birch Glade");
                j.WriteString("kind", "glade");
                j.WriteNumber("band", 2);
                j.WriteNumber("widthM", 50);
                j.WriteBoolean("loop", false);
                j.WriteStartArray("pts");
                for (int i = 0; i + 1 < GladeMap.Length; i += 2)
                {
                    float2 p = M(GladeMap[i], GladeMap[i + 1]);
                    j.WriteNumberValue(p.x);
                    j.WriteNumberValue(p.y);
                }
                j.WriteEndArray();
                j.WriteEndObject();
                j.WriteEndArray();
                // T346: what the poster's band reads from the hub in game: the lift types and the area's uphill capacity and
                // snowmaking share (the harness trailMapOpen scenario's values: Meadow Quad detachable, Lift 2 fixed grip, 3,600/h, 53 %)
                j.WriteStartArray("lifts");
                foreach ((string name, string type) in new[] { ("Meadow Quad", "detachable"), ("Lift 2", "fixedGrip") })
                {
                    j.WriteStartObject();
                    j.WriteString("name", name);
                    j.WriteString("type", type);
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteStartArray("places");   // T353b
                foreach (var pl in Places)
                {
                    float2 p = M(pl.u, pl.v);
                    j.WriteStartObject();
                    j.WriteNumber("kind", pl.kind);
                    j.WriteNumber("x", p.x);
                    j.WriteNumber("z", p.y);
                    j.WriteNumber("facts", pl.facts);
                    j.WriteNumber("spaces", pl.spaces);
                    j.WriteNumber("heightM", pl.h);
                    j.WriteEndObject();
                }
                j.WriteEndArray();
                j.WriteNumber("capacityPerHour", 3600);
                j.WriteNumber("snowmakingPct", 53);
                j.WriteEndObject();
            }
            File.WriteAllBytes(Path.Combine(dir, "extras.json"), ms.ToArray());
        }

        private struct Cut
        {
            public float2[] Pts;
            public float Half;
            public bool Loop;
            public float Keep;   // share of trees kept inside (a glade)
        }

        private static float DistToLine(float2 p, float2[] pts, bool loop)
        {
            float best = float.MaxValue;
            int n = pts.Length;
            for (int i = 0; i + 1 < n; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts[i], pts[i + 1]));
            if (loop && n > 2)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts[n - 1], pts[0]));
            return best;
        }

        public static bool InPolygon(float2 p, float2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }

        private static float2[] MapPts(float[] a)
        {
            var p = new float2[a.Length / 2];
            for (int i = 0; i < p.Length; i++)
                p[i] = M(a[2 * i], a[2 * i + 1]);
            return p;
        }

        private static void WriteTrees(string dir, int water)
        {
            var cuts = new List<Cut>();
            foreach (var t in Trails)
                cuts.Add(new Cut { Pts = MapPts(t.pts), Half = t.loop ? 6f : math.max(t.w, 8f) * 0.5f + 3f, Loop = t.loop, Keep = 0f });
            cuts.Add(new Cut { Pts = MapPts(GladeMap), Half = 25f, Keep = 0.42f });
            foreach (var l in Lifts)
                cuts.Add(new Cut { Pts = new[] { M(l.x0, l.y0), M(l.x1, l.y1) }, Half = 9f });
            var buildings = new List<float3>();   // x, z, clear radius
            foreach (var b in Buildings)
            {
                float2 p = M(b.u, b.v);
                buildings.Add(new float3(p.x, p.y, math.max(b.w, b.d) * 0.9f + 14f));
            }
            float2 village = M(560, 950);
            buildings.Add(new float3(village.x, village.y, 150f));   // the base area: parking, paths, the lodge's yard
            const float relief = 430f;
            var sb = new StringBuilder("x,z,y,crownW,height,state,kind\n");
            int site = 0, count = 0;
            const float step = 8f;
            for (float z = -1760f; z < 1760f; z += step)
                for (float x = -1760f; x < 1760f; x += step)
                {
                    site++;
                    uint us = (uint)site;
                    float jx = x + (PanoramaRules.Hash01(us * 3u + 1u) - 0.5f) * step, jz = z + (PanoramaRules.Hash01(us * 3u + 2u) - 0.5f) * step;
                    float h = Height(jx, jz);
                    float share = math.saturate(h / relief);
                    float line = 0.60f + 0.24f * (PanoramaRules.Noise(jx / 160f, jz / 160f, 5u) - 0.5f);
                    // stands: the mountain mostly forest with clearings; the plain meadows with copses; a soft density edge on both
                    float onHill = math.smoothstep(0.01f, 0.06f, share);
                    float nHill = PanoramaRules.Noise(jx / 120f + 7f, jz / 120f, 9u) * 0.75f + PanoramaRules.Noise(jx / 40f, jz / 40f, 10u) * 0.25f;
                    float nPlain = PanoramaRules.Noise(jx / 170f, jz / 170f, 11u) * 0.7f + PanoramaRules.Noise(jx / 45f, jz / 45f, 12u) * 0.3f;
                    float standHill = math.smoothstep(0.22f, 0.34f, nHill), standPlain = math.smoothstep(0.50f, 0.60f, nPlain);
                    float stand = math.lerp(standPlain, standHill, onHill);
                    float below = 1f - math.smoothstep(line - 0.06f, line + 0.02f, share);
                    float perHa = stand * below * (160f - 80f * math.smoothstep(0.15f, line, share));
                    // krummholz above the tree line, lone trees in the meadows
                    perHa += (1f - below) * (1f - math.smoothstep(line + 0.02f, line + 0.12f, share)) * 9f;
                    perHa += (1f - stand) * below * (1f - onHill) * 0.8f;
                    if (PanoramaRules.Hash01(us * 3u + 3u) >= perHa * step * step / 10000f)
                        continue;
                    float2 p = new float2(jx, jz);
                    if (DepthAt(water, jx, jz) > 0f)
                        continue;   // T352c: no tree stands in the lake or the river
                    float rag = (PanoramaRules.Noise(jx / 18f, jz / 18f, 21u) - 0.5f) * 7f;
                    bool cut = false;
                    foreach (Cut c in cuts)
                    {
                        bool inside = c.Loop ? InPolygon(p, c.Pts) || DistToLine(p, c.Pts, true) < c.Half + rag : DistToLine(p, c.Pts, false) < c.Half + rag;
                        if (inside && PanoramaRules.Hash01(us * 7u + 5u) >= c.Keep)
                        {
                            cut = true;
                            break;
                        }
                    }
                    foreach (float3 b in buildings)
                        cut |= math.distance(p, b.xy) < b.z + rag * 2f;
                    if (cut)
                        continue;
                    bool broad = share < 0.06f && PanoramaRules.Hash01(us * 11u) < 0.22f;
                    float tall = math.lerp(21f, 11f, math.saturate(share / math.max(line, 0.1f))) * (0.78f + 0.44f * PanoramaRules.Hash01(us * 13u));
                    float crown = broad ? tall * 0.85f : tall * 0.48f;
                    sb.Append(jx.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(jz.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(h.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(crown.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(tall.ToString("F2", CultureInfo.InvariantCulture)).Append(",2,")
                      .Append(broad ? 'b' : 'c').Append('\n');
                    count++;
                }
            File.WriteAllText(Path.Combine(dir, "trees.csv"), sb.ToString());
        }
    }
}
