"""
snow_shed_net.py - the 1.1 snow shed as our own net (round r24, generation B). PREVIEW GATE ONLY: this script builds the
net piece, the frame object and the two portals per width class, paints their one shared texture set and renders the review
previews. It exports no FBX and writes nothing into assets/import (that waits for the owner's verdict).

Brief: docs/research/1.1/R24-SNOWSHED-REPORT.md (Phase B). It reuses the r22 art (snow_shed.py: the cross-section, the
concrete / earth swatches, the context terrain) and changes what the net route needs:

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python snow_shed_net.py -- \
        --out <scratch dir> --tex-root <repo>/assets/textures [--previews <dir>] [--samples 32] [--only-scene NAME ...]

THE SET, per width class W in 08 / 16 / 24 (the covered host width, SnowShedRules.Classes):
    SkiSnowShed<W>Piece     the net piece: 64 m long (game z -32..32), cut every 4 m so it bends on a curve. It carries only
                            what runs unbroken along the edge: earth roof, valley edge beam (fascia, bottom, inner face),
                            soffit, back wall, backfill wedge, valley parapet. No end caps (the portal closes a real end).
    SkiSnowShed<W>Frame     one column + its rib, a static object the piece places every 6 m (NetPieceObjects m_Spacing). A
                            piece stretches with its edge; the frame does not. It overlaps 0.3 m into the beam and the slab, so
                            a grade (the frame stands upright, the piece shears) shows no gap.
    SkiSnowShed<W>DeckPiece, DeckPortalR / L   the same shed on a bridge: no earth wedge, a concrete trough under the deck.
    SkiSnowShed<W>JointBox  a plain box under the wedge's end, where a ground shed runs onto a deck.
                            --deck --export ../import/snowshed/DeckA builds these twelve alone, with placeholder maps.
    SkiSnowShed<W>PortalR   the portal at a real end (code places it, SnowShedSystem.Restand): pier, lintel, the end faces of
    SkiSnowShed<W>PortalL   the beam / slab, a wing wall that retains the backfill. Local +z = out of the shed. R: wall at
                            local +x (right of the outward direction), L: its mirror (SnowShedRules.PortalWallRight).

FRAME. Built in the GAME frame: x across (the wall side +x = right of the drawing direction, SnowShedRules header), y up, z along
the edge. Blender (bx, by, bz) = (-gx, -gz, gy) (shed_probe.py: export_fbx and the importer's x negation give it back).

HEIGHT. One tall class for every host: CLEAR = 7.0 m under the lowest member (edge beam bottom; ribs higher). The double track's
catenary tops out at 6.5 m (R23-SHEDPROBE-REPORT P0c); the collision band (piece m_HeightRange) stays 7.5-8.5 as measured.

TEXTURE (one 1024 set, owner SkiSnowShed16PieceB, every mesh shares it). A net piece's texture TILES along the edge: unless
the piece has NetPieceFlags.DisableTiling, BatchMeshHelpers.cs:716-761 replaces each vertex's v with one ratio per material
(sum |dv| / sum |dz| over its triangles) and the shader lays v by the distance along the edge. So the sheet is four vertical
STRIPS, each periodic along v (8 m = 1024 px, 128 px/m) and holding one across period in u (2 m in 240 px, 120 px/m, 8 px
gutters): concrete, the foot band (road spray, q = height 0..2 m), the drip band (under the valley roof edge), earth. Faces are
cut every 2 m across (q) and map into their strip; along z every piece face has v = (z + 32) / 8 (no v below 0, no face across
z, so the tiling ratio is exactly 1/8 per m, asserted). Albedo near-flat, detail in the normal map (the r22 swatches).
MEASURED in game (r24 art pass 3, p5 vs p6x shots): with the tiling on, the texture smeared along every edge (round 1-3 m grass
patches drew as unbroken lines over the whole 59 m edge; only the node band showed the true pattern). The cause in the shader is
unverified. The piece prefab now carries NetPieceTiling m_DisableTextureTiling (surgery), so the game keeps the authored v
(v - ceil(max v), BatchMeshHelpers.cs:749-768) and the 64 m mesh maps onto the edge: the texture follows the mesh, scaled by
edge length / 64 m. The 1/8 per m check stays, it keeps the authored v uniform along z.

Deterministic: explicit vertices, fixed grids, numpy maps from fixed seeds. No top-level side effects.
"""

import argparse
import hashlib
import json
import math
import os
import sys
import time

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import park_features as PF  # noqa: E402
import snow_shed as SS      # noqa: E402  (the r22 generator: section, swatches, terrain, preview helpers)

V = mathutils.Vector

LETTER = "B"
SEED = 20261208

# ---- geometry ------------------------------------------------------------------------------------------------------
CLEAR = 7.0             # m, one tall class: rail catenary 6.5 m + 0.5 m
HALF_L = 32.0           # the piece is 64 m long (every vanilla piece checked is 64 m, SNOWSHED-ROAD-SPIKE section 1)
VOFF = 64.0            # v offset (m): every v stays >= 0 (a v below 0 would drop out of the tiling)
LOD_SEG = (8.0, 16.0)  # --lods v1: the piece LODs are the same section rebuilt with 8 m and 16 m lengthwise cuts (1/2, 1/4 of LOD0)
SEG = 4.0               # lengthwise cut: the piece bends on a curve
OVERLAP = 0.3           # frame members run this far into the beam / slab / wall
FRAME_SPACING = 6.0     # NetPieceObjects m_Spacing (proposal)
SS.CLEAR = CLEAR        # snow_shed.section reads it for the rib check
# The backfill wedge. A net piece cannot reach past its own width: BatchMeshHelpers.cs:884 / 893 (1.7.0f1) maps every piece vertex to
# x / composition width + 0.5 and saturates it, so all geometry outside +-width/2 is squashed onto the edge's side line (the r24 art
# pass: the 35 deg wedge stood as a dark vertical face, the rib ends showed as white teeth, the roof was cut short on both sides, and the
# portal wing stood 0.5 m off the squashed wall: the see-through slit). The net width is now the whole structure (NET_WIDTH below), and
# the wedge is steeper (60 deg, a reinforced fill) so that width stays modest: 24 m class 44.3 m instead of 69 m at 35 deg.
BERM_DEG = 60.0
SS.BERM_DEG = BERM_DEG  # snow_shed.section reads it (x_bskirt, x_wtoe, the wing wall)
RIB_INTO_WALL = 0.05    # the rib dies into the back wall: 5 cm past its inner face (was 0.3 m: the r24 teeth)
CLASSES = {
    # the 16 / 24 classes keep the r22 S / M members; the new 8 m class (path, one track, alley, gravel) is lighter. Ribs are shallower
    # than r22 (the owner's r24 note: the staircase of rib undersides read busy from road level): 0.45 / 0.55 / 0.7 m below the slab.
    "08": dict(road=8.0, col=0.6, wall_t=0.8, rib=(0.5, 0.45), edge_h=1.3, roof=12.0),
    "16": dict(SS.CLASSES["S"], rib=(0.6, 0.55)),
    "24": dict(SS.CLASSES["M"], rib=(0.7, 0.7)),
}
SS.CLASSES.update(CLASSES)
CAPS = {"Piece": {"08": 1300, "16": 1700, "24": 2000}, "Frame": 120, "Portal": 250, "JointBox": 12}   # proposed LOD0 caps (new family)
OWNER = "SkiSnowShed16Piece"
OWNER_CLS = "16"

# ---- texture -------------------------------------------------------------------------------------------------------
A = 1024
PAD = 8
# The earth strip sits between concrete strips. At a distance the game samples small mips, where 8 px of padding is less than one
# texel, so gray bled into every 2 m seam: light lines along the roof (r24 art pass 2, s04 / s08 at 150 m). The earth keeps 32 px of
# wrapped padding on each side (covers mip 4).
# Art pass 3: the earth period across is 4 m (48 px/m), not 2 m. A 2 m period only holds noise frequencies in steps of 0.5 per m
# across, so patches of 1-2 m came out as long bars along the roof (p4 first try). 4 m x 8 m holds round patches up to ~3 m.
EARTH_PAD = 32
STRIP = 256
U_T, U_PPM = 2.0, 120.0           # across: 2 m in 240 px
EARTH_UT = 4.0
EARTH_PPM = (STRIP - 2 * EARTH_PAD) / EARTH_UT   # the earth strip: 4 m in 192 px
V_T, V_PPM = 8.0, 128.0           # along: 8 m in 1024 px (tiling ratio 1/8 per m)


def pad_of(reg):
    return EARTH_PAD if reg == "earth" else PAD


def ppm_of(reg):
    return EARTH_PPM if reg == "earth" else U_PPM


def period_of(reg):
    return EARTH_UT if reg == "earth" else U_T


STRIPS = {"conc": 0, "foot": 256, "drip": 512, "earth": 768}
# One concrete for piece, frames and portals: vanilla concrete gray. Measured in game (slot r24 art pass 2, s06b at 12:30): the vanilla
# sidewalk in sun renders sRGB ~75, while the lodges' concrete value (Concrete034 x 0.58 linear: mean 0.565) rendered 157 on a sunlit
# portal face and 90 on the wall in shade, still near-white. 0.40 puts the sunlit face near 110 and the shaded wall near 65. The r22 value
# was a pale warm (0.62, 0.61, 0.58). Calmer than r22: the scan's own luminance swing is halved toward the mean, and the foot / drip bands
# are subtle (the owner's r24 note: two textures on one wall).
CONC_SRGB = (0.40, 0.40, 0.395)
SS.CONC_SRGB = CONC_SRGB
CONC_CALM = 0.5         # albedo deviation from the mean kept (1 = the r22 swatch)
FOOT_DARK = 0.10        # road spray at the wall foot (r22 0.30)
DRIP_DARK = 0.06        # under the valley roof edge (r22 0.16)
# The earth roof and wedge: the in-game grass next to the shed (slot r24 art pass, d-plan photo, 12:30: terrain (0.239, 0.273, 0.209)
# against the B roof (0.347, 0.342, 0.264), the same sun; the B albedo scaled by that ratio in linear light). Fine detail only (8 cm to
# 0.9 m): nothing at or above the 2 m across period or the 8 m along period, so no stripes and no visible repeat from the game camera.
EARTH_SRGB = (0.255, 0.280, 0.210)      # the terrain grass mean (r24 art pass 3: p3-s08 grass 64 / 78 / 61, roof 61 / 75 / 59)
EARTH_DRY_SRGB = (0.290, 0.280, 0.215)  # olive-brown drier grass, a step lighter (the light mottles of the vanilla terrain)
EARTH_DARK_SRGB = (0.175, 0.205, 0.150) # darker, lusher patches
EARTH_SMOOTH = 0.10


