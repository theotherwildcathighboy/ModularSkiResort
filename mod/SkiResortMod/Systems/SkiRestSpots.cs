// SkiRestSpots: where on a trail a few skiers may stand at the side for a moment. Runs on SkierClearSystem's worker after a change. A place
// is good when nothing stands at that edge, the skiers around it ski their plain lines, no other run lies beside it, no road, path, track or
// roof is near, and it is far enough from both ends of the trail.
// Pure: Unity.Mathematics, UniformSpine, SnowcatBox, ClearTable. Gate: tests/TrailBatch TB-RS.
// Engine notes: EngineNotes/SkiStopRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A place for a group: its lowest skier stands at arc S, at this side of the trail (1 right, -1 left).</summary>
    public struct RestSpot
    {
        public float S;
        public int Side;
    }

    /// <summary>The middle lines of all runs in squares: whose run is a point on?</summary>
    internal sealed class SpineCells
    {
        private const float CellM = 16f;
        private readonly Dictionary<int2, List<(int Id, float2 At, float Reach)>> m_Cells = new Dictionary<int2, List<(int, float2, float)>>();

        /// <summary>A run with <paramref name="beside"/> meters around it.</summary>
        public void Add(int id, in UniformSpine spine, float beside)
        {
            int step = math.max(1, (int)(4f / math.max(0.1f, spine.Step)));
            for (int k = 0; k < spine.Pos.Length; k += step)
            {
                float reach = spine.Half[k] + beside + 2f;
                int2 lo = (int2)math.floor((spine.Pos[k] - reach) / CellM), hi = (int2)math.floor((spine.Pos[k] + reach) / CellM);
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                    {
                        if (!m_Cells.TryGetValue(new int2(x, y), out List<(int, float2, float)> cell))
                            m_Cells[new int2(x, y)] = cell = new List<(int, float2, float)>();
                        cell.Add((id, spine.Pos[k], reach));
                    }
            }
        }

        public bool Other(int id, float2 at)
        {
            if (m_Cells.TryGetValue((int2)math.floor(at / CellM), out List<(int Id, float2 At, float Reach)> cell))
                foreach ((int Id, float2 At, float Reach) c in cell)
                    if (c.Id != id && math.distancesq(c.At, at) < c.Reach * c.Reach)
                        return true;
            return false;
        }
    }

    internal static class SkiRestSpots
    {
        /// <summary>This far from the top and from the end of a trail, and from the next place (m).</summary>
        public const float EntryM = 130f, EndM = 170f, ApartM = 200f;

        /// <summary>The least half width of a trail with a place; how far another run, and a road, path, track or roof, stays away (m).</summary>
        public const float MinHalfM = 8f, OtherM = 4f, WayM = 7f;

        /// <summary>Around a group nobody keeps clear of anything on this much of the trail (m).</summary>
        private const float PlainM = 45f;

        /// <summary>Nothing stands this close to a group, or to the edge on the way there and back for this much of the trail (m).</summary>
        private const float RoomM = 1.6f, WayRoomM = 0.8f, WayAlongM = 32f;

        private const float EveryM = 20f;

        /// <summary>The places of one trail, top to bottom. <paramref name="boxes"/>: what stands near it. <paramref name="ways"/>: the roads and
        /// the like near it.</summary>
        public static RestSpot[] Of(int id, UniformSpine spine, ClearTable clear, List<SnowcatBox> boxes, List<SnowcatBox> ways, SpineCells runs)
        {
            var spots = new List<RestSpot>();
            if (spine.Pos == null || spine.Pos.Length < 2)
                return spots.ToArray();
            float above = SkiStopRules.SlotM * (SkiStopRules.Slots - 1), next = EntryM + above;
            for (float s = next; s <= spine.LengthM - EndM; s += EveryM)
            {
                if (s < next || !Plain(clear, s - above - PlainM, s + PlainM))
                    continue;
                // left and right in turn, else the other side
                int side = (spots.Count & 1) == 0 ? 1 : -1;
                if (!Free(id, spine, s, side, above, boxes, ways, runs))
                {
                    side = -side;
                    if (!Free(id, spine, s, side, above, boxes, ways, runs))
                        continue;
                }
                spots.Add(new RestSpot { S = s, Side = side });
                next = s + ApartM;
            }
            return spots.ToArray();
        }

        private static bool Plain(ClearTable clear, float a, float b)
        {
            foreach (ClearSection c in clear.Sections)
                if (c.A < b && c.B > a)
                    return false;
            return true;
        }

        private static bool Free(int id, UniformSpine spine, float s, int side, float above, List<SnowcatBox> boxes, List<SnowcatBox> ways, SpineCells runs)
        {
            // row by row down to a little below the lowest skier: a bend moves the edge
            for (float x = s - above - WayAlongM; x <= s + WayAlongM; x += 2f)
            {
                bool group = x >= s - above - 8f && x <= s + 8f;
                spine.Sample(x, out float2 p, out float2 t, out float half);
                float2 right = new float2(t.y, -t.x), stand = p + right * (side * (half - SkiStopRules.EdgeM));
                foreach (SnowcatBox b in boxes)
                    if (Near(b, stand, group ? RoomM : WayRoomM))
                        return false;
                if (!group)
                    continue;
                if (half < MinHalfM || runs.Other(id, stand))
                    return false;
                foreach (SnowcatBox b in ways)
                    if (Near(b, stand, WayM))
                        return false;
            }
            return true;
        }

        private static bool Near(in SnowcatBox b, float2 at, float m)
        {
            float2 d = at - b.Center;
            float2 q = math.max(0f, new float2(math.abs(math.dot(d, b.Axis)), math.abs(math.dot(d, new float2(-b.Axis.y, b.Axis.x)))) - b.Half);
            return math.lengthsq(q) < m * m;
        }
    }
}
