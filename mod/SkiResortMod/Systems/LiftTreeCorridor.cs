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
// the station ends' footprints too (FellsInFootprint): a trunk within FootprintMarginM of the station building's geometry bounds,
// or a crown reaching FootprintCrownClearM over them, falls; no height exemption. Before, trees stood through station walls.
// The load pass (Refell, LiftCorridorRefellSystem): lines built before this rule (or before the grown-crown and footprint rules) kept
// their trees, and chairs rode through the crowns on old saves; once per load every built line gets the same rule, with the build's
// height exemption.
// Pure file: System.Collections.Generic, Unity.Mathematics, SkiCatalog (LiftTypeDef). Linked into tests/LiftBatch (TreeCorridorTests,
// LiftLookTests).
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

        // ---- the station's own footprint (trees stood through the station walls) -------------------------------

        /// <summary>A trunk this close to a station's footprint falls (m): a trunk at the wall reads as growing through it.</summary>
        public const float FootprintMarginM = 1.5f;

        /// <summary>A crown reaching this far over a station's footprint falls (m), whatever the tree's height: branches through a roof
        /// or a wall read as broken.</summary>
        public const float FootprintCrownClearM = 0.5f;

        /// <summary>A station building's footprint in plan: its geometry bounds (x across, z along) around its position, turned with
        /// it.</summary>
        public struct Footprint
        {
            public float2 Center, Right, Fwd;   // Right / Fwd: the building's local x and z axes in plan (unit)
            public float2 Min, Max;             // the bounds in the local frame (x along Right, y along Fwd)
        }

        /// <summary>The footprint of a building at <paramref name="pos"/> turned by <paramref name="rot"/> with local geometry bounds
        /// <paramref name="min"/>..<paramref name="max"/> (ObjectGeometryData.m_Bounds).</summary>
        public static Footprint FootprintOf(float3 pos, quaternion rot, float3 min, float3 max)
        {
            float3 r = math.mul(rot, new float3(1f, 0f, 0f)), f = math.mul(rot, new float3(0f, 0f, 1f));
            return new Footprint
            {
                Center = pos.xz,
                Right = math.normalizesafe(r.xz, new float2(1f, 0f)),
                Fwd = math.normalizesafe(f.xz, new float2(0f, 1f)),
                Min = math.min(min.xz, max.xz),
                Max = math.max(min.xz, max.xz),
            };
        }

        /// <summary>The plan distance from <paramref name="p"/> to the footprint (m): 0 inside.</summary>
        public static float FootprintDistanceM(float2 p, in Footprint f)
        {
            float2 d = p - f.Center;
            float2 local = new float2(math.dot(d, f.Right), math.dot(d, f.Fwd));
            float2 outside = math.max(f.Min - local, local - f.Max);
            return math.length(math.max(outside, 0f));
        }

        /// <summary>The footprint rule: the trunk within FootprintMarginM of the footprint, or the crown (capped at MaxCrownM, negative
        /// read as 0) reaching more than FootprintCrownClearM over it. No height exemption: the walls stand on the ground.</summary>
        public static bool FellsInFootprint(float distanceM, float crownRadiusM)
        {
            if (!(distanceM >= 0f) || float.IsInfinity(distanceM))
                return false;
            if (distanceM <= FootprintMarginM)
                return true;
            return distanceM - math.clamp(crownRadiusM, 0f, MaxCrownM) < -FootprintCrownClearM;
        }

        /// <summary>How far past the footprint's bounding box the tree search reaches (m).</summary>
        public const float FootprintReachM = MaxCrownM;

        /// <summary>The footprint's plan bounding box, grown by <paramref name="growM"/>: (min, max).</summary>
        public static void FootprintBox(in Footprint f, float growM, out float2 min, out float2 max)
        {
            min = new float2(float.MaxValue);
            max = new float2(float.MinValue);
            for (int i = 0; i < 4; i++)
            {
                float2 c = Corner(f, i, 0f);
                min = math.min(min, c);
                max = math.max(max, c);
            }
            min -= growM;
            max += growM;
        }

        /// <summary>The tree filler's hole for a station footprint (the four corners, grown by <paramref name="growM"/>), y = 0; null for a
        /// non-finite footprint.</summary>
        public static float3[] FootprintRing(in Footprint f, float growM)
        {
            if (!math.all(math.isfinite(f.Center)) || !math.all(math.isfinite(f.Min)) || !math.all(math.isfinite(f.Max)) || !math.isfinite(growM))
                return null;
            var ring = new float3[4];
            for (int i = 0; i < 4; i++)
            {
                float2 c = Corner(f, i, math.max(0f, growM));
                ring[i] = new float3(c.x, 0f, c.y);
            }
            return ring;
        }

        private static float2 Corner(in Footprint f, int i, float grow)
        {
            float x = (i == 0 || i == 3) ? f.Min.x - grow : f.Max.x + grow;
            float y = i < 2 ? f.Min.y - grow : f.Max.y + grow;
            return f.Center + f.Right * x + f.Fwd * y;
        }

        /// <summary>Fells for a tree at p against a line of lift type d.</summary>
        public static bool Fells(float2 p, float crownRadiusM, IReadOnlyList<Segment> line, LiftTypeDef d)
        {
            return Fells(DistanceM(p, line), crownRadiusM, EnvelopeHalfM(d));
        }

        // ---- the load pass over every built line (LiftCorridorRefellSystem) ----------------------------------------

        /// <summary>The load pass's verdict for one tree. Stands: outside every corridor and footprint. Footprint / Corridor: it falls.
        /// UnderCarriers: inside a corridor in plan, but its top stays HeightClearM under the carrier floor there (it stands, as at a
        /// build).</summary>
        public enum RefellVerdict : byte { Stands = 0, Footprint = 1, Corridor = 2, UnderCarriers = 3 }

        /// <summary>The segments of one lift type's built lines near a tree (the line edges with their rope heights, the station stub
        /// pieces in plan only), as the build's corridor holds them for one section.</summary>
        public sealed class TypedLine
        {
            public LiftTypeDef Def;
            public readonly List<Segment> Segments = new List<Segment>();
        }

        /// <summary>The build's rule (LiftLineToolSystem.EmitCorridorFells) for a tree against every built line at once: the station
        /// footprints first (no height exemption), then each lift type's line: the trunk / crown rule, and the height rule against the
        /// nearest segment of that type. A tree any line fells falls. Idempotent: a felled tree is gone, so the next load finds the
        /// corridors clear.</summary>
        public static RefellVerdict Refell(float2 trunk, float crownRadiusM, float topY, IReadOnlyList<Footprint> feet,
                                           IReadOnlyList<TypedLine> lines)
        {
            if (feet != null)
                for (int i = 0; i < feet.Count; i++)
                    if (FellsInFootprint(FootprintDistanceM(trunk, feet[i]), crownRadiusM))
                        return RefellVerdict.Footprint;
            bool under = false;
            if (lines != null)
                for (int i = 0; i < lines.Count; i++)
                {
                    TypedLine l = lines[i];
                    if (l?.Def == null || l.Segments.Count == 0 || !Fells(DistanceM(trunk, l.Segments), crownRadiusM, EnvelopeHalfM(l.Def)))
                        continue;
                    if (ClearsUnder(topY, RopeYAt(trunk, l.Segments), l.Def.HangM))
                    {
                        under = true;
                        continue;
                    }
                    return RefellVerdict.Corridor;
                }
            return under ? RefellVerdict.UnderCarriers : RefellVerdict.Stands;
        }

        /// <summary>The trees one load pass fells at most (a guard: a forested map with many old lines fells a few thousand). The rest
        /// stands until the next load, which continues.</summary>
        public const int MaxFellPerLoad = 20000;
    }
}
