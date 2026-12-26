// PanoramaSystem.Warm: Mono compiles a method when it first runs, so the first painted map of a game process would be slow on a game frame.
// Everything the main thread runs for a picture or a saved poster is compiled here on a worker thread at the first Game-mode load
// (RuntimeHelpers.PrepareMethod + GetFunctionPointer, and SkiWarmUp's walk of the call tree). Nothing runs, nothing is written.
// The paint threads' path is compiled too; then each job type they Run is Run once with nothing to do, off the main thread, until all of
// them run Burst-compiled (PanoramaSystem.Paint StartWarmRuns): the first picture would be painted by managed code otherwise.
// One [warm] line with the first picture's [cost] line.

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

        /// <summary>The IJob structs (IJobExtensions.Schedule), the IJobParallelFor structs.</summary>
        private static readonly Type[] WarmJobs = { typeof(StampJob), typeof(SnapshotJob) };
        private static readonly Type[] WarmParallelJobs = { typeof(HeightsJob) };
        /// <summary>The jobs the paint threads Run (IJobExtensions.Run).</summary>
        private static readonly Type[] WarmRunJobs =
        {
            typeof(XProbeJob), typeof(PrepareJob), typeof(StepJob), typeof(XRowsJob), typeof(SplitJob),
            typeof(PrintJob), typeof(LetterJob),
        };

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
            typeof(NativeParallelHashMap<Entity, PanoTreePrefab>), typeof(NativeParallelHashMap<Entity, int>), typeof(NativeParallelHashSet<Entity>), typeof(List<PanoTrail>), typeof(List<PanoLift>),
            typeof(List<float2>),
            typeof(NativeList<int>), typeof(NativeArray<byte>), typeof(NativeArray<int>),   // the paint threads'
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
                    // the main-thread rules (the band's commands, the strings, the areas) and the poster's order
                    foreach (Type t in new[] { typeof(PanoramaSystem), typeof(Input), typeof(ExportOrder), typeof(PosterRules), typeof(PrintSheet), typeof(PanoramaAreaMap), typeof(PanoramaAreaEdits), typeof(PanoramaStyle) })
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
                    foreach (MethodInfo def in typeof(SystemBase).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        if (def.Name == "GetComponentLookup" && def.IsGenericMethodDefinition && def.GetGenericArguments().Length == 1)
                            foreach (Type c in WarmLookups)
                                WarmClose(def, new[] { c }, ref n, ref failed);
                    foreach (Type c in WarmCollections)
                        foreach (MethodInfo m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                            if (!m.ContainsGenericParameters)
                                WarmCompile(m, ref n, ref failed);
                    string listed = FormattableString.Invariant(
                        $"{n} method(s) compiled on a worker thread at the first load, {failed} refused, {SkiFrameCost.Ms(t0):F1} ms");
                    SkiWarmUp.Result x = SkiWarmUp.Run(ExportWarmTypes, ExportWarmRoots());
                    s_WarmText = listed + "; the pictures' call tree: " + x.Text();
                }
                catch (Exception e)
                {
                    s_WarmText = $"stopped after {n} method(s): {e.GetType().Name}: {e.Message} (the first picture pays its first-use cost)";
                }
                // then the paint threads' job types Run once off the main thread, until they run Burst-compiled (its own BelowNormal thread;
                // a picture's [cost] line says what it saw)
                StartWarmRuns();
            });
        }

        /// <summary>The pictures' own types (every method is a root of the walk).</summary>
        private static readonly Type[] ExportWarmTypes =
        {
            typeof(ExportOrder), typeof(PosterRules), typeof(PosterRules.Facts), typeof(PrintSheet), typeof(PrintSheet.Facts), typeof(PosterPng), typeof(PanoramaPlan),
            typeof(PanoramaAreaMap), typeof(PanoramaAreaEdits), typeof(PanoramaStyle), typeof(PrintScene), typeof(ViewMemory),
            typeof(XWork), typeof(Crew), typeof(NativeSource), typeof(NativeSink),   // the paint threads
        };

        /// <summary>This system's methods for a picture and a poster, and the hub's trigger paths (by name: the walk follows their callees).</summary>
        private static IEnumerable<MethodBase> ExportWarmRoots()
        {
            const BindingFlags own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var names = new HashSet<string>
            {
                "HubStep", "Begin", "PaintStep", "Painted", "Upload", "Commit", "ShowArea", "SetEdits", "MapAreas", "EnsureTexture", "FrontStep",
                "FillFront", "ScheduleHeights", "ScheduleSnapshot", "NewPicture", "Drop", "Sweep", "PictureCost", "Export", "ExportStep", "RecordFrame",
                "StartMain", "PictureDone", "SheetDone", "CostLine", "FailExport", "CancelExport", "EndExport", "ReadFonts", "StartThread", "HandBack",
                "PaintThread", "SheetThread", "RunRows", "ThreadText", "ManagedNames",
                "MountainStep", "MountainBegin", "MountainPaintStep", "MountainPainted", "MountainUpload", "MountainTexture", "ReadMountain", "CommitMountain",
            };
            var hub = new HashSet<string> { "OnTrailMapExport", "ApplyTrailMapExport", "ExportOrderOf", "FactsOf", "Capitalized", "TrailMapExportChanged", "PushMountain", "CollectMountainRow", "ReadMountainMoves", "WriteMountain", "WriteMountainMoves" };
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

        /// <summary>The [warm] line, once, when the compile finished (called with a picture's [cost] line).</summary>
        private static void LogWarm()
        {
            string text = s_WarmText;
            if (text == null)
                return;
            s_WarmText = null;
            Mod.Log.Info($"{Tag} [warm]: {text}");
        }
    }
}
