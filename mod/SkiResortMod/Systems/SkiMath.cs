// SkiMath: the finite tests that many files carried as private copies (IsFinite, Finite, Fin, Finite0). Pure and Burst-safe (no static
// field), so the file links into every test host that links a caller.

using System.Runtime.CompilerServices;

namespace SkiResortMod.Systems
{
    public static class SkiMath
    {
        /// <summary>Neither NaN nor an infinity.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>Neither NaN nor an infinity.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>v when finite, else 0.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Fin(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    }
}
