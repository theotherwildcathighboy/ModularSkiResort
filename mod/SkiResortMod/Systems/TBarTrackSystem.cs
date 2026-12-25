// The white track of every T-bar line: one runtime mesh per line (GameObject and MeshRenderer, never an entity, never saved) on the up
// lane, with the trail ribbons' materials and renderer settings. The layout is TBarTrackRules.cs.
// - The snow is that of the trails the lift serves: the track shows the highest share of them (TrailRibbonSystem.ShowOf), so it is never
//   whiter than its trails and is gone in summer. The option "Snow on trails" hides it too. No row where a trail draws its own snow.
// - One line per build, one build at a time: the layout, a height job, and the upload one frame later. Each line is checked again every
//   RecheckFrames. Without a change nothing is uploaded, so changed ground shows within seconds.
// Phase PreCulling (paused too), as the ribbons. An exception ends the tracks until the next load, with one log line; the lifts go on.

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
            public NativeArray<float3> Pos, Normal;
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

        private sealed class Track
        {
            public GameObject Go;
            public Mesh Mesh;
            public uint Stamp;
            public float Share;
            public bool Dirty = true;
        }

        private sealed class Build
        {
            public Entity Line;
            public TBarTrackPlan Plan;
            public uint LayStamp;
            public JobHandle Job;
            public NativeArray<float2> Xz;
            public NativeArray<float> Lift;
            public NativeArray<float3> Pos, Normal;
            public NativeArray<uint> Stamp;

            public void Dispose()
            {
                Job.Complete();
                Xz.Dispose();
                Lift.Dispose();
                Pos.Dispose();
                Normal.Dispose();
                Stamp.Dispose();
            }
        }

        private ChairPinSystem m_Chairs;
        private SkiCarrierSystem m_Skiers;
        private TrailSystem m_Trails;
        private TrailRibbonSystem m_Ribbons;
        private TerrainSystem m_Terrain;
        private readonly Dictionary<Entity, Track> m_Tracks = new Dictionary<Entity, Track>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<float2> m_At = new List<float2>(), m_Dir = new List<float2>();
        private readonly List<bool> m_Drawn = new List<bool>();
        private Build m_Build;
        private bool m_Game, m_Visible = true;
        private int m_SeenLines = -1, m_SeenTrails = -1, m_Frame, m_Next;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Chairs = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Skiers = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ribbons = World.GetOrCreateSystemManaged<TrailRibbonSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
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

        /// <summary>The drawn snow under the riders of this line, m over the terrain (ChairPinSystem's reach bake).</summary>
        internal float LiftOf(Entity baseStation) =>
            m_Visible && m_Tracks.TryGetValue(baseStation, out Track t) && t.Mesh != null ? t.Share * TBarRules.TrackLift(TBarRules.HalfGaugeM) : 0f;

        private void ShowAll(bool visible)
        {
            if (visible == m_Visible)
                return;
            m_Visible = visible;
            foreach (Track t in m_Tracks.Values)
                if (t.Go != null)
                    t.Go.SetActive(visible);
        }

        /// <summary>The lines there are, and the ones whose geometry, trails or snow changed.</summary>
        private void Poll(int lines)
        {
            bool moved = m_SeenLines != m_Chairs.TBarVersion, trails = m_SeenTrails != m_Trails.Version;
            m_Frame++;
            if (!moved && !trails && m_Frame % PollFrames != 0)
                return;
            m_SeenLines = m_Chairs.TBarVersion;
            m_SeenTrails = m_Trails.Version;
            m_Gone.Clear();
            m_Gone.AddRange(m_Tracks.Keys);
            for (int l = 0; l < lines; l++)
            {
                m_Chairs.TBarStations(l, out Entity bottom, out Entity top);
                m_Gone.Remove(bottom);
                if (!m_Tracks.TryGetValue(bottom, out Track t))
                    m_Tracks[bottom] = t = new Track();
                float share = ShareOf(top);
                t.Dirty |= moved || trails || share != t.Share;
                t.Share = share;
            }
            foreach (Entity e in m_Gone)
            {
                DestroySheet(m_Tracks[e]);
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
            int pick = -1;
            Entity line = Entity.Null, top;
            for (int l = 0; l < lines && pick < 0; l++)
            {
                m_Chairs.TBarStations(l, out line, out top);
                if (m_Tracks.TryGetValue(line, out Track dirty) && dirty.Dirty)
                    pick = l;
            }
            if (pick < 0)
            {
                if (m_Frame % math.max(1, RecheckFrames / lines) != 0)
                    return;
                pick = m_Next = (m_Next + 1) % lines;
                m_Chairs.TBarStations(pick, out line, out top);
            }
            if (!m_Tracks.TryGetValue(line, out Track t) || !m_Ribbons.TrackSnowMaterials(out Material _, out Material _))
                return;   // the materials are made in steps, one per frame
            TerrainHeightData heights = m_Terrain.GetHeightData();   // never waits for a pending readback
            if (!heights.isCreated)
                return;
            t.Dirty = false;
            TBarTrackPlan plan = t.Share > 0f && m_Chairs.TBarPath(pick, m_At, m_Dir) ? TBarTrackRules.Lay(m_At, m_Dir, DrawnRows(line, t.Share), TrailRibbonRules.TileM) : null;
            if (plan == null)
            {
                DestroySheet(t);
                return;
            }
            uint lay = 17u;
            foreach (float2 q in plan.Xz)
                lay = lay * 31u + math.hash(q);
            int n = plan.Xz.Length;
            m_Build = new Build
            {
                Line = line, Plan = plan, LayStamp = lay,
                Xz = new NativeArray<float2>(plan.Xz, Allocator.Persistent), Lift = new NativeArray<float>(plan.Lift, Allocator.Persistent),
                Pos = new NativeArray<float3>(n, Allocator.Persistent), Normal = new NativeArray<float3>(n, Allocator.Persistent),
                Stamp = new NativeArray<uint>(1, Allocator.Persistent),
            };
            m_Build.Job = new DrapeJob { Heights = heights, Xz = m_Build.Xz, Lift = m_Build.Lift, Pos = m_Build.Pos, Normal = m_Build.Normal, Stamp = m_Build.Stamp }.Schedule();
            m_Terrain.AddCPUHeightReader(m_Build.Job);
        }

        /// <summary>The rows with snow: the patches of a thaw, and none on a trail that draws its own snow.</summary>
        private List<bool> DrawnRows(Entity line, float share)
        {
            m_Drawn.Clear();
            for (int r = 0; r < m_At.Count; r++)
                m_Drawn.Add(TBarTrackRules.Shows(r, (uint)line.Index, share));
            foreach (TrailSystem.Entry e in m_Trails.Trails())
            {
                if (TrailRibbonRules.NoRibbon(e.Trail.m_Kind) || m_Ribbons.BareOf(e.Entity) || m_Ribbons.ShowOf(e.Entity) <= 0f || !Near(e.Shape))
                    continue;
                for (int r = 0; r < m_At.Count; r++)
                    if (m_Drawn[r] && TrailRules.Hits(e.Shape, m_At[r], 0f, out _))
                        m_Drawn[r] = false;
            }
            return m_Drawn;
        }

        /// <summary>The trail's box reaches the track's.</summary>
        private bool Near(TrailShape s)
        {
            if (s.Count == 0)
                return false;
            float2 lo = math.min(m_At[0], m_At[m_At.Count - 1]), hi = math.max(m_At[0], m_At[m_At.Count - 1]), min = float.MaxValue, max = float.MinValue;
            float width = 0f;
            for (int i = 0; i < s.Count; i++)
            {
                min = math.min(min, s.Pos[i]);
                max = math.max(max, s.Pos[i]);
                width = math.max(width, s.Width[i]);
            }
            return math.all(min - width <= hi) && math.all(max + width >= lo);
        }

        private void FinishBuild()
        {
            if (m_Build == null)
                return;
            Build b = m_Build;
            m_Build = null;
            try
            {
                b.Job.Complete();
                uint stamp = b.Stamp[0] ^ b.LayStamp;
                if (!m_Tracks.TryGetValue(b.Line, out Track t) || (t.Mesh != null && t.Stamp == stamp) || !m_Ribbons.TrackSnowMaterials(out Material snow, out Material packed))
                    return;
                bool first = t.Mesh == null;
                int n = b.Plan.Xz.Length;
                var mesh = new Mesh { name = "SkiTBarTrack " + SkiLog.Ent(b.Line), indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(b.Pos);
                mesh.SetNormals(b.Normal);
                mesh.SetTangents(Array.ConvertAll(b.Plan.Tangent, v => (Vector4)v));
                mesh.SetUVs(0, Array.ConvertAll(b.Plan.Uv, v => (Vector2)v));
                mesh.subMeshCount = 2;
                mesh.SetTriangles(b.Plan.Snow, 0, false);
                mesh.SetTriangles(b.Plan.Grooves, 1, false);
                mesh.RecalculateBounds();
                if (t.Go == null)
                {
                    t.Go = new GameObject(mesh.name);
                    UnityEngine.Object.DontDestroyOnLoad(t.Go);
                    t.Go.AddComponent<MeshFilter>();
                    TrailRibbonSystem.SetupSnowRenderer(t.Go.AddComponent<MeshRenderer>(), ShadowCastingMode.Off);
                }
                t.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
                t.Go.GetComponent<MeshRenderer>().sharedMaterials = new[] { snow, packed };
                t.Go.SetActive(m_Visible);
                if (t.Mesh != null)
                    UnityEngine.Object.Destroy(t.Mesh);
                t.Mesh = mesh;
                t.Stamp = stamp;
                if (first)
                    Mod.Log.Info($"TBarTrack: line at station {SkiLog.Ent(b.Line)}: {b.Plan.Rows} m in {b.Plan.Pieces} piece(s), {n} vertices, " +
                                 $"{(b.Plan.Snow.Length + b.Plan.Grooves.Length) / 3} triangles, snow share {t.Share:F2}");
            }
            finally
            {
                b.Dispose();
            }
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

        private void Clear()
        {
            m_Build?.Dispose();
            m_Build = null;
            foreach (Track t in m_Tracks.Values)
                DestroySheet(t);
            m_Tracks.Clear();
            m_SeenLines = m_SeenTrails = -1;
        }
    }
}
