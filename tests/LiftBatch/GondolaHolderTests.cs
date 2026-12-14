// LiftBatch GR137: the gondola 8D's door holders and the riders' gear in a gondola cabin (RiderGearRules ModeCabin).
// - GR137-NUMS   RiderGearRules' holder numbers = lift_cabin.py G_HOLD / HOLD_SKI_TAIL_M / HOLD_BOARD_HALF_M; the cabin floor's
//                pitches (SkiCustodyRules CabinPitchXM / CabinRowPitchM) = HOLD_SEATS; HolderReachM = HOLDER_ENV gear's outboard
//                edge = carriers.json gd8 bounds_lat_m outboard = lift_cabin CARRIERS = SkiCatalog's gondola CarrierHalfWidthM.
// - GR137-MODE   a visible gondola cabin rider wears gear; hidden, leaving or season-closed riders, the tram's carriage and a cabin of
//                another lift id do not.
// - GR137-SLOT   eight seats: holder = row (seat / 4), pocket = column (seat % 4), each pocket once; CabinSeat finds each seat from
//                its own SeatOffset and from a rider 10 cm off it; the pockets along travel 10 cm or more apart (also across the
//                two holders: pocket_shift).
// - GR137-POSE   HolderSkis / AisleBoard / CabinGear = lift_cabin.holder_gear's poses mirrored to the game frame, as
//                assets/blender/tests/test_cabin_holders.py --measure prints them (1 mm, quaternion dot 1e-4).
// - GR137-AISLE  the boards: over the 8D floor (G_GLS floor_z), inside the cabin's room, 5 cm or more off every rider of both
//                rows (a 0.40 x 0.26 m torso on 0.30 x 0.22 m legs at each seat); no two boards meet.
// - GR137-SRC    the wiring: the cabin wears the carry pair (SkiSkierSkisCarry) and no poles, the pose job's cabin branch in the
//                body's frame, KindOf no longer stops the cabin, the ledger and the bridge read count the gondola.
// - GR137-MESH   the import: SkiGondolaCabin8 (gamedata-mirror) points at the 8-seat body Mesh it draws (MeshBody: the E
//                body, holder boxes in the body paint), which carries the 8C mesh's ColorProperties, its own LOD1 / LOD2 and bounds
//                that hold the holders inside HolderReachM.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static LiftBatch.Tolerance;

