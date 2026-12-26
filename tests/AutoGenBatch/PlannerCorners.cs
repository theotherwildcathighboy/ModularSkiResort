// The corners of the planner's trails, as a player sees them on the built trail (RunsFirstRealizer.Smooth.cs smooths the lines).
// - CornerGate: every planned trail after the snap and the join of its ends, on each region PlannerLooseEnds builds. A corner is a turn of
//   CornerMaxDeg or more between two 10 m legs that is no part of a real bend (the trail turns BendDeg or more over 50 m, or before the
//   rounding BackDeg or more within them: a switchback) and has no end of another trail on it (a junction holds the line there).
// - SmoothLineTests: the rule alone (a staircase, a blocked side, a cliff side, a piste's corner), and a staircase through the realizer.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        private const float CornerMaxDeg = 45f, BendDeg = 80f, BackDeg = 110f, JunctionM = 15f;

        /// <summary>The corners of one line: where (m along it) and how sharp. <paramref name="turned"/>: all its turning in degrees.</summary>
        internal static List<(float At, float2 P, float Deg)> CornersOf(float2[] line, out float turned, float2[] before = null)
        {
            var found = new List<(float, float2, float)>();
            turned = 0f;
            float2[] p = LineSmoothRules.Even(line, 2f);
            if (p == null || p.Length < 12)
                return found;
            const int leg = 5, half = 12;
            var sum = new float[p.Length];   // the turning up to each 2 m sample, with its sign
            for (int i = 1; i + 1 < p.Length; i++)
            {
                float d = Turn(p[i] - p[i - 1], p[i + 1] - p[i]);
                sum[i] = sum[i - 1] + d;
                turned += Math.Abs(d);
            }
            sum[p.Length - 1] = sum[p.Length - 2];
            int best = -1;
            float most = 0f;
            for (int i = leg; i + leg < p.Length; i++)
            {
                float d = Math.Abs(Turn(p[i] - p[i - leg], p[i + leg] - p[i]));
                float bend = Math.Abs(sum[Math.Min(p.Length - 1, i + half)] - sum[Math.Max(0, i - half)]);
                bool corner = d >= CornerMaxDeg && bend < BendDeg && !TurnsBack(before ?? line, p[i]);
                if (corner && d > most)
                {
                    most = d;
                    best = i;
                }
                if (best >= 0 && (!corner || i + leg + 1 == p.Length))
                {
                    found.Add((best * 2f, p[best], most));
                    best = -1;
                    most = 0f;
                }
            }
            return found;
        }

        /// <summary>Does the line turn BackDeg or more in one direction within 25 m of its place nearest to <paramref name="at"/>?</summary>
        private static bool TurnsBack(float2[] line, float2 at)
        {
            float2[] p = LineSmoothRules.Even(line, 2f);
            int near = 0;
            for (int i = 1; i < p.Length; i++)
                if (math.distance(p[i], at) < math.distance(p[near], at))
                    near = i;
            float sum = 0f, low = 0f, high = 0f, most = 0f;
            for (int i = Math.Max(1, near - 12); i <= Math.Min(p.Length - 2, near + 12); i++)
            {
                sum += Turn(p[i] - p[i - 1], p[i + 1] - p[i]);
                low = Math.Min(low, sum);
                high = Math.Max(high, sum);
                most = Math.Max(most, Math.Max(sum - low, high - sum));
            }
            return most >= BackDeg;
        }

        private static float Turn(float2 a, float2 b) => math.degrees(math.atan2(a.x * b.y - a.y * b.x, math.dot(a, b)));

        internal static string CornerLine(List<TrailShape> shapes, List<byte> kinds, List<TrailShape> live, out List<string> corners, List<TrailShape> before = null)
        {
            var ends = shapes.Concat(live).Select((s, i) => (S: s, I: i)).Where(x => x.S != null).SelectMany(x => new[] { (P: x.S.Pos[0], x.I), (P: x.S.Pos[x.S.Count - 1], x.I) }).ToList();
            int junctions = 0;
            corners = new List<string>();
            var turned = new float[2];
            var length = new float[2];
            var with = new int[2];
            var count = new int[2];
            for (int i = 0; i < shapes.Count; i++)
            {
                if (shapes[i] == null)
                    continue;
                int k = kinds[i] == TrailRules.TrailCatTrack ? 0 : 1;
                var found = CornersOf(shapes[i].Pos, out float t, before?[i]?.Pos);
                int all = found.Count;
                found.RemoveAll(c => ends.Any(e => e.I != i && math.distance(e.P, c.P) < JunctionM && TrailRules.DistanceToSpine(shapes[i], e.P, out _, out _) <= TrailEditRules.HoldM));
                junctions += all - found.Count;
                float len = TrailRules.LengthM(shapes[i]);
                turned[k] += t;
                length[k] += len;
                count[k]++;
                with[k] += found.Count > 0 ? 1 : 0;
                foreach (var c in found)
                    corners.Add($"{(k == 0 ? "track" : "trail")} {i} {c.Deg:F0} degrees at {c.At:F0}/{len:F0} m ({c.P.x:F0}, {c.P.y:F0})");
            }
            return $"corners: {with[0]} of {count[0]} cat tracks and {with[1]} of {count[1]} trails have one ({junctions} more at a junction), turning per 100 m {100f * turned[0] / Math.Max(1f, length[0]):F0} and " +
                   $"{100f * turned[1] / Math.Max(1f, length[1]):F0} degrees";
        }

        /// <summary>The same measure on the planner's own lines, before the realizer.</summary>
        internal static string PlanCornerLine(RunsFirstResult plan)
        {
            string Of(IEnumerable<List<float2>> lines)
            {
                int n = 0, with = 0;
                float turned = 0f, len = 0f;
                foreach (List<float2> l in lines.Where(x => x != null && x.Count >= 2))
                {
                    with += CornersOf(l.ToArray(), out float t).Count > 0 ? 1 : 0;
                    turned += t;
                    len += Enumerable.Range(1, l.Count - 1).Sum(i => math.distance(l[i - 1], l[i]));
                    n++;
                }
                return $"{with} of {n} have a corner, turning per 100 m {100f * turned / Math.Max(1f, len):F0} degrees";
            }
            return $"planner's lines: connectors {Of(plan.Connectors)}; runs {Of(plan.Runs.Select(r => r.Pts))}";
        }

        private static void CornerGate(string where, List<TrailShape> shapes, List<byte> kinds, List<TrailShape> live, List<TrailShape> before)
        {
            string line = CornerLine(shapes, kinds, live, out List<string> corners, before);
            Console.WriteLine($"REPORT {where} -> {line}{string.Concat(corners.Select(c => "\n  " + c))}");
            Check(corners.Count == 0, where + " -> corners", $"{corners.Count} corner(s) of {CornerMaxDeg:F0} degrees or more, first: {corners.FirstOrDefault()}");
        }

        /// <summary>A path on the planner's 14 m grid: two cells across, one up, over and over.</summary>
        private static List<float2> Stairs(float x, float z, int steps)
        {
            var l = new List<float2> { new float2(x, z) };
            for (int i = 0; i < steps; i++)
                l.Add(l[l.Count - 1] + (i % 3 == 2 ? new float2(0f, 14f) : new float2(14f, 0f)));
            return l;
        }

        private static void SmoothLineTests()
        {
            const string w = "Smooth line";
            float2[] stairs = LineSmoothRules.Even(Stairs(0f, 0f, 45), LineSmoothRules.SampleM);
            Func<float2, byte> free = p => 0;
            Func<float2, float> gentle = p => -0.05f * p.x;
            float Most(float2[] a) => Enumerable.Range(0, a.Length).Max(i => math.distance(a[i], stairs[i]));

            Check(CornersOf(stairs, out _).Count > 10, w, "the staircase has no corners: the measure is blind");
            float2[] s = LineSmoothRules.Smoothed(stairs, true, free, gentle, 0.24f, 4f, out int held);
            Check(s != null && CornersOf(s, out float t).Count == 0 && held == 0, w, $"free ground: {(s == null ? -1 : CornersOf(s, out t).Count)} corner(s), {held} samples held");
            Check(s != null && s[0].Equals(stairs[0]) && s[s.Length - 1].Equals(stairs[stairs.Length - 1]), w, "an end moved");
            Check(s != null && Most(s) <= LineSmoothRules.SmoothMaxM + 0.01f, w, $"a sample moved {Most(s):F1} m");

            // Everything beside the line is blocked over a part of it: no sample stands on blocked ground, and the line is smooth past it
            Func<float2, byte> walled = p => p.x > 180f && p.x < 240f && Enumerable.Range(1, stairs.Length - 1).Min(i => GradePath.SegDistance(p, stairs[i - 1], stairs[i], out _)) > 0.6f ? LineSmoothRules.Blocked : LineSmoothRules.Free;
            float2[] b = LineSmoothRules.Smoothed(stairs, true, walled, gentle, 0.24f, 4f, out held);
            Check(b != null && b.All(p => walled(p) == 0) && held > 0, w, $"walled in: {b?.Count(p => walled(p) != 0) ?? -1} samples on blocked ground, {held} held");
            Check(b != null && CornersOf(b, out _).All(c => c.P.x > 130f && c.P.x < 290f), w, "walled in: a corner far from the blocked ground");

            // Steps in the ground: the smoothed line keeps the limits wherever the staircase keeps them
            Func<float2, float> rough = p => -0.05f * p.x + 3f * math.sin(p.y / 9f) * math.sin(p.x / 17f);
            float2[] r = LineSmoothRules.Smoothed(stairs, true, free, rough, 0.24f, 4f, out _);
            float Pitch(float2[] a) => Enumerable.Range(0, a.Length - 8).Max(i => (rough(a[i]) - rough(a[i + 8])) / Math.Max(1f, Enumerable.Range(i, 8).Sum(k => math.distance(a[k], a[k + 1]))));
            Check(r == null || Pitch(r) <= Math.Max(0.24f, Pitch(stairs)) + 0.02f, w, $"rough ground: {Pitch(r ?? stairs):F2} pitch, the staircase {Pitch(stairs):F2}");

            // A piste: the corner is rounded, the rest stays the planner's line
            float2[] piste = LineSmoothRules.Even(Bent(0f, 0f, 200f, 0f, 200f + 100f, 173.2f), LineSmoothRules.SampleM);
            float2[] q = LineSmoothRules.Smoothed(piste, false, free, p => -0.2f * p.x, 0f, 0f, out _);
            Check(q != null && CornersOf(piste, out _).Count == 1 && CornersOf(q, out _).Count == 0, w, $"a piste's corner is not rounded: {CornersOf(piste, out _).Count} before, {(q == null ? -1 : CornersOf(q, out _).Count)} after");
            Check(q != null && q[5].Equals(piste[5]) && q[q.Length - 6].Equals(piste[piste.Length - 6]), w, "a piste moved far from its corner");
            Check(LineSmoothRules.Smoothed(LineSmoothRules.Even(Line(0f, 0f, 300f, 0f), 4f), false, free, gentle, 0f, 0f, out _) == null, w, "a straight piste changed");

            var keep = new bool[piste.Length];
            keep[48] = true;
            float2[] kept = LineSmoothRules.Smoothed(piste, false, free, p => -0.2f * p.x, 0f, 0f, out _, keep);
            Check(kept != null && kept[48].Equals(piste[48]), w, "a sample to keep moved");
            Check(LineSmoothRules.TrackPitchMax == RunsFirstPlanner.ConnPitchMax && LineSmoothRules.TrackClimbMax == RunsFirstPlanner.ConnRiseMax, w, "the cat track limits are not the planner's");

            // Through the realizer: the built track has no corner and still starts and ends where it did
            Hand h = NewHand(0.05f).Lift(-300f, 300f, -300f, -300f);
            h.Plan.Connectors.Add(Stairs(-300f, -280f, 40));
            h.Realize();
            RealizerInvariants(w, h.Res, h.Input, h.Rep);
            Check(h.Tracks.Count == 1 && CornersOf(h.Tracks[0].Centerline, out _).Count == 0, w, "the realized staircase has corners: " + Areas(h));
        }
    }
}
