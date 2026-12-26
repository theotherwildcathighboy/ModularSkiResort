// Patrol coverage: how much of a ski area's skiable area its patrol buildings can
// look after. Pure file (System + Unity.Mathematics), linked into tests/ResortBatch (CV-1..CV-6).
//   Need       every member run's plan area (trails, bowls, 1.0.x run areas), cat tracks excluded (the caller filters).
//   Capacity   a hut 12 ha, an HQ 24 ha. A building covers only runs whose top lies within PatrolRule.RadiusM (1 km, inclusive).
//   Assignment deterministic: runs in order of terrain T (descending), exposure (descending), then StableOrder (grade, area, top x,
//              top z: facts that survive a load), id last; each run takes area from
//              the nearest building in radius with capacity left (ties: x, z, then the building id), then the next nearest, until its area is
//              met or no building in radius has capacity. Fractional shares.
//   Covered    a run with at least CoveredShare (half) of its area assigned. Coverage = assigned area / need.
// The score's PatrolRule (any active building within 1 km, x1.15 on experts) stays as it is: no balance change for released saves. Cost
// O(runs x buildings) per call, main thread, on change only (SkiHazardSystem).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PatrolCoverageRules
    {
        public const double HutHa = 12.0, HqHa = 24.0;
        public const double M2PerHa = 10000.0;
        public const double CoveredShare = 0.5;
        public const float RadiusM = PatrolRule.RadiusM;

        public struct Run
        {
            public int Id;            // entity index: the very last tie-break (stable within a load only)
            public float2 TopXz;
            public double AreaM2;
            public float Terrain;     // AvalancheRules.Terrain (0 for a run without a start zone)
            public float Exposure;    // what a slide would hit below it (0 = nothing known)
            public float Grade;       // the steepest-window grade, unclamped (the tie-break T cannot give above 0.75: T saturates)
        }

        public struct Patrol
        {
            public int Id;            // entity index
            public float2 Xz;
            public bool Hq;
        }

        public static double CapacityM2(bool hq) => (hq ? HqHa : HutHa) * M2PerHa;

        /// <summary>Assigns <paramref name="patrols"/>' capacity to <paramref name="runs"/>. <paramref name="assignedM2"/> and
        /// <paramref name="covered"/> are indexed like <paramref name="runs"/> (resized by the caller to at least runs.Count). Returns the
        /// coverage share 0..1 (1 when the need is 0: nothing to cover). Allocates two small index arrays per call.</summary>
        public static double Assign(IReadOnlyList<Run> runs, IReadOnlyList<Patrol> patrols, double[] assignedM2, bool[] covered, double[] usedM2 = null)
        {
            int n = runs?.Count ?? 0, m = patrols?.Count ?? 0;
            for (int j = 0; usedM2 != null && j < m; j++)
                usedM2[j] = 0.0;
            double need = 0.0, got = 0.0;
            for (int i = 0; i < n; i++)
            {
                assignedM2[i] = 0.0;
                covered[i] = false;
                if (runs[i].AreaM2 > 0.0 && math.isfinite(runs[i].AreaM2))
                    need += runs[i].AreaM2;
            }
            if (need <= 0.0)
                return 1.0;
            if (m == 0)
                return 0.0;
            var left = new double[m];
            for (int j = 0; j < m; j++)
                left[j] = CapacityM2(patrols[j].Hq);
            var order = new int[n];
            for (int i = 0; i < n; i++)
                order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = runs[b].Terrain.CompareTo(runs[a].Terrain);
                if (c != 0)
                    return c;
                c = runs[b].Exposure.CompareTo(runs[a].Exposure);
                if (c != 0)
                    return c;
                c = StableOrder(runs[a], runs[b]);
                if (c != 0)
                    return c;
                c = runs[a].Id.CompareTo(runs[b].Id);
                return c != 0 ? c : a.CompareTo(b);
            });
            var near = new List<int>(m);
            float r2 = RadiusM * RadiusM;
            for (int oi = 0; oi < n; oi++)
            {
                int i = order[oi];
                Run run = runs[i];
                if (!(run.AreaM2 > 0.0) || !math.isfinite(run.AreaM2) || !math.all(math.isfinite(run.TopXz)))
                    continue;
                near.Clear();
                for (int j = 0; j < m; j++)
                    if (math.all(math.isfinite(patrols[j].Xz)) && math.distancesq(run.TopXz, patrols[j].Xz) <= r2)
                        near.Add(j);
                near.Sort((a, b) =>
                {
                    int c = math.distancesq(run.TopXz, patrols[a].Xz).CompareTo(math.distancesq(run.TopXz, patrols[b].Xz));
                    if (c != 0)
                        return c;
                    c = patrols[a].Xz.x.CompareTo(patrols[b].Xz.x);   // saved facts before the entity index
                    if (c != 0)
                        return c;
                    c = patrols[a].Xz.y.CompareTo(patrols[b].Xz.y);
                    return c != 0 ? c : patrols[a].Id.CompareTo(patrols[b].Id);
                });
                double want = run.AreaM2;
                for (int k = 0; k < near.Count && want > 0.0; k++)
                {
                    int j = near[k];
                    double take = math.min(want, left[j]);
                    if (take <= 0.0)
                        continue;
                    left[j] -= take;
                    if (usedM2 != null)
                        usedM2[j] += take;
                    want -= take;
                    assignedM2[i] += take;
                }
                got += assignedM2[i];
                covered[i] = assignedM2[i] >= CoveredShare * run.AreaM2;
            }
            return math.saturate(got / need);
        }

        /// <summary>The tie-break after T and exposure on facts that survive a save and load: grade descending, area descending, top x
        /// ascending, top z ascending. 0 = the same facts.</summary>
        public static int StableOrder(in Run a, in Run b)
        {
            int c = b.Grade.CompareTo(a.Grade);
            if (c != 0)
                return c;
            c = b.AreaM2.CompareTo(a.AreaM2);
            if (c != 0)
                return c;
            c = a.TopXz.x.CompareTo(b.TopXz.x);
            return c != 0 ? c : a.TopXz.y.CompareTo(b.TopXz.y);
        }

        /// <summary>Coverage in whole percent, rounded half away from zero (the hub's number).</summary>
        public static int Pct(double share) => (int)Math.Round(100.0 * math.saturate(share), MidpointRounding.AwayFromZero);
    }
}
