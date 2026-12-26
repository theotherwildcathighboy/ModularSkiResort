// The side view of a trail being drawn (the hub's small card): the ground along the spine and the grade of each part, top on the left.
// PURE rules (tests/TrailBatch, TrailSideTests): the terrain comes in as a function.
// A part's grade is taken over the same window as the rating (TrailRules.GradeWindowM). The part with the steepest window has the shown
// grade (TrailRules.RatingShown) and none has more, so the steepest color in the picture is the sign's.

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>GroundDm: heights over the lowest point (0.1 m), evenly spaced along the spine. Grades (whole percent) and Bands
    /// (SlopeBand): one per part between two heights. Never changed after it was made.</summary>
    public sealed class TrailSide : IEquatable<TrailSide>
    {
        public static readonly TrailSide None = new TrailSide(new int[0], new int[0], new int[0]);

        public readonly int[] GroundDm, Grades, Bands;

        public TrailSide(int[] groundDm, int[] grades, int[] bands)
        {
            GroundDm = groundDm;
            Grades = grades;
            Bands = bands;
        }

        public bool Equals(TrailSide o) =>
            ReferenceEquals(this, o) || (o != null && Same(GroundDm, o.GroundDm) && Same(Grades, o.Grades) && Same(Bands, o.Bands));
        public override bool Equals(object obj) => obj is TrailSide o && Equals(o);
        public override int GetHashCode() => GroundDm.Length == 0 ? 0 : (GroundDm.Length * 397) ^ GroundDm[0];

        private static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }
    }

    public static class TrailSideRules
    {
        /// <summary>A part is at least this long (m), and there are at most MaxParts of them.</summary>
        public const float PartM = 12f;
        public const int MaxParts = 48;

        public static int Parts(float lengthM) => math.clamp((int)math.ceil(lengthM / PartM), 1, MaxParts);

        public static TrailSide Of(TrailShape s, in TrailProfile p, float shownGrade, Func<float2, float> heightAt)
        {
            if (s == null || s.Count < 2 || heightAt == null || !(p.LengthM > 1f))
                return TrailSide.None;
            float[] arc = TrailRules.Arc(s.Pos);
            float total = arc[arc.Length - 1];
            int n = Parts(total);
            var h = new float[n + 1];
            float low = float.MaxValue;
            for (int i = 0; i <= n; i++)
            {
                h[i] = heightAt(TrailRules.PointAt(s.Pos, arc, total * i / n));
                low = math.min(low, h[i]);
            }
            var grades = new float[n];
            float window = math.min(TrailRules.GradeWindowM, total);
            for (int i = 0; i < n; i++)
            {
                float from = math.clamp(total * (i + 0.5f) / n - window * 0.5f, 0f, total - window);
                grades[i] = math.min(shownGrade, math.abs(heightAt(TrailRules.PointAt(s.Pos, arc, from)) - heightAt(TrailRules.PointAt(s.Pos, arc, from + window))) / window);
            }
            int steep = math.clamp((int)((p.SteepFromM + p.SteepToM) * 0.5f / total * n), 0, n - 1);
            grades[steep] = shownGrade;
            bool up = h[0] < h[n];   // drawn uphill: skiers go the other way
            var ground = new int[n + 1];
            var pct = new int[n];
            var bands = new int[n];
            for (int i = 0; i <= n; i++)
                ground[i] = (int)math.round((h[up ? n - i : i] - low) * 10f);
            for (int i = 0; i < n; i++)
            {
                float g = grades[up ? n - 1 - i : i];
                pct[i] = (int)math.round(g * 100f);
                bands[i] = (int)SkiSlopeClassifier.BandOf(g);
            }
            return new TrailSide(ground, pct, bands);
        }
    }
}
