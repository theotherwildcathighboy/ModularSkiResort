// SkiCarrierSystem.RouteWarm (r81, the r80 check: the first boot walk route build of the game process took 12.14 ms, later ones of the
// same kind 3.5-5 ms): the route path's call tree is compiled on a worker thread at the first Game-mode preload, once per process
// (SkiWarmUp, the T349 pattern of SkiRiderSystem.LunchWarm.cs), so the first build does not pay Mono's first-use compile on a game frame.
// Roots: the route methods of SkiCarrierSystem.BootWalk.cs (RouteWarmMethods), the pure planner (BootWalkRules, LegMemo, LegKey) and the
// closed collections the build keeps. Nothing runs, nothing is written: only code is compiled. One "Skiers [route warm]" line at the
// first finished build of the process, with "ready at the first build" yes / no.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public partial class SkiCarrierSystem
    {
        private static bool s_RouteWarmStarted, s_RouteWarmAsked, s_RouteWarmLogged, s_RouteWarmReady;
        private static volatile bool s_RouteWarmDone;
        private static volatile string s_RouteWarmText;

        /// <summary>The route path's methods in SkiCarrierSystem.BootWalk.cs (their callees follow).</summary>
        internal static readonly string[] RouteWarmMethods =
        {
            "BootRouteLength", "RouteOf", "RouteWhileBuilding", "RollRouteFrame", "AdvanceRoute", "BeginRoute", "StepRoute", "FinishRoute",
            "CopyRoute", "BeginBuild", "PlanStep", "LogRefusedRoute", "BuildingOf", "FootprintOf", "CollectRouteObstacles", "RouteLookups",
            "CollectRouteRoads", "SidewalkOffset", "JunctionTrim", "NameOf", "Id",
        };

        private static readonly Type[] RouteWarmTypes = { typeof(BootWalkRules), typeof(LegMemo), typeof(LegKey) };

        private static readonly Type[] RouteWarmCollections =
        {
            typeof(Dictionary<(Entity, Entity), BootRoute>), typeof(Dictionary<LegKey, bool>), typeof(Dictionary<Entity, (bool, float2, float2)>),
            typeof(HashSet<(Entity, Entity)>), typeof(HashSet<Entity>),
        };

        /// <summary>Once per process, at the first Game-mode preload (the loading screen): the walk on a worker thread.</summary>
        private static void StartRouteWarm()
        {
            if (s_RouteWarmStarted)
                return;
            s_RouteWarmStarted = true;
            Task.Run(() =>
            {
                try
                {
                    s_RouteWarmText = SkiWarmUp.Run(RouteWarmTypes, RouteWarmRoots()).Text();
                }
                catch (Exception e)
                {
                    s_RouteWarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first route build pays its first-use cost)";
                }
                s_RouteWarmDone = true;
            });
        }

        private static IEnumerable<MethodBase> RouteWarmRoots()
        {
            var list = new List<MethodBase>();
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var wanted = new HashSet<string>(RouteWarmMethods);
            foreach (MethodInfo m in typeof(SkiCarrierSystem).GetMethods(own))
                if (wanted.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters)
                    list.Add(m);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (Type c in RouteWarmCollections)
            {
                foreach (MethodInfo m in c.GetMethods(all))
                    list.Add(m);
                foreach (ConstructorInfo k in c.GetConstructors(all))
                    list.Add(k);
            }
            return list;
        }

        /// <summary>At the first finished build of the process (FinishRoute): was the walk done.</summary>
        private static void NoteRouteWarmAtFirstBuild()
        {
            if (s_RouteWarmAsked)
                return;
            s_RouteWarmAsked = true;
            s_RouteWarmReady = s_RouteWarmDone;
        }

        /// <summary>The warm line, once per process, after the frame's timer (OnUpdate's end; PIPELINE: no log line in a timed region).</summary>
        private static void FlushRouteWarmLine()
        {
            if (!s_RouteWarmAsked || s_RouteWarmLogged)
                return;
            s_RouteWarmLogged = true;
            Mod.Log.Info($"Skiers [route warm]: the boot walk route path's call tree: {(s_RouteWarmReady ? s_RouteWarmText ?? "done" : "still compiling")}; " +
                         $"{(s_RouteWarmReady ? "ready at the first build" : "NOT ready at the first build (it paid part of the first-use compile)")}");
        }
    }
}
