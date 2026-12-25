// The pure part of the world pick: a plain left click with the default tool selects a skier or rider, or opens the hub on the trail under
// the cursor, but only when vanilla selected nothing (vanilla selection always wins).
// Vanilla's raycast never hits a custody rider (out of the moving search tree on purpose) or a trail (no Area, no geometry): click only.
// Priority (Decide): vanilla's selection, then a cim, then a trail. A click that only closed an open info panel opens no hub.
// Unity.Mathematics only, so tests/LiftBatch proves it (WorldPickTests, WP-*). The Game side is SkiWorldPickSystem.cs.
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

        /// <summary>1 px at 1080p, in half view heights: every distance on the screen is in this unit, so it scales with the resolution.</summary>
        public const float Px = 1f / 540f;

        /// <summary>How far beside a skier on the move a click still takes it, and beside anyone who stands or sits on a lift (dense lines
        /// stay exact).</summary>
        public const float SkierRadius = 22f * Px, RiderRadius = 12f * Px;

        /// <summary>Far away the radius shrinks: full while the body is FullBody tall on the screen, FarRadius at FarBody and below. The
        /// trails stay clickable in a view of the whole mountain.</summary>
        public const float FullBody = 6f * Px, FarBody = 2f * Px, FarRadius = 5f * Px;

        /// <summary>The hand is late or early: a skier counts from where it was TrailS ago to where it will be in LeadS (real seconds, so a
        /// faster game has a longer path). At the same distance the younger place wins (AgeCost).</summary>
        public const float TrailS = 0.35f, LeadS = 0.1f, AgeCost = 3f * Px;

        /// <summary>The sight line to a cim's chest may meet the ground up to this far before it.</summary>
        public const float TerrainSlackM = 1.5f;

        /// <summary>The chest: the point of the sight line.</summary>
        public const float ChestM = 1.3f;

        /// <summary>The best cims asked for a free sight line per click, at most.</summary>
        public const int SightTries = 8;

        /// <summary>The terrain march: each step is this share of the ray's height over the terrain, between MinStepM and MaxStepM, at
        /// most MaxSteps (then: no hit). A miss at the horizon costs MaxSteps height samples, on a click (or a hover frame) only.</summary>
        public const float StepShare = 0.4f, MinStepM = 2f, MaxStepM = 64f;
        public const int MaxSteps = 2048, RefineSteps = 16;

        /// <summary>What a click does.</summary>
        public enum PickKind : byte { None = 0, Skier = 1, Trail = 2 }

        /// <summary>A click picks only with the default tool in game mode, a fresh press of the left button and the cursor over the
        /// world (not over the hub or any panel: InputManager.controlOverWorld, the default tool's own UIDisable rule,
        /// ToolRaycastSystem.cs:105-112). toolInputOpen: the game lets its own tools read the mouse (not in photo mode, not behind a panel
        /// that covers the city).</summary>
        public static bool ClickQualifies(bool gameMode, bool defaultToolActive, bool pressedThisFrame, bool overWorld, bool toolInputOpen) =>
            gameMode && defaultToolActive && pressedThisFrame && overWorld && toolInputOpen;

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

        /// <summary>The last places of a skier, one per StepS of real time (SkiCarrierSystem's move job). At is real seconds.</summary>
        public struct PickTrail
        {
            public const float StepS = 0.1f;
            public float3 P0, P1, P2, P3;     // P0 = the newest
            public float T0, T1, T2, T3;
            public byte Count;

            public void Push(float3 at, float now)
            {
                if (Count > 0 && now >= T0 && now - T0 < StepS)
                    return;
                if (now < T0)
                    Count = 0;   // another clock: a load
                P3 = P2; T3 = T2;
                P2 = P1; T2 = T1;
                P1 = P0; T1 = T0;
                P0 = at; T0 = now;
                if (Count < 4)
                    Count++;
            }

            public bool Get(int i, out float3 at, out float t)
            {
                at = i == 0 ? P0 : i == 1 ? P1 : i == 2 ? P2 : P3;
                t = i == 0 ? T0 : i == 1 ? T1 : i == 2 ? T2 : T3;
                return i < Count;
            }
        }

        /// <summary>One cim to test: its drawn pose now, and for a skier on the move its last places.</summary>
        public struct Target
        {
            public float3 Feet, Up;
            public bool Skier;
            public PickTrail Trail;
        }

        /// <summary>The camera and the cursor. Screen points are in half view heights from the middle, y up.</summary>
        public struct View
        {
            public float3 Eye, Right, Up, Forward;
            public float FovTan;
            public float2 Cursor;

            /// <summary>False when the point is behind the camera.</summary>
            public bool Project(float3 p, out float2 at, out float depth)
            {
                float3 d = p - Eye;
                depth = math.dot(d, Forward);
                at = default;
                if (depth < 0.5f || FovTan <= 0f)
                    return false;
                at = new float2(math.dot(d, Right), math.dot(d, Up)) / (depth * FovTan);
                return true;
            }
        }

        /// <summary>The click radius for a body this tall on the screen.</summary>
        public static float PickRadius(bool skier, float bodyTall)
        {
            float full = skier ? SkierRadius : RiderRadius;
            return math.lerp(math.min(FarRadius, full), full, math.saturate((bodyTall - FarBody) / (FullBody - FarBody)));
        }

        /// <summary>Distance of p from the segment [a, b].</summary>
        public static float SegmentDistance(float2 p, float2 a, float2 b, out float share)
        {
            float2 e = b - a;
            float ee = math.lengthsq(e);
            share = ee < 1e-12f ? 0f : math.saturate(math.dot(p - a, e) / ee);
            return math.distance(p, a + e * share);
        }

        /// <summary>How well the cursor meets this cim: 0 or less = on the body as drawn (the nearer to the camera, the lower), else the
        /// distance on the screen plus the age cost. +infinity = out of reach.</summary>
        public static float Score(in View view, in Target target, float now)
        {
            if (!view.Project(target.Feet, out float2 feet, out float depth))
                return float.PositiveInfinity;
            float3 up = (math.lengthsq(target.Up) > 1e-6f ? math.normalize(target.Up) : new float3(0f, 1f, 0f)) * BodyHeightM;
            float scale = 1f / (depth * view.FovTan);
            float radius = PickRadius(target.Skier, BodyHeightM * scale);
            if (!view.Project(target.Feet + up, out float2 head, out _))
                return float.PositiveInfinity;
            float d = SegmentDistance(view.Cursor, feet, head, out _);
            if (d <= BodyRadiusM * scale)
                return -1f / depth;
            float best = d <= radius ? d : float.PositiveInfinity;
            if (!target.Skier || target.Trail.Count == 0)
                return best;
            // the path: from the lead through now to the oldest place that is young enough
            float3 at = target.Feet;
            float t = now;
            if (target.Trail.Get(0, out float3 p0, out float t0))
            {
                // the newest place may be of this very moment: the speed comes from the first one with some time behind it
                for (int i = 1; now - t0 < 0.03f && target.Trail.Get(i, out float3 pi, out float ti); i++)
                {
                    p0 = pi;
                    t0 = ti;
                }
                float dt = now - t0;
                if (dt >= 0.03f && dt <= TrailS)
                {
                    float3 lead = at + (at - p0) * (LeadS / dt);
                    PathPiece(view, at, lead, up, 0f, 0f, radius, ref best);
                }
            }
            for (int i = 0; target.Trail.Get(i, out float3 pi, out float ti); i++)
            {
                if (now - ti > TrailS)
                    break;
                PathPiece(view, at, pi, up, now - t, now - ti, radius, ref best);
                at = pi;
                t = ti;
            }
            return best;
        }

        private static void PathPiece(in View view, float3 a, float3 b, float3 up, float ageA, float ageB, float radius, ref float best)
        {
            for (int h = 0; h <= 2; h++)   // feet, hips, head
            {
                float3 lift = up * (0.5f * h);
                if (!view.Project(a + lift, out float2 pa, out _) || !view.Project(b + lift, out float2 pb, out _))
                    return;
                float d = SegmentDistance(view.Cursor, pa, pb, out float share);
                if (d <= radius)
                    best = math.min(best, d + AgeCost * math.lerp(ageA, ageB, share) / TrailS);
            }
        }

        /// <summary>The cim a click means: the best score with a free sight line (seen: its chest, as a world point). At most SightTries are
        /// asked. -1 = none.</summary>
        public static int PickTarget(in View view, IReadOnlyList<Target> targets, float now, Func<float3, bool> seen, out float score)
        {
            score = float.PositiveInfinity;
            var hits = new List<(float Score, int Index)>();
            for (int i = 0; i < targets.Count; i++)
            {
                float s = Score(view, targets[i], now);
                if (!float.IsPositiveInfinity(s))
                    hits.Add((s, i));
            }
            hits.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : a.Index.CompareTo(b.Index));
            for (int k = 0; k < hits.Count && k < SightTries; k++)
            {
                Target t = targets[hits[k].Index];
                float3 up = math.lengthsq(t.Up) > 1e-6f ? math.normalize(t.Up) : new float3(0f, 1f, 0f);
                if (seen != null && !seen(t.Feet + up * ChestM))
                    continue;
                score = hits[k].Score;
                return hits[k].Index;
            }
            return -1;
        }

        /// <summary>No hill between the eye and the point.</summary>
        public static bool Seen(float3 eye, float3 point, Func<float2, float> heightAt)
        {
            float len = math.distance(eye, point);
            if (len < TerrainSlackM * 2f)
                return true;
            return !TerrainHit(eye, (point - eye) / len, len - TerrainSlackM, heightAt, out _, out _);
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

        /// <summary>RingMath.Inside after a bounds test (a pick tests every ring).</summary>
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
            return RingMath.Inside(ring, p);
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