def prefab_name(cls, part):
    return f"SkiSnowShed{cls}{part}"


def mesh_name(cls, part):
    return prefab_name(cls, part) + LETTER


def to_bl(g):
    return (-g[0], -g[2], g[1])


def bl_to_game(b):
    """(n, 3) Blender -> game."""
    return np.stack([-b[:, 0], b[:, 2], -b[:, 1]], axis=1)


# --------------------------------------------------------------------------------------
# Faces in the game frame, mapped into the strips
# --------------------------------------------------------------------------------------

class StripMap:
    """(s, q) meters -> px. s = along (v, periodic), q = across (u, cut on the 2 m grid). Kinds: conc, wall (the foot band
    where 0 <= q < 2), drip (the drip band where 0 <= q < 2), earth."""

    def __init__(self, kind, part=""):
        self.kind = kind
        self.part = part

    def _uflip(self, m):
        """Earth only: a fixed pseudo-random u mirror per 4 m column (whole length of the part). A periodic texture meets itself at
        the column edge in both orientations (tex(T) = tex(0)), so the mirror leaves no seam, and the across repeat turns irregular.
        A per-cell v phase was tried and dropped: a seam at every cell edge."""
        if self.kind != "earth":
            return False
        return bool(hashlib.md5(f"{self.part}:{m}".encode("ascii")).digest()[0] & 1)

    def __call__(self, sq, mirror):
        q = [b for _a, b in sq]
        reg = {"earth": "earth", "conc": "conc", "wall": "foot", "drip": "drip"}[self.kind]
        T = period_of(reg)
        m = math.floor(sum(q) / len(q) / T)
        if reg in ("foot", "drip") and m != 0:
            reg = "conc"
        x0, ppm = STRIPS[reg] + pad_of(reg), ppm_of(reg)
        uv = []
        flip = self._uflip(m)
        for a, b in sq:
            qq = b - m * T
            u = x0 + ((T - qq) if flip else qq) * ppm
            v = ((VOFF - a) if mirror else (a + VOFF)) * V_PPM
            if not (x0 - 0.01 <= u <= x0 + T * ppm + 0.01) or v < -1e-6:
                raise RuntimeError(f"{self.kind}: uv ({u:.1f}, {v:.1f}) leaves strip {reg}")
            uv.append((u, v))
        return uv


class Builder:
    def __init__(self, name, mirror_x=False, s_step=None):
        self.G = PF.Geo(name, A)
        self.mx = -1.0 if mirror_x else 1.0
        self.s_step = s_step
        self.parts = {}

    def _g(self, p):
        return (self.mx * p[0], p[1], p[2])

    def face(self, part, O, S, Q, poly, out, kind):
        """`poly` convex [(s, q)] meters; game point = O + s S + q Q. Cut on the 2 m q grid (and the SEG s grid for the piece)."""
        O, S, Q = np.asarray(O, float), np.asarray(S, float), np.asarray(Q, float)
        pieces = [poly]
        qs = [p[1] for p in poly]
        cuts = [(1, U_T, min(qs), max(qs))]
        if self.s_step:
            ss = [p[0] for p in poly]
            cuts.append((0, self.s_step, min(ss), max(ss)))
        for axis, T, lo, hi in cuts:
            k0, k1 = math.floor(lo / T + 1e-7), math.ceil(hi / T - 1e-7)
            nxt = []
            for pc in pieces:
                for k in range(k0, k1):
                    b = SS._clip(SS._clip(pc, axis, k * T, True), axis, (k + 1) * T, False)
                    if len(b) >= 3 and SS._area(b) > 1e-6:
                        nxt.append(b)
            pieces = nxt
        mapper = StripMap(kind, part)
        out_b = to_bl(self._g(out))
        n0 = len(self.G.faces)
        for b in pieces:
            pts = [to_bl(self._g(tuple(O + S * s_ + Q * q_))) for s_, q_ in b]
            self.G.face(pts, list(b), mapper, out_b)
        self.parts[part] = self.parts.get(part, 0) + len(self.G.faces) - n0

    def rect(self, part, O, S, Q, s0, s1, q0, q1, out, kind):
        self.face(part, O, S, Q, [(s0, q0), (s1, q0), (s1, q1), (s0, q1)], out, kind)


GX, GY, GZ = (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)
NGX, NGY, NGZ = (-1.0, 0.0, 0.0), (0.0, -1.0, 0.0), (0.0, 0.0, -1.0)


def section(cls):
    return SS.section(cls)


def net_width(s):
    """The net (composition) width: the piece spans x = xe0 (valley fascia) .. x_bskirt (wedge toe), and the game centers the
    composition on the edge curve, so the width is twice the larger side, rounded up to 0.1 m. NetPieceData.m_Width and the
    NetGeometry width of the forged SkiSnowShed nets carry this value (surgery); the host road's own width stays in host_width_m."""
    return math.ceil(2.0 * max(abs(s["xe0"]), abs(s["x_bskirt"])) * 10.0 - 1e-6) / 10.0


def width_check(obj, s, W=None):
    """Every piece vertex must lie inside +-net_width / 2: BatchMeshHelpers.cs:884 / 893 (1.7.0f1) saturates the normalized x, and
    a vertex outside is squashed onto the side line (the r24 wedge, teeth and slit)."""
    W = W or net_width(s)
    g = bl_to_game(np.array([v.co[:] for v in obj.data.vertices]))
    lo, hi = float(g[:, 0].min()), float(g[:, 0].max())
    if lo < -W / 2 - 1e-3 or hi > W / 2 + 1e-3:
        raise RuntimeError(f"{obj.name}: x {lo:.2f}..{hi:.2f} leaves the net width {W} (+-{W / 2})")
    return W


def _roof(s):
    Qr = (s["cos"], s["sin"], 0.0)                      # across the roof, rising to the wall
    return Qr, (lambda x: x / s["cos"]), (-s["sin"], s["cos"], 0.0), (s["sin"], -s["cos"], 0.0)


def build_piece(cls, seg=SEG, name=None):
    s = section(cls)
    B = Builder(name or mesh_name(cls, "Piece"), s_step=seg)
    Qr, qr, up_roof, dn_roof = _roof(s)
    z0, z1 = -HALF_L, HALF_L
    zt, zs = SS.ztop, SS.zsof
    B.rect("roof_top", (0, zt(s, 0.0), 0), GZ, Qr, z0, z1, qr(s["xe0"]), qr(s["xb"]), up_roof, "earth")
    Qb = (s["bcos"], -s["bsin"], 0.0)
    B.rect("berm_top", (s["xb"], s["zb"], 0), GZ, Qb, z0, z1, 0.0, (s["zb"] + SS.SKIRT) / s["bsin"],
           (s["bsin"], s["bcos"], 0.0), "earth")
    B.rect("fascia", (s["xe0"], s["ztop0"], 0), GZ, NGY, z0, z1, 0.0, s["edge_h"], NGX, "drip")
    B.rect("edge_bottom", (0, CLEAR, 0), GZ, GX, z0, z1, s["xe0"], s["xei"], NGY, "conc")
    B.rect("edge_inner", (s["xei"], 0, 0), GZ, GY, z0, z1, CLEAR, zs(s, s["xei"]), GX, "conc")
    B.rect("soffit", (0, zs(s, 0.0), 0), GZ, Qr, z0, z1, qr(s["xei"]), qr(s["xw"]), dn_roof, "conc")
    B.rect("wall_inner", (s["xw"], 0, 0), GZ, GY, z0, z1, -SS.SKIRT, zs(s, s["xw"]), NGX, "wall")
    B.rect("parapet", (s["xp1"], 0, 0), GZ, GY, z0, z1, -0.5, SS.PAR_H, GX, "wall")
    B.rect("parapet", (s["xp0"], 0, 0), GZ, GY, z0, z1, -SS.SKIRT, SS.PAR_H, NGX, "wall")
    B.rect("parapet", (0, SS.PAR_H, 0), GZ, GX, z0, z1, s["xp0"], s["xp1"], GY, "conc")
    return B, s


# ---- the shed on a bridge deck -------------------------------------------------------------------------------------------
DECK_LETTER = "A"
DECK_OWNER_CLS = "16"
TROUGH_TOP, TROUGH_BOT = -0.25, -2.7   # m under the road surface: hidden by any vanilla deck (underside -2.0 road, -2.5 rail)
TROUGH_OUT = 0.15       # the trough's valley face stands this far outside the columns
TROUGH_STRIP = 7.0      # the trough's flat faces: one 2 m texture strip covers up to this many meters across (hidden or seen from below)
DECK_SHEET = "SkiSnowShed16PieceC"     # the shipped sheet the deck meshes draw (tools/surface-shares.json; surface-retarget after the import)
DECK_PLACEHOLDER_PX = 512              # flat maps for the import only (cs2_validate min_texture)
DECK_PARTS = ("DeckPiece", "DeckPortalR", "DeckPortalL", "JointBox")
BOX_BOT = -6.0          # the joint box reaches from the wedge's toe (-SKIRT) down to here


