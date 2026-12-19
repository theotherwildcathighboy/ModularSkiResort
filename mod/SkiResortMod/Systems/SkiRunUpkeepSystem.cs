// SkiRunUpkeepSystem - run operating costs: snowmaking runs cost the most (guns + water + power), groomed runs a third of that (cat
// fuel), natural terrain is free. So season length versus money is a real decision.
// Billing, per run and by feature (SkiRunUpkeepRates.PisteUpkeep via SkiSnowInjectionSystem.PisteUpkeep, the one rule the
// hub's rows read):
//   * Grooming and lights bill a groomed run's cold texels (the injection's active mask, plus a gun run's texels held off
//     while its guns stopped at depth).
//   * Snowmaking bills only the texels its guns raise.
//   * Each run is capped at its plan area (BilledHa).
//   * First claim across runs, so overlapping runs do not double-bill.
// A cat track is in no mask, so its plan area stands in (SkiRunUpkeepRates.TrackUpkeep): grooming while its guns can run and its gun value is
// above Off (SkiRunPropSystem.CatTrackGunsOn), snowmaking on the share of it the guns make snow on now (RunSnowRules.TrackMadeSnow.MakingShare,
// as a piste bills the texels its guns raise), lights on a lit track in its season whatever its gun switch. No other prop slider counts.
// Money goes to Game.City.PlayerMoney (no budget-panel line item without Harmony). Every debit is also booked per ski area into SkiResortLedger.
// Charges accrue on an AccrualMeter (the lift charge's too): per elapsed frame between passes, fractional carry. Pause stops it.
// Scheduling: GameSimulation, Game action mode only, anchored after SkiSnowInjectionSystem so its same-frame top-up publishes first.
// Engine notes: EngineNotes/SkiRunUpkeepSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Simulation;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunUpkeepSystem : GameSystemBase
    {
        /// <summary>The monthly operating cost per hectare of active run surface for a run kind - the numbers Charge bills
        /// (SkiRunUpkeepRates: grooming plus the snowmaking and lights steps. A cat track follows the snowmaking rules). Unknown values read 0. A wrapper over
        /// SkiRunUpkeepRates.PerHaMonth (RunFeatures.FromKind: a cat track with its guns on).</summary>
        public static int CostPerHaMonth(RunKind kind) => SkiRunUpkeepRates.PerHaMonth(RunFeatures.FromKind((int)kind));

        /// <summary>The hectares a run is billed for: its active mask texels x the texel area in ha, never more than its plan area
        /// (m2, Geometry.m_SurfaceArea). Texels on the outline count whole, so the raw product reads a few percent over the run. A
        /// plan area that is not a finite positive number leaves the raw value (nothing to cap against). Pure.</summary>
        public static float BilledHa(int activeTexels, float texelHa, float planAreaM2)
        {
            float ha = activeTexels > 0 && texelHa > 0f && !float.IsInfinity(texelHa) ? activeTexels * texelHa : 0f;
            if (float.IsNaN(planAreaM2) || float.IsInfinity(planAreaM2) || planAreaM2 <= 0f)
                return ha;
            return Math.Min(ha, planAreaM2 / 10000f);
        }

        /// <summary>The monthly rate of the last charge pass (0 while idle or before the first pass of this load)</summary>
        public float LastMonthlyRate => m_Meter.LastMonthlyRate;

        /// <summary>The credits debited from the city since this load (0 at load). The guest counter takes month differences of it
        /// for the `Guests [month]` total line (whole city: no ski-area attribution exists). Memory only.</summary>
        internal long DebitedThisLoad => m_Meter.DebitedThisLoad;

        /// <summary>"" while billing. Otherwise the reason nothing is billed (the idle reason of the last pass, "first charge pass pending"
        /// until the first pass of this load, or the disabled / not-armed state)</summary>
        public string IdleReason => m_Meter.IdleReason;

        private SimulationSystem m_SimulationSystem;
        private SkiSnowInjectionSystem m_SnowInjectionSystem;
        private SkiRunCatalogSystem m_Catalog;
        private SkiRunPropSystem m_RunProps;   // a cat track's gun value: Off bills nothing (CatTrackGunsOn)
        private CitySystem m_CitySystem;
        private TimeSystem m_TimeSystem;

        // The gate, carry, idle state and [charge] lines. The injection mask refreshes every 64 frames; a pass every 1024 (16 top-ups) keeps
        // PlayerMoney writes rare, and the elapsed-frame accrual keeps the amount exact at any cadence.
        private readonly AccrualMeter m_Meter = new AccrualMeter("Upkeep");
        private bool m_Disabled;

        // The split of each debit over the ski areas (engine notes, per-area booking). Carries per sign, reset per load
        private SkiGuestCounterSystem m_Counter;
        private readonly List<Entity> m_SplitSigns = new List<Entity>(8);
        private readonly Dictionary<Entity, double> m_SplitCarryOf = new Dictionary<Entity, double>();
        private double m_SplitCarryNotLinked;
        private double[] m_SplitWeights = new double[8], m_SplitCarry = new double[8];
        private long[] m_SplitParts = new long[8];
        private int m_LastSplitAreas;
        private long m_LastSplitNotLinked;

        private ComponentLookup<Game.City.PlayerMoney> m_MoneyRW;   // the debit job and the log balance

        protected override void OnCreate()
        {
            base.OnCreate();
            m_MoneyRW = GetComponentLookup<Game.City.PlayerMoney>(isReadOnly: false);   // AccrualMeter.Debit
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_SnowInjectionSystem = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_RunProps = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            Mod.Log.Info($"{nameof(SkiRunUpkeepSystem)} created");
        }

        /// <summary>Same 4-frame slot as the injection anchor chain. The real cadence is self-gated in OnUpdate off elapsed sim frames</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 4;
        }

        /// <summary>A load (or leaving to the menu) writes the folded charge lines of the city being left. Never throws:
        /// GameSystemBase.GamePreload disables a system whose OnGamePreload throws (Game/GameSystemBase.cs:85-96, same in 1.6.2).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                m_Meter.Flush();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Upkeep [charge]: folded charge lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload, but the world's systems are destroyed while the logger still lives
        /// (LogWindow.cs header), so the folded charge lines are written here. Teardown must never throw: a failed write is dropped.</summary>
        protected override void OnDestroy()
        {
            try
            {
                m_Meter.Flush();
            }
            catch (Exception)
            {
            }
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Meter.Load(mode == GameMode.Game);   // its charge fold was flushed in OnGamePreload
            m_Disabled = false;
            m_SplitCarryOf.Clear();
            m_SplitCarryNotLinked = 0.0;
            m_LastSplitAreas = 0;
            m_LastSplitNotLinked = 0;

            if (mode != GameMode.Game)
                return;

            SkiLog.Armed("Upkeep", "Upkeep: ARMED — per run by feature: grooming " +
                         $"{SkiRunUpkeepRates.GroomedPerHaMonth}/ha/month on its cold hectares (a gun run's at depth too), snowmaking +" +
                         $"{SkiRunUpkeepRates.SnowmakingStepPerHaMonth}/ha/month only where its guns make snow, lights +" +
                         $"{SkiRunUpkeepRates.LightsStepPerHaMonth}/ha/month on its cold hectares (gates off = free, summer " +
                         "= free, natural terrain = free), each run's hectares capped at its plan area; cat tracks by plan area: grooming while their guns can " +
                         "run and are not set to Off, snowmaking only while their guns build made snow, lit cat tracks + " +
                         $"{SkiRunUpkeepRates.LightsStepPerHaMonth}/ha/month in their season; charge pass every " +
                         $"{m_Meter.IntervalFrames} sim frames, elapsed-frame accrual " +
                         "with fractional carry; each debit split over the ski areas by their runs' billed rate (the hub's per-run rule) " +
                         "into the guest ledger; charge lines at most one per " +
                         $"LogWindowS={AccrualMeter.LogWindowS:0} s wall clock (a burst is folded into one summary)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRunUpkeepSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Meter.Armed)
                    return;
                // The anchor tick (the first after a load) bills nothing: nothing is owed for the pre-load past
                if (m_Meter.Advance(m_SimulationSystem.frameIndex, out uint elapsed) == AccrualMeter.Step.Pass)
                    Charge(elapsed);
                m_Meter.Tick();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Meter.Fail(nameof(SkiRunUpkeepSystem), " — run upkeep disabled until the next game load. Please report this stack", e);
            }
        }

        private void Charge(uint elapsedFrames)
        {
            if (!m_SnowInjectionSystem.HasMaskMeasurement)
            {
                m_Meter.SetIdle("no injection mask measured yet (injection idle or disabled)");
                return;
            }

            RunUpkeep runs = PisteUpkeepSum();
            RunUpkeep tracks = TrackUpkeepSum();
            float monthlyRate = runs.Total + tracks.Total;
            if (!m_Meter.Begin(monthlyRate, "no active operations — all run gates off (too warm) or no runs placed"))
                return;

            int debit = m_Meter.Accrue(monthlyRate, elapsedFrames, m_TimeSystem.daysPerYear);
            m_MoneyRW.Update(this);
            bool debited = m_Meter.Debit(EntityManager, m_CitySystem.City, debit, m_MoneyRW, Dependency, out JobHandle debitJob);
            Dependency = debitJob;   // the debit is a job, no main-thread wait on the city's money
            if (!debited)
                return;
            if (debit > 0)
                BookPerArea(debit, monthlyRate);
            if (!m_Meter.Billed(monthlyRate, out int rateBucket, out bool force))
                return;
            string body = $"-{debit} this pass (carry {m_Meter.Carry:F2}) — " +
                          $"rate {rateBucket}/month = grooming {runs.GroomedHa:F1} ha × " +
                          $"{SkiRunUpkeepRates.GroomedPerHaMonth} + snowmaking {runs.SnowmakingHa:F1} ha × " +
                          $"{SkiRunUpkeepRates.SnowmakingStepPerHaMonth} + lights {runs.LitHa:F1} ha + {tracks.LitHa:F1} ha of cat track × " +
                          $"{SkiRunUpkeepRates.LightsStepPerHaMonth} + cat tracks: grooming {tracks.GroomedHa:F1} ha × " +
                          $"{SkiRunUpkeepRates.GroomedPerHaMonth}, snowmaking {tracks.SnowmakingHa:F1} ha × " +
                          $"{SkiRunUpkeepRates.SnowmakingStepPerHaMonth}, balance before this debit {AccrualMeter.Balance(m_MoneyRW, m_CitySystem.City)}" +
                          (debit > 0 ? $"; booked to {m_LastSplitAreas} ski area(s)" + (m_LastSplitNotLinked > 0 ? $" + Not linked {m_LastSplitNotLinked}" : "") : "");
            m_Meter.Offer(body, force, debit, rateBucket);
        }

        /// <summary>Splits <paramref name="debit"/> over the ski areas by each bound run's billed rate and books the parts into the
        /// guest ledger (AddRunUpkeep). The parts sum exactly to the debit (SkiResortHistory.SplitDebit). Main thread. No allocation
        /// once the lists have grown to the area count.</summary>
        private void BookPerArea(int debit, float monthlyRate)
        {
            if (m_Counter == null)
                m_Counter = World.GetExistingSystemManaged<SkiGuestCounterSystem>();
            if (m_Counter == null || debit <= 0)
                return;
            // Weights: the one per-run rule (SkiSnowInjectionSystem.PisteUpkeep, also SkiResortStatsSystem.CollectRuns) for every cataloged
            // groomed run, grouped by its gate. For a cat track, SkiRunUpkeepRates.TrackUpkeep (Charge's track rule).
            m_SplitSigns.Clear();
            double bound = 0.0, unbound = 0.0;
            int rows = m_Catalog.RowCount;
            for (int i = 0; i < rows; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (IsFrozen(row.Entity))
                    continue;   // an old run that waits for the conversion choice bills nothing
                if (!row.Features.Groomed)   // natural and unknown (a cat track is groomed)
                    continue;
                double w;
                if (row.Features.IsCatTrack)
                    w = TrackUpkeepOf(row).Total;
                else
                    w = m_SnowInjectionSystem.PisteUpkeep(row.Entity, row.Features, row.AreaM2).Total;
                if (!(w > 0.0) || double.IsInfinity(w))
                    continue;
                if (row.Gate == Entity.Null)
                {
                    unbound += w;
                    continue;
                }
                int s = m_SplitSigns.IndexOf(row.Gate);
                if (s < 0)
                {
                    s = m_SplitSigns.Count;
                    m_SplitSigns.Add(row.Gate);
                    EnsureSplitCapacity(s + 2);
                    m_SplitWeights[s] = 0.0;
                }
                m_SplitWeights[s] += w;
                bound += w;
            }
            int areas = m_SplitSigns.Count;
            int slots = areas + 1;   // the last slot = Not linked: unbound runs + the part of the bill the catalog does not list
            EnsureSplitCapacity(slots);
            m_SplitWeights[areas] = unbound + Math.Max(0.0, monthlyRate - bound - unbound);
            for (int s = 0; s < areas; s++)
                m_SplitCarry[s] = m_SplitCarryOf.TryGetValue(m_SplitSigns[s], out double c) ? c : 0.0;
            m_SplitCarry[areas] = m_SplitCarryNotLinked;
            SkiResortHistory.SplitDebit(debit, m_SplitWeights, m_SplitCarry, m_SplitParts, slots, areas);
            SkiResortLedger ledger = m_Counter.Ledger;
            for (int s = 0; s < areas; s++)
            {
                m_SplitCarryOf[m_SplitSigns[s]] = m_SplitCarry[s];
                ledger.AddRunUpkeep(new EntityRef(m_SplitSigns[s].Index, m_SplitSigns[s].Version), m_SplitParts[s]);
            }
            m_SplitCarryNotLinked = m_SplitCarry[areas];
            ledger.AddRunUpkeep(EntityRef.Null, m_SplitParts[areas]);
            m_LastSplitAreas = areas;
            m_LastSplitNotLinked = m_SplitParts[areas];
        }

        private void EnsureSplitCapacity(int n)
        {
            if (m_SplitWeights.Length >= n)
                return;
            int size = Math.Max(n, m_SplitWeights.Length * 2);
            Array.Resize(ref m_SplitWeights, size);
            Array.Resize(ref m_SplitCarry, size);
            Array.Resize(ref m_SplitParts, size);
        }

        /// <summary>One cataloged cat track's upkeep: SkiRunUpkeepRates.TrackUpkeep with the injection's season and gun work and the
        /// track's gun switch. The one track rule the charge, its per-area booking and the hub's rows read. Main thread.</summary>
        internal static RunUpkeep TrackUpkeepOf(SkiSnowInjectionSystem injection, SkiRunPropSystem props, in SkiRunCatalogSystem.RunRow row)
        {
            if (injection.TryTrailUpkeep(row.Entity, out RunUpkeep trail))   // a cat-track trail bills its segments (TrailSnowRules.Upkeep)
                return trail;
            bool gunsCanRun = injection.CatTrackGunsCanRun(row.Entity, row.NodeBottomM, row.NodeTopM);
            return SkiRunUpkeepRates.TrackUpkeep(row.Features, row.AreaM2, gunsCanRun, props.CatTrackGunsOn(row.Entity),
                gunsCanRun ? injection.CatTrackGunsMakingShare(row.Entity) : 0f);
        }

        private RunUpkeep TrackUpkeepOf(in SkiRunCatalogSystem.RunRow row) => TrackUpkeepOf(m_SnowInjectionSystem, m_RunProps, row);

        private TrailSystem m_TrailsForFreeze;

        private bool IsFrozen(Entity run) =>
            (m_TrailsForFreeze ?? (m_TrailsForFreeze = World.GetOrCreateSystemManaged<TrailSystem>())).IsFrozenArea(run);

        /// <summary>Every cataloged cat track's upkeep by feature, summed. Main thread. No allocation.</summary>
        private RunUpkeep TrackUpkeepSum()
        {
            RunUpkeep sum = default;
            int rows = m_Catalog.RowCount;
            for (int i = 0; i < rows; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (IsFrozen(row.Entity))
                    continue;   // an old run that waits for the conversion choice bills nothing
                if (row.Kind != (int)RunKind.CatTrack)
                    continue;
                RunUpkeep u = TrackUpkeepOf(row);
                sum.GroomedHa += u.GroomedHa;
                sum.SnowmakingHa += u.SnowmakingHa;
                sum.LitHa += u.LitHa;
                sum.Grooming += u.Grooming;
                sum.Snowmaking += u.Snowmaking;
                sum.Lights += u.Lights;
            }
            return sum;
        }

        /// <summary>Every cataloged piste's upkeep by feature, summed (SkiSnowInjectionSystem.PisteUpkeep). Main thread. No allocation.</summary>
        private RunUpkeep PisteUpkeepSum()
        {
            RunUpkeep sum = default;
            int rows = m_Catalog.RowCount;
            for (int i = 0; i < rows; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (IsFrozen(row.Entity))
                    continue;   // an old run that waits for the conversion choice bills nothing
                if (!row.Features.IsPiste || !row.Features.Groomed)
                    continue;
                RunUpkeep u = m_SnowInjectionSystem.PisteUpkeep(row.Entity, row.Features, row.AreaM2);
                sum.GroomedHa += u.GroomedHa;
                sum.SnowmakingHa += u.SnowmakingHa;
                sum.LitHa += u.LitHa;
                sum.Grooming += u.Grooming;
                sum.Snowmaking += u.Snowmaking;
                sum.Lights += u.Lights;
            }
            return sum;
        }
    }
}
