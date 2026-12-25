// Per area: each area sells at its own plan's price and run (SkiLiftTicketSystem.Prices.cs), its window position decides the
// buy hours, and each household is in exactly one area's pool: the area whose target lodge is nearest within reach (all areas' targets,
// copied once per game hour). A standing records the deciding area (SkiSeasonPassArea, pool flag when that area was on the default plan).
// Pre-season pass sale: the ticket system's second job. It is the tapered sale (SkiPassRules): once per game hour per ski
// area while the sale window is open (season months 1-4, August to November for a December winter), one Burst job rates the resident
// households of the area's pool whose own buy hour has come (SkiPassRules.BuyPosition, front-loaded) and that have no standing this season,
// at the price of the window's phase (the slider price, then +15 % from month 3). Every rated household gets a standing (Bought or
// Declined), so the hours are idempotent with no new save state. The first-arrival sale in SkiLiftTicketSystem.cs covers households not in
// the pool, and ends with the window.
// Ordering: the main thread applies the standings as components from the next tick's step 1, PerfScaleRules.SaleRowsPerTick rows per tick (the arrival drain waits until the last slice). So a tick that starts a sale does not
// drain arrivals. They stay in the counter's pending list, and nothing is lost or repeated. The reason: a ticket job in the same window
// could not see the standings and would sell the same household a pass again. The system schedules a sale only with no ticket job in flight.
// Engine notes: EngineNotes/SkiLiftTicketSystem.Presale.md

