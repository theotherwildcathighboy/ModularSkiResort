// The slide look's objects (rules: AvalancheLookRules.cs; the ribbon itself draws the scoured bed, TrailRibbonSystem.cs).
// Per trail with a slide (SkiHazardSystem.TrySlideLook: natural debris, or the patrol's controlled release):
//   * the curb  the crown step and the flanks (AvalancheLookRules.Curb): one mesh, three submeshes (the wedge in the snow at the crown,
//               groomed, packed or natural; the face in the icy material; the bed where the slide left the trails).
//   * the pile  the debris (AvalancheLookRules.Pile): one object, two meshes (LOD 0 and LOD 1) swapped by the camera's distance
//               (AvalancheLookRules.Lod: 150 m with hysteresis), one of two materials (blocks, blocks with the dirt accent).
// Both are runtime GameObjects like the ribbon (no entity, nothing saved; a load builds them again) and cast shadows (the ribbon does
// not). UNVERIFIED until a test slot: a runtime mesh that casts shadows in the game's HDRP setup; without it the blocks still shade by
// their normals.
// Build: with the ribbon's own build, LayRelief on its worker (a bowl has no ribbon: its stage 3 hands straight over). At stage 2 the drape
// (ReliefDrapeJob: one terrain sample per vertex at its ANCHOR, so a block stands on the ground's plane at its center) and
// MeshFrameJob (tangents, bounds) are scheduled as CPU height readers on Persistent arrays (they outlive the ribbon's own 4 frames).
// After the ribbon's stage 4, one stage per frame: 5 the curb (upload + attach), 6 the pile's LOD 0 (upload), 7 the pile's LOD 1 (upload)
// and the pile attached. Parts a build did not make are destroyed at the end (a slide's first stage has no pile; a trail without a
// slide has neither). Each stage's time joins the system's slowest-stage number; the [slide] line names them.
// Motion and cleanup (no rebuild): the pile's share (0..1, SkiHazardSystem.TrySlideLook: rising after the cloud's front reached the
// toe, sinking over the last hours before the debris is cleared) moves the pile object down by AvalancheLookRules.PileOffset. Read
// every frame while a slide is in motion, else at the ribbon's poll (DebrisPollS).
// Dirt accent: decided once per debris span from the trail's snow at that time (thin snow on the slide's span) or the start zone's
// trees (the hazard system's forest anchor); latched on the ribbon while the span lies, never saved.

