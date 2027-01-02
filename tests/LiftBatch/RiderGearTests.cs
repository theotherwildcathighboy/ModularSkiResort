// The riders' gear off the runs and the skiers' poles (RiderGearRules, SkiRiderGearSystem). Where-tags `gear/GR115-*`.
// - GR115-NUMS    RiderGearRules' numbers against the generators (assets/blender/skier_gear.py, lift_chair.py, read as text).
// - GR115-MODE    who wears gear: chairs (triple, quad), the line and the gondola cabin (r137); never the tram, the hold anchor, a lunch seat, hidden,
//                 leaving, a season-closed lift or an unknown lift type. GR192-SEASON: an unknown season is the calendar's; walk gear follows it.
// - GR115-SEAT    every seat of the fixed-grip triple and the detachable quad, every mix of skiers / regular / goofy boarders, an adult or
//                 a child: the gear clears the chair (plank, cushions, back, armrests; pan, cushions, lap bar and arms, foot stems,
//                 hoop) by 1 cm, rests on the quad's foot bar (touching, never through), and clears the neighbors' gear and its own.
// - GR115-HANG    the triple's hang varies per seat and rider (16 +-4 deg, a child never past 16): still clear of the chair and
//                 the neighbors, and neighbors never hang as copies.
// - GR115-LINE    the corral beside each shipped base terminal (its manifest's bounds, lanes and bullwheel): 300 slots on flat and
//                 tilted terrain, every rider facing the lift; riders (gear, poles, body) 5 cm apart, 5 cm outside the station building
//                 and clear of the carriers' sweep around the bullwheel; both pole tips on the snow.
// - GR115-DECK    the load gate on the shipped base terminals: every place lies on the load deck, at the deck's height in the manifest.
//                 The fixed grip's top: the crest the riders get off on.
// - GR115-POLE    a skier's poles on slopes 0-35 deg, stack rolls -32..32 deg, cross slopes -15..15 deg: the counter-rotation keeps
//                 both tips and baskets TipMarginM over the snow plane (the ribbon allowance from TrailRibbonRules' numbers), is the
//                 largest such angle, and turns the "barbell" (shafts 56-77 deg back) into shafts pointing down and back.
// - GR115-LEDGER  the roster through 20 000 random boardings, unloads, hides and scans: made - deleted = held (no leak), index consistent.
// - GR115-SRC     the wiring: the phase after ChairPin, gear never saved, deleted on drop, the carrier's poles counter-rotated, the
//                 walkers' season rule and both walk sites.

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
    public static class RiderGearTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;
        private const float Margin = 0.01f;   // gear to chair / gear to gear, m

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Nums();
            Modes();
            Seats();
            Hangs();
            Line();
            Deck();
            BarBoard();
            Poles();
            Ledger();
            Sources();
        }

        // ================================================================ shapes

        private struct Shape
        {
            public bool IsBox;
            public float3 A, B;    // capsule ends (a sphere: A == B)
            public float R;
            public float3 C, H;    // box center, half size
            public quaternion Q;   // box rotation
            public string Name;
        }

        private static Shape Cap(string name, float3 a, float3 b, float r) => new Shape { A = a, B = b, R = r, Name = name };
        private static Shape Box(string name, float3 c, float3 h, quaternion q) => new Shape { IsBox = true, C = c, H = h, Q = q, Name = name };
        private static Shape Box(string name, float3 c, float3 h) => Box(name, c, h, quaternion.identity);

        private static float Sdf(in Shape s, float3 p)
        {
            if (s.IsBox)
            {
                float3 l = math.mul(math.inverse(s.Q), p - s.C);
                float3 q = math.abs(l) - s.H;
                return math.length(math.max(q, 0f)) + math.min(math.cmax(q), 0f);
            }
            float3 ab = s.B - s.A;
            float t = math.lengthsq(ab) > 0f ? math.saturate(math.dot(p - s.A, ab) / math.lengthsq(ab)) : 0f;
            return math.distance(p, s.A + ab * t) - s.R;
        }

        /// <summary>Surface points of a shape, about every <paramref name="step"/> m.</summary>
        private static IEnumerable<float3> Points(Shape s, float step = 0.01f)
        {
            if (s.IsBox)
            {
                int nx = math.max(1, (int)math.ceil(2f * s.H.x / step)), ny = math.max(1, (int)math.ceil(2f * s.H.y / step)),
                    nz = math.max(1, (int)math.ceil(2f * s.H.z / step));
                for (int i = 0; i <= nx; i++)
                    for (int j = 0; j <= ny; j++)
                        for (int k = 0; k <= nz; k++)
                        {
                            if (i != 0 && i != nx && j != 0 && j != ny && k != 0 && k != nz)
                                continue;   // the surface only
                            float3 l = new float3(-s.H.x + 2f * s.H.x * i / nx, -s.H.y + 2f * s.H.y * j / ny, -s.H.z + 2f * s.H.z * k / nz);
                            yield return s.C + math.mul(s.Q, l);
                        }
                yield break;
            }
            float3 ab = s.B - s.A;
            float len = math.length(ab);
            float3 d = len > 0f ? ab / len : new float3(0f, 1f, 0f);
            float3 u = math.normalize(math.cross(d, math.abs(d.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f)));
            float3 v = math.cross(d, u);
            int n = math.max(1, (int)math.ceil(len / step));
            for (int i = 0; i <= n; i++)
            {
                float3 c = s.A + ab * ((float)i / n);
                for (int k = 0; k < 12; k++)
                {
                    float a = k * math.PI / 6f;
                    yield return c + (u * math.cos(a) + v * math.sin(a)) * s.R;
                }
            }
            yield return s.A - d * s.R;
            yield return s.B + d * s.R;
        }

        /// <summary>The least gap between two shape sets, m (negative = they overlap): both ways, points of one against the other's SDF.</summary>
        private static float Gap(List<Shape> a, List<Shape> b, out string pair)
        {
            float best = float.MaxValue;
            pair = "";
            foreach (Shape sa in a)
                foreach (Shape sb in b)
                {
                    if (Far(sa, sb, best))
                        continue;
                    foreach (float3 p in Points(sa))
                    {
                        float g = Sdf(sb, p);
                        if (g < best)
                        {
                            best = g;
                            pair = sa.Name + " / " + sb.Name;
                        }
                    }
                    foreach (float3 p in Points(sb))
                    {
                        float g = Sdf(sa, p);
                        if (g < best)
                        {
                            best = g;
                            pair = sa.Name + " / " + sb.Name;
                        }
                    }
                }
            return best;
        }

        /// <summary>The gap from shapes to one convex solid (a box: the station building), sampling the shapes' surfaces only: for a convex
        /// solid the nearest point of a capsule or box is on its surface, so the solid's own (large, 1 cm) surface sampling is not needed.</summary>
        private static float GapToSolid(List<Shape> a, in Shape solid, out string pair)
        {
            float best = float.MaxValue;
            pair = "";
            foreach (Shape sa in a)
                foreach (float3 p in Points(sa))
                {
                    float g = Sdf(solid, p);
                    if (g < best)
                    {
                        best = g;
                        pair = sa.Name + " / " + solid.Name;
                    }
                }
            return best;
        }

        /// <summary>Bounding spheres farther apart than <paramref name="best"/>: the pair cannot set a new minimum.</summary>
        private static bool Far(in Shape a, in Shape b, float best)
        {
            Bound(a, out float3 ca, out float ra);
            Bound(b, out float3 cb, out float rb);
            return math.distance(ca, cb) - ra - rb > math.min(best, 0.3f);
        }

        private static void Bound(in Shape s, out float3 c, out float r)
        {
            if (s.IsBox)
            {
                c = s.C;
                r = math.length(s.H);
                return;
            }
            c = 0.5f * (s.A + s.B);
            r = 0.5f * math.distance(s.A, s.B) + s.R;
        }

        // ================================================================ the gear as shapes

        private static Shape Local(Shape s, float3 pos, quaternion rot)
        {
            if (s.IsBox)
            {
                s.C = pos + math.mul(rot, s.C);
                s.Q = math.mul(rot, s.Q);
            }
            else
            {
                s.A = pos + math.mul(rot, s.A);
                s.B = pos + math.mul(rot, s.B);
            }
            return s;
        }

        /// <summary>The skis (the pair: bodies, tip curls, bindings) or the board (deck, kicks, bindings, highbacks) at a pose.</summary>
        private static List<Shape> GearShapes(byte board, float3 pos, quaternion rot, string who)
        {
            var list = new List<Shape>();
            if (board == SkiCarrierRules.BoardNone)
            {
                float zc = 0.5f * (RiderGearRules.SkiTipM - RiderGearRules.SkiTailM), hz = 0.5f * (RiderGearRules.SkiTipM + RiderGearRules.SkiTailM);
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * RiderGearRules.SkiHalfGapM;
                    list.Add(Box(who + " ski", new float3(x, RiderGearRules.SkiThickM / 2f, zc), new float3(RiderGearRules.SkiHalfWidthM, RiderGearRules.SkiThickM / 2f, hz)));
                    list.Add(Box(who + " ski tip", new float3(x, 0.039f, RiderGearRules.SkiTipM - 0.03f), new float3(RiderGearRules.SkiHalfWidthM * 0.7f, 0.039f, 0.03f)));
                    list.Add(Box(who + " binding", new float3(x, RiderGearRules.SkiThickM + RiderGearRules.BindingM / 2f, 0.005f), new float3(0.036f, RiderGearRules.BindingM / 2f, 0.225f)));
                }
            }
            else
            {
                float th = RiderGearRules.BoardThickM;
                list.Add(Box(who + " board", new float3(0f, th / 2f, 0f), new float3(RiderGearRules.BoardHalfWidthM, th / 2f, RiderGearRules.BoardHalfLenM - 0.06f)));
                for (int end = -1; end <= 1; end += 2)
                    list.Add(Box(who + " board kick", new float3(0f, 0.027f, end * (RiderGearRules.BoardHalfLenM - 0.04f)), new float3(0.104f, 0.027f, 0.04f)));
                for (int b = -1; b <= 1; b += 2)
                {
                    float z = b * RiderGearRules.BoardStanceHalfM;
                    list.Add(Box(who + " binding", new float3(0f, th + 0.055f, z), new float3(0.135f, 0.055f, 0.065f)));   // plate + straps
                    list.Add(Box(who + " highback", new float3(0.11f, th + RiderGearRules.HighbackM / 2f, z), new float3(0.07f, RiderGearRules.HighbackM / 2f, 0.065f)));
                }
            }
            for (int i = 0; i < list.Count; i++)
                list[i] = Local(list[i], pos, rot);
            return list;
        }

        /// <summary>The poles at a pose: the shafts from the pole top to the tip, the baskets as spheres.</summary>
        private static List<Shape> PoleShapes(float3 pos, quaternion rot, string who)
        {
            var list = new List<Shape>();
            float3 up = math.normalize(RiderGearRules.PoleHand - RiderGearRules.PoleTip);
            for (int side = -1; side <= 1; side += 2)
            {
                float3 hand = RiderGearRules.PoleHand + new float3(side * RiderGearRules.PoleHandHalfM, 0f, 0f);
                float3 tip = RiderGearRules.PoleTip + new float3(side * RiderGearRules.PoleTipHalfM, 0f, 0f);
                float3 axis = math.normalize(hand - tip);
                list.Add(Local(Cap(who + " pole", tip, hand + axis * RiderGearRules.GripTopM, RiderGearRules.GripR), pos, rot));
                float3 basket = tip + axis * RiderGearRules.BasketUpM;
                list.Add(Local(Cap(who + " basket", basket, basket, RiderGearRules.BasketR), pos, rot));
            }
            return list;
        }

        // ================================================================ GR115-NUMS

        private static void Nums()
        {
            const string W = "gear/GR115-NUMS";
            string gear = Read("assets/blender/skier_gear.py", W), chair = Read("assets/blender/lift_chair.py", W);
            if (gear == null || chair == null)
                return;
            double skiL = Py(gear, "SKI_L", W), bootS = Py(gear, "SKI_BOOT_S", W);
            CheckNear(s_Check, skiL * bootS, RiderGearRules.SkiTailM, 1e-5, W, "SkiTailM = SKI_L x SKI_BOOT_S");
            CheckNear(s_Check, skiL * (1 - bootS), RiderGearRules.SkiTipM, 1e-5, W, "SkiTipM = SKI_L x (1 - SKI_BOOT_S)");
            CheckNear(s_Check, Py(gear, "SKI_HALF_GAP", W), RiderGearRules.SkiHalfGapM, 1e-5, W, "SkiHalfGapM");
            CheckNear(s_Check, Py(gear, "SKI_W", W) * 0.049, RiderGearRules.SkiHalfWidthM, 1e-4, W, "SkiHalfWidthM = SKI_W x the widest station 0.049");
            string bldg = Read("assets/blender/cs2_bldg.py", W);
            s_Check(bldg != null && bldg.Contains("(0.80, 0.049, 0.0),") && bldg.Contains("(1.00, 0.011, 0.060))"), W,
                    "cs2_bldg.py SKI_STATIONS moved (the widest station 0.049, the tip curl 0.060)");
            CheckNear(s_Check, Py(gear, "SKI_TH", W), RiderGearRules.SkiThickM, 1e-5, W, "SkiThickM");
            CheckNear(s_Check, Py(gear, "BOARD_L", W) / 2, RiderGearRules.BoardHalfLenM, 1e-5, W, "BoardHalfLenM");
            CheckNear(s_Check, Py(gear, "BOARD_STANCE", W) / 2, RiderGearRules.BoardStanceHalfM, 1e-5, W, "BoardStanceHalfM");
            CheckNear(s_Check, Py(gear, "BOARD_TH", W), RiderGearRules.BoardThickM, 1e-5, W, "BoardThickM");
            CheckNear(s_Check, Py(gear, "POLE_R", W), RiderGearRules.PoleR, 1e-5, W, "PoleR");
            CheckNear(s_Check, Py(gear, "GRIP_ABOVE", W), RiderGearRules.GripTopM, 1e-5, W, "GripTopM = GRIP_ABOVE");
            CheckNear(s_Check, Py(gear, "POLE_TIP_Z", W), RiderGearRules.PoleTip.y, 1e-5, W, "PoleTip.y = POLE_TIP_Z");
            CheckNear(s_Check, Py(gear, "POLE_OUT", W) + RiderGearRules.PoleHandHalfM, RiderGearRules.PoleTipHalfM, 1e-5, W, "PoleTipHalfM = hand + POLE_OUT");
            s_Check(gear.Contains("HAND = (0.45, 0.20, 1.07)") && gear.Contains("tip at (-0.40, +-0.32, 0.32)"), W, "skier_gear.py HAND or the tip moved");
            float3 hand = RiderGearRules.PoleHand + new float3(RiderGearRules.PoleHandHalfM, 0f, 0f), tip = RiderGearRules.PoleTip + new float3(RiderGearRules.PoleTipHalfM, 0f, 0f);
            CheckNear(s_Check, Py(gear, "POLE_L", W) - Py(gear, "GRIP_ABOVE", W), math.distance(hand, tip), 0.01, W, "hand to tip = POLE_L - GRIP_ABOVE");
            s_Check(gear.Contains("GRIP_L, GRIP_R = 0.14, 0.015") && gear.Contains("BASKET_UP, BASKET_R = 0.10, 0.045") &&
                    RiderGearRules.GripR == 0.015f && RiderGearRules.BasketUpM == 0.10f && RiderGearRules.BasketR == 0.045f, W, "grip / basket numbers");
            s_Check(gear.Contains("for at, h, w in ((-0.02, 0.105, 0.045), (0.10, 0.06, 0.03)):") && gear.Contains("Vector((0, 0, 0.20)) + lean"),
                    W, "the board bindings' straps or highbacks changed (the shapes here)");
            // the quad's foot bar
            s_Check(chair.Contains("\"foot\": (0.580, 0.022),") && chair.Contains("\"foot_y\": 0.600,") && chair.Contains("\"foot_half\": 0.225,") &&
                    chair.Contains("\"footbar\": 0.022}"), W, "lift_chair.py DQ_BAR foot / foot_y / foot_half / footbar r moved");
            CheckNear(s_Check, 0.580, RiderGearRules.FootbarZ, 1e-5, W, "FootbarZ");
            CheckNear(s_Check, 0.022 + 0.022, RiderGearRules.FootbarTopY, 1e-5, W, "FootbarTopY = center + r");
            CheckNear(s_Check, 0.600 - 0.225, RiderGearRules.FootbarInnerX, 1e-5, W, "FootbarInnerX");
            CheckNear(s_Check, 0.600 + 0.225, RiderGearRules.FootbarOuterX, 1e-5, W, "FootbarOuterX");
            s_Check(chair.Contains("\"down\": (0.480, round(DQ_SEAT_TOP + PHOTO_LAP_ABOVE_CUSHION_M, 3)),") && chair.Contains("\"arm_y\": 1.120,") &&
                    Regex.IsMatch(chair, @"(?m)^PHOTO_LAP_ABOVE_CUSHION_M\s*=\s*0\.20?\b"), W, "the quad's lap bar moved (the shapes here)");
            CheckNear(s_Check, SkiCustodyRules.SeatOffset(1, 3, true).x - SkiCustodyRules.SeatOffset(0, 3, true).x, RiderGearRules.SeatSpacingM, 1e-5, W, "SeatSpacingM");
        }

        // ================================================================ GR115-MODE

        private static void Modes()
        {
            const string W = "gear/GR115-MODE";
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindChair, "fixedGrip", false, false, false) == RiderGearRules.ModeFixedGrip, W, "triple");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindChair, "detachable", false, false, false) == RiderGearRules.ModeDetachable, W, "quad");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindLineAnchor, null, false, false, false) == RiderGearRules.ModeLine, W, "line");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindCabin, "gondola", false, false, false) == RiderGearRules.ModeCabin, W, "gondola: the holders (r137, GR137-MODE)");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindCarriage, "tram", false, false, false) == RiderGearRules.ModeNone, W, "tram: hidden gear");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindHoldingAnchor, null, false, false, false) == RiderGearRules.ModeNone, W, "hold anchor");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindDeckSeat, null, false, false, false) == RiderGearRules.ModeNone, W, "lunch seat");
            s_Check(RiderGearRules.ModeFor(SkiCustodyRules.KindChair, null, false, false, false) == RiderGearRules.ModeNone, W, "unknown lift type");
            foreach (byte k in new[] { SkiCustodyRules.KindChair, SkiCustodyRules.KindLineAnchor })
            {
                string id = k == SkiCustodyRules.KindChair ? "detachable" : null;
                s_Check(RiderGearRules.ModeFor(k, id, true, false, false) == RiderGearRules.ModeNone, W, "hidden rider " + k);
                s_Check(RiderGearRules.ModeFor(k, id, false, true, false) == RiderGearRules.ModeNone, W, "summer (season closed) " + k);
                s_Check(RiderGearRules.ModeFor(k, id, false, false, true) == RiderGearRules.ModeNone, W, "leaving " + k);
            }
            // GR192-SEASON: a station's season before its ski area is known (a load) is the calendar's, never "in season" by default
            const string S = "gear/GR192-SEASON";
            s_Check(RiderGearRules.SeasonClosed(false, false, false), S, "unknown area in July (out of the open season): no ski gear");
            s_Check(!RiderGearRules.SeasonClosed(false, false, true), S, "unknown area in the open season: gear as in winter");
            s_Check(RiderGearRules.SeasonClosed(true, true, true) && !RiderGearRules.SeasonClosed(true, false, false), S,
                    "a known area decides, whatever the calendar says");
            s_Check(RiderGearRules.WalkGear(true, false, true) == RiderGearRules.WalkGearStep.Drop, S, "a walker carrying skis at a summer station drops them");
            s_Check(RiderGearRules.WalkGear(false, false, false) == RiderGearRules.WalkGearStep.Give, S, "a walker without gear at a winter station gets it");
            s_Check(RiderGearRules.WalkGear(true, false, false) == RiderGearRules.WalkGearStep.Keep &&
                    RiderGearRules.WalkGear(false, false, true) == RiderGearRules.WalkGearStep.Keep, S, "a walker that matches the season keeps what it has");
            s_Check(RiderGearRules.WalkGear(false, true, false) == RiderGearRules.WalkGearStep.Keep &&
                    RiderGearRules.WalkGear(true, true, true) == RiderGearRules.WalkGearStep.Keep, S, "a walker hidden at its lodge door is left alone");
            // the catalog has only these chairs: a new chair type needs its seat numbers here (no 6-pack exists)
            int chairs = 0;
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
                if (d.Id != "gondola" && d.Id != "tram" && d.Id != "tbar")   // T-bar riders stand on their skis
                {
                    chairs++;
                    s_Check(d.Id == "fixedGrip" || d.Id == "detachable", W, "a chair type without gear poses: " + d.Id);
                }
            s_Check(chairs == 2, W, "chair types " + chairs);
        }

        // ================================================================ GR115-SEAT

        /// <summary>The chair's obstacles in the chair frame (CS2: x across, y up, z forward; lift_chair.py authoring x -> z, z -> y).</summary>
        private static List<Shape> ChairShapes(byte mode)
        {
            var s = new List<Shape>();
            if (mode == RiderGearRules.ModeFixedGrip)
            {
                // origin = the plank bottom (LOWEST_Z): plank 0.52 deep from back_x -0.45, 0.06 thick, 1.80 wide; cushions on it, front
                // 0.09 thick; back panel at -0.45; armrests at |x| 0.84, 0.31 up (seat_z + 0.28), posts at z -0.05
                s.Add(Box("plank", new float3(0f, 0.03f, -0.19f), new float3(0.9f, 0.03f, 0.26f)));
                s.Add(Box("cushions", new float3(0f, 0.105f, -0.16f), new float3(0.85f, 0.045f, 0.23f)));
                s.Add(Box("back panel", new float3(0f, 0.35f, -0.45f), new float3(0.81f, 0.27f, 0.02f)));
                for (int k = -1; k <= 1; k += 2)
                {
                    s.Add(Cap("armrest", new float3(k * 0.84f, 0.31f, -0.486f), new float3(k * 0.84f, 0.31f, -0.02f), 0.02f));
                    s.Add(Cap("armpost", new float3(k * 0.84f, 0.30f, -0.05f), new float3(k * 0.84f, 0.05f, -0.05f), 0.018f));
                }
                return s;
            }
            // the quad, origin = the foot bar bottom
            const float sideY = 1.212f, hx = -0.0964f;
            s.Add(Box("seat pan", new float3(0f, 0.262f, 0.073f), new float3(1.23f, 0.028f, 0.26f)));
            s.Add(Box("cushions", new float3(0f, 0.345f, 0.073f), new float3(1.2f, 0.055f, 0.25f)));
            s.Add(Box("backboard", new float3(0f, 0.625f, -0.305f), new float3(1.2f, 0.335f, 0.01f)));
            s.Add(Cap("lap bar", new float3(-1.12f, 0.60f, 0.48f), new float3(1.12f, 0.60f, 0.48f), 0.024f));
            for (int k = -1; k <= 1; k += 2)
            {
                s.Add(Cap("bar arm", new float3(k * 1.12f, 0.87f, hx), new float3(k * 1.12f, 0.60f, 0.48f), 0.024f));
                s.Add(Cap("foot stem", new float3(k * 0.6f, 0.60f, 0.48f), new float3(k * 0.6f, 0.022f, 0.58f), 0.016f));
                s.Add(Cap("hoop rail", new float3(k * sideY, 0.19f, 0.16f), new float3(k * sideY, 0.19f, -0.2f), 0.044f));
                s.Add(Cap("hoop leg", new float3(k * sideY, 0.19f, -0.2f), new float3(k * sideY, 1.503f, 0f), 0.044f));
                s.Add(Cap("armpost", new float3(k * 1.192f, 0.29f, 0.24f), new float3(k * 1.192f, 0.51f, 0.24f), 0.018f));
                s.Add(Cap("armrest", new float3(k * 1.192f, 0.51f, -0.2f), new float3(k * 1.192f, 0.51f, 0.24f), 0.02f));
            }
            return s;
        }

        private static List<Shape> FootBars()
        {
            var s = new List<Shape>();
            for (int k = -1; k <= 1; k += 2)
                s.Add(Cap("foot bar", new float3(k * 0.6f - 0.225f, 0.022f, 0.58f), new float3(k * 0.6f + 0.225f, 0.022f, 0.58f), 0.022f));
            return s;
        }

        private static void Seats()
        {
            const string W = "gear/GR115-SEAT";
            byte[] roles = { SkiCarrierRules.BoardNone, SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardGoofy };
            foreach (byte mode in new[] { RiderGearRules.ModeFixedGrip, RiderGearRules.ModeDetachable })
            {
                LiftTypeDef def = SkiCatalog.Lifts[mode == RiderGearRules.ModeFixedGrip ? 0 : 1];
                s_Check(def.Id == (mode == RiderGearRules.ModeFixedGrip ? "fixedGrip" : "detachable"), W, "catalog rows moved");
                int n = def.SeatsPerCarrier;
                List<Shape> chair = ChairShapes(mode), bars = FootBars();
                float worstChair = float.MaxValue, worstNeighbor = float.MaxValue, worstOwn = float.MaxValue, restMin = float.MaxValue, restMax = float.MinValue;
                string chairPair = "", neighborPair = "", ownPair = "";
                // per seat and role: the shapes (the role mix below combines them)
                var gearOf = new Dictionary<(int, int, bool), List<Shape>>();
                for (int seat = 0; seat < n; seat++)
                {
                    float3 at = SkiCustodyRules.SeatOffset(seat, n, true, def.SeatTopM, def.SeatZM);
                    for (int r = 0; r < roles.Length; r++)
                        foreach (bool kid in new[] { false, true })
                        {
                            float scale = kid ? 0.7f : 1f;
                            string who = $"seat {seat} {(r == 0 ? "skis" : r == 1 ? "regular" : "goofy")}{(kid ? " child" : "")}";
                            RiderGearRules.SeatGear(mode, roles[r], SkiCarrierRules.BoardMeshFlip, at, scale, out float3 gp, out quaternion gr);
                            List<Shape> g = GearShapes(roles[r], gp, gr, who);
                            if (roles[r] == SkiCarrierRules.BoardNone)
                            {
                                RiderGearRules.SeatPoles(mode, at, scale, out float3 pp, out quaternion pr);
                                List<Shape> poles = PoleShapes(pp, pr, who);
                                float own = Gap(GearShapes(roles[r], gp, gr, who), poles, out string op);
                                if (own < worstOwn)
                                {
                                    worstOwn = own;
                                    ownPair = op;
                                }
                                g.AddRange(poles);
                            }
                            gearOf[(seat, r, kid)] = g;
                            float c = Gap(g, chair, out string cp);
                            if (c < worstChair)
                            {
                                worstChair = c;
                                chairPair = cp;
                            }
                            float rest = Gap(GearShapes(roles[r], gp, gr, who), bars, out _);
                            restMin = math.min(restMin, rest);
                            if (mode == RiderGearRules.ModeDetachable)
                                restMax = math.max(restMax, rest);
                        }
                }
                // neighbors: every pair of adjacent seats, every role and size on each
                for (int seat = 0; seat + 1 < n; seat++)
                    for (int ra = 0; ra < roles.Length; ra++)
                        for (int rb = 0; rb < roles.Length; rb++)
                            foreach (bool ka in new[] { false, true })
                                foreach (bool kb in new[] { false, true })
                                {
                                    float g = Gap(gearOf[(seat, ra, ka)], gearOf[(seat + 1, rb, kb)], out string np);
                                    if (g < worstNeighbor)
                                    {
                                        worstNeighbor = g;
                                        neighborPair = np;
                                    }
                                }
                string name = mode == RiderGearRules.ModeFixedGrip ? "fixed-grip triple" : "detachable quad";
                s_Check(worstChair >= Margin, W, $"{name}: gear {worstChair:F3} m from the chair ({chairPair})");
                s_Check(worstNeighbor >= Margin, W, $"{name}: neighbors' gear {worstNeighbor:F3} m apart ({neighborPair})");
                s_Check(worstOwn >= Margin, W, $"{name}: poles {worstOwn:F3} m from their own skis ({ownPair})");
                if (mode == RiderGearRules.ModeDetachable)
                    s_Check(restMin >= 0f && restMax <= 0.012f, W, $"quad: gear on the foot bar {restMin:F3}..{restMax:F3} m (touching, never through)");
                Report.Add($"GR115-SEAT {name}: chair {worstChair:F3} m ({chairPair}), neighbors {worstNeighbor:F3} m ({neighborPair}), poles to own " +
                           $"skis {worstOwn:F3} m, foot bar {restMin:F3}..{(mode == RiderGearRules.ModeDetachable ? restMax : restMin):F3} m");
            }
            // the parity alternates on both benches
            for (int n = 3; n <= 4; n++)
                for (int i = 0; i + 1 < n; i++)
                    s_Check(RiderGearRules.SeatParity(SkiCustodyRules.SeatOffset(i, n, true).x) !=
                            RiderGearRules.SeatParity(SkiCustodyRules.SeatOffset(i + 1, n, true).x), W, $"parity of seats {i}, {i + 1} of {n}");
            // the hanging pitch: the triple's skis 10 deg nose down, the quad's level
            RiderGearRules.SeatGear(RiderGearRules.ModeFixedGrip, SkiCarrierRules.BoardNone, true, float3.zero, 1f, out _, out quaternion hang);
            float3 nose = math.mul(hang, new float3(0f, 0f, 1f));
            s_Check(math.abs(math.degrees(math.asin(-nose.y)) - RiderGearRules.HangPitchDeg) < 0.01f, W, "the triple's skis hang HangPitchDeg nose down");
            s_Check(RiderGearRules.HangPitchDeg >= 15f && RiderGearRules.HangPitchDeg <= 25f, W, "the triple's skis hang 15-25 deg nose down: " + RiderGearRules.HangPitchDeg);
            s_Check(RiderGearRules.HangPoleEvenDeg <= 25f && RiderGearRules.HangPoleOddDeg <= 25f, W, "the triple's poles hang within 25 deg of plumb (no lances)");
        }

        // ================================================================ GR115-HANG

        /// <summary>The triple's varied hang (RiderGearRules.HangDeg): every seat, a child / teen / adult, the rider jitter
        /// at -1, 0 and +1, on a chair and its mirror: within HangPitchDeg +-HangVaryDeg, a child never past HangPitchDeg, the skis clear the chair and the
        /// neighbors' gear (skis and poles) by Margin, and adult neighbors with the same jitter differ by 3 deg or more.</summary>
        private static void Hangs()
        {
            const string W = "gear/GR115-HANG";
            byte mode = RiderGearRules.ModeFixedGrip;
            LiftTypeDef def = SkiCatalog.Lifts[0];
            int n = def.SeatsPerCarrier;
            List<Shape> chair = ChairShapes(mode);
            float[] scales = { 0.7f, 0.93f, 1f };
            float[] jitters = { -1f, 0f, 1f };
            float worstChair = float.MaxValue, worstNeighbor = float.MaxValue, lo = float.MaxValue, hi = float.MinValue, minStep = float.MaxValue;
            string chairPair = "", neighborPair = "";
            var shapes = new Dictionary<(int, int, int, bool), List<Shape>>();
            foreach (bool mirror in new[] { false, true })
            for (int seat = 0; seat < n; seat++)
            {
                float3 at = SkiCustodyRules.SeatOffset(seat, n, true, def.SeatTopM, def.SeatZM);
                for (int si = 0; si < scales.Length; si++)
                    for (int ji = 0; ji < jitters.Length; ji++)
                    {
                        float deg = RiderGearRules.HangDeg(at.x, jitters[ji], scales[si], mirror);
                        lo = math.min(lo, deg);
                        hi = math.max(hi, deg);
                        s_Check(scales[si] >= RiderGearRules.FullHangScale || deg <= RiderGearRules.HangPitchDeg + 1e-4f, W,
                                $"seat {seat} scale {scales[si]}: a child hangs {deg:F1} deg, past HangPitchDeg");
                        string who = $"seat {seat} scale {scales[si]} jitter {jitters[ji]}{(mirror ? " mirrored" : "")}";
                        RiderGearRules.SeatGear(mode, SkiCarrierRules.BoardNone, true, at, scales[si], deg, out float3 gp, out quaternion gr);
                        List<Shape> g = GearShapes(SkiCarrierRules.BoardNone, gp, gr, who);
                        RiderGearRules.SeatPoles(mode, at, scales[si], out float3 pp, out quaternion pr);
                        g.AddRange(PoleShapes(pp, pr, who));
                        shapes[(seat, si, ji, mirror)] = g;
                        float c = Gap(g, chair, out string cp);
                        if (c < worstChair)
                        {
                            worstChair = c;
                            chairPair = cp;
                        }
                    }
                if (seat > 0)
                    minStep = math.min(minStep, math.abs(RiderGearRules.HangDeg(at.x, 0f, 1f, false) -
                        RiderGearRules.HangDeg(SkiCustodyRules.SeatOffset(seat - 1, n, true, def.SeatTopM, def.SeatZM).x, 0f, 1f, false)));
            }
            foreach (bool mirror in new[] { false, true })
            for (int seat = 0; seat + 1 < n; seat++)
                for (int sa = 0; sa < scales.Length; sa++)
                    for (int sb = 0; sb < scales.Length; sb++)
                        for (int ja = 0; ja < jitters.Length; ja++)
                            for (int jb = 0; jb < jitters.Length; jb++)
                            {
                                float g = Gap(shapes[(seat, sa, ja, mirror)], shapes[(seat + 1, sb, jb, mirror)], out string np);
                                if (g < worstNeighbor)
                                {
                                    worstNeighbor = g;
                                    neighborPair = np;
                                }
                            }
            s_Check(lo >= RiderGearRules.HangPitchDeg - RiderGearRules.HangVaryDeg - 1e-4f &&
                    hi <= RiderGearRules.HangPitchDeg + RiderGearRules.HangVaryDeg + 1e-4f, W, $"hang {lo:F1}..{hi:F1} deg outside 16 +-4");
            s_Check(hi - lo >= 6f, W, $"the hangs vary only {hi - lo:F1} deg");
            s_Check(math.abs(RiderGearRules.HangDeg(-0.6f, 0f, 1f, false) - RiderGearRules.HangDeg(0.6f, 0f, 1f, true)) < 1e-5f &&
                    math.abs(RiderGearRules.HangDeg(-0.6f, 0f, 1f, false) - RiderGearRules.HangDeg(0.6f, 0f, 1f, false)) >= 6f - 1e-4f, W,
                    "a mirrored chair swaps the left and right hangs");
            s_Check(minStep >= 3f - 1e-4f, W, $"adult neighbors at the same jitter differ by only {minStep:F1} deg");
            s_Check(worstChair >= Margin, W, $"varied skis {worstChair:F3} m from the chair ({chairPair})");
            s_Check(worstNeighbor >= Margin, W, $"varied neighbors' gear {worstNeighbor:F3} m apart ({neighborPair})");
            s_Check(math.abs(RiderGearRules.HangJitter(0u) + 1f) < 1e-5f && math.abs(RiderGearRules.HangJitter(0xFFFFu) - 1f) < 1e-5f, W,
                    "the jitter spans -1..1");
            Report.Add($"GR115-HANG triple: hang {lo:F1}..{hi:F1} deg, adult neighbors differ >= {minStep:F1} deg, chair {worstChair:F3} m " +
                       $"({chairPair}), neighbors {worstNeighbor:F3} m ({neighborPair})");
        }

        // ================================================================ GR115-LINE

        private static float PlaneY(float3 p, float grade, float cross) => p.z * grade + p.x * cross;

        /// <summary>The gap between line riders, and between a rider and a station building, m.</summary>
        private const float LineGapM = 0.05f;
        /// <summary>A standing rider's body as a capsule (the shoulders' half width with the hanging arms, the boots to the head), m.</summary>
        private const float BodyR = 0.25f, BodyLowM = 0.25f, BodyHighM = 1.55f;

        /// <summary>A shipped base terminal's plan: the building's bounds (game prefab frame), the bullwheel and the lanes, read from its
        /// manifest. The terminal is the one the building draws: its first m_Meshes row names a mesh CID, the mirror's mesh folder
        /// MeshPrefix + letter holds that CID, and the manifest sits in assets/import/stations/Family/letter. A new letter needs no edit.</summary>
        private sealed class Terminal
        {
            public string Lift, Building, MeshPrefix, Family, Mesh, Manifest;
            public float3 Min, Max, Wheel;
            public float LaneX, HalfXConst, LaneXConst;
        }

        /// <summary>The mesh folder (MeshPrefix + capital letters) in the mirror's Editor library whose LOD0 mesh prefab carries
        /// <paramref name="cid"/>; null when none does.</summary>
        private static string DeployedMesh(string library, string prefix, string cid)
        {
            if (library == null || !Directory.Exists(library))
                return null;
            foreach (string dir in Directory.GetDirectories(library, prefix + "*"))
            {
                string name = Path.GetFileName(dir);
                if (!Regex.IsMatch(name.Substring(prefix.Length), "^[A-Z]+$"))
                    continue;
                foreach (string c in Directory.GetFiles(dir, name + " Mesh_*.Prefab.cid"))
                    if (File.ReadAllText(c).Contains(cid))
                        return name;
            }
            return null;
        }

        private static List<Terminal> Terminals(string w)
        {
            var list = new List<Terminal>
            {
                new Terminal { Lift = "fixedGrip", Building = "SkiBaseStationBuilding", MeshPrefix = "SkiLiftBaseStation", Family = "fixedgrip",
                               HalfXConst = SkiLiftDayRules.FixedGripHalfXM, LaneXConst = SkiLiftDayRules.FixedGripLaneXM },
                new Terminal { Lift = "detachable", Building = "SkiDQBaseStationBuilding", MeshPrefix = "SkiDQBaseStation", Family = "detachable",
                               HalfXConst = SkiLiftDayRules.DetachableHalfXM, LaneXConst = SkiLiftDayRules.DetachableLaneXM },
                new Terminal { Lift = "gondola", Building = "SkiGondolaBaseStationBuilding", MeshPrefix = "SkiGondolaBaseStation", Family = "gondola",
                               HalfXConst = SkiLiftDayRules.GondolaHalfXM, LaneXConst = SkiLiftDayRules.GondolaLaneXM },
            };
            var ok = new List<Terminal>();
            foreach (Terminal t in list)
            {
                string prefab = Read("gamedata-mirror/ImportedData/" + t.Building + "/" + t.Building + ".Prefab", w);
                if (prefab == null)
                    continue;
                // the terminal the building draws: its first m_Meshes row
                Match cid = Regex.Match(prefab, "\"m_Mesh\": \\$fstrref:\"CID:([0-9a-f]+)\"");
                // RepoFile finds files only: the mesh folders sit beside the building's folder in the mirror
                string prefabPath = CatalogTests.RepoFile("gamedata-mirror/ImportedData/" + t.Building + "/" + t.Building + ".Prefab");
                string library = prefabPath == null ? null
                    : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(prefabPath)), "c030ee3ff256df91");
                t.Mesh = cid.Success ? DeployedMesh(library, t.MeshPrefix, cid.Groups[1].Value) : null;
                if (!s_Check(t.Mesh != null, w, t.Building + ": its mesh row (CID " + (cid.Success ? cid.Groups[1].Value : "none") + ") is no " +
                             t.MeshPrefix + "<letter> mesh in the mirror (the line clearance reads that terminal's manifest)"))
                    continue;
                string letter = t.Mesh.Substring(t.MeshPrefix.Length);
                t.Manifest = "assets/import/stations/" + t.Family + "/" + letter + "/" + t.Mesh + "/" + t.Mesh + ".manifest.json";
                string text = Read(t.Manifest, w);
                if (text == null)
                    continue;
                Report.Add("GR115-LINE " + t.Building + " draws " + t.Mesh + " (" + t.Manifest + ")");
                using (var doc = System.Text.Json.JsonDocument.Parse(text))
                {
                    System.Text.Json.JsonElement root = doc.RootElement, box;
                    float sign;
                    if (root.TryGetProperty("contract", out System.Text.Json.JsonElement con))
                    {
                        box = con.GetProperty("bounds_prefab");   // the contract frame: game x = -x
                        sign = -1f;
                        t.LaneX = (float)con.GetProperty("gauge_m").GetDouble() / 2f;
                        System.Text.Json.JsonElement wl = con.GetProperty("wheel_local_prefab");
                        t.Wheel = new float3((float)wl[0].GetDouble(), (float)wl[1].GetDouble(), (float)wl[2].GetDouble());
                    }
                    else
                    {
                        box = root.GetProperty("bounds").GetProperty("m_game");
                        sign = 1f;
                        t.LaneX = (float)root.GetProperty("sheave_trains").GetProperty("gauge_m").GetDouble() / 2f;
                        System.Text.Json.JsonElement wl = root.GetProperty("rig").GetProperty("heads_game").GetProperty("Bullwheel");
                        t.Wheel = new float3((float)wl[0].GetDouble(), (float)wl[1].GetDouble(), (float)wl[2].GetDouble());
                    }
                    float3 lo = Vec(box.GetProperty("min")), hi = Vec(box.GetProperty("max"));
                    if (sign < 0f)
                    {
                        float x0 = -hi.x, x1 = -lo.x;
                        lo.x = x0;
                        hi.x = x1;
                    }
                    t.Min = lo;
                    t.Max = hi;
                }
                CheckNear(s_Check, math.max(-t.Min.x, t.Max.x), t.HalfXConst, 1e-3, w, t.Lift + " building half width (manifest bounds)");
                CheckNear(s_Check, t.LaneX, t.LaneXConst, 1e-3, w, t.Lift + " lane (manifest gauge / 2)");
                ok.Add(t);
            }
            return ok;
        }

        private static float3 Vec(System.Text.Json.JsonElement a) => new float3((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble());

        /// <summary>A line rider at slot <paramref name="slot"/>: the gear, the poles and the body, in the load point's frame.</summary>
        private static List<Shape> LineRider(int slot, float sideM, float grade, float cross, out float3 body)
        {
            float2 xz = SkiLiftDayRules.CorralSlot(slot, sideM, out float2 face);
            s_Check(face.x == 0f && face.y == 1f, "gear/GR115-LINE", "slot " + slot + " faces the lift");
            byte board = (slot % 7) == 3 ? SkiCarrierRules.BoardRegular : (slot % 11) == 5 ? SkiCarrierRules.BoardGoofy : SkiCarrierRules.BoardNone;
            body = new float3(xz.x, 0f, xz.y);
            float3 fwd = new float3(face.x, 0f, face.y), right = new float3(fwd.z, 0f, -fwd.x);
            float3 boot = body + fwd * RiderGearRules.StandBootZ;
            boot.y = PlaneY(boot, grade, cross);
            float3 behind = boot - fwd * RiderGearRules.SkiTailM, ahead = boot + fwd * RiderGearRules.SkiTipM;
            float3 left = boot - right * 0.5f, rgt = boot + right * 0.5f;
            behind.y = PlaneY(behind, grade, cross);
            ahead.y = PlaneY(ahead, grade, cross);
            left.y = PlaneY(left, grade, cross);
            rgt.y = PlaneY(rgt, grade, cross);
            quaternion ground = RiderGearRules.GroundRotation(behind, ahead, left, rgt);
            RiderGearRules.LineGear(board, true, boot, ground, out float3 gp, out quaternion gr);
            List<Shape> shapes = GearShapes(board, gp, gr, "slot " + slot);
            if (board == SkiCarrierRules.BoardNone)
            {
                float crossRad = SkiCarrierRules.CrossSlope(SkiCarrierRules.TerrainNormal(behind, ahead, left, rgt), fwd);
                RiderGearRules.LinePoles(boot, quaternion.LookRotationSafe(fwd, math.up()), crossRad, out float3 pp, out quaternion pr);
                for (int side = -1; side <= 1; side += 2)
                {
                    float3 tip = pp + math.mul(pr, RiderGearRules.PoleTip + new float3(side * RiderGearRules.PoleTipHalfM, 0f, 0f));
                    float h = tip.y - PlaneY(tip, grade, cross);
                    s_Check(h > -0.005f && h < 0.04f, "gear/GR115-LINE", $"slot {slot} pole tip {h:F3} m over the snow (grade {grade}, cross {cross})");
                }
                shapes.AddRange(PoleShapes(pp, pr, "slot " + slot));
            }
            float3 tail = gp + math.mul(gr, new float3(0f, 0f, -RiderGearRules.SkiTailM));
            s_Check(math.abs(tail.y - PlaneY(tail, grade, cross)) < 0.02f, "gear/GR115-LINE", $"slot {slot} gear off the snow");
            float foot = PlaneY(body, grade, cross);
            shapes.Add(Cap("slot " + slot + " body", body + new float3(0f, foot + BodyLowM, 0f), body + new float3(0f, foot + BodyHighM, 0f), BodyR));
            return shapes;
        }

        /// <summary>The fixed grip's top as the building draws it: the crest and the toe of the up-ramp, from the manifest.</summary>
        private static void TopCrest(string w)
        {
            string path = CatalogTests.RepoFile("gamedata-mirror/ImportedData/SkiTopStationBuilding/SkiTopStationBuilding.Prefab");
            Match cid = path == null ? Match.Empty : Regex.Match(File.ReadAllText(path), "\"m_Mesh\": \\$fstrref:\"CID:([0-9a-f]+)\"");
            string mesh = cid.Success ? DeployedMesh(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)), "c030ee3ff256df91"), "SkiLiftTopStation", cid.Groups[1].Value) : null;
            if (!s_Check(mesh != null, w, "the fixed grip's top draws no SkiLiftTopStation<letter> mesh of the mirror"))
                return;
            string text = Read("assets/import/stations/fixedgrip/" + mesh.Substring("SkiLiftTopStation".Length) + "/" + mesh + "/" + mesh + ".manifest.json", w);
            if (text == null)
                return;
            using (var doc = System.Text.Json.JsonDocument.Parse(text))
            {
                System.Text.Json.JsonElement m7 = doc.RootElement.GetProperty("contracts").GetProperty("M7"), crest = m7.GetProperty("surfaces").GetProperty("crest");
                CheckNear(s_Check, crest[0].GetDouble(), StationDeckRules.CrestM, 1e-3, w, mesh + " crest height");
                CheckNear(s_Check, crest[1][0].GetDouble(), StationDeckRules.CrestFromZ, 1e-3, w, mesh + " crest, line side");
                CheckNear(s_Check, crest[1][1].GetDouble(), StationDeckRules.CrestToZ, 1e-3, w, mesh + " crest, far side");
                double slope = math.radians(m7.GetProperty("ramps").GetProperty("rampup").GetProperty("slope_deg").GetDouble());
                CheckNear(s_Check, StationDeckRules.CrestM / (StationDeckRules.CrestFromZ - StationDeckRules.RampToeZ), Math.Tan(slope), 2e-3, w, mesh + " up-ramp grade");
            }
        }

        /// <summary>GR115-DECK. The load frame on the terminal: the load point abreast of the station's origin, the travel toward prefab -z,
        /// the loading side toward prefab -x.</summary>
        private static void Deck()
        {
            const string W = "gear/GR115-DECK";
            const float LoadSlackM = 0.25f;   // the load point's own tolerance along the lane (SkiLiftDayRules.AnchorMoves)
            foreach (Terminal t in Terminals(W))
            {
                float deck = StationDeckRules.LoadDeckM(t.Lift), half = StationDeckRules.LoadHalfM(t.Lift);
                string text = Read(t.Manifest, W);
                if (text == null)
                    continue;
                using (var doc = System.Text.Json.JsonDocument.Parse(text))
                {
                    if (t.Lift == "fixedGrip")
                    {
                        // [height, [z from, to], [x from, to]]
                        System.Text.Json.JsonElement all = doc.RootElement.GetProperty("contracts").GetProperty("M7").GetProperty("surfaces");
                        System.Text.Json.JsonElement d = all.GetProperty("loaddeck");
                        CheckNear(s_Check, all.GetProperty("carpet_ld")[0].GetDouble(), deck, 1e-3, W, t.Mesh + " load carpet height");
                        CheckNear(s_Check, math.min(-t.LaneX - d[2][0].GetDouble(), d[2][1].GetDouble() + t.LaneX), half, 1e-3, W, t.Mesh + " load deck half width");
                        for (int p = 0; p < SkiLiftDayRules.GatePlaces(3); p++)
                        {
                            float2 at = SkiLiftDayRules.GateSpot(p, 3);
                            s_Check(-at.y - LoadSlackM >= d[1][0].GetDouble() && -at.y + LoadSlackM <= d[1][1].GetDouble(), W, t.Mesh + ": gate place " + p + " is off the deck along the lane");
                        }
                    }
                    else if (t.Lift == "detachable")
                        CheckNear(s_Check, doc.RootElement.GetProperty("contract").GetProperty("deck_top_y").GetDouble(), deck, 1e-3, W, t.Mesh + " deck height");
                }
                if (!(deck > 0f))
                    continue;
                int seats = SkiCatalog.LiftById(t.Lift).SeatsPerCarrier;
                for (int p = 0; p < SkiLiftDayRules.GatePlaces(seats); p++)
                {
                    float2 at = SkiLiftDayRules.GateSpot(p, seats);
                    s_Check(StationDeckRules.Climb(at.x, half) == 1f, W, t.Lift + ": gate place " + p + " is beside the deck");
                }
                CheckNear(s_Check, StationDeckRules.GateY(t.Lift, 500f, 499.9f), 500f + deck, 1e-3, W, t.Lift + " gate rider on the deck, not in it");
                CheckNear(s_Check, StationDeckRules.GateY(t.Lift, 500f, 502f), 502f, 1e-3, W, t.Lift + " gate rider on terrain over the deck");
                s_Check(StationDeckRules.Climb(SkiLiftDayRules.LineSideM(t.Lift), half) == 0f, W, t.Lift + ": the corral's head floats");
                s_Check(RiderGearRules.StandsOnDeck(500f + deck, 500f), W, t.Lift + ": the skis of a gate rider lie on the terrain under the deck");
            }
            TopCrest(W);
            BentLine(W);
            s_Check(StationDeckRules.GateY(null, 500f, 503f) == 503f && StationDeckRules.GateY("tbar", 500f, 499f) == 499f, W, "no deck known: the terrain");
            s_Check(!RiderGearRules.StandsOnDeck(500.01f, 500f), W, "a rider on the snow is not on a deck");
        }

        /// <summary>GR115-DECK. A fixed-grip line that leaves its base at an angle to the way to the top: where its load point lies up the
        /// line, the gate has no deck and its riders stand on the terrain.</summary>
        private static void BentLine(string w)
        {
            const float R = 1.8f, First = 60f, Second = 400f;
            int away = 0;
            foreach (float deg in new[] { -40f, -25f, -10f, 0f, 10f, 25f, 40f })
            {
                float a = math.radians(deg);
                float2 f = new float2(math.sin(a), math.cos(a)), side = new float2(f.y, -f.x), up = new float2(0f, 1f);
                // half the turn at the base, the first section, the second one straight toward the top, then the way down
                float arc = math.PI * R;
                SkiLiftDayRules.LoopSampler sample = (double d, out float3 p, out float3 t) =>
                {
                    float s = (float)d;
                    float2 at, dir;
                    if (s < arc)
                    {
                        float g = math.PI - s / R;
                        at = R * (math.cos(g) * side - math.sin(g) * f);
                        dir = math.sin(g) * side + math.cos(g) * f;
                    }
                    else if (s < arc + First + Second)
                    {
                        float m = s - arc;
                        at = R * side + math.min(m, First) * f + math.max(0f, m - First) * up;
                        dir = m < First ? f : up;
                    }
                    else
                    {
                        float m = 2f * (First + Second) + arc - s;
                        at = -R * side + math.min(m, First) * f + math.max(0f, m - First) * up;
                        dir = m < First ? -f : -up;
                    }
                    p = new float3(at.x, 0f, at.y);
                    t = new float3(dir.x, 0f, dir.y);
                };
                if (!s_Check(SkiLiftDayRules.FindLoadPoint(arc + 2.0 * (First + Second), 256, float2.zero, up, sample, out double load), w, "no load point at a bend of " + deg))
                    continue;
                sample(load, out float3 head, out _);
                bool deck = StationDeckRules.HeadAtDeck("fixedGrip", float2.zero, head.xz);
                float off = math.length(head.xz);
                s_Check(deck == off < 3f, w, FormattableString.Invariant($"a bend of {deg} deg: the gate is {off:F1} m from the base and its riders stand {(deck ? "on a deck" : "on the terrain")}"));
                away += off > 10f ? 1 : 0;
            }
            s_Check(away > 0, w, "no bend moves the load point up the line (the replay lost the fault)");
            s_Check(!StationDeckRules.HeadAtDeck("fixedGrip", float2.zero, new float2(4f, 4f)), w, "no load point known (SkiRiderSystem.AnchorPose): the gate is beside the station");
            foreach (string id in new[] { "gondola", "tram", "tbar", null })
                s_Check(!StationDeckRules.HeadAtDeck(id, float2.zero, float2.zero), w, (id ?? "unknown") + ": a load deck");
            s_Check(StationDeckRules.HeadAtDeck("detachable", float2.zero, new float2(SkiLiftDayRules.DetachableLaneXM, 0f)), w, "detachable: no load deck at its load point");
        }

        private static void Line()
        {
            const string W = "gear/GR115-LINE";
            List<Terminal> terminals = Terminals(W);
            s_Check(terminals.Count == 3, W, "base terminals read " + terminals.Count + " of 3");
            float worst = float.MaxValue, worstHouse = float.MaxValue, worstWheel = float.MaxValue;
            string worstPair = "", housePair = "";
            const int Slots = 300;
            foreach (Terminal t in terminals)
            {
                float sideM = SkiLiftDayRules.LineSideM(t.Lift);
                LiftTypeDef def = null;
                foreach (LiftTypeDef d in SkiCatalog.Lifts)
                    if (d.Id == t.Lift)
                        def = d;
                s_Check(def != null, W, "no catalog lift " + t.Lift);
                // the building as a box, the load point on the up lane (the right one looking uphill: prefab x = -lane, z = 0; the line
                // leaves the base toward -z), the corral frame turned 180 deg about y onto it
                Shape house = Box(t.Building, 0.5f * (t.Min + t.Max), 0.5f * (t.Max - t.Min));
                foreach ((float grade, float cross) in new[] { (0f, 0f), (0.15f, 0f), (-0.12f, 0.08f), (0.1f, -0.1f) })
                {
                    var riders = new List<(float3 at, List<Shape> shapes)>();
                    for (int slot = 0; slot < Slots; slot++)
                    {
                        List<Shape> shapes = LineRider(slot, sideM, grade, cross, out float3 body);
                        riders.Add((body, shapes));
                        if (grade != 0f || cross != 0f)
                            continue;
                        var inStation = new List<Shape>();
                        foreach (Shape sh in shapes)
                            inStation.Add(Local(sh, new float3(-t.LaneX, 0f, 0f), quaternion.RotateY(math.PI)));
                        float g = GapToSolid(inStation, house, out string hp);
                        if (g < worstHouse)
                        {
                            worstHouse = g;
                            housePair = t.Lift + ": " + hp;
                        }
                        float3 at = new float3(-t.LaneX - body.x, 0f, -body.z);
                        float wheel = math.distance(at.xz, t.Wheel.xz) - (def != null ? def.GaugeHalfM + def.CarrierHalfWidthM : 0f);
                        worstWheel = math.min(worstWheel, wheel);
                    }
                    for (int a = 0; a < riders.Count; a++)
                        for (int b = a + 1; b < riders.Count; b++)
                        {
                            if (math.distance(riders[a].at, riders[b].at) > 3.6f)
                                continue;
                            float g = Gap(riders[a].shapes, riders[b].shapes, out string p);
                            if (g < worst)
                            {
                                worst = g;
                                worstPair = t.Lift + ": " + p;
                            }
                        }
                }
            }
            s_Check(worst >= LineGapM, W, $"line riders {worst:F3} m apart ({worstPair})");
            s_Check(worstHouse >= LineGapM, W, $"a line rider {worstHouse:F3} m from the station building ({housePair})");
            s_Check(worstWheel >= 0.5f, W, $"a line rider {worstWheel:F3} m outside the carriers' sweep around the bullwheel");
            Report.Add($"GR115-LINE {Slots} slots x 3 terminals x 4 terrains: nearest neighbors {worst:F3} m ({worstPair}); nearest to a building " +
                       $"{worstHouse:F3} m ({housePair}); outside the bullwheel sweep by {worstWheel:F3} m");
        }

        // ================================================================ GR115-POLE

        /// <summary>GR125-BAR a snowboarder on a T-bar: across the pull, regular to the right of it and goofy to the left, both feet on the board on
        /// every slope a T-bar climbs, the body leaning downhill onto the bar and never sideways, whichever end of the board mesh leads.</summary>
        private static void BarBoard()
        {
            const string W = "gear/GR125-BAR";
            foreach (float yaw in new[] { 0f, 0.7f, 2.9f, -1.8f })
                foreach (float grade in new[] { 0f, 0.12f, 0.24f, 0.4f, -0.1f })
                    foreach (byte role in new[] { SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardGoofy })
                        foreach (bool flip in new[] { false, true })
                        {
                            quaternion travelTurn = quaternion.RotateY(yaw);
                            float3 travel = math.mul(travelTurn, new float3(0f, 0f, 1f)), right = math.mul(travelTurn, new float3(1f, 0f, 0f));
                            float3 along = math.normalize(travel + new float3(0f, grade, 0f));
                            quaternion ground = quaternion.LookRotationSafe(along, math.cross(along, right));
                            quaternion board = math.mul(ground, quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(role, flip)));
                            quaternion upright = math.mul(travelTurn, quaternion.RotateY(SkiCarrierRules.BoardYawRad(role, SkiCarrierRules.BoardBodyYawDeg)));
                            quaternion body = RiderGearRules.BarBoardRotation(upright, board, travel);
                            string at = $"grade {grade}, yaw {yaw}, role {role}, flip {flip}: ";
                            float side = math.dot(math.mul(body, new float3(0f, 0f, 1f)), right);
                            s_Check(role == SkiCarrierRules.BoardRegular ? side > 0.99f : side < -0.99f, W, at + "faces " + side.ToString("F2"));
                            for (int foot = -1; foot <= 1; foot += 2)
                            {
                                float3 p = math.mul(body, new float3(foot * RiderGearRules.BoardStanceHalfM, 0f, 0f));
                                float gap = math.dot(p, math.mul(ground, new float3(0f, 1f, 0f)));
                                s_Check(math.abs(gap) < 0.025f, W, at + $"a foot {gap:F3} m off the board");
                            }
                            float3 up = math.mul(body, new float3(0f, 1f, 0f));
                            s_Check(math.abs(math.dot(up, right)) < 1e-3f && math.dot(up, travel) * grade <= 1e-6f, W, at + "leans the wrong way");
                        }
        }

        private static void Poles()
        {
            const string W = "gear/GR115-POLE";
            // the ribbon allowance: the drawn trail rises at most (base + depth - edge) / feather per m toward a tip
            string ribbon = Read("mod/SkiResortMod/Systems/TrailRibbonRules.cs", W);
            if (ribbon != null)
            {
                double edge = CsNum(ribbon, "EdgeLiftM", W), bas = CsNum(ribbon, "BaseLiftM", W), depth = CsNum(ribbon, "MaxDepthLiftM", W),
                       feather = CsNum(ribbon, "FeatherM", W);
                double grad = (bas + depth - edge) / feather;
                double reach = 0.6;   // a tip's farthest plan distance from the boot point (measured below)
                s_Check(RiderGearRules.TipMarginM >= grad * reach + 0.02 - 1e-6, W,
                        $"TipMarginM {RiderGearRules.TipMarginM} < ribbon rise {grad * reach:F3} + 0.02");
                Report.Add($"GR115-POLE ribbon rise toward a tip at most {grad:F3} m/m x {reach} m = {grad * reach:F3} m; TipMarginM {RiderGearRules.TipMarginM}");
            }
            float tilt = math.radians(SkiCarrierRules.ForwardTiltDeg), share = SkiCarrierRules.BodySlopeShare;
            float worstMargin = float.MaxValue, maxReach = 0f;
            int zeroCases = 0, cases = 0;
            var rows = new StringBuilder();
            for (int slope = 0; slope <= 35; slope++)
                for (int crossDeg = -15; crossDeg <= 15; crossDeg += 5)
                    for (int lean = -32; lean <= 32; lean += 4)
                    {
                        float3 fwd = new float3(0f, 0f, 1f);
                        float g = math.tan(math.radians(slope)), c = math.tan(math.radians(crossDeg));
                        // terrain: falls along +z by g, falls to the right (+x) by c
                        float3 behind = new float3(0f, g * 1.5f, -1.5f), ahead = new float3(0f, -g * 1.5f, 1.5f);
                        float3 left = new float3(-1.5f, c * 1.5f, 0f), right = new float3(1.5f, -c * 1.5f, 0f);
                        float3 normal = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
                        float roll = SkiCarrierRules.StackRoll(math.radians(lean), SkiCarrierRules.CrossSlope(normal, fwd));
                        float slopeDown = SkiCarrierRules.SlopeDown(behind, ahead);
                        quaternion rot = SkiCarrierRules.BodyRotation(fwd, SkiCarrierRules.RollUp(fwd, roll), slopeDown, share, tilt, 0f);
                        float pitch = share * slopeDown + tilt;
                        float counter = RiderGearRules.PoleCounterRad(rot, normal, pitch, RiderGearRules.TipMarginM);
                        float max = math.max(0f, pitch + RiderGearRules.PoleBackRad - math.radians(RiderGearRules.MinShaftBackDeg));
                        cases++;
                        s_Check(counter >= 0f && counter <= max + 1e-6f, W, $"counter {math.degrees(counter):F1} out of 0..{math.degrees(max):F1}");
                        float m = RiderGearRules.TipClearance(rot, normal, counter);
                        float mRef = RefClearance(rot, normal, counter);
                        s_Check(math.abs(m - mRef) < 1e-4f, W, $"the body-frame clearance {m:F5} != the world-space pose {mRef:F5}");
                        if (RiderGearRules.TipClearance(rot, normal, 0f) < RiderGearRules.TipMarginM)
                        {
                            zeroCases++;
                            s_Check(counter == 0f, W, "a pose already too low still counter-rotates");
                            continue;
                        }
                        worstMargin = math.min(worstMargin, m);
                        s_Check(m >= RiderGearRules.TipMarginM - 1e-4f, W, $"slope {slope} cross {crossDeg} lean {lean}: tip {m:F3} m over the snow");
                        // the largest safe angle: every smaller angle is safe too (the bisection's premise), and a bit more is not
                        for (int k = 0; k <= 16; k++)
                        {
                            float cc = counter * k / 16f;
                            s_Check(RiderGearRules.TipClearance(rot, normal, cc) >= RiderGearRules.TipMarginM - 1e-4f, W,
                                    $"slope {slope} lean {lean}: a smaller counter {math.degrees(cc):F1} deg is lower");
                        }
                        if (counter < max - 1e-4f)
                            s_Check(RiderGearRules.TipClearance(rot, normal, counter + math.radians(1f)) < RiderGearRules.TipMarginM + 0.004f, W,
                                    $"slope {slope} lean {lean}: the counter-rotation stops {math.degrees(max - counter):F1} deg short with room left");
                        RiderGearRules.CounterPose(float3.zero, rot, counter, out float3 at, out quaternion pr);
                        for (int side = -1; side <= 1; side += 2)
                        {
                            float3 tip = at + math.mul(pr, RiderGearRules.PoleTip + new float3(side * RiderGearRules.PoleTipHalfM, 0f, 0f));
                            maxReach = math.max(maxReach, math.length(tip.xz));
                            // the grip stays in the hand
                            float3 hand = math.mul(rot, RiderGearRules.PoleHand);
                            float3 handNow = at + math.mul(pr, RiderGearRules.PoleHand);
                            s_Check(math.distance(hand, handNow) < 1e-4f, W, "the grips left the hands");
                        }
                        if (crossDeg == 0 && lean == 0 && slope % 5 == 0)
                        {
                            float before = RiderGearRules.ShaftBackDeg(rot), after = RiderGearRules.ShaftBackDeg(pr);
                            rows.Append($" {slope}deg {before:F0}->{after:F0}");
                            float low = RiderGearRules.TipClearance(rot, normal, counter);
                            s_Check(low <= 0.15f && after >= RiderGearRules.MinShaftBackDeg - 0.5f, W,
                                    $"slope {slope}: the tips {low:F3} m over the snow, the shaft {after:F1} deg back of plumb (no barbell: tips near the snow)");
                            rows.Append($" tip {low:F2}");
                            s_Check(before - after >= 6.9f, W, $"slope {slope}: the counter-rotation only {before - after:F1} deg");
                        }
                    }
            s_Check(maxReach <= 0.6f, W, $"a tip reaches {maxReach:F3} m from the boot point (the ribbon allowance assumes 0.6)");
            Report.Add($"GR115-POLE {cases} poses (slope 0-35, cross -15..15, roll -32..32): least tip margin {worstMargin:F3} m, {zeroCases} poses " +
                       $"already low (no counter-rotation), tips within {maxReach:F2} m of the boots; shaft back of plumb, lean 0:{rows}");
        }

        /// <summary>TipClearance the long way: the world pose (CounterPose), each pole's tip and basket rim over the plane.</summary>
        private static float RefClearance(quaternion bodyRot, float3 normal, float counter)
        {
            RiderGearRules.CounterPose(float3.zero, bodyRot, counter, out float3 at, out quaternion rot);
            float best = float.MaxValue;
            for (int side = -1; side <= 1; side += 2)
            {
                float3 hand = RiderGearRules.PoleHand + new float3(side * RiderGearRules.PoleHandHalfM, 0f, 0f);
                float3 tipL = RiderGearRules.PoleTip + new float3(side * RiderGearRules.PoleTipHalfM, 0f, 0f);
                float3 tip = at + math.mul(rot, tipL), up = math.mul(rot, math.normalize(hand - tipL));
                float h = math.dot(tip, normal), un = math.dot(up, normal);
                best = math.min(best, math.min(h, h + RiderGearRules.BasketUpM * un - RiderGearRules.BasketR * math.sqrt(math.max(0f, 1f - un * un))));
            }
            return best;
        }

        // ================================================================ GR115-LEDGER

        private static void Ledger()
        {
            const string W = "gear/GR115-LEDGER";
            var roster = new GearRoster<int, (int gear, int poles)>();
            var rnd = new Unity.Mathematics.Random(0x115u);
            var live = new HashSet<int>();   // the "entities" made and not deleted
            long made = 0, deleted = 0;
            int next = 1, most = 0;
            int Make()
            {
                made++;
                live.Add(next);
                return next++;
            }
            void Delete(int e)
            {
                if (e == 0)
                    return;
                deleted++;
                s_Check(live.Remove(e), W, "a gear entity deleted twice");
            }
            void Drop(int i)
            {
                var it = roster.RemoveAt(i);
                Delete(it.gear);
                Delete(it.poles);
            }
            for (int step = 0; step < 20000; step++)
            {
                int body = rnd.NextInt(1, 400);
                switch (rnd.NextInt(0, 4))
                {
                    case 0:   // a rider seen geared (boarding, a line slot shown): skis and poles, or a board alone
                        if (!roster.Contains(body))
                            roster.Add(body, (Make(), rnd.NextBool() ? Make() : 0));
                        break;
                    case 1:   // unloaded, hidden, left custody
                        if (roster.TryIndex(body, out int i))
                            Drop(i);
                        break;
                    case 2:   // the per-frame check moves a rider to its next carrier: drop and re-add in one frame
                        if (roster.TryIndex(body, out int j))
                        {
                            Drop(j);
                            roster.Add(body, (Make(), Make()));
                        }
                        break;
                    default:   // the scan: a random half is no longer wanted (the season closed)
                        for (int k = roster.Count - 1; k >= 0; k--)
                            if ((roster.KeyAt(k) + step) % 29 == 0)
                                Drop(k);
                        break;
                }
                most = Math.Max(most, roster.Count);
                if (step % 997 == 0)
                    s_Check(roster.Consistent(), W, "index out of step at " + step);
            }
            int held = 0;
            for (int i = 0; i < roster.Count; i++)
                held += (roster[i].gear != 0 ? 1 : 0) + (roster[i].poles != 0 ? 1 : 0);
            s_Check(most >= 20, W, "the walk never held many riders: " + most);
            s_Check(RiderGearRules.Leaked(made, deleted, held) == 0 && held == live.Count && roster.Consistent(), W,
                    $"made {made} deleted {deleted} held {held} live {live.Count}");
            while (roster.Count > 0)
                Drop(roster.Count - 1);
            s_Check(live.Count == 0 && RiderGearRules.Leaked(made, deleted, 0) == 0, W, "the drop at a disable left gear");
            Report.Add($"GR115-LEDGER 20000 steps: made {made}, deleted {deleted}, held {held} before the final drop (at most {most} riders), leaked 0");
        }

        // ================================================================ GR115-SRC

        private static void Sources()
        {
            const string W = "gear/GR115-SRC";
            string mod = Read("mod/SkiResortMod/Mod.cs", W), sys = Read("mod/SkiResortMod/Systems/SkiRiderGearSystem.cs", W),
                   carrier = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.cs", W), walk = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.BootWalk.cs", W),
                   riders = Read("mod/SkiResortMod/Systems/SkiRiderSystem.Gear.cs", W);
            if (mod == null || sys == null || carrier == null || walk == null || riders == null)
                return;
            s_Check(mod.Contains("updateSystem.UpdateAfter<SkiRiderGearSystem, ChairPinSystem>(SystemUpdatePhase.Modification4B);"), W,
                    "the gear system is not right after ChairPinSystem in Modification4B");
            int rm = sys.IndexOf("em.RemoveComponent<Static>(gear);", StringComparison.Ordinal), lp = sys.IndexOf("em.AddComponent<LivePath>(gear);", StringComparison.Ordinal);
            s_Check(rm > 0 && lp > rm && sys.Contains("PrefabLookup.FindGear(") &&
                    (Read("mod/SkiResortMod/Systems/PrefabLookup.cs", W) ?? "").Contains("ComponentType.ReadWrite<LivePath>()"), W, "the gear is not never-saved (LivePath)");
            s_Check(sys.Contains("em.AddComponent<Deleted>(gear);") && sys.Contains("DropAll();"), W, "dropped gear is not deleted");
            s_Check(sys.Contains("m_Riders.CopyGearRiders(m_Scan);") && sys.Contains("m_Table.Clear();"), W,
                    "the scan (old saves: riders saved on chairs get gear at the first scan) or the load reset is missing");
            s_Check(!sys.Contains("ISerializable") && !sys.Contains("SaveLayouts"), W, "the gear system saves something");
            s_Check(carrier.Contains("RiderGearRules.PoleCounterRad(rot, normal, slopeShare * slopeDown + tilt, RiderGearRules.TipMarginM, hand)") &&
                    carrier.Contains("RiderGearRules.CounterPose(pos, rot, counter, hand, out float3 polePos, out quaternion poleRot);"), W,
                    "the skiers' poles are not counter-rotated about the stance's hands");
            s_Check(carrier.Contains("m_Riders.SeasonClosedStation(station) ? Entity.Null") && walk.Contains("CreateWalkGear(pose, line, baseStation)") &&
                    walk.Contains("CreateWalkGear(at, line, host)") && !walk.Contains("CreateGear(pose, line)") && !walk.Contains("CreateGear(at, line)"), W,
                    "a winter boot walk does not carry its gear (or a summer one does)");
            string day = Read("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs", "gear/GR192-SEASON") ?? "";
            s_Check(walk.Contains("SyncWalkGear(ref c);") && walk.Contains("RiderGearRules.WalkGear(carries, (c.Flags & FlagWalkHidden) != 0, m_Riders.SeasonClosedStation(c.Base))"),
                    "gear/GR192-SEASON", "a walker's carried gear does not follow its station's season (an adopted July walker would keep its skis)");
            s_Check(System.Text.RegularExpressions.Regex.Matches(day, @"RiderGearRules\.SeasonClosed\(m_Charge != null && m_Charge\.IsSeasonKnownStation\(").Count == 2,
                    "gear/GR192-SEASON", "SeasonClosedAt / SeasonClosedStation do not read the calendar while the station's season is unknown");
            s_Check(riders.Contains("em.GetComponentData<CurrentVehicle>(body).m_Vehicle != r.Vehicle") && riders.Contains("HasComponent<Unspawned>(body)"),
                    W, "a rider on a boot walk or hidden would keep its chair or line gear");
        }

        // ================================================================ helpers

        private static string Read(string rel, string w)
        {
            string p = CatalogTests.RepoFile(rel);
            s_Check(p != null, w, rel + " not found");
            return p != null ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }

        private static double Py(string py, string name, string w)
        {
            Match m = Regex.Match(py, "(?m)^" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)");
            s_Check(m.Success, w, "python constant " + name + " not found");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN;
        }

        private static double CsNum(string cs, string name, string w)
        {
            Match m = Regex.Match(cs, @"\b" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)f");
            s_Check(m.Success, w, "C# constant " + name + " not found");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN;
        }
    }
}
