// The host's one tolerance compare (callers import it with `using static BuildingBatch.Tolerance;`). Every call names its tolerance.

using System;

namespace BuildingBatch
{
    internal static class Tolerance
    {
        public static bool Near(float a, float b, float tol) => Math.Abs(a - b) <= tol;

        /// <summary>Angles in degrees: the shorter way around the circle is at most <paramref name="tol"/>.</summary>
        public static bool NearDeg(float a, float b, float tol)
        {
            float d = Math.Abs(a - b) % 360f;
            return Math.Min(d, 360f - d) <= tol;
        }
    }
}
