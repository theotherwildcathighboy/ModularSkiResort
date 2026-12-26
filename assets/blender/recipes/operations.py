"""
recipes/operations.py - the two operations buildings of version 1.2: the grooming shed and the snowmaking pump house.

Sources: docs/research/1.2/ASSET-REFS.md (design sheets), docs/research/1.2/OPERATIONS.md (what they do), DECISIONS 1121
(the metal monopitch of the shed, the riser as its own prop) and docs/research/1.2/R267.md (photos, numbers, open points).

What the buildings show and what code adds later
------------------------------------------------
A bought snowcat is the existing SkiGroomerA prop on the apron. Its lit bay lamp is a vanilla gooseneck (LAMP_PROP). A bought
pump is the SkiPumpRiserA prop (assets/blender/pump_riser.py). None of them is in these meshes. The meshes hold only what
stays: doors, bay numbers, capped flanges. The anchors for code are SHED_CAT_ANCHORS, SHED_LAMP_ANCHORS and PUMP_ANCHORS.

Authoring frame: +X = road / cat track (game +Z), Y = lot width, Z up, origin = lot center at grade. On the +X wall u = y,
and a viewer in front of the building has -Y on the left. bpy is imported only inside the builders (bldg_recipes loads
this file without Blender).
"""

import importlib.util
import math
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
_SCRIPTS = os.path.dirname(_HERE)
if _SCRIPTS not in sys.path:
    sys.path.insert(0, _SCRIPTS)
from bldg_recipes import Budget, Recipe  # noqa: E402

R2 = 0.7071068
#: facing quaternions of vanilla props, game local (the prop's +Z looks along the authoring direction)
Q_FACE = {"+X": (0.0, 0.0, 0.0, 1.0), "-X": (0.0, 1.0, 0.0, 0.0),
          "+Y": (0.0, R2, 0.0, R2), "-Y": (0.0, -R2, 0.0, R2)}

# vanilla props (name, GUID). Sizes: assets/blender/subobj_bounds.json
WALL_LIGHT = ("WallLightShortRangeRandom01", "cfc12fde01d9da24b86ddedd657eaae1")
LAMP_PROP = ("WallLight03", "7dc1256672985f840a2e4884a5c4f31a")          # gooseneck barn lamp: the "bought" lamp
YARD_LIGHT = ("LightpoleParkRandom01", "c987b53e24a01e744b4a00ee5b1f8a08")
AC_VENT = ("ACVentWallRandom01", "b99325ff4ff4dfd459734d8f765c2597")
TRASH = ("TrashbinRandom01", "41e3c9ba6e1d6b948a6b1bc3499a5397")
BARREL = ("BarrelRandom01", "fb4247f7a6f75b1478d9dd01ac88ce86")
PALLET = ("PalletRandom01", "152761541f7b0cc49bf30b1e30456653")
DOORMAT = ("DoorMatRandom01", "86b686af97567b84b96323b024c2cd5d")
CABLE_REEL = ("CableReel01", "d957573e1af71534aa71c21216d6d9e8")
FUEL_TANK = ("Tank01", "48b8ca7e3ecc45f44a8d29ab38b57564")
SWITCH_BOX = ("ElectricalBox02", "adb8f5879fe0ae64b886341f8dedd97d")

KIT_INTERNAL = (("jamb_", "sill_"), ("jamb_", "head_"), ("roof_", "roof_"), ("roof_", "ridge_"), ("rake_", "rake_"))
#: default VariationSet (sRGB): slot 1 doors + window casings, slot 2 roof boards, slot 3 = slot 1 (lodge.SLOT3_FROM)
SLOTS = {1: (0.0625, 0.3125, 0.25), 2: (0.225, 0.15, 0.10), 3: (0.0625, 0.3125, 0.25)}
STONE_TOP, STONE_P = 1.00, 0.08          # fieldstone base of both buildings: height, projection
CAP_H, CAP_P = 0.10, 0.13                # its concrete cap
FLOOR_Z = 0.05                           # door sills = top of the concrete pads


def load_civic():
    """The shared bpy helpers of recipes/_civic.py (loaded once per process under a private name)."""
    nm = "_ski_civic_helpers"
    if nm in sys.modules:
        return sys.modules[nm]
    spec = importlib.util.spec_from_file_location(nm, os.path.join(_HERE, "_civic.py"))
    mod = importlib.util.module_from_spec(spec)
    sys.modules[nm] = mod
    spec.loader.exec_module(mod)
    return mod


def _row(prop, x, y, z, facing, parent):
    """Sub-object row from authoring x, y, z (game local = (y, z, x))."""
    return prop + ((round(y, 4), round(z, 4), round(x, 4)), Q_FACE[facing], parent)


# ======================================================================================
# Shared modeled parts (the prefab dump holds no prop that fits)
# ======================================================================================

DIGIT_W, DIGIT_T = 0.62, 0.17            # width and stroke per unit of height
_M0, _M1 = 0.5 - DIGIT_T / 2, 0.5 + DIGIT_T / 2
_W, _T = DIGIT_W, DIGIT_T
#: stencil digits as rectangles (u0, u1, z0, z1) in units of the digit height, u from the left
DIGITS = {
    1: ((0.24, 0.24 + _T, _T, 1.0), (0.08, 0.24, 1.0 - 1.5 * _T, 1.0 - 0.5 * _T), (0.06, 0.59, 0.0, _T)),
    2: ((0.0, _W, 1.0 - _T, 1.0), (_W - _T, _W, _M1, 1.0 - _T), (0.0, _W, _M0, _M1), (0.0, _T, _T, _M0),
        (0.0, _W, 0.0, _T)),
    3: ((0.0, _W, 1.0 - _T, 1.0), (_W - _T, _W, _M1, 1.0 - _T), (0.14, _W, _M0, _M1), (_W - _T, _W, _T, _M0),
        (0.0, _W, 0.0, _T)),
    4: ((0.0, _T, _M1, 1.0), (0.0, _W - _T, _M0, _M1), (_W - _T, _W, 0.0, 1.0)),
}


