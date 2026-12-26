// The ski carriers' side of a daytime slide (HazardWorldRules "Caught"). SkiHazardSystem (GameSimulation) queues a
// catch request with the slide's snow; this system applies it in its own frame (Modification4B, after HandleEvents, before the job is
// scheduled, so no state moves under a running job): the skiers on that trail (or one the slide crosses) whose carrier stands in it, nearest the center line
// first, at most the request's cap (HazardWorldRules.PickCaught). Each goes to the custody core's ReleaseHurt with the spot host
// (HazardWorldRules.CatchHost: the patrol building, else the bottom lift's base station; neither: not caught, it skis on), then its state
// ends (the carrier retires next frame once empty, as at a run's end). A boot walker and a top transfer are not on the trail: never caught.
// The hazard side never calls a custody API (gate HAZARDCUSTODY): it hands this list over. Memory only.

using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        /// <summary>One daytime slide's catch request (SkiHazardSystem.Daytime.cs).</summary>
        internal struct SlideCatch
        {
            public Entity Trail, Patrol;   // Patrol: the active patrol building nearest the runout's end, Null when the area has none
            public Entity[] Crossed;       // the other trails the slide reaches (null: none)
            public SlideSnow Snow;
            public float2[] Runout;        // the nearest to its line are caught first
            public float HalfWidthM;
            public int Cap;
            public string TrailName;
        }

        private readonly List<SlideCatch> m_Catches = new List<SlideCatch>(2);
        private int m_Caught, m_CatchNoHost, m_CatchRefused;

        /// <summary>SkiHazardSystem: a daytime slide on <paramref name="c"/>.Trail; applied in this system's next update. Main thread.</summary>
        internal void QueueSlideCatch(SlideCatch c) => m_Catches.Add(c);

        /// <summary>Read-only: the skiers on <paramref name="trail"/> whose carrier stands where the slide's snow comes
        /// down now (the hazard's log line and the bridge's dry run). Main thread.</summary>
        internal int SkiersInSnow(Entity trail, SlideSnow snow)
        {
            m_Job.Complete();
            int n = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Run == trail && Catchable(c) && snow.Hits(c.LastPos.xz))
                    n++;
            }
            return n;
        }

        /// <summary>Read-only: the skiers on <paramref name="trail"/> whose carrier stands on or above the start zone (its lower end at
        /// <paramref name="zoneBottomY"/>, HazardWorldRules.OnOrAboveStartZone): the daytime slide's skier trigger. Main thread.</summary>
        internal int SkiersAbove(Entity trail, float zoneBottomY)
        {
            m_Job.Complete();
            int n = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Run == trail && Catchable(c) && HazardWorldRules.OnOrAboveStartZone(c.LastPos.y, zoneBottomY))
                    n++;
            }
            return n;
        }

        private static bool Catchable(in CarrierState c) =>
            c.Phase != PhaseWalk && c.Phase != PhaseTransfer && (c.Flags & (FlagGone | FlagLost)) == 0;

        /// <summary>Applies the queued catch requests (OnUpdate, after HandleEvents, before Schedule). Never throws past its own try: a
        /// failed catch leaves the skier skiing.</summary>
        private void ApplySlideCatches()
        {
            if (m_Catches.Count == 0)
                return;
            var catches = new List<SlideCatch>(m_Catches);
            m_Catches.Clear();
            foreach (SlideCatch req in catches)
            {
                var idx = new List<int>();
                var d2 = new List<float>();
                var keys = new List<uint>();
                int onTrail = 0;
                for (int i = 0; i < m_States.Length; i++)
                {
                    CarrierState c = m_States[i];
                    if ((c.Run != req.Trail && (req.Crossed == null || System.Array.IndexOf(req.Crossed, c.Run) < 0)) || !Catchable(c))
                        continue;
                    onTrail++;
                    if (!req.Snow.Hits(c.LastPos.xz))
                        continue;
                    idx.Add(i);
                    d2.Add(HazardSlideRules.PolylineDist2(req.Runout, c.LastPos.xz));
                    keys.Add(math.hash(new int2(c.Body.Index, c.Body.Version)));
                }
                int[] pick = HazardWorldRules.PickCaught(d2.ToArray(), keys.ToArray(), idx.Count, req.HalfWidthM, req.Cap);
                var states = new List<int>(pick.Length);
                foreach (int p in pick)
                    states.Add(idx[p]);
                states.Sort((a, b) => b.CompareTo(a));   // highest index first: RemoveAtSwapBack keeps the lower ones in place
                int caught = 0, noHost = 0, refused = 0;
                foreach (int i in states)
                {
                    CarrierState c = m_States[i];
                    Entity bottom = Live(c.Base) ? c.Base : NearestBase(c.LastPos.xz);
                    CatchSpot spot = HazardWorldRules.CatchHost(Live(req.Patrol), Live(bottom));
                    Entity host = spot == CatchSpot.Patrol ? req.Patrol : spot == CatchSpot.Base ? bottom : Entity.Null;
                    if (spot == CatchSpot.None)
                    {
                        noHost++;
                        continue;   // never a release mid-slope: it skis on
                    }
                    try
                    {
                        if (!m_Riders.ReleaseHurt(c.Body, c.Carrier, host, bottom))
                        {
                            refused++;
                            continue;
                        }
                    }
                    catch (Exception e)
                    {
                        PutSkierOut(i, c.Body, "slide", e);
                        continue;
                    }
                    caught++;
                    Remove(i, c);
                }
                m_Caught += caught;
                m_CatchNoHost += noHost;
                m_CatchRefused += refused;
                Mod.Log.Info($"Skiers [slide] avalanche on \"{req.TrailName}\": {onTrail} skier(s) on the trail, {idx.Count} in its snow, {pick.Length} " +
                             $"picked (cap {req.Cap}), {caught} caught and brought to the {(Live(req.Patrol) ? "patrol building" : "base station")}, " +
                             $"{noHost} left skiing (no patrol building or base station in reach), {refused} refused by the custody core");
            }
        }

        /// <summary>The slide counters for the bridge.</summary>
        internal string SlideCountsJson() => $"\"caught\":{m_Caught},\"catchNoHost\":{m_CatchNoHost},\"catchRefused\":{m_CatchRefused},\"catchQueued\":{m_Catches.Count}";
    }
}
