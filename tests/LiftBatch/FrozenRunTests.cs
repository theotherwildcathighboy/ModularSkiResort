// On a save whose 1.0.x runs wait for the conversion, the frozen old runs take no new skier (the patrol's rule too).
// Where-tags `LH163-*`.
// - LH163-RULE   HazardRules.LegacyRoutesSkiers: an old run takes skiers unless it is out of service (frozen); the catalog's Open still
//                closes it; the trail rule (RoutesSkiers) reads the snow, never the freeze.
// - LH163-GRAPH  the chain in the pure graph: a trail A that ends onto an old run B chains onto B while B is in service, and has no Run
//                exit onto it while B is frozen (WithOpen keeps exits onto open targets only); A's end then falls to its lift base. After
//                the conversion B's trail routes as before.
// - LH163-TOP    a chairlift top whose only run is a frozen old run blocks boarding (TopBlocksBoarding: the same as a closed trail); a
//                tram never does; a top with a frozen old run and an open trail keeps boarding.
// - LH163-SRC    the wiring: the carrier reads LegacyRoutesSkiers with TrailSystem.IsOutOfService, re-syncs on TrailSystem.FrozenVersion,
//                logs "Skiers [frozen]" after the timer; SetFrozen bumps the version only when the set changes.
// - LH163-SWEEP  PatrolSweepRules.SweepTrail: a cat track (1.1 or 1.0.x) never counts as a sweep trail; the sweep drops cat
//                tracks at the call and never registers or hands one out at a top (a plain descent may still use one).
// - LH163-RETROFIT  SubObjectRetrofitSystem runs no pass between a load's preload and its completion; its [rows] lines name
//                the load's totals.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class FrozenRunTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Rule(check);
            Graph(check);
            Top(check);
            Sources(check);
            Sweep(check);
        }

        private static void Sweep(Func<bool, string, string, bool> check)
        {
            const string W = "r163/LH163-SWEEP";
            check(PatrolSweepRules.SweepTrail(false, true) && !PatrolSweepRules.SweepTrail(true, true) && !PatrolSweepRules.SweepTrail(true, false) &&
                  !PatrolSweepRules.SweepTrail(false, false), W, "SweepTrail: a cat track counts, or an open trail does not");
            string sweep = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs"));
            check(sweep.Contains("area.CatTracksAtCall += runs.RemoveAll(r => !PatrolSweepRules.SweepTrail(IsCatTrack(r), true));") &&
                  sweep.Contains("if (!PatrolSweepRules.SweepTrail(IsCatTrack(runs[i]), true))") &&
                  sweep.Contains("return trail.m_Kind == TrailRules.TrailCatTrack;") && sweep.Contains("row.Features.IsCatTrack"), W,
                  "the sweep does not drop cat tracks (1.1 and 1.0.x) at the call and at a top");
            // PickTrail's cat track branch never registers the run (no m_Trails write before its continue)
            int at = sweep.IndexOf("if (!PatrolSweepRules.SweepTrail(IsCatTrack(runs[i]), true))", StringComparison.Ordinal);
            int cont = at < 0 ? -1 : sweep.IndexOf("continue;", at, StringComparison.Ordinal);
            check(at >= 0 && cont > at && !sweep.Substring(at, cont - at).Contains("m_Trails["), W, "PickTrail registers a cat track");

            // The retrofit passes stop at a load's preload until its completion, and both [rows] lines carry the load's totals
            const string WR = "r163/LH163-RETROFIT";
            string retro = File.ReadAllText(Path.Combine(Dir, "SubObjectRetrofitSystem.cs"));
            int pre = retro.IndexOf("protected override void OnGamePreload(", StringComparison.Ordinal);
            int preEnd = pre < 0 ? -1 : retro.IndexOf('}', pre);
            check(pre >= 0 && preEnd > pre && retro.Substring(pre, preEnd - pre).Contains("m_Game = false;"), WR,
                  "the retrofit does not stop its passes at a load's preload (a pass ran on the old load's counters)");
            check(retro.Split("({m_Looked} this load, {m_Asked} rebuilt").Length == 3, WR, "a [rows] line lacks the load's totals");
        }

        private static void Rule(Func<bool, string, string, bool> check)
        {
            const string W = "r163/LH163-RULE";
            check(HazardRules.LegacyRoutesSkiers(true, false), W, "an old run in service takes no skier");
            check(!HazardRules.LegacyRoutesSkiers(true, true), W, "a frozen old run still takes new skiers");
            check(!HazardRules.LegacyRoutesSkiers(false, false) && !HazardRules.LegacyRoutesSkiers(false, true), W,
                  "the catalog's Open no longer closes an old run");
            int snow = HazardRules.FlagSnowOpen;
            check(HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, snow) && !HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, 0) &&
                  HazardRules.RoutesSkiers(true, TrailRules.TrailBowl, 0) && !HazardRules.RoutesSkiers(true, TrailRules.TrailCatTrack, 0) &&
                  HazardRules.RoutesSkiers(true, TrailRules.TrailCatTrack, snow),
                  W, "the trail rule changed");
        }

        private static GraphRun R(float ax, float az, float bx, float bz, float endY, int group) =>
            new GraphRun { Shape = TrailRules.Line(new float2(ax, az), new float2(bx, bz), 30f), EndY = endY, Band = 2, Group = group };

        private static void Graph(Func<bool, string, string, bool> check)
        {
            const string W = "r163/LH163-GRAPH";
            // A (a 1.1 trail): (0, 1000) -> (0, 500), end y 1500; B (an old run): (0, 495) -> (0, 0), end y 1300; a lift base at (0, -40)
            // and one at A's end side (60, 500) so A's end still reaches a lift when B is closed.
            var lifts = new List<GraphLift>
            {
                new GraphLift { Base = new float2(0f, -40f), BaseY = 1295f, Top = new float2(0f, 760f), TopY = 1595f },
                new GraphLift { Base = new float2(40f, 500f), BaseY = 1498f, Top = new float2(40f, 1300f), TopY = 1800f },
            };
            foreach (bool frozen in new[] { false, true })
            {
                var runs = new List<GraphRun> { R(0, 1000, 0, 500, 1500, 1000), R(0, 495, 0, 0, 1300, 1001) };
                runs[0].Open = HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, HazardRules.FlagSnowOpen);
                runs[1].Open = HazardRules.LegacyRoutesSkiers(true, frozen);
                RunGraph g = SkiRunGraphRules.WithOpen(SkiRunGraphRules.BuildGeometry(runs, lifts), runs);
                RunExit a = g.First(0, RunExitKind.Run);
                if (!frozen)
                    check(a.Kind == RunExitKind.Run && a.Target == 1, W, $"in service: A does not chain onto the old run B ({a.Kind} {a.Target})");
                else
                {
                    check(a.Kind == RunExitKind.None, W, $"frozen: A still chains onto the old run B ({a.Kind} {a.Target})");
                    RunExit home = g.First(0, RunExitKind.LiftBase);
                    check(home.Kind == RunExitKind.LiftBase && home.Target == 1 && g.ReachesLift[0], W,
                          $"frozen: A's end does not fall to the lift base beside it ({home.Kind} {home.Target})");
                }
            }
        }

        private static void Top(Func<bool, string, string, bool> check)
        {
            const string W = "r163/LH163-TOP";
            int all = 0, open = 0, timed = 0;
            HazardRules.TallyTopRun(HazardRules.LegacyRoutesSkiers(true, true), false, ref all, ref open, ref timed);
            check(HazardRules.TopBlocksBoarding(all, open, 0, false), W, "a chairlift whose only run is frozen keeps boarding (pointless laps)");
            check(!HazardRules.TopBlocksBoarding(all, open, 0, true), W, "a tram is blocked by a frozen run (it is a sightseeing ride)");
            check(!HazardRules.TopWaitsForOpening(all, open, timed, 0, false), W, "a frozen run reads as a timed morning opening");
            HazardRules.TallyTopRun(HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, HazardRules.FlagSnowOpen), false, ref all, ref open, ref timed);
            check(!HazardRules.TopBlocksBoarding(all, open, 0, false), W, "a top with a frozen old run and an open trail blocks boarding");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r163/LH163-SRC";
            string carrier = File.ReadAllText(Path.Combine(Dir, "SkiCarrierSystem.cs"));
            string convert = File.ReadAllText(Path.Combine(Dir, "TrailSystem.Convert.cs"));
            check(carrier.Contains("HazardRules.LegacyRoutesSkiers(row.Open, frozen)") && carrier.Contains("m_Trails.IsOutOfService(row.Entity)"), W,
                  "the carrier does not read the frozen old runs through LegacyRoutesSkiers");
            check(carrier.Contains("m_Trails.FrozenVersion != m_SyncedFrozen") && carrier.Contains("m_SyncedFrozen = m_Trails.FrozenVersion;"), W,
                  "the carrier does not re-sync when the frozen set changes");
            check(carrier.Contains("Skiers [frozen]") && carrier.Contains("Mod.Log.Info(m_FrozenLine);"), W,
                  "no \"Skiers [frozen]\" line, or it is not written after the timer");
            check(convert.Contains("if (next.SetEquals(m_Frozen))") && convert.Contains("FrozenVersion++;"), W,
                  "SetFrozen does not bump FrozenVersion on a change (or bumps it on every call)");
        }
    }
}
