// The conversion preview on the map: while the conversion card is open in the Offer or Saving
// phase, every planned trail is drawn as its two edges and its center line, projected on the terrain, and every run that cannot convert
// as its outline. Colors: a corridor green, a network's trails blue, a bowl violet (its old outline, the cells it becomes), a lost run red.
// Read-only: it draws from TrailConvertSystem.Plans and changes nothing. Buffer use is the main-thread pattern of
// LiftTowerPlanOverlaySystem (GetBuffer(out deps), deps.Complete()). Mod.cs: UpdateBefore<TrailConvertOverlaySystem, OverlayRenderSystem>
// (Rendering), so the renderer reads the lines this frame.
// While the piste map shows and draws the planned runs as their trails (SkiPisteMapSystem.DrawsPlanOf: the 1.1 outline in the band color),
// the corridors and networks are left to it: two overlays on one run read as one wide neon-green outline. Bowls and lost runs still draw here.

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Rendering;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailConvertOverlaySystem : GameSystemBase
    {
        private const float EdgeWidthM = 1.5f;
        private const float CenterWidthM = 0.8f;
        private static readonly UnityEngine.Color Corridor = new UnityEngine.Color(0.3f, 0.85f, 0.4f, 0.9f);
        private static readonly UnityEngine.Color Network = new UnityEngine.Color(0.35f, 0.65f, 1f, 0.9f);
        private static readonly UnityEngine.Color Bowl = new UnityEngine.Color(0.7f, 0.45f, 1f, 0.9f);
        private static readonly UnityEngine.Color Lost = new UnityEngine.Color(0.95f, 0.25f, 0.2f, 0.95f);

        private TrailConvertSystem m_Convert;
        private SkiPisteMapSystem m_PisteMap;
        private OverlayRenderSystem m_Overlay;
        private bool m_Disabled;
        private ErrorLatch m_Error;

        /// <summary>One cached line segment of the preview.</summary>
        private struct Seg
        {
            public float2 A, B;
            public UnityEngine.Color C;
            public float W;
        }

        // The cache: per planned area its segments, built at a PlansRevision move (int.MinValue: not built this load)
        private readonly Dictionary<Entity, List<Seg>> m_Cache = new Dictionary<Entity, List<Seg>>();
        private readonly Stack<List<Seg>> m_SpareLists = new Stack<List<Seg>>();
        private int m_CacheRevision = int.MinValue;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Convert = World.GetOrCreateSystemManaged<TrailConvertSystem>();
            m_PisteMap = World.GetOrCreateSystemManaged<SkiPisteMapSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            Mod.Log.Info($"{nameof(TrailConvertOverlaySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            ClearCache();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailConvertOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Convert.ShowOverlay)
                return;
            try
            {
                int revision = m_Convert.PlansRevision;
                if (revision != m_CacheRevision)
                    BuildCache(revision);
                OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
                deps.Complete();
                foreach (KeyValuePair<Entity, List<Seg>> kv in m_Cache)
                {
                    if (m_PisteMap.DrawsPlanOf(kv.Key))
                        continue;   // the piste map draws it as its trails
                    List<Seg> segs = kv.Value;
                    for (int i = 0; i < segs.Count; i++)
                    {
                        Seg g = segs[i];
                        // Projected: drawn on the terrain whatever the y (OverlayRenderSystem.StyleFlags.Projected)
                        buffer.DrawLine(g.C, g.C, 0f, OverlayRenderSystem.StyleFlags.Projected,
                            new Line3.Segment(new float3(g.A.x, 0f, g.A.y), new float3(g.B.x, 0f, g.B.y)), g.W, new float2(1f, 1f));
                    }
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(TrailConvertOverlaySystem), ": the conversion preview is off until the next load (the card still " +
                                                                "works). Please report this stack", e);
            }
        }

        private void ClearCache()
        {
            foreach (List<Seg> l in m_Cache.Values)
            {
                l.Clear();
                m_SpareLists.Push(l);
            }
            m_Cache.Clear();
            m_CacheRevision = int.MinValue;
        }

        /// <summary>Rebuilds the segment cache from the plans (once per PlansRevision move).</summary>
        private void BuildCache(int revision)
        {
            ClearCache();
            foreach (KeyValuePair<Entity, ConvertPlan> kv in m_Convert.Plans)
            {
                List<Seg> segs = m_SpareLists.Count > 0 ? m_SpareLists.Pop() : new List<Seg>(64);
                Draw(segs, kv.Value, m_Convert.OldRingOf(kv.Key));
                m_Cache[kv.Key] = segs;
            }
            m_CacheRevision = revision;
        }

        private static void Draw(List<Seg> buffer, ConvertPlan plan, float2[] oldRing)
        {
            if (plan.Class == ConvertClass.Lost || plan.Class == ConvertClass.Bowl)
            {
                if (oldRing != null)
                    Ring(buffer, oldRing, plan.Class == ConvertClass.Lost ? Lost : Bowl, EdgeWidthM);
                return;
            }
            UnityEngine.Color c = plan.Class == ConvertClass.Network ? Network : Corridor;
            foreach (ConvertTrail t in plan.Trails)
            {
                TrailShape s = t.Shape;
                if (s == null || s.Count < 2)
                    continue;
                float2[] left = new float2[s.Count], right = new float2[s.Count];
                for (int i = 0; i < s.Count; i++)
                {
                    float2 tg = s.Pos[math.min(s.Count - 1, i + 1)] - s.Pos[math.max(0, i - 1)];
                    float l = math.length(tg);
                    tg = l > 1e-4f ? tg / l : new float2(1f, 0f);
                    float2 n = new float2(-tg.y, tg.x) * (0.5f * s.Width[i]);
                    left[i] = s.Pos[i] + n;
                    right[i] = s.Pos[i] - n;
                }
                Line(buffer, left, c, EdgeWidthM, false);
                Line(buffer, right, c, EdgeWidthM, false);
                Line(buffer, s.Pos, c, CenterWidthM, false);
                Segment(buffer, left[0], right[0], c, EdgeWidthM);
                Segment(buffer, left[s.Count - 1], right[s.Count - 1], c, EdgeWidthM);
            }
        }

        private static void Ring(List<Seg> buffer, float2[] ring, UnityEngine.Color c, float w) => Line(buffer, ring, c, w, true);

        private static void Line(List<Seg> buffer, float2[] pts, UnityEngine.Color c, float w, bool closed)
        {
            int n = pts.Length;
            for (int i = 0; i + 1 < n; i++)
                Segment(buffer, pts[i], pts[i + 1], c, w);
            if (closed && n > 2)
                Segment(buffer, pts[n - 1], pts[0], c, w);
        }

        private static void Segment(List<Seg> buffer, float2 a, float2 b, UnityEngine.Color c, float w)
        {
            if (math.distancesq(a, b) < 1e-4f)
                return;
            buffer.Add(new Seg { A = a, B = b, C = c, W = w });
        }
    }
}