def number_plate(K, name, wall, n, u, z, d, t=0.04):
    """Round bay number: a 12-gon plate (slot 1) with a flat white stencil digit 4 mm proud. The face is its own part
    `numplate_<name>` and stays in every LOD: the wall behind it is baked dark, so a deleted plate leaves a black disc."""
    nv = K.wall_point(wall, u, z, 1.0) - K.wall_point(wall, u, z, 0.0)
    r = 0.5 * d
    seg = 12

    def ring(off):
        return [K.wall_point(wall, u + r * math.cos(2 * math.pi * (k + 0.5) / seg),
                             z + r * math.sin(2 * math.pi * (k + 0.5) / seg), off) for k in range(seg)]

    def rim(g):
        f, b = ring(t), ring(0.0)
        c = K.wall_point(wall, u, z, 0.0)
        for k in range(seg):
            k1 = (k + 1) % seg
            g.poly([f[k], b[k], b[k1], f[k1]], (b[k] + b[k1]) * 0.5 - c)
    out = K._single(f"numplate_{name}", lambda g: g.poly(ring(t), nv), "trim") + K._single(f"sign_{name}r", rim, "trim")
    h = 0.62 * d
    u0, z0 = u - 0.5 * DIGIT_W * h, z - 0.5 * h

    def digit(g):
        for ua, ub, za, zb in DIGITS[n]:
            g.poly([K.wall_point(wall, u0 + a * h, z0 + b * h, t + 0.004)
                    for a, b in ((ua, za), (ub, za), (ub, zb), (ua, zb))], nv)
    return out + K._single(f"sign_{name}d", digit, "trim_white")


def door_kit_v2(fn):
    """Both buildings use door kit v2. A build without --door-kit v2 (the plain blockout of the contract tests) gets the same
    doors mounted on the wall face, so no door ever loses its hardware."""
    def build(recipe, opts):
        import cs2_bldg as K
        if K.DOOR_KIT["version"] == 2:
            return fn(recipe, opts)
        with K.door_kit(family="utility", holes="none"):
            return fn(recipe, opts)
    return build


def door_casing(K):
    """Casing kind for K.door_unit: the family's own, but the plain one for a door mounted on the wall face. There the header box
    of the post casing lies in the plane of the door lining."""
    return "u" if K.DOOR_KIT["holes"] == "none" else None


def louver(K, name, wall, u0, u1, z0, z1, blades, frame=0.07, proud=0.06):
    """Wall louver: dark back panel and `blades` sloped blades (`louv_<name>`, `louv_<name>bl`: 2 tris a blade, in every LOD)
    and four frame boards (`fit_`, LOD0 only). The vanilla ACVentWall props are at most 0.4 m wide."""
    nv = K.wall_point(wall, u0, z0, 1.0) - K.wall_point(wall, u0, z0, 0.0)
    i = 0.002                                            # clear of the frame boards (fittings audit)
    out = K.pane_quad(f"louv_{name}", wall, u0 + i, u1 - i, z0 + i, z1 - i, d=0.012, mat="ski_black")
    f = frame
    out += K.wall_boxes(f"fit_{name}frame", wall, (
        (u0 - f, u1 + f, z1, z1 + f, 0.0, proud + 0.02), (u0 - f, u1 + f, z0 - f, z0, 0.0, proud + 0.02),
        (u0 - f, u0, z0, z1, 0.0, proud), (u1, u1 + f, z0, z1, 0.0, proud)), "trim")
    pitch = (z1 - z0) / blades

    def build(g):
        for k in range(blades):
            zt = z1 - k * pitch
            zb = zt - 0.80 * pitch
            a, b = K.wall_point(wall, u0 + i, zt - i, 0.016), K.wall_point(wall, u1 - i, zt - i, 0.016)
            c, d = K.wall_point(wall, u1 - i, zb, proud - 0.012), K.wall_point(wall, u0 + i, zb, proud - 0.012)
            g.poly([d, c, b, a], nv + (a - d).normalized().cross(nv).cross((a - d).normalized()))
    return out + K._single(f"louv_{name}bl", build, "galv")


# ======================================================================================
# Grooming shed
# ======================================================================================

SHED_LOT = (4, 3)
SX = (-10.90, 1.60)                      # back wall, front wall: 12.5 m deep, 10.4 m apron, 1.1 m back strip
SY = (-15.25, 13.95)                     # 29.2 m: 3.6 m workshop, 4 bays of 6.4 m, 2.05 m yard at +Y
SHED_WORK = 3.60
SHED_BAY, SHED_PIER = 6.40, 0.60
SHED_DOOR = (5.80, 4.00, 0.25)           # width, height, leaf face behind the front wall
SHED_LINES = tuple(round(SY[0] + SHED_WORK + SHED_BAY * k, 4) for k in range(5))        # pier center lines (y)
SHED_BAYS = tuple(round(0.5 * (a + b), 4) for a, b in zip(SHED_LINES, SHED_LINES[1:]))  # bay center lines (y)
SHED_PITCH = 13.5                        # the ski school's monopitch
SHED_EAVE = 3.65                         # slab center plane at the back wall line
SHED_THICK = 0.24
SHED_OVER = (0.50, 1.30, 0.35)           # overhang: back (low), front (high), both rakes
SHED_PANELS = 5                          # sectional door: 5 sections of 0.80 m
SHED_POST_X, SHED_POST = 1.66, 0.36      # front posts
SHED_HDR = (4.00, 4.36)                  # header beam over the doors
SHED_CLER = (4.95, 0.85, 1.95, 0.80)     # clerestory: sill, height, width, distance of its inner edge to the bay center
SHED_NO = (5.18, 0.92)                   # bay number: center z, diameter
SHED_LAMP_Z = 5.90                       # wall plate height of the bay lamp (vanilla WallLight03)
SHED_WDOOR = (-12.86, 1.00, 2.15)        # workshop door: y, width, height
SHED_WWIN = (-14.52, -13.62, 1.25, 1.00)  # workshop window: u0, u1, sill, height
SHED_YDOOR = (-1.00, 1.00, 2.15)         # yard door in the +Y wall: x, width, height
SHED_STONE_GAP = 0.62                    # half width of the gap in the stone base at a door (door 1.0 + casings)
SHED_CANOPY = (-14.90, -11.98, 1.04)     # canopy over the workshop door and window: y0, y1, depth
SHED_SPOUTS = (-14.80, SHED_LINES[1] + 0.30, 13.50)   # downspouts on the back wall (y)

#: code anchors, authoring (x, y, z). A parked snowcat: its rear end 0.85 m in front of the door, nose to the road
SHED_CAT_ANCHORS = tuple((2.45, y, 0.0) for y in SHED_BAYS)
SHED_LAMP_ANCHORS = tuple((SX[1], y, SHED_LAMP_Z) for y in SHED_BAYS)


