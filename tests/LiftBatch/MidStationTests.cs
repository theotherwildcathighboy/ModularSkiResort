// The mid station rules (MidStationRules). Where-tags `mid/...`.
// MS-1 the mate's place: front to front, turned around, on the same level, for any turn of the partner; the mate's mate is the start
// MS-2 what counts as a pair: the snapped pair, small errors by hand, and what is too far off
// MS-3 pairs among many stations: one partner each, the nearer one, never two lifts of another type
// MS-4 the snap: in reach only, the other role only, the nearest free front
// MS-5 a station's parts keep their place in it; MS-6 the ground behind an upper base: normal hills fit, a wall does not
// MS-9 summer: open for a pair that appears in play, closed for one that a save brings; it runs only with both lifts complete and open; MS-10 its wiring; MS-8, MS-11, MS-12 cabins that run through
// MS-13 the place at an angle, whichever half is held; MS-14 what counts as a pair at an angle; MS-15 turning the held station; MS-16 the snap; MS-17 the piece; MS-18 the owner; MS-19 the offer of the angle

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
            Ms18OwnerExact();
            Ms19Offer();
            Ms6Ground();
            Ms7Guests();
            Ms8Seam();
            Ms9Summer();
            Ms10Source();
            Ms11States();
            Ms12Rides();
            Ms13Bend();
            Ms14BentPair();
            Ms15Turn();
            Ms16BentSnap();
            Ms17Piece();
        }

        private static readonly MidBend[] s_LeftRight = { MidBend.Left, MidBend.Right };

        private static float3 Corner(MidStationRules.Pose at, float x, float z) => at.Position + math.mul(at.Rotation, new float3(x, 0f, z));

        /// <summary>How far two lots (24 by 32 m) are apart along the best axis; below 0 they overlap.</summary>
        private static float LotGap(MidStationRules.Pose a, MidStationRules.Pose b)
        {
            float best = float.MinValue;
            foreach (MidStationRules.Pose p in new[] { a, b })
                foreach (float3 axis in new[] { math.mul(p.Rotation, new float3(1f, 0f, 0f)), math.mul(p.Rotation, new float3(0f, 0f, 1f)) })
                {
                    (float Low, float High) Span(MidStationRules.Pose q)
                    {
                        float low = float.MaxValue, high = float.MinValue;
                        foreach (float x in new[] { -12f, 12f })
                            foreach (float z in new[] { -16f, 16f })
                            {
                                float d = math.dot(Corner(q, x, z), axis);
                                (low, high) = (math.min(low, d), math.max(high, d));
                            }
                        return (low, high);
                    }
                    (float Low, float High) i = Span(a), k = Span(b);
                    best = math.max(best, math.max(k.Low - i.High, i.Low - k.High));
                }
            return best;
        }

        /// <summary>Left stays left as seen riding up, whether the player holds the base of the upper lift or the top of the lower one.</summary>
        private static void Ms13Bend()
        {
            float nearest = float.MaxValue;
            foreach (MidBend bend in s_LeftRight)
                for (int yaw = 0; yaw < 360; yaw += 35)
                    foreach (bool holdsBase in new[] { true, false })
                    {
                        MidStationRules.Pose stands = At(1200f, 640f, -900f, yaw);
                        MidStationRules.Pose held = holdsBase ? MidStationRules.MatePose(stands, s_Top, s_Base, bend) : MidStationRules.MatePose(stands, s_Base, s_Top, bend);
                        MidStationRules.Pose top = holdsBase ? stands : held, bas = holdsBase ? held : stands;
                        string who = $"{bend}, yaw {yaw}, holds the {(holdsBase ? "base of the upper" : "top of the lower")} lift: ";
                        float2 lowerUp = -StationAlign.Axis(top.Rotation), upperUp = StationAlign.Axis(bas.Rotation), right = new float2(lowerUp.y, -lowerUp.x);
                        float angle = math.degrees(math.atan2(math.dot(upperUp, right), math.dot(upperUp, lowerUp)));
                        Check(math.abs(angle - (bend == MidBend.Right ? 30f : -30f)) < 0.01f, "bend", who + $"the upper lift leaves at {angle:F2} degrees to the right");
                        Check(math.dot(bas.Position.xz - top.Position.xz, lowerUp) > 30f, "bend", who + "the upper base does not stand up the hill");
                        Check(math.abs(math.distance(top.Position, bas.Position) - 37.2f) < 0.05f, "bend", who + $"centers {math.distance(top.Position, bas.Position):F2} m apart");
                        Check(top.Position.y == bas.Position.y, "bend", who + "another level");
                        float gap = LotGap(top, bas);
                        nearest = math.min(nearest, gap);
                        Check(gap > 0.04f && gap < 0.06f, "bend", who + $"the lots are {gap:F3} m apart");
                        Check(MidStationRules.IsPair(top, s_Top, bas, s_Base, out MidBend read) && read == bend, "bend", who + $"reads as {read}");
                        MidStationRules.Pose back = holdsBase ? MidStationRules.MatePose(bas, s_Base, s_Top, bend) : MidStationRules.MatePose(top, s_Top, s_Base, bend);
                        Check(math.distance(back.Position, stands.Position) < 0.01f, "bend", who + "the mate's mate stands somewhere else");
                    }
            Report.Add($"bend: the lots of a pair at an angle are {nearest * 100f:F1} cm apart");
        }

        private static void Ms14BentPair()
        {
            MidStationRules.Pose top = At(0f, 500f, 0f, 25f);
            foreach (MidBend bend in s_LeftRight)
            {
                MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base, bend);
                bool Moved(float x, float z, float up, float yaw) => MidStationRules.IsPair(top, s_Top, new MidStationRules.Pose
                    { Position = bas.Position + new float3(x, up, z), Rotation = math.mul(bas.Rotation, quaternion.RotateY(math.radians(yaw))) }, s_Base, out MidBend read) && read == bend;
                Check(Moved(1.4f, 0f, 0f, 0f) && Moved(0f, -1.4f, 0f, 0f) && Moved(0f, 0f, 1.4f, 0f) && Moved(0f, 0f, 0f, 4.5f) && Moved(0f, 0f, 0f, -4.5f), "bend", $"{bend}: a small error by hand breaks the pair");
                Check(!Moved(1.6f, 0f, 0f, 0f) && !Moved(0f, -1.6f, 0f, 0f) && !Moved(0f, 0f, 1.6f, 0f) && !Moved(0f, 0f, 0f, 6f) && !Moved(0f, 0f, 0f, -6f), "bend", $"{bend}: no limit");
                Check(!Moved(0f, 0f, 0f, bend == MidBend.Left ? 60f : -60f), "bend", $"{bend}: the other angle at this place is a pair");
                var pairs = new List<MidStationRules.Pair<int>>();
                MidStationRules.FindPairs(new[] { S(2, false, top), S(4, true, bas) }, pairs);
                Check(pairs.Count == 1 && pairs[0].Bend == bend, "bend", $"{bend}: a load does not find the angle again");
            }
            Check(MidStationRules.IsPair(top, s_Top, MidStationRules.MatePose(top, s_Top, s_Base), s_Base, out MidBend straight) && straight == MidBend.Straight, "bend", "a straight pair reads as " + straight);
            for (int yaw = 6; yaw < 25; yaw++)
            {
                MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base);
                bas.Rotation = math.mul(bas.Rotation, quaternion.RotateY(math.radians(yaw)));
                Check(!MidStationRules.IsPair(top, s_Top, bas, s_Base), "bend", $"a base turned by {yaw} degrees on the straight place is a pair");
            }
        }

        private static void Ms15Turn()
        {
            string Clicks(float deg, int n)
            {
                MidBend b = MidBend.Straight;
                float left = 0f;
                string seen = "";
                for (int i = 0; i < n; i++)
                {
                    left += deg;
                    b = MidStationRules.Turned(b, ref left);
                    seen += b.ToString()[0];
                }
                return seen;
            }
            Check(Clicks(45f, 6) == "RLSRLS" && Clicks(-45f, 6) == "LRSLRS", "turn", $"clicks of 45 degrees give {Clicks(45f, 6)} and {Clicks(-45f, 6)}");
            Check(Clicks(2f, 45) == new string('S', 14) + new string('R', 15) + new string('L', 15) + "S", "turn", "a slow turn gives " + Clicks(2f, 45));
            Check(Clicks(0.4f, 40) == new string('S', 40), "turn", "a turn of 16 degrees is a step");
        }

        private static void Ms16BentSnap()
        {
            MidStationRules.Pose top = At(0f, 500f, 0f, 60f), bas = At(900f, 700f, 40f, 200f);
            foreach (MidBend bend in s_LeftRight)
                foreach (bool holdsBase in new[] { true, false })
                {
                    StationDef own = holdsBase ? s_Base : s_Top, other = holdsBase ? s_Top : s_Base;
                    MidStationRules.Pose stands = holdsBase ? top : bas, straight = MidStationRules.MatePose(stands, other, own), bent = MidStationRules.MatePose(stands, other, own, bend);
                    var one = new[] { S(2, !holdsBase, stands) };
                    foreach (float2 cursor in new[] { straight.Position.xz, bent.Position.xz, straight.Position.xz + new float2(6f, 6f), bent.Position.xz + new float2(6f, -6f) })
                        Check(MidStationRules.TrySnap(own, cursor, one, id => false, out MidStationRules.Pose at, out int partner, bend) && partner == 2 && math.distance(at.Position, bent.Position) < 1e-3f,
                              "snap", $"{bend}, holds base {holdsBase}: no snap to the angle");
                    Check(MidStationRules.TrySnap(own, straight.Position.xz, one, id => false, out MidStationRules.Pose plain, out _) && math.distance(plain.Position, straight.Position) < 1e-3f,
                          "snap", "no angle: not straight");
                    Check(!MidStationRules.TrySnap(own, straight.Position.xz + new float2(40f, 40f), one, id => false, out _, out _, bend), "snap", "snaps from too far at an angle");
                }
        }

        /// <summary>The piece between the halves: both fronts are the same way from it, and it stands only where it fits.</summary>
        private static void Ms17Piece()
        {
            MidStationRules.Pose top = At(300f, 500f, -40f, 110f);
            foreach (MidBend bend in s_LeftRight)
            {
                MidStationRules.Pose bas = MidStationRules.MatePose(top, s_Top, s_Base, bend), piece = MidStationRules.BendPose(top, s_Top, bend);
                float3 frontA = Corner(top, 0f, 16f), frontB = Corner(bas, 0f, 16f), away = math.mul(piece.Rotation, new float3(0f, 0f, 1f));
                Check(math.abs(math.distance(piece.Position, frontA) - math.distance(piece.Position, frontB)) < 1e-3f, "piece", $"{bend}: not in the middle of the two fronts");
                Check(math.distance(piece.Position, frontA) < 3.3f, "piece", $"{bend}: {math.distance(piece.Position, frontA):F2} m from a front");
                float3 pivot = piece.Position - 12.1f * away;
                Check(math.abs(math.distance(pivot, frontA) - 12.1f) < 1e-3f && math.abs(math.distance(pivot, frontB) - 12.1f) < 1e-3f, "piece", $"{bend}: the fronts do not turn around its point");
                // the open side: the outer corners lie on its +z side
                float outer = bend == MidBend.Right ? -12f : 12f;
                Check(math.dot(Corner(top, outer, 16f) - piece.Position, away) > 0f && math.dot(Corner(bas, -outer, 16f) - piece.Position, away) > 0f, "piece", $"{bend}: it looks to the narrow side");
                Check(MidStationRules.BendFits(top, s_Top, bas, s_Base, bend) && !MidStationRules.BendFits(top, s_Top, bas, s_Base, MidBend.Straight), "piece", $"{bend}: a snapped pair has no piece");
                bas.Position += new float3(0.7f, 0f, 0f);
                Check(!MidStationRules.BendFits(top, s_Top, bas, s_Base, bend), "piece", $"{bend}: the piece stands in a gap of 0.7 m");
            }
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

        /// <summary>MS-18: the owner of a part gets the station's own place to the last bit, at every turn. The old way missed it.</summary>
        private static void Ms18OwnerExact()
        {
            quaternion Old(quaternion r, MidStationRules.Pose a, MidStationRules.Pose b) => math.normalize(math.mul(b.Rotation, math.mul(math.inverse(a.Rotation), r)));
            var top = new MidStationRules.Pose { Position = new float3(-1080f, 646.6f, 1795f), Rotation = quaternion.identity };
            var held = new MidStationRules.Pose { Position = new float3(-1080f, 640f, 1830f), Rotation = quaternion.identity };
            foreach (MidBend bend in new[] { MidBend.Left, MidBend.Straight, MidBend.Right })
            {
                MidStationRules.Pose to = MidStationRules.MatePose(top, s_Top, s_Base, bend);
                Console.WriteLine($"INFO  mid-station/owner: {bend} beside a top at yaw 0: the old way {(Old(held.Rotation, held, to).Equals(to.Rotation) ? "finds the owner" : "MISSES the owner")}");
            }
            int missed = 0, all = 0;
            for (int a = 0; a < 360; a += 5)
                for (int b = 0; b < 360; b += 7)
                {
                    var from = new MidStationRules.Pose { Position = new float3(a * 13.7f, 600f + b, -b * 9.1f), Rotation = quaternion.RotateY(math.radians(a)) };
                    var to = new MidStationRules.Pose { Position = new float3(b * 3.3f, 650f, a * 2.9f), Rotation = quaternion.RotateY(math.radians(b)) };
                    all++;
                    missed += Old(from.Rotation, from, to).Equals(to.Rotation) ? 0 : 1;
                    Check(MidStationRules.Carry(from.Position, from, to).Equals(to.Position) && MidStationRules.Carry(from.Rotation, from, to).Equals(to.Rotation), "owner",
                        $"from {a} to {b} deg: a part would lose its station");
                }
            Console.WriteLine($"INFO  mid-station/owner: the old way missed {missed} of {all} turns");
        }

        private static void Ms19Offer()
        {
            Check(MidStationRules.OffersAngle(freeHalf: true, endInReach: false), "offer", "no angle beside a free half");
            Check(!MidStationRules.OffersAngle(true, true), "offer", "an angle where the station joins a loose line end");
            Check(!MidStationRules.OffersAngle(false, false) && !MidStationRules.OffersAngle(false, true), "offer", "an angle without a free half");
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
            Check(MidStationRules.OpensInSummer(firstPass: false) == MidStationRules.SummerRides, "summer", "a new pair does not follow the switch");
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
            void Before(string file, string one, string two, string msg)
            {
                string text = Of(file);
                int i = text.IndexOf("            " + one, StringComparison.Ordinal), k = text.IndexOf("            " + two, StringComparison.Ordinal);
                Check(i >= 0 && k > i, "source", file + ": " + msg);
            }
            Has("StationLvStubProbe.cs", "mid += MidStationSystem.IsFed(em, station) ? 1 : 0;", "a fed base is not counted as supplied");
            Has("SkiResortStatsSystem.cs", "MidStationSystem.IsFed(EntityManager, lift.Entity)", "the hub's reason does not know the feed");
            Has("MidStationSystem.cs", "m_Census.Builds == 0", "a pass runs before the census has its stations");
            Has("MidStationSystem.cs", "for (int n = 0; n < m_Stub.Count; n++)", "only one stub node is read");
            Check(!Of("MidStationSystem.cs").Contains("EntityManager.TryGetComponent(s, out Transform"), "source", "a Transform read waits for the writers");
            Has("SkiCarrierSystem.Graph.cs", "SyncSights();", "a change of the season does not reach the graph");
            Has("SkiLiftChargeSystem.cs", "lc.Sights && (lc.SeasonClosed || !areaKnown)", "a load in summer blocks the top until the season is known");
            Has("SkiLiftChargeSystem.cs", "!m_Riders.IsLiftClosedForRiders(b, top)", "a fare is taken while nobody can board");
            Has("ChairPinSystem.cs", "ResetSeams();", "the seam of the last city stays after a load");
            Has("ChairPinSystem.cs", "gate = SeamGate(loop, gate);", "a lift stops with a cabin between the stations");
            Before("ChairPinSystem.cs", "SeamStep(", "RunMovePass(", "a cabin crosses a frame before or after its guests");
            Before("MidStationSystem.cs", "SetRideThrough();", "SetSummer(", "every pair of an old save looks like a new one");
            Has("SkiRiderSystem.cs", "&& !ComesOverSeam(r))", "a long stop behind the seam puts the guests off at the base");
            Before("SkiRiderSystem.cs", "DropMissedSeams();", "bool synced = false;", "a guest whose seam is gone rides around for ever");
            Has("SkiSetting.cs", "RideThrough = 21", "the key of the saved choice changed");
            Has("ChairPinSystem.Seam.cs", "pair.Bend, math.mul(top.At.Rotation, math.forward()), math.mul(bas.At.Rotation, math.back())", "the seam does not know the angle");
            Has("MidStationSystem.Bend.cs", "PrefabLookup.SpawnLiveProp(", "the piece between the halves gets into the save");
            Has("MidStationSnapSystem.cs", "m_EndInReach = m_Join.HasEndInReach(def, from.Position, from.Rotation);\n            if (m_EndInReach ||", "the offer and the snap read the loose end differently");
            Before("MidStationSnapSystem.cs", "        SnapStation(prefab, def);", "    Offers = MidStationRules.OffersAngle(HasFreeHalf(def), m_EndInReach);", "the offer is one place behind the station");
            Has("MidStationSnapSystem.cs", "Bend = m_Mid.BendOf(moved);", "a half that moves loses its angle at once");
        }

        /// <summary>Two loops in step: whenever a cabin of one passes the seam, a cabin of the other does, at any clock.</summary>
        private static void Ms8Seam()
        {
            double worst = 0.0;
            foreach ((double l1, int n1, double s1, double f1, double l2, int n2, double s2, double f2) in new[]
                     { (3120.4, 85, 1561.0, 12.3, 2210.7, 60, 2195.2, 0.0), (2400.0, 66, 1203.7, 35.9, 5031.9, 137, 5017.0, 20.0) })
            {
                double p1 = l1 / n1, p2 = l2 / n2;
                Check(MidSeamRules.Speeds(5.5, p1, p2, out double v1, out double v2), "seam", $"pitches {p1:F1} and {p2:F1} m do not fit");
                Check(Math.Abs(p1 / v1 - p2 / v2) < 1e-12, "seam", "not the same seconds between cabins");
                Check(Math.Abs(v1 + v2 - 11.0) < 1e-9, "seam", "the mean of the two speeds is not the type's");
                double gain = MidSeamRules.Behind(f1, s1, p1, f2, s2, p2);
                Check(gain >= -0.5 && gain < 0.5, "seam", $"the upper cabins gain {gain:F2} pitches, more than half of one");
                double start = f2 + gain * p2;
                Check(Math.Abs(MidSeamRules.Behind(f1, s1, p1, start, s2, p2)) < 1e-9, "seam", "still out of step after the gain");
                foreach (double clock in new[] { 0.0, 7.3, 86400.0, 4.0e6 })
                {
                    // seconds until the next cabin of each loop reaches the seam
                    double Until(double pitch, double seam, double first, double v)
                    {
                        double left = (seam - first - v * clock) / pitch;
                        return (left - Math.Floor(left)) * pitch / v;
                    }
                    double off = Math.Abs(Until(p1, s1, f1, v1) - Until(p2, s2, start, v2)), beat = p1 / v1;
                    worst = Math.Max(worst, Math.Min(off, beat - off));
                }
            }
            Check(worst < 1e-5, "seam", $"the loops miss each other by {worst:E1} s");
            Check(!MidSeamRules.Speeds(5.5, 30.0, 45.0, out double same, out _) && same == 5.5, "seam", "pitches of 30 and 45 m run in step");
            Check(MidSeamRules.Speeds(5.5, 43.0, 57.0, out _, out _) && !MidSeamRules.Speeds(5.5, 42.0, 58.0, out _, out _), "seam", "the limit is not 15 %");
            Check(!MidSeamRules.Speeds(5.5, 0.0, 45.0, out _, out _) && !MidSeamRules.Speeds(0.0, 30.0, 30.0, out _, out _) && !MidSeamRules.Speeds(5.5, double.NaN, 45.0, out _, out _) &&
                  !MidSeamRules.Speeds(5.5, 45.0, double.PositiveInfinity, out _, out _), "seam", "no pitch or no speed runs in step");
            Report.Add($"seam: two loops meet within {worst:E1} s");

            // three gondolas in a row: the lowest pair first, whatever the order in which a load finds them
            Check(MidSeamRules.Order(500f, 9f, 9f, 700f, 0f, 0f) < 0 && MidSeamRules.Order(700f, 0f, 0f, 500f, 9f, 9f) > 0 && MidSeamRules.Order(500f, 1f, 9f, 500f, 2f, 0f) < 0 &&
                  MidSeamRules.Order(500f, 1f, 3f, 500f, 1f, 2f) > 0 && MidSeamRules.Order(5f, 1f, 2f, 5f, 1f, 2f) == 0, "seam", "the order of two mid stations");
            // Clear against a count of the cabins, and LastPast against a search
            var rng = new System.Random(8);
            for (int k = 0; k < 4000; k++)
            {
                int n = 2 + rng.Next(60);
                double pitch = 30.0 + 30.0 * rng.NextDouble(), length = n * pitch, first = length * rng.NextDouble(), from = length * rng.NextDouble(), part = 2.0 + 25.0 * rng.NextDouble();
                bool any = false;
                int last = 0;
                double least = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    double past = MidSeamRules.Wrap(first + i * pitch - from, length);
                    any |= past > 1e-6 && past < part - 1e-6;
                    if (past < least)
                        (least, last) = (past, i);
                }
                double at = first + rng.Next(n) * pitch;
                if (any)
                    Check(!MidSeamRules.Clear(at, pitch, from, part), "seam", $"a cabin is in the turn and it counts as clear ({k})");
                Check(MidSeamRules.LastPast(first, pitch, from, n, 0.0) == last || least < 1e-6, "seam", $"cabin {MidSeamRules.LastPast(first, pitch, from, n, 0.0)} passed last, not {last} ({k})");
            }
            Check(MidSeamRules.Clear(0.0, 40.0, 5.0, 20.0) && !MidSeamRules.Clear(0.0, 40.0, 30.0, 20.0), "seam", "clear or not");
            Check(MidSeamRules.Passed(3, 3, 10) == 0 && MidSeamRules.Passed(3, 2, 10) == 1 && MidSeamRules.Passed(0, 9, 10) == 1 && MidSeamRules.Passed(2, 3, 10) == 0 && MidSeamRules.Passed(1, 1, 0) == 0,
                  "seam", "cabins passed");
            Check(MidSeamRules.LastPast(0.0, 10.0, 25.0, 0, 0.0) == 0, "seam", "a loop without cabins");
            Check(MidSeamRules.Map(9.0, 10.0, 20.0, 30.0) == 9.0 && MidSeamRules.Map(20.0, 10.0, 20.0, 30.0) == 25.0 && MidSeamRules.Map(40.0, 10.0, 20.0, 30.0) == 50.0, "seam", "a place on the longer turn");
        }

        /// <summary>The states: the form changes in a clear moment only, one lift that stands makes both turn, two that stand keep the seam.</summary>
        private static void Ms11States()
        {
            SeamState N(SeamState s, bool low = false, bool up = false, bool part = false, double behind = 0.0, bool clear = true) =>
                MidSeamRules.Next(s, low, up, part, behind, 0.1, 1.0, clear);
            SeamState turning = SeamState.Turning, syncing = SeamState.Syncing, inStep = SeamState.InStep, open = SeamState.Open;
            Check(N(turning) == syncing && N(syncing, behind: 5.0) == syncing && N(syncing, behind: 0.05) == inStep && N(inStep) == open && N(open) == open, "states", "the way to an open seam");
            Check(N(inStep, clear: false) == inStep, "states", "opens with a cabin behind a wheel");
            Check(N(inStep, behind: 3.0) == syncing, "states", "waits forever out of step");
            Check(N(open, part: true, clear: false) == open && N(open, part: true) == inStep, "states", "closes with a cabin behind a wheel");
            Check(N(open, behind: 3.0, clear: false) == open && N(open, behind: 3.0) == inStep, "states", "a seam out of step");
            Check(N(inStep, part: true) == inStep, "states", "opens again before the lift stands");
            Check(N(open, low: true, up: true, behind: 3.0, part: true) == open, "states", "two lifts that stand together lose the seam");
            foreach (SeamState s in new[] { turning, syncing, inStep, open })
                foreach (bool lower in new[] { false, true })
                    foreach (bool part in new[] { false, true })
                        foreach (bool clear in new[] { false, true })
                            Check(N(s, lower, !lower, part, 0.0, clear) == turning, "states", $"{s} with one lift that stands");
        }

        /// <summary>Who runs through after a load, and one ride for one boarding.</summary>
        private static void Ms12Rides()
        {
            Check(!MidStationRules.KeepsTurning(false, firstPass: false, known: false, chosen: false), "ride", "a new pair turns");
            Check(MidStationRules.KeepsTurning(false, firstPass: true, known: false, chosen: false), "ride", "stacked gondolas of an old save run through");
            Check(MidStationRules.KeepsTurning(true, firstPass: true, known: false, chosen: true), "ride", "an old pair runs through after its second load");
            Check(!MidStationRules.KeepsTurning(false, firstPass: true, known: false, chosen: true), "ride", "a mid station turns after a load");
            Check(MidStationRules.KeepsTurning(true, firstPass: false, known: true, chosen: true), "ride", "an old pair runs through while it stands");
            Check(!MidStationRules.KeepsTurning(true, firstPass: false, known: false, chosen: true), "ride", "an old pair built again turns");

            LiftTypeDef gondola = SkiCatalog.LiftById("gondola");
            foreach (float v in new[] { 5.0f, 5.41f, 5.59f, 6.2f })
            {
                float perHour = 3600f * v / LiftPitchRules.RidePitchM(60, 2400.0, gondola), counted = 3600f * gondola.SpeedMps / LiftPitchRules.RidePitchM(60, 2400.0, gondola, v);
                Check(Math.Abs(perHour - counted) < 0.01f, "ride", $"at {v} m/s {perHour:F1} cabins pass per hour, the hub counts {counted:F1}");
            }
            Check(LiftPitchRules.RidePitchM(60, 2400.0, gondola, 0f) == LiftPitchRules.RidePitchM(60, 2400.0, gondola) && LiftPitchRules.RidePitchM(60, 2400.0, null, 5f) == LiftPitchRules.RidePitchM(60, 2400.0, null),
                  "ride", "no speed of its own: the type's");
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
