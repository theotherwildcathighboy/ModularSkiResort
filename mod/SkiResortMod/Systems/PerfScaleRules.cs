// PerfScaleRules: the pure early-out decisions of the perf rules. A system's per-frame or periodic cost must scale
// with OUR entities (signs, runs, lifts, chairs, riders, lodges, coaches), never with the city's buildings / citizens / vehicles / lanes.
// Each rule below decides when a system may skip its work, or when a cached list of ours must be rebuilt by one city-wide walk.
// Pure: no ECS, no Game types. Test host: tests/BindingBatch (PerfScaleTests.cs).

using System;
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

        /// <summary>Which run query a sweep reads: the full one (runs still carrying Owner(sign), legacy) in the load pass and in every
        /// sweep after a failed load pass (the flag stays for the load, so each retry sees and migrates them); else the free one.</summary>
        public static bool RunQueryOwned(bool loadPass, bool loadPassFailed, bool retryPending) => loadPass || loadPassFailed || retryPending;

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

        // ------------------------------------------------------------ LiftCensusSystem: the build's harvest

        /// <summary>A census build walks every building and every net edge of the city only for the load's baseline, after a Created lift
        /// edge / node / station (a new entity the scope does not hold yet), or while no city walk ran this load. Every other build
        /// (an Updated-only edit, a requested build, a removal, the 4096-frame watchdog except every 16th: CensusAuditDue) re-reads the scope: the lift edges and stations
        /// of the last build plus the ones the probes saw since. ChairPinSystem and the tram read the same scope for their rebuilds.</summary>
        public static bool CensusWalksCity(bool baseline, bool createdSinceLastBuild, bool scopeValid) =>
            baseline || createdSinceLastBuild || !scopeValid;

        /// <summary>Every Nth watchdog build is a city walk again (the audit). It finds a lift edge or station that came without a
        /// Created tag the census saw (another mod that instantiates entities directly). One walk per N watchdog periods keeps the cost
        /// invisible: 16 x 4096 frames is about 18 minutes of rendered time.</summary>
        public const int CensusAuditEvery = 16;

        /// <summary>True for the 16th, 32nd, ... watchdog build of this load (<paramref name="watchdogBuildNumber"/> counts from 1).</summary>
        public static bool CensusAuditDue(int watchdogBuildNumber) =>
            watchdogBuildNumber > 0 && watchdogBuildNumber % CensusAuditEvery == 0;

        // ------------------------------------------------------------ Watchdogs and polls while paused

        /// <summary>The most sim frames one call counts. Vanilla steps at most 8 per main loop frame (SimulationSystem.cs:255-256,
        /// 1.7.0f1). The cap stops a load, which moves the frame index by any amount, from firing a watchdog at once.</summary>
        public const uint MaxSimFramesPerCall = 64;

        /// <summary>A watchdog or poll clock counts sim frames, not main loop frames: the frame index delta since the system's last
        /// call. Paused, it is 0, so a paused watchdog does no work and piles up no backlog for the first frame after an unpause. At a
        /// high frame rate the clock keeps its real-time pace (1x: 60 sim frames per second at any fps). A step back (a load) counts 0,
        /// and one call counts at most <see cref="MaxSimFramesPerCall"/>. <paramref name="lastSimFrame"/> is the system's own record.
        /// It is updated here.</summary>
        public static uint SimFramesAdvanced(uint simFrame, ref uint lastSimFrame)
        {
            uint delta = simFrame > lastSimFrame ? simFrame - lastSimFrame : 0u;
            lastSimFrame = simFrame;
            return delta < MaxSimFramesPerCall ? delta : MaxSimFramesPerCall;
        }

        /// <summary>True when at least <paramref name="period"/> sim frames passed since the last run
        /// (<paramref name="lastRunSimFrame"/>, set here on a true). A step back (a load) runs at once. A cadence on the sim frame
        /// cannot phase-lock with the frame rate, as a test "frame % N and the sim stepped this frame" can.</summary>
        public static bool SimDue(uint simFrame, ref uint lastRunSimFrame, uint period)
        {
            if (simFrame >= lastRunSimFrame && simFrame - lastRunSimFrame < period)
                return false;
            lastRunSimFrame = simFrame;
            return true;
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

        /// <summary>Simulation steps the group cut keeps reading after a vehicle with passengers was removed. A passenger lives up to 15
        /// more steps (creatures tick in 16 groups) and can become the leader of a group in that time; twice that, for the frame delay.</summary>
        public const uint GoneHoldSteps = 32;

        /// <summary>The hold after a removed vehicle, in simulation steps (8x speed runs 8 in one frame, a pause none).</summary>
        public static bool GoneHolds(bool anyRemoved, uint removedAt, uint now) => anyRemoved && now - removedAt <= GoneHoldSteps;

        /// <summary>The group cut reads changed GroupMember chunks only while a creature can sit in a vehicle of ours (a custody vehicle
        /// exists) or in a removed one (<paramref name="removedHolds"/>, GoneHolds). <paramref name="fullPass"/>: the first frame with a
        /// custody vehicle after frames without one (<paramref name="noneLastFrame"/>: the change filter lost them) or the load's first
        /// frame. A removed vehicle needs no full pass: only a group that changes after the removal matters.</summary>
        public static bool GroupCutRuns(bool inGame, bool anyCustodyVehicle, bool removedHolds, bool noneLastFrame, bool fullPending, out bool fullPass)
        {
            fullPass = false;
            if (!inGame || !(anyCustodyVehicle || removedHolds))
                return false;
            fullPass = fullPending || (anyCustodyVehicle && noneLastFrame);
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

        // ------------------------------------------------------------ SkiLiftTicketSystem.Presale

        /// <summary>Rows of the pre-season sale applied per ticket tick (16 frames): a big pool of resident households never lands on one frame.</summary>
        public const int SaleRowsPerTick = 1024;

        /// <summary>End (exclusive) of the next slice of the sale rows: <paramref name="budget"/> rows from <paramref name="from"/>, at most
        /// <paramref name="length"/>. A non-positive budget still moves one row, so the sale always finishes.</summary>
        public static int SaleSliceEnd(int from, int length, int budget)
        {
            int step = budget < 1 ? 1 : budget;
            long end = (long)from + step;
            return end > length ? length : (int)end;
        }

        /// <summary>What a buyer pays when its row lands (ApplySaleSlice, the same frame as its standing): the price, never more than the
        /// money it holds now (the sale job saw the money slices earlier), never below 0.</summary>
        public static int SalePay(int price, int moneyNow) => System.Math.Min(price < 0 ? 0 : price, moneyNow < 0 ? 0 : moneyNow);

        // ------------------------------------------------------------ a main-thread pass in a MainLoop phase (SkiSeasonDressSystem)

        /// <summary>A periodic main-thread pass in a Modification phase runs every frame of the MainLoop, while the last simulation step's
        /// jobs may still run. Its EntityManager reads and writes of a city-written type wait for them. So the pass may start up to
        /// <paramref name="early"/> frames before it is due, on the first frame on which the jobs on its types are done
        /// (<paramref name="quiet"/>: the system's Dependency IsCompleted, no wait). At <paramref name="due"/> frames it runs anyway (a busy
        /// frame waits, as before). The longest gap between two passes stays <paramref name="due"/> frames, so a bound sized for it holds.</summary>
        public static bool QuietPassNow(int framesSincePass, bool quiet, int due, int early)
        {
            if (framesSincePass >= due)
                return true;
            return quiet && framesSincePass >= due - (early < 0 ? 0 : early);
        }

        // ------------------------------------------------------------ SkiGuestCounterSystem

        /// <summary>The guest counter's target map (a per-tick park count and a park-building walk) is kept only while something of ours
        /// exists in the city (ResortPresence.Present, which fails open).</summary>
        public static bool MapWalkAllowed(bool resortPresent) => resortPresent;

        // ------------------------------------------------------------ SkiReachCensusSystem

        /// <summary>A reading is at most this many census passes old (68 s each at speed 1) before the job runs again.</summary>
        public const int ReachCensusMaxPasses = 8;

        /// <summary>The census compares a reach as this key: 100 m steps, at least 1. A reach under 1 km no longer gives 0 (which made the
        /// census read as never seen, so the job ran every pass).</summary>
        public static int ReachKey(double dayTripM) => dayTripM >= 100.0 ? (int)(dayTripM / 100.0) : 1;

        /// <summary>The reach census waits for a busy ski-days pass job at most once in a row (MaxReachWaitSkips). The pass job is rescheduled
        /// every 64 frames and the census runs every 4096: with aligned offsets the job would be busy at every census update, and an
        /// unbounded skip would never read. After the skip the census completes the job and reads.</summary>
        public const int MaxReachWaitSkips = 1;

        public static bool ReachCensusSkips(bool passJobDone, int skipsInRow) => !passJobDone && skipsInRow < MaxReachWaitSkips;

        /// <summary>The reach census job runs again when the household count moved 2 % or more (and at least 8 households) since the last
        /// read, the targets or the reach changed, or the last read is <see cref="ReachCensusMaxPasses"/> passes old.</summary>
        public static bool ReachCensusDue(int households, int lastHouseholds, bool sameTargets, bool sameReach, int passesSince)
        {
            if (!sameTargets || !sameReach || passesSince >= ReachCensusMaxPasses)
                return true;
            int moved = households > lastHouseholds ? households - lastHouseholds : lastHouseholds - households;
            return moved >= 8 && moved * 50L >= lastHouseholds;
        }

        // ------------------------------------------------------------ The load intake and the lift icon passes

        /// <summary>The Sync intake reads the stamp census' kept lists (KeptLists) only when the stamp system is live and the lists are
        /// valid this load. Otherwise it walks every building, unowned net edge and area itself (the fallback).</summary>
        public static bool IntakeReadsLists(bool stampLive, bool listsValid) => stampLive && listsValid;

        /// <summary>The stamp census' Created watch adds to the kept lists only while they are valid and not yet taken by the intake.</summary>
        public static bool StampWatchRuns(bool listsValid, bool released) => listsValid && !released;

        /// <summary>The "Stamp [census] after building" line walks the city again: a dev read, so only with Measurement diagnostics on.
        /// The load census (which also fills the kept lists) always runs.</summary>
        public static bool CensusAfterBuildingRuns(bool diagnosticsOn) => diagnosticsOn;

        /// <summary>LiftPowerCueSystem's edge pass walks every powered net edge of the city every Nth status pass (the audit, about 68 s of
        /// sim time at speed 1), and compares the walk with the census scope.</summary>
        public const int PowerCueAuditEvery = 32;

        /// <summary>The lift edge pass of LiftPowerCueSystem walks the city on the load's first pass, while the census scope is not current
        /// (not armed, not built, a build pending), after an audit found a miss (for the rest of the load), and on every
        /// <see cref="PowerCueAuditEvery"/>th status pass (<paramref name="statusPass"/> counts from 1). Else it reads the scope: the census
        /// lift edges plus the marker sub-nets of the census stations.</summary>
        public static bool PowerCueWalksCity(bool firstPass, bool scopeCurrent, bool missSeen, int statusPass) =>
            firstPass || !scopeCurrent || missSeen || (statusPass > 0 && statusPass % PowerCueAuditEvery == 0);

        /// <summary>The scope of the lift power cue pass: every census lift edge that <paramref name="isCueEdge"/> accepts, then every
        /// sub-net entry of every census station that <paramref name="isCueEdge"/> accepts (the station's marker stub), each once, in that
        /// order. <paramref name="into"/> and <paramref name="seen"/> are cleared first. Returns the count.</summary>
        public static int CueEdgeScope<T>(IReadOnlyList<T> liftEdges, IReadOnlyList<T> stations, Func<T, List<T>, int> subNetsOf,
                                          Func<T, bool> isCueEdge, List<T> scratch, HashSet<T> seen, List<T> into)
        {
            into.Clear();
            seen.Clear();
            for (int i = 0; i < liftEdges.Count; i++)
                if (isCueEdge(liftEdges[i]) && seen.Add(liftEdges[i]))
                    into.Add(liftEdges[i]);
            for (int s = 0; s < stations.Count; s++)
            {
                scratch.Clear();
                subNetsOf(stations[s], scratch);
                for (int k = 0; k < scratch.Count; k++)
                    if (isCueEdge(scratch[k]) && seen.Add(scratch[k]))
                        into.Add(scratch[k]);
            }
            return into.Count;
        }

        /// <summary>The power cue audit: SetDifference of the census scope and the city walk over the entries that <paramref name="gone"/>
        /// rejects. An edge deleted this frame is still in the walk (no Deleted filter) but not in a census built this frame: not a miss.
        /// The kept entries stay in <paramref name="keptScope"/> and <paramref name="keptWalk"/> (cleared first) for the log counts.</summary>
        public static int CueAuditDifference<T>(List<T> scope, List<T> walk, Func<T, bool> gone, List<T> keptScope, List<T> keptWalk,
                                                HashSet<T> scratch)
        {
            keptScope.Clear();
            keptWalk.Clear();
            for (int i = 0; i < scope.Count; i++)
                if (!gone(scope[i]))
                    keptScope.Add(scope[i]);
            for (int i = 0; i < walk.Count; i++)
                if (!gone(walk[i]))
                    keptWalk.Add(walk[i]);
            return SetDifference(keptScope, keptWalk, scratch);
        }

        /// <summary>Entries of <paramref name="a"/> missing from <paramref name="b"/> plus entries of <paramref name="b"/> missing from
        /// <paramref name="a"/> (each list's duplicates count once). 0 = the same set. The audits compare a scope with a walk.</summary>
        public static int SetDifference<T>(List<T> a, List<T> b, HashSet<T> scratch)
        {
            scratch.Clear();
            for (int i = 0; i < b.Count; i++)
                scratch.Add(b[i]);
            int diff = 0;
            var inA = new HashSet<T>();
            for (int i = 0; i < a.Count; i++)
            {
                if (!inA.Add(a[i]))
                    continue;
                if (!scratch.Contains(a[i]))
                    diff++;
            }
            foreach (T x in scratch)
                if (!inA.Contains(x))
                    diff++;
            return diff;
        }
    }
}
