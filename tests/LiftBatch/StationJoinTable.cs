// THE TABLE of how a lift line and a station come together. Every cell is what the mod does today, right or not. Where-tags `jointable/...`.
// A change of a rule changes a cell here in the same commit, on purpose, and a new lift type or a new kind of case adds a row.
// JT-1 a station placed at the loose end of a line: station x slope x angle between the station's axis and the line.
// JT-2 the same with the end beside the stub's tip: offset x angle, one answer for every station.
// JT-3 a line drawn between two standing stations: lift type x slope x which station is at the bottom. JT-4 the station's angle to that line.
// Every cell holds for both sides (line or offset to the left or right; x = the two differ), both drawn directions and any compass
// direction: a case that does not is a fault of its own. Not in the table: which net nodes the game offers (StationSnapSystem) and ends that a station holds (SJ-6, SJ-7).
// LIFTBATCH_ONLY=jointable prints the rows as the code gives them, ready to paste.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class StationJoinTable
    {
        private static readonly float[] Angles = { 0f, 30f, 60f, 85f, 95f, 135f, 180f };
        /// <summary>Percent. Above 0 the station is at its own end of the hill (a base at the bottom, a top at the top), below 0 at the other one.</summary>
        private static readonly int[] Slopes = { -66, -64, -40, -20, 0, 20, 40, 64, 66, 80 };

        // J joins the end. S in reach but over the height limit: stays free. A faces away and touches the end: never joins, and the refusal
        // rule marks it red. a faces away and touches nothing: stays free. - out of reach: stays free. x the line to one side J, to the other S (the tram base's axis is
        // 4 m off its middle). One letter for each angle: 0, 30, 60, 85, 95, 135, 180 degrees.
        //                               -66 %      -64 %      -40 %      -20 %      0 %        20 %       40 %       64 %       66 %       80 %
        private static readonly (string Station, string[] Cells)[] Placed =
        {
            ("fixedGrip base",  new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("fixedGrip top",   new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("detachable base", new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("detachable top",  new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("gondola base",    new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("gondola top",     new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("tram base",       new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SxJJAAA" }),
            ("tram top",        new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("tbar base",       new[] { "SJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "SJJJAAA", "SSJJAAA" }),
            ("tbar top",        new[] { "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA", "JJJJAAA" }),
        };

        /// <summary>The end's place from the stub's tip: along the station's axis (toward the line) and to the side. On a slope of 20 %.</summary>
        private static readonly (float Along, float Side, string Cells)[] Offsets =
        {
            (0f, 0f, "JJJJAAA"),
            (2.9f, 0f, "JJJJaaa"),
            (3.4f, 0f, "JJJJaaa"),
            (3.6f, 0f, "-------"),
            (8f, 0f, "-------"),
            (-0.9f, 0f, "JJJJAAA"),
            (-2.9f, 0f, "JJJJAAA"),
            (-3.4f, 0f, "JJJJAAA"),
            (-3.6f, 0f, "----AAA"),
            (-8f, 0f, "-------"),
            (0f, 0.9f, "JJJJAAA"),
            (0f, 1.1f, "-------"),
            (0f, 3f, "-------"),
            (3.4f, 0.9f, "JJJJaaa"),
            (-3.4f, 0.9f, "JJJJAAA"),
            (2.9f, 1.1f, "-------"),
            (-2.9f, 1.1f, "-------"),
        };

        /// <summary>300 m of line. The plan's notice for the base station at the bottom, then for the top station at the bottom. A T-bar's own refusal
        /// follows after a slash. PLAN_CLEAR = no notice.</summary>
        private static readonly (string Lift, int Slope, string BaseLow, string TopLow)[] Drawn =
        {
            ("fixedGrip", 0, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("fixedGrip", 10, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("fixedGrip", 20, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("fixedGrip", 30, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("fixedGrip", 40, "PLAN_LOW", "PLAN_LOW"),
            ("fixedGrip", 50, "PLAN_LOW", "PLAN_LOW"),
            ("fixedGrip", 64, "PLAN_STEEP", "PLAN_LOW"),
            ("fixedGrip", 80, "PLAN_STEEP", "PLAN_LOW"),
            ("detachable", 0, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("detachable", 10, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("detachable", 20, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("detachable", 30, "PLAN_LOW", "PLAN_LOW"),
            ("detachable", 40, "PLAN_LOW", "PLAN_LOW"),
            ("detachable", 50, "PLAN_LOW", "PLAN_LOW"),
            ("detachable", 64, "PLAN_LOW", "PLAN_LOW"),
            ("detachable", 80, "PLAN_LOW", "PLAN_LOW"),
            ("gondola", 0, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("gondola", 10, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("gondola", 20, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("gondola", 30, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("gondola", 40, "PLAN_TRAIN", "PLAN_LOW"),
            ("gondola", 50, "PLAN_LOW", "PLAN_LOW"),
            ("gondola", 64, "PLAN_LOW", "PLAN_LOW"),
            ("gondola", 80, "PLAN_LOW", "PLAN_LOW"),
            ("tram", 0, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 10, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 20, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 30, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 40, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 50, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 64, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tram", 80, "PLAN_CLEAR", "PLAN_CLEAR"),
            ("tbar", 0, "PLAN_CLEAR/None", "PLAN_CLEAR/None"),
            ("tbar", 10, "PLAN_CLEAR/None", "PLAN_CLEAR/Downhill"),
            ("tbar", 20, "PLAN_CLEARANCE/None", "PLAN_BAND/Downhill"),
            ("tbar", 30, "PLAN_BAND/BaseEdge", "PLAN_BAND/Downhill"),
            ("tbar", 40, "PLAN_BAND/BaseEdge", "PLAN_BAND/Downhill"),
            ("tbar", 50, "PLAN_BAND/Grade", "PLAN_BAND/Downhill"),
            ("tbar", 64, "PLAN_BAND/Grade", "PLAN_BAND/Downhill"),
            ("tbar", 80, "PLAN_BAND/Grade", "PLAN_BAND/Downhill"),
        };

        /// <summary>b = the notice BACKWARD stands (the line can still be built), . = none.</summary>
        private const string DrawnAngles = "....bbb";

        private static Func<bool, string, string, bool> s_Check;
        private static readonly List<string> s_Rows = new List<string>();

        /// <summary>The tables as the code gives them now.</summary>
        public static IReadOnlyList<string> Rows => s_Rows;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);
        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            s_Rows.Clear();
            Jt1Placed();
            Jt2Offsets();
            Jt3Drawn();
            Jt4DrawnAngles();
        }

        // ---------------------------------------------------------------------------------------------- a station placed at a line's end

        private static void Jt1Placed()
        {
            const string W = "jointable/placed";
            foreach (StationDef def in SkiCatalog.Stations)
            {
                string[] got = Slopes.Select(s => Row(W, def, s, 0f, 0f)).ToArray();
                s_Rows.Add($"            (\"{Name(def)}\", new[] {{ {string.Join(", ", got.Select(g => "\"" + g + "\""))} }}),");
                int row = Array.FindIndex(Placed, r => r.Station == Name(def));
                if (!Check(row >= 0, W, Name(def) + " has no row"))
                    continue;
                for (int i = 0; i < Slopes.Length; i++)
                    Check(Placed[row].Cells.Length == Slopes.Length && Placed[row].Cells[i] == got[i], W,
                        $"{Name(def)}, slope {Slopes[i]} %, angles {string.Join(" ", Angles.Select(F))}: {got[i]}, the table says {(i < Placed[row].Cells.Length ? Placed[row].Cells[i] : "nothing")}");
            }
            Check(Placed.Length == SkiCatalog.Stations.Count && Placed.Select(r => r.Station).Distinct().Count() == Placed.Length, W, "a row without a station, or twice");
        }

        private static void Jt2Offsets()
        {
            const string W = "jointable/offset";
            foreach ((float along, float side) in new[] { (0f, 0f), (2.9f, 0f), (3.4f, 0f), (3.6f, 0f), (8f, 0f), (-0.9f, 0f), (-2.9f, 0f), (-3.4f, 0f), (-3.6f, 0f), (-8f, 0f),
                                                          (0f, 0.9f), (0f, 1.1f), (0f, 3f), (3.4f, 0.9f), (-3.4f, 0.9f), (2.9f, 1.1f), (-2.9f, 1.1f) })
            {
                string first = null;
                foreach (StationDef def in SkiCatalog.Stations)
                {
                    string got = Row(W, def, 20, along, side);
                    first ??= got;
                    Check(got == first, W, $"{Name(def)}, the end {F(along)} m ahead and {F(side)} m aside: {got}, the first station {first}");
                }
                s_Rows.Add($"            ({F(along)}f, {F(side)}f, \"{first}\"),");
                int row = Array.FindIndex(Offsets, r => r.Along == along && r.Side == side);
                if (Check(row >= 0, W, $"no row for the end {F(along)} m ahead and {F(side)} m aside"))
                    Check(Offsets[row].Cells == first, W, $"the end {F(along)} m ahead and {F(side)} m aside, angles {string.Join(" ", Angles.Select(F))}: {first}, the table says {Offsets[row].Cells}");
            }
        }

        /// <summary>One letter for each angle. Both offsets to the side, both directions of the line's edge and three compass directions must agree.</summary>
        private static string Row(string where, StationDef def, int slope, float along, float side)
        {
            string row = "";
            foreach (float angle in Angles)
            {
                var hands = new char[2];
                for (int h = 0; h < 2; h++)
                    foreach (float compass in new[] { 0f, 37f, 200f })
                        foreach (int offHand in side == 0f ? new[] { 1 } : new[] { 1, -1 })
                            foreach (bool towardEnd in new[] { false, true })
                            {
                                float turned = h == 0 ? angle : -angle;
                                char got = Place(def, slope * 0.01f, turned, along, offHand * side, compass, towardEnd);
                                if (hands[h] == '\0')
                                    hands[h] = got;
                                Check(got == hands[h], where, $"{Name(def)}, slope {slope} %, angle {F(turned)}, end {F(along)} / {F(offHand * side)}, compass {F(compass)}, " +
                                                              $"{(towardEnd ? "drawn toward" : "drawn from")} the end: {got}, the first case {hands[h]}");
                            }
                row += hands[0] == hands[1] ? hands[0] : 'x';
            }
            return row;
        }

        /// <summary>The line's end is at the origin. It leaves along the hill, up from a base and down from a top. The station stands where the object
        /// tool puts it, turned by <paramref name="angle"/> against the line.</summary>
        private static char Place(StationDef def, float slope, float angle, float along, float side, float compass, bool towardEnd)
        {
            quaternion turn = quaternion.RotateY(math.radians(compass));
            float2 line = StationAlign.Axis(turn);
            float up = (def.Role == StationRole.Base ? 1f : -1f) * slope;   // the climb along the line, away from the station
            float Ground(float3 p) => up * math.dot(p.xz, line);
            var next = line * 24f;

            quaternion yaw = quaternion.RotateY(math.radians(compass + angle));
            float2 axis = StationAlign.Axis(yaw), aside = new float2(-axis.y, axis.x);
            float2 wantTip = -axis * along - aside * side;
            float2 origin = wantTip - StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
            var at = new float3(origin.x, 0f, origin.y);
            at.y = def.LevelsApproach ? StationAlign.LevelPlane(def, at, yaw, Ground)
                                      : StationAlign.PlaceStation(StationAlign.StationHeightRule.VanillaFront, def, at, yaw, Ground).StationY;

            // the true end of the line and its next node, whichever way the edges run
            var edges = new[] { (0, 1), (1, 2) }.Select(e => towardEnd ? new KeyValuePair<int, int>(e.Item2, e.Item1) : new KeyValuePair<int, int>(e.Item1, e.Item2));
            Dictionary<int, int> ends = StationAlign.LineEnds(edges);
            if (!ends.TryGetValue(0, out int nextNode) || nextNode != 1)
                return '?';

            float2 tip = StationAlign.StubTip(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, inner = StationAlign.StubInner(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz;
            if (StationJoinRules.Takes(tip, axis, float2.zero, next))
                return StationJoinRules.InReach(at.y, StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ)) ? 'J' : 'S';
            if (StationAlign.AttachesBackward(axis, tip, inner, float2.zero, next) != StationAlign.StubNode.None)
                return 'A';
            return StationJoinRules.Reaches(tip, axis, float2.zero) ? 'a' : '-';
        }

        // ---------------------------------------------------------------------------------------------- a line drawn between two stations

        private static void Jt3Drawn()
        {
            const string W = "jointable/drawn";
            foreach (LiftTypeDef lift in SkiCatalog.Lifts)
                foreach (int slope in new[] { 0, 10, 20, 30, 40, 50, 64, 80 })
                {
                    string baseLow = DrawEitherWay(W, lift, slope, true), topLow = DrawEitherWay(W, lift, slope, false);
                    s_Rows.Add($"            (\"{lift.Id}\", {slope}, \"{baseLow}\", \"{topLow}\"),");
                    int row = Array.FindIndex(Drawn, r => r.Lift == lift.Id && r.Slope == slope);
                    if (Check(row >= 0, W, $"no row for {lift.Id} on {slope} %"))
                        Check(Drawn[row].BaseLow == baseLow && Drawn[row].TopLow == topLow, W,
                            $"{lift.Id} on {slope} %: {baseLow} and {topLow}, the table says {Drawn[row].BaseLow} and {Drawn[row].TopLow}");
                }
        }

        private static string DrawEitherWay(string where, LiftTypeDef lift, int slope, bool baseLow)
        {
            string up = Draw(lift, slope * 0.01f, baseLow, false), down = Draw(lift, slope * 0.01f, baseLow, true);
            Check(up == down, where, $"{lift.Id} on {slope} %, the {(baseLow ? "base" : "top")} station at the bottom: {up} drawn uphill, {down} drawn downhill");
            return up;
        }

        /// <summary>Two standing stations on an even slope that face each other, 300 m from tip to tip, and the lift tool's plan between them.</summary>
        private static string Draw(LiftTypeDef lift, float slope, bool baseLow, bool drawnDown)
        {
            const float Length = 300f;
            StationDef low = SkiCatalog.StationOf(lift.Index, baseLow ? StationRole.Base : StationRole.Top), high = SkiCatalog.StationOf(lift.Index, baseLow ? StationRole.Top : StationRole.Base);
            float Raw(float3 p) => slope * p.z;
            (float3 Tip, float Y, float Rope) Stand(StationDef def, float tipZ, bool facesUp)
            {
                quaternion yaw = quaternion.RotateY(facesUp ? math.PI : 0f);   // the axis is local -z
                float3 at = -StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX);
                at.z += tipZ;
                float y = def.LevelsApproach ? StationAlign.LevelPlane(def, at, yaw, Raw) : StationAlign.PlaceStation(StationAlign.StationHeightRule.VanillaFront, def, at, yaw, Raw).StationY;
                return (new float3(0f, StationJoinRules.StubY(y), tipZ), y, y + def.RopeAnchorLocalY);
            }
            var bottom = Stand(low, 0f, true);
            var top = Stand(high, Length, false);
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(lift.Id);
            (StationDef defA, StationDef defB) = drawnDown ? (high, low) : (low, high);
            var (a, b) = drawnDown ? (top, bottom) : (bottom, top);
            var edit = new LiftLineEdit(c, a.Tip, b.Tip, a.Rope, b.Rope) { AnchorRunA = defA.RopeAnchorRunM, AnchorRunB = defB.RopeAnchorRunM };
            bool baseIsB = LiftLineInput.BaseIsB(defA.Role, defB.Role, a.Rope, b.Rope);
            if (c.FollowsGround)
                edit.BaseIsB = baseIsB;
            float reach = c.FollowsGround ? float.NaN : LiftLineInput.PlacedPadReachM;
            LiftTerrainSampler fromA = LiftLineInput.PadSampler((s, l) => Raw(edit.PointAt(s, l)), edit.LengthM, false, defA, a.Y, defB, b.Y, reach);
            LiftTerrainSampler fromB = LiftLineInput.PadSampler((s, l) => Raw(edit.PointFromB(s, l)), edit.LengthM, true, defA, a.Y, defB, b.Y, reach);
            LiftTowerPlan plan = edit.Replan(fromA, fromB);
            string key = LiftLineInput.PlanKey(plan, out _);
            return c.FollowsGround ? key + "/" + LiftLineInput.TBarLine(plan, baseIsB, false, fromA, false, null) : key;
        }

        private static void Jt4DrawnAngles()
        {
            const string W = "jointable/drawnangle";
            string first = null;
            foreach (StationDef def in SkiCatalog.Stations)
                foreach (int hand in new[] { 1, -1 })
                {
                    string got = "";
                    foreach (float angle in Angles)
                    {
                        quaternion yaw = quaternion.RotateY(math.radians(20f + hand * angle));
                        float2 tip = StationAlign.StubTip(float3.zero, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, line = StationAlign.Axis(quaternion.RotateY(math.radians(20f)));
                        got += StationAlign.LineLeavesBackward(StationAlign.Axis(yaw), tip, tip + line * 300f) ? 'b' : '.';
                    }
                    first ??= got;
                    Check(got == first && got == DrawnAngles, W, $"{Name(def)}, to the {(hand > 0 ? "right" : "left")}, angles {string.Join(" ", Angles.Select(F))}: {got}, the table says {DrawnAngles}");
                }
            s_Rows.Add($"        private const string DrawnAngles = \"{first}\";");
        }

        private static string Name(StationDef def) => def.LiftTypeId + (def.Role == StationRole.Base ? " base" : " top");
    }
}
