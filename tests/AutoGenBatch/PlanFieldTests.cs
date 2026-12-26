// What a player met in a planned resort:
// - a station lot beside another lift's line (PlanGeometry.LotToLineM, RunsFirstPlanner.Layout.cs LineClashes, RunsFirstInputs.Lines):
//   the distance against a dense sampling, the golden plans, and a plan beside an existing lift's line
// - trails of 30 to 60 m with a name and a number (QuickRunsRules.TidyShort): what joins a neighbor, what becomes a cat track, what
//   stays apart, and the plans to pick from with a joined piece

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        private static void PlanFieldTests()
        {
            LotToLineTests();
            ExistingLineTests();
            TidyShortTests();
        }

        /// <summary>The planned station lots closer than LotLineClearanceM to another planned lift's line.</summary>
        internal static List<string> LotsBesideLines(RunsFirstResult plan)
        {
            var near = new List<string>();
            foreach (RunsFirstResult.Lift l in plan.Lifts)
                foreach (var (end, p, other) in new[] { ("bottom", l.Bottom.xz, l.Top.xz), ("top", l.Top.xz, l.Bottom.xz) })
                    foreach (RunsFirstResult.Lift o in plan.Lifts)
                    {
                        float d = o == l ? float.MaxValue : PlanGeometry.LotToLineM(RunsFirstRealizer.TypeIndexOf(l.Type), p, other, o.Bottom.xz, o.Top.xz);
                        if (d < PlanGeometry.LotLineClearanceM)
                            near.Add($"L{l.Id}'s {end} {d:F0} m from L{o.Id}'s line");
                    }
            return near;
        }

        private static void LotToLineTests()
        {
            const string w = "Lot to line";
            float2 o = float2.zero, up = new float2(0f, 500f);
            // a detachable lot is 16 m across the line and 32 m along it
            Check(math.abs(PlanGeometry.LotToLineM(1, o, up, new float2(46f, 0f), new float2(46f, 900f)) - 38f) < 1e-3f, w, "a line beside the long side");
            Check(math.abs(PlanGeometry.LotToLineM(1, o, up, new float2(-90f, 50f), new float2(90f, 50f)) - 34f) < 1e-3f, w, "a line across the short side");
            Check(PlanGeometry.LotToLineM(1, o, up, new float2(-90f, -90f), new float2(90f, 90f)) == 0f, w, "a line over the lot");
            Check(PlanGeometry.LotToLineM(1, o, up, new float2(2f, 3f), new float2(300f, 3f)) == 0f, w, "a line that starts in the lot");
            for (int t = 0; t < PlanGeometry.StationTypes; t++)
                Check(PlanGeometry.LotToLineM(t, o, up, new float2(200f, -300f), new float2(200f, 300f)) >= 200f - PlanGeometry.StationHalfDiagonalOf(t) - 0.1f, w,
                      $"type {t}: the lot is larger than its half diagonal");
            var rnd = new System.Random(11);
            float R() => (float)(rnd.NextDouble() * 160.0 - 80.0);
            float worst = 0f;
            for (int i = 0; i < 400; i++)
            {
                float2 p = new float2(R(), R()), toward = new float2(R(), R()), a = new float2(R(), R()), b = new float2(R(), R());
                float2 u = math.normalizesafe(toward - p, new float2(0f, 1f)), v = new float2(-u.y, u.x);
                float best = float.MaxValue;
                for (int s = 0; s <= 400; s++)
                {
                    float2 q = math.lerp(a, b, s / 400f) - p;
                    best = math.min(best, math.length(math.max(math.abs(new float2(math.dot(q, v), math.dot(q, u))) - new float2(8f, 16f), 0f)));
                }
                worst = math.max(worst, math.abs(best - PlanGeometry.LotToLineM(1, p, toward, a, b)));
            }
            Check(worst < 0.6f, w, $"against a dense sampling the distance is off by {worst:F2} m");
        }

        /// <summary>An existing lift whose line passes 5 m beside a station the plan would build: with the line in the inputs no planned lot comes
        /// nearer than LotLineClearanceM to it.</summary>
        private static void ExistingLineTests()
        {
            const string w = "Existing line, Alpine1";
            V2Case c = V2Fixtures.Synthetic().First(x => x.Id == "Alpine1 full");
            HeightSnapshot snap = c.Snap();
            RunsFirstResult free = new RunsFirstPlanner().Plan(snap, c.Region, new RunsFirstOptions());
            RunsFirstResult.Lift hit = free.Lifts[0];
            float2 dir = math.normalize(hit.Top.xz - hit.Bottom.xz), side = new float2(-dir.y, dir.x);
            float2 a = hit.Top.xz + 25f * side - 900f * dir, b = hit.Top.xz + 25f * side + 60f * dir;
            int Near(RunsFirstResult plan) => plan.Lifts.Sum(l => new[] { (l.Bottom.xz, l.Top.xz), (l.Top.xz, l.Bottom.xz) }
                .Count(e => PlanGeometry.LotToLineM(RunsFirstRealizer.TypeIndexOf(l.Type), e.Item1, e.Item2, a, b) < PlanGeometry.LotLineClearanceM));
            Check(Near(free) > 0, w, "the fixture does not bite: no planned station near the line");
            AutoPlanInput input = RealizerHost.InputOf(snap, c.Region);
            input.Pinned = new List<PinnedLift>
            {
                new PinnedLift { TypeIndex = 1, Bottom = new float3(a.x, 0f, a.y), Top = new float3(b.x, 0f, b.y), Chords = new[] { a, b }, Complete = true },
            };
            RunsFirstInputs inputs = QuickRunsScanJob.InputsFrom(input, false);
            Check(inputs.Lines.Count == 1, w, $"{inputs.Lines.Count} line(s) in the inputs");
            RunsFirstResult beside = new RunsFirstPlanner { Inputs = inputs }.Plan(snap, c.Region, new RunsFirstOptions());
            Check(beside.Lifts.Count > 0 && Near(beside) == 0, w, $"{Near(beside)} station lot(s) of {beside.Lifts.Count} lift(s) within {PlanGeometry.LotLineClearanceM} m of the existing line");
        }

        private static AutoRun Piece(int id, int source, int segment, SlopeBand band, RunKind kind, float widthM, params float2[] line)
        {
            float len = 0f;
            var pts = new List<float2> { line[0] };
            for (int i = 1; i < line.Length; i++)
            {
                float leg = math.distance(line[i - 1], line[i]);
                for (int k = 1; k <= (int)math.ceil(leg / 10f); k++)
                    pts.Add(math.lerp(line[i - 1], line[i], math.min(1f, k * 10f / leg)));
                len += leg;
            }
            bool track = kind == RunKind.CatTrack;
            float[] half = Enumerable.Repeat(0.5f * widthM, pts.Count).ToArray();
            return new AutoRun
            {
                Id = id, Source = source, Segment = segment, Band = band, Kind = kind, Centerline = pts.ToArray(), HalfLeft = track ? null : half,
                HalfRight = track ? null : half, LengthM = len, AreaM2 = len * widthM, TopY = 100f - line[0].y * 0.2f, BottomY = 100f - line[line.Length - 1].y * 0.2f,
            };
        }

        private static AutoPlanResult Pieces(params AutoRun[] runs)
        {
            var r = new AutoPlanResult { Status = AutoPlanStatus.Ok };
            foreach (AutoRun x in runs)
            {
                r.Runs.Add(x);
                if (x.Kind != RunKind.CatTrack)
                    r.BandCount[(int)x.Band]++;
            }
            return r;
        }

        private static void TidyShortTests()
        {
            const string w = "Short pieces";
            float2 P(float x, float y) => new float2(x, y);
            TrailShape Trail(AutoPlanResult r, int i) => QuickRunsRules.TrailOf(r.Runs[i], out byte _, out int _);
            const RunKind G = RunKind.Groomed, T = RunKind.CatTrack;

            // one planned run cut in two by a run that crosses it: 638 m, a gap of 30 m, 34 m
            AutoPlanResult r = Pieces(Piece(1, 5, 0, SlopeBand.Blue, G, 30f, P(0, 0), P(0, 638)), Piece(2, 5, 1, SlopeBand.Green, G, 36f, P(0, 668), P(0, 702)));
            Check(QuickRunsRules.TidyShort(r, null) == (1, 0) && r.Runs[1].PartOf == 0 && r.Runs[0].PartOf < 0 && r.BandCount[(int)SlopeBand.Green] == 0 && r.BandCount[(int)SlopeBand.Blue] == 1, w,
                  "the cut-off end joins its run and counts nowhere");
            TrailShape s = Trail(r, 0);
            Check(s != null && math.abs(TrailRules.LengthM(s) - 702f) < 1f && Trail(r, 1) == null, w, $"one trail of 702 m, got {(s == null ? 0f : TrailRules.LengthM(s)):F0} m");
            Check(math.abs(s.Width[s.Count - 1] - 36f) < 0.5f && math.abs(s.Width[2] - 30f) < 0.5f, w, "each stretch keeps its width");
            Check(math.abs(r.Runs[0].LengthM - 672f) < 1f && math.abs(r.Runs[0].DropM - 140.4f) < 0.5f && r.Runs[0].Band == SlopeBand.Blue, w, "length and drop of both, the band of the long one");
            // a rail track in the gap
            r = Pieces(Piece(1, 5, 0, SlopeBand.Blue, G, 30f, P(0, 0), P(0, 638)), Piece(2, 5, 1, SlopeBand.Green, G, 36f, P(0, 668), P(0, 702)));
            Check(QuickRunsRules.TidyShort(r, p => p.y > 650f && p.y < 658f) == (0, 1) && r.Runs[1].Kind == T, w, "a rail track in the gap: no trail over it");
            // short head, short middle, long tail: all one trail, one host
            r = Pieces(Piece(1, 2, 0, SlopeBand.Green, G, 30f, P(0, 0), P(0, 40)), Piece(2, 2, 1, SlopeBand.Green, G, 30f, P(0, 60), P(0, 100)),
                       Piece(3, 2, 2, SlopeBand.Green, G, 30f, P(0, 130), P(0, 500)));
            Check(QuickRunsRules.TidyShort(r, null) == (2, 0) && r.Runs[0].PartOf == 2 && r.Runs[1].PartOf == 2 && math.abs(TrailRules.LengthM(Trail(r, 2)) - 500f) < 1f, w,
                  "three pieces of one run make one trail");
            // the end of another run, straight on
            r = Pieces(Piece(1, 1, 0, SlopeBand.Black, G, 30f, P(0, 0), P(0, 400)), Piece(2, 9, 0, SlopeBand.Blue, G, 30f, P(3, 408), P(3, 480)));
            Check(QuickRunsRules.TidyShort(r, null) == (1, 0), w, "a short run straight on from another's end joins it");
            r = Pieces(Piece(1, 1, 0, SlopeBand.Green, G, 30f, P(0, 0), P(0, 400)), Piece(2, 9, 0, SlopeBand.Black, G, 30f, P(0, 405), P(0, 480)));
            Check(QuickRunsRules.TidyShort(r, null) == (0, 1), w, "a harder short run never makes a green trail black");
            r = Pieces(Piece(1, 1, 0, SlopeBand.Blue, G, 30f, P(0, 0), P(0, 400)), Piece(2, 9, 0, SlopeBand.Blue, G, 30f, P(0, 405), P(-80, 405)));
            Check(QuickRunsRules.TidyShort(r, null) == (0, 1), w, "a short run that turns off joins nothing");
            // a link between the sides of two runs: the way stays, as a cat track, in no trail count
            r = Pieces(Piece(1, 1, 0, SlopeBand.Blue, G, 30f, P(0, 0), P(0, 400)), Piece(2, 2, 0, SlopeBand.Blue, G, 30f, P(100, 0), P(100, 400)),
                       Piece(3, 3, 0, SlopeBand.Green, G, 36f, P(18, 200), P(82, 210)));
            Check(QuickRunsRules.TidyShort(r, null) == (0, 1) && r.Runs[2].Kind == T && r.BandCount[(int)SlopeBand.Green] == 0 && r.BandCount[(int)SlopeBand.Blue] == 2, w, "a link is no trail");
            TrailShape link = QuickRunsRules.TrailOf(r.Runs[2], out byte kind, out int _);
            Check(link != null && kind == TrailRules.TrailCatTrack && math.abs(link.Width[1] - 12f) < 0.1f, w, "the link is built as a narrow cat track");
            // cat tracks: pieces of one join, a short one alone stays what it is
            r = Pieces(Piece(1, -4, 0, SlopeBand.Green, T, 10f, P(0, 0), P(0, 300)), Piece(2, -4, 1, SlopeBand.Green, T, 10f, P(0, 312), P(0, 343)),
                       Piece(3, -5, 0, SlopeBand.Green, T, 10f, P(500, 0), P(500, 40)));
            Check(QuickRunsRules.TidyShort(r, null) == (1, 0) && math.abs(Trail(r, 0).Width[3] - 10f) < 0.1f && Trail(r, 2) != null, w, "cat track pieces");
            // long pieces stay apart, and a second pass changes nothing
            r = Pieces(Piece(1, 1, 0, SlopeBand.Blue, G, 30f, P(0, 0), P(0, 400)), Piece(2, 1, 1, SlopeBand.Blue, G, 30f, P(0, 430), P(0, 700)));
            Check(QuickRunsRules.TidyShort(r, null) == (0, 0), w, "two long pieces are two trails");
        }
    }
}
