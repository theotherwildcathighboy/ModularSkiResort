// PerfScaleRules: the pure early-out decisions of the r236 perf round (DECISIONS 1068). A system's per-frame or periodic cost must scale
// with OUR entities (signs, runs, lifts, chairs, riders, lodges, coaches), never with the city's buildings / citizens / vehicles / lanes.
// Each rule below decides when a system may skip its work, or when a cached list of ours must be rebuilt by one city-wide walk.
// Pure: no ECS, no Game types. Test host: tests/BindingBatch (PerfScaleTests.cs).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PerfScaleRules
    {
        // ------------------------------------------------------------ SkiRunOwnershipSystem: the sign cache

        /// <summary>The sign cache must be rebuilt by the city-wide building walk: it is not valid (load, a sign was placed), or no sign
        /// watcher reports events this load (Editor, or SkiRunBindTriggerSystem disabled by an exception), so every read walks.</summary>
        public static bool MustWalkGates(bool cacheValid, bool watchLive) => !cacheValid || !watchLive;

        /// <summary>Index of the nearest position to <paramref name="xz"/>, -1 when none. <paramref name="distance"/> = its distance or
        /// +inf. A NaN position (a sign without a Transform) never wins. Ties keep the first, like the old chunk walk.</summary>
        public static int NearestGate(List<float2> positions, float2 xz, out float distance)
        {
            distance = float.PositiveInfinity;
            int best = -1;
            for (int i = 0; i < positions.Count; i++)
            {
                float d = math.distance(xz, positions[i]);
                if (d < distance)
                {
                    distance = d;
                    best = i;
                }
            }
            return best;
        }

        // ------------------------------------------------------------ SkiRiderSystem: the custody seat scan

        public enum SeatScan : byte
        {
            /// <summary>Nothing to do this frame.</summary>
            None,
            /// <summary>Schedule the scan job and complete it now (the load's first scan, a dev every-frame assert). Once per load.</summary>
            Now,
            /// <summary>Act on the job scheduled last scan (done long ago: no wait), then schedule the next one (no main-thread sync).</summary>
            HarvestAndSchedule,
        }

        /// <summary>The custody seat scan. No custody vehicle in the city (no lift, no carrier): nothing to scan, ever.</summary>
        public static SeatScan SeatScanAction(bool anyCustodyVehicle, bool due, bool firstOfLoad, bool devEveryFrame)
        {
            if (!anyCustodyVehicle || !due)
                return SeatScan.None;
            return firstOfLoad || devEveryFrame ? SeatScan.Now : SeatScan.HarvestAndSchedule;
        }

        // ------------------------------------------------------------ SkiGroupCutSystem

        /// <summary>The group cut reads changed GroupMember chunks only while a creature can sit in a vehicle of ours (a custody vehicle
        /// exists). <paramref name="fullPass"/>: the first frame the gate opens after it was shut (the change filter lost the frames
        /// between) or the load's first frame.</summary>
        public static bool GroupCutRuns(bool inGame, bool anyCustodyVehicle, bool gatedLastFrame, bool fullPending, out bool fullPass)
        {
            fullPass = false;
            if (!inGame || !anyCustodyVehicle)
                return false;
            fullPass = fullPending || gatedLastFrame;
            return true;
        }

        // ------------------------------------------------------------ SkiCustodyHeal

        /// <summary>A periodic heal pass (after the load's two passes) has work only when something of ours or a ride exists: a marked
        /// custody vehicle, an amusement ride cart, or a citizen tagged EngagedInActivity. A pass asked for at once (a custody system
        /// switched off) always runs. The two load passes always run.</summary>
        public static bool HealPassRuns(int pass, bool passNow, bool anyMarked, bool anyCart, bool anyEngaged) =>
            pass <= 2 || passNow || anyMarked || anyCart || anyEngaged;

        /// <summary>The heal jobs of a periodic pass are not completed on the main thread (the barrier plays them this frame); the load
        /// passes complete at once because their counts go into the load line.</summary>
        public static bool HealCompletesAtOnce(int pass) => pass <= 2;

        // ------------------------------------------------------------ SkiCoachSystem

        /// <summary>Ticks the coach job keeps running after the last depot route / coach slot is gone (and after a load): it deletes our
        /// coaches whose depot left. After that, a city with no depot route schedules nothing over its public-transport vehicles.</summary>
        public const int CoachCleanupTicks = 4;

        /// <summary>The coach job runs while a depot has a route or a coach slot is known, and for CoachCleanupTicks ticks after both are
        /// gone. <paramref name="nextCleanupLeft"/> is the counter for the next tick.</summary>
        public static bool CoachJobRuns(int lodges, int slots, int cleanupLeft, out int nextCleanupLeft)
        {
            if (lodges > 0 || slots > 0)
            {
                nextCleanupLeft = CoachCleanupTicks;
                return true;
            }
            nextCleanupLeft = cleanupLeft > 0 ? cleanupLeft - 1 : 0;
            return cleanupLeft > 0;
        }
    }
}
