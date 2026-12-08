// 1.1 r24/snowshed: the snow shed net's pure rules (SnowShedRules; pure: Unity.Mathematics).
//   SH-1   The layer: bit 30, above the lift type bits (24 + lift count stays under 30); the forge sets required = connect = the bit alone.
//   SH-2   Names: the SkiSnowShed prefix, the class table (8 / 16 / 24 m, unique names, portals R and L), the 18 frozen for 1.1
//          (tools/shipped-prefabs.json: new prefabs only).
//   SH-3   A real end is a node with exactly 1 shed edge (a joint 2, an X 4, none 0).
//   SH-4   The wall side: right of the drawing direction, left when the composition is inverted (left-hand traffic); the portal at the end
//          node looks out with the frame (R), at the start node against it (L); inverted swaps both.
//   SH-5   The band test: along, across, on a curve, beside (outside the half width), above (|dy| over BandDyM), past a square end, no
//          shed.
//   SH-6   The roof snow thickness: none under 5 cm or NaN, clamped 6..45 cm, quantized to 5 cm.
//   SH-7   The strip: rows x columns vertices, every triangle up-facing, the profile height + thickness (edges just on the roof), an inverted
//          composition mirrors x.
//   SH-8   The class roofs: x ascending (valley first), falling to the valley, the valley edge at or above RailClearM (one tall class for
//          rail too), inside the net width (NetWidthM: the whole piece, wedge included; BatchMeshHelpers saturates x to +-m_Width / 2).
//   SH-9   Source gates: the forge runs in OnGameLoadingComplete and replaces both masks (no OR), merge None; the system saves nothing (no
//          ISerializable, no SaveLayouts); the portals carry LivePath; Mod.cs registers it at Modification4B.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class SnowShedTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private const float RailClearM = 7.0f;   // P0b fact 5: a roof under ~7 m shows the catenary
        private static Func<bool, string, string, bool> Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Check = check;
            Layer();
            Names();
            Ends();
            Sides();
            Band();
            Thickness();
            Strip();
            Roofs();
            Sources();
        }

        private static void Layer()
        {
            Check(SnowShedRules.LayerBit == 30 && SnowShedRules.LayerMask == 1u << 30, "SH-1", "the shed layer is bit 30");
            Check(SnowShedRules.LiftTypeFirstBit + 4 < SnowShedRules.LayerBit, "SH-1", "the lift type bits (24 + 4 types) reach the shed bit");
            string tool = File.ReadAllText(Path.Combine(SystemsDir, "LiftLineToolSystem.cs"));
            Check(tool.Contains("TypeLayerFirstBit = " + SnowShedRules.LiftTypeFirstBit + ";"), "SH-1", "LiftLineToolSystem.TypeLayerFirstBit moved");
            SnowShedRules.Forge(out uint req, out uint con);
            Check(req == SnowShedRules.LayerMask && con == SnowShedRules.LayerMask, "SH-1", "the forge must set both masks to the shed bit alone");
            Check(SnowShedRules.IsShedLayers(SnowShedRules.LayerMask | 4u) && !SnowShedRules.IsShedLayers(1u << 24) && !SnowShedRules.IsShedLayers(0u),
                  "SH-1", "IsShedLayers");
        }

        private static void Names()
        {
            Check(SnowShedRules.IsShedName("SkiSnowShed16") && !SnowShedRules.IsShedName("SkiProbeShedNet") && !SnowShedRules.IsShedName(null),
                  "SH-2", "the name prefix");
            var seen = new HashSet<string>();
            var widths = new List<float>();
            foreach (ShedClass c in SnowShedRules.Classes)
            {
                Check(SnowShedRules.IsShedName(c.Net) && SnowShedRules.IsShedName(c.PortalR) && SnowShedRules.IsShedName(c.PortalL), "SH-2",
                      $"{c.Net}: every class name starts with {SnowShedRules.NamePrefix}");
                Check(seen.Add(c.Net) && seen.Add(c.PortalR) && seen.Add(c.PortalL), "SH-2", $"{c.Net}: a class name repeats");
                Check(SnowShedRules.ClassOf(c.Net) == c, "SH-2", $"ClassOf({c.Net})");
                widths.Add(c.WidthM);
            }
            Check(widths.Count == 3 && widths[0] == 8f && widths[1] == 16f && widths[2] == 24f, "SH-2", "the width classes are 8, 16, 24 m");
            Check(SnowShedRules.ClassOf("SkiSnowShed99") == null && SnowShedRules.ClassOf(null) == null, "SH-2", "ClassOf an unknown name");
            string shipped = File.ReadAllText("tools/shipped-prefabs.json");
            // r24 Phase C froze the 18 shed prefabs for the 1.1 pack (none existed in 1.0): each class's net, section, piece, frame and
            // portals, and nothing else under the prefix.
            int shedLines = 0;
            for (int i = shipped.IndexOf("\"name\": \"" + SnowShedRules.NamePrefix, StringComparison.Ordinal); i >= 0;
                 i = shipped.IndexOf("\"name\": \"" + SnowShedRules.NamePrefix, i + 1, StringComparison.Ordinal))
                shedLines++;
            Check(shedLines == 6 * SnowShedRules.Classes.Length, "SH-2", $"the shipped list holds {shedLines} SkiSnowShed* prefabs, not 6 per class");
            foreach (ShedClass c in SnowShedRules.Classes)
                foreach (string n in new[] { c.Net, c.Net + "Section", c.Net + "PieceB Mesh", c.Net + SnowShedRules.FrameSuffix, c.PortalR, c.PortalL })
                    Check(shipped.Contains("\"name\": \"" + n + "\""), "SH-2", $"{n} is not in tools/shipped-prefabs.json");
        }

        private static void Ends()
        {
            Check(SnowShedRules.RealEnd(1) && !SnowShedRules.RealEnd(0) && !SnowShedRules.RealEnd(2) && !SnowShedRules.RealEnd(4), "SH-3",
                  "a real end is exactly 1 shed edge at the node");
        }

        private static void Sides()
        {
            Check(SnowShedRules.WallRightOfDrawing(false) && !SnowShedRules.WallRightOfDrawing(true), "SH-4", "the wall side of the drawing direction");
            Check(SnowShedRules.PortalWallRight(true, false) && !SnowShedRules.PortalWallRight(false, false), "SH-4",
                  "plain edge: the end portal must be R (looks out with the frame), the start portal L");
            Check(!SnowShedRules.PortalWallRight(true, true) && SnowShedRules.PortalWallRight(false, true), "SH-4",
                  "inverted edge: the end portal must be L, the start portal R");
            // geometry cross-check: frame +z = forward; the wall at +x of the frame; looking out at the end (forward) the wall is on the right
            float3 f = new float3(0f, 0f, 1f), wall = new float3(1f, 0f, 0f);
            float3 outEnd = f, outStart = -f;
            bool rightAtEnd = math.cross(new float3(0f, 1f, 0f), outEnd).x * wall.x > 0f;     // right of a direction d is cross(up, d) in Unity
            bool rightAtStart = math.cross(new float3(0f, 1f, 0f), outStart).x * wall.x > 0f;
            Check(rightAtEnd == SnowShedRules.PortalWallRight(true, false) && rightAtStart == SnowShedRules.PortalWallRight(false, false), "SH-4",
                  "the portal rule disagrees with the frame geometry");
        }

        private static ShedBand Line(float3 a, float3 b, float half)
        {
            int n = SnowShedRules.SpineSamples(math.distance(a, b));
            var s = new float3[n];
            for (int i = 0; i < n; i++)
                s[i] = math.lerp(a, b, i / (float)(n - 1));
            return new ShedBand { Spine = s, Half = half };
        }

        private static void Band()
        {
            var along = new List<ShedBand> { Line(new float3(0f, 10f, 0f), new float3(100f, 18f, 0f), 8f) };   // 8 % grade
            Check(SnowShedRules.UnderShed(new float3(50f, 14f, 3f), along), "SH-5", "a point under the middle of a graded shed");
            Check(!SnowShedRules.UnderShed(new float3(50f, 14f, 9f), along), "SH-5", "a point 9 m off a shed of half width 8 m");
            Check(!SnowShedRules.UnderShed(new float3(50f, 18f, 0f), along), "SH-5", "a point 4 m above the spine (BandDyM 3 m)");
            Check(!SnowShedRules.UnderShed(new float3(110f, 18f, 0f), along), "SH-5", "a point past the shed end");
            Check(!SnowShedRules.UnderShed(new float3(104f, 18f, 0f), along) && SnowShedRules.UnderShed(new float3(100.2f, 18f, 0f), along), "SH-5",
                  "the shed end is square: 4 m past it is outside, within EndSlackM inside");
            Check(!SnowShedRules.UnderShed(new float3(50f, 14f, 0f), null) && !SnowShedRules.UnderShed(new float3(50f, 14f, 0f), new List<ShedBand>()),
                  "SH-5", "no shed protects");
            // a quarter circle radius 60 m around (0, 0), sampled every 2 m
            int n = SnowShedRules.SpineSamples(math.PI * 30f);
            var arc = new float3[n];
            for (int i = 0; i < n; i++)
            {
                float a = 0.5f * math.PI * i / (n - 1);
                arc[i] = new float3(60f * math.cos(a), 0f, 60f * math.sin(a));
            }
            var curve = new List<ShedBand> { new ShedBand { Spine = arc, Half = 12f } };
            float c45 = math.cos(math.PI / 4f);
            Check(SnowShedRules.UnderShed(new float3(70f * c45, 0f, 70f * c45), curve) && !SnowShedRules.UnderShed(new float3(74f * c45, 0f, 74f * c45), curve),
                  "SH-5", "the curve: 10 m out inside a half width 12 m, 14 m out outside");
            Check(SnowShedRules.SpineSamples(0f) == 2 && SnowShedRules.SpineSamples(10f) == 6 && SnowShedRules.SpineSamples(9f) == 6, "SH-5", "spine samples");
        }

        private static void Thickness()
        {
            Check(SnowShedRules.RoofSnowM(float.NaN) == 0f && SnowShedRules.RoofSnowM(0.04f) == 0f && SnowShedRules.RoofSnowM(-1f) == 0f, "SH-6",
                  "no roof snow under 5 cm or without a reading");
            Check(math.abs(SnowShedRules.RoofSnowM(0.05f) - 0.06f) < 1e-5f, "SH-6", "5 cm of ground snow gives the 6 cm floor");
            Check(math.abs(SnowShedRules.RoofSnowM(0.23f) - 0.25f) < 1e-5f && math.abs(SnowShedRules.RoofSnowM(0.21f) - 0.20f) < 1e-5f, "SH-6",
                  "quantized to 5 cm");
            Check(math.abs(SnowShedRules.RoofSnowM(3f) - 0.45f) < 1e-5f, "SH-6", "clamped to 45 cm");
        }

        private static void Strip()
        {
            // a straight 8 m edge along +z, 16 m wide (left x -8, right x +8), 3 rows
            var left = new[] { new float3(-8f, 0f, 0f), new float3(-8f, 0f, 4f), new float3(-8f, 0f, 8f) };
            var right = new[] { new float3(8f, 0f, 0f), new float3(8f, 0f, 4f), new float3(8f, 0f, 8f) };
            float2[] roof = { new float2(-8f, 8f), new float2(0f, 9f), new float2(8f, 10f) };
            var v = new List<float3>();
            var uv = new List<float2>();
            var t = new List<int>();
            SnowShedRules.LayStrip(left, right, roof, 16f, false, 0.3f, v, uv, t);
            Check(v.Count == 9 && uv.Count == 9 && t.Count == 2 * 2 * 6, "SH-7", $"vertex / index counts ({v.Count}, {t.Count})");
            bool up = true;
            for (int i = 0; i + 2 < t.Count; i += 3)
                up &= SnowShedRules.UpFacing(v[t[i]], v[t[i + 1]], v[t[i + 2]]);
            Check(up, "SH-7", "a strip triangle faces down");
            Check(math.abs(v[1].y - 9.3f) < 1e-4f && math.abs(v[0].y - (8f + SnowShedRules.RoofSnowEdgeM)) < 1e-4f && math.abs(v[0].x + 8f) < 1e-4f &&
                  math.abs(v[2].x - 8f) < 1e-4f, "SH-7", "the profile height + thickness, edges just on the roof");
            SnowShedRules.LayStrip(left, right, roof, 16f, true, 0.3f, v, uv, t);
            Check(math.abs(v[0].x - 8f) < 1e-4f && math.abs(v[2].x + 8f) < 1e-4f, "SH-7", "an inverted composition must mirror x");
            up = true;
            for (int i = 0; i + 2 < t.Count; i += 3)
                up &= SnowShedRules.UpFacing(v[t[i]], v[t[i + 1]], v[t[i + 2]]);
            Check(up, "SH-7", "an inverted strip triangle faces down");
            SnowShedRules.LayStrip(left, right, roof, 16f, false, 0.3f, v, uv, t, closeStart: true);
            Check(math.abs(v[1].y - (9f + SnowShedRules.RoofSnowEdgeM)) < 1e-4f && math.abs(v[4].y - 9.3f) < 1e-4f &&
                  math.abs(v[7].y - 9.3f) < 1e-4f, "SH-7", "a real start end must close the strip (end row on the roof), the rest full");
            SnowShedRules.LayStrip(left, right, roof, 16f, false, 0.3f, v, uv, t, closeEnd: true);
            Check(math.abs(v[7].y - (9f + SnowShedRules.RoofSnowEdgeM)) < 1e-4f && math.abs(v[1].y - 9.3f) < 1e-4f, "SH-7",
                  "a real end must close the strip at the last row only");
            SnowShedRules.LayStrip(left, right, roof, 16f, false, 0f, v, uv, t);
            Check(v.Count == 0 && t.Count == 0, "SH-7", "no strip at zero thickness");
            Check(SnowShedRules.EdgeLengthMaxM == 64f, "SH-7", "the forged edge length max is the 64 m piece (no stretched art, 8 m validation quads)");
            Check(SnowShedRules.StripSamples(64f) == 17 && SnowShedRules.StripSamples(1f) == 2, "SH-7", "strip samples every 4 m");
            Check(SnowShedRules.IsFrameName("SkiSnowShed16Frame") && !SnowShedRules.IsFrameName("SkiSnowShed16PortalR")
                  && !SnowShedRules.IsFrameName("SkiSnowShed16") && !SnowShedRules.IsFrameName(null), "SH-7",
                  "only the frame row prefabs lose Overridable and ignore secondary collision (slot r24)");
        }

        private static void Roofs()
        {
            foreach (ShedClass c in SnowShedRules.Classes)
            {
                bool asc = c.Roof.Length >= 2, falls = true, inside = true;
                for (int i = 0; i + 1 < c.Roof.Length; i++)
                {
                    asc &= c.Roof[i + 1].x > c.Roof[i].x;
                    falls &= c.Roof[i + 1].y >= c.Roof[i].y;
                }
                foreach (float2 q in c.Roof)
                    inside &= math.abs(q.x) <= c.NetWidthM * 0.5f;
                Check(asc && falls, "SH-8", $"{c.Net}: the roof must run valley (low) to wall (high), x ascending");
                Check(c.Roof[0].y >= RailClearM, "SH-8", $"{c.Net}: the valley edge top {c.Roof[0].y} m is under the rail clearance {RailClearM} m");
                Check(inside, "SH-8", $"{c.Net}: a roof point lies outside the net width {c.NetWidthM} m (the game would squash it onto the side line)");
                Check(c.NetWidthM >= c.WidthM + 2f * 8f, "SH-8", $"{c.Net}: the net width {c.NetWidthM} m must hold the host width plus the wall and the wedge");
            }
        }

        private static void Sources()
        {
            string sys = File.ReadAllText(Path.Combine(SystemsDir, "SnowShedSystem.cs"));
            int load = sys.IndexOf("protected override void OnGameLoadingComplete", StringComparison.Ordinal);
            int forgeCall = load < 0 ? -1 : sys.IndexOf("Forge();", load, StringComparison.Ordinal);
            Check(load >= 0 && forgeCall > load && forgeCall - load < 1500, "SH-9", "the forge must run in OnGameLoadingComplete (every load)");
            Check(sys.Contains("net.m_RequiredLayers = (Layer)required;") && sys.Contains("net.m_ConnectLayers = (Layer)connect;") &&
                  !sys.Contains("m_RequiredLayers |=") && sys.Contains("geo.m_MergeLayers = Layer.None;"), "SH-9",
                  "the forge must replace both masks (the Fence bit goes) and set merge None");
            Check(!sys.Contains("ISerializable") && !sys.Contains("SaveLayouts") && !sys.Contains("IDefaultSerializable"), "SH-9",
                  "the shed system must save nothing");
            int stat = sys.IndexOf("RemoveComponent<Static>(prop)", StringComparison.Ordinal);
            int live = sys.IndexOf("AddComponent<LivePath>(prop)", StringComparison.Ordinal);
            Check(stat > 0 && live > stat, "SH-9", "the portals must be never-saved props (LivePath)");
            string mod = File.ReadAllText("mod/SkiResortMod/Mod.cs");
            Check(mod.Contains("updateSystem.UpdateAt<SnowShedSystem>(SystemUpdatePhase.Modification4B);"), "SH-9", "Mod.cs must register SnowShedSystem at Modification4B");
        }
    }
}
