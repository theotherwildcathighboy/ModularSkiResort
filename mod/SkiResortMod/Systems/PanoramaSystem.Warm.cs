// PanoramaSystem.Warm (P3a, test slot 2 G: the first panorama build of a game process scheduled 10-11 ms on the main thread, every later
// build 0.04-0.12 ms). Two causes, two fixes:
//   1. One-time work in the schedule frame: the texture and its live:// name (once per process), the prefab read (once per load) and
//      the buffers (once per shown panorama). Schedule now gives each its own frame before the schedule frame (PrepStep), and the lodge
//      kinds come from the catalog's sets instead of a name scan over every building prefab.
//   2. Mono's first-use compile of the schedule path: the system's own methods, the generic job Schedule calls closed over our job
//      structs, the component lookups and the native containers closed over our records (value-type instantiations each compile their
//      own code). They are compiled here on a worker thread at the first Game-mode load (the TrailSignSystem.Warm and
//      SkiRiderSystem.Warm idiom: RuntimeHelpers.PrepareMethod + GetFunctionPointer). Nothing runs, nothing is written, only code is
//      compiled. One [warm] line with the first build's [cost] line.
//   3. T346: the picture export's whole call tree (SkiWarmUp, the T349 walk: callees, lambdas and the generic collections too): the
//      export steps, the band's rules (PosterRules), the PNG writer and the hub's order builder (SkiResortHubUISystem.TrailMapExport),
//      so the first "Save as picture" of a process pays no first-use compile on a game frame. Same worker, after the list above.
//   4. r9 (export hitch): the export threads' path too (Run closed over the jobs they run, the thread and crew methods, the native
//      source and sink of the PNG writer). The threads compile what is left on their own time, never on a game frame.
//   5. r10 (test slot 4 I: the first export of a game ran its probe, row passes and lettering as managed code, every later one Burst):
//      after the compile, each job type the export threads Run is Run once with nothing to do, off the main thread, until all of them
//      run Burst-compiled (PanoramaSystem.Export StartWarmRuns). The export's [cost] line carries the result ("warm: ...").

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class PanoramaSystem
    {
        private static bool s_WarmStarted;
        private static volatile string s_WarmText;

        /// <summary>The IJob structs (IJobExtensions.Schedule), the IJobParallelFor structs, the defer job with its list's record.</summary>
        private static readonly Type[] WarmJobs = { typeof(StampJob), typeof(SnapshotJob), typeof(PrepareJob), typeof(StepJob), typeof(LetterJob) };
        private static readonly Type[] WarmParallelJobs = { typeof(HeightsJob), typeof(RasterJob), typeof(RowsJob), typeof(FilterJob) };
        /// <summary>r9: the jobs the export threads Run (IJobExtensions.Run).</summary>
        private static readonly Type[] WarmRunJobs = { typeof(XProbeJob), typeof(PrepareJob), typeof(StepJob), typeof(XRowsJob), typeof(LetterJob) };

        /// <summary>The component lookups the snapshot takes (SystemBase.GetComponentLookup closed over each).</summary>
        private static readonly Type[] WarmLookups =
        {
            typeof(Game.Objects.Tree), typeof(Game.Objects.Transform), typeof(PrefabRef), typeof(Game.Buildings.Building), typeof(ObjectGeometryData),
            typeof(Game.Net.Curve), typeof(Game.Net.Road), typeof(RoadData), typeof(NetGeometryData),
        };

        /// <summary>The native containers the main thread makes, fills, views and frees.</summary>
        private static readonly Type[] WarmCollections =
        {
            typeof(NativeList<float>), typeof(NativeList<float2>), typeof(NativeList<float3>), typeof(NativeList<PanoTree>), typeof(NativeList<PanoItem>),
            typeof(NativeList<PanoContent>), typeof(NativeList<PanoTrail>), typeof(NativeList<PanoLift>), typeof(NativeList<PanoBuilding>),
            typeof(NativeList<PanoStation>), typeof(NativeArray<PanoramaState>), typeof(NativeArray<uint>), typeof(NativeArray<long>),
            typeof(NativeParallelHashMap<Entity, PanoTreePrefab>), typeof(NativeParallelHashSet<Entity>), typeof(List<PanoTrail>), typeof(List<PanoLift>),
            typeof(List<float2>),
            typeof(NativeList<int>), typeof(NativeArray<byte>), typeof(NativeArray<int>),   // T346: the picture export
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
                    // the system's own methods and its Input record (not the job structs: their Execute runs under Burst)
                    // T346: the export's main-thread rules (the band's commands, the strings) and its order
                    foreach (Type t in new[] { typeof(PanoramaSystem), typeof(Input), typeof(ExportOrder), typeof(PosterRules) })
                        foreach (MethodInfo m in t.GetMethods(own))
                            if (!m.IsAbstract && !m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                    foreach (Type t in new[] { typeof(PanoLF), typeof(PanoLC), typeof(PanoAF), typeof(PanoAC), typeof(PanoLI<PanoTrail>), typeof(PanoAI<PanoTrail>) })
                        foreach (MethodInfo m in t.GetMethods(own))
                            if (!m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                    // the generic schedule calls, closed over our jobs
                    foreach (MethodInfo def in typeof(IJobExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (def.Name == "Schedule" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 1)
                            foreach (Type j in WarmJobs)
                                WarmClose(def, new[] { j }, ref n, ref failed);
                    foreach (MethodInfo def in typeof(IJobExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (def.Name == "Run" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 1)
                            foreach (Type j in WarmRunJobs)
                                WarmClose(def, new[] { j }, ref n, ref failed);
                    foreach (MethodInfo def in typeof(IJobParallelForExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (def.Name == "Schedule" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 1)
                            foreach (Type j in WarmParallelJobs)
                                WarmClose(def, new[] { j }, ref n, ref failed);
                    foreach (MethodInfo def in typeof(IJobParallelForDeferExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (def.Name == "Schedule" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 2)
                            WarmClose(def, new[] { typeof(SuppressJob), typeof(PanoTree) }, ref n, ref failed);
                    foreach (MethodInfo def in typeof(SystemBase).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        if (def.Name == "GetComponentLookup" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 1)
                            foreach (Type c in WarmLookups)
                                WarmClose(def, new[] { c }, ref n, ref failed);
                    foreach (Type c in WarmCollections)
                        foreach (MethodInfo m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                            if (!m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                    string listed = FormattableString.Invariant(
                        $"{n} method(s) compiled on a worker thread at the first load, {failed} refused, {(Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency:F1} ms");
                    SkiWarmUp.Result x = SkiWarmUp.Run(ExportWarmTypes, ExportWarmRoots());
                    s_WarmText = listed + "; the picture export's call tree: " + x.Text();
                }
                catch (Exception e)
                {
                    s_WarmText = $"stopped after {n} method(s): {e.GetType().Name}: {e.Message} (the first build pays its first-use cost)";
                }
                // r10: then the export's job types Run once off the main thread, until they run Burst-compiled (its own BelowNormal thread;
                // the export's [cost] line says what it saw)
                StartWarmRuns();
            });
        }

        /// <summary>T346: the export's own types (every method is a root of the walk).</summary>
        private static readonly Type[] ExportWarmTypes =
        {
            typeof(ExportOrder), typeof(PosterRules), typeof(PosterRules.Facts), typeof(PosterPng), typeof(PanoramaPlan),
            typeof(XWork), typeof(Crew), typeof(NativeSource), typeof(NativeSink),   // r9: the export threads
        };

        /// <summary>T346: the export's methods of this system and the hub's export trigger path (by name: the walk follows their callees).</summary>
        private static IEnumerable<MethodBase> ExportWarmRoots()
        {
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var names = new HashSet<string>
            {
                "Export", "ExportStep", "RecordFrame", "StepAlloc", "StepFront", "StepSnapshot", "ScheduleTailJobs", "StepPaint", "StepLetter",
                "StepFilter", "ReadLetters", "WriteDone", "CostLine", "FailExport", "CancelExport", "EndExport", "ReadFonts", "ScheduleChain",
                "ScheduleFront", "ScheduleTail", "StartThread", "HandBack", "PaintThread", "BackThread", "RunRows", "ThreadModeText", "ManagedNames",
            };
            var hub = new HashSet<string> { "OnTrailMapExport", "ApplyTrailMapExport", "ExportOrderOf", "FactsOf", "Capitalized", "TrailMapExportChanged" };
            var list = new List<MethodBase>();
            foreach (MethodInfo m in typeof(PanoramaSystem).GetMethods(own))
                if (names.Contains(m.Name) && !m.ContainsGenericParameters)
                    list.Add(m);
            foreach (MethodInfo m in typeof(SkiResortHubUISystem).GetMethods(own))
                if (hub.Contains(m.Name) && !m.ContainsGenericParameters)
                    list.Add(m);
            return list;
        }

        private static void WarmClose(MethodInfo def, Type[] args, ref int n, ref int failed)
        {
            MethodInfo closed;
            try
            {
                closed = def.MakeGenericMethod(args);
            }
            catch (ArgumentException)
            {
                return;   // a constraint the type does not meet (another overload takes it)
            }
            WarmCompile(closed, ref n, ref failed);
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

        /// <summary>The [warm] line, once, when the compile finished (called with a build's [cost] line).</summary>
        private static void LogWarm()
        {
            string text = s_WarmText;
            if (text == null)
                return;
            s_WarmText = null;
            Mod.Log.Info($"{Tag} [warm]: {text}");
        }

        // ---- the one-time parts, one frame each ------------------------------------------------------------------------------------------

        /// <summary>Main-thread ms of the one-time parts of the next build (texture, prefabs, buffers), each paid on its own frame before
        /// the schedule frame; logged with that build's [cost] line, then reset.</summary>
        private double m_PrepTextureMs, m_PrepPrefabsMs, m_PrepBuffersMs;

        /// <summary>One one-time part per frame. True when the schedule may run in this frame (nothing left to prepare).</summary>
        private bool PrepStep()
        {
            long t0 = Stopwatch.GetTimestamp();
            if (m_Texture == null || !m_Bound)
            {
                EnsureTexture();
                m_PrepTextureMs = Ms(Stopwatch.GetTimestamp() - t0);
                return false;
            }
            if (!m_PrefabsRead)
            {
                ReadPrefabs();
                m_PrepPrefabsMs = Ms(Stopwatch.GetTimestamp() - t0);
                return false;
            }
            if (!m_Allocated)
            {
                Allocate();
                m_PrepBuffersMs = Ms(Stopwatch.GetTimestamp() - t0);
                return false;
            }
            return true;
        }

        /// <summary>The [cost] line's one-time parts ("" when none ran for this build).</summary>
        private string PrepText()
        {
            if (m_PrepTextureMs == 0.0 && m_PrepPrefabsMs == 0.0 && m_PrepBuffersMs == 0.0)
                return "";
            string s = FormattableString.Invariant(
                $"; one-time parts on earlier frames: texture {m_PrepTextureMs:F2} ms, prefabs {m_PrepPrefabsMs:F2} ms, buffers {m_PrepBuffersMs:F2} ms");
            m_PrepTextureMs = m_PrepPrefabsMs = m_PrepBuffersMs = 0.0;
            return s;
        }
    }
}