def deck_name(cls, part):
    return prefab_name(cls, part) + DECK_LETTER


def deck_width(s):
    """The deck piece's net width (NetPiecePrefab m_Width): no wedge, so the roof's back edge or its valley edge is the widest."""
    return math.ceil(2.0 * max(-s["xe0"], s["xb"]) * 10.0 - 1e-6) / 10.0


def _wide(B, part, y, x0, x1, out, z0=-HALF_L, z1=HALF_L):
    """A flat trough face, few texture strips across: q runs in units of (x1 - x0) / (2 n) m, so n strips cover it."""
    n = max(1, math.ceil((x1 - x0) / TROUGH_STRIP))
    B.rect(part, (x0, y, 0), GZ, ((x1 - x0) / (U_T * n), 0.0, 0.0), z0, z1, 0.0, U_T * n, out, "conc")


def build_deck_piece(cls, seg=SEG, name=None):
    """The shed on a bridge: the ground piece's roof, wall and parapet without the earth wedge. The wall's back is closed, and a concrete
    trough runs under the whole deck and carries columns and wall."""
    s = section(cls)
    B = Builder(name or deck_name(cls, "DeckPiece"), s_step=seg)
    Qr, qr, up_roof, dn_roof = _roof(s)
    z0, z1 = -HALF_L, HALF_L
    zt, zs = SS.ztop, SS.zsof
    B.rect("roof_top", (0, zt(s, 0.0), 0), GZ, Qr, z0, z1, qr(s["xe0"]), qr(s["xb"]), up_roof, "earth")
    B.rect("fascia", (s["xe0"], s["ztop0"], 0), GZ, NGY, z0, z1, 0.0, s["edge_h"], NGX, "drip")
    B.rect("edge_bottom", (0, CLEAR, 0), GZ, GX, z0, z1, s["xe0"], s["xei"], NGY, "conc")
    B.rect("edge_inner", (s["xei"], 0, 0), GZ, GY, z0, z1, CLEAR, zs(s, s["xei"]), GX, "conc")
    B.rect("soffit", (0, zs(s, 0.0), 0), GZ, Qr, z0, z1, qr(s["xei"]), qr(s["xw"]), dn_roof, "conc")
    B.rect("wall_inner", (s["xw"], 0, 0), GZ, GY, z0, z1, TROUGH_TOP, zs(s, s["xw"]), NGX, "wall")
    B.rect("wall_back", (s["xb"], s["zb"], 0), GZ, NGY, z0, z1, 0.0, s["zb"] - TROUGH_BOT, GX, "drip")
    B.rect("parapet", (s["xp1"], 0, 0), GZ, GY, z0, z1, TROUGH_TOP, SS.PAR_H, GX, "wall")
    B.rect("parapet", (0, SS.PAR_H, 0), GZ, GX, z0, z1, s["xp0"], s["xp1"], GY, "conc")
    B.rect("parapet", (s["xp0"], 0, 0), GZ, GY, z0, z1, TROUGH_TOP, SS.PAR_H, NGX, "wall")
    xo = s["xc0"] - TROUGH_OUT
    B.rect("trough", (xo, 0, 0), GZ, GY, z0, z1, TROUGH_BOT, TROUGH_TOP, NGX, "conc")
    _wide(B, "trough", TROUGH_TOP, xo, s["xw"], GY)
    _wide(B, "trough", TROUGH_BOT, xo, s["xb"], NGY)
    return B, s


def build_deck_portal(cls, hand):
    """The end of a deck piece, hand and frame as build_portal: pier, lintel and the end faces of beam, slab, wall and trough, and
    the sleeve (see build_portal) behind roof, fascia, walls and trough. No wing wall (nothing to retain)."""
    s = section(cls)
    B = Builder(deck_name(cls, "DeckPortal" + hand), mirror_x=(hand == "L"))
    zt, zs = SS.ztop, SS.zsof
    rib_d = s["rib"][1]
    _column(B, s, -SS.PIER, -HIDE, CLEAR + OVERLAP, "pier")
    _rib(B, s, -SS.PIER, 0.0, 0.0, ("lo",), "lintel")
    xe0, xei, xw, xb, xo = s["xe0"], s["xei"], s["xw"], s["xb"], s["xc0"] - TROUGH_OUT
    for poly in ([(xe0, CLEAR), (xei, CLEAR), (xei, zt(s, xei)), (xe0, s["ztop0"])],
                 [(xei, zs(s, xei) - rib_d), (xw, zs(s, xw) - rib_d), (xw, zt(s, xw)), (xei, zt(s, xei))],
                 [(xw, TROUGH_BOT), (xb, TROUGH_BOT), (xb, s["zb"]), (xw, zt(s, xw))],
                 [(xo, TROUGH_BOT), (xw, TROUGH_BOT), (xw, TROUGH_TOP), (xo, TROUGH_TOP)]):
        B.face("end", (0, 0, 0), GX, GY, poly, GZ, "conc")
    z0 = -SLEEVE
    Qr, qr, up_roof, _dn = _roof(s)
    B.rect("sleeve", (0, zt(s, 0.0) - HIDE, 0), GZ, Qr, z0, 0.0, qr(xe0), qr(xb), up_roof, "earth")
    B.rect("sleeve", (xe0 + HIDE, s["ztop0"], 0), GZ, NGY, z0, 0.0, 0.0, s["edge_h"], NGX, "drip")
    B.rect("sleeve", (xw + HIDE, 0, 0), GZ, GY, z0, 0.0, TROUGH_TOP, zs(s, xw), NGX, "wall")
    B.rect("sleeve", (xb - HIDE, s["zb"], 0), GZ, NGY, z0, 0.0, 0.0, s["zb"] - TROUGH_BOT, GX, "drip")
    B.rect("sleeve", (xo + HIDE, 0, 0), GZ, GY, z0, 0.0, TROUGH_BOT, TROUGH_TOP, NGX, "conc")
    _wide(B, "sleeve", TROUGH_TOP - HIDE, xo, xw, GY, z0, 0.0)
    _wide(B, "sleeve", TROUGH_BOT + HIDE, xo, xb, NGY, z0, 0.0)
    # A ground portal back to back with this one reaches wall_t into the deck shed, and its wing wall's road face lies in the deck's
    # inner wall. This strip stands HIDE in front of both.
    B.rect("cover", (xw - HIDE, 0, 0), GZ, GY, -s["wall_t"] - 2 * HIDE, 0.0, TROUGH_TOP, zs(s, xw), NGX, "wall")
    return B, s


def build_joint_box(cls):
    """A plain box that closes the hollow under the earth wedge where a ground shed runs onto a deck: from the inner wall to the wedge's
    toe, wall_t thick. Origin: the middle of the box in x and z, y = 0 at the shed line. The same mesh serves both sides."""
    s = section(cls)
    B = Builder(deck_name(cls, "JointBox"))
    hw, hz = (s["x_bskirt"] - s["xw"]) / 2.0, s["wall_t"] / 2.0
    y0, y1 = BOX_BOT, -SS.SKIRT
    up = (0.0, (y1 - y0) / U_T, 0.0)    # one 2 m texture strip covers the height
    for z, out in ((hz, GZ), (-hz, NGZ)):
        B.rect("box", (0, y0, z), GX, up, -hw, hw, 0.0, U_T, out, "conc")
    for x, out in ((hw, GX), (-hw, NGX)):
        B.rect("box", (x, 0, -hz), GY, GZ, y0, y1, 0.0, 2.0 * hz, out, "conc")
    for y, out in ((y1, GY), (y0, NGY)):
        B.rect("box", (0, y, -hz), GX, GZ, -hw, hw, 0.0, 2.0 * hz, out, "conc")
    return B, s


SLEEVE = 1.5  # the portal's shell reaches this far into the shed (covers a skewed or short piece end)
HIDE = 0.01   # a face that runs on into the edge beam stays 1 cm behind the beam face (coplanar faces render black / z-fight)


def _column(B, s, z0, z1, top, part):
    """The column runs OVERLAP into the edge beam. Its inner face (xc1 = xei) would lie in the beam's inner face there, and a
    portal pier's front (z1 = 0) in the end face: both sit HIDE back (the r24 black marks at the pier tops)."""
    xc1 = s["xc1"] - HIDE
    B.rect(part, (xc1, 0, 0), GZ, GY, z0, z1, -SS.SKIRT, top, GX, "wall")
    B.rect(part, (s["xc0"], 0, 0), GZ, GY, z0, z1, -SS.SKIRT, top, NGX, "wall")
    B.rect(part, (0, 0, z0), GX, GY, s["xc0"], xc1, -SS.SKIRT, top, NGZ, "wall")
    B.rect(part, (0, 0, z1), GX, GY, s["xc0"], xc1, -SS.SKIRT, top, GZ, "wall")


def _rib(B, s, z0, z1, top_over, faces, part):
    rib_d = s["rib"][1]
    zs = SS.zsof
    xa, xb = s["xei"], s["xw"] + RIB_INTO_WALL
    prof = [(xa, zs(s, xa) - rib_d), (xb, zs(s, xb) - rib_d), (xb, zs(s, xb) + top_over), (xa, zs(s, xa) + top_over)]
    # the profile in the (x, y) plane at z: s = x, q = y
    if "lo" in faces:
        B.face(part, (0, 0, z0), GX, GY, prof, NGZ, "conc")
    if "hi" in faces:
        B.face(part, (0, 0, z1), GX, GY, prof, GZ, "conc")
    Qr, qr, _up, dn_roof = _roof(s)
    # the rib bottom: along z (s), across the roof (q): an "along" face, its s is z
    B.rect(part, (0, zs(s, 0.0) - rib_d, 0), GZ, Qr, z0, z1, qr(xa), qr(xb), dn_roof, "conc")


