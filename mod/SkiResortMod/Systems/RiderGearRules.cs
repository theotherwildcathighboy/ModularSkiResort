// RiderGearRules: the gear of riders off the runs (chair, gondola cabin, lift line) and the poles of a skier on the runs.
// Pure (Unity.Mathematics only), host-tested (tests/LiftBatch RiderGearTests), Burst-callable (no managed arrays in the pose calls).
// Boards ride inside a gondola cabin, upright in the aisle; skis stand in the door holders outside. The tram draws no gear (painted glass).
// On a chair a board hangs from the front foot, its rear binding empty under the seat; alternate seats angle the poles so they never meet.
// Frames: the rider frame is +z forward, +y up, +x right, origin at the clip datum; gear meshes have their origin at the boot midpoint.
// Numbers come from the vanilla clips and from skier_gear.py / lift_chair.py; RiderGearTests fails when a number here drifts from them.
// Engine notes: EngineNotes/RiderGearRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class RiderGearRules
    {
        // ================================================================ modes

        public const byte ModeNone = 0, ModeFixedGrip = 1, ModeDetachable = 2, ModeLine = 3, ModeCabin = 4, ModeBar = 5;

        /// <summary>The gear mode of a rider in custody. <paramref name="kind"/>: SkiCustodyRules.Kind* of the carrier it sits on (or
        /// LineAnchor); <paramref name="liftId"/>: SkiCatalog's lift id of that loop (null = unknown). A gondola cabin: ModeCabin. No gear:
        /// hidden (Unspawned) riders, a lift closed for the season (summer sightseers), the tram (inside the painted glass), the hold
        /// anchor, a lunch seat, a rider leaving for its lodge, an unknown lift type. A T-bar's riders stand on the
        /// snow: ModeBar (the skis under their boots, along the ground).</summary>
        public static byte ModeFor(byte kind, string liftId, bool hidden, bool seasonClosed, bool leaving)
        {
            if (hidden || seasonClosed || leaving)
                return ModeNone;
            if (kind == SkiCustodyRules.KindLineAnchor)
                return ModeLine;
            if (kind == SkiCustodyRules.KindCabin)
                return liftId == "gondola" ? ModeCabin : ModeNone;
            if (kind != SkiCustodyRules.KindChair)
                return ModeNone;
            return liftId == "fixedGrip" ? ModeFixedGrip : liftId == "detachable" ? ModeDetachable : liftId == "tbar" ? ModeBar : ModeNone;
        }

        /// <summary>Whether a lift station is out of season for its riders' gear and outfits (summer sightseers wear street clothes and carry
        /// nothing). Once the station's ski area is known (<paramref name="areaKnown"/>) its published state decides
        /// (<paramref name="areaClosed"/>). Before that, the first minute or so after a load, the calendar decides: out of the trails' open
        /// season (<paramref name="openSeason"/>, SkiSeasonSystem.IsOpen) reads closed, so a summer load never shows
        /// skis.</summary>
        public static bool SeasonClosed(bool areaKnown, bool areaClosed, bool openSeason) => areaKnown ? areaClosed : !openSeason;

        /// <summary>What a boot walker's carried gear does now.</summary>
        public enum WalkGearStep : byte { Keep = 0, Drop = 1, Give = 2 }

        /// <summary>A boot walker's carried skis or board follow its station's season while it walks: a walker that carries gear at a station
        /// now out of season drops it (adopted at a load, or the season turned), one without gear at a station in season gets it. A walker
        /// hidden at its lodge door carries nothing (<paramref name="hiddenAtDoor"/>).</summary>
        public static WalkGearStep WalkGear(bool carries, bool hiddenAtDoor, bool seasonClosed)
        {
            if (hiddenAtDoor)
                return WalkGearStep.Keep;
            if (carries && seasonClosed)
                return WalkGearStep.Drop;
            return !carries && !seasonClosed ? WalkGearStep.Give : WalkGearStep.Keep;
        }

        // ================================================================ the clips (rider frame)

        /// <summary>Sitting: the ski's boot point ahead of the seat datum, m (the clip's ankles at z 0.360 plus 0.04 to the boot's
        /// middle, where the binding holds it).</summary>
        public const float SitBootZ = 0.40f;
        /// <summary>Sitting: the boot point never nearer the seat datum than this, m: a child's scaled feet (0.28) put a board's highback
        /// (0.20 tall at the boot) under the quad's seat pan front (z 0.333 on the chair, the datum 0.10 behind it).</summary>
        public const float MinSitBootZ = 0.31f;
        /// <summary>Sitting: the soles' height, m (the toes at 0.021, the soles at ~0).</summary>
        public const float SitSoleY = 0f;
        /// <summary>Sitting: the poles' hand point (the grips' middle), m. The clip's hands rest at (+-0.155, 0.631, 0.373); this is
        /// 5 cm farther forward and 3 cm higher, so the quad's grips sit in front of and over its lap bar (lap bar DOWN at z 0.48,
        /// 0.60 above the foot bar: the clip's hands lie on it).</summary>
        public const float SitHandY = 0.66f, SitHandZ = 0.42f;
        /// <summary>The triple's poles' hand point, m: the clip's hands themselves (y 0.631, z 0.373). The triple has no lap bar to
        /// clear, and the quad's point (SitHandY / SitHandZ) left the grips 5 cm ahead of and 3 cm over the hands: the poles stood
        /// beside the knees, unheld. The grips' lateral +-0.20 (the pole pair mesh) stays 4.5 cm outside the hands.</summary>
        public const float HangHandY = 0.631f, HangHandZ = 0.373f;
        /// <summary>Standing: the ski's boot point ahead of the datum, m (Male_Idle's ankles at z -0.012 plus 0.04).</summary>
        public const float StandBootZ = 0.03f;
        /// <summary>Sitting: the clip's boots, m: the middle of the boot (heel to toe end, Male_Bench_Sitting's ankles at z 0.360, toe
        /// ends 0.534) and the ankles' lateral offset (+-0.100). The binding gate (people/BN-SEAT) measures the bindings against these.</summary>
        public const float SitBootMidZ = 0.42f, SitFootX = 0.10f;
        /// <summary>The skis' base under a seated rider's soles, m: the ski (SkiThickM) and the binding's plate 1.2 cm, so the boot stands
        /// on the ski instead of cutting 2-3 cm into it.</summary>
        public const float SkiStandM = 0.030f;
        /// <summary>The board's base under the front boot's sole, m: the board (BoardThickM) and the binding's base 1.5 cm.</summary>
        public const float BoardStandM = 0.026f;
        /// <summary>The board's hang on the triple (no foot bar), deg, tail down: hanging from the front foot, the tail end drops under the
        /// seat (a rider holds it up with the free foot, so it never hangs plumb). A board on the quad never hangs (OntoFootbar).</summary>
        public const float BoardHangDeg = 40f;
        /// <summary>The board's tail dip on a quad's foot bar, deg, about the bar contact: level, the rear highback (0.20 m) would cut 2.4 cm
        /// into the seat pan above it; 9 deg clears it by 1 cm or more and drops the front binding about 1.2 cm.</summary>
        public const float BoardRestTiltDeg = 9f;
        /// <summary>The least distance of a board's middle on the quad's foot bar from the bar's stem, m: the highback's 0.11 m offset
        /// and 0.07 m half width, the stem's 0.016 m radius and 1.4 cm.</summary>
        public const float BoardStemKeepM = 0.21f;

        // ================================================================ the gear (skier_gear.py)

        /// <summary>The skis: tail and tip from the boot point along the ski, m (SKI_L 1.65, SKI_BOOT_S 0.45).</summary>
        public const float SkiTailM = 0.7425f, SkiTipM = 0.9075f;
        /// <summary>A ski's center off the pair's middle (SKI_HALF_GAP) and its widest half width (0.049 x SKI_W 1.3), m.</summary>
        public const float SkiHalfGapM = 0.10f, SkiHalfWidthM = 0.0637f;
        /// <summary>The ski's thickness and the binding's height on it (the heel piece, the taller one), m.</summary>
        public const float SkiThickM = 0.018f, BindingM = 0.065f;
        /// <summary>The board: half length, the stance's half (a binding's center off the board's middle), the widest half width, the
        /// thickness and the highbacks' height, m (BOARD_L 1.55, BOARD_STANCE 0.53, BOARD_STATIONS, BOARD_TH, _binding_into).</summary>
        public const float BoardHalfLenM = 0.775f, BoardStanceHalfM = 0.265f, BoardHalfWidthM = 0.146f, BoardThickM = 0.011f, HighbackM = 0.20f;
        /// <summary>The poles in their mesh (x across, y up, z forward): the hands' middle (HAND 0.45 forward, 1.07 up), the tips'
        /// middle (0.40 back, 0.32 up), the hand's and the tip's lateral offset, m.</summary>
        public static readonly float3 PoleHand = new float3(0f, 1.07f, 0.45f), PoleTip = new float3(0f, 0.32f, -0.40f);
        public const float PoleHandHalfM = 0.20f, PoleTipHalfM = 0.32f;
        /// <summary>The pole's shaft radius, the grip's radius and its top above the hand, the basket's radius and its height above
        /// the tip along the shaft, m (POLE_R, GRIP_R, GRIP_ABOVE: the pole top this far up the axis past the hand, BASKET_R, BASKET_UP).</summary>
        public const float PoleR = 0.011f, GripR = 0.015f, GripTopM = 0.06f, BasketR = 0.045f, BasketUpM = 0.10f;

        /// <summary>The shaft's angle back from the mesh's plumb, rad (hand to tip: 0.85 back over 0.75 down, 48.6 deg).</summary>
        public static float PoleBackRad => math.atan2(PoleHand.z - PoleTip.z, PoleHand.y - PoleTip.y);
        /// <summary>The shaft's length from the hand point to the tip in the mesh's side view, m (1.134).</summary>
        public static float PoleReachM => math.distance(PoleHand.yz, PoleTip.yz);

        // ================================================================ the chairs (lift_chair.py)

        /// <summary>The hanging gear's pitch on the triple, deg, nose down: relaxed legs with no foot rest let the tips drop (15-25 deg in
        /// photos of fixed-grip riders). 16: at 20 a child's tails (boot at MinSitBootZ) reach into the plank (GR115-SEAT, -0.021 m).</summary>
        public const float HangPitchDeg = 16f;
        /// <summary>the triple's hang varies up to this much either way (HangDeg), so three riders on one chair, and the same
        /// seat on the next chair, never hang their skis as copies (three identical 16 deg hangs read as clones).</summary>
        public const float HangVaryDeg = 4f;
        /// <summary>The seat's share of the variation by its half-step index k = round(2 x seat x / SeatSpacingM) + 3 (the triple's
        /// seats -0.6, 0, 0.6 m are k 1, 3, 5): 18, 15 and 12 deg at no jitter, so neighbors differ by 3 deg before the rider's own
        /// jitter of up to HangJitterShare either way. Deeper than HangMaxShare the adult's tails near the plank (GR115-HANG: 20 deg
        /// left 7 mm), so the range is 12..18.5 deg.</summary>
        public static float HangSeatShare(int k) => k <= 1 ? 0.5f : k <= 3 ? -0.25f : -1f;   // no managed array: Burst-callable
        public const float HangJitterShare = 0.25f, HangMaxShare = 0.625f;
        /// <summary>A body smaller than this (a child, CarryScale 0.7) never hangs deeper than HangPitchDeg: at 20 deg its tails reach
        /// into the plank (GR115-SEAT).</summary>
        public const float FullHangScale = 0.9f;

        /// <summary>A rider's jitter in [-1, 1] from a stable seed (the body's index and version).</summary>
        public static float HangJitter(uint seed) => (seed & 0xFFFFu) * (2f / 65535f) - 1f;

        /// <summary>The fixed-grip triple's hang of one rider's skis, deg nose down: HangPitchDeg plus HangVaryDeg times the seat's
        /// share and the rider's jitter, within 12..18.5 deg; a child's never deeper than HangPitchDeg. <paramref name="mirror"/> (half
        /// the chairs, by the chair) swaps the seats' pattern left for right, so the deep hang is not always on the same side.</summary>
        public static float HangDeg(float seatX, float jitter, float scale, bool mirror)
        {
            int k = math.clamp((int)math.round(2f * (mirror ? -seatX : seatX) / SeatSpacingM) + 3, 0, 6);
            float share = math.clamp(HangSeatShare(k) + HangJitterShare * math.clamp(jitter, -1f, 1f), -1f, HangMaxShare);
            float deg = HangPitchDeg + HangVaryDeg * share;
            return scale < FullHangScale ? math.min(deg, HangPitchDeg) : deg;
        }
        /// <summary>The quad's foot bars (DQ_BAR foot, foot_y, foot_half, footbar r): center z, top y, and the lateral span each side
        /// covers (foot_y -+ foot_half), m. The bar is modeled down: it is always under the riders' skis.</summary>
        public const float FootbarZ = 0.580f, FootbarTopY = 0.044f, FootbarInnerX = 0.375f, FootbarOuterX = 0.825f;
        /// <summary>The gap between the foot bar's top and the resting gear's base, m.</summary>
        public const float RestGapM = 0.003f;
        /// <summary>The seated poles' angle forward of plumb, deg, on the even and the odd seats (alternate, so the right pole of one rider
        /// and the left pole of the next, whose tips splay toward each other, run apart). The quad: forward and down over its foot bar.</summary>
        public const float SeatPoleEvenDeg = 40f, SeatPoleOddDeg = 55f;
        /// <summary>The triple's poles: held in the lap and hanging nearly plumb beside the skis (a rider with no foot rest does not hold
        /// them out like lances), alternate seats as SeatPoleEvenDeg / SeatPoleOddDeg.</summary>
        public const float HangPoleEvenDeg = 10f, HangPoleOddDeg = 22f;
        /// <summary>The bench's seat spacing, m (SkiCustodyRules.SeatOffset).</summary>
        public const float SeatSpacingM = 0.6f;

        /// <summary>A seat's parity from its rider's lateral offset (the seats sit at (i - (n - 1) / 2) x 0.6: neighbors always differ, for
        /// three seats and for four).</summary>
        public static int SeatParity(float seatX) => (int)math.floor(seatX / SeatSpacingM + 0.25f) & 1;

        /// <summary>Whether gear spanning <paramref name="halfWidthM"/> either side of <paramref name="centerX"/> lies over a quad foot bar.</summary>
        public static bool OverFootbar(float centerX, float halfWidthM)
        {
            float lo = math.abs(centerX) - halfWidthM, hi = math.abs(centerX) + halfWidthM;
            if (centerX - halfWidthM < 0f && centerX + halfWidthM > 0f)
                lo = 0f;   // straddles the middle
            return hi > FootbarInnerX && lo < FootbarOuterX;
        }

        /// <summary>How far a board on the quad slides across to reach the foot bar, m, and how much of its width then lies over the bar:
        /// within the 6 cm a binding may sit off the boot (people/BN-SEAT), and inside the rider's own 0.6 m seat (people/BOARD-REST).</summary>
        public const float BoardBarReachM = 0.05f, BoardBarOverlapM = 0.02f;

        /// <summary>The lateral center of gear spanning <paramref name="halfWidthM"/> either side, moved onto a quad foot bar: unchanged
        /// when it lies over one (OverFootbar); else moved toward the nearer bar end until BoardBarOverlapM of it lies over the bar, at
        /// most BoardBarReachM.</summary>
        public static float OntoFootbar(float centerX, float halfWidthM)
        {
            if (OverFootbar(centerX, halfWidthM))
                return centerX;
            float a = math.abs(centerX), s = centerX < 0f ? -1f : 1f;
            if (a + halfWidthM < FootbarInnerX)
                a += math.min(BoardBarReachM, FootbarInnerX - (a + halfWidthM) + BoardBarOverlapM);
            else if (a - halfWidthM > FootbarOuterX)
                a -= math.min(BoardBarReachM, a - halfWidthM - FootbarOuterX + BoardBarOverlapM);
            return s * a;
        }

        /// <summary>The skis' or the board's lateral half span about the rider's middle, m.</summary>
        public static float GearHalfSpan(byte board) => board == SkiCarrierRules.BoardNone ? SkiHalfGapM + SkiHalfWidthM : BoardHalfWidthM;

        // ================================================================ seat poses (chair frame)

        /// <summary>The front foot's lateral offset of a boarder on a chair, m (rider frame, +x right): a regular rider leads with the left
        /// foot (-x), a goofy one with the right; skis: 0.</summary>
        public static float FrontFootX(byte board, float scale) =>
            board == SkiCarrierRules.BoardRegular ? -SitFootX * scale : board == SkiCarrierRules.BoardGoofy ? SitFootX * scale : 0f;

        /// <summary>The skis' or the board's pose on a chair, in the chair frame. <paramref name="seat"/>: the rider's Relative position;
        /// <paramref name="scale"/>: the body size (BootWalkRules.CarryScale). Skis: under both boots, the base SkiStandM under the soles;
        /// on the quad they rest level on the foot bar, on the triple they hang HangPitchDeg nose down from the boots. The board: its front
        /// binding under the front foot (FrontFootX), nose forward, the empty rear binding under the seat; on the quad always on the foot
        /// bar (OntoFootbar, tail dipped BoardRestTiltDeg), on the triple hanging BoardHangDeg tail down from that foot.</summary>
        public static void SeatGear(byte mode, byte board, bool boardFlip, float3 seat, float scale, out float3 pos, out quaternion rot) =>
            SeatGear(mode, board, boardFlip, seat, scale, HangPitchDeg, out pos, out rot);

        /// <summary>SeatGear with the hanging skis' pitch <paramref name="hangDeg"/> (HangDeg: per seat and rider) in place of
        /// HangPitchDeg.</summary>
        public static void SeatGear(byte mode, byte board, bool boardFlip, float3 seat, float scale, float hangDeg, out float3 pos, out quaternion rot)
        {
            float3 boot = seat + new float3(FrontFootX(board, scale), SitSoleY, math.max(SitBootZ * scale, MinSitBootZ));
            if (board == SkiCarrierRules.BoardNone)
            {
                if (mode == ModeDetachable && OverFootbar(boot.x, GearHalfSpan(board)))
                {
                    pos = new float3(boot.x, math.max(boot.y - SkiStandM, FootbarTopY + RestGapM), boot.z);
                    rot = quaternion.identity;
                    return;
                }
                rot = quaternion.RotateX(math.radians(hangDeg));   // +x angle = nose (+z) down
                pos = boot + math.mul(rot, new float3(0f, -SkiStandM, 0f));
                return;
            }
            quaternion yaw = quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(board, boardFlip));
            if (mode == ModeDetachable)
            {
                // a board on the quad always rests on the bar, as the skis do: a front foot just off the bar (an inner seat's foot
                // toward the middle, an outer seat's foot outward) slides the board up to BoardBarReachM onto it. Before, such a board
                // took the triple's 40 deg hang and crossed the neighbor's skis on the bar.
                boot.x = OntoFootbar(boot.x, GearHalfSpan(board));
                // on the bar, the tail dips BoardRestTiltDeg about the bar contact: the rear highback clears the seat pan; the board
                // keeps BoardStemKeepM beside the bar's stem (its middle), so a highback never cuts the stem
                float stem = math.sign(boot.x) * 0.5f * (FootbarInnerX + FootbarOuterX), d = boot.x - stem;
                if (math.abs(d) < BoardStemKeepM)
                    boot.x = stem + (d >= 0f ? BoardStemKeepM : -BoardStemKeepM);
                float y = math.max(boot.y - BoardStandM, FootbarTopY + RestGapM);
                float3 pivot = new float3(boot.x, y, FootbarZ);
                quaternion tilt = quaternion.RotateX(-math.radians(BoardRestTiltDeg));
                pos = pivot + math.mul(tilt, new float3(boot.x, y, boot.z - BoardStanceHalfM) - pivot);
                rot = math.mul(tilt, yaw);
                return;
            }
            quaternion pitch = quaternion.RotateX(-math.radians(BoardHangDeg));   // a negative x angle = the tail (-z) down
            pos = boot + math.mul(pitch, new float3(0f, -BoardStandM, -BoardStanceHalfM));
            rot = math.mul(pitch, yaw);
        }

        /// <summary>The binding points of seated gear in the chair frame (the people/BN-SEAT gate): skis: the two boot points (the pair's middle
        /// -+ SkiHalfGapM); a board: its front binding (nearer the nose, +z) as <paramref name="a"/> and its rear binding as
        /// <paramref name="b"/>; each on the gear's top surface (the base plus the stand height).</summary>
        public static void SeatBindings(byte board, float3 pos, quaternion rot, out float3 a, out float3 b)
        {
            if (board == SkiCarrierRules.BoardNone)
            {
                a = pos + math.mul(rot, new float3(-SkiHalfGapM, SkiStandM, 0f));
                b = pos + math.mul(rot, new float3(SkiHalfGapM, SkiStandM, 0f));
                return;
            }
            float3 p = pos + math.mul(rot, new float3(0f, BoardStandM, BoardStanceHalfM));
            float3 q = pos + math.mul(rot, new float3(0f, BoardStandM, -BoardStanceHalfM));
            bool pFront = p.z >= q.z;
            a = pFront ? p : q;
            b = pFront ? q : p;
        }

        /// <summary>The poles' pose on a chair, in the chair frame: the hands' middle at the seat's hand point, the shafts forward of plumb
        /// by the seat parity's angle (the triple: HangPole*, the quad: SeatPole*). A child's hands are lower and farther back
        /// (<paramref name=scale/>): its shafts aim at the tips an adult's would reach on that seat, so a child beside an adult keeps the
        /// adults' spacing of the tips.</summary>
        public static void SeatPoles(byte mode, float3 seat, float scale, out float3 pos, out quaternion rot)
        {
            bool even = SeatParity(seat.x) == 0;
            float a = math.radians(mode == ModeFixedGrip ? (even ? HangPoleEvenDeg : HangPoleOddDeg) : (even ? SeatPoleEvenDeg : SeatPoleOddDeg));
            float2 adult = mode == ModeFixedGrip ? new float2(HangHandY, HangHandZ) : new float2(SitHandY, SitHandZ), hand = adult * scale;   // (y, z)
            float2 tip = adult + PoleReachM * new float2(-math.cos(a), math.sin(a));
            a = math.atan2(tip.y - hand.y, hand.x - tip.x);
            rot = quaternion.RotateX(-(PoleBackRad + a));
            pos = seat + new float3(0f, hand.x, hand.y) - math.mul(rot, PoleHand);
        }

        // ================================================================ line poses (world)

        /// <summary>The ground frame of a standing rider's gear from four terrain points around the boot point (behind / ahead along its
        /// facing, left / right across it): forward along the slope, up = the terrain normal.</summary>
        public static quaternion GroundRotation(float3 behind, float3 ahead, float3 left, float3 right)
        {
            float3 normal = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
            SkiCarrierRules.GearAxes(behind, ahead, normal, 0f, out float3 fwd, out float3 up);
            return quaternion.LookRotationSafe(fwd, up);
        }

        /// <summary>A line rider this far over the terrain stands on a station's deck (StationDeckRules), m.</summary>
        public const float OnDeckM = 0.05f;

        /// <summary>Whether a line rider at <paramref name="bodyY"/> stands on a deck: its skis lie on that, not on the terrain.</summary>
        public static bool StandsOnDeck(float bodyY, float terrainY) => bodyY - terrainY > OnDeckM;

        /// <summary>The skis' or the board's pose in a line: on the snow under the boots (<paramref name="boot"/> on the terrain),
        /// <paramref name="ground"/> the GroundRotation. The board's other binding is ahead of the front foot.</summary>
        public static void LineGear(byte board, bool boardFlip, float3 boot, quaternion ground, out float3 pos, out quaternion rot)
        {
            boot += math.mul(ground, new float3(0f, GearClearM, 0f));   // off the raw terrain by GearClearM along its normal
            if (board == SkiCarrierRules.BoardNone)
            {
                pos = boot;
                rot = ground;
                return;
            }
            pos = boot + math.mul(ground, new float3(0f, 0f, BoardStanceHalfM));
            rot = math.mul(ground, quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(board, boardFlip)));
        }

        /// <summary>How far a boarder on a T-bar leans with the slope under the board: 1 = at right angles to it. The feet stand
        /// BoardStanceHalfM apart along the hill, and an upright body would lift the lower one off its binding. The lean also brings the hips
        /// back to the bar.</summary>
        public const float BarBoardLean = 0.8f;

        /// <summary>The drawn rotation of a boarder on a T-bar: <paramref name="upright"/> (sideways to the travel) leaned back about the
        /// axis across the travel by BarBoardLean of the slope of <paramref name="board"/> (the board's rotation on the snow, either end
        /// first). <paramref name="travel"/>: the way the bar pulls.</summary>
        public static quaternion BarBoardRotation(quaternion upright, quaternion board, float3 travel)
        {
            float3 fwd = math.normalizesafe(new float3(travel.x, 0f, travel.z), new float3(0f, 0f, 1f));
            float3 along = math.mul(board, new float3(0f, 0f, 1f));
            float up = math.dot(along.xz, fwd.xz) < 0f ? -along.y : along.y;
            float slope = math.asin(math.clamp(up, -1f, 1f));
            return math.mul(quaternion.AxisAngle(new float3(fwd.z, 0f, -fwd.x), -slope * BarBoardLean), upright);
        }

        /// <summary>The poles in a line: upright beside the boots, the tips on the snow (<paramref name="boot"/> on the terrain), the pair
        /// rolled with the cross slope so both tips touch. <paramref name="facing"/>: the rider's yaw (plumb); <paramref name="crossRad"/>:
        /// SkiCarrierRules.CrossSlope (+ = the terrain falls to the right).</summary>
        public static void LinePoles(float3 boot, quaternion facing, float crossRad, out float3 pos, out quaternion rot)
        {
            rot = math.mul(facing, math.mul(quaternion.RotateZ(-crossRad), quaternion.RotateX(-PoleBackRad)));
            pos = boot + new float3(0f, TipLiftM, 0f) - math.mul(rot, PoleTip);
        }

        /// <summary>A planted tip's height over the snow, m.</summary>
        public const float TipLiftM = 0.01f;

        /// <summary>skis and boards stand this far off the surface they rest on (a line rider's on the raw terrain, a skier's on
        /// the drawn trail or the terrain, SkiCarrierSystem.MoveJob), m: the terrain mesh between its height samples and the ribbon's
        /// chords bulge up to about this much, and the base sank into them.</summary>
        public const float GearClearM = 0.01f;

        // ================================================================ the skiers' stance on the runs (SkiStance, the compose job)

        /// <summary>The held frame of Gympark_Squats, a fraction of the clip: frame 42 of 357 (SkiStance.SquatT0).</summary>
        public const float SquatPinT = 0.1180f;
        /// <summary>The variants' frame step, a fraction of the clip (one frame of 357): knees 52 / 58 / 63 deg.</summary>
        public const float SquatVariantT = 0.0028f;
        public const int StanceVariants = 3;

        /// <summary>A skier's stance variant from its body entity (index, version): 0, 1 or 2. The compose job and the carrier's pole
        /// pose read the same body, so the poles follow the hands of the frame the body shows.</summary>
        public static int StanceVariant(int index, int version) => (int)(math.hash(new int2(index, version)) % (uint)StanceVariants);

        /// <summary>The pin's offset of a variant, a fraction of the clip (0 = SquatPinT).</summary>
        public static float StancePinOffset(int variant) => variant == 0 ? -SquatVariantT : variant == 2 ? SquatVariantT : 0f;

        /// <summary>The hands' middle of a variant in the body frame (y up from the soles, z ahead), m: Male_Gympark_Squats frames 41 / 42 /
        /// 43 (hands at (-+0.24, 0.92, 0.20), (-+0.24, 0.93, 0.24), (-+0.23, 0.95, 0.28)), read from the game's clip offline.</summary>
        public static float3 StanceHand(int variant) =>
            variant == 0 ? new float3(0f, 0.918f, 0.195f) : variant == 2 ? new float3(0f, 0.953f, 0.277f) : new float3(0f, 0.933f, 0.239f);

        // ================================================================ the poles on the runs

        /// <summary>The least height of a pole tip over the terrain plane through the boot point, m: the drawn trail ribbon can rise
        /// toward a tip (SkierRibbonRules / TrailRibbonRules feather: at most 0.086 m per m, a tip reaches 0.6 m from the boot) plus 2 cm.
        /// RiderGearTests derives the ribbon share from TrailRibbonRules' numbers.</summary>
        public const float TipMarginM = 0.07f;
        /// <summary>The steepest shaft the counter-rotation leaves, deg back of the body's plumb in the pitch plane.</summary>
        public const float MinShaftBackDeg = 25f;
        private const int SolveSteps = 8;

        /// <summary>The poles' counter-rotation of a skier, rad: up to <paramref name="bodyPitchRad"/> (the body's slope share plus its
        /// tilt) plus what brings the shaft from its mesh angle to MinShaftBackDeg, but never so far that a tip (or its basket) comes
        /// within <paramref name="marginM"/> of the terrain plane (<paramref name="normal"/> through the boot point, the body at
        /// <paramref name="bodyRot"/>). 0 when even the mesh pose is too low.</summary>
        public static float PoleCounterRad(quaternion bodyRot, float3 normal, float bodyPitchRad, float marginM) =>
            PoleCounterRad(bodyRot, normal, bodyPitchRad, marginM, PoleHand);

        /// <summary>PoleCounterRad with the grips at <paramref name="hand"/> (body frame, y and z; the stance's StanceHand).</summary>
        public static float PoleCounterRad(quaternion bodyRot, float3 normal, float bodyPitchRad, float marginM, float3 hand)
        {
            float max = math.max(0f, bodyPitchRad + PoleBackRad - math.radians(MinShaftBackDeg));
            float3 nb = math.mul(math.conjugate(bodyRot), normal);   // the snow's normal in the body frame: one rotation per skier
            if (!(max > 0f) || ClearanceBody(nb, 0f, hand) < marginM)
                return 0f;
            if (ClearanceBody(nb, max, hand) >= marginM)
                return max;
            float lo = 0f, hi = max;
            for (int i = 0; i < SolveSteps; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (ClearanceBody(nb, mid, hand) >= marginM)
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        /// <summary>The lower of the two tips' (and baskets' rims') heights over the plane through the boot point, m, at counter-rotation
        /// <paramref name="counterRad"/>.</summary>
        public static float TipClearance(quaternion bodyRot, float3 normal, float counterRad) =>
            ClearanceBody(math.mul(math.conjugate(bodyRot), normal), counterRad, PoleHand);

        /// <summary>TipClearance with the grips at <paramref name="hand"/>.</summary>
        public static float TipClearance(quaternion bodyRot, float3 normal, float counterRad, float3 hand) =>
            ClearanceBody(math.mul(math.conjugate(bodyRot), normal), counterRad, hand);

        /// <summary>TipClearance in the body frame (<paramref name=nb/> the snow's normal there): the tips are the hand point plus the
        /// hand-to-tip vector turned by RotX(-c) in the y-z plane, so no quaternion per step (the solver's inner loop).</summary>
        private static float ClearanceBody(float3 nb, float c, float3 hand)
        {
            math.sincos(c, out float s, out float co);
            float best = float.MaxValue;
            for (int side = -1; side <= 1; side += 2)
            {
                float3 d = PoleTip - PoleHand + new float3(side * (PoleTipHalfM - PoleHandHalfM), 0f, 0f);   // this pole's hand to tip
                float3 dr = new float3(d.x, d.y * co + d.z * s, -d.y * s + d.z * co);                            // RotX(-c)
                float3 tip = new float3(side * PoleHandHalfM, hand.y, hand.z) + dr;
                float h = math.dot(tip, nb);
                // the basket: a disc BasketUpM up the shaft; its lowest rim point
                float3 up = -dr / math.length(dr);
                float un = math.dot(up, nb);
                float hb = h + BasketUpM * un - BasketR * math.sqrt(math.max(0f, 1f - un * un));
                best = math.min(best, math.min(h, hb));
            }
            return best;
        }

        /// <summary>The poles' pose counter-rotated about the hands' axis (the mesh's grip line) by <paramref name="counterRad"/>: the
        /// tips swing forward and down, the grips stay in the hands.</summary>
        public static void CounterPose(float3 pos, quaternion bodyRot, float counterRad, out float3 at, out quaternion rot) =>
            CounterPose(pos, bodyRot, counterRad, PoleHand, out at, out rot);

        /// <summary>CounterPose with the grips moved to <paramref name="hand"/> (body frame): the mesh's grip line (PoleHand) lands there,
        /// then the counter-rotation turns the shafts about it.</summary>
        public static void CounterPose(float3 pos, quaternion bodyRot, float counterRad, float3 hand, out float3 at, out quaternion rot)
        {
            quaternion c = quaternion.RotateX(-counterRad);
            rot = math.mul(bodyRot, c);
            at = pos + math.mul(bodyRot, hand - math.mul(c, PoleHand));
        }

        /// <summary>The poles of a skier who fell, flat on the snow on its downhill side, the grips ahead. <paramref name="snow"/>: forward along
        /// the skis, up along the snow's normal.</summary>
        public static void LyingPoles(float3 pos, quaternion snow, out float3 at, out quaternion rot)
        {
            float3 shaft = PoleTip - PoleHand;
            rot = math.mul(snow, quaternion.RotateX(math.atan(shaft.y / shaft.z)));
            at = pos + math.mul(snow, new float3(0.55f, BasketR + 0.01f, 0.5f)) - math.mul(rot, PoleHand);
        }

        /// <summary>The shaft's angle back of world plumb in the pose, deg (diagnostics and the gate).</summary>
        public static float ShaftBackDeg(quaternion poleRot)
        {
            float3 down = math.mul(poleRot, math.normalize(PoleTip - PoleHand));
            float3 fwd = math.mul(poleRot, new float3(0f, 0f, 1f));
            float3 fwdH = math.normalizesafe(new float3(fwd.x, 0f, fwd.z), new float3(0f, 0f, 1f));
            return math.degrees(math.atan2(-math.dot(down, fwdH), -down.y));
        }

        // ================================================================ the gondola cabin (lift_cabin.py G_HOLD, the 8D body)

        // The cabin frame is the body's: origin = its lowest point, +y up, +z travel, +x lateral with the doors, the hanger and the
        // holders on +x (outboard: the carrier's right facing its travel, StationAlign.UpLaneIsSecond). lift_cabin.py works in the raw
        // FBX frame (doors on -x); the game negates FBX x on import, so these poses are lift_cabin.holder_gear's mirrored in x
        // (R -> M R M, M = diag(-1, 1, 1): the same formulas with the outboard sign +1). GR137-POSE pins them to holder_gear's numbers.

        /// <summary>The travel center of holder 0 (row 0, travel z below the datum) and holder 1 (row 1), m: each on its door leaf's
        /// panel (G_HOLD z_center).</summary>
        public const float HolderZ0 = -0.1954f, HolderZ1 = 0.1989f;
        /// <summary>The ski pockets along travel, m (G_HOLD pitch): pocket p of 0..3 at the holder's center + (p - 1.5) x pitch.</summary>
        public const float PocketPitchM = 0.100f;
        /// <summary>Each holder's pockets sit this far off its center, away from the cabin middle (G_HOLD pocket_shift).</summary>
        public const float PocketShiftM = 0.003f;
        /// <summary>The top of the holders' rubber plate over the body origin, m (G_HOLD y_top 0.70 + plate_t 0.022).</summary>
        public const float HolderPlateTopY = 0.722f;
        /// <summary>A pair's axis where it crosses the plate top, outboard of the cabin center, m (G_HOLD ski_u).</summary>
        public const float HolderSkiU = 1.115f;
        /// <summary>A pair's tail height over the body origin, m: even pockets low, odd pockets high, so neighbors' bindings sit at
        /// different heights (G_HOLD tail_low / tail_high).</summary>
        public const float HolderTailLowY = 0.30f, HolderTailHighY = 0.42f;
        /// <summary>The pairs' outward lean about the plate crossing and their fan along travel, deg and deg per m of travel offset
        /// (G_HOLD lean_deg / fan_deg_per_m): tips lean out of the door and spread away from the cabin's middle.</summary>
        public const float HolderLeanDeg = 5f, HolderFanDegPerM = 16f;
        /// <summary>An aisle board's tail over the body origin (5 mm over the 8D floor, G_GLS floor_z 0.06) and its base off its
        /// column, m (G_HOLD floor_y / aisle_gap): the boards of one column's two riders stand back to back.</summary>
        public const float AisleFloorY = 0.065f, AisleGapM = 0.006f;
        /// <summary>The gear's reach outboard of the cabin center, m: the pairs' tips measured at 1.275 on skier_gear.py's carry pair
        /// (assets/blender/tests/test_cabin_holders.py H1), + 5 mm = catalog/carriers.json gd8 bounds_lat_m outboard = SkiCatalog
        /// CarrierHalfWidthM (LiftBatch GR137-NUMS).</summary>
        public const float HolderReachM = 1.28f;

        /// <summary>Travel z of pocket <paramref name="pocket"/> (0..3) of holder <paramref name="holder"/> (0, 1).</summary>
        public static float HolderPocketZ(int holder, int pocket) =>
            holder == 0 ? HolderZ0 + (pocket - 1.5f) * PocketPitchM - PocketShiftM : HolderZ1 + (pocket - 1.5f) * PocketPitchM + PocketShiftM;

        /// <summary>A cabin rider's slot: its seat (SkiCustodyRules.SeatIndexOf of its Relative on a cabin floor of
        /// <paramref name="seats"/>, datum <paramref name="seatTopM"/> / <paramref name="seatZM"/>), the holder = its row (seat / 4),
        /// the pocket = its column (seat % 4).</summary>
        public static int CabinSeat(float3 relative, int seats, float seatTopM, float seatZM, out int holder, out int pocket)
        {
            int seat = SkiCustodyRules.SeatIndexOf(relative, seats, false, seatTopM, seatZM);
            holder = math.clamp(seat / 4, 0, 1);
            pocket = seat % 4;
            return seat;
        }

        /// <summary>A skier's carry pair (SkiSkierSkisCarry: origin at the boot point, nose +z, the tail SkiTailM behind) in pocket
        /// <paramref name="pocket"/> of holder <paramref name="holder"/>, cabin frame: nose up, the axis through (HolderSkiU,
        /// HolderPlateTopY, the pocket's z), leaned HolderLeanDeg outboard and fanned HolderFanDegPerM x z, the tail at its pocket's
        /// height. The pair's faces look along travel.</summary>
        public static void HolderSkis(int holder, int pocket, out float3 pos, out quaternion rot)
        {
            float z = HolderPocketZ(holder, pocket);
            float tail = (pocket & 1) != 0 ? HolderTailHighY : HolderTailLowY;
            rot = math.mul(quaternion.RotateZ(math.radians(-HolderLeanDeg)),
                           math.mul(quaternion.RotateX(math.radians(HolderFanDegPerM * z)), quaternion.RotateX(math.radians(-90f))));
            float3 d = math.mul(rot, new float3(0f, 0f, 1f));
            float3 cross = new float3(HolderSkiU, HolderPlateTopY, z);
            float3 tailEnd = cross - d * ((HolderPlateTopY - tail) / d.y);
            pos = tailEnd + d * SkiTailM;
        }

        /// <summary>A boarder's board (SkiSkierBoard: origin at the middle of its base, nose +z, bindings +y) upright in the aisle
        /// between the rows (z = <paramref name="seatZM"/>) at its seat's column x <paramref name="seatX"/>, cabin frame: the tail
        /// AisleFloorY over the body origin, the width along travel, the bindings toward -x for row 0 and +x for row 1 (holder_gear's
        /// +x / -x in the raw frame), the base AisleGapM off the column, so a column's two boards stand back to back.</summary>
        public static void AisleBoard(float seatX, float seatZM, int row, out float3 pos, out quaternion rot)
        {
            float side = row == 0 ? 1f : -1f;
            rot = math.mul(quaternion.RotateX(math.radians(-90f)), quaternion.RotateZ(math.radians(90f * side)));
            pos = new float3(seatX - side * AisleGapM, AisleFloorY + BoardHalfLenM, seatZM);
        }

        /// <summary>The gear pose of a cabin rider (ModeCabin), cabin frame: a pair in its holder, or a board in the aisle.</summary>
        public static void CabinGear(byte board, float3 relative, int seats, float seatTopM, float seatZM, out float3 pos, out quaternion rot)
        {
            int seat = CabinSeat(relative, seats, seatTopM, seatZM, out int holder, out int pocket);
            if (board == SkiCarrierRules.BoardNone)
            {
                HolderSkis(holder, pocket, out pos, out rot);
                return;
            }
            AisleBoard(SkiCustodyRules.SeatOffset(seat, seats, false, seatTopM, seatZM).x, seatZM, holder, out pos, out rot);
        }

        // ================================================================ the ledger

        /// <summary>Gear entities made and not deleted that no rider holds: 0, or a leak.</summary>
        public static int Leaked(long created, long deleted, int held) => (int)(created - deleted - held);
    }

    /// <summary>The geared riders' table (SkiRiderGearSystem): items in a dense list for the pose job, a key -> index map, removal by
    /// moving the last item into the hole. Pure, so RiderGearTests drives it through random boardings, unloads and scans and checks that the
    /// gear made minus the gear deleted is always the gear the table holds.</summary>
    public sealed class GearRoster<TKey, TItem>
    {
        private readonly List<TItem> m_Items = new List<TItem>();
        private readonly List<TKey> m_Keys = new List<TKey>();
        private readonly Dictionary<TKey, int> m_Index = new Dictionary<TKey, int>();

        public int Count => m_Items.Count;
        public TItem this[int i] => m_Items[i];
        public TKey KeyAt(int i) => m_Keys[i];
        public bool Contains(TKey key) => m_Index.ContainsKey(key);
        public bool TryIndex(TKey key, out int i) => m_Index.TryGetValue(key, out i);

        /// <summary>Adds <paramref name=item/> under <paramref name=key/>; false (nothing added) when the key is there.</summary>
        public bool Add(TKey key, TItem item)
        {
            if (m_Index.ContainsKey(key))
                return false;
            m_Index[key] = m_Items.Count;
            m_Items.Add(item);
            m_Keys.Add(key);
            return true;
        }

        /// <summary>Changes item <paramref name=i/>. Its key stays.</summary>
        public void Set(int i, TItem item) => m_Items[i] = item;

        /// <summary>Removes item <paramref name=i/> and returns it (the caller deletes its gear); the last item takes its place.</summary>
        public TItem RemoveAt(int i)
        {
            TItem gone = m_Items[i];
            m_Index.Remove(m_Keys[i]);
            int last = m_Items.Count - 1;
            if (i != last)
            {
                m_Items[i] = m_Items[last];
                m_Keys[i] = m_Keys[last];
                m_Index[m_Keys[i]] = i;
            }
            m_Items.RemoveAt(last);
            m_Keys.RemoveAt(last);
            return gone;
        }

        public void Clear()
        {
            m_Items.Clear();
            m_Keys.Clear();
            m_Index.Clear();
        }

        /// <summary>Whether the index map agrees with the list (the test's invariant).</summary>
        public bool Consistent()
        {
            if (m_Index.Count != m_Items.Count || m_Keys.Count != m_Items.Count)
                return false;
            for (int i = 0; i < m_Keys.Count; i++)
                if (!m_Index.TryGetValue(m_Keys[i], out int at) || at != i)
                    return false;
            return true;
        }
    }
}
