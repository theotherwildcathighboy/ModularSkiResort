// The mid station rules (MidStationRules). Where-tags `mid/...`.
// MS-1 the mate's place: front to front, turned around, on the same level, for any turn of the partner; the mate's mate is the start
// MS-2 what counts as a pair: the snapped pair, small errors by hand, and what is too far off
// MS-3 pairs among many stations: one partner each, the nearer one, never two lifts of another type
// MS-4 the snap: in reach only, the other role only, the nearest free front
// MS-5 carrying a station's parts to the snapped place keeps them where they are in the station
// MS-6 the ground behind an upper base: level and normal hills fit, a wall does not, and a steeper hill never fits better
// MS-9 summer: open for a pair that appears in play, closed for one that a save brings; it runs only with both lifts complete and open
// MS-10 the wiring, by source text

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class MidStationTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        private static readonly StationDef s_Base = SkiCatalog.StationByPrefab(SkiCatalog.Names.StationGondolaBase);
        private static readonly StationDef s_Top = SkiCatalog.StationByPrefab(SkiCatalog.Names.StationGondolaTop);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Ms1Mate();
            Ms2Pair();
            Ms3Pairs();
            Ms4Snap();
            Ms5Carry();
            Ms6Ground();
            Ms7Guests();
            Ms8Seam();
            Ms9Summer();
            Ms10Source();
        }

        private static void Check(bool ok, string where, string msg) => s_Check(ok, "mid/" + where, msg);

        private static MidStationRules.Pose At(float x, float y, float z, float yawDeg) => new MidStationRules.Pose
            { Position = new float3(x, y, z), Rotation = quaternion.RotateY(math.radians(yawDeg)) };

        private static MidStationRules.Station<int> S(int id, bool isBase, MidStationRules.Pose at) =>
            new MidStationRules.Station<int> { Id = id, IsBase = isBase, At = at, Def = isBase ? s_Base : s_Top };

        private static void Ms1Mate()
        {
            for (int yaw = 0; yaw < 360; yaw += 35)
            {
                MidStationRules.Pose top = At(1200f, 640f, -900f, yaw);
                MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base);
                float2 lower = StationAlign.Axis(top.Rotation), upper = StationAlign.Axis(bas.Rotation);
                Check(math.dot(lower, upper) < -0.99999f, "mate", $"yaw {yaw}: the two lines do not leave in opposite directions");
                Check(math.abs(math.distance(top.Position.xz, bas.Position.xz) - 32.05f) < 0.01f, "mate", $"yaw {yaw}: centers {math.distance(top.Position.xz, bas.Position.xz)} m apart");
                Check(math.dot(bas.Position.xz - top.Position.xz, upper) > 0f, "mate", $"yaw {yaw}: the upper base stands on the lower line's side");
                Check(bas.Position.y == top.Position.y, "mate", $"yaw {yaw}: another level");
                MidStationRules.Pose back = MidStationRules.MatePose(bas, s_Base, s_Top);
                Check(math.distance(back.Position, top.Position) < 0.02f, "mate", $"yaw {yaw}: the mate's mate stands {math.distance(back.Position, top.Position)} m off");
                Check(MidStationRules.IsPair(top, s_Top, bas, s_Base), "mate", $"yaw {yaw}: the snapped pair is no pair");
            }
        }

        private static void Ms2Pair()
        {
            MidStationRules.Pose top = At(0f, 500f, 0f, 0f);
            MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base);
            bool Moved(float gap, float side, float up, float yaw) => MidStationRules.IsPair(top, s_Top, new MidStationRules.Pose
            {
                Position = bas.Position + new float3(side, up, gap),
                Rotation = math.mul(bas.Rotation, quaternion.RotateY(math.radians(yaw))),
            }, s_Base);
            Check(Moved(3.5f, 0f, 0f, 0f) && Moved(0f, 1.9f, 0f, 0f) && Moved(0f, 0f, 1.4f, 0f) && Moved(0f, 0f, 0f, 4.5f) && Moved(0f, 0f, 0f, -4.5f), "pair", "a small error by hand breaks the pair");
            Check(!Moved(4.5f, 0f, 0f, 0f) && !Moved(-1.5f, 0f, 0f, 0f), "pair", "the gap has no limit");
            Check(!Moved(0f, 2.5f, 0f, 0f) && !Moved(0f, 0f, 2f, 0f) && !Moved(0f, 0f, 0f, 6f), "pair", "offset, step or turn has no limit");
            Check(!Moved(0f, 0f, 0f, 180f), "pair", "an upper base facing the wrong way is a pair");
            Check(!MidStationRules.IsPair(bas, s_Base, top, s_Top), "pair", "base and top swapped is a pair");
            StationDef tram = SkiCatalog.StationByPrefab(SkiCatalog.Names.StationTramBase);
            Check(!MidStationRules.CanBeHalf(tram) && !MidStationRules.CanBeHalf(null), "pair", "another lift type can be half of a mid station");
        }

        private static void Ms3Pairs()
        {
            MidStationRules.Pose top = At(0f, 500f, 0f, 20f);
            MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base);
            MidStationRules.Pose nearly = bas;
            nearly.Position += math.mul(bas.Rotation, new float3(0f, 0f, -3f));   // 3 m farther up the hill, overlapping the right one
            var pairs = new List<MidStationRules.Pair<int>>();
            MidStationRules.FindPairs(new[] { S(1, true, At(0f, 400f, -800f, 0f)), S(2, false, top), S(3, true, nearly), S(4, true, bas), S(5, false, At(300f, 700f, 900f, 0f)) }, pairs);
            Check(pairs.Count == 1 && pairs[0].Top == 2 && pairs[0].Base == 4, "pairs", $"{pairs.Count} pair(s), expected the nearer base only");
            MidStationRules.Pose top2 = At(500f, 900f, 1000f, 200f);
            MidStationRules.FindPairs(new[] { S(2, false, top), S(4, true, bas), S(6, false, top2), S(7, true, MidStationRules.MatePose(top2, s_Top, s_Base)) }, pairs);
            Check(pairs.Count == 2, "pairs", $"two mid stations in a chain read as {pairs.Count}");
            MidStationRules.FindPairs(new MidStationRules.Station<int>[0], pairs);
            Check(pairs.Count == 0, "pairs", "no stations, but a pair");
        }

        private static void Ms4Snap()
        {
            MidStationRules.Pose top = At(0f, 500f, 0f, 60f);
            MidStationRules.Pose mate = MidStationRules.MatePose(top, s_Top, s_Base);
            var one = new[] { S(2, false, top) };
            Check(MidStationRules.TrySnap(s_Base, mate.Position.xz + new float2(7f, 7f), one, id => false, out MidStationRules.Pose at, out int partner) &&
                  partner == 2 && math.distance(at.Position, mate.Position) < 1e-3f, "snap", "a base near the front does not snap");
            Check(!MidStationRules.TrySnap(s_Base, mate.Position.xz + new float2(9f, 9f), one, id => false, out _, out _), "snap", "snaps from too far");
            Check(!MidStationRules.TrySnap(s_Base, mate.Position.xz, one, id => id == 2, out _, out _), "snap", "snaps to a taken front");
            Check(!MidStationRules.TrySnap(s_Top, mate.Position.xz, one, id => false, out _, out _), "snap", "a top snaps to a top");
            Check(!MidStationRules.TrySnap(SkiCatalog.StationByPrefab(SkiCatalog.Names.StationTramBase), mate.Position.xz, one, id => false, out _, out _), "snap", "a tram station snaps");
            var two = new[] { S(2, false, top), S(3, false, At(6f, 510f, 0f, 60f)) };
            MidStationRules.TrySnap(s_Base, mate.Position.xz + new float2(5f, 0f), two, id => false, out _, out partner);
            Check(partner == 3, "snap", "not the nearest front");
            MidStationRules.Pose bas = At(40f, 300f, 70f, 10f);
            Check(MidStationRules.TrySnap(s_Top, MidStationRules.MatePose(bas, s_Base, s_Top).Position.xz, new[] { S(9, true, bas) }, id => false, out at, out _) &&
                  MidStationRules.IsPair(at, s_Top, bas, s_Base), "snap", "a top does not snap to a base");
        }

        private static void Ms5Carry()
        {
            MidStationRules.Pose from = At(105f, 480f, 220f, 77f), to = At(100f, 495f, 230f, 191f);
            float3 local = new float3(-6f, 0.5f, -14.5f);
            float3 before = from.Position + math.mul(from.Rotation, local), after = to.Position + math.mul(to.Rotation, local);
            Check(math.distance(MidStationRules.Carry(before, from, to), after) < 1e-3f, "carry", "a part moves inside its station");
            Check(math.abs(math.dot(MidStationRules.Carry(from.Rotation, from, to).value, to.Rotation.value)) > 0.99999f, "carry", "the turn is lost");
        }

        private static void Ms7Guests()
        {
            // lodge in the valley: 100 m from the lower base, 1,500 m from the mid station
            Check(MidStationRules.GoesOnDown(true, false, 1500f, 100f), "guests", "a skier on the way home stays at the mid station");
            Check(!MidStationRules.GoesOnDown(false, false, 1500f, 100f), "guests", "a skier with day left leaves the upper half");
            Check(MidStationRules.GoesOnDown(false, true, 1500f, 100f), "guests", "a sightseer who saw the summit rides up again");
            Check(!MidStationRules.GoesOnDown(true, false, 80f, 1500f) && !MidStationRules.GoesOnDown(false, true, 80f, 1500f), "guests", "a guest of a lodge at the mid station rides past it");
            Check(MidStationRules.GoesOnUp(true, true, true, true), "guests", "a sightseer does not change up");
            Check(!MidStationRules.GoesOnUp(false, true, true, true), "guests", "a skier is taken past the trails");
            Check(!MidStationRules.GoesOnUp(true, false, true, true) && !MidStationRules.GoesOnUp(true, true, false, true) && !MidStationRules.GoesOnUp(true, true, true, false),
                  "guests", "up at the end of the day, to a closed lift, or too late");
        }

        private static void Ms9Summer()
        {
            Check(MidStationRules.OpensInSummer(firstPass: false), "summer", "a new pair stands in summer");
            Check(!MidStationRules.OpensInSummer(firstPass: true), "summer", "a pair of an old save starts to cost its full upkeep");
            for (int bits = 0; bits < 32; bits++)
            {
                bool Bit(int i) => (bits & (1 << i)) != 0;
                Check(MidStationRules.RunsInSummer(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4)) == (bits == 7), "summer",
                      $"switch {Bit(0)}, complete {Bit(1)} {Bit(2)}, closed {Bit(3)} {Bit(4)}: wrong answer");
            }
        }

        private static void Ms10Source()
        {
            string Of(string file)
            {
                string dir = AppContext.BaseDirectory;
                while (dir != null && !Directory.Exists(Path.Combine(dir, "mod", "SkiResortMod", "Systems")))
                    dir = Path.GetDirectoryName(dir);
                return dir == null ? "" : File.ReadAllText(Path.Combine(dir, "mod", "SkiResortMod", "Systems", file)).Replace("\r\n", "\n");
            }
            void Has(string file, string text, string msg) => Check(Of(file).Contains(text), "source", file + ": " + msg);
            Has("StationLvStubProbe.cs", "mid += MidStationSystem.IsFed(em, station) ? 1 : 0;", "a fed base is not counted as supplied");
            Has("SkiResortStatsSystem.cs", "MidStationSystem.IsFed(EntityManager, lift.Entity)", "the hub's reason does not know the feed");
            Has("MidStationSystem.cs", "m_Census.Builds == 0", "a pass runs before the census has its stations");
            Has("MidStationSystem.cs", "for (int n = 0; n < m_Stub.Count; n++)", "only one stub node is read");
            Check(!Of("MidStationSystem.cs").Contains("EntityManager.TryGetComponent(s, out Transform"), "source", "a Transform read waits for the writers");
            Has("SkiCarrierSystem.Graph.cs", "SyncSights();", "a change of the season does not reach the graph");
            Has("SkiLiftChargeSystem.cs", "lc.Sights && (lc.SeasonClosed || !areaKnown)", "a load in summer blocks the top until the season is known");
            Has("SkiLiftChargeSystem.cs", "!m_Riders.IsLiftClosedForRiders(b, top)", "a fare is taken while nobody can board");
            Has("ChairPinSystem.cs", "s_MidSeam = false;", "the seam test stays on after a load");
        }

        /// <summary>Two loops in step: whenever a cabin of one passes the seam, a cabin of the other does, at any clock.</summary>
        private static void Ms8Seam()
        {
            double worst = 0.0;
            foreach ((double l1, int n1, double s1, double f1, double l2, int n2, double s2, double f2) in new[]
                     { (3120.4, 85, 1561.0, 12.3, 2210.7, 60, 2195.2, 0.0), (2400.0, 66, 1203.7, 35.9, 5031.9, 137, 5017.0, 20.0) })
            {
                double p1 = l1 / n1, p2 = l2 / n2;
                Check(MidSeamRules.Meet(5.5, p1, s1, f1, p2, s2, f2, out MidSeamRules.Beat b), "seam", $"pitches {p1:F1} and {p2:F1} m do not meet");
                Check(Math.Abs(b.UpperFirstM - f2) <= 0.5 * p2 + 1e-9, "seam", $"the upper cabins move {Math.Abs(b.UpperFirstM - f2):F1} m, more than half a pitch");
                Check(Math.Abs(p1 / b.LowerMps - p2 / b.UpperMps) < 1e-12, "seam", "not the same seconds between cabins");
                foreach (double clock in new[] { 0.0, 7.3, 86400.0, 4.0e6 })
                {
                    // seconds until the next cabin of each loop reaches the seam
                    double Next(double pitch, double seam, double first, double v)
                    {
                        double left = (seam - first - v * clock) / pitch;
                        return (left - Math.Floor(left)) * pitch / v;
                    }
                    double t1 = Next(p1, s1, f1, b.LowerMps), t2 = Next(p2, s2, b.UpperFirstM, b.UpperMps), beat = p1 / b.LowerMps;
                    double off = Math.Abs(t1 - t2);
                    worst = Math.Max(worst, Math.Min(off, beat - off));
                }
                Check(MidSeamRules.Meet(5.5, p1, s1, f1, p2, s2, b.UpperFirstM, out MidSeamRules.Beat again) && Math.Abs(again.UpperFirstM - b.UpperFirstM) < 1e-9, "seam",
                      "a second rebuild moves the cabins again");
            }
            Check(worst < 1e-5, "seam", $"the loops miss each other by {worst:E1} s");
            Check(!MidSeamRules.Meet(5.5, 30.0, 0.0, 0.0, 45.0, 0.0, 0.0, out _), "seam", "pitches of 30 and 45 m run in step");
            Check(!MidSeamRules.Meet(5.5, 0.0, 0.0, 0.0, 45.0, 0.0, 0.0, out _) && !MidSeamRules.Meet(0.0, 30.0, 0.0, 0.0, 30.0, 0.0, 0.0, out _), "seam", "no pitch or no speed runs in step");
            Report.Add($"seam: two loops meet within {worst:E1} s");
        }

        private static void Ms6Ground()
        {
            // The lot front stands on the hill at the station's height, and the hill climbs toward the upper lift (local -z).
            bool Fits(float grade) => MidStationRules.BaseFits(s_Base, 500f, (z, x) => 500f + grade * (s_Base.FrontLocalZ - z));
            bool before = true;
            var row = new System.Text.StringBuilder();
            for (int g = -40; g <= 100; g += 5)
            {
                bool fits = Fits(g / 100f);
                row.Append(g).Append(fits ? "+ " : "- ");
                Check(before || !fits || g <= 0, "ground", $"a {g} % hill fits, a flatter one does not");
                if (g >= 0)
                    before = fits;
            }
            Report.Add("ground by grade in %, + = a gondola can leave: " + row);
            Check(Fits(0f) && Fits(0.15f) && Fits(0.25f), "ground", "a normal hill does not fit");
            Check(!Fits(1f), "ground", "a 100 % wall fits");
            Check(MidStationRules.BaseFits(s_Base, 500f, (z, x) => z > -30f ? 500f : 500f + 0.3f * (-30f - z)), "ground", "a shelf in front of a hill does not fit");
        }
    }
}