def shed_t():
    return math.tan(math.radians(SHED_PITCH))


def shed_half():
    """Half of the slab's vertical thickness."""
    return 0.5 * SHED_THICK / math.cos(math.radians(SHED_PITCH))


def shed_centre(x):
    return SHED_EAVE + shed_t() * (x - SX[0])


def shed_under(x):
    return shed_centre(x) - shed_half()


def shed_top(x):
    return shed_centre(x) + shed_half()


def _side_wall(C, name, plane, normal, door_x=None):
    """One trapezoid side wall (outer face only) with a separate 1.0 m strip behind the stone base. A door column stays one
    full-height polygon, so the door's hole never crosses a cut."""
    cols = [SX[0]] + ([] if door_x is None else [door_x - SHED_STONE_GAP, door_x + SHED_STONE_GAP]) + [SX[1]]
    polys = []
    for k, (a, b) in enumerate(zip(cols, cols[1:])):
        za, zb = shed_under(a), shed_under(b)
        if door_x is not None and k == 1:
            polys.append(([(a, plane, 0.0), (b, plane, 0.0), (b, plane, zb), (a, plane, za)], normal))
            continue
        polys.append(([(a, plane, 0.0), (b, plane, 0.0), (b, plane, STONE_TOP), (a, plane, STONE_TOP)], normal))
        polys.append(([(a, plane, STONE_TOP), (b, plane, STONE_TOP), (b, plane, zb), (a, plane, za)], normal))
    return C.quads_part(name, polys, "timber_vboard")


def _sectional_door(K, C, k, yc, wall):
    """Bay door k (0..3): 5 sections with modeled joints, 4 small windows, lift bar, lock and kick plate. The leaf is a
    `wall_` part: it closes a real gap between the piers and must stay in every LOD."""
    w, h, _r = SHED_DOOR
    u0, u1 = yc - w / 2, yc + w / 2
    sec = h / SHED_PANELS
    g_d, g_z = 0.022, 0.022                              # joint depth and half height
    prof = []
    for i in range(SHED_PANELS):
        z0, z1 = i * sec, (i + 1) * sec
        prof += [(0.0, z0)] if i == 0 else [(-g_d, z0), (0.0, z0 + g_z)]
        prof += [(0.0, z1)] if i == SHED_PANELS - 1 else [(0.0, z1 - g_z)]
    polys = []
    for (da, za), (db, zb) in zip(prof, prof[1:]):
        polys.append(([tuple(K.wall_point(wall, u, z, d)) for u, z, d in
                       ((u0, za, da), (u1, za, da), (u1, zb, db), (u0, zb, db))], (1.0, 0.0, 0.25 * (da - db))))
    P = C.quads_part(f"wall_shedbay{k}", polys, "trim")
    # window row in the fourth section (eye height of a snowcat driver)
    ww, wh, zc = 0.92, 0.46, 3.5 * sec
    f = 0.05
    frame = []
    for i in range(4):
        uc = yc + (i - 1.5) * 1.36
        a, b, z0, z1 = uc - ww / 2, uc + ww / 2, zc - wh / 2, zc + wh / 2
        P += K.pane_quad(f"win_bay{k}{'ab'[i // 2]}_w{i}", wall, a, b, z0, z1, d=0.012)
        frame += [(a - f, b + f, z1, z1 + f, 0.0, 0.03), (a - f, b + f, z0 - f, z0, 0.0, 0.03),
                  (a - f, a, z0, z1, 0.0, 0.03), (b, b + f, z0, z1, 0.0, 0.03)]
    P += K.wall_boxes(f"door_shedbay{k}_frames", wall, frame, "trim_white")
    # hardware: a pull bar on two stand-offs, the T-handle of the lock, a kick plate over the bottom section
    zb = 0.98
    P += K.wall_boxes(f"door_shedbay{k}_pull", wall, (
        (yc - 0.45, yc + 0.45, zb - 0.02, zb + 0.02, 0.055, 0.09),
        (yc - 0.42, yc - 0.38, zb - 0.02, zb + 0.02, 0.0, 0.055),
        (yc + 0.38, yc + 0.42, zb - 0.02, zb + 0.02, 0.0, 0.055)), "ski_black", drop=())
    P += K.wall_boxes(f"door_shedbay{k}_lever", wall, (
        (yc - 0.06, yc + 0.06, 1.18, 1.30, 0.0, 0.02), (yc - 0.10, yc + 0.10, 1.225, 1.255, 0.05, 0.075),
        (yc - 0.015, yc + 0.015, 1.225, 1.255, 0.02, 0.05)), "ski_black", drop=("back",))
    P += K.wall_boxes(f"door_shedbay{k}_kick", wall, ((u0 + 0.05, u1 - 0.05, 0.06, 0.34, 0.0, 0.006),), "galv")
    return P


