// VanishGate - the W14 vanish gate's statistics (L1-REPORT section 9). Pure C#, linked into tests/LiftBatch (CR-9).
//
// Two groups released at the same lanes in the same window: our released riders and a matched control of walkers placed at the
// riders' release points (rider control). PASS = the one-sided 95 % upper bound of (released share - control share) is at most the
// margin (5 points): p1 - p2 + 1.645 * sqrt(p1 (1 - p1) / n1 + p2 (1 - p2) / n2) <= margin. Wilson 95 % intervals per group for the
// report.

using System;

namespace SkiTestBridge
{
    public static class VanishGate
    {
        public const double Margin = 0.05;
        private const double Z95Two = 1.959964;   // two-sided 95 % (Wilson interval)
        private const double Z95One = 1.644854;   // one-sided 95 % (the gate's upper bound)

        /// <summary>Wilson score interval, 95 %, for k of n.</summary>
        public static void Wilson(int k, int n, out double lo, out double hi)
        {
            if (n <= 0) { lo = 0; hi = 1; return; }
            double p = k / (double)n, z2 = Z95Two * Z95Two;
            double den = 1 + z2 / n;
            double mid = (p + z2 / (2 * n)) / den;
            double half = Z95Two * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / den;
            lo = Math.Max(0, mid - half);
            hi = Math.Min(1, mid + half);
        }

        /// <summary>The gate: released k1 of n1 vanished, control k2 of n2. <paramref name="upper"/> = the one-sided 95 % upper bound of
        /// the share difference. False with an empty group.</summary>
        public static bool Pass(int k1, int n1, int k2, int n2, out double upper, double margin = Margin)
        {
            upper = double.PositiveInfinity;
            if (n1 <= 0 || n2 <= 0)
                return false;
            double p1 = k1 / (double)n1, p2 = k2 / (double)n2;
            upper = p1 - p2 + Z95One * Math.Sqrt(p1 * (1 - p1) / n1 + p2 * (1 - p2) / n2);
            return upper <= margin;
        }
    }
}
