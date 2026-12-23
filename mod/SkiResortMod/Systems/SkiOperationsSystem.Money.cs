// SkiOperationsSystem, what the player does and pays: buys and sells groomers and pumps, moves a trail in the snowmaking order, closes the
// notice of the free season; and the monthly upkeep of the bought units (the buildings' own upkeep is the game's). Prices: OperationsPrices.
// The actions come from the hub's triggers on the main thread (UIUpdate). A copy of a building made by another mod keeps its count.
// The upkeep accrues per elapsed frame (AccrualMeter, "Operations [charge]" lines). It has no ledger line: like the buildings' own upkeep it
// is part of the hub's Buildings cost (UnitUpkeepOf). It is charged during the free season too.
// Engine notes: EngineNotes/SkiOperationsSystem.md, "Money"

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiOperationsSystem
    {
        private readonly AccrualMeter m_Meter = new AccrualMeter(Tag);
        private ComponentLookup<PlayerMoney> m_MoneyRW;

        /// <summary>++ when the player moved a trail in the snowmaking order.</summary>
        internal int OrderRevision { get; private set; }

        /// <summary>A load writes the folded charge lines of the city being left. Never throws (a throw disables the system).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                m_Meter.Flush();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"{Tag} [charge]: folded charge lines could not be written before the load ({e.GetType().Name}: {e.Message}), non-fatal");
            }
        }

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

        /// <summary>One groomer or pump more (<paramref name="buy"/>) or less at a building. False: not one of ours, at the end of 1 to 4, or
        /// the city cannot pay.</summary>
        internal bool ChangeUnits(Entity building, bool buy, string source)
        {
            if (!m_Game || m_Disabled)
                return false;
            ReadBuildings();
            int at = m_Units.FindIndex(u => u.Building == building);
            if (at < 0)
                return false;
            Unit unit = m_Units[at];
            int count = unit.Count + (buy ? 1 : -1), price = buy ? OperationsPrices.Buy(unit.Shed) : -OperationsPrices.Sell(unit.Shed);
            string what = unit.Shed ? "groomer" : "pump";
            bool fits = count == (unit.Shed ? GroomCapacityRules.ClampGroomers(count) : SnowCapacityRules.ClampPumps(count));
            Entity city = m_City.City;
            if (!fits || city == Entity.Null || !EntityManager.TryGetComponent(city, out PlayerMoney money) || (buy && money.money < price))
            {
                Mod.Log.Info($"{Tag} [refused] {(buy ? "buy" : "sell")} a {what} at {SkiLog.Ent(building)}: it has {unit.Count}{(fits ? $", {price} is not there" : "")} ({source})");
                return false;
            }
            if (buy)
                money.Subtract(price);
            else
                money.Add(-price);
            EntityManager.SetComponentData(city, money);
            if (unit.Shed)
            {
                if (EntityManager.TryGetComponent(building, out SkiGroomingShed shed))
                    EntityManager.SetComponentData(building, shed.WithGroomers((byte)count));
                else
                    EntityManager.AddComponentData(building, new SkiGroomingShed((byte)count));   // SPARE-OK: only in the else of TryGetComponent
            }
            else if (EntityManager.TryGetComponent(building, out SkiPumpHouse house))
                EntityManager.SetComponentData(building, house.WithPumps((byte)count));
            else
                EntityManager.AddComponentData(building, new SkiPumpHouse((byte)count));   // SPARE-OK: only in the else of TryGetComponent
            ReadBuildings();
            Mod.Log.Info($"{Tag} [{(buy ? "buy" : "sell")}] {what} at {SkiLog.Ent(building)}: {unit.Count} to {count}, city {(buy ? "-" : "+")}{Math.Abs(price)} ({source})");
            return true;
        }

        /// <summary>Moves a trail one place in the snowmaking order of its ski area. The first move writes the order the player saw on every
        /// trail with snow guns of the area; from then on a new one goes to the end.</summary>
        internal bool MoveSnow(Entity trail, bool up, string source)
        {
            if (!Ready() || !m_Facts.TryGetValue(trail, out TrailFacts facts) || !facts.Guns)
                return false;
            List<PumpTrail> guns = GunTrailsOf(facts.Area, out List<Entity> of);
            int[] order = SnowCapacityRules.OrderOf(guns);
            if (!SnowCapacityRules.Move(order, of.IndexOf(trail), up))
                return false;
            for (int k = 0; k < order.Length; k++)
            {
                Entity t = of[order[k]];
                m_Facts[t].Rank = k + 1;
                if (!EntityManager.TryGetComponent(t, out SkiSnowOrder held))
                    EntityManager.AddComponentData(t, new SkiSnowOrder(k + 1));   // SPARE-OK: only without a value
                else if (held.m_Rank != k + 1)
                    EntityManager.SetComponentData(t, held.WithRank(k + 1));
            }
            ForgetLooks();
            OrderRevision++;
            Mod.Log.Info($"{Tag} [order] {SkiLog.Ent(trail)} one place {(up ? "up" : "down")} among {order.Length} trail(s) with snow guns ({source})");
            return true;
        }

        /// <summary>The month (0..11) the next open season begins in: the end of the free one.</summary>
        internal int SeasonStartMonth => m_Injection.OpenSeasonStartMonth;

        /// <summary>The calendar's open season, and the snow guns' season, run now.</summary>
        internal bool OpenSeason => m_Injection.OpenSeasonForTrails;
        internal bool GunSeason => m_Injection.GunSeasonForTrails;

        /// <summary>An older city in its free season whose player has not closed the notice.</summary>
        internal bool GraceNotice
        {
            get
            {
                if (!InGrace || !m_HasGrace)
                    return false;
                Entity city = m_City.City;
                return city != Entity.Null && !(EntityManager.TryGetComponent(city, out SkiNoticesClosed closed) &&
                                                (closed.m_Flags & SkiNoticesClosed.OperationsGrace) != 0);
            }
        }

        internal void CloseGraceNotice(string source)
        {
            Entity city = m_City.City;
            if (city == Entity.Null || !GraceNotice)
                return;
            if (EntityManager.TryGetComponent(city, out SkiNoticesClosed closed))
                EntityManager.SetComponentData(city, closed.With(SkiNoticesClosed.OperationsGrace));
            else
                EntityManager.AddComponentData(city, new SkiNoticesClosed(SkiNoticesClosed.OperationsGrace));   // SPARE-OK: only without a value
            Mod.Log.Info($"{Tag} [grace] notice closed for this city ({source})");
        }

        /// <summary>The monthly upkeep of the bought units of one ski area (Null = the buildings of none).</summary>
        internal float UnitUpkeepOf(Entity gate)
        {
            float sum = 0f;
            foreach (Unit u in m_Units)
                if (u.Gate == gate)
                    sum += OperationsPrices.UnitUpkeep(u.Shed, u.Count, u.On);
            return sum;
        }

        /// <summary>One poll of the meter: every AccrualMeter.IntervalFrames the bought units pay their part of the month.</summary>
        private void Charge()
        {
            try
            {
                if (m_Meter.Armed && m_Meter.Advance(m_Simulation.frameIndex, out uint elapsed) == AccrualMeter.Step.Pass)
                    ChargePass(elapsed);
                m_Meter.Tick();
            }
            catch (Exception e)
            {
                m_Meter.Load(false);   // not armed: nothing is billed until the next load
                Mod.Log.Error($"{Tag} !!! the upkeep of groomers and pumps is off until the next load: {e}");
            }
        }

        private void ChargePass(uint elapsed)
        {
            ReadBuildings();
            float rate = 0f;
            int extra = 0;
            foreach (Unit u in m_Units)
            {
                rate += OperationsPrices.UnitUpkeep(u.Shed, u.Count, u.On);
                extra += u.Count - 1;
            }
            if (!m_Meter.Begin(rate, "no bought groomer or pump"))
                return;
            int debit = m_Meter.Accrue(rate, elapsed, m_Time.daysPerYear);
            m_MoneyRW.Update(this);
            bool debited = m_Meter.Debit(EntityManager, m_City.City, debit, m_MoneyRW, Dependency, out JobHandle job);
            Dependency = job;
            if (debited && m_Meter.Billed(rate, out int bucket, out bool force))
                m_Meter.Offer($"-{debit} this pass (carry {m_Meter.Carry:F2}): rate {bucket}/month for {extra} bought groomer(s) and pump(s), " +
                              $"balance before this debit {AccrualMeter.Balance(m_MoneyRW, m_City.City)}", force, debit, bucket);
        }
    }
}
