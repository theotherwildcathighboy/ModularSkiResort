// SkiRiderSystem.DayWarm (r84, the r82 check): the intercept, line pass and proximity paths' call tree is compiled on a worker thread at the
// first Game-mode preload, once per process (SkiWarmUp, the T349 pattern of SkiRiderSystem.LunchWarm.cs), so the first arrivals, the first
// boarding and the first top unload do not pay Mono's first-use compile on a game frame.
// Why (logs of r80 and r82, docs research field 2026-12-10):
//   - the first intercept pass of the process: "Riders [cost] spike 12.17 ms: ... day 11.71" with "boot routes built 0 (2.01 ms ...)"
//     (r82, the first 4 sightseeing tourists taken: "Riders [outings]: first ... taken into the lift lines" in the same frame), 9.7 ms
//     that is not route work; r80 OFF1: day 19.95 with routes 12.14 (7.8 ms not route work), the first ski-day arrivals. The passes of
//     the next frames took day 3.7-5.5 ms.
//   - the first top unload (proximity 9.85 ms, r82; 9.11 ms, r80): its carrier side is SkiCarrierSystem.PlayWarm.cs; the rider side
//     (UnloadAtTop, the hand) is here.
// Roots: DayWarmMethods (SkiRiderSystem, every partial file) and the pure rules they call. Nothing runs, nothing is written: only code is
// compiled. One "Riders [day warm]" line at the first intercept pass with claims or outings, with "ready" yes / no.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private static bool s_DayWarmStarted, s_DayWarmLogged;
        private static string s_DayWarmAtIntercept;
        private static volatile bool s_DayWarmDone;
        private static volatile string s_DayWarmText;

        /// <summary>The roots in SkiRiderSystem (their callees follow; LiftBatch SRC84 keeps every name declared).</summary>
        internal static readonly string[] DayWarmMethods =
        {
            // the intercept (claimed ski days, families, sightseeing outings)
            "DayUpdate", "Intercept", "TakeSolo", "InterceptGroup", "OutingScan", "OutingTick", "PlanBootWalk", "DayDeadline", "OutingDeadline",
            "BeginInterceptPass", "RunInterceptPass", "EndPass", "CarryPass", "NoteTake", "TakeEstimate",   // r86: the pass under a frame budget
            // the line pass
            "LinePass", "LinePassBudgeted", "CountCarrierRiders", "ApplyCloseRequests",
            // proximity: boarding, the base and top unloads, the hand to a ski carrier
            "Proximity", "BoardFrom", "UnloadAtBase", "UnloadAtTop", "HandOff", "Board", "Hand", "Hide", "Show",
        };

        /// <summary>The pure rules of these paths (every method).</summary>
        private static readonly Type[] DayWarmTypes =
        {
            typeof(SkiLiftDayRules), typeof(SkiOutingRules), typeof(SkiDayRules), typeof(BootWalkRules), typeof(SkiCustodyRules),
        };

        /// <summary>The closed collections the paths keep (every method, private ones included).</summary>
        private static readonly Type[] DayWarmCollections =
        {
            typeof(Dictionary<Entity, Rider>), typeof(Dictionary<Entity, Entity>), typeof(Dictionary<Entity, Anchor>), typeof(Dictionary<Entity, float>),
            typeof(List<Rider>), typeof(HashSet<Entity>),
        };

        /// <summary>Once per process, at the first Game-mode preload (the loading screen): the walk on a worker thread.</summary>
        private static void StartDayWarm()
        {
            if (s_DayWarmStarted)
                return;
            s_DayWarmStarted = true;
            Task.Run(() =>
            {
                try
                {
                    s_DayWarmText = SkiWarmUp.Run(DayWarmTypes, DayWarmRoots()).Text();
                }
                catch (Exception e)
                {
                    s_DayWarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first use pays its first-use cost)";
                }
                s_DayWarmDone = true;
            });
        }

        private static IEnumerable<MethodBase> DayWarmRoots()
        {
            var list = new List<MethodBase>();
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var wanted = new HashSet<string>(DayWarmMethods);
            foreach (MethodInfo m in typeof(SkiRiderSystem).GetMethods(own))
                if (wanted.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters)
                    list.Add(m);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (Type c in DayWarmCollections)
            {
                foreach (MethodInfo m in c.GetMethods(all))
                    list.Add(m);
                foreach (ConstructorInfo k in c.GetConstructors(all))
                    list.Add(k);
            }
            return list;
        }

        /// <summary>At the first intercept pass of the process with claims or outings: was the walk done.</summary>
        private static void NoteDayWarmAtIntercept()
        {
            if (s_DayWarmAtIntercept == null)
                s_DayWarmAtIntercept = s_DayWarmDone ? "ready at the first intercept pass" : "NOT ready at the first intercept pass (it paid part of the first-use compile)";
        }

        /// <summary>The warm line, once per process, after the frame's timer (PIPELINE: no log line in a timed region).</summary>
        private static void FlushDayWarmLine()
        {
            if (s_DayWarmAtIntercept == null || s_DayWarmLogged)
                return;
            s_DayWarmLogged = true;
            Mod.Log.Info($"Riders [day warm]: the intercept, line pass and proximity paths' call tree: {(s_DayWarmDone ? s_DayWarmText ?? "done" : "still compiling")}; " +
                         s_DayWarmAtIntercept);
        }
    }
}
