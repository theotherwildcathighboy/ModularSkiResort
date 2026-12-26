// The driving snowcats of the grooming sheds: SnowcatRoute.cs (TB-SR) and SnowcatNight.cs (TB-SN).
// TB-SR1 a turn ends at any pose and keeps its radius. TB-SN1 no jump, no spin (25 degrees a second). TB-SN2 every machine is home in its
// own bay, nose to the road, before the window ends. TB-SN3 no two machines share a place. TB-SN4 around the buildings and off the lift
// lines along a trail. TB-SN5 each trail of the plan is driven from end to end, up and down. TB-SN6 a load finds every machine where it
// was (shuffled input, new entity numbers). TB-SN7 what a night costs, and its largest step. TB-SN8 odd input: no trails, no snow, no way
// over snow, a shed ringed by buildings, a window that is too short.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const float DayWindowS = 2730f, NightWindowS = 1729f, LongWindowS = 3550f;   // 17:00, 22:30 or 12:30 (no daylight) to 8:00

        private static SnowcatShed Cats(float x, float z, float yawDeg, int groomers)
        {
            var s = new SnowcatShed { Origin = new float2(x, z), YawRad = math.radians(yawDeg), Groomers = groomers };
            s.Door = SnowcatBays.World(s, 0f, 12f);
            return s;
        }

        private static SnowcatNight Night(List<GroomTrail> trails, List<SnowcatShed> sheds, float windowS, List<SnowcatBox> boxes = null,
            List<GroomerCenterline.LiftPiece> lifts = null, int night = 5, Func<int, bool> works = null, List<SnowcatPipe> pipes = null)
        {
            GroomNetwork net = GroomNetwork.Build(trails);
            List<GroomShed> doors = sheds.Select(s => new GroomShed { Door = s.Door, Groomers = s.Groomers }).ToList();
            GroomCapacityRules.Keep(net, doors);
            GroomPlan plan = GroomCapacityRules.Assign(net, doors);
            return new SnowcatNight(new SnowcatNightInput
            {
                Net = net, Plan = plan, Tours = GroomCapacityRules.Tours(net, doors, plan, night), Sheds = sheds, Boxes = boxes ?? new List<SnowcatBox>(), Pipes = pipes ?? new List<SnowcatPipe>(),
                Lifts = lifts ?? new List<GroomerCenterline.LiftPiece>(), Works = works ?? (_ => true), WindowS = windowS,
            });
        }

        private static void Finish(SnowcatNight n)
        {
            foreach (int _ in n.Steps())
            {
            }
        }

        private static SnowcatBox House(float x, float z, float halfX, float halfZ, float yawDeg = 0f)
        {
            float a = math.radians(yawDeg);
            return new SnowcatBox { Center = new float2(x, z), Axis = new float2(math.cos(a), -math.sin(a)), Half = new float2(halfX, halfZ) };
        }

        private static void SnowcatDriveTests()
        {
            SnowcatTurns();
            var rnd = new System.Random(11);
            int cases = 0, touching = 0, dropped = 0;
            foreach ((string name, int trails, float ha, int seed) in new[] { ("small", 3, 6f, 7), ("mid", 9, 18.6f, 3), ("large", 16, 32f, 5), ("wide", 20, 38f, 9) })
                foreach (float window in new[] { DayWindowS, NightWindowS, LongWindowS })
                {
                    List<GroomTrail> list = GroomResort(trails, ha, 0f, seed);
                    var sheds = new List<SnowcatShed> { Cats(-100f, -60f, 0f, 4) };
                    if (trails > 9)
                        sheds.Add(Cats(900f, -70f, 20f, 3));
                    var boxes = new List<SnowcatBox> { House(-60f, -20f, 12f, 8f), House(-130f, -25f, 9f, 7f, 30f) };
                    SnowcatNight n = Night(list, sheds, window, boxes);
                    Finish(n);
                    Judge($"{name} {(window == DayWindowS ? "day" : window == NightWindowS ? "night skiing" : "no daylight")}", n, sheds, boxes, window, out int touch, out int drop);
                    cases++;
                    touching += touch;
                    dropped += drop;
                    if (window != LongWindowS && (name == "mid" || name == "small"))
                        Draw(n, list, boxes, sheds, name + "-" + (window == DayWindowS ? "day" : "night") + ".svg");
                }
            // many resorts: trails of any width and length, one to three sheds at any place and turn
            int nights = 0, meets = 0, left = 0, machines = 0, stops = 0;
            float widestStep = 0f;
            double most = 0, sum = 0;
            for (int round = 0; round < 60; round++)
            {
                List<GroomTrail> list = GroomResort(4 + rnd.Next(22), 6f + 34f * (float)rnd.NextDouble(), rnd.Next(3) * 150f, round);
                var sheds = new List<SnowcatShed>();
                for (int k = 0; k <= rnd.Next(3); k++)
                    sheds.Add(Cats(-150f + 420f * k + rnd.Next(80), -70f - rnd.Next(80), rnd.Next(360), 1 + rnd.Next(4)));
                var boxes = new List<SnowcatBox>();
                for (int k = 0; k < 6; k++)
                {
                    SnowcatBox b = House(-200f + 900f * (float)rnd.NextDouble(), -30f - 160f * (float)rnd.NextDouble(), 6f + rnd.Next(10), 6f + rnd.Next(8), rnd.Next(180));
                    if (sheds.TrueForAll(s => math.distance(b.Center, s.Origin) > 48f))
                        boxes.Add(b);
                }
                float window = round % 2 == 0 ? DayWindowS : NightWindowS;
                // the same night three times, each step at its quickest: the collector and the other programs drop out
                SnowcatNight n = null;
                var ms = new List<double>();
                for (int rep = 0; rep < 3; rep++)
                {
                    n = Night(list, sheds, window, boxes, null, round);
                    var steps = new Stopwatch();
                    int k = 0;
                    using (IEnumerator<int> it = n.Steps().GetEnumerator())
                        for (bool more = true; more; k++)
                        {
                            steps.Restart();
                            more = it.MoveNext();
                            double took = steps.Elapsed.TotalMilliseconds;
                            if (rep == 0)
                                ms.Add(took);
                            else
                                ms[k] = Math.Min(ms[k], took);
                        }
                }
                if (round > 5)
                {
                    most = Math.Max(most, ms.Max());
                    sum = Math.Max(sum, ms.Sum());
                }
                nights++;
                machines += n.Drives.Count(d => d.Route != null);
                meets += n.Drives.Count(d => d.MeetS > 0f);
                left += n.Drives.Sum(d => d.Dropped);
                stops += n.Drives.Sum(d => d.Stops);
                if (n.Drives.Any(d => d.MeetS > 0f || d.Dropped > 0))
                {
                    Judge($"random {round}", n, sheds, boxes, window, out _, out _);
                    Draw(n, list, boxes, sheds, $"r{round}.svg");
                }
            }
            Check(most < 1.0, "TB-SN7", $"one step of a night takes {most:F2} ms: too much for one frame");
            Console.WriteLine($"INFO  TB-SN7 {nights} random nights, {machines} machines, {stops} trails: {meets} still meet, {left} trail(s) left out; a night costs at most {sum:F1} ms, one step at most {most:F2} ms");
            Check(meets == 0 && left == 0, "TB-SN3", $"{nights} random nights: {meets} machine(s) meet another in one place, {left} trail(s) left out for time");
            Check(touching == 0, "TB-SN3", $"{cases} nights, {touching} machine(s) that share a place with another");
            Check(dropped == 0, "TB-SN2", $"{cases} nights, {dropped} trail(s) left out for time");
            SnowcatRoom();
            SnowcatWork();
            SnowcatLoad();
            SnowcatOdd();
            SnowcatClearTests();
            SkierClearTests();
            SkiRestTests();
        }

        // TB-SN4: a lift along the middle of a trail, a tower in it, a lodge between the shed and the snow
        private static void SnowcatRoom()
        {
            var list = new List<GroomTrail>
            {
                Gt(1, new[] { new float2(0f, 900f), new float2(0f, 0f) }, 44f), Gt(2, new[] { new float2(200f, 900f), new float2(200f, 0f) }, 40f),
                Gt(9, new[] { new float2(-40f, -8f), new float2(260f, -8f) }, 12f, 0, 1, false),
            };
            var lifts = new List<GroomerCenterline.LiftPiece>
            {
                new GroomerCenterline.LiftPiece(new float2(0f, -50f), new float2(0f, 950f), 3f),       // along trail 1
                new GroomerCenterline.LiftPiece(new float2(100f, 500f), new float2(300f, 520f), 3f),   // across trail 2
            };
            var boxes = new List<SnowcatBox> { House(196f, 300f, 2f, 2f), House(-20f, -60f, 14f, 10f, 20f), House(60f, -70f, 8f, 16f) };
            var sheds = new List<SnowcatShed> { Cats(0f, -130f, 0f, 2) };
            SnowcatNight n = Night(list, sheds, DayWindowS, boxes, lifts);
            Finish(n);
            Judge("lift, tower and lodge", n, sheds, boxes, DayWindowS, out int touch, out int drop);
            Draw(n, list, boxes, sheds, "room.svg");
            float under = 0f, along = 0f;
            foreach (SnowcatDrive d in n.Drives)
                for (int i = 1; d.Route != null && i < d.Route.Count; i++)
                {
                    float2 p = d.Route.PointOf(i);
                    if (p.y < 40f || p.y > 860f || p.x > 60f)
                        continue;
                    float m = math.distance(p, d.Route.PointOf(i - 1));
                    along += m;
                    if (math.abs(p.x) < 3f + SnowcatNight.HalfWidthM)
                        under += m;
                }
            Check(touch == 0 && drop == 0 && along > 1500f && under < 1f, "TB-SN4", $"{under:F0} of {along:F0} m on the trail under the lift that runs along it");
        }

        // TB-SN5
        private static void SnowcatWork()
        {
            List<GroomTrail> list = GroomResort(12, 24f, 0f, 2);
            var sheds = new List<SnowcatShed> { Cats(-100f, -60f, 0f, 4), Cats(1000f, -60f, 0f, 2) };
            SnowcatNight n = Night(list, sheds, NightWindowS);
            Finish(n);
            float least = 1f;
            int drivenTwice = 0;
            foreach (GroomTrail t in list.Where(t => t.NeedsGroomer))
            {
                float len = TrailRules.LengthM(t.Shape);
                var up = new HashSet<int>();
                var down = new HashSet<int>();
                foreach (SnowcatDrive d in n.Drives.Where(d => d.Route != null))
                    for (float s = 0f; s < d.Route.DurationS; s += 1f)
                    {
                        SnowcatPlace p = d.Route.At(s);
                        if (TrailRules.DistanceToSpine(t.Shape, p.At, out float at, out float width) > 0.5f * width)
                            continue;
                        float2 dir = math.normalize(TrailRules.PointAt(t.Shape.Pos, TrailRules.Arc(t.Shape.Pos), math.min(len, at + 5f)) -
                                                    TrailRules.PointAt(t.Shape.Pos, TrailRules.Arc(t.Shape.Pos), math.max(0f, at - 5f)));
                        float along = math.dot(dir, SnowcatTrace.Dir(p.YawRad));
                        if (along > 0.8f)
                            down.Add((int)(at / 20f));
                        else if (along < -0.8f)
                            up.Add((int)(at / 20f));
                    }
                int bins = (int)(len / 20f) - 1;
                least = math.min(least, math.min(up.Count, down.Count) / (float)bins);
                drivenTwice++;
            }
            Check(drivenTwice == 12 && least > 0.9f, "TB-SN5", $"{drivenTwice} trails: of the least driven one {least:P0} was driven up and down");
        }

        // TB-SN6
        private static void SnowcatLoad()
        {
            List<GroomTrail> list = GroomResort(14, 30f, 150f, 6);
            var sheds = new List<SnowcatShed> { Cats(-180f, -60f, 10f, 3), Cats(700f, -80f, -20f, 4) };
            var boxes = new List<SnowcatBox> { House(-60f, -20f, 12f, 8f), House(640f, -30f, 9f, 7f, 30f), House(720f, -30f, 9f, 7f, 10f) };
            SnowcatNight a = Night(list, sheds, NightWindowS, boxes);
            Finish(a);
            var rnd = new System.Random(8);
            float worst = 0f;
            for (int round = 0; round < 4; round++)
            {
                List<GroomTrail> mixed = list.OrderBy(_ => rnd.Next()).Select(t => { t.Id = rnd.Next(1, 1 << 20); return t; }).ToList();
                List<SnowcatShed> other = round % 2 == 0 ? sheds.AsEnumerable().Reverse().ToList() : sheds;
                SnowcatNight b = Night(mixed, other, NightWindowS, boxes.OrderBy(_ => rnd.Next()).ToList());
                Finish(b);
                foreach (SnowcatDrive d in a.Drives)
                {
                    SnowcatDrive same = b.Drives.Find(x => other[x.Shed].Origin.Equals(sheds[d.Shed].Origin) && x.Bay == d.Bay);
                    for (float t = 0f; t < NightWindowS; t += 37f)
                        worst = math.max(worst, math.distance(d.At(t).At, same.At(t).At));
                }
            }
            Check(worst < 0.5f, "TB-SN6", $"after a load a machine stands {worst:F1} m from its place");
        }

        // TB-SN8
        private static void SnowcatOdd()
        {
            var shed = new List<SnowcatShed> { Cats(-100f, -60f, 45f, 4) };
            SnowcatNight none = Night(new List<GroomTrail>(), shed, DayWindowS);
            Finish(none);
            SnowcatNight summer = Night(GroomResort(6, 12f, 0f), shed, DayWindowS, null, null, 5, _ => false);
            Finish(summer);
            SnowcatNight far = Night(GroomResort(6, 12f, 0f), new List<SnowcatShed> { Cats(-900f, -900f, 45f, 2) }, DayWindowS);
            Finish(far);
            Check(none.Drives.Count == 4 && none.Done && none.Drives.All(d => d.Route == null) && summer.Drives.All(d => d.Route == null) && far.Drives.All(d => d.Route == null) &&
                  math.distance(none.Drives[2].At(500f).At, SnowcatBays.CatAt(shed[0], 2)) == 0f && summer.Trails.Count == 0, "TB-SN8",
                "no trails, no snow, no way over the snow: every machine stays in its bay");
            var ring = new List<SnowcatBox> { House(-100f, -20f, 60f, 6f), House(-100f, -100f, 60f, 6f), House(-40f, -60f, 6f, 60f), House(-160f, -60f, 6f, 60f) };
            SnowcatNight shut = Night(GroomResort(6, 12f, 0f), shed, DayWindowS, ring);
            Finish(shut);
            Check(shut.Drives.Any(d => d.Route != null) && shut.Drives.Where(d => d.Route != null).All(d => math.isfinite(d.Route.DurationS) && d.EndS <= DayWindowS), "TB-SN8",
                "a shed ringed by buildings: the machines still go out and come home");
            SnowcatNight tiny = Night(GroomResort(20, 38f, 0f), shed, 400f);
            Finish(tiny);
            Check(tiny.Done && tiny.Drives.All(d => d.EndS <= 400f), "TB-SN8", "a window that is far too short: fewer trails, home in time");
        }

        private static void Judge(string name, SnowcatNight n, List<SnowcatShed> sheds, List<SnowcatBox> boxes, float window, out int touch, out int drop)
        {
            const float dt = 0.1f;
            float worstMove = 0f, worstTurn = 0f, worstHome = 0f, late = 0f, inBox = 0f;
            touch = drop = 0;
            var text = new List<string>();
            foreach (SnowcatDrive d in n.Drives)
            {
                drop += d.Dropped;
                if (d.Route == null)
                    continue;
                late = math.max(late, d.EndS - window);
                SnowcatPlace was = d.At(0f);
                for (float t = dt; t <= window + 1f; t += dt)
                {
                    SnowcatPlace p = d.At(t);
                    float move = math.distance(p.At, was.At), most = math.max(p.SpeedMps, was.SpeedMps) * dt + SnowcatRoute.AccelMps2 * dt * dt;
                    worstMove = math.max(worstMove, move - most);
                    worstTurn = math.max(worstTurn, math.degrees(math.abs(p.YawRad - was.YawRad)) / dt);
                    foreach (SnowcatBox b in boxes)
                        if (b.Holds(p.At, 1.9f))
                            inBox += move;
                    was = p;
                }
                SnowcatPlace home = d.At(window);
                worstHome = math.max(worstHome, math.distance(home.At, SnowcatBays.CatAt(sheds[d.Shed], d.Bay)) + math.abs(SnowcatTrace.Wrap(home.YawRad - sheds[d.Shed].YawRad)));
                text.Add($"{d.Route.LengthM / 1000f:F1} km at {d.Route.CruiseMps:F1} in {d.Route.DurationS / 182.04f:F1} h from +{d.StartS:F0}{(d.MeetS > 0f ? $" MEETS {d.MeetS:F1} s" : "")}");
            }
            for (int i = 0; i < n.Drives.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    bool met = false;
                    for (float t = 0f; t < window && !met; t += 0.5f)
                    {
                        SnowcatPlace a = n.Drives[i].At(t), b = n.Drives[j].At(t);
                        met = math.distancesq(a.At, b.At) < 110f && SnowcatNight.Touch(a, b);
                        if (met)
                            text.Add($"MEET {i}/{j} at {t:F0} s ({a.At.x:F0}, {a.At.y:F0}) and ({b.At.x:F0}, {b.At.y:F0}), homes at {n.Drives[i].EndS:F0} and {n.Drives[j].EndS:F0}");
                    }
                    if (met)
                        touch++;
                }
            Console.WriteLine($"INFO  TB-SN {name}: {string.Join("; ", text)}");
            Check(worstMove < 0.02f, "TB-SN1", $"{name}: a move is {worstMove:F2} m longer than its speed");
            Check(worstTurn < 26f, "TB-SN1", $"{name}: a turn of {worstTurn:F1} degrees a second");
            Check(late <= 0f && worstHome < 0.05f, "TB-SN2", $"{name}: {late:F0} s late, {worstHome:F2} off its bay");
            Check(inBox < 0.5f, "TB-SN4", $"{name}: {inBox:F1} m through a building");
        }

        private static void SnowcatTurns()
        {
            var rnd = new System.Random(4);
            var ways = new SnowcatTurn.Way[6];
            float worst = 0f;
            int none = 0;
            for (int i = 0; i < 2000; i++)
            {
                var from = new float2((float)rnd.NextDouble() * 40f - 20f, (float)rnd.NextDouble() * 40f - 20f);
                float yaw = (float)rnd.NextDouble() * 20f - 10f, to = (float)rnd.NextDouble() * 7f;
                int n = SnowcatTurn.Ways(from, yaw, float2.zero, to, 4f, ways);
                if (n == 0)
                    none++;
                for (int k = 0; k < n; k++)
                {
                    float2 p = from;
                    float y = yaw;
                    for (int q = 0; q < 3; q++)
                    {
                        float m = ways[k].LengthM[q], b = ways[k].Bend[q];
                        p += b == 0f ? m * SnowcatTrace.Dir(y) : new float2(math.cos(y) - math.cos(y + b * m), math.sin(y + b * m) - math.sin(y)) / b;
                        y += b * m;
                    }
                    worst = math.max(worst, math.length(p) + 4f * math.abs(SnowcatTrace.Wrap(y - to)));
                }
            }
            Check(none == 0 && worst < 0.05f, "TB-SR1", $"2000 poses: {none} without a way, {worst:F3} m off at the end");
        }

        private static void Draw(SnowcatNight n, List<GroomTrail> trails, List<SnowcatBox> boxes, List<SnowcatShed> sheds, string file, List<SnowcatBox> marks = null)
        {
            string dir = Environment.GetEnvironmentVariable("SNOWCAT_SVG");
            if (string.IsNullOrEmpty(dir))
                return;
            var sb = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='-300 -1120 1300 1300'><rect x='-300' y='-1120' width='1300' height='1300' fill='white'/>\n");
            foreach (GroomTrail t in trails)
                for (int i = 1; i < t.Shape.Count; i++)
                    sb.AppendLine($"<line x1='{t.Shape.Pos[i - 1].x}' y1='{-t.Shape.Pos[i - 1].y}' x2='{t.Shape.Pos[i].x}' y2='{-t.Shape.Pos[i].y}' stroke='#cde' stroke-width='{t.Shape.Width[i]}'/>");
            foreach (SnowcatBox b in boxes.Concat(sheds.Select(s => SnowcatBays.Zone(s))))
                sb.AppendLine($"<polygon fill='#a65' points='{string.Join(" ", new[] { 0, 1, 3, 2 }.Select(k => b.Corner(k, 0f)).Select(p => $"{p.x},{-p.y}"))}'/>");
            string[] colors = { "red", "blue", "green", "purple", "orange", "teal", "black", "brown" };
            for (int i = 0; i < n.Drives.Count; i++)
                if (n.Drives[i].Route != null)
                    sb.AppendLine($"<polyline fill='none' stroke-width='0.8' stroke='{colors[i % 8]}' points='{string.Join(" ", Enumerable.Range(0, n.Drives[i].Route.Count).Select(k => n.Drives[i].Route.PointOf(k)).Select(p => $"{p.x:F1},{-p.y:F1}"))}'/>");
            foreach (SnowcatBox b in marks ?? new List<SnowcatBox>())
                sb.AppendLine($"<polygon fill='none' stroke='magenta' stroke-width='0.3' points='{string.Join(" ", new[] { 0, 1, 3, 2 }.Select(k => b.Corner(k, 0f)).Select(p => $"{p.x},{-p.y}"))}'/>");
            sb.Append("</svg>");
            File.WriteAllText(Path.Combine(dir, file), sb.ToString());
        }
    }
}
