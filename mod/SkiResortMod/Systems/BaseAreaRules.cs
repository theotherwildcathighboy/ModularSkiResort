// Base areas: which lodges, lift stations and Welcome Sign of one ski area stand together, what each group is called and where its outline
// runs. Members within LinkM of each other are one group (single linkage), so any two members that close are always in the same base.
// The outline is OutlineM = half of LinkM around every member: two circles touch exactly when their members link, so the picture and the
// rule agree. The bus depot, the ski school and the patrol buildings are not members.
// What the bases link: BaseLinkRules. A new member kind joins in three places: BaseMemberKind, MakesBase, MainScore. The collector is SkiBaseAreaSystem.Collect.
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch and tests/PanoramaBatch.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public enum BaseMemberKind : byte { Lodge = 0, LiftBottom = 1, LiftTop = 2, Sign = 3, Hotel = 4 }

    /// <summary>The automatic names. Main is where most lifts start. Summit is the group above it at the top of the highest lift; Mid the other
    /// groups above it without a lift bottom. None: one lift bottom and no lodge. The rest go by the compass from the main base.</summary>
    public enum BaseName : byte { Main = 0, Summit, Mid, North, Northeast, East, Southeast, South, Southwest, West, Northwest, None }

    /// <summary>One building that can belong to a base. Road: a lodge that takes arrivals at a road (LodgeSupplyRule.IsRoadLodge).</summary>
    public struct BaseMember
    {
        public float3 At;
        public BaseMemberKind Kind;
        public bool Road;
    }

    /// <summary>One base. Number: 0 for the first of its name, then 2, 3, ... by distance from the main base. Members: indices into the input.
    /// Center: the members' mean. SpanM: the widest plan distance between two members.</summary>
    public sealed class BaseGroup
    {
        public BaseName Name;
        public int Number;
        public int[] Members;
        public float3 Center;
        public float SpanM;
        public int Bottoms, Lodges;

        /// <summary>The height of the highest lift top in the group, minus infinity without one.</summary>
        public float TopM;
    }

    public static class BaseAreaRules
    {
        public const float LinkM = 250f;
        public const float OutlineM = 0.5f * LinkM;

        /// <summary>A group is called Summit or Mid-mountain only when it lies at least this far above the main base
        /// (center to center). A second lodge on the valley floor goes by the compass.</summary>
        public const float UphillM = 50f;

        /// <summary>The ball that rounds the notches of an outline.</summary>
        public const float FilletM = 90f;

        /// <summary>The outline's chord step: 24 chords per full circle.</summary>
        private const float ArcStep = 2f * math.PI / 24f;
        private const float MinArc = 0.005f;

        /// <summary>A group with one of these is a base. A lift top, a sign or a merged hotel alone is not: a hotel joins a base within LinkM.</summary>
        public static bool MakesBase(BaseMemberKind kind) => kind == BaseMemberKind.Lodge || kind == BaseMemberKind.LiftBottom;

        /// <summary>What a member adds to its group's score for the main base (the weights of TrailMapRules.BaseArea).</summary>
        public static int MainScore(BaseMemberKind kind, bool road)
        {
            switch (kind)
            {
                case BaseMemberKind.LiftBottom: return 2;
                case BaseMemberKind.Lodge: return road ? 1 : 0;
                case BaseMemberKind.Sign: return 1;
                default: return 0;
            }
        }

        /// <summary>Single-linkage labels: each point's label is the lowest index of its cluster (points within <paramref name="linkM"/> link).
        /// A point that is not finite links to nothing.</summary>
        public static int[] Link(IReadOnlyList<float2> pts, int n, float linkM)
        {
            var label = new int[n];
            for (int i = 0; i < n; i++)
                label[i] = i;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (label[i] != label[j] && math.distance(pts[i], pts[j]) <= linkM)
                    {
                        int keep = math.min(label[i], label[j]), drop = math.max(label[i], label[j]);
                        for (int k = 0; k < n; k++)
                            if (label[k] == drop)
                                label[k] = keep;
                    }
            return label;
        }

        /// <summary>The bases of one ski area's <paramref name="members"/>, the main base first, then by name and number. Members that are not
        /// finite are left out. <paramref name="groups"/>: every group, the ones that are no base included. The result does not depend on the
        /// members' order, except between members at exactly equal scores, heights and distances.</summary>
        public static List<BaseGroup> Derive(IReadOnlyList<BaseMember> members, out int groups)
        {
            groups = 0;
            var bases = new List<BaseGroup>();
            int n = members?.Count ?? 0;
            var pts = new List<float2>(n);
            for (int i = 0; i < n; i++)
                pts.Add(members[i].At.xz);
            int[] label = Link(pts, n, LinkM);
            var own = new List<int>();
            int main = -1, mainScore = -1;
            float mainLow = 0f, highest = float.NegativeInfinity;
            for (int c = 0; c < n; c++)
            {
                own.Clear();
                int bottoms = 0, lodges = 0, score = 0;
                bool makes = false;
                float low = float.PositiveInfinity, lowBottom = float.PositiveInfinity, top = float.NegativeInfinity;
                float3 sum = default;
                for (int i = 0; i < n; i++)
                {
                    BaseMember m = members[i];
                    if (label[i] != c || !math.all(math.isfinite(m.At)))
                        continue;
                    own.Add(i);
                    makes |= MakesBase(m.Kind);
                    score += MainScore(m.Kind, m.Road);
                    sum += m.At;
                    low = math.min(low, m.At.y);
                    lodges += m.Kind == BaseMemberKind.Lodge ? 1 : 0;
                    if (m.Kind == BaseMemberKind.LiftTop)
                        top = math.max(top, m.At.y);
                    if (m.Kind == BaseMemberKind.LiftBottom)
                    {
                        bottoms++;
                        lowBottom = math.min(lowBottom, m.At.y);
                    }
                }
                if (own.Count == 0)
                    continue;
                groups++;
                highest = math.max(highest, top);
                if (!makes)
                    continue;
                float span = 0f;
                for (int a = 0; a < own.Count; a++)
                    for (int b = a + 1; b < own.Count; b++)
                        span = math.max(span, math.distance(pts[own[a]], pts[own[b]]));
                bases.Add(new BaseGroup { Members = own.ToArray(), Center = sum / own.Count, SpanM = span, Bottoms = bottoms, Lodges = lodges, TopM = top });
                if (bottoms > 0)
                    low = lowBottom;
                if (score > mainScore || (score == mainScore && low < mainLow))
                {
                    main = bases.Count - 1;
                    mainScore = score;
                    mainLow = low;
                }
            }
            if (main >= 0)
                NameAll(bases, bases[main], highest);
            return bases;
        }

        private static void NameAll(List<BaseGroup> bases, BaseGroup main, float highestTop)
        {
            foreach (BaseGroup g in bases)
            {
                if (g == main)
                    g.Name = BaseName.Main;
                else if (g.Bottoms == 1 && g.Lodges == 0)
                    g.Name = BaseName.None;
                else if (g.Center.y - main.Center.y >= UphillM && g.TopM > float.NegativeInfinity && g.TopM >= highestTop)
                    g.Name = BaseName.Summit;
                else if (g.Bottoms == 0 && g.Center.y - main.Center.y >= UphillM)
                    g.Name = BaseName.Mid;
                else
                    g.Name = Compass(g.Center.xz - main.Center.xz);
            }
            float Far(BaseGroup g) => math.distance(g.Center.xz, main.Center.xz);
            bases.Sort((a, b) => a.Name != b.Name ? a.Name.CompareTo(b.Name)
                : Far(a) != Far(b) ? Far(a).CompareTo(Far(b)) : a.Members[0].CompareTo(b.Members[0]));
            for (int i = 1; i < bases.Count; i++)
                if (bases[i].Name == bases[i - 1].Name && bases[i].Name != BaseName.None)
                    bases[i].Number = math.max(bases[i - 1].Number, 1) + 1;
        }

        /// <summary>The compass name of a direction from the main base (x east, y north), one of eight.</summary>
        public static BaseName Compass(float2 d)
        {
            int eighth = (int)math.round(math.atan2(d.x, d.y) / (0.25f * math.PI));   // -4 .. 4, 0 = north, clockwise
            return (BaseName)((int)BaseName.North + ((eighth + 8) & 7));
        }

        /// <summary>The border of the circles of <paramref name="radiusM"/> around <paramref name="centers"/> as closed lines of chords, with every
        /// notch and gap rounded as if a ball of FilletM rolled around the circles. Where the ball would reach across two members with nothing
        /// between them, a smaller ball is used, down to none.</summary>
        public static List<float2[]> Outline(IReadOnlyList<float2> centers, float radiusM)
        {
            var arcs = new List<OpenArc>();
            for (float ball = FilletM; ; ball = ball > 0.2f * FilletM ? 0.5f * ball : 0f)
            {
                // The ball's center runs on the border of the wider circles; each corner of that border is a place where it touches two circles
                arcs.Clear();
                OpenArcs(centers, radiusM + ball, arcs);
                List<float2[]> lines = Rolled(centers, radiusM, ball, arcs);
                if (lines != null || ball <= 0f)
                    return lines ?? new List<float2[]>();
            }
        }

        private struct OpenArc
        {
            public int Circle, Next;   // Next: the arc that starts where this one ends
            public float From, To;
        }

        /// <summary>Each circle's arcs that lie in no other circle, chained.</summary>
        private static void OpenArcs(IReadOnlyList<float2> centers, float r, List<OpenArc> arcs)
        {
            var cover = new List<float2>();
            for (int i = 0; i < centers.Count; i++)
            {
                cover.Clear();
                bool twin = false;
                for (int j = 0; j < centers.Count && !twin; j++)
                {
                    float2 to = centers[j] - centers[i];
                    float d = math.length(to);
                    if (j == i || !(d < 2f * r))
                        continue;
                    if (d < 0.01f)
                    {
                        twin = j < i;   // two members on one spot share one circle
                        continue;
                    }
                    float half = math.acos(d / (2f * r)), from = Wrap(math.atan2(to.y, to.x) - half), end = from + 2f * half;
                    cover.Add(new float2(from, math.min(end, 2f * math.PI)));
                    if (end > 2f * math.PI)
                        cover.Add(new float2(0f, end - 2f * math.PI));
                }
                if (twin)
                    continue;
                if (cover.Count == 0)
                {
                    arcs.Add(new OpenArc { Circle = i, From = 0f, To = 2f * math.PI });
                    continue;
                }
                cover.Sort((a, b) => a.x.CompareTo(b.x));
                // The open arcs lie between the covered ones; the last one runs on through 0 to the first covered angle
                float at = cover[0].y;
                for (int k = 1; k < cover.Count; k++)
                {
                    if (cover[k].x - at > MinArc)
                        arcs.Add(new OpenArc { Circle = i, From = at, To = cover[k].x });
                    at = math.max(at, cover[k].y);
                }
                if (cover[0].x + 2f * math.PI - at > MinArc)
                    arcs.Add(new OpenArc { Circle = i, From = at, To = cover[0].x + 2f * math.PI });
            }
            for (int a = 0; a < arcs.Count; a++)
            {
                OpenArc arc = arcs[a];
                float2 end = On(centers[arc.Circle], r, arc.To);
                float best = float.PositiveInfinity;
                for (int b = 0; b < arcs.Count; b++)
                {
                    float d = math.distance(end, On(centers[arcs[b].Circle], r, arcs[b].From));
                    if (d < best)
                    {
                        best = d;
                        arc.Next = b;
                    }
                }
                arcs[a] = arc;
            }
        }

        /// <summary>The lines the ball of radius <paramref name="ball"/> leaves: each arc drawn on the member's own circle, and the ball's own
        /// curve at each corner. Null when the ball passes a gap it is too large for (its curves on both sides would cross).</summary>
        private static List<float2[]> Rolled(IReadOnlyList<float2> centers, float r, float ball, List<OpenArc> arcs)
        {
            var lines = new List<float2[]>();
            var done = new bool[arcs.Count];
            var line = new List<float2>(64);
            for (int first = 0; first < arcs.Count; first++)
            {
                if (done[first])
                    continue;
                line.Clear();
                for (int a = first; !done[a]; a = arcs[a].Next)
                {
                    done[a] = true;
                    float2 c = centers[arcs[a].Circle], n = centers[arcs[arcs[a].Next].Circle];
                    line.AddRange(Arc(c, r, arcs[a].From, arcs[a].To));
                    if (ball <= 0f || arcs[a].To - arcs[a].From >= 2f * math.PI)
                        continue;
                    float2 at = On(c, r + ball, arcs[a].To);
                    if (math.distance(at, 0.5f * (c + n)) < ball)
                        return null;
                    // The curve bends the other way: from the touch point on this circle to the one on the next
                    float turn = math.acos(math.clamp(math.dot(math.normalizesafe(c - at), math.normalizesafe(n - at)), -1f, 1f));
                    float start = math.atan2(c.y - at.y, c.x - at.x);
                    int steps = math.max(2, (int)math.ceil(turn / ArcStep));
                    for (int s = 1; s < steps; s++)
                        line.Add(On(at, ball, start - turn * s / steps));
                }
                if (math.distance(line[0], line[line.Count - 1]) > 0.01f)
                    line.Add(line[0]);
                lines.Add(line.ToArray());
            }
            return lines;
        }

        private static float Wrap(float angle)
        {
            angle %= 2f * math.PI;
            return angle < 0f ? angle + 2f * math.PI : angle;
        }

        private static float2 On(float2 c, float r, float angle) => c + r * new float2(math.cos(angle), math.sin(angle));

        /// <summary>Where a base's name sits: under the outline on the side <paramref name="down"/> points to (the bottom of the screen), level with the
        /// members' mean, half a text height clear of the outline.</summary>
        public static float2 LabelAt(IReadOnlyList<float2> members, float2 center, float2 down, float halfTextM)
        {
            down = math.normalizesafe(down);
            float far = 0f;
            for (int i = 0; i < members.Count; i++)
                far = math.max(far, math.dot(members[i] - center, down));
            return center + down * (far + OutlineM + 1.5f * halfTextM);
        }

        private static float2[] Arc(float2 c, float r, float from, float to)
        {
            int n = math.max(1, (int)math.ceil((to - from) / ArcStep - 0.001f));
            var line = new float2[n + 1];
            for (int k = 0; k <= n; k++)
            {
                float a = math.lerp(from, to, (float)k / n);
                line[k] = c + r * new float2(math.cos(a), math.sin(a));
            }
            return line;
        }
    }
}