def build_frame(cls):
    s = section(cls)
    B = Builder(mesh_name(cls, "Frame"))
    c = s["col"] / 2.0
    _column(B, s, -c, c, CLEAR + OVERLAP, "column")
    w = s["rib"][0] / 2.0
    _rib(B, s, -w, w, OVERLAP, ("lo", "hi"), "rib")
    return B, s


def build_portal(cls, hand):
    """hand 'R': wall at local +x; 'L': mirrored. Local +z = out of the shed; the end plane at z = 0 (the node)."""
    s = section(cls)
    B = Builder(mesh_name(cls, "Portal" + hand), mirror_x=(hand == "L"))
    zt, zs = SS.ztop, SS.zsof
    rib_d = s["rib"][1]
    # pier and lintel, inside the end plane
    _column(B, s, -SS.PIER, -HIDE, CLEAR + OVERLAP, "pier")
    _rib(B, s, -SS.PIER, 0.0, 0.0, ("lo",), "lintel")
    # end faces at z = 0 (normal +z): edge beam, slab, lintel
    xe0, xei, xw, xb = s["xe0"], s["xei"], s["xw"], s["xb"]
    B.face("end", (0, 0, 0), GX, GY, [(xe0, CLEAR), (xei, CLEAR), (xei, zt(s, xei)), (xe0, s["ztop0"])], GZ, "conc")
    B.face("end", (0, 0, 0), GX, GY, [(xei, zs(s, xei) - rib_d), (xw, zs(s, xw) - rib_d), (xw, zt(s, xw)),
                                     (xei, zt(s, xei))], GZ, "conc")
    # the wing wall: out of the end plane on the wall side, retaining the backfill (r22 End module)
    wt = s["wall_t"]
    zw_top = zt(s, xw) + SS.COPE
    wing = [(xw, -SS.SKIRT), (s["x_wtoe"], -SS.SKIRT), (xb, s["zb"] + SS.COPE), (xw, zw_top)]
    B.face("wing", (0, 0, wt), GX, GY, wing, GZ, "wall")
    B.face("wing", (0, 0, 0), GX, GY, [(xw, zt(s, xw)), (xb, s["zb"]), (xb, s["zb"] + SS.COPE), (xw, zw_top)], NGZ, "conc")
    B.face("wing", (0, 0, 0), GX, GY, [(xb, s["zb"]), (s["x_bskirt"], -SS.SKIRT), (s["x_wtoe"], -SS.SKIRT),
                                      (xb, s["zb"] + SS.COPE)], NGZ, "conc")
    Qr, qr, up_roof, _dn = _roof(s)
    B.rect("wing", (0, zt(s, 0.0) + SS.COPE, 0), GZ, Qr, 0.0, wt, qr(xw), qr(xb), up_roof, "conc")
    Qb = (s["bcos"], -s["bsin"], 0.0)
    B.rect("wing", (xb, s["zb"] + SS.COPE, 0), GZ, Qb, 0.0, wt, 0.0, (s["zb"] + SS.COPE + SS.SKIRT) / s["bsin"],
           (s["bsin"], s["bcos"], 0.0), "conc")
    B.rect("wing", (xw, 0, 0), GZ, GY, 0.0, wt, -SS.SKIRT, zw_top, NGX, "wall")
    # the sleeve (r24, the owner's s06 slit): the portal stands upright on the bezier end tangent, but the piece ends where the
    # edge geometry ends, which can sit skewed or a little short at a curve end or a busy node. A thin shell SLEEVE into the shed,
    # HIDE behind the piece's own faces, closes that gap: back wall, roof top, wedge and fascia. Where the piece is there, the
    # piece's faces cover it.
    z0 = -SLEEVE
    B.rect("sleeve", (xw + HIDE, 0, 0), GZ, GY, z0, 0.0, -SS.SKIRT, zs(s, xw), NGX, "wall")
    B.rect("sleeve", (0, zt(s, 0.0) - HIDE, 0), GZ, Qr, z0, 0.0, qr(xe0), qr(xb), up_roof, "earth")
    B.rect("sleeve", (xb - s["bsin"] * HIDE, s["zb"] - s["bcos"] * HIDE, 0), GZ, Qb, z0, 0.0, 0.0,
           (s["zb"] + SS.SKIRT) / s["bsin"], (s["bsin"], s["bcos"], 0.0), "earth")
    B.rect("sleeve", (xe0 + HIDE, s["ztop0"], 0), GZ, NGY, z0, 0.0, 0.0, s["edge_h"], NGX, "drip")
    # the parapet's open end at z = 0 lies inside the pier (xp0..xp1 within xc0..xc1): no cap needed
    return B, s


def finish(B):
    obj = PF.geo_object(B.G)
    PF.finish_object(obj, 40.0)
    return obj


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def tiling_check(obj):
    """The piece's v must be linear in game z at exactly 1/8 per m on every along edge, and no v below 0 (BatchMeshHelpers.cs:
    716-761 sums |dv| / |dz| over the material). No face may lie across z (an end cap would bend the ratio)."""
    me = obj.data
    uv = me.uv_layers.active.data
    co = np.array([v.co[:] for v in me.vertices])
    g = bl_to_game(co)
    num = den = 0.0
    worst = 0.0
    for p in me.polygons:
        li = list(p.loop_indices)
        vi = list(p.vertices)
        for k in range(len(li)):
            a, b = k, (k + 1) % len(li)
            dv = abs(uv[li[a]].uv.y - uv[li[b]].uv.y)
            dz = abs(g[vi[a], 2] - g[vi[b], 2])
            num += dv
            den += dz
            if dz > 1e-4:
                worst = max(worst, abs(dv / dz - 1.0 / V_T))
            elif dv > 1e-5:
                raise RuntimeError(f"{obj.name}: an across edge carries dv {dv:.4f} (a face lies across z)")
        if min(uv[i].uv.y for i in li) < -1e-6:
            raise RuntimeError(f"{obj.name}: v below 0 (that face would drop out of the tiling)")
    ratio = num / den
    if abs(ratio - 1.0 / V_T) > 1e-4 or worst > 1e-3:
        raise RuntimeError(f"{obj.name}: tiling ratio {ratio:.5f} (worst edge off by {worst:.5f}), want {1.0 / V_T}")
    zr = (float(g[:, 2].min()), float(g[:, 2].max()))
    if abs(zr[0] + HALF_L) > 1e-4 or abs(zr[1] - HALF_L) > 1e-4:
        raise RuntimeError(f"{obj.name}: z range {zr}, want +-{HALF_L}")
    return round(ratio, 5)


def game_bounds(obj):
    g = bl_to_game(np.array([v.co[:] for v in obj.data.vertices]))
    return {k: [round(float(g[:, i].min()), 2), round(float(g[:, i].max()), 2)] for i, k in enumerate("xyz")}


def roof_profile(s, n=6):
    """The roof top across the piece, valley first (SnowShedRules.Classes Roof): n points from 0.1 m inside each roof edge."""
    xa, xb = s["xe0"] + 0.1, s["xb"] - 0.1
    return [[round(xa + (xb - xa) * i / (n - 1), 3), round(SS.ztop(s, xa + (xb - xa) * i / (n - 1)), 3)] for i in range(n)]


# --------------------------------------------------------------------------------------
# Texture: four strips
# --------------------------------------------------------------------------------------

def _strip_resample(arrs, out_h, out_w):
    stack = np.concatenate([a if a.ndim == 3 else a[..., None] for a in arrs], axis=2)
    r = SS._resample(stack, out_h, out_w)
    out, i = [], 0
    for a in arrs:
        c = 3 if a.ndim == 3 else 1
        out.append(r[..., i:i + c] if c == 3 else r[..., i])
        i += c
    return out


def concrete_strip(tex_root):
    rgb, sm, nu, nv = SS.concrete_swatch(tex_root)          # rows q (2 m), cols s (2 m), 240 px/m
    mean = rgb.reshape(-1, 3).mean(axis=0)
    rgb = mean + (rgb - mean) * CONC_CALM                    # one calm tone (r24): the scan's swing halved
    rgb = rgb * (np.asarray(CONC_SRGB, np.float32) / mean)    # and its mean on the palette value
    sm = np.broadcast_to(np.asarray(sm, np.float32), nu.shape).copy()
    arrs = [np.tile(a, (1, 4, 1) if a.ndim == 3 else (1, 4)) for a in (rgb, sm, nu, nv)]    # s over 8 m
    arrs = [np.swapaxes(a, 0, 1) for a in arrs]                                          # rows s, cols q
    rgb, sm, nu_s, nv_q = _strip_resample(arrs, int(V_T * V_PPM), int(U_T * U_PPM))
    return rgb, sm, nv_q, nu_s                               # u = q now: nu <- the q slope, nv <- the s slope


