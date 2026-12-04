// SkiRiderSystem.Warm (wave 3, DECISIONS 745 call a): the release path is warmed at load, so the first skier release of a session does
// not pay its first-use costs on a game frame.
// Why: the wave-2 slot (WAVE2-MERGE 5.5) measured the first skier release after a load at 9.01 ms and 8.61 ms (finish 9.00, release 6.65:
// lane search 2.42 with 0 ms of tree waits, writes 1.40 of which the first write 0.18), where every later release stayed under 3 ms.
// Both spikes were the first release of the game process: the load before the second one released no skier. Mono compiles a method on
// its first call (the release path is ~20 methods of ours plus one EntityManager generic per component type it writes), and nothing
// else in a load runs that path before the first skier goes home.
// What: once per load, at the first frame that knows a base station:
//   1. compile   (once per process) RuntimeMethodHandle.GetFunctionPointer on the release methods that steps 2-4 do not run
//                (ReleaseRider, ReleaseFromCarrier, Compose, SkiCarrierSystem.Finish, ...). Mono compiles a method there; its callees
//                compile at their first call, which steps 2-4 make.
//   2. spot      PickSpot at a base station (the station lanes, the lane search, the release pick, the base ring when the station has
//                no lane) and WalkLaneAt: read-only, it fills the same per-frame and base-ring caches a release would fill.
//   3. writes    ReleaseWrites, the release's own writes, on a scratch creature with a scratch citizen, both destroyed in this call
//                (no system runs between: nothing else ever sees them).
//   4. table     OnCarrier, Adopted and Forget on the scratch creature (the table entry is removed again).
// The "Riders [warm]" line gives each step's ms. The slot proof: the warm line at load carries the cold cost, and the first
// "Skiers [cost] spike" line with a release is gone or far smaller. A second load in the same process shows a cheap warm line; if the
// first release of that load still spikes, the cold part is per load, not per process.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private bool m_WarmPending;
        private static bool s_ReleaseCompiled;

        /// <summary>Release-path methods that the spot, writes and table steps do not call: compiled once per process (step 1).</summary>
        private static readonly (Type type, string[] names)[] ReleaseMethods =
        {
            (typeof(SkiRiderSystem), new[] { "ReleaseRider", "ReleaseFromCarrier", "Compose", "TraceReleased", "TakeIntoLine", "FlushSpotLog" }),
            (typeof(SkiCarrierSystem), new[] { "Finish", "Remove", "RetireCarriers" }),
            (typeof(SkiLiftDayRules), new[] { "AtOrAfter" }),
        };

        private void WarmReleasePath()
        {
            m_WarmPending = false;
            EntityManager em = EntityManager;
            Entity scratch = Entity.Null, citizen = Entity.Null;
            long t0 = Stopwatch.GetTimestamp();
            double compileMs = 0.0, spotMs = 0.0, writesMs = 0.0, tableMs = 0.0;
            int compiled = -1;
            string spotText = "no base";
            try
            {
                if (!s_ReleaseCompiled)
                {
                    s_ReleaseCompiled = true;
                    compiled = CompileReleaseMethods();
                    compileMs = SkiWaitProbe.Ms(t0);
                }

                long s0 = Stopwatch.GetTimestamp();
                Entity baseStation = Entity.Null;
                foreach (Entity b in m_Bases)
                    if (Live(b) && m_StationPos.ContainsKey(b))
                    {
                        baseStation = b;
                        break;
                    }
                if (baseStation != Entity.Null)
                {
                    float3 at = m_StationPos[baseStation];
                    SkiCustodyRules.ReleaseSpot spot = PickSpot(baseStation, baseStation, at, out float3 point);
                    bool laneAt = WalkLaneAt(point);
                    spotText = FormattableString.Invariant($"{spot}, lane at the pick {laneAt}");
                }
                spotMs = SkiWaitProbe.Ms(s0);

                long w0 = Stopwatch.GetTimestamp();
                citizen = em.CreateEntity(ComponentType.ReadWrite<Game.Citizens.EngagedInActivity>(), ComponentType.ReadWrite<Game.Citizens.Leisure>());
                em.SetComponentData(citizen, new Game.Citizens.Leisure { m_TargetAgent = citizen });
                scratch = em.CreateEntity(
                    ComponentType.ReadWrite<Game.Creatures.Resident>(), ComponentType.ReadWrite<Game.Objects.Relative>(),
                    ComponentType.ReadWrite<Game.Objects.Unspawned>(), ComponentType.ReadWrite<Game.Creatures.CurrentVehicle>(),
                    ComponentType.ReadWrite<Game.Creatures.RidePassengerAnimation>(), ComponentType.ReadWrite<Game.Objects.Transform>(),
                    ComponentType.ReadWrite<Game.Pathfind.PathOwner>(), ComponentType.ReadWrite<Game.Pathfind.PathElement>(),
                    ComponentType.ReadWrite<Game.Vehicles.Blocker>(), ComponentType.ReadWrite<Game.Common.Target>());
                em.SetComponentData(scratch, new Game.Creatures.Resident { m_Citizen = citizen });
                double createMs = SkiWaitProbe.Ms(w0);

                long a0 = Stopwatch.GetTimestamp();
                bool onCarrier = OnCarrier(scratch, Entity.Null);
                Rider r = Adopted(scratch, citizen, baseStation, CustodyState.SkiCarrier);
                tableMs = SkiWaitProbe.Ms(a0);

                long x0 = Stopwatch.GetTimestamp();
                Game.Objects.Transform world = em.GetComponentData<Game.Objects.Transform>(scratch);
                ReleaseWrites(em, scratch, world, citizen, endVisit: true, resetPath: true);
                writesMs = createMs + SkiWaitProbe.Ms(x0);

                a0 = Stopwatch.GetTimestamp();
                Forget(r);
                tableMs += SkiWaitProbe.Ms(a0);
                if (!onCarrier)
                    spotText += "; scratch table check off";
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! Riders [warm]: the release path pre-warm threw (custody is not affected; the first release pays its first-use cost):\n{e}");
            }
            finally
            {
                if (scratch != Entity.Null && em.Exists(scratch))
                {
                    m_Riders.Remove(scratch);
                    em.DestroyEntity(scratch);
                }
                if (citizen != Entity.Null && em.Exists(citizen))
                {
                    m_Load.Remove(citizen);
                    em.DestroyEntity(citizen);
                }
            }
            string compileText = compiled < 0 ? "done earlier this session" : FormattableString.Invariant($"{compiled} method(s) {compileMs:F2} ms");
            Mod.Log.Info(FormattableString.Invariant(
                $"Riders [warm]: release path warmed at load in {SkiWaitProbe.Ms(t0):F2} ms: compile {compileText}, spot {spotMs:F2} ms ({spotText}), ") +
                FormattableString.Invariant($"writes {writesMs:F2} ms, table {tableMs:F2} ms, at frame {m_Simulation.frameIndex}"));
        }

        /// <summary>Step 1: RuntimeMethodHandle.GetFunctionPointer on every non-generic method named in ReleaseMethods (all overloads).
        /// The count of methods handed to the runtime.</summary>
        private static int CompileReleaseMethods()
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            int n = 0;
            foreach ((Type type, string[] names) in ReleaseMethods)
            {
                var wanted = new HashSet<string>(names);
                foreach (MethodInfo m in type.GetMethods(all))
                {
                    if (!wanted.Contains(m.Name) || m.IsAbstract || m.ContainsGenericParameters)
                        continue;
                    m.MethodHandle.GetFunctionPointer();
                    n++;
                }
            }
            return n;
        }
    }
}
