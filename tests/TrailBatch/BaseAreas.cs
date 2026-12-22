// The base areas (BaseAreaRules.cs) on the building positions of two real cities, one with a single valley and one large. Cases TB-BS1..TB-BS8:
// - TB-BS1 Corwen: 5 groups, 4 bases with their names, sizes and spans; the lone lift top is no base
// - TB-BS2 Old Tappan: 10 groups, 6 bases with their names, sizes and spans; the 4 lone lift tops are no bases
// - TB-BS3 the same answer for any member order and for a link distance of 300 m or 400 m
// - TB-BS4 the main base holds the station the trail map's base height comes from (TrailMapRules.BaseArea)
// - TB-BS5 the outline: no point nearer than 125 m to a member, closed, no sharp corner; one circle, two apart, two that overlap, two on one spot
// - TB-BS6 names and edges (a sign alone, a valley lodge, the compass, a tie, not finite); TB-BS7 the outline on the map, the name's place
// - TB-BS8 a merged hotel: joins a base within 250 m, not at 251 m, makes no base alone and never moves the main base

using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static BaseMember Bm(BaseMemberKind kind, float x, float y, float z, bool road = false) =>
            new BaseMember { At = new float3(x, y, z), Kind = kind, Road = road };

        private static BaseMember Lodge(float x, float y, float z, bool road = false) => Bm(BaseMemberKind.Lodge, x, y, z, road);
        private static BaseMember Bottom(float x, float y, float z) => Bm(BaseMemberKind.LiftBottom, x, y, z);
        private static BaseMember Top(float x, float y, float z) => Bm(BaseMemberKind.LiftTop, x, y, z);
        private static BaseMember SignAt(float x, float y, float z) => Bm(BaseMemberKind.Sign, x, y, z);

        private static readonly BaseMember[] s_Corwen =
        {
            Lodge(-914.1f, 539.4f, -1527.3f, true), Lodge(-907.5f, 539.0f, -1455.1f, true), Lodge(-1395.7f, 861.7f, -2746.2f),
            Lodge(-1636.5f, 888.2f, -2716.3f), Lodge(-2129.4f, 903.8f, -2738.1f), SignAt(-724.3f, 535.1f, -1517.5f),
            Bottom(-1174.6f, 547.8f, -1461.9f), Bottom(-1005.6f, 545.8f, -1575.2f), Bottom(-955.8f, 542.2f, -1547.6f),
            Bottom(-758.5f, 536.8f, -1551.3f), Bottom(-231.1f, 534.1f, -2584.6f),
            Top(-1587.0f, 880.7f, -2709.8f), Top(-2188.2f, 906.4f, -2700.7f), Top(-1360.4f, 859.5f, -2704.6f),
            Top(-1409.4f, 866.9f, -2716.7f), Top(-862.1f, 580.6f, -1966.6f),
        };

        private static readonly BaseMember[] s_OldTappan =
        {
            Lodge(-119.6f, 719.1f, 2162.1f, true), Lodge(-253.9f, 719.2f, 2189.1f, true), Lodge(410.5f, 1040.4f, 2701.1f),
            Lodge(-847.1f, 1456.0f, 3597.8f), Lodge(-185.4f, 1231.0f, 3944.8f), SignAt(128.2f, 719.1f, 2091.3f),
            Bottom(-75.5f, 719.4f, 2216.8f), Bottom(-115.5f, 719.3f, 2206.5f), Bottom(-252.1f, 720.2f, 2254.5f), Bottom(-169.1f, 719.5f, 2226.7f),
            Bottom(644.5f, 934.8f, 3190.0f), Bottom(706.5f, 925.7f, 3215.4f), Bottom(-240.9f, 1218.6f, 3820.8f), Bottom(-176.1f, 1229.4f, 3977.7f),
            Bottom(-505.4f, 1135.1f, 4422.5f),
            Top(-882.4f, 885.5f, 2616.0f), Top(421.5f, 1051.1f, 2807.8f), Top(-351.3f, 1256.4f, 3808.6f), Top(-147.7f, 1229.7f, 3968.5f),
            Top(-839.9f, 1455.9f, 3555.5f), Top(-273.8f, 874.9f, 2835.3f), Top(183.2f, 1467.8f, 4507.1f), Top(-215.1f, 1232.5f, 3946.5f),
            Top(789.2f, 1928.4f, 5079.0f),
        };

        private static string BaseText(IReadOnlyList<BaseMember> members, out int groups) =>
            string.Join("; ", BaseAreaRules.Derive(members, out groups)
                .Select(b => $"{b.Name}{(b.Number > 0 ? " " + b.Number : "")} {b.Members.Length} in {b.SpanM:F0} m"));

        private static void BaseAreaTests()
        {
            const string corwen = "Main 7 in 454 m; Summit 2 in 70 m; Mid 5 in 276 m; None 1 in 0 m";
            const string tappan = "Main 7 in 414 m; Mid 2 in 107 m; Mid 2 2 in 43 m; North 6 in 259 m; Northeast 2 in 67 m; None 1 in 0 m";
            string got = BaseText(s_Corwen, out int groups);
            Check(got == corwen && groups == 5, "base-areas/TB-BS1", $"Corwen: 4 bases of 5 groups ({groups} groups: {got})");
            got = BaseText(s_OldTappan, out groups);
            Check(got == tappan && groups == 10, "base-areas/TB-BS2", $"Old Tappan: 6 bases of 10 groups ({groups} groups: {got})");

            BaseOrder(s_Corwen, corwen);
            BaseOrder(s_OldTappan, tappan);
            BaseMatchesMap(s_Corwen);
            BaseMatchesMap(s_OldTappan);
            BaseOutline();
            BaseNames();
            BaseDrawn();
            BaseHotels();
        }

        private static void BaseHotels()
        {
            const string W = "base-areas/TB-BS8";
            string near = BaseText(new[] { Lodge(0f, 0f, 0f), Bm(BaseMemberKind.Hotel, 250f, 0f, 0f) }, out int groups);
            Check(near == "Main 2 in 250 m" && groups == 1, W, $"a hotel 250 m from a lodge is in its base ({near})");
            string far = BaseText(new[] { Lodge(0f, 0f, 0f), Bm(BaseMemberKind.Hotel, 251f, 0f, 0f) }, out groups);
            Check(far == "Main 1 in 0 m" && groups == 2, W, $"a hotel 251 m away is not, and makes no base alone ({far}, {groups} groups)");
            string withTop = BaseText(new[] { Bm(BaseMemberKind.Hotel, 0f, 0f, 0f), Top(50f, 0f, 0f), SignAt(90f, 0f, 0f) }, out groups);
            Check(withTop.Length == 0 && groups == 1, W, "a hotel with a lift top and a sign makes no base");
            var city = new List<BaseMember>(s_Corwen);
            for (int i = 0; i < 5; i++)
                city.Add(Bm(BaseMemberKind.Hotel, -1636.5f + 10f * i, 888f, -2716f));   // five hotels at the summit
            List<BaseGroup> bases = BaseAreaRules.Derive(city, out groups);
            Check(bases[0].Name == BaseName.Main && bases[0].Members.Length == 7 && bases.Count == 4, W,
                $"hotels at the summit do not move the main base ({BaseText(city, out groups)})");
        }

        private static void BaseDrawn()
        {
            const string W = "base-areas/TB-BS7";
            var min = new float2(1000f, 2000f);
            var arc = new[] { new[] { new float2(1500f, 2900f), new float2(900f, 2000f) } };
            List<List<int>> lines = TrailMapRules.OutlineOnMap(arc, min, 1000f);
            Check(lines.Count == 1 && lines[0].SequenceEqual(new[] { 500, 100, -100, 1000 }), W, "map units, north up, a point off the map not clamped");
            Check(TrailMapRules.OutlineOnMap(new[] { new[] { new float2(0f, 0f) } }, min, 1000f).Count == 0, W, "a base off the map: nothing");
            Check(TrailMapRules.OutlineOnMap(arc, min, 0f).Count == 0, W, "no map box: nothing");
            var pair = new[] { new float2(0f, 0f), new float2(0f, -100f) };
            float2 at = BaseAreaRules.LabelAt(pair, new float2(0f, -50f), new float2(0f, -2f), 20f);
            Check(math.distance(at, new float2(0f, -100f - BaseAreaRules.OutlineM - 30f)) < 0.01f, W, $"the name clears the lowest member's circle ({at})");
        }

        private static void BaseOrder(BaseMember[] city, string want)
        {
            const string W = "base-areas/TB-BS3";
            for (int turn = 1; turn < city.Length; turn++)
            {
                string got = BaseText(city.Skip(turn).Concat(city.Take(turn)).Reverse().ToArray(), out _);
                Check(got == want, W, $"order {turn}: the same bases ({got})");
            }
            var pts = city.Select(m => m.At.xz).ToList();
            int[] at250 = BaseAreaRules.Link(pts, pts.Count, BaseAreaRules.LinkM);
            foreach (float link in new[] { 300f, 400f })
                Check(at250.SequenceEqual(BaseAreaRules.Link(pts, pts.Count, link)), W, $"the same groups at {link} m");
        }

        private static void BaseMatchesMap(BaseMember[] city)
        {
            var bottoms = city.Where(m => m.Kind == BaseMemberKind.LiftBottom).ToList();
            var lodges = city.Where(m => m.Kind == BaseMemberKind.Lodge && m.Road).Select(m => m.At.xz).ToList();
            int anchor = TrailMapRules.BaseArea(bottoms.Select(m => m.At.xz).ToList(), bottoms.Select(m => m.At.y).ToList(), lodges, true,
                city.First(m => m.Kind == BaseMemberKind.Sign).At.xz, new List<int>(), out _);
            BaseGroup main = BaseAreaRules.Derive(city, out _)[0];
            Check(main.Name == BaseName.Main && main.Members.Any(i => math.all(city[i].At == bottoms[anchor].At)), "base-areas/TB-BS4",
                "the main base holds the map's base station");
        }

        private static void BaseOutline()
        {
            const string W = "base-areas/TB-BS5";
            const float R = BaseAreaRules.OutlineM;
            foreach (BaseMember[] city in new[] { s_Corwen, s_OldTappan })
                foreach (BaseGroup g in BaseAreaRules.Derive(city, out _))
                {
                    List<float2> at = g.Members.Select(i => city[i].At.xz).ToList();
                    List<float2[]> lines = BaseAreaRules.Outline(at, R);
                    List<float> near = lines.SelectMany(l => l).Select(p => at.Min(m => math.distance(m, p))).ToList();
                    Check(near.Min() > R - 0.05f && near.Max() < 1.6f * R, W, $"{g.Name}: the outline keeps {R} m from the members ({near.Min():F1} to {near.Max():F1} m)");
                    Check(lines.All(l => math.distance(l[0], l[l.Length - 1]) < 0.01f), W, $"{g.Name}: every line is closed ({lines.Count})");
                    float corner = lines.Max(SharpestCorner);
                    Check(corner < 35f, W, $"{g.Name}: no sharp corner (sharpest {corner:F0} degrees)");
                }
            var random = new System.Random(7);
            int bad = 0;
            for (int round = 0; round < 500; round++)
            {
                List<float2> at = Enumerable.Range(0, 2 + round % 12).Select(_ => new float2((float)random.NextDouble(), (float)random.NextDouble()) * 700f).ToList();
                foreach (float2[] l in BaseAreaRules.Outline(at, R))
                    if (math.distance(l[0], l[l.Length - 1]) > 0.01f || l.Any(p => !(at.Min(m => math.distance(m, p)) > R - 0.1f)))
                        bad++;
            }
            Check(bad == 0, W, $"500 random layouts: closed, no point inside a circle ({bad} bad lines)");
            var zero = float2.zero;
            List<float2[]> one = BaseAreaRules.Outline(new[] { zero }, R);
            Check(one.Count == 1 && one[0].Length == 25 && math.distance(one[0][0], one[0][24]) < 0.01f, W, "one member: a closed circle");
            Check(BaseAreaRules.Outline(new[] { zero, new float2(2f * (R + BaseAreaRules.FilletM) + 1f, 0f) }, R).Count == 2, W, "two far apart: two circles");
            List<float2[]> pair = BaseAreaRules.Outline(new[] { zero, new float2(R, 0f) }, R);
            Check(pair.Count == 1 && pair.All(l => l.All(p => math.distance(p, zero) > R - 0.05f)), W, "two that overlap: one line around both");
            Check(BaseAreaRules.Outline(new[] { zero, zero }, R).Count == 1, W, "two on one spot: one circle");
        }

        private static float SharpestCorner(float2[] line)
        {
            float worst = 0f;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                float2 a = line[i] - line[i == 0 ? line.Length - 2 : i - 1], b = line[i + 1] - line[i];
                if (math.length(a) > 0.5f && math.length(b) > 0.5f)
                    worst = math.max(worst, math.degrees(math.acos(math.clamp(math.dot(math.normalize(a), math.normalize(b)), -1f, 1f))));
            }
            return worst;
        }

        private static void BaseNames()
        {
            const string W = "base-areas/TB-BS6";
            Check(BaseText(new BaseMember[0], out int none) == "" && none == 0, W, "no members: no base");
            Check(BaseText(new[] { SignAt(0f, 0f, 0f), Top(1000f, 0f, 0f) }, out int two) == "" && two == 2, W, "a sign and a lift top: two groups, no base");
            string got = BaseText(new[] { Lodge(0f, 500f, 0f, true), SignAt(50f, 500f, 0f), Lodge(900f, 510f, 100f, true) }, out _);
            Check(got == "Main 2 in 50 m; East 1 in 0 m", W, $"a second valley lodge goes by the compass ({got})");
            got = BaseText(new[] { Bottom(0f, 500f, 0f), Bottom(0f, 480f, 900f) }, out _);
            Check(got == "Main 1 in 0 m; None 1 in 0 m", W, $"a tie goes to the lower base ({got})");
            got = BaseText(new[] { Bottom(0f, 500f, 0f), Lodge(100f, float.NaN, 0f), Lodge(float.NaN, 500f, 0f) }, out _);
            Check(got == "Main 1 in 0 m", W, $"a position that is not finite is left out ({got})");
            Check(Enumerable.Range(0, 24).All(i => BaseAreaRules.Compass(new float2(math.sin(math.radians(15f * i + 1f)), math.cos(math.radians(15f * i + 1f))))
                == (BaseName)((int)BaseName.North + (15 * i + 1 + 22) / 45 % 8)), W, "the compass: eight names, 45 degrees each, clockwise from north");
            got = BaseText(new[] { Bottom(0f, 0f, 0f), Bottom(9f, 0f, 0f), Lodge(0f, 300f, 900f), Top(9f, 300f, 900f), Bottom(5f, 300f, 900f), Bottom(5f, 300f, 901f), Top(0f, 200f, 5000f) }, out _);
            Check(got == "Main 2 in 9 m; Summit 4 in 9 m", W, $"the top of the highest lift is the summit, lifts that start there or not ({got})");
            got = BaseText(new[] { Bottom(0f, 0f, 0f), Lodge(0f, 300f, 900f), Top(9f, 300f, 900f), Top(0f, 400f, 5000f), Bottom(3000f, 0f, 0f), Lodge(3001f, 0f, 0f), Bottom(0f, 0f, -900f), Bottom(0f, 0f, -1900f) }, out _);
            Check(got == "Main 1 in 0 m; Mid 2 in 9 m; East 2 in 1 m; None 1 in 0 m; None 1 in 0 m", W, $"below a higher lift: Mid-mountain; lone lifts have no name and no number ({got})");
            got = BaseText(new[] { Bottom(0f, 0f, 0f), Bottom(1f, 0f, 0f), Bottom(BaseAreaRules.LinkM + 1f, 0f, 0f), Bottom(700f, 0f, 0f) }, out _);
            Check(got == "Main 3 in 251 m; None 1 in 0 m", W, $"exactly the link distance joins ({got})");
        }
    }
}
