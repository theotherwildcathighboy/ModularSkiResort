// The world pick: the pure WorldPickRules. Where-tags `pick/WP-n`.
// Pinned:
// - WP-1  ray vs segment: the closest approach and its ray parameter (crossing, parallel, an end cap, behind the camera).
// - WP-2  a ray through a standing cim picks it; a ray 0.6 m beside it near the camera does not.
// - WP-3  a line of cims along the ray: the one nearest the camera wins (the one drawn in front).
// - WP-4  far away the screen tolerance picks a 3 px skier; two in the tolerance: the smaller miss wins.
// - WP-5  a cim behind a hill (past the terrain hit + TerrainSlackM) is never picked; one standing at the hit point is.
// - WP-6  the terrain march: plane, slope and a ridge within 0.05 m; a start under the terrain is t = 0; a ray to the sky misses,
//         and the samples stay under the cap.
// - WP-7  the outline pick: the smallest ring holding the point (a cat track across a piste, a trail inside a bowl), none outside, the
//         shoelace area, a concave ring's notch is outside.
// - WP-8  the priority: vanilla first, then a cim, then a trail; an empty click that closes an open panel opens no trail.
// - WP-9  the click and hover gates (WP-9b: photo mode).
// - WP-10 a seated cim on a tilted chair (up rotated 20 deg) and a child-height capsule are hit. WP-11 the cost of one click.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;
using R = SkiResortMod.Systems.WorldPickRules;

namespace LiftBatch
{
    internal static class WorldPickTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        /// <summary>The measured click cost (WP-11), printed by Program.</summary>
        public static readonly List<string> Report = new List<string>();

