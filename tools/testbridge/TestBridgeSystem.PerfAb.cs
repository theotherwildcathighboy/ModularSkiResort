// `perf abStart | abRead | abStop`: switches the mod's systems on and off every few hundred simulation steps, inside the game loop, and
// times every frame (tools/perf-budget.ps1; ref/measuring.md "Perf budget gate"). A throwaway copy of a save only. The rule is PerfAbRules.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const int AbCapacity = 120000;   // frames: about six hours at 5 fps

        private readonly Stopwatch m_AbFrame = new Stopwatch();
        private Game.Pathfind.PathfindResultSystem m_PathResults;
        private PerfAbRun m_Ab;
        private bool m_AbOn;                     // frames are being recorded
        private bool m_AbState;                  // the mod's systems as this run last set them
        private string m_AbError;
        private List<ComponentSystemBase> m_AbSystems;
        private float[] m_AbMs;
        private byte[] m_AbSteps;
        private short[] m_AbLead;
        private int m_AbCount, m_AbNextLead, m_AbNextRequests;
        private uint m_AbLastStep;

        /// <summary>One frame of the alternation. This runs in UIUpdate: after PathfindResultSystem (MainLoop) and before SimulationSystem
        /// (LateUpdate), so the lead read here is the one the next steps are planned with.</summary>
        private void TickAb()
        {
            if (!m_AbOn)
                return;
            try
            {
                double ms = m_AbFrame.Elapsed.TotalMilliseconds;
                m_AbFrame.Restart();
                uint step = m_Simulation.frameIndex;
                if (m_AbCount >= AbCapacity)
                    throw new InvalidOperationException($"more than {AbCapacity} frames");
                m_AbMs[m_AbCount] = (float)ms;
                m_AbSteps[m_AbCount] = (byte)Math.Min(255u, step - m_AbLastStep);
                m_AbLead[m_AbCount++] = (short)Math.Min(short.MaxValue, m_AbNextLead);
                m_AbLastStep = step;
                m_Ab.Add(step, ms, m_AbNextLead, m_AbNextRequests, m_Simulation.selectedSpeed);
                if (m_Ab.WantOn != m_AbState)
                    SetAbSystems(m_Ab.WantOn);
                if (m_Ab.Finished)
                    m_AbOn = false;
                ReadAbLead();
            }
            catch (Exception e)
            {
                m_AbError = e.Message;
                StopAb();
                Mod.Log.Error(e, "Perf: the alternation stopped, the mod's systems are on again");
            }
        }

        private void ReadAbLead()
        {
            m_AbNextLead = PerfAbRun.Lead(m_PathResults.pendingSimulationFrame, m_Simulation.frameIndex);
            m_AbNextRequests = m_PathResults.pendingRequestCount;
        }

        /// <summary>Off takes the systems that are on now, on brings exactly those back: a system the mod itself keeps off stays off.</summary>
        private void SetAbSystems(bool on)
        {
            foreach (ComponentSystemBase system in m_AbSystems)
            {
                if (!on && system.Enabled)
                {
                    m_PerfSwitchedOff.Add(system);
                    system.Enabled = false;
                }
                else if (on && m_PerfSwitchedOff.Remove(system))
                    system.Enabled = true;
            }
            m_AbState = on;
        }

        private void StopAb()
        {
            m_AbOn = false;
            if (m_AbSystems != null && !m_AbState)
                SetAbSystems(true);
        }

        private JObject AbStart(JObject args)
        {
            StopAb();
            m_PathResults ??= World.GetOrCreateSystemManaged<Game.Pathfind.PathfindResultSystem>();
            string prefix = PerfNamespace(args);
            m_AbSystems = new List<ComponentSystemBase>();
            int on = 0;
            foreach (ComponentSystemBase system in World.Systems)
            {
                string ns = system.GetType().Namespace;
                if (ns == null || !ns.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                m_AbSystems.Add(system);
                if (system.Enabled)
                    on++;
            }
            if (on == 0)
                throw new InvalidOperationException("perf abStart: no system of the mod is on");
            int half = (int?)args["half"] ?? 1024, guard = (int?)args["guard"] ?? 256;
            int pairs = (int?)args["pairs"] ?? 20, seed = (int?)args["seed"] ?? 1;
            bool mirror = (bool?)args["mirror"] ?? false;
            m_Ab = new PerfAbRun(half, guard, pairs, seed, m_Simulation.frameIndex, m_Simulation.selectedSpeed, mirror);
            m_AbMs ??= new float[AbCapacity];
            m_AbSteps ??= new byte[AbCapacity];
            m_AbLead ??= new short[AbCapacity];
            m_AbCount = 0;
            m_AbError = null;
            m_AbLastStep = m_Simulation.frameIndex;
            m_AbState = true;
            if (!m_Ab.WantOn)
                SetAbSystems(false);
            ReadAbLead();
            m_AbFrame.Restart();
            m_AbOn = true;
            Mod.Log.Info($"Perf: alternation of {pairs} pairs, {half} steps per half, guard {guard}, seed {seed}{(mirror ? " mirrored" : "")}, {on} of {m_AbSystems.Count} mod systems on");
            return new JObject { ["pairs"] = pairs, ["half"] = half, ["guard"] = guard, ["seed"] = seed, ["mirror"] = mirror, ["modSystems"] = m_AbSystems.Count, ["enabled"] = on, ["startStep"] = m_AbLastStep };
        }

        /// <summary>The finished halves from index `from` on, each with its frames (ms, steps, pathfinding lead).</summary>
        private JObject AbRead(JObject args)
        {
            JObject result = new JObject { ["running"] = m_AbOn, ["finished"] = m_Ab != null && m_Ab.Finished, ["on"] = m_AbSystems == null || m_AbState, ["error"] = m_AbError };
            JArray halves = new JArray();
            for (int i = Math.Max(0, (int?)args["from"] ?? 0); m_Ab != null && i < m_Ab.Done.Count; i++)
            {
                PerfAbHalf h = m_Ab.Done[i];
                JArray ms = new JArray(), steps = new JArray(), lead = new JArray();
                for (int f = h.FirstFrame; f < h.EndFrame; f++)
                {
                    ms.Add(Math.Round(m_AbMs[f], 1));
                    steps.Add((int)m_AbSteps[f]);
                    lead.Add((int)m_AbLead[f]);
                }
                halves.Add(new JObject
                {
                    ["half"] = h.Index, ["on"] = h.On, ["offSpeed"] = h.OffSpeed,
                    ["guardMs"] = Math.Round(h.GuardMs, 1), ["guardSteps"] = h.GuardSteps,
                    ["earlyMs"] = Math.Round(h.EarlyMs, 1), ["earlySteps"] = h.EarlySteps,
                    ["lateMs"] = Math.Round(h.LateMs, 1), ["lateSteps"] = h.LateSteps,
                    ["frames"] = h.Frames, ["cutFrames"] = h.CutFrames, ["minLead"] = h.MinLead, ["maxRequests"] = h.MaxRequests,
                    ["maxMs"] = Math.Round(h.MaxMs, 1),
                    ["ms"] = ms, ["steps"] = steps, ["lead"] = lead,
                });
            }
            result["halves"] = halves;
            return result;
        }
    }
}