def earth_strip(tex_root):
    """Procedural grass over earth (r24 art pass 3, owner: "match, and make it less uniform"). The vanilla terrain next to the shed
    has the same mean but reads mottled: olive-brown and darker green patches, grain. Here, at two scales inside the 4 x 8 m period:
    mottles 0.4-1.2 m (value) and patches 1.0-3.0 m (soft dark and dry areas, hue drift 0.6-2.5 m), over grain 6-25 cm. No per-cell
    phase scatter: a random phase per cell put a hard seam at every cell edge, a patchwork of bars at the game camera (p4 first try).
    The normal is weak (k 0.8): a strong grain normal drew thin lines along the roof at a grazing angle (p3-s08)."""
    H, W = int(V_T * V_PPM), int(EARTH_UT * EARTH_PPM)
    grain = PF.periodic_field(H, W, EARTH_UT, V_T, 0.06, 0.25, 0.6, SEED + 11)
    mottle = PF.periodic_field(H, W, EARTH_UT, V_T, 0.4, 1.2, 1.0, SEED + 12)
    patch = PF.periodic_field(H, W, EARTH_UT, V_T, 1.0, 3.0, 1.2, SEED + 13)
    hue = PF.periodic_field(H, W, EARTH_UT, V_T, 0.6, 2.5, 1.0, SEED + 14)
    # broad ramps, no thresholds: a thresholded patch made one standout blob per period, and a blob repeats visibly every 4 x 8 m
    # and the period-scale fields stay faint: the eye locks onto a repeat by its biggest shapes, so the mid-scale mottle carries more
    dry = (0.15 + 0.22 * SS._smooth(hue, -0.6, 0.8) + 0.12 * SS._smooth(patch, -0.2, 0.9))[..., None]
    # the mid-scale mottle is kept soft too: at 0.2 dark + 0.10 value it read as a faint repeating print on the shaded berm (p6x-s08)
    dark = (0.25 * SS._smooth(-patch, -0.2, 0.9) + 0.1 * SS._smooth(-mottle, 0.0, 0.8))[..., None]
    base = np.asarray(EARTH_SRGB, np.float32)
    rgb = base * (1 - dry) + np.asarray(EARTH_DRY_SRGB, np.float32) * dry
    rgb = rgb * (1 - dark) + np.asarray(EARTH_DARK_SRGB, np.float32) * dark
    rgb = rgb * (1.0 + 0.07 * mottle + 0.08 * grain)[..., None]
    rgb = rgb * (base / rgb.reshape(-1, 3).mean(axis=0))      # keep the mean on the terrain value
    h = 0.75 * grain + 0.25 * mottle
    du = 0.5 * (np.roll(h, -1, 1) - np.roll(h, 1, 1))
    dv = 0.5 * (np.roll(h, -1, 0) - np.roll(h, 1, 0))
    k = 0.8
    return (rgb.astype(np.float32), (EARTH_SMOOTH + 0.03 * grain).astype(np.float32),
            np.clip(-k * du, -0.3, 0.3).astype(np.float32), np.clip(-k * dv, -0.3, 0.3).astype(np.float32))


def _padu(arr, band, pad=PAD):
    pw = ((0, 0), (pad, pad)) + (((0, 0),) if arr.ndim == 3 else ())
    return np.pad(arr, pw, mode="edge" if band else "wrap")


def paint_sheet(tex_root):
    C = PF.Canvas(A)
    C.put((0, 0, A, A), np.asarray(CONC_SRGB, np.float32), SS.CONC_SMOOTH, ctl_r=0.0, ctl_g=0.0)
    rgb, sm, nu, nv = concrete_strip(tex_root)
    H, W = rgb.shape[:2]
    Q_ = (np.arange(W) + 0.5) / U_PPM                      # q (m) along a row
    # foot band: road spray darkens the lower 1.7 m, a ragged top edge that varies along the edge
    rag = PF.periodic_field(H, 1, 1.0, V_T, 0.3, 1.5, 0.8, SEED + 4)[:, 0]
    fade = 1.0 - SS._smooth(Q_[None, :] + 0.15 * rag[:, None], 0.15, 1.7)
    foot = rgb * (1.0 - FOOT_DARK * fade)[..., None]
    foot = foot * (1.0 - 0.4 * fade[..., None] + 0.4 * fade[..., None] * np.asarray(SS.FOOT_TINT, np.float32))
    # drip band: a few soft streaks under the valley roof edge (q = depth under the edge)
    st = PF.periodic_field(H, 1, 1.0, V_T, 0.25, 0.8, 0.6, SEED + 5)[:, 0]   # 2 m period cells at 240 px/m in r22: here 8 m at 128
    ln = PF.periodic_field(H, 1, 1.0, V_T, 0.2, 1.2, 0.8, SEED + 6)[:, 0]
    streak = SS._smooth(st, 0.1, 0.8)[:, None]
    length = (0.5 + 0.9 * (0.5 + 0.5 * ln))[:, None]
    drip = streak * (1.0 - SS._smooth(Q_[None, :] / length, 0.3, 1.0))
    top = 1.0 - SS._smooth(Q_[None, :], 0.0, 0.35)
    dk = np.clip(DRIP_DARK * drip + 0.04 * top, 0.0, 0.2)
    drip_rgb = rgb * (1.0 - dk)[..., None]
    ert = earth_strip(tex_root)
    for reg, (r, s_, u_, v_), band in (("conc", (rgb, sm, nu, nv), False), ("foot", (foot, sm, nu, nv), True),
                                       ("drip", (drip_rgb, sm - 0.04 * dk, nu, nv), True), ("earth", ert, False)):
        p = pad_of(reg)
        C.put((STRIPS[reg], 0, STRIP, A), _padu(r, band, p), _padu(s_, band, p), nu=_padu(u_, band, p), nv=_padu(v_, band, p),
              ctl_r=0.0, ctl_g=0.0)
    return C.maps()


# --------------------------------------------------------------------------------------
# Previews: the piece deformed along a path as the game maps it onto the edge beziers
# --------------------------------------------------------------------------------------

class Path:
    """A road center line in Blender world: heading turns at curvature k (1/m, + = left), z rises at `grade`. d = 0..L,
    the middle at the origin."""

    def __init__(self, L, k=0.0, grade=0.0, step=0.5, span=None):
        n = int(round(L / step)) + 1
        d = np.linspace(0.0, L, n)
        half = L / 2 if span is None else span / 2
        th = math.pi / 2 + k * np.clip(d - L / 2, -half, half)   # curved over the span, straight leads
        x = np.concatenate([[0.0], np.cumsum((np.cos(th[1:]) + np.cos(th[:-1])) / 2 * np.diff(d))])
        y = np.concatenate([[0.0], np.cumsum((np.sin(th[1:]) + np.sin(th[:-1])) / 2 * np.diff(d))])
        mid = n // 2
        self.d, self.th, self.L = d, th, L
        self.x, self.y = x - x[mid], y - y[mid]
        self.z = grade * (d - L / 2)

    def at(self, d):
        d = np.clip(np.asarray(d, float), 0.0, self.L)
        x, y, z = (np.interp(d, self.d, a) for a in (self.x, self.y, self.z))
        th = np.interp(d, self.d, self.th)
        T = np.stack([np.cos(th), np.sin(th), np.zeros_like(th)], axis=-1)
        R = np.stack([np.sin(th), -np.cos(th), np.zeros_like(th)], axis=-1)       # right of the heading = T x Z
        return np.stack([x, y, z], axis=-1), T, R

    def project(self, pts, chunk=4096):
        """(n, 2) plan points -> (d, across): the nearest center-line sample; past the ends along the end tangent."""
        P = np.stack([self.x, self.y], axis=1)
        out_d = np.empty(len(pts))
        out_a = np.empty(len(pts))
        for i in range(0, len(pts), chunk):
            q = pts[i:i + chunk]
            j = np.argmin(((q[:, None, :] - P[None, :, :]) ** 2).sum(-1), axis=1)
            base, T, R = self.at(self.d[j])
            rel = q - base[:, :2]
            out_d[i:i + chunk] = self.d[j] + (rel * T[:, :2]).sum(1) * ((j == 0) | (j == len(P) - 1))
            out_a[i:i + chunk] = (rel * R[:, :2]).sum(1)
        return out_d, out_a