        private static readonly float FovTan = math.tan(math.radians(30f));
        private const float RayLen = 20000f;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            RaySegmentCases();
            StandingBody();
            LineOfBodies();
            FarTolerance();
            Occlusion();
            TerrainMarch();
            Outlines();
            Priority();
            Gates();
            Tilted();
            ClickCost(500);
            ClickCost(2000);
        }

        private static R.Body Stand(float x, float y, float z) => new R.Body { Feet = new float3(x, y, z), Up = new float3(0f, 1f, 0f) };

        /// <summary>A unit ray from the eye through a target point.</summary>
        private static float3 Dir(float3 eye, float3 target) => math.normalize(target - eye);

        private static void RaySegmentCases()
        {
            // crossing: ray along +x at y 1, segment vertical at x 10 from y 0 to 2: distance 0 at t 10
            float d = R.RaySegment(new float3(0, 1, 0), new float3(1, 0, 0), 100f, new float3(10, 0, 0), new float3(10, 2, 0), out float t);
            Check(d < 1e-4f && math.abs(t - 10f) < 1e-3f, "pick/WP-1", $"crossing: d {d:F4}, t {t:F3} (want 0, 10)");
            // passes 0.5 m beside
            d = R.RaySegment(new float3(0, 1, 0), new float3(1, 0, 0), 100f, new float3(10, 0, 0.5f), new float3(10, 2, 0.5f), out t);
            Check(math.abs(d - 0.5f) < 1e-3f && math.abs(t - 10f) < 1e-3f, "pick/WP-1", $"beside: d {d:F4}, t {t:F3} (want 0.5, 10)");
            // above the top cap: the ray at y 3 passes 1 m over the head end
            d = R.RaySegment(new float3(0, 3, 0), new float3(1, 0, 0), 100f, new float3(10, 0, 0), new float3(10, 2, 0), out t);
            Check(math.abs(d - 1f) < 1e-3f, "pick/WP-1", $"over the cap: d {d:F4} (want 1)");
            // parallel: ray along +y beside a vertical segment
            d = R.RaySegment(new float3(2, -5, 0), new float3(0, 1, 0), 100f, new float3(0, 0, 0), new float3(0, 2, 0), out t);
            Check(math.abs(d - 2f) < 1e-3f, "pick/WP-1", $"parallel: d {d:F4} (want 2)");
            // behind the camera: the segment lies at x -10, the ray starts at 0 going +x: closest at t 0
            d = R.RaySegment(new float3(0, 1, 0), new float3(1, 0, 0), 100f, new float3(-10, 0, 0), new float3(-10, 2, 0), out t);
            Check(t == 0f && math.abs(d - 10f) < 1e-3f, "pick/WP-1", $"behind: t {t:F3}, d {d:F3} (want 0, 10)");
        }

        private static void StandingBody()
        {
            float3 eye = new float3(0, 40, -60);
            var bodies = new List<R.Body> { Stand(0, 0, 0) };
            float3 d = Dir(eye, new float3(0, 1.2f, 0));
            int k = R.PickBody(eye, d, RayLen, bodies, FovTan, float.PositiveInfinity, out float t);
            Check(k == 0 && math.abs(t - math.distance(eye, new float3(0, 1.2f, 0))) < 0.5f, "pick/WP-2", $"through the torso: {k}, t {t:F2}");
            // 0.6 m to the side at the torso, about 72 m from the camera: the tolerance there is 0.42 m (< 0.6)
            d = Dir(eye, new float3(0.6f, 1.2f, 0));
            k = R.PickBody(eye, d, RayLen, bodies, FovTan, float.PositiveInfinity, out t);
            Check(k == -1, "pick/WP-2", $"0.6 m beside at 72 m: want none, got {k}");
            // over the head
            d = Dir(eye, new float3(0, 2.6f, 0));
            k = R.PickBody(eye, d, RayLen, bodies, FovTan, float.PositiveInfinity, out t);
            Check(k == -1, "pick/WP-2", $"0.8 m over the head: want none, got {k}");
        }

        private static void LineOfBodies()
        {
            // a lift line along the view: cims every 1 m at z 0..4, the camera low behind them
            float3 eye = new float3(0, 1.5f, -20);
            var bodies = new List<R.Body>();
            for (int i = 4; i >= 0; i--)
                bodies.Add(Stand(0, 0, i));
            int k = R.PickBody(eye, new float3(0, 0, 1), RayLen, bodies, FovTan, float.PositiveInfinity, out float t);
            Check(k >= 0 && bodies[k].Feet.z == 0f, "pick/WP-3", $"the front cim wins: picked z {(k >= 0 ? bodies[k].Feet.z : -1)}");
        }

        private static void FarTolerance()
        {
            // 800 m out the tolerance is 800 x tan 30 x 0.01 = 4.6 m: a ray 2 m beside the skier still picks it
            float3 eye = new float3(0, 300, -750);
            float3 target = new float3(0, 1, 0);
            float dist = math.distance(eye, target);
            float tol = R.PickRadius(dist, FovTan);
            Check(tol > 4f && tol < 5f, "pick/WP-4", $"tolerance at {dist:F0} m: {tol:F2} m (want 4-5)");
            var bodies = new List<R.Body> { Stand(0, 0, 0) };
            int k = R.PickBody(eye, Dir(eye, new float3(2f, 1f, 0)), RayLen, bodies, FovTan, float.PositiveInfinity, out _);
            Check(k == 0, "pick/WP-4", $"2 m beside at {dist:F0} m: want the skier, got {k}");
            // two in the tolerance: the smaller miss wins, whatever the list order
            bodies = new List<R.Body> { Stand(3.5f, 0, 0), Stand(1f, 0, 0) };
            k = R.PickBody(eye, Dir(eye, new float3(0, 1f, 0)), RayLen, bodies, FovTan, float.PositiveInfinity, out _);
            Check(k == 1, "pick/WP-4", $"two in tolerance: want the one 1 m off (index 1), got {k}");
            // near the camera the tolerance is the body radius
            Check(R.PickRadius(5f, FovTan) == R.BodyRadiusM, "pick/WP-4", "near: the radius is BodyRadiusM");
        }

        private static void Occlusion()
        {
            // a hill between the camera and the skier: the terrain hit is at t 50, the skier at about t 100
            float3 eye = new float3(0, 10, -100);
            float3 target = new float3(0, 1, 0);
            float3 d = Dir(eye, target);
            var bodies = new List<R.Body> { Stand(0, 0, 0) };
            int k = R.PickBody(eye, d, RayLen, bodies, FovTan, 50f + R.TerrainSlackM, out _);
            Check(k == -1, "pick/WP-5", $"behind a hill: want none, got {k}");
            // the terrain hit at its feet (the ray to the torso meets the ground a little behind): picked
            float tBody = math.distance(eye, target);
            k = R.PickBody(eye, d, RayLen, bodies, FovTan, tBody + 0.2f + R.TerrainSlackM, out _);
            Check(k == 0, "pick/WP-5", $"standing at the hit: want the skier, got {k}");
        }

        private static void TerrainMarch()
        {
            // a plane at y 100
            float3 eye = new float3(0, 600, -1000);
            float3 target = new float3(50, 100, 200);
            float3 d = Dir(eye, target);
            bool hit = R.TerrainHit(eye, d, RayLen, p => 100f, out float t, out int n);
            float3 at = eye + d * t;
            Check(hit && math.distance(at, target) < 0.05f, "pick/WP-6", $"plane: hit {hit}, off {math.distance(at, target):F3} m, {n} samples");
            // a 35 % slope y = 0.35 z
            Func<float2, float> slope = p => 0.35f * p.y;
            target = new float3(-30, 0.35f * 400f, 400);
            d = Dir(eye, target);
            hit = R.TerrainHit(eye, d, RayLen, slope, out t, out n);
            at = eye + d * t;
            Check(hit && math.distance(at, target) < 0.05f, "pick/WP-6", $"slope: off {math.distance(at, target):F3} m, {n} samples");
            // a steep ridge (63 deg sides, 300 m high at z 0) in front of a far plane: the ray at y 250 hits its near side at z -25
            Func<float2, float> ridge = p => math.max(0f, 300f - 2f * math.abs(p.y));
            eye = new float3(0, 250, -2000);
            d = Dir(eye, new float3(0, 250, 0));
            hit = R.TerrainHit(eye, d, RayLen, ridge, out t, out n);
            at = eye + d * t;
            Check(hit && math.abs(at.z + 25f) < 0.05f, "pick/WP-6", $"ridge: hit {hit} at z {at.z:F2} (want -25), {n} samples");
            // under the terrain: t 0
            hit = R.TerrainHit(new float3(0, 5, 0), new float3(0, 0, 1), RayLen, p => 10f, out t, out n);
            Check(hit && t == 0f, "pick/WP-6", "start under the terrain: t 0");
            // to the sky: a miss within the cap
            hit = R.TerrainHit(new float3(0, 100, 0), math.normalize(new float3(0, 0.2f, 1)), RayLen, p => 0f, out t, out n);
            Check(!hit && n <= R.MaxSteps + 1, "pick/WP-6", $"sky: miss {(!hit)}, {n} samples");
            // the horizon on flat ground from 10 m up: a grazing hit 2 km out
            eye = new float3(0, 10, 0);
            d = math.normalize(new float3(0, -10, 2000));
            hit = R.TerrainHit(eye, d, RayLen, p => 0f, out t, out n);
            at = eye + d * t;
            Check(hit && math.abs(at.z - 2000f) < 1f && n <= R.MaxSteps + R.RefineSteps + 1, "pick/WP-6",
                $"grazing: z {at.z:F1} (want 2000), {n} samples");
        }

        private static float2[] Rect(float x0, float z0, float x1, float z1) =>
            new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };

        private static void Outlines()
        {
            float2[] piste = Rect(0, 0, 60, 500);        // a wide piste down the hill
            float2[] cat = Rect(-100, 200, 200, 212);    // a cat track across it
            float2[] bowl = Rect(-300, -300, 300, 800);  // a bowl around everything
            var rings = new List<float2[]> { bowl, piste, cat };
            int k = R.PickOutline(new float2(30, 205), rings, out float a);
            Check(k == 2 && math.abs(a - 300f * 12f) < 1f, "pick/WP-7", $"cat track across the piste: {k} ({a:F0} m²)");
            k = R.PickOutline(new float2(30, 100), rings, out a);
            Check(k == 1, "pick/WP-7", $"on the piste: {k}");
            k = R.PickOutline(new float2(-200, 100), rings, out a);
            Check(k == 0, "pick/WP-7", $"in the bowl only: {k}");
            k = R.PickOutline(new float2(1000, 100), rings, out a);
            Check(k == -1 && a == 0f, "pick/WP-7", $"outside: {k}");
            Check(math.abs(R.RingArea(piste) - 30000f) < 0.5f, "pick/WP-7", $"shoelace: {R.RingArea(piste):F1} (want 30000)");
            // a U-shaped ring: the notch is outside
            var u = new[] { new float2(0, 0), new float2(30, 0), new float2(30, 30), new float2(20, 30), new float2(20, 10),
                            new float2(10, 10), new float2(10, 30), new float2(0, 30) };
            Check(!R.Inside(new float2(15, 20), u) && R.Inside(new float2(5, 20), u), "pick/WP-7", "the U's notch is outside, its leg inside");
            Check(!R.Inside(new float2(1, 1), null) && !R.Inside(new float2(1, 1), new float2[2]), "pick/WP-7", "null and degenerate rings");
        }

        private static void Priority()
        {
            Check(R.Decide(true, true, true, false) == R.PickKind.None, "pick/WP-8", "vanilla selected: nothing of ours");
            Check(R.Decide(false, true, true, false) == R.PickKind.Skier, "pick/WP-8", "cim over a trail: the cim");
            Check(R.Decide(false, false, true, false) == R.PickKind.Trail, "pick/WP-8", "trail alone: the trail");
            Check(R.Decide(false, false, true, true) == R.PickKind.None, "pick/WP-8", "an empty click that closes a panel: no trail");
            Check(R.Decide(false, true, false, true) == R.PickKind.Skier, "pick/WP-8", "a cim click with a panel open: the cim");
            Check(R.Decide(false, false, false, false) == R.PickKind.None, "pick/WP-8", "nothing: nothing");
        }

        private static void Gates()
        {
            Check(R.ClickQualifies(true, true, true, true, true), "pick/WP-9", "click: all true");
            Check(!R.ClickQualifies(false, true, true, true, true), "pick/WP-9", "click: the editor");
            Check(!R.ClickQualifies(true, false, true, true, true), "pick/WP-9", "click: another tool");
            Check(!R.ClickQualifies(true, true, false, true, true), "pick/WP-9", "click: no press");
            Check(!R.ClickQualifies(true, true, true, false, true), "pick/WP-9", "click: over the UI");
            Check(!R.ClickQualifies(true, true, true, true, false), "pick/WP-9b", "click: photo mode");
            Check(R.HoverQualifies(true, true, true, true), "pick/WP-9", "hover: all true");
            Check(!R.HoverQualifies(true, true, true, false), "pick/WP-9", "hover: piste map not drawn");
            Check(!R.HoverQualifies(true, true, false, true), "pick/WP-9", "hover: over the UI");
        }

        /// <summary>One whole click on a 25 % slope from 2.5 km away: the terrain march, every rider and 200 outlines of 64 points (the rider
        /// is missed on purpose, so the outlines run too). The median of 41 clicks. The entity reads of the game are not in it.</summary>
        private static void ClickCost(int riders)
        {
            var rng = new System.Random(riders);
            Func<float2, float> slope = p => 0.25f * p.y;
            var bodies = new List<R.Body>(riders);
            for (int i = 0; i < riders; i++)
            {
                var at = new float2((float)rng.NextDouble() * 3000f - 1500f, (float)rng.NextDouble() * 1500f + 600f);
                bodies.Add(Stand(at.x, slope(at), at.y));
            }
            var rings = new List<float2[]>();
            for (int i = 0; i < 200; i++)
            {
                var c = new float2((float)rng.NextDouble() * 3000f - 1500f, (float)rng.NextDouble() * 1500f);
                var ring = new float2[64];
                for (int k = 0; k < ring.Length; k++)
                    ring[k] = c + 60f * new float2(math.cos(k * math.PI / 32f), math.sin(k * math.PI / 32f));
                rings.Add(ring);
            }
            float3 eye = new float3(0, 900, -1800);
            float3 d = Dir(eye, new float3(20, slope(new float2(20, 300)), 300));   // 300 m below the lowest rider
            var ms = new List<double>();
            int cim = 0, samples = 0;
            for (int i = 0; i < 41; i++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool hit = R.TerrainHit(eye, d, RayLen, slope, out float t, out samples);
                cim = R.PickBody(eye, d, RayLen, bodies, FovTan, (hit ? t : RayLen) + R.TerrainSlackM, out _);
                R.PickOutline((eye + d * t).xz, rings, out _);
                ms.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            double first = ms[0];
            ms.Sort();
            double median = ms[ms.Count / 2];
            Report.Add($"{riders} skiers: a click takes {median:F3} ms (the first {first:F3} ms), {samples} terrain samples, {rings.Count} outlines");
            Check(cim < 0, "pick/WP-11", $"{riders} skiers: the ray misses them all, got {cim}");
            Check(median < 5.0, "pick/WP-11", $"{riders} skiers: {median:F2} ms (want under 5)");
        }

        private static void Tilted()
        {
            // a rider on a chair tilted 20 deg about x: the capsule leans; the ray to its torso still hits
            quaternion q = quaternion.RotateX(math.radians(20f));
            var b = new R.Body { Feet = new float3(0, 30, 0), Up = math.mul(q, new float3(0, 1, 0)) };
            float3 torso = b.Feet + math.normalize(b.Up) * 1.0f;
            float3 eye = new float3(40, 20, -40);
            int k = R.PickBody(eye, Dir(eye, torso), RayLen, new List<R.Body> { b }, FovTan, float.PositiveInfinity, out _);
            Check(k == 0, "pick/WP-10", $"tilted rider: {k}");
            // a zero up falls back to world up
            var z = new R.Body { Feet = new float3(0, 0, 0), Up = float3.zero };
            k = R.PickBody(eye, Dir(eye, new float3(0, 0.6f, 0)), RayLen, new List<R.Body> { z }, FovTan, float.PositiveInfinity, out _);
            Check(k == 0, "pick/WP-10", $"zero up: {k}");
        }
    }
}
