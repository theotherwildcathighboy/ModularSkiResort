// What a Ski Bus Stop on the cursor would do to the ride: when its roads are searched, which routes are worth a search, and the lines at the
// cursor. Whether it shares a route is SkiBusRouteRules' decision, the same one as after it is placed (SkiCoachSystem.Preview).
// Pure file: System only (tests/ResortBatch SkiBusPreviewTests).

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class SkiBusPreviewRules
    {
        /// <summary>A new place is searched when the stop has rested this long, or is this far from the last place that was searched.</summary>
        public const float RestSeconds = 0.3f, MovedM = 30f;

        /// <summary>So many routes are searched: one road to the hill, and one to each stop of these.</summary>
        public const int MostRoutes = 2;
        public const int MostSearches = 1 + MostRoutes * (SkiBusRouteRules.MostStops - 1);

        /// <summary><paramref name="same"/>: this place is the one that was searched last. <paramref name="searched"/>: there is one.</summary>
        public static bool SearchDue(bool running, bool same, bool searched, float movedM, float restedSeconds) =>
            !running && !same && (!searched || movedM >= MovedM || restedSeconds >= RestSeconds);

        /// <summary>The routes that grow least by the straight line, at most MostRoutes. NaN or infinite: it cannot join that one.</summary>
        public static void Nearest(IReadOnlyList<double> growth, List<int> into)
        {
            into.Clear();
            for (int i = 0; i < growth.Count; i++)
                if (!double.IsNaN(growth[i]) && !double.IsInfinity(growth[i]))
                    into.Add(i);
            into.Sort((a, b) => growth[a] != growth[b] ? growth[a].CompareTo(growth[b]) : a.CompareTo(b));
            if (into.Count > MostRoutes)
                into.RemoveRange(MostRoutes, into.Count - MostRoutes);
        }

        /// <summary>Waits: a road of the standing stops is not known, and only a running game searches it.</summary>
        public enum Line : byte { None = 0, Waits = 1, Measuring = 2, Shares = 3, Own = 4, TooLong = 5, NoRoad = 6 }

        /// <summary>Minutes: what it adds to the ride (Shares), or the ride. Runs, RunsBefore: the runs to the hill that each bus of the route can make in a day,
        /// with it and without it.</summary>
        public struct Answer
        {
            public Line Line;
            public int Minutes, Runs, RunsBefore;
            public bool FewerRuns => Line == Line.Shares && Runs > 0 && Runs < RunsBefore;
            public bool Same(in Answer other) => Line == other.Line && Minutes == other.Minutes && Runs == other.Runs && RunsBefore == other.RunsBefore;
        }

        /// <summary>In steps of 5 minutes, never 0.</summary>
        public static int Minutes(double hours) =>
            hours > 0.0 ? Math.Max(SkiBusBoard.StepMin, (int)Math.Round(Math.Min(hours, SkiBusRideRules.MaxRide) * 60.0 / SkiBusBoard.StepMin, MidpointRounding.AwayFromZero) * SkiBusBoard.StepMin)
                        : SkiBusBoard.StepMin;
    }
}
