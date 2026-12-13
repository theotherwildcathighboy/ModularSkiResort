// The lift running charge: every lift census row bills SkiMoneyRules.LiftRate per month. The charge accrues like the run upkeep and is
// debited from PlayerMoney. Each lift's share is booked in the ledger under its ski area.
// A lift bills in full only while it can run (SkiMoneyRules.LiftChargeBillingOf). It bills 25 % while it is unfinished, while it has had no
// power past the debounce (LiftClosedRule.NoPowerHeld), or while it is held for the season (no counted run in its ski area; a tram runs
// off-season only with a lodge within SkiLiftSpreadRules.TramReachM of its base, its sightseers). The night hold changes no bill.
// Phase: GameSimulation, UpdateAfter<SkiLiftChargeSystem, SkiRunUpkeepSystem> (Mod.cs, keeps the two monthly debits together, not
// load-bearing). GetUpdateInterval 4 = the upkeep's slot (UpdateSystem.cs:400-431). The real cadence is self-gated. Pause stops it.
// A snapshot is a Transform sync point (sign index, TryLiveXz): once per snapshot, never per frame.
// Engine notes: EngineNotes/SkiLiftChargeSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftChargeSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>Charge pass cadence in elapsed sim frames (the upkeep's).</summary>
            public const int ChargeIntervalFrames = 1024;
            /// <summary>Heartbeat: a charge line every Nth pass even at an unchanged rate.</summary>
            public const int LogEveryNthCharge = 32;
            /// <summary>At most one charge line and one state line per this many wall-clock seconds.</summary>
            public const float LogWindowS = 10f;
            /// <summary>Power-signature poll every this many ticks (64 x 4 = 256 sim frames).</summary>
            public const int PowerPollTicks = 64;
            /// <summary>At most one snapshot per this many sim frames.</summary>
            public const int SnapshotMinFrames = 64;
            /// <summary>Lifts listed plain by the first snapshot of a load.</summary>
            public const int StateLinesPerPass = 6;
            /// <summary>Charge passes with at least one lift row timed for the `Lifts [cost]` line.</summary>
            public const int CostPasses = 32;
        }

        /// <summary>One census lift's charge (row id / top, Sign Null = Not linked).</summary>
        internal struct LiftCharge
        {
            public Entity Id, Top, Sign;
            public LiftCensus.State State;
            public bool Powered; // IsPowered(ReadLiftPower(base)) for Complete rows, else true (not read)
            public SkiMoneyRules.LiftBilling Billing;
            public float LengthM, RatePerMonth;
            public byte Type; // SkiCatalog.Lifts index billed (logs, DUMP)
            public bool Closed; // its ski area has no open run (LiftClosedRule, with the one-game-hour hysteresis). False when Not linked
            // Never saved. SeasonClosed: the area's published closed state before the tram's exemption (a summer tram runs for
            // sightseeing; its riders walk without skis). OutOfHours: outside the lift hours (LiftHoursRules.OutOfHours, the hub's
            // "closed for the night"). Rests: outside the hours the carriers run (LiftHoursRules.Rests: from the spin-up before the
            // opening to the closing); ChairPinSystem / TramShuttleSystem hold an empty lift with an empty line then. All false when Not
            // linked or not complete.
            public bool SeasonClosed, OutOfHours, Rests;
            // Never saved. NoPowerHeld: complete and without power past the debounce (LiftClosedRule.NoPowerHeld): it cannot run, bills
            // NoPower (25 %), takes no new line and its line leaves (SkiRiderSystem.ClosedForRiders). TramIntake: a tram with a lodge
            // within SkiLiftSpreadRules.TramReachM of its base (its sightseers' source off-season); true for every other row.
            public bool NoPowerHeld, TramIntake;
        }

        /// <summary>One ski area's lift totals (Entity.Null = Not linked).</summary>
        internal struct ResortLiftCharge
        {
            public float RatePerMonth;
            public int Lifts, Complete, Operating, Full, Reduced;
            public float FullKm, ReducedKm;
            public int NoOpenRun; // of Reduced, the complete lifts billed reduced for no counted run (powered or not)
        }

        private struct LiftKey : IEquatable<LiftKey>
        {
            public Entity Id, Top;
            public LiftKey(Entity id, Entity top) { Id = id; Top = top; }
            public bool Equals(LiftKey o) => Id == o.Id && Top == o.Top;
            public override bool Equals(object obj) => obj is LiftKey k && Equals(k);
            public override int GetHashCode() => (Id.GetHashCode() * 397) ^ Top.GetHashCode();
        }

        private const string IdleNotArmed = "not armed (not in a city)";
        private const string IdleFirstPass = "first charge pass pending";
        private const string IdleNoLifts = "no lifts";
        private const string IdleCensusOff = "lift census not running";
        private const string IdleDisabled = "disabled after an exception (see the !!! line)";
        private const string WhyLoad = "load";
        private const string WhyPass = "charge pass";
        private const string WhyCensus = "lift census changed";
        private const string WhyPower = "lift power changed";

        // TimeSystem.kTicksPerDay (Game.Simulation/TimeSystem.cs:18) copied into a static field so the arm-time check against
        // SkiMoneyRules.TicksPerDay is not a constant expression (no unreachable-code warning).
        private static readonly int s_GameTicksPerDay = TimeSystem.kTicksPerDay;

        /// <summary>The monthly rate of the last charge pass. 0 while idle.</summary>
        public float LastMonthlyRate { get; private set; }

        /// <summary>"" while billing. Otherwise: why nothing is billed.</summary>
        public string IdleReason { get; private set; } = IdleNotArmed;

        /// <summary>++ when any LiftCharge / ResortLiftCharge changed.</summary>
        internal int Revision { get; private set; }

        /// <summary>The charge of census row (<paramref name="id"/>, <paramref name="top"/>).</summary>
        internal bool TryGetLift(Entity id, Entity top, out LiftCharge charge)
        {
            return m_Lifts.TryGetValue(new LiftKey(id, top), out charge);
        }

        /// <summary>The lift between stations <paramref name="stationA"/> and <paramref name="stationB"/> (either order, a census row's
        /// {Base, Top}) is closed. Its ski area has no open run (LiftClosedRule, the same area state the reduced billing reads, with the
        /// one-game-hour hysteresis). False for an unknown pair, a lift with no ski area and while no snapshot exists. Read by
        /// ChairPinSystem.IsLoopClosed and TramShuttleSystem.IsClosed (main thread). The set is empty unless an area is closed, so the
        /// common call is one empty-set test.</summary>
        internal bool IsLiftClosed(Entity stationA, Entity stationB)
        {
            return m_ClosedPairs.Count > 0 && m_ClosedPairs.Contains(PairKey(stationA, stationB));
        }

        /// <summary>An order-free signature of the closed pairs (IsLiftClosed): it moves when a season hold starts or ends. The attraction
        /// system mixes it into its state poll, so a lift's summer value follows its hold (r152). Main thread.</summary>
        internal int ClosedSignature
        {
            get
            {
                unchecked
                {
                    int h = m_ClosedPairs.Count;
                    foreach ((Entity a, Entity b) in m_ClosedPairs)
                        h += (a.Index * 397 ^ a.Version) * 31 + (b.Index * 397 ^ b.Version);
                    return h;
                }
            }
        }

        /// <summary>The ski area of <paramref name="sign"/> is closed: LiftClosedRule's published state of the last snapshot (no counted
        /// run, held one game hour), the state its loop lifts hold for. False for Entity.Null, an area not observed yet and before any
        /// snapshot. Read by SkiPatrolSweepSystem (a hill that closed since the patrol's call). Main thread.</summary>
        internal bool IsAreaClosed(Entity sign)
        {
            return sign != Entity.Null && m_AreaClosed.TryGetValue(sign, out AreaClosedState st) && LiftClosedRule.ClosedFor(true, st);
        }

        /// <summary>The lift's ski area is closed for the season (its published closed state, the tram included: LiftCharge.SeasonClosed).
        /// The boot walk to and from such a lift carries no skis (a summer sightseer). False for an unknown pair. Main thread.</summary>
        internal bool IsSeasonClosedAt(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairSeasonClosed);

        /// <summary>The lift is outside its lift hours now (LiftCharge.OutOfHours): the hub's "closed for the night". Main thread.</summary>
        internal bool IsOutOfHours(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairOutOfHours);

        /// <summary>The lift's carriers may rest now (LiftCharge.Rests): ChairPinSystem / TramShuttleSystem hold it once its carriers
        /// and its line are empty (LiftLoopHold.IdleForGate). Main thread.</summary>
        internal bool RestsOutOfHours(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairRests);

        /// <summary><paramref name="station"/> is a base or top of a lift whose area is closed for the season: a boot walk to or
        /// from it carries no skis or board. Main thread.</summary>
        internal bool IsSeasonClosedStation(Entity station) => station != Entity.Null && m_SeasonStations.Contains(station);

        private const byte PairSeasonClosed = 1, PairOutOfHours = 2, PairRests = 4, PairNoPower = 8;

        /// <summary>The lift cannot run for want of power (LiftCharge.NoPowerHeld, past the debounce). Main thread.</summary>
        internal bool IsNoPowerHeld(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairNoPower);

        /// <summary><paramref name="lodge"/> stands within SkiLiftSpreadRules.TramReachM of a complete tram's base: off-season it stays
        /// open for the sightseers (OffSeasonStaffSystem). False before the first snapshot. Main thread.</summary>
        internal bool ServesTram(Entity lodge) => lodge != Entity.Null && m_TramLodges.Contains(lodge);

        /// <summary><paramref name="lodge"/> stands within TramReachM of a complete tram that carries sightseers now
        /// (SkiMoneyRules.TramSellsRides: powered, inside its lift hours, not closed by the player): a guest arriving there while no
        /// trail is open pays the sightseeing fare (SkiMoneyRules.SightseeingFare). False before the first snapshot. Main thread.</summary>
        internal bool TakesSightseers(Entity lodge) => lodge != Entity.Null && m_SightseeingLodges.Contains(lodge);

        private bool PairFlag(Entity a, Entity b, byte flag) =>
            m_PairFlags.Count > 0 && m_PairFlags.TryGetValue(PairKey(a, b), out byte f) && (f & flag) != 0;

        /// <summary>The station pair, ordered by (Index, Version): one key either way round (ChairPinSystem.HoldKey's order).</summary>
        private static (Entity, Entity) PairKey(Entity a, Entity b)
        {
            bool aFirst = a.Index < b.Index || (a.Index == b.Index && a.Version <= b.Version);
            return aFirst ? (a, b) : (b, a);
        }

        /// <summary>The lift totals of <paramref name="signOrNull"/> (Entity.Null = Not linked).</summary>
        internal bool TryGetResort(Entity signOrNull, out ResortLiftCharge charge)
        {
            return m_Resorts.TryGetValue(signOrNull, out charge);
        }

        private SimulationSystem m_SimulationSystem;
        private CitySystem m_CitySystem;
        private TimeSystem m_TimeSystem;
        private LiftCensusSystem m_Census;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortAttractivenessSystem m_Attractiveness; // the area's run state per snapshot
        private Game.UI.NameSystem m_NameSystem;
        private EntityQuery m_SignQuery;

        private Dictionary<LiftKey, LiftCharge> m_Lifts = new Dictionary<LiftKey, LiftCharge>();
        private Dictionary<LiftKey, LiftCharge> m_LiftsNext = new Dictionary<LiftKey, LiftCharge>();
        private List<LiftCharge> m_LiftList = new List<LiftCharge>(); // census row order (logs, DUMP)
        private List<LiftCharge> m_LiftListNext = new List<LiftCharge>();
        private List<Entity> m_LiftBases = new List<Entity>(); // the row's base station, aligned with m_LiftList
        private List<Entity> m_LiftBasesNext = new List<Entity>();
        private Dictionary<Entity, ResortLiftCharge> m_Resorts = new Dictionary<Entity, ResortLiftCharge>();
        private Dictionary<Entity, ResortLiftCharge> m_ResortsNext = new Dictionary<Entity, ResortLiftCharge>();
        private readonly List<Entity> m_ResortOrder = new List<Entity>(); // signs by Index / Version, Not linked last
        private readonly List<LiftCensus.Row> m_Rows = new List<LiftCensus.Row>();
        // The per-area closed state with its hysteresis (carried snapshot to snapshot. An area with no lift row is dropped). Also the
        // published set of closed lifts' station pairs (PairKey order), swapped with its Next like the tables above.
        private Dictionary<Entity, AreaClosedState> m_AreaClosed = new Dictionary<Entity, AreaClosedState>();
        private Dictionary<Entity, AreaClosedState> m_AreaClosedNext = new Dictionary<Entity, AreaClosedState>();
        private HashSet<(Entity, Entity)> m_ClosedPairs = new HashSet<(Entity, Entity)>();
        private HashSet<(Entity, Entity)> m_ClosedPairsNext = new HashSet<(Entity, Entity)>();
        // The season and lift-hours flags of each complete linked lift by station pair (PairSeasonClosed | PairOutOfHours | PairRests)
        private Dictionary<(Entity, Entity), byte> m_PairFlags = new Dictionary<(Entity, Entity), byte>();
        private Dictionary<(Entity, Entity), byte> m_PairFlagsNext = new Dictionary<(Entity, Entity), byte>();
        private HashSet<Entity> m_SeasonStations = new HashSet<Entity>();      // Both stations of every SeasonClosed lift
        private HashSet<Entity> m_SeasonStationsNext = new HashSet<Entity>();
        // The first frame each complete lift was seen without power (carried snapshot to snapshot; a powered or gone row drops out)
        private Dictionary<LiftKey, uint> m_UnpoweredSince = new Dictionary<LiftKey, uint>();
        private Dictionary<LiftKey, uint> m_UnpoweredSinceNext = new Dictionary<LiftKey, uint>();
        // The lodges within TramReachM of a complete tram's base (ServesTram), and this snapshot's lodge spots (built once, only with a tram)
        private HashSet<Entity> m_TramLodges = new HashSet<Entity>();
        private HashSet<Entity> m_TramLodgesNext = new HashSet<Entity>();
        // The lodges within TramReachM of a complete tram that can run (not held for power): their guests pay the sightseeing fare while
        // no trail is open (TakesSightseers, SkiLiftTicketSystem)
        private HashSet<Entity> m_SightseeingLodges = new HashSet<Entity>();
        private HashSet<Entity> m_SightseeingLodgesNext = new HashSet<Entity>();
        private readonly List<(Entity Lodge, float2 Xz)> m_LodgeSpots = new List<(Entity, float2)>();
        private readonly List<Entity> m_LinkScratch = new List<Entity>(), m_LinkSignScratch = new List<Entity>();
        private bool m_LodgeSpotsBuilt;
        private OffSeasonStaffSystem m_OffSeason;   // lazily (IsClosedByResort: a lodge the resort closed still counts for a tram)
        private readonly SkiResortIndex m_Index = new SkiResortIndex();
        private float m_TotalRate, m_TotalFullKm, m_TotalReducedKm;
        private int m_TotalFull, m_TotalReduced;
        private int m_TotalNoOpenRun; // of m_TotalReduced, billed reduced for no counted run

        // Per-load state, reset in OnGameLoadingComplete.
        private bool m_Armed, m_Disabled, m_ErrorLogged, m_CityWarned;
        private bool m_ChargeFrameValid;
        private uint m_LastChargeFrame, m_LastSnapshotFrame;
        private float m_CarryFraction;
        private long m_ChargeCounter;
        private int m_LastLoggedMonthlyRate;
        private string m_LastIdleReason;
        private string m_SnapshotDue;
        private string m_LastSnapshotWhy = "-";
        private int m_SnapshotCensusRevision, m_SnapshotPowerSignature;
        private bool m_ListedThisLoad;
        private int m_PollTicks, m_Snapshots, m_PowerSnapshots, m_Polls;
        private int m_CostPolls; // polls timed for `Lifts [cost]` (the last snapshot had a lift row)
        private double m_PollSumMs; // summed over those polls only
        private int m_CostPasses;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;

        // The charge lines and the per-lift state lines are folded separately.
        private readonly FoldedLog m_ChargeLog = new FoldedLog("Lifts [charge] ", "charge line(s)", Tuning.LogWindowS,
            w => $"debit {w.Range(0, "F0")} per pass, rate {w.Range(1, "F0")}/month");
        private readonly FoldedLog m_StateLog = new FoldedLog("Lifts [state] ", "lift change(s)", Tuning.LogWindowS);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            // No cycle (the attractiveness system reads the lift census, never this system).
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            m_SignQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Buildings.Park>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            Mod.Log.Info($"{nameof(SkiLiftChargeSystem)} created");
        }

        /// <summary>The run upkeep's 4-frame slot (engine notes: cadence).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 4;
        }

        /// <summary>A load (or leaving to the menu) writes the folded lines of the city being left. Never throws:
        /// GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (Game/GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                FlushFolds(all: true);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Lifts [charge]: folded lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload. The code writes the folds here (LogWindow.cs header). Teardown never
        /// throws.</summary>
        protected override void OnDestroy()
        {
            try
            {
                FlushFolds(all: true);
            }
            catch (Exception)
            {
            }
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_ErrorLogged = false;
            m_CityWarned = false;
            m_ChargeFrameValid = false;
            m_LastChargeFrame = m_LastSnapshotFrame = 0;
            m_CarryFraction = 0f;
            m_ChargeCounter = 0;
            m_LastLoggedMonthlyRate = -1;
            m_LastIdleReason = null;
            m_SnapshotDue = null;
            m_SnapshotCensusRevision = 0;
            m_SnapshotPowerSignature = 0;
            m_ListedThisLoad = false;
            m_PollTicks = m_Snapshots = m_PowerSnapshots = m_Polls = 0;
            m_CostPolls = 0;
            m_PollSumMs = 0.0;
            m_CostPasses = 0;
            m_CostSumMs = m_CostMaxMs = 0.0;
            m_CostLogged = false;
            m_ChargeLog.Reset(); // flushed in OnGamePreload. Nothing carries over
            m_StateLog.Reset();
            ClearSnapshot();
            m_LastSnapshotWhy = "-";
            Revision++; // the tables were emptied (readers compare for equality)
            LastMonthlyRate = 0f;
            IdleReason = IdleNotArmed;

            if (mode != GameMode.Game)
                return;

            m_Armed = true;
            IdleReason = IdleFirstPass;
            if (s_GameTicksPerDay != SkiMoneyRules.TicksPerDay)
                Mod.Log.Warn($"Lifts [charge]: TimeSystem.kTicksPerDay is {s_GameTicksPerDay}, SkiMoneyRules.TicksPerDay " +
                             $"{SkiMoneyRules.TicksPerDay} — the month length of the lift charge and the ledger is off (rebuild the mod)");
            SkiLog.Armed("Lifts [charge]", $"Lifts [charge]: ARMED — per lift per month {SkiMoneyRules.LiftFixedPerMonth:F0} + " +
                         $"{SkiMoneyRules.LiftPerKmPerMonth:F0}/km of line ({TypeRatesText()}); reduced to " +
                         $"{SkiMoneyRules.LiftReducedShare * 100f:F0} % while unfinished or while held for its ski area's season (no counted run; " +
                         "a summer tram with a lodge in reach runs and bills in full; no power past the debounce 25 %; the night hold changes no bill); ski area within {SkiRunOwnershipSystem.TetherMeters:F0} m; charge pass every " +
                         $"{Tuning.ChargeIntervalFrames} sim frames; LogWindowS={Tuning.LogWindowS:0} (one folded line per window)");
        }

        protected override void OnUpdate()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;

                uint frame = m_SimulationSystem.frameIndex;
                if (!m_ChargeFrameValid)
                {
                    // First tick after load anchors the meter (nothing owed for the pre-load past) and takes the first snapshot. So the gate and
                    // the hub have lift numbers at once.
                    m_ChargeFrameValid = true;
                    m_LastChargeFrame = frame;
                    m_PollTicks = 0;
                    Snapshot(frame, WhyLoad);
                    return;
                }

                uint elapsed = frame - m_LastChargeFrame; // wrap-safe
                if (elapsed >= (uint)Tuning.ChargeIntervalFrames)
                {
                    m_LastChargeFrame = frame;
                    long t0 = Stopwatch.GetTimestamp();
                    if (frame - m_LastSnapshotFrame >= (uint)Tuning.SnapshotMinFrames)
                        Snapshot(frame, WhyPass);
                    Charge(elapsed);
                    RecordPassCost(SkiFrameCost.Ms(t0));
                }
                else
                {
                    // Between passes: the census revision (an int compare) and the power poll (every 256 frames).
                    if (++m_PollTicks >= Tuning.PowerPollTicks)
                    {
                        m_PollTicks = 0;
                        if (m_Census.IsArmed)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            int signature = m_Census.ComputePowerSignature();
                            if (m_Rows.Count > 0)
                            {
                                // the cost line times only polls with a lift to read
                                m_PollSumMs += SkiFrameCost.Ms(t0);
                                m_CostPolls++;
                            }
                            m_Polls++;
                            if (signature != m_SnapshotPowerSignature && m_SnapshotDue == null)
                                m_SnapshotDue = WhyPower;
                        }
                    }
                    if (m_SnapshotDue == null && m_Census.Revision != m_SnapshotCensusRevision)
                        m_SnapshotDue = WhyCensus;
                    if (m_SnapshotDue != null && frame - m_LastSnapshotFrame >= (uint)Tuning.SnapshotMinFrames)
                    {
                        if (ReferenceEquals(m_SnapshotDue, WhyPower))
                            m_PowerSnapshots++;
                        Snapshot(frame, m_SnapshotDue);
                    }
                }

                if (m_StateLog.Count > 0 || m_ChargeLog.Count > 0)
                    FlushFolds(all: false);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                LastMonthlyRate = 0f;
                IdleReason = IdleDisabled;
                ClearSnapshot();
                Revision++;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiLiftChargeSystem)} EXCEPTION — lift charge disabled until the next game " +
                                  $"load. Please report this stack:\n{e}");
                }
            }
        }

        private void Snapshot(uint frame, string why)
        {
            m_LastSnapshotFrame = frame;
            m_LastSnapshotWhy = why;
            m_SnapshotDue = null;
            m_Snapshots++;
            m_SnapshotCensusRevision = m_Census.Revision;

            m_LiftsNext.Clear();
            m_LiftListNext.Clear();
            m_LiftBasesNext.Clear();
            m_ResortsNext.Clear();
            m_AreaClosedNext.Clear();
            m_ClosedPairsNext.Clear();
            m_PairFlagsNext.Clear();
            m_SeasonStationsNext.Clear();
            m_UnpoweredSinceNext.Clear();
            m_TramLodgesNext.Clear();
            m_SightseeingLodgesNext.Clear();
            m_LodgeSpotsBuilt = false;
            double hour = SkiDayRules.HourOf(m_TimeSystem.normalizedTime);   // The lift hours of this snapshot
            float total = 0f, fullKm = 0f, reducedKm = 0f;
            int full = 0, reduced = 0, noOpenRun = 0;

            bool censusOn = m_Census.IsArmed;
            if (censusOn)
            {
                m_Census.CopyRows(m_Rows);
                // The sign index (a Park-building walk with a writer sync) feeds only Resolve(row). With no lift rows, nothing reads it.
                if (m_Rows.Count > 0)
                    BuildSignIndex();
                else
                    m_Index.Clear();
            }
            else
            {
                m_Rows.Clear();
            }

            for (int k = 0; k < m_Rows.Count; k++)
            {
                LiftCensus.Row r = m_Rows[k];
                Entity id = LiftCensusSystem.Ent(r.Id), top = LiftCensusSystem.Ent(r.Top), baseStation = LiftCensusSystem.Ent(r.Base);
                Entity sign = Resolve(r);
                bool complete = r.State == LiftCensus.State.Complete;
                bool powered = !complete || IsPowered(baseStation); // read only for Complete rows (engine notes: power)
                // The area's run state, read only where it can matter (complete. The rule ignores it otherwise, so the short cut changes no
                // result). An unpowered complete lift is billed like a powered one, so its area is read too. The same read (AreaRunState) also
                // steps the area's closed state, once per area per snapshot.
                bool areaRunOpen = AreaRunState(sign, frame, out bool areaClosed);
                // A Shuttle type (the tram, sightseeing) runs with no open run: never closed, so it bills in full. A held lift bills
                // NoOpenRun at LiftClosedRule.NoOpenRunShare (25 %).
                LiftTypeDef def = SkiCatalog.LiftByIndex(r.Type) ?? SkiCatalog.Lifts[0];
                bool seasonClosed = complete && areaClosed;   // Before the tram's exemption (its sightseers walk without skis)
                // A tram runs off-season only with a lodge in reach of its base (its sightseers); without one it holds like a chairlift
                bool tramIntake = !complete || def.Mover != MoverKind.Shuttle || TramLodgeNear(baseStation);
                areaClosed = LiftClosedRule.ClosedForLift(areaClosed, def, tramIntake);
                bool areaOpen = !complete || LiftClosedRule.AreaOpenForBilling(areaRunOpen, areaClosed);   // AreaClosed: the lift's own hold
                // A lift that cannot run bills the held share: no power past the debounce (a blip keeps the full rate)
                bool noPowerHeld = NoPowerHeldNow(new LiftKey(id, top), complete, powered, frame);
                SkiMoneyRules.LiftBilling billing = SkiMoneyRules.LiftChargeBillingOf(complete, noPowerHeld, areaOpen);
                // The row type's two rate numbers. An untyped row bills as fixed-grip (Lifts[0]) (def: above).
                float rate = SkiMoneyRules.LiftRate(billing, r.LengthM, def.FixedPerMonth, def.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(def));
                float km = math.isfinite(r.LengthM) && r.LengthM > 0f ? r.LengthM / 1000f : 0f;
                var lc = new LiftCharge
                {
                    Id = id,
                    Top = top,
                    Sign = sign,
                    State = r.State,
                    Powered = powered,
                    Billing = billing,
                    LengthM = r.LengthM,
                    RatePerMonth = rate,
                    Type = (byte)def.Index,
                    Closed = areaClosed,
                    SeasonClosed = seasonClosed,
                    NoPowerHeld = noPowerHeld,
                    TramIntake = tramIntake,
                };
                // The lift hours of a complete linked lift (the area's night run moves the closing to 21:00)
                if (complete && sign != Entity.Null)
                {
                    double close = SkiDayRules.CloseHourOf(AreaNightRun(sign));
                    lc.OutOfHours = LiftHoursRules.OutOfHours(hour, close);
                    lc.Rests = LiftHoursRules.Rests(hour, close);
                }
                // The sightseeing fare (TakesSightseers): only while this tram carries sightseers now, inside its hours and not closed
                // by the player at either station (a closed or sleeping tram sells no ride)
                if (SkiMoneyRules.TramSellsRides(complete, def.Mover == MoverKind.Shuttle, tramIntake, noPowerHeld, lc.OutOfHours,
                                                 PlayerClosed(baseStation) || PlayerClosed(top)))
                    AddSightseeingLodges(baseStation);
                if (areaClosed && !r.Base.IsNull && !r.Top.IsNull)
                    m_ClosedPairsNext.Add(PairKey(baseStation, top));
                byte pairFlags = (byte)((lc.SeasonClosed ? PairSeasonClosed : 0) | (lc.OutOfHours ? PairOutOfHours : 0) | (lc.Rests ? PairRests : 0) |
                                        (lc.NoPowerHeld ? PairNoPower : 0));
                if (pairFlags != 0 && !r.Base.IsNull && !r.Top.IsNull)
                    m_PairFlagsNext[PairKey(baseStation, top)] = pairFlags;
                if (lc.SeasonClosed && !r.Base.IsNull && !r.Top.IsNull)
                {
                    m_SeasonStationsNext.Add(baseStation);
                    m_SeasonStationsNext.Add(top);
                }
                m_LiftsNext[new LiftKey(id, top)] = lc;
                m_LiftListNext.Add(lc);
                m_LiftBasesNext.Add(baseStation);

                m_ResortsNext.TryGetValue(sign, out ResortLiftCharge rc);
                rc.RatePerMonth += rate;
                rc.Lifts++;
                if (complete)
                    rc.Complete++;
                if (SkiMoneyRules.LiftOperating(complete, powered))
                    rc.Operating++;
                if (billing == SkiMoneyRules.LiftBilling.Full)
                {
                    rc.Full++;
                    rc.FullKm += km;
                    full++;
                    fullKm += km;
                }
                else
                {
                    rc.Reduced++;
                    rc.ReducedKm += km;
                    reduced++;
                    reducedKm += km;
                    if (billing == SkiMoneyRules.LiftBilling.NoOpenRun)
                    {
                        rc.NoOpenRun++;
                        noOpenRun++;
                    }
                }
                m_ResortsNext[sign] = rc;
                total += rate;
            }
            m_SnapshotPowerSignature = censusOn ? m_Census.ComputePowerSignature() : 0;

            bool changed = m_LiftsNext.Count != m_Lifts.Count;
            if (!changed)
            {
                foreach (var pair in m_LiftsNext)
                {
                    if (!m_Lifts.TryGetValue(pair.Key, out LiftCharge old) || !Same(old, pair.Value))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            LogTransitions();

            Swap(ref m_Lifts, ref m_LiftsNext);
            Swap(ref m_LiftList, ref m_LiftListNext);
            Swap(ref m_LiftBases, ref m_LiftBasesNext);
            Swap(ref m_Resorts, ref m_ResortsNext);
            Swap(ref m_AreaClosed, ref m_AreaClosedNext);
            Swap(ref m_ClosedPairs, ref m_ClosedPairsNext);
            Swap(ref m_PairFlags, ref m_PairFlagsNext);
            Swap(ref m_SeasonStations, ref m_SeasonStationsNext);
            Swap(ref m_UnpoweredSince, ref m_UnpoweredSinceNext);
            Swap(ref m_TramLodges, ref m_TramLodgesNext);
            Swap(ref m_SightseeingLodges, ref m_SightseeingLodgesNext);
            m_TotalRate = total;
            m_TotalFull = full;
            m_TotalReduced = reduced;
            m_TotalNoOpenRun = noOpenRun;
            m_TotalFullKm = fullKm;
            m_TotalReducedKm = reducedKm;
            FillResortOrder();
            if (changed)
                Revision++;
        }

        /// <summary>The first snapshot of a load lists every lift plain (at most Tuning.StateLinesPerPass). Later snapshots offer each
        /// changed lift to m_StateLog. Compares the next table (m_LiftListNext) with the published one (m_Lifts). A lift that left the
        /// census writes nothing here (the census logs it, the charge line shows the new rate).</summary>
        private void LogTransitions()
        {
            if (!m_ListedThisLoad)
            {
                if (m_LiftListNext.Count == 0 && !m_Census.IsArmed)
                    return; // list the lifts once the census answers
                m_ListedThisLoad = true;
                int shown = Math.Min(Tuning.StateLinesPerPass, m_LiftListNext.Count);
                for (int i = 0; i < shown; i++)
                    Mod.Log.Info("Lifts [state] " + StateBody(m_LiftListNext[i], m_LiftBasesNext[i]));
                if (m_LiftListNext.Count > shown)
                    Mod.Log.Info($"Lifts [state] … and {m_LiftListNext.Count - shown} more lift change(s) this pass (see the DUMP)");
                return;
            }

            for (int i = 0; i < m_LiftListNext.Count; i++)
            {
                LiftCharge next = m_LiftListNext[i];
                if (m_Lifts.TryGetValue(new LiftKey(next.Id, next.Top), out LiftCharge old) &&
                    old.State == next.State && old.Powered == next.Powered && old.Billing == next.Billing && old.Closed == next.Closed &&
                    old.Sign == next.Sign && math.round(old.RatePerMonth) == math.round(next.RatePerMonth))
                    continue;
                string body = StateBody(next, m_LiftBasesNext[i]);
                m_StateLog.Offer(body);
            }
        }

        private string StateBody(LiftCharge c, Entity baseStation)
        {
            string state;
            switch (c.State)
            {
                case LiftCensus.State.Complete: state = "complete"; break;
                case LiftCensus.State.Open: state = "open"; break;
                case LiftCensus.State.Unfinished: state = "unfinished"; break;
                default: state = "stations only"; break;
            }
            string billed;
            switch (c.Billing)
            {
                case SkiMoneyRules.LiftBilling.Full: billed = "full"; break;
                case SkiMoneyRules.LiftBilling.NoPower: billed = "at 25 %: no power, it cannot run"; break;   // past the power debounce
                // Without this case the default would print "unfinished". Held for the season.
                case SkiMoneyRules.LiftBilling.NoOpenRun:
                    billed = $"at {LiftClosedRule.NoOpenRunShare(SkiCatalog.LiftByIndex(c.Type)) * 100f:F0} %: held, no open run in its ski area";
                    break;
                default: billed = "at 25 %: unfinished"; break;
            }
            // Power is read only for Complete rows. The others carry Powered = true unread, so they say so.
            string power = c.State != LiftCensus.State.Complete ? "power not read" : c.Powered ? "powered" : "no power";
            // The lift's type names the rate it bills.
            LiftTypeDef def = SkiCatalog.LiftByIndex(c.Type);
            return $"lift base {SkiLog.Ent(baseStation)} top {SkiLog.Ent(c.Top)} ({LiftName(baseStation, c.Top)}, {(def != null ? def.Id : "fixedGrip")}) " +
                   $"→ ski area {(c.Sign == Entity.Null ? "not linked" : SkiLog.Ent(c.Sign))}: {state}, {power}, " +
                   $"{c.LengthM:F0} m — billed {billed} {c.RatePerMonth:F2}/month" +
                   // the chairs / cabins stand while the area has no open run (held one game hour, LiftClosedRule)
                   (c.Closed ? $" — closed: no open run in {SkiLog.Ent(c.Sign)}" : string.Empty) +
                   (c.SeasonClosed && !c.TramIntake ? $" (a tram with no lodge within {SkiLiftSpreadRules.TramReachM:F0} m of its base: no sightseers, held)" : string.Empty);
        }

        private static bool Same(LiftCharge a, LiftCharge b)
        {
            return a.Id == b.Id && a.Top == b.Top && a.Sign == b.Sign && a.State == b.State && a.Powered == b.Powered &&
                   a.Billing == b.Billing && a.LengthM.Equals(b.LengthM) && a.RatePerMonth.Equals(b.RatePerMonth) &&
                   a.Type == b.Type && a.Closed == b.Closed && a.SeasonClosed == b.SeasonClosed && a.OutOfHours == b.OutOfHours &&
                   a.Rests == b.Rests && a.NoPowerHeld == b.NoPowerHeld && a.TramIntake == b.TramIntake;
        }

        private static void Swap<T>(ref T a, ref T b)
        {
            T t = a;
            a = b;
            b = t;
        }

        /// <summary>LiftClosedRule.NoPowerHeld for this row: the first unpowered frame carries into the next snapshot's table (a powered
        /// or incomplete row starts again).</summary>
        private bool NoPowerHeldNow(LiftKey key, bool complete, bool powered, uint frame)
        {
            if (!complete || powered)
                return false;
            if (!m_UnpoweredSince.TryGetValue(key, out uint since))
                since = frame;
            m_UnpoweredSinceNext[key] = since;
            return LiftClosedRule.NoPowerHeld(complete, powered, frame - since);
        }

        /// <summary>Whether a lodge stands within SkiLiftSpreadRules.TramReachM of this tram base; every such lodge joins the snapshot's
        /// tram lodges (ServesTram). The lodge spots are read once per snapshot (a Transform sync point, only for a snapshot with a tram).
        /// A lodge the player switched off does not count; one the resort closed off-season does (it opens again for the tram).</summary>
        private bool TramLodgeNear(Entity baseStation)
        {
            if (!m_LodgeSpotsBuilt)
            {
                m_LodgeSpotsBuilt = true;
                BuildLodgeSpots();
            }
            if (baseStation == Entity.Null || !EntityManager.Exists(baseStation) || !EntityManager.TryGetComponent(baseStation, out Game.Objects.Transform t))
                return false;
            bool any = false;
            for (int i = 0; i < m_LodgeSpots.Count; i++)
            {
                if (math.distance(m_LodgeSpots[i].Xz, t.m_Position.xz) > SkiLiftSpreadRules.TramReachM)
                    continue;
                any = true;
                m_TramLodgesNext.Add(m_LodgeSpots[i].Lodge);
            }
            return any;
        }

        /// <summary>The station lights' read (SkiBuildingLightsSystem): per complete lift of the last snapshot its base, top, ski
        /// area sign and whether it runs now (its area not closed, the tram's sightseeing exemption included; not held for power; not
        /// closed by the player at either station). Main thread.</summary>
        internal void CopyStationLifts(List<(Entity Base, Entity Top, Entity Sign, bool Runs)> into)
        {
            into.Clear();
            for (int i = 0; i < m_LiftList.Count && i < m_LiftBases.Count; i++)
            {
                LiftCharge lc = m_LiftList[i];
                if (lc.State != LiftCensus.State.Complete)
                    continue;
                Entity b = m_LiftBases[i];
                into.Add((b, lc.Top, lc.Sign, !lc.Closed && !lc.NoPowerHeld && !PlayerClosed(b) && !PlayerClosed(lc.Top)));
            }
        }

        /// <summary>The player's Close lift is on at this station (SkiLiftService bit 0, SkiRiderSystem.IsPlayerClosed's read).</summary>
        private bool PlayerClosed(Entity station) =>
            station != Entity.Null && EntityManager.Exists(station) && EntityManager.TryGetComponent(station, out SkiLiftService s) && s.CloseRequested;

        /// <summary>Every lodge spot within TramReachM of this tram base joins the snapshot's sightseeing lodges (TakesSightseers).
        /// The spots are built: TramLodgeNear ran for this base first.</summary>
        private void AddSightseeingLodges(Entity baseStation)
        {
            if (baseStation == Entity.Null || !EntityManager.TryGetComponent(baseStation, out Game.Objects.Transform t))
                return;
            for (int i = 0; i < m_LodgeSpots.Count; i++)
                if (math.distance(m_LodgeSpots[i].Xz, t.m_Position.xz) <= SkiLiftSpreadRules.TramReachM)
                    m_SightseeingLodgesNext.Add(m_LodgeSpots[i].Lodge);
        }

        private void BuildLodgeSpots()
        {
            m_LodgeSpots.Clear();
            if (m_OffSeason == null)
                m_OffSeason = World.GetExistingSystemManaged<OffSeasonStaffSystem>();
            m_Attractiveness.CopyTopLevelLinks(m_LinkScratch, m_LinkSignScratch);
            EntityManager em = EntityManager;
            for (int i = 0; i < m_LinkScratch.Count; i++)
            {
                Entity b = m_LinkScratch[i];
                if (b == Entity.Null || !em.Exists(b) || em.HasComponent<Deleted>(b) || em.HasComponent<Temp>(b) || em.HasComponent<Destroyed>(b))
                    continue;
                if (!em.TryGetComponent(b, out PrefabRef pr) || !m_Attractiveness.IsLodgePrefab(pr.m_Prefab))
                    continue;
                if (em.TryGetComponent(b, out Building building) && BuildingUtils.CheckOption(building, BuildingOption.Inactive) &&
                    !(m_OffSeason != null && m_OffSeason.IsClosedByResort(b)))
                    continue;   // the player switched it off: no sightseers come from it
                if (em.TryGetComponent(b, out Game.Objects.Transform t))
                    m_LodgeSpots.Add((b, t.m_Position.xz));
            }
        }

        private void ClearSnapshot()
        {
            m_Lifts.Clear();
            m_LiftsNext.Clear();
            m_LiftList.Clear();
            m_LiftListNext.Clear();
            m_LiftBases.Clear();
            m_LiftBasesNext.Clear();
            m_Resorts.Clear();
            m_ResortsNext.Clear();
            m_AreaClosed.Clear();
            m_AreaClosedNext.Clear();
            m_ClosedPairs.Clear();
            m_ClosedPairsNext.Clear();
            m_PairFlags.Clear();
            m_PairFlagsNext.Clear();
            m_SeasonStations.Clear();
            m_SeasonStationsNext.Clear();
            m_UnpoweredSince.Clear();
            m_UnpoweredSinceNext.Clear();
            m_TramLodges.Clear();
            m_TramLodgesNext.Clear();
            m_SightseeingLodges.Clear();
            m_SightseeingLodgesNext.Clear();
            m_LodgeSpots.Clear();
            m_ResortOrder.Clear();
            m_Rows.Clear();
            m_TotalRate = m_TotalFullKm = m_TotalReducedKm = 0f;
            m_TotalFull = m_TotalReduced = m_TotalNoOpenRun = 0;
        }

        private void FillResortOrder()
        {
            m_ResortOrder.Clear();
            bool notLinked = false;
            foreach (var pair in m_Resorts)
            {
                if (pair.Key == Entity.Null)
                    notLinked = true;
                else
                    m_ResortOrder.Add(pair.Key);
            }
            m_ResortOrder.Sort(EntityOrder.Instance);
            if (notLinked)
                m_ResortOrder.Add(Entity.Null);
        }

        /// <summary>Index, then Version (the SkiResortIndex / EntityRef.CompareTo order). One instance, no allocation per sort.</summary>
        private sealed class EntityOrder : IComparer<Entity>
        {
            public static readonly EntityOrder Instance = new EntityOrder();

            public int Compare(Entity a, Entity b)
            {
                return a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version);
            }
        }

        /// <summary>A live base station's power through the one reader and the one predicate. A missing or dead base station reads
        /// false (only matters for Complete rows, which have a live base).</summary>
        private bool IsPowered(Entity baseStation)
        {
            if (baseStation == Entity.Null || !EntityManager.Exists(baseStation) || EntityManager.HasComponent<Deleted>(baseStation))
                return false;
            return LiftServedRule.IsPowered(m_Census.ReadLiftPower(baseStation));
        }

        /// <summary>The lift's ski area has a counted run, for billing: the released score's RunsCounted from the attraction snapshot (a
        /// plain main-thread read, as the ticket gate's). Unknown reads true (full): not linked, no score yet, or the area's first score
        /// after a load still held (SkiMoneyRules.LiftAreaRunOpen).</summary>
        private bool AreaRunOpen(Entity sign, out bool settled)
        {
            SkiResortAttractivenessSystem.AreaScoreView v = default;
            bool linked = sign != Entity.Null;
            bool known = linked && m_Attractiveness.TryGetAreaScore(sign, out v);
            settled = known && !v.WriteHeld; // a released score: the run count is the truth (else LiftAreaRunOpen reads "open")
            // The area-season count (SkiResortScore.SeasonRunsOf): an open cat track alone does not keep the chairs running
            return SkiMoneyRules.LiftAreaRunOpen(linked, known, known && v.WriteHeld, known ? v.Result.SeasonRuns : 0);
        }

        /// <summary>The area runs a night session (a counted lit piste in its released score): its lifts close at 21:00, else at
        /// 16:30. Unknown or held reads false (the day closing). TrailSignSystem.NightOf adds a latch for the board lamp; the carriers'
        /// rest needs none, since a lift rests only when its carriers and its line are empty.</summary>
        private bool AreaNightRun(Entity sign)
        {
            return sign != Entity.Null && m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) &&
                   !v.WriteHeld && v.Result.NightRunsCounted > 0;
        }

        /// <summary>THE area read of one snapshot. Returns the billing's area state (<see cref="AreaRunOpen"/>, unchanged) and
        /// <paramref name="closed"/> = the lift's closed flag. That flag is LiftClosedRule's published state of the area, stepped once per area per
        /// snapshot with that same state (the first row of the area does the step, the rest read it). Not linked: never closed. An area
        /// whose score is not released yet (unknown / first write held) is not stepped: it stays open until the first real observation,
        /// which is then taken at once.</summary>
        private bool AreaRunState(Entity sign, uint frame, out bool closed)
        {
            bool open = AreaRunOpen(sign, out bool settled);
            closed = false;
            if (sign == Entity.Null)
                return open;
            if (!m_AreaClosedNext.TryGetValue(sign, out AreaClosedState st))
            {
                m_AreaClosed.TryGetValue(sign, out st);
                if (settled)
                    LiftClosedRule.Step(ref st, open, frame);
                m_AreaClosedNext[sign] = st;
            }
            closed = LiftClosedRule.ClosedFor(true, st);
            return open;
        }

        /// <summary>The lift's ski-area rule (engine notes: ski area).</summary>
        private Entity Resolve(LiftCensus.Row r)
        {
            if (!TryLiveXz(LiftCensusSystem.Ent(r.Base), out float2 at) && !TryLiveXz(LiftCensusSystem.Ent(r.Top), out at))
                at = AnchorEdgeStart(LiftCensusSystem.Ent(r.Id));
            return m_Index.TryResolve(at, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _)
                ? LiftCensusSystem.Ent(sign)
                : Entity.Null;
        }

        private bool TryLiveXz(Entity e, out float2 xz)
        {
            xz = new float2(float.NaN, float.NaN);
            if (e == Entity.Null || !EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) ||
                !EntityManager.TryGetComponent(e, out Game.Objects.Transform t))
                return false;
            xz = t.m_Position.xz;
            return true;
        }

        /// <summary>A station-less row's anchor: its id edge's start node. NaN when unreadable (TryResolve then returns Not linked).
        /// The stats system's AnchorEdgeStart rule.</summary>
        private float2 AnchorEdgeStart(Entity edge)
        {
            if (edge != Entity.Null && EntityManager.TryGetComponent(edge, out Game.Net.Edge e) &&
                EntityManager.TryGetComponent(e.m_Start, out Game.Net.Node n))
                return n.m_Position.xz;
            return new float2(float.NaN, float.NaN);
        }

        /// <summary>Live signs (Destroyed included) into the index. Completes the query's writers first (chunk reads do not wait on
        /// running jobs).</summary>
        private void BuildSignIndex()
        {
            m_Index.Clear();
            if (!m_Ownership.PrefabSetsReady || m_SignQuery.IsEmptyIgnoreFilter)
                return;
            m_SignQuery.CompleteDependency();
            EntityTypeHandle entityHandle = GetEntityTypeHandle();
            ComponentTypeHandle<PrefabRef> prefabHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            ComponentTypeHandle<Game.Objects.Transform> transformHandle = GetComponentTypeHandle<Game.Objects.Transform>(isReadOnly: true);
            using (NativeArray<ArchetypeChunk> chunks = m_SignQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    NativeArray<Entity> entities = chunks[c].GetNativeArray(entityHandle);
                    NativeArray<PrefabRef> prefabs = chunks[c].GetNativeArray(ref prefabHandle);
                    NativeArray<Game.Objects.Transform> transforms = chunks[c].GetNativeArray(ref transformHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (m_Ownership.IsGatePrefab(prefabs[i].m_Prefab))
                            m_Index.Add(LiftCensusSystem.Ref(entities[i]), transforms[i].m_Position.xz);
                    }
                }
            }
        }

        private void Charge(uint elapsedFrames)
        {
            if (!m_Census.IsArmed)
            {
                SetIdle(IdleCensusOff);
                return;
            }
            float total = m_TotalRate;
            if (m_LiftList.Count == 0 || !(total > 0f))
            {
                SetIdle(IdleNoLifts);
                return;
            }

            int dpy = m_TimeSystem.daysPerYear;
            LastMonthlyRate = total;
            int debit = SkiMoneyRules.Accrue(ref m_CarryFraction, total, elapsedFrames, dpy);

            // Attribution: exact shares of what accrued this pass (sum = the accrued amount. The floored debit differs by the carry, < 1
            // credit).
            SkiResortLedger ledger = m_Counter.Ledger;
            for (int i = 0; i < m_ResortOrder.Count; i++)
            {
                Entity sign = m_ResortOrder[i];
                if (m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                    ledger.AddLiftCharge(LiftCensusSystem.Ref(sign), SkiMoneyRules.AccruedShare(rc.RatePerMonth, elapsedFrames, dpy));
            }

            if (debit > 0)
            {
                Entity city = m_CitySystem.City;
                if (city == Entity.Null || !EntityManager.HasComponent<PlayerMoney>(city))
                {
                    m_CarryFraction += debit; // the upkeep's rule: it keeps accruing, nothing is lost
                    IdleReason = "the City entity has no PlayerMoney (charges accrue but are not billed)";
                    if (!m_CityWarned)
                    {
                        m_CityWarned = true;
                        Mod.Log.Warn("Lifts [charge]: City entity has no PlayerMoney — charges accrue but cannot be billed " +
                                     "(warned once per load)");
                    }
                    return;
                }
                PlayerMoney money = EntityManager.GetComponentData<PlayerMoney>(city);
                money.Subtract(debit);
                EntityManager.SetComponentData(city, money);
            }

            m_ChargeCounter++;
            m_LastIdleReason = null;
            IdleReason = "";

            int rateBucket = (int)math.round(total);
            bool log = rateBucket != m_LastLoggedMonthlyRate || m_ChargeCounter % Tuning.LogEveryNthCharge == 1;
            if (!log)
                return; // the trailing fold is flushed by OnUpdate
            // -1 = after a load or an idle spell: the billing (re)start is forced (the upkeep's rule).
            bool force = m_LastLoggedMonthlyRate < 0;
            m_LastLoggedMonthlyRate = rateBucket;
            Entity cityForLog = m_CitySystem.City;
            string balance = cityForLog != Entity.Null && EntityManager.HasComponent<PlayerMoney>(cityForLog)
                ? EntityManager.GetComponentData<PlayerMoney>(cityForLog).money.ToString()
                : "n/a";
            // The reduced part names how many are reduced for no open run.
            string body = $"-{debit} this pass (carry {m_CarryFraction:F2}) — rate {rateBucket}/month = {m_TotalFull} lift(s) " +
                          $"full ({m_TotalFullKm:F1} km) + {m_TotalReduced} reduced ({m_TotalReducedKm:F1} km; {m_TotalNoOpenRun} " +
                          $"for no open run); by type: {ByType()}; by ski area: {ByArea()}; balance {balance}";
            m_ChargeLog.Offer(body, force, debit, rateBucket);
        }

        /// <summary>"fixedGrip 2 full + 1 at 25 % = 6000" per lift type present in the last snapshot (log only: allocates when a charge
        /// line is written).</summary>
        private string ByType()
        {
            var sb = new StringBuilder();
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            for (int t = 0; t < lifts.Count; t++)
            {
                int full = 0, reduced = 0;
                float rate = 0f;
                for (int i = 0; i < m_LiftList.Count; i++)
                {
                    LiftCharge c = m_LiftList[i];
                    if (c.Type != t)
                        continue;
                    if (c.Billing == SkiMoneyRules.LiftBilling.Full) full++;
                    else reduced++;
                    rate += c.RatePerMonth;
                }
                if (full + reduced == 0)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[t].Id).Append(' ').Append(full).Append(" full + ").Append(reduced).Append(" at 25 % = ")
                  .Append(math.round(rate).ToString("F0"));
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>"fixedGrip 2500 + 1000/km, detachable 5000 + 2000/km, ..." (the ARMED line).</summary>
        private static string TypeRatesText()
        {
            var sb = new StringBuilder();
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            for (int t = 0; t < lifts.Count; t++)
            {
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[t].Id).Append(' ').Append(lifts[t].FixedPerMonth.ToString("F0")).Append(" + ")
                  .Append(lifts[t].PerKmPerMonth.ToString("F0")).Append("/km");
            }
            return sb.ToString();
        }

        /// <summary>"{sign i:v} {rate}, ..., not linked {rate}" (signs by Index / Version).</summary>
        private string ByArea()
        {
            var sb = new StringBuilder();
            float notLinked = 0f;
            for (int i = 0; i < m_ResortOrder.Count; i++)
            {
                Entity sign = m_ResortOrder[i];
                if (!m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                    continue;
                if (sign == Entity.Null)
                {
                    notLinked = rc.RatePerMonth;
                    continue;
                }
                sb.Append(SkiLog.Ent(sign)).Append(' ').Append(math.round(rc.RatePerMonth).ToString("F0")).Append(", ");
            }
            sb.Append("not linked ").Append(math.round(notLinked).ToString("F0"));
            return sb.ToString();
        }

        /// <summary>Folded lines whose window has passed (or all of them before a load / at quit).</summary>
        private void FlushFolds(bool all)
        {
            if (all)
            {
                m_ChargeLog.Flush();
                m_StateLog.Flush();
            }
            else
            {
                m_ChargeLog.Tick();
                m_StateLog.Tick();
            }
        }

        /// <summary>Idle states log once per reason transition (the upkeep's rule).</summary>
        private void SetIdle(string reason)
        {
            LastMonthlyRate = 0f;
            IdleReason = reason;
            if (m_LastIdleReason == reason)
                return;
            m_LastIdleReason = reason;
            m_LastLoggedMonthlyRate = -1; // next billable pass logs unconditionally
            m_ChargeLog.Flush();
            Mod.Log.Info($"Lifts [idle]: {reason} — nothing billed; re-evaluated every {Tuning.ChargeIntervalFrames} sim frames");
        }

        /// <summary>`Lifts [cost]`, once per load. Only passes whose snapshot had at least one lift row count (32 passes over an empty
        /// census measured nothing).</summary>
        private void RecordPassCost(double ms)
        {
            if (m_CostLogged || m_Rows.Count == 0)
                return;
            m_CostPasses++;
            m_CostSumMs += ms;
            if (ms > m_CostMaxMs)
                m_CostMaxMs = ms;
            if (m_CostPasses < Tuning.CostPasses)
                return;
            m_CostLogged = true;
            Mod.Log.Info($"Lifts [cost] main thread per pass: mean {m_CostSumMs / m_CostPasses:F3} ms, max {m_CostMaxMs:F3} ms " +
                         $"over {m_CostPasses} passes with lifts ({m_Rows.Count} lift rows, {m_Index.Count} signs); power poll every " +
                         $"{Tuning.PowerPollTicks * 4} frames mean {(m_CostPolls > 0 ? m_PollSumMs / m_CostPolls : 0.0):F3} ms over " +
                         $"{m_CostPolls} poll(s) with lifts, {m_PowerSnapshots} snapshot(s) taken on a power change");
        }

        /// <summary>The base station's custom name, else the top's (quoted), else "lift" (NameSystem.cs:209-212).</summary>
        private string LiftName(Entity baseStation, Entity top)
        {
            if (TryCustomName(baseStation, out string name) || TryCustomName(top, out name))
                return "'" + name + "'";
            return "lift";
        }

        private bool TryCustomName(Entity e, out string name)
        {
            name = null;
            if (e == Entity.Null || !m_NameSystem.TryGetCustomName(e, out string n) || string.IsNullOrEmpty(n))
                return false;
            name = n;
            return true;
        }

        /// <summary>DUMP lines (appends only, never throws).</summary>
        internal void AppendDump(StringBuilder sb)
        {
            try
            {
                sb.Append("  Lifts [charge]: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
                  .Append(", idle '").Append(IdleReason).Append("', rate ").Append(m_TotalRate.ToString("F2"))
                  .Append("/month (last pass ").Append(LastMonthlyRate.ToString("F2")).Append("), carry ")
                  .Append(m_CarryFraction.ToString("F2")).Append(", passes ").Append(m_ChargeCounter)
                  .Append(", snapshots ").Append(m_Snapshots).Append(" (").Append(m_PowerSnapshots)
                  .Append(" on a power change; last '").Append(m_LastSnapshotWhy).Append("', due ")
                  .Append(m_SnapshotDue ?? "none").Append("), census revision ")
                  .Append(m_SnapshotCensusRevision).Append(", power signature ").Append(m_SnapshotPowerSignature)
                  .Append(", power polls ").Append(m_Polls).Append(", revision ").Append(Revision)
                  .Append(", lifts ").Append(m_LiftList.Count).Append(" (").Append(m_TotalFull).Append(" full ")
                  .Append(m_TotalFullKm.ToString("F1")).Append(" km, ").Append(m_TotalReduced).Append(" at 25 % ")
                  .Append(m_TotalReducedKm.ToString("F1")).Append(" km)\n");
                for (int i = 0; i < m_ResortOrder.Count; i++)
                {
                    Entity sign = m_ResortOrder[i];
                    if (!m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                        continue;
                    sb.Append("    ski area ").Append(sign == Entity.Null ? "not linked" : SkiLog.Ent(sign)).Append(": ")
                      .Append(rc.Lifts).Append(" lift(s), ").Append(rc.Complete).Append(" complete, ")
                      .Append(rc.Operating).Append(" operating, ").Append(rc.Full).Append(" full (")
                      .Append(rc.FullKm.ToString("F1")).Append(" km) + ").Append(rc.Reduced).Append(" reduced (")
                      .Append(rc.ReducedKm.ToString("F1")).Append(" km; ").Append(rc.NoOpenRun).Append(" for no open run) = ")
                      .Append(rc.RatePerMonth.ToString("F2")).Append("/month\n");
                }
                for (int i = 0; i < m_LiftList.Count; i++)
                    sb.Append("    ").Append(StateBody(m_LiftList[i], m_LiftBases[i])).Append('\n');
            }
            catch (Exception e)
            {
                sb.Append("  Lifts [charge]: dump failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }
    }
}
