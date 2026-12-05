// TrailSignSystem.Warm (T338, test slot 1 P1: the first plan after a game start cost 7.3 ms to gather and 5.3-9.1 ms to apply on the main
// thread; every later load 1.6 / 0.04 ms): the sign code is compiled on a worker thread once per process, so the first plan does not pay
// Mono's first-use compile on a game frame. Nothing runs, nothing is written, only code is compiled.
// T349 (test slot 2 FAIL 1: still 2.75 ms to gather + 3.00 ms to apply on the first load, 0.21 + 0.03 ms on the next; the warm had
// finished 5 s before the gather): T338 compiled the listed methods only, never their callees (SkiWarmUp header). Now:
//   * SkiWarmUp walks the call tree from the sign types (the private collection methods, the enumerators, the EntityManager and
//     ComponentLookup generics and the other systems' methods the plan calls are compiled too);
//   * it starts at the first Game-mode preload (the loading screen), not at the load's end;
//   * ObstacleJob's job reflection data is made in OnCreate (IJobExtensions.EarlyJobInit, the PanoramaSystem / SkiCustodyHeal precedent):
//     T338 scheduled it cold at the first gather.
// One [warm] line at the first plan's apply, with "ready at the first gather" yes / no (the next slot's check).

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem
    {
        private static bool s_WarmStarted, s_WarmAsked;
        private static volatile bool s_WarmDone;
        private static volatile string s_WarmText;
        private static string s_WarmAtGather;

        /// <summary>The root types: every method of them and of their nested types, and the call tree below (SkiWarmUp).</summary>
        private static readonly Type[] WarmTypes =
        {
            typeof(TrailSignSystem), typeof(TrailSignRules), typeof(JunctionSignRules), typeof(SignObstacles), typeof(SignObstacle),
            typeof(ObstacleClear), typeof(SignPlanInput), typeof(SignPlanResult), typeof(SignPlanOut), typeof(JunctionPlanOut),
        };

        /// <summary>The EntityManager generics the stand, spawn and lamp paths call, closed over their component types (extra roots: the
        /// walk finds them in the IL too, these stay as a floor).</summary>
        private static readonly (string method, Type[] types)[] WarmGenerics =
        {
            ("AddComponent", new[] { typeof(Stopped), typeof(InterpolatedTransform), typeof(LivePath), typeof(Deleted) }),
            ("RemoveComponent", new[] { typeof(Static) }),
            ("SetComponentData", new[] { typeof(PrefabRef), typeof(Transform), typeof(InterpolatedTransform), typeof(PseudoRandomSeed) }),
            ("HasComponent", new[] { typeof(PseudoRandomSeed), typeof(Deleted), typeof(ObjectData) }),
            ("GetComponentData", new[] { typeof(ObjectData) }),
        };

        /// <summary>The closed generic collections the system keeps (extra roots: every method, public and private).</summary>
        private static readonly Type[] WarmCollections =
        {
            typeof(Dictionary<ulong, GantryStanding>), typeof(Dictionary<Entity, Standing>), typeof(Dictionary<Entity, BoardStanding>),
            typeof(Dictionary<Entity, BladeText>), typeof(Dictionary<Entity, BoardRows>), typeof(Dictionary<Entity, int>),
            typeof(Dictionary<Entity, uint>), typeof(Dictionary<string, PrefabInfo>), typeof(Dictionary<long, List<int>>),
            typeof(Dictionary<int, string>), typeof(Dictionary<Entity, (string, float)>), typeof(List<SignSpot>), typeof(List<Pending>),
            typeof(List<SignPart>), typeof(List<SignLift>), typeof(List<SignObstacle>), typeof(List<SignTrail>), typeof(List<float2>),
            typeof(List<float4>), typeof(List<ulong>), typeof(List<Entity>), typeof(HashSet<int>),
        };

        /// <summary>Once per process, at the first Game-mode preload (T349; T338 started it at the load's end): the walk on a worker.</summary>
        private static void StartWarm()
        {
            if (s_WarmStarted)
                return;
            s_WarmStarted = true;
            Task.Run(() =>
            {
                try
                {
                    SkiWarmUp.Result r = SkiWarmUp.Run(WarmTypes, ExtraWarmRoots());
                    s_WarmText = r.Text();
                }
                catch (Exception e)
                {
                    s_WarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first plan pays its first-use cost)";
                }
                s_WarmDone = true;
            });
        }

        /// <summary>The EntityManager generics and the collections' methods (all of them, private ones included).</summary>
        private static IEnumerable<MethodBase> ExtraWarmRoots()
        {
            var list = new List<MethodBase>();
            MethodInfo[] em = typeof(EntityManager).GetMethods(BindingFlags.Public | BindingFlags.Instance);
            foreach ((string name, Type[] types) in WarmGenerics)
                foreach (MethodInfo def in em)
                {
                    if (def.Name != name || !def.IsGenericMethodDefinition || def.GetGenericArguments().Length != 1)
                        continue;
                    ParameterInfo[] ps = def.GetParameters();
                    if (ps.Length == 0 || ps[0].ParameterType != typeof(Entity))
                        continue;
                    foreach (Type ct in types)
                    {
                        try
                        {
                            list.Add(def.MakeGenericMethod(ct));
                        }
                        catch (ArgumentException)
                        {
                            // a constraint the type does not meet (another overload takes it)
                        }
                    }
                }
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (Type c in WarmCollections)
                foreach (MethodInfo m in c.GetMethods(all))
                    list.Add(m);
            return list;
        }

        /// <summary>At the first gather of the process: was the warm done (the [warm] line says so).</summary>
        private static void NoteWarmAtGather()
        {
            if (s_WarmAsked)
                return;
            s_WarmAsked = true;
            s_WarmAtGather = s_WarmDone ? "ready at the first gather" : "NOT ready at the first gather (the plan paid part of the first-use compile)";
        }

        /// <summary>The [warm] line, once, when the compile finished (called at a plan's apply).</summary>
        private static void LogWarm()
        {
            string text = s_WarmText;
            if (text == null)
                return;
            s_WarmText = null;
            Mod.Log.Info($"TrailSigns [warm]: {text}; {s_WarmAtGather ?? "no gather yet"}");
        }
    }
}
