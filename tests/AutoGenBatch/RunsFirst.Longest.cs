// The planner keeps to the lift tool's longest lift of each type (LiftLengthRules), on an even slope 7 km long. A part of RunsFirstPlanner
// that only the test host compiles. Program.cs calls it after the golden plans.

using System;
using System.Collections.Generic;
using AutoGenBatch;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class RunsFirstPlanner
    {
        internal static void LongestLifts(Action<bool, string, string> check)
        {
            const string w = "longest lift";
            foreach (var ty in Types)
                check(MaxLenM(ty.Name) < LiftLengthRules.MaxM(SkiCatalog.Lifts[TowerTypeOf(ty.Name)].Id) && MaxLenM(ty.Name) >= math.min(ty.L1, 2900f), w, $"{ty.Name}: the ladder's own lengths fit the limit");
            var p = new RunsFirstPlanner { O = new RunsFirstOptions() };
            float2[] ring = { new float2(-3500f, -150f), new float2(3500f, -150f), new float2(3500f, 150f), new float2(-3500f, 150f) };
            foreach (var (grade, type) in new[] { (0.15f, "gondola"), (0.25f, "gondola") })
            {
                Grid g = p.BuildGrid(Terrain.Snapshot((x, z) => 800.0 + grade * (x + 3500.0), ring), ring);
                int row = g.D / 2 * g.W, from = row + (int)(100f / g.CellM);
                int At(float slopeM) => from + (int)(slopeM / math.sqrt(1f + grade * grade) / g.CellM);
                float max = MaxLenM(type);
                check(p.TypeFor(g, from, At(max - 2f * g.CellM)) == type, w, $"a {type} just under the limit ({max:F0} m) at {grade:P0}");
                check(p.TypeFor(g, from, At(max + 2f * g.CellM)) == null, w, $"a line just over the limit at {grade:P0} is no lift");
                var lift = new Lift { Type = type };
                check(LineFits(g, new List<Lift>(), lift, from, At(max - 2f * g.CellM)) && !LineFits(g, new List<Lift>(), lift, from, At(max + 2f * g.CellM)), w,
                      $"a {type}'s station moves up to the limit at {grade:P0}, not past it");
            }
        }
    }
}
