#if SKI_DEV
// T1 spike S3 (PLAN-1.1 T1 block), kept for T3: one ribbon on one trail with per-vertex depth. Dev builds only (SKI_DEV), never ships.
// Driven by the trails' dev trigger (TrailDevUISystem: "ribbon build <trail>"); the T1 probe trail it first ran on is gone (T2a).
// A runtime GameObject + MeshFilter + MeshRenderer (conforming-run-mesh.md option (a)): nothing is an entity, so nothing can reach a save.
// Mesh: the spine resampled every StepM of arc, Columns vertices across from the right half-width to the left one, each vertex on the
// terrain (TerrainUtils.SampleHeight with the terrain normal) plus a lift that grows with the snow depth and fades at the edges.
// Per-vertex depth: one depth per spine row. It drives the lift and, through a per-ribbon coverage texture (one texel row per spine row,
// UV0 = (across 0..1, arc 0..1)), the base color alpha: thin snow is patchy and lets the terrain through, deep snow is full white, the edges
// feather. Fall-line corduroy: an HDRP Lit detail map on UV1 = (across m, arc m) / tile, so the grooves follow the spine on any slope.
// Material: HDRP/Lit (Shader.Find) in one of three surface modes (opaque, cutout, transparent), set up through the public HDMaterial API
// (ValidateMaterial sets the keywords). Fallback: the game's material library "Default" template. The chosen shader is logged.
// Results: docs/research/1.1/T1-SPIKES.md (main checkout, git-ignored).

