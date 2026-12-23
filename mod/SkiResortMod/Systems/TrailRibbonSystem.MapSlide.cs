// The bed, the crown and the pile of an avalanche outside the ski areas: the relief of a trail's slide (TrailRibbonSystem.Slide.cs), on a
// path without a trail. The hazard system hands the look over once (LayMapSlide) and takes it away once (DropMapSlide). The relief is laid
// on a worker, draped by jobs and built in the same one-stage-a-frame queue as every slide's, so a trail's build waits for it and not the
// other way round. While one is drawn: its stage and its pile's share per frame, a few numbers.

using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Simulation;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem
    {
        private sealed class MapSlide
        {
            public readonly Ribbon R = new Ribbon();   // only its Parts and PileShare
            public SlideLook Look;
            public uint Start;
            public float Pace;
            public int Until, Key;                     // Key: of the stage that is built or being built (SlideLook.Key)
            public Task<LaidOut> Work;
            public ReliefBuild Build;                  // draped, waiting for its jobs
        }

        private readonly Dictionary<Entity, MapSlide> m_MapSlides = new Dictionary<Entity, MapSlide>();

        /// <summary>Draws a slide until DropMapSlide. <paramref name="start"/>, <paramref name="pace"/>: its motion's clock;
        /// <paramref name="until"/>: the frame its debris is gone (the pile sinks before).</summary>
        internal void LayMapSlide(Entity key, in SlideLook look, uint start, float pace, int until)
        {
            if (!m_Game || m_Disabled)
                return;
            DropMapSlide(key);
            m_MapSlides[key] = new MapSlide { Look = look, Start = start, Pace = pace, Until = until };
        }

        internal void DropMapSlide(Entity key)
        {
            if (!m_MapSlides.TryGetValue(key, out MapSlide s))
                return;
            m_MapSlides.Remove(key);
            m_SlideRibbons.Remove(key);
            s.Build?.Dispose();
            DestroyParts(s.R);   // a relief in flight ends at its next stage (IsLiveSlide)
        }

        private void ClearMapSlides()
        {
            foreach (Entity key in new List<Entity>(m_MapSlides.Keys))
                DropMapSlide(key);
        }

        /// <summary>The trail's ribbon, or the map slide's, that this relief was laid for still stands.</summary>
        private bool IsLiveSlide(Entity e, Ribbon built) =>
            m_MapSlides.TryGetValue(e, out MapSlide s) ? s.R == built : e.Index >= 0 && m_Trails.IsLiveTrail(e) && m_Ribbons.TryGetValue(e, out Ribbon r) && r == built;

        /// <summary>The stage and the pile of each map slide now. A new stage (the whole bed after the start zone) is laid on a worker. Returns
        /// true when it used this frame's build stage. <paramref name="free"/>: no other stage ran in this frame.</summary>
        private bool StepMapSlides(bool free)
        {
            if (m_MapSlides.Count == 0)
                return false;
            uint now = m_Simulation.frameIndex;
            bool used = false;
            foreach (KeyValuePair<Entity, MapSlide> kv in m_MapSlides)
            {
                MapSlide s = kv.Value;
                SlideLook look = s.Look;
                SkiHazardSystem.StageMapSlide(ref look, s.Start, s.Pace, s.Until, now, out s.R.PileShare);
                bool building = s.Work != null || s.Build != null || (m_Relief != null && m_Relief.R == s.R);
                if (!building && s.Key != look.Key())
                {
                    s.Key = look.Key();
                    SlideLook lay = look;
                    s.Work = Task.Run(() =>
                    {
                        var lo = new LaidOut();
                        LayRelief(lo, lay.Shape, lay, lay.Seed);
                        return lo;
                    });
                }
                if (!free || used)
                    continue;
                if (s.Work != null && s.Work.IsCompleted)
                {
                    used = true;
                    if (!MaterialsReady())
                        continue;
                    TerrainHeightData hd = m_Terrain.GetHeightData();
                    if (!hd.isCreated)
                        continue;
                    LaidOut lo = s.Work.Result;   // a failed task throws here: the update's own catch reports it
                    s.Work = null;
                    JobHandle readers = default;
                    s.Build = ScheduleRelief(new PendingBuild { Trail = kv.Key, R = s.R, Look = look, CrownSurface = TrailRibbonRules.SurfaceNatural }, lo, hd, ref readers);
                    if (s.Build != null)
                        m_Terrain.AddCPUHeightReader(readers);
                }
                else if (s.Build != null && s.Build.JobsDone && m_Relief == null && m_PendingMesh == null && (m_Pending == null || !m_Pending.Heights))
                {
                    m_Relief = s.Build;   // its stages run in the next frames (ReliefStage)
                    s.Build = null;
                    used = true;
                }
            }
            return used;
        }
    }
}
