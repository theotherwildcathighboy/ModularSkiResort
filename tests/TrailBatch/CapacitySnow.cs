// What the limits of the grooming sheds and pump houses do to one trail's snow (TrailSnowModel.FreeTopUp, GroomLimited, GunShare).
//   TB-CS1a..d  the free groomer snow: off, a groomed trail without guns makes no snow and stays closed on bare ground; it opens on
//               20 in of natural snow; on (the grace) nothing changes; the grooming and lights bill is the same either way
//   TB-CS2a..d  the grooming window: only the segments in it get the pass, once a night; an empty window grooms nothing; the next night's
//               window grooms again; a model without limits keeps the plan's own interval
//   TB-CS3a..d  the gun share: half the pumps build half the snow and bill half the area, none build nothing; the wanted area does not
//               depend on the share; a full share is bit equal to a model without limits

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void CapacitySnowTests()
        {
            // TB-CS1
            TrailSnowModel on = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagLights, 1000f, 60f);
            TrailSnowModel off = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagLights, 1000f, 60f);
            TrailSnowModel snowed = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagLights, 1000f, 60f);
            off.FreeTopUp = snowed.FreeTopUp = false;
            uint f1 = 1, f2 = 1, f3 = 1;
            float[] bare = Fill(on.Count, 0f), deep = Fill(on.Count, 1.8f);
            SnowRun(on, 48f, -6f, 500f, bare, ref f1, false, true);
            SnowRun(off, 48f, -6f, 500f, bare, ref f2, false, true);
            SnowRun(snowed, 48f, -6f, 500f, deep, ref f3, false, true);
            Check(off.Made.Max() == 0f && off.State != RunSnowState.Open && !TrailSnowRules.AnyMaking(off), "TB-CS1a",
                $"without the free top-up a groomed trail on bare ground makes no snow ({off.Made.Max():F2} m, {off.State})");
            Check(snowed.State == RunSnowState.Open && snowed.MeanDepthM >= RunSnowRules.NaturalSkiableDepthM, "TB-CS1b",
                $"it opens on natural snow ({snowed.MeanDepthM:F2} m)");
            Check(on.State == RunSnowState.Open && Near(on.Made.Min(), RunSnowRules.GroomedTargetDepthM, 0.02f), "TB-CS1c",
                $"with the top-up (the grace) it reaches {on.Made.Min():F2} m, as before");
            RunUpkeep a = TrailSnowRules.Upkeep(on, true), b = TrailSnowRules.Upkeep(off, true);
            Check(a.Grooming == b.Grooming && a.Lights == b.Lights && a.Snowmaking == b.Snowmaking && a.Grooming > 0f, "TB-CS1d",
                $"the bill is the same with and without the top-up (grooming {a.Grooming:F0}, lights {a.Lights:F0})");

            // TB-CS2
            TrailSnowModel g = SnowLine(400f, 30f, TrailRules.TrailGroomed, 0, 1000f, 60f);
            g.FreeTopUp = false;
            g.GroomLimited = true;
            uint f = 1;
            SnowRun(g, 12f, -6f, 500f, deep, ref f, false, true);
            Check(g.GroomFrame.All(x => x == 0), "TB-CS2a", "an empty window grooms nothing");
            g.GroomFromM = 100f;
            g.GroomToM = 200f;
            SnowRun(g, 3f, -6f, 500f, deep, ref f, false, true);
            int[] first = g.GroomFrame.ToArray();
            SnowRun(g, 6f, -6f, 500f, deep, ref f, false, true);
            bool window = Enumerable.Range(0, g.Count).All(i => first[i] != 0 == (g.AtM[i] >= 100f && g.AtM[i] < 200f));
            Check(window && first.Count(x => x != 0) == 10 && first.SequenceEqual(g.GroomFrame), "TB-CS2b",
                $"a 100 m window grooms its 10 segments once in the night ({first.Count(x => x != 0)})");
            SnowRun(g, 10f, -6f, 500f, deep, ref f, true, false);
            SnowRun(g, 5f, -6f, 500f, deep, ref f, false, true);
            Check(Enumerable.Range(0, g.Count).All(i => first[i] == 0 ? g.GroomFrame[i] == 0 : g.GroomFrame[i] != first[i]), "TB-CS2c",
                "the next night grooms the same window again");
            TrailSnowModel two = SnowLine(400f, 30f, TrailRules.TrailGroomed, 1 << 4, 1000f, 60f);   // every second night
            uint t = 1;
            SnowRun(two, 12f, -6f, 500f, deep, ref t, false, true);
            int stamp = two.GroomFrame[0];
            SnowRun(two, 12f, -6f, 500f, deep, ref t, true, false);
            SnowRun(two, 10f, -6f, 500f, deep, ref t, false, true);
            Check(stamp != 0 && two.GroomFrame[0] == stamp, "TB-CS2d", "without limits the plan's own interval holds: no pass on the night after");

            // TB-CS3
            TrailSnowModel[] m = new TrailSnowModel[4];
            float[] share = { 1f, 0.5f, 0f, 1f };
            for (int k = 0; k < 4; k++)
            {
                m[k] = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 60f);
                if (k < 3)
                    m[k].GunShare = share[k];
                uint fk = 1;
                SnowRun(m[k], 0.75f, -6f, 500f, bare, ref fk, false, true);
            }
            Check(m[0].Made.SequenceEqual(m[3].Made) && m[0].MakingAreaM2 == m[3].MakingAreaM2, "TB-CS3a", "a full share is the model without limits");
            Check(m[1].Made.Max() > 0f && Near(m[1].Made[5] / m[0].Made[5], 0.5f, 0.03f) && Near(m[1].MakingAreaM2, m[0].MakingAreaM2 / 2f, 1f), "TB-CS3b",
                $"half the pumps build half the snow ({m[1].Made[5]:F2} of {m[0].Made[5]:F2} m) and bill half the area");
            Check(m[2].Made.Max() == 0f && m[2].MakingAreaM2 == 0f && !TrailSnowRules.AnyMaking(m[2]), "TB-CS3c", "no pump: no snow, no bill, no plume");
            Check(m.All(x => Near(x.WantAreaM2, x.PlanAreaM2, 1f)), "TB-CS3d", "every one of them wants its whole area, whatever it gets");
        }
    }
}