using System;
using System.Diagnostics;
using Game.Agents;
using Game.Buildings;
using Game.City;
using Game.Citizens;
using Game.Common;
using Game.Economy;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using GameResources = Game.Economy.Resources;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem
    {
        /// <summary>The sale's totals (the job writes one, ApplySale reads it). Offered = rolled in (Bought + CannotPay).</summary>
        private struct SaleResult
        {
            public int Pool, Offered, Bought, CannotPay;
            public int Held;      // households with a pass of this season sold by this area, before this run (counted every run, never saved)
            public int SoldOut;   // buyers the pass limit left out: no pass, no standing, asked again next hour (SaleCollectJob)
            public long Income, Booked;
            public double ChanceSum;
        }

        private EntityQuery m_SaleQuery;
        private SkiDaySystem m_SkiDay;
        private NativeList<PassWrite> m_SaleWrites;   
        private NativeList<float2> m_SaleTargets;        // the area's target lodges (xz), filled by TryCopyPresaleInputs
        private NativeList<byte> m_SaleTargetLines;      // aligned: 1 = a line stop near the lodge
        // Every area's target lodges (xz) with the area's sign, for the nearest-area pool; copied once per game hour (m_AllTargetsHour).
        private NativeList<float2> m_AllTargets;
        private NativeList<Entity> m_AllTargetSigns;
        private NativeList<byte> m_AllSelling;   // aligned: 1 = the area sells passes this hour and has some left
        private NativeList<byte> m_AllSoldOut;   // aligned: 1 = the area has none left (m_SoldOutSigns)
        private NativeList<byte> m_ArrivalSoldOut;   // aligned: the same at this ticket job (CopyArrivalTargets)
        private readonly System.Collections.Generic.HashSet<Entity> m_SoldOutSigns = new System.Collections.Generic.HashSet<Entity>();
        private long m_AllTargetsHour = long.MinValue;
        private double m_AllTargetsMs;
        private readonly System.Collections.Generic.List<Entity> m_AllTargetScratchSigns = new System.Collections.Generic.List<Entity>(4);
        private NativeList<float2> m_AllTargetScratch;
        // The window position (and season) of each area's last APPLIED hourly run, memory only. -1 none this season.
        private readonly System.Collections.Generic.Dictionary<Entity, (int Season, double Pos)> m_SaleApplied =
            new System.Collections.Generic.Dictionary<Entity, (int Season, double Pos)>();
        // Each area's passes in force and its room for guests on one full day, from its last hourly run of the season. Memory only: the first
        // run after a load counts the households again (SkiPassRules, the pass limit).
        private readonly System.Collections.Generic.Dictionary<Entity, (int Season, int Held, int Room, SkiDayLimit By)> m_PassHeld =
            new System.Collections.Generic.Dictionary<Entity, (int Season, int Held, int Room, SkiDayLimit By)>();
        private int m_SaleRoom, m_SaleLimit;   // the scheduled run's
        private SkiDayLimit m_SaleRoomBy;      // what sets its room
        private long m_SaleSoldOutTotal;
        private byte m_SalePool;   // the scheduled run's area sells pool passes (SkiPassPlanRules.PoolFlags)
        private NativeArray<SaleResult> m_SaleResult; 
        private JobHandle m_SaleHandle;
        private bool m_SaleInFlight;
        private bool m_SaleApplying;     // the job is harvested and the standings are applied in slices (ApplySale)
        private int m_SaleApplyAt;
        private double m_SaleApplyMsSum, m_SaleCurWaitMs;
        private SaleResult m_SaleCur;
        private int m_SaleCurDeclined;
        private Entity m_SaleSign;
        private int m_SaleSeasonKey, m_SalePassPrice;
        private double m_SaleScheduleMs;
        // Tapered sale: the game hour (SaleHourKey) each sign last ran in, memory only (a re-run after a load finds the standings).
        private readonly System.Collections.Generic.Dictionary<Entity, long> m_SaleHourOf = new System.Collections.Generic.Dictionary<Entity, long>();
        private double m_SaleWindowPos = -1.0;      // the window position of the scheduled run (SkiPassRules.WindowPosition)
        private SkiPassRules.SalePhase m_SalePhase;  // the phase of the scheduled run
        // The window position of the last APPLIED run is per area (m_SaleApplied, AppliedSalePos). The ticket job's first-arrival
        // sale decides a household only once its buy hour is at or before it (a pool household is the hourly sale's).
        // The day's fold of the hourly runs (one `Passes [sale]` line per game day; the first run of a load writes its own line).
        private int m_SaleDayKey = int.MinValue, m_SaleDayRuns, m_SaleDayPool, m_SaleDayBought, m_SaleDayCannotPay, m_SaleDayDeclined;
        private long m_SaleDayIncome;
        private bool m_SaleFirstLogged;
        // Totals this load, for the dump
        private int m_SalesRun;
        private long m_SalePoolTotal, m_SaleBoughtTotal, m_SaleCannotPayTotal, m_SaleIncomeTotal;
        private double m_SaleLastScheduleMs, m_SaleLastApplyMs, m_SaleLastWaitMs;
        private bool m_SaleJobTimed;   // Options > Diagnostics: the first sale run of this load was completed at once and timed

        private void SaleOnCreate()
        {
            m_SkiDay = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_SaleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Household>(),
                    ComponentType.ReadOnly<PropertyRenter>(),
                    ComponentType.ReadOnly<HouseholdCitizen>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<TouristHousehold>(),
                    ComponentType.ReadOnly<CommuterHousehold>(),
                    ComponentType.ReadOnly<HomelessHousehold>(),
                    ComponentType.ReadOnly<MovingAway>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_SaleWrites = new NativeList<PassWrite>(64, Allocator.Persistent);
            m_SaleTargets = new NativeList<float2>(8, Allocator.Persistent);
            m_SaleTargetLines = new NativeList<byte>(8, Allocator.Persistent);
            m_AllTargets = new NativeList<float2>(16, Allocator.Persistent);
            m_AllTargetSigns = new NativeList<Entity>(16, Allocator.Persistent);
            m_AllSelling = new NativeList<byte>(16, Allocator.Persistent);
            m_AllSoldOut = new NativeList<byte>(16, Allocator.Persistent);
            m_ArrivalSoldOut = new NativeList<byte>(16, Allocator.Persistent);
            m_AllTargetScratch = new NativeList<float2>(8, Allocator.Persistent);
            m_SaleResult = new NativeArray<SaleResult>(1, Allocator.Persistent);
            JobChunkExtensions.EarlyJobInit<SaleJob>();
            IJobExtensions.EarlyJobInit<SaleCollectJob>();
        }

        private void SaleOnDestroy()
        {
            try
            {
                if (m_SaleInFlight)
                    ApplySale(quiet: true);
                m_SaleHandle.Complete();
            }
            catch (Exception)
            {
                // teardown: nothing left to report to
            }
            if (m_SaleWrites.IsCreated) m_SaleWrites.Dispose();
            if (m_SaleTargets.IsCreated) m_SaleTargets.Dispose();
            if (m_SaleTargetLines.IsCreated) m_SaleTargetLines.Dispose();
            if (m_AllTargets.IsCreated) m_AllTargets.Dispose();
            if (m_AllTargetSigns.IsCreated) m_AllTargetSigns.Dispose();
            if (m_AllSelling.IsCreated) m_AllSelling.Dispose();
            if (m_AllSoldOut.IsCreated) m_AllSoldOut.Dispose();
            if (m_ArrivalSoldOut.IsCreated) m_ArrivalSoldOut.Dispose();
            if (m_AllTargetScratch.IsCreated) m_AllTargetScratch.Dispose();
            if (m_SaleResult.IsCreated) m_SaleResult.Dispose();
        }

        private void SaleOnLoad()
        {
            m_SaleHandle.Complete();
            m_SaleInFlight = false;
            m_SaleApplying = false;
            m_SaleApplyAt = 0;
            m_SaleWrites.Clear();
            m_SaleTargets.Clear();
            m_SaleTargetLines.Clear();
            m_AllTargets.Clear();
            m_AllTargetSigns.Clear();
            m_AllSelling.Clear();
            m_AllSoldOut.Clear();
            m_SoldOutSigns.Clear();
            m_AllTargetsHour = long.MinValue;
            m_SaleHourOf.Clear();
            m_SaleWindowPos = -1.0;
            m_SaleApplied.Clear();
            m_PassHeld.Clear();
            m_SaleRoom = m_SaleLimit = -1;
            m_SaleSoldOutTotal = 0;
            m_SaleDayKey = int.MinValue;
            m_SaleDayRuns = m_SaleDayPool = m_SaleDayBought = m_SaleDayCannotPay = m_SaleDayDeclined = 0;
            m_SaleDayIncome = 0;
            m_SaleFirstLogged = false;
            m_SaleSign = Entity.Null;
            m_SalesRun = 0;
            m_SalePoolTotal = m_SaleBoughtTotal = m_SaleCannotPayTotal = m_SaleIncomeTotal = 0;
            m_SaleLastScheduleMs = m_SaleLastApplyMs = m_SaleLastWaitMs = 0.0;
            m_SaleJobTimed = false;
        }

        /// <summary>Step 2c (main thread, after step 1 applied last tick's ticket job). The tapered sale (1.0.3): while the window is open
        /// (SkiPassRules.PhaseOf: Opening or Stepped), starts the hourly run of the first live ski area that has not run this game hour. Nothing
        /// needs to be open: the sale rates the area as if fully open. Returns true when a run was scheduled (the caller skips the arrival drain
        /// this tick, engine notes Ordering). Nothing happens with passes off, no ticket price, outside the window, or a job in flight.</summary>
        private bool TryStartSale()
        {
            if (m_SaleApplying)
                return true;   // the standings are still being applied: hold the arrival drain (no ticket job before they are in)
            if (m_JobInFlight || m_SaleInFlight || PassShare <= 0)
                return false;
            long hour = SaleHourKey();
            foreach (var pair in m_WatchGate)   // every live sign the gate watch knows, open or not
            {
                Entity sign = pair.Key;
                if (m_SaleHourOf.TryGetValue(sign, out long done) && done == hour)
                    continue;
                // The area's own plan: its price now (0 = not on sale there, or its tickets off), phase and window.
                AreaPrice ap = AreaPriceOf(sign);
                int season = ap.Season;
                if (ap.SalePrice <= 0)
                    continue;   // Before or Closed at this area (or its tickets off): nothing this hour
                long t0 = Stopwatch.GetTimestamp();
                PresaleCopy copy = m_SkiDay.TryCopyPresaleInputs(sign, m_SaleTargets, out SkiDayPresaleInputs inputs);
                m_SaleTargetLines.CopyFrom(m_SkiDay.PresaleTargetLines);
                if (copy == PresaleCopy.NotReady)
                    continue;   // the ski-day system or the score has not taken this sign yet: retry next tick
                m_SaleHourOf[sign] = hour;   // this hour is done for the sign either way
                if (copy == PresaleCopy.NoTarget)
                {
                    // No pool here, but the first-arrival sale must still reach the households whose hour has come.
                    m_SaleApplied[sign] = (season, ap.WindowPos);
                    if (!m_SaleFirstLogged)
                    {
                        m_SaleFirstLogged = true;
                        Mod.Log.Info($"Passes [sale] ski area {SkiLog.Ent(sign)} season {season}: no sale this hour — the area has no lodge with a road " +
                                     "near the runs, open or closed; first arrivals buy passes as before (logged once per load)");
                    }
                    continue;
                }
                m_SaleWindowPos = ap.WindowPos;
                m_SalePhase = ap.Phase;
                m_SalePool = SkiPassPlanRules.PoolFlags(ap.R.OnDefault != 0);
                CopyAllTargets(hour);
                ScheduleSale(sign, season, ap, inputs, t0);
                return true;
            }
            return false;
        }

        /// <summary>The applied window position of the area's last hourly run this season, -1 before its first (the first-arrival sale
        /// then waits for it).</summary>
        private double AppliedSalePos(Entity sign, int season)
            => m_SaleApplied.TryGetValue(sign, out var a) && a.Season == season ? a.Pos : -1.0;

        /// <summary>The area's passes in force, its pass limit (SkiPassRules.PassLimit) and what sets the room behind it (None while the price alone leaves no buyer). Both numbers
        /// -1 before the area's first hourly run of this season (and in an area whose sale has no lodge with a
        /// road). Main thread.</summary>
        internal void PassLimitOf(Entity sign, in AreaPrice ap, out int limit, out int held, out SkiDayLimit by)
        {
            limit = held = -1;
            by = SkiDayLimit.None;
            if (!m_PassHeld.TryGetValue(sign, out var h) || h.Season != ap.Season)
                return;
            limit = SkiPassRules.PassLimit(h.Room, ap.LimitDemand);
            held = h.Held;
            by = limit > 0 || h.Room <= 0 ? h.By : SkiDayLimit.None;
        }

        /// <summary>How many passes the area can still sell (the first-arrival sale's cap, per ticket job).</summary>
        private int PassesLeftAt(Entity sign, in AreaPrice ap)
        {
            PassLimitOf(sign, ap, out int limit, out int held, out _);
            return SkiPassRules.PassesLeft(limit, held);
        }

        /// <summary>Passes the ticket job just sold count at once, so the next batch sees them.</summary>
        private void CountHeld(Entity sign, int season, int sold)
        {
            if (m_PassHeld.TryGetValue(sign, out var h) && h.Season == season)
                m_PassHeld[sign] = (h.Season, h.Held + sold, h.Room, h.By);
        }

        /// <summary>Every live area's target lodges with their sign and whether the area sells passes now (AllSelling), once per game hour
        /// (TryCopyPresaleInputs, a sync point per area). An area that is not ready is left out this hour (its households then fall to the
        /// areas that are).</summary>
        private void CopyAllTargets(long hour)
        {
            if (m_AllTargetsHour == hour)
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_AllTargetsHour = hour;
            m_AllTargets.Clear();
            m_AllTargetSigns.Clear();
            m_AllSelling.Clear();
            m_AllSoldOut.Clear();
            m_SoldOutSigns.Clear();
            m_AllTargetScratchSigns.Clear();
            foreach (var pair in m_WatchGate)
                m_AllTargetScratchSigns.Add(pair.Key);
            for (int i = 0; i < m_AllTargetScratchSigns.Count; i++)
            {
                Entity sign = m_AllTargetScratchSigns[i];
                if (m_SkiDay.TryCopyPresaleInputs(sign, m_AllTargetScratch, out SkiDayPresaleInputs _) != PresaleCopy.Ready)
                    continue;
                AreaPrice ap = AreaPriceOf(sign);
                bool soldOut = PassesLeftAt(sign, ap) <= 0;
                if (soldOut)
                    m_SoldOutSigns.Add(sign);
                for (int k = 0; k < m_AllTargetScratch.Length; k++)
                {
                    m_AllTargets.Add(m_AllTargetScratch[k]);
                    m_AllTargetSigns.Add(sign);
                    m_AllSelling.Add((byte)(ap.SalePrice > 0 && !soldOut ? 1 : 0));
                    m_AllSoldOut.Add((byte)(soldOut ? 1 : 0));
                }
            }
            m_AllTargetsMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>The first-arrival sale's lists: the target lodges of the hour, and per area whether it has a pass left NOW. The hour's own
        /// answer is from before its runs: after a load, or in the hour an area sells out, it still reads as open. Returns the length. Main
        /// thread, with no job in flight.</summary>
        private int CopyArrivalTargets()
        {
            CopyAllTargets(SaleHourKey());
            m_ArrivalSoldOut.Clear();
            byte soldOut = 0;
            for (int k = 0; k < m_AllTargetSigns.Length; k++)
            {
                Entity sign = m_AllTargetSigns[k];
                if (k == 0 || sign != m_AllTargetSigns[k - 1])   // an area's lodges stand together in the list
                    soldOut = (byte)(PassesLeftAt(sign, AreaPriceOf(sign)) <= 0 ? 1 : 0);
                m_ArrivalSoldOut.Add(soldOut);
            }
            return m_ArrivalSoldOut.Length;
        }

        /// <summary>The game hour as one key: SkiDayRules.DayKey × 24 + the hour of the day.</summary>
        private long SaleHourKey()
        {
            int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            int h = (int)math.floor(math.clamp(m_TimeSystem.normalizedTime, 0f, 0.99999f) * 24f);
            return (long)day * 24L + h;
        }

        private void ScheduleSale(Entity sign, int season, in AreaPrice ap, in SkiDayPresaleInputs inputs, long t0)
        {
            int passPrice = ap.SalePrice;
            m_JobPrices[sign] = ap;
            m_SaleRoom = inputs.Room;
            m_SaleRoomBy = inputs.RoomBy;
            m_SaleLimit = SkiPassRules.PassLimit(inputs.Room, ap.LimitDemand);
            m_PassAreaLookup.Update(this);
            m_PlayerMoneyLookup.Update(this);
            m_PassLookup.Update(this);
            var transforms = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            var owned = GetBufferLookup<Game.Vehicles.OwnedVehicle>(isReadOnly: true);
            m_SaleWrites.Clear();
            m_SaleResult[0] = default;
            // One total per chunk (unfilteredChunkIndex), summed in chunk order by the collect job; the rows through a queue.
            int chunkCount = m_SaleQuery.CalculateChunkCountWithoutFiltering();
            var chunkResults = new NativeArray<SaleResult>(math.max(chunkCount, 1), Allocator.TempJob);
            var rows = new NativeQueue<PassWrite>(Allocator.TempJob);
            var job = new SaleJob
            {
                EntityType = GetEntityTypeHandle(),
                HouseholdType = GetComponentTypeHandle<Household>(isReadOnly: true),
                RenterType = GetComponentTypeHandle<PropertyRenter>(isReadOnly: true),
                HouseholdCitizenType = GetBufferTypeHandle<HouseholdCitizen>(isReadOnly: true),
                Budget = m_SkiDay.BudgetRefs,
                Passes = m_PassLookup,
                PassAreas = m_PassAreaLookup,
                Transforms = transforms,
                OwnedVehicles = owned,
                HouseholdResources = GetBufferLookup<GameResources>(isReadOnly: true),
                PlayerMoneys = m_PlayerMoneyLookup,
                CityEntity = m_CitySystem.City,
                Targets = m_SaleTargets.AsArray(),
                TargetLines = m_SaleTargetLines.AsArray(),
                AllTargets = m_AllTargets.AsArray(),
                AllTargetSigns = m_AllTargetSigns.AsArray(),
                AllSelling = m_AllSelling.AsArray(),
                AllSoldOut = m_AllSoldOut.AsArray(),
                SoldOut = (byte)(m_SoldOutSigns.Contains(sign) ? 1 : 0),
                Sign = sign,
                Pool = m_SalePool,
                Rows = rows.AsParallelWriter(),
                ChunkResults = chunkResults,
                Inputs = inputs,
                SeasonKey = season,
                Price = ap.R.Ticket,
                Worth = ap.Worth,
                PassPrice = passPrice,
                PassShare = PassShare,
                PassTicket = ap.SeasonTicket,
                ValueLeft = ap.ValueLeft,
                WindowPos = m_SaleWindowPos,
            };
            // Options > Diagnostics, the first run of a load: the vanilla jobs it reads first, then the sale at once, each timed (does a
            // run outlast the 16 frames to the next update, where SystemBase completes it out of sight?). Never without the option.
            bool timeJob = !m_SaleJobTimed && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn;
            JobHandle deps = Dependency;
            long tDeps = 0, tRun = 0;
            if (timeJob)
            {
                tDeps = Stopwatch.GetTimestamp();
                deps.Complete();   // perf-sync-ok: Options > Diagnostics only, the first sale run of a load (timed)
                tRun = Stopwatch.GetTimestamp();
            }
            JobHandle chunkHandle = job.ScheduleParallel(m_SaleQuery, deps);
            JobHandle handle = new SaleCollectJob
            {
                ChunkResults = chunkResults,
                Rows = rows,
                Limit = m_SaleLimit,
                Writes = m_SaleWrites,
                Result = m_SaleResult,
            }.Schedule(chunkHandle);
            chunkResults.Dispose(handle);
            rows.Dispose(handle);
            Dependency = handle;
            if (timeJob)
            {
                handle.Complete();   // perf-sync-ok: Options > Diagnostics only, the first sale run of a load (timed)
                long tDone = Stopwatch.GetTimestamp();
                m_SaleJobTimed = true;
                SaleResult r = m_SaleResult[0];
                Mod.Log.Info($"Passes [sale] job (Options > Diagnostics, the first run of this load, completed at once): waited " +
                             $"{SkiFrameCost.TicksMs(tRun - tDeps):F2} ms for the vanilla jobs it reads (not ours), then the sale ran " +
                             $"{SkiFrameCost.TicksMs(tDone - tRun):F2} ms over {m_SaleQuery.CalculateEntityCountWithoutFiltering()} resident household(s) " +
                             $"in {chunkCount} chunk(s) on the worker threads (pool {r.Pool}, {m_SaleWrites.Length} row(s)); a run longer than the " +
                             "16 simulation frames to the next update would wait there");
            }
            m_SaleHandle = handle;
            m_SaleInFlight = true;
            m_SaleSign = sign;
            m_SaleSeasonKey = season;
            m_SalePassPrice = passPrice;
            m_SaleScheduleMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>Step 1b (main thread): completes the sale job and books the ledger and totals once, then applies the standings in slices
        /// of PerfScaleRules.SaleRowsPerTick rows per tick (a batch AddComponent for the households without a SkiSeasonPass, then
        /// SetComponentData), so a big pool never lands on one frame. Writes the `Passes [season sale]` line with the last slice.
        /// While slices remain the sale stays in flight and TryStartSale holds the arrival drain (no ticket job may run before the
        /// standings are in). <paramref name="quiet"/> (teardown) only counts: no ECS access, no line. <paramref name="all"/> (a load)
        /// applies every remaining row now. Returns true when the sale is finished.</summary>
        private bool ApplySale(bool quiet, bool all = false)
        {
            if (quiet && m_SaleApplying)
            {
                m_SaleWrites.Clear();
                m_SaleApplying = false;
                m_SaleInFlight = false;
                return true;
            }
            if (!m_SaleApplying)
            {
                long tw = Stopwatch.GetTimestamp();
                m_SaleHandle.Complete();
                m_SaleCurWaitMs = SkiFrameCost.Ms(tw);
                SaleResult r = m_SaleResult[0];
                m_SaleCur = r;
                int declinedRows = 0;
                for (int i = 0; i < m_SaleWrites.Length; i++)
                {
                    PassWrite w = m_SaleWrites[i];
                    if (w.Flags != 0 && w.CannotPay == 0)
                        declinedRows++;
                }
                m_SaleCurDeclined = declinedRows;
                m_PassesSold += r.Bought;
                m_PassIncomeTotal += r.Income;
                m_PassesDeclined += declinedRows;
                m_PassesCannotPay += r.CannotPay;
                m_PassSeasonKey = m_SaleSeasonKey;
                m_SalesRun++;
                m_SalePoolTotal += r.Pool;
                m_SaleBoughtTotal += r.Bought;
                m_SaleCannotPayTotal += r.CannotPay;
                m_SaleIncomeTotal += r.Income;
                m_SaleSoldOutTotal += r.SoldOut;
                if (quiet)
                {
                    m_SaleWrites.Clear();
                    m_SaleInFlight = false;
                    return true;
                }
                m_SaleApplying = true;
                if (r.Bought > 0)
                    LockSold(m_SaleSign);
                m_SaleApplyAt = 0;
                m_SaleApplyMsSum = 0.0;
            }
            long ta = Stopwatch.GetTimestamp();
            int first = m_SaleApplyAt;
            int end = all ? m_SaleWrites.Length : PerfScaleRules.SaleSliceEnd(first, m_SaleWrites.Length, PerfScaleRules.SaleRowsPerTick);
            ApplySaleSlice(first, end);   // debit, fee event, ledger and standing of each row in this same frame
            m_SaleApplyAt = end;
            double sliceMs = SkiFrameCost.Ms(ta);
            m_SaleApplyMsSum += sliceMs;
            SkiPerfMeter.Pass(PerfPass.PassSaleSlice, sliceMs);
            if (end < m_SaleWrites.Length)
                return false;
            m_SaleWrites.Clear();
            m_SaleApplyAt = 0;
            m_SaleApplying = false;
            m_SaleInFlight = false;
            m_SaleLastScheduleMs = m_SaleScheduleMs;
            m_SaleLastApplyMs = m_SaleApplyMsSum;
            m_SaleLastWaitMs = m_SaleCurWaitMs;
            m_SaleApplied[m_SaleSign] = (m_SaleSeasonKey, m_SaleWindowPos);
            m_PassHeld[m_SaleSign] = (m_SaleSeasonKey, m_SaleCur.Held + m_SaleCur.Bought, m_SaleRoom, m_SaleRoomBy);
            SaleLines(m_SaleCur, m_SaleCurDeclined, m_SaleApplyMsSum, m_SaleCurWaitMs);
            return true;
        }

        /// <summary>Rows [first, end) of the sale's writes: SkiSeasonPass and SkiSeasonPassArea in one archetype move for households with
        /// neither; a 1.0.3 household that holds SkiSeasonPass alone gets the area on its own. Then the values.</summary>
        private void ApplySaleSlice(int first, int end)
        {
            var addBoth = new NativeList<Entity>(math.max(end - first, 1), Allocator.Temp);
            var addArea = new NativeList<Entity>(8, Allocator.Temp);
            var addPass = new NativeList<Entity>(8, Allocator.Temp);
            for (int i = first; i < end; i++)
            {
                Entity hh = m_SaleWrites[i].Household;
                if (!EntityManager.Exists(hh))
                    continue;
                bool hasPass = EntityManager.HasComponent<SkiSeasonPass>(hh), hasArea = EntityManager.HasComponent<SkiSeasonPassArea>(hh);
                if (!hasPass && !hasArea)
                    addBoth.Add(hh);
                else if (!hasArea)
                    addArea.Add(hh);
                else if (!hasPass)
                    addPass.Add(hh);
            }
            if (addBoth.Length > 0)
                EntityManager.AddComponent(addBoth.AsArray(), new ComponentTypeSet(ComponentType.ReadWrite<SkiSeasonPass>(), ComponentType.ReadWrite<SkiSeasonPassArea>()));
            if (addArea.Length > 0)
                EntityManager.AddComponent(addArea.AsArray(), ComponentType.ReadWrite<SkiSeasonPassArea>());
            if (addPass.Length > 0)
                EntityManager.AddComponent(addPass.AsArray(), ComponentType.ReadWrite<SkiSeasonPass>());
            addBoth.Dispose();
            addArea.Dispose();
            addPass.Dispose();
            int sliceSold = 0;
            long sliceIncome = 0;
            NativeQueue<ServiceFeeSystem.FeeEvent> feeQueue = default;
            bool feeReady = false;
            for (int i = first; i < end; i++)
            {
                PassWrite w = m_SaleWrites[i];
                if (EntityManager.Exists(w.Household) && EntityManager.HasComponent<SkiSeasonPass>(w.Household) &&
                    EntityManager.HasComponent<SkiSeasonPassArea>(w.Household))
                {
                    EntityManager.SetComponentData(w.Household, new SkiSeasonPass(w.SeasonKey, w.PricePaid, w.Flags));
                    EntityManager.SetComponentData(w.Household, new SkiSeasonPassArea(w.Sign, w.Pool));
                    if (w.Flags != 0 || w.PricePaid <= 0 || !EntityManager.HasBuffer<GameResources>(w.Household))
                        continue;
                    // The debit lands with the standing, row by row, in this frame: a save between two slices holds both or neither of a
                    // row, so a load can neither charge a household twice nor skip a charge. The money left can be below what the job saw
                    // (it ran earlier): never below 0, the household pays what it has.
                    DynamicBuffer<GameResources> money = EntityManager.GetBuffer<GameResources>(w.Household);
                    int pay = PerfScaleRules.SalePay(w.PricePaid, EconomyUtils.GetResources(Resource.Money, money));
                    if (pay > 0)
                        EconomyUtils.AddResources(Resource.Money, -pay, money);
                    sliceSold++;
                    sliceIncome += pay;
                    if (!feeReady)
                    {
                        feeQueue = m_ServiceFeeSystem.GetFeeQueue(out JobHandle feeDeps);
                        feeDeps.Complete();   // other jobs write this queue too: wait for them, then enqueue here
                        feeReady = true;
                    }
                    feeQueue.Enqueue(new ServiceFeeSystem.FeeEvent { m_Amount = 1f, m_Cost = pay, m_Resource = FeeLine, m_Outside = false });
                }
            }
            if (feeReady)
                m_ServiceFeeSystem.AddQueueWriter(default);
            if (sliceSold > 0)
            {
                m_Counter.Ledger.AddPasses(Ref(m_SaleSign), sliceSold, sliceIncome, 0, m_SaleSeasonKey, preSeason: true);
                m_FeeBookedTotal += sliceIncome;
            }
        }


        /// <summary>The run's line: the first run of a load in full, then one folded line per game day (the day's runs summed), written by the
        /// first run of the next day or the preload (FlushSaleDay).</summary>
        private void SaleLines(SaleResult r, int declined, double applyMs, double waitMs)
        {
            int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            if (day != m_SaleDayKey)
            {
                FlushSaleDay();
                m_SaleDayKey = day;
            }
            m_SaleDayRuns++;
            m_SaleDayPool += r.Pool;
            m_SaleDayBought += r.Bought;
            m_SaleDayCannotPay += r.CannotPay;
            m_SaleDayDeclined += declined;
            m_SaleDayIncome += r.Income;
            if (m_SaleFirstLogged)
                return;
            m_SaleFirstLogged = true;
            string meanP = r.Pool > 0 ? (r.ChanceSum / r.Pool).ToString("P1", System.Globalization.CultureInfo.InvariantCulture) : "n/a";
            Mod.Log.Info($"Passes [sale] ski area {SkiLog.Ent(m_SaleSign)} season {m_SaleSeasonKey} ({m_SalePhase}, window {m_SaleWindowPos:P0}): pool {r.Pool} resident " +
                         $"household(s) within reach with no standing whose buy hour has come, offered {r.Offered} (rolled in at {PassShare} % × their " +
                         $"ski-day chance as pass holders, mean p {meanP}), bought {r.Bought} +{r.Income} ({m_SalePassPrice} each at the area's lift ticket {AreaPriceOf(m_SaleSign).R.Ticket}, " +
                         $"demand x{AreaPriceOf(m_SaleSign).Demand:0.###} at an average budget, " + (m_SalePool != 0 ? "pool passes of the default plan" : "the area's own plan, good there only") +
                         $", booked as public transportation fees), could not pay {r.CannotPay}, " +
                         $"rolled out {declined}; passes in force here {r.Held + r.Bought} of at most {m_SaleLimit} (a full day's room {m_SaleRoom} x the demand at the early price, set by {m_SaleRoomBy}), " +
                         $"{r.SoldOut} buyer(s) found them sold out; cost: scheduled in {m_SaleScheduleMs:F2} ms (all areas' targets {m_AllTargetsMs:F2} ms, once per game hour), applied in {applyMs:F2} ms, waited {waitMs:F2} ms for the job " +
                         "(once per ski area per game hour while its sale run is open; each household in the pool of its nearest area only; then one line per game day)");
        }

        /// <summary>Writes the day's folded `Passes [sale]` line, if the day had runs. Main thread.</summary>
        private void FlushSaleDay()
        {
            if (m_SaleDayRuns > 0)
                Mod.Log.Info($"Passes [sale] day {m_SaleDayKey}: {m_SaleDayRuns} hourly run(s), pool {m_SaleDayPool} household-hour(s), bought {m_SaleDayBought} " +
                             $"+{m_SaleDayIncome}, could not pay {m_SaleDayCannotPay}, rolled out {m_SaleDayDeclined}; last price {m_SalePassPrice} ({m_SalePhase}), " +
                             $"window {m_SaleWindowPos:P0}, season {m_SaleSeasonKey}; ski area {SkiLog.Ent(m_SaleSign)} passes in force {m_SaleCur.Held + m_SaleCur.Bought} of at most " +
                             $"{m_SaleLimit} (room {m_SaleRoom}), last run sold out for {m_SaleCur.SoldOut}");
            m_SaleDayRuns = m_SaleDayPool = m_SaleDayBought = m_SaleDayCannotPay = m_SaleDayDeclined = 0;
            m_SaleDayIncome = 0;
        }

        /// <summary>One chunk of resident households (m_SaleQuery, ScheduleParallel). For each household it runs: the pool test, the
        /// household's ski-day chance as a pass holder, SkiMoneyRules.PresaleDecision. A buyer is only DECIDED here: the debit, the fee event
        /// and the ledger booking happen with the household's standing in ApplySaleSlice. Queues one PassWrite per pool household and writes
        /// the chunk's totals. Each household is decided by its own index and hashes (no shared random), so the split changes no decision.
        /// Nothing structural.</summary>
        [BurstCompile]
        private struct SaleJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<Household> HouseholdType;
            [ReadOnly] public ComponentTypeHandle<PropertyRenter> RenterType;
            [ReadOnly] public BufferTypeHandle<HouseholdCitizen> HouseholdCitizenType;   // the household's size (SkiBudgetRules)
            public SkiBudgetRules.Refs Budget;
            [ReadOnly] public ComponentLookup<SkiSeasonPass> Passes;
            [ReadOnly] public ComponentLookup<SkiSeasonPassArea> PassAreas;   // who sold the pass (the pass limit counts per selling area)
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public BufferLookup<Game.Vehicles.OwnedVehicle> OwnedVehicles;
            [ReadOnly] public BufferLookup<GameResources> HouseholdResources;   // read only: the debit is the main thread's (ApplySaleSlice), with the standing
            [ReadOnly] public ComponentLookup<PlayerMoney> PlayerMoneys;   // HasComponent(CityEntity) only
            public Entity CityEntity;   // not "City": the lock tool would read the name as Game.City.City
            [ReadOnly] public NativeArray<float2> Targets;
            [ReadOnly] public NativeArray<byte> TargetLines;         // aligned with Targets: 1 = a line stop near the lodge
            [ReadOnly] public NativeArray<float2> AllTargets;        // every ready area's targets ...
            [ReadOnly] public NativeArray<Entity> AllTargetSigns;    // ... and their sign (aligned)
            [ReadOnly] public NativeArray<byte> AllSelling;          // aligned: 1 = that area sells passes now and has some left
            [ReadOnly] public NativeArray<byte> AllSoldOut;          // aligned: 1 = that area had none left at the start of the hour
            public byte SoldOut;                                     // the area of this run had none left at the start of the hour
            public Entity Sign;                                      // the area of this run
            public byte Pool;                                        // SkiPassPlanRules.PoolFlags of the area
            public NativeQueue<PassWrite>.ParallelWriter Rows;
            [NativeDisableParallelForRestriction] public NativeArray<SaleResult> ChunkResults;   // one slot per unfilteredChunkIndex
            public SkiDayPresaleInputs Inputs;
            public int SeasonKey, Price, PassPrice, PassShare;
            public int PassTicket;      // the ticket a household with a budget of 1 judges the pass against (AreaPrice.SeasonTicket)
            public double ValueLeft;    // the season still ahead (SkiBudgetRules.PassDemand)
            public double Worth;        // what a day here is worth (AreaPrice.Worth): the residents' cap grows with it
            public double WindowPos;    // only households whose buy hour is at or before it (SkiPassRules.HourCome)

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                SaleResult res = default;
                bool cityOk = CityEntity != Entity.Null && PlayerMoneys.HasComponent(CityEntity);
                NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                NativeArray<Household> households = chunk.GetNativeArray(ref HouseholdType);
                NativeArray<PropertyRenter> renters = chunk.GetNativeArray(ref RenterType);
                BufferAccessor<HouseholdCitizen> members = chunk.GetBufferAccessor(ref HouseholdCitizenType);
                var each = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);
                while (each.NextEntityIndex(out int i))
                {
                    Entity hh = entities[i];
                    if ((households[i].m_Flags & HouseholdFlags.Commuter) != 0)
                        continue;
                    if (Passes.TryGetComponent(hh, out SkiSeasonPass have))
                    {
                        SkiMoneyRules.PassStanding standing = SkiMoneyRules.PassStandingOf(true, have.m_SeasonKey, have.m_Flags, SeasonKey);
                        if (standing == SkiMoneyRules.PassStanding.Holder && PassAreas.TryGetComponent(hh, out SkiSeasonPassArea sold) && sold.m_Sign == Sign)
                            res.Held++;
                        if (standing != SkiMoneyRules.PassStanding.None)
                            continue;   // decided this season already (holder or declined)
                    }
                    if (!SkiPassRules.HourCome(hh.Index, SeasonKey, WindowPos))
                        continue;   // its buy hour has not come
                    if (!Transforms.TryGetComponent(renters[i].m_Property, out Game.Objects.Transform home))
                        continue;
                    float2 origin = home.m_Position.xz;
                    float d = float.PositiveInfinity;
                    bool line = false;   // of the nearest lodge
                    for (int k = 0; k < Targets.Length; k++)
                    {
                        float to = SkiDayRules.DistanceXZ(origin, Targets[k]);
                        if (!(to < d))
                            continue;
                        d = to;
                        line = k < TargetLines.Length && TargetLines[k] != 0;
                    }
                    if (!SkiDayRules.WithinReach(d, Inputs.Knobs.ReachKm))
                        continue;   // not in this area's pool
                    // In exactly one area's pool, the nearest one that sells (a tie stays in both: the first run decides it).
                    SkiPassRules.OtherAreas others = SkiPassRules.OtherAreas.None;
                    for (int k = 0; k < AllTargets.Length; k++)
                    {
                        if (AllTargetSigns[k] != Sign)
                            others.Add(SkiDayRules.DistanceXZ(origin, AllTargets[k]), AllSelling[k] != 0, AllSoldOut[k] != 0);
                    }
                    if (!others.AskedHere(d, SoldOut != 0, Inputs.Knobs.ReachKm))
                        continue;   // another area's pool
                    bool hasCar = OwnedVehicles.TryGetBuffer(hh, out DynamicBuffer<Game.Vehicles.OwnedVehicle> cars) && cars.Length > 0;
                    SkiDayRules.TravelClass cls = SkiDayRules.ClassOf(d, false, hasCar, hasCar);
                    double conf = SkiDayRules.SaleConfidence(cls, line, Inputs.ConfidenceWalk, Inputs.ConfidenceCar, Inputs.ConfidenceNoCar, Inputs.ConfidenceLine);
                    double chance = SkiDayRules.Chance(SkiDayRules.GuestKind.Resident, Inputs.Attraction, d / 1000.0, 1.0, 0.0, Price,
                                                       Inputs.PriceTolerance, Inputs.SchoolFactor, conf, Inputs.Knobs, true, 1.0, Worth);
                    // The household's budget counts here, in what it pays for the pass, and never again at the gate (a holder has P = 1)
                    double budget = SkiBudgetRules.Resident(households[i].m_Income, renters[i].m_Rent, members[i].Length, Budget);
                    double p = SkiMoneyRules.PresaleProbability(PassShare, chance, SkiBudgetRules.PassDemand(PassPrice, PassTicket, ValueLeft, Worth, budget));
                    int money = 0;
                    bool hasBuffer = HouseholdResources.TryGetBuffer(hh, out DynamicBuffer<GameResources> buffer);
                    if (hasBuffer)
                        money = EconomyUtils.GetResources(Resource.Money, buffer);
                    SkiMoneyRules.PassSaleResult sale = cityOk
                        ? SkiMoneyRules.PresaleDecision(hh.Index, SeasonKey, p, PassPrice, money)
                        : SkiMoneyRules.PassSaleResult.Declined;
                    if ((sale != SkiMoneyRules.PassSaleResult.Bought || !hasBuffer) && !others.NoStands(d))
                        continue;   // no answer kept, the household of a nearer area that does not sell now
                    res.Pool++;
                    res.ChanceSum += p;
                    if (sale == SkiMoneyRules.PassSaleResult.Bought && hasBuffer)
                    {
                        res.Offered++;
                        res.Bought++;
                        res.Income += PassPrice;
                        res.Booked += PassPrice;
                        Rows.Enqueue(new PassWrite { Household = hh, SeasonKey = SeasonKey, PricePaid = PassPrice, Sign = Sign, Pool = others.PassFlags(Pool, d) });
                    }
                    else
                    {
                        bool cannotPay = sale == SkiMoneyRules.PassSaleResult.CannotPay || (sale == SkiMoneyRules.PassSaleResult.Bought && !hasBuffer);
                        if (cannotPay)
                        {
                            res.Offered++;
                            res.CannotPay++;
                        }
                        Rows.Enqueue(new PassWrite
                        {
                            Household = hh,
                            SeasonKey = SeasonKey,
                            PricePaid = PassPrice,
                            Flags = SkiMoneyRules.PassFlagDeclined,
                            CannotPay = (byte)(cannotPay ? 1 : 0),
                            Sign = Sign,
                            Pool = Pool,
                        });
                    }
                }
                ChunkResults[unfilteredChunkIndex] = res;
            }
        }

        /// <summary>After SaleJob: the chunk totals summed in chunk order (the serial job's order), the queued rows listed by household index
        /// (a fixed order whatever thread wrote first; ApplySaleSlice applies them in slices in this order). Buyers beyond the pass limit are
        /// taken out: they get no standing, so they pay day tickets and are asked again next hour (a lower price or more room sells to them).</summary>
        [BurstCompile]
        private struct SaleCollectJob : IJob
        {
            [ReadOnly] public NativeArray<SaleResult> ChunkResults;
            public NativeQueue<PassWrite> Rows;
            public int Limit;   // SkiPassRules.PassLimit, -1 = none
            public NativeList<PassWrite> Writes;
            public NativeArray<SaleResult> Result;

            public void Execute()
            {
                SaleResult sum = default;
                for (int c = 0; c < ChunkResults.Length; c++)
                {
                    SaleResult r = ChunkResults[c];
                    sum.Pool += r.Pool;
                    sum.Offered += r.Offered;
                    sum.Bought += r.Bought;
                    sum.CannotPay += r.CannotPay;
                    sum.Income += r.Income;
                    sum.Booked += r.Booked;
                    sum.ChanceSum += r.ChanceSum;
                    sum.Held += r.Held;
                }
                Writes.Clear();
                while (Rows.TryDequeue(out PassWrite w))
                    Writes.Add(w);
                Writes.Sort(new ByHousehold());
                int left = SkiPassRules.PassesLeft(Limit, sum.Held);
                if (sum.Bought > left)
                {
                    int kept = 0;
                    for (int i = 0; i < Writes.Length; i++)
                    {
                        PassWrite w = Writes[i];
                        if (w.Flags == 0 && left-- <= 0)
                        {
                            sum.SoldOut++;
                            sum.Offered--;
                            sum.Bought--;
                            sum.Income -= w.PricePaid;
                            sum.Booked -= w.PricePaid;
                            continue;
                        }
                        Writes[kept++] = w;
                    }
                    Writes.ResizeUninitialized(kept);
                }
                Result[0] = sum;
            }
        }

        private struct ByHousehold : System.Collections.Generic.IComparer<PassWrite>
        {
            public int Compare(PassWrite a, PassWrite b)
            {
                int c = a.Household.Index.CompareTo(b.Household.Index);
                return c != 0 ? c : a.Household.Version.CompareTo(b.Household.Version);
            }
        }

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakePresaleTypes()
        {
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            GetBufferLookup<Game.Vehicles.OwnedVehicle>(isReadOnly: true);
        }
    }
}
