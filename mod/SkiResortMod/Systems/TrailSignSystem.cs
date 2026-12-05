// Trail signs (1.1, PLAN-1.1 T7; critique W5, forum #29, V2-IDEAS A34 / A59, OPP #4): signposts at forks, a board at each trail bottom,
// difficulty markers by the grading in use (A13: North American or European) and edge poles, all DERIVED from the trails. The plan is the
// pure TrailSignRules.Plan; this system stands it as props and keeps it current.
//   * Never saved. Each sign is the prefab's archetype minus Static, plus Stopped, InterpolatedTransform and LivePath (the groomer and gear
//     idiom: SkiGroomerSystem.Spawn, SkiCarrierSystem.CreateGearOf). The saver skips LivePath (SerializerSystem.cs:200-211, 1.7.0f1) and
//     ClearSystem destroys every PrefabRef entity on a load, so a save holds no sign and a load starts with none: the first pass after the
//     load stands them again from the trails. No search tree: not clickable, no bulldoze, no overlap.
//   * Input: TrailSystem.Trails() (shapes, kinds, flags: FlagSignsOff = none of the trail's own signs), the catalog's band and grade per
//     trail, DisplayState.Scheme and the lift stations. Checked every CheckEveryFrames frames by a cheap input hash; a change re-plans every
//     trail (milliseconds) and re-stands only the trails whose spots moved (TrailSignRules.Key per trail).
//   * Work is spread: at most MaxCreatesPerFrame signs stood and MaxDeletesPerFrame removed per frame.
//   * Terrain: a sign stands on the terrain height at its spot. Every HeightCheckS of real time the standing signs are compared with the
//     terrain; a trail with a sign off by more than HeightDriftM is stood again.
//   * Prefabs (TrailSignRules.AllPrefabs) are resolved once per load by name (PIPELINE PREFABID: the name-only PrefabID, else the name
//     scan). A prefab that is not loaded is skipped with one [prefab] line: the vanilla signpost and board stand without our set.
//     A variation (the EU disc, the pole) is chosen by its PseudoRandomSeed: the first seed from the spot's hash whose color pick
//     (SkiCarrierRules.GearColorIndex, MeshColorSystem's rule) is the wanted row.
// Phase: Modification4B (Mod.cs): MainLoop, so it runs while paused; a Deleted tag still reaches vanilla's Modification5 systems before
// CleanUpSystem; the new entities' Created / Updated give the first culling pass at PreCulling. Game mode only.
// T324 (TrailSignSystem.Junctions.cs): junction sign gantries at the decision points (they replace the signpost there) and a status board
// at each lift base with a live open / closed lamp; the lift lines feed the plan (signs keep clear of them).
// T330: Options "Trail signs" (ShowTrailSigns) off removes every sign this system stands (T7 and T324) and plans nothing; on stands them
// again from the trails (SignsWanted). One [option] line per switch.
// Log discipline: one ARMED line per load, one [prefab] line, one [plan] line per re-plan that changed anything (+ one [junction] line), one
// [cost] line per burst, at most one [lamp] line per minute, a one-shot "!!!" catch that turns the system off until the next load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem : GameSystemBase
    {
        private const int CheckEveryFrames = 30;
        private const int MaxCreatesPerFrame = 64;
        private const int MaxDeletesPerFrame = 256;
        private const double HeightCheckS = 60.0;
        private const float HeightDriftM = 0.25f;
        private const int SeedTries = 256;

        private struct PrefabInfo
        {
            public Entity Prefab;
            public EntityArchetype Archetype;
        }

        private sealed class Standing
        {
            public ulong Key;
            public bool Seen;
            public readonly List<Entity> Signs = new List<Entity>();
            public readonly List<float3> At = new List<float3>();
        }

        private struct Pending
        {
            public Entity Trail;
            public SignSpot Spot;
        }

        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_Prefabs;

        private bool m_Armed, m_Failed, m_Resolved;
        private readonly Dictionary<string, PrefabInfo> m_PrefabByName = new Dictionary<string, PrefabInfo>();
        private readonly Dictionary<Entity, Standing> m_Standing = new Dictionary<Entity, Standing>();
        private readonly List<Pending> m_Queue = new List<Pending>();
        private readonly List<Entity> m_Deletes = new List<Entity>();
        private ulong m_InputHash;
        private int m_Frame;
        private readonly Stopwatch m_Clock = new Stopwatch();
        private double m_NextHeightS;

        // plan scratch
        private readonly List<SignTrail> m_PlanTrails = new List<SignTrail>();
        private readonly List<Entity> m_PlanEntities = new List<Entity>();
        private readonly List<SignSpot> m_Spots = new List<SignSpot>();
        private readonly List<float2> m_Tops = new List<float2>(), m_Bottoms = new List<float2>(), m_Stations = new List<float2>();
        private List<SignSpot>[] m_ByTrail = new List<SignSpot>[0];

        // the burst's numbers for the [cost] line
        private bool m_BurstOn;
        private int m_BurstCreated, m_BurstDeleted, m_BurstSkipped, m_BurstFrames;
        private long m_BurstTicks, m_BurstMaxTicks;

        /// <summary>Signs standing now (dev / bridge).</summary>
        public int StandingCount { get; private set; }

        /// <summary>Signs still queued to stand (dev / bridge).</summary>
        public int QueuedCount => m_Queue.Count;

        /// <summary>Re-plans this load (dev / bridge).</summary>
        public int Plans { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Clock.Start();
        }

        /// <summary>Never throws (GameSystemBase disables a system whose OnGamePreload throws). ClearSystem destroys every sign entity on a
        /// load, so forgetting them here leaves nothing behind.</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            ResetState();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ResetState();
            m_Armed = mode == GameMode.Game;
            m_Failed = false;
            m_Resolved = false;
            Plans = 0;
            if (m_Armed)
                Mod.Log.Info("TrailSigns ARMED: signposts, boards, difficulty markers and edge poles derived from the trails, never saved " +
                             $"(re-plan check every {CheckEveryFrames} frames, at most {MaxCreatesPerFrame} stood per frame)");
        }

        private void ResetState()
        {
            m_Standing.Clear();
            m_Queue.Clear();
            m_Deletes.Clear();
            m_InputHash = 0;
            m_Frame = 0;
            m_NextHeightS = m_Clock.Elapsed.TotalSeconds + HeightCheckS;
            StandingCount = 0;
            m_BurstOn = false;
            m_SignsOff = false;   // a load with the option off logs its one [option] line again
            ResetJunctions();
        }

        protected override void OnUpdate()
        {
            if (!m_Armed || m_Failed)
                return;
            try
            {
                if (!m_Resolved)
                    Resolve();
                if (!SignsWanted())
                    return;
                if (++m_Frame % CheckEveryFrames == 0)
                    CheckInputs();
                if (m_Deletes.Count == 0 && m_Queue.Count == 0 && !JunctionBusy)
                {
                    if (m_BurstOn)
                        EndBurst();
                    CheckLamps();
                    double now = m_Clock.Elapsed.TotalSeconds;
                    if (now >= m_NextHeightS)
                    {
                        m_NextHeightS = now + HeightCheckS;
                        CheckHeights();
                    }
                    return;
                }
                long start = Stopwatch.GetTimestamp();
                m_BurstOn = true;
                DrainDeletes();
                DrainCreates();
                long ticks = Stopwatch.GetTimestamp() - start;
                m_BurstFrames++;
                m_BurstTicks += ticks;
                m_BurstMaxTicks = Math.Max(m_BurstMaxTicks, ticks);
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error($"TrailSigns !!! {ex.GetType().Name}: {ex.Message}; signs off until the next load\n{ex.StackTrace}");
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- the option

        private bool m_SignsOff;

        /// <summary>T330, Options "Trail signs" (SkiResortSettings.ShowTrailSigns, read every frame). Off: once, every standing and queued
        /// sign (trails, gantries, boards) is dropped and queued for removal, then only the removals run (MaxDeletesPerFrame) and nothing
        /// is planned. On again: the next input check re-plans from nothing and stands every sign anew. The signs are never saved, so a
        /// load with the option off stands none. False while off.</summary>
        private bool SignsWanted()
        {
            bool show = Mod.Settings == null || Mod.Settings.ShowTrailSigns;
            if (show)
            {
                if (m_SignsOff)
                {
                    m_SignsOff = false;
                    m_InputHash = 0;   // the next check re-plans every trail, gantry and board
                    m_Frame = CheckEveryFrames - 1;
                    Mod.Log.Info("TrailSigns [option]: Trail signs on, standing the signs again from the trails");
                }
                return true;
            }
            if (!m_SignsOff)
            {
                m_SignsOff = true;
                int before = m_Deletes.Count;
                foreach (KeyValuePair<Entity, Standing> kv in m_Standing)
                    Unstand(kv.Key, kv.Value);
                m_Standing.Clear();
                m_Queue.Clear();
                foreach (GantryStanding g in m_Gantries.Values)
                    UnstandGantry(g);
                foreach (BoardStanding b in m_Boards.Values)
                    UnstandBoard(b);
                ResetJunctions();
                m_InputHash = 0;
                Mod.Log.Info($"TrailSigns [option]: Trail signs off, removing {m_Deletes.Count - before} sign(s) " +
                             $"(at most {MaxDeletesPerFrame} per frame); nothing is planned while off");
            }
            if (m_Deletes.Count > 0)
            {
                long start = Stopwatch.GetTimestamp();
                m_BurstOn = true;
                DrainDeletes();
                long ticks = Stopwatch.GetTimestamp() - start;
                m_BurstFrames++;
                m_BurstTicks += ticks;
                m_BurstMaxTicks = Math.Max(m_BurstMaxTicks, ticks);
            }
            else if (m_BurstOn)
                EndBurst();
            return false;
        }

        // ---------------------------------------------------------------------------------------------------------------- prefabs

        /// <summary>The T7 set and the junction set (T324), resolved together once per load.</summary>
        private static readonly string[] AllSignPrefabs = Concat(TrailSignRules.AllPrefabs, JunctionSignRules.AllPrefabs);

        private static string[] Concat(string[] a, string[] b)
        {
            var all = new string[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        private void Resolve()
        {
            m_Resolved = true;
            m_PrefabByName.Clear();
            var missing = new List<string>();
            EntityQuery objects = default;
            NativeArray<Entity> all = default;
            try
            {
                foreach (string name in AllSignPrefabs)
                {
                    Entity e = Entity.Null;
                    if (m_Prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), name), out PrefabBase p) && p != null)
                        m_Prefabs.TryGetEntity(p, out e);
                    if (e == Entity.Null)
                    {
                        if (!all.IsCreated)
                        {
                            objects = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
                            all = objects.ToEntityArray(Allocator.Temp);
                        }
                        foreach (Entity candidate in all)
                            if (m_Prefabs.GetPrefabName(candidate) == name)
                            {
                                e = candidate;
                                break;
                            }
                    }
                    if (e != Entity.Null && EntityManager.HasComponent<ObjectData>(e) && EntityManager.GetComponentData<ObjectData>(e).m_Archetype.Valid)
                        m_PrefabByName[name] = new PrefabInfo { Prefab = e, Archetype = EntityManager.GetComponentData<ObjectData>(e).m_Archetype };
                    else
                        missing.Add(name);
                }
            }
            finally
            {
                if (all.IsCreated)
                    all.Dispose();
            }
            Mod.Log.Info($"TrailSigns [prefab]: {m_PrefabByName.Count} of {AllSignPrefabs.Length} found (T7 {TrailSignRules.AllPrefabs.Length}, junction " +
                         $"{JunctionSignRules.AllPrefabs.Length})" +
                         (missing.Count > 0 ? $"; not loaded (their signs are skipped): {string.Join(", ", missing)}" : ""));
        }

        // ---------------------------------------------------------------------------------------------------------------- plan

        /// <summary>A cheap hash of everything the plan reads. Unchanged = nothing to do.</summary>
        private ulong InputHash(IReadOnlyList<TrailSystem.Entry> trails)
        {
            ulong h = 14695981039346656037UL;
            void U(uint v)
            {
                h ^= v;
                h *= 1099511628211UL;
            }
            U((uint)m_Trails.Version);   // shapes, kinds, flags (FlagSignsOff), trails made or deleted
            U((uint)DisplayState.Scheme);
            // the looks: each trail's difficulty marker and pole (not the catalog's revision: it moves with facts the signs never read)
            for (int i = 0; i < trails.Count; i++)
            {
                int band = -1;
                float grade = 0f;
                if (m_Catalog.TryGetRow(trails[i].Entity, out SkiRunCatalogSystem.RunRow row) && row.Band >= 0)
                {
                    band = row.Band;
                    grade = row.GradePct;
                }
                U((uint)TrailSignRules.DifficultyStyle(GradeScheme.European, band, grade) | ((uint)(band + 1) << 8));
            }
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            U((uint)m_Tops.Count);
            U((uint)m_Bottoms.Count);
            foreach (float2 p in m_Tops)
                U((uint)math.hash(math.round(p)));
            foreach (float2 p in m_Bottoms)
                U((uint)math.hash(math.round(p)));
            U((uint)trails.Count);
            HashJunctionInputs(U);   // T324: the lift census, the line chords, the names seam
            return h == 0 ? 1 : h;
        }

        private void CheckInputs()
        {
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            ulong h = InputHash(trails);
            if (h == m_InputHash)
                return;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;   // the gantries' fall check reads the terrain: plan once it is there
            m_InputHash = h;
            Replan(trails, heights);
        }

        private void Replan(IReadOnlyList<TrailSystem.Entry> trails, TerrainHeightData heights)
        {
            long start = Stopwatch.GetTimestamp();
            m_PlanTrails.Clear();
            m_PlanEntities.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                int band = -1;
                float grade = 0f;
                if (m_Catalog.TryGetRow(e.Entity, out SkiRunCatalogSystem.RunRow row) && row.Band >= 0)
                {
                    band = row.Band;
                    grade = row.GradePct;
                }
                m_PlanTrails.Add(new SignTrail { Shape = e.Shape, Kind = e.Trail.m_Kind, Flags = e.Trail.m_Flags, Band = band, GradePct = grade });
                m_PlanEntities.Add(e.Entity);
            }
            m_Stations.Clear();
            m_Stations.AddRange(m_Tops);
            m_Stations.AddRange(m_Bottoms);
            GradeScheme scheme = DisplayState.Scheme;
            CollectLifts(JunctionSignSeam.NamesAvailable);   // T324: the lift rows and the line chords
            // wave 4: lift tops are decision points; T324: the lift lines push signposts and boards off them, the decisions feed the gantries
            TrailSignRules.Plan(m_PlanTrails, m_Stations, m_Tops, m_Lines, scheme, m_Spots, m_PlanOut);
            PlanJunctions(scheme, heights);   // drops the T7 signposts a gantry replaces and the poles / markers by a gantry or a board

            int n = m_PlanTrails.Count;
            if (m_ByTrail.Length < n)
            {
                var grown = new List<SignSpot>[Math.Max(n, 2 * m_ByTrail.Length)];
                Array.Copy(m_ByTrail, grown, m_ByTrail.Length);
                m_ByTrail = grown;
            }
            for (int i = 0; i < n; i++)
            {
                if (m_ByTrail[i] == null)
                    m_ByTrail[i] = new List<SignSpot>();
                m_ByTrail[i].Clear();
            }
            foreach (SignSpot s in m_Spots)
                if (s.Trail >= 0 && s.Trail < n)
                    m_ByTrail[s.Trail].Add(s);

            foreach (Standing st in m_Standing.Values)
                st.Seen = false;
            int changed = 0, queued = 0;
            for (int i = 0; i < n; i++)
            {
                Entity trail = m_PlanEntities[i];
                ulong key = TrailSignRules.Key(m_ByTrail[i], i) ^ (ulong)SchemeSalt(scheme);
                if (m_Standing.TryGetValue(trail, out Standing st))
                {
                    st.Seen = true;
                    if (st.Key == key)
                        continue;
                    Unstand(trail, st);
                }
                else
                {
                    st = new Standing();
                    m_Standing[trail] = st;
                    st.Seen = true;
                }
                st.Key = key;
                changed++;
                foreach (SignSpot s in m_ByTrail[i])
                {
                    m_Queue.Add(new Pending { Trail = trail, Spot = s });
                    queued++;
                }
            }
            var gone = new List<Entity>();
            foreach (KeyValuePair<Entity, Standing> kv in m_Standing)
                if (!kv.Value.Seen)
                    gone.Add(kv.Key);
            foreach (Entity trail in gone)
            {
                Unstand(trail, m_Standing[trail]);
                m_Standing.Remove(trail);
            }
            RestandJunctions(out int jQueued, out int jGone);
            Plans++;
            if (jQueued > 0 || jGone > 0 || m_PlanOut.MovedForLifts > 0 || m_PlanOut.DroppedForLifts > 0)
            {
                int blades = 0, back = 0;
                foreach (GantryPlan g in m_Junctions.Gantries)
                {
                    blades += g.Front.Count + g.Back.Count;
                    back += g.Back.Count;
                }
                Mod.Log.Info($"TrailSigns [junction]: {m_PlanOut.Decisions.Count} decision point(s) -> {m_Junctions.Gantries.Count} gantr(ies) " +
                             $"({blades} blade(s), {back} on back faces, {m_Junctions.Paired} paired), {m_Junctions.FewRows} with under 2 rows, " +
                             $"{m_Junctions.NoSpot} with no clear spot (signpost kept), {m_Junctions.RowsDropped} row(s) over {JunctionSignRules.MaxRows} dropped; " +
                             $"{m_Junctions.Boards.Count} board(s) of {m_Lifts.Count} lift(s) ({m_Junctions.BoardNoSpot} with no clear spot); names " +
                             $"{(JunctionSignSeam.NamesAvailable ? "on" : "off")}; lift lines {m_Lines.Count}: {m_PlanOut.MovedForLifts} T7 sign(s) moved off, " +
                             $"{m_PlanOut.DroppedForLifts} dropped; {jQueued} queued, {jGone} removed");
            }
            if (changed > 0 || gone.Count > 0)
            {
                double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                Mod.Log.Info($"TrailSigns [plan]: {n} trail(s), {m_Spots.Count} spot(s) ({scheme}), {changed} trail(s) re-stood, {gone.Count} gone, " +
                             $"{queued} queued, {m_Deletes.Count} to remove; planned in {ms:F2} ms");
            }
        }

        private static int SchemeSalt(GradeScheme s) => s == GradeScheme.European ? 0x5EED : 0;

        /// <summary>Queues a trail's standing signs for removal and drops its signs still queued.</summary>
        private void Unstand(Entity trail, Standing st)
        {
            m_Deletes.AddRange(st.Signs);
            st.Signs.Clear();
            st.At.Clear();
            m_Queue.RemoveAll(p => p.Trail == trail);
        }

        // ---------------------------------------------------------------------------------------------------------------- stand / remove

        private void DrainDeletes()
        {
            int take = Math.Min(MaxDeletesPerFrame, m_Deletes.Count);
            for (int i = 0; i < take; i++)
            {
                Entity e = m_Deletes[i];
                if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e))
                    EntityManager.AddComponent<Deleted>(e);
                StandingCount = Math.Max(0, StandingCount - 1);
                m_BurstDeleted++;
            }
            m_Deletes.RemoveRange(0, take);
        }

        private void DrainCreates()
        {
            if (m_Queue.Count == 0 && !JunctionBusy)
                return;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;   // no terrain yet: the next frame
            int take = Math.Min(MaxCreatesPerFrame, m_Queue.Count);
            DrainJunctionsAfter(take, ref heights);
            for (int i = 0; i < take; i++)
            {
                Pending p = m_Queue[i];
                if (!m_Standing.TryGetValue(p.Trail, out Standing st))
                    continue;
                if (!Stand(p.Spot, ref heights, out Entity sign, out float3 at))
                {
                    m_BurstSkipped++;
                    continue;
                }
                st.Signs.Add(sign);
                st.At.Add(at);
                StandingCount++;
                m_BurstCreated++;
            }
            m_Queue.RemoveRange(0, take);
        }

        /// <summary>The frame's budget left after the T7 signs goes to the gantries and boards (T324).</summary>
        private void DrainJunctionsAfter(int t7Take, ref TerrainHeightData heights)
        {
            if (JunctionBusy && MaxCreatesPerFrame - t7Take > 0)
                DrainJunctions(ref heights, MaxCreatesPerFrame - t7Take);
        }

        /// <summary>One never-saved sign (the file header's archetype changes). False when its prefab is not loaded.</summary>
        private bool Stand(SignSpot spot, ref TerrainHeightData heights, out Entity sign, out float3 at)
        {
            sign = Entity.Null;
            at = default;
            string name = TrailSignRules.PrefabOf(spot.Kind, spot.Style, out int variation, out int variations);
            if (name == null || !m_PrefabByName.TryGetValue(name, out PrefabInfo info))
                return false;
            at = new float3(spot.Pos.x, TerrainUtils.SampleHeight(ref heights, new float3(spot.Pos.x, 0f, spot.Pos.y)), spot.Pos.y);
            var transform = new Transform(at, quaternion.RotateY(spot.Yaw));
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(info.Archetype, one);
                sign = one[0];
            }
            EntityManager.RemoveComponent<Static>(sign);
            EntityManager.AddComponent<Stopped>(sign);
            EntityManager.AddComponent<InterpolatedTransform>(sign);
            EntityManager.AddComponent<LivePath>(sign);
            EntityManager.SetComponentData(sign, new PrefabRef(info.Prefab));
            EntityManager.SetComponentData(sign, transform);
            EntityManager.SetComponentData(sign, new InterpolatedTransform(transform));
            if (EntityManager.HasComponent<PseudoRandomSeed>(sign))
                EntityManager.SetComponentData(sign, new PseudoRandomSeed(SeedOf(spot, variation, variations)));
            return true;
        }

        /// <summary>The spot's seed: stable for the spot; for a colored prefab the first seed whose color pick is the wanted row.</summary>
        private static ushort SeedOf(SignSpot spot, int variation, int variations)
        {
            uint h = math.hash(new int3((int)math.round(spot.Pos.x * 10f), (int)math.round(spot.Pos.y * 10f), (int)spot.Kind));
            ushort seed = (ushort)math.max(1u, h & 0xFFFFu);
            if (variation < 0 || variations <= 1)
                return seed;
            for (int k = 0; k < SeedTries; k++)
            {
                ushort s = (ushort)math.max(1u, (h + (uint)k * 40503u) & 0xFFFFu);
                if (SkiCarrierRules.GearColorIndex(s, variations) == variation)
                    return s;
            }
            return seed;
        }

        // ---------------------------------------------------------------------------------------------------------------- terrain

        /// <summary>Signs off the terrain by more than HeightDriftM (a terrain edit under them): their trails stand again at the next check.</summary>
        private void CheckHeights()
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;
            int junctions = CheckJunctionHeights(ref heights), moved = 0;
            foreach (Standing st in m_Standing.Values)
            {
                for (int i = 0; i < st.At.Count; i++)
                {
                    float3 at = st.At[i];
                    if (math.abs(TerrainUtils.SampleHeight(ref heights, at) - at.y) > HeightDriftM)
                    {
                        st.Key = 0;   // re-stood by the next re-plan
                        moved++;
                        break;
                    }
                }
            }
            if (moved == 0 && junctions == 0)
                return;
            m_InputHash = 0;
            Mod.Log.Info($"TrailSigns [terrain]: {moved} trail(s) with a sign off the ground, {junctions} gantr(ies) or board(s) off the ground, " +
                         "standing them again");
        }

        private void EndBurst()
        {
            m_BurstOn = false;
            double toMs = 1000.0 / Stopwatch.Frequency;
            Mod.Log.Info($"TrailSigns [cost]: {m_BurstCreated} stood, {m_BurstDeleted} removed, {m_BurstSkipped} skipped (prefab not loaded) over " +
                         $"{m_BurstFrames} frame(s): {m_BurstTicks * toMs:F2} ms total, {m_BurstMaxTicks * toMs:F2} ms in the worst frame; " +
                         $"{StandingCount} standing ({GantryCount} gantr(ies), {BoardCount} board(s))");
            m_BurstCreated = m_BurstDeleted = m_BurstSkipped = m_BurstFrames = 0;
            m_BurstTicks = m_BurstMaxTicks = 0;
        }
    }
}