namespace LiftBatch
{
    public static class GondolaHolderTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        // the board mesh (skier_gear.py build_board, mesh frame: x across, y bindings, z nose) as test_cabin_holders.py H4 measures
        // it: across +-0.176 (the bindings' heel cups past the 0.146 edge), base 0 to the highbacks 0.211, nose / tail +-0.775
        private const float BoardBoxX = 0.176f, BoardBoxY = 0.211f;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Nums();
            Modes();
            Slots();
            Poses();
            Aisle();
            Sources();
            Mesh();
        }

        // ================================================================ GR137-NUMS

        private static void Nums()
        {
            const string W = "gear/GR137-NUMS";
            string cab = Read("assets/blender/lift_cabin.py", W), json = Read("catalog/carriers.json", W);
            if (cab == null || json == null)
                return;
            string h = Block(cab, "G_HOLD = dict(", W);
            if (h == null)
                return;
            CheckNear(s_Check, Pair(h, "z_center", 0, W), RiderGearRules.HolderZ0, 1e-5, W, "HolderZ0 = G_HOLD z_center[0]");
            CheckNear(s_Check, Pair(h, "z_center", 1, W), RiderGearRules.HolderZ1, 1e-5, W, "HolderZ1 = G_HOLD z_center[1]");
            CheckNear(s_Check, Key(h, "pitch", W), RiderGearRules.PocketPitchM, 1e-5, W, "PocketPitchM = G_HOLD pitch");
            CheckNear(s_Check, Key(h, "pocket_shift", W), RiderGearRules.PocketShiftM, 1e-5, W, "PocketShiftM = G_HOLD pocket_shift");
            CheckNear(s_Check, Key(h, "y_top", W) + Key(h, "plate_t", W), RiderGearRules.HolderPlateTopY, 1e-5, W, "HolderPlateTopY = G_HOLD y_top + plate_t");
            CheckNear(s_Check, Key(h, "ski_u", W), RiderGearRules.HolderSkiU, 1e-5, W, "HolderSkiU = G_HOLD ski_u");
            CheckNear(s_Check, Key(h, "tail_low", W), RiderGearRules.HolderTailLowY, 1e-5, W, "HolderTailLowY = G_HOLD tail_low");
            CheckNear(s_Check, Key(h, "tail_high", W), RiderGearRules.HolderTailHighY, 1e-5, W, "HolderTailHighY = G_HOLD tail_high");
            CheckNear(s_Check, Key(h, "lean_deg", W), RiderGearRules.HolderLeanDeg, 1e-5, W, "HolderLeanDeg = G_HOLD lean_deg");
            CheckNear(s_Check, Key(h, "fan_deg_per_m", W), RiderGearRules.HolderFanDegPerM, 1e-5, W, "HolderFanDegPerM = G_HOLD fan_deg_per_m");
            CheckNear(s_Check, Key(h, "floor_y", W), RiderGearRules.AisleFloorY, 1e-5, W, "AisleFloorY = G_HOLD floor_y");
            CheckNear(s_Check, Key(h, "aisle_gap", W), RiderGearRules.AisleGapM, 1e-5, W, "AisleGapM = G_HOLD aisle_gap");
            CheckNear(s_Check, Py(cab, "HOLD_SKI_TAIL_M", W), RiderGearRules.SkiTailM, 1e-5, W, "SkiTailM = HOLD_SKI_TAIL_M (the carry pair's tail)");
            CheckNear(s_Check, Py(cab, "HOLD_BOARD_HALF_M", W), RiderGearRules.BoardHalfLenM, 1e-5, W, "BoardHalfLenM = HOLD_BOARD_HALF_M");
            // the cabin floor
            Match seats = Regex.Match(cab, @"(?m)^HOLD_SEATS = dict\(col=(-?[0-9.]+), row=(-?[0-9.]+), seats=([0-9]+)\)");
            s_Check(seats.Success, W, "lift_cabin.py HOLD_SEATS not found");
            LiftTypeDef g = SkiCatalog.LiftById("gondola");
            s_Check(g != null, W, "no gondola in the catalog");
            if (seats.Success && g != null)
            {
                CheckNear(s_Check, Num(seats.Groups[1].Value), SkiCustodyRules.CabinPitchXM, 1e-5, W, "CabinPitchXM = HOLD_SEATS col");
                CheckNear(s_Check, Num(seats.Groups[2].Value), SkiCustodyRules.CabinRowPitchM, 1e-5, W, "CabinRowPitchM = HOLD_SEATS row");
                CheckNear(s_Check, Num(seats.Groups[3].Value), g.SeatsPerCarrier, 1e-5, W, "the gondola's SeatsPerCarrier = HOLD_SEATS seats");
                s_Check(g.SeatsPerCarrier == 8, W, "the holders carry 8 pairs: the gondola has " + g.SeatsPerCarrier + " seats");
            }
            // the envelope: one number in five places
            Match env = Regex.Match(cab, @"""gear"": dict\(u=\((-?[0-9.]+), (-?[0-9.]+)\)");
            s_Check(env.Success, W, "lift_cabin.py HOLDER_ENV gear not found");
            if (env.Success)
                CheckNear(s_Check, Num(env.Groups[2].Value), RiderGearRules.HolderReachM, 1e-5, W, "HolderReachM = HOLDER_ENV gear outboard");
            Match cj = Regex.Match(json, @"""gd8""[\s\S]*?""bounds_lat_m"":\s*\[(-?[0-9.]+),\s*(-?[0-9.]+)\]");
            s_Check(cj.Success, W, "carriers.json gd8 bounds_lat_m not found");
            if (cj.Success)
                CheckNear(s_Check, Num(cj.Groups[2].Value), RiderGearRules.HolderReachM, 1e-5, W, "carriers.json gd8 bounds_lat_m outboard = HolderReachM");
            Match cc = Regex.Match(cab, @"""bounds_lat_m"": \[(-?[0-9.]+), (-?[0-9.]+)\]");
            s_Check(cc.Success, W, "lift_cabin.py CARRIERS gd8 bounds_lat_m not found");
            if (cc.Success)
                CheckNear(s_Check, Num(cc.Groups[2].Value), RiderGearRules.HolderReachM, 1e-5, W, "lift_cabin CARRIERS gd8 bounds_lat_m outboard = HolderReachM");
            if (g != null)
                CheckNear(s_Check, RiderGearRules.HolderReachM, g.CarrierHalfWidthM, 1e-5, W, "SkiCatalog gondola CarrierHalfWidthM = HolderReachM");
            Report.Add($"GR137-NUMS holders z {RiderGearRules.HolderZ0} / {RiderGearRules.HolderZ1}, pitch {RiderGearRules.PocketPitchM} " +
                       $"+ shift {RiderGearRules.PocketShiftM}, plate {RiderGearRules.HolderPlateTopY}, reach {RiderGearRules.HolderReachM}; " +
                       $"floor {SkiCustodyRules.CabinPitchXM} x {SkiCustodyRules.CabinRowPitchM}");
        }

        // ================================================================ GR137-MODE

        private static void Modes()
        {
            const string W = "gear/GR137-MODE";
            byte cab = SkiCustodyRules.KindCabin;
            s_Check(RiderGearRules.ModeFor(cab, "gondola", false, false, false) == RiderGearRules.ModeCabin, W, "a gondola rider");
            s_Check(RiderGearRules.ModeFor(cab, "gondola", true, false, false) == RiderGearRules.ModeNone, W, "a hidden gondola rider");
            s_Check(RiderGearRules.ModeFor(cab, "gondola", false, true, false) == RiderGearRules.ModeNone, W, "a season-closed gondola");
            s_Check(RiderGearRules.ModeFor(cab, "gondola", false, false, true) == RiderGearRules.ModeNone, W, "a gondola rider leaving");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindCarriage, "tram", false, false, false) == RiderGearRules.ModeNone, W, "the tram");
            s_Check(RiderGearRules.ModeFor(cab, "tram", false, false, false) == RiderGearRules.ModeNone, W, "a cabin of the tram's id");
            s_Check(RiderGearRules.ModeFor(cab, null, false, false, false) == RiderGearRules.ModeNone, W, "a cabin of an unknown lift");
            s_Check(RiderGearRules.ModeCabin != RiderGearRules.ModeNone && RiderGearRules.ModeCabin != RiderGearRules.ModeLine &&
                    RiderGearRules.ModeCabin != RiderGearRules.ModeFixedGrip && RiderGearRules.ModeCabin != RiderGearRules.ModeDetachable,
                    W, "ModeCabin shares a value with another mode");
        }

        // ================================================================ GR137-SLOT

        private static void Slots()
        {
            const string W = "gear/GR137-SLOT";
            LiftTypeDef g = SkiCatalog.LiftById("gondola");
            if (g == null)
                return;
            bool[,] used = new bool[2, 4];
            float3[] nudge = { float3.zero, new float3(0.1f, 0f, 0f), new float3(-0.1f, 0f, 0.1f), new float3(0f, 0.05f, -0.1f) };
            for (int s = 0; s < g.SeatsPerCarrier; s++)
            {
                float3 at = SkiCustodyRules.SeatOffset(s, g.SeatsPerCarrier, false, g.SeatTopM, g.SeatZM);
                foreach (float3 d in nudge)
                {
                    int seat = RiderGearRules.CabinSeat(at + d, g.SeatsPerCarrier, g.SeatTopM, g.SeatZM, out int holder, out int pocket);
                    s_Check(seat == s && holder == s / 4 && pocket == s % 4, W,
                            $"seat {s} (+{d}) -> seat {seat}, holder {holder}, pocket {pocket}");
                }
                RiderGearRules.CabinSeat(at, g.SeatsPerCarrier, g.SeatTopM, g.SeatZM, out int h0, out int p0);
                s_Check(!used[h0, p0], W, $"pocket {p0} of holder {h0} twice");
                used[h0, p0] = true;
            }
            var z = new List<float>();
            for (int hd = 0; hd < 2; hd++)
                for (int p = 0; p < 4; p++)
                    z.Add(RiderGearRules.HolderPocketZ(hd, p));
            float gap = float.MaxValue;
            for (int i = 1; i < z.Count; i++)
                gap = math.min(gap, z[i] - z[i - 1]);
            s_Check(gap >= RiderGearRules.PocketPitchM - 1e-5f, W, $"two pockets {gap:F4} m apart along travel (the pairs' bindings meet)");
            Report.Add($"GR137-SLOT 8 seats -> 2 holders x 4 pockets, pockets {gap:F4} m apart or more " +
                       $"(the two inner ones {z[4] - z[3]:F4})");
        }

        // ================================================================ GR137-POSE

        // test_cabin_holders.py --measure, game frame (holder_gear's raw poses with x negated, R -> M R M), per game seat 0..7
        private static readonly float[,] PairPos =
        {
            { 1.14249f, 1.03618f, -0.37918f }, { 1.15314f, 1.15790f, -0.27880f }, { 1.14274f, 1.03904f, -0.16160f }, { 1.15329f, 1.15961f, -0.05434f },
            { 1.14279f, 1.03960f, 0.05652f }, { 1.15323f, 1.15901f, 0.17052f }, { 1.14263f, 1.03785f, 0.27424f }, { 1.15298f, 1.15611f, 0.39486f },
        };
        private static readonly float[,] PairRot =
        {
            { -0.73995f, 0.03231f, -0.02931f, 0.67125f }, { -0.73051f, 0.03189f, -0.02976f, 0.68151f },
            { -0.72092f, 0.03148f, -0.03020f, 0.69165f }, { -0.71119f, 0.03105f, -0.03063f, 0.70164f },
            { -0.70130f, 0.03062f, -0.03107f, 0.71153f }, { -0.69129f, 0.03018f, -0.03149f, 0.72126f },
            { -0.68116f, 0.02974f, -0.03191f, 0.73084f }, { -0.67088f, 0.02929f, -0.03232f, 0.74028f },
        };
        private static readonly float[] BoardX = { -0.681f, -0.231f, 0.219f, 0.669f, -0.669f, -0.219f, 0.231f, 0.681f };
        private const float BoardY = 0.84f;
        private static readonly quaternion BoardRow0 = new quaternion(-0.5f, 0.5f, 0.5f, 0.5f), BoardRow1 = new quaternion(-0.5f, -0.5f, -0.5f, 0.5f);

        private static void Poses()
        {
            const string W = "gear/GR137-POSE";
            LiftTypeDef g = SkiCatalog.LiftById("gondola");
            if (g == null)
                return;
            float worstP = 0f, worstQ = 0f;
            for (int s = 0; s < 8; s++)
            {
                float3 at = SkiCustodyRules.SeatOffset(s, g.SeatsPerCarrier, false, g.SeatTopM, g.SeatZM);
                var wantP = new float3(PairPos[s, 0], PairPos[s, 1], PairPos[s, 2]);
                var wantQ = new quaternion(PairRot[s, 0], PairRot[s, 1], PairRot[s, 2], PairRot[s, 3]);
                RiderGearRules.HolderSkis(s / 4, s % 4, out float3 p, out quaternion q);
                Pose(W, $"pair seat {s}", wantP, wantQ, p, q, ref worstP, ref worstQ);
                RiderGearRules.CabinGear(SkiCarrierRules.BoardNone, at, g.SeatsPerCarrier, g.SeatTopM, g.SeatZM, out p, out q);
                Pose(W, $"CabinGear skier seat {s}", wantP, wantQ, p, q, ref worstP, ref worstQ);
                var wantB = new float3(BoardX[s], BoardY, g.SeatZM);
                quaternion wantR = s < 4 ? BoardRow0 : BoardRow1;
                foreach (byte b in new[] { SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardGoofy })
                {
                    RiderGearRules.CabinGear(b, at, g.SeatsPerCarrier, g.SeatTopM, g.SeatZM, out p, out q);
                    Pose(W, $"CabinGear board {b} seat {s}", wantB, wantR, p, q, ref worstP, ref worstQ);
                }
            }
            Report.Add($"GR137-POSE 8 pairs + 16 boards = holder_gear mirrored: worst {worstP * 1000f:F2} mm, quaternion 1 - |dot| {worstQ:E1}");
        }

        private static void Pose(string w, string what, float3 wantP, quaternion wantQ, float3 p, quaternion q, ref float worstP, ref float worstQ)
        {
            float dp = math.distance(wantP, p), dq = 1f - math.abs(math.dot(wantQ.value, math.normalize(q).value));
            worstP = math.max(worstP, dp);
            worstQ = math.max(worstQ, dq);
            s_Check(dp <= 1e-3f && dq <= 1e-4f, w, $"{what}: pos {p} rot {q.value} (want {wantP} / {wantQ.value})");
        }

        // ================================================================ GR137-AISLE

        private static void Aisle()
        {
            const string W = "gear/GR137-AISLE";
            LiftTypeDef g = SkiCatalog.LiftById("gondola");
            string cab = Read("assets/blender/lift_cabin.py", W);
            if (g == null || cab == null)
                return;
            string gls = Block(cab, "G_GLS = dict(", W);
            double floorZ = gls != null ? Key(gls, "floor_z", W) : double.NaN;
            var boards = new List<(float3 lo, float3 hi)>();
            var riders = new List<(float3 lo, float3 hi)>();
            for (int s = 0; s < g.SeatsPerCarrier; s++)
            {
                float3 at = SkiCustodyRules.SeatOffset(s, g.SeatsPerCarrier, false, g.SeatTopM, g.SeatZM);
                riders.Add((at + new float3(-0.20f, 0.85f, -0.13f), at + new float3(0.20f, 1.47f, 0.13f)));   // torso
                riders.Add((at + new float3(-0.15f, 0f, -0.11f), at + new float3(0.15f, 0.85f, 0.11f)));      // legs
                RiderGearRules.CabinGear(SkiCarrierRules.BoardRegular, at, g.SeatsPerCarrier, g.SeatTopM, g.SeatZM, out float3 p, out quaternion q);
                float3 lo = new float3(float.MaxValue), hi = new float3(float.MinValue);
                for (int c = 0; c < 8; c++)
                {
                    var corner = new float3((c & 1) != 0 ? BoardBoxX : -BoardBoxX, (c & 2) != 0 ? BoardBoxY : 0f,
                                            (c & 4) != 0 ? RiderGearRules.BoardHalfLenM : -RiderGearRules.BoardHalfLenM);
                    float3 wc = p + math.mul(q, corner);
                    lo = math.min(lo, wc);
                    hi = math.max(hi, wc);
                }
                boards.Add((lo, hi));
                s_Check(lo.y >= floorZ - 1e-4, W, $"board {s} under the floor: {lo.y:F4} < G_GLS floor_z {floorZ}");
                float2 datum = new float2(0f, g.SeatZM), room = new float2(g.RoomHalfXM, g.RoomHalfZM);
                s_Check(math.all(math.abs(lo.xz - datum) <= room) && math.all(math.abs(hi.xz - datum) <= room), W,
                        $"board {s} leaves the riders' room: {lo} .. {hi} (room +-{g.RoomHalfXM} x +-{g.RoomHalfZM})");
            }
            float worst = float.MaxValue;
            for (int b = 0; b < boards.Count; b++)
            {
                foreach (var r in riders)
                    worst = math.min(worst, Gap(boards[b], r));
                for (int o = b + 1; o < boards.Count; o++)
                    s_Check(Gap(boards[b], boards[o]) > 0.002f, W, $"boards {b} and {o} meet");
            }
            s_Check(worst >= 0.05f, W, $"a board {worst:F3} m off a rider (want 5 cm)");
            Report.Add($"GR137-AISLE 8 boards on the floor (G_GLS {floorZ}), in the room, {worst:F3} m or more off the riders (rows " +
                       $"+-{SkiCustodyRules.CabinRowPitchM / 2f:F3})");
        }

        private static float Gap((float3 lo, float3 hi) a, (float3 lo, float3 hi) b) =>
            math.length(math.max(0f, math.max(a.lo - b.hi, b.lo - a.hi)));

        // ================================================================ GR137-SRC

        private static void Sources()
        {
            const string W = "gear/GR137-SRC";
            string sys = Read("mod/SkiResortMod/Systems/SkiRiderGearSystem.cs", W), who = Read("mod/SkiResortMod/Systems/SkiRiderSystem.Gear.cs", W);
            if (sys == null || who == null)
                return;
            s_Check(sys.Contains("board != SkiCarrierRules.BoardNone ? m_Board : cabin ? m_SkisCarry : m_Skis") &&
                    sys.Contains("m_SkisCarry = FindGear(SkiCarrierSystem.SkisCarryPrefabName);"), W,
                    "a gondola skier does not carry the carry pair (SkiSkierSkisCarry)");
            s_Check(sys.Contains("Entity poles = board == SkiCarrierRules.BoardNone && !cabin"), W, "a gondola skier holds poles");
            s_Check(sys.Contains("RiderGearRules.CabinGear(it.Board, rel.m_Position, it.Seats, it.SeatTopM, it.SeatZM, out float3 cp, out quaternion cr);") &&
                    sys.Contains("Write(it.Gear, v.m_Position + math.mul(v.m_Rotation, cp), math.mul(v.m_Rotation, cr));"), W,
                    "the pose job's cabin branch is not in the cabin body's frame");
            s_Check(sys.Contains("gondola {cabin}") && sys.Contains("\\\"gondola\\\":{cabin}"), W, "the ledger or the bridge read does not count the gondola");
            s_Check(!who.Contains("if (kind != SkiCustodyRules.KindChair)") && who.Contains("byte kind = KindOf(loop);"), W,
                    "SkiRiderSystem.Gear stops every cabin before ModeFor");
        }

        // ================================================================ GR137-MESH

        /// <summary>The 8-seat body mesh SkiGondolaCabin8 draws (E: the holder boxes in the body paint, the same geometry as the shipped D).</summary>
        internal const string MeshBody = "SkiGondolaCabin8E";

        private static void Mesh()
        {
            const string W = "gear/GR137-MESH";
            const string B = MeshBody;
            string obj = Read("gamedata-mirror/ImportedData/SkiGondolaCabin8/SkiGondolaCabin8.Prefab", W);
            if (obj == null)
                return;
            string root = Path.GetDirectoryName(Path.GetDirectoryName(CatalogTests.RepoFile("gamedata-mirror/ImportedData/SkiGondolaCabin8/SkiGondolaCabin8.Prefab")));
            string dir = Path.Combine(root, "c030ee3ff256df91", B);
            string[] meshes = Directory.Exists(dir) ? Directory.GetFiles(dir, B + " Mesh_*.Prefab") : new string[0];
            if (!s_Check(meshes.Length == 1, W, "gamedata-mirror holds " + meshes.Length + " " + B + " Mesh prefab(s), want 1"))
                return;
            string cid = File.ReadAllText(meshes[0] + ".cid").Trim().ToLowerInvariant();
            s_Check(obj.Contains("\"m_Mesh\": $fstrref:\"CID:" + cid + "\""), W,
                    "SkiGondolaCabin8 does not point at the " + B + " Mesh (CID " + cid + "): the holders would not show");
            string mesh = File.ReadAllText(meshes[0], Encoding.UTF8).Replace("\r\n", "\n");
            s_Check(mesh.Contains("\"name\": \"ColorProperties\"") && mesh.Contains("0.85, 0.25, 0.1, 1") && mesh.Contains("\"name\": \"LodProperties\""),
                    W, B + " lacks the 8C mesh's ColorProperties (0.85, 0.25, 0.1 ...) or its LodProperties");
            foreach (string lod in new[] { B + "_LOD1 Mesh_*.Prefab", B + "_LOD2 Mesh_*.Prefab" })
            {
                string[] f = Directory.GetFiles(dir, lod);
                s_Check(f.Length == 1 && mesh.Contains("CID:" + File.ReadAllText(f[0] + ".cid").Trim().ToLowerInvariant()), W,
                        B + "'s LodProperties do not list " + lod);
            }
            // m_Bounds max.x: the holders (outboard 1.20 game +x) reach past the 8C's door handles (1.094) and stay inside the 1.28
            // envelope; the carried skis add the rest up to HolderReachM.
            Match m = Regex.Match(mesh, "\"max\": \\{[^}]*?\"x\": (-?[0-9.]+)");
            if (s_Check(m.Success, W, B + "'s m_Bounds max.x not found"))
            {
                double x = Num(m.Groups[1].Value);
                s_Check(x > 1.15 && x < RiderGearRules.HolderReachM, W, $"{B}'s m_Bounds max.x {x} (want the holders: over 1.15, under {RiderGearRules.HolderReachM})");
                Report.Add($"GR137-MESH SkiGondolaCabin8 -> {B} Mesh {cid}, ColorProperties + LOD1 / LOD2, bounds max.x {x:F4} " +
                           $"(reach {RiderGearRules.HolderReachM})");
            }
        }

        // ================================================================ helpers

        private static string Read(string rel, string w)
        {
            string p = CatalogTests.RepoFile(rel);
            s_Check(p != null, w, rel + " not found");
            return p != null ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }

        /// <summary>A python dict literal's text: from <paramref name="head"/> to its closing line ")".</summary>
        private static string Block(string py, string head, string w)
        {
            int a = py.IndexOf("\n" + head, StringComparison.Ordinal);
            int b = a < 0 ? -1 : py.IndexOf("\n)\n", a, StringComparison.Ordinal);
            s_Check(a >= 0 && b > a, w, "python block " + head + " not found");
            return a >= 0 && b > a ? py.Substring(a, b - a) : null;
        }

        private static double Key(string block, string name, string w)
        {
            Match m = Regex.Match(block, @"(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"=(-?[0-9.]+)");
            s_Check(m.Success, w, "python key " + name + " not found");
            return m.Success ? Num(m.Groups[1].Value) : double.NaN;
        }

        private static double Pair(string block, string name, int index, string w)
        {
            Match m = Regex.Match(block, @"(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"=\((-?[0-9.]+),\s*(-?[0-9.]+)\)");
            s_Check(m.Success, w, "python pair " + name + " not found");
            return m.Success ? Num(m.Groups[1 + index].Value) : double.NaN;
        }

        private static double Py(string py, string name, string w)
        {
            Match m = Regex.Match(py, "(?m)^" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)");
            s_Check(m.Success, w, "python constant " + name + " not found");
            return m.Success ? Num(m.Groups[1].Value) : double.NaN;
        }

        private static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    }
}
