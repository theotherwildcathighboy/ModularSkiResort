// The coach bill of the Ski Bus Stops. Every stop that SkiDaySystem reads as working (SkiBusRules.IsBilled) bills
// SkiBusRules.MonthlyBill(straight-line distance to its area's nearest hill lodge) per month for each bus it owns, on an AccrualMeter, from
// PlayerMoney. A stop that is closed (off-season, or by the player) or shares the buses of another one pays for none.
// Each stop's share is booked in the ledger under its ski area (SkiResortLedger.AddBusCharge). SkiCoachSystem drives the coach and adds
// no cost of its own.
// Phase: GameSimulation, UpdateAfter<SkiBusChargeSystem, SkiLiftChargeSystem> (Mod.cs): keeps the monthly debits together, not
// load-bearing. GetUpdateInterval 4 equals the lift charge's slot (UpdateSystem.cs:400-431). The real cadence is self-gated. The Editor
// never bills. Engine notes: EngineNotes/SkiBusChargeSystem.md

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
    public sealed partial class SkiBusChargeSystem : GameSystemBase
    {
        private const string IdleNoDepot = "no working depot (none placed, none works, or ski days off)";

        private SimulationSystem m_SimulationSystem;
        private CitySystem m_CitySystem;
        private TimeSystem m_TimeSystem;
        private SkiDaySystem m_SkiDays;
        private SkiGuestCounterSystem m_Counter;
        private SkiCoachSystem m_Coaches;
        private readonly List<SkiDaySystem.DepotView> m_Depots = new List<SkiDaySystem.DepotView>(2);
        private readonly Dictionary<Entity, float> m_RateBySign = new Dictionary<Entity, float>(2);
        private readonly AccrualMeter m_Meter = new AccrualMeter("Bus");   // the bill's gate, carry, idle state and [charge] lines
        private bool m_Disabled;

        /// <summary>The coach bill per month of <paramref name="sign"/>'s working depots at the last charge pass (0 = none). Main thread.</summary>
        internal float MonthlyRateOf(Entity sign) => m_RateBySign.TryGetValue(sign, out float rate) ? rate : 0f;

        private ComponentLookup<Game.City.PlayerMoney> m_MoneyRW;   // the debit job and the log balance

        protected override void OnCreate()
        {
            base.OnCreate();
            m_MoneyRW = GetComponentLookup<Game.City.PlayerMoney>(isReadOnly: false);   // AccrualMeter.Debit
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_Coaches = World.GetOrCreateSystemManaged<SkiCoachSystem>();
            Mod.Log.Info($"{nameof(SkiBusChargeSystem)} created");
        }

        /// <summary>The lift charge's 4-frame slot (engine notes: cadence).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 4;
        }

        /// <summary>A load (or leaving to the menu) writes the folded charge lines of the city being left. Never throws:
        /// GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (Game/GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                m_Meter.Flush();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Bus [charge]: folded charge lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload, so the folded charge lines are written here (LogWindow.cs header). Teardown
        /// never throws.</summary>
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
            m_RateBySign.Clear();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusChargeSystem), perfT0);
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
                m_RateBySign.Clear();   // the hub shows no coach bill that nothing charges
                m_Meter.Fail(nameof(SkiBusChargeSystem), " — coach bill disabled until the next game load. Please report this stack", e);
            }
        }

        private void Charge(uint elapsedFrames)
        {
            m_SkiDays.CopyDepots(m_Depots);
            m_RateBySign.Clear();
            float total = 0f;
            int billed = 0, buses = 0;
            int dpy = m_TimeSystem.daysPerYear;
            SkiResortLedger ledger = m_Counter.Ledger;
            for (int i = 0; i < m_Depots.Count; i++)
            {
                SkiDaySystem.DepotView depot = m_Depots[i];
                if (!SkiBusRules.IsBilled(depot.Verdict))
                    continue;
                int owned = m_Coaches.RidesAlong(depot.Depot) ? 0 : SkiBusStationPlan.Billed(SkiCoachSystem.OwnedBy(EntityManager, depot.Depot), depot.Station, depot.DropOff);
                float rate = owned * SkiBusRules.MonthlyBill(depot.DistanceM);
                total += rate;
                billed++;
                buses += owned;
                m_RateBySign[depot.Sign] = MonthlyRateOf(depot.Sign) + rate;
                ledger?.AddBusCharge(LiftCensusSystem.Ref(depot.Sign), SkiMoneyRules.AccruedShare(rate, elapsedFrames, dpy));
            }
            if (!m_Meter.Begin(total, IdleNoDepot))
                return;
            int debit = m_Meter.Accrue(total, elapsedFrames, dpy);
            m_MoneyRW.Update(this);
            bool debited = m_Meter.Debit(EntityManager, m_CitySystem.City, debit, m_MoneyRW, Dependency, out JobHandle debitJob);
            Dependency = debitJob;   // the debit is a job, no main-thread wait on the city's money
            if (!debited)
                return;
            if (!m_Meter.Billed(total, out int rateBucket, out bool force))
                return;   // the trailing fold is flushed by OnUpdate
            string body = $"-{debit} this pass (carry {m_Meter.Carry:F2}) — rate {rateBucket}/month = {buses} bus(es) of {billed} depot(s) billed " +
                          $"({SkiBusRules.BillFixedPerMonth:F0} + {SkiBusRules.BillPerKmPerMonth:F0} per straight-line km to the area's " +
                          $"nearest hill lodge, per bus), {m_Depots.Count - billed} not working; " +
                          $"balance before this debit {AccrualMeter.Balance(m_MoneyRW, m_CitySystem.City)}";
            m_Meter.Offer(body, force, debit, rateBucket);
        }
    }
}