using System;
using System.Collections.Generic;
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
    public sealed partial class TrailRibbonSystem
    {
        /// <summary>The relief's drape: the terrain at each vertex's anchor (height and world normal), the vertex on that plane plus its
        /// lift, its normal the terrain's slope plus the relief's own (TrailRibbonRules.DrapedHeight / DrapedNormal). The pile's anchor
        /// height is AvalancheLookRules.PileGround (Chord: ReliefPlan.GroundChordM; 0 for a trail's curb: the plain terrain).</summary>
        [BurstCompile]
        private struct ReliefDrapeJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> Xz, Anchor;
            [ReadOnly] public NativeArray<float> Lift;
            [ReadOnly] public NativeArray<float3> Rel;
            [WriteOnly] public NativeArray<float3> Pos;
            [WriteOnly] public NativeArray<float3> Normal;
            public float Chord, ChordFrom;

            public void Execute(int i)
            {
                float2 a = Anchor[i], q = Xz[i];
                float h = TerrainUtils.SampleHeight(ref Height, new float3(a.x, 0f, a.y), out float3 n);
                if (Chord > 0f && Lift[i] >= ChordFrom)
                {
                    var th = new TerrainHeight { Data = Height };
                    h = AvalancheLookRules.PileGround(ref th, a, Chord);
                }
                float3 wn = TrailRibbonRules.WorldNormal(n, Height.scale);
                Pos[i] = new float3(q.x, TrailRibbonRules.DrapedHeight(h, wn, q - a, Lift[i]), q.y);
                Normal[i] = TrailRibbonRules.DrapedNormal(wn, Rel[i]);
            }
        }

        /// <summary>One relief mesh in flight: its plan, the job's arrays (Persistent) and the job.</summary>
        private sealed class ReliefMesh
        {
            public ReliefPlan Plan;
            public NativeArray<float2> Xz, Anchor, Uv;
            public NativeArray<float> Lift;
            public NativeArray<float3> Rel, Pos, Nrm, TanS, TanT, Bounds;
            public NativeArray<float4> Tan;
            public NativeArray<int> Idx;
            public JobHandle Job;

            public void Dispose()
            {
                Job.Complete();
                if (Xz.IsCreated) Xz.Dispose();
                if (Anchor.IsCreated) Anchor.Dispose();
                if (Uv.IsCreated) Uv.Dispose();
                if (Lift.IsCreated) Lift.Dispose();
                if (Rel.IsCreated) Rel.Dispose();
                if (Pos.IsCreated) Pos.Dispose();
                if (Nrm.IsCreated) Nrm.Dispose();
                if (TanS.IsCreated) TanS.Dispose();
                if (TanT.IsCreated) TanT.Dispose();
                if (Bounds.IsCreated) Bounds.Dispose();
                if (Tan.IsCreated) Tan.Dispose();
                if (Idx.IsCreated) Idx.Dispose();
            }
        }

        /// <summary>A slide's relief in flight (stages 5-7).</summary>
        private sealed class ReliefBuild
        {
            public Entity Trail;
            public Ribbon R;
            public SlideLook Look;
            public byte CrownSurface;
            public ReliefMesh Curb, Pile0, Pile1;
            public Mesh Pile0Mesh;      // uploaded at stage 6, attached at stage 7
            public int Stage;

            public bool JobsDone => (Curb == null || Curb.Job.IsCompleted) && (Pile0 == null || Pile0.Job.IsCompleted) && (Pile1 == null || Pile1.Job.IsCompleted);
            public double LayMs, CurbMs, Pile0Ms, Pile1Ms;

            public void Dispose()
            {
                Curb?.Dispose();
                Pile0?.Dispose();
                Pile1?.Dispose();
                Curb = Pile0 = Pile1 = null;
                if (Pile0Mesh != null)
                    UnityEngine.Object.Destroy(Pile0Mesh);
                Pile0Mesh = null;
            }
        }

        /// <summary>A slide's built objects on a ribbon.</summary>
        private sealed class SlideParts
        {
            public GameObject Curb, Pile;
            public Mesh CurbMesh, Pile0, Pile1;
            public float PileTopM;      // the pile's height (its rise and sink travel)
            public float3 PileCenter;   // the LOD distance's point
            public int Lod = -1;        // the mesh shown (-1: none set yet)
            public float Offset = float.NaN;
        }

        private ReliefBuild m_Relief;
        private readonly Dictionary<Entity, Ribbon> m_SlideRibbons = new Dictionary<Entity, Ribbon>();   // the ribbons with parts
        private int m_SlideBuilds;
        private double m_SlideStageMsMax;

        /// <summary>Slides drawn now and built since the load, for the dev trigger.</summary>
        internal string SlideStatus => $"{m_SlideRibbons.Count} slide(s) drawn, {m_SlideBuilds} relief build(s), slowest relief stage {m_SlideStageMsMax:F1} ms";

        private static int[] Flat(int[][] tris)
        {
            if (tris == null)
                return null;
            int n = 0;
            foreach (int[] t in tris)
                n += t.Length;
            var all = new int[n];
            int at = 0;
            foreach (int[] t in tris)
            {
                Array.Copy(t, 0, all, at, t.Length);
                at += t.Length;
            }
            return all;
        }

        /// <summary>On the ribbon's worker: the curb, and the pile's two LODs when the whole slide shows (pure AvalancheLookRules).</summary>
        private static void LayRelief(LaidOut lo, TrailShape shape, SlideLook look, uint seed)
        {
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            lo.Curb = AvalancheLookRules.Curb(shape, look, seed, look.Shape != null ? q => AvalancheLookRules.Covered(look.Over, q) : (Func<float2, float>)null);
            lo.CurbIdx = Flat(lo.Curb.Tri);
            if (look.ShownToM >= AvalancheLookRules.ShownAll)
            {
                lo.Pile0 = AvalancheLookRules.Pile(shape, look, seed, 0);
                lo.Pile1 = AvalancheLookRules.Pile(shape, look, seed, 1);
                lo.Pile0Idx = Flat(lo.Pile0.Tri);
                lo.Pile1Idx = Flat(lo.Pile1.Tri);
            }
            lo.ReliefMs = SkiFrameCost.Ms(w0);
        }

        /// <summary>The slide look of a trail now and its key (0 = none), with the pile's share and whether the slide is in motion. The
        /// dirt accent is decided once per span (the ribbon's latch) from the trail's snow on the slide and the start zone's trees.</summary>
        private int SlideKeyOf(Entity trail, Ribbon r, out SlideLook look, out float pile, out bool moving, RibbonSegment[] segs = null, float stepM = 0f)
        {
            if (!SkiHazardSystem.TrySlideLook(trail, out look, out pile, out moving) || !look.Any)
            {
                look = default;
                pile = 0f;
                moving = false;
                return 0;
            }
            int span;
            unchecked
            {
                span = ((int)math.round(look.FromM * 100f) * 31 + (int)math.round(look.ToM * 100f)) * 2 + look.Kind + 1;
            }
            if (r == null || r.DirtKey != span)
            {
                if (segs == null)
                {
                    TrailSnowModel model = m_Snow.ModelOf(trail);
                    segs = TrailRibbonRules.SegmentTable(model);
                    stepM = model != null ? model.StepM : 0f;
                }
                float thinnest = float.MaxValue;
                float a = look.Shape != null ? look.TrailFromM : look.CrownM, b = look.Shape != null ? look.TrailToM : look.ToM;
                if (segs != null && segs.Length > 0 && stepM > 0f)
                    for (float at = a; at <= b; at += 4f)
                        thinnest = math.min(thinnest, TrailRibbonRules.SegmentAt(segs, stepM, at).DepthM);
                bool dirt = look.Dirty || AvalancheLookRules.Dirty(thinnest, 1f);   // look.Dirty: the hazard system's forest anchor
                if (r != null)
                {
                    r.DirtKey = span;
                    r.Dirt = dirt;
                }
                look.Dirty = dirt;
            }
            else
                look.Dirty = r.Dirt;
            return look.Key();
        }

        /// <summary>At the ribbon's stage 2: the relief's drape and frame jobs. Null without relief.</summary>
        private ReliefBuild ScheduleRelief(PendingBuild p, LaidOut lo, TerrainHeightData hd, ref JobHandle readers)
        {
            if (lo.Curb == null && lo.Pile0 == null)
                return null;
            var b = new ReliefBuild { Trail = p.Trail, R = p.R, Look = p.Look, CrownSurface = p.CrownSurface, LayMs = lo.ReliefMs };
            b.Curb = ScheduleReliefMesh(lo.Curb, lo.CurbIdx, hd, ref readers);
            b.Pile0 = ScheduleReliefMesh(lo.Pile0, lo.Pile0Idx, hd, ref readers);
            b.Pile1 = b.Pile0 != null ? ScheduleReliefMesh(lo.Pile1, lo.Pile1Idx, hd, ref readers) : null;
            return b;
        }

        private static ReliefMesh ScheduleReliefMesh(ReliefPlan plan, int[] idx, TerrainHeightData hd, ref JobHandle readers)
        {
            if (plan == null || idx == null || plan.Vertices == 0 || idx.Length < 3)
                return null;
            int n = plan.Vertices;
            var m = new ReliefMesh
            {
                Plan = plan,
                Xz = new NativeArray<float2>(plan.Xz, Allocator.Persistent),
                Anchor = new NativeArray<float2>(plan.Anchor, Allocator.Persistent),
                Uv = new NativeArray<float2>(plan.Uv, Allocator.Persistent),
                Lift = new NativeArray<float>(plan.Lift, Allocator.Persistent),
                Rel = new NativeArray<float3>(plan.Rel, Allocator.Persistent),
                Idx = new NativeArray<int>(idx, Allocator.Persistent),
                Pos = new NativeArray<float3>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Nrm = new NativeArray<float3>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                TanS = new NativeArray<float3>(n, Allocator.Persistent),
                TanT = new NativeArray<float3>(n, Allocator.Persistent),
                Tan = new NativeArray<float4>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Bounds = new NativeArray<float3>(2, Allocator.Persistent),
            };
            JobHandle drape = new ReliefDrapeJob { Height = hd, Xz = m.Xz, Anchor = m.Anchor, Lift = m.Lift, Rel = m.Rel, Pos = m.Pos, Normal = m.Nrm, Chord = plan.GroundChordM, ChordFrom = plan.ChordFromM }.Schedule(n, 256);
            m.Job = new MeshFrameJob { Pos = m.Pos, Nrm = m.Nrm, Uv = m.Uv, Tri = m.Idx, S = m.TanS, T = m.TanT, Tan = m.Tan, Bounds = m.Bounds, Vertices = n }.Schedule(drape);
            readers = JobHandle.CombineDependencies(readers, m.Job);
            return m;
        }

        private static Bounds BoundsOf(NativeArray<float3> minMax)
        {
            float3 lo = minMax[0], hi = minMax[1];
            if (!math.all(math.isfinite(lo)) || !math.all(math.isfinite(hi)) || math.any(hi < lo))
                return new Bounds(Vector3.zero, Vector3.zero);
            var b = new Bounds();
            b.SetMinMax(lo, hi);
            return b;
        }

        /// <summary>Behind the ribbon's stage 4: the relief stages next, or (no relief in this build) the parts of a slide that ended go.</summary>
        private void AfterAttach(Entity e, Ribbon r, ReliefBuild relief)
        {
            if (relief != null)
            {
                DropRelief(false);   // never two in flight
                m_Relief = relief;
                return;
            }
            DestroyParts(r);
            m_SlideRibbons.Remove(e);
        }

        /// <summary>One relief stage (a frame): 0 the curb, 1 the pile's LOD 0, 2 the pile's LOD 1 and the end.</summary>
        private void ReliefStage()
        {
            ReliefBuild b = m_Relief;
            Entity e = b.Trail;
            Ribbon r = b.R;
            if (!IsLiveSlide(e, r))
            {
                DropRelief(false);   // deleted or cleared meanwhile: Sync drops the ribbon (and its parts)
                return;
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SlideParts s = r.Parts ?? (r.Parts = new SlideParts());
            m_SlideRibbons[e] = r;
            string id = SkiLog.Ent(e);
            if (b.Stage == 0)
            {
                b.Stage = 1;
                if (b.Curb != null)
                {
                    Mesh mesh = Upload(b.Curb, "SkiSlideCurb " + id, new[] { AvalancheLookRules.ReliefSlab, AvalancheLookRules.ReliefFace, AvalancheLookRules.ReliefBed });
                    if (s.Curb == null)
                        s.Curb = NewPart("SkiSlideCurb " + id);
                    s.Curb.GetComponent<MeshFilter>().sharedMesh = mesh;
                    s.Curb.GetComponent<MeshRenderer>().sharedMaterials = new[]
                    {
                        m_Materials[b.CrownSurface], m_Materials[TrailRibbonRules.SurfaceIcy], m_Materials[TrailRibbonRules.SurfaceDebris],
                    };
                    s.Curb.SetActive(m_Visible);
                    if (s.CurbMesh != null)
                        UnityEngine.Object.Destroy(s.CurbMesh);
                    s.CurbMesh = mesh;
                    b.Curb.Dispose();
                    b.CurbMs = SkiFrameCost.Ms(t0);
                    Note(b.CurbMs);
                    return;
                }
                DestroyCurb(s);   // this build has no curb
            }
            if (b.Stage == 1)
            {
                b.Stage = 2;
                if (b.Pile0 != null)
                {
                    b.Pile0Mesh = Upload(b.Pile0, "SkiSlidePile " + id, new[] { AvalancheLookRules.ReliefBlocks });
                    s.PileTopM = b.Pile0.Plan.TopM;
                    s.PileCenter = b.Pile0Mesh.bounds.center;
                    b.Pile0.Dispose();
                    b.Pile0Ms = SkiFrameCost.Ms(t0);
                    Note(b.Pile0Ms);
                    return;
                }
            }
            // the last stage: the pile's LOD 1, the pile attached; parts this build did not make go
            Mesh lod1 = b.Pile1 != null && b.Pile0Mesh != null ? Upload(b.Pile1, "SkiSlidePile LOD1 " + id, new[] { AvalancheLookRules.ReliefBlocks }) : null;
            if (b.Pile0Mesh != null)
            {
                if (s.Pile == null)
                    s.Pile = NewPart("SkiSlidePile " + id);
                s.Pile.GetComponent<MeshRenderer>().sharedMaterials = new[] { m_ReliefMaterials[b.Look.Dirty ? 1 : 0] };
                if (s.Pile0 != null)
                    UnityEngine.Object.Destroy(s.Pile0);
                if (s.Pile1 != null)
                    UnityEngine.Object.Destroy(s.Pile1);
                s.Pile0 = b.Pile0Mesh;
                s.Pile1 = lod1;
                b.Pile0Mesh = null;
                s.Lod = -1;
                s.Offset = float.NaN;
                ApplyPile(r);
            }
            else
                DestroyPile(s);
            b.Pile1Ms = SkiFrameCost.Ms(t0);
            Note(b.Pile1Ms);
            m_SlideBuilds++;
            double worst = Math.Max(b.CurbMs, Math.Max(b.Pile0Ms, b.Pile1Ms));
            if (worst > m_SlideStageMsMax)
            {
                m_SlideStageMsMax = worst;
                Mod.Log.Info($"{Tag} [slide] {id}: {(b.Look.Kind == AvalancheLookRules.SlideControlled ? "controlled release" : "slide")} " +
                             $"{b.Look.CrownM:F0}-{b.Look.ToM:F0} m{(b.Look.Dirty ? ", dirt accent" : "")}; curb {(s.CurbMesh != null ? s.CurbMesh.vertexCount : 0)} vertices, " +
                             $"pile {(s.Pile0 != null ? s.Pile0.vertexCount : 0)} (LOD 1 {(s.Pile1 != null ? s.Pile1.vertexCount : 0)}, cap " +
                             $"{AvalancheLookRules.ReliefVertexCap}), top {s.PileTopM:F2} m; main thread: curb {b.CurbMs:F1} ms, pile {b.Pile0Ms:F1} ms, " +
                             $"LOD 1 + attach {b.Pile1Ms:F1} ms (one stage per frame); layout {b.LayMs:F1} ms on the ribbon's worker (slowest relief stage so far)");
            }
            b.Dispose();
            m_Relief = null;
        }

        private void Note(double ms)
        {
            if (ms > m_StageMsMax)
                m_StageMsMax = ms;   // the system's slowest stage counts the relief's too
        }

        /// <summary>A new mesh from a relief job's arrays (vertices, normals, tangents, UVs, bounds: no Recalculate call).</summary>
        private static Mesh Upload(ReliefMesh m, string name, int[] surfaces)
        {
            m.Job.Complete();
            int n = m.Plan.Vertices;
            var mesh = new Mesh { name = name };
            mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(m.Pos, 0, n);
            mesh.SetNormals(m.Nrm, 0, n);
            mesh.SetTangents(m.Tan, 0, n);
            mesh.SetUVs(0, m.Uv, 0, n);
            mesh.subMeshCount = surfaces.Length;
            for (int s = 0; s < surfaces.Length; s++)
                mesh.SetTriangles(m.Plan.Tri[surfaces[s]], s, false);
            mesh.bounds = BoundsOf(m.Bounds);
            return mesh;
        }

        private static GameObject NewPart(string name)
        {
            var go = new GameObject(name);
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            SetupSnowRenderer(mr, ShadowCastingMode.On);   // the lip's shadow on the bed, the blocks' on the pile (header: unverified)
            return go;
        }

        /// <summary>Every frame: the piles' share (read fresh while a slide is in motion), offset and LOD. Transforms and mesh swaps only.</summary>
        private void MoveSlides()
        {
            if (m_SlideRibbons.Count == 0)
                return;
            foreach (KeyValuePair<Entity, Ribbon> kv in m_SlideRibbons)
            {
                Ribbon r = kv.Value;
                if (r.Parts == null || r.Parts.Pile == null)
                    continue;
                if (r.Moving && SkiHazardSystem.TrySlideLook(kv.Key, out _, out float pile, out bool moving))
                {
                    r.PileShare = pile;
                    r.Moving = moving;
                }
                ApplyPile(r);
            }
        }

        private void ApplyPile(Ribbon r)
        {
            SlideParts s = r.Parts;
            if (s == null || s.Pile == null || s.Pile0 == null)
                return;
            bool on = m_Visible && r.PileShare > 0.001f;
            if (s.Pile.activeSelf != on)
                s.Pile.SetActive(on);
            if (!on)
                return;
            float off = AvalancheLookRules.PileOffset(r.PileShare, s.PileTopM);
            if (!(math.abs(off - s.Offset) < 0.002f))
            {
                s.Offset = off;
                s.Pile.transform.position = new Vector3(0f, off, 0f);
            }
            int lod = 0;
            if (s.Pile1 != null && m_Camera != null && m_Camera.TryGetViewer(out _))
                lod = AvalancheLookRules.Lod(math.max(0, s.Lod), math.distance(m_Camera.position, s.PileCenter));
            if (lod != s.Lod)
            {
                s.Lod = lod;
                s.Pile.GetComponent<MeshFilter>().sharedMesh = lod == 1 ? s.Pile1 : s.Pile0;
            }
        }

        private void ShowParts(Ribbon r, bool show)
        {
            SlideParts s = r.Parts;
            if (s == null)
                return;
            if (s.Curb != null)
                s.Curb.SetActive(show);
            if (s.Pile != null)
                s.Pile.SetActive(show && r.PileShare > 0.001f);
        }

        private static void DestroyCurb(SlideParts s)
        {
            if (s.Curb != null)
                UnityEngine.Object.Destroy(s.Curb);
            if (s.CurbMesh != null)
                UnityEngine.Object.Destroy(s.CurbMesh);
            s.Curb = null;
            s.CurbMesh = null;
        }

        private static void DestroyPile(SlideParts s)
        {
            if (s.Pile != null)
                UnityEngine.Object.Destroy(s.Pile);
            if (s.Pile0 != null)
                UnityEngine.Object.Destroy(s.Pile0);
            if (s.Pile1 != null)
                UnityEngine.Object.Destroy(s.Pile1);
            s.Pile = null;
            s.Pile0 = s.Pile1 = null;
            s.Lod = -1;
        }

        private static void DestroyParts(Ribbon r)
        {
            if (r.Parts == null)
                return;
            DestroyCurb(r.Parts);
            DestroyPile(r.Parts);
            r.Parts = null;
        }

        /// <summary>Drops the relief in flight (its jobs completed, its arrays freed). <paramref name="requeue"/>: the trail builds again
        /// at the next Sync (ribbons hidden meanwhile).</summary>
        private void DropRelief(bool requeue)
        {
            if (m_Relief == null)
                return;
            ReliefBuild b = m_Relief;
            m_Relief = null;
            b.Dispose();
            if (m_MapSlides.TryGetValue(b.Trail, out MapSlide map))
            {
                map.Key = 0;   // laid again
                return;
            }
            if (requeue && b.R != null)
            {
                b.R.ShapeKey = 0;
                b.R.BuiltAt = -1e9f;
                m_SeenTrails = -1;
            }
        }
    }
}
