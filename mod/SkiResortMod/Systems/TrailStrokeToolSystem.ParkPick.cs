// The trail tool's park pick: the hub dock's Park mode opens the tool without a trail. The tool then waits for a
// click on a groomed trail: the trail under the cursor draws highlighted (green when groomed, red when not), and a click on a groomed trail
// makes it the park target (ParkTarget), so the park mode (TrailStrokeToolSystem.Park.cs) runs on it. A click on any other trail sends
// the REFUSE_PARK_NOT_GROOMED notice (the same words as the hub row's refusal). The Trails view's Park chip and "Edit features" stay a
// second way in (ActivatePark). Bowls are skipped: a bowl is never a park. Nothing here writes an entity.

using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        /// <summary>The park mode waits for a click on a groomed trail (no ParkTarget yet).</summary>
        internal bool ParkPicking { get; private set; }

        /// <summary>The trail under the cursor while ParkPicking (Null: none), and whether it can be a park (groomed).</summary>
        internal Entity PickHover { get; private set; } = Entity.Null;
        internal bool PickHoverGroomed { get; private set; }

        /// <summary>Trails picked this load (dev / bridge).</summary>
        internal int ParkPicks;

        /// <summary>BeginParkPick on a tool not yet running: OnStartRunning restores the pick state after its Closed() (as m_ParkOnStart).</summary>
        private bool m_ParkPickOnStart;

        /// <summary>Opens the tool in park mode without a trail: the next click on a groomed trail picks it (the hub dock's Park mode).</summary>
        internal string BeginParkPick(string source)
        {
            SetAreaMode(false, source);
            SetCatTrackMode(false, source);
            string r = Activate(0f, source);
            if (!Active)
                return r;
            BuildReleasedNow("park mode");
            Closed();
            ParkPicking = true;
            m_ParkPickOnStart = true;
            Mod.Log.Info($"{Tag} [mode] terrain park features: pick a groomed trail ({source})");
            return r + ", park pick";
        }

        private void ParkPickClosed()
        {
            ParkPicking = false;
            m_ParkPickOnStart = false;
            PickHover = Entity.Null;
            PickHoverGroomed = false;
        }

        private void UpdateParkPick(bool pressed)
        {
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            byte kind = TrailRules.TrailUnknown;
            if (m_HasCursor)
            {
                IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
                for (int i = 0; i < trails.Count; i++)
                {
                    if (trails[i].Trail.m_Kind == TrailRules.TrailBowl)
                        continue;
                    if (TrailRules.Hits(trails[i].Shape, m_Cursor, HoverMarginM, out float d) && d < bestD)
                    {
                        bestD = d;
                        best = trails[i].Entity;
                        kind = trails[i].Trail.m_Kind;
                    }
                }
            }
            PickHover = best;
            PickHoverGroomed = best != Entity.Null && TerrainParkRules.ParkKind(kind);
            if (!pressed || best == Entity.Null)
                return;
            if (!PickHoverGroomed)
            {
                m_Trails.ToolNotice("REFUSE_PARK_NOT_GROOMED");
                Mod.Log.Info($"{Tag} [park] pick refused: {SkiLog.Ent(best)} is kind {kind}, not groomed");
                return;
            }
            ParkPickClosed();
            ParkTarget = best;
            m_ParkCtxVersion = -1;
            ParkPicks++;
            Mod.Log.Info($"{Tag} [mode] terrain park features on {SkiLog.Ent(best)} (picked on the map), pick {TerrainParkRules.Palette[ParkPick].Key}");
        }

        /// <summary>The trail under the cursor while picking: its spine and walls, green when it can be a park, red when not.</summary>
        private void DrawParkPick(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            if (PickHover == Entity.Null || !m_Trails.IsLiveTrail(PickHover))
                return;
            var c = PickHoverGroomed ? new UnityEngine.Color(0.3f, 0.95f, 0.4f, 0.95f) : new UnityEngine.Color(1f, 0.3f, 0.25f, 0.95f);
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            for (int t = 0; t < m_Drawn.Count; t++)
            {
                Drawn d = m_Drawn[t];
                if (d.Entity != PickHover)
                    continue;
                for (int i = 1; i < d.Left.Length; i++)   // the walls are thinned each on its own (BuildDrawn)
                    buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(d.Left[i - 1], d.Left[i]), 1.8f, round);
                for (int i = 1; i < d.Right.Length; i++)
                    buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(d.Right[i - 1], d.Right[i]), 1.8f, round);
                return;
            }
        }
    }
}
