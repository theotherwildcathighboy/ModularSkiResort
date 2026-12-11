// SkiRiderSystem.Warm: the rider system's first-use costs, paid off the game frames.
//   1. The code (r12 lunch, r84 intercept / line pass / proximity, wave 3 release; one walk since r101): SkiWarmUp compiles the system's
//      whole call tree and the pure rules it calls on a worker thread at the first Game-mode preload, once per process. Why: the first
//      lunch end (4.0 ms), the first intercept pass (9.7 ms not route work, r82), the first top unload (9.85 ms) and the first skier release
//      (9.01 ms, wave 2) of a game process paid Mono's first-use compile; the same paths in a later load of the process did not. One
//      "Riders [warm]" line per process, with "ready" yes / no at the first intercept pass, lunch pass and release spot warm.
//   2. The release spot (wave 3, DECISIONS 745 call 1), once per load at the first frame that knows a base station: PickSpot at a base
//      station (the station lanes, the lane search, the release pick, the base ring when the station has no lane) and WalkLaneAt. Read-only:
//      it fills the same per-frame and base-ring caches a release would fill. One "Riders [spot warm]" line per load.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private bool m_WarmPending;

        private static readonly WarmWalk s_Warm = new WarmWalk("Riders [warm]: the rider system's call tree",
            typeof(SkiRiderSystem), typeof(SkiLunchRules), typeof(LunchBufferRule), typeof(SkiLiftDayRules), typeof(SkiOutingRules), typeof(SkiDayRules),
            typeof(BootWalkRules), typeof(SkiCustodyRules), typeof(SkiCustodyRelease));

        private void WarmReleasePath()
        {
            m_WarmPending = false;
            s_Warm.Note("release spot warm");
            long t0 = Stopwatch.GetTimestamp();
            string spotText = "no base";
            try
            {
                // r78 (the r77 check: loads 3 and 4 warmed at a base with no lane within 100 m, spot 20.9 ms of a 1600 m base ring search,
                // where loads 1 and 2 took 1.3 ms at a base with lanes; m_Bases is in load order): a base with station lanes first. The
                // warm compiles and runs the path; a base ring of a lane-less base is searched by its first release that needs it.
                Entity baseStation = Entity.Null, fallback = Entity.Null;
                RollSpotCaches();
                foreach (Entity b in m_Bases)
                    if (Live(b) && m_StationPos.ContainsKey(b))
                    {
                        if (fallback == Entity.Null)
                            fallback = b;
                        List<SkiCustodyRules.WalkLane> own = StationLanes(b);
                        if (own != null && own.Count > 0)
                        {
                            baseStation = b;
                            break;
                        }
                    }
                if (baseStation == Entity.Null)
                    baseStation = fallback;
                if (baseStation != Entity.Null)
                {
                    SkiCustodyRules.ReleaseSpot spot = PickSpot(baseStation, baseStation, m_StationPos[baseStation], out float3 point);
                    bool laneAt = WalkLaneAt(point);
                    spotText = FormattableString.Invariant($"{spot}, lane at the pick {laneAt}");
                }
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! Riders [spot warm]: the release spot pre-warm threw (custody is not affected; the first release pays its cold caches):\n{e}");
            }
            Mod.Log.Info(FormattableString.Invariant($"Riders [spot warm]: {SkiWaitProbe.Ms(t0):F2} ms at load ({spotText}), at frame {m_Simulation.frameIndex}"));
        }
    }
}
