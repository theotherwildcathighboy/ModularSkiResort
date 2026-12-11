// SkiRiderSystem.Warm (wave 3, DECISIONS 745 call 1): the release path is warmed at load, so the first skier release of a session does
// not pay its first-use costs on a game frame.
// Why: the wave-2 slot (WAVE2-MERGE 5.5) measured the first skier release after a load at 9.01 ms and 8.61 ms (finish 9.00, release 6.65:
// lane search 2.42 with 0 ms of tree waits, writes 1.40 of which the first write 0.18), where every later release stayed under 3 ms.
// Both spikes were the first release of the game process: the load before the second one released no skier. Mono compiles a method on
// its first call (the release path is ~20 methods of ours plus one EntityManager generic per component type it writes), and nothing
// else in a load runs that path before the first skier goes home. Reading of the spike lines; unverified until the slot.
// What, once per load at the first frame that knows a base station:
//   1. compile   (once per process) RuntimeHelpers.PrepareMethod + RuntimeMethodHandle.GetFunctionPointer on the release path's methods
//                (ours, by name in ReleaseMethods) and on the EntityManager generics it calls, closed over the component types the
//                release writes (ReleaseGenerics). Nothing runs, nothing is written: only code is compiled.
//   2. spot      PickSpot at a base station (the station lanes, the lane search, the release pick, the base ring when the station has
//                no lane) and WalkLaneAt: read-only, it fills the same per-frame and base-ring caches a release would fill.
// The "Riders [warm]" line gives each step's ms. The slot proof: the warm line at load carries the cold cost, and the first
// "Skiers [cost] spike" line with a release is gone or far smaller. A second load in the same process shows a cheap warm line; if the
// first release of that load still spikes, the cold part is per load, not per process.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private bool m_WarmPending;
        private static bool s_ReleaseCompiled;

        /// <summary>The release path's own methods (all overloads), compiled once per process (step 1).</summary>
        private static readonly (Type type, string[] names)[] ReleaseMethods =
        {
            (typeof(SkiRiderSystem), new[] { "ReleaseRider", "ReleaseFromCarrier", "ReleaseWrites", "Compose", "TraceReleased", "TakeIntoLine",
                                             "FlushSpotLog", "RollSpotCaches", "PickSpot", "StationLanes", "BaseLanes", "AddStationLanes", "AddLanesAround",
                                             "AddWalkLane", "WalkLaneAt", "NearestBase", "OnCarrier", "Adopted", "Forget", "Unload", "LoadOf",
                                             "Live", "RiderLive" }),
            (typeof(SkiCarrierSystem), new[] { "Finish", "Remove", "RetireCarriers" }),
            (typeof(SkiCustodyRules), new[] { "PickReleaseSpot", "SearchRings", "WidenToWalkLanes", "NearestOnCubic", "LowerBoundXZ", "IsReleaseLane" }),
            (typeof(SkiCustodyRelease), new[] { "ResetWalker", "ResetPath" }),
            (typeof(SkiLiftDayRules), new[] { "AtOrAfter" }),
        };

        /// <summary>The EntityManager generics of the release (ReleaseWrites, OnCarrier, Adopted, ResetWalker), each closed over the
        /// component types it is called with there (step 1).</summary>
        private static readonly (string method, Type[] types)[] ReleaseGenerics =
        {
            ("RemoveComponent", new[] { typeof(Game.Citizens.EngagedInActivity), typeof(Game.Citizens.Leisure), typeof(Game.Objects.Relative),
                                        typeof(Game.Objects.Unspawned), typeof(Game.Creatures.CurrentVehicle), typeof(Game.Creatures.RidePassengerAnimation) }),
            ("AddComponent", new[] { typeof(Game.Common.Updated), typeof(Game.Common.BatchesUpdated) }),
            ("SetComponentData", new[] { typeof(Game.Creatures.HumanCurrentLane), typeof(Game.Objects.Transform), typeof(Game.Creatures.Resident),
                                         typeof(Game.Pathfind.PathOwner), typeof(Game.Vehicles.Blocker) }),
            ("GetComponentData", new[] { typeof(Game.Creatures.Resident), typeof(Game.Creatures.CurrentVehicle), typeof(Game.Common.Target),
                                         typeof(Game.Objects.Transform), typeof(Game.Pathfind.PathOwner) }),
            ("HasComponent", new[] { typeof(Game.Creatures.Resident), typeof(Game.Creatures.CurrentVehicle), typeof(Game.Common.Target),
                                     typeof(Game.Pathfind.PathOwner), typeof(Game.Vehicles.Blocker), typeof(Game.Common.Deleted) }),
            ("HasBuffer", new[] { typeof(Game.Pathfind.PathElement) }),
            ("GetBuffer", new[] { typeof(Game.Pathfind.PathElement) }),
        };

        private void WarmReleasePath()
        {
            m_WarmPending = false;
            long t0 = Stopwatch.GetTimestamp();
            double compileMs = 0.0, spotMs = 0.0;
            int compiled = -1, failed = 0;
            string spotText = "no base";
            try
            {
                if (!s_ReleaseCompiled)
                {
                    s_ReleaseCompiled = true;
                    compiled = CompileReleasePath(out failed);
                    compileMs = SkiWaitProbe.Ms(t0);
                }

                long s0 = Stopwatch.GetTimestamp();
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
                spotMs = SkiWaitProbe.Ms(s0);
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! Riders [warm]: the release path pre-warm threw (custody is not affected; the first release pays its first-use cost):\n{e}");
            }
            string compileText = compiled < 0 ? "done earlier this session"
                                              : FormattableString.Invariant($"{compiled} method(s), {failed} refused, {compileMs:F2} ms");
            Mod.Log.Info(FormattableString.Invariant(
                $"Riders [warm]: release path warmed at load in {SkiWaitProbe.Ms(t0):F2} ms: compile {compileText}, spot {spotMs:F2} ms ({spotText}), ") +
                FormattableString.Invariant($"at frame {m_Simulation.frameIndex}"));
        }

        /// <summary>Step 1: PrepareMethod + GetFunctionPointer on every non-generic method named in ReleaseMethods (all overloads) and on
        /// the closed EntityManager generics of ReleaseGenerics (the overloads whose first parameter is an Entity). The count of methods
        /// handed to the runtime; <paramref name="failed"/> the ones it refused (each is only a missed warm-up).</summary>
        private static int CompileReleasePath(out int failed)
        {
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            int n = 0;
            failed = 0;
            foreach ((Type type, string[] names) in ReleaseMethods)
            {
                var wanted = new HashSet<string>(names);
                foreach (MethodInfo m in type.GetMethods(own))
                    if (wanted.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters)
                        Compile(m, ref n, ref failed);
            }
            MethodInfo[] em = typeof(EntityManager).GetMethods(BindingFlags.Public | BindingFlags.Instance);
            foreach ((string name, Type[] types) in ReleaseGenerics)
                foreach (MethodInfo def in em)
                {
                    if (def.Name != name || !def.IsGenericMethodDefinition || def.GetGenericArguments().Length != 1)
                        continue;
                    ParameterInfo[] ps = def.GetParameters();
                    if (ps.Length == 0 || ps[0].ParameterType != typeof(Entity))
                        continue;
                    foreach (Type t in types)
                    {
                        MethodInfo closed;
                        try { closed = def.MakeGenericMethod(t); }
                        catch (ArgumentException) { continue; }   // a constraint the type does not meet (another overload takes it)
                        Compile(closed, ref n, ref failed);
                    }
                }
            return n;
        }

        private static void Compile(MethodInfo m, ref int n, ref int failed)
        {
            try
            {
                RuntimeHelpers.PrepareMethod(m.MethodHandle);
                m.MethodHandle.GetFunctionPointer();
                n++;
            }
            catch (Exception)
            {
                failed++;
            }
        }
    }
}
