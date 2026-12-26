// Loose trail ends that join another trail: at the build, by the hub's Connect, in a conversion (TrailConvertRules, TrailEditRules.JoinLooseEnd).
// Held ends: TrailEndRules.Held. A bowl hosts nothing; a trail of the same group (one old run's network) hosts no sibling. A cat track's
// loose ends are listed and Connect joins them (graded, TrailSystem.TrackEarth.cs), but a trail built beside it never moves them.
// Listed: only an end where skiers do not get through (SkiLinkRules.Passes, the caller's passes test).
// Pure file: System + Unity.Mathematics (tests/TrailBatch LooseJoin.cs, tests/MigrationBatch JoinEnds.cs).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One loose end and its join: trail <see cref="Trail"/>'s start or end bent onto host <see cref="Host"/> (indices into the
    /// caller's lists), the new shape and the snap it lands on. <see cref="Both"/> (JoinsOnto only): both ends join, the shape holds both
    /// bends, Host and Snap are the start's.</summary>
    public struct LooseJoin
    {
        public int Trail;
        public bool AtStart, Both;
        public int Host;
        public SnapPoint Snap;
        public TrailShape Shape;
    }

    public static class TrailJoinRules
    {
        /// <summary>The loose ends of this kind join a trail built beside them, on its create: not a cat track's (its ground would have to be
        /// graded again unasked), not a bowl's.</summary>
        public static bool JoinsAtBuild(byte kind) => kind != TrailRules.TrailCatTrack && Connects(kind);

        /// <summary>The loose ends of this kind are listed and Connect joins them: any but a bowl.</summary>
        public static bool Connects(byte kind) => kind != TrailRules.TrailBowl;

        /// <summary>A trail of this kind may take a joined end: any but a bowl (its mask has no spine).</summary>
        public static bool Hosts(byte kind) => kind != TrailRules.TrailBowl;

        /// <summary>The join of one loose end of <paramref name="s"/> onto <paramref name="hosts"/> (TrailEditRules.JoinLooseEnd), null when
        /// nothing is in reach or the end already lies on a host. The caller checks TrailEndRules.Held first. <paramref name="boxes"/>: TrailBox.Of(hosts) or null.</summary>
        public static TrailShape JoinOnto(TrailShape s, bool atStart, IReadOnlyList<TrailShape> hosts, out SnapPoint snap,
                                          IReadOnlyList<TrailBox> boxes = null)
        {
            TrailShape j = TrailEditRules.JoinLooseEnd(s, atStart, hosts, -1, out snap, boxes);
            if (j == null || !snap.Snapped || snap.DistanceM <= TrailEditRules.HoldM)
                return null;
            return j;
        }

        /// <summary>The joins a new trail makes at build time: every end of the existing trails (<paramref name="shapes"/>,
        /// <paramref name="kinds"/>) that is loose (not TrailEndRules.Held over the existing trails and the lift stations) and in reach of one of the new
        /// shapes (<paramref name="added"/>, the trail or the pending pieces) bends onto the nearest. A new bowl hosts nothing. Trails in
        /// order, one entry per trail: a trail whose two ends join gets one entry with both bends (Both; the bends are at most 45 % of the
        /// trail each, so they never overlap). <paramref name="prune"/> false: every trail is scanned for every end (the reference the box
        /// skip must equal, tests only). <paramref name="refused"/> (a trail's index and its joined shape): true leaves that end loose, the
        /// other end still joins.</summary>
        public static List<LooseJoin> JoinsOnto(IReadOnlyList<TrailShape> shapes, IReadOnlyList<byte> kinds, IReadOnlyList<TrailShape> added,
                                                byte addedKind, IReadOnlyList<float2> liftTops, IReadOnlyList<float2> liftBottoms, bool prune = true,
                                                Func<int, TrailShape, bool> refused = null)
        {
            var r = new List<LooseJoin>();
            int n = shapes == null ? 0 : shapes.Count;
            if (n == 0 || added == null || added.Count == 0 || !Hosts(addedKind))
                return r;
            List<TrailBox> addedBoxes = prune ? TrailBox.Of(added) : null;
            var targets = new TrailEndTargets { LiftTops = liftTops, LiftBottoms = liftBottoms, Trails = shapes, Boxes = prune ? TrailBox.Of(shapes) : null };
            for (int i = 0; i < n; i++)
            {
                TrailShape s = shapes[i];
                if (s == null || s.Count < 2 || !JoinsAtBuild(kinds[i]))
                    continue;
                int n1 = s.Count - 1;
                SnapPoint snapTop = default, snapBottom = default;
                TrailShape top = null, both = null;
                if (!TrailEndRules.Held(true, s.Pos[0], s.Width[0], i, kinds[i], targets))
                    top = JoinOnto(s, true, added, out snapTop, addedBoxes);
                if (top != null && refused != null && refused(i, top))
                    top = null;
                if (!TrailEndRules.Held(false, s.Pos[n1], s.Width[n1], i, kinds[i], targets))
                    both = JoinOnto(top ?? s, false, added, out snapBottom, addedBoxes);
                if (both != null && refused != null && refused(i, both))
                    both = null;
                if (top != null)
                    r.Add(new LooseJoin { Trail = i, AtStart = true, Both = both != null, Host = snapTop.Target, Snap = snapTop, Shape = both ?? top });
                else if (both != null)
                    r.Add(new LooseJoin { Trail = i, AtStart = false, Host = snapBottom.Target, Snap = snapBottom, Shape = both });
            }
            return r;
        }

        /// <summary>Every loose end of the trails that a trail of another group could take (the hub's "Join loose end" and its band
        /// row): LooseEndsOf for each trail. The host index is into <paramref name="shapes"/>. <paramref name="prune"/>: as in JoinsOnto.
        /// <paramref name="buildings"/>, <paramref name="passes"/>: as in LooseEndsOf.</summary>
        public static List<LooseJoin> LooseEnds(IReadOnlyList<TrailShape> shapes, IReadOnlyList<byte> kinds, IReadOnlyList<long> groups,
                                                IReadOnlyList<float2> liftTops, IReadOnlyList<float2> liftBottoms, bool prune = true,
                                                IReadOnlyList<float2[]> buildings = null, Func<TrailShape, int, bool, bool> passes = null)
        {
            var r = new List<LooseJoin>();
            int n = shapes == null ? 0 : shapes.Count;
            var hosts = new List<TrailShape>();
            var map = new List<int>();
            List<TrailBox> boxes = prune ? TrailBox.Of(shapes) : null, hostBoxes = prune ? new List<TrailBox>(n) : null;
            for (int i = 0; i < n; i++)
                LooseEndsOf(i, shapes, kinds, groups, liftTops, liftBottoms, hosts, map, r, false, boxes, hostBoxes, buildings, null, passes);
            return r;
        }

        /// <summary>The loose ends of trail <paramref name="i"/> added to <paramref name="into"/>: each end that is not Held (over all
        /// trails and the lift stations) and joins (JoinOnto) a trail of another group (<paramref name="groups"/>: one key per trail,
        /// equal keys = one old run's network) that may host. <paramref name="chain"/>: the end's join starts from the start's joined
        /// shape (the hub applies both in one edit; the bends are at most 45 % of the trail each, so they never overlap). Returns how many.
        /// <paramref name="boxes"/> (TrailBox.Of(shapes)) with <paramref name="hostBoxes"/> (a scratch list) skip the trails out of reach:
        /// the same answer; null scans every trail. <paramref name="buildings"/>: the lots of the resort buildings (TrailEndTargets); null =
        /// not known yet, and then no end of a cat track counts as loose, since it may serve one. <paramref name="refused"/>: as in JoinsOnto.
        /// <paramref name="passes"/> (the shape, its index, at its start): true = skiers get through there as it is, so the end is not loose.</summary>
        public static int LooseEndsOf(int i, IReadOnlyList<TrailShape> shapes, IReadOnlyList<byte> kinds, IReadOnlyList<long> groups,
                                      IReadOnlyList<float2> liftTops, IReadOnlyList<float2> liftBottoms, List<TrailShape> hosts, List<int> map,
                                      List<LooseJoin> into, bool chain, IReadOnlyList<TrailBox> boxes = null, List<TrailBox> hostBoxes = null,
                                      IReadOnlyList<float2[]> buildings = null, Func<int, TrailShape, bool> refused = null,
                                      Func<TrailShape, int, bool, bool> passes = null)
        {
            TrailShape s = shapes[i];
            byte kind = kinds[i];
            if (s == null || s.Count < 2 || !Connects(kind) || (kind == TrailRules.TrailCatTrack && buildings == null))
                return 0;
            if (boxes == null || boxes.Count != shapes.Count)
                hostBoxes = null;
            HostsFor(i, shapes, kinds, groups, hosts, map, boxes, hostBoxes);
            var targets = new TrailEndTargets
            {
                LiftTops = liftTops, LiftBottoms = liftBottoms, Trails = shapes, Boxes = hostBoxes != null ? boxes : null, Buildings = buildings,
            };
            int found = 0;
            for (int e = 0; e < 2; e++)
            {
                bool atStart = e == 0;
                int k = atStart ? 0 : s.Count - 1;
                if (TrailEndRules.Held(atStart, s.Pos[k], s.Width[k], i, kind, targets))
                    continue;
                TrailShape j = JoinOnto(s, atStart, hosts, out SnapPoint snap, hostBoxes);
                if (j == null || (refused != null && refused(i, j)) || (passes != null && passes(s, i, atStart)))
                    continue;
                into.Add(new LooseJoin { Trail = i, AtStart = atStart, Host = map[snap.Target], Snap = snap, Shape = j });
                found++;
                if (chain)
                    s = j;
            }
            return found;
        }

        /// <summary>Two shapes with the same points, widths and flags (a join applies only to the trail its preview planned on).</summary>
        public static bool Same(TrailShape a, TrailShape b)
        {
            if (a == null || b == null || a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (math.any(math.abs(a.Pos[i] - b.Pos[i]) > 0.005f) || math.abs(a.Width[i] - b.Width[i]) > 0.005f || a.Flags[i] != b.Flags[i])
                    return false;
            return true;
        }

        /// <summary>The hosts of trail <paramref name="self"/>: every other trail that may host and is not of its group (with their boxes
        /// when <paramref name="hostBoxes"/> is given).</summary>
        private static void HostsFor(int self, IReadOnlyList<TrailShape> shapes, IReadOnlyList<byte> kinds, IReadOnlyList<long> groups,
                                     List<TrailShape> hosts, List<int> map, IReadOnlyList<TrailBox> boxes, List<TrailBox> hostBoxes)
        {
            hosts.Clear();
            map.Clear();
            hostBoxes?.Clear();
            long g = groups != null && self < groups.Count ? groups[self] : self;
            for (int k = 0; k < shapes.Count; k++)
            {
                if (k == self || shapes[k] == null || shapes[k].Count < 2 || !Hosts(kinds[k]))
                    continue;
                if (groups != null && k < groups.Count && groups[k] == g)
                    continue;
                hosts.Add(shapes[k]);
                map.Add(k);
                hostBoxes?.Add(boxes[k]);
            }
        }
    }
}
