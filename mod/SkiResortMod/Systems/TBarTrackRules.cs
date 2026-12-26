// The white track that a T-bar's riders are pulled up on: its grid in plan, the lift of each vertex over the terrain, which cells show, and
// the height of the snow under the riders. TBarTrackSystem puts it on the terrain and draws it. The track follows the up rope, so its middle
// lies under the riders. Along the skis it shows packed snow, beside them groomed snow. A cell where a trail draws its own snow is left out,
// and in a thaw the track breaks into patches. The vertices depend on the path only, the triangles on the cells that show.
// Pure file (Unity.Mathematics and TBarRules only). Tests: tests/LiftBatch/TBarTests.cs (TB-33). Engine notes: EngineNotes/TBarTrackSystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A laid track. The lists are filled again for each layout: per row the top vertices, then the same places under the
    /// terrain (the skirts' feet). Two triangle lists.</summary>
    internal sealed class TBarTrackPlan
    {
        public readonly List<float2> Xz = new List<float2>(), Uv = new List<float2>();
        public readonly List<float> Lift = new List<float>();
        public readonly List<float4> Tangent = new List<float4>();
        public readonly List<int> Snow = new List<int>(), Grooves = new List<int>();
    }

    internal static class TBarTrackRules
    {
        /// <summary>Meters between two rows: at 2 m the terrain comes through at a bend of the ground.</summary>
        public const float RowStepM = 1f;
        /// <summary>The track starts this far before the load point. Past the place where the riders let go it goes on for the flare, to the
        /// outside of the line.</summary>
        public const float BeforeLoadM = 1f, FlareLengthM = 3f, FlareWidthM = 1.4f;
        /// <summary>Where the first row lies on a TBarLane, m.</summary>
        public const float PathFromM = TBarRules.LoadEaseFromM - BeforeLoadM;
        /// <summary>An edge inside the track (a gap, a trail's own snow) folds down this far under the terrain.</summary>
        public const float SkirtM = 0.25f;
        /// <summary>The outline is soft: the snow runs out into the ground over FeatherM, on the side of the towers over FeatherInM (a pier reaches
        /// 0.48 m), and ends FeatherDropM under it. It wavers inward by up to RagOutM and RagInM, so it is no ruled line.</summary>
        public const float FeatherM = 0.5f, FeatherInM = 0.25f, FeatherDropM = 0.12f, RagOutM = 0.35f, RagInM = 0.25f;
        /// <summary>The albedo of the trail's groomed snow times this (linear) is the track's: groomed snow is the brightest on the hill, and a
        /// narrow strip of it beside vanilla's snow read as white paint. The hue goes a touch to blue, as thin snow does.</summary>
        public static readonly float3 Tint = new float3(0.89f, 0.905f, 0.925f);
        /// <summary>Half the width of a groove, and the length of the patches in a thaw, m.</summary>
        public const float GrooveHalfM = 0.17f, PatchM = 5f;

        private const float SideM = 0.30f;   // a rider's place beside the stick (LiftBatch TB-33: the riders' seats)

        /// <summary>The columns, m from the line's axis. Cells 2 and 4 are the grooves under the two riders.</summary>
        private static readonly float[] s_Out =
        {
            TBarRules.TrackInnerM, 0.80f, TBarRules.HalfGaugeM - SideM - GrooveHalfM, TBarRules.HalfGaugeM - SideM + GrooveHalfM,
            TBarRules.HalfGaugeM + SideM - GrooveHalfM, TBarRules.HalfGaugeM + SideM + GrooveHalfM, 2.30f, TBarRules.TrackOuterM,
        };
        public const int Columns = 8, Cells = Columns - 1;

        /// <summary>A groove lies between column <paramref name="c"/> and the next one.</summary>
        public static bool Groove(int c) => c == 2 || c == 4;

        /// <summary>The middle of cell <paramref name="c"/>, m to the right of the rope looking uphill.</summary>
        public static float CellRightM(int c) => 0.5f * (s_Out[c] + s_Out[c + 1]) - TBarRules.HalfGaugeM;

        /// <summary>The rows of the track on a lane whose top wheel is <paramref name="topM"/> from its start. 0 without a load point.</summary>
        public static int RowsOf(float topM) =>
            math.max(0, (int)math.floor((topM - TBarRules.LetGoM + FlareLengthM - PathFromM) / RowStepM) + 1);

        /// <summary>The cells between row <paramref name="row"/> and the next are drawn while <paramref name="share"/> of the snow is left: all
        /// at 1, none at 0, patches of about PatchM between.</summary>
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

        /// <summary>The waver of an edge at a row, 0 to 1: a wave of about RagWaveM with a ragged step from row to row.</summary>
        private static float Rag(int row, uint seed)
        {
            float at = row * RowStepM / RagWaveM;
            int i = (int)math.floor(at);
            return 0.6f * math.lerp(Hash(i, seed), Hash(i + 1, seed), math.smoothstep(0f, 1f, at - i)) + 0.4f * Hash(row, seed + 1u);
        }

        private const float RagWaveM = 4f;

        private static float Hash(int i, uint seed) => (math.hash(new uint2((uint)i, seed)) & 0xffff) / 65536f;

        /// <summary>The snow under the riders, m over the terrain, <paramref name="atM"/> meters past the first row: between the two nearest
        /// rows, 0 before the first and past the last.</summary>
        public static float LiftAlong<TList>(ref TList lifts, int first, int count, float atM) where TList : struct, ITBarReach
        {
            float k = atM / RowStepM;
            if (!(k >= 0f) || k > count - 1)
                return 0f;
            int i = (int)k, j = math.min(i + 1, count - 1);
            return math.lerp(lifts.Get(first + i), lifts.Get(first + j), k - i);
        }

        /// <summary>The vertices of a track under the rope points <paramref name="at"/> (RowStepM apart, uphill) with the travel directions
        /// <paramref name="dir"/> (level, length 1). Clears the plan.</summary>
        public static void Grid(TBarTrackPlan plan, List<float2> at, List<float2> dir, float tileM)
        {
            plan.Xz.Clear();
            plan.Uv.Clear();
            plan.Lift.Clear();
            plan.Tangent.Clear();
            int rows = math.min(at.Count, dir.Count);
            uint seed = rows > 0 ? math.hash(at[0]) : 0u;
            for (int r = 0; r < rows; r++)
            {
                float ragIn = RagInM * Rag(r, seed), ragOut = RagOutM * Rag(r, seed ^ 0x9e3779b9u);
                float2 right = new float2(dir[r].y, -dir[r].x);
                float flare = FlareWidthM * math.smoothstep(0f, 1f, 1f - (rows - 1 - r) * RowStepM / FlareLengthM);
                for (int v = 0; v < 2 * Columns; v++)
                {
                    int c = v % Columns;
                    // the columns beside the grooves waver half as much as the edge
                    float outM = s_Out[c] + (c == 0 ? ragIn : c == 1 ? 0.5f * ragIn : c == Columns - 2 ? -0.5f * ragOut : c == Columns - 1 ? flare - ragOut : 0f);
                    float along = 0f, lift = TBarRules.TrackLift(s_Out[c]);
                    if (v >= Columns)
                    {
                        outM += c == 0 ? -FeatherInM : c == Columns - 1 ? FeatherM : 0f;
                        along = r == 0 ? -FeatherM : r == rows - 1 ? FeatherM : 0f;
                        lift = c == 0 || c == Columns - 1 || along != 0f ? -FeatherDropM : -SkirtM;
                    }
                    plan.Xz.Add(at[r] + right * (outM - TBarRules.HalfGaugeM) + dir[r] * along);
                    plan.Lift.Add(lift);
                    plan.Uv.Add(new float2(outM, r * RowStepM + along) / tileM);
                    plan.Tangent.Add(new float4(right.x, 0f, right.y, -1f));
                }
            }
        }

        /// <summary>The triangles of the cells that show (<paramref name="drawn"/>, Cells per row but the last), and a skirt at every edge
        /// between a cell that shows and one that does not. The number of cells. Clears both lists.</summary>
        public static int Faces(TBarTrackPlan plan, int rows, List<bool> drawn)
        {
            plan.Snow.Clear();
            plan.Grooves.Clear();
            int cells = 0;
            for (int r = 0; r + 1 < rows; r++)
                for (int c = 0; c < Cells; c++)
                {
                    if (!drawn[r * Cells + c])
                        continue;
                    cells++;
                    List<int> tris = Groove(c) ? plan.Grooves : plan.Snow;
                    // a, b, e, d run clockwise seen from above
                    int a = r * 2 * Columns + c, b = a + 2 * Columns, e = b + 1, d = a + 1;
                    Triangle(tris, a, b, d);
                    Triangle(tris, d, b, e);
                    if (c == 0 || !drawn[r * Cells + c - 1])
                        Skirt(tris, a, b);
                    if (r + 2 == rows || !drawn[(r + 1) * Cells + c])
                        Skirt(tris, b, e);
                    if (c == Cells - 1 || !drawn[r * Cells + c + 1])
                        Skirt(tris, e, d);
                    if (r == 0 || !drawn[(r - 1) * Cells + c])
                        Skirt(tris, d, a);
                }
            return cells;
        }

        /// <summary>The edge p to q folded down to its feet: a slope at the outline, a wall inside the track.</summary>
        private static void Skirt(List<int> tris, int p, int q)
        {
            Triangle(tris, p, p + Columns, q);
            Triangle(tris, q, p + Columns, q + Columns);
        }

        private static void Triangle(List<int> tris, int a, int b, int c)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }
    }
}
