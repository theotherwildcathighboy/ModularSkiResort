// 1.1 r24/snowshed: the snow shed net's pure rules (SnowShedRules; pure: Unity.Mathematics).
//   SH-1   The layer: bit 30, above the lift type bits (24 + lift count stays under 30); the forge sets required = connect = the bit alone.
//   SH-2   Names: the SkiSnowShed prefix, the class table (8 / 16 / 24 m, unique names, portals R and L), the 18 frozen for 1.1
//          plus the 3 PieceC meshes of the LOD import (tools/shipped-prefabs.json: new prefabs only).
//   SH-3   A real end is a node with exactly 1 shed edge (a joint 2, an X 4, none 0). SH-11 every end and joint on a bridge (EndAt).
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
//   SH-10  r46, the host offset (the shed tooltip): a road along the shed at its height says nothing, a road raised 12 m along all of it
//          gives +12 (above), a road cut 6 m below gives -6 (below), a host off the band along under OffShareMin of the length says
//          nothing, a host beside the shed (outside the half width) says nothing, the kind is the most frequent one (a track); the tooltip
//          source: Mod.cs anchors it after TempCostTooltipSystem, every key it builds is in LocaleEN, the median height goes through
//          DisplayText.Height, and it reads Temp shed edges by the layer bit.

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
            HostOffset();
            BridgeEnds();
            Price();
        }

        /// <summary>SH-15: the price per 8 m grows with the width, the ground and the deck piece of a class cost the same, no other piece has one.</summary>
        private static void Price()
        {
            int last = 0;
            foreach (ShedClass c in SnowShedRules.Classes)
            {
                Check(c.CostPer8M > last, "SH-15", $"{c.Net}: {c.CostPer8M} per 8 m is not above the narrower width's {last}");
                last = c.CostPer8M;
                foreach (string piece in new[] { "PieceB Mesh", "PieceC Mesh", "DeckPiece Mesh" })
                    Check(SnowShedRules.ClassOfPiece(c.Net + piece) == c, "SH-15", $"{c.Net}{piece} has no price");
                foreach (string other in new[] { "Section", SnowShedRules.FrameSuffix, "PortalR", "DeckPortalR" })
                    Check(SnowShedRules.ClassOfPiece(c.Net + other) == null, "SH-15", $"{c.Net}{other} counts as a piece");
            }
            Check(SnowShedRules.Classes[0].CostPer8M == 1000 && SnowShedRules.CostPerKm("SkiSnowShed08") == 125000 && SnowShedRules.CostPerKm("SkiSnowShed24") == 250000,
                  "SH-15", "the price per km is not 125 units of 8 m");
            Check(SnowShedRules.CostPerKm("SkiSafetyFence") == -1 && SnowShedRules.ClassOfPiece(null) == null && SnowShedRules.ClassOfPiece("SkiSafetyFencePiece") == null,
                  "SH-15", "another net has a shed's price");
        }

        /// <summary>One shed edge at a node: its class, its piece, whether the node is its end node, and left-hand traffic.</summary>
        private static ShedFace Face(int prefab, bool deck, bool atEnd, bool inverted) =>
            new ShedFace { Prefab = prefab, Deck = deck, WallRight = SnowShedRules.PortalWallRight(atEnd, inverted) };

        private static void BridgeEnds()
        {
            foreach (bool atEnd in new[] { true, false })
                foreach (bool inverted in new[] { false, true })
                {
                    string how = (atEnd ? "end" : "start") + (inverted ? ", left-hand traffic" : "");
                    ShedFace ground = Face(1, false, atEnd, inverted), deck = Face(1, true, atEnd, inverted);
                    // the neighbor of a line drawn in one go: the node is its other end, so its wall is on the same side of the line
                    ShedFace groundOn = Face(1, false, !atEnd, inverted), deckOn = Face(1, true, !atEnd, inverted);
                    ShedFace deckFlipped = Face(1, true, atEnd, inverted), deckWide = Face(2, true, !atEnd, inverted), groundWide = Face(2, false, !atEnd, inverted);
                    void Is(int n, ShedFace a, ShedFace b, ShedPortal portal, bool snowEnds, string what)
                    {
                        ShedEnd e = SnowShedRules.EndAt(n, a, b);
                        Check(e.Portal == portal && e.SnowEnds == snowEnds, "SH-11", $"{what} ({how}): portal {e.Portal}, snow ends {e.SnowEnds}; want {portal}, {snowEnds}");
                    }
                    Is(1, ground, default, ShedPortal.Ground, true, "a ground end, a tunnel mouth, a hillside bridge with one high side");
                    Is(1, deck, default, ShedPortal.Deck, true, "a deck end in the open, a shed that starts in the middle of a bridge");
                    Is(2, ground, deckOn, ShedPortal.Ground, false, "ground to deck, the ground side: the wing wall holds the wedge");
                    Is(2, deck, groundOn, ShedPortal.Deck, false, "ground to deck, the deck side: the trough is closed");
                    Is(2, deck, deckOn, ShedPortal.None, false, "deck to deck");
                    Is(2, deck, deckFlipped, ShedPortal.Deck, true, "deck to deck with the wall on the other side");
                    Is(2, deck, deckWide, ShedPortal.Deck, true, "deck to deck of another width");
                    Is(2, deck, groundWide, ShedPortal.Deck, true, "deck to ground of another width");
                    Is(2, groundWide, deck, ShedPortal.Ground, true, "ground to deck of another width");
                    Is(3, deck, deckOn, ShedPortal.None, false, "three edges at a node");
                    Is(4, deck, groundOn, ShedPortal.None, false, "a crossing");
                    Is(0, deck, default, ShedPortal.None, false, "an edge that is gone");
                    // without a deck piece at the node the answer is the plain rule: a portal at a real end, nothing else, nothing moved
                    for (int n = 0; n <= 4; n++)
                        foreach (ShedFace other in new[] { groundOn, groundWide, Face(1, false, atEnd, inverted) })
                            Is(n, ground, other, n == 1 ? ShedPortal.Ground : ShedPortal.None, n == 1, $"an ordinary shed, {n} edge(s) at the node");
                }
            foreach (ShedClass c in SnowShedRules.Classes)
            {
                Check(c.DeckPortalR == c.Net + "DeckPortalR" && c.DeckPortalL == c.Net + "DeckPortalL", "SH-11", c.Net + ": the names of the deck portals (tools/r290/surgery.js)");
                Check(SnowShedRules.IsDeckPiece(c.Net + "DeckPieceA Mesh", c) && !SnowShedRules.IsDeckPiece(c.Net + "PieceC Mesh", c) && !SnowShedRules.IsDeckPiece(null, c), "SH-11", c.Net + ": the deck piece");
                foreach (ShedClass d in SnowShedRules.Classes)
                    Check(c == d || !SnowShedRules.IsDeckPiece(d.Net + "DeckPieceA Mesh", c), "SH-11", $"{c.Net} takes the deck piece of {d.Net}");
            }
            float3 a = new float3(1f, 2f, 3f), z = new float3(40f, 2f, 3f);
            Check(SnowShedRules.EdgeKey(5, 1, a, z, 9, false) != SnowShedRules.EdgeKey(5, 1, a, z, 9, true), "SH-11", "a shed that comes onto a bridge rebuilds nothing");
            string sys = File.ReadAllText(Path.Combine(SystemsDir, "SnowShedSystem.cs"));
            Check(sys.Contains("DynamicBuffer<NetCompositionPiece> pieces") && sys.Contains("if (m_DeckPieces.Count == 0 ||") && !sys.Contains("Side.Raised") && !sys.Contains("General.Elevated"), "SH-11",
                  "the piece must be read from the composition: a guess from the height puts a deck portal on a shed that draws the ground piece");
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
            // The 1.1 pack froze 18 shed prefabs (none existed in 1.0): each class's net, section, piece, frame and portals. The LOD
            // import added each class's PieceC Mesh (the section's piece now, PieceB stays shipped): 7 per class. The bridge
            // deck set (deck piece, two deck portals) joins as a whole at its freeze, and so do the joint boxes: nothing else under the prefix.
            int shedLines = 0, deckLines = 0, boxLines = 0;
            for (int i = shipped.IndexOf("\"name\": \"" + SnowShedRules.NamePrefix, StringComparison.Ordinal); i >= 0;
                 i = shipped.IndexOf("\"name\": \"" + SnowShedRules.NamePrefix, i + 1, StringComparison.Ordinal))
            {
                if (shipped.Substring(i, shipped.IndexOf('\n', i) - i).Contains("Deck")) deckLines++;
                else if (shipped.Substring(i, shipped.IndexOf('\n', i) - i).Contains("JointBox")) boxLines++;
                else shedLines++;
            }
            Check(deckLines == 0 || deckLines == 3 * SnowShedRules.Classes.Length, "SH-2", $"the shipped list holds {deckLines} shed deck prefabs, not 0 or 3 per class");
            Check(boxLines == 0 || boxLines == SnowShedRules.Classes.Length, "SH-2", $"the shipped list holds {boxLines} joint boxes, not 0 or 1 per class");
            Check(shedLines == 7 * SnowShedRules.Classes.Length, "SH-2", $"the shipped list holds {shedLines} SkiSnowShed* prefabs, not 7 per class");
            foreach (ShedClass c in SnowShedRules.Classes)
                foreach (string n in new[] { c.Net, c.Net + "Section", c.Net + "PieceB Mesh", c.Net + "PieceC Mesh", c.Net + SnowShedRules.FrameSuffix, c.PortalR, c.PortalL })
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
            // the portals come from PrefabLookup.SpawnLiveProp: the live archetype carries LivePath, the fallback path adds it
            string lookup = File.ReadAllText("mod/SkiResortMod/Systems/PrefabLookup.cs");
            int stat = lookup.IndexOf("em.RemoveComponent<Static>(prop)", StringComparison.Ordinal);
            int live = lookup.IndexOf("em.AddComponent<LivePath>(prop)", StringComparison.Ordinal);
            Check(sys.Contains("PrefabLookup.SpawnLiveProp(") && sys.Contains("PrefabLookup.LivePropArchetype(") && stat > 0 && live > stat &&
                  lookup.Contains("Plus(added, ComponentType.ReadWrite<LivePath>())"), "SH-9", "the portals must be never-saved props (LivePath)");
            string mod = File.ReadAllText("mod/SkiResortMod/Mod.cs");
            Check(mod.Contains("updateSystem.UpdateAt<SnowShedSystem>(SystemUpdatePhase.Modification4B);"), "SH-9", "Mod.cs must register SnowShedSystem at Modification4B");
        }

        private static void HostOffset()
        {
            // a 64 m shed along x at y = 0, half width 8 m (the 16 m class), spine every 2 m
            var spine = Line(new float3(0f, 0f, 0f), new float3(64f, 0f, 0f), 8f).Spine;
            float3[] Host(float y, float z, float x0 = -20f, float x1 = 84f) => Line(new float3(x0, y, z), new float3(x1, y, z), 1f).Spine;
            var kinds = new List<int> { SnowShedRules.HostRoad };
            Check(!SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(1f, 0f) }, kinds, out float share, out _, out int kind) && share == 0f &&
                  kind == -1, "SH-10", "a road along the shed at its height (1 m off) is named");
            Check(SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(12f, 0f) }, kinds, out share, out float off, out kind) && share == 1f &&
                  Math.Abs(off - 12f) < 1e-4f && kind == SnowShedRules.HostRoad, "SH-10", $"a road 12 m above along the shed (share {share}, offset {off})");
            Check(SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(-6f, 2f) }, kinds, out share, out off, out kind) && Math.Abs(off + 6f) < 1e-4f,
                  "SH-10", $"a road cut 6 m below the shed (offset {off})");
            // raised only over the first 10 m of 64 (6 of 33 spine points: under a quarter)
            Check(!SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(12f, 0f, -20f, 10f), Host(0f, 0f, 10f, 84f) },
                  new List<int> { SnowShedRules.HostRoad, SnowShedRules.HostRoad }, out share, out _, out _) && share > 0f && share < SnowShedRules.OffShareMin,
                  "SH-10", $"a host off the band along under a quarter of the shed is named (share {share})");
            Check(!SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(12f, 10f) }, kinds, out share, out _, out _) && share == 0f,
                  "SH-10", "a road 10 m beside a shed of half width 8 m is named");
            // a path cut 8 m below, 1 m off the spine, and a raised track 6 m off: the nearer host (the path) is named
            Check(SnowShedRules.HostOffset(spine, 8f, new List<float3[]> { Host(-8f, 1f), Host(10f, 6f) },
                  new List<int> { SnowShedRules.HostPath, SnowShedRules.HostTrack }, out _, out off, out kind) && kind == SnowShedRules.HostPath &&
                  Math.Abs(off + 8f) < 1e-4f, "SH-10", $"the nearest host's kind and offset (kind {kind}, offset {off})");
            Check(!SnowShedRules.HostOffset(null, 8f, new List<float3[]>(), kinds, out _, out _, out _) &&
                  !SnowShedRules.HostOffset(spine, 0f, new List<float3[]> { Host(12f, 0f) }, kinds, out _, out _, out _), "SH-10", "no spine or no width names a host");
            string mod = File.ReadAllText("mod/SkiResortMod/Mod.cs");
            Check(mod.Contains("updateSystem.UpdateAfter<SnowShedTooltipSystem, Game.UI.Tooltip.TempCostTooltipSystem>(SystemUpdatePhase.UITooltip);"), "SH-10",
                  "Mod.cs must run SnowShedTooltipSystem after TempCostTooltipSystem at UITooltip");
            string tip = File.ReadAllText(Path.Combine(SystemsDir, "SnowShedTooltipSystem.cs"));
            string locale = File.ReadAllText("mod/SkiResortMod/LocaleEN.cs");
            Check(tip.Contains("KeyPrefix = \"SkiResort.ShedTooltip.\"") && tip.Contains("(offset > 0f ? \"ABOVE\" : \"BELOW\")") &&
                  tip.Contains("SnowShedRules.HostKindNames[kind]") && tip.Contains("DisplayText.Height(") && tip.Contains("SnowShedSystem.IsShedPrefab"),
                  "SH-10", "the tooltip must build its key from ABOVE / BELOW and HostKindNames, show the height through DisplayText.Height and find sheds by the layer bit");
            foreach (string side in new[] { "ABOVE", "BELOW" })
                foreach (string k in SnowShedRules.HostKindNames)
                {
                    string key = "\"SkiResort.ShedTooltip." + side + "[" + k + "]\", \"";
                    int at = locale.IndexOf(key, StringComparison.Ordinal);
                    int end = at < 0 ? -1 : locale.IndexOf("\n", at, StringComparison.Ordinal);
                    Check(at >= 0 && locale.Substring(at, end - at).Contains("{HEIGHT}"), "SH-10", $"LocaleEN lacks SkiResort.ShedTooltip.{side}[{k}] with {{HEIGHT}}");
                }
        }
    }
}
