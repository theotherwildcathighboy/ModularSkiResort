// Can a skier pass at the end of a trail? The reaches of the run graph (SkiRunGraphRules) for one end, with no graph: a bottom leads on
// to a lift or onto another trail, a top is fed by a lift, by a trail beside it or by a trail that ends on it.
// SkiRunGraphRules reads its reaches from here, so the hub's loose end, the planner's joins and the skiers have one rule.
// Pure file: System + Unity.Mathematics + TrailRules / TrailBox (tests/TrailBatch LooseSkiers.cs, tests/AutoGenBatch PlannerTrails.cs).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The trails and lift stations an end is judged against. Trails, Kinds and Boxes have one entry per trail (Boxes null: every
    /// trail is scanned). GroundY = the terrain height at a plan point.</summary>
    public struct SkiLinkInputs
    {
        public IReadOnlyList<TrailShape> Trails;
        public IReadOnlyList<byte> Kinds;
        public IReadOnlyList<TrailBox> Boxes;
        public IReadOnlyList<float3> LiftTops, LiftBases;
        public Func<float2, float> GroundY;
    }

    public static class SkiLinkRules
    {
        /// <summary>A lift station this near (plan, m) is reached: SkiCarrierRules.BottomReachM and GlideMaxM (LiftBatch RG-link ties them).</summary>
        public const float LiftReachM = 150f;
        /// <summary>A run-out to a base farther away, at most this much above the end (SkiCarrierRules.RunOutM, RunOutClimbM).</summary>
        public const float RunOutM = 300f, RunOutClimbM = 5f;
        /// <summary>A lift top feeds a trail with this much left below the entry, which is at most EntryClimbM above the station
        /// (SkiCarrierRules.MinRunM, EntryAboveStationM).</summary>
        public const float MinRunM = 60f, EntryClimbM = 15f;
        /// <summary>An end joins another trail whose spine passes within that trail's half width plus this (m).</summary>
        public const float JoinMarginM = 12f;
        /// <summary>At least this much of the other trail below the entry point (m).</summary>
        public const float ChainMinM = 20f;
        /// <summary>The other trail ends at least this much lower than this end (m).</summary>
        public const float ChainDropM = 1f;

        /// <summary>Does an end join a trail: <paramref name="distanceM"/> from its spine, where it is <paramref name="hostWidthM"/> wide and has
        /// <paramref name="leftM"/> left below?</summary>
        public static bool Joins(float distanceM, float hostWidthM, float leftM, float marginM = JoinMarginM) =>
            distanceM <= hostWidthM * 0.5f + marginM && leftM >= ChainMinM;

        /// <summary>Does a trail branch off a host: its start (<paramref name="widthM"/> wide) <paramref name="distanceM"/> from the host's spine,
        /// <paramref name="atM"/> down a host of <paramref name="hostLengthM"/>?</summary>
        public static bool Branches(float distanceM, float hostWidthM, float widthM, float atM, float hostLengthM, float marginM = TrailRules.CorridorMarginM) =>
            TrailRules.CorridorsTouch(distanceM, hostWidthM, widthM, marginM) && atM >= ChainMinM && hostLengthM - atM >= ChainMinM;

        /// <summary>Do skiers get on from this end (a bottom) or to it (a top)? <paramref name="self"/> = its index in the inputs (-1: a shape that
        /// is not in them), <paramref name="s"/> = its shape now.</summary>
        public static bool Passes(TrailShape s, int self, bool atStart, in SkiLinkInputs t) =>
            s != null && s.Count >= 2 && (atStart ? TopFed(s, self, t) : BottomLeadsOn(s, self, t));

        private static bool BottomLeadsOn(TrailShape s, int self, in SkiLinkInputs t)
        {
            float2 end = s.Pos[s.Count - 1];
            float endY = t.GroundY(end);
            for (int i = 0; i < (t.LiftBases?.Count ?? 0); i++)
            {
                float3 b = t.LiftBases[i];
                float d = math.distance(b.xz, end);
                if (d <= LiftReachM || (d <= RunOutM && b.y <= endY + RunOutClimbM))
                    return true;
            }
            for (int k = 0; k < (t.Trails?.Count ?? 0); k++)
                if (k != self && Skied(k, t) && Near(k, end, JoinMarginM, t) && EndJoins(end, endY, t.Trails[k], t))
                    return true;
            return false;
        }

        private static bool TopFed(TrailShape s, int self, in SkiLinkInputs t)
        {
            float length = TrailRules.LengthM(s);
            for (int i = 0; i < (t.LiftTops?.Count ?? 0); i++)
            {
                float3 top = t.LiftTops[i];
                if (TrailRules.DistanceToSpine(s, top.xz, out float at, out _) <= LiftReachM && length - at >= MinRunM &&
                    t.GroundY(TrailRules.PointAt(s.Pos, TrailRules.Arc(s.Pos), at)) <= top.y + EntryClimbM)
                    return true;
            }
            float2 start = s.Pos[0];
            for (int k = 0; k < (t.Trails?.Count ?? 0); k++)
            {
                if (k == self || !Skied(k, t))
                    continue;
                TrailShape host = t.Trails[k];
                if (Near(k, start, 0.5f * s.Width[0] + TrailRules.CorridorMarginM, t))
                {
                    float d = TrailRules.DistanceToSpine(host, start, out float at, out float w);
                    if (Branches(d, w, s.Width[0], at, TrailRules.LengthM(host)) && length - math.min(d, 0.5f * length) >= ChainMinM)
                        return true;
                }
                float2 end = host.Pos[host.Count - 1];
                if (EndJoins(end, float.NaN, s, t))
                    return true;
            }
            return false;
        }

        /// <summary>Does a trail that ends at <paramref name="end"/> (its height; NaN = not read yet) lead onto <paramref name="host"/>?</summary>
        private static bool EndJoins(float2 end, float endY, TrailShape host, in SkiLinkInputs t)
        {
            float d = TrailRules.DistanceToSpine(host, end, out float at, out float w);
            if (!Joins(d, w, TrailRules.LengthM(host) - at))
                return false;
            return t.GroundY(host.Pos[host.Count - 1]) <= (math.isnan(endY) ? t.GroundY(end) : endY) - ChainDropM;
        }

        /// <summary>A trail with a line that skiers follow (a bowl's shape is its rim).</summary>
        private static bool Skied(int k, in SkiLinkInputs t) =>
            t.Trails[k] != null && t.Trails[k].Count >= 2 && (t.Kinds == null || t.Kinds[k] != TrailRules.TrailBowl);

        /// <summary>Can <paramref name="p"/> lie within half trail <paramref name="k"/>'s width plus <paramref name="padM"/> of its spine? The box test
        /// before the scan.</summary>
        private static bool Near(int k, float2 p, float padM, in SkiLinkInputs t)
        {
            if (t.Boxes == null || float.IsNaN(t.Boxes[k].MaxWidthM))
                return true;
            float4 b = t.Boxes[k].Box;
            float r = 0.5f * t.Boxes[k].MaxWidthM + padM + 1f;
            return p.x >= b.x - r && p.y >= b.y - r && p.x <= b.z + r && p.y <= b.w + r;
        }
    }
}
