// Pure arithmetic of the chair mover's far-loop pace and lane scope. It has no Game or Entities type (Unity.Mathematics and System only),
// so tests/LiftBatch links it (LoopPaceTests.cs). A riding chair's place is a pure function of the render clock, s = (offset + speed x
// TimeS) % L, so skipped passes leave no per-chair state to drift. A far loop is written every Stride-th pass (the largest k <= MaxStride
// whose travel stays under MaxStepRadians x distance). A loop that returns near is written at once at the exact unthrottled pose. Lane
// scope: owners = the census's line edges plus each edge's two nodes, once each (OwnersOf). CompareHarvests compares two harvests (LiftBatch).
// Engine notes: EngineNotes/LiftMoverMath.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class LiftMoverMath
    {
        /// <summary>THE carrier drop: rope point to carrier pivot. The
        /// rope runs through the grip jaw, gripTopAboveRopeM (catalog/carriers.json grip_top_above_rope_m) below the grip top
        /// (bounds.max.y). Every pose of a carrier on a rope uses this: the static pin, the mover, the tram. Gate: LiftBatch CT-30 and
        /// preflight PINDROP (no other "y -= gripTop").</summary>
        public static float CarrierDrop(float gripTop, float gripTopAboveRopeM)
        {
            return gripTop - gripTopAboveRopeM;
        }

        // Constants (printed in the [cost] / [pace] lines). The dev tab can change the settings at runtime.
        /// <summary>The bounds-refresh travel of a near loop.</summary>
        public const double BoundsRefreshMeters = 2.0;
        /// <summary>No loop nearer than this to the camera is ever throttled.</summary>
        public const float FarMinMetersDefault = 500f;
        /// <summary>A far loop is written at least every this many moving passes.</summary>
        public const int MaxStrideDefault = 8;
        /// <summary>The largest on-screen step allowed for a far chair, as an angle: 0.5 mrad = 0.7-1.2 px (engine notes item 2).</summary>
        public const double MaxStepRadiansDefault = 0.0005;

        /// <summary>The far-loop pace settings (the dev tab can switch the pace off or change the numbers).</summary>
        internal struct PaceSettings
        {
            public bool Enabled;
            public float FarMinM;
            public int MaxStride;
            public double MaxStepRadians;

            public static PaceSettings Default => new PaceSettings
            {
                Enabled = true,
                FarMinM = FarMinMetersDefault,
                MaxStride = MaxStrideDefault,
                MaxStepRadians = MaxStepRadiansDefault,
            };
        }

        /// <summary>One loop's pace state. It is transient and reset at every loop-cache rebuild by Seed.</summary>
        internal struct LoopPace
        {
            public int SinceWrite;          // moving passes since this loop was last written
            public int Stride;              // the stride of the last pass (1 = near)
            public double LastBoundsTimeS;  // the render clock at this loop's last bounds tag
        }

        /// <summary>Engine notes item 1: the loop distance of a chair, (offset + speed x timeS) % length, the mover's expression bit for bit
        /// (PhaseOf's product, then the add and the modulo).</summary>
        public static double LoopPosition(double offset, double speedMps, double timeS, double lengthM)
        {
            double phase = speedMps * timeS;
            return (offset + phase) % lengthM;
        }

        /// <summary>Euclidean distance from a point to an axis-aligned box (0 inside).</summary>
        public static float BoxDistance(float3 point, float3 boxMin, float3 boxMax)
        {
            float3 d = math.max(0f, math.max(boxMin - point, point - boxMax));
            return math.length(d);
        }

        /// <summary>Engine notes item 2: the stride of a loop this pass. 1 (written every pass) when the pace is off, the loop is nearer
        /// than FarMinM, it does not move, or the clock did not advance. Otherwise the largest k in [1, MaxStride] with k x speed x dt <=
        /// MaxStepRadians x distance. NaN-safe (NaN distance gives 1).</summary>
        public static int StrideFor(float distanceM, double speedMps, double passDtS, in PaceSettings settings)
        {
            if (!settings.Enabled || settings.MaxStride <= 1 || !(distanceM >= settings.FarMinM) ||
                !(speedMps > 0.0) || !(passDtS > 0.0))
                return 1;
            double perPass = speedMps * passDtS;
            double allowed = distanceM * settings.MaxStepRadians;
            double k = Math.Floor(allowed / perPass);
            if (!(k >= 1.0))
                return 1;
            return k >= settings.MaxStride ? settings.MaxStride : (int)k;
        }

        /// <summary>Rebuild seed: far loops are staggered across passes (loop index x 3 mod MaxStride passes already "elapsed"). The bounds
        /// clock starts at the rebuild (the rebuild tags the riders of a re-slotted loop Updated itself; a carried loop keeps its old clock).</summary>
        public static LoopPace Seed(int loopIndex, int maxStride, double timeS)
        {
            int m = maxStride > 1 ? maxStride : 1;
            return new LoopPace
            {
                SinceWrite = (int)((uint)(loopIndex * 3) % (uint)m),
                Stride = 1,
                LastBoundsTimeS = timeS,
            };
        }

        /// <summary>Engine notes item 2: one moving pass for one running loop. <paramref name="write"/> = write its chairs this pass.
        /// <paramref name="tagBounds"/> = tag them Updated this pass (only when written).</summary>
        public static void Decide(ref LoopPace pace, int stride, double timeS, double speedMps,
            out bool write, out bool tagBounds)
        {
            if (stride < 1)
                stride = 1;
            pace.SinceWrite++;
            write = stride == 1 || pace.SinceWrite >= stride;
            pace.Stride = stride;
            tagBounds = false;
            if (!write)
                return;
            pace.SinceWrite = 0;
            double travel = Math.Abs(timeS - pace.LastBoundsTimeS) * speedMps;   // abs: a clock step back moves chairs too
            if (travel >= BoundsRefreshMeters * stride)
            {
                tagBounds = true;
                pace.LastBoundsTimeS = timeS;
            }
        }

        /// <summary>The fraction of a loop's own refresh travel (BoundsRefreshMeters x stride) at which it rides along on another loop's tag pass.</summary>
        public const double PiggybackFraction = 0.5;

        /// <summary>Engine notes item 2b: a bounds tag is a structural change, and a structural change in Modification4B waits for every
        /// simulation job still running from the last sim step (up to 50 ms on a 4-core huge city). When one loop tags this pass, a loop that was
        /// written this pass but not tagged rides along once it has traveled PiggybackFraction of its own refresh distance. Its bounds are
        /// then refreshed earlier, never later, and many loops share one structural change instead of one each. True = tag it now (its
        /// LastBoundsTimeS moves to <paramref name="timeS"/>).</summary>
        public static bool Piggyback(ref LoopPace pace, double timeS, double speedMps)
        {
            int stride = pace.Stride < 1 ? 1 : pace.Stride;
            double travel = Math.Abs(timeS - pace.LastBoundsTimeS) * speedMps;
            if (!(speedMps > 0.0) || travel < BoundsRefreshMeters * stride * PiggybackFraction)
                return false;
            pace.LastBoundsTimeS = timeS;
            return true;
        }

        /// <summary>Engine notes item 3: nearest-rank percentile (p in [0, 1]) of the first <paramref name="count"/> values, on a sorted
        /// copy in <paramref name="scratch"/>. The copy is sorted once per call, and callers ask for p50 / p95 / max together through
        /// Percentiles. 0 for an empty sample.</summary>
        public static void Percentiles(float[] values, int count, List<float> scratch, out float p50, out float p95, out float max)
        {
            scratch.Clear();
            int n = values == null ? 0 : Math.Min(count, values.Length);
            for (int i = 0; i < n; i++)
                scratch.Add(values[i]);
            if (scratch.Count == 0)
            {
                p50 = p95 = max = 0f;
                return;
            }
            scratch.Sort();
            p50 = scratch[Rank(0.50, scratch.Count)];
            p95 = scratch[Rank(0.95, scratch.Count)];
            max = scratch[scratch.Count - 1];
        }

        /// <summary>Nearest rank: ceil(p x n) - 1, clamped to [0, n - 1].</summary>
        public static int Rank(double p, int n)
        {
            int r = (int)Math.Ceiling(p * n) - 1;
            return r < 0 ? 0 : r >= n ? n - 1 : r;
        }

        // ---- the slot plan of a loop at a cache rebuild (ChairPinSystem.BuildLoopCache step 4) ----

        /// <summary>How a rebuilt loop's chairs get their offsets. Carry: every chair rode this loop before, the length is unchanged and so
        /// is the count: each keeps its offset (zero jump). EvenInOrder: every chair rode before at an unchanged length, but the count
        /// changed (the load's re-space deleted the extra carriers of each section, LiftRespaceSystem, or another tool deleted some):
        /// the chairs keep their order around the loop and close up to the even pitch (EvenInOrder): a carried loop would
        /// keep the old pitch with a hole per section (a 1,254 m line at a 9.5 m median gap with gaps
        /// of 17-47 m). Seed: no chair rode before (a load, a fresh closure): from where they stand, else the grid. Grid: a mix of old and new
        /// chairs: the entity-index grid.</summary>
        internal enum SlotPlan : byte { Carry = 0, EvenInOrder = 1, Seed = 2, Grid = 3 }

        /// <summary>The slot plan of a loop of <paramref name="n"/> chairs of which <paramref name="carried"/> rode the previous cache
        /// (any loop), <paramref name="lengthSame"/>: every carried chair's previous loop had this length; <paramref name="previousCount"/>:
        /// the chairs of the previous loop between the same two stations (-1 = none).</summary>
        public static SlotPlan PlanSlots(int n, int carried, bool lengthSame, int previousCount)
        {
            if (n <= 0 || carried <= 0)
                return SlotPlan.Seed;
            if (carried < n || !lengthSame)
                return SlotPlan.Grid;
            return previousCount == n ? SlotPlan.Carry : SlotPlan.EvenInOrder;
        }

        /// <summary>A seeded loop's offsets (from where its chairs stand) closed up in their order to the even pitch, in place: EvenInOrder
        /// over <paramref name="offsets"/>. Why: the line spawns its carriers per edge (EvenSpacing, n = (int)(L / s - 0.5) per edge,
        /// SubObjectSystem.cs:1743), never on the bullwheel arcs or the terminal runs, so a new lift seeded as it stood kept a hole of about
        /// two pitches per side for good (a new fixed-grip at an 11.4 m pitch kept one 22.7 m gap per side). An even set stays put
        /// (a restart of a loop that already ran). <paramref name="scratch"/> is reused. Returns the largest move along the loop (m); an empty
        /// list or a length that is not positive changes nothing and returns 0.</summary>
        public static double EvenSeeded(List<double> offsets, double length, List<double> scratch)
        {
            int n = offsets?.Count ?? 0;
            if (n == 0 || scratch == null || !(length > 0.0) || double.IsInfinity(length))
                return 0.0;
            var into = new double[n];
            double moved = EvenInOrder(offsets, length, into);
            scratch.Clear();
            scratch.AddRange(into);
            for (int i = 0; i < n; i++)
                offsets[i] = scratch[i];
            return moved;
        }

        /// <summary>Even offsets that keep the chairs' order around a loop of <paramref name="length"/> m: the chair at rank k (by its old
        /// offset) goes to anchor + k x length / n, the anchor the circular mean of (old offset - k x length / n), so the set moves as
        /// little as it can and an already even set stays where it is. <paramref name="into"/> is parallel to <paramref name="offsets"/>.
        /// Returns the largest move of a chair along the loop (m). n = 0 or a length that is not positive writes nothing and returns 0.</summary>
        public static double EvenInOrder(IReadOnlyList<double> offsets, double length, double[] into)
        {
            int n = offsets?.Count ?? 0;
            if (n == 0 || into == null || into.Length < n || !(length > 0.0) || double.IsInfinity(length))
                return 0.0;
            var order = new int[n];
            var wrapped = new double[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                double o = offsets[i] % length;
                wrapped[i] = o < 0.0 ? o + length : o;
            }
            Array.Sort(order, (a, b) => wrapped[a] != wrapped[b] ? wrapped[a].CompareTo(wrapped[b]) : a.CompareTo(b));
            double spacing = length / n, sx = 0.0, cx = 0.0;
            for (int k = 0; k < n; k++)
            {
                double ang = 2.0 * Math.PI * (wrapped[order[k]] - k * spacing) / length;
                sx += Math.Sin(ang);
                cx += Math.Cos(ang);
            }
            double anchor = Math.Atan2(sx, cx) / (2.0 * Math.PI) * length;
            if (anchor < 0.0)
                anchor += length;
            double worst = 0.0;
            for (int k = 0; k < n; k++)
            {
                double o = (anchor + k * spacing) % length;
                into[order[k]] = o;
                double d = Math.Abs(o - wrapped[order[k]]);
                worst = Math.Max(worst, Math.Min(d, length - d));
            }
            return worst;
        }
    }

    /// <summary>Engine notes item 4: which entities the scoped cable-lane harvest visits, and a compare of two harvests (LiftBatch). Generic over
    /// the id type so the Game side passes Entity and the tests pass int.</summary>
    internal static class LiftLaneScope
    {
        /// <summary>A line edge as the census holds it: the edge and its two end nodes (a default value = none).</summary>
        internal struct LineEdge<T>
        {
            public T Edge, Start, End;
        }

        /// <summary>Every edge, then its start and end node, each once, in edge order. Default (null) ids are skipped. Returns the number
        /// added to <paramref name="into"/> (which is not cleared, while <paramref name="seen"/> is).</summary>
        public static int OwnersOf<T>(IReadOnlyList<LineEdge<T>> edges, List<T> into, HashSet<T> seen) where T : IEquatable<T>
        {
            seen.Clear();
            int before = into.Count;
            T none = default;
            for (int i = 0; i < edges.Count; i++)
            {
                LineEdge<T> e = edges[i];
                Add(e.Edge, none, into, seen);
                Add(e.Start, none, into, seen);
                Add(e.End, none, into, seen);
            }
            return into.Count - before;
        }

        private static void Add<T>(T id, T none, List<T> into, HashSet<T> seen) where T : IEquatable<T>
        {
            if (id == null || id.Equals(none))
                return;
            if (seen.Add(id))
                into.Add(id);
        }

        /// <summary>Lanes the full scan kept that the scoped harvest did not (<paramref name="missed"/>, full scan order) and
        /// lanes only the scoped harvest kept (<paramref name="extra"/>, in its order). A lane the scan would have rejected cannot appear
        /// when both apply the same filter, so extra &gt; 0 means the filters drifted.</summary>
        public static void CompareHarvests<T>(IReadOnlyList<T> full, IReadOnlyList<T> scoped, List<T> missed, List<T> extra)
            where T : IEquatable<T>
        {
            missed.Clear();
            extra.Clear();
            var inScoped = new HashSet<T>();
            for (int i = 0; i < scoped.Count; i++)
                inScoped.Add(scoped[i]);
            var inFull = new HashSet<T>();
            for (int i = 0; i < full.Count; i++)
            {
                inFull.Add(full[i]);
                if (!inScoped.Contains(full[i]))
                    missed.Add(full[i]);
            }
            for (int i = 0; i < scoped.Count; i++)
                if (!inFull.Contains(scoped[i]))
                    extra.Add(scoped[i]);
        }
    }
}
