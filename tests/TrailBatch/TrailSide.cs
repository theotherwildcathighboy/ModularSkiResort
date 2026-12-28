// The side view of a trail being drawn (TrailSideRules): the hub's small card draws it.
//   TB-SIDE1  a slope of 10 % then 40 %: heights fall from the top, the grades and bands change where the ground does
//   TB-SIDE2  drawn uphill: the same picture, the top on the left
//   TB-SIDE3  the steepest part holds the shown grade and none has more, also on a 5 km trail whose parts are longer than the window, and
//             when the area rater's grade is a point over or under the profile's
//   TB-SIDE4  the number of parts, nothing for a click or without terrain, equality by content

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TrailSideTests()
        {
            TrailShape Line(float length, bool uphill)
            {
                int n = (int)(length / 10f) + 1;
                var s = new TrailShape(n);
                for (int i = 0; i < n; i++)
                {
                    float x = i * 10f;
                    s.Pos[i] = new float2(uphill ? length - x : x, 0f);
                    s.Width[i] = 30f;
                }
                return s;
            }
            // 300 m at 10 %, then 300 m at 40 %
            Func<float2, float> two = p => p.x <= 300f ? 500f - 0.1f * p.x : 470f - 0.4f * (p.x - 300f);
            TrailShape down = Line(600f, false);
            TrailProfile prof = TrailRules.Profile(down, two);
            TrailSide side = TrailSideRules.Of(down, prof, prof.MaxGrade, two);
            int parts = side.Grades.Length;
            Check(parts == TrailSideRules.Parts(600f) && side.GroundDm.Length == parts + 1 && side.Bands.Length == parts, "TB-SIDE1", $"{parts} parts, one height more");
            Check(side.GroundDm[0] == 1500 && side.GroundDm[parts] == 0, "TB-SIDE1", $"150 m down to 0: {side.GroundDm[0]} .. {side.GroundDm[parts]} dm");
            Check(Enumerable.Range(1, parts).All(i => side.GroundDm[i] < side.GroundDm[i - 1]), "TB-SIDE1", "it only falls");
            Check(side.Grades[2] == 10 && side.Grades[parts - 3] == 40, "TB-SIDE1", $"grades {side.Grades[2]} % and {side.Grades[parts - 3]} %");
            Check(side.Bands[2] == (int)SkiSlopeClassifier.BandOf(0.1f) && side.Bands[parts - 3] == (int)SkiSlopeClassifier.BandOf(0.4f) && side.Bands[2] < side.Bands[parts - 3], "TB-SIDE1", "the bands are the rater's");

            TrailShape up = Line(600f, true);
            Check(TrailSideRules.Of(up, TrailRules.Profile(up, two), prof.MaxGrade, two).Equals(side), "TB-SIDE2", "drawn uphill reads as drawn downhill");

            // 5 km at 8 % with one step of 30 m at 60 %
            Func<float2, float> step = p => 1000f - 0.08f * p.x - 0.52f * math.clamp(p.x - 2510f, 0f, 30f);
            TrailShape far = Line(5000f, false);
            TrailProfile fp = TrailRules.Profile(far, step);
            TrailSide fs = TrailSideRules.Of(far, fp, fp.MaxGrade, step);
            Check(fs.Grades.Length == TrailSideRules.MaxParts && fs.Grades.Max() == (int)math.round(fp.MaxGrade * 100f) && fp.MaxGrade > 0.55f, "TB-SIDE3",
                  $"{fs.Grades.Length} parts, the steepest {fs.Grades.Max()} % is the profile's {fp.MaxGrade:P0}");
            Check(fs.Bands.Max() == (int)SkiSlopeClassifier.BandOf(fp.MaxGrade), "TB-SIDE3", "the picture holds the ground band of the steepest pitch");
            Check(fp.Band == SlopeBand.Black && fp.Band < SkiSlopeClassifier.BandOf(fp.MaxGrade), "TB-SIDE3", "30 m at 60 % rate the trail black, one band under that ground");
            foreach (float shown in new[] { 0.38f, 0.42f })
                Check(TrailSideRules.Of(down, prof, shown, two).Grades.Max() == (int)math.round(shown * 100f), "TB-SIDE3", $"rated {shown:P0}: no part is steeper, one is as steep");

            Check(TrailSideRules.Parts(5f) == 1 && TrailSideRules.Parts(120f) == 10 && TrailSideRules.Parts(99999f) == TrailSideRules.MaxParts, "TB-SIDE4", "1, 10 and the most parts");
            Check(ReferenceEquals(TrailSideRules.Of(null, prof, 0.4f, two), TrailSide.None) && ReferenceEquals(TrailSideRules.Of(down, prof, 0.4f, null), TrailSide.None) &&
                  ReferenceEquals(TrailSideRules.Of(new TrailShape(1), default, 0f, two), TrailSide.None), "TB-SIDE4", "no shape, no terrain, a click: none");
            Check(TrailSideRules.Of(down, prof, prof.MaxGrade, two).Equals(side) && !side.Equals(fs) && !side.Equals(null), "TB-SIDE4", "equal by content");
        }
    }
}
