// SnowCapacityRules: which snow guns of one ski area the pump houses feed right now. Pure (Unity.Mathematics only), tests/TrailBatch runs it
// headless (TB-PU). The pumps of a ski area are pooled; distance does not count. Cold air makes more snow from the same water.
// Two readers: Assign (the snow model, every pass of TrailSnowSystem) and Look (the coverage colors, the same colors as the shed's).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One trail or cat track with snow guns.</summary>
    internal struct PumpTrail
    {
        public int Id;               // the entity index: the very last tie-break (stable within a load only)
        public float AreaM2;         // the plan area
        public float WantM2;         // the area its guns would make snow on now (TrailSnowModel.WantAreaM2)
        public bool UnderBar;        // it does not hold the opening bar yet
        public int Rank;             // its place in the player's order (SkiSnowOrder), 1 and up; 0 = not ordered
        public bool CatTrack;
        public bool Lift;            // a lift serves it
        public byte Band;            // SlopeBand
        public float Grade;
        public float2 Start;
    }

    internal static class SnowCapacityRules
    {
        /// <summary>What one pump feeds at once at -4 C (m2).</summary>
        public const float PumpM2 = 60000f;
        public const float ReferenceAirC = -4f;

        public const int MinPumps = 1, MaxPumps = 4;

        public static int ClampPumps(int n) => math.clamp(n, MinPumps, MaxPumps);

        /// <summary>The capacity by the air: half at freezing, one at -4 C, one and a half from -8 C down. NaN reads the least.</summary>
        public static float ColdFactor(float airC) => math.isfinite(airC) ? math.clamp(0.5f - airC / 8f, 0.5f, 1.5f) : 0.5f;

        /// <summary>What <paramref name="pumps"/> pumps of one ski area feed at once (m2). <paramref name="airC"/> = the air at the middle
        /// height of its gun trails.</summary>
        public static float CapacityM2(int pumps, float airC) => math.max(0, pumps) * PumpM2 * ColdFactor(airC);

        /// <summary>The queue's class: green (and flat), cat tracks, blue, black, double black.</summary>
        private static int Class(in PumpTrail t) => t.CatTrack ? 1 : t.Band <= 1 ? 0 : t.Band;

        /// <summary>The queue: under the opening bar before building depth, whatever the player ordered; then <see cref="Order"/>.</summary>
        public static int Queue(in PumpTrail a, in PumpTrail b)
        {
            int c = b.UnderBar.CompareTo(a.UnderBar);
            return c != 0 ? c : Order(a, b);
        }

        /// <summary>The order the player sees and moves trails in: the player's own first, then the default for the trails never moved:
        /// green, cat tracks, blue, black, double black; then trails a lift serves; then the smaller one (more trails open per night); then
        /// grade and start point, which survive a load.</summary>
        public static int Order(in PumpTrail a, in PumpTrail b)
        {
            int c = (a.Rank > 0 ? a.Rank : int.MaxValue).CompareTo(b.Rank > 0 ? b.Rank : int.MaxValue);
            if (c == 0) c = Class(a).CompareTo(Class(b));
            if (c == 0) c = b.Lift.CompareTo(a.Lift);
            if (c == 0) c = a.AreaM2.CompareTo(b.AreaM2);
            if (c == 0) c = b.Grade.CompareTo(a.Grade);
            if (c == 0) c = a.Start.x.CompareTo(b.Start.x);
            if (c == 0) c = a.Start.y.CompareTo(b.Start.y);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        }

        /// <summary>The trails (indexes into the list) in queue order.</summary>
        public static int[] QueueOf(IReadOnlyList<PumpTrail> trails) => Sorted(trails, Queue);

        /// <summary>The trails (indexes into the list) in the player's order.</summary>
        public static int[] OrderOf(IReadOnlyList<PumpTrail> trails) => Sorted(trails, Order);

        /// <summary>Move: the front of the order. Below it: one place earlier. Above it: one place later.</summary>
        public const int ToFront = 0;

        /// <summary>The player moves a trail one place or to the front (<paramref name="step"/>, ToFront). <paramref name="order"/> = OrderOf,
        /// changed in place: the caller then ranks the trails 1..n in it. False at the end of the list or for a trail that is not in it.</summary>
        public static bool Move(int[] order, int trail, int step)
        {
            int at = Array.IndexOf(order, trail), to = step == ToFront ? 0 : step < 0 ? at - 1 : at + 1;
            if (at < 0 || to < 0 || to >= order.Length || to == at)
                return false;
            for (int way = to < at ? -1 : 1; at != to; at += way)
                order[at] = order[at + way];
            order[to] = trail;
            return true;
        }

        private delegate int Compare(in PumpTrail a, in PumpTrail b);

        private static int[] Sorted(IReadOnlyList<PumpTrail> trails, Compare compare)
        {
            var order = new int[trails?.Count ?? 0];
            for (int i = 0; i < order.Length; i++)
                order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = compare(trails[a], trails[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            return order;
        }

        /// <summary>Feeds the queue from the front. <paramref name="share"/> (per trail of the list) is the part of its guns that has water:
        /// a trail bigger than what is left runs on the part that fits. A trail that wants nothing now reads 1 while water is left.
        /// Returns the area fed (m2).</summary>
        public static float Assign(IReadOnlyList<PumpTrail> trails, float capacityM2, float[] share)
        {
            float left = capacityM2 > 0f ? capacityM2 : 0f, fed = 0f;
            foreach (int i in QueueOf(trails))
            {
                float want = trails[i].WantM2;
                if (!(want > 0f) || !math.isfinite(want))
                {
                    share[i] = left > 0f ? 1f : 0f;
                    continue;
                }
                float got = math.min(want, left);
                share[i] = got / want;
                left -= got;
                fed += got;
            }
            return fed;
        }

        /// <summary>The place of every trail that waits for a pump (1 = the next one): it wants snow and got no water. 0 = it does not wait.</summary>
        public static void Waiting(IReadOnlyList<PumpTrail> trails, float[] share, int[] place)
        {
            int next = 0;
            foreach (int i in QueueOf(trails))
                place[i] = trails[i].WantM2 > 0f && !(share[i] > 0f) ? ++next : 0;
        }

        /// <summary>The colors while a pump house is placed (<paramref name="own"/> = 0) or selected (its pumps): who gets water at once on a
        /// night at -4 C with every gun trail asking, by the queue. <paramref name="pumps"/> = all pumps of the ski area now, the selected
        /// house's included. Per trail of the list (gun trails only; the caller colors no other).</summary>
        public static CoverageLook[] Look(IReadOnlyList<PumpTrail> trails, int pumps, int own)
        {
            int n = trails?.Count ?? 0;
            var look = new CoverageLook[n];
            var all = new List<PumpTrail>(n);
            for (int i = 0; i < n; i++)
            {
                PumpTrail t = trails[i];
                t.WantM2 = t.AreaM2;
                t.UnderBar = true;
                all.Add(t);
            }
            int have = math.max(0, pumps), most = have - math.clamp(own, 0, MaxPumps) + MaxPumps;
            var now = new float[n];
            var first = new float[n];
            var full = new float[n];
            Assign(all, CapacityM2(have, -4f), now);
            Assign(all, CapacityM2(math.min(most, have + 1), -4f), first);
            Assign(all, CapacityM2(most, -4f), full);
            for (int i = 0; i < n; i++)
                look[i] = now[i] >= GroomCapacityRules.CoveredShare ? CoverageLook.Covered
                        : first[i] >= GroomCapacityRules.CoveredShare ? CoverageLook.ByFirst
                        : full[i] >= GroomCapacityRules.CoveredShare ? CoverageLook.ByAll : CoverageLook.Not;
            return look;
        }
    }
}
