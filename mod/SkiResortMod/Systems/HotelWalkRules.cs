// HotelWalkRules: which hotels belong to a ski area. A hotel belongs when the way on foot from its door to a road lodge is at most WalkM, along
// the roads and paths people walk on. With two lodges in reach the shorter walk decides, so a hotel belongs to one ski area. No click, no fee,
// nothing saved: SkiHotelSystem asks again when a hotel, a lodge or the net changed.
// The search spreads from every lodge at once and stops at WalkM. A road or path is one piece with stops: its two ends and the side paths that
// join it on the way. The side of the street and the wait at a crossing are left out.
// Pure: tests/ResortBatch HotelWalkTests runs the search on small drawn nets; the job runs it on the city's (SkiHotelSystem.WalkNet).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A way on foot to a lodge: its meters and the lodge's index in the caller's list (-1 = none).</summary>
    public struct WalkTo
    {
        public float Meters;
        public int Lodge;

        public WalkTo(float meters, int lodge)
        {
            Meters = meters;
            Lodge = lodge;
        }

        public static WalkTo None => new WalkTo(float.PositiveInfinity, -1);

        /// <summary>Shorter, and at the same length the lodge listed first (the answer never depends on the search's order).</summary>
        public bool Beats(in WalkTo o) => Lodge >= 0 && (o.Lodge < 0 || Meters < o.Meters || (Meters == o.Meters && Lodge < o.Lodge));
    }

    /// <summary>What the search needs from a net. Positions along a piece run from 0 to 1.</summary>
    public interface IWalkNet<TNode, TEdge>
    {
        int EdgesAt(TNode node);
        /// <summary>The i-th piece at a node and where the node lies on it. False: nobody walks there.</summary>
        bool Edge(TNode node, int i, out TEdge edge, out float at);
        bool Walkable(TEdge edge);
        float Length(TEdge edge);
        int NodesOn(TEdge edge);
        TNode NodeOn(TEdge edge, int i, out float at);
        bool Known(TNode node, out WalkTo to);
        /// <summary>Keeps the way and puts the node into the queue.</summary>
        void Keep(TNode node, in WalkTo to);
        /// <summary>The next node of the queue. False: empty.</summary>
        bool Next(out TNode node);
    }

    public static class HotelWalkRules
    {
        /// <summary>The walk the ski-day guests take without a car or a bus.</summary>
        public const float WalkM = (float)SkiDayRules.WalkMaxM;

        /// <summary>The most nodes one search takes from its queue: a guard, far above any city.</summary>
        public const int MaxSteps = 200000;

        /// <summary>A lodge's or hotel's way from its door to the middle of its road.</summary>
        public static float Access(float2 door, float2 road)
        {
            float d = math.distance(door, road);
            return math.isfinite(d) ? d : 0f;
        }

        /// <summary>Offers a way that stands at <paramref name="at"/> on a piece to every stop of that piece.</summary>
        public static void Spread<TNet, TNode, TEdge>(ref TNet net, TEdge edge, float at, in WalkTo from) where TNet : struct, IWalkNet<TNode, TEdge>
        {
            float length = net.Length(edge);
            int n = net.NodesOn(edge);
            for (int i = 0; i < n; i++)
            {
                TNode node = net.NodeOn(edge, i, out float t);
                var to = new WalkTo(from.Meters + math.abs(t - at) * length, from.Lodge);
                if (to.Meters <= WalkM && (!net.Known(node, out WalkTo was) || to.Beats(was)))
                    net.Keep(node, to);
            }
        }

        /// <summary>One lodge's start: its road and the way from its door.</summary>
        public static void Seed<TNet, TNode, TEdge>(ref TNet net, TEdge edge, float at, float access, int lodge) where TNet : struct, IWalkNet<TNode, TEdge>
        {
            if (net.Walkable(edge))
                Spread<TNet, TNode, TEdge>(ref net, edge, at, new WalkTo(access, lodge));
        }

        /// <summary>The search after every Seed. Returns the nodes it took from the queue.</summary>
        public static int Run<TNet, TNode, TEdge>(ref TNet net) where TNet : struct, IWalkNet<TNode, TEdge>
        {
            int steps = 0;
            while (steps < MaxSteps && net.Next(out TNode node))
            {
                steps++;
                if (!net.Known(node, out WalkTo here))
                    continue;
                int edges = net.EdgesAt(node);
                for (int i = 0; i < edges; i++)
                    if (net.Edge(node, i, out TEdge edge, out float at))
                        Spread<TNet, TNode, TEdge>(ref net, edge, at, here);
            }
            return steps;
        }

        /// <summary>The way of a hotel after Run. A lodge on the hotel's own piece needs OnSamePiece too: its way may touch no stop.</summary>
        public static WalkTo Reach<TNet, TNode, TEdge>(ref TNet net, TEdge edge, float at, float access) where TNet : struct, IWalkNet<TNode, TEdge>
        {
            WalkTo best = WalkTo.None;
            if (!net.Walkable(edge))
                return best;
            float length = net.Length(edge);
            int n = net.NodesOn(edge);
            for (int i = 0; i < n; i++)
            {
                TNode node = net.NodeOn(edge, i, out float t);
                if (net.Known(node, out WalkTo to))
                    best = Shorter(best, new WalkTo(to.Meters + math.abs(t - at) * length + access, to.Lodge));
            }
            return best;
        }

        /// <summary>The way between two doors on one piece.</summary>
        public static WalkTo OnSamePiece(float lodgeAt, float lodgeAccess, float hotelAt, float hotelAccess, float length, int lodge)
            => new WalkTo(lodgeAccess + math.abs(lodgeAt - hotelAt) * length + hotelAccess, lodge);

        /// <summary>The better of two ways; a way longer than WalkM is none.</summary>
        public static WalkTo Shorter(in WalkTo best, in WalkTo other) => other.Meters <= WalkM && other.Beats(best) ? other : best;
    }
}