@door_kit_v2
def build_shed(recipe, opts):
    import cs2_bldg as K
    from cs2_bldg import RoofSpec, WallRef, WinSpec
    C = load_civic()
    x0, x1 = SX
    y0, y1 = SY
    front = WallRef("+X", x1)
    leaf = WallRef("+X", x1 - SHED_DOOR[2])
    hp = SHED_PIER / 2
    zf = shed_under(x1)                                  # front wall top under the slab
    zb = shed_under(x0)
    P = []

    # ---- walls: front band over the doors, workshop front, piers, back, two trapezoid sides --------------------
    P += K.box_part("wall_shedtop", (x1 - 0.30, y0, SHED_HDR[0]), (x1, y1, zf), "timber_vboard",
                    drop=("+Z", "-X", "-Y", "+Y"))
    P += K.box_part("wall_shedwork", (x1 - 0.30, y0, 0.0), (x1, SHED_LINES[0] + hp, SHED_HDR[0]), "timber_vboard",
                    drop=("+Z", "-X", "-Y"), ground=True)
    for k, yl in enumerate(SHED_LINES[1:], 1):
        last = k == len(SHED_LINES) - 1
        P += K.box_part(f"wall_shedpier{k}", (x1 - 0.30, yl - hp, 0.0), (x1, yl if last else yl + hp, SHED_HDR[0]),
                        "timber_vboard", drop=("+Z", "-X") + (("+Y",) if last else ()), ground=True)
    P += C.quads_part("wall_shedback", [
        ([(x0, y0, 0.0), (x0, y1, 0.0), (x0, y1, STONE_TOP), (x0, y0, STONE_TOP)], (-1.0, 0.0, 0.0)),
        ([(x0, y0, STONE_TOP), (x0, y1, STONE_TOP), (x0, y1, zb), (x0, y0, zb)], (-1.0, 0.0, 0.0))], "timber_vboard")
    P += _side_wall(C, "wall_shedwest", y0, (0.0, -1.0, 0.0))
    P += _side_wall(C, "wall_shedeast", y1, (0.0, 1.0, 0.0), door_x=SHED_YDOOR[0])

    # ---- fieldstone base (open at grade) and its concrete cap, broken at the two doors ---------------------------
    s, c = STONE_P, CAP_P
    gd = SHED_STONE_GAP
    wd, yd = SHED_WDOOR[0], SHED_YDOOR[0]
    px = x1 + 0.35                                       # front face of the pier bases
    runs = (((x0 - s, y0 - s), (x0, y1 + s), "+X", ()),
            ((x0, y0 - s), (x1 + s, y0), "+Y", ("-X",)),
            ((x1, y0), (x1 + s, wd - gd), "-X", ("-Y",)),
            ((x1, wd + gd), (x1 + s, SHED_LINES[0] - hp), "-X", ("+Y",)),
            ((x0, y1), (yd - gd, y1 + s), "-Y", ("-X",)),
            ((yd + gd, y1), (x1 + s, y1 + s), "-Y", ()))
    P += K.boxes_part("wall_shedstone", [((a[0], a[1], 0.0), (b[0], b[1], STONE_TOP), ("-Z", "+Z", bk) + dr)
                                         for a, b, bk, dr in runs], "stone_rubble")
    grow = {"+X": (-1, -1, 0, 1), "+Y": (0, -1, 1, 0), "-X": (0, 0, 1, 0), "-Y": (0, 0, 0, 1)}
    e = c - s
    caps = []
    for a, b, bk, dr in runs:
        gx0, gy0, gx1, gy1 = grow[bk]
        caps.append(((a[0] + gx0 * e, a[1] + gy0 * e, STONE_TOP), (b[0] + gx1 * e, b[1] + gy1 * e, STONE_TOP + CAP_H),
                     (bk,) + dr))
    P += K.boxes_part("plinthcap_shed", caps, "concrete")

    # ---- front posts on stone piers, header beams, purlin on struts --------------------------------------------------
    base_t = 1.10
    posts = [(y0 + 0.11, 0.50)] + [(yl, SHED_PIER) for yl in SHED_LINES[:-1]] + [(y1 - 0.11, 0.50)]
    for k, (yp, wy) in enumerate(posts):
        if k == len(posts) - 1:                          # corner pier: the jamb of bay 4 on one side
            lo, hi = y1 - hp - 0.01, y1 + 0.14
        elif k == 0:
            lo, hi = y0 - 0.14, y0 + 0.36
        else:                                            # 1 cm proud of the wall pier behind it
            lo, hi = yp - wy / 2 - 0.01, yp + wy / 2 + 0.01
        P += K.box_part(f"pier_shed{k}", (x1 - 0.45, lo, 0.0), (px, hi, base_t), "stone_rubble", drop=("+Z",),
                        ground=True)
        P += K.box_part(f"plinthcap_shedp{k}", (x1 - 0.45, lo - 0.04, base_t), (px + 0.05, hi + 0.04, base_t + 0.12),
                        "concrete")
        P += K.col(f"shed{k}", SHED_POST_X, yp, base_t + 0.12, shed_under(SHED_POST_X) + 0.05, size=SHED_POST,
                   top_cap=False)
    r = SHED_POST / 2
    zh = 0.5 * (SHED_HDR[0] + SHED_HDR[1])
    for k, ((ya, _a), (yb, _b)) in enumerate(zip(posts, posts[1:])):
        P += K.beam(f"shedhdr{k}", (x1 + 0.07, ya + r, zh), (x1 + 0.07, yb - r, zh), 0.14, SHED_HDR[1] - SHED_HDR[0])
    ob, of, ork = SHED_OVER
    xp = x1 + of - 0.32                                  # purlin under the front overhang
    pz1 = shed_under(xp) - 0.005
    # its ends sit 6 cm inside the rake boards
    P += K.beam("shedpurlin", (xp, y0 - ork - 0.06, pz1 - 0.12), (xp, y1 + ork + 0.06, pz1 - 0.12), 0.18, 0.24)
    pf = SHED_POST_X + r
    for k, (yp, _w) in enumerate(posts):
        P += K.bracket(f"shed{k}", (pf, yp, pz1 - 0.24 - 0.08), "+X", span=xp - pf + 0.12, drop=0.95, t=0.16)

    # ---- roof: one slab falling to the back, soffits, boards, snow guards, gutter -------------------------------------
    P += _shed_roof(K, C)
    spec = RoofSpec("shed", x0, x1, y0, y1, SHED_EAVE, SHED_PITCH, axis="Y", overhang=ob, rake_over=ork,
                    thick=SHED_THICK, mat="metal_roof", trim="trim")
    for k, off in enumerate((0.70, 1.90)):
        P += K.snow_guard(f"shed{k}", spec, "-X", offset=off, bracket_every=1.6)
    xe = x0 - ob
    ze = shed_centre(xe)
    gx, gz = xe - 0.13 - 0.06, ze - 0.16
    P += K.gutter("shed", (gx, y0 - ork), (gx, y1 + ork), gz)
    for k, ys in enumerate(SHED_SPOUTS):
        P += K.downspout(f"shed{k}", x0 - 0.12, ys, gz, "-X", wall_gap=x0 - 0.12 - gx, z_bottom=0.05)

    # ---- back posts on the bay lines -------------------------------------------------------------------------------
    for k, yl in enumerate((y0 + 0.08,) + SHED_LINES[:-1] + (y1 - 0.08,)):
        P += K.box_part(f"col_shedb{k}", (x0 - 0.10, yl - 0.11, STONE_TOP + CAP_H), (x0, yl + 0.11, shed_under(x0 - 0.05) + 0.003),
                        "timber_heavy", drop=("+Z", "+X"))

    # ---- bay doors, thresholds, numbers, clerestory, guard posts ------------------------------------------------------
    sill, ch, cw, cin = SHED_CLER
    for k, yc in enumerate(SHED_BAYS):
        P += _sectional_door(K, C, k, yc, leaf)
        P += K.box_part(f"pad_shed{k}", (x1 - SHED_DOOR[2] + 0.004, yc - SHED_DOOR[0] / 2 + 0.011, 0.02),
                        (px - 0.02, yc + SHED_DOOR[0] / 2 - 0.011, FLOOR_Z), "concrete", drop=("-X",))
        P += number_plate(K, f"shed{k + 1}", front, k + 1, yc, SHED_NO[0], SHED_NO[1])
        for tag, a, b in (("a", yc - cin - cw, yc - cin), ("b", yc + cin, yc + cin + cw)):
            P += K.window_bay(f"cl{k}{tag}", front, a, b, WinSpec(cw, ch, sill, lights=2), room=f"bay{k}{tag}")
    yc = 0.5 * (posts[0][0] + posts[1][0])
    P += K.window_bay("clw", front, yc - cw / 2, yc + cw / 2, WinSpec(cw, ch, sill, lights=2), room="work")
    for k, yl in enumerate(SHED_LINES):
        yg = yl if k < 4 else y1 - 0.12
        P += C.cyl_part(f"post_shedguard{k}", (px + 0.42, yg, K.GROUND_LIFT), (px + 0.42, yg, 1.05), 0.10,
                        "safety_yellow", segs=8, cap0=False)

    # ---- workshop: door, window, canopy. Yard door. Side and back windows -----------------------------------------------
    P += K.door_unit("work", front, wd, SHED_WDOOR[1], SHED_WDOOR[2], FLOOR_Z, room="work", casing=door_casing(K))
    P += K.box_part("pad_shedwork", (x1, wd - gd + 0.01, 0.02), (x1 + 1.10, wd + gd - 0.01, FLOOR_Z), "concrete",
                    drop=("-X",))
    wa, wb, ws, wh = SHED_WWIN
    P += K.window_bay("wf", front, wa, wb, WinSpec(wb - wa, wh, ws, lights=2), room="work")
    P += _shed_canopy(K, x1)
    east, west, back = WallRef("+Y", y1), WallRef("-Y", y0), WallRef("-X", x0)
    P += K.door_unit("yard", east, -yd, SHED_YDOOR[1], SHED_YDOOR[2], FLOOR_Z, room="bay3a", casing=door_casing(K))
    P += K.box_part("pad_shedyard", (yd - gd + 0.01, y1, 0.02), (yd + gd - 0.01, y1 + 1.10, FLOOR_Z), "concrete",
                    drop=("-Y",))
    for k, xc in enumerate((-1.60, -5.00, -8.40)):
        P += K.window_bay(f"ws{k}", west, xc - 0.70, xc + 0.70, WinSpec(1.40, 1.00, 1.55, lights=2), room=f"west{k}")
    for k, xc in enumerate((-4.20, -8.40)):
        P += K.window_bay(f"es{k}", east, -xc - 0.70, -xc + 0.70, WinSpec(1.40, 0.75, 2.25, lights=2),
                          room="bay3" + "ab"[k])
    for k, yc in enumerate((SY[0] + SHED_WORK / 2,) + SHED_BAYS):
        w = 1.40 if k == 0 else 1.90
        P += K.window_bay(f"bk{k}", back, -yc - w / 2, -yc + w / 2, WinSpec(w, 0.70, 2.10, lights=2),
                          room="work" if k == 0 else f"bay{k - 1}a")

    C.assert_lot_margin(P, 4.0 * SHED_LOT[1], 4.0 * SHED_LOT[0], 0.25, "shed")
    C.check_coplanar(P, exempt=KIT_INTERNAL)
    return P


