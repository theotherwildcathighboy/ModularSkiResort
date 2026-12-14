// The host's one tolerance compare (callers import it with `using static LiftBatch.Tolerance;`). Every call names its tolerance;
// float arguments compare in float, double arguments in double, so a call keeps the arithmetic of the copy it replaced.

using System;
using System.Globalization;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class Tolerance
    {
        public static bool Near(double a, double b, double tol) => Math.Abs(a - b) <= tol;

        public static bool Near(float a, float b, float tol) => math.abs(a - b) <= tol;

        /// <summary>Plan or world points: the distance between them is at most <paramref name="tol"/>.</summary>
        public static bool Near(float3 a, float3 b, float tol) => math.distance(a, b) <= tol;

        /// <summary>Near(expected, actual, tol) through <paramref name="check"/>: "what: expected E +/- tol, got A" on a failure.</summary>
        public static bool CheckNear(Func<bool, string, string, bool> check, double expected, double actual, double tol, string where, string what) =>
            check(Near(expected, actual, tol), where, what + ": expected " + R(expected) + " +/- " + R(tol) + ", got " + R(actual));

        public static bool CheckNear(Func<bool, string, string, bool> check, float expected, float actual, float tol, string where, string what) =>
            check(Near(expected, actual, tol), where, what + ": expected " + R(expected) + " +/- " + R(tol) + ", got " + R(actual));

        public static bool CheckNear(Func<bool, string, string, bool> check, float3 expected, float3 actual, float tol, string where, string what) =>
            check(Near(expected, actual, tol), where, what + ": expected (" + R(expected) + ") +/- " + R(tol) + ", got (" + R(actual) + ")");

        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string R(float3 v) => R(v.x) + ", " + R(v.y) + ", " + R(v.z);
    }
}
