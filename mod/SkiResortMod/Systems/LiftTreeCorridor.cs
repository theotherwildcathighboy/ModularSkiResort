// The lift tree corridor: a built lift line section fells the trees in its corridor, as real
// lifts cut one. Before, the lines felled nothing. Vanilla only hides an Overridable tree under the net itself
// (ValidationHelpers.cs:691-715), and the moving carriers re-ran that every 2 m (ChairPinSystem Updated), so trees beside the rope popped
// in and out as chairs passed. The rule, in plan (xz): a tree falls when its trunk stands within HalfWidthM of the rope line (GaugeHalfM,
// the haul-rope lanes at +-x, + CarrierHalfWidthM + MarginM), or when its crown reaches into the carrier envelope (trunk distance - crown
// radius <= GaugeHalfM + CarrierHalfWidthM + CrownClearM). The line = the planned nodes (ground ends, towers, station stub nodes) plus the
// station's own stub edges. The distance is to the nearest segment, so the ends are round.
// Height: a tree whose top stays HeightClearM under the carrier floor stands, whatever its plan distance. The rope
// height comes from the segment ends (the net nodes: conservative, the rope lanes sit on or above them), less a mid-span sag allowance
// of SagShare x span; the carrier floor is HangM under the rope. A segment without heights (NaN) keeps the plan-only rule.
// Pure file: System.Collections.Generic, Unity.Mathematics, SkiCatalog (LiftTypeDef). Linked into tests/LiftBatch (TreeCorridorTests).
// The tool side (query, filter, the vanilla delete definition): LiftLineToolSystem.Trees.cs. Engine notes: EngineNotes/LiftTreeCorridor.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class LiftTreeCorridor
    {
        /// <summary>Clearance beyond the carrier envelope for the trunk test (m): about a vanilla conifer's crown radius, so a crown
        /// next to the corridor stays clear of a carrier swinging 8 deg (FG 0.33 m, gondola 0.63 m at its hang).</summary>
        public const float MarginM = 3f;

        /// <summary>A crown closer than this to the carrier envelope falls whatever its trunk distance (m): the widest carrier swing
        /// (the gondola's 0.63 m at 8 deg) plus 0.5 m, so a swinging cabin never brushes a branch.</summary>
        public const float CrownClearM = 1.15f;

        /// <summary>The crown radius the rule believes at most (m): a prefab with wider bounds is read as this.</summary>
        public const float MaxCrownM = 8f;

        /// <summary>Delete definitions per build at most (the glade tool's apply is sized for 4,000-8,000 Temps). More are logged as
        /// left standing.</summary>
        public const int MaxFellPerBuild = 5000;

        /// <summary>A tree top at least this far under the carrier floor stands (m).</summary>
        public const float HeightClearM = 2f;

        /// <summary>The mid-span sag allowance as a share of the span (m per m): 4 % covers a loaded haul rope between towers.</summary>
        public const float SagShare = 0.04f;

        /// <summary>Rope gauge + half the carrier's width (m): the carrier envelope's half width.</summary>
        public static float EnvelopeHalfM(LiftTypeDef d) => d.GaugeHalfM + d.CarrierHalfWidthM;

        /// <summary>The corridor's half width for the trunk test (m).</summary>
        public static float HalfWidthM(LiftTypeDef d) => EnvelopeHalfM(d) + MarginM;

        /// <summary>The corridor width the log names (m).</summary>
        public static float WidthM(LiftTypeDef d) => 2f * HalfWidthM(d);

        /// <summary>How far from a segment the tree search reaches (m): the larger of the trunk and the crown test.</summary>
        public static float QueryReachM(LiftTypeDef d) => EnvelopeHalfM(d) + math.max(MarginM, MaxCrownM + CrownClearM);

        /// <summary>One straight piece of the rope line in plan.</summary>
        public struct Segment
        {
            public float2 A, B;
            public float Ay, By;   // the rope height at A and B (world y); NaN = unknown (plan-only rule)

            public Segment(float2 a, float2 b)
            {
                A = a;
                B = b;
                Ay = By = float.NaN;
            }

            public Segment(float3 a, float3 b)
            {
                A = a.xz;
                B = b.xz;
                Ay = a.y;
                By = b.y;
            }
        }

        /// <summary>A tree prefab's crown radius (m) from its GrowthScaleData sizes (the full mesh sizes per growth state,
        /// ObjectInitializeSystem.cs:1580-1584): half the widest xz of the adult and the elderly tree. Not ObjectGeometryData.m_Bounds: for a
        /// plant that is the CHILD mesh's bounds, shrunk by half again (ObjectInitializeSystem.cs:1530-1543), so a crown read from it was
        /// about a quarter of the grown tree's, and crowns reaching over the rope would stand. NaN or negative sizes read as 0.</summary>
        public static float CrownFromSizes(float3 adult, float3 elderly)
        {
            float w = math.max(math.max(Finite(adult.x), Finite(adult.z)), math.max(Finite(elderly.x), Finite(elderly.z)));
            return 0.5f * w;
        }

        /// <summary>A tree prefab's grown height (m) over its pivot from the GrowthScaleData sizes: the taller of the adult and the elderly.</summary>
        public static float TopFromSizes(float3 adult, float3 elderly) => math.max(Finite(adult.y), Finite(elderly.y));

        private static float Finite(float v) => math.isfinite(v) && v > 0f ? v : 0f;

        /// <summary>The xz distance from p to the nearest segment. It is +inf when there is none (a degenerate segment is its point).</summary>
        public static float DistanceM(float2 p, IReadOnlyList<Segment> line)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < line.Count; i++)
                best = math.min(best, LiftServedRule.DistanceSqXZ(p, line[i].A, line[i].B));
            return math.sqrt(best);
        }

        /// <summary>The rule: trunk within the corridor, or the crown (radius capped at MaxCrownM, negative read as 0) within
        /// CrownClearM of the carrier envelope.</summary>
        public static bool Fells(float distanceM, float crownRadiusM, float envelopeHalfM)
        {
            if (!(distanceM >= 0f) || float.IsInfinity(distanceM))
                return false;
            if (distanceM <= envelopeHalfM + MarginM)
                return true;
            float crown = math.clamp(crownRadiusM, 0f, MaxCrownM);
            return distanceM - crown <= envelopeHalfM + CrownClearM;
        }

        /// <summary>The tree filler's hole for one segment of a built lift line, so the filler never plants into the cut corridor.
        /// A rectangle around a → b, <paramref name="halfM"/> to each side and past each end (the rule's round ends fit inside it). y = 0:
        /// the glade planner reads x and z only. A zero-length segment gives the square around its point. Null for a non-finite input
        /// or a half width that is not positive.</summary>
        public static float3[] HoleRing(float2 a, float2 b, float halfM)
        {
            if (!math.all(math.isfinite(a)) || !math.all(math.isfinite(b)) || !(halfM > 0f) || float.IsInfinity(halfM))
                return null;
            float2 d = b - a;
            float len = math.length(d);
            float2 u = len > 1e-4f ? d / len : new float2(0f, 1f);
            float2 n = new float2(-u.y, u.x) * halfM;
            float2 e = u * halfM;
            float2 p0 = a - e - n, p1 = b + e - n, p2 = b + e + n, p3 = a - e + n;
            return new[] { new float3(p0.x, 0f, p0.y), new float3(p1.x, 0f, p1.y), new float3(p2.x, 0f, p2.y), new float3(p3.x, 0f, p3.y) };
        }

        /// <summary>The rope height over p (world y) on the nearest segment, less the sag allowance there (4 t (1 - t) x SagShare x span);
        /// NaN when the nearest segment has no heights or there is none.</summary>
        public static float RopeYAt(float2 p, IReadOnlyList<Segment> line)
        {
            float best = float.PositiveInfinity, y = float.NaN;
            for (int i = 0; i < line.Count; i++)
            {
                Segment s = line[i];
                float d = LiftServedRule.DistanceSqXZ(p, s.A, s.B);
                if (!(d < best))
                    continue;
                best = d;
                float2 ab = s.B - s.A;
                float len2 = math.dot(ab, ab);
                float t = len2 > 1e-8f ? math.clamp(math.dot(p - s.A, ab) / len2, 0f, 1f) : 0f;
                y = math.lerp(s.Ay, s.By, t) - 4f * t * (1f - t) * SagShare * math.sqrt(len2);
            }
            return y;
        }

        /// <summary>The height rule: true when the tree top (world y) stays HeightClearM under the carrier floor (rope y - hang). False
        /// for an unknown height (NaN on either side).</summary>
        public static bool ClearsUnder(float treeTopY, float ropeY, float hangM) =>
            math.isfinite(treeTopY) && math.isfinite(ropeY) && treeTopY + HeightClearM <= ropeY - math.max(0f, hangM);

        /// <summary>Fells for a tree at p with its top at <paramref name="treeTopY"/> against a line of lift type d: the plan rule, then the
        /// height rule (a tree well under the carriers stands).</summary>
        public static bool Fells(float2 p, float crownRadiusM, float treeTopY, IReadOnlyList<Segment> line, LiftTypeDef d)
        {
            if (!Fells(DistanceM(p, line), crownRadiusM, EnvelopeHalfM(d)))
                return false;
            return !ClearsUnder(treeTopY, RopeYAt(p, line), d.HangM);
        }

        /// <summary>Fells for a tree at p against a line of lift type d.</summary>
        public static bool Fells(float2 p, float crownRadiusM, IReadOnlyList<Segment> line, LiftTypeDef d)
        {
            return Fells(DistanceM(p, line), crownRadiusM, EnvelopeHalfM(d));
        }
    }
}
