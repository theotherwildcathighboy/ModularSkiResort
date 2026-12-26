// S1a dev op on the PRODUCTION ski carrier API (SkiCarrierSystem, reflection: the bridge does not reference the mod). Dev bridge code,
// never player code. Skiers start at lift tops (L1's TopHandoff), so a test seats riders with the rider op first (rideOn false).
// Op {op:"skier", action:...}:
//   read     SkiCarrierSystem.DevRead (skiers by phase, laps, home, events, spines, stance, cost) + the rider op's read under "riders".
//   check    SkiCarrierSystem.DevCheck: skiers on the spine part standing outside their run's outline, skiers in a clear turn leaning out
//            of it (the merge-pass "lanes inside the run edges" and "lean into the turn" asserts: both must stay 0).
//   endless  {on (true)}: every skier whose bottom lift takes riders goes another lap (the 99-lap soak); on:false = the time budget.
//   timing   {on (true)}: the job completes right after scheduling and DevRead reports its time as jobMs (perf runs only).
//   counts   {run (id)}: the T3 hook, skiers per 10 m segment of that run.
//   graph    SkiCarrierSystem.DevGraph (1.1 S1b): the run graph's counts (ends to a lift, onto a run, by a run-out, nowhere), the lift
//            share, the S1b counters (chained, deadEnd, runOutHome, runOutLap, rehosted, trafficPushes) and one row per spine with its
//            exits (L lift base, O run-out, R run with the entry arc). The merge pass's "share of run ends that reach a lift" read.
//   pose     the stance's dev override (STANCE-SPIKE.md), SkiCarrierSystem.DevStance. Every field is optional and keeps
//            the live value when absent: {reset (false: the production values first), on (true; false = everyone Standing, the old
//            e-scooter stance), activity (the skiers' ActivityType name or "relabel"), t (the held frame as a fraction of the clip, -1 =
//            loop), mix (blend clip name token), w (blend weight, 0 = none), relabel (the boarders' carrier clip token; reset puts the
//            production one back), boardT, boardMix (the boarders' blend clip token), boardW (its weight, 0 = none), tilt (deg), slope
//            (the body's share of the slope pitch), boardYaw (deg), flip (0 / 1: the board mesh 180 deg more)}. Returns the per-style
//            clip indices, names and lengths and the live values. A load puts the production values back.
//   moments  {often (absent = unchanged)}: SkiCarrierSystem.DevMoments: the short breaks at the side of a trail: places, groups and stops this
//            load, who stands where now (x, y, z for the camera, the body for the citizen's panel). often true: every skier who can stops, every third one with a fall (kind 2),
//            until the next load; the places, distances and times stay the player's.
//   riders   {n (8), board (-1 any, 0 skis, 1 regular, 2 goofy)}: SkiCarrierSystem.DevRiders: body, carrier, gear, poles, role, tier.
//   poseread {limit (8), activity (any)}: drawn ride passengers (RidePassengerAnimation) with their Animated state: Body0 / Body1 / Body0I
//            clip names, m_Time.x, m_MovementSpeed.x, m_Interpolation; plus the compose pass's pin counts. Call twice a few seconds apart:
//            a pinned skier shows the same time.
//   ridergear SkiRiderGearSystem.DevRead: riders with gear on a chair, in a gondola cabin or in the line (fixedGrip,
//            detachable, gondola, line), gear entities held (skis, boards, poles), missing (a geared rider without its entity),
//            made / deleted this load, leaked (made - deleted - held: must be 0), the pass's cost p50 / p95 / max ms, armed, disabled
//            (an exception switched it off for the load).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object m_CarrierSystem;
        private Type m_CarrierType;

        private object CarrierSystem()
        {
            if (m_CarrierSystem != null)
                return m_CarrierSystem;
            m_CarrierType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiCarrierSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiCarrierSystem is not loaded (the mod is older than 1.1 S1a)");
            m_CarrierSystem = World.GetExistingSystemManaged(m_CarrierType) ?? throw new InvalidOperationException("SkiCarrierSystem is not registered");
            return m_CarrierSystem;
        }

        /// <summary>Calls a public method of SkiCarrierSystem; the system is resolved first (RiderCall's rule, T339 item 5).</summary>
        private object CarrierCall(string method, params object[] args)
        {
            object system = CarrierSystem();
            MethodInfo m = m_CarrierType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException($"SkiCarrierSystem has no public method {method} (the mod is older than this bridge)");
            return m.Invoke(system, args);
        }

        private JObject SkierCommand(JObject args)
        {
            CarrierSystem();
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "read":
                    {
                        JObject r = JObject.Parse((string)CarrierCall("DevRead"));
                        r["riders"] = RiderRead();
                        return r;
                    }
                case "check": return JObject.Parse((string)CarrierCall("DevCheck"));
                case "walkroutes": return SkierWalkRoutes(args);   // test slot 13: why a boot walk route is refused (TestBridgeSystem.WalkRoutes.cs)
                case "graph": return JObject.Parse((string)CarrierCall("DevGraph"));
                case "endless":
                    CarrierCall("DevEndless", (bool?)args["on"] ?? true);
                    return new JObject { ["endless"] = (bool?)args["on"] ?? true, ["frame"] = m_Simulation.frameIndex };
                case "timing":
                    CarrierCall("DevSyncTiming", (bool?)args["on"] ?? true);
                    return new JObject { ["timing"] = (bool?)args["on"] ?? true, ["frame"] = m_Simulation.frameIndex };
                case "counts":
                    {
                        Entity run = ParseEntity((string)args["run"] ?? throw new ArgumentException("skier counts: run"));
                        var into = new List<int>();
                        int total = (int)CarrierCall("SkierCounts", run, into);
                        return new JObject { ["run"] = EntityId(run), ["total"] = total, ["segments"] = new JArray(into) };
                    }
                case "pose":
                    {
                        // the stance's dev override: SkiCarrierSystem.DevStance (NaN / null / -1 = keep the live value)
                        JObject r = JObject.Parse((string)CarrierCall("DevStance", (bool?)args["on"] ?? true, (bool?)args["reset"] ?? false,
                            (string)args["activity"], (float?)args["t"] ?? float.NaN, (string)args["mix"], (float?)args["w"] ?? float.NaN,
                            (string)args["relabel"], (float?)args["boardT"] ?? float.NaN, (float?)args["tilt"] ?? float.NaN,
                            (float?)args["slope"] ?? float.NaN, (float?)args["boardYaw"] ?? float.NaN, (int?)args["flip"] ?? -1,
                            (string)args["boardMix"], (float?)args["boardW"] ?? float.NaN));
                        r["frame"] = m_Simulation.frameIndex;
                        return r;
                    }
                case "poseread": return SkierPoseRead(args);
                case "moments":
                    {
                        JObject r = JObject.Parse((string)CarrierCall("DevMoments", (bool?)args["often"]));
                        r["frame"] = m_Simulation.frameIndex;
                        return r;
                    }
                case "riders":
                    {
                        JObject r = JObject.Parse((string)CarrierCall("DevRiders", (int?)args["n"] ?? 8, (int?)args["board"] ?? -1));
                        r["frame"] = m_Simulation.frameIndex;
                        return r;
                    }
                case "walk":
                    {
                        // r18 the boot walk: {"on": true|false} switches it for the load (absent = unchanged); the walkers, routes and the
                        // walk clip pass (SkiRiderComposeSystem.DevWalkDiag). Pose rows of the walkers: skier poseread activity Standing.
                        JObject r = JObject.Parse((string)CarrierCall("DevBootWalk", (bool?)args["on"]));
                        Type composeType = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("SkiResortMod.Systems.SkiRiderComposeSystem")).FirstOrDefault(t => t != null);
                        object compose = composeType == null ? null : World.GetExistingSystemManaged(composeType);
                        MethodInfo wm = composeType?.GetMethod("DevWalkDiag", BindingFlags.Instance | BindingFlags.Public);
                        if (compose != null && wm != null)
                            r["clips"] = JObject.Parse((string)wm.Invoke(compose, null));
                        r["frame"] = m_Simulation.frameIndex;
                        return r;
                    }
                case "ridergear":
                    {
                        Type gearType = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("SkiResortMod.Systems.SkiRiderGearSystem")).FirstOrDefault(t => t != null)
                            ?? throw new InvalidOperationException("SkiRiderGearSystem is not loaded (the mod is older than r115)");
                        object gear = World.GetExistingSystemManaged(gearType) ?? throw new InvalidOperationException("SkiRiderGearSystem is not registered");
                        MethodInfo gm = gearType.GetMethod("DevRead", BindingFlags.Instance | BindingFlags.Public)
                            ?? throw new InvalidOperationException("SkiRiderGearSystem has no public DevRead");
                        JObject r = JObject.Parse((string)gm.Invoke(gear, null));
                        r["simFrame"] = m_Simulation.frameIndex;
                        return r;
                    }
                default: throw new ArgumentException($"skier: unknown action '{action}' (read, check, graph, endless, timing, counts, pose, poseread, moments, riders, walk, ridergear)");
            }
        }

        private JObject SkierPoseRead(JObject args)
        {
            int limit = (int?)args["limit"] ?? 8;
            string want = (string)args["activity"];
            EntityManager em = EntityManager;
            var rows = new JArray();
            int total = 0;
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.RidePassengerAnimation>(), ComponentType.ReadOnly<Game.Rendering.Animated>(),
                ComponentType.ReadOnly<Game.Rendering.CullingInfo>(), ComponentType.ReadOnly<Game.Prefabs.PrefabRef>());
            using (Unity.Collections.NativeArray<Entity> list = q.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                foreach (Entity c in list)
                {
                    if (em.GetComponentData<Game.Rendering.CullingInfo>(c).m_CullingIndex == 0)
                        continue;
                    var act = (Game.Prefabs.ActivityType)em.GetComponentData<Game.Creatures.RidePassengerAnimation>(c).m_Activity;
                    if (want != null && !string.Equals(act.ToString(), want, StringComparison.OrdinalIgnoreCase))
                        continue;
                    total++;
                    if (rows.Count >= limit)
                        continue;
                    Entity prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(c).m_Prefab;
                    if (!em.HasBuffer<Game.Prefabs.CharacterElement>(prefab))
                        continue;
                    DynamicBuffer<Game.Prefabs.CharacterElement> chars = em.GetBuffer<Game.Prefabs.CharacterElement>(prefab, true);
                    DynamicBuffer<Game.Rendering.Animated> anims = em.GetBuffer<Game.Rendering.Animated>(c, true);
                    bool groups = em.HasBuffer<Game.Rendering.MeshGroup>(c);
                    var animRows = new JArray();
                    for (int k = 0; k < anims.Length; k++)
                    {
                        Game.Rendering.Animated a = anims[k];
                        int sub = groups && k < em.GetBuffer<Game.Rendering.MeshGroup>(c, true).Length ? em.GetBuffer<Game.Rendering.MeshGroup>(c, true)[k].m_SubMeshGroup : 0;
                        Entity style = sub < chars.Length ? chars[sub].m_Style : Entity.Null;
                        animRows.Add(new JObject
                        {
                            ["body0"] = PoseClip(style, a.m_ClipIndexBody0), ["body1"] = PoseClip(style, a.m_ClipIndexBody1),
                            ["body0I"] = PoseClip(style, a.m_ClipIndexBody0I), ["time"] = Math.Round(a.m_Time.x, 4),
                            ["speed"] = Math.Round(a.m_MovementSpeed.x, 3), ["interp"] = Math.Round(a.m_Interpolation, 3),
                        });
                    }
                    rows.Add(new JObject { ["id"] = EntityId(c), ["activity"] = act.ToString(), ["anim"] = animRows });
                }
            }
            JObject diag = null;
            Type composeType = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("SkiResortMod.Systems.SkiRiderComposeSystem")).FirstOrDefault(t => t != null);
            object compose = composeType == null ? null : World.GetExistingSystemManaged(composeType);
            MethodInfo m = composeType?.GetMethod("DevPoseDiag", BindingFlags.Instance | BindingFlags.Public);
            if (compose != null && m != null)
                diag = JObject.Parse((string)m.Invoke(compose, null));
            return new JObject { ["drawn"] = total, ["rows"] = rows, ["pin"] = diag, ["frame"] = m_Simulation.frameIndex };
        }

        /// <summary>"index name activity/type" of a clip of a character style, or null for -1.</summary>
        private string PoseClip(Entity style, int index)
        {
            if (index < 0 || style == Entity.Null || !EntityManager.HasBuffer<Game.Prefabs.AnimationClip>(style))
                return null;
            DynamicBuffer<Game.Prefabs.AnimationClip> clips = EntityManager.GetBuffer<Game.Prefabs.AnimationClip>(style, true);
            if (index >= clips.Length)
                return $"{index} out of range";
            string name = null;
            if (m_Prefabs.TryGetPrefab(style, out Game.Prefabs.PrefabBase p) && p is Game.Prefabs.CharacterStyle cs && cs.m_Animations != null && index < cs.m_Animations.Length)
                name = cs.m_Animations[index]?.name;
            Game.Prefabs.AnimationClip clip = clips[index];
            return $"{index} {name ?? "?"} {clip.m_Activity}/{clip.m_Type} len {clip.m_AnimationLength:F2}";
        }
    }
}
