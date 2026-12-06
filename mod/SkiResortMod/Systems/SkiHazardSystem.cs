// Mountain hazards, the core (1.1 T354a, docs/research/1.1/T354-DESIGN.md sections 2-3, owner calls DECISIONS 807). One pass every game
// hour (and on a coverage change), main thread, no per-frame work:
//   1. Trail facts on TrailSystem.Version: per trail the start zone (the steepest 30 m window of the profile), its mean height StartY and
//      the terrain term T (AvalancheRules.Terrain). Cat tracks and unknown kinds get T = 0. 1.0.x run areas have no start zone (call 11).
//   2. Coverage on change (the catalog's run Version, the attraction recompute count, the trail facts): per ski area the active patrol huts
//      and HQs (SkiResortAttractivenessSystem.CopyActivePatrols: live, on, not destroyed) and the member runs (catalog rows, bound, kind
//      counts, cat tracks out) through PatrolCoverageRules.Assign. A trail is covered when half its area is assigned.
//   3. Danger per trail from SkiDaySystem's hourly climate table (TryHazardClimate: no second sampling), only snow after the trail's arm
//      frame (AvalancheRules.Weather / ArmedHours), x the "Hazard frequency" option. AvalancheRules.Step decides control, risk closure and
//      reopening; the saved part goes into SkiTrailHazard (added at the first pass with the arm = that frame: old saves and new trails
//      start at 0).
//   4. The reason a trail takes no skiers (AvalancheRules.ReasonOf) per trail in memory. Version moves when any reason changes or the
//      switch flips. Readers: TrailRunSource (the catalog row's Open -> the carrier graph -> TopBlocksBoarding), the catalog's rebuild
//      signature, the score's open factor (SkiResortAttractivenessSystem.AddRun) through a structural recompute request.
//   Between hourly passes a cheap check reopens a controlled trail at its until frame (minute resolution: "open at about 09:20").
// Switch off ("Mountain hazards"): no pass runs, no component is added, ReasonOf reads None for every reader: today's behavior (HZ-OFF).
// Never a custody API here (gate HAZARDCUSTODY, tools/check-custody.js): closures are entry-only, the carrier and rider systems apply them.
// Logs: "Hazard [armed]" once per load, "Hazard [coverage]" per area on change, "Hazard [trail]" per reason change, "Hazard [event]" for
// the design's ledger events (the hub ledger kinds 10-12 join at T354c with the contract bump), "Hazard [cost]" once per load after
// CostReportPasses passes, "!!!" once on an exception (the system is off until the next load).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem : GameSystemBase
    {
        private const int CostReportPasses = 48;
        /// <summary>Frames between coverage-signature checks and until-expiry checks (the update interval).</summary>
        private const int Interval = 256;

        /// <summary>The live instance (static readers: TrailRunSource, the catalog, the score). Null before OnCreate / after OnDestroy.</summary>
        internal static SkiHazardSystem Current { get; private set; }

        /// <summary>The "Mountain hazards" switch (null-tolerant).</summary>
        internal static bool On => SkiResortSettings.MountainHazardsOn;

        /// <summary>Moves when any trail's hazard reason changes or the switch flips (readers compare it like TrailSystem.Version).</summary>
        internal static int Version => Current != null ? Current.m_Version : 0;

        /// <summary>Why <paramref name="trail"/> takes no skiers for a hazard now; None with the switch off, for an unknown trail, or before
        /// the first pass. O(1).</summary>
        internal static HazardReason ReasonOf(Entity trail)
        {
            SkiHazardSystem s = Current;
            if (s == null || !s.m_SeenOn || trail == Entity.Null)
                return HazardReason.None;
            return s.m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
        }

        /// <summary>The score treats this run as closed (open factor 0): the switch is on and a hazard closes it.</summary>
        internal static bool ClosesForScore(Entity run) => On && ReasonOf(run) != HazardReason.None;

        private struct TrailMemo
        {
            public Entity Gate;
            public byte Kind;
            public float Terrain, StartY, Grade, AreaM2;
            public float2 Top;
            public double H, PrevH;
            public bool Covered;
        }

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private SkiResortAttractivenessSystem m_Attraction;
        private SkiDaySystem m_SkiDays;
        private CityConfigurationSystem m_CityConfig;
        private PrefabSystem m_Prefabs;

        private bool m_Armed, m_Disabled, m_SeenOn, m_ArmLogged;
        private int m_Version;
        private int m_FactsVersion = int.MinValue, m_SeenCatalog = int.MinValue, m_SeenRecomputes = int.MinValue, m_SeenFrequency;
        private int m_LastHour = int.MinValue;
        private int m_NextExpiry;   // the earliest until frame of any trail (0 = none)
        private readonly Dictionary<Entity, TrailMemo> m_Memo = new Dictionary<Entity, TrailMemo>();
        private readonly Dictionary<Entity, HazardReason> m_Reason = new Dictionary<Entity, HazardReason>();
        private readonly Dictionary<Entity, double> m_AreaDanger = new Dictionary<Entity, double>();
        private readonly Dictionary<Entity, double> m_AreaCoverage = new Dictionary<Entity, double>();
        private readonly Dictionary<Entity, string> m_CoverageLine = new Dictionary<Entity, string>();
        private readonly HashSet<Entity> m_Covered = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<Entity> m_PatrolScratch = new List<Entity>(4);
        private readonly List<PatrolCoverageRules.Run> m_CoverRuns = new List<PatrolCoverageRules.Run>(64);
        private readonly List<Entity> m_CoverRunEntities = new List<Entity>(64);
        private readonly List<PatrolCoverageRules.Patrol> m_CoverPatrols = new List<PatrolCoverageRules.Patrol>(4);
        private readonly Dictionary<Entity, List<int>> m_GateRuns = new Dictionary<Entity, List<int>>();
        private double[] m_Assigned = new double[64];
        private bool[] m_CoveredScratch = new bool[64];

        // counters and cost (this load)
        private int m_Passes, m_CoverageBuilds, m_Added, m_Controls, m_RiskCloses, m_Reopens;
        private double m_PassMaxMs, m_CoverMaxMs;
        private readonly List<double> m_PassMs = new List<double>(CostReportPasses);
        private bool m_CostLogged;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => Interval;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Attraction = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_CityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            Current = this;
            Mod.Log.Info($"{nameof(SkiHazardSystem)} created — mountain hazards: avalanche danger, patrol coverage, morning control and " +
                         "risk closures, one pass per game hour (T354a)");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Reset();
            m_Armed = mode == GameMode.Game;
        }

        private void Reset()
        {
            m_Disabled = m_SeenOn = m_ArmLogged = m_CostLogged = false;
            m_FactsVersion = m_SeenCatalog = m_SeenRecomputes = int.MinValue;
            m_SeenFrequency = 0;
            m_LastHour = int.MinValue;
            m_NextExpiry = 0;
            m_Memo.Clear();
            m_Reason.Clear();
            m_AreaDanger.Clear();
            m_AreaCoverage.Clear();
            m_CoverageLine.Clear();
            m_Covered.Clear();
            m_Passes = m_CoverageBuilds = m_Added = m_Controls = m_RiskCloses = m_Reopens = 0;
            m_PassMaxMs = m_CoverMaxMs = 0.0;
            m_PassMs.Clear();
            m_Version++;
        }

        // ------------------------------------------------------------------------------------------------ hub / T354b / T354c reads

        /// <summary>The city's Natural disasters setting (vanilla CityConfigurationSystem.naturalDisasters, saved with the city). T354b's
        /// slide gate reads it; T354a logs it at the arm.</summary>
        internal bool NaturalDisastersOn => m_CityConfig != null && m_CityConfig.naturalDisasters;

        /// <summary>The area's highest trail danger this hour (0 when unknown or the switch is off).</summary>
        internal double AreaDanger(Entity sign) => m_SeenOn && m_AreaDanger.TryGetValue(sign, out double h) ? h : 0.0;

        /// <summary>The area's patrol coverage share 0..1 (-1 when not computed yet).</summary>
        internal double AreaCoverage(Entity sign) => m_AreaCoverage.TryGetValue(sign, out double c) ? c : -1.0;

        /// <summary>One trail's hazard facts for the hub (T354c): danger now, covered, the reason, the until frame of a control closure.</summary>
        internal bool TryGetTrail(Entity trail, out double danger, out bool covered, out HazardReason reason, out int untilFrame)
        {
            danger = 0.0;
            covered = false;
            reason = ReasonOf(trail);
            untilFrame = 0;
            if (!m_Memo.TryGetValue(trail, out TrailMemo m))
                return false;
            danger = m.H;
            covered = m.Covered;
            if (EntityManager.TryGetComponent(trail, out SkiTrailHazard hz))
                untilFrame = hz.m_UntilFrame;
            return true;
        }

        // ------------------------------------------------------------------------------------------------ the pass

        protected override void OnUpdate()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                bool on = On;
                if (on != m_SeenOn)
                {
                    m_SeenOn = on;
                    m_Version++;
                    m_LastHour = int.MinValue;   // a pass at once when it comes on
                    m_Attraction.RequestRecompute(on ? "mountain hazards switched on" : "mountain hazards switched off");
                    Mod.Log.Info($"Hazard [switch] mountain hazards {(on ? "on" : "off (every trail reads the player's Close only)")}");
                }
                if (!on)
                    return;
                if (!m_SkiDays.TryHazardClimate(out float[] precip, out float[] ambient, out int hourNow, out float baseH, out float lapse,
                        out float freezing))
                    return;
                uint now = m_Simulation.frameIndex;
                if (!m_ArmLogged)
                {
                    m_ArmLogged = true;
                    Mod.Log.Info($"Hazard [armed] frequency {SkiResortSettings.HazardFrequencyPctOf(Mod.Settings)} %, the city's Natural disasters " +
                                 $"{(NaturalDisastersOn ? "on" : "off")} (slides: T354b), climate table {precip.Length} hours, hour {hourNow}");
                }
                bool facts = m_Trails.Version != m_FactsVersion;
                if (facts)
                    RebuildFacts();
                int catalog = ((IRunSource)m_Catalog).Version;
                int recomputes = m_Attraction.RecomputeCount;
                bool coverage = facts || catalog != m_SeenCatalog || recomputes != m_SeenRecomputes;
                if (coverage)
                {
                    m_SeenCatalog = catalog;
                    m_SeenRecomputes = recomputes;
                    RebuildCoverage();
                }
                int frequency = SkiResortSettings.HazardFrequencyPctOf(Mod.Settings);
                bool hourStep = hourNow != m_LastHour || frequency != m_SeenFrequency;
                if (hourStep || coverage)
                {
                    m_LastHour = hourNow;
                    m_SeenFrequency = frequency;
                    Pass(now, precip, ambient, hourNow, baseH, lapse, freezing, frequency);
                }
                else if (m_NextExpiry != 0 && !AvalancheRules.FrameAfter(m_NextExpiry, now))
                {
                    Expire(now);
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Reason.Clear();
                m_Version++;
                Mod.Log.Error($"!!! Hazard: {e.GetType().Name}: {e.Message} — mountain hazards are off until the next load (every trail " +
                              $"reads the player's Close only)\n{e.StackTrace}");
            }
        }

        /// <summary>Per trail: kind, gate, plan area, top, the start zone's height and the terrain term (the profile on today's terrain).</summary>
        private void RebuildFacts()
        {
            m_FactsVersion = m_Trails.Version;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var live = new HashSet<Entity>();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                live.Add(e.Entity);
                TrailProfile p = m_Trails.ProfileOf(e.Shape);
                float startY = p.TopM;
                if (p.SteepToM > p.SteepFromM)
                {
                    float[] arc = TrailRules.Arc(e.Shape.Pos);
                    float[] y = m_Trails.HeightsAt(new[]
                    {
                        TrailRules.PointAt(e.Shape.Pos, arc, p.SteepFromM), TrailRules.PointAt(e.Shape.Pos, arc, p.SteepToM),
                    });
                    startY = 0.5f * (y[0] + y[1]);
                }
                m_Memo.TryGetValue(e.Entity, out TrailMemo old);
                m_Memo[e.Entity] = new TrailMemo
                {
                    Gate = e.Gate,
                    Kind = e.Trail.m_Kind,
                    Terrain = AvalancheRules.Terrain(p.MaxGrade, e.Trail.m_Kind),
                    StartY = startY,
                    Grade = p.MaxGrade,
                    AreaM2 = p.AreaM2,
                    Top = e.Shape.Pos[0],
                    H = old.H,
                    PrevH = m_Memo.ContainsKey(e.Entity) ? old.PrevH : double.NaN,
                    Covered = old.Covered,
                };
            }
            m_Gone.Clear();
            foreach (Entity t in m_Memo.Keys)
                if (!live.Contains(t))
                    m_Gone.Add(t);
            foreach (Entity t in m_Gone)
            {
                m_Memo.Remove(t);
                if (m_Reason.Remove(t))
                    m_Version++;
            }
        }

        /// <summary>Per ski area: its member runs (catalog rows, cat tracks out) against its active patrol buildings.</summary>
        private void RebuildCoverage()
        {
            long t0 = Stopwatch.GetTimestamp();
            foreach (List<int> l in m_GateRuns.Values)
                l.Clear();
            m_CoverRuns.Clear();
            m_CoverRunEntities.Clear();
            IRunSource runs = m_Catalog;
            int n = runs.Count;
            for (int i = 0; i < n; i++)
            {
                RunSourceView v = runs.Get(i);
                if (!v.Bound || v.Gate == Entity.Null || v.Kind < 0 || !RunKindRules.CountsTowardResort(v.Kind) ||
                    RunFeatures.FromKind(v.Kind).IsCatTrack)
                    continue;
                float terrain = m_Memo.TryGetValue(v.Run, out TrailMemo m) ? m.Terrain : 0f;
                if (!m_GateRuns.TryGetValue(v.Gate, out List<int> list))
                    m_GateRuns[v.Gate] = list = new List<int>();
                list.Add(m_CoverRuns.Count);
                m_CoverRuns.Add(new PatrolCoverageRules.Run
                {
                    Id = v.Run.Index, TopXz = v.Top, AreaM2 = v.AreaM2, Terrain = terrain, Exposure = 0f,
                });
                m_CoverRunEntities.Add(v.Run);
            }
            m_Covered.Clear();
            var areaRuns = new List<PatrolCoverageRules.Run>();
            var areaIdx = new List<int>();
            foreach (KeyValuePair<Entity, List<int>> pair in m_GateRuns)
            {
                if (pair.Value.Count == 0)
                {
                    m_AreaCoverage.Remove(pair.Key);
                    continue;
                }
                areaRuns.Clear();
                areaIdx.Clear();
                foreach (int k in pair.Value)
                {
                    areaRuns.Add(m_CoverRuns[k]);
                    areaIdx.Add(k);
                }
                m_CoverPatrols.Clear();
                m_Attraction.CopyActivePatrols(pair.Key, m_PatrolScratch);
                int huts = 0, hqs = 0;
                foreach (Entity b in m_PatrolScratch)
                {
                    if (!EntityManager.TryGetComponent(b, out Transform t))
                        continue;
                    bool hq = EntityManager.TryGetComponent(b, out PrefabRef pr) &&
                              m_Prefabs.GetPrefabName(pr.m_Prefab) == SkiCatalog.Names.PatrolHQ;
                    if (hq) hqs++; else huts++;
                    m_CoverPatrols.Add(new PatrolCoverageRules.Patrol { Id = b.Index, Xz = t.m_Position.xz, Hq = hq });
                }
                if (m_Assigned.Length < areaRuns.Count)
                {
                    m_Assigned = new double[areaRuns.Count * 2];
                    m_CoveredScratch = new bool[areaRuns.Count * 2];
                }
                double share = PatrolCoverageRules.Assign(areaRuns, m_CoverPatrols, m_Assigned, m_CoveredScratch);
                m_AreaCoverage[pair.Key] = share;
                int coveredRuns = 0;
                for (int i = 0; i < areaRuns.Count; i++)
                {
                    if (!m_CoveredScratch[i])
                        continue;
                    coveredRuns++;
                    m_Covered.Add(m_CoverRunEntities[areaIdx[i]]);
                }
                string line = $"{PatrolCoverageRules.Pct(share)} % ({coveredRuns} of {areaRuns.Count} runs covered; {huts} hut(s), {hqs} HQ(s) active)";
                if (!m_CoverageLine.TryGetValue(pair.Key, out string was) || was != line)
                {
                    m_CoverageLine[pair.Key] = line;
                    Mod.Log.Info($"Hazard [coverage] ski area {pair.Key.Index}:{pair.Key.Version}: {line}");
                }
            }
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                TrailMemo m = kv.Value;
                m.Covered = m_Covered.Contains(kv.Key);
                m_Memo[kv.Key] = m;
            }
            m_CoverageBuilds++;
            m_CoverMaxMs = Math.Max(m_CoverMaxMs, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
        }

        private void Pass(uint now, float[] precip, float[] ambient, int hourNow, float baseH, float lapse, float freezing, int frequency)
        {
            long t0 = Stopwatch.GetTimestamp();
            double hourOfDay = SkiDayRules.HourOf(m_Time.normalizedTime);
            int dayKey = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            bool changed = false;
            int controlsNow = 0;
            m_NextExpiry = 0;
            m_AreaDanger.Clear();
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                Entity trail = kv.Key;
                TrailMemo m = kv.Value;
                if (!EntityManager.Exists(trail) || EntityManager.HasComponent<Deleted>(trail))
                    continue;
                SkiTrailHazard hz;
                if (!EntityManager.TryGetComponent(trail, out hz))
                {
                    hz = SkiTrailHazard.New((int)now);
                    EntityManager.AddComponentData(trail, hz);
                    m_Added++;
                }
                int armed = AvalancheRules.ArmedHours(now, hz.m_ArmFrame);
                AvalancheRules.Weather(precip, ambient, hourNow, armed, m.StartY, baseH, lapse, freezing, out double fresh, out int warm);
                double h = AvalancheRules.Danger(m.Terrain, AvalancheRules.LoadTerm(fresh), AvalancheRules.WarmTerm(warm, fresh), frequency);
                HazardState before = hz.State;
                HazardState after = AvalancheRules.Step(before, h, m.PrevH, m.Covered, now, hourOfDay, dayKey);
                if (after.Flags != before.Flags || after.UntilFrame != before.UntilFrame || after.DayKey != before.DayKey)
                    EntityManager.SetComponentData(trail, hz.WithState(after));
                if ((after.Flags & AvalancheRules.FlagControlToday) != 0 && before.DayKey != after.DayKey)
                {
                    controlsNow++;
                    m_Controls++;
                }
                bool riskWas = (before.Flags & AvalancheRules.FlagRiskClosed) != 0, riskNow = (after.Flags & AvalancheRules.FlagRiskClosed) != 0;
                if (riskNow && !riskWas)
                    m_RiskCloses++;
                else if (riskWas && !riskNow)
                    m_Reopens++;
                changed |= SetReason(trail, AvalancheRules.ReasonOf(after, now), h, m.Covered);
                if (AvalancheRules.FrameAfter(after.UntilFrame, now) &&
                    (m_NextExpiry == 0 || (int)((uint)after.UntilFrame - (uint)m_NextExpiry) < 0))
                    m_NextExpiry = after.UntilFrame;
                m.PrevH = h;
                m.H = h;
                m_Memo[trail] = m;
                if (m.Gate != Entity.Null)
                    m_AreaDanger[m.Gate] = m_AreaDanger.TryGetValue(m.Gate, out double d) ? Math.Max(d, h) : h;
            }
            if (controlsNow > 0)
                Mod.Log.Info($"Hazard [event] Avalanche control: {controlsNow} trail(s) open late (day {dayKey}, {hourOfDay:F1} h)");
            if (changed)
                Published();
            m_Passes++;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            m_PassMaxMs = Math.Max(m_PassMaxMs, ms);
            if (m_PassMs.Count < CostReportPasses)
                m_PassMs.Add(ms);
            if (!m_CostLogged && m_PassMs.Count >= CostReportPasses)
            {
                m_CostLogged = true;
                var sorted = new List<double>(m_PassMs);
                sorted.Sort();
                Mod.Log.Info($"Hazard [cost] {m_Passes} passes over {m_Memo.Count} trails: pass p50 {sorted[sorted.Count / 2]:F3} ms, max " +
                             $"{m_PassMaxMs:F3} ms; coverage rebuilds {m_CoverageBuilds}, max {m_CoverMaxMs:F3} ms; no per-frame work; " +
                             $"components added {m_Added}, controls {m_Controls}, risk closures {m_RiskCloses}, reopenings {m_Reopens}");
            }
        }

        /// <summary>Between hourly passes: a control or rise closure whose until frame passed reopens (no danger recomputed).</summary>
        private void Expire(uint now)
        {
            bool changed = false;
            m_NextExpiry = 0;
            foreach (KeyValuePair<Entity, TrailMemo> kv in new List<KeyValuePair<Entity, TrailMemo>>(m_Memo))
            {
                if (!EntityManager.TryGetComponent(kv.Key, out SkiTrailHazard hz))
                    continue;
                HazardState s = hz.State;
                changed |= SetReason(kv.Key, AvalancheRules.ReasonOf(s, now), kv.Value.H, kv.Value.Covered);
                if (AvalancheRules.FrameAfter(s.UntilFrame, now) && (m_NextExpiry == 0 || (int)((uint)s.UntilFrame - (uint)m_NextExpiry) < 0))
                    m_NextExpiry = s.UntilFrame;
            }
            if (changed)
                Published();
        }

        private bool SetReason(Entity trail, HazardReason reason, double h, bool covered)
        {
            HazardReason was = m_Reason.TryGetValue(trail, out HazardReason r) ? r : HazardReason.None;
            if (was == reason)
                return false;
            if (reason == HazardReason.None)
                m_Reason.Remove(trail);
            else
                m_Reason[trail] = reason;
            string name = m_Catalog.TryGetRow(trail, out SkiRunCatalogSystem.RunRow row) && row.Name != null ? row.Name : $"trail {trail.Index}";
            string what = reason == HazardReason.Control ? "closed: avalanche control"
                : reason == HazardReason.Danger ? "closed: avalanche danger"
                : reason == HazardReason.Debris ? "closed: avalanche debris" : "open again";
            Mod.Log.Info($"Hazard [trail] \"{name}\" {what} (danger {h:F2} {AvalancheRules.LevelOf(h)}, {(covered ? "covered" : "not covered")} " +
                         $"by patrol, was {was})");
            return true;
        }

        private void Published()
        {
            m_Version++;
            m_Attraction.RequestRecompute("trail closures for avalanche danger changed");
        }
    }
}
