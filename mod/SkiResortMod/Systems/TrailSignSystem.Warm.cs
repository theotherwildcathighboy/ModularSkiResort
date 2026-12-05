// TrailSignSystem.Warm (T338, test slot 1 P1: the first plan after a game start cost 7.3 ms to gather and 5.3-9.1 ms to apply on the main
// thread; every later load 1.6 / 0.04 ms): the sign code is compiled on a worker thread at the first load of the process, so the first
// plan does not pay Mono's first-use compile on a game frame. The SkiRiderSystem.Warm idiom (RuntimeHelpers.PrepareMethod +
// GetFunctionPointer, field-proven: WAVE3-MERGE, a 9 ms first release down to 1.92 ms), here off the main thread: nothing runs, nothing is
// written, only code is compiled. What: every non-generic method of the sign system and its pure rules (nested and compiler-made types
// included), the EntityManager generics Stand / Spawn / the lamp call, closed over their component types, and the generic collections the
// system keeps (value-type instantiations each compile their own code). One [warm] line at the first plan's apply.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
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
        private static bool s_WarmStarted;
        private static volatile string s_WarmText;

        /// <summary>The types whose own methods are compiled (all of them, nested types included).</summary>
        private static readonly Type[] WarmTypes =
        {
            typeof(TrailSignSystem), typeof(TrailSignRules), typeof(JunctionSignRules), typeof(SignObstacles), typeof(SignObstacle),
            typeof(ObstacleClear), typeof(SignPlanInput), typeof(SignPlanResult), typeof(SignPlanOut), typeof(JunctionPlanOut),
        };

        /// <summary>The EntityManager generics the stand, spawn and lamp paths call, closed over their component types.</summary>
        private static readonly (string method, Type[] types)[] WarmGenerics =
        {
            ("AddComponent", new[] { typeof(Stopped), typeof(InterpolatedTransform), typeof(LivePath), typeof(Deleted) }),
            ("RemoveComponent", new[] { typeof(Static) }),
            ("SetComponentData", new[] { typeof(PrefabRef), typeof(Transform), typeof(InterpolatedTransform), typeof(PseudoRandomSeed) }),
            ("HasComponent", new[] { typeof(PseudoRandomSeed), typeof(Deleted), typeof(ObjectData) }),
            ("GetComponentData", new[] { typeof(ObjectData) }),
        };

        /// <summary>The closed generic collections the system keeps.</summary>
        private static readonly Type[] WarmCollections =
        {
            typeof(Dictionary<ulong, GantryStanding>), typeof(Dictionary<Entity, Standing>), typeof(Dictionary<Entity, BoardStanding>),
            typeof(Dictionary<Entity, BladeText>), typeof(Dictionary<Entity, BoardRows>), typeof(Dictionary<Entity, int>),
            typeof(Dictionary<Entity, uint>), typeof(Dictionary<string, PrefabInfo>), typeof(Dictionary<long, List<int>>),
            typeof(Dictionary<int, string>), typeof(Dictionary<Entity, (string, float)>), typeof(List<SignSpot>), typeof(List<Pending>),
            typeof(List<SignPart>), typeof(List<SignLift>), typeof(List<SignObstacle>), typeof(List<SignTrail>), typeof(List<float2>),
            typeof(List<float4>), typeof(List<ulong>), typeof(List<Entity>), typeof(HashSet<int>),
        };

        /// <summary>Once per process, at the first Game-mode load: the compile on a worker thread.</summary>
        private static void StartWarm()
        {
            if (s_WarmStarted)
                return;
            s_WarmStarted = true;
            Task.Run(() =>
            {
                long t0 = Stopwatch.GetTimestamp();
                int n = 0, failed = 0;
                try
                {
                    const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                    var queue = new Queue<Type>(WarmTypes);
                    while (queue.Count > 0)
                    {
                        Type t = queue.Dequeue();
                        if (t.ContainsGenericParameters)
                            continue;
                        foreach (MethodInfo m in t.GetMethods(own))
                            if (!m.IsAbstract && !m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                        foreach (Type nested in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                            queue.Enqueue(nested);
                    }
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
                                MethodInfo closed;
                                try { closed = def.MakeGenericMethod(ct); }
                                catch (ArgumentException) { continue; }   // a constraint the type does not meet (another overload takes it)
                                WarmCompile(closed, ref n, ref failed);
                            }
                        }
                    foreach (Type c in WarmCollections)
                        foreach (MethodInfo m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                            if (!m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                    s_WarmText = FormattableString.Invariant(
                        $"{n} method(s) compiled on a worker thread at the first load, {failed} refused, {(Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency:F1} ms");
                }
                catch (Exception e)
                {
                    s_WarmText = $"stopped after {n} method(s): {e.GetType().Name}: {e.Message} (the first plan pays its first-use cost)";
                }
            });
        }

        private static void WarmCompile(MethodInfo m, ref int n, ref int failed)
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

        /// <summary>The [warm] line, once, when the compile finished (called at a plan's apply).</summary>
        private static void LogWarm()
        {
            string text = s_WarmText;
            if (text == null)
                return;
            s_WarmText = null;
            Mod.Log.Info($"TrailSigns [warm]: {text}");
        }
    }
}