def _shed_roof(K, C):
    """The monopitch: `roof_shed` = top and edges (metal), `soffit_shed` = the four board soffits outside the walls. The
    underside over the rooms is left out (nobody sees it). cs2_bldg.shed_roof has no rake boards and no high-side soffit."""
    x0, x1 = SX
    ob, of, ork = SHED_OVER
    xa, xb = x0 - ob, x1 + of
    ya, yb = SY[0] - ork, SY[1] + ork
    top, un = shed_top, shed_under
    t = shed_t()
    up = (-t, 0.0, 1.0)
    dn = (t, 0.0, -1.0)
    P = C.quads_part("roof_shed", [
        ([(xa, ya, top(xa)), (xb, ya, top(xb)), (xb, yb, top(xb)), (xa, yb, top(xa))], up),
        ([(xa, ya, un(xa)), (xa, yb, un(xa)), (xa, yb, top(xa)), (xa, ya, top(xa))], (-1.0, 0.0, 0.0)),
        ([(xb, ya, un(xb)), (xb, yb, un(xb)), (xb, yb, top(xb)), (xb, ya, top(xb))], (1.0, 0.0, 0.0)),
        ([(xa, ya, un(xa)), (xb, ya, un(xb)), (xb, ya, top(xb)), (xa, ya, top(xa))], (0.0, -1.0, 0.0)),
        ([(xa, yb, un(xa)), (xb, yb, un(xb)), (xb, yb, top(xb)), (xa, yb, top(xa))], (0.0, 1.0, 0.0))], "metal_roof")

    def strip(u0, u1, v0, v1):
        return ([(u0, v0, un(u0)), (u1, v0, un(u1)), (u1, v1, un(u1)), (u0, v1, un(u0))], dn)
    P += C.quads_part("soffit_shed", [strip(xa, x0, ya, yb), strip(x1, xb, ya, yb), strip(x0, x1, ya, SY[0]),
                                      strip(x0, x1, SY[1], yb)], "timber_lap")
    # boards: 0.12 m thick, slot 2. Their top edge stays just under the metal
    for tag, a in (("0", ya - 0.06), ("1", yb + 0.06)):
        P += K.roof_slab(f"shed{tag}", "Y", a - 0.06, a + 0.06, xa, shed_centre(xa) - 0.05, xb, shed_centre(xb) - 0.05,
                         thick=0.33, mat="trim", prefix="rake_")
    for tag, x, sg in (("lo", xa, -1.0), ("hi", xb, 1.0)):
        zc = shed_top(x) - 0.012 - 0.18
        P += K.box_part(f"fascia_shed{tag}", (x + sg * 0.07 - 0.06, ya - 0.06, zc - 0.18),
                        (x + sg * 0.07 + 0.06, yb + 0.06, zc + 0.18), "trim")
    return P


