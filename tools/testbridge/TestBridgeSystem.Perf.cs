// Measuring performance: this file measures frame times from one Stopwatch in OnUpdate, and memory. It also has a switch for the
// systems of one mod (`namespace`), for an A/B in one session on one camera (ref/ops.md, row perf).
// Nothing here allocates per frame. Never `dump` during a window.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Profiling;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const int PerfCapacity = 216000; // an hour at 60 fps

        private readonly float[] m_PerfMs = new float[PerfCapacity];
        private readonly float[] m_PerfAt = new float[PerfCapacity];   // when each frame ended, s after the start (the worst frames' times)
        private readonly Stopwatch m_PerfFrame = new Stopwatch();
        private readonly Stopwatch m_PerfWall = new Stopwatch();
        private int m_PerfCount;
        private bool m_PerfOn;
        private uint m_PerfSimStart;
        private int m_PerfGc0Start, m_PerfGc1Start, m_PerfGc2Start;
        private string m_PerfLabel = "";
        private int m_PerfMinLead, m_PerfShortLeads, m_PerfMaxRequests;   // the pathfinding state that cuts the steps per frame (PerfAbRun.Lead)
        private readonly HashSet<ComponentSystemBase> m_PerfSwitchedOff = new HashSet<ComponentSystemBase>();

        private ComponentSystemBase[] m_CostSystems;
        private int m_CostIndex, m_CostSample, m_CostSamples;
        private double[] m_CostSum, m_CostMax;
        private string[] m_CostError;

        /// <summary>Times one extra Update of each mod system in turn, on the bridge's own slot, once per frame. It answers what a run costs on the main thread,
        /// waits for other systems' jobs included. It runs each system more often than the game does: a throwaway state only. Only systems
        /// that run in per-frame phases alone are measured (SystemCostRules); the reply lists the others as `skipped`.</summary>
        private void TickSystemCost()
        {
            if (m_CostSystems == null || m_CostIndex >= m_CostSystems.Length)
                return;
            ComponentSystemBase system = m_CostSystems[m_CostIndex];
            if (system.Enabled && m_CostError[m_CostIndex] == null)
            {
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    system.Update();
                }
                catch (Exception e)
                {
                    m_CostError[m_CostIndex] = e.GetType().Name;
                }
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                m_CostSum[m_CostIndex] += ms;
                m_CostMax[m_CostIndex] = Math.Max(m_CostMax[m_CostIndex], ms);
            }
            if (++m_CostSample >= m_CostSamples)
            {
                m_CostSample = 0;
                m_CostIndex++;
            }
        }

        /// <summary>Every phase each system runs in: UpdateSystem's private m_Updates, the list its Update(phase) walks (1.6.0f1
        /// Game/UpdateSystem.cs:80, :200; anchored registrations are in it too, :382-450). Throws when the field moved in a game patch:
        /// the op then measures nothing rather than every system.</summary>
        private Dictionary<ComponentSystemBase, List<string>> RegisteredPhases()
        {
            Game.UpdateSystem updates = World.GetExistingSystemManaged<Game.UpdateSystem>()
                ?? throw new InvalidOperationException("perf systemCost: no UpdateSystem in this world");
            var list = typeof(Game.UpdateSystem).GetField("m_Updates", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(updates) as IList
                ?? throw new InvalidOperationException("perf systemCost: UpdateSystem.m_Updates is gone (a game patch): refusing to Update unknown phases");
            var phases = new Dictionary<ComponentSystemBase, List<string>>();
            FieldInfo phaseField = null, systemField = null;
            foreach (object data in list)
            {
                if (phaseField == null)
                {
                    phaseField = data.GetType().GetField("m_Phase", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    systemField = data.GetType().GetField("m_System", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (phaseField == null || systemField == null)
                        throw new InvalidOperationException("perf systemCost: UpdateSystem.SystemData has no m_Phase / m_System (a game patch)");
                }
                if (!(systemField.GetValue(data) is ComponentSystemBase system))
                    continue;
                if (!phases.TryGetValue(system, out List<string> own))
                    phases[system] = own = new List<string>();
                string phase = phaseField.GetValue(data).ToString();
                if (!own.Contains(phase))
                    own.Add(phase);
            }
            return phases;
        }

        private JObject SystemCostStart(JObject args)
        {
            string prefix = PerfNamespace(args);
            Dictionary<ComponentSystemBase, List<string>> registered = RegisteredPhases();
            List<ComponentSystemBase> systems = new List<ComponentSystemBase>();
            JArray skipped = new JArray();
            foreach (ComponentSystemBase system in World.Systems)
            {
                string ns = system.GetType().Namespace;
                if (ns == null || !ns.StartsWith(prefix, StringComparison.Ordinal) || !system.Enabled)
                    continue;
                registered.TryGetValue(system, out List<string> phases);
                string skip = SystemCostRules.SkipReason(phases);
                if (skip != null)
                    skipped.Add(new JArray(system.GetType().Name, skip));
                else
                    systems.Add(system);
            }
            if (skipped.Count > 0)
                Mod.Log.Info($"Perf: system cost skips {skipped.Count} one-shot / unscheduled system(s): {skipped.ToString(Newtonsoft.Json.Formatting.None)}");
            m_CostSamples = (int?)args["samples"] ?? 64;
            m_CostSum = new double[systems.Count];
            m_CostMax = new double[systems.Count];
            m_CostError = new string[systems.Count];
            m_CostIndex = 0;
            m_CostSample = 0;
            m_CostSystems = systems.ToArray();
            return new JObject { ["systems"] = systems.Count, ["samples"] = m_CostSamples, ["skipped"] = skipped };
        }

        private JObject SystemCostRead()
        {
            if (m_CostSystems == null)
                return new JObject { ["started"] = false };
            int[] order = new int[m_CostSystems.Length];
            for (int i = 0; i < order.Length; i++)
                order[i] = i;
            Array.Sort(order, (a, b) => m_CostSum[b].CompareTo(m_CostSum[a]));
            JArray rows = new JArray();
            foreach (int i in order)
            {
                int interval = m_CostSystems[i] is Game.GameSystemBase game ? game.GetUpdateInterval(Game.SystemUpdatePhase.GameSimulation) : 1;
                rows.Add(new JArray(m_CostSystems[i].GetType().Name, Math.Round(m_CostSum[i] / m_CostSamples, 3), Math.Round(m_CostMax[i], 3), interval, m_CostError[i]));
            }
            JObject result = new JObject { ["done"] = m_CostIndex >= m_CostSystems.Length, ["at"] = m_CostIndex, ["of"] = m_CostSystems.Length, ["rows"] = rows };
            if (m_CostIndex >= m_CostSystems.Length)
                Mod.Log.Info($"Perf: system cost {result.ToString(Newtonsoft.Json.Formatting.None)}");
            return result;
        }

        private void TickPerf()
        {
            TickSystemCost();
            TickAb();
            if (!m_PerfOn)
                return;
            if (m_PerfFrame.IsRunning && m_PerfCount < PerfCapacity)
            {
                m_PerfAt[m_PerfCount] = (float)m_PerfWall.Elapsed.TotalSeconds;
                m_PerfMs[m_PerfCount++] = (float)m_PerfFrame.Elapsed.TotalMilliseconds;
            }
            m_PerfFrame.Restart();
            int lead = PerfAbRun.Lead(m_PathResults.pendingSimulationFrame, m_Simulation.frameIndex);
            if (lead >= 0 && (m_PerfMinLead < 0 || lead < m_PerfMinLead))
                m_PerfMinLead = lead;
            if (lead >= 0 && lead < PerfAbRun.ShortLead)
                m_PerfShortLeads++;
            m_PerfMaxRequests = Math.Max(m_PerfMaxRequests, m_PathResults.pendingRequestCount);
        }

        private JObject PerfCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "start":
                    m_PerfLabel = (string)args["label"] ?? "";
                    m_PerfCount = 0;
                    m_PathResults ??= World.GetOrCreateSystemManaged<Game.Pathfind.PathfindResultSystem>();
                    m_PerfMinLead = -1;
                    m_PerfShortLeads = m_PerfMaxRequests = 0;
                    m_PerfFrame.Reset();
                    m_PerfWall.Restart();
                    m_PerfSimStart = m_Simulation.frameIndex;
                    m_PerfGc0Start = GC.CollectionCount(0);
                    m_PerfGc1Start = GC.CollectionCount(1);
                    m_PerfGc2Start = GC.CollectionCount(2);
                    m_PerfOn = true;
                    return new JObject { ["started"] = m_PerfLabel };
                case "read":
                    return PerfRead(false);
                case "stop":
                    return PerfRead(true);
                case "memory":
                    return PerfMemory();
                case "modSystems":
                    return ModSystems(args);
                case "systemCost":
                    if (!args.Value<bool>("sure"))
                        throw new ArgumentException("perf systemCost runs each system at a wrong moment, so one that makes a command buffer (the chairs) stops until the next load. Use perf action=mod, or sure=true on a throwaway city");
                    return SystemCostStart(args);
                case "systemCostRead":
                    return SystemCostRead();
                case "abStart":
                    return AbStart(args);
                case "abRead":
                    return AbRead(args);
                case "abStop":
                    StopAb();
                    return AbRead(new JObject { ["from"] = int.MaxValue });
                default:
                    JObject result = null;
                    PerfExtra(action, args, ref result);
                    return result ?? throw new ArgumentException($"unknown perf action '{action}'");
            }
        }

        private JObject PerfRead(bool stop)
        {
            if (stop)
                m_PerfOn = false;
            double wall = m_PerfWall.Elapsed.TotalSeconds;
            int n = m_PerfCount;
            float[] sorted = new float[n];
            Array.Copy(m_PerfMs, sorted, n);
            Array.Sort(sorted);
            double sum = 0;
            for (int i = 0; i < n; i++)
                sum += sorted[i];
            JObject result = new JObject
            {
                ["label"] = m_PerfLabel,
                ["frames"] = n,
                ["seconds"] = Math.Round(wall, 2),
                ["fps"] = n > 0 ? Math.Round(n / (sum / 1000.0), 2) : 0,
                ["meanMs"] = n > 0 ? Math.Round(sum / n, 3) : 0,
                ["p50Ms"] = Percentile(sorted, 0.50),
                ["p95Ms"] = Percentile(sorted, 0.95),
                ["p99Ms"] = Percentile(sorted, 0.99),
                ["maxMs"] = n > 0 ? Math.Round(sorted[n - 1], 3) : 0,
                ["simSpeed"] = m_Simulation.selectedSpeed,
                ["simFramesPerSecond"] = wall > 0 ? Math.Round((m_Simulation.frameIndex - m_PerfSimStart) / wall, 2) : 0,
                ["gc"] = new JArray(GC.CollectionCount(0) - m_PerfGc0Start, GC.CollectionCount(1) - m_PerfGc1Start, GC.CollectionCount(2) - m_PerfGc2Start),
                ["worst"] = WorstFrames(5),
                ["minLead"] = m_PerfMinLead,
                ["shortLeadFrames"] = m_PerfShortLeads,
                ["maxRequests"] = m_PerfMaxRequests,
            };
            Mod.Log.Info($"Perf: {result.ToString(Newtonsoft.Json.Formatting.None)}");
            return result;
        }

        /// <summary>The <paramref name="count"/> slowest frames of the window, slowest first: [ms, seconds after the start] (T339: a 405 ms
        /// frame in a terraform window could not be placed from the summary alone; match the time against the bridge op log and Modding.log).</summary>
        private JArray WorstFrames(int count)
        {
            int[] top = new int[count];
            int found = 0;
            for (int i = 0; i < m_PerfCount; i++)
            {
                int at = found < count ? found++ : count;
                if (at == count)
                {
                    if (m_PerfMs[i] <= m_PerfMs[top[count - 1]])
                        continue;
                    at = count - 1;
                }
                while (at > 0 && m_PerfMs[top[at - 1]] < m_PerfMs[i])
                {
                    top[at] = top[at - 1];
                    at--;
                }
                top[at] = i;
            }
            JArray rows = new JArray();
            for (int k = 0; k < found; k++)
                rows.Add(new JArray(Math.Round(m_PerfMs[top[k]], 2), Math.Round(m_PerfAt[top[k]], 2)));
            return rows;
        }

        private static double Percentile(float[] sorted, double p)
            => sorted.Length == 0 ? 0 : Math.Round(sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * p))], 3);

        /// <summary>`namespace` of the call: the start of the names of the mod's systems, "MyMod" for MyMod.Systems.X.</summary>
        private string PerfNamespace(JObject args)
        {
            string prefix = (string)args["namespace"];
            if (string.IsNullOrEmpty(prefix))
                PerfNamespaceExtra(ref prefix);
            return string.IsNullOrEmpty(prefix) ? throw new ArgumentException("perf: give namespace, the start of the namespace of the mod's systems") : prefix;
        }

        private JObject PerfMemory()
        {
            // Process memory reads 0 inside the game (measured): sample it from outside.
            const double Mb = 1024.0 * 1024.0;
            return new JObject
            {
                ["managedMb"] = Math.Round(GC.GetTotalMemory(false) / Mb),
                ["unityAllocatedMb"] = Math.Round(Profiler.GetTotalAllocatedMemoryLong() / Mb),
                ["unityReservedMb"] = Math.Round(Profiler.GetTotalReservedMemoryLong() / Mb),
                // test slot 5 (R10-EXPORT-BURST section 5 check 4): the Mono heap the OS sees (it never shrinks) and the part in use, so a
                // private bytes step in an idle window can be matched to a heap step instead of "likely".
                ["monoHeapMb"] = Math.Round(Profiler.GetMonoHeapSizeLong() / Mb),
                ["monoUsedMb"] = Math.Round(Profiler.GetMonoUsedSizeLong() / Mb),
                ["entities"] = EntityManager.UniversalQuery.CalculateEntityCount(),
                ["vSync"] = QualitySettings.vSyncCount,
                ["targetFrameRate"] = Application.targetFrameRate,
            };
        }

        /// <summary>Reads the owned map tiles. action = unlock takes the whole map (the game's own unlock, for a downloaded city whose mountain
        /// lies outside its tiles): the upkeep of every tile then runs, about 25 million a month, so nothing else does it.</summary>
        private JObject Tiles(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            Game.Simulation.MapTilePurchaseSystem tiles = World.GetOrCreateSystemManaged<Game.Simulation.MapTilePurchaseSystem>();
            if (action == "unlock")
                tiles.UnlockMapTiles();
            else if (action != "read")
                throw new ArgumentException("action: read (default) or unlock (the WHOLE map, with its upkeep)");
            using EntityQuery owned = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Areas.MapTile>(), ComponentType.Exclude<Game.Common.Native>());
            using EntityQuery all = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Areas.MapTile>());
            JArray at = new JArray();
            using (NativeArray<Entity> areas = owned.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < areas.Length && i < 60; i++)
                    if (EntityManager.HasComponent<Game.Areas.Geometry>(areas[i]))
                    {
                        float3 c = EntityManager.GetComponentData<Game.Areas.Geometry>(areas[i]).m_CenterPosition;
                        at.Add(new JArray(Math.Round(c.x), Math.Round(c.z)));
                    }
            return new JObject { ["owned"] = owned.CalculateEntityCount(), ["all"] = all.CalculateEntityCount(), ["tileM"] = 623, ["centers"] = at };
        }

        /// <summary>Switches every system of one mod on or off. For the A half of an A/B only: while off the mod's state goes stale, and the
        /// test save is thrown away afterward.</summary>
        private JObject ModSystems(JObject args)
        {
            string prefix = PerfNamespace(args);
            bool? enabled = (bool?)args["enabled"];
            string match = (string)args["match"];
            System.Text.RegularExpressions.Regex filter = match != null ? new System.Text.RegularExpressions.Regex(match) : null;
            JArray names = new JArray();
            int count = 0, on = 0;
            foreach (ComponentSystemBase system in World.Systems)
            {
                string ns = system.GetType().Namespace;
                if (ns == null || !ns.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                count++;
                string name = system.GetType().Name;
                if (filter != null && !filter.IsMatch(name))
                {
                    if (system.Enabled)
                        on++;
                    continue;
                }
                if (system.Enabled)
                    names.Add(name);
                if (enabled == false && system.Enabled)
                {
                    // A system the mod itself keeps off stays off when the switch comes back.
                    m_PerfSwitchedOff.Add(system);
                    system.Enabled = false;
                }
                else if (enabled == true && m_PerfSwitchedOff.Remove(system))
                    system.Enabled = true;
                if (system.Enabled)
                    on++;
            }
            return new JObject { ["modSystems"] = count, ["enabled"] = on, ["names"] = names };
        }
    }
}
