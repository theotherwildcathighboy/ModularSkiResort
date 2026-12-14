// A groomed trail without snow guns has no gun: its groomer tops the pack up to GroomedTargetDepthM while cold (TrailSnowRules.Step,
// PackFor). The top-up is pack built (SegMaking, the ribbon's build look), never a gun state or a snowmaking bill.
//   TB-GT1a  a new groomed trail without guns on a cold gun-season night: the gun state stays Stopped (Seed and every pass)
//   TB-GT1b  the groomer's pack rises to GroomedTargetDepthM and no higher; the build shows while it rises, not once it is reached
//   TB-GT1c  its bill has no snowmaking; a snowmaking twin on the same night runs its guns (Running) and bills them
//   TB-GT1d  the dev snow line names no gun for it (TrailDevUISystem)

using System;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void GroomerTopUpTests()
        {
            var p = TrailSnowRules.PackFor(TrailRules.FeaturesOf(TrailRules.TrailGroomed, 0), 0f, RunSnowRules.DefaultSnowmakingMarginC, out bool builds);
            TrailSnowModel g = SnowLine(400f, 30f, TrailRules.TrailGroomed, 0, 1000f, 60f);
            TrailSnowModel s = SnowLine(400f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 60f);
            var fresh = new SkiTrailSnow[g.Count];
            for (int i = 0; i < fresh.Length; i++)
                fresh[i] = SkiTrailSnow.New(0);
            TrailSnowRules.Seed(g, fresh, p, out _);
            bool seedStopped = g.TrailGun == RunSnowRules.PackGun.Stopped;
            uint frame = 1;
            float[] natural = Fill(g.Count, 0.4f);
            bool everRunning = false, builtWhileLow = false, twinRan = false;
            float most = 0f, groomedSnowBill = 0f, twinSnowBill = 0f;
            for (int k = 0; k < 400; k++)
            {
                frame += (uint)(SnowDt * RunSnowRules.FramesPerGameHour);
                TrailSnowRules.Step(g, SnowEnv(-6f, 500f, false, true, frame), natural, null);
                TrailSnowRules.Step(s, SnowEnv(-6f, 500f, false, true, frame), natural, null);
                everRunning |= g.TrailGun != RunSnowRules.PackGun.Stopped;
                twinRan |= s.TrailGun == RunSnowRules.PackGun.Running;
                groomedSnowBill = Math.Max(groomedSnowBill, TrailSnowRules.Upkeep(g, true).Snowmaking);
                twinSnowBill = Math.Max(twinSnowBill, TrailSnowRules.Upkeep(s, true).Snowmaking);
                float min = g.Made.Min();
                most = Math.Max(most, g.Made.Max());
                if (min < RunSnowRules.GroomedTargetDepthM - 0.01f)
                    builtWhileLow |= TrailSnowRules.AnyMaking(g);
            }
            Check(builds && seedStopped && !everRunning, "TB-GT1a",
                  $"a groomed trail without guns builds (the groomer) but has no gun state: Seed {(seedStopped ? "Stopped" : "not Stopped")}, " +
                  $"{(everRunning ? "a pass set a gun state" : "Stopped through 100 cold night hours")}");
            bool buildAtTarget = TrailSnowRules.AnyMaking(g);   // the last pass, every segment at the target
            float tol = RunSnowRules.HalfQuantum * RunSnowRules.SnowHeightScaleM + 1e-4f;
            Check(builtWhileLow && !buildAtTarget && g.Made.Min() >= RunSnowRules.GroomedTargetDepthM - 0.01f && most <= RunSnowRules.GroomedTargetDepthM + 0.02f + tol,
                  "TB-GT1b", $"the groomer's pack reaches {g.Made.Min():F2}..{most:F2} m (target {RunSnowRules.GroomedTargetDepthM:F2} m); building shows while " +
                  $"it rises ({builtWhileLow}), not once every segment has reached it ({buildAtTarget})");
            RunUpkeep ug = TrailSnowRules.Upkeep(g, true);
            Check(groomedSnowBill == 0f && ug.Grooming > 0f && twinRan && twinSnowBill > 0f, "TB-GT1c",
                  $"no snowmaking bill without guns (grooming {ug.Grooming:F0}, snowmaking at most {groomedSnowBill:F0}); the snowmaking twin's guns ran " +
                  $"({twinRan}), built {s.Made.Max():F2} m and billed up to {twinSnowBill:F0}");
            string dev = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems", "TrailDevUISystem.cs"));
            Check(dev.Contains("f.Snowmaking ? m.TrailGun.ToString() : f.IsPiste && f.Groomed ? \"none (groomer top-up)\" : \"none\"") &&
                  dev.Contains("mean pack (made and groomed)"), "TB-GT1d", "the dev snow line names no gun on a trail without guns and calls Made the pack");
        }
    }
}
