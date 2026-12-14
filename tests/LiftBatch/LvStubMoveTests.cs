// LiftBatch LS142: the fixed-grip base station's LV service moves off the loading deck (r142), and LvStubMoveSystem brings old saves along.
// - LS142-ROWS     the mirror: the FG pole, box, 3 insulator anchors, riser and LV stub all moved by one offset (-0.3, 0, +12) from the
//                  1.0.x rows (LvStubMoveRules.Shipped*); the other base stations keep theirs.
// - LS142-CLASS    LvStubMoveRules.Classify: shipped nodes (either direction, any station pose, any node height) need the move, new ones
//                  do not, a game whose prefab is still the 1.0.x one moves nothing, a reshaped stub is left alone.
// - LS142-MOVE     the world moves put both nodes on the prefab row (local y kept), the stub curve moves rigidly, a node on the stub's
//                  middle stays on it, and a second pass finds nothing to do (one-time without saved state).
// - LS142-RECURVE  a player's straight power line is re-drawn straight with its hanging to the moved node; a curved one keeps its shape by
//                  the blend; the far end never moves.
// - LS142-RISER    ClassifyRiser and RiserRowCurve: the 1.0.x riser lane gets the mirror row's curve (in place on the next pass); a hanging
//                  lane gets the same points on a vertical riser.
// - LS142-LINE     the load line: always one non-empty line, the counts in it, the old-prefab note.
// - LS142-SRC      the wiring: Mod.cs slot Modification1, the once-per-load arm (Game mode), the one-shot !!! catch, one Info line.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LvStubMoveTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private static readonly float3 Offset = new float3(-0.3f, 0f, 12f);
        private static readonly float3 ShippedPole = new float3(7.5f, 0f, -7.5f), ShippedBox = new float3(7.55f, 0f, -8.4f);
        private static readonly float3[] ShippedInsulators = { new float3(7.66f, 8.02f, -8.68f), new float3(7.66f, 8.02f, -7.7f), new float3(7.66f, 8.02f, -6.31f) };
        private const string PoleMesh = "UnityGUID:3880b17eed0efbd448e640f6353a7f7b", BoxMesh = "UnityGUID:12633b57802d4a84a8e8c08bbef9091d";
        private const string LvWireLane = "UnityGUID:37c8abdb015384f4e8b7ce9b5b2b6c9b", LvMarkerCid = "CID:877654d1d5694351b8025f24abe00194";

        // the mirror's FG rows, read once by Rows()
        private static float3 s_StubA, s_StubD, s_RiserA, s_RiserB, s_RiserC, s_RiserD;
        private static bool s_Mirror;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Rows();
            Classify();
            Move();
            Recurve();
            Riser();
            Line();
            Sources();
        }

        // ================================================================ LS142-ROWS

        private static void Rows()
        {
            const string W = "lvstub/LS142-ROWS";
            JsonElement? root = Mirror("SkiBaseStationBuilding", W);
            if (root == null)
                return;
            int stubs = 0, poles = 0, boxes = 0, risers = 0;
            foreach (JsonElement net in Comp(root.Value, "m_SubNets"))
                if (net.GetProperty("m_NetPrefab").GetString() == LvMarkerCid)
                {
                    stubs++;
                    s_StubA = P(net.GetProperty("m_BezierCurve"), "a");
                    s_StubD = P(net.GetProperty("m_BezierCurve"), "d");
                }
            foreach (JsonElement m in root.Value.GetProperty("m_Meshes").GetProperty("$rcontent").EnumerateArray())
            {
                string mesh = m.GetProperty("m_Mesh").GetString();
                if (mesh == PoleMesh)
                {
                    poles++;
                    Near(P(m, "m_Position"), ShippedPole + Offset, 0.001f, W, "the pole");
                }
                else if (mesh == BoxMesh)
                {
                    boxes++;
                    Near(P(m, "m_Position"), ShippedBox + Offset, 0.001f, W, "the ElectricalBox02");
                }
            }
            foreach (JsonElement lane in Comp(root.Value, "m_SubLanes"))
            {
                if (lane.GetProperty("m_LanePrefab").GetString() != LvWireLane)
                    continue;
                JsonElement ni = lane.GetProperty("m_NodeIndex"), c = lane.GetProperty("m_BezierCurve");
                int x = ni.GetProperty("x").GetInt32(), y = ni.GetProperty("y").GetInt32();
                if (x >= 10 && x <= 12 && x == y)
                    Near(P(c, "a"), ShippedInsulators[x - 10] + Offset, 0.001f, W, "insulator anchor " + x);
                else if (x == 13 && y == 14)
                {
                    risers++;
                    s_RiserA = P(c, "a");
                    s_RiserB = P(c, "b");
                    s_RiserC = P(c, "c");
                    s_RiserD = P(c, "d");
                }
            }
            if (!s_Check(stubs == 1 && poles == 1 && boxes == 1 && risers == 1, W,
                         "the FG base has " + stubs + " LV stub(s), " + poles + " pole(s), " + boxes + " box(es), " + risers + " riser(s); want 1 each"))
                return;
            Near(s_StubA, LvStubMoveRules.ShippedStubA + Offset, 0.001f, W, "the LV stub a");
            Near(s_StubD, LvStubMoveRules.ShippedStubD + Offset, 0.001f, W, "the LV stub d");
            Near(s_RiserA, LvStubMoveRules.ShippedRiserA + Offset, 0.001f, W, "the riser a");
            Near(s_RiserD, LvStubMoveRules.ShippedRiserD + Offset, 0.001f, W, "the riser d");
            StationDef fg = FgBase();
            s_Check(fg != null && math.distance(fg.LvStubLocalA, s_StubA) <= 0.001f && math.distance(fg.LvStubLocalB, s_StubD) <= 0.001f, W,
                    "SkiCatalog's FG LV stub is not the mirror's row");
            // the other base stations keep their 1.0.4 service (the move is FG only)
            var others = new Dictionary<string, float3>
            {
                ["SkiDQBaseStationBuilding"] = new float3(-6f, 0f, -11.5f), ["SkiGondolaBaseStationBuilding"] = new float3(-6f, 0f, -11.5f),
                ["SkiTramBaseStationBuilding"] = new float3(-12f, 0f, -9f),
            };
            foreach (KeyValuePair<string, float3> kv in others)
            {
                JsonElement? o = Mirror(kv.Key, W);
                if (o == null)
                    continue;
                foreach (JsonElement net in Comp(o.Value, "m_SubNets"))
                    if (net.GetProperty("m_NetPrefab").GetString() == LvMarkerCid)
                        Near(P(net.GetProperty("m_BezierCurve"), "a"), kv.Value, 0.001f, W, kv.Key + " LV stub a");
            }
            s_Mirror = true;
            Report.Add("LS142-ROWS FG LV service moved by (-0.3, 0, 12): stub (" + F(s_StubA) + ") -> (" + F(s_StubD) + "), riser (" + F(s_RiserA) +
                       ") -> (" + F(s_RiserD) + ")");
        }

        // ================================================================ LS142-CLASS

        private static void Classify()
        {
            const string W = "lvstub/LS142-CLASS";
            float3 ta = LvStubMoveRules.ShippedStubA + Offset, td = LvStubMoveRules.ShippedStubD + Offset;
            foreach ((float3 pos, quaternion rot) in Poses())
            {
                float3 s = Local(pos, rot, World(pos, rot, LvStubMoveRules.ShippedStubA));
                float3 e = Local(pos, rot, World(pos, rot, LvStubMoveRules.ShippedStubD));
                s_Check(LvStubMoveRules.Classify(s, e, ta, td, out bool rev) == LvStubSpot.AtShipped && !rev, W, "a 1.0.x stub at " + F(pos) + " is not AtShipped");
                s_Check(LvStubMoveRules.Classify(e, s, ta, td, out rev) == LvStubSpot.AtShipped && rev, W, "a reversed 1.0.x stub is not AtShipped reversed");
                s_Check(LvStubMoveRules.Classify(ta, td, ta, td, out rev) == LvStubSpot.AtTarget && !rev, W, "a new stub is not AtTarget");
                s_Check(LvStubMoveRules.Classify(td, ta, ta, td, out rev) == LvStubSpot.AtTarget && rev, W, "a reversed new stub is not AtTarget");
            }
            float3 sa = LvStubMoveRules.ShippedStubA, sd = LvStubMoveRules.ShippedStubD;
            s_Check(LvStubMoveRules.Classify(sa, sd, sa, sd, out _) == LvStubSpot.AtTarget, W,
                    "a game whose prefab is still the 1.0.x one: the stub must count as in place (nothing moves)");
            s_Check(LvStubMoveRules.Classify(sa + new float3(0f, 2.5f, 0f), sd + new float3(0f, -1.5f, 0f), ta, td, out _) == LvStubSpot.AtShipped, W,
                    "the node heights must not be compared (terrain)");
            s_Check(LvStubMoveRules.Classify(sa + new float3(0.5f, 0f, 0f), sd, ta, td, out _) == LvStubSpot.Elsewhere, W, "a stub 0.5 m off is not Elsewhere");
            s_Check(LvStubMoveRules.Classify(sa, sd + new float3(0f, 0f, -3f), ta, td, out _) == LvStubSpot.Elsewhere, W, "a 6 m stub is not Elsewhere");
            s_Check(LvStubMoveRules.Classify(sa + new float3(0.09f, 0f, 0.0f), sd, ta, td, out _) == LvStubSpot.AtShipped, W,
                    "9 cm off is inside MatchM (" + LvStubMoveRules.MatchM + " m)");
        }

        // ================================================================ LS142-MOVE

        private static void Move()
        {
            const string W = "lvstub/LS142-MOVE";
            float3 ta = LvStubMoveRules.ShippedStubA + Offset, td = LvStubMoveRules.ShippedStubD + Offset;
            foreach ((float3 pos, quaternion rot) in Poses())
            {
                foreach (bool rev in new[] { false, true })
                {
                    // the old stub: nodes placed at the station height + a terrain offset, the curve straight between them
                    float3 sLocal = (rev ? LvStubMoveRules.ShippedStubD : LvStubMoveRules.ShippedStubA) + new float3(0f, 0.37f, 0f);
                    float3 eLocal = (rev ? LvStubMoveRules.ShippedStubA : LvStubMoveRules.ShippedStubD) + new float3(0f, 0.37f, 0f);
                    float3 s = World(pos, rot, sLocal), e = World(pos, rot, eLocal);
                    float3 a = s, b = math.lerp(s, e, 1f / 3f), c = math.lerp(s, e, 2f / 3f), d = e;
                    float3 mid = math.lerp(s, e, 0.4f);
                    LvStubSpot spot = LvStubMoveRules.Classify(Local(pos, rot, s), Local(pos, rot, e), ta, td, out bool reversed);
                    if (!s_Check(spot == LvStubSpot.AtShipped && reversed == rev, W, "the fixture is not AtShipped"))
                        continue;
                    LvStubMoveRules.StubDeltas(rot, ta, td, reversed, out float3 ds, out float3 de);
                    float3 ns = s + ds, ne = e + de, nmid = mid + math.lerp(ds, de, 0.4f);
                    LvStubMoveRules.Blend(ref a, ref b, ref c, ref d, ds, de);
                    float3 want = rev ? td : ta, wantE = rev ? ta : td;
                    float3 ls = Local(pos, rot, ns), le = Local(pos, rot, ne);
                    s_Check(math.distance(ls.xz, want.xz) <= 1e-3f && math.abs(ls.y - 0.37f) <= 1e-3f, W,
                            "the start node lands at local " + F(ls) + ", want (" + F(want) + ") at y 0.37");
                    s_Check(math.distance(le.xz, wantE.xz) <= 1e-3f && math.abs(le.y - 0.37f) <= 1e-3f, W, "the end node lands at local " + F(le));
                    s_Check(math.distance(a, ns) <= 1e-3f && math.distance(d, ne) <= 1e-3f, W, "the stub curve's ends are not on its moved nodes");
                    s_Check(math.distance(b, math.lerp(ns, ne, 1f / 3f)) <= 1e-3f && math.distance(c, math.lerp(ns, ne, 2f / 3f)) <= 1e-3f, W,
                            "the moved stub curve is not the straight one between its nodes");
                    s_Check(math.distance(nmid, math.lerp(ns, ne, 0.4f)) <= 1e-3f, W, "a node on the stub's middle left it");
                    s_Check(LvStubMoveRules.Classify(ls, le, ta, td, out _) == LvStubSpot.AtTarget, W, "the second pass would move it again");
                    s_Check(math.abs(math.distance(ns, ne) - 3f) <= 1e-3f, W, "the moved stub is " + math.distance(ns, ne) + " m, want 3");
                }
            }
        }

        // ================================================================ LS142-RECURVE

        private static void Recurve()
        {
            const string W = "lvstub/LS142-RECURVE";
            float3 far = new float3(512.25f, 230f, -88.5f), tip = new float3(530f, 221.5f, -95f);
            float3 delta = new float3(3.1f, 0f, -11.6f);
            foreach (float h in new[] { 0f, 0.05f, 0.2f })
            {
                // a straight power line from the player's far pole to the stub tip (tip = the edge's end)
                LvStubMoveRules.StraightCurve(far, tip, h, out float3 b0, out float3 c0);
                float3 a = far, b = b0, c = c0, d = tip;
                s_Check(LvStubMoveRules.IsStraight(a, b, c, d, h), W, "a vanilla straight line (hanging " + h + ") is not IsStraight");
                bool straight = LvStubMoveRules.Recurve(ref a, ref b, ref c, ref d, float3.zero, delta, h);
                s_Check(straight && math.distance(a, far) <= 1e-4f && math.distance(d, tip + delta) <= 1e-4f, W, "the end did not follow the node");
                LvStubMoveRules.StraightCurve(far, tip + delta, h, out float3 wb, out float3 wc);
                s_Check(math.distance(b, wb) <= 1e-4f && math.distance(c, wc) <= 1e-4f, W, "the line is not re-drawn straight with hanging " + h);
                // the same line with the stub tip as its START
                a = tip; d = far;
                LvStubMoveRules.StraightCurve(tip, far, h, out b, out c);
                LvStubMoveRules.Recurve(ref a, ref b, ref c, ref d, delta, float3.zero, h);
                s_Check(math.distance(a, tip + delta) <= 1e-4f && math.distance(d, far) <= 1e-4f && LvStubMoveRules.IsStraight(a, b, c, d, h), W,
                        "a line starting at the stub (hanging " + h + ")");
            }
            // a curved line keeps its shape: the blend
            float3 ca = far, cb = far + new float3(4f, 0f, 6f), cc = tip + new float3(-2f, 0f, 5f), cd = tip;
            float3 ob = cb, oc = cc;
            bool st = LvStubMoveRules.Recurve(ref ca, ref cb, ref cc, ref cd, float3.zero, delta, 0.05f);
            s_Check(!st && math.distance(ca, far) <= 1e-4f && math.distance(cd, tip + delta) <= 1e-4f &&
                    math.distance(cb, ob + delta / 3f) <= 1e-4f && math.distance(cc, oc + delta * 2f / 3f) <= 1e-4f, W,
                    "a curved line is not moved by the blend (1/3, 2/3 of the end's move on b, c)");
        }

        // ================================================================ LS142-RISER

        private static void Riser()
        {
            const string W = "lvstub/LS142-RISER";
            if (!s_Mirror)
                return;
            foreach ((float3 pos, quaternion rot) in Poses())
            {
                float3 oa = World(pos, rot, LvStubMoveRules.ShippedRiserA), od = World(pos, rot, LvStubMoveRules.ShippedRiserD);
                foreach (float h in new[] { 0f, 0.1f })
                {
                    LvStubMoveRules.RiserRowCurve(s_RiserA, s_RiserB, s_RiserC, s_RiserD, h, out float3 ra, out float3 rb, out float3 rc, out float3 rd);
                    s_Check(math.distance(rb, s_RiserB) <= 2e-3f && math.distance(rc, s_RiserC) <= 2e-3f, W,
                            "hanging " + h + ": a vertical riser's inner points are not the row's (" + F(rb) + ", " + F(rc) + ")");
                    foreach (bool rev in new[] { false, true })
                    {
                        float3 la = Local(pos, rot, rev ? od : oa), ld = Local(pos, rot, rev ? oa : od);
                        LvStubSpot spot = LvStubMoveRules.ClassifyRiser(la, ld, ra, rd, out bool reversed);
                        s_Check(spot == LvStubSpot.AtShipped && reversed == rev, W, "the 1.0.x riser lane is " + spot + (reversed ? " reversed" : ""));
                        float3 na = World(pos, rot, reversed ? rd : ra), nd = World(pos, rot, reversed ? ra : rd);
                        s_Check(LvStubMoveRules.ClassifyRiser(Local(pos, rot, na), Local(pos, rot, nd), ra, rd, out _) == LvStubSpot.AtTarget, W,
                                "the re-seated riser is not in place on the next pass");
                        s_Check(math.abs(math.distance(na, nd) - 7.7f) <= 1e-3f && math.distance(na.xz, nd.xz) <= 1e-3f, W, "the re-seated riser is not a 7.7 m drop");
                    }
                }
                s_Check(LvStubMoveRules.ClassifyRiser(Local(pos, rot, oa) + new float3(0f, 0f, 0.4f), Local(pos, rot, od), s_RiserA, s_RiserD, out _) ==
                        LvStubSpot.Elsewhere, W, "a riser 0.4 m off is not Elsewhere");
                // a game whose prefab still has the 1.0.x riser row: the old lane is in place
                s_Check(LvStubMoveRules.ClassifyRiser(Local(pos, rot, oa), Local(pos, rot, od), LvStubMoveRules.ShippedRiserA, LvStubMoveRules.ShippedRiserD, out _) ==
                        LvStubSpot.AtTarget, W, "an old prefab must leave the riser in place");
            }
        }

        // ================================================================ LS142-LINE

        private static void Line()
        {
            const string W = "lvstub/LS142-LINE";
            string none = LvStubMoveRules.LoadLine(new LvStubMoveRules.Counts());
            s_Check(none.StartsWith("LvStubMove: ", StringComparison.Ordinal) && none.Contains("no fixed-grip base station"), W, "no stations: " + none);
            var n = new LvStubMoveRules.Counts { Bases = 5, Moved = 3, AtTarget = 1, Elsewhere = 1, WireEdges = 4, StraightEdges = 4, MidNodes = 1,
                                                 RisersMoved = 2, RisersInPlace = 1, RisersNone = 2, Tagged = 19 };
            string line = LvStubMoveRules.LoadLine(n);
            s_Check(line.Contains("5 fixed-grip base station(s): 3 LV stub(s) moved") && line.Contains("4 wire edge(s)") &&
                    line.Contains("1 already at the new corner") && line.Contains("1 elsewhere") && line.Contains("risers: 2 moved, 1 in place, 2 none") &&
                    line.Contains("19 entities tagged Updated") && !line.Contains("old one"), W, "the counts line: " + line);
            n.PrefabOld = true;
            s_Check(LvStubMoveRules.LoadLine(n).Contains("still has the 1.0.x LV row"), W, "no old-prefab note");
            s_Check(line.IndexOf('\n') < 0 && line.IndexOf('\u2014') < 0, W, "the load line is one line without dashes");
            Report.Add("LS142-LINE " + line);
        }

        // ================================================================ LS142-SRC

        private static void Sources()
        {
            const string W = "lvstub/LS142-SRC";
            string mod = Read("mod/SkiResortMod/Mod.cs", W), sys = Read("mod/SkiResortMod/Systems/LvStubMoveSystem.cs", W);
            if (mod == null || sys == null)
                return;
            s_Check(mod.Contains("updateSystem.UpdateAt<LvStubMoveSystem>(SystemUpdatePhase.Modification1);"), W, "Mod.cs: LvStubMoveSystem is not UpdateAt Modification1");
            s_Check(Regex.IsMatch(sys, @"m_Pending = mode == GameMode\.Game;"), W, "the pass is not armed per Game load");
            int pend = sys.IndexOf("m_Pending = false;", StringComparison.Ordinal), tr = sys.IndexOf("try", pend < 0 ? 0 : pend, StringComparison.Ordinal);
            s_Check(pend > 0 && tr > pend, W, "m_Pending is not cleared before the try (an exception must end the pass until the next load)");
            s_Check(sys.Contains("m_Error.Fail(nameof(LvStubMoveSystem), ") && sys.Contains("catch (Exception e)"), W, "no one-shot !!! catch (ErrorLatch)");
            s_Check(Regex.Matches(sys, @"Mod\.Log\.Info\(").Count == 2, W, "LvStubMoveSystem writes other Info lines than its created line and the load line");
            s_Check(!sys.Contains("AddComponent<Applied>") && !sys.Contains("DestroyEntity") && !sys.Contains("CreateEntity") &&
                    !sys.Contains("AddComponent<Deleted>"), W, "the pass must only write positions, curves and Updated");
        }

        // ================================================================ helpers

        private static IEnumerable<(float3, quaternion)> Poses()
        {
            yield return (float3.zero, quaternion.identity);
            yield return (new float3(1234.5f, 456.75f, -789.25f), quaternion.RotateY(math.radians(37f)));
            yield return (new float3(-3000f, 1200f, 2500f), quaternion.RotateY(math.radians(-143.5f)));
            yield return (new float3(10f, 0f, 10f), quaternion.RotateY(math.radians(270f)));
        }

        private static float3 World(float3 pos, quaternion rot, float3 local) => LvStubMoveRules.ToWorld(pos, rot, local);
        private static float3 Local(float3 pos, quaternion rot, float3 world) => LvStubMoveRules.ToLocal(pos, rot, world);

        private static void Near(float3 got, float3 want, float tol, string w, string what) =>
            s_Check(math.distance(got, want) <= tol, w, what + " is at (" + F(got) + "), want (" + F(want) + ")");

        private static StationDef FgBase()
        {
            foreach (StationDef st in SkiCatalog.Stations)
                if (st.Prefab == SkiCatalog.Names.StationFixedGripBase)
                    return st;
            return null;
        }

        private static JsonElement? Mirror(string name, string w)
        {
            string path = CatalogTests.RepoFile("gamedata-mirror/ImportedData/" + name + "/" + name + ".Prefab");
            if (!s_Check(path != null, w, name + ".Prefab not in gamedata-mirror"))
                return null;
            string text = Regex.Replace(File.ReadAllText(path), "\\$fstrref:(\"[^\"]*\")", "$1");
            return JsonDocument.Parse(text).RootElement;
        }

        private static IEnumerable<JsonElement> Comp(JsonElement root, string field)
        {
            foreach (JsonElement comp in root.GetProperty("components").GetProperty("$rcontent").EnumerateArray())
                if (comp.TryGetProperty(field, out JsonElement list))
                    foreach (JsonElement row in list.GetProperty("$rcontent").EnumerateArray())
                        yield return row;
        }

        private static float3 P(JsonElement e, string field)
        {
            JsonElement v = e.GetProperty(field);
            return new float3(v.GetProperty("x").GetSingle(), v.GetProperty("y").GetSingle(), v.GetProperty("z").GetSingle());
        }

        private static string Read(string rel, string w)
        {
            string p = CatalogTests.RepoFile(rel);
            s_Check(p != null, w, rel + " not found");
            return p != null ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }

        private static string F(float3 v) => v.x.ToString("0.###") + ", " + v.y.ToString("0.###") + ", " + v.z.ToString("0.###");
    }
}
