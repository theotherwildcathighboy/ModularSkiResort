// T2b (PLAN-1.1 rev 7): the pure edit rules of the spine trails, TrailEditRules.cs. Cases TB-18..TB-24:
// - TB-18 control nodes: ends always count, the section around an arc, a node inserted (or an existing point promoted)
// - TB-19 the one-sided width handle (W16): the width by the full drag, the point by half, the far wall holds; a held end keeps its point;
//   the clamp; the drag read from a cursor
// - TB-20 the node handle regenerates the two sections next to the node only: every point outside them is unchanged
// - TB-21 snapping: a lift station within SnapLiftM wins over a trail; a trail end beats its spine; the reach; HoldM for saved ends; the raw
//   stroke and the smoothed shape pinned exactly onto the snaps
// - TB-22 junctions: chain, split, merge, shared start; distinct junction points; a network survives a height change (plan only)
// - TB-23 split, join, cut, and the paid split (shares add up exactly)
// - TB-24 the pinned band bit (W21): ClearPin clears only bit 8, PinnedBand reads it; FromLine (the cat-track center line)

using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static TrailShape Straight(float lengthM, float widthM = 30f) =>
            TrailRules.Line(new float2(0f, 0f), new float2(0f, lengthM), widthM);

        private static int InnerControl(TrailShape s, int which = 1)
        {
            int[] c = TrailEditRules.Controls(s);
            return c.Length > which + 1 ? c[which] : -1;
        }

        // TB-18: control nodes
        private static void EditControls()
        {
            TrailShape s = Straight(200f);
            int[] c = TrailEditRules.Controls(s);
            Check(c.Length >= 3 && c[0] == 0 && c[c.Length - 1] == s.Count - 1, "TB-18a", $"controls {string.Join(",", c)} of {s.Count}: ends must count");
            var noFlags = TrailEditRules.Copy(s);
            for (int i = 0; i < noFlags.Count; i++)
                noFlags.Flags[i] = 0;
            Check(TrailEditRules.Controls(noFlags).Length == 2, "TB-18b", "without flags only the two ends are control nodes");
            TrailEditRules.SectionAt(s, 72f, out int fk, out int tk);
            float[] arc = TrailRules.Arc(s.Pos);
            Check(TrailEditRules.IsControl(s, fk) && TrailEditRules.IsControl(s, tk) && arc[fk] <= 72f && arc[tk] >= 72f, "TB-18c",
                  $"section at 72 m = {fk}..{tk} ({arc[fk]:F0}..{arc[tk]:F0} m)");
            TrailShape ins = TrailEditRules.InsertNode(s, 73f, out int k);
            Check(ins.Count == s.Count + 1 && TrailEditRules.IsControl(ins, k) && Near(TrailRules.Arc(ins.Pos)[k], 73f, 0.01f), "TB-18d",
                  $"insert at 73 m: count {ins.Count}, node {k}");
            TrailShape pro = TrailEditRules.InsertNode(s, 81f, out int k2);
            Check(pro.Count == s.Count && k2 == 8 && TrailEditRules.IsControl(pro, 8), "TB-18e",
                  $"insert 1 m from a point promotes it (count {pro.Count}, node {k2})");
            Check(!TrailEditRules.IsControl(s, 8), "TB-18f", "InsertNode changed its input");
        }

        // TB-19: the one-sided width handle (W16)
        private static void EditWidth()
        {
            TrailShape s = Straight(200f, 30f);
            int k = InnerControl(s);
            float2 farWall = TrailEditRules.EdgePoint(s, k, false);
            TrailShape w = TrailEditRules.EdgeDrag(s, k, true, 10f, false, out int nk, out float applied);
            Check(w != null && Near(applied, 10f, 1e-4f) && Near(w.Width[nk], 40f, 1e-3f), "TB-19a", $"width 30 + drag 10 = {w?.Width[nk]}");
            Check(w != null && Near(math.distance(w.Pos[nk], s.Pos[k]), 5f, 1e-3f), "TB-19b", "the point moves half the drag");
            Check(w != null && math.distance(TrailEditRules.EdgePoint(w, nk, false), farWall) < 1e-3f, "TB-19c", "the far wall holds");
            Check(w != null && (w.Flags[nk] & TrailRules.PointWidthByHand) != 0, "TB-19d", "the node is marked width-by-hand");
            TrailShape h = TrailEditRules.EdgeDrag(s, 0, true, 10f, true, out int hk, out _);
            Check(h != null && hk == 0 && math.distance(h.Pos[0], s.Pos[0]) < 1e-5f && Near(h.Width[0], 40f, 1e-3f), "TB-19e",
                  "a held (snapped) end keeps its point and changes the width only");
            TrailShape c = TrailEditRules.EdgeDrag(s, k, false, -100f, false, out int ck, out float ca);
            Check(c != null && Near(c.Width[ck], TrailRules.MinWidthM, 1e-3f) && Near(ca, TrailRules.MinWidthM - 30f, 1e-3f), "TB-19f",
                  $"clamped to the minimum width (applied {ca})");
            float2 cursor = TrailEditRules.EdgePoint(s, k, true) + TrailEditRules.LeftNormal(s.Pos, k) * 7f;
            Check(Near(TrailEditRules.EdgeDragOf(s, k, true, cursor), 7f, 1e-3f), "TB-19g", "the drag read from a cursor 7 m past the wall");
            Check(TrailEditRules.EdgeDrag(s, 3, true, 5f, false, out _, out _) == null || TrailEditRules.IsControl(s, 3), "TB-19h",
                  "a non-control point has no width handle");
            Check(TrailRules.Refusal(w) == null, "TB-19i", "the widened trail is a valid trail");
        }

        // TB-20: regeneration is local to the two sections next to the node
        private static void EditLocality()
        {
            TrailShape s = Straight(400f, 30f);
            int[] c = TrailEditRules.Controls(s);
            int mid = c.Length / 2;
            int k = c[mid], a = c[mid - 1], b = c[mid + 1];
            float2 to = s.Pos[k] + new float2(25f, 0f);
            TrailShape m = TrailEditRules.MoveNode(s, k, to, out int nk);
            Check(m != null && math.distance(m.Pos[nk], to) < 1e-5f, "TB-20a", "the node sits where it was dropped");
            bool before = true, after = true;
            for (int i = 0; i <= a && m != null; i++)
                before &= math.distance(m.Pos[i], s.Pos[i]) < 1e-6f && m.Width[i] == s.Width[i] && m.Flags[i] == s.Flags[i];
            int tail = s.Count - b;
            for (int i = 0; i < tail && m != null; i++)
                after &= math.distance(m.Pos[m.Count - 1 - i], s.Pos[s.Count - 1 - i]) < 1e-6f;
            Check(before, "TB-20b", "points up to the previous control node unchanged");
            Check(after, "TB-20c", "points from the next control node on unchanged");
            bool smooth = true;
            for (int i = 1; i < (m?.Count ?? 0); i++)
                smooth &= math.distance(m.Pos[i - 1], m.Pos[i]) <= TrailRules.PointStepM * 1.6f;
            Check(smooth, "TB-20d", "the regenerated sections keep about the point step");
            Check(TrailEditRules.MoveNode(s, k + 1 == b ? k - 1 : k + 1, to, out _) == null, "TB-20e", "a non-control point has no node handle");
            TrailShape e = TrailEditRules.MoveNode(s, s.Count - 1, s.Pos[s.Count - 1] + new float2(0f, 20f), out int ek);
            Check(e != null && ek == e.Count - 1 && Near(TrailRules.LengthM(e), 420f, 1f), "TB-20f", "an end node moves the end");
        }

        // TB-21: snapping
        private static void EditSnap()
        {
            var tops = new List<float2> { new float2(0f, 0f) };
            var bottoms = new List<float2> { new float2(0f, 500f) };
            var trails = new List<TrailShape> { TrailRules.Line(new float2(-200f, 100f), new float2(200f, 100f), 30f) };
            SnapPoint s1 = TrailEditRules.SnapStart(new float2(10f, 5f), tops, trails, -1);
            Check(s1.Kind == SnapKind.LiftTop && s1.OnLift && math.all(s1.Pos == tops[0]), "TB-21a", $"lift top within 25 m: {s1.Kind}");
            var crossing = new List<TrailShape> { TrailRules.Line(new float2(-100f, 0f), new float2(100f, 0f), 30f) };
            SnapPoint s2 = TrailEditRules.SnapStart(new float2(5f, 0f), tops, crossing, -1);
            Check(s2.Kind == SnapKind.LiftTop, "TB-21b", "a lift station wins over a trail under it");
            SnapPoint s3 = TrailEditRules.SnapStart(new float2(50f, 110f), tops, trails, -1);
            Check(s3.Kind == SnapKind.TrailSpine && s3.Target == 0 && Near(s3.Pos.y, 100f, 1e-3f) && Near(s3.AtM, 250f, 1e-2f), "TB-21c",
                  $"onto the spine: {s3.Kind} at {s3.AtM}");
            SnapPoint s4 = TrailEditRules.SnapEnd(new float2(190f, 105f), bottoms, trails, -1);
            Check(s4.Kind == SnapKind.TrailEnd && math.all(s4.Pos == trails[0].Pos[trails[0].Count - 1]), "TB-21d", "a trail end beats its spine");
            SnapPoint s5 = TrailEditRules.SnapEnd(new float2(50f, 125f), bottoms, trails, -1);
            Check(!s5.Snapped, "TB-21e", "25 m off a 30 m trail is out of reach (15 + 4 m)");
            SnapPoint s6 = TrailEditRules.SnapEnd(new float2(50f, 110f), bottoms, trails, 0);
            Check(!s6.Snapped, "TB-21f", "the trail being edited is skipped");
            SnapPoint h1 = TrailEditRules.Held(new float2(0.4f, 0f), true, tops, bottoms, trails, -1);
            SnapPoint h2 = TrailEditRules.Held(new float2(3f, 0f), true, tops, bottoms, trails, -1);
            Check(h1.Snapped && !h2.Snapped, "TB-21g", "a saved end counts as held within HoldM only");
            var raw = new List<float3> { new float3(8f, 3f, 20f), new float3(8f, 60f, 20f), new float3(4f, 495f, 20f) };
            List<float3> snapped = TrailEditRules.SnapRaw(raw, s1, TrailEditRules.SnapEnd(new float2(4f, 495f), bottoms, null, -1));
            Check(math.all(snapped[0].xy == tops[0]) && math.all(snapped[2].xy == bottoms[0]) && snapped[0].z == 20f, "TB-21h",
                  "the raw stroke's ends move onto the snaps, width kept");
            TrailShape shape = TrailRules.Line(new float2(0.3f, 0.2f), new float2(0.1f, 499.7f), 20f);
            TrailEditRules.PinEnds(shape, s1, TrailEditRules.SnapEnd(new float2(4f, 495f), bottoms, null, -1));
            Check(math.all(shape.Pos[0] == tops[0]) && math.all(shape.Pos[shape.Count - 1] == bottoms[0]), "TB-21i", "the shape's ends pinned exactly");
        }

        /// <summary>The SL-TR6 network in plan: 6 trails, 3 junction points, one of them a cat track (index 5). SaveBatch keeps a copy.</summary>
        internal static List<TrailShape> Network()
        {
            var a = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 40f);        // 0 the trunk
            var b = TrailRules.Line(new float2(0f, 400f), new float2(0f, 700f), 40f);      // 1 chains from the trunk's end
            var c = TrailRules.Line(new float2(0f, 200f), new float2(250f, 450f), 30f);    // 2 splits off the trunk at 200 m
            var d = TrailRules.Line(new float2(-300f, 100f), new float2(0f, 200f), 30f);   // 3 merges into the trunk at 200 m (same point)
            var e = TrailRules.Line(new float2(250f, 150f), new float2(0f, 400f), 30f);    // 4 ends at the trunk's end: chains into 1
            var f = TrailRules.Line(new float2(-300f, 100f), new float2(-300f, 600f), 10f); // 5 cat track, shares 3's start
            return new List<TrailShape> { a, b, c, d, e, f };
        }

        // TB-22: junctions
        private static void EditJunctions()
        {
            List<TrailShape> net = Network();
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(net, js);
            int chain = 0, split = 0, merge = 0, shared = 0, sharedEnd = 0;
            foreach (TrailJunction j in js)
            {
                if (j.Kind == JunctionKind.Chain) chain++;
                if (j.Kind == JunctionKind.Split) split++;
                if (j.Kind == JunctionKind.Merge) merge++;
                if (j.Kind == JunctionKind.SharedStart) shared++;
                if (j.Kind == JunctionKind.SharedEnd) sharedEnd++;
            }
            // 0->1 and 4->1 chain, 0 and 4 share an end; 2 splits off 0, 3 merges into 0 and meets 2's start (a chain 3->2); 3 and 5 share a start
            Check(chain == 3 && split == 1 && merge == 1 && shared == 1 && sharedEnd == 1 && js.Count == 7, "TB-22a",
                  $"kinds: chain {chain}, split {split}, merge {merge}, shared start {shared}, shared end {sharedEnd} ({js.Count} total)");
            int points = TrailEditRules.JunctionPoints(js);
            Check(points == 3, "TB-22b", $"distinct junction points {points}, want 3 (the trunk at 400 m and 200 m, the shared start)");
            var again = new List<TrailJunction>();
            TrailEditRules.FindJunctions(net, again);
            bool same = again.Count == js.Count;
            for (int i = 0; same && i < js.Count; i++)
                same = again[i].Kind == js[i].Kind && again[i].From == js[i].From && again[i].To == js[i].To;
            Check(same, "TB-22c", "the census is deterministic");
            var moved = Network();
            moved[3] = TrailRules.Line(new float2(-300f, 100f), new float2(-20f, 200f), 30f);
            TrailEditRules.FindJunctions(moved, again);
            Check(again.Count == js.Count - 2, "TB-22d", $"an end moved 20 m off the trunk drops its merge and chain ({again.Count})");

            // TB-22e: the box test leaves the list as the plain scan gives it: same junctions, same order, same numbers
            var rnd = new System.Random(2212);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            float[] gaps = { 0f, 0.5f, 0.9f, 1f, 1.1f, 1.9f, 2f, 2.1f, 15f };
            int nets = 400, found = 0, wrong = 0;
            var plain = new List<TrailJunction>();
            for (int k = 0; k < nets; k++)
            {
                var shift = new float2(R(-7000f, 7000f), R(-7000f, 7000f));
                var shapes = new List<TrailShape>();
                int count = 3 + rnd.Next(12);
                for (int i = 0; i < count; i++)
                {
                    float2 from = shift + new float2(R(-600f, 600f), R(-600f, 600f)), to = shift + new float2(R(-600f, 600f), R(-600f, 600f));
                    float2 Near()
                    {
                        TrailShape o = shapes[rnd.Next(shapes.Count)];
                        int at = rnd.Next(4) == 0 ? 0 : rnd.Next(4) == 0 ? o.Count - 1 : rnd.Next(o.Count);
                        float angle = rnd.Next(2) == 0 ? rnd.Next(4) * math.PI * 0.5f : R(0f, 2f * math.PI);
                        return o.Pos[at] + gaps[rnd.Next(gaps.Length)] * new float2(math.cos(angle), math.sin(angle));
                    }
                    if (i > 0 && rnd.Next(3) > 0) from = Near();
                    if (i > 0 && rnd.Next(3) > 0) to = Near();
                    if (rnd.Next(6) == 0) to.x = from.x;   // a box without a width
                    shapes.Add(TrailRules.Line(from, to, R(8f, 60f)));
                }
                if (k % 7 == 0) shapes.Insert(rnd.Next(shapes.Count), null);
                TrailEditRules.FindJunctions(shapes, again);
                PlainJunctions(shapes, plain);
                found += plain.Count;
                bool equal = plain.Count == again.Count;
                for (int i = 0; equal && i < plain.Count; i++)
                    equal = plain[i].Kind == again[i].Kind && plain[i].From == again[i].From && plain[i].To == again[i].To &&
                            plain[i].FromStart == again[i].FromStart && plain[i].AtM == again[i].AtM && math.all(plain[i].Pos == again[i].Pos);
                if (!equal) wrong++;
            }
            Check(wrong == 0 && found > 1000, "TB-22e", $"box test against the plain scan: {wrong} of {nets} networks differ, {found} junctions");
        }

        /// <summary>TB-20h: the handles grow with the camera's zoom, within their limits, and the dots across a trail stay apart.</summary>
        private static void HandleSizes()
        {
            Check(TrailEditRules.HandleScale(0f) == 1f && TrailEditRules.HandleScale(TrailEditRules.HandleZoomM) == 1f && TrailEditRules.HandleScale(float.NaN) == 1f,
                  "TB-20h", "plain size near the ground and at an unknown zoom");
            Check(math.abs(TrailEditRules.HandleScale(900f) - 2f) < 1e-4f && TrailEditRules.HandleScale(1e6f) == TrailEditRules.HandleMaxScale, "TB-20h", "twice the size at zoom 900, then a limit");
            bool grows = true, apart = true, seen = true;
            for (float zoom = 50f; zoom < 4000f; zoom += 50f)
            {
                float k = TrailEditRules.HandleScale(zoom);
                grows &= k >= TrailEditRules.HandleScale(zoom - 50f) && TrailEditRules.HandleReachM(k) >= TrailEditRules.HandlePickM && TrailEditRules.HandleReachM(k) <= 2f * TrailEditRules.HandlePickM;
                for (float w = TrailRules.MinWidthM; w <= TrailRules.MaxWidthM; w += 1f)
                {
                    float node = TrailEditRules.HandleDotM(TrailEditRules.NodeDotM, k, w), wall = TrailEditRules.HandleDotM(TrailEditRules.WallDotM, k, w);
                    seen &= node >= TrailEditRules.NodeDotM && wall >= TrailEditRules.WallDotM;
                    apart &= node + wall <= math.max(w, TrailEditRules.NodeDotM + TrailEditRules.WallDotM) + 1e-3f;
                }
            }
            Check(grows && apart && seen, "TB-20h", $"over zoom and width: grows {grows}, dots apart {apart}, never under the plain size {seen}");
        }

        /// <summary>FindJunctions without the box test (TB-22e).</summary>
        private static void PlainJunctions(List<TrailShape> shapes, List<TrailJunction> into)
        {
            const float hold = TrailEditRules.HoldM;
            into.Clear();
            for (int i = 0; i < shapes.Count; i++)
                for (int e = 0; e < 2 && shapes[i] != null; e++)
                    for (int j = 0; j < shapes.Count; j++)
                    {
                        TrailShape a = shapes[i], b = shapes[j];
                        if (j == i || b == null)
                            continue;
                        bool start = e == 0;
                        float2 p = start ? a.Pos[0] : a.Pos[a.Count - 1];
                        float ds = math.distance(p, b.Pos[0]), de = math.distance(p, b.Pos[b.Count - 1]);
                        if (ds <= hold || de <= hold)
                        {
                            bool onStart = ds <= de;
                            if (!start && onStart)
                                into.Add(new TrailJunction { Kind = JunctionKind.Chain, From = i, To = j, FromStart = false, AtM = 0f, Pos = p });
                            else if (start == onStart && i < j)
                                into.Add(new TrailJunction { Kind = start ? JunctionKind.SharedStart : JunctionKind.SharedEnd, From = i, To = j,
                                                             FromStart = start, AtM = onStart ? 0f : TrailRules.LengthM(b), Pos = p });
                            continue;
                        }
                        float d = TrailRules.DistanceToSpine(b, p, out float at, out _);
                        if (d <= hold)
                            into.Add(new TrailJunction { Kind = start ? JunctionKind.Split : JunctionKind.Merge, From = i, To = j, FromStart = start, AtM = at, Pos = p });
                    }
        }

        // TB-23: split, join, cut, paid split
        private static void EditSections()
        {
            TrailShape s = Straight(300f, 30f);
            int k = InnerControl(s, 2);
            Check(TrailEditRules.Split(s, k, out TrailShape head, out TrailShape tail), "TB-23a", "split at an inner control node");
            Check(head != null && tail != null && Near(TrailRules.LengthM(head) + TrailRules.LengthM(tail), 300f, 0.01f) &&
                  math.all(head.Pos[head.Count - 1] == tail.Pos[0]), "TB-23b", "the pieces add up and meet at the node");
            Check(!TrailEditRules.Split(s, 0, out _, out _) && !TrailEditRules.Split(s, s.Count - 1, out _, out _), "TB-23c", "no split at an end");
            Check(!TrailEditRules.Split(Straight(50f), InnerControl(Straight(50f), 0) is int x && x > 0 ? x : 1, out _, out _), "TB-23d",
                  "a piece under the minimum length refuses the split");
            TrailShape j = TrailEditRules.Join(head, tail);
            bool back = j != null && j.Count == s.Count;
            for (int i = 0; back && i < s.Count; i++)
                back = math.distance(j.Pos[i], s.Pos[i]) < 1e-4f && Near(j.Width[i], s.Width[i], 1e-4f);
            Check(back, "TB-23e", "split then join gives the trail back");
            Check(j != null && TrailEditRules.IsControl(j, head.Count - 1), "TB-23f", "the joint is a control node");
            TrailShape far = TrailRules.Line(new float2(0f, 320f), new float2(0f, 500f), 30f);
            Check(TrailEditRules.Join(s, far) == null, "TB-23g", "a 20 m gap does not join");
            TrailShape near = TrailRules.Line(new float2(6f, 308f), new float2(0f, 500f), 30f);
            TrailShape jn = TrailEditRules.Join(s, near);
            Check(jn != null && math.distance(jn.Pos[s.Count - 1], new float2(3f, 304f)) < 1e-3f, "TB-23h", "a 10 m gap joins at the midpoint");
            int[] c = TrailEditRules.Controls(s);
            Check(TrailEditRules.Cut(s, c[1], c[2], out TrailShape ch, out TrailShape ct) && ch != null && ct != null &&
                  math.all(ch.Pos[ch.Count - 1] == s.Pos[c[1]]) && math.all(ct.Pos[0] == s.Pos[c[2]]), "TB-23i", "a middle section cut leaves two pieces");
            Check(TrailEditRules.Cut(s, 0, c[1], out TrailShape h0, out TrailShape t0) && h0 == null && t0 != null, "TB-23j",
                  "cutting the first section leaves the tail only");
            Check(!TrailEditRules.Cut(s, c[2], c[1], out _, out _), "TB-23k", "out of order refused");
            int[] p = TrailEditRules.SplitPaid(1000, new[] { 1f, 2f, 1f });
            Check(p[0] == 250 && p[1] == 500 && p[2] == 250, "TB-23l", $"by area: {string.Join(",", p)}");
            int[] q = TrailEditRules.SplitPaid(1001, new[] { 1f, 1f, 1f });
            Check(q[0] + q[1] + q[2] == 1001, "TB-23m", $"the shares add up exactly: {string.Join(",", q)}");
            int[] z = TrailEditRules.SplitPaid(-5, new[] { 1f, 1f });
            int[] ev = TrailEditRules.SplitPaid(9, new[] { 0f, 0f, 0f });
            Check(z[0] == 0 && z[1] == 0 && ev[0] + ev[1] + ev[2] == 9, "TB-23n", "negative paid reads 0; zero areas split evenly");
        }

        // TB-24: the pinned band bit, FromLine
        private static void EditPin()
        {
            Check(TrailRules.FlagBandPinned == 1 << 8 && (TrailRules.FlagBandPinned & 0xFF) == 0, "TB-24a", "the pin is bit 8, clear of bits 0-7");
            Check(TrailEditRules.ClearPin(0x1FF) == 0xFF && TrailEditRules.ClearPin(0x7E00 | 0x100) == 0x7E00, "TB-24b",
                  "ClearPin clears bit 8 only (spare bits kept)");
            Check(TrailEditRules.PinnedBand(TrailRules.FlagBandPinned, 3, out SlopeBand b) && b == SlopeBand.Black, "TB-24c", "pinned black");
            Check(!TrailEditRules.PinnedBand(0, 3, out _), "TB-24d", "no bit: rated from geometry");
            Check(!TrailEditRules.PinnedBand(TrailRules.FlagBandPinned, 0, out _) && !TrailEditRules.PinnedBand(TrailRules.FlagBandPinned, 9, out _),
                  "TB-24e", "a rating outside 1-4 is no pin");
            var line = new List<float2> { new float2(0f, 0f), new float2(40f, 30f), new float2(80f, 120f), new float2(60f, 260f) };
            TrailShape s = TrailEditRules.FromLine(line, 10f);
            Check(s != null && math.all(s.Pos[0] == line[0]) && math.all(s.Pos[s.Count - 1] == line[3]), "TB-24f", "FromLine keeps the ends exactly");
            bool w = s != null;
            for (int i = 0; w && i < s.Count; i++)
                w = Near(s.Width[i], 10f, 1e-4f);
            Check(w && TrailRules.Refusal(s) == null && TrailEditRules.Controls(s).Length >= 3, "TB-24g", "one width, valid, control nodes");
            Check(TrailEditRules.FromLine(new List<float2> { new float2(1f, 1f) }, 10f) == null, "TB-24h", "one point is no line");
            TrailShape narrow = TrailEditRules.FromLine(line, 2f);
            Check(narrow != null && Near(narrow.Width[0], TrailRules.MinWidthM, 1e-4f), "TB-24i", "the width is clamped to the trail range");
        }

        /// <summary>Wave 1 round 5 (WAVE1-MERGE 5.9: an undone delete refunded twice): the money of an action plus its undo nets 0, and
        /// doing the action again books the action alone. TrailSystem books StepMoney through TryPay / AddMoney and UndoMoney on undo.
        /// There is no redo command: a redo is the action done again.</summary>
        private static void EditUndoMoney()
        {
            int fee = TrailRules.Fee(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 25000f);
            // create: TryPay(fee), UndoStep.Charged = ChargedForCost(fee)
            int create = TrailRules.ChargedForCost(fee);
            Check(fee > 0 && TrailRules.StepMoney(create) == -fee, "TB-25a", $"a create takes its fee {fee}");
            Check(TrailRules.StepMoney(create) + TrailRules.UndoMoney(create) == 0 && TrailRules.UndoMoney(create) == fee, "TB-25b",
                  "create + undo nets 0 (the undo gives the fee back)");
            Check(TrailRules.StepMoney(create) + TrailRules.UndoMoney(create) + TrailRules.StepMoney(create) == -fee, "TB-25c",
                  "create + undo + redo = the create alone");
            // delete: AddMoney(Refund(m_Paid)), Charged = ChargedForRefund(refund)
            int refund = TrailRules.Refund(fee);
            int del = TrailRules.ChargedForRefund(refund);
            Check(TrailRules.StepMoney(del) == refund && refund == fee, "TB-25d", "a delete refunds m_Paid");
            Check(TrailRules.StepMoney(del) + TrailRules.UndoMoney(del) == 0 && TrailRules.UndoMoney(del) == -refund, "TB-25e",
                  "delete + undo nets 0 (the undo charges the refund back, never refunds twice)");
            Check(TrailRules.StepMoney(del) + TrailRules.UndoMoney(del) + TrailRules.StepMoney(del) == refund, "TB-25f",
                  "delete + undo + redo = the delete alone");
            // cut: the middle section's share of m_Paid comes back (SplitPaid by plan area), Charged = ChargedForRefund(refund)
            int[] paid = TrailEditRules.SplitPaid(fee, new[] { 4000f, 6000f, 15000f });
            int cutRefund = TrailRules.Refund(fee - paid[0] - paid[1]);
            int cut = TrailRules.ChargedForRefund(cutRefund);
            Check(cutRefund > 0 && cutRefund < fee && TrailRules.StepMoney(cut) == cutRefund, "TB-25g", $"a cut refunds the cut share {cutRefund} of {fee}");
            Check(TrailRules.StepMoney(cut) + TrailRules.UndoMoney(cut) == 0, "TB-25h", "cut + undo nets 0");
            Check(TrailRules.StepMoney(cut) + TrailRules.UndoMoney(cut) + TrailRules.StepMoney(cut) == cutRefund, "TB-25i",
                  "cut + undo + redo = the cut alone");
            // an edit charge and a free split follow the same rule
            int edit = TrailRules.ChargedForCost(TrailRules.EditCharge(fee, fee + 700, out _));
            Check(TrailRules.StepMoney(edit) + TrailRules.UndoMoney(edit) == 0 && TrailRules.UndoMoney(edit) == 700 &&
                  TrailRules.UndoMoney(0) == 0, "TB-25j", "edit + undo nets 0; a free split books nothing");
            // the field sequence: create, delete, undo the delete, undo the create: the city ends where it started
            int city = 0;
            city += TrailRules.StepMoney(create);
            city += TrailRules.StepMoney(del);
            city += TrailRules.UndoMoney(del);
            city += TrailRules.UndoMoney(create);
            Check(city == 0, "TB-25k", $"create, delete, undo, undo: the city is back to its start ({city})");
        }
    }
}
