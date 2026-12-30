// Tests for SkiBusWalkRules: the people shown while a Ski Bus Stop is placed (whose home counts, when to count again, which line, how large a dot).
// Oracles are literal hand values.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Rules = SkiResortMod.Systems.SkiBusWalkRules;
using Line = SkiResortMod.Systems.SkiBusWalkRules.Line;
using Spot = SkiResortMod.Systems.SkiDayRules.DepotSpot;

namespace ResortBatch
{
    public static class SkiBusWalkTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            const string w = "bus walk";
            check(SkiBusPlanRules.WalkM == 500f && SkiDayRules.WalkMaxM == 900.0, w, "the walk is 500 m, to a lodge 900 m");

            // Whose home: the nearest stop within the walk.
            check(Nearest(new float2(0f, 500f), new float2(0f, 0f)) == 0, w, "exactly 500 m counts");
            check(Nearest(new float2(0f, 501f), new float2(0f, 0f)) == -1, w, "501 m does not");
            check(Nearest(new float2(0f, 300f), new float2(0f, 0f), new float2(0f, 400f)) == 1, w, "another stop is nearer: not ours");
            check(Nearest(new float2(0f, 100f), new float2(0f, 0f), new float2(0f, 400f)) == 0, w, "ours is nearer");
            check(Nearest(new float2(0f, 0f), new float2(float.NaN, 0f)) == -1, w, "a stop without a position takes nobody");
            check(Rules.WalksToLodge(new float2(0f, 0f), new float2(900f, 0f)) && !Rules.WalksToLodge(new float2(0f, 0f), new float2(901f, 0f)), w,
                  "a lodge with a road within 900 m: they walk");

            // When to count again.
            check(Rules.CountDue(false, false, 0f, 0f), w, "a stop just picked is counted at once");
            check(!Rules.CountDue(true, false, 9f, 900f) && !Rules.CountDue(true, true, 9f, 900f), w, "never two counts at a time");
            check(!Rules.CountDue(false, true, 0.1f, 900f) && Rules.CountDue(false, true, 0.2f, 900f), w, "five times a second at most");
            check(!Rules.CountDue(false, true, 1f, 7.9f) && Rules.CountDue(false, true, 1f, 8f), w, "a move of 8 m");
            check(!Rules.CountDue(false, true, 2.9f, 0f) && Rules.CountDue(false, true, 3f, 0f), w, "a stop that rests: every 3 seconds");

            // The line.
            check(Rules.LineOf(Spot.InTown, -1) == Line.None, w, "no line before the first count");
            check(Rules.LineOf(Spot.InTown, 0) == Line.Nobody && Rules.LineOf(Spot.InTown, 1) == Line.One && Rules.LineOf(Spot.InTown, 2) == Line.Many, w,
                  "nobody, one person, people");
            check(Rules.LineOf(Spot.NoLodge, 40) == Line.Many, w, "no lodge yet: the people are still worth knowing");
            check(Rules.LineOf(Spot.NearLodge, 40) == Line.None && Rules.LineOf(Spot.None, 40) == Line.None, w, "near a lodge only the line about the lodge");

            // The dots.
            check(Rules.DotM(200f) == 7f && Rules.DotM(450f) == 7f && Rules.DotM(900f) == 14f && Rules.DotM(9000f) == 28f, w, "a dot is 7 m, and up to 28 m from far away");
            check(Rules.DotM(0f) == 7f && Rules.DotM(float.NaN) == 7f, w, "no camera yet: the plain dot");
            check(math.distance(Rules.DotAt(new float2(100f, 50f), new float2(0f, 1f), 10f), new float2(100f, 54f)) < 0.001f, w, "a dot of 10 m: its middle 4 m out of the lot");
        }

        private static int Nearest(float2 home, params float2[] stops)
        {
            int nearest = -1;
            float best = SkiBusPlanRules.WalkM;
            for (int i = 0; i < stops.Length; i++)
                Rules.TakeStop(home, stops[i], i, ref nearest, ref best);
            return nearest;
        }
    }
}
