// The pure part of the world pick: a plain left click with the default tool selects a
// skiing cim, or opens the hub on the trail under the cursor, but only when vanilla selected nothing (vanilla selection always wins).
// - A rider in custody is out of the moving search tree on purpose (keeping 500 there cost 1.4 ms per tick, SPIKE-RESULTS Problem 4),
//   so vanilla's raycast never hits it. This pick runs on a click only: the camera ray against a capsule BodyHeightM x BodyRadiusM
//   standing on each visible rider's composed pose, widened to a screen share far away (PickRadius), never behind the terrain.
// - A trail has no Area and no geometry of the game's (SkiTrail.cs), so vanilla hits only the terrain there (and the default tool does
//   not even ask for the terrain: DefaultToolSystem.InitializeRaycast, 1.7.0f1:798-822). The pick marches the camera ray to the terrain
//   (TerrainHit) and takes the smallest catalog outline holding that point (PickOutline), cat tracks included.
// - Priority (Decide): vanilla's selection, then a cim, then a trail. A click that only closed an open info panel (vanilla clears the
//   selection on an empty click) opens no hub: that click meant "close", not "open the trail".
// Unity.Mathematics only, so tests/LiftBatch proves it (WorldPickTests, WP-1..WP-9). The Game side is SkiWorldPickSystem.cs.
// Engine notes: EngineNotes/SkiWorldPickSystem.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class WorldPickRules
    {
        /// <summary>The cim capsule: feet to head along the pose's up, and its radius (an adult standing in ski boots).</summary>
        public const float BodyHeightM = 1.8f, BodyRadiusM = 0.4f;

        /// <summary>Far away the capsule grows to this share of the half view height (about 5 px at 1080p), vanilla's own lane pick
        /// share (Game.Net/RaycastJobs.cs:793, :813-816, GetMinLaneRadius). A skier 800 m out is 3 px tall; without it no click finds one.</summary>
        public const float ScreenFrac = 0.01f;

        /// <summary>A cim stands on the terrain, so the ray meets the terrain right at its feet: the pick still counts a capsule up to this
        /// far behind the terrain hit along the ray.</summary>
        public const float TerrainSlackM = 1.5f;

        /// <summary>The terrain march: each step is this share of the ray's height over the terrain, between MinStepM and MaxStepM, at
        /// most MaxSteps (then: no hit). A miss at the horizon costs MaxSteps height samples, on a click (or a hover frame) only.</summary>
        public const float StepShare = 0.4f, MinStepM = 2f, MaxStepM = 64f;
        public const int MaxSteps = 2048, RefineSteps = 16;

        /// <summary>What a click does.</summary>
        public enum PickKind : byte { None = 0, Skier = 1, Trail = 2 }

        /// <summary>A click picks only with the default tool in game mode, a fresh press of the left button and the cursor over the
        /// world (not over the hub or any panel: InputManager.controlOverWorld, the default tool's own UIDisable rule,
        /// ToolRaycastSystem.cs:105-112).</summary>
        public static bool ClickQualifies(bool gameMode, bool defaultToolActive, bool pressedThisFrame, bool overWorld) =>
            gameMode && defaultToolActive && pressedThisFrame && overWorld;

        /// <summary>The world hover outline of a trail: only while the hub is open with its piste map drawn (the outline is the piste
        /// map's own hover emphasis), the default tool active and the cursor over the world.</summary>
        public static bool HoverQualifies(bool gameMode, bool defaultToolActive, bool overWorld, bool pisteMapDrawn) =>
            gameMode && defaultToolActive && overWorld && pisteMapDrawn;

        /// <summary>The pick's priority. vanillaSelected: the default tool's own click selected something this frame (it wins).
        /// panelWasOpen: an info panel was open before the click (an empty click closes it: no hub opens). A cim click still selects a cim
        /// then, as a vanilla click on another object moves the panel to it.</summary>
        public static PickKind Decide(bool vanillaSelected, bool skierHit, bool trailHit, bool panelWasOpen)
        {
            if (vanillaSelected)
                return PickKind.None;
            if (skierHit)
                return PickKind.Skier;
            if (trailHit && !panelWasOpen)
                return PickKind.Trail;
            return PickKind.None;
        }

        /// <summary>The capsule radius at this distance from the camera: BodyRadiusM near, ScreenFrac of the half view height far.</summary>
        public static float PickRadius(float distM, float fovTan) => math.max(BodyRadiusM, math.max(0f, distM) * fovTan * ScreenFrac);

        /// <summary>Closest approach of the ray segment o + d·t (t in [0, len], d unit) and the segment [a, b]. t = the ray parameter there,
        /// returns the distance. Ericson, Real-Time Collision Detection 5.1.9 (clamped segment-segment).</summary>
        public static float RaySegment(float3 o, float3 d, float len, float3 a, float3 b, out float t)
        {
            float3 e = b - a;
            float3 r = o - a;
            float ee = math.dot(e, e);
            float de = math.dot(d, e);
            float dr = math.dot(d, r);
            float er = math.dot(e, r);
            float s;   // the parameter on [a, b], 0..1
            if (ee < 1e-8f)
            {
                s = 0f;
                t = math.clamp(-dr, 0f, len);
            }
            else
            {
                float denom = ee - de * de;   // |d| = 1
                t = denom > 1e-8f ? math.clamp((de * er - dr * ee) / denom, 0f, len) : 0f;
                s = math.clamp((t * de + er) / ee, 0f, 1f);
                t = math.clamp(s * de - dr, 0f, len);
                s = math.clamp((t * de + er) / ee, 0f, 1f);
            }
            float3 p = o + d * t, q = a + e * s;
            return math.distance(p, q);
        }

        /// <summary>One cim to test: feet position and up (unit) of its composed pose.</summary>
        public struct Body
        {
            public float3 Feet, Up;
        }

        /// <summary>The cim under the ray: of the capsules the ray passes through (miss within BodyRadiusM), the nearest to the camera;
        /// else of those within the screen tolerance (PickRadius), the smallest miss in tolerances (ties: the nearer). maxT: nothing at or
        /// beyond it counts (the terrain hit + TerrainSlackM). -1 = none.</summary>
        public static int PickBody(float3 o, float3 d, float len, IReadOnlyList<Body> bodies, float fovTan, float maxT, out float tHit)
        {
            tHit = float.PositiveInfinity;
            int exact = -1, loose = -1;
            float exactT = float.PositiveInfinity, looseScore = float.PositiveInfinity, looseT = float.PositiveInfinity;
            float limit = math.min(len, maxT);
            for (int i = 0; i < bodies.Count; i++)
            {
                Body b = bodies[i];
                float3 up = math.lengthsq(b.Up) > 1e-6f ? math.normalize(b.Up) : new float3(0f, 1f, 0f);
                float miss = RaySegment(o, d, len, b.Feet, b.Feet + up * BodyHeightM, out float t);
                if (t > limit)
                    continue;
                if (miss <= BodyRadiusM)
                {
                    if (t < exactT)
                    {
                        exactT = t;
                        exact = i;
                    }
                    continue;
                }
                float tol = PickRadius(t, fovTan);
                if (miss > tol)
                    continue;
                float score = miss / tol;
                if (score < looseScore - 1e-4f || (math.abs(score - looseScore) <= 1e-4f && t < looseT))
                {
                    looseScore = score;
                    looseT = t;
                    loose = i;
                }
            }
            if (exact >= 0)
            {
                tHit = exactT;
                return exact;
            }
            if (loose >= 0)
                tHit = looseT;
            return loose;
        }

        /// <summary>The first terrain point on the ray o + d·t (d unit, t in [0, len]): a march in steps of StepShare of the height over the
        /// terrain (MinStepM..MaxStepM), then RefineSteps bisections. A start under the terrain is a hit at 0. False past len or
        /// MaxSteps.</summary>
        public static bool TerrainHit(float3 o, float3 d, float len, Func<float2, float> heightAt, out float t, out int samples)
        {
            samples = 1;
            float prev = 0f;
            float gap = o.y - heightAt(o.xz);
            t = 0f;
            if (gap <= 0f)
                return true;
            for (int i = 0; i < MaxSteps; i++)
            {
                float step = math.clamp(gap * StepShare, MinStepM, MaxStepM);
                float next = math.min(len, prev + step);
                float3 p = o + d * next;
                gap = p.y - heightAt(p.xz);
                samples++;
                if (gap <= 0f)
                {
                    float lo = prev, hi = next;
                    for (int k = 0; k < RefineSteps; k++)
                    {
                        float mid = 0.5f * (lo + hi);
                        float3 m = o + d * mid;
                        samples++;
                        if (m.y - heightAt(m.xz) <= 0f)
                            hi = mid;
                        else
                            lo = mid;
                    }
                    t = hi;
                    return true;
                }
                if (next >= len)
                    return false;
                prev = next;
            }
            return false;
        }

        /// <summary>|area| of a ring (shoelace), m².</summary>
        public static float RingArea(float2[] ring)
        {
            if (ring == null || ring.Length < 3)
                return 0f;
            double a = 0;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                a += (double)ring[j].x * ring[i].y - (double)ring[i].x * ring[j].y;
            return (float)math.abs(a * 0.5);
        }

        /// <summary>Even-odd point in ring (the carrier's InsidePolygon rule), after a bounds test.</summary>
        public static bool Inside(float2 p, float2[] ring)
        {
            if (ring == null || ring.Length < 3)
                return false;
            float2 lo = ring[0], hi = ring[0];
            for (int i = 1; i < ring.Length; i++)
            {
                lo = math.min(lo, ring[i]);
                hi = math.max(hi, ring[i]);
            }
            if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y)
                return false;
            bool inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float2 a = ring[i], b = ring[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>The ring holding p with the smallest area (a cat track across a wide piste, a trail inside a bowl: the narrower one is
        /// the one the player aimed at). Ties: the first. -1 = none.</summary>
        public static int PickOutline(float2 p, IReadOnlyList<float2[]> rings, out float areaM2)
        {
            areaM2 = float.PositiveInfinity;
            int best = -1;
            for (int i = 0; i < rings.Count; i++)
            {
                if (!Inside(p, rings[i]))
                    continue;
                float a = RingArea(rings[i]);
                if (a < areaM2)
                {
                    areaM2 = a;
                    best = i;
                }
            }
            if (best < 0)
                areaM2 = 0f;
            return best;
        }
    }
}
