// A station's stub joins the end of a lift line (StationJoinRules, StationJoinSystem). Where-tags `join/...`.
// SJ-1 the placements seen in game on steep ground are in reach.
// SJ-2 every station of the catalog: the most it stands over or under the end, and a top and a base on every even slope up to MaxSlope.
// SJ-3 the T-bar's top station. It stands on its level pad (StationAlign.LevelPlane), not at the height of the ground under its front edge.
// SJ-4 bad numbers do not join. SJ-5 which stub node lies on the line's end.
// SJ-6 a moved station keeps its line end. SJ-7 every join is by the tip, and none past the reach.

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class StationJoinTests
    {
        private const float Eps = 1e-3f;

        private static Func<bool, string, string, bool> s_Check;
        private static readonly List<string> s_Report = new List<string>();

        public static IReadOnlyList<string> Report => s_Report;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            s_Report.Clear();
            Sj1Seen();
            Sj2Types();
            Sj3LevelPad();
            Sj4BadNumbers();
            Sj5Tip();
            Sj6Keeps();
            Sj7ByTip();
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static void Sj1Seen()
        {
            foreach ((string prefabType, StationRole role, float rise) in new[] { ("detachable", StationRole.Top, 17.8f), ("detachable", StationRole.Top, 13.5f),
                                                                                  ("detachable", StationRole.Base, -9.4f), ("tbar", StationRole.Base, -1.9f) })
            {
                StationDef def = SkiCatalog.StationOf(SkiCatalog.LiftById(prefabType).Index, role);
                Check(StationJoinRules.InReach(rise, StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ)), "join/seen", def.Prefab + " " + F(rise) + " m over the end");
            }
        }

        /// <summary>Lift type, the most a station stands over or under the end. Change a row only together with the lot or the stub.</summary>
        private static readonly (string Type, float MaxRise)[] Types =
        {
            ("fixedGrip", 15.6f), ("detachable", 20.8f), ("gondola", 20.8f), ("tram", 15.6f), ("tbar", 10.4f),
        };

        private static void Sj2Types()
        {
            const string W = "join/types";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                int row = Array.FindIndex(Types, t => t.Type == def.LiftTypeId);
                if (!Check(row >= 0, W, def.Prefab + ": no row for lift type " + def.LiftTypeId + " in StationJoinTests.Types"))
                    continue;
                float maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                Check(math.abs(maxRise - Types[row].MaxRise) <= Eps, W, def.Prefab + ": highest rise " + F(maxRise) + ", expected " + F(Types[row].MaxRise));
                // A top faces uphill and stands over the end, a base faces downhill and stands under it.
                float side = def.Role == StationRole.Top ? 1f : -1f;
                for (int i = 0; i <= 80; i++)
                {
                    float rise = side * i * 0.01f * (def.FrontLocalZ - def.StubTipLocalZ);
                    if (i != 65)
                        Check(StationJoinRules.InReach(rise, maxRise) == i < 65, W, def.Prefab + " on a slope of " + i + " %");
                }
                if (def.Role == StationRole.Top)
                    s_Report.Add(def.LiftTypeId + ": joins up to " + F(maxRise) + " m over or under the end");
            }
        }

        /// <summary>The top station of a T-bar: its height over the line's end on four slopes, and a join on every even slope and on a hill that
        /// gets flatter where the pad starts. SJ-2 covers its base.</summary>
        private static void Sj3LevelPad()
        {
            const string W = "join/pad";
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top);
            float maxRise = StationJoinRules.MaxRiseM(top.FrontLocalZ, top.StubTipLocalZ), tip = top.StubTipLocalZ;
            float Even(float slope) => StationAlign.LevelPlane(top, (z, x) => slope * (z - tip));   // the line's end is at height 0
            foreach ((float slope, float want) in new[] { (0f, 0f), (0.10f, 0.152f), (0.20f, 0.645f), (0.25f, 0.875f), (0.28f, 0.98f) })
            {
                float rise = Even(slope);
                Check(math.abs(rise - want) < 0.01f, W, "slope " + F(slope * 100f) + " %: the station stands " + F(rise) + " m over the end, expected " + F(want));
                s_Report.Add("tbar top on its pad, slope " + F(slope * 100f) + " %: " + F(rise) + " m over the end");
            }
            for (int i = 0; i <= 65; i++)
            {
                float s = i * 0.01f;
                foreach (float rise in new[] { Even(s), StationAlign.LevelPlane(top, (z, x) => (z < top.PadBackLocalZ ? s : 0.3f * s) * (z - top.PadBackLocalZ) - 0.3f * s * (tip - top.PadBackLocalZ)) })
                    Check(StationJoinRules.InReach(rise, maxRise), W, "slope " + i + " %, " + F(rise) + " m over the end: no join");
            }
        }

        /// <summary>The line starts at z 1575.24 and runs north, the station faces it with yaw 180. The game snaps either stub node onto the end.</summary>
        private static void Sj5Tip()
        {
            const string W = "join/tip";
            StationDef def = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            quaternion yaw = quaternion.RotateY(math.PI);
            float2 axis = StationAlign.Axis(yaw), node = new float2(-919.99f, 1575.24f), next = new float2(-919.99f, 1587.74f);
            Check(!StationAlign.LineLeavesBackward(axis, node, next), W, "the line leaves ahead of the stub");
            foreach ((float z, StationAlign.StubNode want) in new[] { (1567.24f, StationAlign.StubNode.Tip), (1567f, StationAlign.StubNode.Tip),
                                                                     (1570.24f, StationAlign.StubNode.Inner), (1558f, StationAlign.StubNode.None) })
            {
                var at = new float3(-919.99f, 596.1f, z);
                float2 tip = StationAlign.StubTip(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, inner = StationAlign.StubInner(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                StationAlign.StubNode on = StationAlign.StubNodeOn(tip, inner, node);
                Check(on == want, W, "station at z " + F(z) + ": the end lies on " + on + ", expected " + want);
                Check(StationJoinRules.TipIsEnd(axis, inner, tip) && !StationJoinRules.TipIsEnd(axis, tip, inner), W, "station at z " + F(z) + ": the tip is not found");
            }
        }

        /// <summary>Every station type, placed up to the reach off a line's end along the line and to the side: the stub runs from behind to the
        /// end, never on the line, and the end stays the stub node nearest the tip's own place. The object tool snaps the tip alone.</summary>
        private static void Sj7ByTip()
        {
            const string W = "join/bytip";
            foreach (StationDef def in SkiCatalog.Stations)
                foreach (float yawDeg in new[] { 0f, 37f, 180f, 271f })
                {
                    quaternion yaw = quaternion.RotateY(math.radians(yawDeg));
                    float2 axis = StationAlign.Axis(yaw), side = new float2(-axis.y, axis.x);
                    float2 tip = StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                    float2 own = StationAlign.StubInner(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
                    Check(math.distance(StationJoinRules.JoinedInner(tip, axis, tip), own) < 0.01f, W, def.Prefab + ": the snapped station's stub is not its own");
                    for (float along = -4f; along <= 4f; along += 0.25f)
                        foreach (float across in new[] { 0f, 0.9f, -0.9f, 1.2f, -3f })
                        {
                            float2 end = tip + axis * along + side * across;
                            float off = math.length(new float2(along, across));
                            string at = def.Prefab + ", the end " + F(along) + " m ahead of the tip and " + F(across) + " m aside: ";
                            bool near = math.abs(along) < StationJoinRules.JoinReachM && math.abs(across) < StationAlign.AttachTolM;
                            if (math.abs(math.abs(along) - StationJoinRules.JoinReachM) > Eps)
                                Check(StationJoinRules.Reaches(tip, axis, end) == near, W, at + "reach");
                            if (!near)
                                continue;
                            float2 inner = StationJoinRules.JoinedInner(tip, axis, end);
                            Check(math.dot(end - inner, axis) >= StationAlign.StubLengthM - Eps, W, at + "the stub is " + F(math.dot(end - inner, axis)) + " m long");
                            Check(math.distance(inner, tip) > off + 0.4f, W, at + "the inner node is nearer to the tip's place than the end");
                        }
                }
            // A stub of an older version holds its end up to 11 m ahead (seen up to 14 m). A move toward the line keeps it, a move away or aside loses it.
            foreach (StationDef def in SkiCatalog.Stations)
                foreach (float now in new[] { 2f, 5f, 8f, 11f, 14f })
                {
                    quaternion yaw = quaternion.RotateY(0.7f);
                    float2 axis = StationAlign.Axis(yaw), side = new float2(-axis.y, axis.x);
                    float2 stood = StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, end = stood + axis * now;
                    float held = StationJoinRules.Ahead(def, float3.zero, yaw, end);
                    Check(math.abs(held - now) < 0.01f, W, def.Prefab + ": held " + F(held) + " m ahead, expected " + F(now));
                    for (float move = -4f; move <= now + 6f; move += 0.5f)
                    {
                        float2 tip = stood + axis * move;
                        float ahead = now - move;
                        if (math.abs(math.abs(ahead) - StationJoinRules.JoinReachM) < Eps)
                            continue;
                        bool want = math.abs(ahead) < StationJoinRules.JoinReachM || ahead > 0f && move >= 0f;
                        string at = def.Prefab + ", held " + F(now) + " m ahead, moved " + F(move) + " m: ";
                        Check(StationJoinRules.Reaches(tip, axis, end, held) == want, W, at + "expected joined " + want);
                        Check(!StationJoinRules.Reaches(tip + side * 1.2f, axis, end, held), W, at + "1.2 m aside, and still joined");
                        if (ahead > StationJoinRules.JoinReachM)
                            Check(!StationJoinRules.Reaches(tip, -axis, end, held), W, at + "turned around, and still joined");
                        float stub = math.dot(end - StationJoinRules.JoinedInner(tip, axis, end), axis);
                        Check(!want || stub >= StationAlign.StubLengthM - Eps && stub < 25f, W, at + "the stub is " + F(stub) + " m long");   // 25 m: the longest edge of its net
                    }
                }
            // The refused T-bar bases: the end at 1575.24, the station at 1570.2 to 1571.5 turned the right way.
            float2 at1575 = new float2(0f, 1575.24f);
            // Moves seen in game: 2 m aside and 14 m away do not join.
            foreach ((float x, float y) in new[] { (2f, 0f), (-2f, 0f), (0f, 14.2f), (0f, -14.2f), (0f, 5f) })
                Check(!StationJoinRules.Reaches(at1575 + new float2(x, y), new float2(0f, 1f), at1575), W, "moved by " + F(x) + ", " + F(y));
            foreach ((float z, bool want) in new[] { (1567.24f, true), (1570.24f, true), (1570.7f, true), (1571.5f, false), (1564f, true), (1563f, false) })
                Check(StationJoinRules.Reaches(new float2(0f, z + 8f), new float2(0f, 1f), at1575) == want, W, "station at z " + F(z));
            // The stub's prefab row runs from the inner node to the tip. The other way around the start may snap.
            Check(math.all(StationJoinRules.TipSnap(new float2(0f, -5f), new float2(0f, -8f), true) == new bool2(false, true)), W, "snap: the row's end is the tip");
            Check(math.all(StationJoinRules.TipSnap(new float2(4f, -12f), new float2(4f, -9f), true) == new bool2(true, false)), W, "snap: the row's start is the tip");
            Check(!math.any(StationJoinRules.TipSnap(new float2(0f, -5f), new float2(0f, -8f), false)), W, "snap: a node snaps while the tip must not");
        }

        /// <summary>Every combination: only the old stub of a station that joins the same end again gets the prefab, and only an end without an
        /// owner that belongs to the moved station gets it as its owner.</summary>
        private static void Sj6Keeps()
        {
            const string W = "join/keeps";
            Check(StationJoinRules.NamesOldStub(true, false, true, true, true), W, "a small move: the old stub is not named");
            Check(!StationJoinRules.NamesOldStub(true, false, true, true, false), W, "a station that leaves its line: the end would lose its tower");
            Check(StationJoinRules.TakesOwner(false, false, false, true), W, "the end does not go back to its station");
            Check(!StationJoinRules.TakesOwner(false, false, true, true), W, "the end of a line whose station leaves or is deleted stays with the station");
            // The holder of an end is read from the stub: a station moved before 1.2 left its end without an owner.
            var edges = new List<StationJoinRules.EndEdge<int>>
            {
                new StationJoinRules.EndEdge<int> { EndsThere = true },                                              // the line
                new StationJoinRules.EndEdge<int> { IsStub = true, HasOwner = true, Owner = 5 },                     // a stub that only passes
                new StationJoinRules.EndEdge<int> { EndsThere = true, HasOwner = true, Owner = 6 },                  // an owned net that is no stub
                new StationJoinRules.EndEdge<int> { EndsThere = true, IsStub = true },                               // a stub without a station
            };
            Check(!StationJoinRules.HolderOf(edges, out int none) && none == 0, W, "an end without a station's stub has the holder " + none);
            edges.Add(new StationJoinRules.EndEdge<int> { EndsThere = true, IsStub = true, HasOwner = true, Owner = 7 });
            Check(StationJoinRules.HolderOf(edges, out int holder) && holder == 7, W, "the holder is " + holder + ", expected 7");
            // The lift tool goes on from a free end, also with a stub that only passes near it. Never from an end that a stub holds.
            Check(StationJoinRules.IsLooseEnd(false, 1, false) && !StationJoinRules.IsLooseEnd(false, 1, true), W, "a loose end by the stub");
            Check(!StationJoinRules.IsLooseEnd(true, 1, false) && !StationJoinRules.IsLooseEnd(false, 0, false) && !StationJoinRules.IsLooseEnd(false, 2, false), W, "an owned end, a bare node or a tower counts as loose");
            foreach (bool sameOwner in new[] { false, true })
                foreach (bool sameStub in new[] { false, true })
                {
                    Check(StationJoinRules.EndIsStations(true, sameOwner, sameStub) == sameOwner, W, "an owned end goes by its owner");
                    Check(StationJoinRules.EndIsStations(false, sameOwner, sameStub) == sameStub, W, "an end without an owner goes by its stub");
                }
            Check(StationJoinRules.TakesOwner(false, false, false, StationJoinRules.EndIsStations(false, false, holder == 7)), W, "an end without an owner does not get its station back");
            // The stub node of a station: its own nodes 0 and 3 m from the tip, and an end with a line at any place an old stub can hold it.
            int Pick(params (float D, bool Line)[] nodes)
            {
                var list = new List<StationJoinRules.StubNodeAt>();
                foreach ((float d, bool line) in nodes)
                    list.Add(new StationJoinRules.StubNodeAt { DistM = d, HasLine = line });
                return StationJoinRules.PickStubNode(list, 12f);
            }
            for (float d = 0f; d <= 16f; d += 0.5f)
                Check(Pick((3f, false), (d, true)) == 1 && Pick((d, true), (3f, false)) == 0, W, "a station whose line ends " + F(d) + " m from the tip looks free");
            Check(Pick((3f, false), (0f, false)) == 1 && Pick((0f, false), (3f, false)) == 0 && Pick((0f, false), (3f, true)) == 1, W, "a free station's node is not the nearest");
            Check(Pick() == -1 && Pick((12.5f, false)) == -1 && Pick((17f, true)) == -1 && Pick((float.NaN, true)) == -1 && Pick((3f, false), (40f, true)) == 0, W, "a node out of reach is taken");
            Check(StationJoinRules.KeepsTower(true, true, false), W, "a standing tower can be merged away");
            Check(!StationJoinRules.KeepsTower(false, true, false), W, "a node of another net is marked");
            int named = 0, taken = 0, kept = 0;
            for (int m = 0; m < 32; m++)
            {
                bool Bit(int b) => (m >> b & 1) != 0;
                if (StationJoinRules.NamesOldStub(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4)))
                    named++;
                if (m < 16 && StationJoinRules.TakesOwner(Bit(0), Bit(1), Bit(2), Bit(3)))
                    taken++;
                if (m < 8 && StationJoinRules.KeepsTower(Bit(0), Bit(1), Bit(2)))
                    kept++;
            }
            Check(named == 1 && taken == 1 && kept == 1, W, named + ", " + taken + " and " + kept + " combinations, expected 1 each");
        }

        private static void Sj4BadNumbers()
        {
            const string W = "join/bad";
            Check(StationJoinRules.MaxRiseM(float.NaN, -12f) == 0f && StationJoinRules.MaxRiseM(-12f, 12f) == 0f, W, "MaxRiseM of unknown measures is 0");
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Check(!StationJoinRules.InReach(bad, 20f), W, "rise " + bad);
                Check(!StationJoinRules.Reaches(new float2(bad, 0f), new float2(0f, 1f), float2.zero), W, "tip " + bad);
            }
        }
    }
}
