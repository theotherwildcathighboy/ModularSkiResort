#if SKI_DEV
// Dev builds only (SKI_DEV, SkiResortMod.csproj): the published Release DLL does not contain this file.
// The look test's drawn things: runtime meshes on plain GameObjects (the trail ribbon's way), never entities, so they cannot reach a
// save. The model meshes come from one file that tools/testbridge/tbar-look-meshes.mjs writes from the exported FBX files; the rope and
// the track are made here from the line.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SkiResortMod.Systems
{
    public sealed partial class TBarLookSystem
    {
        private const string MeshMagic = "TBLK";
        private const int MeshVersion = 1;

        private sealed class Model
        {
            public Mesh Mesh;
            public Material[] Materials;
        }

        private readonly Dictionary<string, Model> m_Models = new Dictionary<string, Model>();
        private readonly Dictionary<string, Material> m_Materials = new Dictionary<string, Material>();
        private readonly List<GameObject> m_Objects = new List<GameObject>();
        private readonly List<Mesh> m_OwnMeshes = new List<Mesh>();

        /// <summary>Reads the mesh file (format: the header of tbar-look-meshes.mjs).</summary>
        private void LoadModels(string file)
        {
            using (var r = new BinaryReader(File.OpenRead(file), Encoding.ASCII))
            {
                if (new string(r.ReadChars(4)) != MeshMagic || r.ReadInt32() != MeshVersion)
                    throw new InvalidDataException($"{file} is not a look test mesh file of version {MeshVersion} (tools/testbridge/tbar-look-meshes.mjs)");
                int meshes = r.ReadInt32();
                for (int m = 0; m < meshes; m++)
                {
                    string name = r.ReadString();
                    int groups = r.ReadInt32();
                    var pos = new List<Vector3>();
                    var nrm = new List<Vector3>();
                    var tris = new List<int[]>();
                    var mats = new List<Material>();
                    for (int g = 0; g < groups; g++)
                    {
                        string key = r.ReadString();
                        var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        int corners = r.ReadInt32();
                        var idx = new int[corners];
                        for (int c = 0; c < corners; c++)
                        {
                            idx[c] = pos.Count;
                            pos.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                            nrm.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                        }
                        tris.Add(idx);
                        mats.Add(MaterialOf(key, color, key == "galv" || key == "alu" ? 0.45f : 0.25f));
                    }
                    m_Models[name] = new Model { Mesh = MakeMesh(name, pos, nrm, tris), Materials = mats.ToArray() };
                }
            }
        }

        private Mesh MakeMesh(string name, List<Vector3> pos, List<Vector3> nrm, List<int[]> tris)
        {
            var mesh = new Mesh { name = "TBarLook " + name };
            mesh.indexFormat = pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(pos);
            if (nrm != null)
                mesh.SetNormals(nrm);
            mesh.subMeshCount = tris.Count;
            for (int i = 0; i < tris.Count; i++)
                mesh.SetTriangles(tris[i], i, false);
            if (nrm == null)
                mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            m_OwnMeshes.Add(mesh);
            return mesh;
        }

        /// <summary>A flat-colored material, made as the trail ribbon's (TrailRibbonSystem.MaterialFor).</summary>
        private Material MaterialOf(string key, Color color, float smoothness)
        {
            if (m_Materials.TryGetValue(key, out Material m))
                return m;
            Shader sh = Shader.Find("HDRP/Lit");
            Material tpl = sh == null ? Colossal.IO.AssetDatabase.AssetDatabase.global.resources.materialLibrary.GetMaterial("Default") : null;
            if (sh == null && tpl == null)
                throw new InvalidOperationException("HDRP/Lit not found and the library has no \"Default\"");
            m = sh != null ? new Material(sh) : new Material(tpl);
            m.name = "TBarLook " + key;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            HDMaterial.SetSurfaceType(m, false);
            HDMaterial.SetAlphaClipping(m, false);
            HDMaterial.ValidateMaterial(m);
            m_Materials[key] = m;
            return m;
        }

        private GameObject Spawn(string name, Mesh mesh, Material[] materials, ShadowCastingMode shadows = ShadowCastingMode.On)
        {
            var go = new GameObject("TBarLook " + name);
            m_Objects.Add(go);
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            TrailRibbonSystem.SetupSnowRenderer(mr, shadows);   // the lighting inputs of vanilla's own batches
            return go;
        }

        private GameObject Spawn(string model)
        {
            if (!m_Models.TryGetValue(model, out Model m))
                throw new InvalidDataException($"the mesh file has no {model}");
            return Spawn(model, m.Mesh, m.Materials);
        }

        private static void Place(GameObject go, float3 pos, quaternion rot) => go.transform.SetPositionAndRotation(pos, rot);

        /// <summary>The tower with its two halves of the wheel train turned to the rope on their side, as the bones will be.</summary>
        private void SpawnTower(int tower, float3 foot, quaternion yaw, float slopeBack, float slopeFront)
        {
            string name = TBarRules.TowerMesh(tower, false);
            Place(Spawn(name + "/Root"), foot, yaw);
            var head = new float3(0f, TBarRules.TowerRopeM(tower), 0f);
            foreach ((string half, float slope) in new[] { ("/TrainBack", slopeBack), ("/TrainFront", slopeFront) })
            {
                quaternion turn = quaternion.RotateX(-math.atan(slope));   // positive X turns the front down
                Place(Spawn(name + half), foot + math.mul(yaw, head - math.mul(turn, head)), math.mul(yaw, turn));
            }
        }

        /// <summary>One lane's rope: a four-sided tube along the line.</summary>
        private void SpawnRope(float outM)
        {
            var pos = new List<Vector3>();
            var tris = new List<int>();
            const float r = 0.03f;
            float3 right = Right;
            for (float d = 0f; ; d = math.min(d + 1f, m_LengthM))
            {
                float3 p = RopePoint(d, outM) - m_Origin;
                pos.Add(p + new float3(0f, r, 0f));
                pos.Add(p + right * r);
                pos.Add(p - new float3(0f, r, 0f));
                pos.Add(p - right * r);
                if (d >= m_LengthM)
                    break;
            }
            for (int a = 0; a + 4 < pos.Count; a += 4)
                for (int k = 0; k < 4; k++)
                {
                    int i = a + k, j = a + (k + 1) % 4;
                    tris.AddRange(new[] { i, i + 4, j, j, i + 4, j + 4 });
                }
            Mesh mesh = MakeMesh("rope", pos, null, new List<int[]> { Outward(pos, tris) });
            Place(Spawn("rope", mesh, new[] { MaterialOf("rope", new Color(0.10f, 0.10f, 0.11f), 0.4f) }), m_Origin, quaternion.identity);
        }

        /// <summary>Turns a tube whose first triangle faces its inside.</summary>
        private static int[] Outward(List<Vector3> pos, List<int> tris)
        {
            float3 a = pos[tris[0]], b = pos[tris[1]], c = pos[tris[2]], mid = 0.25f * (float3)(pos[0] + pos[1] + pos[2] + pos[3]);
            if (math.dot(math.cross(b - a, c - a), a + c - 2f * mid) < 0f)
                for (int i = 0; i < tris.Count; i += 3)
                    (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            return tris.ToArray();
        }

        /// <summary>The white track on the up lane: TBarRules.TrackLift over the ground, a skirt at each edge.</summary>
        private void SpawnTrack(float from, float to)
        {
            const int cols = 7;
            const float skirtM = 0.10f;
            var pos = new List<Vector3>();
            var tris = new List<int>();
            for (float d = from; ; d = math.min(d + 1f, to))
            {
                for (int c = -1; c <= cols; c++)
                {
                    float outM = math.lerp(TBarRules.TrackInnerM, TBarRules.TrackOuterM, math.saturate(c / (cols - 1f)));
                    float2 xz = Plan(d, outM);
                    bool skirt = c < 0 || c == cols;
                    pos.Add(new float3(xz.x, Ground(xz) + (skirt ? -skirtM : TBarRules.TrackLift(outM)), xz.y) - m_Origin);
                }
                if (d >= to)
                    break;
            }
            const int w = cols + 2;
            for (int a = 0; a + 2 * w <= pos.Count; a += w)
                for (int c = 0; c + 1 < w; c++)
                    tris.AddRange(new[] { a + c, a + c + w, a + c + 1, a + c + 1, a + c + w, a + c + w + 1 });
            Mesh mesh = MakeMesh("track", pos, null, new List<int[]> { tris.ToArray() });
            Place(Spawn("track", mesh, new[] { MaterialOf("snow", new Color(0.92f, 0.94f, 0.97f), 0.25f) }, ShadowCastingMode.Off), m_Origin, quaternion.identity);
        }

        private void DestroyDrawn()
        {
            foreach (GameObject go in m_Objects)
                if (go != null)
                    UnityEngine.Object.Destroy(go);
            foreach (Mesh mesh in m_OwnMeshes)
                if (mesh != null)
                    UnityEngine.Object.Destroy(mesh);
            foreach (Material m in m_Materials.Values)
                if (m != null)
                    UnityEngine.Object.Destroy(m);
            m_Objects.Clear();
            m_OwnMeshes.Clear();
            m_Materials.Clear();
            m_Models.Clear();
        }
    }
}
#endif
