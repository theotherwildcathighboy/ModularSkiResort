// The one rule of a trail end: what a start or an end snaps to, what holds it, and which stretch of a trail a joined end moves.
// The trail tool (strokes, pending pieces, handles), the joins at build and the hub's Connect all ask here.
//   * Stations: a trail's top takes a lift's top station, its bottom a base station. A cat track is driven both ways: either end takes either.
//   * Snap: a station within SnapLiftM, else another trail whose corridor touches. OnHost: the end lies on one of them (HoldM).
//   * Held: nothing to connect. A station within SnapLiftM, a trail within HoldM, or (a cat track) a station or resort building beside it.
// Pure file: System + Unity.Mathematics (tests/TrailBatch LooseJoin.cs, StepBack.cs).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What an end can meet: the lift stations, the trails (with their boxes, TrailBox.Of, or null) and the lots of the resort
    /// buildings a cat track can serve (null = not known yet).</summary>
    public struct TrailEndTargets
    {
        public IReadOnlyList<float2> LiftTops, LiftBottoms;
        public IReadOnlyList<TrailShape> Trails;
        public IReadOnlyList<TrailBox> Boxes;
        public IReadOnlyList<float2[]> Buildings;
    }

    public static class TrailEndRules
    {
        /// <summary>A cat track's outline serves a building this near its lot (m): LiftServedRule.LinkMeters (TrailBatch TB-JL13).</summary>
        public const float BuildingLinkM = 25f;

        /// <summary>From a station's middle to its edge (m), the smallest station: a cat track that ends beside one arrived there.</summary>
        public const float StationReachM = 14f;

        /// <summary>Either end of a trail of this kind takes a top or a bottom station.</summary>
        public static bool EitherStation(byte kind) => kind == TrailRules.TrailCatTrack;

        /// <summary>The snap of a start or an end at <paramref name="p"/>, <paramref name="widthM"/> wide there. <paramref name="self"/> = the
        /// trail's own index in the targets (-1: none).</summary>
        public static SnapPoint Snap(bool start, float2 p, float widthM, int self, byte kind, in TrailEndTargets t)
        {
            bool either = EitherStation(kind);
            return start ? TrailEditRules.SnapStart(p, t.LiftTops, t.Trails, self, widthM, t.Boxes, either ? t.LiftBottoms : null)
                         : TrailEditRules.SnapEnd(p, t.LiftBottoms, t.Trails, self, widthM, t.Boxes, either ? t.LiftTops : null);
        }

        /// <summary>Does the end lie on its station or on another trail (within HoldM)?</summary>
        public static bool OnHost(bool start, float2 p, int self, byte kind, in TrailEndTargets t) =>
            TrailEditRules.Held(p, start, t.LiftTops, t.LiftBottoms, t.Trails, self, t.Boxes, EitherStation(kind)).Snapped;

        /// <summary>Is the end held, so that there is nothing to connect? See the header.</summary>
        public static bool Held(bool start, float2 p, float widthM, int self, byte kind, in TrailEndTargets t)
        {
            bool either = EitherStation(kind);
            float reach = either ? StationReachM + 0.5f * widthM + BuildingLinkM : TrailEditRules.SnapLiftM;
            if (NearStation(p, start ? t.LiftTops : t.LiftBottoms, reach) || (either && NearStation(p, start ? t.LiftBottoms : t.LiftTops, reach)))
                return true;
            if (TrailEditRules.SnapToTrail(p, t.Trails, self, true, -1f, t.Boxes).Snapped)
                return true;
            return kind == TrailRules.TrailCatTrack && NearBuilding(p, widthM, t.Buildings);
        }

        private static bool NearStation(float2 p, IReadOnlyList<float2> lifts, float reach)
        {
            int n = lifts == null ? 0 : lifts.Count;
            for (int i = 0; i < n; i++)
                if (math.distance(p, lifts[i]) <= reach)
                    return true;
            return false;
        }

        /// <summary>Is a lot within half the track's width + BuildingLinkM of <paramref name="p"/> (or around it)? The track may serve that
        /// building with this end, and a moved end could cut it off.</summary>
        public static bool NearBuilding(float2 p, float widthM, IReadOnlyList<float2[]> lots)
        {
            float r = 0.5f * widthM + BuildingLinkM;
            int n = lots == null ? 0 : lots.Count;
            for (int k = 0; k < n; k++)
            {
                float2[] ring = lots[k];
                if (ring == null || ring.Length < 3)
                    continue;
                if (RingMath.Inside(ring, p))
                    return true;
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                    if (RingMath.SegDistance(p, ring[j], ring[i], out float _) <= r)
                        return true;
            }
            return false;
        }

        /// <summary>The seam of a joined end: the index in <paramref name="joined"/> of the outermost point that <paramref name="before"/>
        /// has too, counted from the kept side. The points between it and the end are the stretch the join moved. -1 when the shapes
        /// share no point there.</summary>
        public static int Seam(TrailShape before, TrailShape joined, bool atStart)
        {
            int nb = before.Count, nj = joined.Count, n = math.min(nb, nj), same = 0;
            while (same < n && math.all(before.Pos[atStart ? nb - 1 - same : same] == joined.Pos[atStart ? nj - 1 - same : same]))
                same++;
            return same == 0 ? -1 : atStart ? nj - same : same - 1;
        }

        /// <summary>The points of <paramref name="s"/> from <paramref name="seam"/> to that end (the moved stretch), or the rest of the trail
        /// (<paramref name="moved"/> false), the seam in both, in the trail's order.</summary>
        public static List<float2> Side(TrailShape s, int seam, bool atStart, bool moved)
        {
            bool head = atStart == moved;
            int a = head ? 0 : seam, b = head ? seam : s.Count - 1;
            var r = new List<float2>(math.max(0, b - a + 1));
            for (int i = a; i <= b; i++)
                r.Add(s.Pos[i]);
            return r;
        }
    }
}
