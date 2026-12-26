// The world pick: the pure WorldPickRules. Where-tags `pick/WP-n`.
// Pinned:
// - WP-1  the screen: the middle, half a view height up, behind the camera.
// - WP-2  a click on a body takes it, 10 px beside a rider too, 16 px beside a rider not, 16 px beside a skier yes.
// - WP-3  a line of cims along the view: the one nearest the camera wins. Two beside the cursor: the nearer on the screen.
// - WP-4  far away the radius shrinks, so the trails stay clickable in a view of the whole mountain.
// - WP-5  a cim behind a hill is never picked, the next best one is.
// - WP-6  the terrain march: plane, slope and a ridge within 0.05 m; a start under the terrain is t = 0; a ray to the sky misses,
//         and the samples stay under the cap.
// - WP-7  the outline pick: the smallest ring holding the point (a cat track across a piste, a trail inside a bowl), none outside, the
//         shoelace area, a concave ring's notch is outside.
// - WP-8  the priority: vanilla first, then a cim, then a trail; an empty click that closes an open panel opens no trail.
// - WP-9  the click and hover gates (WP-9b: photo mode).
// - WP-10 a tilted chair. WP-11 the cost of one click. WP-12 a hand at speeds 1, 3 and 8. WP-13 the last places (PickTrail).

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

        /// <summary>GitHub Actions runs on a slower shared machine.</summary>
        private static readonly double CiTimingSlack = System.Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 2.0 : 1.0;

        /// <summary>The measured click cost (WP-11), printed by Program.</summary>
        public static readonly List<string> Report = new List<string>();

        private static readonly float FovTan = math.tan(math.radians(30f));
        private const float RayLen = 20000f;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Screen();
            Standing();
            LineOfBodies();
            Far();
            Hills();
            TerrainMarch();
            Outlines();
            Priority();
            Gates();
            Tilted();
            ClickCost(500);
            ClickCost(2000);
            LastPlaces();
            foreach (float speed in new[] { 0f, 1f, 3f, 8f })
                foreach (float dist in new[] { 60f, 120f, 250f })
                    Hand(speed, dist);
        }

        private static R.Target Stand(float x, float y, float z, bool skier = false) =>
            new R.Target { Feet = new float3(x, y, z), Up = new float3(0f, 1f, 0f), Skier = skier };

        /// <summary>A unit ray from the eye through a target point.</summary>
        private static float3 Dir(float3 eye, float3 target) => math.normalize(target - eye);

        /// <summary>A camera that looks at a point, the cursor px (1080p) beside it.</summary>
        private static R.View Look(float3 eye, float3 target, float2 px = default)
        {
            float3 f = Dir(eye, target);
            float3 r = math.normalize(math.cross(new float3(0f, 1f, 0f), f));
            return new R.View { Eye = eye, Forward = f, Right = r, Up = math.cross(f, r), FovTan = FovTan, Cursor = px * R.Px };
        }

        private static void Screen()
        {
            float3 eye = new float3(0, 40, -60);
            R.View v = Look(eye, float3.zero);
            bool ok = v.Project(float3.zero, out float2 at, out float depth);
            Check(ok && math.length(at) < 1e-4f && math.abs(depth - math.length(eye)) < 1e-2f, "pick/WP-1", $"the middle: {at}, {depth:F2}");
            v.Project(eye + v.Forward * 100f + v.Up * (100f * FovTan), out at, out _);
            Check(math.abs(at.y - 1f) < 1e-3f && math.abs(at.x) < 1e-3f, "pick/WP-1", $"the top edge: {at}");
            Check(!v.Project(eye - v.Forward * 5f, out _, out _), "pick/WP-1", "behind the camera");
        }

        private static void Standing()
        {
            float3 eye = new float3(0, 40, -60);
            float3 chest = new float3(0, 1.2f, 0);
            foreach (bool skier in new[] { false, true })
            {
                var one = new List<R.Target> { Stand(0, 0, 0, skier) };
                int on = R.PickTarget(Look(eye, chest), one, 0f, null, out float score);
                Check(on == 0 && score < 0f, "pick/WP-2", $"on the chest: {on}, {score}");
                // the body is about 0.4 m = 5 px wide to each side here
                int near = R.PickTarget(Look(eye, chest, new float2(10, 0)), one, 0f, null, out _);
                int beside = R.PickTarget(Look(eye, chest, new float2(16, 0)), one, 0f, null, out _);
                int far = R.PickTarget(Look(eye, chest, new float2(26, 0)), one, 0f, null, out _);
                Check(near == 0 && beside == (skier ? 0 : -1) && far == -1, "pick/WP-2", $"skier {skier}: 10 px {near}, 16 px {beside}, 26 px {far}");
            }
        }

        private static void LineOfBodies()
        {
            // a lift line along the view: cims every 1 m at z 0..4, the camera low behind them
            float3 eye = new float3(0, 1.5f, -20);
            var line = new List<R.Target>();
            for (int i = 4; i >= 0; i--)
                line.Add(Stand(0, 0, i));
            int k = R.PickTarget(Look(eye, new float3(0, 1.5f, 0)), line, 0f, null, out _);
            Check(k >= 0 && line[k].Feet.z == 0f, "pick/WP-3", $"the front cim wins: picked z {(k >= 0 ? line[k].Feet.z : -1)}");
            // side by side, 1 m apart: each one is found by a click on it
            line.Clear();
            for (int i = 0; i < 6; i++)
                line.Add(Stand(i, 0, 0));
            for (int i = 0; i < 6; i++)
            {
                k = R.PickTarget(Look(new float3(3, 40, -60), new float3(i, 1f, 0)), line, 0f, null, out _);
                Check(k == i, "pick/WP-3", $"a line across the view: want {i}, got {k}");
            }
            // both within reach, none hit: the nearer one, whatever the list order
            var two = new List<R.Target> { Stand(1.6f, 0, 0, true), Stand(-1f, 0, 0, true) };
            k = R.PickTarget(Look(new float3(0, 40, -60), new float3(0, 1f, 0)), two, 0f, null, out _);
            Check(k == 1, "pick/WP-3", $"the nearer one: want 1, got {k}");
        }

        private static void Far()
        {
            float near = R.PickRadius(true, 10f * R.Px), far = R.PickRadius(true, 1f * R.Px), mid = R.PickRadius(true, 4f * R.Px);
            Check(math.abs(near - R.SkierRadius) < 1e-6f && math.abs(far - R.FarRadius) < 1e-6f && mid > far && mid < near, "pick/WP-4", $"radius {near / R.Px:F0} / {mid / R.Px:F0} / {far / R.Px:F0} px");
            // 1,500 m away a click 10 px beside a skier is a click on the trail
            float3 eye = new float3(0, 700, -1300);
            var one = new List<R.Target> { Stand(0, 0, 0, true) };
            Check(R.PickTarget(Look(eye, new float3(0, 1, 0), new float2(10, 0)), one, 0f, null, out _) == -1, "pick/WP-4", "10 px beside at 1,500 m: the trail");
            Check(R.PickTarget(Look(eye, new float3(0, 1, 0), new float2(3, 0)), one, 0f, null, out _) == 0, "pick/WP-4", "3 px beside at 1,500 m: the skier");
        }

        private static void Hills()
        {
            // a ridge at z -30 hides the skier in the middle, the one 12 px beside stands on the ridge
            Func<float2, float> ridge = p => math.max(0f, 20f - math.abs(p.y + 30f));
            float3 eye = new float3(0, 20, -100);
            var two = new List<R.Target> { Stand(0, 0, 0, true) };
            R.View v = Look(eye, new float3(0, 1, 0));
            Check(R.PickTarget(v, two, 0f, p => R.Seen(eye, p, ridge), out _) == -1, "pick/WP-5", "behind the ridge: none");
            Check(R.PickTarget(v, two, 0f, p => R.Seen(eye, p, q => 0f), out _) == 0, "pick/WP-5", "on flat ground: the skier");
            float3 onRidge = eye + v.Forward * 70f + v.Right * (12f * R.Px * 70f * FovTan);
            two.Add(Stand(onRidge.x, onRidge.y - 1f, onRidge.z, true));
            int k = R.PickTarget(v, two, 0f, p => R.Seen(eye, p, q => -100f + ridge(q)), out _);
            Check(k == 0, "pick/WP-5", $"no ridge in the way: the one under the cursor, got {k}");
            k = R.PickTarget(v, two, 0f, p => p.z < -10f || R.Seen(eye, p, ridge), out _);
            Check(k == 1, "pick/WP-5", $"the hidden one is skipped: want 1, got {k}");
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

        /// <summary>One whole click on a 25 % slope: every skier with its last places, up to 8 sight lines that all fail, the terrain march and
        /// 200 outlines of 64 points. The median of 41 clicks. The entity reads of the game are not in it.</summary>
        private static void ClickCost(int riders)
        {
            var rng = new System.Random(riders);
            Func<float2, float> slope = p => 0.25f * p.y;
            var bodies = new List<R.Target>(riders);
            for (int i = 0; i < riders; i++)
            {
                var at = new float2((float)rng.NextDouble() * 3000f - 1500f, (float)rng.NextDouble() * 1500f + 600f);
                R.Target s = Stand(at.x, slope(at), at.y, true);
                for (int k = 3; k >= 0; k--)
                    s.Trail.Push(s.Feet + new float3(0f, 0.4f, 1.6f) * k, 10f - 0.1f * k);
                bodies.Add(s);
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
            float3 eye = new float3(0, 700, 100);
            var aim = new float2(20f, 1200f);   // in the middle of them
            float3 d = Dir(eye, new float3(aim.x, slope(aim), aim.y));
            R.View view = Look(eye, eye + d * 100f);
            var ms = new List<double>();
            int cim = 0, samples = 0;
            for (int i = 0; i < 41; i++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool hit = R.TerrainHit(eye, d, RayLen, slope, out float t, out samples);
                cim = R.PickTarget(view, bodies, 10.05f, p => R.Seen(eye, p, slope) && p.y < -1f, out _);
                R.PickOutline((eye + d * t).xz, rings, out _);
                ms.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            double first = ms[0];
            ms.Sort();
            double median = ms[ms.Count / 2];
            Report.Add($"{riders} skiers: a click takes {median:F3} ms (the first {first:F3} ms), {samples} terrain samples, {rings.Count} outlines");
            Check(cim < 0, "pick/WP-11", $"{riders} skiers: no free sight line, got {cim}");
            double most = (riders <= 500 ? 1.0 : 4.0) * CiTimingSlack;
            Check(median < most, "pick/WP-11", $"{riders} skiers: {median:F2} ms (want under {most:F0})");
        }

        private static void LastPlaces()
        {
            var t = new R.PickTrail();
            for (int f = 0; f < 120; f++)   // 2 s at 60 fps
                t.Push(new float3(f, 0, 0), f / 60f);
            bool four = t.Get(3, out _, out float oldest);
            t.Get(0, out _, out float newest);
            float now = 119f / 60f;
            Check(four && now - newest < 0.12f && now - oldest >= 0.3f - 1e-3f && now - oldest < 0.5f, "pick/WP-13", $"ages {now - newest:F3} to {now - oldest:F3} s");
            Check(!t.Get(4, out _, out _), "pick/WP-13", "four places, not more");
            t.Push(float3.zero, 0.5f);
            Check(t.Count == 1, "pick/WP-13", "an older clock starts over");
            // a pause: the places grow old, only the pose now counts
            var s = Stand(0, 0, 0, true);
            s.Trail.Push(new float3(-30, 0, 0), 1f);
            R.View v = Look(new float3(-15, 40, -60), new float3(-15, 0.9f, 0));
            Check(R.PickTarget(v, new List<R.Target> { s }, 1.2f, null, out _) == 0, "pick/WP-13", "0.2 s after: the path counts");
            Check(R.PickTarget(v, new List<R.Target> { s }, 5f, null, out _) == -1, "pick/WP-13", "4 s after: it does not");
        }

        /// <summary>A hand clicks a skier on a black trail (15 m/s, S-turns 10 m wide), 400 times: it aims at the chest as it stood 0 to 0.25 s
        /// ago, with an error of 7 px in each direction. 12 others ski the same 120 m. Speed 0 = a paused game.</summary>
        private static void Hand(float speed, float dist)
        {
            var rng = new System.Random(17);
            double Gauss() => math.sqrt(-2.0 * math.log(1.0 - rng.NextDouble())) * math.cos(2.0 * math.PI_DBL * rng.NextDouble());
            // the slope falls 45 % toward +x
            float3 At(float s, float phase) => new float3(s, -0.45f * s, 5f * math.sin(s * 0.13f + phase));
            int any = 0, right = 0;
            const int Trials = 400;
            for (int n = 0; n < Trials; n++)
            {
                var list = new List<R.Target>();
                var starts = new List<(float S, float Phase)>();
                for (int k = 0; k < 13; k++)
                    starts.Add(((k == 0 ? 0f : (float)rng.NextDouble() * 120f - 60f) - 15f * speed, (float)rng.NextDouble() * 6f));
                float now = 0f;
                foreach ((float s0, float phase) in starts)
                {
                    var trail = new R.PickTrail();
                    float3 at = default;
                    for (int f = 0; f <= 60; f++)
                    {
                        now = f / 60f;
                        at = At(s0 + 15f * speed * now, phase);
                        trail.Push(at, now);
                    }
                    list.Add(new R.Target { Feet = at, Up = new float3(0, 1, 0), Skier = true, Trail = trail });
                }
                float late = 0.25f * (float)rng.NextDouble();
                float3 aim = At(starts[0].S + 15f * speed * (now - late), starts[0].Phase) + new float3(0, R.ChestM, 0);
                float3 eye = new float3(0, 0, 0) + math.normalize(new float3(0.3f, 0.7f, -1f)) * dist;
                R.View v = Look(eye, aim, new float2((float)Gauss(), (float)Gauss()) * 7f);
                int got = R.PickTarget(v, list, now, null, out _);
                any += got >= 0 ? 1 : 0;
                right += got == 0 ? 1 : 0;
            }
            float anyShare = any / (float)Trials, rightShare = right / (float)Trials;
            Report.Add($"a hand at speed {speed:F0}, {dist:F0} m away: a skier {anyShare:P0}, the one meant {rightShare:P0}");
            Check(anyShare >= 0.95f, "pick/WP-12", $"speed {speed:F0}, {dist:F0} m: a skier in {anyShare:P0} of the clicks (want 95 %)");
            float want = dist > 200f || speed > 3f ? 0f : speed > 1f ? 0.6f : 0.8f;
            Check(rightShare >= want, "pick/WP-12", $"speed {speed:F0}, {dist:F0} m: the one meant in {rightShare:P0} (want {want:P0})");
        }

        private static void Tilted()
        {
            // a rider on a chair tilted 20 deg about x: the capsule leans; the ray to its torso still hits
            quaternion q = quaternion.RotateX(math.radians(20f));
            var b = new R.Target { Feet = new float3(0, 30, 0), Up = math.mul(q, new float3(0, 1, 0)) };
            float3 torso = b.Feet + math.normalize(b.Up) * 1.6f;
            float3 eye = new float3(40, 20, -40);
            int k = R.PickTarget(Look(eye, torso), new List<R.Target> { b }, 0f, null, out float score);
            Check(k == 0 && score < 0f, "pick/WP-10", $"tilted rider: {k}, {score}");
            // a zero up falls back to world up
            var z = new R.Target { Feet = new float3(0, 0, 0), Up = float3.zero };
            k = R.PickTarget(Look(eye, new float3(0, 0.6f, 0)), new List<R.Target> { z }, 0f, null, out score);
            Check(k == 0 && score < 0f, "pick/WP-10", $"zero up: {k}, {score}");
        }
    }
}
