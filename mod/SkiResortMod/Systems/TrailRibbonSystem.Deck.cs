// The snow a large slide leaves on a bridge deck, drawn (rules: DeckSnowRules.cs; when it lies and when it goes: SkiHazardSystem.Deck.cs).
// One runtime object per hit edge with the pile's own material; the mesh is laid on a worker thread and uploaded once, one a frame, when the
// slide's front has come to the deck. As the road crew takes the wear away the snow sinks into the deck. Nothing saved, nothing per frame
// without a patch that waits.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        private sealed class DeckPatch
        {
            public Entity Trail;
            public float AlongM, LengthM;   // where the deck lies on the slide's path: the front's arrival
            public bool Dirty;
            public Task<DeckSnowMesh> Work;   // null: standing, or nothing to stand
            public GameObject Go;
            public Mesh Mesh;
            public float TopM, Share = 1f;
        }

        private readonly Dictionary<Entity, DeckPatch> m_DeckSnow = new Dictionary<Entity, DeckPatch>();
        private int m_DeckWaiting;

        /// <summary>A patch for bridge edge <paramref name="edge"/>: <paramref name="lay"/> runs on a worker thread. A second slide's patch
        /// takes the place of the first.</summary>
        internal void LayDeckSnow(Entity edge, Entity trail, float alongM, float lengthM, bool dirty, Func<DeckSnowMesh> lay)
        {
            if (!m_Game || m_Disabled)
                return;
            DropDeckSnow(edge);
            m_DeckSnow[edge] = new DeckPatch { Trail = trail, AlongM = alongM, LengthM = lengthM, Dirty = dirty, Work = Task.Run(lay) };
            m_DeckWaiting++;
        }

        /// <summary>How much of the patch still lies (1 all, 0 none): it sinks into the deck.</summary>
        internal void ThinDeckSnow(Entity edge, float share)
        {
            if (!m_DeckSnow.TryGetValue(edge, out DeckPatch p) || p.Share == share)
                return;
            p.Share = share;
            PlaceDeckSnow(p);
        }

        internal void DropDeckSnow(Entity edge)
        {
            if (!m_DeckSnow.TryGetValue(edge, out DeckPatch p))
                return;
            m_DeckSnow.Remove(edge);
            Destroy(p);
        }

        private void ClearDeckSnow()
        {
            foreach (DeckPatch p in m_DeckSnow.Values)
                Destroy(p);
            m_DeckSnow.Clear();
            m_DeckWaiting = 0;
        }

        private void Destroy(DeckPatch p)
        {
            if (p.Work != null)
                m_DeckWaiting--;   // a mesh still on its worker is dropped with the task
            p.Work = null;
            if (p.Go != null)
                UnityEngine.Object.Destroy(p.Go);
            if (p.Mesh != null)
                UnityEngine.Object.Destroy(p.Mesh);
        }

        private void ShowDeckSnow(bool show)
        {
            foreach (DeckPatch p in m_DeckSnow.Values)
                if (p.Go != null)
                    p.Go.SetActive(show);
        }

        private static void PlaceDeckSnow(DeckPatch p)
        {
            if (p.Go != null)
                p.Go.transform.position = new Vector3(0f, (p.Share - 1f) * (p.TopM + DeckSnowRules.HideM), 0f);
        }

        /// <summary>One patch a frame that is laid and that the slide has reached.</summary>
        private void StandDeckSnow()
        {
            if (m_DeckWaiting == 0)
                return;
            foreach (KeyValuePair<Entity, DeckPatch> kv in m_DeckSnow)
            {
                DeckPatch p = kv.Value;
                if (p.Work == null || !p.Work.IsCompleted || !SkiHazardSystem.FrontAt(p.Trail, p.AlongM, p.LengthM))
                    continue;
                if (!MaterialsReady())
                    return;
                DeckSnowMesh m = p.Work.Result;   // a failed task throws here: the update's own catch reports it
                p.Work = null;
                m_DeckWaiting--;
                if (m == null)
                    continue;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                string id = SkiLog.Ent(kv.Key);
                p.Mesh = new Mesh { name = "SkiDeckSnow " + id };   // at most SlideVertexCap vertices: 16-bit indices
                p.Mesh.SetVertices(Array.ConvertAll(m.Pos, v => (Vector3)v));
                p.Mesh.SetNormals(Array.ConvertAll(m.Normal, v => (Vector3)v));
                p.Mesh.SetUVs(0, Array.ConvertAll(m.Uv, v => (Vector2)v));
                p.Mesh.SetTriangles(m.Tri, 0);   // the bounds too
                p.Mesh.RecalculateTangents();
                p.TopM = m.TopM;
                p.Go = NewPart("SkiDeckSnow " + id);
                p.Go.GetComponent<MeshFilter>().sharedMesh = p.Mesh;
                MeshRenderer mr = p.Go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = m_ReliefMaterials[p.Dirty ? 1 : 0];
                mr.shadowCastingMode = ShadowCastingMode.Off;   // too thin for a shadow
                p.Go.SetActive(m_Visible);
                PlaceDeckSnow(p);
                Mod.Log.Info($"{Tag} [deck] snow on bridge edge {id}: {m.LengthM:F0} m of deck, {m.Pos.Length} vertices, up to {m.TopM:F2} m deep, {SkiFrameCost.Ms(t0):F1} ms");
                return;
            }
        }
    }
}
