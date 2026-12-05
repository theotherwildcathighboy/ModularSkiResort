// SkiWarmUp (T349, TEST-SLOT-2-REPORT FAIL 1 and 2): compiles the whole call tree of a code path on a worker thread, so the first game
// frame that runs the path does not pay Mono's first-use compile.
// Why: T338's sign warm compiled the listed methods only (RuntimeHelpers.PrepareMethod + GetFunctionPointer: one method each, never its
// callees). Mono compiles a callee at its first call. The private methods of the generic collections (Dictionary<Entity, X>.TryInsert /
// FindEntry / Resize, List<SignSpot>.Enumerator), the EntityManager and ComponentLookup generics closed over our component types, and
// the other systems' methods the path calls stayed cold. Slot 2 (2026-12-04): the sign apply, with no ECS call in it, took 3.00 ms on the
// first load of the process and 0.03 ms on the next load (the same 300 spots); the stats rebuild took 44.85 ms on the first load, 8.84 ms
// on the next; its problems step took 2.61 ms, then 0.01 ms. Only a per-process cost explains a step that is 100x slower once per process.
// What: from the root types (every method and constructor, nested and compiler-made types included), the IL of each compiled method is
// read and every method it calls (call, callvirt, newobj, ldftn, ldvirtftn) is queued: our own assembly to MaxDepth levels, and a generic
// instantiation in one of the ExternalAssemblies (the BCL collections, Unity.Collections, Unity.Entities, Unity.Mathematics) to
// MaxExternalDepth levels. Nothing else outside our assembly is compiled: a non-generic game or engine method is compiled already
// (the game runs it), and the walk must not start a class constructor of the game or the engine on this thread.
// Threads: Mono's JIT can run a beforefieldinit class constructor while it compiles a method that reads the class's statics (the
// run-cctors JIT flag; from the Mono source as remembered, unverified on the game's runtime, so assumed). So the walk compiles only code
// whose class constructors are thread-safe: ours (pure: arrays, names, no engine call; audited for T349) and the generic instantiations of
// the listed assemblies (the BCL; Unity's SharedStatic-based statics, made for any thread). Never add UnityEngine.* or Game to
// ExternalAssemblies. Nothing runs: only code is compiled. Caps: MaxMethods and MaxMs.
// Pure: System and System.Reflection only (ResortBatch WU-1..WU-8 walk fixture types with it).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace SkiResortMod.Systems
{
    public static class SkiWarmUp
    {
        /// <summary>The walk's limits.</summary>
        public sealed class Options
        {
            /// <summary>Call levels followed inside the roots' assembly (the roots are level 0).</summary>
            public int MaxDepth = 5;
            /// <summary>Call levels followed inside a generic instantiation of another assembly.</summary>
            public int MaxExternalDepth = 4;
            /// <summary>The walk stops after this many methods compiled (counted as capped).</summary>
            public int MaxMethods = 8000;
            /// <summary>The walk stops after this much wall time.</summary>
            public double MaxMs = 4000.0;
            /// <summary>Assemblies (simple names) whose generic instantiations are compiled and followed (file header: thread-safe class
            /// constructors only). The .NET 8 names are here for the test host.</summary>
            public HashSet<string> ExternalAssemblies = new HashSet<string>
            {
                "mscorlib", "netstandard", "System", "System.Core", "System.Private.CoreLib", "System.Collections", "System.Linq", "System.Runtime",
                "Unity.Collections", "Unity.Entities", "Unity.Mathematics",
            };
        }

        /// <summary>The walk's numbers (the [warm] lines).</summary>
        public sealed class Result
        {
            public int Compiled, Ours, Instantiations, Refused, Capped, Calls, Skipped;
            public double Ms;
            public string Stopped;
            /// <summary>Every method compiled, in order (only when asked: tests).</summary>
            public List<MethodBase> Order;

            public string Text() => Stopped != null
                ? $"stopped after {Compiled} method(s): {Stopped}"
                : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} method(s) compiled ({1} of ours, {2} generic instantiation(s)), {3} refused, {4} over the cap, {5} engine call site(s) left alone, {6:F1} ms",
                    Compiled, Ours, Instantiations, Refused, Capped, Skipped, Ms);
        }

        private struct Item
        {
            public MethodBase Method;
            public int Depth;          // levels inside the roots' assembly
            public int External;       // levels inside a generic instantiation elsewhere; -1 = compile only
        }

        private static OpCode[] s_One, s_Two;

        /// <summary>Compiles the roots' call tree. <paramref name="compile"/> null = Compile (PrepareMethod + GetFunctionPointer). Never
        /// throws: a stop is in Result.Stopped.</summary>
        public static Result Run(IEnumerable<Type> roots, IEnumerable<MethodBase> extraRoots, Options options = null,
                                 Func<MethodBase, bool> compile = null, bool keepOrder = false)
        {
            options = options ?? new Options();
            compile = compile ?? Compile;
            var result = new Result { Order = keepOrder ? new List<MethodBase>() : null };
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                Tables();
                var home = new HashSet<Assembly>();
                var queue = new Queue<Item>();
                var seen = new HashSet<MethodBase>(MethodKey.Instance);
                var types = new Queue<Type>();
                if (roots != null)
                    foreach (Type t in roots)
                        if (t != null)
                        {
                            types.Enqueue(t);
                            home.Add(t.Assembly);
                        }
                const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                var typesSeen = new HashSet<Type>();
                while (types.Count > 0)
                {
                    Type t = types.Dequeue();
                    if (!typesSeen.Add(t) || t.ContainsGenericParameters)
                        continue;
                    foreach (MethodInfo m in t.GetMethods(own))
                        Enqueue(queue, seen, m, 0, -1, true);
                    foreach (ConstructorInfo c in t.GetConstructors(own))
                        if (!c.IsStatic)
                            Enqueue(queue, seen, c, 0, -1, true);
                    foreach (Type nested in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                        types.Enqueue(nested);
                }
                if (extraRoots != null)
                    foreach (MethodBase m in extraRoots)
                    {
                        if (m == null)
                            continue;
                        if (home.Contains(m.Module.Assembly))
                            Enqueue(queue, seen, m, 0, -1, true);
                        else if (IsInstantiation(m) && options.ExternalAssemblies.Contains(m.Module.Assembly.GetName().Name))
                            Enqueue(queue, seen, m, 0, 0, true);
                        else
                            result.Skipped++;
                    }
                while (queue.Count > 0)
                {
                    Item it = queue.Dequeue();
                    if (result.Compiled >= options.MaxMethods ||
                        (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency > options.MaxMs)
                    {
                        result.Capped += queue.Count + 1;
                        break;
                    }
                    MethodBase m = it.Method;
                    MethodBody body;
                    try
                    {
                        body = m.GetMethodBody();
                    }
                    catch (Exception)
                    {
                        body = null;
                    }
                    if (body == null)
                        continue;   // abstract, extern, an icall or a runtime-made method: nothing to compile here
                    bool ok;
                    try
                    {
                        ok = compile(m);
                    }
                    catch (Exception)
                    {
                        ok = false;
                    }
                    if (!ok)
                    {
                        result.Refused++;
                        continue;
                    }
                    result.Compiled++;
                    result.Order?.Add(m);
                    bool ours = home.Contains(m.Module.Assembly);
                    if (ours)
                        result.Ours++;
                    else
                        result.Instantiations++;
                    bool follow = ours ? it.Depth < options.MaxDepth : it.External >= 0 && it.External < options.MaxExternalDepth;
                    if (!follow)
                        continue;
                    byte[] il;
                    try
                    {
                        il = body.GetILAsByteArray();
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    Type[] typeArgs = m.DeclaringType != null && m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null;
                    Type[] methodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
                    foreach (int token in CallTokens(il))
                    {
                        MethodBase callee;
                        try
                        {
                            callee = m.Module.ResolveMethod(token, typeArgs, methodArgs);
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        if (callee == null)
                            continue;
                        result.Calls++;
                        if (home.Contains(callee.Module.Assembly))
                            Enqueue(queue, seen, callee, ours ? it.Depth + 1 : options.MaxDepth, -1, false);
                        else if (IsInstantiation(callee) && options.ExternalAssemblies.Contains(callee.Module.Assembly.GetName().Name))
                            Enqueue(queue, seen, callee, it.Depth, ours ? 0 : it.External + 1, false);
                        else
                            result.Skipped++;   // a game or engine method: compiled by the game already, or its class constructor is not ours to run
                    }
                }
            }
            catch (Exception e)
            {
                result.Stopped = $"{e.GetType().Name}: {e.Message}";
            }
            result.Ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return result;
        }

        private static void Enqueue(Queue<Item> queue, HashSet<MethodBase> seen, MethodBase m, int depth, int external, bool root)
        {
            if (m.IsAbstract || m.ContainsGenericParameters || (m.DeclaringType != null && m.DeclaringType.ContainsGenericParameters))
                return;
            if (m is ConstructorInfo c && c.IsStatic)
                return;   // a class constructor is never called from IL; compiling it would not run it either
            if (!seen.Add(m))
                return;
            queue.Enqueue(new Item { Method = m, Depth = depth, External = external });
        }

        /// <summary>A method of a constructed generic type, or a closed generic method: its code is made for these type arguments.</summary>
        public static bool IsInstantiation(MethodBase m) =>
            m.IsGenericMethod || (m.DeclaringType != null && m.DeclaringType.IsGenericType && !m.DeclaringType.IsGenericTypeDefinition);

        /// <summary>The default compile: PrepareMethod (with the declaring type's instantiation) + GetFunctionPointer. Mono compiles in
        /// the second call (the SkiRiderSystem.Warm idiom, field-proven).</summary>
        public static bool Compile(MethodBase m)
        {
            RuntimeMethodHandle h = m.MethodHandle;
            Type d = m.DeclaringType;
            if (d != null && d.IsGenericType)
            {
                Type[] args = d.GetGenericArguments();
                var handles = new RuntimeTypeHandle[args.Length];
                for (int i = 0; i < args.Length; i++)
                    handles[i] = args[i].TypeHandle;
                RuntimeHelpers.PrepareMethod(h, handles);
            }
            else
                RuntimeHelpers.PrepareMethod(h);
            h.GetFunctionPointer();
            return true;
        }

        /// <summary>The method tokens of a method body's call-like instructions (InlineMethod operands). A body that does not decode
        /// stops the list where it fails.</summary>
        public static IEnumerable<int> CallTokens(byte[] il)
        {
            Tables();
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length)
                        yield break;
                    op = s_Two[il[i + 1]];
                    i += 2;
                }
                else
                {
                    op = s_One[il[i]];
                    i += 1;
                }
                if (op.Size == 0)
                    yield break;   // not an opcode: stop rather than misread
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (i + 4 > il.Length)
                            yield break;
                        size = 4 + 4 * BitConverter.ToInt32(il, i);
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (size < 0 || i + size > il.Length)
                    yield break;
                if (op.OperandType == OperandType.InlineMethod)
                    yield return BitConverter.ToInt32(il, i);
                i += size;
            }
        }

        private static void Tables()
        {
            if (s_Two != null)
                return;
            var one = new OpCode[256];
            var two = new OpCode[256];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!(f.GetValue(null) is OpCode op))
                    continue;
                ushort v = unchecked((ushort)op.Value);
                if (op.Size == 1)
                    one[v & 0xFF] = op;
                else
                    two[v & 0xFF] = op;
            }
            s_One = one;
            s_Two = two;
        }

        /// <summary>Methods are the same when their handle and their declaring type are (a reflected copy from a derived type is no
        /// new method).</summary>
        private sealed class MethodKey : IEqualityComparer<MethodBase>
        {
            public static readonly MethodKey Instance = new MethodKey();

            public bool Equals(MethodBase a, MethodBase b)
            {
                if (ReferenceEquals(a, b))
                    return true;
                if (a == null || b == null)
                    return false;
                return a.MethodHandle.Equals(b.MethodHandle) && a.DeclaringType == b.DeclaringType;
            }

            public int GetHashCode(MethodBase m) => m.MethodHandle.GetHashCode() ^ (m.DeclaringType?.GetHashCode() ?? 0);
        }
    }
}
