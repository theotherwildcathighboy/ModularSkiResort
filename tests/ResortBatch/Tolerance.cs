// The host's one tolerance compare (callers import it with `using static ResortBatch.Tolerance;`). Every call names its tolerance;
// float arguments compare in float, double arguments in double, so a call keeps the arithmetic of the copy it replaced.

using System;
using System.Globalization;

namespace ResortBatch
{
    internal static class Tolerance
    {
        public static bool Near(double a, double b, double tol) => Math.Abs(a - b) <= tol;

        public static bool Near(float a, float b, float tol) => Math.Abs(a - b) <= tol;

        /// <summary>Relative to b: |a - b| at most tol * max(1, |b|).</summary>
        public static bool NearRel(double a, double b, double tol) => Math.Abs(a - b) <= tol * Math.Max(1.0, Math.Abs(b));

        public static bool NearRel(float a, float b, float tol) => Math.Abs(a - b) <= tol * Math.Max(1f, Math.Abs(b));

        /// <summary>Near(expected, actual, tol) through <paramref name="check"/>: "what: expected E +/- tol, got A" on a failure.</summary>
        public static bool CheckNear(Func<bool, string, string, bool> check, float expected, float actual, float tol, string where, string what) =>
            check(Near(expected, actual, tol), where, what + ": expected " + R(expected) + " +/- " + R(tol) + ", got " + R(actual));

        private static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
