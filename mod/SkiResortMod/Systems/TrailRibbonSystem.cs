// The trail ribbon (1.1, PLAN-1.1 T3; the look ships with the 1-D model, never the model alone, Q5): one runtime mesh per trail with its
// snow, corduroy and ice, drawn by a GameObject + MeshRenderer (conforming-run-mesh.md option (a), the T1 S3 path). Nothing here is an
// entity, so nothing can reach a save; a load rebuilds every ribbon.
//   * Layout and textures: TrailRibbonRules (pure, tests/TrailBatch TB-R*). The terrain under the plan: a Burst job (RibbonHeightJob)
//     samples TerrainHeightData (height and normal per vertex) as a registered CPU height reader (TerrainSystem.AddCPUHeightReader), the
//     injection's contract; it completes in the same update.
//   * Surfaces: three shared opaque materials (groomed corduroy, packed, icy), HDRP/Lit through Shader.Find with the material library's
//     "Default" template as the fallback; base color + normal map on UV0 only (the T1 detail map on UV1 never rendered: a stripped
//     _DETAIL_MAP variant is the likely cause, so the corduroy is the base map itself). The chosen shader and keywords are logged once.
//   * Rebuilds: a trail whose shape (TrailSystem.Version), look (TrailSnowSystem.LookVersion: depth steps, ice, bare, grooming) or keep-clear
//     points changed is queued; at most one ribbon is built per frame and a trail at most every MinRebuildS seconds. Every TerrainRecheckS the
//     whole set is queued again (a terraform brush moves heights).
//   * Keep-clear: lift stations (LiftStations: StationClearM) and the trail's own props (SkiRunPropMember: guns, masts, PropClearM), so no
//     ribbon buries a pedestal or shows a bright sliver at a station.
//   * Options "Trail snow ribbons" (ShowTrailRibbons) hides them all.
// Game mode only, PreCulling (the frame's camera is set, nothing simulates; paused included). A one-shot "!!!" disables it until the next load.

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem : GameSystemBase
    {
        private const string Tag = "TrailRibbon";
        private const float MinRebuildS = 2f;
        private const float TerrainRecheckS = 60f;
        private const float StationClearM = 14f;   // a lift station's footprint radius in plan (UNVERIFIED per lift type; the critic shots check it)
        private const float PropClearM = 1.5f;     // a gun or mast base
        private const int TextureSize = 256;

        [BurstCompile]
        private struct RibbonHeightJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> Xz;
            [ReadOnly] public NativeArray<float> Lift;
            [WriteOnly] public NativeArray<float3> Pos;
            [WriteOnly] public NativeArray<float3> Normal;

            public void Execute(int i)
            {
                float2 q = Xz[i];
                float h = TerrainUtils.SampleHeight(ref Height, new float3(q.x, 0f, q.y), out float3 n);
                float3 up = math.lengthsq(n) > 1e-6f ? math.normalize(n) : new float3(0f, 1f, 0f);
                Pos[i] = new float3(q.x, h, q.y) + up * Lift[i];
                Normal[i] = up;
            }
        }

        private sealed class Ribbon
        {
            public GameObject Go;
            public Mesh Mesh;
            public int ShapeKey, LookKey, KeepKey;
            public float BuiltAt = -1e9f;
            public int Triangles;
        }

        private TrailSystem m_Trails;
        private TrailSnowSystem m_Snow;
        private SkiRunPropSystem m_Placer;
        private TerrainSystem m_Terrain;
        private EntityQuery m_Props;
        private readonly Dictionary<Entity, Ribbon> m_Ribbons = new Dictionary<Entity, Ribbon>();
        private readonly Queue<Entity> m_Queue = new Queue<Entity>();
        private readonly HashSet<Entity> m_Queued = new HashSet<Entity>();
        private readonly List<float2> m_Tops = new List<float2>(), m_Bottoms = new List<float2>();
        private Material[] m_Materials;
        private Texture2D[] m_Textures;
        private bool m_Game, m_Disabled, m_MaterialLogged, m_Visible = true;
        private int m_SeenTrails = -1, m_SeenLook = -1, m_SeenProps = -1;
        private float m_LastTerrainCheck;
        private double m_BuildMsMax;
        private int m_Built;

        /// <summary>Ribbons built since the load and the slowest build (ms), for the dev trigger and the log.</summary>
        internal string Status => $"{m_Ribbons.Count} ribbon(s), {m_Built} build(s), slowest {m_BuildMsMax:F1} ms, queue {m_Queue.Count}, " +
                                  $"visible {m_Visible}";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Snow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_Placer = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Props = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunPropMember>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(TrailRibbonSystem)} created (trail snow ribbons: runtime meshes, never saved)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            ClearAll();
            m_SeenTrails = m_SeenLook = m_SeenProps = -1;
            m_Built = 0;
            m_BuildMsMax = 0.0;
        }

        protected override void OnDestroy()
        {
            ClearAll();
            if (m_Materials != null)
                foreach (Material m in m_Materials)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            if (m_Textures != null)
                foreach (Texture2D t in m_Textures)
                    if (t != null)
                        UnityEngine.Object.Destroy(t);
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                bool show = Mod.Settings == null || Mod.Settings.ShowTrailRibbons;
                if (show != m_Visible)
                {
                    m_Visible = show;
                    foreach (Ribbon r in m_Ribbons.Values)
                        if (r.Go != null)
                            r.Go.SetActive(show);
                }
                if (!m_Visible)
                    return;
                Sync();
                BuildOne();
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                ClearAll();
                Mod.Log.Error($"{Tag} !!! ribbon update failed, ribbons off until the next load: {ex}");
            }
        }

        /// <summary>Queues trails whose shape or look changed, drops ribbons of removed trails, and every TerrainRecheckS queues all.</summary>
        private void Sync()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool terrain = now - m_LastTerrainCheck >= TerrainRecheckS;
            if (m_SeenTrails == m_Trails.Version && m_SeenLook == m_Snow.LookVersion && m_SeenProps == m_Placer.TrailPropsChanged && !terrain)
                return;
            m_SeenTrails = m_Trails.Version;
            m_SeenLook = m_Snow.LookVersion;
            m_SeenProps = m_Placer.TrailPropsChanged;
            if (terrain)
                m_LastTerrainCheck = now;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var live = new HashSet<Entity>();
            foreach (TrailSystem.Entry t in trails)
            {
                if (t.Trail.m_Kind == TrailRules.TrailBowl)
                    continue;   // a bowl drapes its own mask (T4, CoverageRules), never a corridor ribbon
                live.Add(t.Entity);
                m_Ribbons.TryGetValue(t.Entity, out Ribbon r);
                TrailSnowModel m = m_Snow.ModelOf(t.Entity);
                int look = m != null ? TrailSnowRules.LookKey(m) : 0;
                if (r == null || r.ShapeKey != ShapeKey(t) || r.LookKey != look || r.KeepKey != m_Placer.TrailPropStamp(t.Entity) || terrain)
                    Enqueue(t.Entity);
            }
            var gone = new List<Entity>();
            foreach (Entity e in m_Ribbons.Keys)
                if (!live.Contains(e))
                    gone.Add(e);
            foreach (Entity e in gone)
            {
                Destroy(m_Ribbons[e]);
                m_Ribbons.Remove(e);
            }
        }

        private void Enqueue(Entity e)
        {
            if (m_Queued.Add(e))
                m_Queue.Enqueue(e);
        }

        private static int ShapeKey(TrailSystem.Entry t)
        {
            unchecked
            {
                int h = t.Shape.Count;
                for (int i = 0; i < t.Shape.Count; i++)
                    h = h * 31 + t.Shape.Pos[i].GetHashCode() * 7 + t.Shape.Width[i].GetHashCode();
                return h * 31 + t.Trail.m_Kind;
            }
        }

        /// <summary>Builds the first queued ribbon that is due (at most one per frame).</summary>
        private void BuildOne()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            int tries = m_Queue.Count;
            while (tries-- > 0)
            {
                Entity e = m_Queue.Dequeue();
                if (m_Ribbons.TryGetValue(e, out Ribbon r) && now - r.BuiltAt < MinRebuildS)
                {
                    m_Queue.Enqueue(e);   // too soon: back of the queue
                    continue;
                }
                m_Queued.Remove(e);
                if (!m_Trails.IsLiveTrail(e))
                    return;
                Build(e, r);
                return;
            }
        }

        private void Build(Entity e, Ribbon r)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TrailShape shape = m_Trails.ShapeOf(e);
            TrailSnowModel model = m_Snow.ModelOf(e);
            float3[] keep = KeepClear(e, shape);
            RibbonPlan plan = TrailRibbonRules.Lay(shape, at => TrailRibbonRules.SegmentAt(model, at), keep, (uint)e.Index);
            if (plan.Rows < 2)
                return;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            int n = plan.Rows * plan.Cols;
            var xz = new NativeArray<float2>(plan.Xz, Allocator.TempJob);
            var lift = new NativeArray<float>(plan.Lift, Allocator.TempJob);
            var pos = new NativeArray<float3>(n, Allocator.TempJob);
            var nrm = new NativeArray<float3>(n, Allocator.TempJob);
            try
            {
                JobHandle h = new RibbonHeightJob { Height = hd, Xz = xz, Lift = lift, Pos = pos, Normal = nrm }.Schedule(n, 256);
                m_Terrain.AddCPUHeightReader(h);
                h.Complete();
                if (r == null)
                {
                    r = new Ribbon();
                    m_Ribbons[e] = r;
                }
                if (r.Mesh == null)
                    r.Mesh = new Mesh { name = "SkiTrailRibbon " + TrailSystem.Id(e) };
                // the winding that faces up: rows run forward along the spine, columns from the left wall to the right one
                float2 fwd = plan.Xz[plan.Cols] - plan.Xz[0], right = plan.Xz[plan.Cols - 1] - plan.Xz[0];
                int[][] tris = TrailRibbonRules.Triangles(plan, !TrailRibbonRules.UpWinding(fwd, right));
                var verts = new Vector3[n];
                var normals = new Vector3[n];
                var uv = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    verts[i] = pos[i];
                    normals[i] = nrm[i];
                    uv[i] = plan.Uv[i];
                }
                Mesh mesh = r.Mesh;
                mesh.Clear();
                mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = verts;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.subMeshCount = TrailRibbonRules.Surfaces;
                int triCount = 0;
                for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                {
                    mesh.SetTriangles(tris[s], s, false);
                    triCount += tris[s].Length / 3;
                }
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                EnsureMaterials();
                if (r.Go == null)
                {
                    r.Go = new GameObject("SkiTrailRibbon " + TrailSystem.Id(e));
                    UnityEngine.Object.DontDestroyOnLoad(r.Go);
                    r.Go.AddComponent<MeshFilter>();
                    MeshRenderer mr = r.Go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = true;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
                r.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
                r.Go.GetComponent<MeshRenderer>().sharedMaterials = m_Materials;
                r.Go.SetActive(m_Visible);
                r.ShapeKey = ShapeKey(new TrailSystem.Entry { Entity = e, Shape = shape, Trail = EntityManager.GetComponentData<SkiTrail>(e) });
                r.LookKey = model != null ? TrailSnowRules.LookKey(model) : 0;
                r.KeepKey = m_Placer.TrailPropStamp(e);
                r.BuiltAt = UnityEngine.Time.realtimeSinceStartup;
                r.Triangles = triCount;
            }
            finally
            {
                xz.Dispose();
                lift.Dispose();
                pos.Dispose();
                nrm.Dispose();
            }
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            m_Built++;
            if (ms > m_BuildMsMax)
            {
                m_BuildMsMax = ms;
                Mod.Log.Info($"{Tag} [build] {TrailSystem.Id(e)}: {plan.LengthM:F0} m, {plan.Rows} x {plan.Cols} vertices, {r.Triangles} triangles, " +
                             $"{plan.Holes} hole cell(s), {keep.Length} keep-clear point(s), {ms:F1} ms (slowest so far)");
            }
        }

        /// <summary>The points the ribbon stays off near this trail: lift stations within the trail's reach and its own props.</summary>
        private float3[] KeepClear(Entity trail, TrailShape shape)
        {
            var keep = new List<float3>();
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            foreach (List<float2> list in new[] { m_Tops, m_Bottoms })
                foreach (float2 p in list)
                    if (TrailRules.Hits(shape, p, StationClearM, out _))
                        keep.Add(new float3(p, StationClearM));
            using (NativeArray<Entity> props = m_Props.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < props.Length; i++)
                {
                    SkiRunPropMember m = EntityManager.GetComponentData<SkiRunPropMember>(props[i]);
                    if (m.m_Run != trail)
                        continue;
                    float3 p = EntityManager.GetComponentData<Game.Objects.Transform>(props[i]).m_Position;
                    keep.Add(new float3(p.x, p.z, PropClearM));
                }
            }
            return keep.ToArray();
        }

        private void EnsureMaterials()
        {
            if (m_Materials != null)
                return;
            m_Textures = new[]
            {
                Tex("corduroy albedo", TrailRibbonRules.CorduroyAlbedo(TextureSize), false),
                Tex("corduroy normal", TrailRibbonRules.CorduroyNormal(TextureSize), true),
                Tex("packed albedo", TrailRibbonRules.PackedAlbedo(TextureSize), false),
                Tex("packed normal", TrailRibbonRules.PackedNormal(TextureSize), true),
                Tex("icy albedo", TrailRibbonRules.IcyAlbedo(TextureSize), false),
                Tex("flat normal", TrailRibbonRules.FlatNormal(TextureSize), true),
            };
            m_Materials = new Material[TrailRibbonRules.Surfaces];
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                m_Materials[s] = MaterialFor((byte)s, m_Textures[2 * s], m_Textures[2 * s + 1]);
        }

        private static Texture2D Tex(string name, byte[] px, bool linear)
        {
            var t = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true, linear)
            {
                name = "SkiTrailRibbon " + name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            t.SetPixelData(px, 0);
            t.Apply(true, true);
            return t;
        }

        private Material MaterialFor(byte surface, Texture2D albedo, Texture2D normal)
        {
            Shader sh = Shader.Find("HDRP/Lit");
            Material m;
            string source;
            if (sh != null)
            {
                m = new Material(sh);
                source = "Shader.Find(\"HDRP/Lit\")";
            }
            else
            {
                Material tpl = Colossal.IO.AssetDatabase.AssetDatabase.global.resources.materialLibrary.GetMaterial("Default");
                if (tpl == null)
                    throw new InvalidOperationException("no ribbon material: HDRP/Lit not found and the library has no \"Default\"");
                m = new Material(tpl);
                source = "library \"Default\" template";
            }
            m.name = "SkiTrailRibbon " + surface;
            m.SetTexture("_BaseColorMap", albedo);
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_NormalMap", normal);
            m.SetFloat("_NormalScale", 1f);
            m.SetFloat("_Smoothness", TrailRibbonRules.Smoothness(surface));
            m.SetFloat("_Metallic", 0f);
            try
            {
                HDMaterial.SetSurfaceType(m, false);
                HDMaterial.SetAlphaClipping(m, false);
                HDMaterial.ValidateMaterial(m);
            }
            catch (Exception ex)
            {
                Mod.Log.Warn($"{Tag} HDMaterial setup threw {ex.GetType().Name}: {ex.Message} (the material stays as created)");
            }
            if (!m_MaterialLogged && surface == TrailRibbonRules.Surfaces - 1)
            {
                m_MaterialLogged = true;
                Mod.Log.Info($"{Tag} [material] {source}, shader {m.shader.name}, opaque, queue {m.renderQueue}, keywords [" +
                             string.Join(" ", m.shaderKeywords) + "]");
            }
            return m;
        }

        private void Destroy(Ribbon r)
        {
            if (r.Go != null)
                UnityEngine.Object.Destroy(r.Go);
            if (r.Mesh != null)
                UnityEngine.Object.Destroy(r.Mesh);
            r.Go = null;
            r.Mesh = null;
        }

        private void ClearAll()
        {
            foreach (Ribbon r in m_Ribbons.Values)
                Destroy(r);
            m_Ribbons.Clear();
            m_Queue.Clear();
            m_Queued.Clear();
        }

        /// <summary>The dev trigger: rebuild every ribbon now (after a tuning change).</summary>
        internal void RebuildAll()
        {
            foreach (Entity e in m_Ribbons.Keys)
                Enqueue(e);
            foreach (Ribbon r in m_Ribbons.Values)
                r.BuiltAt = -1e9f;
        }
    }
}
