// T355c (T355-DESIGN section 2): the terrain park rules (TerrainParkRules.cs) and the saved feature (SkiTrailFeature.cs). Cases:
// - TB-PK1 placement: the grade window per size (S 8 %, M 14 %, L 20 % minimum, 45 % maximum), groomed only, on the trail, the width rule
//          (footprint W + 2 x WallClearM), the gap between features, the cap, the lift station and lift line clearances
// - TB-PK2 the halfpipe: 18-45 %, snow guns on the trail, a straight or gently curving section (radius 229 m and up), even ground
// - TB-PK3 Auto line: deterministic, only the band's picks, never a halfpipe, every pick passes Check against the rest, kept features kept
// - TB-PK4 Distribute (an edit's re-projection): an unchanged shape keeps every cm; a split sends each feature to its piece; a feature
//          whose footprint no longer ends on the trail or lies far from it is dropped; one placed by hand keeps its plan place
// - TB-PK5 money: PaidOf (negatives count 0), GeometryPaid, a removed feature's refund = what it paid
// - TB-PK6 the stand rule (Stands): a park flag and snow under the feature, open or not; a halfpipe also needs snow guns on; WaitOf, SnowHolds
// - TB-PK7 park size, upkeep and the entrance gate's arc
// - TB-PK8 the tables: palette keys unique, PickOf round trip, a refusal key per reason, the gate prefabs equal TrailSignRules', the hub's
//          PARK_PICKS (bindings.ts) in palette order
// Critique v1 (2026-12-06):
// - TB-PK9  H1 the stand pass reads the LIVE flags: the night close (FlagOpen off) keeps the key and the features; the snow going changes
//          the key and stands nothing (no upkeep, no size) and back; ParkFeatureSystem reads a trail's flags only through FlagsOf (source scan)
// - TB-PK10 H2 / L1 the height check: on a sagging slope the fitted height differs from the terrain for good, yet anchors taken from the
//          terrain at stand time never drift over many passes; a real terrain edit under the far end does
// - TB-PK11 M1 / L4 Revalidate: an untouched layout keeps everything; a narrowed trail drops the halfpipe; a slope edit drops a kicker out of
//          its window; a join of two full parks keeps MaxPerTrail; a natural kind and snow guns off keep the layout (stand rules, not edits)
// - TB-PK12 M3 the halfpipe masts (f: the keep distance, owned by TrailPropRules, is half the pipe spacing plus 1 m): PipeMastPoints = PipeDress' masts; a lit park trail's wall masts keep ParkMastKeepM off them, so no two
//          masts stand under MinSpacingM apart, and the rest of the trail keeps its wall masts; guns keep MastClearM off pipe masts
// - TB-PK13 flags: the pole and its cloth (FlagPole01 + FlagPole01_Clt) at each of the four corners; both names in AllPrefabs; r17 d: each cloth flies out of its
//          corner, 45 degrees off the axis (edge-on from the ends before)
// - TB-PK14 fix check M3: the pipe's masts and flags keep the dressing's clear rules: none within StationKeepOutM of a station, LineClearM of
//          a lift line, or on another trail; a flag and its cloth go together; ClearPoints drops the same mast points; a new station changes
//          the blockers key; the park pass and the Placer both call the rule
// - TB-PK15 fix check: a dormant layout (Off, or a natural trail) stands nothing, so it bills 0 upkeep and scores size 0; the pass skips a
//          trail without FlagPark and drops its standing; upkeep and size come from what stands
// r17 (test slot 11: trees inside the halfpipe and among the features):
// - TB-PK16 trees: a 1 m grid of trees around a kicker and a lit halfpipe with flags; every tree inside a footprint falls, none outside the
//          footprint plus TreeMarginM except within TreeDressM of a mast or flag, the count matches the grown boxes' area; the park pass
//          fells through the rule with the lift corridor's filter and the bulldozer's end state (source scan)
// r17 (test slot 11 FAIL 3: the hub's "Edit features" opened the stroke mode; a second click opened the park tool):
// - TB-PK17 the activeTool setter only stores the tool, and OnStartRunning's Closed() cleared ParkTarget: ActivatePark keeps the target in
//          m_ParkOnStart, OnStartRunning restores it after Closed() on a live trail, ParkClosed clears it (source scan)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void ParkTests()
        {
            PkPlacement();
            PkPipe();
            PkAuto();
            PkDistribute();
            PkMoney();
            PkStands();
            PkSize();
            PkTables();
            PkLive();
            PkDrift();
            PkRevalidate();
            PkMasts();
            PkFlags();
            PkClear();
            PkDormant();
            PkTrees();
            PkToolStart();
            PkPipeCurve();
            PkPlanKey();
            PkMeasure();
            PkWaitText();
        }

        // a trail from (0, 0) heading +y that curves toward +x on a circle of radius r (m), one spine point every 2 m
        private static TrailShape PkArc(float radiusM, float lengthM, float widthM)
        {
            int n = (int)math.ceil(lengthM / 2f) + 1;
            var a = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                float th = math.min(lengthM, i * 2f) / radiusM;
                a.Pos[i] = new float2(radiusM - radiusM * math.cos(th), radiusM * math.sin(th));
                a.Width[i] = widthM;
            }
            return a;
        }

        // a plane falling at pct percent along the chord of the footprint at [atM, atM + lengthM] (the bend rule alone decides)
        private static Func<float2, float> PkChordPlane(TrailShape s, float atM, float lengthM, float pct)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            TerrainParkRules.Frame(s, arc, atM, 0f, lengthM, out float2 _, out float2 axis);
            return p => -math.dot(p, axis) * pct / 100f;
        }

        /// <summary>TB-PK2f..h: a halfpipe on a gently curving trail. The rule: the heading, smoothed over PipeHeadingWindowM, within
        /// PipeBendDeg (25) of the pipe's axis; on a centered arc that is L / 2R, so the 120 m pipe fits a radius of 138 m and up.</summary>
        private static void PkPipeCurve()
        {
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            const float at = 100f, pipe = 120f;
            // the limit: a 137.5 m radius reads 25 degrees at the ends (L / 2R), a 150 m one 22.9
            float limitR = pipe / (2f * math.radians(TerrainParkRules.PipeBendDeg));
            Check(math.abs(limitR - 137.5f) < 0.5f, "TB-PK2f", $"the limit radius is {limitR:F1} m");
            foreach (float r in new[] { 150f, 200f, 250f, 400f, 1000f })
            {
                TrailShape a = PkArc(r, 400f, 80f);
                float[] arc = TrailRules.Arc(a.Pos);
                TerrainParkRules.Frame(a, arc, at, 0f, pipe, out float2 _, out float2 axis);
                float bend = TerrainParkRules.MaxBendDeg(a, arc, at, pipe, axis);
                float want = math.degrees(pipe / (2f * r));
                Check(math.abs(bend - want) < 0.5f, "TB-PK2f", $"R {r} m: the bend reads {bend:F2} degrees, L / 2R = {want:F2}");
                Check(PkCheck(a, TerrainParkRules.PickPipe, at, PkChordPlane(a, at, pipe, 30f), flags: guns) == ParkRefusal.None, "TB-PK2f",
                      $"a halfpipe fits a gentle curve of radius {r} m");
            }
            foreach (float r in new[] { 125f, 100f })
            {
                TrailShape a = PkArc(r, 400f, 80f);
                Check(PkCheck(a, TerrainParkRules.PickPipe, at, PkChordPlane(a, at, pipe, 30f), flags: guns) == ParkRefusal.PipeBend, "TB-PK2g",
                      $"a curve of radius {r} m is too tight for the 120 m pipe");
            }
            // the shot's case: about 20 degrees of turn spread over the footprint (radius 344 m, 10 degrees at each end: the old limit) fits
            TrailShape gentle = PkArc(344f, 400f, 80f);
            Check(PkCheck(gentle, TerrainParkRules.PickPipe, at, PkChordPlane(gentle, at, pipe, 30f), flags: guns) == ParkRefusal.None, "TB-PK2g",
                  "20 degrees of turn over the pipe's length fits");
            // a drawn stroke's wiggle: the spine zigzags 0.5 m every 5 m (11 degrees a segment) on a straight trail
            var zig = new TrailShape(81);
            for (int i = 0; i < 81; i++)
            {
                zig.Pos[i] = new float2((i & 1) == 0 ? -0.5f : 0.5f, i * 5f);
                zig.Width[i] = 60f;
            }
            Check(PkCheck(zig, TerrainParkRules.PickPipe, at, PkPlane(30f), flags: guns) == ParkRefusal.None, "TB-PK2h",
                  "a stroke's wiggle is no bend (the heading is smoothed over 10 m)");
            // the walls still hold the straight footprint: a 250 m curve on a 50 m trail leaves the 35.3 m pipe outside a wall
            TrailShape tight = PkArc(250f, 400f, 50f);
            Check(PkCheck(tight, TerrainParkRules.PickPipe, at, PkChordPlane(tight, at, pipe, 30f), flags: guns) == ParkRefusal.Narrow, "TB-PK2h",
                  "on a curve the straight pipe still needs room between the walls");
        }

        /// <summary>TB-PK18: the prop plan key (TrailPropRules.PlanKey). A flag that changes no prop (park on / off without lights, open,
        /// closed, signs) keeps every trail's key, so the park switch on one trail of 11 re-plans none; shape, kind, guns, lights, spacing,
        /// density, terrain, a lit park's features, a neighbor's surface and a lift station within the reach move it; a trail or station
        /// outside the reach and the order keep it. After a load the first switch re-plans none: the plan stores the key of the inputs it
        /// read (TrailPlanKeys.Planned), and the load's note runs before the lift census knows the stations.</summary>
        private static void PkPlanKey()
        {
            PkPlanReach();
            const string W = "TB-PK18";
            TrailShape s = PkLine(400f, 40f);
            float[] heights = new float[s.Count];
            for (int i = 0; i < s.Count; i++)
                heights[i] = -s.Pos[i].y * 0.3f;
            uint hk = TrailPropRules.HeightsHash(heights);
            uint park = TrailPropRules.MixFeature(2166136261u, 0, 15000, TerrainParkRules.KindPipe, 0, 0);
            var others = new List<TrailShape> { PkLine(300f, 30f), TrailRules.Line(new float2(100f, 0f), new float2(100f, 300f), 30f) };
            uint shared = NearOf(s, new[] { s, others[0], others[1] }, new[] { new float2(0f, -20f) });
            int baseFlags = TrailRules.FlagSnowmaking;
            Func<int, uint> key = flags => TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, flags, 0, 0, 100, park, hk, shared);
            uint k0 = key(baseFlags);
            Check(key(baseFlags | TrailRules.FlagPark) == k0, W, "park on (no lights) keeps the key");
            Check(key(baseFlags | TrailRules.FlagOpen) == k0 && key(baseFlags | TrailRules.FlagClosed) == k0 && key(baseFlags | TrailRules.FlagSignsOff) == k0,
                  W, "open, closed and signs off keep the key");
            int lit = baseFlags | TrailRules.FlagLights;
            Check(key(lit) != k0, W, "lights on moves the key");
            Check(key(lit | TrailRules.FlagPark) != key(lit), W, "a lit park's pipe masts move the key");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, lit | TrailRules.FlagPark, 0, 0, 100, park + 1u, hk, shared) !=
                  key(lit | TrailRules.FlagPark), W, "a lit park's features move the key");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, baseFlags | TrailRules.FlagPark, 0, 0, 100, park + 1u, hk, shared) == k0,
                  W, "an unlit park's features keep the key (no prop reads them)");
            Check(key(0) != k0, W, "snow guns off moves the key");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, baseFlags, 90, 0, 100, park, hk, shared) != k0, W, "a carried gun spacing moves it");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, lit, 0, 60, 100, park, hk, shared) != key(lit), W, "a carried mast spacing moves it");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, baseFlags, 0, 0, 50, park, hk, shared) != k0, W, "the density moves it");
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailCatTrack, baseFlags, 0, 0, 100, park, hk, shared) != k0, W, "the kind moves it");
            Check(TrailPropRules.PlanKey(PkLine(401f, 40f), TrailRules.TrailGroomed, baseFlags, 0, 0, 100, park, hk, shared) != k0, W, "the shape moves it");
            heights[3] += 1f;
            Check(TrailPropRules.PlanKey(s, TrailRules.TrailGroomed, baseFlags, 0, 0, 100, park, TrailPropRules.HeightsHash(heights), shared) != k0,
                  W, "a terrain edit under the spine moves it");
            Check(NearOf(s, new[] { s, PkLine(310f, 30f), others[1] }, new[] { new float2(0f, -20f) }) != shared, W, "a neighbor's edit moves the key");
            Check(NearOf(s, new[] { s, others[0], TrailRules.Line(new float2(100f, 0f), new float2(100f, 310f), 30f) }, new[] { new float2(0f, -20f) }) == shared,
                  W, "an edit of a trail 63 m beyond the walls keeps the key (outside the reach)");
            Check(NearOf(s, new[] { s, others[0], others[1] }, new[] { new float2(0f, -21f) }) != shared, W, "a lift station move moves the key");
            Check(NearOf(s, new[] { s, others[0], others[1] }, new[] { new float2(0f, -20f), new float2(200f, 200f) }) == shared, W,
                  "a lift station far from the walls keeps the key");
            Check(NearOf(s, new[] { others[1], s, others[0] }, new[] { new float2(0f, -20f) }) == shared, W, "the key does not depend on the order");
            Check(TrailPropRules.LineHash(new float4(0f, 0f, 10f, 10f)) != TrailPropRules.LineHash(new float4(0f, 0f, 10f, 11f)), W, "a lift line chord hashes its ends");

            // 11 trails, the park switch on one of them; count the trails whose key moved
            var map = new List<TrailShape>();
            for (int i = 0; i < 11; i++)
                map.Add(TrailRules.Line(new float2(i * 60f, 0f), new float2(i * 60f + 10f, 500f), 40f));
            int replans = 0;
            for (int i = 0; i < 11; i++)
            {
                int before = baseFlags, after = i == 4 ? baseFlags | TrailRules.FlagPark : baseFlags;
                uint sh = NearOf(map[i], map.ToArray(), new float2[0]);
                uint a = TrailPropRules.PlanKey(map[i], TrailRules.TrailGroomed, before, 0, 0, 100, 0u, 0u, sh);
                uint b = TrailPropRules.PlanKey(map[i], TrailRules.TrailGroomed, after, 0, 0, 100, 0u, 0u, sh);
                replans += a != b ? 1 : 0;
            }
            Check(replans == 0, W, $"the park switch on one of 11 trails re-plans {replans} trail(s), want 0 (11 before the key)");

            // after a load (the placer's key book is empty): the load's first note runs before the lift census knows the stations, the
            // load's plan reads them. The first park switch afterwards compares against the keys the plan stored (TrailPlanKeys.Planned).
            // every trail has a lift station at its top, so every key moves once the census knows them
            float2[] tops = Enumerable.Range(0, 11).Select(i => new float2(i * 60f, -10f)).ToArray();
            uint[] shNote = Enumerable.Range(0, 11).Select(i => NearOf(map[i], map.ToArray(), new float2[0])).ToArray();
            uint[] shPlan = Enumerable.Range(0, 11).Select(i => NearOf(map[i], map.ToArray(), tops)).ToArray();
            Func<int, int, uint[], uint> keyOf = (i, flags, shk) => TrailPropRules.PlanKey(map[i], TrailRules.TrailGroomed, flags, 0, 0, 100, 0u, 0u, shk[i]);
            int SimulatedLoad(bool plannedKeys, out int loadPlans)
            {
                var book = new TrailPlanKeys<int>();
                loadPlans = 0;
                for (int i = 0; i < 11; i++)
                    loadPlans += book.Note(i, keyOf(i, baseFlags, shNote)) ? 1 : 0;
                if (plannedKeys)
                    for (int i = 0; i < 11; i++)
                        book.Planned(i, keyOf(i, baseFlags, shPlan));
                int toggled = 0;
                for (int i = 0; i < 11; i++)
                    toggled += book.Note(i, keyOf(i, i == 4 ? baseFlags | TrailRules.FlagPark : baseFlags, shPlan)) ? 1 : 0;
                return toggled;
            }
            int afterLoad = SimulatedLoad(true, out int loadPlanned);
            int noteKeysOnly = SimulatedLoad(false, out _);
            Check(loadPlanned == 11, W, $"a load plans every trail once ({loadPlanned} of 11)");
            Check(afterLoad == 0, W, $"after a load the first park switch re-plans {afterLoad} trail(s), want 0");
            Check(noteKeysOnly == 11, W, $"with the note's keys alone the first switch after a load re-plans {noteKeysOnly} of 11 (the game's 29 ms frame)");
            var afterBook = new TrailPlanKeys<int>();
            for (int i = 0; i < 11; i++)
                afterBook.Planned(i, keyOf(i, baseFlags, shPlan));
            int litMoved = 0;
            for (int i = 0; i < 11; i++)
                litMoved += afterBook.Note(i, keyOf(i, i == 4 ? baseFlags | TrailRules.FlagLights : baseFlags, shPlan)) ? 1 : 0;
            Check(litMoved == 1, W, $"lights on one trail after a load re-plans that trail only ({litMoved})");
            afterBook.Keep(i => i != 7);
            Check(afterBook.Count == 10 && !afterBook.TryGet(7, out _), W, "a gone trail's key is dropped");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            uint sink = 0;
            for (int rep = 0; rep < 100; rep++)
            {
                List<TrailPropRules.PlanNeighbor> table = TableOf(map.ToArray());
                for (int i = 0; i < 11; i++)
                    sink ^= TrailPropRules.PlanKey(map[i], TrailRules.TrailGroomed, baseFlags, 0, 0, 100, 0u, 0u,
                        TrailPropRules.NeighborsKey(TrailPropRules.SlotBox(map[i]), table, null, null, null, TerrainParkRules.LineClearM));
            }
            sw.Stop();
            Console.WriteLine($"INFO  TB-PK18 the keys of 11 trails: {sw.Elapsed.TotalMilliseconds / 100.0:F4} ms per trail version (sink {sink & 1})");
        }

        /// <summary>TB-PK18 reach: a trail's key reads only what its plan can read (TrailPropRules.NeighborsKey). The plan of every trail of a
        /// dense random map with crossings and lift stations is the same with only the trails that Touch its reach and the stations near it
        /// as with all of them (the plan reads nothing else); a bowl's mask hits only inside its Facts bounds. On an 11-trail map an edit of
        /// one trail re-plans it and its neighbor (2), a far trail's edit re-plans 1, a trail that leaves a neighbor re-plans the trails
        /// whose reach it left or entered; a lift station move re-plans the trail it stands by.</summary>
        private static void PkPlanReach()
        {
            const string W = "TB-PK18";
            int lit = TrailRules.FlagSnowmaking | TrailRules.FlagLights;

            // the plan reads nothing outside the reach
            var rnd = new System.Random(211);
            var map = new List<TrailShape>();
            for (int i = 0; i < 40; i++)
            {
                var a = new float2((float)rnd.NextDouble() * 1000f, (float)rnd.NextDouble() * 1000f);
                float ang = (float)(rnd.NextDouble() * Math.PI * 2.0), len = 80f + (float)rnd.NextDouble() * 400f;
                var b = a + len * new float2((float)Math.Cos(ang), (float)Math.Sin(ang));
                var bend = math.lerp(a, b, 0.5f) + new float2((float)rnd.NextDouble() * 60f - 30f, (float)rnd.NextDouble() * 60f - 30f);
                TrailShape s1 = TrailRules.Line(a, bend, 20f + (float)rnd.NextDouble() * 40f), s2 = TrailRules.Line(bend, b, 20f + (float)rnd.NextDouble() * 40f);
                var s = new TrailShape(s1.Count + s2.Count - 1);
                for (int k = 0; k < s1.Count; k++)
                {
                    s.Pos[k] = s1.Pos[k];
                    s.Width[k] = s1.Width[k];
                }
                for (int k = 1; k < s2.Count; k++)
                {
                    s.Pos[s1.Count - 1 + k] = s2.Pos[k];
                    s.Width[s1.Count - 1 + k] = s2.Width[k];
                }
                map.Add(s);
            }
            var stations = new List<float2>();
            for (int i = 0; i < 30; i++)
                stations.Add(new float2((float)rnd.NextDouble() * 1100f, (float)rnd.NextDouble() * 1100f));
            float3[] keepAll = stations.Select(p => new float3(p, TrailPropRules.StationKeepOutM)).ToArray();
            List<TrailPropRules.PlanNeighbor> table = TableOf(map.ToArray());
            var full = new List<PlacedProp>();
            var cut = new List<PlacedProp>();
            var free = new List<PlacedProp>();
            int differ = 0, props = 0, blockedSlots = 0, nearTotal = 0, outsideReach = 0, freeTotal = 0;
            for (int i = 0; i < map.Count; i++)
            {
                float4 reach = TrailPropRules.SlotBox(map[i]);
                var near = new List<TrailShape>();
                for (int j = 0; j < map.Count; j++)
                    if (TrailPropRules.Touches(reach, table[j].Box))
                        near.Add(map[j]);
                nearTotal += near.Count;
                float4 stationNear = TrailPropRules.Grow(reach, TrailPropRules.StationKeepOutM + TrailPropRules.ReachSlackM);
                float3[] keepNear = keepAll.Where(k => TrailPropRules.Overlaps(stationNear, new float4(k.xy, k.xy))).ToArray();
                int hits = 0;
                Func<float2, bool> all = p =>
                {
                    bool hit = map.Any(t => TrailRules.Hits(t, p, 0f, out _));
                    hits += hit ? 1 : 0;
                    return hit;
                };
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, lit, 0, 0, 100, all, keepAll, null, full);
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, lit, 0, 0, 100, p => near.Any(t => TrailRules.Hits(t, p, 0f, out _)),
                    keepNear, null, cut);
                blockedSlots += hits;
                props += full.Count;
                // every slot the walk can use lies in the reach (nothing blocked, so every slot stands)
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, lit, 0, 0, 100, null, null, null, free);
                outsideReach += free.Count(q => !TrailPropRules.Overlaps(reach, new float4(q.X, q.Z, q.X, q.Z)));
                freeTotal += free.Count;
                if (full.Count != cut.Count)
                {
                    differ++;
                    continue;
                }
                for (int k = 0; k < full.Count; k++)
                    if (full[k].Prop != cut[k].Prop || full[k].X != cut[k].X || full[k].Z != cut[k].Z || full[k].FwdX != cut[k].FwdX ||
                        full[k].FwdZ != cut[k].FwdZ)
                    {
                        differ++;
                        break;
                    }
            }
            Check(differ == 0, W, $"{differ} of {map.Count} trail plans differ with only the trails and stations within the reach");
            Check(freeTotal > 0 && outsideReach == 0, W, $"{outsideReach} of {freeTotal} slots lie outside the trail's SlotBox");
            Check(blockedSlots > 0 && props > 0, W, $"the random map blocks slots ({blockedSlots}) and stands props ({props}): the test bites");
            Console.WriteLine($"INFO  TB-PK18 reach: 40 random trails, {props} props, {blockedSlots} slots blocked by a trail; a plan reads " +
                              $"{nearTotal / (float)map.Count:F1} trails on average (the trail itself included)");

            // a bowl blocks only inside its mask's bounds (the placer's bowl box: MaskFacts.Min / Max)
            var mask = new CoverageMask(500);
            CoverageRules.Stroke(mask, new float2(100f, 100f), new float2(260f, 180f), 90f, false);
            MaskFacts facts = CoverageRules.Facts(mask);
            var bowlBox = new float4(facts.Min, facts.Max);
            int inside = 0, outside = 0;
            for (float x = 0f; x <= 400f; x += 1.7f)
                for (float z = 0f; z <= 300f; z += 1.7f)
                {
                    var p = new float2(x, z);
                    if (!CoverageRules.Hits(mask, p))
                        continue;
                    if (TrailPropRules.Overlaps(bowlBox, new float4(p, p)))
                        inside++;
                    else
                        outside++;
                }
            Check(inside > 0 && outside == 0, W, $"a bowl's mask hits outside its bounds at {outside} point(s) ({inside} inside)");

            // edits on an 11-trail map: trail 5 runs beside trail 4 (their walls overlap), the others 20 m and more apart
            float[] xs = { 0f, 60f, 120f, 180f, 240f, 275f, 360f, 420f, 480f, 540f, 600f };
            TrailShape TrailAt(float x, float len) => TrailRules.Line(new float2(x, 0f), new float2(x + 10f, len), 40f);
            var before = xs.Select(x => TrailAt(x, 500f)).ToArray();
            float2[] tops = xs.Select(x => new float2(x, -10f)).ToArray();
            uint[] Keys(TrailShape[] m, float2[] st) =>
                Enumerable.Range(0, m.Length).Select(i => TrailPropRules.PlanKey(m[i], TrailRules.TrailGroomed, lit, 0, 0, 100, 0u, 0u, NearOf(m[i], m, st)))
                          .ToArray();
            List<int> Replans(TrailShape[] after, float2[] st)
            {
                var book = new TrailPlanKeys<int>();
                uint[] k0 = Keys(before, tops), k1 = Keys(after, st);
                for (int i = 0; i < k0.Length; i++)
                    book.Planned(i, k0[i]);
                var moved = new List<int>();
                for (int i = 0; i < k1.Length; i++)
                    if (book.Note(i, k1[i]))
                        moved.Add(i);
                return moved;
            }
            TrailShape[] Edit(int i, TrailShape s)
            {
                var m = (TrailShape[])before.Clone();
                m[i] = s;
                return m;
            }
            List<int> edit4 = Replans(Edit(4, TrailAt(240f, 510f)), tops);
            Check(edit4.SequenceEqual(new[] { 4, 5 }), W, $"an edit of trail 4 re-plans [{string.Join(", ", edit4)}], want its neighbor and itself [4, 5] (11 with one shared key)");
            List<int> edit9 = Replans(Edit(9, TrailAt(540f, 520f)), tops);
            Check(edit9.SequenceEqual(new[] { 9 }), W, $"an edit of the far trail 9 re-plans [{string.Join(", ", edit9)}], want [9]");
            List<int> away = Replans(Edit(5, TrailAt(320f, 500f)), tops);
            Check(away.SequenceEqual(new[] { 4, 5, 6 }), W, $"trail 5 moved from beside 4 to beside 6 re-plans [{string.Join(", ", away)}], want [4, 5, 6]");
            float2[] tops2 = (float2[])tops.Clone();
            tops2[7] += new float2(0f, 3f);
            List<int> station = Replans(before, tops2);
            Check(station.SequenceEqual(new[] { 7 }), W, $"a station move at trail 7 re-plans [{string.Join(", ", station)}], want [7]");
            Check(Replans(before, tops).Count == 0, W, "no change re-plans nothing");
        }

        // a trail's neighbor key as the placer builds it (SkiRunPropSystem.FillNeighbors + TrailKeyOf) for corridor trails without pipe masts
        private static uint NearOf(TrailShape self, TrailShape[] trails, float2[] stationTops) =>
            TrailPropRules.NeighborsKey(TrailPropRules.SlotBox(self), TableOf(trails), stationTops, null, null, TerrainParkRules.LineClearM);

        private static List<TrailPropRules.PlanNeighbor> TableOf(TrailShape[] trails) =>
            trails.Select(t => new TrailPropRules.PlanNeighbor { Box = TrailPropRules.SurfaceBox(t), Hash = TrailPropRules.ShapeHash(t, TrailRules.TrailGroomed) })
                  .ToList();

        // a straight trail from (0, 0) down +y: the top is the first point
        private static TrailShape PkLine(float lengthM, float widthM) => TrailRules.Line(new float2(0f, 0f), new float2(0f, lengthM), widthM);

        // a plane falling along +y at pct percent
        private static Func<float2, float> PkPlane(float pct) => p => -p.y * pct / 100f;

        private static ParkItem PkItem(int pick, float atM, float lateralM = 0f)
        {
            ParkSpec s = TerrainParkRules.Palette[pick];
            return new ParkItem { Kind = s.Kind, Size = s.Size, AtM = atM, LateralM = lateralM, Paid = s.Price, Index = -1 };
        }

        private static ParkRefusal PkCheck(TrailShape s, int pick, float atM, Func<float2, float> h, IList<ParkItem> others = null,
            byte kind = TrailRules.TrailGroomed, int flags = TrailRules.FlagPark, IList<float2> stations = null, IList<float4> lines = null) =>
            TerrainParkRules.Check(s, TrailRules.Arc(s.Pos), kind, flags, h, others, -1, PkItem(pick, atM), stations, lines);

        private static void PkPlacement()
        {
            TrailShape s = PkLine(400f, 30f);
            // the grade window by size
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.None, "TB-PK1a", "a small kicker fits at 10 %");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(5f)) == ParkRefusal.Flat, "TB-PK1a", "a small kicker at 5 % is too flat (8 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(50f)) == ParkRefusal.Steep, "TB-PK1a", "a small kicker at 50 % is too steep (45 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerM, 100f, PkPlane(12f)) == ParkRefusal.Flat, "TB-PK1b", "a medium kicker at 12 % is too flat (14 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerM, 100f, PkPlane(16f)) == ParkRefusal.None, "TB-PK1b", "a medium kicker fits at 16 %");
            Check(PkCheck(s, TerrainParkRules.PickKickerL, 100f, PkPlane(18f)) == ParkRefusal.Flat, "TB-PK1b", "a large kicker at 18 % is too flat (20 %)");
            Check(PkCheck(s, TerrainParkRules.PickKickerL, 100f, PkPlane(22f)) == ParkRefusal.None, "TB-PK1b", "a large kicker fits at 22 %");
            Check(PkCheck(s, TerrainParkRules.PickRail, 100f, null) == ParkRefusal.None, "TB-PK1b", "no terrain: the grade checks are skipped");
            // groomed only, on the trail
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), kind: TrailRules.TrailNatural) == ParkRefusal.NotGroomed, "TB-PK1c",
                "a natural trail is no terrain park");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 390f, PkPlane(10f)) == ParkRefusal.OffTrail, "TB-PK1c", "a footprint past the trail's end");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, -1f, PkPlane(10f)) == ParkRefusal.OffTrail, "TB-PK1c", "a takeoff above the trail's top");
            // the width rule: W + 2 x 1.5 m
            ParkSpec ks = TerrainParkRules.Palette[TerrainParkRules.PickKickerS];
            Check(Near(ks.MinTrailWidthM, ks.WidthM + 3f, 1e-4f), "TB-PK1d", $"min trail width {ks.MinTrailWidthM} != W + 3");
            Check(PkCheck(PkLine(400f, ks.MinTrailWidthM - 0.3f), TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.Narrow, "TB-PK1d",
                "a trail narrower than W + 2 x 1.5 m refuses the kicker");
            Check(PkCheck(PkLine(400f, ks.MinTrailWidthM + 0.3f), TerrainParkRules.PickKickerS, 100f, PkPlane(10f)) == ParkRefusal.None, "TB-PK1d",
                "a trail just wider than W + 2 x 1.5 m takes the kicker");
            // the gap: GapM of snow between a landing and the next takeoff
            var one = new List<ParkItem> { PkItem(TerrainParkRules.PickKickerS, 100f) };
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f + ks.LengthM + 5f, PkPlane(10f), one) == ParkRefusal.Gap, "TB-PK1e", "5 m after a landing is too close");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f + ks.LengthM + TerrainParkRules.GapM, PkPlane(10f), one) == ParkRefusal.None, "TB-PK1e",
                "GapM after a landing fits");
            TrailShape wide = PkLine(400f, 40f);
            var rail = new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 100f, 9f) };
            Check(TerrainParkRules.Check(wide, TrailRules.Arc(wide.Pos), TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(10f), rail, -1,
                    PkItem(TerrainParkRules.PickBox, 100f, -9f), null, null) == ParkRefusal.None, "TB-PK1e", "a side-by-side line clear of the other fits");
            // the cap
            var many = Enumerable.Range(0, TerrainParkRules.MaxPerTrail).Select(i => PkItem(TerrainParkRules.PickRail, 5000f + i)).ToList();
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), many) == ParkRefusal.Cap, "TB-PK1f", $"{TerrainParkRules.MaxPerTrail} features is the cap");
            // lift stations and lift lines
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), stations: new List<float2> { new float2(15f, 110f) }) == ParkRefusal.Station,
                "TB-PK1g", "a lift station 11 m from the footprint");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), stations: new List<float2> { new float2(40f, 110f) }) == ParkRefusal.None,
                "TB-PK1g", "a lift station 36 m away is clear");
            Check(PkCheck(s, TerrainParkRules.PickKickerS, 100f, PkPlane(10f), lines: new List<float4> { new float4(-100f, 108f, 100f, 108f) }) == ParkRefusal.LiftLine,
                "TB-PK1g", "a lift line across the footprint");
        }

        private static void PkPipe()
        {
            TrailShape s = PkLine(500f, 40f);
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(30f), flags: guns) == ParkRefusal.None, "TB-PK2a", "a halfpipe fits at 30 % with snow guns");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(30f)) == ParkRefusal.PipeGuns, "TB-PK2a", "a halfpipe needs snow guns on the trail");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(15f), flags: guns) == ParkRefusal.Flat, "TB-PK2b", "a halfpipe at 15 % is too flat (18 %)");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(20f), flags: guns) == ParkRefusal.None, "TB-PK2b", "a halfpipe at 20 % fits (r226: was refused at 25 %)");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(44f), flags: guns) == ParkRefusal.None, "TB-PK2b", "a halfpipe at 44 % fits (r226: was refused at 40 %)");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, PkPlane(47f), flags: guns) == ParkRefusal.Steep, "TB-PK2b", "a halfpipe at 47 % is too steep (45 %)");
            Check(PkCheck(PkLine(500f, 36f), TerrainParkRules.PickPipe, 100f, PkPlane(30f), flags: guns) == ParkRefusal.Narrow, "TB-PK2c",
                "a 36 m trail is too narrow for the 35.3 m halfpipe plus walls");
            // a bend: two legs 50 degrees apart, the pipe across the corner (29 degrees off its chord; a 30 degree corner reads 17 and fits the 25 degree limit), a trail wide enough that the walls do not refuse first
            float2 corner = new float2(0f, 200f);
            float2 end = corner + 200f * new float2(math.sin(math.radians(50f)), math.cos(math.radians(50f)));
            TrailShape bent = Join(TrailRules.Line(new float2(0f, 0f), corner, 160f), TrailRules.Line(corner, end, 160f));
            Check(PkCheck(bent, TerrainParkRules.PickPipe, 150f, PkPlane(30f), flags: guns) == ParkRefusal.PipeBend, "TB-PK2d", "a halfpipe across a 50 degree bend");
            // uneven ground: a ridge along the middle (the center third of the 9 x 3 samples): a 2 m ridge leaves 1.33 m off the fitted plane
            // (fits within PipeEvenM 3 m), a 5 m ridge 3.33 m (refused)
            Func<float2, float> Ridge(float h) => p => -p.y * 0.3f + (math.abs(p.x) < 6f ? h : 0f);
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, Ridge(2f), flags: guns) == ParkRefusal.None, "TB-PK2e", "a 2 m ridge under the halfpipe fits (PipeEvenM 3 m)");
            Check(PkCheck(s, TerrainParkRules.PickPipe, 100f, Ridge(5f), flags: guns) == ParkRefusal.PipeUneven, "TB-PK2e", "a 5 m ridge under the halfpipe");
        }

        /// <summary>TB-PK19 the measure: Check reports the grade, the bend and the unevenness it measured (the readout's {PCT} / {DEG} / {D});
        /// the refusal log key rounds the place to RefusalLogStepM (a wobble shares a key, a step does not; the rule, the pick and the trail
        /// part it); the readout strings carry the measure and the limit, the tool logs hover and click refusals (source scan).</summary>
        private static void PkMeasure()
        {
            const string W = "TB-PK19";
            TrailShape s = PkLine(500f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            int guns = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            ParkRefusal Measure(TrailShape t, int pick, float at, Func<float2, float> h, out ParkMeasure m) =>
                TerrainParkRules.Check(t, TrailRules.Arc(t.Pos), TrailRules.TrailGroomed, guns, h, null, -1, PkItem(pick, at), null, null, false, out m);

            ParkRefusal r = Measure(s, TerrainParkRules.PickPipe, 100f, PkPlane(15f), out ParkMeasure flat);
            Check(r == ParkRefusal.Flat && flat.HasGrade && Near(flat.GradePct, 15f, 0.05f) && !flat.HasUneven, W, $"a 15 % slope: {r}, {flat.Describe()}");
            r = Measure(s, TerrainParkRules.PickKickerL, 100f, PkPlane(50f), out ParkMeasure steep);
            Check(r == ParkRefusal.Steep && Near(steep.GradePct, 50f, 0.05f), W, $"a large kicker at 50 %: {r}, {steep.Describe()}");
            r = Measure(s, TerrainParkRules.PickPipe, 100f, p => -p.y * 0.3f + (math.abs(p.x) < 6f ? 5f : 0f), out ParkMeasure ridge);
            Check(r == ParkRefusal.PipeUneven && ridge.HasUneven && Near(ridge.UnevenM, 10f / 3f, 0.02f) && ridge.HasBend && ridge.BendDeg < 0.01f, W,
                $"a 5 m ridge: {r}, {ridge.Describe()} (want 3.33 m off the plane)");
            float2 corner = new float2(0f, 200f);
            float2 end = corner + 200f * new float2(math.sin(math.radians(50f)), math.cos(math.radians(50f)));
            TrailShape bent = Join(TrailRules.Line(new float2(0f, 0f), corner, 160f), TrailRules.Line(corner, end, 160f));
            r = Measure(bent, TerrainParkRules.PickPipe, 150f, PkPlane(30f), out ParkMeasure bend);
            Check(r == ParkRefusal.PipeBend && bend.HasBend && bend.BendDeg > TerrainParkRules.PipeBendDeg && !bend.HasUneven, W, $"a 50 degree corner: {r}, {bend.Describe()}");
            r = Measure(s, TerrainParkRules.PickPipe, 100f, PkPlane(30f), out ParkMeasure ok);
            Check(r == ParkRefusal.None && ok.HasGrade && ok.HasBend && ok.HasUneven && ok.UnevenM < 0.01f, W, $"a plane at 30 %: {r}, {ok.Describe()}");
            Check(TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, guns, PkPlane(15f), null, -1, PkItem(TerrainParkRules.PickPipe, 100f), null, null) == ParkRefusal.Flat,
                W, "the old overload gives the same verdict");

            // the log key: one per (trail, pick, rule); the place is not in it (a sweep is one refusal)
            long K(int trail, int pick, ParkRefusal why) => TerrainParkRules.RefusalLogKey(trail, pick, why);
            long k0 = K(7, TerrainParkRules.PickPipe, ParkRefusal.PipeUneven);
            Check(k0 == K(7, TerrainParkRules.PickPipe, ParkRefusal.PipeUneven), W, "the same trail, pick and rule share the key");
            Check(k0 != K(7, TerrainParkRules.PickPipe, ParkRefusal.Flat) && k0 != K(7, TerrainParkRules.PickKickerS, ParkRefusal.PipeUneven) &&
                  k0 != K(8, TerrainParkRules.PickPipe, ParkRefusal.PipeUneven), W, "another rule, pick or trail has its own key");
            // a sweep: 30 refusals a second for 10 s of the same rule log once; a rule change logs (at most once a second); a quiet gap logs again
            long last = -1;
            double seen = 0, logged = 0;
            int lines = 0;
            for (int i = 0; i < 300; i++)
            {
                double now = 100.0 + i / 30.0;
                if (TerrainParkRules.RefusalLogDue(k0, last, now, seen, logged))
                {
                    lines++;
                    last = k0;
                    logged = now;
                }
                seen = now;
            }
            Check(lines == 1, W, $"a 10 s sweep of one rule logs {lines} line(s), want 1");
            long kFlat = K(7, TerrainParkRules.PickPipe, ParkRefusal.Flat);
            Check(TerrainParkRules.RefusalLogDue(kFlat, k0, 112.0, seen, logged), W, "another rule logs");
            Check(!TerrainParkRules.RefusalLogDue(kFlat, k0, logged + 0.2, seen, logged), W, "a rule flicker at a border logs at most once a second");
            Check(!TerrainParkRules.RefusalLogDue(k0, k0, seen + 1.0, seen, logged), W, "the same rule seen a second ago stays silent");
            Check(TerrainParkRules.RefusalLogDue(k0, k0, seen + TerrainParkRules.RefusalQuietS + 0.1, seen, logged), W, "after a quiet gap it logs again");
            string lim = TerrainParkRules.LimitsOf(TerrainParkRules.Palette[TerrainParkRules.PickPipe]);
            Check(lim.Contains("18-45 %") && lim.Contains("uneven 3.0 m") && lim.Contains("bend 25 deg"), W, $"the pipe's limits line: {lim}");

            // the readouts carry the measure and the limit; the tool logs hover and click refusals (source scan)
            string locale = FindUp(Path.Combine("mod", "SkiResortMod", "LocaleEN.cs"));
            string tip = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "TrailTooltipSystem.Park.cs"));
            string tool = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "TrailStrokeToolSystem.Park.cs"));
            if (locale == null || tip == null || tool == null)
            {
                Check(false, W, "LocaleEN.cs / TrailTooltipSystem.Park.cs / TrailStrokeToolSystem.Park.cs not found");
                return;
            }
            string[] loc = File.ReadAllLines(locale);
            string Text(string key) => loc.FirstOrDefault(l => l.Contains("\"SkiResort.Trail.NOTICE_REFUSE_PARK_" + key + "\""));
            Check(Text("FLAT")?.Contains("{PCT}") == true && Text("FLAT").Contains("{MIN}") && Text("STEEP")?.Contains("{PCT}") == true && Text("STEEP").Contains("{MAX}") &&
                  Text("PIPE_UNEVEN")?.Contains("{D}") == true && Text("PIPE_UNEVEN").Contains("{MAXD}") &&
                  Text("PIPE_BEND")?.Contains("{DEG}") == true && Text("PIPE_BEND").Contains("{MAXDEG}"), W, "a refusal text without its measure or limit");
            string tipSrc = File.ReadAllText(tip);
            Check(new[] { "(\"PCT\"", "(\"DEG\"", "(\"MAXDEG\"", "(\"D\"", "(\"MAXD\"" }.All(tipSrc.Contains) && tipSrc.Contains("live.Measure") &&
                  tipSrc.Contains("ParkClickMeasure"), W, "ParkText does not pass the measure");
            string toolSrc = File.ReadAllText(tool);
            Check(toolSrc.Contains("ParkLogHover(") && toolSrc.Contains("ParkLogClick(") && toolSrc.Contains("out live.Measure"), W,
                "UpdatePark does not log its refusals with the measure");
        }

        private static TrailShape Join(TrailShape a, TrailShape b)
        {
            var j = new TrailShape(a.Count + b.Count - 1);
            for (int i = 0; i < a.Count; i++)
            {
                j.Pos[i] = a.Pos[i];
                j.Width[i] = a.Width[i];
            }
            for (int i = 1; i < b.Count; i++)
            {
                j.Pos[a.Count - 1 + i] = b.Pos[i];
                j.Width[a.Count - 1 + i] = b.Width[i];
            }
            return j;
        }

        private static void PkAuto()
        {
            TrailShape s = PkLine(600f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var first = new List<ParkItem>();
            var second = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), null, null, null, first);
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), null, null, null, second);
            Check(first.Count >= 5, "TB-PK3a", $"Auto line placed {first.Count} features on a 600 m blue trail, want 5 or more");
            Check(first.Count == second.Count && first.Zip(second, (x, y) => x.Kind == y.Kind && x.Size == y.Size && x.AtM == y.AtM).All(b => b),
                "TB-PK3a", "two runs of Auto line differ");
            int[] picks = TerrainParkRules.AutoPicks(SlopeBand.Blue);
            Check(first.All(it => picks.Contains(TerrainParkRules.PickOf(it.Kind, it.Size))) && first.All(it => it.Kind != TerrainParkRules.KindPipe), "TB-PK3b",
                "a pick outside the band's list, or a halfpipe");
            bool allFit = true;
            for (int i = 0; i < first.Count; i++)
                allFit &= TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(18f), first, i, first[i], null, null) == ParkRefusal.None;
            Check(allFit, "TB-PK3c", "an Auto line feature fails Check against the others");
            Check(first.Count > 0 && Near(first[0].AtM, TerrainParkRules.AutoFirstM, 0.01f), "TB-PK3c", "the first feature starts AutoFirstM down");
            // kept features stay; the new ones go around them
            var kept = new List<ParkItem> { PkItem(TerrainParkRules.PickBox, 200f) };
            var around = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Blue, PkPlane(18f), kept, null, null, around);
            var all = kept.Concat(around).ToList();
            bool clear = true;
            for (int i = 0; i < all.Count; i++)
                clear &= TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, PkPlane(18f), all, i, all[i], null, null) == ParkRefusal.None;
            Check(clear && around.All(it => it.Index == -1), "TB-PK3d", "Auto line overlapped a kept feature");
            var flat = new List<ParkItem>();
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailGroomed, TrailRules.FlagPark, SlopeBand.Green, PkPlane(3f), null, null, null, flat);
            Check(flat.Count == 0, "TB-PK3e", $"Auto line on a 3 % slope placed {flat.Count}, want none (nothing fits)");
            TerrainParkRules.AutoLine(s, arc, TrailRules.TrailNatural, 0, SlopeBand.Blue, PkPlane(18f), null, null, null, flat);
            Check(flat.Count == 0, "TB-PK3e", "Auto line on a natural trail");
        }

        private static void PkDistribute()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 50f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 150f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickBox, 300f)),
            };
            SkiTrailFeature byHand = TerrainParkRules.ToSaved(s, arc, new ParkItem { Kind = TerrainParkRules.KindBoxWide, AtM = 240f, LateralM = 6f, Flags = TerrainParkRules.FeatureFlagLateral, Paid = 2000 });
            saved.Add(byHand);
            var kept = new[] { new List<SkiTrailFeature>(), new List<SkiTrailFeature>() };
            var dropped = new List<SkiTrailFeature>();
            TerrainParkRules.Distribute(saved, new[] { s }, new[] { kept[0] }, dropped);
            Check(dropped.Count == 0 && kept[0].Count == 4 && kept[0].Zip(saved, (a, b) => a.m_X == b.m_X && a.m_Z == b.m_Z && a.m_Paid == b.m_Paid).All(x => x),
                "TB-PK4a", "an unchanged shape moved or dropped a feature");
            // a split at 200 m: the kicker and the rail go to the top piece, the box and the hand-placed box to the bottom
            TrailShape top = TrailRules.Line(new float2(0f, 0f), new float2(0f, 200f), 30f), bottom = TrailRules.Line(new float2(0f, 200f), new float2(0f, 400f), 30f);
            TerrainParkRules.Distribute(saved, new[] { top, bottom }, kept, dropped);
            Check(kept[0].Count == 2 && kept[1].Count == 2 && dropped.Count == 0, "TB-PK4b",
                $"split: top {kept[0].Count}, bottom {kept[1].Count}, dropped {dropped.Count}; want 2, 2, 0");
            Check(kept[1].Any(f => f.m_X == byHand.m_X && f.m_Z == byHand.m_Z), "TB-PK4b", "the hand-placed feature lost its plan place");
            // a cut at 160 m: the rail's footprint (150 + 10 m) no longer ends on the top piece
            TrailShape shortTop = TrailRules.Line(new float2(0f, 0f), new float2(0f, 155f), 30f);
            TerrainParkRules.Distribute(saved, new[] { shortTop, null }, kept, dropped);
            Check(dropped.Count == 3 && kept[0].Count == 1, "TB-PK4c", $"cut at 155 m: kept {kept[0].Count}, dropped {dropped.Count}; want 1 and 3");
            // a moved trail: 100 m to the side, every feature dropped (refunded by the caller)
            TerrainParkRules.Distribute(saved, new[] { TrailRules.Line(new float2(100f, 0f), new float2(100f, 400f), 30f) }, new[] { kept[0] }, dropped);
            Check(dropped.Count == 4 && kept[0].Count == 0, "TB-PK4d", $"a trail 100 m away kept {kept[0].Count}");
            // a slight reshape (5 m sideways): on-lane features snap to the new spine and keep kind, paid and flags
            TerrainParkRules.Distribute(saved, new[] { TrailRules.Line(new float2(5f, 0f), new float2(5f, 400f), 30f) }, new[] { kept[0] }, dropped);
            Check(kept[0].Count == 4 && kept[0].Where(f => (f.m_Flags & TerrainParkRules.FeatureFlagLateral) == 0).All(f => f.m_X == 500), "TB-PK4e",
                "a 5 m shift: an on-lane feature did not move onto the new center line");
        }

        private static void PkMoney()
        {
            var fs = new List<SkiTrailFeature> { SkiTrailFeature.New(0, 0, 1, 0, 0, 1500), SkiTrailFeature.New(0, 0, 2, 0, 0, 2500), SkiTrailFeature.New(0, 0, 4, 0, 0, -7) };
            Check(TerrainParkRules.PaidOf(fs) == 4000 && TerrainParkRules.PaidOf(null) == 0, "TB-PK5a", $"PaidOf {TerrainParkRules.PaidOf(fs)}, want 4000");
            Check(TerrainParkRules.GeometryPaid(10000, 4000) == 6000 && TerrainParkRules.GeometryPaid(3000, 4000) == 0 && TerrainParkRules.GeometryPaid(5000, -10) == 5000,
                "TB-PK5b", "GeometryPaid");
            Check(TrailRules.Refund(fs[1].m_Paid) == 2500, "TB-PK5c", "a removed feature refunds what it paid");
            Check(TerrainParkRules.Palette.All(p => p.Price > 0 && p.Upkeep > 0), "TB-PK5d", "every feature has a price and an upkeep");
        }

        private static void PkStands()
        {
            int park = TrailRules.FlagPark, open = TrailRules.FlagPark | TrailRules.FlagOpen;
            Check(TerrainParkRules.Stands(open, TerrainParkRules.KindKicker, 0, true), "TB-PK6a", "a kicker with snow on an open park trail stands");
            Check(TerrainParkRules.Stands(park, TerrainParkRules.KindKicker, 0, true), "TB-PK6a", "the night close (no FlagOpen) keeps a kicker that has snow");
            Check(!TerrainParkRules.Stands(open, TerrainParkRules.KindKicker, 0, false), "TB-PK6a", "no snow under it: it waits, open or not");
            Check(!TerrainParkRules.Stands(TrailRules.FlagOpen, TerrainParkRules.KindKicker, 0, true), "TB-PK6a", "no park flag, no feature");
            Check(TerrainParkRules.Stands(park | TrailRules.FlagClosed, TerrainParkRules.KindRailFlat, 0, true), "TB-PK6b", "the player's Close keeps the features");
            Check(!TerrainParkRules.Stands(open, TerrainParkRules.KindPipe, 0, true), "TB-PK6c", "a halfpipe without snow guns");
            Check(TerrainParkRules.Stands(park | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, true), "TB-PK6c", "a halfpipe with guns and snow stands, closed for the night");
            Check(!TerrainParkRules.Stands(open | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, false), "TB-PK6c", "a halfpipe whose trail has no snow");
            Check(!TerrainParkRules.Stands(open, 200, 0, true) && !TerrainParkRules.Stands(open, TerrainParkRules.KindKicker, 7, true), "TB-PK6d", "an unknown kind or size");
            // the reasons a feature waits
            Check(TerrainParkRules.WaitOf(park, TerrainParkRules.KindPipe, 0, true) == ParkWait.NoGuns, "TB-PK6e", "a pipe without guns waits for them, even in snow");
            Check(TerrainParkRules.WaitOf(park, TerrainParkRules.KindPipe, 0, false) == ParkWait.NoGuns, "TB-PK6e", "a pipe without guns and snow: the guns come first");
            Check(TerrainParkRules.WaitOf(park | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, false) == ParkWait.NoSnow, "TB-PK6e", "a gunned pipe on thin snow waits for snow");
            Check(TerrainParkRules.WaitOf(park, TerrainParkRules.KindKicker, 0, false) == ParkWait.NoSnow, "TB-PK6e", "a kicker on thin snow waits for snow");
            Check(TerrainParkRules.WaitOf(park, TerrainParkRules.KindKicker, 0, true) == ParkWait.None &&
                  TerrainParkRules.WaitOf(park | TrailRules.FlagSnowmaking, TerrainParkRules.KindPipe, 0, true) == ParkWait.None, "TB-PK6e", "a standing feature waits for nothing");
            Check(TerrainParkRules.WaitOf(open, 200, 0, false) == ParkWait.None && TerrainParkRules.WaitOf(TrailRules.FlagOpen, TerrainParkRules.KindKicker, 0, false) == ParkWait.None,
                "TB-PK6e", "an unknown kind or a trail without the park flag waits for nothing");
            bool consistent = true;
            foreach (int f in new[] { park, open, park | TrailRules.FlagSnowmaking, open | TrailRules.FlagSnowmaking })
                foreach (byte kind in new[] { TerrainParkRules.KindKicker, TerrainParkRules.KindPipe })
                    foreach (bool snow in new[] { false, true })
                        consistent &= TerrainParkRules.Stands(f, kind, 0, snow) == (TerrainParkRules.WaitOf(f, kind, 0, snow) == ParkWait.None);
            Check(consistent, "TB-PK6e", "a known feature stands exactly when it waits for nothing");
            // the snow: it comes at the trail's open bar and goes under its keep bar (a pack at the bar does not flicker)
            Check(!TerrainParkRules.SnowHolds(0.9f, 0.91f, 0.30f, false) && TerrainParkRules.SnowHolds(0.91f, 0.91f, 0.30f, false), "TB-PK6f", "it comes at the open bar");
            Check(TerrainParkRules.SnowHolds(0.50f, 0.91f, 0.30f, true) && !TerrainParkRules.SnowHolds(0.29f, 0.91f, 0.30f, true), "TB-PK6f", "it stays to the keep bar");
            Check(!TerrainParkRules.SnowHolds(0.50f, 0.91f, 0.30f, false), "TB-PK6f", "between the bars a feature that was not standing stays down");
            string tree = FindUp("mod/SkiResortMod/Systems/TerrainParkRules.cs");
            Check(tree != null && !File.ReadAllText(tree).Contains("PipeSnowM"), "TB-PK6g", "PipeSnowM is retired (no depth wait of the pipe's own)");
        }

        private static void PkSize()
        {
            Check(TerrainParkRules.SizeOf(new List<ParkItem>()) == 0, "TB-PK7a", "no features, size 0");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 0f), PkItem(TerrainParkRules.PickBox, 50f) }) == 1, "TB-PK7a", "rails and boxes: S");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 0f), PkItem(TerrainParkRules.PickKickerM, 50f) }) == 2, "TB-PK7a", "a medium kicker: M");
            Check(TerrainParkRules.SizeOf(new List<ParkItem> { PkItem(TerrainParkRules.PickPipe, 0f) }) == 3, "TB-PK7a", "a halfpipe: L");
            var items = new List<ParkItem> { PkItem(TerrainParkRules.PickKickerS, 60f), PkItem(TerrainParkRules.PickRail, 120f), new ParkItem { Kind = 200, AtM = 5f } };
            Check(TerrainParkRules.UpkeepOf(items) == TerrainParkRules.Palette[TerrainParkRules.PickKickerS].Upkeep + TerrainParkRules.Palette[TerrainParkRules.PickRail].Upkeep, "TB-PK7b",
                "upkeep sums the known features");
            Check(Near(TerrainParkRules.GateAtM(items), 60f - TerrainParkRules.GateAboveM, 1e-4f), "TB-PK7c", "the gate stands GateAboveM above the first known feature");
            Check(TerrainParkRules.GateAtM(new List<ParkItem> { PkItem(TerrainParkRules.PickRail, 4f) }) == 0f && TerrainParkRules.GateAtM(null) < 0f, "TB-PK7c",
                "the gate never above the top; none without features");
        }

        private static void PkTables()
        {
            ParkSpec[] p = TerrainParkRules.Palette;
            Check(p.Select(x => x.Key).Distinct().Count() == p.Length && p.Select(x => x.Prefab).Distinct().Count() == p.Length, "TB-PK8a", "duplicate key or prefab");
            bool round = true;
            for (int i = 0; i < p.Length; i++)
                round &= TerrainParkRules.PickOf(p[i].Kind, p[i].Size) == i;
            Check(round && TerrainParkRules.PickOf(0, 0) == -1, "TB-PK8a", "PickOf does not round-trip the palette");
            bool keys = true;
            foreach (ParkRefusal r in Enum.GetValues(typeof(ParkRefusal)))
                keys &= r == ParkRefusal.None ? TerrainParkRules.RefusalKey(r) == null : !string.IsNullOrEmpty(TerrainParkRules.RefusalKey(r));
            Check(keys, "TB-PK8b", "a refusal without a key");
            Check(TerrainParkRules.GatePrefab(1) == TrailSignRules.ParkGateOf(1) && TerrainParkRules.GatePrefab(2) == TrailSignRules.ParkGateOf(2) &&
                  TerrainParkRules.GatePrefab(3) == TrailSignRules.ParkGateOf(3) && TerrainParkRules.GatePrefab(0) == null, "TB-PK8c", "the gate prefabs differ from TrailSignRules'");
            Check(p[TerrainParkRules.PickKickerS].GradeMinPct == 8f && p[TerrainParkRules.PickKickerM].GradeMinPct == 14f && p[TerrainParkRules.PickKickerL].GradeMinPct == 20f &&
                  p.Where(x => x.Kind != TerrainParkRules.KindPipe).All(x => x.GradeMaxPct == 45f) &&
                  p[TerrainParkRules.PickPipe].GradeMinPct == 18f && p[TerrainParkRules.PickPipe].GradeMaxPct == 45f, "TB-PK8d", "the grade windows (S 8, M 14, L 20, max 45; pipe 18-45)");
            string bindings = FindUp(Path.Combine("mod", "SkiResortUI", "src", "bindings.ts"));
            if (bindings == null)
            {
                Check(false, "TB-PK8e", "mod/SkiResortUI/src/bindings.ts not found above the test folder");
                return;
            }
            string line = File.ReadAllLines(bindings).FirstOrDefault(l => l.StartsWith("export const PARK_PICKS"));
            string want = "[" + string.Join(", ", p.Select(x => "\"" + x.Key + "\"")) + "]";
            Check(line != null && line.Contains(want), "TB-PK8e", $"bindings.ts PARK_PICKS is not {want}: {line}");
        }