def _shed_canopy(K, x1):
    """Small metal canopy over the workshop door and window on two struts."""
    ya, yb, dp = SHED_CANOPY
    ze, zw = 2.60, 2.88
    P = K.roof_slab("shedcan", "Y", ya, yb, x1 + dp, ze, x1 - 0.01, zw, thick=0.10, mat="metal_roof")
    P += K.box_part("fascia_shedcan", (x1 + dp - 0.02, ya - 0.02, ze - 0.10), (x1 + dp + 0.04, yb + 0.02, ze + 0.045), "trim")
    xt = x1 + dp - 0.12
    zu = zw + (ze - zw) * (xt - x1) / dp - 0.052
    for k, y in enumerate((ya + 0.13, yb - 0.13)):
        P += K.bracket(f"shedcan{k}", (x1, y, zu - 0.045), "+X", span=dp - 0.12, drop=0.62, t=0.09)
    return P


def _shed_rows():
    x0, x1 = SX
    y1 = SY[1]
    return (
        _row(WALL_LIGHT, x1, SHED_WDOOR[0], 2.50, "+X", 0),
        _row(WALL_LIGHT, SHED_YDOOR[0], y1, 2.62, "+Y", 0),
        _row(AC_VENT, x0, SHED_BAYS[1] + 1.75, 2.55, "-X", 0),
        _row(AC_VENT, x0, SHED_BAYS[3] + 1.75, 2.55, "-X", 0),
        _row(DOORMAT, x1 + 0.60, SHED_WDOOR[0], FLOOR_Z, "+X", 0),
        _row(TRASH, 0.45, y1 + 0.55, 0.0, "+Y", -1),
        _row(YARD_LIGHT, 11.30, -15.35, 0.0, "-X", -1),
        _row(YARD_LIGHT, 11.30, 15.35, 0.0, "-X", -1),
        _row(FUEL_TANK, -6.30, 15.08, 0.0, "+X", -1),
        _row(BARREL, -3.45, 14.62, 0.0, "+X", -1),
        _row(BARREL, -3.05, 15.25, 0.0, "+Y", -1),
        _row(PALLET, -9.70, 14.95, 0.0, "+Y", -1),
        _row(CABLE_REEL, 2.55, 15.05, 0.0, "+Y", -1))


SHED = Recipe(
    key="shed", aliases=("grooming-shed", "groomingshed"), letter="A",
    asset="SkiGroomingShedIndustrial", prefab="SkiGroomingShed", category="buildings",
    lot=SHED_LOT, base_mode="engine", plinth=None, yaw_deg=0.0, tex=2048, allow_4096=False,
    budget=Budget(5500, 7000, 2750, 500, 500),
    # no raise of a family repeat: these are the family's own maxima (lodge._sheet_repeats takes the max over all recipes)
    tile_scale=(("timber_heavy", 2), ("galv", 2)),
    massing="custom", builder=build_shed,
    # lit rooms: the importer lays one room picture over all windows of a room, so a room is at most one window pair wide
    # (a bay door or clerestory in one piece gives a picture 2.4 to 2.6 times too wide, the west wall 5 times)
    rooms={"work": (0, 0), "west0": (1, 0), "west1": (2, 0), "west2": (3, 0),
           **{f"bay{k}{h}": (k, 1 + i) for k in range(4) for i, h in enumerate("ab")}},
    interior="Industrial", slots=SLOTS,          # workshop rooms, no cold tile (CommercialLow would hang a burger shop here)
    ground_prefixes=("wall_shedwork", "wall_shedpier", "wall_shedback", "wall_shedwest", "wall_shedeast", "wall_shedstone",
                     "wall_shedbay", "pier_shed"),
    arrival_min_x=1.0,                   # the 10.4 m apron pushes the doors to x 1.35 .. 1.6
    # --glass gls only: the bays are dim, so at night the lit bay lamps show which snowcats are bought
    pane_light=(("win_", "dim"), ("win_work", "lit"), ("win_wf", "lit"), ("win_west", "lit"), ("win_clw", "lit"),
                ("win_bk0", "lit")),
    arrival_prefixes=("wall_shedbay", "door_shedbay", "sign_shed", "numplate_", "pad_shed0", "pad_shed1", "pad_shed2",
                      "pad_shed3"),
    lod1_extra=("pad_",),
    lod2_extra=("pad_", "col_", "soffit_"),              # the stone piers are ground parts: they stay
    cull_ok=("soffit_", "wall_shedpier"),
    views=(("bay_closeup", (1.0, -0.15, 0.25)), ("back_high", (-0.8, 0.5, 0.8))),
    weather={"intensity": 0.45, "overrides": (("post_shedguard", {"role": "paint"}), ("pad_", {"role": "masonry"}),
                                              ("wall_shedbay", {"role": "paint"}))},
    texpass={"weather_level": 0},
    sub_objects=_shed_rows(),
    notes="1.2 grooming shed: 4 bays, metal monopitch falling to the back, lot 4 x 3 (DECISIONS 1121). Snowcats and bay "
          "lamps are separate props placed by code")


# ======================================================================================
# Snowmaking pump house
# ======================================================================================

PUMP_LOT = (2, 2)
PX = (-5.00, 3.00)                       # back wall, front wall: 8 m deep, 5 m front yard, 3 m back strip
PY = (-6.00, 6.00)
PUMP_EAVE, PUMP_PITCH, PUMP_THICK = 4.00, 30.0, 0.24
PUMP_OVER = (0.50, 0.45)                 # eave, rake
PUMP_DOOR = (-4.20, 2.40, 3.00)          # double service door: y, width, height
PUMP_BAYS = (-1.60, 0.40, 2.40, 4.40)    # riser center lines (y), 2.0 m per pump
PUMP_LOUVER = (-0.36, 0.84, 2.32, 3.12)  # u0, u1 from the bay center, z0, z1
PUMP_NO = (-0.70, 2.72, 0.46)            # number plate: u from the bay center, center z, diameter
PIPE_X = 0.50                            # riser pipe center in front of the wall
PIPE_Z = 1.40                            # pipe center where it enters the wall
#: code anchors, authoring (x, y, z): the wall line at grade under each pump bay (the origin of SkiPumpRiserA)
PUMP_ANCHORS = tuple((PX[1], y, 0.0) for y in PUMP_BAYS)


def pump_half():
    return 0.5 * PUMP_THICK / math.cos(math.radians(PUMP_PITCH))


def pump_under(x):
    t = math.tan(math.radians(PUMP_PITCH))
    xc = 0.5 * (PX[0] + PX[1])
    return PUMP_EAVE + t * (0.5 * (PX[1] - PX[0]) - abs(x - xc)) - pump_half()