def mesh_arrays(obj):
    me = obj.data
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    polys = [tuple(p.vertices) for p in me.polygons]
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    lv = np.empty(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", lv)
    return bl_to_game(co.reshape(-1, 3)), polys, uv.reshape(-1, 2), lv


def new_mesh(rig, name, verts, polys, mat, uv=None, smooth=True):
    me = rig.track_data(bpy.data.meshes, bpy.data.meshes.new(name))
    me.from_pydata([tuple(v) for v in verts], [], polys)
    me.update()
    if uv is not None:
        lay = me.uv_layers.new(name="UVMap")
        lay.data.foreach_set("uv", uv.reshape(-1))
    for p in me.polygons:
        p.use_smooth = smooth
    if smooth:
        # the source meshes carry sharp edges (shade_by_angle 40 deg); a fresh mesh without them smooths across the 90 deg
        # and back-to-back edges and renders black slivers (the r24 portal-top marks were this, not the art)
        me.set_sharp_from_angle(angle=math.radians(40.0))
    o = rig.track(bpy.data.objects.new(name, me))
    bpy.context.collection.objects.link(o)
    me.materials.append(mat)
    return o


def place_piece(rig, arrays, path, d0, d1, mat, name):
    """The piece stretched over the edge d0..d1 (piece z -> the edge parameter, BatchMeshHelpers.cs:656-662). v by the
    distance along the edge, as the tiling sets it."""
    g, polys, uv, lv = arrays
    t = (g[:, 2] + HALF_L) / (2 * HALF_L)
    d = d0 + t * (d1 - d0)
    P, T, R = path.at(d)
    W = P + g[:, 0:1] * R + g[:, 1:2] * np.array([0.0, 0.0, 1.0])
    uv2 = uv.copy()
    uv2[:, 1] = d[lv] / V_T
    return new_mesh(rig, name, W, polys, mat, uv2)


def place_rigid(rig, arrays, P, F, mat, name):
    """A static object at P, local +z along F (horizontal unit), local +x = right of F, upright."""
    g, polys, uv, _lv = arrays
    F = np.asarray(F, float)
    R = np.array([F[1], -F[0], 0.0])
    W = np.asarray(P, float) + g[:, 0:1] * R + g[:, 1:2] * np.array([0.0, 0.0, 1.0]) + g[:, 2:3] * F
    return new_mesh(rig, name, W, polys, mat, uv)


def ribbon(rig, path, d0, d1, x0, x1, dz, mat, name, step=2.0, thick=0.0):
    """A strip from across x0 to x1 at dz over the path (plus its two sides when thick > 0)."""
    n = max(2, int(math.ceil((d1 - d0) / step)) + 1)
    d = np.linspace(d0, d1, n)
    P, T, R = path.at(d)
    Z = np.array([0.0, 0.0, 1.0])
    rows = [P + x0 * R + dz * Z, P + x1 * R + dz * Z]
    if thick > 0.0:
        rows = [P + x0 * R + (dz - thick) * Z] + rows + [P + x1 * R + (dz - thick) * Z]
    verts = np.concatenate(rows)
    polys = []
    for r in range(len(rows) - 1):
        for i in range(n - 1):
            a, b = r * n + i, r * n + i + 1
            polys.append((a, b, b + n, a + n))
    return new_mesh(rig, name, verts, polys, mat, smooth=False)


def box_at(rig, path, d, across, size, z, mat, name):
    """size = (across, along, up) box standing on the path at d."""
    P, T, R = path.at(np.array([d]))
    hx, hy = size[0] / 2, size[1] / 2
    loc = [(x, y, zz) for x in (-hx, hx) for y in (-hy, hy) for zz in (0.0, size[2])]
    W = [P[0] + (across + x) * R[0] + y * T[0] + np.array([0, 0, z + zz]) for x, y, zz in loc]
    fs = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    o = new_mesh(rig, name, W, fs, mat, smooth=False)
    me = o.data
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    return o


HOSTS = {
    # name: (width, kind)
    "SmallRoad": (16.0, "road"), "MediumRoad": (24.0, "road"), "DoubleTrack": (12.0, "track2"), "SingleTrack": (8.0, "track1"),
    "Path": (3.0, "path"),
}

SCENES = {
    # name: class, host, path (L of the shed chain is 3 edges), curvature, grade, edge length
    "straight": dict(cls="16", host="SmallRoad", k=0.0, grade=0.0, edge=48.0),
    "curve": dict(cls="16", host="DoubleTrack", k=1.0 / 90.0, grade=0.0, edge=40.0),
    "grade": dict(cls="16", host="SmallRoad", k=0.0, grade=0.08, edge=48.0),
    "class08": dict(cls="08", host="SingleTrack", k=0.0, grade=0.0, edge=40.0),
    "class24": dict(cls="24", host="MediumRoad", k=0.0, grade=0.0, edge=48.0),
    "flat": dict(cls="16", host="SmallRoad", k=0.0, grade=0.0, edge=48.0, flat=True, season="summer"),
}


def build_host(rig, path, host, mats):
    w, kind = HOSTS[host]
    L = path.L
    hw = w / 2.0
    if kind == "road":
        side = 5.0 if w <= 16 else 5.0
        ribbon(rig, path, 0, L, -(hw - side), hw - side, -0.02, mats["asphalt"], "h_asph")
        for sg in (-1, 1):
            ribbon(rig, path, 0, L, sg * (hw - side), sg * hw, 0.15, mats["walk"], f"h_walk{sg}", thick=0.4)
            ribbon(rig, path, 0, L, sg * (hw - side - 0.35), sg * (hw - side - 0.2), 0.0, mats["paint"], f"h_edge{sg}")
        d = 1.0
        while d < L - 3:
            ribbon(rig, path, d, d + 3.0, -0.08, 0.08, 0.0, mats["paint"], f"h_dash{int(d)}", step=3.0)
            d += 9.0
    elif kind.startswith("track"):
        n = 2 if kind == "track2" else 1
        ribbon(rig, path, 0, L, -hw + 0.5, hw - 0.5, 0.0, mats["ballast"], "h_ballast", thick=0.5)
        centers = (-2.25, 2.25) if n == 2 else (0.0,)
        for ci, c in enumerate(centers):
            for r in (-0.75, 0.75):
                ribbon(rig, path, 0, L, c + r - 0.04, c + r + 0.04, 0.32, mats["rail"], f"h_rail{ci}{r}", thick=0.15)
            ribbon(rig, path, 0, L, c - 0.02, c + 0.02, 6.0, mats["wire"], f"h_wire{ci}", thick=0.03)
        d = 4.0
        pole_x = hw - 0.9 if n == 2 else hw - 0.6
        while d < L:
            box_at(rig, path, d, -pole_x, (0.3, 0.3, 6.5), 0.0, mats["pole"], f"h_pole{int(d)}")
            box_at(rig, path, d, -pole_x * 0.5 + (0.0 if n == 2 else -0.15), (pole_x, 0.15, 0.15), 6.2, mats["pole"],
                   f"h_arm{int(d)}")
            d += 45.0
    else:
        ribbon(rig, path, 0, L, -hw, hw, 0.05, mats["walk"], "h_path", thick=0.2)


def build_terrain(rig, path, s, half_len, d_mid, mat, host_w, margin=95.0, step=1.25, flat=False):
    x0, x1 = path.x.min() - margin, path.x.max() + margin
    y0, y1 = path.y.min() - margin, path.y.max() + margin
    gx = np.arange(x0, x1 + 1e-6, step)
    gy = np.arange(y0, y1 + 1e-6, step)
    X, Y = np.meshgrid(gx, gy)
    pts = np.stack([X.ravel(), Y.ravel()], axis=1)
    d, a = path.project(pts)
    zc = np.interp(np.clip(d, 0, path.L), path.d, path.z)
    ss = dict(s)
    ss["road"] = max(host_w, 4.0)
    if flat:
        z = np.zeros(len(a))
    else:
        z = np.array([SS.terrain_z(ss, float(ai), float(di - d_mid), half_len, s["wall_t"]) for ai, di in zip(a, d)])
    far = np.clip((np.abs(a) - 12.0) / 20.0, 0.0, 1.0)
    z += 0.35 * np.array([SS._noise2(float(p[0]), float(p[1]), 3) for p in pts]) * far
    W = np.stack([pts[:, 0], pts[:, 1], zc + z - 0.04], axis=1)
    nx = len(gx)
    polys = [(j * nx + i, j * nx + i + 1, (j + 1) * nx + i + 1, (j + 1) * nx + i)
             for j in range(len(gy) - 1) for i in range(nx - 1)]
    return new_mesh(rig, "ctx_terrain", W, polys, mat)


def roof_strip(rig, path, d0, d1, s, mat, thick=0.25, step=2.0, close_start=False, close_end=False):
    """Our roof snow strip (SnowShedRules.LayStrip): the roof profile raised by the thickness, 2 cm at the two edges and on the
    end row at a real end (closeStart / closeEnd)."""
    prof = roof_profile(s)
    n = max(2, int(math.ceil((d1 - d0) / step)) + 1)
    d = np.linspace(d0, d1, n)
    P, T, R = path.at(d)
    cols = len(prof)
    verts = []
    for i in range(n):
        for k, (x, y) in enumerate(prof):
            e = k == 0 or k == cols - 1 or (close_start and i == 0) or (close_end and i == n - 1)
            verts.append(P[i] + x * R[i] + np.array([0, 0, y + (0.02 if e else thick)]))
    polys = [(i * cols + k, i * cols + k + 1, (i + 1) * cols + k + 1, (i + 1) * cols + k)
             for i in range(n - 1) for k in range(cols - 1)]
    return new_mesh(rig, "ctx_roofsnow", verts, polys, mat)


def render_scene(name, spec, built, tex_dir, out_dir, samples, shots_only=None):
    import cs2_preview as P
    cls = spec["cls"]
    s = section(cls)
    edge = spec["edge"]
    n_edges = 3
    shed_len = n_edges * edge
    lead = 80.0
    path = Path(shed_len + 2 * lead, k=spec["k"], grade=spec["grade"], span=shed_len)
    d_s, d_e = lead, lead + shed_len
    d_mid = path.L / 2
    bpy.ops.mesh.primitive_plane_add(size=0.01, location=(0, 0, -500))
    anchor = bpy.context.active_object
    rig = P._Rig(anchor, samples)
    anchor.hide_render = True
    saved_rot = P.SKY_ROTATION_DEG
    P.SKY_ROTATION_DEG = -40.0
    written = []
    try:
        cam = P._make_camera(rig)
        P._make_world(rig, **P.NOON)
        mat = P._pbr_material(rig, tex_dir, mesh_name("16", "Piece"), None, mat_name="ShedB_ctx")
        summer = spec.get("season") == "summer"
        if not summer:
            SS.add_engine_snow(mat)
        arrays = {k: mesh_arrays(built[(cls, k)]) for k in ("Piece", "Frame", "PortalR", "PortalL")}
        for i in range(n_edges):
            place_piece(rig, arrays["Piece"], path, d_s + i * edge, d_s + (i + 1) * edge, mat, f"ctx_piece{i}")
        d = d_s + FRAME_SPACING / 2
        while d < d_e - SS.PIER - 0.5:
            Pp, T, R = path.at(np.array([d]))
            if d > d_s + SS.PIER + 0.5:
                place_rigid(rig, arrays["Frame"], Pp[0], T[0], mat, f"ctx_frame{int(d)}")
            d += FRAME_SPACING
        for at_end in (False, True):
            dd = d_e if at_end else d_s
            Pp, T, R = path.at(np.array([dd]))
            out = T[0] if at_end else -T[0]
            right = at_end   # PortalWallRight(atEdgeEnd, inverted = false)
            place_rigid(rig, arrays["PortalR" if right else "PortalL"], Pp[0], out, mat, f"ctx_portal{int(at_end)}")
        if summer:
            tmat = SS.noise_material(rig, "ctx_grass", (0.36, 0.40, 0.24), 0.08, var=0.12, bump=0.2)
        else:
            tmat = SS.noise_material(rig, "ctx_snow", (0.90, 0.92, 0.95), 0.45, var=0.03, bump=0.25, rough=0.75)
        host_w = HOSTS[spec["host"]][0]
        build_terrain(rig, path, s, shed_len / 2, d_mid, tmat, host_w, flat=spec.get("flat", False))
        mats = {"asphalt": SS.flat_material(rig, "ctx_asph", (0.17, 0.17, 0.18), 0.9),
                "walk": SS.flat_material(rig, "ctx_walk", (0.55, 0.55, 0.53), 0.85),
                "paint": SS.flat_material(rig, "ctx_paint", (0.85, 0.85, 0.82), 0.6),
                "ballast": SS.noise_material(rig, "ctx_ballast", (0.40, 0.38, 0.35), 3.0, var=0.15, bump=0.4),
                "rail": SS.flat_material(rig, "ctx_rail", (0.30, 0.28, 0.27), 0.4),
                "wire": SS.flat_material(rig, "ctx_wire", (0.15, 0.15, 0.15), 0.5),
                "pole": SS.flat_material(rig, "ctx_pole", (0.45, 0.46, 0.47), 0.6)}
        build_host(rig, path, spec["host"], mats)
        snow = SS.noise_material(rig, "ctx_roofsnow", (0.88, 0.91, 0.95), 0.9, var=0.04, bump=0.3, rough=0.7)
        for i in range(0 if summer else n_edges):
            roof_strip(rig, path, d_s + i * edge, d_s + (i + 1) * edge, s, snow, close_start=(i == 0), close_end=(i == n_edges - 1))
        kind = HOSTS[spec["host"]][1]
        if kind == "road":
            lane = 1.5 if host_w <= 16 else 3.5
            box_at(rig, path, d_mid + 4, -lane, (2.5, 10.0, 3.9), 0.0,
                   SS.flat_material(rig, "ctx_tr", (0.78, 0.78, 0.76), 0.5), "ctx_truck")
            box_at(rig, path, d_mid - 18, lane, (1.8, 4.4, 1.45), 0.0,
                   SS.flat_material(rig, "ctx_car", (0.55, 0.08, 0.07), 0.4), "ctx_car")
            box_at(rig, path, d_e + 25, lane, (1.8, 4.4, 1.45), 0.0,
                   SS.flat_material(rig, "ctx_car2", (0.12, 0.20, 0.40), 0.4), "ctx_car2")
            box_at(rig, path, d_mid - 6, host_w / 2 - 1.5, (0.5, 0.35, 1.8), 0.15,
                   SS.flat_material(rig, "ctx_pp", (0.12, 0.14, 0.24)), "ctx_person")
        elif kind.startswith("track"):
            c = 2.25 if kind == "track2" else 0.0
            box_at(rig, path, d_mid - 10, -c, (3.0, 26.0, 4.3), 0.35,
                   SS.flat_material(rig, "ctx_train", (0.70, 0.12, 0.10), 0.45), "ctx_train")
        res = (1280, 720)
        rig.scene.render.resolution_x, rig.scene.render.resolution_y = res
        Pm, Tm, Rm = path.at(np.array([d_mid]))
        Pm, Tm, Rm = Pm[0], Tm[0], Rm[0]
        Zv = np.array([0.0, 0.0, 1.0])
        top = SS.ztop(s, 0.0)
        tgt = Pm + Zv * (top * 0.55)

        def shot(tag, target, direction, dist, fov=45.0):
            if shots_only and tag not in shots_only:
                return
            cam.data.lens = 12.0 / math.tan(math.radians(fov) / 2.0)
            P._aim(cam, tuple(target), tuple(direction), dist)
            p = os.path.join(out_dir, f"ShedB_{name}_{tag}.png")
            written.append(P._render(rig, p, engine=os.environ.get("SHED_ENGINE", "EEVEE")))

        def eye(tag, at, look, fov=60.0):
            if shots_only and tag not in shots_only:
                return
            cam.data.lens = 12.0 / math.tan(math.radians(fov) / 2.0)
            cam.location = V(tuple(at))
            cam.rotation_euler = (V(tuple(look)) - cam.location).to_track_quat("-Z", "Y").to_euler()
            p = os.path.join(out_dir, f"ShedB_{name}_{tag}.png")
            written.append(P._render(rig, p, engine=os.environ.get("SHED_ENGINE", "EEVEE")))

        Ps, Ts, Rs = (a[0] for a in path.at(np.array([d_s])))
        Pe, Te, Re = (a[0] for a in path.at(np.array([d_e])))
        sides = {"valley": -Rm * 0.95 - Tm * 0.30 + Zv * 0.45, "uphill": Rm * 0.75 + Tm * 0.25 + Zv * 0.62}
        if name in ("straight", "curve", "grade"):
            for side, dv in sides.items():
                shot(f"{side}_near", tgt, dv, 38.0, fov=55.0)
                shot(f"{side}_far", tgt, dv, 130.0)
            for tag, Pp, Tp, sg in (("endA", Ps, Ts, -1.0), ("endB", Pe, Te, 1.0)):
                dv = Tp * sg * 0.85 - Rm * 0.45 + Zv * 0.22
                shot(f"{tag}_near", Pp + Zv * 4.0, dv, 30.0, fov=55.0)
                shot(f"{tag}_far", Pp + Zv * 4.0, Tp * sg * 0.8 - Rm * 0.5 + Zv * 0.45, 120.0)
        if name == "straight":
            lane = 1.5
            drv = Ps - Ts * 25.0 + lane * Rs + Zv * 1.6
            eye("driver", drv, Ps + Ts * 30.0 + Zv * 3.0)
            inside = Pm - Rm * 5.5 + Zv * 1.7 - Tm * 10.0
            eye("inside_frames", inside, Pm + Tm * 12.0 - Rm * 7.0 + Zv * 5.0, fov=70.0)
            shot("roof_close", Pm + Rm * 2.0 + Zv * top, Rm * 0.2 - Tm * 0.5 + Zv * 0.85, 26.0, fov=50.0)
            shot("game_150m", Pm + Zv * 2.0, -Rm * 0.55 - Tm * 0.60 + Zv * 0.78, 150.0)
        if name == "flat":
            for side, dv in sides.items():
                shot(f"{side}_near", tgt, dv, 45.0, fov=55.0)
            shot("endA_near", Ps + Zv * 4.0, -Ts * 0.85 - Rm * 0.45 + Zv * 0.22, 30.0, fov=55.0)
            # high enough to see the roof: it falls away from a wall-side camera (r24-05 read as columns without a roof at Zv 0.30)
            shot("endB_near", Pe + Zv * 4.0, Te * 0.85 + Rm * 0.55 + Zv * 0.75, 34.0, fov=55.0)
            shot("game_150m", Pm + Zv * 2.0, -Rm * 0.55 - Tm * 0.60 + Zv * 0.78, 150.0)
        if name.startswith("class"):
            shot("valley_near", tgt, sides["valley"], 34.0, fov=55.0)
            shot("endB_near", Pe + Zv * 4.0, Te * 0.85 - Rm * 0.45 + Zv * 0.22, 26.0, fov=55.0)
            shot("game_150m", Pm + Zv * 2.0, -Rm * 0.55 - Tm * 0.60 + Zv * 0.78, 150.0)
    finally:
        P.SKY_ROTATION_DEG = saved_rot
        rig.restore()
        me = anchor.data
        bpy.data.objects.remove(anchor, do_unlink=True)
        bpy.data.meshes.remove(me)
    return written


# --------------------------------------------------------------------------------------
# Main
# --------------------------------------------------------------------------------------

def parse_args(argv):
    ap = argparse.ArgumentParser(prog="snow_shed_net.py")
    ap.add_argument("--out", help="scratch folder (needed without --deck)")
    ap.add_argument("--deck", action="store_true", help="build and export only the bridge deck pieces, portals and joint boxes; needs --export")
    ap.add_argument("--tex-root", default=os.path.join(HERE, "..", "textures"))
    ap.add_argument("--previews")
    ap.add_argument("--samples", type=int, default=32)
    ap.add_argument("--only-scene", nargs="*")
    ap.add_argument("--only-shot", nargs="*")
    ap.add_argument("--letter", default=None, help="export round: the family's new generation letter (default: as shipped)")
    ap.add_argument("--lods", default="off", choices=("off", "v1"),
                    help="v1: the LOD policy chain of the pieces (LOD_SEG rebuilds); off = the shipped output byte for byte")
    ap.add_argument("--export", help="family folder (assets/import/snowshed/B): one folder per mesh, FBX + settings.json; the four "
                    "maps only in the texture owner's folder, the other 11 share them (one import action, PIPELINE section 5)")
    return ap.parse_args(argv)


def piece_lods(cls, obj, build=None, name=None):
    """The LOD policy chain of a piece (tools/lod-policy.json): the same section rebuilt with coarser lengthwise cuts, not a
    decimation. The UVs are a function of the game position (v = (z + 32) / 8, u on the 2 m across grid), so a rebuild keeps the
    tiling exact (tiling_check runs on every level) and the across profile stays whole; only the curve bending gets coarser."""
    import cs2_asset
    name = name or mesh_name(cls, "Piece")
    t0 = tri_count(obj)
    need = cs2_asset.lod_policy_levels(t0)
    if not need:
        return []
    lods = []
    for k, seg in enumerate(LOD_SEG[:max(need)], start=1):
        B, _s = (build or build_piece)(cls, seg=seg, name=f"{name}_LOD{k}")
        lo = finish(B)
        tiling_check(lo)
        lods.append(lo)
    tris = [t0] + [tri_count(lo) for lo in lods]
    bad = cs2_asset.lod_chain_gate(tris)
    if bad:
        raise RuntimeError(f"{name}: LOD chain breaks the policy gate: {'; '.join(bad)}")
    print(f"[lod-policy] [snow_shed_net] {name}: LOD0 {t0} tris -> " + " / ".join(f"LOD{k} {t}" for k, t in enumerate(tris) if k)
          + f" ({', '.join(f'{100.0 * t / t0:.0f} %' for t in tris[1:])}), cuts {LOD_SEG[:len(lods)]} m")
    return lods


def export_family(fam, built, tex_dir, lods=None):
    """One folder per mesh under `fam`. The owner (SkiSnowShed16PieceB) carries the four maps; every other mesh names them through
    settings.json sharedAssets. The pieces use the NetCompositionMeshLit surface (a net piece), frames and portals the default."""
    import shutil
    import cs2_asset
    fam = os.path.abspath(fam)
    owner = mesh_name(OWNER_CLS, "Piece")
    rows = {}
    for (cls, part), obj in sorted(built.items()):
        name = mesh_name(cls, part)
        cs2_asset.validate_asset_name(name)
        d = os.path.join(fam, name)
        os.makedirs(d, exist_ok=True)
        surface = {"materialTemplate": "NetCompositionMeshLit"} if part == "Piece" else None
        chain = (lods or {}).get((cls, part), [])
        sup = tuple(range(1, len(chain) + 1))
        if name == owner:
            for m in cs2_asset.SHARED_MAPS:
                shutil.copyfile(os.path.join(tex_dir, f"{name}_{m}.png"), os.path.join(d, f"{name}_{m}.png"))
            cs2_asset.write_settings(d, name, supplied_lods=sup, surface=surface)
        else:
            cs2_asset.write_settings(d, name, supplied_lods=sup, shared_from=f"../{owner}/{owner}", surface=surface,
                                     sharer_lods=True)
        cs2_asset.export_fbx(obj, os.path.join(d, f"{name}.fbx"))
        for k, lo in enumerate(chain, start=1):
            cs2_asset.export_fbx(lo, os.path.join(d, f"{name}_LOD{k}.fbx"))
        rows[name] = {"tris": tri_count(obj), "surface": "NetCompositionMeshLit" if surface else "default",
                      "maps": "own" if name == owner else owner}
    pngs = [n for n in os.listdir(os.path.join(fam, owner)) if n.endswith(".png")]
    if len(pngs) != 4:
        raise RuntimeError(f"export: the owner folder holds {len(pngs)} PNGs, not 4")
    return rows


def deck_placeholders(d, name):
    """The four flat import maps: the concrete's color, a flat normal. The game never draws them after surface-retarget."""
    import cs2_asset
    n = DECK_PLACEHOLDER_PX
    flat = {"BaseColor": tuple(CONC_SRGB) + (1.0,), "Normal": (0.5, 0.5, 1.0, 1.0), "MaskMap": (0.0, 1.0, 0.0, SS.CONC_SMOOTH),
            "ControlMask": (0.0, 0.0, 0.0, 0.0)}
    for suffix, rgba in flat.items():
        arr = np.broadcast_to(np.asarray(rgba, np.float32), (n, n, 4)).copy()
        cs2_asset._write_png_raw(os.path.join(d, f"{name}_{suffix}.png"), f"{name}_{suffix}", arr, n, suffix != "BaseColor")


def build_deck_set():
    """{(cls, part): object}, {(cls, part): LOD objects}, {mesh name: report row}: every check of the shipped pieces runs here too."""
    built, lods, report = {}, {}, {}
    for cls in CLASSES:
        s = section(cls)
        for part in DECK_PARTS:
            B, _s = build_deck_piece(cls) if part == "DeckPiece" else build_joint_box(cls) if part == "JointBox" else build_deck_portal(cls, part[-1])
            obj = finish(B)
            name, tris = deck_name(cls, part), tri_count(obj)
            cap = CAPS["Piece"][cls] if part == "DeckPiece" else CAPS.get(part, CAPS["Portal"])
            row = {"class": cls, "part": part, "tris": [tris], "cap": cap, "parts_faces": B.parts, "game_bounds_m": game_bounds(obj)}
            chain = []
            if part == "DeckPiece":
                row["tiling_ratio_per_m"] = tiling_check(obj)
                row["net_width_m"] = width_check(obj, s, deck_width(s))
                chain = piece_lods(cls, obj, build_deck_piece, name)
                row["tris"] += [tri_count(lo) for lo in chain]
            if tris > cap:
                raise RuntimeError(f"{name}: {tris} tris > cap {cap}")
            built[(cls, part)], lods[(cls, part)], report[name] = obj, chain, row
            print(f"[snow_shed_net] {name}: tris {row['tris']} (cap {cap}), bounds {row['game_bounds_m']}")
    return built, lods, report


def export_deck(fam, args=None):
    """--deck --export: one folder per deck mesh with FBX (LODs), settings.json and manifest. One owner holds the placeholder maps."""
    import cs2_asset
    import cs2_validate
    fam = os.path.abspath(fam)
    built, lods, report = build_deck_set()
    owner = deck_name(DECK_OWNER_CLS, "DeckPiece")
    for (cls, part), obj in built.items():
        name = deck_name(cls, part)
        cs2_asset.validate_asset_name(name)
        d = os.path.join(fam, name)
        os.makedirs(d, exist_ok=True)
        chain = lods[(cls, part)]
        if name == owner:
            deck_placeholders(d, name)
        cs2_asset.write_settings(d, name, supplied_lods=tuple(range(1, len(chain) + 1)), sharer_lods=name != owner,
                                 shared_from=None if name == owner else f"../{owner}/{owner}",
                                 surface={"materialTemplate": "NetCompositionMeshLit"} if part == "DeckPiece" else None)
        cs2_asset.export_fbx(obj, os.path.join(d, f"{name}.fbx"))
        for k, lo in enumerate(chain, start=1):
            cs2_asset.export_fbx(lo, os.path.join(d, f"{name}_LOD{k}.fbx"))
        cs2_validate.write_manifest(d, name, {"generator": "assets/blender/snow_shed_net.py", "args": list(args or []),
                                              "maps": f"placeholders ({DECK_PLACEHOLDER_PX} px) of {owner}; the game draws {DECK_SHEET}",
                                              **report[name]})
    return report


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parse_args(argv)
    if args.deck:
        if not args.export:
            raise SystemExit("--deck needs --export <family folder>")
        SS.clear_scene()
        rows = export_deck(args.export, argv)
        print(f"PASS snow_shed_net --deck: {len(rows)} meshes, " + ", ".join(f"{k} {'/'.join(map(str, v['tris']))}" for k, v in rows.items()))
        return
    if not args.out:
        raise SystemExit("--out is needed without --deck")
    if args.letter:
        global LETTER
        LETTER = args.letter
    t0 = time.time()
    SS.clear_scene()
    out = os.path.abspath(args.out)
    tex_dir = os.path.join(out, mesh_name("16", "Piece"))
    SS.write_sheet(tex_dir, mesh_name("16", "Piece"), paint_sheet(os.path.abspath(args.tex_root)))
    built, report, fails, lods = {}, {}, [], {}
    for cls in CLASSES:
        s = section(cls)
        for part, fn in (("Piece", lambda: build_piece(cls)), ("Frame", lambda: build_frame(cls)),
                         ("PortalR", lambda: build_portal(cls, "R")), ("PortalL", lambda: build_portal(cls, "L"))):
            B, _s = fn()
            obj = finish(B)
            tris = tri_count(obj)
            cap = CAPS["Piece"][cls] if part == "Piece" else CAPS["Portal" if part.startswith("Portal") else part]
            row = {"class": cls, "part": part, "tris": tris, "cap": cap, "parts_faces": B.parts,
                   "density_px_m": SS.density(obj), "game_bounds_m": game_bounds(obj)}
            if part == "Piece":
                row["tiling_ratio_per_m"] = tiling_check(obj)
                row["host_width_m"] = s["road"]
                row["net_width_m"] = width_check(obj, s)
                row["clear_m"] = round(min(CLEAR, s["rib_low"]), 2)
                row["roof_deg"] = s["roof"]
                row["roof_profile"] = roof_profile(s)
                row["roof_top_back_m"] = round(s["zb"], 2)
                if args.lods == "v1":
                    lods[(cls, part)] = piece_lods(cls, obj)
                    row["lod_tris"] = [tri_count(lo) for lo in lods[(cls, part)]]
                else:
                    import cs2_asset
                    need = cs2_asset.lod_policy_levels(tris)
                    if need:
                        print(f"[lod-policy] [snow_shed_net] {mesh_name(cls, part)}: LOD0 {tris} tris, band asks "
                              f"LOD{'+LOD'.join(map(str, need))} - NOT built (--lods off)")
            if tris > cap:
                fails.append(f"{mesh_name(cls, part)} {tris} tris > cap {cap}")
            report[mesh_name(cls, part)] = row
            built[(cls, part)] = obj
            print(f"[snow_shed_net] {mesh_name(cls, part)}: {tris} tris (cap {cap}), bounds {row['game_bounds_m']}, "
                  f"px/m {row['density_px_m']}")
    with open(os.path.join(out, "snow_shed_net.manifest.json"), "w", encoding="utf-8") as f:
        json.dump({"generator": "assets/blender/snow_shed_net.py", "letter": LETTER, "clear_m": CLEAR,
                   "texture": f"{A} shared, owner {mesh_name('16', 'Piece')}, strips along v (tiling 1/{V_T} per m)",
                   "frame_spacing_m": FRAME_SPACING, "meshes": report}, f, indent=2)
    if fails:
        raise RuntimeError("caps: " + "; ".join(fails))
    if args.export:
        rows = export_family(args.export, built, tex_dir, lods)
        print(f"[snow_shed_net] export -> {os.path.abspath(args.export)}: " + ", ".join(f"{k} {v['tris']}" for k, v in rows.items()))
    if args.previews:
        pv = os.path.abspath(args.previews)
        os.makedirs(pv, exist_ok=True)
        for name, spec in SCENES.items():
            if args.only_scene and name not in args.only_scene:
                continue
            for p in render_scene(name, spec, built, tex_dir, pv, args.samples, args.only_shot):
                print("[snow_shed_net] render ->", p)
    print(f"PASS snow_shed_net: {len(built)} meshes, " + ", ".join(f"{k} {v['tris']}" for k, v in report.items())
          + f" ({time.time() - t0:.0f} s)")


if __name__ == "__main__":
    main()
