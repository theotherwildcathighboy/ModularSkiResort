// SnowcatTurnPlan: how a snowcat turns from where it stands into a lane or in front of its bay, clear of what stands around. Pure
// (Unity.Mathematics only), tests/TrailBatch runs it headless (TB-SC).
// It tries the curves of one radius (SnowcatTurn) to several places along the lane, then turns on the spot, as a machine on tracks can:
// face the place, drive there, face the lane. The shortest one that touches nothing wins; else the one that touches least.
// Engine notes: EngineNotes/SnowcatNight.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class SnowcatTurnPlan
    {
        public const float RadiusM = 3.4f;

        /// <summary>It turns on the spot as fast as in a bend (SnowcatRoute.TurnRadPerS).</summary>
        public const float SpotRadPerS = SnowcatRoute.TurnRadPerS;

        /// <summary>The air around the machine in a turn (m).</summary>
        private const float KeepM = 0.25f;

        /// <summary>The cost is the time (s). A turn on the spot takes this much more, to stop and to start; a meter in touch counts as 100 s.</summary>
        private const float SpotS = 3f, TouchCost = 100f, StraightMps = 3f, BendMps = SnowcatRoute.TurnRadPerS * RadiusM;

        private readonly SnowcatSpace m_Space;
        private readonly SnowcatTurn.Way[] m_Ways = new SnowcatTurn.Way[6];

        private SnowcatTurn.Way m_Way;
        private bool m_OnSpot;
        private float m_Spot0, m_StraightM, m_Spot1;

        /// <summary>The target taken (its number), and the meters on which it touches something.</summary>
        public int Target { get; private set; }
        public float TouchM { get; private set; }

        public SnowcatTurnPlan(SnowcatSpace space) => m_Space = space;

        /// <summary>No turn found.</summary>
        public void Forget() => TouchM = float.PositiveInfinity;

        /// <summary>Looks for the best turn from a pose to one of the targets (z = the yaw there); earlier targets win ties.
        /// <paramref name="freeOnly"/>: only turns that touch nothing.</summary>
        public IEnumerable<int> Find(float2 at, float yaw, List<float3> targets, bool freeOnly = false)
        {
            float least = freeOnly ? TouchCost : float.PositiveInfinity;
            TouchM = float.PositiveInfinity;
            for (int t = 0; t < targets.Count; t++)
            {
                float2 to = targets[t].xy;
                int n = SnowcatTurn.Ways(at, yaw, to, targets[t].z, RadiusM, m_Ways);
                for (int i = 0; i < n; i++)
                {
                    float cost = math.csum(math.select(m_Ways[i].LengthM / BendMps, m_Ways[i].LengthM / StraightMps, m_Ways[i].Bend == 0f));
                    if (cost >= least)
                        continue;
                    // coarse first, then between the places too
                    float touch = OnWay(at, yaw, m_Ways[i], (least - cost) / TouchCost, 1f);
                    if (!(touch > 0f))
                        touch = OnWay(at, yaw, m_Ways[i], (least - cost) / TouchCost, 0.22f);
                    cost += TouchCost * touch;
                    if (cost < least && !(freeOnly && touch > 0f))
                    {
                        least = cost;
                        m_OnSpot = false;
                        m_Way = m_Ways[i];
                        Target = t;
                        TouchM = touch;
                    }
                    yield return i;
                }
                float2 d = to - at;
                float far = math.length(d), face = far > 0.5f ? math.atan2(d.x, d.y) : yaw;
                float a = SnowcatTrace.Wrap(face - yaw), b = SnowcatTrace.Wrap(targets[t].z - face);
                float drive = far > 0.5f ? far : 0f;
                float stops = drive / StraightMps + SpotS * ((math.abs(a) > 0.02f ? 1 : 0) + (math.abs(b) > 0.02f ? 1 : 0));
                if (stops + (math.abs(a) + math.abs(b)) / SpotRadPerS >= least)
                    continue;
                // either way round
                foreach (float a1 in new[] { a, a - 2f * math.PI * math.sign(a) })
                    foreach (float b1 in new[] { b, b - 2f * math.PI * math.sign(b) })
                    {
                        float cost = stops + (math.abs(a1) + math.abs(b1)) / SpotRadPerS;
                        if (cost >= least)
                            continue;
                        float touch = OnSpot(at, yaw, a1, 0.3f) + Straight(at, face, drive) + OnSpot(to, face, b1, 0.3f);
                        if (!(touch > 0f))
                            touch = OnSpot(at, yaw, a1, 0.06f) + OnSpot(to, face, b1, 0.06f);
                        cost += TouchCost * touch;
                        if (cost < least && !(freeOnly && touch > 0f))
                        {
                            least = cost;
                            m_OnSpot = true;
                            m_Spot0 = a1;
                            m_StraightM = drive;
                            m_Spot1 = b1;
                            Target = t;
                            TouchM = touch;
                        }
                        yield return t;
                    }
            }
        }

        public void Drive(SnowcatTrace trace, float capMps)
        {
            if (!m_OnSpot)
            {
                for (int k = 0; k < 3; k++)
                    trace.Bend(m_Way.LengthM[k], m_Way.Bend[k], capMps);
                return;
            }
            trace.Spot(m_Spot0);
            trace.Straight(m_StraightM, capMps);
            trace.Spot(m_Spot1);
        }

        private bool Hit(float2 at, float yaw) => m_Space.Hits(SnowcatSpace.Outline(at, yaw, KeepM), true);

        private float OnWay(float2 at, float yaw, in SnowcatTurn.Way way, float enough, float step)
        {
            float touch = 0f;
            for (int k = 0; k < 3; k++)
                for (float left = way.LengthM[k]; left > 1e-3f; left -= step)
                {
                    float m = math.min(step, left);
                    at += m * SnowcatTrace.Dir(yaw + 0.5f * way.Bend[k] * m);
                    yaw += way.Bend[k] * m;
                    if (Hit(at, yaw) && (touch += m) > enough)
                        return touch;
                }
            return touch;
        }

        private float OnSpot(float2 at, float yaw, float turn, float step)
        {
            int n = (int)math.ceil(math.abs(turn) / step);
            float touch = 0f;
            for (int i = 1; i <= n; i++)
                touch += Hit(at, yaw + turn * i / n) ? 4f * step : 0f;
            return touch;
        }

        private float Straight(float2 at, float yaw, float way)
        {
            float touch = 0f;
            for (float m = 1f; m < way + 1f; m += 1f)
                touch += Hit(at + math.min(m, way) * SnowcatTrace.Dir(yaw), yaw) ? 1f : 0f;
            return touch;
        }
    }
}
