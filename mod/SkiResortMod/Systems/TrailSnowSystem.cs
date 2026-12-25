// The per-segment snow of the spine trails, live. The model is TrailSnowRules (pure, tests/TrailBatch TB-S*); this
// system feeds it and owns the saved SkiTrailSnow buffer (one element per 10 m segment).
//   * Every StepFrames sim frames (GameSimulation, after the injection, so the snapshot it reads is the one the injection just used): the air
//     (SnowLineSystem's coefficients), the gun season (the injection's pass value), the dark (SkiDarkSignalSystem: traffic and sun by day), each
//     trail's grooming window (SnowcatWindow.TrailNow), the natural snow per segment from the injection's newest snapshot (TrySampleDepthM, NaN without one;
//     a read older than MaxSnapshotAgeFrames is Estimated and melts at the air, TrailSnowRules.NaturalFresh)
//     and the CCC traffic estimate (the per-segment skiers replace it through SetTraffic). dt = the sim frames since the last pass.
//   * Write-through: after each pass every trail's buffer holds the live fields (Write keeps the spare bits) and SkiTrail.m_Flags bit 7
//     (TrailRules.FlagOpen) the open state, so a save at any frame holds them and a load does not flicker. Gun state and the band merge
//     are rebuilt at load (TrailSnowRules.Seed), as in 1.0.x.
//   * Shape edits (TrailSystem.Version): a trail whose segment count changed is resampled by arc length (TrailSnowRules.Resample) and logged;
//     never an error. Every RelayoutPasses passes the geometry is laid again on today's terrain (a terraform brush moves heights).
//   * Readers (main thread): GetRunSnow (score, stats, hub, groomers) through SkiSnowInjectionSystem.GetRunSnow's trail branch, the bill
//     through SkiSnowInjectionSystem.PisteUpkeep and SkiRunUpkeepSystem.TrackUpkeepOf, the plumes (GunsMaking), the ribbon (ModelOf,
//     LookVersion). A state or multiplier change bumps the injection's RunSnowGeneration, so the score's watcher re-reads.
// Game mode only. A one-shot "!!!" disables the system until the next load.

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSnowSystem : GameSystemBase
    {
        private const string Tag = "TrailSnow";

        /// <summary>Sim frames between two passes: 512 = 2.8 game minutes (the model's melt and build are integrated exactly over dt, so the
        /// cadence only sets how fast a state change shows). At sim speed 8 (about 470 frames a second) a little under one pass a second.</summary>
        private const uint StepFrames = 512;

        /// <summary>Passes between two re-layouts on today's terrain (about 1.5 game hours).</summary>
        private const int RelayoutPasses = 32;

        /// <summary>Passes between two status lines in the log (about one game day).</summary>
        private const int LogPasses = 512;

        private TrailSystem m_Trails;

        private static int s_OpenVersion;

        /// <summary>Moves each time a trail's snow-open bit (SkiTrail TrailRules.FlagOpen) flips, any trail, any load. The flip is a
        /// component write with no edit, so TrailSystem.Version does not move; the skier graph (SkiCarrierSystem.SyncSpines) watches this.
        /// The bit has the snow model's hysteresis (RunSnowRules.NextState; open at 20 in, kept on 6 in:
        /// TrailSnowModel.OpenBarM / KeepBarM), so it moves rarely.</summary>
        internal static int OpenVersion => s_OpenVersion;
        private SkiSnowInjectionSystem m_Injection;
        private SnowLineSystem m_SnowLine;
        private SimulationSystem m_Simulation;
        private SkiDarkSignalSystem m_Dark;
        private SkiDaylightSystem m_Daylight;
        private TerrainSystem m_Terrain;
        private TimeSystem m_Time;            // the morning check
        private SkiOperationsSystem m_Operations;   // the limits of grooming and snowmaking
        private SkiSeasonSystem m_Seasons;    // the season of each trail's ski area
        private SkiDaySystem m_SkiDays;       // the live precipitation (lazily: no update order between the two)
        private double m_LastHour = double.NaN;
        private int m_MorningChecks;
        private readonly float[] m_AirAhead = new float[14];   // LastsTheDay's hours: 07:00 to 20:00 at most

        private readonly Dictionary<Entity, TrailSnowModel> m_Models = new Dictionary<Entity, TrailSnowModel>();
        private readonly Dictionary<Entity, float[]> m_Traffic = new Dictionary<Entity, float[]>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private int m_SeenVersion = -1;
        private uint m_LastFrame;
        private bool m_First = true;
        private bool m_Game;
        private bool m_Disabled;
        private int m_Passes;
        private int m_LookVersion;
        private double m_PassMsSum;
        private double m_PassMsMax;
        private int m_Resampled;
        private int m_SnapPasses;      // Passes since the load that saw a usable snapshot (RunSnowRules.TrailsSettled)
        private int m_Measured;        // Models whose natural snow is read from the grid, at the last pass
        private int m_RegisteredVersion = -1, m_Registered;   // The registry's live non-bowl trails, per TrailSystem.Version

        /// <summary>++ when any trail's look changed (depth step, ice, bare, a trail added or removed): the ribbon rebuilds what changed.</summary>
        internal int LookVersion => m_LookVersion;

        /// <summary>Trails with a live model (the injection keeps its measure readback alive for them).</summary>
        internal int TrailCount => m_Models.Count;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Dark = World.GetOrCreateSystemManaged<SkiDarkSignalSystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            Mod.Log.Info($"{nameof(TrailSnowSystem)} created (per-segment trail snow: 1-D model, open state, bill, row 19)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            m_Models.Clear();
            m_Traffic.Clear();
            m_SeenVersion = -1;
            m_First = true;
            m_Passes = 0;
            m_PassMsSum = m_PassMsMax = 0.0;
            m_Resampled = 0;
            m_SnapPasses = m_Measured = 0;
            m_RegisteredVersion = -1;
            m_LastHour = double.NaN;
            m_MorningChecks = 0;
            m_ClearedAtFrame = 0;
            m_LookVersion++;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailSnowSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                uint frame = m_Simulation.frameIndex;
                if (!m_First && frame - m_LastFrame < StepFrames)
                    return;
                float dtHours = m_First ? 0f : RunSnowRules.FramesToHours(frame - m_LastFrame);
                m_LastFrame = frame;
                m_First = false;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Pass(frame, dtHours);
                double ms = SkiFrameCost.Ms(t0);
                m_PassMsSum += ms;
                m_PassMsMax = Math.Max(m_PassMsMax, ms);
                if (++m_Passes % LogPasses == 0 && m_Models.Count > 0)
                    LogStatus();
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"{Tag} !!! pass failed, trail snow disabled until the next load: {ex}");
            }
        }

        private void Pass(uint frame, float dtHours)
        {
            Sync();
            if (m_Models.Count == 0)
                return;
            m_SnowLine.GetLocalTemperatureCoefficients(out float ambient, out float baseHeight, out float lapse);
            bool dark = m_Dark.Ready && m_Dark.DarkNow;
            bool snapKnown = m_Injection.TryGetSnapshotFrame(out uint snapFrame);
            // the season rules: the patrol's morning check (TrailSnowRules.GatedState), the rain gate of the guns; the season itself per trail below.
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            bool check = TrailSnowRules.CrossedMorningCheck(m_LastHour, hour, dtHours);
            bool openCheck = TrailSnowRules.CrossedOpenCheck(m_LastHour, hour, dtHours);
            m_LastHour = hour;
            if (check)
                m_MorningChecks++;
            if (m_SkiDays == null)
                m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            float precip = m_SkiDays != null ? m_SkiDays.LivePrecipitation : float.NaN;
            var env = new TrailSnowEnv
            {
                AirAtBaseC = ambient,
                BaseHeight = baseHeight,
                LapsePerM = lapse,
                FreezingC = m_SnowLine.GetFreezingTemperature(),
                MarginC = m_SnowLine.GetSnowmakingMarginC(),
                DtHours = dtHours,
                Frame = frame,
                SnapshotKnown = snapKnown,
                SnapshotFrame = snapFrame,
                Day = !dark,
                NoonKnown = true,
                NoonFrame = SnowcatWindow.NoonFrame(frame, hour),
                TrafficLoad = TrailSnowRules.EstimatedTrafficLoad,
                Continuity = true,   // The top-to-bottom rule is always on
                Seasons = true,
                MorningCheck = check,
                OpenCheck = openCheck,
                AirAheadC = m_AirAhead,
                AirAhead = openCheck && !check ? m_SnowLine.GetTemperaturesAhead(TrailSnowRules.DayEndHour - hour, m_AirAhead) : 0,
                Raining = precip >= SkiDayRules.SnowPrecipMin,   // NaN (no ring yet) reads dry
            };
            // when: a trail without lights from its sunset close on, a lit one from 22:00 on
            Daylight sun = m_Daylight.Today;
            bool groomLit = SnowcatWindow.TrailNow(true, hour, sun), groomUnlit = SnowcatWindow.TrailNow(false, hour, sun);
            // Who grooms tonight and which guns have water (grooming sheds, pump houses): the models' limits for this pass
            m_Operations.Feed(m_Models, m_Injection, env);
            bool relayout = m_Passes % RelayoutPasses == RelayoutPasses - 1;
            bool generation = false;
            // The cat tracks step after every other trail, so one out of season closes at the same morning check as the last
            // piste it serves (TrailSnowRules.CatTrackCloses reads the pistes' state of this pass)
            for (int phase = 0; phase < 2; phase++)
            {
                if (phase == 1)
                    CountOpenPistes();
                foreach (KeyValuePair<Entity, TrailSnowModel> kv in m_Models)
                {
                    Entity e = kv.Key;
                    TrailSnowModel m = kv.Value;
                    if (m.Features.IsCatTrack != (phase == 1))
                        continue;
                    if (!EntityManager.Exists(e) || !EntityManager.HasComponent<SkiTrail>(e))
                        continue;
                    if (relayout)
                        Relayout(e, m);
                    float[] natural = snapKnown && TrailSnowRules.ReadAfterClear(snapFrame, m_ClearedAtFrame) ? NaturalOf(m) : null;
                    m_Traffic.TryGetValue(e, out float[] traffic);
                    RunSnowState before = m.State;
                    int look = m.LookVersion;
                    Entity sign = m_Seasons.AreaOf(e);
                    env.Night = (m.Features.Lights ? groomLit : groomUnlit) && m_Operations.GroomsTonight(sign);
                    env.GunSeason = m_Seasons.GunsMayRun(sign);
                    env.OpenSeason = m_Seasons.IsOpen(sign);
                    env.SeasonEnds = TrailSnowRules.SeasonEnds(m_Seasons.IsOver(sign), check, hour);
                    // a cat track without an area serves the whole city
                    env.NoPisteOpen = phase == 1 && (sign == Entity.Null ? m_OpenPistes.Count == 0 : !m_OpenPistes.Contains(sign));
                    TrailSnowRules.Step(m, env, natural, traffic);
                    bool published = TrailSnowRules.Publish(m);
                    if (published || m.State != before)
                        generation = true;
                    if (m.LookVersion != look)
                        m_LookVersion++;
                    WriteThrough(e, m);
                }
            }
            if (generation)
                m_Injection.NoteTrailSnowChanged();
            // The settle counts for the attraction chapter's first write (RunSnowRules.TrailsSettled)
            if (snapKnown)
                m_SnapPasses++;
            int measured = 0;
            foreach (TrailSnowModel m in m_Models.Values)
                if (TrailSnowRules.NaturalFresh(m, frame))
                    measured++;
            m_Measured = measured;
        }

        private readonly HashSet<Entity> m_OpenPistes = new HashSet<Entity>();

        /// <summary>The ski areas with a piste open now, Entity.Null among them for pistes without an area (TrailSnowEnv.NoPisteOpen).</summary>
        private void CountOpenPistes()
        {
            m_OpenPistes.Clear();
            foreach (KeyValuePair<Entity, TrailSnowModel> kv in m_Models)
                if (kv.Value.State == RunSnowState.Open && kv.Value.Features.IsPiste)
                    m_OpenPistes.Add(m_Seasons.AreaOf(kv.Key));
        }

        /// <summary>Adds models for new trails, drops removed ones, resamples a trail whose segment count changed.</summary>
        private void Sync()
        {
            if (m_SeenVersion == m_Trails.Version)
                return;
            m_SeenVersion = m_Trails.Version;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var live = new HashSet<Entity>();
            foreach (TrailSystem.Entry t in trails)
            {
                // A bowl is an area, not a corridor: its snow stays on the grid measure (SkiSnowInjectionSystem.Bowls), the 1-D model
                // and the ribbon skip it.
                if (t.Trail.m_Kind == TrailRules.TrailBowl)
                    continue;
                live.Add(t.Entity);
                int n = TrailSnowRules.SegmentCount(TrailRules.LengthM(t.Shape), t.Trail.m_StepCm);
                if (m_Models.TryGetValue(t.Entity, out TrailSnowModel have) && have.Count == n && have.Kind == t.Trail.m_Kind &&
                    have.TrailFlags == t.Trail.m_Flags && Math.Abs(have.LengthM - TrailRules.LengthM(t.Shape)) < 0.5f)
                    continue;
                m_Models[t.Entity] = Build(t, have);
                m_LookVersion++;
            }
            m_Gone.Clear();
            foreach (Entity e in m_Models.Keys)
                if (!live.Contains(e))
                    m_Gone.Add(e);
            foreach (Entity e in m_Gone)
            {
                m_Models.Remove(e);
                m_Traffic.Remove(e);
                m_LookVersion++;
            }
        }

        /// <summary>A model laid on the trail now, seeded from <paramref name="have"/> (an edit: its live fields resampled) or the saved
        /// buffer (a load), else fresh. The open state comes from the live model, else the saved bit (Open), else Closed; a new trail (no
        /// buffer, no bit) starts Unknown, so its first natural read decides (EnsureModel / TrailSnowRules.FirstLook).</summary>
        private TrailSnowModel Build(TrailSystem.Entry t, TrailSnowModel have)
        {
            TrailSnowModel m = TrailSnowRules.Layout(t.Shape, t.Trail.m_StepCm, t.Trail.m_Kind, t.Trail.m_Flags, HeightAt());
            RunSnowRules.PackParams p = TrailSnowRules.PackFor(m.Features, m_SnowLine.GetFreezingTemperature(), m_SnowLine.GetSnowmakingMarginC(), out _);
            SkiTrailSnow[] saved = null;
            string from;
            if (have != null)
            {
                saved = new SkiTrailSnow[have.Count];
                TrailSnowRules.Write(have, saved, ReadBuffer(t.Entity));
                from = "edit";
            }
            else
            {
                saved = ReadBuffer(t.Entity);
                from = saved != null ? "save" : "new";
            }
            TrailSnowRules.Seed(m, saved, p, out bool resampled);
            if (have != null)
            {
                m.State = have.State;
                m.Published = have.Published;
                m.TrailGun = have.TrailGun;
                m.NaturalKnown = have.NaturalKnown;   // natural snow itself is re-read next pass
                m.NaturalFrame = have.NaturalFrame;   // And keeps its age (TrailSnowRules.NaturalFresh)
                // So the natural snow comes along too (nearest segment by arc share). Seed carries only the made pack, and a trail that
                // stays Measured must not read 0 natural snow until the next read (none comes during a readback outage).
                for (int i = 0; i < m.Count && have.Count > 0; i++)
                {
                    int k = Math.Min(have.Count - 1, (int)((i + 0.5f) * have.Count / m.Count));
                    m.Natural[i] = have.Natural[k];
                    m.RawNatural[i] = have.RawNatural[k];   // and its as-fallen read, so the settling carries on (RunSnowRules.SettleStepM)
                }
            }
            else if (saved == null && (t.Trail.m_Flags & TrailRules.FlagOpen) == 0)
                m.State = RunSnowState.Unknown;   // a new trail: its first natural read decides, in the open season only (GatedState)
            else
                m.State = (t.Trail.m_Flags & TrailRules.FlagOpen) != 0 ? RunSnowState.Open : RunSnowState.Closed;
            if (resampled)
            {
                m_Resampled++;
                Mod.Log.Info($"{Tag} [resample] {SkiLog.Ent(t.Entity)} ({from}): {saved.Length} -> {m.Count} segment(s) by arc length " +
                             $"({m.LengthM:F0} m at {m.StepM:F1} m)");
            }
            TrailSnowRules.LoadMeasure(m, true, have == null && saved != null);   // the share alone does not decide a new or loaded trail before its first read
            m.MadeShows = have != null && have.MadeShows;   // the latch of the trail before the edit
            m.MadeShows = TrailSnowRules.MadeShowsNext(m);
            return m;
        }

        /// <summary>The live model of a trail, built now when it has none yet (a trail drawn while the game is paused, or since the last
        /// pass): a new trail takes its first look at once (TrailSnowRules.FirstLook: the natural snow of the newest snapshot, the open
        /// season), so its ribbon starts with the season's snow, never a full sheet. Null outside a game or with the system disabled.
        /// Main thread.</summary>
        internal TrailSnowModel EnsureModel(Entity trail)
        {
            if (m_Models.TryGetValue(trail, out TrailSnowModel have))
                return have;
            if (!m_Game || m_Disabled)
                return null;
            try
            {
                Sync();
                if (!m_Models.TryGetValue(trail, out TrailSnowModel m))
                    return null;
                if (m.State == RunSnowState.Unknown)
                {
                    bool snap = m_Injection.TryGetSnapshotFrame(out uint snapFrame);
                    bool openSeason = m_Seasons.IsOpen(m_Seasons.AreaOf(trail));
                    TrailSnowRules.FirstLook(m, snap ? NaturalOf(m) : null, snapFrame, true, openSeason);
                    WriteThrough(trail, m);
                    m_LookVersion++;
                    m_Injection.NoteTrailSnowChanged();
                    Mod.Log.Info($"{Tag} [first] {SkiLog.Ent(trail)}: new trail, first look before its first pass: {m.State}, " +
                                 $"mean {m.MeanDepthM:F2} m ({(snap ? "natural snow read" : "no snapshot yet")}, open season {openSeason})");
                }
                return m;
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"{Tag} !!! first look failed, trail snow disabled until the next load: {ex}");
                return null;
            }
        }

        /// <summary>A trail's snow before a delete, split, cut or join, for the undo and the pieces. The buffer is brought up to date
        /// first: an edit while paused leaves it on the old shape. A model with no state yet is not written, so such a trail comes back
        /// as a new one. Call before the edit writes anything. Main thread.</summary>
        internal TrailSnowPart SnowPartOf(Entity trail)
        {
            TrailSnowModel live = null;
            if (m_Game && !m_Disabled)
            {
                try
                {
                    Sync();
                    if (m_Models.TryGetValue(trail, out live) && live.State != RunSnowState.Unknown)
                        WriteThrough(trail, live);
                }
                catch (Exception ex)
                {
                    m_Disabled = true;
                    Mod.Log.Error($"{Tag} !!! snow copy for an edit failed, trail snow disabled until the next load: {ex}");
                }
            }
            return new TrailSnowPart { Snow = ReadBuffer(trail), Live = live, LengthM = TrailRules.LengthM(m_Trails.ShapeOf(trail)) };
        }

        /// <summary>Gives a trail the snow that lies over [fromM, toM] of the parts, buffer and live model (TrailSnowRules.Rebuild).
        /// Call after the trail's points and SkiTrail are written. No part with a buffer: nothing to do. Main thread.</summary>
        internal void Relay(Entity trail, float fromM, float toM, params TrailSnowPart[] parts)
        {
            bool any = false;
            foreach (TrailSnowPart p in parts)
            {
                if (p == null)
                    return;
                any |= p.Snow != null;
            }
            if (!m_Game || !any)
                return;
            try
            {
                SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
                TrailSnowModel m = TrailSnowRules.Rebuild(parts, fromM, toM, m_Trails.ShapeOf(trail), t.m_StepCm, t.m_Kind, t.m_Flags,
                    HeightAt(), m_SnowLine.GetFreezingTemperature(), m_SnowLine.GetSnowmakingMarginC(), out SkiTrailSnow[] snow);
                DynamicBuffer<SkiTrailSnow> buf = EntityManager.HasBuffer<SkiTrailSnow>(trail)
                    ? EntityManager.GetBuffer<SkiTrailSnow>(trail)
                    : EntityManager.AddBuffer<SkiTrailSnow>(trail);   // perf-sync-ok: at PostTool, once per trail edit or undo
                buf.ResizeUninitialized(snow.Length);
                for (int i = 0; i < snow.Length; i++)
                    buf[i] = snow[i];
                m_Models[trail] = m;   // Sync keeps it: it matches the trail
                m_LookVersion++;
                m_Injection.NoteTrailSnowChanged();
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                Mod.Log.Error($"{Tag} !!! snow carry-over failed, trail snow disabled until the next load: {ex}");
            }
        }

        /// <summary>The geometry laid again on today's terrain (heights, grades, sun); live fields kept (same count) or resampled.</summary>
        private void Relayout(Entity e, TrailSnowModel m)
        {
            if (!EntityManager.HasBuffer<SkiTrailPoint>(e))
                return;
            TrailShape s = m_Trails.ShapeOf(e);
            TrailSnowModel fresh = TrailSnowRules.Layout(s, EntityManager.GetComponentData<SkiTrail>(e).m_StepCm, m.Kind, m.TrailFlags, HeightAt());
            if (fresh.Count != m.Count)
                return;   // a shape edit: Sync handles it on the version bump
            Array.Copy(fresh.Elev, m.Elev, m.Count);
            Array.Copy(fresh.Grade, m.Grade, m.Count);
            Array.Copy(fresh.Sun, m.Sun, m.Count);
            m.BottomY = fresh.BottomY;
            m.TopY = fresh.TopY;
        }

        private Func<float2, float> HeightAt()
        {
            TerrainHeightData hd = m_Terrain.GetHeightData(true);
            if (!hd.isCreated)
                return null;
            return p =>
            {
                TerrainHeightData h = hd;
                return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
            };
        }

        /// <summary>The natural snow per segment from the injection's newest snapshot (the caller checked that one is usable). A segment the
        /// snapshot cannot sample (off the playable area) reads NaN and keeps its last read. Null when no segment could be sampled.</summary>
        private float[] NaturalOf(TrailSnowModel m)
        {
            float[] n = new float[m.Count];
            bool any = false;
            for (int i = 0; i < m.Count; i++)
            {
                if (m_Injection.TrySampleDepthM(m.Pos[i], out float d))
                {
                    n[i] = d;
                    any = true;
                }
                else
                    n[i] = float.NaN;
            }
            return any ? n : null;
        }

        private SkiTrailSnow[] ReadBuffer(Entity e)
        {
            if (!EntityManager.HasBuffer<SkiTrailSnow>(e))
                return null;
            DynamicBuffer<SkiTrailSnow> b = EntityManager.GetBuffer<SkiTrailSnow>(e, true);
            if (b.Length == 0)
                return null;
            var a = new SkiTrailSnow[b.Length];
            for (int i = 0; i < b.Length; i++)
                a[i] = b[i];
            return a;
        }

        /// <summary>The live fields into the trail's buffer (resized to the segment count; unknown flag bits kept) and the open bit.</summary>
        private void WriteThrough(Entity e, TrailSnowModel m)
        {
            SkiTrailSnow[] prev = ReadBuffer(e);
            if (prev != null && prev.Length != m.Count)
                prev = TrailSnowRules.Resample(prev, m.Count);
            var into = new SkiTrailSnow[m.Count];
            TrailSnowRules.Write(m, into, prev);
            DynamicBuffer<SkiTrailSnow> b = EntityManager.HasBuffer<SkiTrailSnow>(e)
                ? EntityManager.GetBuffer<SkiTrailSnow>(e)
                : EntityManager.AddBuffer<SkiTrailSnow>(e);
            b.ResizeUninitialized(m.Count);
            for (int i = 0; i < m.Count; i++)
                b[i] = into[i];
            SkiTrail trail = EntityManager.GetComponentData<SkiTrail>(e);
            int open = m.State == RunSnowState.Open ? TrailRules.FlagOpen : 0;
            if ((trail.m_Flags & TrailRules.FlagOpen) != open)
            {
                EntityManager.SetComponentData<SkiTrail>(e, trail.WithFlags(TrailRules.FlagOpen, open));   // our own component
                s_OpenVersion++;   // The skier graph re-reads the snow-open bit (SkiCarrierSystem.SyncSpines)
            }
        }

        private void LogStatus()
        {
            int open = 0, segs = 0, noGun = 0, noGunOpen = 0;
            float icy = 0f, bare = 0f, rawMax = 0f, natMax = 0f;
            foreach (TrailSnowModel m in m_Models.Values)
            {
                if (m.State == RunSnowState.Open)
                    open++;
                if (!m.Features.Snowmaking)
                {
                    noGun++;
                    if (m.State == RunSnowState.Open)
                        noGunOpen++;
                }
                segs += m.Count;
                icy += m.IcyShare;
                bare += m.BareShare;
                for (int i = 0; i < m.Count; i++)
                {
                    if (!float.IsNaN(m.RawNatural[i]))
                        rawMax = Math.Max(rawMax, m.RawNatural[i]);
                    natMax = Math.Max(natMax, m.Natural[i]);
                }
            }
            int n = m_Models.Count;
            Mod.Log.Info($"{Tag} [status] {n} trail(s), {segs} segment(s), {open} open ({noGunOpen} of {noGun} without guns, " +
                         $"open bar {RunSnowRules.NaturalSkiableDepthM:F2} m, keep {RunSnowRules.NaturalKeepDepthM:F2} m); " +
                         $"mean icy {icy / n:P0}, bare {bare / n:P0}; " +
                         $"pass mean {m_PassMsSum / Math.Max(1, m_Passes):F3} ms, max {m_PassMsMax:F3} ms; " +
                         $"{m_Resampled} resample(s) since the load; natural snow deepest {natMax:F2} m settled ({rawMax:F2} m as fallen); " +
                         $"{m_MorningChecks} morning check(s) since the load");
        }

        // ------------------------------------------------------------------------------------------------------------ reads (main thread)

        /// <summary>The counts RunSnowRules.TrailsSettled reads: the registry's live non-bowl trails (TrailSystem, so a trail with no
        /// model yet still counts), the models, the models whose natural snow is read from the grid (at the last pass), the passes since the
        /// load with a usable snapshot and in all. Main thread.</summary>
        internal void SettleCounts(out int registered, out int modeled, out int measured, out int snapPasses, out int passes)
        {
            if (m_RegisteredVersion != m_Trails.Version)
            {
                m_RegisteredVersion = m_Trails.Version;
                int n = 0;
                foreach (TrailSystem.Entry t in m_Trails.Trails())
                    if (t.Trail.m_Kind != TrailRules.TrailBowl)
                        n++;
                m_Registered = n;
            }
            registered = m_Registered;
            modeled = m_Models.Count;
            measured = m_Measured;
            snapPasses = m_SnapPasses;
            passes = m_Passes;
        }

        /// <summary>True when this system cannot settle this load (not a game, or disabled by an exception): the first write then does
        /// not wait for it.</summary>
        internal bool SettleGaveUp => !m_Game || m_Disabled;

        /// <summary>The live model of a trail, or null.</summary>
        internal TrailSnowModel ModelOf(Entity trail) => m_Models.TryGetValue(trail, out TrailSnowModel m) ? m : null;

        /// <summary>A trail's 1.0.x RunSnow view (the score, stats, hub and groomers read it through GetRunSnow).</summary>
        internal bool TryGetRunSnow(Entity trail, out RunSnow s)
        {
            if (!m_Models.TryGetValue(trail, out TrailSnowModel m))
            {
                s = default;
                return false;
            }
            s = TrailSnowRules.ToRunSnow(m, TrailSnowRules.NaturalFresh(m, m_Simulation.frameIndex));   // The age cap
            return true;
        }

        /// <summary>A trail's monthly upkeep (sum of segment area x rate, TrailSnowRules.Upkeep).</summary>
        internal bool TryUpkeep(Entity trail, out RunUpkeep u)
        {
            if (!m_Models.TryGetValue(trail, out TrailSnowModel m))
            {
                u = default;
                return false;
            }
            u = TrailSnowRules.Upkeep(m, m_Seasons.GunsMayRun(m_Seasons.AreaOf(trail)));
            return true;
        }

        /// <summary>Whether a trail's guns made snow on any segment in the last pass (plumes, the hub's gun line).</summary>
        internal bool GunsMaking(Entity trail) => m_Models.TryGetValue(trail, out TrailSnowModel m) && TrailSnowRules.AnyMaking(m);

        /// <summary>Whether the guns make snow on the segment a gun at <paramref name="xz"/> stands beside (a plume at that gun):
        /// false for a gun farther than the trail's half width plus TrailSnowRules.GunReachM from its spine.</summary>
        internal bool GunsMakingAt(Entity trail, float2 xz)
        {
            if (!m_Models.TryGetValue(trail, out TrailSnowModel m))
                return false;
            int seg = TrailSnowRules.GunSegment(m, xz);
            return seg >= 0 && (m.Flags[seg] & TrailSnowRules.SegMaking) != 0;
        }

        /// <summary>Hook: skiers on each segment per hour over the trail's capacity per hour (null = the CCC estimate).</summary>
        internal void SetTraffic(Entity trail, float[] loadPerSegment)
        {
            if (loadPerSegment == null)
                m_Traffic.Remove(trail);
            else
                m_Traffic[trail] = loadPerSegment;
        }
    }
}