@door_kit_v2
def build_pump(recipe, opts):
    import cs2_bldg as K
    from cs2_bldg import RoofSpec, WallRef, WinSpec
    C = load_civic()
    x0, x1 = PX
    y0, y1 = PY
    xc = 0.5 * (x0 + x1)
    ze, zr = pump_under(x0), pump_under(xc)
    front, back = WallRef("+X", x1), WallRef("-X", x0)
    dy, dw, dh = PUMP_DOOR
    da, db = dy - dw / 2 - 0.10, dy + dw / 2 + 0.10      # the gap in the stone base (door + casings)
    st = STONE_TOP
    built = opts.get("look") == "built"                  # lodge.py --look built: pumphouse_built.py
    if built:
        import types
        import pumphouse_built as PB
        names = types.SimpleNamespace(**globals())
        PB.rework_fields(opts, PUMP)
    P = []
    # ---- walls (outer faces). The door column of the front is one polygon -------------------------------------------
    n = (1.0, 0.0, 0.0)

    def fq(a, b, za, zb):
        return ([(x1, a, za), (x1, b, za), (x1, b, zb), (x1, a, zb)], n)
    # the wall behind the door is a door-colored panel, 5 cm larger than the opening (the casing hides its edge). The far LODs
    # drop the door kit and close the hole: without the panel the green door turns into boards there
    pa, pb, pz = dy - dw / 2 - 0.05, dy + dw / 2 + 0.05, FLOOR_Z + dh + 0.05
    P += C.quads_part("wall_pumpfront", [fq(y0, da, 0.0, st), fq(y0, da, st, ze), fq(da, pa, 0.0, ze), fq(pa, pb, pz, ze),
                                         fq(pb, db, 0.0, ze), fq(db, y1, 0.0, st), fq(db, y1, st, ze)], "timber_vboard")
    P += C.quads_part("wall_pumpdoor", [fq(pa, pb, 0.0, pz)], "trim")
    P += C.quads_part("wall_pumpback", [
        ([(x0, y0, za), (x0, y1, za), (x0, y1, zb), (x0, y0, zb)], (-1.0, 0.0, 0.0))
        for za, zb in ((0.0, st), (st, ze))], "timber_vboard")
    for tag, y, s in (("west", y0, -1.0), ("east", y1, 1.0)):
        P += C.quads_part(f"wall_pump{tag}", [
            ([(x0, y, 0.0), (x1, y, 0.0), (x1, y, st), (x0, y, st)], (0.0, s, 0.0)),
            ([(x0, y, st), (x1, y, st), (x1, y, ze), (xc, y, zr), (x0, y, ze)], (0.0, s, 0.0))], "timber_vboard")
    # ---- stone base + cap --------------------------------------------------------------------------------------------
    s, e = STONE_P, CAP_P - STONE_P
    runs = (((x0 - s, y0 - s), (x0, y1 + s), "+X", (), (-1, -1, 0, 1)),
            ((x0, y0 - s), (x1 + s, y0), "+Y", ("-X",), (0, -1, 1, 0)),
            ((x0, y1), (x1 + s, y1 + s), "-Y", ("-X",), (0, 0, 1, 1)),
            ((x1, y0), (x1 + s, da), "-X", ("-Y",), (0, 0, 1, 0)),
            ((x1, db), (x1 + s, y1), "-X", ("+Y",), (0, 0, 1, 0)))
    P += K.boxes_part("wall_pumpstone", [((a[0], a[1], 0.0), (b[0], b[1], st), ("-Z", "+Z", bk) + dr)
                                         for a, b, bk, dr, _g in runs], "stone_rubble")
    P += K.boxes_part("plinthcap_pump", [((a[0] + g[0] * e, a[1] + g[1] * e, st),
                                          (b[0] + g[2] * e, b[1] + g[3] * e, st + CAP_H), (bk,) + dr)
                                         for a, b, bk, dr, g in runs], "concrete")
    # ---- corner posts ------------------------------------------------------------------------------------------------
    for k, (cx, cy) in enumerate(((x0, y0), (x0, y1), (x1, y0), (x1, y1))):
        sx, sy = (-1 if cx == x0 else 1), (-1 if cy == y0 else 1)
        lo = (min(cx + sx * 0.05, cx - sx * 0.17), min(cy + sy * 0.05, cy - sy * 0.17), st + CAP_H)
        hi = (max(cx + sx * 0.05, cx - sx * 0.17), max(cy + sy * 0.05, cy - sy * 0.17), ze + 0.03)
        P += K.box_part(f"col_pump{k}", lo, hi, "timber_heavy", drop=("+Z",))
    # ---- slate gable roof ----------------------------------------------------------------------------------------------
    spec = RoofSpec("gable", x0, x1, y0, y1, PUMP_EAVE, PUMP_PITCH, axis="Y", overhang=PUMP_OVER[0],
                    rake_over=PUMP_OVER[1], thick=PUMP_THICK, mat="metal_roof" if built else "slate", trim="trim")
    P += K.gable_roof("pump", spec, lap_rake=K.RAKE["miter"], fascia=0.32, rake=0.32, walls=False, gutters=True)
    P += K.snow_guard("pumpf", spec, "+X", offset=0.55, bracket_every=1.6)
    gx = PUMP_OVER[0] + 0.20
    gz = PUMP_EAVE - math.tan(math.radians(PUMP_PITCH)) * PUMP_OVER[0] - 0.18
    for tag, x, nx, y in (("f", x1 + 0.12, "+X", y1 - 0.32), ("b0", x0 - 0.12, "-X", y0 + 0.32),
                          ("b1", x0 - 0.12, "-X", y1 - 0.32)):
        P += K.downspout(f"pump{tag}", x, y, gz, nx, wall_gap=gx - 0.12, z_bottom=0.05)
    # ---- double service door, pad --------------------------------------------------------------------------------------
    P += K.door_unit("pump", front, dy, dw, dh, FLOOR_Z, room="pump", vision_rect=(-0.22, 0.22, 1.70, 2.30),
                     casing=door_casing(K))
    P += K.box_part("pad_pump", (x1, da + 0.01, 0.02), (x1 + 1.60, db - 0.01, FLOOR_Z), "concrete", drop=("-X",))
    # ---- pump bays: louver, number, capped flange at grade and on the wall ------------------------------------------------
    la, lb, lz0, lz1 = PUMP_LOUVER
    if built:
        P += PB.front(names, front) + PB.door_seam(names, front) + PB.back(names, back) + PB.main_pipe(names, C) + PB.ridge_vent(names)
        for k, yb in enumerate(PUMP_BAYS):
            P += capped_flanges(K, C, k, x1, yb)
    for k, yb in enumerate(() if built else PUMP_BAYS):
        P += louver(K, f"pump{k}", front, yb + la, yb + lb, lz0, lz1, blades=6)
        P += number_plate(K, f"pump{k + 1}", front, k + 1, yb + PUMP_NO[0], PUMP_NO[1], PUMP_NO[2])
        P += capped_flanges(K, C, k, x1, yb)
    # ---- gables: window + attic louver. Back windows ----------------------------------------------------------------------
    for tag, wall, sg in (("w", WallRef("-Y", y0), 1.0), ("e", WallRef("+Y", y1), -1.0)):
        u = sg * xc
        P += K.window_bay(f"g{tag}", wall, u - 0.70, u + 0.70, WinSpec(1.40, 1.00, 1.60, lights=2), room="pump")
        P += louver(K, f"gable{tag}", wall, u - 0.50, u + 0.50, 4.25, 4.95, blades=5)
    for k, yb in enumerate(() if built else (-3.40, 0.0, 3.40)):
        P += K.window_bay(f"b{k}", back, -yb - 0.60, -yb + 0.60, WinSpec(1.20, 0.70, 2.20, lights=2), room="pump")
    C.assert_lot_margin(P, 4.0 * PUMP_LOT[1], 4.0 * PUMP_LOT[0], 0.25, "pumphouse")
    C.check_coplanar(P, exempt=KIT_INTERNAL)
    return P


