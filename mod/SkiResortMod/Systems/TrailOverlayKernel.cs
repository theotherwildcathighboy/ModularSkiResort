// The trail tool overlay's draw calls as data, pure: one call of OverlayRenderSystem.Buffer as a struct (TrailOverlayCmd), the built
// trails' thinned spine and walls as flat arrays (TrailOverlayFlat), and the loop that turns them into lines (DrawBuilt).
// The trail tool's Burst job (TrailOverlayBurst) runs DrawBuilt over NativeArray copies of the flat arrays, then replays the calls the
// main thread queued for the rest of the overlay. So every line keeps the order the main thread drew it in: built trails first, then the
// junctions, bowls, pending pieces, the stroke and the handles on top. A Burst job pays about a tenth of the 1.65 us a line costs under Mono.
// Dependencies: Unity.Mathematics only (no Collections, no UnityEngine, no Game): the job's NativeArrays reach DrawBuilt through
// ITrailOverlayData, the Buffer through ITrailOverlaySink.
// Test host: tests/TrailBatch (OverlayThin.cs, TB-OV7: DrawBuilt's lines equal the managed built-trail loop's on the bench shapes).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One overlay draw call (the arguments of Buffer.DrawLine, DrawDashedLine or DrawCircle). Colors are the UnityEngine.Color
    /// fields r, g, b, a as x, y, z, w (copied bit for bit).</summary>
    public struct TrailOverlayCmd
    {
        public const byte Line = 0, Dashed = 1, Circle = 2;

        public byte Kind;
        /// <summary>OverlayRenderSystem.StyleFlags as int (Projected = 2).</summary>
        public int Style;
        public float4 Outline, Fill;
        public float OutlineWidth;
        /// <summary>The line's ends; a circle's center in A.</summary>
        public float3 A, B;
        /// <summary>The line's width; a circle's diameter.</summary>
        public float Width;
        /// <summary>The line's roundness (the dashed overload without it passes 0, 0); a circle's direction.</summary>
        public float2 Round;
        public float Dash, Gap;
    }

    /// <summary>One built trail in the flat arrays: the first index and count of its spine, left wall and right wall points.</summary>
    public struct TrailOverlayRange
    {
        public int Spine, SpineCount, Left, LeftCount, Right, RightCount;

        /// <summary>The lines this trail draws (spine, left, right).</summary>
        public int Lines => math.max(0, SpineCount - 1) + math.max(0, LeftCount - 1) + math.max(0, RightCount - 1);
    }

    /// <summary>The flat built-trail arrays DrawBuilt reads (NativeArrays in the job, lists in the test host and the flat builder).</summary>
    public interface ITrailOverlayData
    {
        int Trails { get; }
        TrailOverlayRange Range(int trail);
        float3 Point(int index);
        /// <summary>The color of the spine line that ends at spine point <paramref name="index"/> (unused on walls and on a spine's first point).</summary>
        float4 Color(int index);
    }

    /// <summary>Where DrawBuilt and the replay send each call (the overlay buffer in the game, a list in the test host).</summary>
    public interface ITrailOverlaySink
    {
        void Draw(in TrailOverlayCmd c);
    }

    /// <summary>The built trails' overlay polylines, flat: per trail its spine, left wall and right wall points one after another, and the
    /// spine colors at the same indices. Rebuilt with the ground positions (the tool's BuildDrawn); its lists are reused.</summary>
    public sealed class TrailOverlayFlat : ITrailOverlayData
    {
        public readonly List<float3> Points = new List<float3>();
        public readonly List<float4> Colors = new List<float4>();
        public readonly List<TrailOverlayRange> Ranges = new List<TrailOverlayRange>();

        /// <summary>The lines of every trail (DrawBuilt draws this minus a skipped trail's).</summary>
        public int Lines { get; private set; }

        public int Trails => Ranges.Count;
        public TrailOverlayRange Range(int trail) => Ranges[trail];
        public float3 Point(int index) => Points[index];
        public float4 Color(int index) => Colors[index];

        public void Clear()
        {
            Points.Clear();
            Colors.Clear();
            Ranges.Clear();
            Lines = 0;
        }

        /// <summary>One trail: its thinned spine with the color of the line into each point, and its thinned walls.</summary>
        public void Add(float3[] spine, float4[] spineColors, float3[] left, float3[] right)
        {
            var r = new TrailOverlayRange { Spine = Points.Count, SpineCount = spine.Length };
            for (int i = 0; i < spine.Length; i++)
            {
                Points.Add(spine[i]);
                Colors.Add(spineColors[i]);
            }
            r.Left = Points.Count;
            r.LeftCount = left.Length;
            Append(left);
            r.Right = Points.Count;
            r.RightCount = right.Length;
            Append(right);
            Ranges.Add(r);
            Lines += r.Lines;
        }

        private void Append(float3[] pts)
        {
            for (int i = 0; i < pts.Length; i++)
            {
                Points.Add(pts[i]);
                Colors.Add(default);
            }
        }
    }

    public static class TrailOverlayKernel
    {
        /// <summary>OverlayRenderSystem.StyleFlags.Projected: the line drapes on the terrain.</summary>
        public const int Projected = 2;

        /// <summary>The built trails' line widths (TrailOverlayRules.SpineWidthM / WallWidthM) and the hovered trail's.</summary>
        public const float HoverSpineWidthM = 3.5f, HoverWallWidthM = 1.4f;

        /// <summary>The walls: white, and a warm red on the hovered trail.</summary>
        public static float4 Edge => new float4(1f, 1f, 1f, 0.45f);
        public static float4 EdgeHover => new float4(1f, 0.35f, 0.25f, 0.95f);

        /// <summary>Every built trail but <paramref name="skip"/> (the dragged one: its preview stands for it), in order: the spine in its
        /// grade-band colors, then the left and the right wall, round caps; <paramref name="hover"/> wider, with red walls. The spine and the
        /// walls never overlap (at the 6 m minimum width a hovered wall reaches in to 2.3 m from the center, a hovered spine out to 1.75 m),
        /// so their order shows nothing. Returns the lines drawn.</summary>
        public static int DrawBuilt<TData, TSink>(ref TData d, ref TSink sink, int hover, int skip)
            where TData : ITrailOverlayData where TSink : ITrailOverlaySink
        {
            int lines = 0;
            var c = new TrailOverlayCmd { Kind = TrailOverlayCmd.Line, Style = Projected, Round = new float2(1f, 1f) };
            int n = d.Trails;
            for (int t = 0; t < n; t++)
            {
                if (t == skip)
                    continue;
                bool h = t == hover;
                TrailOverlayRange r = d.Range(t);
                c.Width = h ? HoverSpineWidthM : TrailOverlayRules.SpineWidthM;
                for (int i = 1; i < r.SpineCount; i++)
                {
                    c.Outline = c.Fill = d.Color(r.Spine + i);
                    c.A = d.Point(r.Spine + i - 1);
                    c.B = d.Point(r.Spine + i);
                    sink.Draw(in c);
                }
                c.Outline = c.Fill = h ? EdgeHover : Edge;
                c.Width = h ? HoverWallWidthM : TrailOverlayRules.WallWidthM;
                for (int i = 1; i < r.LeftCount; i++)
                {
                    c.A = d.Point(r.Left + i - 1);
                    c.B = d.Point(r.Left + i);
                    sink.Draw(in c);
                }
                for (int i = 1; i < r.RightCount; i++)
                {
                    c.A = d.Point(r.Right + i - 1);
                    c.B = d.Point(r.Right + i);
                    sink.Draw(in c);
                }
                lines += r.Lines;
            }
            return lines;
        }
    }
}