using System;
using System.Diagnostics;
using Game.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SkiResortMod.Systems
{
    internal sealed class TrailRibbonSpike : IDisposable
    {
        internal enum Surface { Opaque, Cutout, Transparent }

        internal sealed class Options
        {
            public float StepM = 2f;
            public int Columns = 17;
            public float BaseLiftM = 0.12f;
            public float DepthLift = 0.25f;     // m of lift per m of depth, capped below
            public float MaxDepthLiftM = 0.25f;
            public float FeatherShare = 0.18f;  // share of each half-width that feathers to 0 alpha
            public float GroovePitchM = 0.35f;
            public float GrooveStrength = 1.2f; // _DetailNormalScale
            public bool Detail = true;
            public Surface Mode = Surface.Transparent;
            public string ShaderName = "HDRP/Lit";
            public float Smoothness = 0.45f;
            public string Describe() =>
                $"mode {Mode}, detail {(Detail ? "on" : "off")}, step {StepM:F1} m, {Columns} columns, lift {BaseLiftM:F2} m + {DepthLift:F2} x depth " +
                $"(max {MaxDepthLiftM:F2}), feather {FeatherShare:P0}, groove pitch {GroovePitchM:F2} m x {GrooveStrength:F1}, shader {ShaderName}";
        }

        private GameObject m_Go;
        private Mesh m_Mesh;
        private Material m_Material;
        private Texture2D m_Coverage, m_Detail;

        public int Vertices { get; private set; }
        public int Triangles { get; private set; }
        public double BuildMs { get; private set; }
        public string MaterialReport { get; private set; } = "none";
        public float LengthM { get; private set; }
        public bool Built => m_Go != null;

        public bool Visible
        {
            get => m_Go != null && m_Go.activeSelf;
            set
            {
                if (m_Go != null)
                    m_Go.SetActive(value);
                foreach (GameObject c in m_Copies)
                    if (c != null)
                        c.SetActive(value);
            }
        }

        private readonly System.Collections.Generic.List<GameObject> m_Copies = new System.Collections.Generic.List<GameObject>();
        public int Copies => m_Copies.Count;

        /// <summary>Cost stand-in for a resort of trails: n - 1 extra renderers sharing the mesh and material, either stacked on the
        /// ribbon (worst-case transparent overdraw) or spread sideways every spreadM (a resort-like spread; copies follow the original's
        /// heights, so some float or sink: for cost only, never for photos).</summary>
        public string SetCopies(int n, bool stack, float spreadM)
        {
            foreach (GameObject c in m_Copies)
                if (c != null)
                    UnityEngine.Object.Destroy(c);
            m_Copies.Clear();
            if (m_Go == null)
                return "no ribbon";
            for (int i = 1; i < n; i++)
            {
                GameObject c = UnityEngine.Object.Instantiate(m_Go);
                c.name = "SkiTrailRibbonSpike copy " + i;
                UnityEngine.Object.DontDestroyOnLoad(c);
                c.transform.position = stack ? new Vector3(0f, 0.01f * i, 0f) : new Vector3(spreadM * (i % 10), 0f, spreadM * (i / 10));
                c.SetActive(m_Go.activeSelf);
                m_Copies.Add(c);
            }
            return $"{n} ribbon renderer(s) ({(stack ? "stacked" : $"spread every {spreadM:F0} m")}), {n * Triangles} triangles in all";
        }

        /// <summary>Builds (or rebuilds) the ribbon. xz, left / right half-widths (m) and depth (m) are per spine point, in skiing order.</summary>
        public string Build(float2[] xz, float[] left, float[] right, float[] depthM, ref TerrainHeightData hd, Options o)
        {
            var sw = Stopwatch.StartNew();
            SetCopies(0, false, 0f);   // copies share the material this build replaces
            if (xz == null || xz.Length < 2)
                return "ribbon: fewer than 2 spine points";
            if (!hd.isCreated)
                return "ribbon: no terrain height data";

            // 1. Resample the spine by arc length.
            int n = xz.Length;
            var arc = new float[n];
            for (int i = 1; i < n; i++)
                arc[i] = arc[i - 1] + math.distance(xz[i - 1], xz[i]);
            float len = arc[n - 1];
            if (len < 4f)
                return "ribbon: spine shorter than 4 m";
            int rows = math.max(2, (int)math.ceil(len / o.StepM) + 1);
            rows = math.min(rows, 4096);
            var p = new float2[rows];
            var l = new float[rows];
            var r = new float[rows];
            var d = new float[rows];
            var s = new float[rows];
            int seg = 0;
            for (int k = 0; k < rows; k++)
            {
                float at = len * k / (rows - 1);
                while (seg < n - 2 && arc[seg + 1] < at)
                    seg++;
                float span = math.max(1e-4f, arc[seg + 1] - arc[seg]);
                float f = math.saturate((at - arc[seg]) / span);
                p[k] = math.lerp(xz[seg], xz[seg + 1], f);
                l[k] = math.lerp(left[seg], left[seg + 1], f);
                r[k] = math.lerp(right[seg], right[seg + 1], f);
                d[k] = math.lerp(depthM[seg], depthM[seg + 1], f);
                s[k] = at;
            }

            // 2. Vertices: a chord tangent over +-3 rows (smooth on tight samples).
            int cols = math.max(3, o.Columns);
            int vc = rows * cols;
            var verts = new Vector3[vc];
            var normals = new Vector3[vc];
            var uv0 = new Vector2[vc];
            var uv1 = new Vector2[vc];
            float tile = math.max(0.05f, o.GroovePitchM) * 8f;   // the detail texture holds 8 grooves
            for (int k = 0; k < rows; k++)
            {
                float2 t = p[math.min(rows - 1, k + 3)] - p[math.max(0, k - 3)];
                float tl = math.length(t);
                t = tl > 1e-4f ? t / tl : new float2(0f, 1f);
                float2 rn = new float2(t.y, -t.x);
                float lift = o.BaseLiftM + math.min(o.MaxDepthLiftM, o.DepthLift * math.max(0f, d[k]));
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / (cols - 1);                  // 0 = left edge, 1 = right edge
                    float off = math.lerp(-l[k], r[k], u);           // along the right normal
                    float2 q = p[k] + rn * off;
                    float3 w = new float3(q.x, 0f, q.y);
                    float h = TerrainUtils.SampleHeight(ref hd, w, out float3 nrm);
                    float edge = math.saturate(math.min(u, 1f - u) / math.max(0.01f, o.FeatherShare * 0.5f));
                    int vi = k * cols + c;
                    verts[vi] = new Vector3(q.x, h + o.BaseLiftM + (lift - o.BaseLiftM) * edge, q.y);
                    normals[vi] = math.lengthsq(nrm) > 1e-6f ? (Vector3)math.normalize(nrm) : Vector3.up;
                    uv0[vi] = new Vector2(u, (k + 0.5f) / rows);
                    uv1[vi] = new Vector2(off / tile, s[k] / tile);
                }
            }

            // 3. Triangles, each one facing up (Unity front face = clockwise seen from the front: cross(b - a, c - a) toward the viewer).
            int tc = (rows - 1) * (cols - 1) * 2;
            var tris = new int[tc * 3];
            int ti = 0;
            for (int k = 0; k < rows - 1; k++)
            {
                for (int c = 0; c < cols - 1; c++)
                {
                    int a = k * cols + c, b = a + 1, e = a + cols, f2 = e + 1;
                    ti = AddTri(tris, ti, verts, a, e, b);
                    ti = AddTri(tris, ti, verts, b, e, f2);
                }
            }

            // 4. Coverage texture: one texel row per spine row, 32 across.
            const int covW = 32;
            if (m_Coverage == null || m_Coverage.height != rows)
            {
                if (m_Coverage != null)
                    UnityEngine.Object.Destroy(m_Coverage);
                m_Coverage = new Texture2D(covW, rows, TextureFormat.RGBA32, false, false)
                {
                    name = "SkiTrailRibbonSpike coverage",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
            }
            var px = new Color32[covW * rows];
            for (int k = 0; k < rows; k++)
            {
                float depth = math.max(0f, d[k]);
                // 0.30 m and more = full cover (the 1.0.x keep bar, RunSnowRules); patchy below, nothing under 3 cm
                float cover = math.saturate((depth - 0.03f) / 0.27f);
                for (int x = 0; x < covW; x++)
                {
                    float u = (x + 0.5f) / covW;
                    float edge = math.saturate(math.min(u, 1f - u) / math.max(0.01f, o.FeatherShare * 0.5f));
                    float noise = Hash(x, k);
                    // patchy: as cover drops, more texels fall below the noise floor
                    float a = edge * math.saturate((cover * 1.6f - noise * (1f - cover) * 1.2f));
                    a = math.saturate(a);
                    // deep packed snow a touch bluer, thin snow a touch grayer (it mixes with the ground)
                    float3 rgb = math.lerp(new float3(0.80f, 0.81f, 0.82f), new float3(0.93f, 0.95f, 0.98f), cover);
                    px[k * covW + x] = new Color32((byte)(rgb.x * 255f), (byte)(rgb.y * 255f), (byte)(rgb.z * 255f), (byte)(a * 255f));
                }
            }
            m_Coverage.SetPixels32(px);
            m_Coverage.Apply(false, false);

            if (o.Detail && m_Detail == null)
                m_Detail = BuildCorduroy();

            // 5. Mesh, material, renderer.
            if (m_Mesh == null)
                m_Mesh = new Mesh { name = "SkiTrailRibbonSpike" };
            m_Mesh.Clear();
            m_Mesh.indexFormat = vc > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m_Mesh.vertices = verts;
            m_Mesh.normals = normals;
            m_Mesh.uv = uv0;
            m_Mesh.uv2 = uv1;
            m_Mesh.triangles = tris;
            m_Mesh.RecalculateBounds();
            m_Mesh.RecalculateTangents();

            string matReport = BuildMaterial(o);
            if (m_Go == null)
            {
                m_Go = new GameObject("SkiTrailRibbonSpike");
                UnityEngine.Object.DontDestroyOnLoad(m_Go);
                m_Go.AddComponent<MeshFilter>();
                m_Go.AddComponent<MeshRenderer>();
            }
            m_Go.GetComponent<MeshFilter>().sharedMesh = m_Mesh;
            var mr = m_Go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = m_Material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            m_Go.SetActive(true);

            Vertices = vc;
            Triangles = tc;
            LengthM = len;
            BuildMs = sw.Elapsed.TotalMilliseconds;
            return $"ribbon built: {len:F0} m, {rows} rows x {cols} columns = {vc} vertices, {tc} triangles, coverage {covW} x {rows}, " +
                   $"{BuildMs:F1} ms; {o.Describe()}; material: {matReport}";
        }

        private static int AddTri(int[] tris, int ti, Vector3[] v, int a, int b, int c)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            tris[ti++] = a;
            if (n.y >= 0f)
            {
                tris[ti++] = b;
                tris[ti++] = c;
            }
            else
            {
                tris[ti++] = c;
                tris[ti++] = b;
            }
            return ti;
        }

        private static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) / 4294967295f;
        }

        /// <summary>HDRP detail map, linear: R albedo (0.5 neutral), G normal y, B smoothness (0.5 neutral), A normal x. Grooves vary across
        /// (u), so they run along the arc (v): the fall line.</summary>
        private static Texture2D BuildCorduroy()
        {
            const int size = 64;
            const int grooves = 8;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "SkiTrailRibbonSpike corduroy",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * grooves * 2f * math.PI;
                    float h = math.sin(u);
                    float slope = math.cos(u);                 // dh/du (normalized)
                    float nx = math.clamp(-slope * 0.8f, -1f, 1f);
                    float alb = 0.5f + 0.06f * h;              // groove bottoms a little darker
                    float sm = 0.5f + 0.08f * h;
                    px[y * size + x] = new Color32((byte)(alb * 255f), 128, (byte)(sm * 255f), (byte)((0.5f + 0.5f * nx) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        private string BuildMaterial(TrailRibbonSpike.Options o)
        {
            if (m_Material != null)
                UnityEngine.Object.Destroy(m_Material);
            m_Material = null;
            Shader sh = string.IsNullOrEmpty(o.ShaderName) ? null : Shader.Find(o.ShaderName);
            string source;
            if (sh != null)
            {
                m_Material = new Material(sh);
                source = $"Shader.Find(\"{o.ShaderName}\")";
            }
            else
            {
                Material tpl = null;
                try { tpl = Colossal.IO.AssetDatabase.AssetDatabase.global.resources.materialLibrary.GetMaterial("Default"); }
                catch (Exception e) { source = "material library threw " + e.GetType().Name; }
                if (tpl == null)
                {
                    MaterialReport = $"NO MATERIAL: Shader.Find(\"{o.ShaderName}\") null and library \"Default\" null";
                    return MaterialReport;
                }
                m_Material = new Material(tpl);
                source = "library \"Default\" template";
            }
            m_Material.name = "SkiTrailRibbonSpike";
            m_Material.SetTexture("_BaseColorMap", m_Coverage);
            m_Material.SetColor("_BaseColor", Color.white);
            m_Material.SetFloat("_Smoothness", o.Smoothness);
            m_Material.SetFloat("_Metallic", 0f);
            if (o.Detail && m_Detail != null)
            {
                m_Material.SetTexture("_DetailMap", m_Detail);
                m_Material.SetFloat("_UVDetail", 1f);                 // UV1
                m_Material.SetFloat("_DetailAlbedoScale", 0.6f);
                m_Material.SetFloat("_DetailNormalScale", o.GrooveStrength);
                m_Material.SetFloat("_DetailSmoothnessScale", 0.5f);
            }
            string mode = o.Mode.ToString();
            try
            {
                switch (o.Mode)
                {
                    case Surface.Transparent:
                        HDMaterial.SetSurfaceType(m_Material, true);
                        HDMaterial.SetAlphaClipping(m_Material, false);
                        break;
                    case Surface.Cutout:
                        HDMaterial.SetSurfaceType(m_Material, false);
                        HDMaterial.SetAlphaClipping(m_Material, true);
                        HDMaterial.SetAlphaCutoff(m_Material, 0.5f);
                        break;
                    default:
                        HDMaterial.SetSurfaceType(m_Material, false);
                        HDMaterial.SetAlphaClipping(m_Material, false);
                        break;
                }
                HDMaterial.ValidateMaterial(m_Material);
            }
            catch (Exception e)
            {
                mode += " (HDMaterial threw " + e.GetType().Name + ": " + e.Message + ")";
            }
            MaterialReport = $"{source}, shader {m_Material.shader.name}, {mode}, queue {m_Material.renderQueue}, keywords [" +
                             string.Join(" ", m_Material.shaderKeywords) + "]";
            return MaterialReport;
        }

        public void Dispose()
        {
            SetCopies(0, false, 0f);
            if (m_Go != null)
                UnityEngine.Object.Destroy(m_Go);
            if (m_Mesh != null)
                UnityEngine.Object.Destroy(m_Mesh);
            if (m_Material != null)
                UnityEngine.Object.Destroy(m_Material);
            if (m_Coverage != null)
                UnityEngine.Object.Destroy(m_Coverage);
            if (m_Detail != null)
                UnityEngine.Object.Destroy(m_Detail);
            m_Go = null;
            m_Mesh = null;
            m_Material = null;
            m_Coverage = null;
            m_Detail = null;
        }
    }
}
#endif
