// The layout guard: after a game patch, our Burst code must not read vanilla structs by an old layout.
// The shipped package carries a Burst AOT library compiled against the Game.dll of the build. A Burst job reads a component array with the
// struct size baked at that build, so a patch that resizes a struct makes the job read and write the wrong bytes with no exception
// (game 1.7.0f1: Leisure 12 -> 16 bytes, EconomyParameterData +12 bytes in the middle).
// At creation this system runs GameLayoutTable.Sizes twice: inside a [BurstCompile] job (the sizes Burst baked at build time) and on the
// main thread (the running game's). For every struct whose two sizes differ, the systems whose Burst jobs hold it are switched off
// (Enabled = false) at every load (except the crash guard: the group cut and the custody seat scan keep a managed fallback, BurstOk), with one WARN line per load ("Game updated: ski days paused until the mod updates"). When Burst is off
// or its library did not load, both reads are the managed size and the guard passes (the managed job code reads the live layout).
// The table is generated from tools/game-surface.lock (tools/layout-guard-gen.js, preflight LAYOUTGUARD). No per-frame work (Enabled = false).
// The Editor too: a resized struct breaks our jobs there as well.

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class GameLayoutGuardSystem : GameSystemBase
    {
        /// <summary>Owners (GameLayoutTable.Owners) to switch off; empty when every size matched.</summary>
        private readonly List<string> m_Off = new List<string>();
        /// <summary>Fallback owners (GameLayoutTable.Fallbacks) whose Burst job reads a resized struct: they run their managed path.</summary>
        private static readonly HashSet<string> s_ManagedOnly = new HashSet<string>();
        private string m_Detail = "";

        /// <summary>False when a game patch resized a struct the named Burst code reads: its caller must run the managed fallback. Crash-guard
        /// code (the group cut, the custody seat scan) uses this instead of being switched off. True when the guard did not run.</summary>
        internal static bool BurstOk(string fallbackOwner) => !s_ManagedOnly.Contains(fallbackOwner);
        private bool m_BurstRan;
        /// <summary>The probe job ran as Burst code at startup (the perf self-report says "Burst on" / "OFF"). False before the check.</summary>
        internal static bool BurstActive { get; private set; }

        [BurstCompile]
        private struct ProbeJob : IJob
        {
            public NativeArray<int> Sizes;
            public NativeArray<int> Burst;   // [0] = 1 when this ran as Burst code

            public void Execute()
            {
                GameLayoutTable.Sizes(Sizes);
                Burst[0] = 1;
                MarkManaged(Burst);
            }

            [BurstDiscard]
            private static void MarkManaged(NativeArray<int> b)
            {
                b[0] = 0;   // discarded by Burst: only the managed fallback clears the flag
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            Enabled = false;   // nothing per frame. OnGameLoadingComplete still fires (CursorAimSystem precedent)
            try
            {
                Check();
            }
            catch (Exception e)
            {
                // The check itself failed: say so and switch nothing off (the guard must never be the thing that breaks the mod).
                Mod.Log.Error($"!!! {nameof(GameLayoutGuardSystem)} EXCEPTION — layout check skipped, nothing switched off:\n{e}");
            }
        }

        private void Check()
        {
            int n = GameLayoutTable.Count;
            var baked = new NativeArray<int>(n, Allocator.TempJob);
            var flag = new NativeArray<int>(1, Allocator.TempJob);
            var live = new NativeArray<int>(n, Allocator.Temp);
            try
            {
                new ProbeJob { Sizes = baked, Burst = flag }.Schedule().Complete();
                m_BurstRan = flag[0] == 1;
                BurstActive = m_BurstRan;
                GameLayoutTable.Sizes(live);
                ulong mask = 0;
                uint fallbackMask = 0;
                s_ManagedOnly.Clear();
                var sb = new StringBuilder();
                int bad = 0;
                for (int i = 0; i < n; i++)
                {
                    if (baked[i] == live[i])
                        continue;
                    mask |= GameLayoutTable.OwnerMask[i];
                    fallbackMask |= GameLayoutTable.FallbackMask[i];
                    sb.Append(bad++ == 0 ? "" : ", ").Append(GameLayoutTable.Names[i]).Append(' ').Append(baked[i]).Append(" -> ").Append(live[i]).Append(" bytes");
                }
                for (int b = 0; b < GameLayoutTable.Owners.Length; b++)
                {
                    if ((mask & (1ul << b)) != 0)
                        m_Off.Add(GameLayoutTable.Owners[b]);
                }
                for (int b = 0; b < GameLayoutTable.Fallbacks.Length; b++)
                {
                    if ((fallbackMask & (1u << b)) != 0)
                        s_ManagedOnly.Add(GameLayoutTable.Fallbacks[b]);
                }
                m_Detail = sb.ToString();
                if (bad == 0)
                    Mod.Log.Info($"Layout guard: {n} vanilla structs held by Burst jobs match the running game (table from lock " +
                                 $"{GameLayoutTable.LockVersion}; {(m_BurstRan ? "Burst code active" : "Burst off: managed jobs read the live layout")})");
                else
                    Mod.Log.Warn($"Layout guard: {bad} vanilla struct(s) changed size since this build (lock {GameLayoutTable.LockVersion}): {m_Detail}; " +
                                 $"switched off at each load: {string.Join(", ", m_Off)}; managed fallback instead of Burst: {string.Join(", ", s_ManagedOnly)}");
            }
            finally
            {
                baked.Dispose();
                flag.Dispose();
                live.Dispose();
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (m_Off.Count == 0 || (mode != GameMode.Game && mode != GameMode.Editor))
                return;
            var notSystems = new List<string>();
            foreach (string name in m_Off)
            {
                Type t = typeof(GameLayoutGuardSystem).Assembly.GetType("SkiResortMod.Systems." + name, false);
                ComponentSystemBase s = t != null && typeof(ComponentSystemBase).IsAssignableFrom(t) ? World.GetExistingSystemManaged(t) : null;
                if (s != null)
                    s.Enabled = false;
                else
                    notSystems.Add(name);   // a helper class (SkiSlopeContourBuilder) or a system not registered: named, not switched
            }
            string what = m_Off.Contains(nameof(SkiDaySystem)) ? "ski days" : "some ski resort features";
            Mod.Log.Warn($"Game updated: {what} paused until the mod updates (layout guard: {m_Detail}; off: {string.Join(", ", m_Off)}" +
                         (notSystems.Count > 0 ? $"; not systems, still running: {string.Join(", ", notSystems)}" : "") + ")");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(GameLayoutGuardSystem), perfT0);
        }

        private void OnUpdateBody()
        {
        }
    }
}
