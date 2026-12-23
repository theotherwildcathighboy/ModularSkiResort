// r78 (the r77 check: `Riders [cost]` spikes of 28.68 ms at a load and 19.73 ms at the season-end closing; "100 on vehicles of other
// rounds' kinds left alone" at the noon reload).
// - CR-13 the base-lane ladder as the game runs it (SkiCustodyRules.SearchRings): one search per ring, nearest first, stopping at the
//         first ring with a lane; the same ring and lanes as one 1600 m search cut by WidenToWalkLanes, and the searched area
// - CR-14 the load's adoption names what it leaves alone (SkiCustodyRules.LoadSkipOf): kind 6 is the ski carrier system's
// - BW-13 the boot walk route build budget (BootWalkRules.AskRoute): one build per frame, a stale route of the same lift list is used
//         once more, a missing one waits, the load's walker adoption always builds
// - R78-SRC the wiring: the ring search in BaseLanes, the lazy base lanes in PickSpot, the warm's base choice, the budget in RouteOf,
//           the cost line's route field, the load line's wording

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class BaseLaneTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private const string Dir = "mod/SkiResortMod/Systems";

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Cr13Rings();
            Cr14LoadSkip();
            Bw13Budget();
            Sources();
            s_Check = null;
        }

        private static SkiCustodyRules.WalkLane Line(float x0, float z0, float x1, float z1)
        {
            var a = new float3(x0, 300f, z0);
            var d = new float3(x1, 300f, z1);
            return new SkiCustodyRules.WalkLane(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d, true);
        }

        // CR-13
        private static void Cr13Rings()
        {
            const string W = "custody/CR-13";
            var at = new float3(0f, 300f, 0f);
            // the game's AddLanesAround: the lanes whose nearest point lies within range (xz); the searched box is (2 range)^2
            double area = 0.0;
            List<SkiCustodyRules.WalkLane> world = null;
            Action<float, List<SkiCustodyRules.WalkLane>> search = (range, into) =>
            {
                area += 4.0 * range * range;
                foreach (SkiCustodyRules.WalkLane l in world)
                    if (math.distance(SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, at, out _).xz, at.xz) <= range)
                        into.Add(l);
            };
            double full = 4.0 * 1600.0 * 1600.0;
            int runs = 0, bad = 0;
            var rnd = new Unity.Mathematics.Random(78u);
            for (int t = 0; t < 400; t++)
            {
                world = new List<SkiCustodyRules.WalkLane>();
                int n = rnd.NextInt(0, 12);
                for (int i = 0; i < n; i++)
                {
                    float r = rnd.NextFloat(20f, 2200f), ang = rnd.NextFloat(0f, 6.2831853f);
                    float2 c = new float2(math.cos(ang), math.sin(ang)) * r, dir = new float2(-math.sin(ang), math.cos(ang)) * rnd.NextFloat(5f, 60f);
                    world.Add(Line(c.x - dir.x, c.y - dir.y, c.x + dir.x, c.y + dir.y));
                }
                var want = new List<SkiCustodyRules.WalkLane>();
                int wantRing = SkiCustodyRules.WidenToWalkLanes(at, world, want);
                var got = new List<SkiCustodyRules.WalkLane>();
                area = 0.0;
                int ring = SkiCustodyRules.SearchRings(search, got, out int searches);
                runs++;
                bool same = ring == wantRing && got.Count == want.Count && searches == (ring < 0 ? 4 : ring + 1);
                for (int i = 0; same && i < got.Count; i++)
                    same = got[i].A.Equals(want[i].A) && got[i].D.Equals(want[i].D);
                if (!same)
                    bad++;
            }
            Check(bad == 0, W, $"SearchRings equals one 1600 m search cut by WidenToWalkLanes in {runs - bad} of {runs} random bases");
            // the searched area by the ring found (the r77 warm searched the full 1600 m box: 20.9 ms)
            float[] walkAt = { 150f, 350f, 700f, 1500f, 3000f };
            string[] share = new string[walkAt.Length];
            for (int i = 0; i < walkAt.Length; i++)
            {
                world = new List<SkiCustodyRules.WalkLane> { Line(walkAt[i], -20f, walkAt[i], 20f) };
                area = 0.0;
                var got = new List<SkiCustodyRules.WalkLane>();
                SkiCustodyRules.SearchRings(search, got, out _);
                share[i] = (area / full).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            }
            Check(share[0] == "0.016" && share[1] == "0.078" && share[2] == "0.328" && share[3] == "1.328" && share[4] == "1.328", W,
                  "searched area against the one 1600 m box, walk lane at 150 / 350 / 700 / 1500 / 3000 m: " + string.Join(" / ", share));
            world = new List<SkiCustodyRules.WalkLane>();
            var none = new List<SkiCustodyRules.WalkLane> { Line(0, 0, 1, 1) };
            Check(SkiCustodyRules.SearchRings(search, none, out int s4) == -1 && none.Count == 0 && s4 == 4, W, "no lane within 1600 m: -1, empty, 4 searches");
        }

        // CR-14
        private static void Cr14LoadSkip()
        {
            const string W = "custody/CR-14";
            Check(SkiCustodyRules.LoadSkipOf(SkiCustodyRules.KindSkiCarrier) == SkiCustodyRules.LoadSkip.SkiCarrier, W, "kind 6: a skier or boot walker, the ski carrier system's");
            Check(SkiCustodyRules.LoadSkipOf(SkiCustodyRules.KindDeckSeat) == SkiCustodyRules.LoadSkip.None, W, "kind 7: adopted");
            for (byte k = SkiCustodyRules.KindChair; k <= SkiCustodyRules.KindHoldingAnchor; k++)
                Check(SkiCustodyRules.LoadSkipOf(k) == SkiCustodyRules.LoadSkip.None, W, "kind " + k + " adopted");
            Check(SkiCustodyRules.LoadSkipOf(0) == SkiCustodyRules.LoadSkip.Unknown && SkiCustodyRules.LoadSkipOf(200) == SkiCustodyRules.LoadSkip.Unknown, W,
                  "kind 0 and a later build's kind: unknown, left alone");
            for (int k = 0; k < 256; k++)
                Check((SkiCustodyRules.LoadSkipOf((byte)k) == SkiCustodyRules.LoadSkip.None) == SkiCustodyRules.AdoptsKind((byte)k), W, "LoadSkipOf agrees with AdoptsKind at " + k);
        }

        // BW-13
        private static void Bw13Budget()
        {
            const string W = "bootwalk/BW-13";
            var B = BootWalkRules.RouteAsk.Build;
            Check(BootWalkRules.RouteBuildsPerFrame == 1, W, "one route build per frame");
            Check(BootWalkRules.AskRoute(true, true, true, 5, false) == BootWalkRules.RouteAsk.Fresh, W, "a fresh kept route: no build, whatever the budget");
            Check(BootWalkRules.AskRoute(false, false, false, 0, false) == B && BootWalkRules.AskRoute(true, false, true, 0, false) == B &&
                  BootWalkRules.AskRoute(true, true, false, 0, false) == B, W, "missing, another lift list, or old: built while the budget lasts");
            Check(BootWalkRules.AskRoute(true, true, false, 1, false) == BootWalkRules.RouteAsk.Stale, W, "budget spent: an old route of the same lift list once more");
            Check(BootWalkRules.AskRoute(false, false, false, 1, false) == BootWalkRules.RouteAsk.Later &&
                  BootWalkRules.AskRoute(true, false, true, 1, false) == BootWalkRules.RouteAsk.Later, W,
                  "budget spent: a missing route or one of another lift list waits (the hidden walk)");
            Check(BootWalkRules.AskRoute(false, false, false, 9, true) == B && BootWalkRules.AskRoute(true, false, true, 9, true) == B, W,
                  "the load's walker adoption always builds");
            // the r77 season-end frame: a lift-list change asks for every lodge / base pair at once (2 lodges x 6 bases, 4 riders each)
            int built = 0, later = 0, frames = 0;
            var have = new HashSet<int>();
            while (have.Count < 12 && frames < 100)
            {
                int thisFrame = 0;
                for (int pair = 0; pair < 12; pair++)
                    for (int rider = 0; rider < 4; rider++)
                    {
                        BootWalkRules.RouteAsk a = BootWalkRules.AskRoute(have.Contains(pair), have.Contains(pair), true, thisFrame, false);
                        if (a == B)
                        {
                            thisFrame++;
                            built++;
                            have.Add(pair);
                        }
                        else if (a == BootWalkRules.RouteAsk.Later)
                            later++;
                    }
                frames++;
            }
            Check(built == 12 && frames == 12, W, $"12 new pairs: one build per frame over {frames} frames ({built} builds, {later} asks waited)");
        }

        // R78-SRC
        private static void Sources()
        {
            const string W = "custody/R78-SRC";
            string core = Path.Combine(Dir, "SkiRiderSystem.cs"), warm = Path.Combine(Dir, "SkiRiderSystem.Warm.cs"), walk = Path.Combine(Dir, "SkiCarrierSystem.BootWalk.cs");
            string cost = Path.Combine(Dir, "SkiFrameCost.cs");
            foreach (string f in new[] { core, warm, walk, cost })
                if (!Check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string c = File.ReadAllText(core), w = File.ReadAllText(warm), b = File.ReadAllText(walk), k = File.ReadAllText(cost);
            Check(c.Contains("SkiCustodyRules.SearchRings((range, into) => AddLanesAround(at, true, into, range, LaneSearchKind.BaseRing), wide, out int _);") &&
                  !c.Contains("SkiCustodyRules.WidenToWalkLanes(at, all, wide);"), W, "BaseLanes searches ring by ring (no 1600 m search up front)");
            int ps = c.IndexOf("private SkiCustodyRules.ReleaseSpot PickSpot(", StringComparison.Ordinal);
            int pe = c.IndexOf("private void RollSpotCaches()", StringComparison.Ordinal);
            string pick = ps > 0 && pe > ps ? c.Substring(ps, pe - ps) : "";
            Check(pick.Length > 0 && pick.Contains("if (spot == SkiCustodyRules.ReleaseSpot.Composed)") &&
                  pick.IndexOf("BaseLanes(baseStation)", StringComparison.Ordinal) > pick.IndexOf("if (spot == SkiCustodyRules.ReleaseSpot.Composed)", StringComparison.Ordinal) &&
                  pick.Contains("PickReleaseSpot(composed, station, null, out point)"), W,
                  "PickSpot reads the base lanes only when the station and near lanes give no spot");
            Check(w.Contains("RollSpotCaches();") && w.Contains("List<SkiCustodyRules.WalkLane> own = StationLanes(b);"), W, "the warm prefers a base with station lanes");
            Check(b.Contains("switch (BootWalkRules.AskRoute(") && b.Contains("m_RouteBuildsThisFrame++;") && b.Contains("RouteOf(m_AdoptLodges[k], host, true)") &&
                  b.Contains("SkiWaitProbe.Routes++;"), W, "RouteOf keeps the budget; the walker adoption forces; the cost probe counts builds");
            Check(k.Contains("boot routes built {Routes} ({RouteMs:F2} ms, {RoutesDeferred} asks left to a later frame)") &&
                  k.Contains("boot walk starts {WalkStarts} of {WalkStartAsks} asks ({WalkStartMs:F2} ms, of it the carrier job wait {CarrierJobWaitMs:F2} ms)") &&
                  b.Contains("SkiWaitProbe.WalkStartMs += SkiFrameCost.Ms(t0);") && b.Contains("SkiWaitProbe.CarrierJobWaitMs += SkiFrameCost.Ms(t0);"), W,
                  "the spike line names the route builds and the boot walk starts (the day section's unexplained share in r77)");
            Check(c.Contains("skiers on runs or boot walks, on ski carriers: the ski carrier system adopts them (its Skiers [load] line)") &&
                  c.Contains("SkiCustodyRules.LoadSkipOf(mark.m_Kind)") && !c.Contains("other rounds' kinds"), W, "the load line says what it leaves alone");
        }
    }
}
