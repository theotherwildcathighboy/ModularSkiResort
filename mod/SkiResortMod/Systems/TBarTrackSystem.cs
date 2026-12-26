// The white track of every T-bar line: one runtime mesh per line (GameObject and MeshRenderer, never an entity, never saved) on the up
// lane, with the trail ribbons' materials and renderer settings. The layout is TBarTrackRules.cs.
// - The snow is that of the trails the lift serves: the track shows the highest share of them (TrailRibbonSystem.ShowOf). The option "Snow
//   on trails" hides it too. No cell where a trail draws its own snow. LiftsOf gives the riders the snow under them, row by row.
// - One line at a time. A line is laid again only when its cells change. The terrain is read again every RecheckFrames by a job.
// Phase PreCulling (paused too), after the ribbons. An exception ends the tracks until the next load, with one log line; the lifts go on.
// Engine notes: EngineNotes/TBarTrackSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TBarTrackSystem : GameSystemBase
    {
        private const int RecheckFrames = 300, PollFrames = 30;

        /// <summary>The terrain height plus the lift, the world normal, and one number that changes when the ground does.</summary>
        [BurstCompile]
        private struct DrapeJob : IJob
        {
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public NativeArray<float2> Xz;
            [ReadOnly] public NativeArray<float> Lift;
            public NativeArray<float3> Pos, Normal;   // may be longer than Xz
            public NativeArray<uint> Stamp;

            public void Execute()
            {
                uint stamp = 17u;
                for (int i = 0; i < Xz.Length; i++)
                {
                    float2 q = Xz[i];
                    float h = TerrainUtils.SampleHeight(ref Heights, new float3(q.x, 0f, q.y), out float3 n);
                    Pos[i] = new float3(q.x, h + Lift[i], q.y);
                    Normal[i] = TrailRibbonRules.WorldNormal(n, Heights.scale);
                    stamp = stamp * 31u + (uint)(int)math.round(h * 100f);
                }
                Stamp[0] = stamp;
            }
        }

        /// <summary>A row of the track that lies on or beside a trail, in the trail's own terms.</summary>
        private struct RowOn
        {
            public Entity Trail;
            public int Row;
            public float AtM, OffM, HalfM;
            public float2 Along, Right;
        }

        private sealed class Track
        {
            public GameObject Go;
            public Mesh Mesh;
            public float Share;
            public bool Dirty = true, Laid;
            public int SeenLines = -1, SeenTrails = -1;
            public uint PathStamp, FaceStamp, GroundStamp;
            public readonly List<float2> At = new List<float2>(), Dir = new List<float2>();
            public readonly List<RowOn> On = new List<RowOn>();
            public NativeArray<float2> Xz;   // the vertices of the path, for the drape job
            public NativeArray<float> Lift;
            public readonly List<float> Lifts = new List<float>(), NextLifts = new List<float>();   // under the riders, per row: drawn now, and with this build
            public uint LiftStamp;
        }

        private ChairPinSystem m_Chairs;
        private SkiCarrierSystem m_Skiers;
        private TrailSystem m_Trails;
        private TrailSnowSystem m_Snow;
        private TrailRibbonSystem m_Ribbons;
        private TerrainSystem m_Terrain;
        private readonly Dictionary<Entity, Track> m_Tracks = new Dictionary<Entity, Track>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<StationGround> m_Grounds = new List<StationGround>();
        // one build at a time, so its lists and arrays are shared
        private readonly TBarTrackPlan m_Plan = new TBarTrackPlan();
        private readonly List<bool> m_Drawn = new List<bool>();
        private readonly List<float> m_Sheet = new List<float>();
        private readonly List<Vector2> m_Uv = new List<Vector2>();
        private readonly List<Vector4> m_Tangent = new List<Vector4>();
        private NativeArray<float3> m_Pos, m_Normal;
        private NativeArray<uint> m_Stamp;
        private JobHandle m_Job;
        private Entity m_Building;   // the line in the job, Null = none
        private bool m_Relaid;       // its triangles are new
        private bool m_Game, m_Visible = true;
        private (int Lines, int Trails, int Look, int Shares) m_Seen = (-1, -1, -1, -1);
        private int m_Frame, m_Next;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Chairs = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Skiers = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Snow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_Ribbons = World.GetOrCreateSystemManaged<TrailRibbonSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Stamp = new NativeArray<uint>(1, Allocator.Persistent);
            Mod.Log.Info($"{nameof(TBarTrackSystem)} created (T-bar tracks: runtime meshes, never saved)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Clear();
            m_Game = mode.IsGame();
        }

        protected override void OnDestroy()
        {
            Clear();
            if (m_Pos.IsCreated)
                m_Pos.Dispose();
            if (m_Normal.IsCreated)
                m_Normal.Dispose();
            m_Stamp.Dispose();
            if (m_Tinted != null)
                foreach (Material m in m_Tinted)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TBarTrackSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game)
                return;
            try
            {
                FinishBuild();
                int lines = m_Chairs.TBarLines;
                if (lines < 0 || (lines == 0 && m_Tracks.Count == 0))
                    return;   // no T-bar, or the loops change this frame
                ShowAll(Mod.Settings == null || Mod.Settings.ShowTrailRibbons);
                Poll(lines);
                if (m_Visible && lines > 0)
                    StartBuild(lines);
            }
            catch (Exception e)
            {
                m_Game = false;
                Clear();
                m_Error.Fail(nameof(TBarTrackSystem), ": no T-bar tracks until the next load, the lifts run", e);
            }
        }

        /// <summary>Moves when LiftsOf does. 0 = the riders of this line stand on the bare terrain.</summary>
        internal uint LiftStampOf(Entity baseStation) => m_Visible && m_Tracks.TryGetValue(baseStation, out Track t) ? t.LiftStamp : 0u;

        /// <summary>The drawn snow under the riders of this line, m over the terrain, per row of the track. Null = none.</summary>
        internal List<float> LiftsOf(Entity baseStation) => LiftStampOf(baseStation) != 0u ? m_Tracks[baseStation].Lifts : null;

        private void ShowAll(bool visible)
        {
            if (visible == m_Visible)
                return;
            m_Visible = visible;
            foreach (Track t in m_Tracks.Values)
            {
                t.Dirty = true;
                if (t.Go != null)
                    t.Go.SetActive(visible);
            }
        }

        /// <summary>The lines there are, and the ones whose rope, trails or snow may have changed.</summary>
        private void Poll(int lines)
        {
            var now = (m_Chairs.TBarVersion, m_Trails.Version, m_Snow.LookVersion, TrailRibbonSystem.SkierVersion);
            bool changed = !now.Equals(m_Seen);
            m_Frame++;
            if (!changed && m_Frame % PollFrames != 0)
                return;
            m_Seen = now;
            m_Gone.Clear();
            m_Gone.AddRange(m_Tracks.Keys);
            for (int l = 0; l < lines; l++)
            {
                m_Chairs.TBarStations(l, out Entity bottom, out Entity top);
                m_Gone.Remove(bottom);
                if (!m_Tracks.TryGetValue(bottom, out Track t))
                    m_Tracks[bottom] = t = new Track();
                float share = ShareOf(top);
                t.Dirty |= changed || share != t.Share;
                t.Share = share;
            }
            foreach (Entity e in m_Gone)
            {
                Destroy(m_Tracks[e]);
                m_Tracks.Remove(e);
            }
        }

        /// <summary>The highest shown share of the trails in reach of this top station. 0 without one.</summary>
        private float ShareOf(Entity top)
        {
            float share = 0f;
            foreach ((Entity trail, bool painted, bool open) in m_Skiers.TrailsAtTop(top))
                share = math.max(share, painted ? (open ? 1f : 0f) : m_Ribbons.ShowOf(trail));   // a painted run of an older city has no ribbon
            return share;
        }

        private void StartBuild(int lines)
        {
            Entity line = Entity.Null;
            Track t = null;
            int pick = 0;
            for (; pick < lines; pick++)
            {
                m_Chairs.TBarStations(pick, out line, out _);
                if (m_Tracks.TryGetValue(line, out t) && t.Dirty)
                    break;
            }
            bool dirty = pick < lines;
            if (!dirty)
            {
                if (m_Frame % math.max(1, RecheckFrames / lines) != 0)
                    return;
                m_Next = (m_Next + 1) % lines;
                m_Chairs.TBarStations(m_Next, out line, out _);
                if (!m_Tracks.TryGetValue(line, out t) || !t.Laid)
                    return;
            }
            if (!m_Ribbons.TrackSnowMaterials(out _, out _))
                return;   // the materials are made in steps, one per frame
            TerrainHeightData heights = m_Terrain.GetHeightData();   // never waits for a pending readback
            if (!heights.isCreated)
                return;
            m_Relaid = false;
            if (dirty)
            {
                t.Dirty = false;
                Lay(t, pick, line);
                if (!t.Laid)
                {
                    DestroySheet(t);
                    Publish(t);
                    return;
                }
            }
            int n = t.Xz.Length;
            if (!m_Pos.IsCreated || m_Pos.Length < n)
            {
                if (m_Pos.IsCreated)
                    m_Pos.Dispose();
                if (m_Normal.IsCreated)
                    m_Normal.Dispose();
                m_Pos = new NativeArray<float3>(math.max(n, 4096), Allocator.Persistent);
                m_Normal = new NativeArray<float3>(math.max(n, 4096), Allocator.Persistent);
            }
            m_Job = new DrapeJob { Heights = heights, Xz = t.Xz, Lift = t.Lift, Pos = m_Pos, Normal = m_Normal, Stamp = m_Stamp }.Schedule();
            m_Terrain.AddCPUHeightReader(m_Job);
            m_Building = line;
        }

        // ================================================================ the layout

        /// <summary>What the track shows now. Sets m_Relaid and fills m_Plan only when that changed.</summary>
        private void Lay(Track t, int line, Entity station)
        {
            bool path = false;
            if (t.SeenLines != m_Chairs.TBarVersion)
            {
                t.SeenLines = m_Chairs.TBarVersion;
                m_Chairs.TBarPath(line, t.At, t.Dir);
                uint stamp = 17u;
                for (int r = 0; r < t.At.Count; r++)
                    stamp = stamp * 31u + math.hash(new float4(t.At[r], t.Dir[r]));
                path = stamp != t.PathStamp;
                t.PathStamp = stamp;
            }
            if (path || t.SeenTrails != m_Trails.Version)
            {
                t.SeenTrails = m_Trails.Version;
                FindTrails(t);
            }
            Mask(t, (uint)station.Index);
            uint faces = t.PathStamp;
            foreach (bool on in m_Drawn)
                faces = faces * 31u + (on ? 7u : 3u);
            if (faces == t.FaceStamp)
                return;
            t.FaceStamp = faces;
            TBarTrackRules.Grid(m_Plan, t.At, t.Dir, TrailRibbonRules.TileM);
            t.Laid = TBarTrackRules.Faces(m_Plan, t.At.Count, m_Drawn) > 0;
            m_Relaid = t.Laid;
            if (!path && t.Xz.IsCreated && t.Xz.Length == m_Plan.Xz.Count)
                return;
            FreeVertices(t);
            t.Xz = new NativeArray<float2>(m_Plan.Xz.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            t.Lift = new NativeArray<float>(m_Plan.Lift.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < t.Xz.Length; i++)
            {
                t.Xz[i] = m_Plan.Xz[i];
                t.Lift[i] = m_Plan.Lift[i];
            }
        }

        /// <summary>The rows on or beside a trail. Rows are 1 m apart, so a row far from a trail lets as many rows pass.</summary>
        private void FindTrails(Track t)
        {
            t.On.Clear();
            if (t.At.Count < 2)
                return;
            float reach = TBarRules.TrackOuterM + TBarTrackRules.FlareWidthM;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailShape s = trails[i].Shape;
                if (s.Count < 2 || TrailRibbonRules.NoRibbon(trails[i].Trail.m_Kind))
                    continue;
                float widest = 0f;
                for (int p = 0; p < s.Count; p++)
                    widest = math.max(widest, 0.5f * s.Width[p]);
                for (int r = 0; r < t.At.Count; r++)
                {
                    float d = TrailRules.DistanceToSpine(s, t.At[r], out float at, out float width, out float2 point);
                    if (d > widest + reach)
                    {
                        r += (int)((d - widest - reach) / TBarTrackRules.RowStepM);
                        continue;
                    }
                    if (d > 0.5f * width + reach)
                        continue;
                    float2 along = DirectionAt(s, at), right = new float2(along.y, -along.x), off = t.At[r] - point;
                    t.On.Add(new RowOn { Trail = trails[i].Entity, Row = r, AtM = at + math.dot(off, along), OffM = math.dot(off, right), HalfM = 0.5f * width, Along = along, Right = right });
                }
            }
        }

        private static float2 DirectionAt(TrailShape s, float atM)
        {
            float run = 0f;
            float2 dir = new float2(0f, 1f);
            for (int i = 1; i < s.Count; i++)
            {
                float2 d = s.Pos[i] - s.Pos[i - 1];
                float len = math.length(d);
                if (len < 1e-4f)
                    continue;
                dir = d / len;
                run += len;
                if (run >= atM)
                    break;
            }
            return dir;
        }

        /// <summary>The cells that show (m_Drawn) and the snow under the riders per row (NextLifts): the track's, a trail's own, or none.</summary>
        private void Mask(Track t, uint seed)
        {
            int rows = t.At.Count;
            m_Drawn.Clear();
            m_Sheet.Clear();
            for (int r = 0; r < rows; r++)
            {
                m_Sheet.Add(-1f);
                bool on = TBarTrackRules.Shows(r, seed, t.Share);
                for (int c = 0; c < TBarTrackRules.Cells && r + 1 < rows; c++)
                    m_Drawn.Add(on);
            }
            m_Trails.LiftStationGrounds(m_Grounds);
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            Entity seen = Entity.Null;
            bool draws = false;
            TrailRibbonSystem.SheetView sheet = default;
            foreach (RowOn on in t.On)
            {
                if (on.Trail != seen)
                {
                    seen = on.Trail;
                    draws = false;
                    for (int i = 0; i < trails.Count; i++)
                        if (trails[i].Entity == seen)
                            draws = m_Ribbons.TrySheet(trails[i], out sheet);
                }
                if (!draws || OnStation(t.At[on.Row]))
                    continue;   // a ribbon has a hole around a station
                if (sheet.Drawn(on.AtM, on.OffM, on.HalfM))
                    m_Sheet[on.Row] = math.max(m_Sheet[on.Row], sheet.Lift(on.AtM, on.OffM, on.HalfM));
                if (on.Row + 1 >= rows)
                    continue;
                float2 dir = t.Dir[on.Row], right = new float2(dir.y, -dir.x);
                for (int c = 0; c < TBarTrackRules.Cells; c++)
                {
                    int cell = on.Row * TBarTrackRules.Cells + c;
                    float2 off = right * TBarTrackRules.CellRightM(c) + dir * (0.5f * TBarTrackRules.RowStepM);
                    if (m_Drawn[cell] && sheet.Drawn(on.AtM + math.dot(off, on.Along), on.OffM + math.dot(off, on.Right), on.HalfM))
                        m_Drawn[cell] = false;
                }
            }
            t.NextLifts.Clear();
            for (int r = 0; r < rows; r++)
                t.NextLifts.Add(m_Sheet[r] >= 0f ? m_Sheet[r] : TBarTrackRules.Shows(r, seed, t.Share) ? TBarRules.TrackLift(TBarRules.HalfGaugeM) : 0f);
        }

        private bool OnStation(float2 at)
        {
            foreach (StationGround g in m_Grounds)
                if (g.Distance(at) < 0f)
                    return true;
            return false;
        }

        // ================================================================ the mesh

        private void FinishBuild()
        {
            if (m_Building == Entity.Null)
                return;
            Entity line = m_Building;
            m_Building = Entity.Null;
            m_Job.Complete();
            if (!m_Tracks.TryGetValue(line, out Track t) || !t.Laid)
                return;
            if (!m_Ribbons.TrackSnowMaterials(out Material snow, out Material packed))
            {
                t.FaceStamp = 0u;   // lay it again
                t.Dirty = true;
                return;
            }
            int n = t.Xz.Length;
            bool first = t.Mesh == null;
            if (first)
            {
                t.Mesh = new Mesh { name = "SkiTBarTrack " + SkiLog.Ent(line) };
                t.Go = new GameObject(t.Mesh.name);
                UnityEngine.Object.DontDestroyOnLoad(t.Go);
                t.Go.AddComponent<MeshFilter>().sharedMesh = t.Mesh;
                MeshRenderer mr = t.Go.AddComponent<MeshRenderer>();
                TrailRibbonSystem.SetupSnowRenderer(mr, ShadowCastingMode.Off);
                mr.sharedMaterials = Tinted(snow, packed);
                t.Go.SetActive(m_Visible);
            }
            if (m_Relaid)
            {
                m_Uv.Clear();
                m_Tangent.Clear();
                for (int i = 0; i < n; i++)
                {
                    m_Uv.Add(m_Plan.Uv[i]);
                    m_Tangent.Add(m_Plan.Tangent[i]);
                }
                t.Mesh.Clear();
                t.Mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            }
            if (m_Relaid || t.GroundStamp != m_Stamp[0])
            {
                t.GroundStamp = m_Stamp[0];
                t.Mesh.SetVertices(m_Pos, 0, n);
                t.Mesh.SetNormals(m_Normal, 0, n);
                if (m_Relaid)
                {
                    t.Mesh.SetTangents(m_Tangent);
                    t.Mesh.SetUVs(0, m_Uv);
                    t.Mesh.subMeshCount = 2;
                    t.Mesh.SetTriangles(m_Plan.Snow, 0, false);
                    t.Mesh.SetTriangles(m_Plan.Grooves, 1, false);
                }
                t.Mesh.RecalculateBounds();
            }
            Publish(t);
            if (first)
                Mod.Log.Info($"TBarTrack: line at station {SkiLog.Ent(line)}: {t.At.Count} rows, {n} vertices, {(m_Plan.Snow.Count + m_Plan.Grooves.Count) / 3} " +
                             $"triangles, {t.On.Count} row(s) on or beside a trail, snow share {t.Share:F2}");
        }

        /// <summary>The trail's two snow materials in the track's own color (TBarTrackRules.Tint). One pair for all lines, so a frame costs no more
        /// than with the trail's.</summary>
        private Material[] Tinted(Material snow, Material packed)
        {
            if (m_Tinted != null && m_Tinted[0] != null && m_Tinted[1] != null)
                return m_Tinted;
            float3 t = TBarTrackRules.Tint;
            Color tint = new Color(t.x, t.y, t.z, 1f).gamma;   // the materials' base color is white: tint in linear, hand back sRGB
            m_Tinted = new[] { new Material(snow) { name = "SkiTBarTrack snow" }, new Material(packed) { name = "SkiTBarTrack packed" } };
            foreach (Material m in m_Tinted)
                m.SetColor("_BaseColor", tint);
            return m_Tinted;
        }

        private Material[] m_Tinted;

        /// <summary>The riders stand on what is drawn now (ChairPinSystem bakes the reach again when the stamp moves).</summary>
        private static void Publish(Track t)
        {
            uint stamp = 17u;
            t.Lifts.Clear();
            foreach (float lift in t.NextLifts)
            {
                t.Lifts.Add(lift);
                stamp = stamp * 31u + (uint)(int)math.round(lift * 1000f);
            }
            t.LiftStamp = math.max(1u, stamp);
        }

        private static void DestroySheet(Track t)
        {
            if (t.Go != null)
                UnityEngine.Object.Destroy(t.Go);
            if (t.Mesh != null)
                UnityEngine.Object.Destroy(t.Mesh);
            t.Go = null;
            t.Mesh = null;
        }

        private static void FreeVertices(Track t)
        {
            if (t.Xz.IsCreated)
                t.Xz.Dispose();
            if (t.Lift.IsCreated)
                t.Lift.Dispose();
        }

        private static void Destroy(Track t)
        {
            DestroySheet(t);
            FreeVertices(t);
        }

        private void Clear()
        {
            m_Job.Complete();
            m_Building = Entity.Null;
            foreach (Track t in m_Tracks.Values)
                Destroy(t);
            m_Tracks.Clear();
            m_Seen = (-1, -1, -1, -1);
        }
    }
}
