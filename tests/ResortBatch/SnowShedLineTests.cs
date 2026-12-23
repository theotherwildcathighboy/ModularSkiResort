// The line of a snow shed (SnowShedLineRules; pure: Unity.Mathematics).
//   SH-12  The height: a new shed lies on the road, track or path under it, along the whole edge and for any height of the tool. Straight,
//          ramp, a host node in the middle, two hosts that cross, two levels, no host, a standing node. The drawing never touches a standing shed.
//   SH-13  The bend: the corners of two shed ends meet, a straight joint stays to the bit, a second pass changes nothing.
//   SH-14  The ground portal at a joint: its wing stays under the roof and inside the wall of the next shed.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class SnowShedLineTests
    {
        private static Func<bool, string, string, bool> Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Check = check;
            Heights();
            LowDeck();
            OldSheds();
            Bends();
            JointPortal();
        }

        private static ShedHost Host(float3 a, float3 b, float half = 8f)
        {
            int n = SnowShedRules.SpineSamples(math.distance(a, b));
            var line = new float3[n];
            for (int i = 0; i < n; i++)
                line[i] = math.lerp(a, b, i / (float)(n - 1));
            return new ShedHost { Line = line, Half = half };
        }

        private static bool Same(float3 a, float3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        /// <summary>Lays one course as SnowShedCourseSystem does.</summary>
        private static bool Lay(ShedCubic c, List<ShedHost> hosts, List<ShedCubic> pieces, bool fixedStart = false, bool fixedEnd = false)
        {
            bool startOn = false, endOn = false;
            if (!fixedStart)
            {
                startOn = SnowShedLineRules.NodeHeight(c.A, c.Tangent(0f).xz, hosts, out float y);
                c.A.y = y;
            }
            if (!fixedEnd)
            {
                endOn = SnowShedLineRules.NodeHeight(c.D, c.Tangent(1f).xz, hosts, out float y);
                c.D.y = y;
            }
            return SnowShedLineRules.Follow(c, startOn, endOn, fixedStart && fixedEnd, hosts, pieces);
        }

        private static float Worst(List<ShedCubic> pieces, Func<float, float> want)
        {
            float worst = 0f;
            foreach (ShedCubic p in pieces)
                for (int i = 0; i <= 64; i++)
                {
                    float3 q = p.At(i / 64f);
                    worst = math.max(worst, math.abs(q.y - want(q.x)));
                }
            return worst;
        }

        private static void Joined(List<ShedCubic> pieces, string what)
        {
            for (int i = 0; i + 1 < pieces.Count; i++)
                Check(Same(pieces[i].D, pieces[i + 1].A), "SH-12", $"{what}: pieces {i} and {i + 1} do not share their node to the bit");
        }

        private static void Heights()
        {
            var pieces = new List<ShedCubic>();
            ShedCubic Line(float x0, float y0, float x1, float y1, float z = 0f) => ShedCubic.Straight(new float3(x0, y0, z), new float3(x1, y1, z));

            // the tool 20 m under the deck (elevation 0 over a gorge), on it, 6 m over it, and tilted
            var level = new List<ShedHost> { Host(new float3(-100f, 20f, 0f), new float3(200f, 20f, 0f)) };
            foreach (float2 tool in new[] { new float2(0f, 0f), new float2(20f, 20f), new float2(26f, 26f), new float2(2f, 31f) })
                Check(Lay(Line(0f, tool.x, 60f, tool.y), level, pieces) && pieces.Count == 1 && Worst(pieces, x => 20f) < 1e-3f, "SH-12",
                      $"straight, the tool at {tool.x}..{tool.y} m: {pieces.Count} piece(s), {Worst(pieces, x => 20f)} m off the deck");
            var ramp = new List<ShedHost> { Host(new float3(-100f, 0f, 0f), new float3(200f, 24f, 0f)) };
            Check(Lay(Line(0f, 0f, 60f, 5f, 3f), ramp, pieces) && pieces.Count == 1 && Worst(pieces, x => (x + 100f) * 0.08f) < 0.01f, "SH-12",
                  $"an 8 % ramp, 3 m beside its middle: {Worst(pieces, x => (x + 100f) * 0.08f)} m off");

            // a host node in the middle: flat, then 8 % down
            float Kink(float x) => x < 25f ? 20f : 20f - (x - 25f) * 0.08f;
            var bent = new List<ShedHost> { Host(new float3(-60f, 20f, 0f), new float3(25f, 20f, 0f)), Host(new float3(25f, 20f, 0f), new float3(125f, 12f, 0f)) };
            foreach (float tool in new[] { 0f, 30f })
            {
                Check(Lay(Line(0f, tool, 60f, tool), bent, pieces) && pieces.Count == 2 && math.distance(pieces[0].D, new float3(25f, 20f, 0f)) < 0.01f, "SH-12",
                      $"a host node in the middle: {pieces.Count} piece(s), the first ends at {(pieces.Count > 0 ? pieces[0].D : default)}");
                Check(Worst(pieces, Kink) < 0.02f, "SH-12", $"a host node in the middle: {Worst(pieces, Kink)} m off the host");
                Joined(pieces, "a host node in the middle");
            }
            // a slight break needs no extra node, a node near the end is not cut off
            var slight = new List<ShedHost> { Host(new float3(-60f, 20f, 0f), new float3(25f, 20f, 0f)), Host(new float3(25f, 20f, 0f), new float3(125f, 19f, 0f)) };
            Check(Lay(Line(0f, 0f, 60f, 0f), slight, pieces) && pieces.Count == 1 && Worst(pieces, x => x < 25f ? 20f : 20f - (x - 25f) * 0.01f) <= SnowShedLineRules.FitM,
                  "SH-12", $"a break of 1 %: {pieces.Count} piece(s)");
            Check(Lay(Line(20f, 0f, 60f, 0f), bent, pieces) && pieces.Count <= 2 && Worst(pieces, Kink) < 0.2f, "SH-12",
                  $"a host node 5 m from the end: {pieces.Count} piece(s), {Worst(pieces, Kink)} m off");

            // the places measured on the test bridge: x 138 at 604.5, x 277 at 602.6, the tool 6.2 and 3.8 m too high
            var bridge = new List<ShedHost> { Host(new float3(110f, 604.2f, 1560f), new float3(246f, 605.89f, 1565f)), Host(new float3(246f, 605.89f, 1565f), new float3(381f, 591.5f, 1570f)) };
            float Deck(float x) => x < 246f ? math.lerp(604.2f, 605.89f, (x - 110f) / 136f) : math.lerp(605.89f, 591.5f, (x - 246f) / 135f);
            Check(Lay(ShedCubic.Straight(new float3(138f, 610.7f, 1561.03f), new float3(200f, 612f, 1563.3f)), bridge, pieces) && Worst(pieces, Deck) < 0.03f, "SH-12",
                  $"between two road nodes the shed is {Worst(pieces, Deck)} m off the road");
            Check(Lay(ShedCubic.Straight(new float3(220f, 610.7f, 1564f), new float3(277f, 606.44f, 1566.1f)), bridge, pieces) && Worst(pieces, Deck) < 0.03f, "SH-12",
                  $"over the road's node the shed is {Worst(pieces, Deck)} m off the road");
            Joined(pieces, "the test bridge");

            // two hosts: a road across under or over the bridge never counts, of two levels along the shed the nearer one does
            var cross = new List<ShedHost> { level[0], Host(new float3(30f, 1f, -80f), new float3(30f, 1f, 80f)) };
            foreach (float tool in new[] { 0f, 1f, 24f })
                Check(Lay(Line(0f, tool, 60f, tool), cross, pieces) && pieces.Count == 1 && Worst(pieces, x => 20f) < 1e-3f, "SH-12",
                      $"a road across under the bridge pulls the shed (the tool at {tool} m)");
            var decks = new List<ShedHost> { level[0], Host(new float3(-100f, 2f, 1f), new float3(200f, 2f, 1f)) };
            Check(Lay(Line(0f, 0f, 60f, 0f), decks, pieces) && Worst(pieces, x => 2f) < 1e-3f, "SH-12", "the road under the bridge, the tool on the ground");
            Check(Lay(Line(0f, 15f, 60f, 15f), decks, pieces) && Worst(pieces, x => 20f) < 1e-3f, "SH-12", "the bridge over the road, the tool near the bridge");

            // no host: nothing changes, to the bit
            ShedCubic free = new ShedCubic(new float3(0f, 3f, 30f), new float3(20f, 4f, 30f), new float3(40f, 2f, 30f), new float3(60f, 5f, 30f));
            Check(!Lay(free, level, pieces) && pieces.Count == 0, "SH-12", "a shed on open ground 30 m beside a road moved");
            Check(!Lay(Line(0f, 3f, 60f, 3f), new List<ShedHost>(), pieces), "SH-12", "a shed with no road anywhere moved");
            Check(!SnowShedLineRules.NodeHeight(free.A, new float2(1f, 0f), level, out float kept) && kept == free.A.y, "SH-12", "the height of a node on open ground changed");
            Check(!Lay(Line(-60f, 0f, 0f, 0f), new List<ShedHost> { cross[1] }, pieces) && !Lay(Line(0f, 0f, 60f, 0f), new List<ShedHost> { cross[1] }, pieces), "SH-12",
                  "a road that only crosses the shed gave it its height");
            // the shed ends right over the crossing road
            Check(!Lay(Line(0f, 3f, 30f, 3f), new List<ShedHost> { cross[1] }, pieces), "SH-12", "a shed that ends over a road across it took that road's height");
            Check(Lay(Line(0f, 0f, 30f, 0f), cross, pieces) && Worst(pieces, x => 20f) < 1e-3f, "SH-12", "a shed on the bridge that ends over the road below it took that road's height");

            // a standing node keeps its height, the edge still reaches the host
            Check(Lay(Line(0f, 23f, 60f, 26f), level, pieces, fixedStart: true) && pieces[0].A.y == 23f && pieces[pieces.Count - 1].D.y == 20f, "SH-12",
                  "the shed goes on from a standing node: that node must keep its height");
        }

        /// <summary>A bridge that rises out of the ground, drawn on from a shed node that stands 1.6 m over the terrain. The game stores no
        /// elevation for that node, so the vanilla course starts at the terrain. All numbers are measured in the game (the line z 1565).</summary>
        private static void LowDeck()
        {
            const float terrain = 597.03f;   // at the node; read as 597.1, to 0.1 m
            var node = new float3(313.887f, 598.737f, 1564.808f);
            var hosts = new List<ShedHost> { Host(new float3(382f, 603.77f, 1565f), new float3(318f, 598.29f, 1565f)), Host(new float3(318f, 598.29f, 1565f), new float3(246f, 606.29f, 1565f)) };
            float Road(float x) => x >= 318f ? 598.29f + (x - 318f) * 5.48f / 64f : 598.29f + (318f - x) * 8f / 72f;
            var pieces = new List<ShedCubic>();
            ShedCubic Drawn(float startY) => ShedCubic.Straight(new float3(node.x, startY, node.z), new float3(279.923f, 607.5f, 1565.68f));

            // the cause: a curve fitted from the terrain's height, then the game puts the node's own height in
            Check(Lay(Drawn(terrain), hosts, pieces, fixedStart: true) && pieces.Count == 1, "SH-12", "the drawing from a standing node: not one piece");
            Check(math.abs(pieces[0].B.y - 601.434f) < 0.05f && math.abs(pieces[0].C.y - 600.679f) < 0.05f && math.abs(pieces[0].D.y - 602.514f) < 0.05f, "SH-12",
                  $"the model of the hump gives {pieces[0].B.y} and {pieces[0].C.y}, measured 601.434 and 600.679");
            ShedCubic hump = pieces[0];
            hump.A = node;
            Check(Worst(new List<ShedCubic> { hump }, Road) > 0.4f, "SH-12", "the model of the hump lies on the road");
            // the fix: the curve starts at the node's own height
            Check(Lay(Drawn(node.y), hosts, pieces, fixedStart: true) && pieces.Count == 1 && pieces[0].A.y == node.y && Worst(pieces, Road) < 0.05f, "SH-12",
                  $"a shed from a standing node on a low bridge: {pieces.Count} piece(s), {Worst(pieces, Road)} m off the road");
            // the other way around, as the far end
            Check(Lay(Drawn(node.y).Inverted(), hosts, pieces, fixedEnd: true) && pieces[pieces.Count - 1].D.y == node.y && Worst(pieces, Road) < 0.05f, "SH-12",
                  $"a shed that ends at a standing node on a low bridge: {Worst(pieces, Road)} m off the road");

            // the shed's own node 4 m from the sag, on either side of it, and an edge between two standing nodes
            foreach (float x in new[] { 314f, 322f })
                Check(Lay(ShedCubic.Straight(new float3(x, 601f, 1565f), new float3(280f, 607f, 1565f)), hosts, pieces) && pieces.Count == (x > 318f ? 2 : 1) && math.abs(pieces[0].A.x - pieces[0].D.x) >= SnowShedLineRules.PieceMinM - 0.01f && Worst(pieces, Road) < 0.2f, "SH-12",
                      $"a shed node at {x}, the sag at 318: {pieces.Count} piece(s), {Worst(pieces, Road)} m off the road");
            Check(Lay(ShedCubic.Straight(new float3(350f, Road(350f), 1565f), new float3(280f, Road(280f), 1565f)), hosts, pieces, fixedStart: true, fixedEnd: true) && pieces.Count == 1 &&
                  pieces[0].A.y == Road(350f) && pieces[0].D.y == Road(280f) && pieces[0].At(0.5f).y < 600.5f, "SH-12", "an edge between two standing nodes must dip with the road, in one piece");
        }

        private static void OldSheds()
        {
            string dir = "mod/SkiResortMod/Systems/";
            string course = File.ReadAllText(dir + "SnowShedCourseSystem.cs"), miter = File.ReadAllText(dir + "SnowShedMiterSystem.cs"), mod = File.ReadAllText("mod/SkiResortMod/Mod.cs");
            Check(course.Contains("d.m_Original == Entity.Null && d.m_Owner == Entity.Null && (d.m_Flags & NotDrawing) == 0") &&
                  course.Contains("SnowShedSystem.IsShedPrefab(EntityManager, d.m_Prefab)") && course.Contains("new ShedCubic(Standing(course.m_StartPosition), b.b, b.c, Standing(course.m_EndPosition))") &&
                  course.Contains("return node.m_Position;"), "SH-12",
                  "the height rule must take new shed courses only, and start and end at the real height of a standing node");
            foreach (string s in new[] { course, miter })
                Check(!s.Contains("ReadWrite<Curve>") && !s.Contains("ReadWrite<Node>") && !s.Contains("new Curve") && !s.Contains("new Node") && !s.Contains("ISerializable"), "SH-12",
                      "a system of the shed's line writes a standing curve or node, or saves something");
            Check(mod.Contains("updateSystem.UpdateAfter<SnowShedCourseSystem, Game.Tools.ToolReadyBarrier>(SystemUpdatePhase.PostTool);"), "SH-12",
                  "Mod.cs must run SnowShedCourseSystem after ToolReadyBarrier at PostTool");
            Check(mod.Contains("updateSystem.UpdateAfter<SnowShedMiterSystem, Game.Net.GeometrySystem>(SystemUpdatePhase.Modification4);") && miter.Contains("OnGameLoaded("), "SH-13",
                  "Mod.cs must run SnowShedMiterSystem after GeometrySystem at Modification4, and it must see the pass of a load");
        }

        private static float2 Dir(float deg) => new float2(math.sin(math.radians(deg)), math.cos(math.radians(deg)));

        /// <summary>The two side lines (seen into the edge: left, right) of a straight half edge that starts at the node.</summary>
        private static ShedCubic Side(float3 node, float2 into, float across, float len, float rise)
        {
            float3 a = node + new float3(into.y, 0f, -into.x) * across;
            return ShedCubic.Straight(a, a + new float3(into.x * len, rise, into.y * len));
        }

        private static void Bends()
        {
            var node = new float3(12f, 50f, -7f);
            foreach (float half in new[] { 12.6f, 17.45f, 22.15f })
                foreach (float bend in new[] { -60f, -30f, -12f, -3f, 3f, 12f, 30f, 60f })
                {
                    float2 a = Dir(200f), b = Dir(20f + bend);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        ShedCubic mine = Side(node, a, side * half, 30f, 2f), his = Side(node, b, -side * half, 30f, -1f), was = mine;
                        float m = SnowShedLineRules.Miter(ref mine, node, a, b), h = SnowShedLineRules.Miter(ref his, node, b, a);
                        string what = $"{bend} degrees, {half} m, side {side}";
                        Check(math.distance(mine.A, his.A) < 2e-3f && m != 0f && math.abs(m - h) < 1e-3f, "SH-13", $"{what}: the corners lie {math.distance(mine.A, his.A)} m apart");
                        Check(mine.A.y == was.A.y && Same(mine.D, was.D), "SH-13", $"{what}: the corner's height or the far end moved");
                        Check(math.abs(math.abs(m) - half * math.tan(math.radians(math.abs(bend) * 0.5f))) < 0.01f, "SH-13", $"{what}: moved {m} m");
                        float last = -1e9f;
                        bool onward = true;
                        for (int i = 0; i <= 32; i++)
                        {
                            float along = math.dot(mine.At(i / 32f).xz - node.xz, a);
                            onward &= along > last;
                            last = along;
                        }
                        Check(onward, "SH-13", $"{what}: the side line runs back");
                        ShedCubic again = mine;
                        Check(SnowShedLineRules.Miter(ref again, node, a, b) == 0f && Same(again.A, mine.A) && Same(again.B, mine.B), "SH-13", $"{what}: a second pass moved the corner");
                    }
                }
            ShedCubic straight = Side(node, Dir(200f), 17.45f, 30f, 2f), kept = straight;
            Check(SnowShedLineRules.Miter(ref straight, node, Dir(200f), Dir(20f)) == 0f && Same(straight.A, kept.A) && Same(straight.B, kept.B) && Same(straight.C, kept.C), "SH-13",
                  "a straight joint moved");
            Check(SnowShedLineRules.Miter(ref straight, node, Dir(200f), Dir(70f + 100f)) == 0f, "SH-13", "a hairpin got a miter");
            ShedCubic brief = Side(node, Dir(200f), 17.45f, 5f, 0f);
            Check(math.abs(SnowShedLineRules.Miter(ref brief, node, Dir(200f), Dir(50f))) <= SnowShedLineRules.MiterShareMax * 5f + 1e-3f, "SH-13", "a short edge gave up more than its share");
        }

        private static void JointPortal()
        {
            foreach (ShedClass c in SnowShedRules.Classes)
            {
                Check(math.abs(c.Roof[0].x + c.ValleyM - 0.1f) < 1e-3f && math.abs(c.Roof[c.Roof.Length - 1].x - c.WallBackM + 0.1f) < 1e-3f, "SH-14",
                      $"{c.Net}: ValleyM and WallBackM must be the roof's two edges");
                float slope = (c.Roof[c.Roof.Length - 1].y - c.Roof[0].y) / (c.Roof[c.Roof.Length - 1].x - c.Roof[0].x);
                float RoofAt(float x) => c.Roof[0].y + (x - c.Roof[0].x) * slope;
                foreach (bool right in new[] { true, false })
                    foreach (float bend in new[] { -30f, -12f, 0f, 12f, 30f })
                        foreach (float grade in new[] { 0f, -0.08f, 0.08f })
                        {
                            float3 node = new float3(5f, 40f, 9f), outward = new float3(0f, 0f, 1f), next = new float3(math.sin(math.radians(bend)), 0f, math.cos(math.radians(bend)));
                            ShedPose pose = SnowShedLineRules.JointPose(ShedPortal.Ground, node, outward, next, grade, right, c);
                            float side = right ? 1f : -1f;
                            float3 face = math.normalize(outward + next), nextWall = math.cross(math.up(), next) * side;
                            float over = float.NegativeInfinity, into = float.PositiveInfinity;
                            for (int iz = 0; iz <= 4; iz++)
                            {
                                float z = c.WallM * iz / 4f;
                                for (int ix = 0; ix <= 4; ix++)
                                {
                                    float x = math.lerp(c.WallFaceM, c.WallBackM, ix / 4f);
                                    float3 top = pose.Position + math.rotate(pose.Rotation, new float3(x * side, RoofAt(x) + SnowShedLineRules.CopeM, z)) - node;
                                    // the two mitered ends meet at the node's height, the grade counts from the plane on
                                    float past = math.dot(top, face) / math.dot(next, face);
                                    over = math.max(over, top.y - past * grade - RoofAt(math.dot(top, nextWall)));
                                }
                                foreach (float y in new[] { SnowShedLineRules.FootM, 4f, RoofAt(c.WallFaceM) })
                                    into = math.min(into, math.dot(pose.Position + math.rotate(pose.Rotation, new float3(c.WallFaceM * side, y, z)) - node, nextWall) - c.WallFaceM);
                            }
                            string what = $"{c.Net}, wall {(right ? "right" : "left")}, {bend} degrees, grade {grade}";
                            Check(over <= 0f, "SH-14", $"{what}: the wing stands {over} m over the next roof");
                            Check(into >= -0.005f, "SH-14", $"{what}: the wing reaches {-into} m into the road side of the next shed");
                            Check(math.abs(math.dot(math.rotate(pose.Rotation, new float3(0f, 0f, 1f)), math.normalize(outward + next)) - 1f) < 1e-4f, "SH-14",
                                  $"{what}: the wing leaves the plane that halves the bend");
                        }
                ShedPose deck = SnowShedLineRules.JointPose(ShedPortal.Deck, default, new float3(0f, 0f, 1f), new float3(0f, 0f, 1f), -0.05f, true, c);
                Check(Same(deck.Position, default) && math.abs(math.dot(deck.Rotation, quaternion.identity)) > 0.99999f, "SH-14", $"{c.Net}: the deck portal of a straight joint moved");
            }
        }
    }
}