private static void PkLive()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 50f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 150f)),
            };
            List<ParkItem> items = TerrainParkRules.Items(s, saved);
            var snow = new List<bool> { true, true };
            var thin = new List<bool> { false, false };
            int cached = TrailRules.FlagPark | TrailRules.FlagOpen;   // what the trail cache holds from the last edit
            int night = TrailRules.FlagPark;                          // the live flags after the night close (no FlagOpen)
            var stood = new List<ParkItem>();
            ulong k0 = TerrainParkRules.StandKey(cached, s, saved, items, snow, false, 9);
            TerrainParkRules.StandPlan(cached, items, snow, stood, out int w0, out _);
            Check(stood.Count == 2 && w0 == 0 && TerrainParkRules.UpkeepOf(stood) > 0 && TerrainParkRules.SizeOf(stood) == 1, "TB-PK9a",
                "open with snow: both features stand, with upkeep and size S");
            ulong k1 = TerrainParkRules.StandKey(night, s, saved, items, snow, false, 9);
            TerrainParkRules.StandPlan(night, items, snow, stood, out int w1, out _);
            Check(k1 == k0 && stood.Count == 2 && w1 == 0, "TB-PK9b",
                "the night close (FlagOpen off, snow still there): the same key and both keep standing, nothing re-stands");
            ulong k2 = TerrainParkRules.StandKey(night, s, saved, items, thin, false, 9);
            TerrainParkRules.StandPlan(night, items, thin, stood, out int w2, out _);
            Check(k2 != k0 && stood.Count == 0 && w2 == 2 && TerrainParkRules.UpkeepOf(stood) == 0 && TerrainParkRules.SizeOf(stood) == 0, "TB-PK9c",
                "the snow gone: a new key, nothing stands, no upkeep, size 0");
            ulong k3 = TerrainParkRules.StandKey(cached, s, saved, items, snow, false, 9);
            TerrainParkRules.StandPlan(cached, items, snow, stood, out _, out _);
            Check(k3 == k0 && stood.Count == 2, "TB-PK9d", "the snow back: the first key, both stand");
            var mixed = new List<bool> { true, false };
            Check(TerrainParkRules.StandKey(night, s, saved, items, mixed, false, 9) != k0 && TerrainParkRules.StandKey(night, s, saved, items, mixed, false, 9) != k2,
                "TB-PK9d", "the snow under one feature changes the key");
            string sys = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "ParkFeatureSystem.cs"));
            if (sys == null)
            {
                Check(false, "TB-PK9e", "ParkFeatureSystem.cs not found above the test folder");
                return;
            }
            string src = File.ReadAllText(sys);
            int cacheReads = System.Text.RegularExpressions.Regex.Matches(src, @"\.Trail\.m_Flags").Count;
            Check(cacheReads == 1 && src.Contains("int flags = FlagsOf(e);") && src.Contains("TerrainParkRules.StandKey(flags,") &&
                  src.Contains("TerrainParkRules.StandPlan(flags,"), "TB-PK9e",
                $"ParkFeatureSystem must read trail flags live through FlagsOf only ({cacheReads} cache read(s) of .Trail.m_Flags, want 1: FlagsOf's fallback)");
        }

        /// <summary>TB-PK20 source scan: the pass measures the snow per item (SnowOf, hysteresis through SnowHeld) and keeps each item's wait;
        /// the hub row and the hover carry the reason; the texts exist in LocaleEN and the hub mirror; the old pipe-depth wait is gone.</summary>
        private static void PkWaitText()
        {
            const string W = "TB-PK20";
            string Src(string rel) { string f = FindUp(rel); return f == null ? "" : File.ReadAllText(f); }
            string sys = Src("mod/SkiResortMod/Systems/ParkFeatureSystem.cs"), tip = Src("mod/SkiResortMod/Systems/TrailTooltipSystem.Park.cs"),
                loc = Src("mod/SkiResortMod/LocaleEN.cs"), hub = Src("mod/SkiResortUI/src/hub/hubText.ts"), stats = Src("mod/SkiResortMod/Systems/SkiResortStatsSystem.cs"),
                row = Src("mod/SkiResortUI/src/hub/RunPropControls.tsx"), log = Src("mod/SkiResortMod/Systems/TrailStrokeToolSystem.ParkLog.cs");
            Check(sys.Contains("SnowOf(e.Entity, flags, items, st, m_SnowOk, m_WaitNow)") && sys.Contains("TerrainParkRules.SnowHolds(") && sys.Contains("st.SnowHeld.AddRange(m_SnowOk)") &&
                  sys.Contains("st.Waits.AddRange(m_WaitNow)") && !sys.Contains("PipeSnowOk") && !sys.Contains("PipeSnowM"), W,
                "ParkFeatureSystem measures the snow per feature with the hysteresis, keeps each wait, and has no pipe depth wait");
            Check(sys.Contains("m.OpenBarM, m.KeepBarM"), W, "the snow bars are the trail's own (TrailSnowModel.OpenBarM / KeepBarM)");
            Check(sys.Contains("snow = savedOpen;"), W, "a trail whose snow is not read yet (a load) keeps its saved open state");
            Check(tip.Contains("ParkWaitLine(live.HoverFeature)") && tip.Contains("PARK_WAIT_GUNS") && tip.Contains("PARK_WAIT_SNOW") && tip.Contains("DisplayText.SnowDepth("), W,
                "the hover over a placed feature names why it waits, in the player's depth unit");
            Check(stats.Contains("WaitOfTrail(row.Entity)") && stats.Contains("ParkWaitNowCm") && row.Contains("row.parkWait") && row.Contains("parkWaitNowCm"), W,
                "the hub row carries and shows the reason");
            foreach (string key in new[] { "SkiResort.Trail.PARK_WAIT_GUNS", "SkiResort.Trail.PARK_WAIT_SNOW", "SkiResort.Trail.PARK_WAIT_SNOW_NEW", "SkiResort.Hub.TRAIL_PARK_WAIT[Guns]",
                    "SkiResort.Hub.TRAIL_PARK_FMT[WaitSnow]", "SkiResort.Hub.TRAIL_PARK_FMT[WaitSnowNew]", "SkiResort.Hub.RUN_OPEN[ClosedCheck]" })
                Check(loc.Contains("\"" + key + "\"") && (!key.StartsWith("SkiResort.Hub.") || hub.Contains("\"" + key + "\"")), W, $"{key} exists in LocaleEN (and the hub mirror for hub keys)");
            Check(!loc.Contains("PARK_SEASON_PIPE\", \"It stands while the trail is open") && !loc.Contains("keep {D} of snow"), W, "the old PARK_SEASON_PIPE text is gone");
            Check(log.Contains("RefusalLogDue(") && !log.Contains("m_ParkLogged.Add"), W, "the hover log keys on (trail, kind, rule) with a quiet gap");
        }

        private static void PkDrift()
        {
            TrailShape s = PkLine(400f, 30f);
            float[] arc = TrailRules.Arc(s.Pos);
            // 30 % with a sag: the slope eases by 0.4 % a meter around y = 100 (a hollow under the kicker)
            Func<float2, float> sag = p => -0.3f * p.y + 0.002f * (p.y - 100f) * (p.y - 100f);
            ParkItem it = PkItem(TerrainParkRules.PickKickerL, 80f);
            ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
            Check(TerrainParkRules.Pose(s, arc, it, sag, out ParkPose pose), "TB-PK10a", "no pose");
            float gap = math.abs(pose.Pos.y - sag(pose.Pos.xz));
            Check(gap > TerrainParkRules.HeightDriftM, "TB-PK10a", $"the fit differs from the terrain at the takeoff by {gap:F2} m (the case of the bug needs > {TerrainParkRules.HeightDriftM} m)");
            var xz = new List<float2>();
            TerrainParkRules.Anchors(pose, spec.LengthM, xz);
            var y = xz.Select(a => sag(a)).ToList();
            Check(xz.Count == 3 && Near(math.distance(xz[2], xz[0]), spec.LengthM, 0.01f), "TB-PK10b", "three anchors: takeoff, middle, end");
            bool any = false;
            for (int pass = 0; pass < 10; pass++)
                any |= TerrainParkRules.Drifted(xz, y, sag);
            Check(!any, "TB-PK10c", "terrain anchors drifted with no terrain change (the park would re-stand every 60 s)");
            Check(TerrainParkRules.Drifted(new List<float2> { xz[0] }, new List<float> { pose.Pos.y }, sag), "TB-PK10c",
                "the old rule (the fitted height as the anchor) must read as drift here, or the case proves nothing");
            float2 far = xz[2];
            Func<float2, float> dug = p => sag(p) - (math.distance(p, far) < 3f ? 0.4f : 0f);
            Check(TerrainParkRules.Drifted(xz, y, dug), "TB-PK10d", "a 0.4 m terrain edit under the far end (L1: not only the takeoff) is a drift");
        }

        private static void PkRevalidate()
        {
            TrailShape s = PkLine(500f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            int flags = TrailRules.FlagPark | TrailRules.FlagSnowmaking;
            var layout = new List<SkiTrailFeature>
            {
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickKickerS, 40f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickRail, 130f)),
                TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 250f)),
            };
            var kept = new List<SkiTrailFeature>(layout);
            var dropped = new List<SkiTrailFeature>();
            TerrainParkRules.Revalidate(s, flags, PkPlane(30f), null, null, kept, dropped);
            Check(kept.Count == 3 && dropped.Count == 0, "TB-PK11a", $"an untouched layout lost {dropped.Count} feature(s) to the re-check");
            // narrowed to 12 m: Distribute keeps all three (on the lane), the re-check drops the halfpipe (35 m wide)
            TrailShape narrow = PkLine(500f, 12f);
            var k1 = new[] { new List<SkiTrailFeature>() };
            TerrainParkRules.Distribute(layout, new[] { narrow }, k1, dropped);
            int moved = dropped.Count;
            TerrainParkRules.Revalidate(narrow, flags, PkPlane(30f), null, null, k1[0], dropped);
            Check(moved == 0 && dropped.Count == 1 && dropped[0].m_Kind == TerrainParkRules.KindPipe && k1[0].Count == 2, "TB-PK11b",
                $"narrowed to 12 m: {moved} off the corridor, {dropped.Count - moved} failed the re-check (want 0 and the halfpipe)");
            // the slope eased to 9 %: the halfpipe (25 %) and nothing else drops; the S kicker (8 %) and the rail stay
            kept = new List<SkiTrailFeature>(layout);
            dropped.Clear();
            TerrainParkRules.Revalidate(s, flags, PkPlane(9f), null, null, kept, dropped);
            Check(dropped.Count == 1 && dropped[0].m_Kind == TerrainParkRules.KindPipe && kept.Count == 2, "TB-PK11c", "a slope edit to 9 % drops only the halfpipe");
            // a natural trail and snow guns off: the stand rules' business, the layout stays
            kept = new List<SkiTrailFeature>(layout);
            dropped.Clear();
            TerrainParkRules.Revalidate(s, 0, PkPlane(30f), null, null, kept, dropped);
            Check(kept.Count == 3 && dropped.Count == 0, "TB-PK11d", "no park flag and no guns dropped a feature (dormant layouts are kept)");
            // L4: two full parks joined: 40 rails along 2 km, the first 30 kept
            TrailShape longS = PkLine(2000f, 30f);
            float[] la = TrailRules.Arc(longS.Pos);
            ParkSpec rail = TerrainParkRules.Palette[TerrainParkRules.PickRail];
            var many = new List<SkiTrailFeature>();
            for (int i = 0; i < 40; i++)
                many.Add(TerrainParkRules.ToSaved(longS, la, PkItem(TerrainParkRules.PickRail, 10f + i * (rail.LengthM + rail.GapM + 2f))));
            dropped.Clear();
            TerrainParkRules.Revalidate(longS, flags, PkPlane(15f), null, null, many, dropped);
            Check(many.Count == TerrainParkRules.MaxPerTrail && dropped.Count == 40 - TerrainParkRules.MaxPerTrail, "TB-PK11e",
                $"a join of 40 features kept {many.Count}, want the cap {TerrainParkRules.MaxPerTrail}");
            // cm rounding never drops a feature placed at the exact width limit
            ParkSpec ks = TerrainParkRules.Palette[TerrainParkRules.PickKickerS];
            TrailShape tight = PkLine(300f, ks.MinTrailWidthM + 0.004f);
            var edge = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(tight, TrailRules.Arc(tight.Pos), PkItem(TerrainParkRules.PickKickerS, 60f)) };
            dropped.Clear();
            TerrainParkRules.Revalidate(tight, flags, PkPlane(15f), null, null, edge, dropped);
            Check(edge.Count == 1, "TB-PK11f", "a kicker at the exact width limit was dropped by the re-check (KeptSlackM)");
        }

        private static void PkMasts()
        {
            TrailShape s = PkLine(900f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 300f)) };
            int lit = TrailRules.FlagPark | TrailRules.FlagLights | TrailRules.FlagSnowmaking | TrailRules.FlagOpen;
            var pipeMasts = new List<float2>();
            TerrainParkRules.PipeMastPoints(s, saved, lit, pipeMasts);
            ParkItem it = TerrainParkRules.Items(s, saved)[0];
            ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
            TerrainParkRules.Pose(s, arc, it, PkPlane(30f), out ParkPose pose);
            var dress = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, spec.LengthM, true, null, null, dress);
            Check(pipeMasts.Count == dress.Count && pipeMasts.Count >= 4 && pipeMasts.Zip(dress, (a, d) => math.distance(a, d.Pos) < 0.01f).All(x => x), "TB-PK12a",
                $"PipeMastPoints ({pipeMasts.Count}) differ from PipeDress' masts ({dress.Count})");
            var none = new List<float2>();
            TerrainParkRules.PipeMastPoints(s, saved, lit & ~TrailRules.FlagLights, none);
            Check(none.Count == 0, "TB-PK12a", "an unlit trail has no pipe masts");
            var plan = new List<PlacedProp>();
            TrailPropRules.Plan(s, null, TrailRules.TrailGroomed, lit, 0, 0, 200, null, null, pipeMasts, plan);
            var wall = plan.Where(x => x.Class == RunPropDensityRules.ClassMast).Select(x => new float2(x.X, x.Z)).ToList();
            var guns = plan.Where(x => x.Class == RunPropDensityRules.ClassGun).Select(x => new float2(x.X, x.Z)).ToList();
            float nearest = wall.Count == 0 ? float.MaxValue : wall.Min(w => pipeMasts.Min(m => math.distance(w, m)));
            Check(nearest >= TerrainParkRules.ParkMastKeepM - 0.01f && TerrainParkRules.ParkMastKeepM > TrailPropRules.MinSpacingM, "TB-PK12b",
                $"a wall mast stands {nearest:F1} m from a pipe mast (keep {TerrainParkRules.ParkMastKeepM} m, above MinSpacingM {TrailPropRules.MinSpacingM})");
            Check(Math.Abs(TrailPropRules.ParkMastKeepM - (TerrainParkRules.MastSpacingM * 0.5f + 1f)) < 1e-4f, "TB-PK12f",
                $"TrailPropRules.ParkMastKeepM {TrailPropRules.ParkMastKeepM} is half the pipe mast spacing plus 1 m");
            var all = wall.Concat(pipeMasts).ToList();
            float minPair = float.MaxValue;
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++)
                    minPair = math.min(minPair, math.distance(all[i], all[j]));
            Check(minPair >= TrailPropRules.MinSpacingM, "TB-PK12c", $"two masts stand {minPair:F1} m apart (under MinSpacingM {TrailPropRules.MinSpacingM})");
            var plain = new List<PlacedProp>();
            TrailPropRules.Plan(s, null, TrailRules.TrailGroomed, lit, 0, 0, 200, null, null, null, plain);
            int plainMasts = plain.Count(x => x.Class == RunPropDensityRules.ClassMast);
            Check(wall.Count > 0 && wall.Count < plainMasts, "TB-PK12d", $"wall masts {wall.Count} with the pipe, {plainMasts} without: the rest of the trail keeps its own");
            float gunNear = guns.Count == 0 ? float.MaxValue : guns.Min(g => pipeMasts.Min(m => math.distance(g, m)));
            Check(gunNear >= TrailPropRules.MastClearM - 0.01f, "TB-PK12e", $"a gun stands {gunNear:F1} m from a pipe mast (MastClearM {TrailPropRules.MastClearM})");
        }

        private static void PkFlags()
        {
            string[] all = TerrainParkRules.AllPrefabs();
            Check(TerrainParkRules.FlagPrefabs.All(f => all.Contains(f) && all.Contains(TerrainParkRules.FlagCloth(f))) &&
                  TerrainParkRules.FlagCloth("FlagPole01") == "FlagPole01_Clt", "TB-PK13a", "a flag pole or its cloth missing from AllPrefabs");
            var pose = new ParkPose { Pos = new float3(0f, 0f, 0f), Axis = new float2(0f, 1f), GradePct = 30f, Rot = quaternion.identity };
            var d = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, 120f, false, "FlagPole01", "FlagPole01_Clt", d);
            var poles = d.Where(x => x.Prefab == "FlagPole01").ToList();
            var cloths = d.Where(x => x.Prefab == "FlagPole01_Clt").ToList();
            Check(poles.Count == 4 && cloths.Count == 4 && poles.Zip(cloths, (a, b) => math.distance(a.Pos, b.Pos) < 1e-4f).All(x => x) && d.All(x => !x.Mast),
                "TB-PK13b", "four poles, each with its cloth at the same place, no masts unlit");
            // r17 (slot 11: the cloth stood edge-on from the pipe's ends): each cloth flies out of its corner, 45 degrees off the axis
            // (|cos| to the axis 0.707, so it shows from the ends and the sides), away from the pipe's middle and away from the pipe
            float2 mid = pose.Pos.xz + pose.Axis * 60f;
            Check(cloths.All(c => math.abs(math.abs(math.dot(c.Fwd, pose.Axis)) - 0.7071f) < 0.01f && math.dot(c.Fwd, c.Pos - mid) > 0f) &&
                  poles.Zip(cloths, (a, b) => math.distance(a.Fwd, b.Fwd) < 1e-4f).All(x => x),
                "TB-PK13d", "a cloth not 45 degrees off the pipe's axis, not flying away from the pipe, or turned unlike its pole: " +
                string.Join(" ", cloths.Select(c => $"({c.Fwd.x:F2},{c.Fwd.y:F2})")));
            TerrainParkRules.PipeDress(pose, 120f, false, "FlagPole01", null, d);
            Check(d.Count == 4, "TB-PK13c", "a pole without its cloth loaded stands alone");
        }

        private static void PkClear()
        {
            var pose = new ParkPose { Pos = new float3(0f, 0f, 0f), Axis = new float2(0f, 1f), GradePct = 30f, Rot = quaternion.identity };
            var d = new List<ParkDress>();
            TerrainParkRules.PipeDress(pose, 120f, true, "FlagPole01", "FlagPole01_Clt", d);
            int all = d.Count, mastsAll = d.Count(x => x.Mast);
            Check(TerrainParkRules.ClearDress(d, null, null, null) == 0 && d.Count == all && mastsAll >= 4, "TB-PK14a", "nothing near: all dressing stands");
            ParkDress m0 = d.First(x => x.Mast);
            var st = new List<float2> { m0.Pos + new float2(TrailPropRules.StationKeepOutM - 1f, 0f) };
            var d1 = new List<ParkDress>(d);
            int n1 = TerrainParkRules.ClearDress(d1, st, null, null);
            Check(n1 >= 1 && d1.All(x => math.distance(x.Pos, st[0]) >= TrailPropRules.StationKeepOutM), "TB-PK14b",
                $"a station {TrailPropRules.StationKeepOutM - 1f} m from a mast: dropped {n1}, none left inside the keep-out");
            var line = new List<float4> { new float4(m0.Pos.x - 100f, m0.Pos.y + TerrainParkRules.LineClearM - 1f, m0.Pos.x + 100f, m0.Pos.y + TerrainParkRules.LineClearM - 1f) };
            var d2 = new List<ParkDress>(d);
            int n2 = TerrainParkRules.ClearDress(d2, null, line, null);
            Check(n2 >= 1 && !d2.Any(x => math.distance(x.Pos, m0.Pos) < 0.01f && x.Mast), "TB-PK14c", $"a lift line {TerrainParkRules.LineClearM - 1f} m from a mast: dropped {n2}");
            ParkDress f0 = d.First(x => x.Prefab == "FlagPole01");
            Func<float2, bool> other = q => math.distance(q, f0.Pos) < 0.5f;
            var d3 = new List<ParkDress>(d);
            int n3 = TerrainParkRules.ClearDress(d3, null, null, other);
            Check(n3 == 2 && !d3.Any(x => math.distance(x.Pos, f0.Pos) < 0.01f), "TB-PK14d", $"a flag on another trail: pole and cloth go together (dropped {n3}, want 2)");
            var pts = d.Where(x => x.Mast).Select(x => x.Pos).ToList();
            TerrainParkRules.ClearPoints(pts, st, line, null);
            var kept = new List<ParkDress>(d);
            TerrainParkRules.ClearDress(kept, st, line, null);
            var keptMasts = kept.Where(x => x.Mast).Select(x => x.Pos).ToList();
            Check(pts.Count == keptMasts.Count && pts.Zip(keptMasts, (a, b) => math.distance(a, b) < 1e-4f).All(x => x), "TB-PK14e",
                $"ClearPoints keeps {pts.Count} mast points, ClearDress {keptMasts.Count} masts: the Placer and the pass must agree");
            ulong k0 = TerrainParkRules.BlockersKey(7UL, null, null, 3), k1 = TerrainParkRules.BlockersKey(7UL, st, null, 3),
                k2 = TerrainParkRules.BlockersKey(7UL, null, line, 3), k3 = TerrainParkRules.BlockersKey(7UL, null, null, 4);
            Check(k0 != k1 && k0 != k2 && k0 != k3 && k0 == TerrainParkRules.BlockersKey(7UL, null, null, 3), "TB-PK14f",
                "a new station, lift line or trail edit changes the pipe's stand key");
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs"), plc = FindUp("mod/SkiResortMod/Systems/SkiRunPropSystem.Placer.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs), b = plc == null ? "" : File.ReadAllText(plc);
            Check(a.Contains("TerrainParkRules.ClearDress(m_Dress,") && a.Contains("TerrainParkRules.BlockersKey(key,") &&
                  b.Contains("TerrainParkRules.ClearPoints(m_ParkMasts,") && b.Contains("StationKeepOutM = TrailPropRules.StationKeepOutM"), "TB-PK14g",
                "the park pass clears its dressing and keys the blockers; the Placer clears the same mast points with the same station keep-out");
        }

        private static void PkDormant()
        {
            TrailShape s = PkLine(900f, 40f);
            float[] arc = TrailRules.Arc(s.Pos);
            var saved = new List<SkiTrailFeature> { TerrainParkRules.ToSaved(s, arc, PkItem(TerrainParkRules.PickPipe, 300f)) };
            List<ParkItem> items = TerrainParkRules.Items(s, saved);
            var ok = items.Select(it => true).ToList();
            int on = TrailRules.FlagPark | TrailRules.FlagOpen | TrailRules.FlagSnowmaking | TrailRules.FlagLights;
            var stood = new List<ParkItem>();
            TerrainParkRules.StandPlan(on, items, ok, stood, out _, out _);
            int onSize = TerrainParkRules.SizeOf(stood), onUpkeep = TerrainParkRules.UpkeepOf(stood);
            Check(stood.Count == items.Count && onSize > 0 && onUpkeep > 0, "TB-PK15a", $"control: On stands {stood.Count}, size {onSize}, upkeep {onUpkeep}");
            foreach (int dormant in new[] { on & ~TrailRules.FlagPark, (on & ~TrailRules.FlagPark) & ~TrailRules.FlagSnowmaking })
            {
                TerrainParkRules.StandPlan(dormant, items, ok, stood, out _, out _);
                Check(stood.Count == 0 && TerrainParkRules.SizeOf(stood) == 0 && TerrainParkRules.UpkeepOf(stood) == 0, "TB-PK15b",
                    $"a dormant layout (flags {dormant}) stands {stood.Count}: it must bill 0 and score size 0");
            }
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs);
            Check(a.Contains("if ((flags & TrailRules.FlagPark) == 0 || !EntityManager.HasBuffer<SkiTrailFeature>(e.Entity))") &&
                  a.Contains("st.Size = TerrainParkRules.SizeOf(stood);") && a.Contains("st.Upkeep = TerrainParkRules.UpkeepOf(stood);") &&
                  a.Contains("m_Gone.Add(kv.Key);"), "TB-PK15c",
                "the pass skips a trail without FlagPark, drops its standing (m_Gone), and takes size and upkeep from what stands");
        }

        private static void PkTrees()
        {
            TrailShape s = PkLine(900f, 45f);
            float[] arc = TrailRules.Arc(s.Pos);
            Func<float2, float> h = PkPlane(30f);
            var boxes = new List<float2[]>();
            var exact = new List<float2[]>();
            var dress = new List<float2>();
            foreach (ParkItem it in new[] { PkItem(TerrainParkRules.PickKickerL, 100f), PkItem(TerrainParkRules.PickPipe, 300f) })
            {
                ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
                TerrainParkRules.Pose(s, arc, it, h, out ParkPose pose);
                boxes.Add(TerrainParkRules.TreeBox(pose, spec));
                exact.Add(TerrainParkRules.Box(pose.Pos.xz, pose.Axis, spec.LengthM, spec.WidthM));
                if (it.Kind != TerrainParkRules.KindPipe)
                    continue;
                var d = new List<ParkDress>();
                TerrainParkRules.PipeDress(pose, spec.LengthM, true, "FlagPole01", "FlagPole01_Clt", d);
                dress.AddRange(d.Select(x => x.Pos));
            }
            int felled = 0, missed = 0, far = 0;
            float farthest = 0f;
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = 50f; y <= 460f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);   // off the grid lines: no trunk sits on a box edge
                    bool falls = TerrainParkRules.FellsTree(t, boxes, dress);
                    float toBox = exact.Min(b => TerrainParkRules.PointToBox(t, b));
                    float toDress = dress.Count == 0 ? float.MaxValue : dress.Min(q => math.distance(t, q));
                    if (falls)
                    {
                        felled++;
                        if (toBox > TerrainParkRules.TreeMarginM * 1.415f + 1e-3f && toDress > TerrainParkRules.TreeDressM + 1e-3f)
                            far++;
                        if (toDress > TerrainParkRules.TreeDressM)
                            farthest = math.max(farthest, toBox);
                    }
                    else if (toBox == 0f || toDress <= TerrainParkRules.TreeDressM - 1e-3f)
                        missed++;
                }
            Check(missed == 0, "TB-PK16a", $"{missed} tree(s) inside a footprint or by a mast / flag stand");
            Check(far == 0 && farthest <= TerrainParkRules.TreeMarginM * 1.415f, "TB-PK16b",
                $"{far} tree(s) felled outside the footprint plus {TerrainParkRules.TreeMarginM} m (farthest {farthest:F2} m; the corners reach margin x sqrt 2)");
            float grown = (45f + 4f) * (14.72f + 4f) + (120f + 4f) * (35.29f + 4f);
            Check(dress.Count == 18 && felled >= grown * 0.97f && felled <= grown * 1.03f + dress.Count * math.PI * 9f, "TB-PK16c",
                $"{felled} trees felled on a 1 m grid: the grown boxes hold {grown:F0} m2 (plan, at most a 3 % slope shortening), plus the {dress.Count} mast / flag spots");
            Check(!TerrainParkRules.FellsTree(new float2(0f, 30f), boxes, dress) && !TerrainParkRules.FellsTree(new float2(30f, 300f), null, null),
                "TB-PK16d", "a tree above the park and one with no zones stand");
            string pfs = FindUp("mod/SkiResortMod/Systems/ParkFeatureSystem.cs");
            string a = pfs == null ? "" : File.ReadAllText(pfs);
            Check(a.Contains("m_TreeBoxes.Add(TerrainParkRules.TreeBox(pose, spec));") && a.Contains("m_TreeDress.Add(d.Pos);") &&
                  a.Contains("TerrainParkRules.FellsTree(tr.m_Position.xz, m_TreeBoxes, m_TreeDress)") && a.Contains("RunAreaEmit.DeleteLikeBulldozer(EntityManager, t);") &&
                  a.Contains("EntityManager.HasComponent<Owner>(t)") && a.Contains("int felled = FellTrees(out int fellCapped);"), "TB-PK16e",
                "the park pass fells through TreeBox / FellsTree with the lift corridor's filter (no Owner) and the bulldozer's end state, on every stand");
        }

        private static void PkToolStart()
        {
            string main = FindUp("mod/SkiResortMod/Systems/TrailStrokeToolSystem.cs"), park = FindUp("mod/SkiResortMod/Systems/TrailStrokeToolSystem.Park.cs");
            string a = main == null ? "" : File.ReadAllText(main).Replace("\r\n", "\n"), b = park == null ? "" : File.ReadAllText(park).Replace("\r\n", "\n");
            int start = a.IndexOf("protected override void OnStartRunning()", StringComparison.Ordinal);
            string body = start < 0 ? "" : a.Substring(start, Math.Min(1300, a.Length - start));
            int stash = body.IndexOf("Entity park = m_ParkOnStart;", StringComparison.Ordinal), closed = body.IndexOf("Closed(kept);", StringComparison.Ordinal),
                restore = body.IndexOf("ParkTarget = park;", StringComparison.Ordinal);
            int act = b.IndexOf("ParkTarget = trail;", StringComparison.Ordinal), keep = b.IndexOf("m_ParkOnStart = trail;", StringComparison.Ordinal);
            int pc = b.IndexOf("private void ParkClosed()", StringComparison.Ordinal);
            string pcBody = pc < 0 ? "" : b.Substring(pc, Math.Min(300, b.Length - pc));
            Check(stash >= 0 && closed > stash && restore > closed && body.Contains("m_Trails.IsLiveTrail(park)") && act >= 0 && keep > act &&
                  pcBody.Contains("m_ParkOnStart = Entity.Null;"), "TB-PK17",
                "ActivatePark keeps its target through the tool's first OnStartRunning (stash before Closed(), restore after on a live trail; ParkClosed clears it)");
        }

        private static string FindUp(string rel)
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, rel);
                if (File.Exists(p))
                    return p;
            }
            for (DirectoryInfo d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, rel);
                if (File.Exists(p))
                    return p;
            }
            return null;
        }
    }
}
