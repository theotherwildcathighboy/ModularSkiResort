// SkiCarrierSystem.BootWalk: the visible boot walk on a ski carrier. Pure rules: BootWalkRules.cs; custody side:
// SkiRiderSystem.BootWalk.cs. A route is planned per (lodge, base station) around buildings (their meshes: BuildingOf) and tall node-owned towers, never over
// water or steep grade, crossing roads square or on a crosswalk. The route build runs in steps (StepRoute, at most
// BootWalkRules.RouteStepMs per simulation frame); the walk (PhaseWalk) moves the carrier upright on the terrain. A refused pair writes
// one Mod.log line per load that names its reason ("0 walks" is never silent). Main thread, except the MoveJob branch and
// RouteCandidatesJob (run on the main thread).
// Engine notes: EngineNotes/SkiCarrierSystem.BootWalk.md

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public partial class SkiCarrierSystem
    {
        private const byte PhaseWalk = 6;
        private const byte WalkToLine = (byte)BootWalkGoal.ToLine, WalkHome = (byte)BootWalkGoal.Home, WalkLunch = (byte)BootWalkGoal.Lunch;
        private const byte FlagWalkHidden = 32;   // a home walker waits hidden at the door (the job never sets or reads it)
        private const int MaxRouteBoxes = 256, MaxRouteCircles = 256, MaxRouteRoads = 512, MaxRouteCrossings = 64;

        private sealed class BootRoute
        {
            public bool Ok;
            public WalkRoute Kind;
            public float2[] Pts = new float2[6];   // a crossing adds two curb points
            public int Count;
            public float Length;
            public float2 Door, Approach;
            public uint BuiltAt;
            public int LiftsRev;
            public WalkBlock Block;     // a refused route: what its straight line crosses first
            public Entity BlockBy;      // the building or tower (Null for water, grade or no obstacle)
            public string Why;          // a refusal before the plan (no corral pose, no door)
            public int Roads, Crosswalks; // road pieces and vanilla crosswalks the plan saw (the bridge, the log)
        }

        private readonly Dictionary<(Entity Lodge, Entity Base), BootRoute> m_BootRoutes = new Dictionary<(Entity, Entity), BootRoute>();
        private readonly WalkBox[] m_RouteBoxes = new WalkBox[MaxRouteBoxes];
        private readonly WalkCircle[] m_RouteCircles = new WalkCircle[MaxRouteCircles];
        private readonly Entity[] m_RouteBoxOwners = new Entity[MaxRouteBoxes];       // the building of each box (the log, the bridge)
        private readonly Entity[] m_RouteCircleOwners = new Entity[MaxRouteCircles];
        private readonly WalkRoad[] m_RouteRoads = new WalkRoad[MaxRouteRoads];             // road pieces near the line (CollectRouteRoads)
        private readonly Entity[] m_RouteRoadOwners = new Entity[MaxRouteRoads];
        private readonly WalkCrossing[] m_RouteCrossings = new WalkCrossing[MaxRouteCrossings];
        private readonly float2[] m_RoadLine = new float2[64];
        private readonly Dictionary<(Entity Door, int Lane), uint> m_LaneStarts = new Dictionary<(Entity, int), uint>();   // last start per door and lane
        private Game.Net.SearchSystem m_NetSearch;
        private readonly Dictionary<Entity, (bool Ok, float2 Min, float2 Max, float Top)> m_MeshPlans = new Dictionary<Entity, (bool, float2, float2, float)>();
        private readonly HashSet<(Entity, Entity)> m_RouteLogged = new HashSet<(Entity, Entity)>();
        private readonly float2[] m_WalkPts = new float2[8];
        private Game.Objects.SearchSystem m_ObjectSearch;
        private WaterSystem m_Water;
        private CameraUpdateSystem m_Camera;
        private SkiRiderSystem.BootWalkStartFn m_BootStart;
        private Func<Entity, Entity, float> m_BootLength;
        private Func<Entity, Entity, float2> m_BootDoor;
        private bool m_WalkOn = true;   // dev seam (bridge op skier "walk off"): the hidden walk only
        private uint m_WalkStartFrame;
        private int m_WalkStartsThisFrame;
        private int m_WalkStarted, m_WalkHome, m_WalkLunch, m_WalkCap, m_WalkPassCap, m_WalkFar, m_WalkNoRoute, m_WalkLate, m_WalkLine, m_WalkReleased, m_WalkHomeDone,
            m_WalkAdopted, m_WalkRoutes, m_WalkRoutesBlocked, m_WalkDetours, m_WalkCrossings, m_WalkStaggered, m_WalkGearDropped, m_WalkGearGiven;
        private double m_WalkRouteMs;
        private uint m_RouteBuildFrame;   // the route build budget's frame and its builds (BootWalkRules.RouteBuildsPerFrame)
        private int m_RouteBuildsThisFrame, m_WalkRoutesDeferred;
        // the build under way (one at a time: the obstacle arrays are its scratch) and the frame's route time (BootWalkRules.RouteStepMs)
        private enum RouteStage : byte { None = 0, Collect = 1, Roads = 2, Plan = 3 }
        private RouteStage m_PendingStage;
        private (Entity Lodge, Entity Base) m_PendingKey;
        private readonly BootRoute m_PendingRoute = new BootRoute();
        private readonly LegMemo m_RouteMemo = new LegMemo();
        private int m_PendingBoxes, m_PendingCircles, m_PendingRoads, m_PendingCrossings, m_PendingRev, m_PendingSteps;
        private uint m_PendingFrom;
        private double m_RouteFrameMs;
        // the last measured cost of each stage's unit (Stopwatch ticks): a later unit of a step starts only when it fits (UnitFits)
        private long m_CollectTicks, m_RoadsTicks, m_PlanSetupTicks;
        private int m_WalkRouteSteps, m_WalkRouteStepsMax;
        private long m_WalkRouteLegs, m_WalkRouteLegHits;
        private ComponentLookup<Deleted> m_RouteDeleted;
        private ComponentLookup<Temp> m_RouteTemp;
        private ComponentLookup<PrefabRef> m_RoutePrefab;
        private ComponentLookup<Game.Buildings.Building> m_RouteBuilding;
        private ComponentLookup<Game.Buildings.Extension> m_RouteExtension;
        private ComponentLookup<Owner> m_RouteOwner;
        private ComponentLookup<Game.Net.Node> m_RouteNode;
        private ComponentLookup<ObjectGeometryData> m_RouteGeometry;
        private ComponentLookup<Transform> m_RouteTransform;
        private EntityStorageInfoLookup m_RouteStorage;
        private bool m_RouteLookups;

        /// <summary>The hooks for the rider system (OnGameLoadingComplete: armed; null when skiers are off for the load).</summary>
        private void ArmBootWalk(bool armed)
        {
            m_BootStart = m_BootStart ?? StartBootWalk;
            m_BootLength = m_BootLength ?? BootRouteLength;
            m_BootDoor = m_BootDoor ?? BootDoorOf;
            m_Riders.BootDoor = armed ? m_BootDoor : null;
            m_Riders.BootWalkStart = armed ? m_BootStart : null;
            m_Riders.BootRouteLength = armed ? m_BootLength : null;
        }

        private void ForgetBootWalk()
        {
            m_BootRoutes.Clear();
            m_MeshPlans.Clear();
            m_RouteLogged.Clear();
            m_LaneStarts.Clear();
            m_WalkOn = true;
            m_WalkStartFrame = 0;
            m_WalkStartsThisFrame = 0;
            m_WalkStarted = m_WalkHome = m_WalkLunch = m_WalkCap = m_WalkPassCap = m_WalkFar = m_WalkNoRoute = m_WalkLate = m_WalkLine = m_WalkReleased = m_WalkHomeDone = 0;
            m_WalkCrossings = m_WalkStaggered = m_WalkGearDropped = m_WalkGearGiven = 0;
            m_WalkAdopted = m_WalkRoutes = m_WalkRoutesBlocked = m_WalkDetours = 0;
            m_WalkRouteMs = 0;
            m_RouteBuildFrame = 0;
            m_RouteBuildsThisFrame = m_WalkRoutesDeferred = 0;
            m_PendingStage = RouteStage.None;
            m_PendingKey = default;
            m_RouteMemo.Clear();
            m_RouteFrameMs = 0.0;
            m_WalkRouteSteps = m_WalkRouteStepsMax = 0;
            m_WalkRouteLegs = m_WalkRouteLegHits = 0;
        }

        // ================================================================ the route

        /// <summary>The rider system's hook: the planned walk (m) from the lodge door to the corral point and on to the line's tail as it stands now;
        /// -1 with no route.</summary>
        private float BootRouteLength(Entity lodge, Entity baseStation)
        {
            try
            {
                if (!m_Armed || m_Disabled || !m_WalkOn)
                    return -1f;
                BootRoute r = RouteOf(lodge, baseStation);
                if (r == null || !r.Ok || !m_Riders.CorralOf(baseStation, out Transform corral, out float sideM))
                    return -1f;
                return r.Length + math.distance(r.Approach, TailPoint(baseStation, corral, sideM));
            }
            catch (Exception e)
            {
                m_WalkOn = false;   // the hidden walk for the rest of the load; skiers go on
                Mod.Log.Error($"Skiers [walk]: route EXCEPTION — boot walks off until the next load (the hidden walk runs):\n{e}");
                return -1f;
            }
        }

        /// <summary>The rider system's hook: the lodge's door toward this base station's line (the point the boot walk comes out of); NaN
        /// without one. No route is built for it.</summary>
        private float2 BootDoorOf(Entity lodge, Entity baseStation)
        {
            if (!m_Armed || m_Disabled || !Live(lodge) || !Live(baseStation))
                return new float2(float.NaN);
            return DoorOf(lodge, baseStation, out float2 door, out _, out _) ? door : new float2(float.NaN);
        }

        /// <summary>The kept route of the pair, built when missing, stale or of an older lift list. at most
        /// BootWalkRules.RouteBuildsPerFrame builds per simulation frame (BootWalkRules.AskRoute); past it a stale route of the same lift
        /// list is used once more and a missing one is null this frame (the caller's hidden walk). <paramref name="force"/>: the load's
        /// walker adoption builds regardless. a build runs in steps of at most BootWalkRules.RouteStepMs of route work per frame
        /// (StepRoute; the rest of it in later frames, also from OnUpdate's AdvanceRoute). Until it ends the ask is answered as one past
        /// the budget (the stale route of the same lift list, else null), and one build is under way at a time (one scratch).</summary>
        private BootRoute RouteOf(Entity lodge, Entity baseStation, bool force = false)
        {
            if (!Live(lodge) || !Live(baseStation))
                return null;
            uint now = m_Simulation.frameIndex;
            int rev = m_Riders.LiftsRevision;
            var key = (lodge, baseStation);
            bool kept = m_BootRoutes.TryGetValue(key, out BootRoute r);
            RollRouteFrame(now);
            if (m_PendingStage != RouteStage.None && m_PendingKey == key)
            {
                if (StepRoute(force))   // this pair's build is under way: its next step
                    return m_BootRoutes.TryGetValue(key, out r) ? r : null;
                return RouteWhileBuilding(kept, r, rev);
            }
            if (force && m_PendingStage != RouteStage.None)
                StepRoute(true);   // the load's walker adoption: another pair's build ends first (one scratch)
            int built = m_PendingStage != RouteStage.None ? BootWalkRules.RouteBuildsPerFrame : m_RouteBuildsThisFrame;
            switch (BootWalkRules.AskRoute(kept, kept && r.LiftsRev == rev, kept && unchecked(now - r.BuiltAt) < BootWalkRules.RouteKeepFrames,
                                           built, force))
            {
                case BootWalkRules.RouteAsk.Fresh:
                    return r;
                case BootWalkRules.RouteAsk.Stale:
                    SkiWaitProbe.RoutesDeferred++;
                    m_WalkRoutesDeferred++;
                    return r;
                case BootWalkRules.RouteAsk.Later:
                    SkiWaitProbe.RoutesDeferred++;
                    m_WalkRoutesDeferred++;
                    return null;
            }
            m_RouteBuildsThisFrame++;
            BeginRoute(key, rev, now);
            if (StepRoute(force))
                return m_BootRoutes.TryGetValue(key, out r) ? r : null;
            return RouteWhileBuilding(kept, r, rev);
        }

        /// <summary>The answer while the pair's build is under way: the kept route of the same lift list (Stale), else none
        /// (Later).</summary>
        private BootRoute RouteWhileBuilding(bool kept, BootRoute r, int rev)
        {
            SkiWaitProbe.RoutesDeferred++;
            m_WalkRoutesDeferred++;
            return kept && r.LiftsRev == rev ? r : null;
        }

        /// <summary>The per-frame route budget's frame.</summary>
        private void RollRouteFrame(uint now)
        {
            if (now == m_RouteBuildFrame)
                return;
            m_RouteBuildFrame = now;
            m_RouteBuildsThisFrame = 0;
            m_RouteFrameMs = 0.0;
        }

        /// <summary>OnUpdate's share: a build under way takes its next step when the frame's route budget has room. Never throws (a failure
        /// turns the boot walks off for the load, as BootRouteLength does).</summary>
        private void AdvanceRoute()
        {
            if (m_PendingStage == RouteStage.None)
                return;
            try
            {
                if (!m_WalkOn)
                {
                    m_PendingStage = RouteStage.None;
                    return;
                }
                RollRouteFrame(m_Simulation.frameIndex);
                StepRoute(false);
            }
            catch (Exception e)
            {
                m_PendingStage = RouteStage.None;
                m_WalkOn = false;
                Mod.Log.Error($"Skiers [walk]: route EXCEPTION — boot walks off until the next load (the hidden walk runs):\n{e}");
            }
        }

        private void BeginRoute((Entity Lodge, Entity Base) key, int rev, uint now)
        {
            m_PendingKey = key;
            m_PendingStage = RouteStage.Collect;
            m_PendingRev = rev;
            m_PendingFrom = now;
            m_PendingSteps = 0;
            m_RouteMemo.Clear();
        }

        /// <summary>One step of the build under way, within what is left of the frame's BootWalkRules.RouteStepMs (<paramref name="all"/>:
        /// to its end, the load's walker adoption). Stages: Collect (the door, the corral point, the obstacles: BeginBuild and
        /// CollectRouteObstacles), Roads (CollectRouteRoads), Plan (PlanStep: the planner with the build's LegMemo; a plan that ran out of
        /// the step's time is thrown away and planned again in the next step with every leg verdict kept: BootWalkRules.LegMemo). A step
        /// always does one unit of work. a later unit starts only when its last measured cost still fits before the step's end
        /// (BootWalkRules.UnitFits), and a leg only when the build's longest leg still fits (LegMemo). True when the build ended
        /// (FinishRoute put the route in m_BootRoutes); false while under way, when the frame's budget is spent, or when the lodge or the
        /// base is gone (the build is dropped).</summary>
        private bool StepRoute(bool all)
        {
            if (m_PendingStage == RouteStage.None)
                return false;
            (Entity lodge, Entity baseStation) = m_PendingKey;
            if (!Live(lodge) || !Live(baseStation))
            {
                m_PendingStage = RouteStage.None;
                return false;
            }
            if (!all && m_RouteFrameMs >= BootWalkRules.RouteStepMs)
                return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long end = all ? 0L : t0 + (long)((BootWalkRules.RouteStepMs - m_RouteFrameMs) * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            // only the frame's first unit runs whatever it costs (the build moves on); a later one only when it fits
            if (!all && m_RouteFrameMs > 0.0 && !BootWalkRules.UnitFits(t0, StageTicks(), end))
                return false;
            m_PendingSteps++;
            m_WalkRouteSteps++;
            SkiWaitProbe.RouteSteps++;
            bool done = false;
            try
            {
                for (;;)
                {
                    long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (m_PendingStage == RouteStage.Collect)
                    {
                        if (!BeginBuild(m_PendingRoute, lodge, baseStation))
                        {
                            done = true;   // refused before the plan (no corral, no door): r.Why names it
                            SkiWaitProbe.RouteCollectMs += SkiFrameCost.Ms(s0);
                            break;
                        }
                        CollectRouteObstacles(m_PendingRoute.Door, m_PendingRoute.Approach, out m_PendingBoxes, out m_PendingCircles);
                        m_PendingStage = RouteStage.Roads;
                        SkiWaitProbe.RouteCollectMs += SkiFrameCost.Ms(s0);
                        m_CollectTicks = System.Diagnostics.Stopwatch.GetTimestamp() - s0;
                    }
                    else if (m_PendingStage == RouteStage.Roads)
                    {
                        CollectRouteRoads(m_PendingRoute.Door, m_PendingRoute.Approach, out m_PendingRoads, out m_PendingCrossings);
                        m_PendingRoute.Roads = m_PendingRoads;
                        m_PendingRoute.Crosswalks = m_PendingCrossings;
                        m_PendingStage = RouteStage.Plan;
                        SkiWaitProbe.RouteCollectMs += SkiFrameCost.Ms(s0);
                        m_RoadsTicks = System.Diagnostics.Stopwatch.GetTimestamp() - s0;
                    }
                    else
                    {
                        done = PlanStep(m_PendingRoute, end);
                        SkiWaitProbe.RoutePlanMs += SkiFrameCost.Ms(s0);
                        break;
                    }
                    // the next unit only when its last measured cost still fits (StageTicks)
                    if (!all && !BootWalkRules.UnitFits(System.Diagnostics.Stopwatch.GetTimestamp(), StageTicks(), end))
                        break;
                }
            }
            finally
            {
                double ms = SkiFrameCost.Ms(t0);
                m_RouteFrameMs += ms;
                m_WalkRouteMs += ms;
                SkiWaitProbe.RouteMs += ms;
            }
            if (done)
                FinishRoute();
            return done;
        }

        /// <summary>The last measured cost of the pending stage's next unit (Stopwatch ticks): the obstacles, the roads, or a plan step
        /// (its setup with the water wait, the replay over the kept verdicts to its first new leg, and the build's longest leg).</summary>
        private long StageTicks() =>
            m_PendingStage == RouteStage.Roads ? m_RoadsTicks :
            m_PendingStage == RouteStage.Plan ? m_PlanSetupTicks + m_RouteMemo.ReplayTicks + m_RouteMemo.LongestLegTicks : m_CollectTicks;

        /// <summary>The build ended: its route goes into the pair's kept route (copied: a stale route served meanwhile stays whole until
        /// now), with the lift list and the frame of the build's start; the counters and the refusal line as before.</summary>
        private void FinishRoute()
        {
            (Entity lodge, Entity baseStation) key = m_PendingKey;
            m_PendingStage = RouteStage.None;
            if (!m_BootRoutes.TryGetValue(key, out BootRoute r))
            {
                r = new BootRoute();
                m_BootRoutes[key] = r;
            }
            CopyRoute(m_PendingRoute, r);
            r.BuiltAt = m_PendingFrom;
            r.LiftsRev = m_PendingRev;
            SkiWaitProbe.Routes++;
            m_WalkRoutes++;
            s_Warm.Note("boot walk route build");
            m_WalkRouteStepsMax = math.max(m_WalkRouteStepsMax, m_PendingSteps);
            m_WalkRouteLegs += m_RouteMemo.Computed;
            m_WalkRouteLegHits += m_RouteMemo.Hits;
            if (!r.Ok)
            {
                m_WalkRoutesBlocked++;
                if (m_RouteLogged.Add(key))
                    LogRefusedRoute(r, key.lodge, key.baseStation);
            }
            else if (r.Kind == WalkRoute.Detour)
                m_WalkDetours++;
            else if (r.Kind == WalkRoute.Crossing)
                m_WalkCrossings++;
        }

        private static void CopyRoute(BootRoute from, BootRoute to)
        {
            to.Ok = from.Ok;
            to.Kind = from.Kind;
            Array.Copy(from.Pts, to.Pts, from.Pts.Length);
            to.Count = from.Count;
            to.Length = from.Length;
            to.Door = from.Door;
            to.Approach = from.Approach;
            to.Block = from.Block;
            to.BlockBy = from.BlockBy;
            to.Why = from.Why;
            to.Roads = from.Roads;
            to.Crosswalks = from.Crosswalks;
        }

        /// <summary>Log discipline: a refused lodge / base pair names its reason once per load, so "0 walks" is never silent.</summary>
        private void LogRefusedRoute(BootRoute r, Entity lodge, Entity baseStation)
        {
            string what;
            if (r.Why != null)
                what = r.Why;
            else if (r.Kind == WalkRoute.TooLong)
                what = FormattableString.Invariant($"the straight line is {math.distance(r.Door, r.Approach):F1} m (more than {BootWalkRules.MaxVisibleWalkM:F0} m)");
            else
            {
                float straight = math.distance(r.Door, r.Approach);
                string by = r.Block == WalkBlock.Building ? $"building {SkiLog.Ent(r.BlockBy)} ({NameOf(r.BlockBy)})"
                    : r.Block == WalkBlock.Tower ? $"tower {SkiLog.Ent(r.BlockBy)} ({NameOf(r.BlockBy)})"
                    : r.Block == WalkBlock.Water ? "water"
                    : r.Block == WalkBlock.Grade ? FormattableString.Invariant($"a grade over {BootWalkRules.MaxGrade:F1}")
                    : r.Block == WalkBlock.Road ? $"road {SkiLog.Ent(r.BlockBy)} ({NameOf(r.BlockBy)}) not square (no crossing within the cap)"
                    : "nothing (unexpected)";
                what = FormattableString.Invariant(
                    $"the straight line ({straight:F1} m, door {r.Door.x:F1}, {r.Door.y:F1} -> corral point {r.Approach.x:F1}, {r.Approach.y:F1}) crosses {by}; ") +
                    FormattableString.Invariant($"no detour within {BootWalkRules.DetourCapM(straight):F1} m and {BootWalkRules.SharpTurnDeg:F0} deg turns") +
                    $" ({r.Roads} road piece(s), {r.Crosswalks} crosswalk(s) near the line)";
            }
            Mod.Log.Info($"Skiers [walk]: no boot walk from lodge {SkiLog.Ent(lodge)} ({NameOf(lodge)}) to base {SkiLog.Ent(baseStation)} ({NameOf(baseStation)}): " +
                         $"{r.Kind}, {what}. Its riders walk hidden both ways on this pair (morning, lunch and home); once per load.");
        }

        private string NameOf(Entity e)
        {
            EntityManager em = EntityManager;
            if (e == Entity.Null || !em.Exists(e) || !em.HasComponent<PrefabRef>(e))
                return "?";
            return m_Prefabs.GetPrefabName(em.GetComponentData<PrefabRef>(e).m_Prefab) ?? "?";
        }

        /// <summary>The build's head: the route reset, the corral point and the lodge door. False when the build ends here (r.Why names
        /// it).</summary>
        private bool BeginBuild(BootRoute r, Entity lodge, Entity baseStation)
        {
            r.Ok = false;
            r.Count = 0;
            r.Length = 0f;
            r.Kind = WalkRoute.NoDoor;
            r.Block = WalkBlock.None;
            r.BlockBy = Entity.Null;
            r.Why = null;
            r.Roads = r.Crosswalks = 0;
            if (!DoorOf(lodge, baseStation, out float2 door, out float2 approach, out r.Why))
                return false;
            r.Door = door;
            r.Approach = approach;
            return true;
        }

        /// <summary>The lodge's door toward the base station's corral, and the corral point the route ends at. False with the reason in
        /// <paramref name="why"/>.</summary>
        private bool DoorOf(Entity lodge, Entity baseStation, out float2 door, out float2 approach, out string why)
        {
            door = approach = default;
            why = null;
            if (!m_Riders.CorralOf(baseStation, out Transform corral, out float sideM))
            {
                why = "the base station has no corral pose";
                return false;
            }
            if (!BuildingOf(lodge, out WalkBox lodgeBox))   // the door on the building, not on its lot's edge
            {
                why = "the lodge has no footprint";
                return false;
            }
            float2 fwd = math.forward(corral.m_Rotation).xz;
            approach = BootWalkRules.CorralToWorld(corral.m_Position.xz, fwd, BootWalkRules.ApproachLocal(sideM));
            // The corral point stands outside the station's lot (the corral itself may lie inside it: the last leg is exempt)
            if (FootprintOf(baseStation, out WalkBox station))
            {
                WalkBox grown = station.Grown(BootWalkRules.ObstacleMarginM);
                float2 back = -math.normalizesafe(fwd, new float2(0f, 1f));
                for (int k = 0; k < 20 && BootWalkRules.InBox(approach, grown); k++)
                    approach += back * 2f;
            }
            door = BootWalkRules.DoorPoint(lodgeBox, approach);
            if (math.any(math.isnan(door)))
            {
                why = FormattableString.Invariant($"the corral point ({approach.x:F1}, {approach.y:F1}) lies inside the lodge");
                return false;
            }
            return true;
        }

        /// <summary>The build's plan: the planner over the collected obstacles and roads with the build's LegMemo, every leg test stopping
        /// at <paramref name="end"/> (Stopwatch ticks; 0: no limit). False when the step ran out (the next step plans again with the kept
        /// verdicts); true with r.Kind, r.Ok and, for a refusal, its reason.</summary>
        private bool PlanStep(BootRoute r, long end)
        {
            float2 door = r.Door, approach = r.Approach;
            int nBoxes = m_PendingBoxes, nCircles = m_PendingCircles, nRoads = m_PendingRoads, nCrossings = m_PendingCrossings;
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TerrainHeightData heights = m_Terrain.GetHeightData();
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle wdeps);
            wdeps.Complete();
            SkiWaitProbe.RouteWaitMs += SkiFrameCost.Ms(w0);
            bool haveWater = water.depths.IsCreated;
            WalkBlock LegTerrain(float2 a, float2 b)
            {
                int n = BootWalkRules.SampleCount(a, b);
                float prevH = 0f;
                float step = math.distance(a, b) / (n - 1);
                for (int i = 0; i < n; i++)
                {
                    float2 p = math.lerp(a, b, i / (float)(n - 1));
                    float3 w = new float3(p.x, 0f, p.y);
                    if (haveWater && WaterUtils.SampleDepth(ref water, w) > BootWalkRules.WetDepthM)
                        return WalkBlock.Water;
                    if (heights.isCreated)
                    {
                        float h = TerrainUtils.SampleHeight(ref heights, w);
                        if (i > 0 && BootWalkRules.Grade(prevH, h, step) > BootWalkRules.MaxGrade)
                            return WalkBlock.Grade;
                        prevH = h;
                    }
                }
                return WalkBlock.None;
            }
            Func<float2, float2, bool> blocked = (a, b) => LegTerrain(a, b) != WalkBlock.None;
            m_PlanSetupTicks = System.Diagnostics.Stopwatch.GetTimestamp() - w0;   // the water wait and the setup, before the first leg
            m_RouteMemo.BeginStep(-1, end);
            WalkRoute kind = BootWalkRules.PlanRoute(door, approach, m_RouteBoxes, nBoxes, m_RouteCircles, nCircles, m_RouteRoads, nRoads, m_RouteCrossings,
                nCrossings, blocked, r.Pts, out int count, out float length, m_RouteMemo);
            if (m_RouteMemo.OutOfBudget)
                return false;   // this step's plan is not a plan; the next step replays the kept verdicts and goes on
            r.Kind = kind;
            r.Count = count;
            r.Length = length;
            r.Ok = r.Kind == WalkRoute.Straight || r.Kind == WalkRoute.Detour || r.Kind == WalkRoute.Crossing;
            if (r.Kind == WalkRoute.Blocked)
            {
                // the reason for the log line (once per refused pair and load, so the extra leg test costs nothing)
                r.Block = BootWalkRules.FirstBlock(door, approach, m_RouteBoxes, nBoxes, m_RouteCircles, nCircles, out int at);
                if (r.Block == WalkBlock.Building)
                    r.BlockBy = m_RouteBoxOwners[at];
                else if (r.Block == WalkBlock.Tower)
                    r.BlockBy = m_RouteCircleOwners[at];
                else
                {
                    r.Block = LegTerrain(door, approach);
                    if (r.Block == WalkBlock.None && !BootWalkRules.LegRoadsOk(door, approach, m_RouteRoads, nRoads, out int road))
                    {
                        r.Block = WalkBlock.Road;   // along a road (or past a highway) with no square crossing within the cap
                        r.BlockBy = m_RouteRoadOwners[road];
                    }
                }
            }
            return true;
        }

        /// <summary>A building in plan as its meshes stand (BootWalkRules.FootprintFromBounds over the prefab's SubMesh bounds, decals left
        /// out: vanilla's ObjectGeometryData of a building is its lot, BuildingInitializeSystem.InitializeLotSize), else its lot
        /// (FootprintOf). Kept per prefab for the load. False with neither.</summary>
        private bool BuildingOf(Entity e, out WalkBox box) => BuildingOf(e, out box, out _, out _);

        /// <summary>BuildingOf, with the meshes' top above the building's origin (m; <paramref name="meshKnown"/> false: the lot was
        /// used, top unknown).</summary>
        private bool BuildingOf(Entity e, out WalkBox box, out bool meshKnown, out float top)
        {
            box = default;
            meshKnown = false;
            top = 0f;
            EntityManager em = EntityManager;
            if (!Live(e) || !em.HasComponent<Transform>(e) || !em.HasComponent<PrefabRef>(e))
                return false;
            Entity prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
            if (!m_MeshPlans.TryGetValue(prefab, out (bool Ok, float2 Min, float2 Max, float Top) plan))
            {
                plan = (false, new float2(float.MaxValue), new float2(float.MinValue), float.MinValue);
                if (em.TryGetBuffer(prefab, true, out DynamicBuffer<SubMesh> meshes))
                    for (int i = 0; i < meshes.Length; i++)
                    {
                        SubMesh sm = meshes[i];
                        if (sm.m_SubMesh == Entity.Null || !em.TryGetComponent(sm.m_SubMesh, out MeshData md) || (md.m_State & MeshFlags.Decal) != 0)
                            continue;
                        Bounds3 b = md.m_Bounds;
                        if (b.min.x > b.max.x || b.min.z > b.max.z)
                            continue;
                        for (int k = 0; k < 8; k++)
                        {
                            float3 corner = new float3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z);
                            float2 p = (sm.m_Position + math.mul(sm.m_Rotation, corner)).xz;
                            plan.Min = math.min(plan.Min, p);
                            plan.Max = math.max(plan.Max, p);
                            plan.Top = math.max(plan.Top, sm.m_Position.y + math.mul(sm.m_Rotation, corner).y);
                        }
                        plan.Ok = true;
                    }
                m_MeshPlans[prefab] = plan;
            }
            if (!plan.Ok)
                return FootprintOf(e, out box);
            meshKnown = true;
            top = plan.Top;
            Transform t = em.GetComponentData<Transform>(e);
            float2 right = math.normalizesafe(math.mul(t.m_Rotation, new float3(1f, 0f, 0f)).xz, new float2(1f, 0f));
            float2 fwd = math.normalizesafe(math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz, new float2(0f, 1f));
            box = BootWalkRules.FootprintFromBounds(t.m_Position.xz, right, fwd, plan.Min, plan.Max);
            return true;
        }

        /// <summary>A building's lot in plan (Building or Extension with BuildingData: m_LotSize x 4 half extents, the repo's lot idiom),
        /// else its object geometry's plan bounds. False with neither. the base station's lot keeps the corral point out; obstacles and the
        /// lodge door use BuildingOf.</summary>
        private bool FootprintOf(Entity e, out WalkBox box)
        {
            box = default;
            EntityManager em = EntityManager;
            if (!Live(e) || !em.HasComponent<Transform>(e) || !em.HasComponent<PrefabRef>(e))
                return false;
            Transform t = em.GetComponentData<Transform>(e);
            Entity prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
            float2 right = math.normalizesafe(math.mul(t.m_Rotation, new float3(1f, 0f, 0f)).xz, new float2(1f, 0f));
            float2 fwd = math.normalizesafe(math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz, new float2(0f, 1f));
            if (em.HasComponent<BuildingData>(prefab))
            {
                box = new WalkBox(t.m_Position.xz, right, fwd, (float2)em.GetComponentData<BuildingData>(prefab).m_LotSize * 4f);
                return true;
            }
            if (em.HasComponent<ObjectGeometryData>(prefab))
            {
                Bounds3 b = em.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
                float2 c = (b.min.xz + b.max.xz) * 0.5f;
                box = new WalkBox(t.m_Position.xz + right * c.x + fwd * c.y, right, fwd, math.max(new float2(0.5f), (b.max.xz - b.min.xz) * 0.5f));
                return true;
            }
            return false;
        }

        /// <summary>The obstacles around the straight line door -> corral point (its box grown by the largest detour): buildings (Building,
        /// Extension; their meshes, BuildingOf, not their lots; a surface parking lot is walked across, BootWalkRules.WalkableBuilding) and node-owned objects of TowerMinHeightM or taller (lift towers, poles),
        /// each grown by ObstacleMarginM. One that holds the door or the corral point is left out (never avoidable; the station's lot is
        /// handled by the corral point). m_RouteBoxOwners / m_RouteCircleOwners get the entity of each.</summary>
        private void CollectRouteObstacles(float2 door, float2 approach, out int nBoxes, out int nCircles)
        {
            nBoxes = nCircles = 0;
            EntityManager em = EntityManager;
            float pad = BootWalkRules.MaxAsideM + 10f;   // every waypoint lies within MaxAsideM of the line (BootWalkRules.PlanRoute)
            var area = new Bounds2(math.min(door, approach) - pad, math.max(door, approach) + pad);
            var found = new NativeList<Entity>(128, Allocator.TempJob);
            var kinds = new NativeList<byte>(128, Allocator.TempJob);
            try
            {
                long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
                deps.Complete();
                // the job reads these on the main thread; vanilla jobs that write them finish first (LeisurePointsContext's idiom)
                em.CompleteDependencyBeforeRO<PrefabRef>();
                em.CompleteDependencyBeforeRO<Owner>();
                em.CompleteDependencyBeforeRO<ObjectGeometryData>();
                SkiWaitProbe.RouteWaitMs += SkiFrameCost.Ms(w0);
                RouteLookups();
                // the filter in Burst; the same tests, the same tree order, then the boxes and circles below
                new RouteCandidatesJob
                {
                    Tree = tree, Area = area, TowerMinHeight = BootWalkRules.TowerMinHeightM, Found = found, Kinds = kinds,
                    Deleteds = m_RouteDeleted, Temps = m_RouteTemp, Prefabs = m_RoutePrefab, Buildings = m_RouteBuilding,
                    Extensions = m_RouteExtension, Owners = m_RouteOwner, Nodes = m_RouteNode, Geometry = m_RouteGeometry,
                    Transforms = m_RouteTransform, Storage = m_RouteStorage,
                }.Run();
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (kinds[k] == RouteCandidateBuilding)
                    {
                        if (nBoxes >= MaxRouteBoxes || !BuildingOf(e, out WalkBox b, out bool meshKnown, out float top))
                            continue;
                        if (BootWalkRules.WalkableBuilding(em.HasComponent<Game.Buildings.CarParkingFacility>(e), meshKnown, top))
                            continue;   // a surface parking lot: walked across
                        b = b.Grown(BootWalkRules.ObstacleMarginM);
                        if (BootWalkRules.InBox(door, b) || BootWalkRules.InBox(approach, b))
                            continue;
                        m_RouteBoxOwners[nBoxes] = e;
                        m_RouteBoxes[nBoxes++] = b;
                        continue;
                    }
                    if (nCircles >= MaxRouteCircles)
                        continue;
                    // RouteCandidateTower: node-owned, a Transform, ObjectGeometryData of TowerMinHeightM or taller (the job's test)
                    ObjectGeometryData g = em.GetComponentData<ObjectGeometryData>(em.GetComponentData<PrefabRef>(e).m_Prefab);
                    var c = new WalkCircle(em.GetComponentData<Transform>(e).m_Position.xz,
                                           math.max(g.m_Size.x, g.m_Size.z) * 0.5f + BootWalkRules.ObstacleMarginM);
                    if (BootWalkRules.InCircle(door, c) || BootWalkRules.InCircle(approach, c))
                        continue;
                    m_RouteCircleOwners[nCircles] = e;
                    m_RouteCircles[nCircles++] = c;
                }
            }
            finally
            {
                found.Dispose();
                kinds.Dispose();
            }
        }

        /// <summary>The buildings in an area, as boxes in plan, for the driving snowcats (SkiGroomerSystem.Things.cs reads the rest), by the
        /// rules of the boot walk. <paramref name="seen"/> holds what is known already (an object on the edge of
        /// two areas is found twice) and what to leave out.</summary>
        internal void StandingBoxes(Bounds2 area, HashSet<Entity> seen, List<SnowcatBox> into)
        {
            EntityManager em = EntityManager;
            var found = new NativeList<Entity>(128, Allocator.TempJob);
            var kinds = new NativeList<byte>(128, Allocator.TempJob);
            try
            {
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
                deps.Complete();
                em.CompleteDependencyBeforeRO<PrefabRef>();
                em.CompleteDependencyBeforeRO<Owner>();
                em.CompleteDependencyBeforeRO<ObjectGeometryData>();
                RouteLookups();
                new RouteCandidatesJob
                {
                    Tree = tree, Area = area, TowerMinHeight = float.MaxValue, Found = found, Kinds = kinds,
                    Deleteds = m_RouteDeleted, Temps = m_RouteTemp, Prefabs = m_RoutePrefab, Buildings = m_RouteBuilding,
                    Extensions = m_RouteExtension, Owners = m_RouteOwner, Nodes = m_RouteNode, Geometry = m_RouteGeometry,
                    Transforms = m_RouteTransform, Storage = m_RouteStorage,
                }.Run();
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (!seen.Add(e))
                        continue;
                    if (kinds[k] != RouteCandidateBuilding || !BuildingOf(e, out WalkBox b, out bool meshKnown, out float top) ||
                        BootWalkRules.WalkableBuilding(em.HasComponent<Game.Buildings.CarParkingFacility>(e), meshKnown, top))
                        continue;
                    into.Add(new SnowcatBox { Center = b.Center, Axis = b.Right, Half = b.Half });
                }
            }
            finally
            {
                found.Dispose();
                kinds.Dispose();
            }
        }

        private const byte RouteCandidateBuilding = 1, RouteCandidateTower = 2;

        /// <summary>The route's lookups, made once and brought up to date before each job.</summary>
        private void RouteLookups()
        {
            if (!m_RouteLookups)
            {
                m_RouteLookups = true;
                m_RouteDeleted = GetComponentLookup<Deleted>(true);
                m_RouteTemp = GetComponentLookup<Temp>(true);
                m_RoutePrefab = GetComponentLookup<PrefabRef>(true);
                m_RouteBuilding = GetComponentLookup<Game.Buildings.Building>(true);
                m_RouteExtension = GetComponentLookup<Game.Buildings.Extension>(true);
                m_RouteOwner = GetComponentLookup<Owner>(true);
                m_RouteNode = GetComponentLookup<Game.Net.Node>(true);
                m_RouteGeometry = GetComponentLookup<ObjectGeometryData>(true);
                m_RouteTransform = GetComponentLookup<Transform>(true);
                m_RouteStorage = GetEntityStorageInfoLookup();
            }
            m_RouteDeleted.Update(this);
            m_RouteTemp.Update(this);
            m_RoutePrefab.Update(this);
            m_RouteBuilding.Update(this);
            m_RouteExtension.Update(this);
            m_RouteOwner.Update(this);
            m_RouteNode.Update(this);
            m_RouteGeometry.Update(this);
            m_RouteTransform.Update(this);
            m_RouteStorage.Update(this);
        }

        /// <summary>The obstacle candidates of a route in the static search tree's order: a building (Building or Extension) or a
        /// node-owned object with a Transform whose prefab's ObjectGeometryData is TowerMinHeight or taller; never Deleted, Temp or without
        /// a PrefabRef. Run on the main thread (Run), read only.</summary>
        [BurstCompile]
        private struct RouteCandidatesJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Tree;
            public Bounds2 Area;
            public float TowerMinHeight;
            public NativeList<Entity> Found;
            public NativeList<byte> Kinds;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<Temp> Temps;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Buildings.Extension> Extensions;
            [ReadOnly] public ComponentLookup<Owner> Owners;
            [ReadOnly] public ComponentLookup<Game.Net.Node> Nodes;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public EntityStorageInfoLookup Storage;

            public void Execute()
            {
                var it = new CandidateIterator { Job = this };
                Tree.Iterate(ref it);
                Found = it.Job.Found;
                Kinds = it.Job.Kinds;
            }

            public void Test(Entity e)
            {
                if (Deleteds.HasComponent(e) || Temps.HasComponent(e) || !Prefabs.HasComponent(e))
                    return;
                if (Buildings.HasComponent(e) || Extensions.HasComponent(e))
                {
                    Found.Add(e);
                    Kinds.Add(RouteCandidateBuilding);
                    return;
                }
                if (!Owners.HasComponent(e) || !Transforms.HasComponent(e))
                    return;
                Entity owner = Owners[e].m_Owner;
                if (owner == Entity.Null || !Storage.Exists(owner) || !Nodes.HasComponent(owner))
                    return;
                Entity prefab = Prefabs[e].m_Prefab;
                if (!Geometry.HasComponent(prefab) || Geometry[prefab].m_Size.y < TowerMinHeight)
                    return;
                Found.Add(e);
                Kinds.Add(RouteCandidateTower);
            }
        }

        private struct CandidateIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public RouteCandidatesJob Job;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Job.Area);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    Job.Test(entity);
            }
        }

        private readonly HashSet<Entity> m_RoadNodes = new HashSet<Entity>();

        /// <summary>The roads around the straight line door -> corral point (the obstacle search's area). Every road edge (Game.Net.Road on
        /// an Edge, not Deleted or Temp, not a tunnel or elevated composition) becomes WalkRoad pieces of its centerline (Curve). Its
        /// roadway comes from its own sidewalks (the innermost pedestrian sub-lane's offset), else the composition width
        /// (BootWalkRules.RoadWidths). At a junction of 3+ edges it is trimmed by the widest other edge's half width (the crosswalks stand
        /// there). A highway (RoadData UseHighwayRules) gets no crossing (Curb 0). A piece whose roadway holds the door or the corral point
        /// is left out (never avoidable). The marked vanilla crosswalks of those edges' nodes (node sub-lanes with
        /// PedestrianLaneFlags.Crosswalk, not Unsafe) go to m_RouteCrossings. m_RouteRoadOwners gets each piece's edge.</summary>
        private void CollectRouteRoads(float2 door, float2 approach, out int nRoads, out int nCrossings)
        {
            nRoads = nCrossings = 0;
            EntityManager em = EntityManager;
            m_NetSearch = m_NetSearch ?? World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            float pad = BootWalkRules.MaxAsideM + 10f;
            var area = new Bounds2(math.min(door, approach) - pad, math.max(door, approach) + pad);
            var found = new NativeList<Entity>(64, Allocator.Temp);
            m_RoadNodes.Clear();
            try
            {
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
                deps.Complete();
                var it = new XzBoxCollector(area, found);
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length && nRoads < MaxRouteRoads; k++)
                {
                    Entity e = found[k];
                    if (!em.HasComponent<Game.Net.Road>(e) || !em.TryGetComponent(e, out Game.Net.Edge edge) || em.HasComponent<Deleted>(e) ||
                        em.HasComponent<Temp>(e) || !em.TryGetComponent(e, out Game.Net.Curve curve) ||
                        !em.TryGetComponent(e, out Game.Net.Composition comp) || !em.TryGetComponent(comp.m_Edge, out NetCompositionData ncd))
                        continue;
                    if ((ncd.m_Flags.m_General & (CompositionFlags.General.Tunnel | CompositionFlags.General.Elevated)) != 0)
                        continue;   // under or over the ground: nothing in the way on foot
                    bool highway = em.TryGetComponent(e, out PrefabRef pr) && em.TryGetComponent(pr.m_Prefab, out RoadData rd) &&
                                   (rd.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
                    int n = math.clamp((int)math.ceil(curve.m_Length / BootWalkRules.RoadPieceM) + 1, 2, m_RoadLine.Length);
                    for (int i = 0; i < n; i++)
                        m_RoadLine[i] = MathUtils.Position(curve.m_Bezier, i / (float)(n - 1)).xz;
                    BootWalkRules.RoadWidths(ncd.m_Width, SidewalkOffset(e, n), out float half, out float curb);
                    if (highway)
                        curb = 0f;
                    int at = nRoads;
                    int w = BootWalkRules.RoadPieces(m_RoadLine, n, half, curb, JunctionTrim(edge.m_Start, e), JunctionTrim(edge.m_End, e), m_RouteRoads, at);
                    for (int i = at; i < at + w; i++)
                    {
                        WalkBox strip = m_RouteRoads[i].Strip;
                        if (BootWalkRules.InBox(door, strip) || BootWalkRules.InBox(approach, strip))
                            continue;
                        m_RouteRoads[nRoads] = m_RouteRoads[i];
                        m_RouteRoadOwners[nRoads++] = e;
                    }
                    m_RoadNodes.Add(edge.m_Start);
                    m_RoadNodes.Add(edge.m_End);
                }
                foreach (Entity node in m_RoadNodes)
                {
                    if (!em.TryGetBuffer(node, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                        continue;
                    for (int i = 0; i < lanes.Length && nCrossings < MaxRouteCrossings; i++)
                    {
                        Entity l = lanes[i].m_SubLane;
                        if (!em.TryGetComponent(l, out Game.Net.PedestrianLane ped) || (ped.m_Flags & Game.Net.PedestrianLaneFlags.Crosswalk) == 0 ||
                            (ped.m_Flags & Game.Net.PedestrianLaneFlags.Unsafe) != 0 || em.HasComponent<Deleted>(l) || !em.TryGetComponent(l, out Game.Net.Curve lc))
                            continue;
                        float2 a = lc.m_Bezier.a.xz, b = lc.m_Bezier.d.xz;
                        if (MathUtils.Intersect(area, a) || MathUtils.Intersect(area, b))
                            m_RouteCrossings[nCrossings++] = new WalkCrossing(a, b);
                    }
                }
            }
            finally
            {
                found.Dispose();
            }
        }

        /// <summary>The sidewalks' middle of a road edge (m from its centerline, m_RoadLine's first <paramref name="n"/> points): per side
        /// the innermost walk sub-lane (PedestrianLane, not a crosswalk, a side connection or on water), the wider side of the two; 0 with
        /// no sidewalk.</summary>
        private float SidewalkOffset(Entity edge, int n)
        {
            EntityManager em = EntityManager;
            if (!em.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return 0f;
            const Game.Net.PedestrianLaneFlags skip = Game.Net.PedestrianLaneFlags.Crosswalk | Game.Net.PedestrianLaneFlags.SideConnection |
                                                      Game.Net.PedestrianLaneFlags.OnWater;
            float left = float.MaxValue, right = float.MaxValue;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity l = lanes[i].m_SubLane;
                if (!em.TryGetComponent(l, out Game.Net.PedestrianLane ped) || (ped.m_Flags & skip) != 0 || !em.TryGetComponent(l, out Game.Net.Curve lc))
                    continue;
                float2 m = MathUtils.Position(lc.m_Bezier, 0.5f).xz;
                float best = float.MaxValue, side = 0f;
                for (int k = 1; k < n; k++)
                {
                    float d = BootWalkRules.DistanceToSegment(m, m_RoadLine[k - 1], m_RoadLine[k]);
                    if (d >= best)
                        continue;
                    best = d;
                    float2 dir = m_RoadLine[k] - m_RoadLine[k - 1], rel = m - m_RoadLine[k - 1];
                    side = dir.x * rel.y - dir.y * rel.x;
                }
                if (side >= 0f)
                    left = math.min(left, best);
                else
                    right = math.min(right, best);
            }
            bool hasL = left < float.MaxValue, hasR = right < float.MaxValue;
            return hasL && hasR ? math.max(left, right) : hasL ? left : hasR ? right : 0f;
        }

        /// <summary>At a junction node (3+ connected edges) a road's pieces stop the widest other road's half width short of the
        /// node.</summary>
        private float JunctionTrim(Entity node, Entity self)
        {
            EntityManager em = EntityManager;
            if (node == Entity.Null || !em.TryGetBuffer(node, true, out DynamicBuffer<Game.Net.ConnectedEdge> edges) || edges.Length < 3)
                return 0f;
            float trim = 0f;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity o = edges[i].m_Edge;
                if (o == self || !em.HasComponent<Game.Net.Road>(o) || !em.TryGetComponent(o, out Game.Net.Composition c) ||
                    !em.TryGetComponent(c.m_Edge, out NetCompositionData d))
                    continue;
                trim = math.max(trim, d.m_Width * 0.5f);
            }
            return trim;
        }

        // ================================================================ the start

        /// <summary>The rider system's hook: a walk carrier for a rider on its line anchor (SkiRiderSystem.TryBootWalk / TryHomeWalk /
        /// WalkToLunch). Refused (nothing changed) past a cap, far from the camera, with no route or no carrier prefab: the caller keeps the
        /// hidden walk.</summary>
        private WalkRefuse StartBootWalk(Entity creature, Entity lodge, Entity baseStation, BootWalkGoal goal, float lane, uint arriveAt, uint latest)
        {
            bool toDoor = goal != BootWalkGoal.ToLine;   // from the corral to the door of the lodge (home, or its lunch)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();   // the rider system's cost line names this hook's share
            SkiWaitProbe.WalkStartAsks++;
            Entity carrier = Entity.Null, gear = Entity.Null;
            bool handed = false;   // the guest left the rider table: from here a failure must not answer "nothing changed"
            try
            {
                m_Job.Complete();
                SkiWaitProbe.CarrierJobWaitMs += SkiFrameCost.Ms(t0);
                EntityManager em = EntityManager;
                if (!Enabled || !m_Armed || m_Disabled || !m_WalkOn || !SkiSkierCarrier.Ready(em, m_CarrierPrefab) || !Live(creature) ||
                    !Live(lodge) || !Live(baseStation))
                    return WalkRefuse.Off;
                BootRoute route = RouteOf(lodge, baseStation);
                if (route == null || !route.Ok || !m_Riders.CorralOf(baseStation, out Transform corral, out float sideM))
                {
                    m_WalkNoRoute++;
                    return WalkRefuse.NoRoute;
                }
                uint frame = m_Simulation.frameIndex;
                if (frame != m_WalkStartFrame)
                {
                    m_WalkStartFrame = frame;
                    m_WalkStartsThisFrame = 0;
                }
                float camDist = 0f;
                bool haveCamera = m_Camera != null && m_Camera.TryGetViewer(out _);
                Transform composed = SkiRiderSystem.Compose(em, creature);
                // the path: to the line = door, waypoints, corral point, the line's tail; to a door = where it stands, the corral point, the
                // waypoints back, the door
                int n = 0;
                if (toDoor)
                {
                    m_WalkPts[n++] = composed.m_Position.xz;
                    for (int i = route.Count - 1; i >= 0; i--)
                        m_WalkPts[n++] = route.Pts[i];
                }
                else
                {
                    for (int i = 0; i < route.Count; i++)
                        m_WalkPts[n++] = route.Pts[i];
                    m_WalkPts[n++] = TailPoint(baseStation, corral, sideM);
                }
                WalkPath path = WalkPath.Of(m_WalkPts, n, lane);
                // one start per door and lane every StartGapS; a later walker waits at the door (S below 0, Standing) for its turn
                var laneKey = (toDoor ? baseStation : lodge, BootWalkRules.LaneKey(lane));
                bool anyStart = m_LaneStarts.TryGetValue(laneKey, out uint lastStart);
                uint delay = BootWalkRules.StartDelayFrames(frame, lastStart, anyStart);
                uint startAt = frame + delay;
                if (!BootWalkRules.EndsBy(startAt, path.Length, latest))
                {
                    m_WalkLate++;   // the line grew or the rider stands far back: past MaxLateShare of the hidden walk
                    return WalkRefuse.Timing;
                }
                if (haveCamera)
                    camDist = BootWalkRules.DistanceToPath(path, ((float3)m_Camera.position).xz);
                WalkRefuse refuse = BootWalkRules.MayStart(WalkersNow(), m_WalkStartsThisFrame, haveCamera, camDist);
                if (refuse != WalkRefuse.None)
                {
                    if (refuse == WalkRefuse.Cap) m_WalkCap++;
                    else if (refuse == WalkRefuse.PassCap) m_WalkPassCap++;
                    else m_WalkFar++;
                    return refuse;
                }
                int skill = SkillOf(creature, out uint hash);
                SkiLine line = SkiAbilityRules.LineOf(skill, hash);
                BootWalkRules.PoseAt(path, 0f, out float2 p0, out float2 h0);
                float3 at = new float3(p0.x, HeightAt(p0), p0.y);
                var pose = new Transform(at, quaternion.LookRotationSafe(new float3(h0.x, 0f, h0.y), math.up()));
                // the mark's host names the walk in a save: a walk to lunch loads as a walk to the line it came from (AdoptWalker)
                carrier = CreateCarrier(goal == BootWalkGoal.Home ? lodge : baseStation, pose, skill);
                if (!m_Riders.HandOff(creature, carrier, float3.zero, ActivityType.Standing))
                {
                    em.AddComponent<Deleted>(carrier);   // empty: HandOff seated nobody on it
                    return WalkRefuse.Off;
                }
                handed = true;
                gear = CreateWalkGear(pose, line, baseStation);
                float pace = BootWalkRules.PaceFor(path.Length, SkiLiftDayRules.AtOrAfter(startAt, arriveAt) ? 0u : arriveAt - startAt);
                m_States.Add(new CarrierState
                {
                    Carrier = carrier, Body = creature, Run = Entity.Null, Base = baseStation, From = lodge,
                    Gear = gear, Poles = Entity.Null, Slice = -1, SpineId = 0, Skill = skill,
                    Phase = PhaseWalk, Decided = 1, S = BootWalkRules.StartS(delay, pace), Walk = path, WalkKind = (byte)goal,
                    HomeAt = arriveAt, Pace = pace, CarryScale = BootWalkRules.CarryScale(AgeOf(creature)),
                    Line = line, LastPos = at, LastUp = math.up(), Prev1 = at.xz, Prev2 = at.xz,
                });
                m_LaneStarts[laneKey] = startAt;
                if (delay > 0u) m_WalkStaggered++;
                m_WalkStartsThisFrame++;
                if (goal == BootWalkGoal.Home) m_WalkHome++; else if (goal == BootWalkGoal.Lunch) m_WalkLunch++; else m_WalkStarted++;
                SkiWaitProbe.WalkStarts++;
                return WalkRefuse.None;
            }
            catch (Exception e)
            {
                m_WalkOn = false;
                Mod.Log.Error($"Skiers [walk]: start EXCEPTION — boot walks off until the next load (the hidden walk runs):\n{e}");
                if (!handed)
                    return WalkRefuse.Off;
                ReleaseHanded(creature, carrier, gear, baseStation);
                return WalkRefuse.Lost;
            }
            finally
            {
                SkiWaitProbe.WalkStartMs += SkiFrameCost.Ms(t0);
            }
        }

        /// <summary>A start that failed after the handover: no walk state holds the guest, so it is released at the lift base, and the carrier
        /// and its gear go once it is empty (RetireCarriers).</summary>
        private void ReleaseHanded(Entity creature, Entity carrier, Entity gear, Entity baseStation)
        {
            m_Retire.Add((carrier, creature, gear, Entity.Null));
            try
            {
                m_Riders.ReleaseFromCarrier(creature, carrier, baseStation);
                m_WalkReleased++;
            }
            catch (Exception e)
            {
                if (!m_Riders.PutOut(creature, "walk start", e, FaultPart.Skiers))
                    StopSkiers(" at a walk start", e);
            }
        }

        /// <summary>The line's tail at this base station now (world plan point): the corral slot a walker starting now joins.</summary>
        private float2 TailPoint(Entity baseStation, Transform corral, float sideM) =>
            BootWalkRules.CorralToWorld(corral.m_Position.xz, math.forward(corral.m_Rotation).xz,
                SkiLiftDayRules.CorralSlot(m_Riders.TailSlotAt(baseStation), sideM, out _));

        private byte AgeOf(Entity creature)
        {
            Entity citizen = CitizenOf(creature);
            return citizen != Entity.Null && EntityManager.HasComponent<Citizen>(citizen)
                ? (byte)EntityManager.GetComponentData<Citizen>(citizen).GetAge()
                : (byte)2;
        }

        private int WalkersNow()
        {
            int n = 0;
            for (int i = 0; i < m_States.Length; i++)
                if (m_States[i].Phase == PhaseWalk)
                    n++;
            return n;
        }

        // ================================================================ events

        /// <summary>Frames between two season checks of a walker's carried gear (a power of two).</summary>
        private const int WalkGearEvery = 16;

        /// <summary>A walker's carried skis or board follow its station's season (RiderGearRules.WalkGear): a walker adopted at a load, or
        /// started before its ski area's season was known, drops the skis it should not carry in summer, and the reverse.</summary>
        private void SyncWalkGear(ref CarrierState c)
        {
            bool carries = c.Gear != Entity.Null && Live(c.Gear);
            switch (RiderGearRules.WalkGear(carries, (c.Flags & FlagWalkHidden) != 0, m_Riders.SeasonClosedStation(c.Base)))
            {
                case RiderGearRules.WalkGearStep.Drop:
                    EntityManager.AddComponent<Deleted>(c.Gear);
                    c.Gear = Entity.Null;
                    m_WalkGearDropped++;
                    break;
                case RiderGearRules.WalkGearStep.Give:
                    if (!EntityManager.TryGetComponent(c.Carrier, out Transform pose))
                        break;
                    c.Gear = CreateWalkGear(pose, c.Line, c.Base);
                    if (c.Gear != Entity.Null)
                        m_WalkGearGiven++;
                    break;
            }
        }

        /// <summary>A walk state this frame (HandleEvents). True when the state stays.</summary>
        private bool WalkEvents(ref CarrierState c, bool deleteAll)
        {
            if ((m_Frame & (WalkGearEvery - 1)) == 0)
                SyncWalkGear(ref c);
            if (c.WalkKind == WalkLunch)
            {
                if ((c.Flags & FlagAtEnd) == 0 && !deleteAll && Live(c.From) && Live(c.Base))
                    return true;
                // at the door, or its lodge or its lift is gone: seated, or on as after a lunch (SkiRiderSystem.LunchWalk.cs)
                if (deleteAll || !m_Riders.LunchWalkDone(c.Body, c.Carrier, c.Base, c.From))
                {
                    m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Live(c.Base) ? c.Base : Entity.Null, runEnds: !deleteAll);
                    m_WalkReleased++;
                }
                return false;
            }
            bool toLine = c.WalkKind != WalkHome;
            if (toLine)
            {
                if (!Live(c.Base) || deleteAll)
                {
                    m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Live(c.From) ? c.From : Entity.Null, runEnds: !deleteAll);
                    m_WalkReleased++;
                    return false;
                }
                if ((c.Flags & FlagAtEnd) == 0)
                    return true;
                if (m_Riders.WalkIntoLine(c.Body, c.Carrier, c.Base))
                {
                    m_WalkLine++;
                    return false;
                }
                m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, c.Base, runEnds: true);
                m_WalkReleased++;
                return false;
            }
            bool lodgeGone = !Live(c.From);
            if (!lodgeGone && !deleteAll)
            {
                if ((c.Flags & FlagAtEnd) == 0)
                    return true;
                if (!SkiLiftDayRules.AtOrAfter(m_Simulation.frameIndex, c.HomeAt))
                {
                    if ((c.Flags & FlagWalkHidden) == 0)
                    {
                        // inside the lodge: hidden at the door until the old way home ends
                        c.Flags |= FlagWalkHidden;
                        EntityManager em = EntityManager;
                        if (!em.HasComponent<Unspawned>(c.Body))
                        {
                            em.AddComponent<Unspawned>(c.Body);
                            em.AddComponent<BatchesUpdated>(c.Body);
                        }
                        if (c.Gear != Entity.Null && Live(c.Gear))
                            em.AddComponent<Deleted>(c.Gear);
                        c.Gear = Entity.Null;
                    }
                    return true;
                }
            }
            if (m_Riders.WalkHomeDone(c.Body, c.Carrier, c.Base, c.From))
                m_WalkHomeDone++;
            return false;
        }

        // ================================================================ load

        private readonly List<Entity> m_AdoptLodges = new List<Entity>();

        /// <summary>A saved walker (Standing on a kind-6 carrier whose m_Host is no run): to its line = the walk resumes along the route it stands
        /// on (its lodge's, else that of a lunch lodge of this lift; on none it joins the line now); home = released at its lodge now.
        /// False when it is no walker.</summary>
        private bool AdoptWalker(Entity carrier, SkiCustodyVehicle mark, Entity body, Transform at)
        {
            EntityManager em = EntityManager;
            if (!em.HasComponent<RidePassengerAnimation>(body) ||
                em.GetComponentData<RidePassengerAnimation>(body).m_Activity != (byte)ActivityType.Standing || m_Runs.ContainsKey(mark.m_Host))
                return false;
            Entity host = mark.m_Host;
            RefreshLifts();
            bool toLine = false;
            foreach (RideLoop loop in m_Lifts)
                toLine |= loop.Base == host;
            Entity lodge = em.HasComponent<Target>(body) ? em.GetComponentData<Target>(body).m_Target : Entity.Null;
            m_WalkAdopted++;
            if (!toLine || !Live(host))
            {
                if (!m_Riders.WalkHomeDone(body, carrier, Entity.Null, Live(host) ? host : lodge))
                    m_Riders.ReleaseFromCarrier(body, carrier, Entity.Null);
                m_Retire.Add((carrier, body, Entity.Null, Entity.Null));
                return true;
            }
            m_Riders.NoteAdoptedWalker(body, host);
            float2 p = at.m_Position.xz, tail = default;
            BootRoute route = null;
            int leg = -1;
            if (m_Riders.CorralOf(host, out Transform corral, out float sideM))
            {
                tail = TailPoint(host, corral, sideM);
                m_AdoptLodges.Clear();
                m_AdoptLodges.Add(lodge);
                for (int k = 0; k < m_AdoptLodges.Count && leg < 0; k++)
                {
                    if (Live(m_AdoptLodges[k]))
                    {
                        route = RouteOf(m_AdoptLodges[k], host, true);   // at the load, never deferred
                        leg = route != null && route.Ok ? BootWalkRules.ResumeLeg(route.Pts, route.Count, tail, p) : -1;
                    }
                    if (k == 0 && leg < 0)
                        m_Riders.CopyLunchLodgesOf(host, m_AdoptLodges);   // it walked to or from a lunch
                }
            }
            if (leg < 0)
            {
                if (!m_Riders.WalkIntoLine(body, carrier, host))
                    m_Riders.ReleaseFromCarrier(body, carrier, host);
                m_Retire.Add((carrier, body, Entity.Null, Entity.Null));
                return true;
            }
            // the rest of the route from its nearest leg
            int n = 0;
            m_WalkPts[n++] = p;
            for (int i = leg; i < route.Count; i++)
                m_WalkPts[n++] = route.Pts[i];
            m_WalkPts[n++] = tail;
            int skill = AdoptSkill(carrier, mark, body, out uint hash);
            SkiLine line = SkiAbilityRules.LineOf(skill, hash);
            m_States.Add(new CarrierState
            {
                Carrier = carrier, Body = body, Run = Entity.Null, Base = host, From = lodge,
                Gear = CreateWalkGear(at, line, host), Poles = Entity.Null, Slice = -1, SpineId = 0, Skill = skill,
                Phase = PhaseWalk, Decided = 1, S = 0f, Walk = WalkPath.Of(m_WalkPts, n, 0f), WalkKind = WalkToLine, Pace = BootWalkRules.WalkMps,
                CarryScale = BootWalkRules.CarryScale(AgeOf(body)),
                Line = line, LastPos = at.m_Position, LastUp = math.up(), Prev1 = p, Prev2 = p,
            });
            return true;
        }

        // ================================================================ compose, dev

        /// <summary>The walkers' bodies and their walked distance (m), for SkiRiderComposeSystem's walk clip pass.</summary>
        internal void CopyWalkers(NativeList<Entity> bodies, NativeList<float> walkedM)
        {
            m_Job.Complete();
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Phase != PhaseWalk || (c.Flags & FlagWalkHidden) != 0 || c.S < 0f)
                    continue;   // S below 0 waits at the door for its start (Standing, no walk clip)
                bodies.Add(c.Body);
                walkedM.Add(c.S);
            }
        }

        /// <summary>Dev (bridge op skier "walk"): on / off (null = unchanged), then the walk state as JSON.</summary>
        public string DevBootWalk(bool? on)
        {
            m_Job.Complete();
            if (on.HasValue)
            {
                m_WalkOn = on.Value;
                Mod.Log.Info($"Skiers [walk dev]: boot walks {(m_WalkOn ? "on" : "off (the hidden walk only)")}");
            }
            int toLine = 0, home = 0, lunch = 0, atDoor = 0, waiting = 0;
            float maxS = 0f, maxLen = 0f;
            var sb = new StringBuilder("{");
            var rows = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Phase != PhaseWalk)
                    continue;
                if (c.WalkKind == WalkHome) home++; else if (c.WalkKind == WalkLunch) lunch++; else toLine++;
                if ((c.Flags & FlagWalkHidden) != 0) atDoor++;
                if (c.S < 0f) waiting++;
                maxS = math.max(maxS, c.S);
                maxLen = math.max(maxLen, c.Walk.Length);
                if (shown < 8)
                {
                    rows.Append(shown > 0 ? "," : "").Append(FormattableString.Invariant(
                        $"{{\"body\":\"{c.Body.Index}:{c.Body.Version}\",\"home\":{(c.WalkKind == WalkHome ? "true" : "false")},\"s\":{c.S:F1},\"len\":{c.Walk.Length:F1},\"pts\":{c.Walk.Count},\"x\":{c.LastPos.x:F1},\"z\":{c.LastPos.z:F1},\"base\":\"{c.Base.Index}:{c.Base.Version}\",\"lodge\":\"{c.From.Index}:{c.From.Version}\"}}"));
                    shown++;
                }
            }
            int ok = 0, blocked = 0;
            foreach (BootRoute r in m_BootRoutes.Values)
                if (r.Ok) ok++; else blocked++;
            sb.Append("\"on\":").Append(m_WalkOn ? "true" : "false").Append(",\"walkers\":").Append(toLine + home + lunch).Append(",\"toLine\":").Append(toLine)
              .Append(",\"home\":").Append(home).Append(",\"lunch\":").Append(lunch).Append(",\"atDoor\":").Append(atDoor).Append(",\"waiting\":").Append(waiting).Append(",\"cap\":").Append(BootWalkRules.MaxWalkers)
              .Append(FormattableString.Invariant($",\"maxS\":{maxS:F1},\"maxLen\":{maxLen:F1},\"routeMs\":{m_WalkRouteMs:F3}"))
              .Append(",\"routes\":").Append(m_BootRoutes.Count).Append(",\"routesOk\":").Append(ok).Append(",\"routesBlocked\":").Append(blocked)
              .Append(",\"carry\":\"shoulder\"")
              .Append(",\"facing\":").Append(WalkFacingJson())
              .Append(",\"rows\":[").Append(rows).Append("],\"riders\":").Append(m_Riders.DevBootWalkJson()).Append(',').Append(BootWalkCounters().TrimStart(','))
              .Append('}');
            return sb.ToString();
        }

        /// <summary>A check for carried skis that lie across the shoulders. The walk writes the gear at the carrier's
        /// heading x CarryRotation (the CARRY gate); this measures, per drawn walker, what the screen shows: the yaw of the body's drawn
        /// transform, the carried pair's long axis and the carrier's heading, the body's ride activity and its walk clip slot. A body
        /// off the carrier or a pair off the body names the faulty half. Dev only (bridge op skier walk, "facing").</summary>
        private string WalkFacingJson()
        {
            EntityManager em = EntityManager;
            int drawn = 0, bodyOff = 0, gearOff = 0, notStanding = 0, noWalkClip = 0;
            float maxBody = 0f, maxGear = 0f;
            var rows = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Phase != PhaseWalk || (c.Flags & FlagWalkHidden) != 0 || c.Body == Entity.Null || !em.Exists(c.Body) ||
                    !em.TryGetComponent(c.Body, out InterpolatedTransform body) || !em.TryGetComponent(c.Carrier, out InterpolatedTransform carrier) ||
                    !em.TryGetComponent(c.Body, out CullingInfo ci) || ci.m_CullingIndex == 0)
                    continue;
                drawn++;
                float yc = YawDeg(math.mul(carrier.m_Rotation, new float3(0f, 0f, 1f)));
                float yb = YawDeg(math.mul(body.m_Rotation, new float3(0f, 0f, 1f)));
                float db = math.abs(DeltaDeg(yb, yc));
                float dg = -1f;
                if (c.Gear != Entity.Null && em.Exists(c.Gear) && em.TryGetComponent(c.Gear, out InterpolatedTransform gear))
                {
                    // the pair's long axis in the gear's own frame: CarryRotation maps +z (the mesh's nose) to the walk; a board is
                    // symmetric, so its axis counts either way
                    float3 axis = math.mul(gear.m_Rotation, math.mul(math.conjugate(c.Line.Board == SkiCarrierRules.BoardNone ? CarryRot(false) :
                        CarryRot(true, c.Line.Board)), new float3(0f, 0f, 1f)));
                    dg = math.abs(DeltaDeg(YawDeg(axis), yc));
                    if (c.Line.Board != SkiCarrierRules.BoardNone)
                        dg = math.min(dg, 180f - dg);
                    maxGear = math.max(maxGear, dg);
                    if (dg > 30f)
                        gearOff++;
                }
                maxBody = math.max(maxBody, db);
                if (db > 30f)
                    bodyOff++;
                byte act = em.TryGetComponent(c.Body, out RidePassengerAnimation ride) ? ride.m_Activity : (byte)255;
                if (act != (byte)ActivityType.Standing)
                    notStanding++;
                int body0 = -9, body0i = -9, body1 = -9;
                float w = -1f;
                if (em.TryGetBuffer(c.Body, true, out DynamicBuffer<Animated> anims) && anims.Length > 0)
                {
                    body0 = anims[0].m_ClipIndexBody0;
                    body0i = anims[0].m_ClipIndexBody0I;
                    body1 = anims[0].m_ClipIndexBody1;
                    w = anims[0].m_Interpolation;
                    if (body0i < 0 || w < 0.99f)
                        noWalkClip++;
                }
                if (shown < 12 && (db > 30f || dg > 30f || shown < 4))
                {
                    rows.Append(shown > 0 ? "," : "").Append(BootWalkRules.FacingRowJson(c.Body.Index + ":" + c.Body.Version, c.WalkKind == WalkHome, c.Line.Board,
                        yc, db, dg, act, body0, body0i, body1, w));
                    shown++;
                }
            }
            return FormattableString.Invariant(
                $"{{\"drawn\":{drawn},\"bodyOff30\":{bodyOff},\"maxBodyOff\":{maxBody:F0},\"gearOff30\":{gearOff},\"maxGearOff\":{maxGear:F0},\"notStanding\":{notStanding},\"noWalkClip\":{noWalkClip},\"rows\":[{rows}]}}");
        }

        private static quaternion CarryRot(bool board, byte role = 0) =>
            BootWalkRules.CarryRotation(board, board ? SkiCarrierRules.BoardMeshYawRad(role, SkiStance.BoardFlip) : 0f);

        private static float YawDeg(float3 v) => math.degrees(math.atan2(v.x, v.z));

        private static float DeltaDeg(float a, float b)
        {
            float d = (a - b) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private string BootWalkCounters() =>
            $",\"walkStarted\":{m_WalkStarted},\"walkHomeStarted\":{m_WalkHome},\"walkLunchStarted\":{m_WalkLunch},\"walkCap\":{m_WalkCap},\"walkPassCap\":{m_WalkPassCap},\"walkFar\":{m_WalkFar}," +
            $"\"walkNoRoute\":{m_WalkNoRoute},\"walkLate\":{m_WalkLate},\"walkLine\":{m_WalkLine},\"walkReleased\":{m_WalkReleased},\"walkHomeDone\":{m_WalkHomeDone}," +
            $"\"walkAdopted\":{m_WalkAdopted},\"walkRoutes\":{m_WalkRoutes},\"walkRoutesBlocked\":{m_WalkRoutesBlocked},\"walkDetours\":{m_WalkDetours}," +
            $"\"walkCrossings\":{m_WalkCrossings},\"walkStaggered\":{m_WalkStaggered},\"walkGearDropped\":{m_WalkGearDropped},\"walkGearGiven\":{m_WalkGearGiven},\"walkRoutesDeferred\":{m_WalkRoutesDeferred}," +
            $"\"walkRouteSteps\":{m_WalkRouteSteps},\"walkRouteStepsMax\":{m_WalkRouteStepsMax},\"walkRouteLegs\":{m_WalkRouteLegs},\"walkRouteLegHits\":{m_WalkRouteLegHits}," +
            $"\"walkRoutePending\":{(m_PendingStage != RouteStage.None ? "true" : "false")}";

        private string BootWalkSummary() =>
            $"boot walks {m_WalkStarted} to a line ({m_WalkLine} arrived, {m_WalkReleased} released), {m_WalkHome} home ({m_WalkHomeDone} done), {m_WalkLunch} to lunch, " +
            $"refused {m_WalkCap} cap / {m_WalkPassCap} per frame / {m_WalkFar} far / {m_WalkNoRoute} no route / {m_WalkLate} late; routes {m_WalkRoutes} " +
            $"({m_WalkDetours} detours, {m_WalkCrossings} road crossings, {m_WalkRoutesBlocked} blocked, {m_WalkRoutesDeferred} asks past the " +
            $"frame's build budget; {m_WalkRouteSteps} build steps (each within the frame's route time), " +
            $"{m_WalkRouteStepsMax} the most for one build; leg tests {m_WalkRouteLegs} run, {m_WalkRouteLegHits} answered from the build's memo); " +
            $"{m_WalkStaggered} starts waited for the door" +
            (m_WalkGearDropped + m_WalkGearGiven > 0 ? $"; carried gear to the station's season: {m_WalkGearDropped} dropped, {m_WalkGearGiven} given" : "");

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeBootWalkTypes()
        {
            GetComponentLookup<Temp>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Building>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Extension>(isReadOnly: true);
            GetComponentLookup<Owner>(isReadOnly: true);
            GetComponentLookup<Game.Net.Node>(isReadOnly: true);
            GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            GetComponentLookup<Transform>(isReadOnly: true);
        }
    }
}
