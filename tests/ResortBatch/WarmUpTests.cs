// WU-1..WU-8 (T349): SkiWarmUp's call-tree walk (mod/SkiResortMod/Systems/SkiWarmUp.cs) over fixture types. The walk runs in the game on
// Mono; here on .NET 8, so the tests check WHAT is compiled (the walk), not how long Mono takes. The fixture mirrors the T338 gap: a
// private callee in another class, a lambda in a non-root class, the private methods of a Dictionary closed over a struct key (the
// sign system's Dictionary<Entity, X>), a call chain for the depth cap. WU-9 (r101): WarmWalk, the one way a system uses the walk.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class WarmUpTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Tokens();
            Closure();
            Collections();
            DepthCap();
            MethodCap();
            Refused();
            RealCompile();
            Scope();
            Walks();
            NewWalks();
            s_Check = null;
        }

        /// <summary>WU-9: WarmWalk. The line waits for the walk and a first use, names each first use once with its state, and is taken
        /// once; State reads pending, late (a use came first) or ready; Start runs the walk on a worker.</summary>
        private static void Walks()
        {
            var w = new WarmWalk("Fix [warm]: the fixture's call tree", typeof(WarmFixRoot));
            Check(w.State == "pending" && !w.Done && w.TakeLine() == null, "WU-9", "before the walk: pending, no line");
            w.Note("pass");
            Check(w.TakeLine() == null && w.State == "pending", "WU-9", "a use before the walk is done: still no line");
            w.Walk();
            w.Note("pass");
            w.Note("end");
            string line = w.TakeLine() ?? "";
            Check(line.StartsWith("Fix [warm]: the fixture's call tree: ", StringComparison.Ordinal) && line.Contains(" method(s) compiled (") &&
                  line.EndsWith("; NOT ready at the first pass (it paid part of the first-use compile); ready at the first end", StringComparison.Ordinal),
                  "WU-9", "one line: the walk's numbers and each first use once: " + line);
            Check(w.Done && w.State == "late" && w.Text != null && line.Contains(w.Text), "WU-9", $"a use before the walk reads late ({w.State})");
            w.Note("later");
            Check(w.TakeLine() == null, "WU-9", "the line is taken once; a later first use writes nothing (the walk was done)");
            var s = new WarmWalk("Fix [warm]: started", typeof(WarmFixRoot));
            s.Start();
            s.Start();
            Check(SpinWait.SpinUntil(() => s.Done, 10000), "WU-9", "Start runs the walk on a worker (done within 10 s)");
            s.Note("pass");
            string ready = s.TakeLine() ?? "";
            Check(s.State == "ready" && ready.EndsWith("; ready at the first pass", StringComparison.Ordinal) && !ready.Contains("stopped"), "WU-9",
                  "a use after the walk reads ready: " + ready);
        }

        /// <summary>WU-8: outside our assembly, only generic instantiations of the listed assemblies are compiled (Mono can run a class
        /// constructor while it compiles: SkiWarmUp header). A non-generic engine method and an unlisted assembly's code are left alone.</summary>
        private static void Scope()
        {
            SkiWarmUp.Result r = Walk();
            Check(!r.Order.Any(m => m.DeclaringType == typeof(Math)), "WU-8", "a non-generic BCL method (Math.Max) is not compiled");
            Check(r.Order.All(m => m.Module.Assembly == typeof(WarmFixRoot).Assembly || SkiWarmUp.IsInstantiation(m)), "WU-8",
                  "everything outside our assembly is a generic instantiation");
            Check(r.Skipped > 0, "WU-8", $"the calls left alone are counted ({r.Skipped})");
            SkiWarmUp.Result closed = Walk(new SkiWarmUp.Options { ExternalAssemblies = new HashSet<string>() });
            Check(!closed.Order.Any(m => m.DeclaringType == typeof(Dictionary<WarmFixKey, string>)), "WU-8",
                  "with no listed assembly, no Dictionary method is compiled");
            Check(Has(closed, typeof(WarmFixHelper), "Deep"), "WU-8", "our own call tree is still compiled");
            Check(new SkiWarmUp.Options().ExternalAssemblies.All(n => !n.StartsWith("UnityEngine", StringComparison.Ordinal) && n != "Game"),
                  "WU-8", "UnityEngine.* and Game are never listed");
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        private static SkiWarmUp.Result Walk(SkiWarmUp.Options o = null, Func<MethodBase, bool> compile = null) =>
            SkiWarmUp.Run(new[] { typeof(WarmFixRoot) }, null, o, compile ?? (m => true), keepOrder: true);

        private static bool Has(SkiWarmUp.Result r, Type t, string name) =>
            r.Order.Any(m => m.DeclaringType == t && m.Name == name);

        /// <summary>WU-1: the IL decoder finds the call token of a direct call.</summary>
        private static void Tokens()
        {
            MethodInfo run = typeof(WarmFixRoot).GetMethod(nameof(WarmFixRoot.Run));
            byte[] il = run.GetMethodBody().GetILAsByteArray();
            var callees = SkiWarmUp.CallTokens(il).Select(t => run.Module.ResolveMethod(t)).ToList();
            Check(callees.Any(m => m.DeclaringType == typeof(WarmFixHelper) && m.Name == nameof(WarmFixHelper.Twice)), "WU-1",
                  "the decoder finds Run's call to WarmFixHelper.Twice");
            Check(callees.Count >= 3, "WU-1", $"Run makes at least 3 calls (found {callees.Count})");
        }

        /// <summary>WU-2: the walk follows calls out of the root types: a private method two levels down, a lambda (ldftn) in a non-root
        /// class, a constructor (newobj).</summary>
        private static void Closure()
        {
            SkiWarmUp.Result r = Walk();
            Check(r.Stopped == null, "WU-2", $"the walk does not stop ({r.Stopped})");
            Check(Has(r, typeof(WarmFixHelper), nameof(WarmFixHelper.Twice)), "WU-2", "a called method of another class is compiled");
            Check(Has(r, typeof(WarmFixHelper), "Deep"), "WU-2", "its private callee is compiled (T338 compiled listed methods only)");
            Check(r.Order.Any(m => m.DeclaringType != null && m.DeclaringType.DeclaringType == typeof(WarmFixLambda) && m.Name.Contains("Use")),
                  "WU-2", "the lambda body of a non-root class is compiled (ldftn)");
            Check(r.Order.Any(m => m is ConstructorInfo && m.DeclaringType == typeof(WarmFixBox)), "WU-2", "a constructor called by newobj is compiled");
            Check(Has(r, typeof(WarmFixRoot), "Hidden"), "WU-2", "a private method of a root type is compiled");
            Check(r.Ours > 0 && r.Compiled == r.Order.Count, "WU-2", $"the counts add up (ours {r.Ours}, compiled {r.Compiled}, listed {r.Order.Count})");
        }

        /// <summary>WU-3: the private methods of a generic collection closed over a struct key (Dictionary.set_Item's insert / resize) are
        /// compiled. T338's list compiled only the public methods.</summary>
        private static void Collections()
        {
            SkiWarmUp.Result r = Walk();
            Type dict = typeof(Dictionary<WarmFixKey, string>);
            var mine = r.Order.Where(m => m.DeclaringType == dict).ToList();
            Check(mine.Any(m => m.Name == "set_Item"), "WU-3", "Dictionary<WarmFixKey, string>.set_Item is compiled");
            Check(mine.Any(m => !m.IsPublic), "WU-3", "a private method of Dictionary<WarmFixKey, string> is compiled: " +
                  string.Join(", ", mine.Where(m => !m.IsPublic).Select(m => m.Name).Take(6)));
            Check(r.Instantiations > 0, "WU-3", $"generic instantiations are counted ({r.Instantiations})");
            Check(r.Order.All(m => !m.ContainsGenericParameters), "WU-3", "no open generic method is compiled");
        }

        /// <summary>WU-4: MaxDepth: the chain L1..L6 (L1 at level 1 from the root) is compiled to the cap level and no further.</summary>
        private static void DepthCap()
        {
            SkiWarmUp.Result r = Walk(new SkiWarmUp.Options { MaxDepth = 3 });
            Check(Has(r, typeof(WarmFixChain), "L3"), "WU-4", "L3 (level 3) is compiled at MaxDepth 3");
            Check(!Has(r, typeof(WarmFixChain), "L4"), "WU-4", "L4 (level 4) is not compiled at MaxDepth 3");
            SkiWarmUp.Result deep = Walk(new SkiWarmUp.Options { MaxDepth = 8 });
            Check(Has(deep, typeof(WarmFixChain), "L6"), "WU-4", "L6 is compiled at MaxDepth 8");
        }

        /// <summary>WU-5: MaxMethods stops the walk and counts the rest as capped.</summary>
        private static void MethodCap()
        {
            SkiWarmUp.Result r = Walk(new SkiWarmUp.Options { MaxMethods = 5 });
            Check(r.Compiled == 5, "WU-5", $"5 methods compiled at MaxMethods 5 (got {r.Compiled})");
            Check(r.Capped > 0, "WU-5", $"the rest is counted as capped ({r.Capped})");
            Check(r.Text().Contains("over the cap"), "WU-5", "the line names the cap");
        }

        /// <summary>WU-6: a compile that throws is a refusal, never an exception; abstract and open generic methods are skipped.</summary>
        private static void Refused()
        {
            SkiWarmUp.Result r = SkiWarmUp.Run(new[] { typeof(WarmFixRoot), typeof(WarmFixAbstract), typeof(WarmFixOpen<>) }, null, null,
                                               m => m.Name == "Deep" ? throw new InvalidOperationException("no") : true, keepOrder: true);
            Check(r.Stopped == null, "WU-6", "a throwing compile does not stop the walk");
            Check(r.Refused >= 1, "WU-6", $"the throwing compile is counted as refused ({r.Refused})");
            Check(!r.Order.Any(m => m.IsAbstract), "WU-6", "no abstract method is compiled");
            Check(!r.Order.Any(m => m.DeclaringType != null && m.DeclaringType.IsGenericTypeDefinition), "WU-6", "an open generic type is skipped");
            SkiWarmUp.Result none = SkiWarmUp.Run(null, null);
            Check(none.Stopped == null && none.Compiled == 0, "WU-6", "no roots: nothing compiled, no stop");
        }

        /// <summary>WU-10: the placer's and the attractiveness recompute's walks. The pure roots linked here walk to the end (a stopped
        /// walk would leave the first plan and the first recompute cold); each system starts its walk at the Game-mode preload, notes its
        /// first uses and writes its line after the timer.</summary>
        private static void NewWalks()
        {
            SkiWarmUp.Result r = SkiWarmUp.Run(new[] { typeof(LiftServedRule), typeof(SkiResortScore), typeof(RunPropPlacerRules), typeof(RunPropDensityRules) }, null);
            Check(r.Stopped == null && r.Compiled > 100, "WU-10", $"the pure roots of both walks compile to the end ({r.Text()})");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  WU-10 [cost] pure roots on .NET 8: {0}", r.Text()));
            const string Dir = "mod/SkiResortMod/Systems/";
            if (!Check(System.IO.File.Exists(Dir + "SkiRunPropSystem.Placer.cs"), "WU-10", "the sources are found from " + System.IO.Directory.GetCurrentDirectory()))
                return;
            string placer = System.IO.File.ReadAllText(Dir + "SkiRunPropSystem.Placer.cs").Replace("\r\n", "\n");
            string attr = System.IO.File.ReadAllText(Dir + "SkiResortAttractivenessSystem.cs").Replace("\r\n", "\n");
            Check(placer.Contains("new WarmWalk(\"Props [warm]: the placer's call tree\",") &&
                  placer.Contains("typeof(SkiRunPropSystem), typeof(RunPropPlacerRules), typeof(TrailPropRules), typeof(TrailSurfaceHits)") &&
                  attr.Contains("new WarmWalk(\"Attractiveness [warm]: the recompute's call tree\",") &&
                  attr.Contains("typeof(SkiResortAttractivenessSystem), typeof(SkiResortScore), typeof(LiftServedRule)"), "WU-10",
                  "the placer and the recompute walks root on the whole system and its rules");
            Check(System.Text.RegularExpressions.Regex.IsMatch(placer, @"if \(mode == GameMode\.Game\)\s*s_Warm\.Start\(\);") &&
                  System.Text.RegularExpressions.Regex.IsMatch(attr, @"if \(mode == GameMode\.Game\)\s*s_Warm\.Start\(\);"), "WU-10",
                  "both walks start at the Game-mode preload");
            int planTimer = placer.IndexOf("long p0 = Stopwatch.GetTimestamp();", StringComparison.Ordinal);
            int step = placer.IndexOf("StepQueue(t0);", StringComparison.Ordinal);
            int recTimer = attr.IndexOf("long t0 = System.Diagnostics.Stopwatch.GetTimestamp();\n            m_Recomputes++;", StringComparison.Ordinal);
            int recCall = attr.IndexOf("Recompute(reason, structural);", StringComparison.Ordinal);
            int np = placer.IndexOf("s_Warm.Note(\"plan\");", StringComparison.Ordinal);
            int nr = attr.IndexOf("s_Warm.Note(\"recompute\");", StringComparison.Ordinal);
            Check(np > 0 && np < planTimer && placer.Contains("s_Warm.Note(\"create or delete\");") &&
                  placer.IndexOf("s_Warm.Flush();", StringComparison.Ordinal) > step &&
                  nr > 0 && nr < recTimer && attr.IndexOf("s_Warm.Flush();", StringComparison.Ordinal) > recCall, "WU-10",
                  "each walk notes its first uses and writes its line after the timed work");
        }

        /// <summary>WU-7: the real compile (PrepareMethod + GetFunctionPointer) on this runtime: the fixture compiles with no stop. Report
        /// line: the walk's own numbers.</summary>
        private static void RealCompile()
        {
            SkiWarmUp.Result r = SkiWarmUp.Run(new[] { typeof(WarmFixRoot) }, null);
            Check(r.Stopped == null, "WU-7", $"the real compile walk does not stop ({r.Stopped})");
            Check(r.Compiled > 10, "WU-7", $"the real compile compiles the fixture tree ({r.Compiled})");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  WU-7 [cost] fixture walk on .NET 8: {0}", r.Text()));
            Check(new WarmFixRoot().Run(3) == 4 + 6 + 3 + 1, "WU-7", "the compiled fixture still runs right");
        }
    }

    public struct WarmFixKey : IEquatable<WarmFixKey>
    {
        public int V;
        public bool Equals(WarmFixKey o) => V == o.V;
        public override bool Equals(object o) => o is WarmFixKey k && Equals(k);
        public override int GetHashCode() => V;
    }

    public sealed class WarmFixRoot
    {
        private readonly Dictionary<WarmFixKey, string> m_Map = new Dictionary<WarmFixKey, string>();

        public int Run(int n)
        {
            m_Map[new WarmFixKey { V = n }] = "x";
            var box = new WarmFixBox(n);
            return WarmFixHelper.Twice(n) + WarmFixChain.L1(n) + Hidden(box) + WarmFixLambda.Use(n);
        }

        private static int Hidden(WarmFixBox b) => b.Value;
    }

    public sealed class WarmFixBox
    {
        public readonly int Value;
        public WarmFixBox(int v) { Value = v; }
    }

    public static class WarmFixHelper
    {
        public static int Twice(int n) => Math.Max(Deep(n), 0) * 2;
        private static int Deep(int n) => n;
    }

    public static class WarmFixLambda
    {
        public static int Use(int n)
        {
            Func<int, int> f = x => x - 2;
            return f(n);
        }
    }

    public static class WarmFixChain
    {
        public static int L1(int n) => L2(n);
        public static int L2(int n) => L3(n);
        public static int L3(int n) => L4(n);
        public static int L4(int n) => L5(n);
        public static int L5(int n) => L6(n);
        public static int L6(int n) => n + 1;
    }

    public abstract class WarmFixAbstract
    {
        public abstract int Value();
        public int Twice() => Value() * 2;
    }

    public sealed class WarmFixOpen<T>
    {
        public T Item;
        public T Get() => Item;
    }
}
