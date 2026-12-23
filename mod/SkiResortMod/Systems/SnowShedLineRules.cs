// The line of a snow shed: its height over a road, track or path, and its ends at a bend. Pure (Unity.Mathematics), linked into
// tests/ResortBatch (SH-12..SH-14). SnowShedCourseSystem applies the height to a shed being drawn, SnowShedMiterSystem the ends,
// SnowShedSystem the pose of a portal at a joint.
// Engine notes: EngineNotes/SnowShedSystem.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A cubic curve (the four points of Colossal.Mathematics.Bezier4x3, which the host tests cannot load).</summary>
    public struct ShedCubic
    {
        public float3 A, B, C, D;

        public ShedCubic(float3 a, float3 b, float3 c, float3 d)
        {
            A = a;
            B = b;
            C = c;
            D = d;
        }

        public static ShedCubic Straight(float3 a, float3 d) => new ShedCubic(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d);

        public float3 At(float t)
        {
            float s = 1f - t;
            return A * (s * s * s) + B * (3f * s * s * t) + C * (3f * s * t * t) + D * (t * t * t);
        }

        public float3 Tangent(float t)
        {
            float s = 1f - t;
            return (B - A) * (3f * s * s) + (C - B) * (6f * s * t) + (D - C) * (3f * t * t);
        }

        /// <summary>The part from <paramref name="t0"/> to <paramref name="t1"/>. An end at 0 or 1 is the curve's own end, exactly.</summary>
        public ShedCubic Cut(float t0, float t1)
        {
            float3 a = t0 <= 0f ? A : At(t0), d = t1 >= 1f ? D : At(t1);
            float k = (t1 - t0) / 3f;
            return new ShedCubic(a, a + Tangent(t0) * k, d - Tangent(t1) * k, d);
        }

        public ShedCubic Inverted() => new ShedCubic(D, C, B, A);
    }

    /// <summary>A road, track or path a shed can stand over: its center line (points every SnowShedRules.SpineStepM, both ends included)
    /// and its half width.</summary>
    public sealed class ShedHost
    {
        public float3[] Line;
        public float Half;
    }

    /// <summary>One edge of a shed being drawn. A fixed end is a node that stands already: it keeps its height.</summary>
    public struct ShedCourse
    {
        public ShedCubic Curve;
        public bool FixedStart, FixedEnd;
    }

    /// <summary>Where a portal stands at a joint.</summary>
    public struct ShedPose
    {
        public float3 Position;
        public quaternion Rotation;
    }

    public static class SnowShedLineRules
    {
        // ---------------------------------------------------------------------------------------------------------------- the height

        /// <summary>The shed's line may leave the host's surface by this much beside its edge and past its end.</summary>
        public const float SideSlackM = 2f, EndSlackM = 4f;
        /// <summary>A host counts only where it runs along the shed: the angle between the two is under 35 degrees.</summary>
        public const float AlongCos = 0.82f;
        /// <summary>Hosts within this height of the best one count as the same level: the nearest in plan wins (two edges at their node).</summary>
        public const float LevelM = 3f;
        /// <summary>With no host at either end, a host must run under this share of the edge.</summary>
        public const float HostShareMin = 0.5f;
        /// <summary>An edge is cut at a host node where one curve would leave the host's surface by more than this.</summary>
        public const float FitM = 0.15f;
        public const float PieceMinM = 8f;
        private const int PiecesMax = 8;
        /// <summary>The least elevation of a shed laid on a host.</summary>
        public const float LaidM = 0.01f;

        /// <summary>The elevation the game stores for a node or an edge, from its height over the terrain on both sides. The game drops
        /// everything under <paramref name="limit"/>, and lays an edge or a node with elevation 0 on the terrain again. So a part on a host
        /// (<paramref name="laid"/>) keeps its real height, at least LaidM. Under the limit it chooses the same piece as 0.</summary>
        public static float2 Elevation(float2 height, float limit, bool laid) =>
            laid ? math.max(height, LaidM) : math.select(default, height, height >= limit);

        /// <summary>The surface of the host under a point: of all hosts that run along <paramref name="dir"/> there, the level nearest to the
        /// height the player set (<paramref name="p"/>.y), whatever the distance.</summary>
        public static bool HostAt(float3 p, float2 dir, IReadOnlyList<ShedHost> hosts, out float y, out int host)
        {
            y = 0f;
            host = -1;
            dir = math.normalizesafe(dir);
            float bestDy = float.PositiveInfinity;
            for (int i = 0; i < hosts.Count; i++)
                if (Under(p, dir, hosts[i], out float hy, out _))
                    bestDy = math.min(bestDy, math.abs(hy - p.y));
            float bestSide = float.PositiveInfinity;
            for (int i = 0; i < hosts.Count; i++)
            {
                if (!Under(p, dir, hosts[i], out float hy, out float side) || math.abs(hy - p.y) > bestDy + LevelM || side >= bestSide)
                    continue;
                bestSide = side;
                y = hy;
                host = i;
            }
            return host >= 0;
        }

        private static bool Under(float3 p, float2 dir, ShedHost h, out float y, out float side)
        {
            y = 0f;
            side = float.PositiveInfinity;
            float3[] line = h.Line;
            if (line == null || line.Length < 2)
                return false;
            float best = float.PositiveInfinity, over = 0f;
            float2 along = default;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                float2 a = line[i].xz, ab = line[i + 1].xz - a;
                float len2 = math.lengthsq(ab);
                if (len2 < 1e-8f)
                    continue;
                float raw = math.dot(p.xz - a, ab) / len2, t = math.saturate(raw);
                float d2 = math.lengthsq(p.xz - a - ab * t);
                if (d2 >= best)
                    continue;
                best = d2;
                y = math.lerp(line[i].y, line[i + 1].y, t);
                along = ab / math.sqrt(len2);
                over = math.abs(raw - t) * math.sqrt(len2);
            }
            side = math.sqrt(best);
            // past the end the plan distance holds the overshoot too: judge the two apart
            float beside = math.sqrt(math.max(0f, best - over * over));
            return beside <= h.Half + SideSlackM && over <= EndSlackM && math.abs(math.dot(along, dir)) >= AlongCos;
        }

        /// <summary>The height of a node of the shed: the host's, else the player's own (unchanged).</summary>
        public static bool NodeHeight(float3 p, float2 dir, IReadOnlyList<ShedHost> hosts, out float y)
        {
            if (HostAt(p, dir, hosts, out y, out _))
                return true;
            y = p.y;
            return false;
        }

        /// <summary>One shed edge laid on its host. <paramref name="pieces"/> gets the edge, cut at host nodes where one curve cannot follow
        /// the host. False (and no piece) with no host under it: the edge stays as the game made it. The heights of the two ends must be
        /// set already (NodeHeight), <paramref name="startOn"/> and <paramref name="endOn"/> say whether a host gave them.
        /// <paramref name="standing"/>: both ends are standing nodes, the edge stays one piece.</summary>
        public static bool Follow(ShedCubic c, bool startOn, bool endOn, bool standing, IReadOnlyList<ShedHost> hosts, List<ShedCubic> pieces)
        {
            pieces.Clear();
            if (hosts == null || hosts.Count == 0)
                return false;
            float len = PlanLength(c);
            int n = SnowShedRules.SpineSamples(len);
            if (len < 0.5f)
                return false;
            var y = new float[n];
            var on = new bool[n];
            var used = new HashSet<int>();
            int count = 0;
            // the search height runs from end to end, so a host's own level is found along the whole edge
            for (int i = 1; i + 1 < n; i++)
            {
                float t = i / (float)(n - 1);
                float3 p = c.At(t);
                p.y = startOn || endOn || standing ? math.lerp(c.A.y, c.D.y, t) : p.y;
                on[i] = HostAt(p, c.Tangent(t).xz, hosts, out y[i], out int h);
                if (!on[i])
                    continue;
                used.Add(h);
                count++;
            }
            if (count == 0 ? !(startOn || endOn) : !(startOn || endOn) && count < HostShareMin * (n - 2))
                return false;
            y[0] = c.A.y;
            y[n - 1] = c.D.y;
            on[0] = on[n - 1] = true;
            for (int i = 1, from = 0; i < n; i++)
            {
                if (!on[i])
                    continue;
                for (int k = from + 1; k < i; k++)
                    y[k] = math.lerp(y[from], y[i], (k - from) / (float)(i - from));
                from = i;
            }
            var cuts = new List<float2>();   // host nodes under the edge: (t, height)
            foreach (int h in used)
            {
                if (standing)
                    break;   // the game refuses a second edge between two nodes: it compares whole courses
                float3[] line = hosts[h].Line;
                AddCut(c, line[0], hosts[h].Half, cuts);
                AddCut(c, line[line.Length - 1], hosts[h].Half, cuts);
            }
            Fit(c, 0f, 1f, len, y, cuts, pieces);
            return true;
        }

        private static float PlanLength(ShedCubic c)
        {
            float len = 0f;
            float2 last = c.A.xz;
            for (int i = 1; i <= 16; i++)
            {
                float2 p = c.At(i / 16f).xz;
                len += math.distance(last, p);
                last = p;
            }
            return len;
        }

        private static void AddCut(ShedCubic c, float3 node, float half, List<float2> cuts)
        {
            float best = float.PositiveInfinity, at = 0f;
            for (int i = 0; i <= 64; i++)
            {
                float d = math.distancesq(c.At(i / 64f).xz, node.xz);
                if (d < best)
                {
                    best = d;
                    at = i / 64f;
                }
            }
            for (float step = 1f / 128f; step > 1e-5f; step *= 0.5f)
                foreach (float t in new[] { at - step, at + step })
                {
                    if (t < 0f || t > 1f)
                        continue;
                    float d = math.distancesq(c.At(t).xz, node.xz);
                    if (d < best)
                    {
                        best = d;
                        at = t;
                    }
                }
            if (at <= 0f || at >= 1f || best > (half + SideSlackM) * (half + SideSlackM))
                return;
            foreach (float2 q in cuts)
                if (math.abs(q.x - at) < 1e-3f)
                    return;
            cuts.Add(new float2(at, node.y));
        }

        private static float Sample(float[] y, float t)
        {
            float f = math.saturate(t) * (y.Length - 1);
            int i = math.min((int)f, y.Length - 2);
            return math.lerp(y[i], y[i + 1], f - i);
        }

        /// <summary>One curve over t0..t1, or two at the host node nearest to its worst point. A host node close to an end is cut PieceMinM from
        /// that end: the bend then lies in a short piece, whose curve can follow it.</summary>
        private static void Fit(ShedCubic c, float t0, float t1, float len, float[] y, List<float2> cuts, List<ShedCubic> pieces)
        {
            ShedCubic part = c.Cut(t0, t1);
            part.A.y = HeightAt(t0, y, cuts);
            part.D.y = HeightAt(t1, y, cuts);
            // the curve through the host's height at one and two thirds
            float y1 = Sample(y, math.lerp(t0, t1, 1f / 3f)), y2 = Sample(y, math.lerp(t0, t1, 2f / 3f));
            float r1 = y1 - (part.A.y * 8f + part.D.y) / 27f, r2 = y2 - (part.A.y + part.D.y * 8f) / 27f;
            part.B.y = 3f * r1 - 1.5f * r2;
            part.C.y = 3f * r2 - 1.5f * r1;
            float worst = 0f, at = 0f;
            for (int i = 1; i < 32; i++)
            {
                float t = math.lerp(t0, t1, i / 32f), off = math.abs(part.At(i / 32f).y - Sample(y, t));
                if (off > worst)
                {
                    worst = off;
                    at = t;
                }
            }
            float cut = -1f, near = float.PositiveInfinity;
            float least = PieceMinM / len;
            if (worst > FitM && pieces.Count < PiecesMax && t1 - t0 >= 2f * least)
                foreach (float2 q in cuts)
                    if (q.x > t0 && q.x < t1 && math.abs(q.x - at) < near)
                    {
                        near = math.abs(q.x - at);
                        cut = math.clamp(q.x, t0 + least, t1 - least);
                    }
            if (cut < 0f)
            {
                pieces.Add(part);
                return;
            }
            Fit(c, t0, cut, len, y, cuts, pieces);
            Fit(c, cut, t1, len, y, cuts, pieces);
        }

        private static float HeightAt(float t, float[] y, List<float2> cuts)
        {
            foreach (float2 q in cuts)
                if (q.x == t)
                    return q.y;
            return Sample(y, t);
        }

        // ---------------------------------------------------------------------------------------------------------------- the bend

        /// <summary>No miter over this bend (120 degrees between the two directions): the corner would run away.</summary>
        public const float MiterCosMin = 0.5f;
        /// <summary>The part of a half edge a corner may give up or gain.</summary>
        public const float MiterShareMax = 0.6f;

        /// <summary>Moves one corner of a shed end along its edge onto the plane that halves the bend, so the two shed ends meet there.
        /// <paramref name="side"/>: the left or right line of the half edge at the node, starting at the node. <paramref name="into"/> and
        /// <paramref name="other"/>: the directions from the node into this edge and into the next one, flat, length 1. Returns the way
        /// moved (plus: into the edge, on the inside of the bend). A corner on the plane stays, so a second call changes nothing.</summary>
        public static float Miter(ref ShedCubic side, float3 node, float2 into, float2 other)
        {
            float2 n = math.normalizesafe(into - other);
            float cos = math.dot(into, n);
            if (!(cos >= MiterCosMin))
                return 0f;
            float move = -math.dot(side.A.xz - node.xz, n) / cos;
            float most = MiterShareMax * math.distance(side.A.xz, side.D.xz);
            move = math.clamp(move, -most, most);
            if (math.abs(move) < 0.005f)
                return 0f;
            float3 corner = side.A;
            corner.xz += into * move;
            if (move > 0f)
            {
                side = side.Cut(AlongPlan(side, move), 1f);
                side.A = corner;
            }
            else
            {
                float run = math.distance(side.A.xz, side.B.xz);
                float slope = run > 1e-3f ? (side.B.y - side.A.y) / run : 0f;
                side.B.xz += into * (move * 2f / 3f);
                side.B.y += slope * move * 2f / 3f;
                side.A = corner;
            }
            return move;
        }

        private static float AlongPlan(ShedCubic c, float dist)
        {
            float2 last = c.A.xz;
            float gone = 0f;
            for (int i = 1; i <= 64; i++)
            {
                float2 p = c.At(i / 64f).xz;
                float step = math.distance(last, p);
                if (gone + step >= dist)
                    return (i - 1 + (dist - gone) / math.max(step, 1e-6f)) / 64f;
                gone += step;
                last = p;
            }
            return 1f;
        }

        // ---------------------------------------------------------------------------------------------------------------- the joint portals

        /// <summary>The generator's numbers a portal's pose needs (assets/blender/snow_shed.py COPE, snow_shed_net.py CLEAR and TROUGH_TOP):
        /// the wing wall's upstand over the roof, the pivot height of the tilt, the lowest visible point of the wall.</summary>
        public const float CopeM = 0.3f, PivotM = 7f, FootM = -0.25f;
        private const float HideM = 0.02f;
        /// <summary>The deck portal goes down by at most this much.</summary>
        public const float DeckDropMaxM = 0.1f;

        /// <summary>The pose of a portal at a joint of two shed edges. The ground portal stands on the plane that halves the bend, so its
        /// wing wall holds the cut end of the earth wedge. The wing reaches <paramref name="c"/>.WallM into the next shed and would stand
        /// CopeM over that shed's roof. So the portal tilts about the valley beam until the wing's top lies under the roof, and moves toward
        /// the wall until its road face lies inside the next shed's wall. The deck portal keeps its own direction and only goes down by what
        /// its roof end would show.</summary>
        /// <param name="outward">out of the portal's own edge, flat, length 1</param>
        /// <param name="next">from the node into the next edge, flat, length 1</param>
        /// <param name="nextGrade">the next edge's rise per meter away from the node</param>
        public static ShedPose JointPose(ShedPortal portal, float3 node, float3 outward, float3 next, float nextGrade, bool wallRight, ShedClass c)
        {
            float3 up = math.up();
            var pose = new ShedPose { Position = node, Rotation = quaternion.LookRotationSafe(outward, up) };
            float cosBend = math.clamp(math.dot(outward, next), -1f, 1f);
            float2 high = c.Roof[c.Roof.Length - 1], low = c.Roof[0];
            float roofSlope = (high.y - low.y) / (high.x - low.x);
            if (portal == ShedPortal.Deck)
            {
                pose.Position.y -= math.min(DeckDropMaxM, c.WallBackM * (1f - cosBend) * roofSlope);
                return pose;
            }
            float cosHalf = math.sqrt(math.max(0f, (1f + cosBend) * 0.5f));
            if (cosHalf < MiterCosMin)
            {
                cosHalf = 1f;   // the ends stay square there, and so does the portal
                next = outward;
            }
            float3 face = math.normalizesafe(outward + next, outward);
            float3 toWall = math.cross(up, face) * (wallRight ? 1f : -1f);
            float sinHalf = math.max(0f, math.dot(next, toWall));   // only a bend toward the wall leaves the wing on the road side
            // on the plane the next shed's cross-section is stretched by the bend: its roof is lower there, its wall further out
            float drop = CopeM + HideM + c.WallM * math.max(0f, -nextGrade) + (c.WallBackM * (1f - cosHalf) + c.WallM * sinHalf) * roofSlope;
            float tilt = drop / (c.WallFaceM + c.ValleyM);
            float shift = (PivotM - FootM) * tilt + (c.WallM * sinHalf + c.WallFaceM * (1f - cosHalf)) / cosHalf + SnowShedRules.JointShiftM;
            quaternion roll = quaternion.AxisAngle(face, wallRight ? -tilt : tilt);
            float3 pivot = toWall * -c.ValleyM + up * PivotM;
            pose.Position = node + toWall * shift + pivot - math.rotate(roll, pivot);
            pose.Rotation = math.mul(roll, quaternion.LookRotationSafe(face, up));
            return pose;
        }
    }
}