def capped_flanges(K, C, k, xw, y):
    """What an unbought pump leaves on the building: a blind flange on a pipe stub at grade and one on the wall. Both sit
    inside the flanges of SkiPumpRiserA, which cover them (pump_riser.py)."""
    seg = 10
    xp = xw + PIPE_X
    P = C.cyl_part(f"pipe_stub{k}", (xp, y, K.GROUND_LIFT), (xp, y, 0.16), 0.16, "galv", segs=seg, cap0=False, cap1=False)
    P += C.cyl_part(f"pipe_blind{k}", (xp, y, 0.16), (xp, y, 0.21), 0.24, "galv", segs=seg)
    P += C.cyl_part(f"pipe_wall{k}", (xw, y, PIPE_Z), (xw + 0.05, y, PIPE_Z), 0.24, "galv", segs=seg, cap0=False, cap1=False)
    P += C.quads_part(f"capflange_{k}", [([(xw + 0.05, y + 0.24 * math.cos(2 * math.pi * j / seg),
                                            PIPE_Z + 0.24 * math.sin(2 * math.pi * j / seg)) for j in range(seg)],
                                          (1.0, 0.0, 0.0))], "galv")       # in every LOD (as the number plates)
    # bolt heads: 6 flat dark squares per flange (12 tris), or the caps read as plain discs
    bolts = []
    for j in range(6):
        a = math.radians(60.0 * j + 30.0)
        ca, sa, b = 0.185 * math.cos(a), 0.185 * math.sin(a), 0.022
        bolts.append(([(xp + ca - b, y + sa - b, 0.213), (xp + ca + b, y + sa - b, 0.213), (xp + ca + b, y + sa + b, 0.213),
                       (xp + ca - b, y + sa + b, 0.213)], (0.0, 0.0, 1.0)))
        bolts.append(([(xw + 0.053, y + ca - b, PIPE_Z + sa - b), (xw + 0.053, y + ca + b, PIPE_Z + sa - b),
                       (xw + 0.053, y + ca + b, PIPE_Z + sa + b), (xw + 0.053, y + ca - b, PIPE_Z + sa + b)], (1.0, 0.0, 0.0)))
    P += C.quads_part(f"pipe_bolts{k}", bolts, "ski_black")
    return P


def _pump_rows():
    x0, x1 = PX
    y0, y1 = PY
    return (
        _row(WALL_LIGHT, x1, PUMP_DOOR[0], 3.38, "+X", 0),
        _row(SWITCH_BOX, x0 - STONE_P - 0.26, 1.70, 0.0, "-X", -1),
        _row(AC_VENT, x0, -1.70, 2.45, "-X", 0),
        _row(YARD_LIGHT, 7.10, 6.90, 0.0, "-X", -1),
        _row(BARREL, -3.60, y1 + 0.55, 0.0, "+Y", -1),
        _row(BARREL, -4.35, y1 + 0.50, 0.0, "+X", -1),
        _row(CABLE_REEL, 1.35, y1 + 0.85, 0.0, "+Y", -1),
        _row(PALLET, -3.90, y0 - 0.85, 0.0, "-Y", -1),
        _row(TRASH, x1 + 0.42, y0 + 0.22, 0.0, "+X", -1))


PUMP = Recipe(
    key="pumphouse", aliases=("pump-house", "pump"), letter="A",
    asset="SkiPumpHouseIndustrial", prefab="SkiPumpHouse", category="buildings",
    lot=PUMP_LOT, base_mode="engine", plinth=None, yaw_deg=0.0, tex=1024, allow_4096=False,
    budget=Budget(2500, 3000, 1250, 400, 500),
    tile_scale=(("timber_heavy", 2), ("galv", 2)),
    massing="custom", builder=build_pump,
    rooms={"pump": (2, 2)}, interior="Industrial", slots=SLOTS,
    pane_light=(("win_", "lit"),),       # one room, one light
    ground_prefixes=("wall_pump",),
    arrival_prefixes=("door_pump", "sign_pump", "numplate_", "louv_pump", "pad_pump"),
    lod1_extra=("pad_", "pipe_"),
    lod2_extra=("pad_", "pipe_", "col_", "soffit_"),
    cull_ok=("soffit_",),
    views=(("bay_closeup", (1.0, 0.1, 0.25)), ("back_high", (-0.8, 0.5, 0.8))),
    weather={"intensity": 0.45, "overrides": (("pad_", {"role": "masonry"}), ("pipe_", {"role": "galv"}),
                                              ("capflange_", {"role": "galv"}), ("louv_", {"role": "none"}))},
    texpass={"weather_level": 0},
    sub_objects=_pump_rows(),
    notes="1.2 snowmaking pump house: 4 pump bays, slate gable, lot 2 x 2, no road (DECISIONS 1121). A bought pump is the "
          "SkiPumpRiserA prop placed by code")

RECIPES = (SHED, PUMP)
