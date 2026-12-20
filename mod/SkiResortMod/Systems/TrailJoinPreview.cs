// The overlay of the joins a build will make (TrailSystem.JoinsOnto): each joined trail's bent stretch in the build preview's tint, as
// the trail tool's pending pieces draw, and a ring where the end lands. The trail tool and the cat track tool draw it before Enter: the trail
// tool queues it for its draw job (TrailOverlayQueue), the cat track tool writes the buffer (OverlayBufferDraw).

using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class TrailJoinPreview
    {
        /// <summary>How far past the bend (m) the stretch is drawn, so the joined end reads as part of its trail.</summary>
        private const float ExtraM = 20f;

        /// <summary>Every join's bent stretch: a translucent corridor, dashed walls and a ring of the end's width where it lands.</summary>
        internal static void Draw<T>(T buffer, ref TerrainHeightData hd, IReadOnlyList<TrailSystem.EndJoin> joins, UnityEngine.Color c) where T : IOverlayDraw
        {
            if (joins == null)
                return;
            var fill = new UnityEngine.Color(c.r, c.g, c.b, 0.22f);
            var wall = new UnityEngine.Color(c.r, c.g, c.b, 0.95f);
            foreach (TrailSystem.EndJoin j in joins)
            {
                TrailShape s = j.Shape;
                if (s == null || s.Count < 2 || j.Base == null || j.Base.Count < 2)
                    continue;
                if (j.AtStart || j.Both)
                    DrawEnd(buffer, ref hd, s, j.Base, true, fill, wall);
                if (!j.AtStart || j.Both)
                    DrawEnd(buffer, ref hd, s, j.Base, false, fill, wall);
            }
        }

        /// <summary>One joined end: its bent stretch (the bend and ExtraM past it) and the ring where it lands.</summary>
        private static void DrawEnd<T>(T buffer, ref TerrainHeightData hd, TrailShape s, TrailShape before, bool atStart,
                                       UnityEngine.Color fill, UnityEngine.Color wall) where T : IOverlayDraw
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            float[] arc = TrailRules.Arc(s.Pos);
            float total = arc[s.Count - 1];
            float2 moved = atStart ? s.Pos[0] - before.Pos[0] : s.Pos[s.Count - 1] - before.Pos[before.Count - 1];
            float reach = TrailEditRules.BendLengthM(math.length(moved), total) + ExtraM;
            for (int i = 1; i < s.Count; i++)
            {
                float from = atStart ? arc[i - 1] : total - arc[i];
                if (from > reach)
                    continue;
                float3 p0 = RunAreaEmit.Ground(ref hd, s.Pos[i - 1]);
                float3 p1 = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                float2 tan = SpineMath.Tangent(s.Pos[i - 1], s.Pos[i]);
                buffer.DrawLine(fill, fill, 0f, projected, new Line3.Segment(p0, p1), 0.5f * (s.Width[i - 1] + s.Width[i]), new float2(0f, 0f));
                buffer.DrawLine(wall, wall, 0f, projected, new Line3.Segment(p0, p1), 2f, new float2(1f, 1f));
                for (int side = -1; side <= 1; side += 2)
                {
                    float3 w0 = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i - 1], tan, side * s.Width[i - 1] * 0.5f));
                    float3 w1 = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, side * s.Width[i] * 0.5f));
                    buffer.DrawDashedLine(wall, wall, 0f, projected, new Line3.Segment(w0, w1), 1.2f, 3f, 2f, new float2(1f, 1f));
                }
            }
            int k = atStart ? 0 : s.Count - 1;
            buffer.DrawCircle(wall, fill, 1.5f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, s.Pos[k]), math.max(8f, s.Width[k]));
        }
    }
}
