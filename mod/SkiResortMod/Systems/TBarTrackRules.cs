// The white track that a T-bar's riders are pulled up on: its grid in plan, the lift of each vertex over the terrain, and which rows show.
// TBarTrackSystem puts it on the terrain and draws it. The track follows the up rope, so its middle lies under the riders. Along the skis
// it shows packed snow, beside them groomed snow. Where a trail draws its own snow there is no track, and in a thaw it breaks into patches.
// Pure file (Unity.Mathematics and TBarRules only). Tests: tests/LiftBatch/TBarTests.cs (TB-33). Engine notes: EngineNotes/TBarTrackSystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One laid track: a vertex's place in plan, its lift over the terrain, its texture place and tangent, and two triangle lists.</summary>
    internal sealed class TBarTrackPlan
    {
        public float2[] Xz;
        public float[] Lift;
        public float2[] Uv;
        public float4[] Tangent;
        public int[] Snow, Grooves;
        public int Rows, Pieces;
    }

    internal static class TBarTrackRules
    {
        /// <summary>Meters between two rows: at 2 m the terrain comes through at a bend of the ground.</summary>
        public const float RowStepM = 1f;
        /// <summary>The track starts this far before the load point. Past the place where the riders let go it goes on for the flare, to the
        /// outside of the line.</summary>
        public const float BeforeLoadM = 1f, FlareLengthM = 3f, FlareWidthM = 1.4f;
        /// <summary>Every edge folds down this far under the terrain.</summary>
        public const float SkirtM = 0.25f;
        /// <summary>Half the width of a groove, and the length of the patches in a thaw, m.</summary>
        public const float GrooveHalfM = 0.17f, PatchM = 5f;

        /// <summary>The columns, m from the line's axis. Quads 2 and 4 are the grooves under the two riders.</summary>
        private static readonly float[] s_Out =
        {
            TBarRules.TrackInnerM, 0.80f, TBarRules.HalfGaugeM - SideM - GrooveHalfM, TBarRules.HalfGaugeM - SideM + GrooveHalfM,
            TBarRules.HalfGaugeM + SideM - GrooveHalfM, TBarRules.HalfGaugeM + SideM + GrooveHalfM, 2.30f, TBarRules.TrackOuterM,
        };
        private const float SideM = 0.30f;   // a rider's place beside the stick (LiftBatch TB-33: the riders' seats)
        public static int Columns => s_Out.Length;

        /// <summary>A groove lies between column <paramref name="c"/> and the next one.</summary>
        public static bool Groove(int c) => c == 2 || c == 4;

        /// <summary>Row <paramref name="row"/> is drawn while <paramref name="share"/> of the snow is left: all at 1, none at 0, patches of
        /// about PatchM between.</summary>
        public static bool Shows(int row, uint seed, float share)
        {
            if (!(share > 0f))
                return false;
            if (share >= 1f)
                return true;
            float at = row * RowStepM / PatchM;
            int i = (int)math.floor(at);
            return math.lerp(Hash(i, seed), Hash(i + 1, seed), math.smoothstep(0f, 1f, at - i)) < share;
        }

        private static float Hash(int i, uint seed) => (math.hash(new uint2((uint)i, seed)) & 0xffff) / 65536f;

        /// <summary>The track under the rope points <paramref name="at"/> (RowStepM apart, uphill) with the travel directions
        /// <paramref name="dir"/> (level, length 1). A row that is not in <paramref name="drawn"/> is left out, and each piece gets a skirt all
        /// around. Null when nothing is drawn.</summary>
        public static TBarTrackPlan Lay(IReadOnlyList<float2> at, IReadOnlyList<float2> dir, IReadOnlyList<bool> drawn, float tileM)
        {
            int rows = math.min(at.Count, math.min(dir.Count, drawn.Count)), w = Columns + 2;
            var xz = new List<float2>();
            var lift = new List<float>();
            var uv = new List<float2>();
            var tangent = new List<float4>();
            var snow = new List<int>();
            var grooves = new List<int>();
            int pieces = 0, laid = 0;
            void Row(int r, bool end, bool skirt)
            {
                float2 right = new float2(dir[r].y, -dir[r].x);
                float flare = FlareWidthM * math.smoothstep(0f, 1f, 1f - (rows - 1 - r) * RowStepM / FlareLengthM);
                for (int c = -1; c <= Columns; c++)
                {
                    int column = math.clamp(c, 0, Columns - 1);
                    float outM = s_Out[column] + (column == Columns - 1 ? flare : 0f);
                    xz.Add(at[r] + right * (outM - TBarRules.HalfGaugeM));
                    lift.Add(skirt || c != column ? -SkirtM : end ? TBarRules.TrackEdgeLiftM : TBarRules.TrackLift(s_Out[column]));
                    uv.Add(new float2(outM, r * RowStepM) / tileM);
                    tangent.Add(new float4(right.x, 0f, right.y, -1f));
                }
            }
            for (int first = 0; first < rows; first++)
            {
                if (!drawn[first])
                    continue;
                int last = first;
                while (last + 1 < rows && drawn[last + 1])
                    last++;
                if (last > first)
                {
                    int start = xz.Count;
                    Row(first, true, true);
                    for (int r = first; r <= last; r++)
                        Row(r, r == first || r == last, false);
                    Row(last, true, true);
                    for (int a = start; a + w < xz.Count; a += w)
                        for (int c = 0; c + 1 < w; c++)
                            (Groove(c - 1) ? grooves : snow).AddRange(new[] { a + c, a + c + w, a + c + 1, a + c + 1, a + c + w, a + c + w + 1 });
                    pieces++;
                    laid += last - first + 1;
                }
                first = last;
            }
            return pieces == 0 ? null : new TBarTrackPlan
            {
                Xz = xz.ToArray(), Lift = lift.ToArray(), Uv = uv.ToArray(), Tangent = tangent.ToArray(), Snow = snow.ToArray(), Grooves = grooves.ToArray(),
                Rows = laid, Pieces = pieces,
            };
        }
    }
}
