// SkiPerfReportSystem: writes the always-on perf self-report (SkiPerfReport.cs). In a city (game mode) it closes every rendered frame
// (our systems' ticks, the whole frame time, the sim speed) and writes one "Perf [self-report]" line every WindowS real seconds, with
// Options > Diagnostics off too. A city left or the game quit writes the partial window when it is at least PartialMinS long.
// Phase (Mod.cs): UIUpdate, every rendered frame, paused or not. Its own update is not timed (nothing of ours but this bookkeeping).
// Cost: per frame a few additions and one histogram bucket; the line (and the entity count) only when it writes.

using System;
using System.Diagnostics;
using Colossal.Serialization.Entities;
using Game;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiPerfReportSystem : GameSystemBase
    {
        /// <summary>Real seconds per line.</summary>
        internal const double WindowS = 300.0;
        /// <summary>Real seconds after a load before the first window opens (the load's own hitches stay out).</summary>
        internal const double WarmUpS = 10.0;
        /// <summary>A partial window shorter than this is not written when the city is left.</summary>
        internal const double PartialMinS = 60.0;

        private Game.Simulation.SimulationSystem m_Simulation;
        private Game.Simulation.TimeSystem m_Time;
        private ChairPinSystem m_ChairPin;
        private SkiRiderSystem m_Riders;
        private bool m_InGame, m_WindowOpen;
        private long m_LoadedAt, m_WindowStart;
        private int m_Gc0, m_Gc1, m_Gc2;
        private double m_HeapStartMb;
        private ErrorLatch m_Error;
        private bool m_Disabled;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            Mod.Log.Info($"{nameof(SkiPerfReportSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_InGame = mode == GameMode.Game;
            m_WindowOpen = false;
            m_Disabled = false;
            m_LoadedAt = Stopwatch.GetTimestamp();
            SkiPerfMeter.TakeFrameTicks();
            if (m_InGame)
                Mod.Log.Info(FormattableString.Invariant($"Perf [self-report]: one line every {WindowS / 60.0:F0} real minutes in this city ") +
                             FormattableString.Invariant($"(the first {WarmUpS:F0} s after the load left out): the mod's main-thread ms per frame and its share ") +
                             "of the frame, the systems and periodic passes that cost the most, the worst frame of the whole game, the sim speed, " +
                             "the entity counts, garbage collections and Burst");
        }

        /// <summary>Leaving the city (a load or the main menu) writes the partial window. Never throws (GameSystemBase.GamePreload disables a
        /// system whose OnGamePreload throws).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            WritePartial("the city was left");
            m_InGame = false;
            m_WindowOpen = false;
        }

        protected override void OnDestroy()
        {
            WritePartial("the game was closed");
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            long ours = SkiPerfMeter.TakeFrameTicks();
            if (!m_InGame || m_Disabled)
                return;
            try
            {
                long now = Stopwatch.GetTimestamp();
                if (!m_WindowOpen)
                {
                    if (Seconds(now - m_LoadedAt) >= WarmUpS)
                        StartWindow(now);
                    return;
                }
                double frameMs = UnityEngine.Time.unscaledDeltaTime * 1000.0;
                int speed = SkiPerfWindow.SpeedBucket(m_Simulation.selectedSpeed);
                if (SkiPerfMeter.Window.AddFrame(SkiPerfMeter.TicksMs(ours), frameMs, speed))
                    SkiPerfMeter.Window.StampWorst(SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate),
                                                   SkiDayTiming.MinuteOfDay(m_Time.normalizedTime));
                if (Seconds(now - m_WindowStart) >= WindowS)
                {
                    Mod.Log.Info(SkiPerfMeter.Window.Format(Seconds(now - m_WindowStart), Counts(), null));
                    StartWindow(now);
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiPerfReportSystem), " — the perf self-report is off until the next load. Please report this stack", e);
            }
        }

        private void StartWindow(long now)
        {
            SkiPerfMeter.Window.Reset();
            m_WindowStart = now;
            m_WindowOpen = true;
            m_Gc0 = GC.CollectionCount(0);
            m_Gc1 = GC.CollectionCount(1);
            m_Gc2 = GC.CollectionCount(2);
            m_HeapStartMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);   // no collection forced: a read of the GC's counter
        }

        private void WritePartial(string why)
        {
            try
            {
                if (!m_InGame || !m_WindowOpen || m_Disabled)
                    return;
                double seconds = Seconds(Stopwatch.GetTimestamp() - m_WindowStart);
                if (seconds >= PartialMinS && SkiPerfMeter.Window.Frames > 0)
                    Mod.Log.Info(SkiPerfMeter.Window.Format(seconds, Counts(), why));
                m_WindowOpen = false;
            }
            catch (Exception)
            {
                // the report is an extra: a failed partial line is dropped (teardown and preload must never throw)
            }
        }

        /// <summary>The counts at write time. The entity count walks the archetypes (no entity, no job wait): every 5 minutes only.</summary>
        private PerfCounts Counts()
        {
            return new PerfCounts
            {
                Entities = EntityManager.UniversalQuery.CalculateEntityCount(),
                Signs = ResortPresence.Signs,
                Runs = ResortPresence.Runs,
                Trails = ResortPresence.Trails,
                Lifts = ResortPresence.Lifts,
                Chairs = m_ChairPin.RosterChairs,
                Riders = m_Riders.RiderCount,
                BurstOn = GameLayoutGuardSystem.BurstActive,
                Gen0 = GC.CollectionCount(0) - m_Gc0,
                Gen1 = GC.CollectionCount(1) - m_Gc1,
                Gen2 = GC.CollectionCount(2) - m_Gc2,
                HeapStartMb = m_HeapStartMb,
                HeapEndMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0),
            };
        }

        private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    }
}
