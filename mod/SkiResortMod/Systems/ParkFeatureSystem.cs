// Terrain park features: stands each park's features as props, DERIVED from the trail's
// saved SkiTrailFeature list (TerrainParkRules), and keeps them current.
//   * Never saved: the TrailSignSystem.Spawn idiom: the prefab's archetype minus Static, plus Stopped, InterpolatedTransform and
//     LivePath. The saver skips LivePath and ClearSystem destroys every PrefabRef entity on a load, so a save holds no feature prop and the
//     first pass after a load stands them again from the lists. Not clickable, no bulldoze.
//   * Pose: TerrainParkRules.Pose (the takeoff on the feature lane, pitched to a least-squares line through 5 terrain samples, rolled to the cross
//     slope). Re-stood when a park's input changes (spine, the LIVE trail flags, features, the snow under each: TerrainParkRules.StandKey) and,
//     every HeightCheckS of real time, when the terrain under an anchor (each feature's takeoff, middle and end, each mast and flag) moved
//     more than TerrainParkRules.HeightDriftM since the stand (a terrain edit; the anchors keep the terrain height, never the fitted one).
//   * Live flags: TrailSystem.Trails() is a cache rebuilt on an edit; TrailSnowSystem flips FlagOpen with no edit. Every
//     read of a trail's flags here goes through FlagsOf (TrailSignSystem.Closures' idiom), so a season flip stands or removes the features
//     (and so the score term, the upkeep and the gate) within one pass. Gate: TrailBatch TB-PK9 (the pure half and a source scan).
//   * Snow (TerrainParkRules.Stands): a feature stands while the mean depth under it reaches the trail's open bar and stays over its keep
//     bar (SnowHolds), open or not (a night, player or storm close keeps it); a halfpipe also needs the trail's snow guns on. WaitOf says why.
//   * Halfpipe dressing (TerrainParkRules.PipeDress): on a lit trail SkiPisteFloodlightTall masts in pairs along both decks, aimed
//     into the pipe with the lit-trail mast aim (MastAimRules); the vanilla flag (TerrainParkRules.FlagPrefabs, the first one loaded, with its
//     cloth FlagCloth) at the pipe's four corners. Never saved. The dressing stands only with the pipe's own art (masts around an
//     invisible pipe would read odd). The masts' lights: a new prop reads the light conditions when it is created; at each dark-signal flip
//     this system stamps EffectsUpdated on its masts (SkiNightLightSystem's rule; those only stamp the placer's SkiRunPropMember props).
//   * Prefabs by name (PIPELINE PREFABID: the name-only PrefabID, else the name scan), once per load. A missing prefab skips its props with
//     one [prefab] line (the A1 art is imported separately).
//   * Reads for others: the park size and upkeep of what stands (the score term, the upkeep line), the entrance gate slot (TrailSignSystem,
//     its ParkGate kind) and counts (hub, dev).
// Phase: Modification4B (Mod.cs, beside TrailSignSystem). Game mode only.
// Log discipline: one ARMED line per load, one [prefab] line, one [plan] line per re-stand, one [lights] line per flip with masts, a one-shot
// "!!!" catch that turns the system off until the next load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Effects;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ParkFeatureSystem : GameSystemBase
    {
        private const string Tag = "Park";
        private const int CheckEveryFrames = 32;
        private const double HeightCheckS = 60.0;

        private struct PrefabInfo
        {
            public Entity Prefab;
            public EntityArchetype Archetype;
            public EntityArchetype Live;   // PrefabLookup.LivePropArchetype (default: Spawn takes five structural changes)
        }

        /// <summary>One feature that stands: where on its trail (the arc of its top end, the place beside the feature lane), and its pose
        /// (origin = the top end, Axis = downhill).</summary>
        internal struct Stood
        {
            public Entity Trail;
            public byte Kind, Size;
            public float AtM, LateralM, LengthM, WidthM;
            public ParkPose Pose;

            /// <summary>Its outline in plan, for whoever has to pass it.</summary>
            internal void AddTo(List<SnowcatBox> boxes, List<SnowcatPipe> pipes)
            {
                if (Kind == TerrainParkRules.KindPipe)
                    pipes.Add(new SnowcatPipe { Origin = Pose.Pos.xz, Axis = Pose.Axis, LengthM = LengthM, WidthM = WidthM });
                else
                    boxes.Add(new SnowcatBox { Center = Pose.Pos.xz + 0.5f * LengthM * Pose.Axis, Axis = Pose.Axis, Half = 0.5f * new float2(LengthM, WidthM) });
            }
        }

        /// <summary>Moves when a feature stands or goes.</summary>
        internal int Revision { get; private set; }

        /// <summary>What stands for one park trail.</summary>
        private sealed class Standing
        {
            public ulong Key;
            public readonly List<Entity> Props = new List<Entity>();
            public readonly List<Entity> Dress = new List<Entity>();   // of Props: a halfpipe's masts and flags
            public readonly List<Stood> Features = new List<Stood>();
            public readonly List<Entity> Masts = new List<Entity>();
            public readonly List<float2> AnchorXZ = new List<float2>();
            public readonly List<float> AnchorY = new List<float>();
            public int Size, Upkeep, Planned, Count;
            public float GateAtM = -1f;
            public readonly List<bool> SnowHeld = new List<bool>();          // per item: the snow held it on the last pass (SnowHolds' hysteresis)
            public readonly List<ParkWaitInfo> Waits = new List<ParkWaitInfo>();   // per item, every pass
        }

        public static ParkFeatureSystem Current { get; private set; }

        private TrailSystem m_Trails;
        private TrailSnowSystem m_TrailSnow;
        private PrefabSystem m_Prefabs;
        private SkiDarkSignalSystem m_Dark;

        private bool m_Settled;
        private bool m_Game, m_Armed, m_Failed, m_Resolved, m_HaveNight, m_LastNight;
        private ErrorLatch m_Error;
        private readonly Dictionary<string, PrefabInfo> m_PrefabByName = new Dictionary<string, PrefabInfo>();
        private readonly Dictionary<Entity, Standing> m_Standing = new Dictionary<Entity, Standing>();
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<ParkDress> m_Dress = new List<ParkDress>();
        private string m_Flag, m_FlagCloth;
        private readonly List<ParkItem> m_Stood = new List<ParkItem>();
        private readonly List<bool> m_SnowOk = new List<bool>();
        private readonly List<ParkWaitInfo> m_WaitNow = new List<ParkWaitInfo>();
        private SnowLineSystem m_SnowLine;
        private readonly List<float2> m_Anchors = new List<float2>();
        // What the pipe dressing keeps clear of, read once per pass (ReadBlockers)
        private readonly List<float2> m_BlockTops = new List<float2>(), m_BlockBottoms = new List<float2>(), m_BlockStations = new List<float2>();
        private readonly List<float4> m_BlockLines = new List<float4>();
        private bool m_BlockersRead;
        private LiftCensusSystem m_LiftCensus;
        // the trees a re-stand fells (TerrainParkRules.TreeBox / FellsTree)
        private Game.Objects.SearchSystem m_ObjectSearch;
        private readonly List<float2[]> m_TreeBoxes = new List<float2[]>();
        private readonly List<float2> m_TreeDress = new List<float2>();
        /// <summary>Trees the stands felled this load (dev / bridge).</summary>
        public int TreesFelled { get; private set; }
        private int m_Frame;
        private readonly Stopwatch m_Clock = new Stopwatch();
        private double m_NextHeightS;

        /// <summary>Changes when a park's entrance gate comes, goes, moves or changes size (TrailSignSystem's input hash).</summary>
        public int GateRevision { get; private set; }

        /// <summary>Parks with at least one standing feature, standing features, standing props in all (dev / bridge / hub).</summary>
        public int ParksStanding { get; private set; }
        public int FeaturesStanding { get; private set; }
        public int PropsStanding { get; private set; }
        /// <summary>Re-stands this load (dev / bridge).</summary>
        public int Stands { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<PrefabData>(isReadOnly: true);
            GetComponentLookup<ObjectData>(isReadOnly: true);
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_TrailSnow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Dark = World.GetOrCreateSystemManaged<SkiDarkSignalSystem>();
            m_Clock.Start();
            Current = this;
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Standing.Clear();   // ClearSystem destroyed every PrefabRef entity: nothing of ours stands after a load
            m_Armed = m_Failed = m_Resolved = m_HaveNight = m_Settled = false;
            m_Frame = 0;
            m_NextHeightS = 0.0;
            ParksStanding = FeaturesStanding = PropsStanding = Stands = TreesFelled = 0;
            GateRevision++;
        }

        // ---------------------------------------------------------------------------------------------------------------- reads

        /// <summary>The park size of what stands on <paramref name="trail"/> now (0 none, 1 S, 2 M, 3 L): the score term's input.</summary>
        public int StandingSize(Entity trail) => m_Standing.TryGetValue(trail, out Standing s) ? s.Size : 0;

        /// <summary>The monthly upkeep of the features standing on <paramref name="trail"/> (in season: a feature stands only then).</summary>
        public int MonthlyUpkeep(Entity trail) => m_Standing.TryGetValue(trail, out Standing s) ? s.Upkeep : 0;

        /// <summary>The features standing on <paramref name="trail"/> now.</summary>
        public int StandingFeatures(Entity trail) => m_Standing.TryGetValue(trail, out Standing s) ? s.Count : 0;

        /// <summary>The first look after a load is over, and nothing waits for the ground.</summary>
        internal bool Settled => !m_Game || m_Failed || m_Settled;

        /// <summary>Adds every feature whose prop stands.</summary>
        internal void StandingFeatures(List<Stood> into)
        {
            foreach (Standing s in m_Standing.Values)
                into.AddRange(s.Features);
        }

        /// <summary>Adds the masts and flags of the halfpipes (never saved, so in no search tree).</summary>
        internal void StandingProps(List<Entity> into)
        {
            foreach (Standing s in m_Standing.Values)
                into.AddRange(s.Dress);
        }

        /// <summary>The entrance gate of a park whose features stand: its arc on the trail and the size letter (1 S, 2 M, 3 L).</summary>
        public bool GateSlot(Entity trail, out float atM, out int size)
        {
            atM = -1f;
            size = 0;
            if (!m_Standing.TryGetValue(trail, out Standing s) || s.Size <= 0 || s.GateAtM < 0f)
                return false;
            atM = s.GateAtM;
            size = s.Size;
            return true;
        }

        /// <summary>The snow under each item of a trail (TerrainParkRules.SnowHolds), into <paramref name="ok"/> and <paramref name="waits"/>
        /// (item order). Snow gating off: every feature stands. A trail whose snow is not read yet (a load: the natural snow is not saved)
        /// keeps its saved open state, so a load does not pull the features. <paramref name="prev"/> = the last pass's result (the hysteresis).</summary>
        private void SnowOf(Entity trail, int flags, List<ParkItem> items, Standing prev, List<bool> ok, List<ParkWaitInfo> waits)
        {
            ok.Clear();
            waits.Clear();
            TrailSnowModel m = m_TrailSnow?.ModelOf(trail);
            bool gating = m_SnowLine == null || m_SnowLine.IsSnowGatingEnabled();
            bool read = m != null && m.Count > 0 && m.StepM > 0f && m.NaturalKnown;
            bool savedOpen = (flags & TrailRules.FlagOpen) != 0;
            for (int i = 0; i < items.Count; i++)
            {
                ParkItem it = items[i];
                ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
                bool snow = true;
                float now = -1f, need = m != null ? m.OpenBarM : -1f;
                if (spec != null && gating)
                {
                    if (!read)
                        snow = savedOpen;
                    else
                    {
                        now = MeanDepth(m, it.AtM, it.AtM + spec.LengthM);
                        bool held = prev != null && i < prev.SnowHeld.Count ? prev.SnowHeld[i] : savedOpen;
                        snow = TerrainParkRules.SnowHolds(now, m.OpenBarM, m.KeepBarM, held);
                    }
                }
                ok.Add(snow);
                waits.Add(new ParkWaitInfo { Why = TerrainParkRules.WaitOf(flags, it.Kind, it.Size, snow), NowM = now, NeedM = need });
            }
        }

        /// <summary>The mean effective depth (m) of the segments a stretch of the trail covers (TrailSnowModel.Depth).</summary>
        private static float MeanDepth(TrailSnowModel m, float fromM, float toM)
        {
            int from = math.clamp((int)math.floor(fromM / m.StepM), 0, m.Count - 1);
            int to = math.clamp((int)math.floor(toM / m.StepM), from, m.Count - 1);
            float sum = 0f;
            for (int i = from; i <= to; i++)
                sum += m.Depth(i);
            return sum / (to - from + 1);
        }

        /// <summary>Why the feature at item index <paramref name="item"/> of <paramref name="trail"/> waits (None = it stands, or nothing is
        /// known yet), with the snow under it and the depth it waits for (m; the snow -1 = not read).</summary>
        internal ParkWaitInfo WaitOf(Entity trail, int item) =>
            m_Standing.TryGetValue(trail, out Standing s) && item >= 0 && item < s.Waits.Count ? s.Waits[item] : default;

        /// <summary>The first waiting feature of the trail (the guns before the snow): the hub row's reason.</summary>
        internal ParkWaitInfo WaitOfTrail(Entity trail)
        {
            if (!m_Standing.TryGetValue(trail, out Standing s))
                return default;
            ParkWaitInfo best = default;
            foreach (ParkWaitInfo w in s.Waits)
                if (w.Why == ParkWait.NoGuns)
                    return w;
                else if (w.Why == ParkWait.NoSnow && best.Why == ParkWait.None)
                    best = w;
            return best;
        }

        // ---------------------------------------------------------------------------------------------------------------- update

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ParkFeatureSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Failed)
                return;
            try
            {
                if (++m_Frame < CheckEveryFrames)
                    return;
                m_Frame = 0;
                if (!m_Resolved)
                    Resolve();
                if (!m_Armed)
                {
                    m_Armed = true;
                    SkiLog.Armed(Tag, $"{Tag}: ARMED (terrain park features: never-saved props from the trails' SkiTrailFeature lists, every " +
                                 $"{CheckEveryFrames} frames; height check every {HeightCheckS:F0} s; flag prefab {m_Flag ?? "none"})");
                }
                bool heights = m_Clock.Elapsed.TotalSeconds >= m_NextHeightS;
                if (heights)
                    m_NextHeightS = m_Clock.Elapsed.TotalSeconds + HeightCheckS;
                Pass(heights);
                Lights();
            }
            catch (Exception e)
            {
                m_Failed = true;
                m_Error.Fail(nameof(ParkFeatureSystem), ": terrain park features are off until the next load (the saved parks are " +
                                                        "untouched). Please report this stack", e);
                try
                {
                    foreach (Standing s in m_Standing.Values)
                        Unstand(s);
                    m_Standing.Clear();
                }
                catch (Exception)
                {
                    // the load clears what is left
                }
            }
        }

        /// <summary>The lift stations and line chords, read once per pass.</summary>
        private void ReadBlockers()
        {
            if (m_BlockersRead)
                return;
            m_BlockersRead = true;
            m_Trails.LiftStations(m_BlockTops, m_BlockBottoms);
            m_BlockStations.Clear();
            m_BlockStations.AddRange(m_BlockTops);
            m_BlockStations.AddRange(m_BlockBottoms);
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_LiftCensus == null)
                m_BlockLines.Clear();
            else
                m_LiftCensus.CopyLineChords(m_BlockLines);
        }

        /// <summary>True when the point lies on a trail other than <paramref name="self"/> (SkiRunPropSystem.Placer's rule: a bowl is its mask).</summary>
        private bool OnOtherTrail(IReadOnlyList<TrailSystem.Entry> all, Entity self, float2 p)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Entity == self)
                    continue;
                if (all[i].Trail.m_Kind == TrailRules.TrailBowl)
                {
                    if (CoverageRules.Hits(m_Trails.InfoOf(all[i].Entity)?.Mask, p))
                        return true;
                    continue;
                }
                if (TrailRules.Hits(all[i].Shape, p, 0f, out _))
                    return true;
            }
            return false;
        }

        /// <summary>A trail's flags read live (the cache keeps its last edit's; TrailSignSystem.Closures' FlagsOf).</summary>
        private int FlagsOf(TrailSystem.Entry e) =>
            EntityManager.TryGetComponent(e.Entity, out SkiTrail t) ? t.m_Flags : e.Trail.m_Flags;

        private void Pass(bool heights)
        {
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            m_Seen.Clear();
            Func<float2, float> height = null;
            int parks = 0, features = 0, props = 0;
            bool waits = false;
            m_BlockersRead = false;
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                int flags = FlagsOf(e);
                if ((flags & TrailRules.FlagPark) == 0 || !EntityManager.HasBuffer<SkiTrailFeature>(e.Entity))
                    continue;
                SkiTrailFeature[] saved = m_Trails.FeaturesOf(e.Entity);
                if (saved.Length == 0)
                    continue;
                m_Seen.Add(e.Entity);
                bool lit = (flags & TrailRules.FlagLights) != 0;
                List<ParkItem> items = TerrainParkRules.Items(e.Shape, saved);
                m_Standing.TryGetValue(e.Entity, out Standing st);
                SnowOf(e.Entity, flags, items, st, m_SnowOk, m_WaitNow);
                ulong key = TerrainParkRules.StandKey(flags, e.Shape, saved, items, m_SnowOk, lit, m_PrefabByName.Count);
                bool pipeStands = false;
                for (int k = 0; k < items.Count; k++)
                    if (items[k].Kind == TerrainParkRules.KindPipe && TerrainParkRules.Stands(flags, items[k].Kind, items[k].Size, m_SnowOk[k]))
                        pipeStands = true;
                if (pipeStands)
                {
                    // A lift or a trail built next to the pipe later re-stands its masts and flags
                    ReadBlockers();
                    key = TerrainParkRules.BlockersKey(key, m_BlockStations, m_BlockLines, m_Trails.Version);
                }
                bool drift = false;
                if (st != null && st.Key == key && heights)
                {
                    height = height ?? m_Trails.HeightFunc();
                    drift = TerrainParkRules.Drifted(st.AnchorXZ, st.AnchorY, height);
                }
                if (st == null || st.Key != key || drift)
                {
                    height = height ?? m_Trails.HeightFunc();
                    waits |= height == null || m_Trails.BedWaits(e.Entity, height);
                    if (height == null)
                        continue;   // no terrain yet: the next pass
                    if (m_Trails.BedWaits(e.Entity, height))
                        continue;   // a halfpipe bed we just wrote is not in the CPU heights yet: stand on it, not on the old ground
                    if (st == null)
                        m_Standing[e.Entity] = st = new Standing();
                    Restand(e, flags, st, items, key, lit, height, drift);
                }
                st.SnowHeld.Clear();
                st.SnowHeld.AddRange(m_SnowOk);
                st.Waits.Clear();
                st.Waits.AddRange(m_WaitNow);
                if (st.Count > 0)
                    parks++;
                features += st.Count;
                props += st.Props.Count;
            }
            m_Gone.Clear();
            foreach (KeyValuePair<Entity, Standing> kv in m_Standing)
                if (!m_Seen.Contains(kv.Key))
                    m_Gone.Add(kv.Key);
            foreach (Entity g in m_Gone)
            {
                Standing s = m_Standing[g];
                int n = s.Props.Count;
                if (s.GateAtM >= 0f)
                    GateRevision++;
                Unstand(s);
                m_Standing.Remove(g);
                Mod.Log.Info($"{Tag} [plan] {SkiLog.Ent(g)}: no longer a terrain park with features (off, natural or gone): {n} prop(s) removed");
            }
            m_Settled = !waits;
            ParksStanding = parks;
            FeaturesStanding = features;
            PropsStanding = props;
        }

        private void Restand(TrailSystem.Entry e, int flags, Standing st, List<ParkItem> items, ulong key, bool lit, Func<float2, float> height, bool drift)
        {
            int oldSize = st.Size;
            float oldGate = st.GateAtM;
            Unstand(st);
            st.Key = key;
            float[] arc = TrailRules.Arc(e.Shape.Pos);
            TerrainParkRules.StandPlan(flags, items, m_SnowOk, m_Stood, out int waiting, out int unknown);
            var stood = new List<ParkItem>(m_Stood.Count);
            m_TreeBoxes.Clear();
            m_TreeDress.Clear();
            int skipped = 0, masts = 0, flagsStood = 0, dressBlocked = 0;
            foreach (ParkItem it in m_Stood)
            {
                ParkSpec spec = TerrainParkRules.SpecOf(it.Kind, it.Size);
                if (!TerrainParkRules.Pose(e.Shape, arc, it, height, out ParkPose pose))
                    continue;
                stood.Add(it);   // it counts (score, upkeep, gate) even when its art is not loaded: the park is built
                if (!m_PrefabByName.TryGetValue(spec.Prefab, out PrefabInfo info))
                {
                    skipped++;
                    continue;   // no art: no dressing either (on purpose)
                }
                st.Props.Add(Spawn(info, pose.Pos, pose.Rot, Seed(pose.Pos, it.Kind)));
                st.Features.Add(new Stood { Trail = e.Entity, Kind = it.Kind, Size = it.Size, AtM = it.AtM, LateralM = it.LateralM, LengthM = spec.LengthM, WidthM = spec.WidthM, Pose = pose });
                m_TreeBoxes.Add(TerrainParkRules.TreeBox(pose, spec));   // its trees fall (only where the art stands)
                m_Anchors.Clear();
                TerrainParkRules.Anchors(pose, spec.LengthM, m_Anchors);
                foreach (float2 a in m_Anchors)
                    Anchor(a, height);
                if (it.Kind != TerrainParkRules.KindPipe)
                    continue;
                TerrainParkRules.PipeDress(pose, spec.LengthM, lit, m_Flag, m_FlagCloth, m_Dress);
                // The masts and flags keep the trail dressing's clear rules (stations, lift lines, other trails); the Placer drops
                // the same pipe mast points, so its own wall mast stands there instead
                ReadBlockers();
                Entity self = e.Entity;
                IReadOnlyList<TrailSystem.Entry> all = m_Trails.Trails();
                dressBlocked += TerrainParkRules.ClearDress(m_Dress, m_BlockStations, m_BlockLines, q => OnOtherTrail(all, self, q));
                foreach (ParkDress d in m_Dress)
                {
                    if (!m_PrefabByName.TryGetValue(d.Prefab, out PrefabInfo di))
                    {
                        skipped++;
                        continue;
                    }
                    float y = height(d.Pos);
                    var p = new float3(d.Pos.x, y, d.Pos.y);
                    quaternion rot = quaternion.LookRotationSafe(new float3(d.Fwd.x, 0f, d.Fwd.y), math.up());
                    Entity prop = Spawn(di, p, rot, Seed(p, d.Mast ? 101 : 102));
                    st.Props.Add(prop);
                    st.Dress.Add(prop);
                    m_TreeDress.Add(d.Pos);
                    Anchor(d.Pos, height);
                    if (d.Mast)
                    {
                        st.Masts.Add(prop);
                        masts++;
                    }
                    else
                        flagsStood++;
                }
            }
            int felled = FellTrees(out int fellCapped);
            TreesFelled += felled;
            st.Planned = items.Count;
            st.Count = stood.Count;
            Revision++;
            st.Size = TerrainParkRules.SizeOf(stood);
            st.Upkeep = TerrainParkRules.UpkeepOf(stood);
            st.GateAtM = st.Size > 0 ? TerrainParkRules.GateAtM(stood) : -1f;
            if (st.Size != oldSize || math.abs(st.GateAtM - oldGate) > 0.5f)
                GateRevision++;
            Stands++;
            Mod.Log.Info($"{Tag} [plan] {SkiLog.Ent(e.Entity)}: {stood.Count} of {items.Count} feature(s) stand (size {"-SML"[st.Size]}, upkeep " +
                         $"{st.Upkeep} a month), {st.Props.Count} prop(s) incl. {masts} mast(s) and {flagsStood} flag part(s); {waiting} wait " +
                         $"(for snow at the trail's open depth, or the halfpipe for its snow guns), {skipped} without loaded art, {dressBlocked} dressing part(s) kept clear of lifts and other trails, {unknown} unknown kind(s); " +
                         $"{felled} tree(s) felled in {m_TreeBoxes.Count} footprint(s) (+{TerrainParkRules.TreeMarginM:F0} m) and {m_TreeDress.Count} mast / flag spot(s) " +
                         $"({TerrainParkRules.TreeDressM:F0} m){(fellCapped > 0 ? $", {fellCapped} over the cap of {TerrainParkRules.MaxFellPerStand} stay" : "")}" +
                         $"{(drift ? "; the terrain moved" : "")}");

            void Anchor(float2 xz, Func<float2, float> h)
            {
                st.AnchorXZ.Add(xz);
                st.AnchorY.Add(h(xz));   // the terrain here now, the drift check's reference
            }
        }

        /// <summary>Fells the trees whose trunk stands in a footprint of
        /// this stand (m_TreeBoxes) or by a mast or flag (m_TreeDress), TerrainParkRules.FellsTree; the lift corridor's filter
        /// (not Deleted, no Owner, not burning, a TreeData prefab) and the bulldozer's end state (RunAreaEmit.DeleteLikeBulldozer, as the
        /// planner's trails and the cat tracks). The trees stay felled when the park goes (Remove all, Off, a thaw, Undo). Returns the count.</summary>
        private int FellTrees(out int capped)
        {
            capped = 0;
            if (!TerrainParkRules.TreeBounds(m_TreeBoxes, m_TreeDress, out float2 min, out float2 max))
                return 0;
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            // Synchronous read: complete the writer deps (the glade tool's CensusTrees idiom, Game.Objects/SearchSystem.cs:421-425)
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(64, Allocator.Temp);
            var doomed = new List<Entity>();
            try
            {
                var it = new SkiGladeToolSystem.TreeBoundsIterator { m_Bounds = new Bounds2(min, max), m_UseTriangle = false, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity t = found[k];
                    if (!EntityManager.Exists(t) || EntityManager.HasComponent<Deleted>(t) || EntityManager.HasComponent<Game.Tools.Temp>(t) ||
                        EntityManager.HasComponent<Owner>(t) || EntityManager.HasComponent<Game.Events.OnFire>(t))
                        continue;
                    if (!EntityManager.TryGetComponent(t, out PrefabRef pr) || !EntityManager.HasComponent<TreeData>(pr.m_Prefab) ||
                        !EntityManager.TryGetComponent(t, out Transform tr))
                        continue;
                    if (!TerrainParkRules.FellsTree(tr.m_Position.xz, m_TreeBoxes, m_TreeDress))
                        continue;
                    if (doomed.Count >= TerrainParkRules.MaxFellPerStand)
                    {
                        capped++;
                        continue;
                    }
                    doomed.Add(t);
                }
            }
            finally
            {
                found.Dispose();
            }
            foreach (Entity t in doomed)   // structural changes after the search tree read
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, t);
            return doomed.Count;
        }

        private void Unstand(Standing st)
        {
            Revision += st.Features.Count > 0 ? 1 : 0;
            foreach (Entity p in st.Props)
                if (EntityManager.Exists(p) && !EntityManager.HasComponent<Deleted>(p))
                    EntityManager.AddComponent<Deleted>(p);
            st.Props.Clear();
            st.Masts.Clear();
            st.Dress.Clear();
            st.Features.Clear();
            st.AnchorXZ.Clear();
            st.AnchorY.Clear();
            st.Count = st.Size = st.Upkeep = 0;
            st.GateAtM = -1f;
        }

        /// <summary>At a dark-signal flip the masts re-read their light conditions (EffectsUpdated, SkiNightLightSystem's rule).</summary>
        private void Lights()
        {
            bool night = m_Dark != null && m_Dark.Known ? m_Dark.LightsOn : false;
            bool flip = m_HaveNight && night != m_LastNight;
            m_HaveNight = true;
            m_LastNight = night;
            if (!flip)
                return;
            int n = 0;
            foreach (Standing s in m_Standing.Values)
                foreach (Entity m in s.Masts)
                    if (EntityManager.Exists(m) && !EntityManager.HasComponent<Deleted>(m))
                    {
                        EntityManager.AddComponent<EffectsUpdated>(m);
                        n++;
                    }
            if (n > 0)
                Mod.Log.Info($"{Tag} [lights] {(night ? "-> NIGHT" : "-> DAY")}: EffectsUpdated stamped on {n} halfpipe mast(s)");
        }

        // ---------------------------------------------------------------------------------------------------------------- props

        /// <summary>One never-saved prop (TrailSignSystem.Spawn's idiom): one structural change with the live archetype.</summary>
        private Entity Spawn(PrefabInfo info, float3 pos, quaternion rot, ushort seed) =>
            PrefabLookup.SpawnLiveProp(EntityManager, info.Prefab, info.Live, info.Archetype, new Transform(pos, rot), seed);

        private static ushort Seed(float3 pos, int salt)
        {
            uint h = math.hash(new int4((int)math.round(pos.x * 100f), (int)math.round(pos.y * 100f), (int)math.round(pos.z * 100f), salt + 31));
            return (ushort)math.max(1u, h & 0xFFFFu);
        }

        /// <summary>The park prefabs by name, once per load (PIPELINE PREFABID); the flag is the first of TerrainParkRules.FlagPrefabs loaded.</summary>
        private void Resolve()
        {
            m_Resolved = true;
            m_PrefabByName.Clear();
            var missing = new List<string>();
            string[] names = TerrainParkRules.AllPrefabs();
            Entity[] found = PrefabLookup.Resolve(m_Prefabs,
                GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>()), nameof(StaticObjectPrefab), names);
            for (int n = 0; n < names.Length; n++)
            {
                Entity e = found[n];
                if (e != Entity.Null && EntityManager.HasComponent<ObjectData>(e) && EntityManager.GetComponentData<ObjectData>(e).m_Archetype.Valid)
                {
                    EntityArchetype a = EntityManager.GetComponentData<ObjectData>(e).m_Archetype;
                    m_PrefabByName[names[n]] = new PrefabInfo { Prefab = e, Archetype = a, Live = PrefabLookup.LivePropArchetype(EntityManager, a) };
                }
                else
                    missing.Add(names[n]);
            }
            m_Flag = m_FlagCloth = null;
            foreach (string f in TerrainParkRules.FlagPrefabs)
                if (m_PrefabByName.ContainsKey(f))
                {
                    m_Flag = f;
                    string cloth = TerrainParkRules.FlagCloth(f);
                    m_FlagCloth = m_PrefabByName.ContainsKey(cloth) ? cloth : null;   // the pole without its cloth when only the pole loads
                    break;
                }
            string[] wanted = TerrainParkRules.AllPrefabs();
            Mod.Log.Info($"{Tag} [prefab]: {m_PrefabByName.Count} of {wanted.Length} found; halfpipe flag {m_Flag ?? "none (no flags)"}{(m_Flag != null ? $" with cloth {m_FlagCloth ?? "none"}" : "")}" +
                         (missing.Count > 0 ? $"; not loaded (their props are skipped, the parks still count): {string.Join(", ", missing)}" : ""));
        }
    }
}
