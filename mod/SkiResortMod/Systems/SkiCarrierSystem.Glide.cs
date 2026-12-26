// SkiCarrierSystem.Glide - the glide in from the unload point and the top transfer are straight lines in plan over whatever ground
// lies between (up to GlideMaxM, 150 m). Only a short one over gentle ground reads as skiing (SkiCarrierRules.GlideVisible: chord at
// most 30 m, no step steeper than 0.45 down or 0.12 up). Otherwise the rider is skied hidden: body, skis and poles Unspawned (with
// BatchesUpdated, the vanilla hide), shown again when it reaches its spine (ShowGlided); a transfer stays hidden to the line, where
// the rider system lays it out (TakeIntoLine) or a release shows it (ReleaseWrites removes Unspawned). The top pick prefers routes whose
// glide reads (GlideFactors: GlideHiddenWeight).
// Unspawned is saved: an adopted run skier is shown (AdoptOne), an adopted transfer is judged again (AdoptTransfer).

using Game.Common;
using Game.Objects;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private int m_GlideShown, m_GlideHidden, m_XferShown, m_XferHidden, m_GlideDemoted, m_GlideUnhidden;
        private readonly int[] m_GlideHiddenBy = new int[4];   // the hidden glides by GlideHide

        /// <summary>The glide from <paramref name="from"/> to <paramref name="to"/> reads as skiing (SkiCarrierRules.GlideVisible over
        /// the terrain sampled every GlideGradeStepM). Without terrain heights: by its length alone.</summary>
        private bool GlideReads(float2 from, float2 to) => GlideHiddenBy(from, to) == GlideHide.None;

        private GlideHide GlideHiddenBy(float2 from, float2 to)
        {
            float chord = math.distance(from, to);
            if (!(chord <= SkiCarrierRules.GlideVisibleMaxM))
                return GlideHide.Long;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return GlideHide.None;
            int n = SkiCarrierRules.GlideSamples(chord);
            float step = chord / (n - 1), drop = 0f, rise = 0f;
            float prev = TerrainUtils.SampleHeight(ref heights, new float3(from.x, 0f, from.y));
            for (int k = 1; k < n; k++)
            {
                float2 p = math.lerp(from, to, (float)k / (n - 1));
                float h = TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y));
                SkiCarrierRules.FoldGrade(prev, h, step, ref drop, ref rise);
                prev = h;
            }
            return SkiCarrierRules.GlideHiddenBy(chord, drop, rise);
        }

        /// <summary>The top pick's weights (m_RouteWeights parallel to <paramref name="list"/>, m_XferWeights to m_XferBase) times
        /// GlideHiddenWeight where the glide from <paramref name="from"/> would be skied hidden.</summary>
        private void GlideFactors(float2 from, System.Collections.Generic.List<Candidate> list)
        {
            for (int i = 0; i < list.Count && i < m_RouteWeights.Count; i++)
            {
                list[i].Spine.U.Sample(list[i].SEntry, out float2 entry, out _, out _);
                if (!GlideReads(from, entry))
                {
                    m_RouteWeights[i] *= SkiCarrierRules.GlideHiddenWeight;
                    m_GlideDemoted++;
                }
            }
            for (int i = 0; i < m_XferBase.Count && i < m_XferWeights.Count; i++)
                if (!GlideReads(from, m_Riders.LineGateOf(m_XferBase[i]).xz))
                {
                    m_XferWeights[i] *= SkiCarrierRules.GlideHiddenWeight;
                    m_GlideDemoted++;
                }
        }

        /// <summary>A new carrier's glide (to its spine entry) or transfer (to the line gate): hidden when it does not read, shown when it
        /// does (a stray saved Unspawned too).</summary>
        private void NoteGlide(ref CarrierState c, float2 from, float2 to, bool transfer)
        {
            GlideHide why = GlideHiddenBy(from, to);
            bool reads = why == GlideHide.None;
            c.Hidden = reads ? (byte)0 : (byte)1;
            SetRiderHidden(c, !reads);
            if (transfer)
            {
                if (reads) m_XferShown++; else m_XferHidden++;
            }
            else if (reads)
                m_GlideShown++;
            else
            {
                m_GlideHidden++;
                m_GlideHiddenBy[(int)why]++;
            }
        }

        /// <summary>Every frame before the job: a hidden skier on its spine (no transfer) is shown again.</summary>
        private void ShowGlided()
        {
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Hidden == 0 || c.Phase == PhaseTransfer || c.Phase == PhaseWalk || c.Slice < 0 || c.S < c.Path.SStart)
                    continue;
                c.Hidden = 0;
                m_States[i] = c;
                m_GlideUnhidden++;
                SetRiderHidden(c, false);
            }
        }

        private void SetRiderHidden(in CarrierState c, bool hide)
        {
            SetHidden(c.Body, hide);
            SetHidden(c.Gear, hide);
            SetHidden(c.Poles, hide);
        }

        /// <summary>Unspawned on or off (with BatchesUpdated, so the renderer re-culls), only when it changes.</summary>
        private void SetHidden(Entity e, bool hide)
        {
            if (e == Entity.Null || !Live(e))
                return;
            EntityManager em = EntityManager;
            if (em.HasComponent<Unspawned>(e) == hide)
                return;
            if (hide)
                em.AddComponent<Unspawned>(e);
            else
                em.RemoveComponent<Unspawned>(e);
            em.AddComponent<BatchesUpdated>(e);
        }

        /// <summary>The summary line's glide part.</summary>
        private string GlideSummary() =>
            $"glides shown {m_GlideShown} / hidden {m_GlideHidden} ({m_GlideHiddenBy[(int)GlideHide.Long]} too long, " +
            $"{m_GlideHiddenBy[(int)GlideHide.Steep]} too steep, {m_GlideHiddenBy[(int)GlideHide.Uphill]} uphill; shown at the spine {m_GlideUnhidden}), transfers shown {m_XferShown} / " +
            $"hidden {m_XferHidden}, routes demoted for a hidden glide {m_GlideDemoted}";
    }
}
