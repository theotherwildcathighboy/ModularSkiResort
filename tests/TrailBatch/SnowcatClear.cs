// The snowcats keep clear of everything solid (SnowcatSpace.cs, SnowcatLane.cs; TB-SC).
// TB-SC1 random resorts with the real snow guns and masts (TrailPropRules), park features and halfpipes (TerrainParkRules), edge poles,
// signposts, gantries, boards, ropes, props placed by hand, fences and trees: the machine's whole outline, blade included, touches
// nothing where the trail leaves room for it. The same nights made blind (only the buildings are known, as before) touch many things.
// TB-SC2 guns along an edge give one line, not a wave. TB-SC3 an object in the middle: a wide swing, no sharp dodge. TB-SC4 a gantry is
// driven under when the machine fits, else around; a halfpipe is driven along its flat. TB-SC5 a trail that is too narrow: the middle,
// counted. TB-SC6 the order of the things changes nothing. TB-SC7 what a prop is in plan: its legs, not its lamps. TB-SC8 the machines
// without a shed. TB-SC9 the cost.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private sealed class Solid
        {
            public readonly List<SnowcatBox> Boxes = new List<SnowcatBox>();
            public readonly List<string> What = new List<string>();
            public readonly List<SnowcatPipe> Pipes = new List<SnowcatPipe>();

            public void Add(string what, SnowcatBox b)
            {
                Boxes.Add(b);
                What.Add(what);
            }

            /// <summary>Every box a machine can touch, the walls of the pipes too.</summary>
            public List<KeyValuePair<string, SnowcatBox>> All()
            {
                List<KeyValuePair<string, SnowcatBox>> all = Boxes.Select((b, i) => new KeyValuePair<string, SnowcatBox>(What[i], b)).ToList();
                foreach (SnowcatPipe p in Pipes)
                    for (int side = -1; side <= 1; side += 2)
                        all.Add(new KeyValuePair<string, SnowcatBox>("halfpipe wall", p.Wall(side)));
                return all;
            }
        }

        private static SnowcatBox Thing(float2 at, float2 axis, float halfX, float halfY) =>
            new SnowcatBox { Center = at, Axis = math.normalize(axis), Half = new float2(halfX, halfY) };

        private static float2 Side(TrailShape s, float[] arc, float at, float share, float shift, out float2 dir)
        {
            float2 left = TerrainParkRules.LeftAt(s, arc, at);
            dir = new float2(left.y, -left.x);
            return TrailRules.PointAt(s.Pos, arc, at) + (share * TerrainParkRules.WidthAt(s, arc, at) + shift) * left;
        }

        private static Solid Furnish(List<GroomTrail> list, List<SnowcatShed> sheds, List<SnowcatBox> houses, System.Random rnd, bool forest)
        {
            var solid = new Solid();
            foreach (SnowcatBox h in houses)
                solid.Add("building", h);
            float R(float a, float b) => a + (b - a) * (float)rnd.NextDouble();
            bool OnTrail(float2 p, int but, float margin)
            {
                for (int i = 0; i < list.Count; i++)
                    if (i != but && TrailRules.DistanceToSpine(list[i].Shape, p, out _, out float w) < 0.5f * w + margin)
                        return true;
                return false;
            }
            for (int t = 0; t < list.Count; t++)
            {
                TrailShape s = list[t].Shape;
                float[] arc = TrailRules.Arc(s.Pos);
                float len = arc[arc.Length - 1];
                bool groomed = list[t].NeedsGroomer;
                // guns, hydrants and masts as the game places them
                var props = new List<PlacedProp>();
                int own = t;
                TrailPropRules.Plan(s, null, groomed ? TrailRules.TrailGroomed : TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking | (t % 2 == 0 ? TrailRules.FlagLights : 0),
                                    100, p => OnTrail(p, own, 0f), null, props);
                foreach (PlacedProp p in props)
                    solid.Add(p.Class == RunPropDensityRules.ClassMast ? "mast" : "gun",
                              Thing(new float2(p.X, p.Z), new float2(p.FwdZ, -p.FwdX), p.Class == RunPropDensityRules.ClassMast ? 0.12f : 0.8f, p.Class == RunPropDensityRules.ClassMast ? 0.12f : 1.5f));
                for (float at = 10f; at < len - 10f; at += 50f)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float2 p = Side(s, arc, at, 0.5f * side, side * 1f, out float2 dir);
                        if (!OnTrail(p, t, 0f))
                            solid.Add("edge pole", Thing(p, dir, 0.03f, 0.03f));
                    }
                if (!groomed)
                    continue;
                // a gantry beside the trail near its top, a board at its foot, a signpost
                foreach ((string what, float at, float half) in new[] { ("gantry", 24f, 1.63f), ("board", len - 9f, 0.82f), ("signpost", R(0.3f, 0.7f) * len, 0.5f) })
                {
                    float2 p = Side(s, arc, at, rnd.Next(2) - 0.5f, 0f, out float2 dir);
                    float2 mid = TrailRules.PointAt(s.Pos, arc, at);
                    p += (1f + half) * math.normalizesafe(p - mid);
                    if (!OnTrail(p, t, half))
                        solid.Add(what, Thing(p, new float2(-dir.y, dir.x), half, 0.13f));
                }
                // park features and halfpipes where the game allows them
                var items = new List<ParkItem>();
                for (int k = 0; k < (t % 3 == 1 ? 7 : 0); k++)
                {
                    ParkSpec spec = TerrainParkRules.Palette[k == 0 ? TerrainParkRules.Palette.Length - 1 : rnd.Next(TerrainParkRules.Palette.Length - 1)];
                    var item = new ParkItem { Kind = spec.Kind, Size = spec.Size, AtM = R(30f, len - spec.LengthM - 20f), LateralM = R(-0.3f, 0.3f) * s.Width[0], Flags = TerrainParkRules.FeatureFlagLateral };
                    if (TerrainParkRules.Check(s, arc, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, null, items, -1, item, null, null) != ParkRefusal.None ||
                        !TerrainParkRules.Pose(s, arc, item, _ => 0f, out ParkPose pose))
                        continue;
                    items.Add(item);
                    if (spec.Kind == TerrainParkRules.KindPipe)
                        solid.Pipes.Add(new SnowcatPipe { Origin = pose.Pos.xz, Axis = pose.Axis, LengthM = spec.LengthM, WidthM = spec.WidthM });
                    else
                        solid.Add("feature", Thing(pose.Pos.xz + 0.5f * spec.LengthM * pose.Axis, pose.Axis, 0.5f * spec.LengthM + 0.4f, 0.5f * spec.WidthM + 0.4f));
                }
                // placed by hand, anywhere on the trail; a short fence; a closed entrance (its poles)
                for (int k = 0; k < 4; k++)
                {
                    float at = R(20f, len - 20f), y = R(-0.5f, 0.5f);
                    solid.Add("placed by hand", Thing(Side(s, arc, at, y, 0f, out float2 dir), new float2(R(-1f, 1f), 1.01f), R(0.2f, 1.2f), R(0.2f, 0.8f)));
                }
                {
                    float at = R(40f, len - 60f);
                    float2 p = Side(s, arc, at, 0.5f, 0f, out float2 dir);
                    solid.Add("fence", Thing(p + 12f * dir, dir, 12f, 0.25f));
                    if (t % 5 == 2)
                        for (int side = -1; side <= 1; side += 2)
                            solid.Add("rope pole", Thing(Side(s, arc, 8f, 0.5f * side, 0.5f * side, out dir), dir, 0.05f, 0.05f));
                }
            }
            if (forest)
                for (int k = 0; k < 9000; k++)
                {
                    var p = new float2(R(-350f, 1500f), R(-200f, 1200f));
                    float crown = R(1f, 3.5f);
                    bool byShed = sheds.Exists(s => math.distance(p, s.Origin) < 36f ||
                                                    math.distance(p, s.Door + math.saturate((-s.Door.y) / 100f) * new float2(0f, 0f)) < 36f || (math.abs(p.x - s.Door.x) < 14f && p.y > s.Door.y - 14f && p.y < 0f));
                    if (!byShed && !OnTrail(p, -1, 0.6f * crown))
                        solid.Add("tree", SnowcatThing.Tree(p, crown));
                }
            // nothing stands in a shed's lot, nor one thing in another's place
            for (int i = solid.Boxes.Count - 1; i >= houses.Count; i--)
                if (sheds.Exists(s => SnowcatSpace.Overlap(new SnowcatBox { Center = SnowcatBays.Zone(s).Center, Axis = SnowcatBays.Zone(s).Axis, Half = SnowcatBays.Zone(s).Half + 12f }, solid.Boxes[i])))
                {
                    solid.Boxes.RemoveAt(i);
                    solid.What.RemoveAt(i);
                }
            return solid;
        }

        /// <summary>Meters on which the outline touches a box. A place on or right beside a trail without room for the machine is counted
        /// apart: no offset, tried every quarter meter, lets the outline and 0.6 m pass within 12 m.</summary>
        private static float Contacts(SnowcatNight n, Solid solid, List<GroomTrail> list, out float narrow, Dictionary<string, float> by, List<string> where = null, List<SnowcatBox> marks = null)
        {
            var space = new SnowcatSpace();
            List<KeyValuePair<string, SnowcatBox>> all = solid.All();
            foreach (KeyValuePair<string, SnowcatBox> b in all)
                space.Add(b.Value);
            var near = new List<int>();
            float sum = 0f, tight = 0f;
            foreach (SnowcatDrive d in n.Drives.Where(d => d.Route != null))
                for (float t = 0f; t < d.Route.DurationS; t += 0.2f)
                {
                    SnowcatPlace p = d.Route.At(t);
                    if (!(p.SpeedMps > 0f))
                        continue;
                    SnowcatBox me = SnowcatSpace.Outline(p.At, p.YawRad, 0f);
                    float2 r = SnowcatSpace.Reach(me);
                    space.Near(p.At - r, p.At + r, near);
                    int hit = near.FindIndex(i => SnowcatSpace.Overlap(me, all[i].Value));
                    if (hit < 0)
                        continue;
                    string what = all[near[hit]].Key;
                    float m = 0.2f * p.SpeedMps;
                    if (!Roomy(list, space, p.At))
                    {
                        tight += m;
                        continue;
                    }
                    sum += m;
                    marks?.Add(me);
                    by[what] = (by.TryGetValue(what, out float was) ? was : 0f) + m;
                    if (where != null && where.Count < 60 && (where.Count == 0 || m_LastWhere != d || t > m_LastT + 8f))
                    {
                        m_LastWhere = d;
                        m_LastT = t;
                        where.Add($"{what} at ({p.At.x:F0}, {p.At.y:F0}) yaw {math.degrees(SnowcatTrace.Wrap(p.YawRad)):F0} after {t:F0} s");
                    }
                }
            narrow = tight;
            return sum;
        }

        private static SnowcatDrive m_LastWhere;
        private static float m_LastT;

        private static bool Roomy(List<GroomTrail> list, SnowcatSpace space, float2 p)
        {
            foreach (GroomTrail g in list)
            {
                if (TrailRules.DistanceToSpine(g.Shape, p, out float at, out float w) > 0.5f * w + 4f)
                    continue;
                float[] arc = TrailRules.Arc(g.Shape.Pos);
                float len = arc[arc.Length - 1];
                for (float s = math.max(0f, at - 12f); s <= math.min(len, at + 12f); s += 3f)
                {
                    bool free = false;
                    float width = TerrainParkRules.WidthAt(g.Shape, arc, s), room = 0.5f * width - SnowcatNight.HalfWidthM - 0.1f;
                    for (float y = -room; y <= room && !free; y += 0.25f)
                    {
                        float2 q = Side(g.Shape, arc, s, 0f, y, out float2 dir);
                        free = !space.Hits(SnowcatSpace.Outline(q, math.atan2(dir.x, dir.y), 0.6f), true);
                    }
                    if (!free)
                        return false;
                }
            }
            return true;
        }

        /// <summary>A straight trail from (0, 0) up to (0, 600), read among some boxes, with one line drawn.</summary>
        private static SnowcatLane LaneAmong(float width, IEnumerable<SnowcatBox> boxes, float share, float shift, params SnowcatPipe[] pipes)
        {
            var space = new SnowcatSpace();
            foreach (SnowcatBox b in boxes)
                space.Add(b);
            foreach (SnowcatPipe p in pipes)
                for (int side = -1; side <= 1; side += 2)
                    space.Add(p.Wall(side));
            var pos = new[] { new float2(0f, 0f), new float2(0f, 300f), new float2(0f, 600f) };
            var lane = new SnowcatLane(pos, new[] { width, width, width }, TrailRules.Arc(pos));
            foreach (int _ in lane.Read(space, new List<GroomerCenterline.LiftPiece>(), pipes.ToList()))
            {
            }
            foreach (int _ in lane.Draw(share, shift))
            {
            }
            return lane;
        }

        // TB-SC2..5: single lines on a straight trail
        private static void SnowcatLanes()
        {
            // guns on the right edge every 50 m; the outer lane of a 30 m trail wants 11.25 m
            var guns = new List<SnowcatBox>();
            for (float z = 100f; z <= 500f; z += 50f)
                guns.Add(House(14f, z, 0.8f, 1.5f));
            SnowcatLane outer = LaneAmong(30f, guns, 0.375f, 0f);
            float lo = float.MaxValue, hi = 0f, turned = 0f;
            for (float s = 100f; s <= 500f; s += 2f)
            {
                float y = math.abs(outer.Offset(s, 0.375f, 0f));
                lo = math.min(lo, y);
                hi = math.max(hi, y);
            }
            for (float s = 2f; s <= 598f; s += 2f)
                turned = math.max(turned, math.abs(outer.Offset(s + 2f, 0.375f, 0f) - outer.Offset(s - 2f, 0.375f, 0f)) / 4f);
            Check(hi - lo < 0.3f && hi < 14f - 0.8f - SnowcatNight.HalfWidthM && math.abs(outer.Offset(5f, 0.375f, 0f)) > 11f && turned < 0.15f, "TB-SC2",
                $"beside nine guns 50 m apart the lane stays at {lo:F1} to {hi:F1} m, one line; it swings 1 in {1f / turned:F0}");

            SnowcatLane round = LaneAmong(36f, new[] { House(0f, 300f, 2f, 2f) }, 0f, 0f);
            float at = math.abs(round.Offset(300f, 0f, 0f)), steep = 0f, first = 600f;
            for (float s = 2f; s <= 598f; s += 2f)
            {
                steep = math.max(steep, math.abs(round.Offset(s + 2f, 0f, 0f) - round.Offset(s - 2f, 0f, 0f)) / 4f);
                if (math.abs(round.Offset(s, 0f, 0f)) > 0.3f)
                    first = math.min(first, s);
            }
            Check(at > 2f + SnowcatNight.BoxKeepM && at < 9f && steep < 0.15f && first < 262f && round.Narrow == 0, "TB-SC3",
                $"a thing in the middle: it passes {at:F1} m beside its center, begins {300f - first:F0} m before it and swings at most 1 in {1f / steep:F0}");

            // two legs 14 m apart are driven between, legs 5 m apart around; a halfpipe along its flat
            float Beside(float half) => math.abs(LaneAmong(40f, new[] { House(-half, 300f, 0.2f, 0.2f), House(half, 300f, 0.2f, 0.2f) }, 0f, 0f).Offset(300f, 0f, 0f));
            var pipe = new SnowcatPipe { Origin = new float2(0.8f, 400f), Axis = new float2(0f, -1f), LengthM = 120f, WidthM = 35.29f };
            float off = 0f;
            foreach (float share in new[] { -0.375f, 0f, 0.375f })
            {
                SnowcatLane flat = LaneAmong(40f, new SnowcatBox[0], share, 0f, pipe);
                for (float s = 280f; s <= 400f; s += 4f)
                    off = math.max(off, math.abs(flat.Point(s, share, 0f).x - 0.8f));
            }
            Check(Beside(7f) < 0.5f && Beside(2.5f) > 2.7f + SnowcatNight.BoxKeepM && off < 1f, "TB-SC4",
                $"under wide legs {Beside(7f):F1} m from the middle, around narrow ones {Beside(2.5f):F1} m; in a halfpipe {off:F1} m from the middle of its flat");

            SnowcatLane narrow = LaneAmong(9f, new[] { House(0f, 300f, 1.5f, 1.5f) }, 0.25f, 0f);
            Check(narrow.Narrow > 0 && math.abs(narrow.Offset(300f, 0.25f, 0f)) < 0.1f && math.abs(narrow.Offset(200f, 0.25f, 0f)) > 1f, "TB-SC5",
                $"a trail too narrow to pass: the middle, {narrow.Narrow} rows counted");
        }

        // TB-SC6: the same night from a shuffled list
        private static void SnowcatOrder()
        {
            var rnd = new System.Random(4);
            List<GroomTrail> list = GroomResort(8, 18f, 0f, 3);
            var sheds = new List<SnowcatShed> { Cats(-110f, -80f, 0f, 3) };
            Solid solid = Furnish(list, sheds, new List<SnowcatBox>(), rnd, true);
            SnowcatNight a = Night(list, sheds, DayWindowS, solid.Boxes, null, 3, null, solid.Pipes);
            SnowcatNight b = Night(list, sheds, DayWindowS, solid.Boxes.OrderBy(_ => rnd.Next()).ToList(), null, 3, null, solid.Pipes);
            Finish(a);
            Finish(b);
            float worst = 0f;
            for (int i = 0; i < a.Drives.Count; i++)
                for (float t = 0f; t < DayWindowS; t += 7f)
                    worst = math.max(worst, math.distance(a.Drives[i].At(t).At, b.Drives[i].At(t).At));
            Check(worst == 0f && a.Drives.Any(d => d.Route != null), "TB-SC6", $"another order of the same things moves a machine {worst:F2} m");
        }

        // TB-SC7: the part of a prop that stands in the way
        private static void SnowcatThings()
        {
            float2 right = new float2(1f, 0f), at = new float2(10f, 20f);
            int N(float3 min, float3 max, float3 leg, float2 legAt, float over, out SnowcatBox a, out SnowcatBox b) => SnowcatThing.Boxes(min, max, leg, legAt, at, right, over, out a, out b);
            int gun = N(new float3(-0.7f, 0f, -0.7f), new float3(0.7f, 3f, 0.9f), 0f, 0f, 0f, out SnowcatBox g, out _);
            int mast = N(new float3(-0.8f, 0f, -0.45f), new float3(0.8f, 12f, 0.45f), new float3(0.23f, 11.5f, 0.23f), 0f, 0f, out SnowcatBox m, out _);
            int gate = N(new float3(-8f, 0f, -0.4f), new float3(8f, 7f, 0.4f), new float3(0.4f, 5.5f, 0.4f), new float2(7f, 0f), 0f, out SnowcatBox l, out SnowcatBox r);
            int low = N(new float3(-8f, 0f, -0.4f), new float3(8f, 4f, 0.4f), new float3(0.4f, 2.5f, 0.4f), new float2(7f, 0f), 0f, out SnowcatBox shut, out _);
            Check(gun == 1 && math.abs(g.Center.y - 20.1f) < 1e-3f && math.abs(g.Half.y - 0.8f) < 1e-3f && mast == 1 && m.Half.x < 0.12f && gate == 2 &&
                  math.abs(l.Center.x - 17f) < 1e-3f && math.abs(r.Center.x - 3f) < 1e-3f && low == 1 && math.abs(shut.Half.x - 8f) < 1e-3f, "TB-SC7",
                "a gun whole, a mast by its foot, a high gate by its two legs, a low one whole");
            Check(N(new float3(-1f, 0f, -1f), new float3(1f, 0.1f, 1f), 0f, 0f, 0f, out _, out _) == 0 && N(new float3(-1f, 4f, -1f), new float3(1f, 5f, 1f), 0f, 0f, 0f, out _, out _) == 0 &&
                  N(new float3(float.NaN), new float3(1f), 0f, 0f, 0f, out _, out _) == 0, "TB-SC7", "a flat mat, a thing high above and broken bounds are nothing");
            SnowcatBox tree = SnowcatThing.Tree(at, 9f), bush = SnowcatThing.Tree(at, 0.2f);
            Check(tree.Half.x == SnowcatThing.TreeMaxM && bush.Half.x == SnowcatThing.TreeMinM, "TB-SC7", "a tree is its trunk and the inner crown");
        }

        // TB-SC8: the machines without a shed
        private static void SnowcatAround()
        {
            var points = new List<float2>();
            for (float z = 0f; z <= 400f; z += 4f)
                points.Add(new float2(0f, z));
            var path = GroomerCenterline.Even(points, 24f);
            var none = new List<GroomerCenterline.LiftPiece>();
            var pipes = new List<SnowcatPipe>();
            var empty = new SnowcatSpace();
            GroomerPath same = SnowcatLane.Around(path, empty, none, pipes, out _);
            var space = new SnowcatSpace();
            foreach (SnowcatBox b in new[] { House(0f, 200f, 2f, 2f), House(2f, 402f, 1f, 1f), House(-4f, 90f, 1f, 1f) })
                space.Add(b);
            GroomerPath led = SnowcatLane.Around(path, space, none, pipes, out int narrow);
            float touched = 0f;
            for (float s = 0f; s <= led.LengthM; s += 0.5f)
            {
                float2 d = led.At(s + 1f) - led.At(s - 1f);
                touched += space.Hits(SnowcatSpace.Outline(led.At(s), math.atan2(d.x, d.y), 0f), false) ? 0.5f : 0f;
            }
            for (float turn = 0f; turn < 3.2f; turn += 0.1f)
                touched += space.Hits(SnowcatSpace.Outline(led.At(led.LengthM), turn, 0f), false) || space.Hits(SnowcatSpace.Outline(led.At(0f), turn, 0f), false) ? 1f : 0f;
            Check(ReferenceEquals(same, path) && touched == 0f && narrow == 0 && led.LengthM > 380f, "TB-SC8",
                $"a machine without a shed: {touched:F0} m in touch on {led.LengthM:F0} m, its turns at both ends too; the same path when nothing stands there");

            // a long one, on a worker in the game: 3 km of woods, a tree every 2 m on both sides, something in the middle every 60 m
            points.Clear();
            for (float z = 0f; z <= 3000f; z += 4f)
                points.Add(new float2(60f * math.sin(z / 200f), z));
            path = GroomerCenterline.Even(points, 30f);
            double best = double.MaxValue;
            for (int rep = 0; rep < 8; rep++)
            {
                var watch = Stopwatch.StartNew();
                space = new SnowcatSpace();
                for (float z = 0f; z <= 3000f; z += 2f)
                    for (int side = -1; side <= 1; side += 2)
                        space.Add(House(60f * math.sin(z / 200f) + side * 18f, z, 1.5f, 1.5f));
                for (float z = 100f; z <= 2900f; z += 60f)
                    space.Add(House(60f * math.sin(z / 200f) + 8f * math.sin(z), z, 1f, 3f));
                led = SnowcatLane.Around(path, space, none, pipes, out narrow);
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"INFO  TB-SC8 the way of a machine without a shed on 3 km among 3,000 things takes {best:F2} ms, narrow {narrow}");
            Check(best < 100.0, "TB-SC8", $"3 km take {best:F1} ms");
        }

        private static void SnowcatClearTests()
        {
            SnowcatLanes();
            SnowcatOrder();
            SnowcatThings();
            SnowcatAround();
            var rnd = new System.Random(23);
            float touched = 0f, tight = 0f, blind = 0f, km = 0f;
            int nights = 0, meets = 0, left = 0, narrow = 0, things = 0, own = 0, mended = 0, unmended = 0;
            var by = new Dictionary<string, float>();
            var blindBy = new Dictionary<string, float>();
            var where = new List<string>();
            double most = 0, sum = 0;
            for (int round = 0; round < 40; round++)
            {
                List<GroomTrail> list = GroomResort(4 + rnd.Next(17), 10f + 30f * (float)rnd.NextDouble(), 0f, round);
                var sheds = new List<SnowcatShed>();
                for (int k = 0; k <= rnd.Next(2); k++)
                    sheds.Add(Cats(-110f + 420f * k + rnd.Next(60), -80f - rnd.Next(50), rnd.Next(360), 1 + rnd.Next(4)));
                var houses = new List<SnowcatBox>();
                for (int k = 0; k < 4; k++)
                {
                    SnowcatBox b = House(-200f + 900f * (float)rnd.NextDouble(), -40f - 120f * (float)rnd.NextDouble(), 6f + rnd.Next(10), 6f + rnd.Next(8), rnd.Next(180));
                    if (sheds.TrueForAll(s => math.distance(b.Center, s.Origin) > 48f))
                        houses.Add(b);
                }
                Solid solid = Furnish(list, sheds, houses, rnd, round % 2 == 0);
                float window = round % 2 == 0 ? DayWindowS : NightWindowS;
                SnowcatNight n = null;
                var ms = new List<double>();
                for (int rep = 0; rep < 3; rep++)
                {
                    n = Night(list, sheds, window, solid.Boxes, null, round, null, solid.Pipes);
                    var watch = new Stopwatch();
                    int k = 0;
                    using (IEnumerator<int> it = n.Steps().GetEnumerator())
                        for (bool more = true; more; k++)
                        {
                            watch.Restart();
                            more = it.MoveNext();
                            double took = watch.Elapsed.TotalMilliseconds;
                            if (rep == 0)
                                ms.Add(took);
                            else
                                ms[k] = Math.Min(ms[k], took);
                        }
                }
                if (round > 3)
                {
                    most = Math.Max(most, ms.Max());
                    sum = Math.Max(sum, ms.Sum());
                }
                int before = where.Count;
                var marks = new List<SnowcatBox>();
                float here = Contacts(n, solid, list, out float close, by, where, marks);
                for (int k = before; k < where.Count; k++)
                    where[k] = $"round {round}: {where[k]}";
                if (here > 0f || n.Drives.Any(d => d.MeetS > 0f))
                    Draw(n, list, solid.All().Select(b => b.Value).ToList(), sheds, $"c{round}.svg", marks);
                touched += here;
                tight += close;
                own += n.Drives.Count(d => d.TouchM > 0f);
                blind += Contacts(Blind(list, sheds, houses, window, round), solid, list, out _, blindBy);
                km += n.Drives.Where(d => d.Route != null).Sum(d => d.Route.LengthM) / 1000f;
                nights++;
                things += solid.Boxes.Count;
                narrow += n.NarrowTrails;
                mended += n.Mended;
                unmended += n.Unmended;
                meets += n.Drives.Count(d => d.MeetS > 0f);
                left += n.Drives.Sum(d => d.Dropped);
            }
            string Table(Dictionary<string, float> d) => string.Join(", ", d.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value:F0} m"));
            Console.WriteLine($"INFO  TB-SC1 {nights} nights, {km:F0} km among {things} things: {touched:F1} m in touch where there is room ({Table(by)}), {tight:F0} m where there is none, " +
                              $"{narrow} narrow trail(s), {own} machine(s) say they touch, {meets} meet, {left} left out, {mended} pieces mended, {unmended} not; blind {blind:F0} m ({Table(blindBy)})");
            foreach (string w in where)
                Console.WriteLine("INFO  TB-SC1 " + w);
            Check(touched == 0f, "TB-SC1", $"{touched:F1} m in touch with something where there is room: {Table(by)}");
            Check(tight < 0.004f * 1000f * km, "TB-SC1", $"{tight:F0} m of {km:F0} km are in touch where the trail has no room");
            Check(blind > 1000f, "TB-SC1", $"the same nights without the things touch them for {blind:F0} m: the gate sees contacts");
            Check(meets == 0 && left == 0, "TB-SC1", $"{meets} machine(s) meet another, {left} trail(s) left out for time");
            Console.WriteLine($"INFO  TB-SC9 a night among up to 9,000 things costs at most {sum:F1} ms, one step at most {most:F2} ms");
            Check(most < 1.0, "TB-SC9", $"one step takes {most:F2} ms");
        }

        private static SnowcatNight Blind(List<GroomTrail> list, List<SnowcatShed> sheds, List<SnowcatBox> houses, float window, int night)
        {
            SnowcatNight n = Night(list, sheds, window, houses, null, night);
            Finish(n);
            return n;
        }
    }
}
