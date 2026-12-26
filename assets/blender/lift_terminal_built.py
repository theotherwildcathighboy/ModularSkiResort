"""The "built" look of the two fixed-grip stations (lift_terminal.py --gen M --identity built).

The machine, the rope, the lot and every sub-object place stay as they are. This module changes the parts that a player
reads as a building: how each load comes down, how each roof sheds snow and which part is made of what.

- Structure: each leg stands on its own concrete pier, with a gusseted base plate and anchor bolts.
- Machine house: ribbed light sheet, dark corner trims, a low gable roof with an overhang, seams and rake boards, and one
  band of windows per side with sills. The widest band looks down the line.
- Machine: the sheave trains are galvanized and the bullwheel is light gray, so both read against the painted frame.
- Cabinets: light electrical gray, with doors, handles and warning labels.
- Operator hut: the hut of the T-bar (plank siding, dark corner boards, green door, lean-to sheet roof, stovepipe).
- Loading deck: boards on beams and posts, and a longer, flatter ramp with edge beams.

The top station takes the same hut, wheel paint, deck boards and base plate fins, so that both ends read as one maker.

install(L) extends the tables of lift_terminal (L). rebuild(L, parts, kind) swaps the parts of build_base_m or build_top_m.
All contracts of lift_terminal run on the result.
"""
import math

import bmesh
from mathutils import Matrix

EAVE_Z = 7.65            # top of the machine house walls (the wall light below needs the room under the eave)
ROOF_DEG = 16.0
ROOF_OVER = 0.35         # overhang on all four sides
ROOF_T = 0.09
HUT_FRONT_Z, HUT_BACK_Z = 2.92, 2.55      # wall tops: the lean-to falls away from the riders
HUT_OVER = 0.25
PIER_TOP = 0.55
RAMP_X = 4.60
LINER_IN, LINER_H = 1.69, 0.05            # the liner's foot: inside the groove of the rim (outer radius 1.74)
CAP_W, CAP_UP = 0.17, 0.062               # ridge cap: half width, height of its edge over the sheet (the seams are 0.05 high)
LOD0_CAP = 10200
TOP_CAP = 4700
TOP_FRONT_Z, TOP_BACK_Z = 3.65, 3.30      # the booth on the bay, the same lean-to

REKEY = {"house": "hood", "hut": "hutclad", "door_house_leaf": "hutdoor", "door_hut_leaf": "hutdoor",
         "houseroof": "sheet", "hutroof": "sheet"}

DROP = ("houseroof", "drip_", "ladder_roof", "lrung_roof", "cabwin_", "winframe_", "hutwin_", "hutroof", "wheeldisc_",
        "loaddeck", "loadramp", "bolt_leg", "leg_",
        "beamdrum_")
DROP_EXACT = ("house", "hut")
TOP_DROP = ("hutroof", "drip_", "hutwin_", "winframe_hut", "wxmast", "guy_")

_LOD1_GONE = ("spoke_liner", "roofseam", "winsill", "signframe", "conduit", "deckpost", "hutsill", "anchor", "basefin", "ladderstrut",
              "stovecap", "deckcore", "cabinetdoor", "cabinethandle", "cabinetlabel", "hatchlabel", "makerplate",
              "colfin", "baybeam", "baypost")
_LOD2_GONE = ("rakeboard", "corner", "hutcorner", "stovepipe", "roofvent", "deckbeam", "rampbeam", "ridgecap",
              "houseskirt")

_CONTACTS = {
    "the rubber liner of the bullwheel lies in the rim's groove, the rope lies in the liner":
        "sheave:spoke spoke:spoke ropechord:spoke spoke:wheelrope",
    "each leg stands on its pier on a gusseted base plate with anchor bolts":
        "beamdrum:beamdrum pad:pier flange:pier leg:pier anchor:flange anchor:pier basefin:flange basefin:leg",
    "machine house: floor channel on the rails, corner trims, gable roof with rakes, ridge, seams and vent":
        "house:houseskirt houseskirt:rail grate:houseskirt catbrk:houseskirt corner:house "
        "corner:houseskirt corner:houseroof houseroof:rakeboard house:rakeboard houseroof:ridgecap houseroof:roofseam "
        "ridgecap:roofseam winframe:winframe corner:winframe houseroof:roofvent ridgecap:roofvent roofseam:roofvent exhaust:roofseam rakeboard:ridgecap "
        "rakeboard:roofseam house:winsill winframe:winsill house:signframe signband:signframe door:houseskirt "
        "corner:signframe antenna:roofseam corner:rakeboard houseroof:houseroof rakeboard:rakeboard "
        "cabwin:winsill antenna:house corner:winsill "
        "exhaust:house exhaust:exhausthat roofvent:roofvent corner:grate corner:post corner:rail",
    "operator hut: corner boards and sill on the walls, lean-to roof with seams, stovepipe through the roof":
        "hut:hutcorner hutbase:hutcorner hutcorner:hutroof hutcorner:hutsill hut:hutsill hutbase:hutsill door:hutsill "
        "hutroof:roofseam hutroof:stovepipe hut:stovepipe stovecap:stovepipe roofseam:stovepipe hut:winsill hutwin:winsill "
        "hutcorner:winsill hutroof:rakeboard",
    "load deck: boards on edge beams, posts and joists; ramp boards between edge beams":
        "deckbeam:loaddeck deckbeam:deckpost deckpost:pad deckpost:loaddeck deckcore:pad deckcore:loaddeck "
        "loadramp:rampbeam pad:rampbeam deckbeam:rampbeam deckpost:rampbeam loaddeck:rampbeam deckbeam:loadramp "
        "deckbeam:deckbeam deckpost:loadramp",
    "cabinet doors with handle and label, a label on the house panel, a maker's plate on each front leg":
        "cabinet:cabinetdoor cabinetdoor:cabinethandle cabinetdoor:cabinetlabel hatch:hatchlabel house:hatchlabel leg:makerplate",
    "top: fins on the column's base plate, edge beams and corner posts on the bay, the mast and its guys on the lean-to":
        "colfin:column colfin:colplate baybeam:liftiebay baybeam:baypost baypost:liftiebay baybeam:baybeam baybeam:crest "
        "baybeam:rail baybeam:post baybeam:kick wxmast:roofseam guy:roofseam guy:hutroof baybeam:rampup baybeam:rampdown "
        "baybeam:stake baypost:signboard",
    "conduits from the cabinet to the leg, struts from the main ladder to the rail end":
        "cabinet:conduit conduit:leg conduit:flange ladder:ladderstrut ladderstrut:railcap ladderstrut:rail",
}

_NOT_WALKABLE = (
    ("houseroof", "the machine house gable roof: a sheet roof, no access"),
    ("ridgecap", "the ridge cap: sheet"), ("roofvent", "the ridge vent: sheet"),
    ("pier_", "the leg piers: 0.25 m concrete blocks under the base plates"),
    ("houseskirt", "the floor channel under the machine house: steel"),
    ("loadramp", "the walking ramp: a slope, not a level surface (M_RAMPS checks its slope, width and ends)"),
)

_DENSITY = {
    "house": 1.6, "houseroof": 1.3, "hutroof": 1.2, "pier_": 0.9, "loaddeck": 1.4, "loadramp": 1.3, "deckbeam": 0.8,
    "rampbeam": 0.8, "deckpost": 0.5, "deckcore": 0.3, "corner": 0.7, "hutcorner": 0.8, "hutsill": 0.6, "rakeboard": 0.7,
    "roofseam": 0.5, "ridgecap": 0.7, "winsill": 0.6, "signframe": 0.6, "stovepipe": 0.6, "stovecap": 0.5,
    "roofvent": 0.6, "conduit": 0.5, "ladderstrut": 0.5, "anchor": 0.6, "basefin": 0.6, "houseskirt": 0.8, "door_": 1.1,
    "grate_": 1.3, "cabinetdoor": 0.9, "cabinethandle": 0.5, "cabinetlabel": 0.8, "colfin": 0.6, "baybeam": 0.8, "baypost": 0.6, "hatchlabel": 0.8, "makerplate": 0.8,
}

EXHAUST_END = 3.15                        # x of the mouth of the exhaust pipe
_done = False


def close_wheel(L, parts):
    """The top station's bullwheel gets the inner wall of its rim, as the base has it."""
    L.sv_rim_band_m(parts)


def _liner(L, kind):
    """The rubber liner in the groove of the bullwheel. The rope runs on the carriers' arc, a hand outside the steel rim, and
    without the liner the sky shows between the two. A ridge of 20 mm height: it ends inside the rope and stays under the
    entry sheaves."""
    wx, _wy, wz = L.M_SPECS[kind].wheel
    n = 32
    ring = lambda r, z: [(wx + r * math.cos(2 * math.pi * k / n), r * math.sin(2 * math.pi * k / n), wz + z) for k in range(n)]
    v = ring(LINER_IN, -LINER_H) + ring(L.M_TORUS_R - 0.012, 0.0) + ring(LINER_IN, LINER_H)
    bm = bmesh.new()
    vs = [bm.verts.new(p) for p in v]
    for o, up in ((0, -1.0), (n, 1.0)):
        for k in range(n):
            j = (k + 1) % n
            fc = bm.faces.new((vs[o + k], vs[o + j], vs[o + n + j], vs[o + n + k]))
            fc.normal_update()
            if fc.normal.z * up < 0.0:
                fc.normal_flip()
    return [(L._mbm_obj("spoke_liner", bm), "rubber")]


def install(L):
    """Extend the tables of lift_terminal once per process (the builder and every contract read them)."""
    global _done
    if _done:
        return
    _done = True
    L.M_LOADROOM = dict(L.M_LOADROOM, ramp_x=RAMP_X)
    L.M_CONTACTS = {**L.M_CONTACTS, **_CONTACTS}
    L.M_WALK = tuple(p for p in L.M_WALK if p != "houseroof")
    L.M_NOT_WALKABLE = L.M_NOT_WALKABLE + _NOT_WALKABLE
    L.M_LOD1_DELETE = L.M_LOD1_DELETE + _LOD1_GONE
    L.M_LOD2_DELETE = tuple(p for p in L.M_LOD2_DELETE if p != "houseroof") + _LOD1_GONE + _LOD2_GONE
    L.M_BEVEL_EXCLUDE = L.M_BEVEL_EXCLUDE + ("house", "hutroof", "hutcorner", "hutsill")
    L.M_BEVEL_EXCLUDE += ("crest", "rampup", "rampdown", "liftiebay")        # rounded edges leave a slot where two slabs meet
    L.TP1_DENSITY = {**L.TP1_DENSITY, **_DENSITY}
    L.TP1_RIG_LOD0_CAP = {**L.TP1_RIG_LOD0_CAP, "drive": LOD0_CAP, "return": TOP_CAP}
    L.TP1_ROLES = {**L.TP1_ROLES, "hutdoor": "paint_metal", "sheet": "galv", "zinc": "galv",
                   "wheelpaint": "paint_metal", "elecgray": "paint_metal", "deckwood": "timber"}
    L.TP1_TONE = {**L.TP1_TONE,
                  "sheet": dict(mottle_m=0.60, mottle_stretch=2.0, mottle_amp=0.05, mottle_smooth=0.08),
                  "deckwood": dict(mottle_m=0.30, mottle_stretch=5.0, mottle_amp=0.09, mottle_smooth=0.04),
                  "hutclad": dict(mottle_m=0.80, mottle_amp=0.06, mottle_smooth=0.04)}


def materials(MS, L, grey):
    """The material keys that this look adds. hood = recolor slot 3 (white by default)."""
    return {
        "hood": MS(albedo=L._lin_m((0.80, 0.785, 0.75)), metal=0.0, rough=0.50, slot=3, recolor_albedo=True,
                   projection="planar"),
        "hutclad": MS(**L.TP1_HUTCLAD, tint=(1.15, 0.98, 0.80)),
        "hutdoor": MS(albedo=L._lin_m((0.10, 0.32, 0.26)), metal=0.0, rough=0.55),
        "sheet": MS(texture_set="Metal032", metres_per_tile=2.0, metal=0.25, rough=0.60, tint=(1.45, 1.36, 1.28)),
        "zinc": MS(texture_set="Metal032", metres_per_tile=1.2, metal=0.25, rough=0.55, tint=(1.62, 1.58, 1.55)),
        "wheelpaint": MS(albedo=L._lin_m((0.70, 0.71, 0.70)), metal=0.0, rough=0.50),
        "elecgray": MS(albedo=L._lin_m((0.66, 0.68, 0.67)), metal=0.0, rough=0.50),
        "deckwood": MS(texture_set="PHWoodPlanksGray", metres_per_tile=1.25, metal=0.0, tint=(3.1, 2.55, 1.95)),
    }


def details(D):
    """Relief per part prefix. The seams of the roofs are geometry, so the sheets themselves stay flat."""
    return {
        "house": D(corrugation_m=0.30, corr_depth_m=0.014), "houseroof": D(), "hutroof": D(), "hut": D(), "hutcorner": D(),
        "hutsill": D(), "houseskirt": D(), "door_house_leaf": D(seams_m=0.62, seam_depth_m=0.004, seam_axes="rings"),
        "door_hut_leaf": D(seams_m=0.62, seam_depth_m=0.004, seam_axes="rings"),
        "loaddeck": D(), "loadramp": D(),
        # safety planks 0.30 m wide with a row of raised grips: a fine bar grating is too small for the texture and blurs
        "grate_": D(seams_m=0.30, seam_axes="ribs", seam_width_m=0.035, seam_depth_m=0.008, bolt_pitch_m=0.15, bolt_r_m=0.032),
        "grate_catwalk_lip": D(), "grate_catwalkdeck_lip": D(),
        # a drawn tube with weld beads: bolts across a round column read as dents
        "leg_": D(seams_m=1.9, seam_axes="rings", seam_width_m=0.03, seam_depth_m=-0.006),
        "column": D(seams_m=1.0, seam_axes="rings", seam_width_m=0.03, seam_depth_m=-0.006),
        "rail_n": D(seams_m=2.4, seam_axes="rings", seam_width_m=0.03, seam_depth_m=0.003),
        "rail_p": D(seams_m=2.4, seam_axes="rings", seam_width_m=0.03, seam_depth_m=0.003),
    }


# ---- small builders ------------------------------------------------------------------------------------------------

def _poly(L, name, verts, faces):
    bm = bmesh.new()
    vs = [bm.verts.new(v) for v in verts]
    for f in faces:
        bm.faces.new([vs[i] for i in f])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return L._mbm_obj(name, bm)


def _prism(L, name, ring, x0, x1):
    """A closed prism: `ring` = (y, z) corners, extruded along x."""
    n = len(ring)
    v = [(x0, y, z) for y, z in ring] + [(x1, y, z) for y, z in ring]
    f = [tuple(range(n)), tuple(range(n, 2 * n))] + [(k, (k + 1) % n, n + (k + 1) % n, n + k) for k in range(n)]
    return _poly(L, name, v, f)


def _gable(y, z0=EAVE_Z):
    """The underside height of the gable roof at lateral y."""
    return z0 + (1.25 - abs(y)) * math.tan(math.radians(ROOF_DEG))


def _seam(L, name, a, b, w=0.05, h=0.05, up=(0.0, 0.0, 1.0)):
    """A standing seam: an open inverted V along a -> b (4 triangles)."""
    from mathutils import Vector
    a, b, up = Vector(a), Vector(b), Vector(up).normalized()
    d = (b - a).normalized()
    s = d.cross(up).normalized() * (w / 2.0)
    bm = bmesh.new()
    A = [bm.verts.new(p) for p in (a - s, a + up * h, a + s)]
    B = [bm.verts.new(p) for p in (b - s, b + up * h, b + s)]
    for k in (0, 1):
        f = bm.faces.new((A[k], A[k + 1], B[k + 1], B[k]))
        f.normal_update()
        if f.normal.dot(up) < 0.0:
            f.normal_flip()
    return L._mbm_obj(name, bm)


def _beam(L, name, a, b, w, h):
    """A box beam from a to b (its axis), w across and h in height."""
    from mathutils import Vector
    a, b = Vector(a), Vector(b)
    d = (b - a).normalized()
    s = d.cross(Vector((0, 0, 1))).normalized() * (w / 2.0)
    u = s.cross(d).normalized() * (h / 2.0)
    v = [p + i * s + j * u for p in (a, b) for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    return _poly(L, name, v, [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)])


# ---- the parts -----------------------------------------------------------------------------------------------------

def _legs(L, B):
    out = []
    ph = B["pad_h"]
    for tag, lx, ztop in (("f", B["front_x"], B["beam_front"][2]), ("b", B["back_x"], B["beam_back"][2])):
        for side, s in (("n", -1.0), ("p", 1.0)):
            ly = s * B["leg_y"]
            nm = f"{tag}_{side}"
            r, a, b = B["leg_r"], 0.47, 0.42
            v = [(lx + i * a, ly + j * a, ph) for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            v += [(lx + i * q, ly + j * q, z) for q, z in ((a, PIER_TOP - 0.05), (b, PIER_TOP))
                  for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            f = [(8, 9, 10, 11)] + [(o + k, o + (k + 1) % 4, o + 4 + (k + 1) % 4, o + 4 + k) for o in (0, 4) for k in range(4)]
            pier = _poly(L, f"pier_{nm}", v, f)
            for p in pier.data.polygons:          # an open shell: outward by the center of the pier
                n, c = p.normal, p.center
                if n.x * (c.x - lx) + n.y * (c.y - ly) + (n.z if abs(n.z) > 0.9 else 0.0) < 0.0:
                    p.flip()
            out.append((pier, "concrete"))
            out.append((L._mcyl(f"leg_{nm}", (lx, ly, PIER_TOP + 0.03), (lx, ly, ztop), r, 16, "top"), "paint1"))
            out.append((L._mbox(f"flange_leg_{nm}", lx - 0.38, lx + 0.38, ly - 0.38, ly + 0.38, PIER_TOP, PIER_TOP + 0.04,
                                drop=("-Z",)), "paint1"))
            for k, (i, j) in enumerate(((-1, -1), (1, -1), (1, 1), (-1, 1))):
                px, py = lx + i * 0.31, ly + j * 0.31
                out.append((L._mcyl(f"anchor_{nm}_{k}", (px, py, PIER_TOP + 0.03), (px, py, PIER_TOP + 0.12), 0.035, 6,
                                    "top"), "galv"))
            for k, (i, j) in enumerate(((1, 0), (-1, 0), (0, 1), (0, -1))):
                q0, q1, t, z0, z1 = r - 0.02, 0.37, 0.015, PIER_TOP + 0.035, PIER_TOP + 0.36
                P = [(q0, z0), (q1, z0), (q1, z0 + 0.05), (q0, z1)]
                v = [(lx + i * q + j * e * t, ly + j * q + i * e * t, z) for e in (-1, 1) for q, z in P]
                out.append((_poly(L, f"basefin_{nm}_{k}", v, [(0, 1, 2, 3), (4, 5, 6, 7), (2, 3, 7, 6), (1, 2, 6, 5)]),
                            "paint1"))
    # the ends of the front portal beam: a short stub, a bolted cover plate and its boss
    zc = (B["beam_front"][2] + B["beam_front"][3]) / 2.0
    for side, s in (("n", -1.0), ("p", 1.0)):
        for k, (y0, y1, r, segs, caps) in enumerate(((-0.02, 0.24, 0.22, 12, "none"), (0.24, 0.29, 0.29, 14, "both"),
                                                     (0.285, 0.35, 0.10, 8, "both"))):
            out.append((L._mcyl(f"beamdrum_{side}{k}", (B["front_x"], s * (B["beam_y"] + y0), zc),
                                (B["front_x"], s * (B["beam_y"] + y1), zc), r, segs, caps), "galv" if k == 2 else "paint1"))
    return out


def _band(L, plane, c, n, cuts, v0, v1, tag):
    """A row of house windows as one band: one frame, and a mullion between two panes at each inner cut."""
    out = [(L._frame_ring(f"winframe_{tag}", plane, c, n, cuts[0], cuts[-1], v0, v1, w=0.06, d=0.045), "darksteel")]
    for k, (a, b) in enumerate(zip(cuts, cuts[1:])):
        a, b = a + (0.03 if k else 0.0), b - (0.03 if k < len(cuts) - 2 else 0.0)
        out.append((L._pane(f"cabwin_{tag}{k}", plane, c, n, a, b, v0, v1), "glass"))
    lo, hi = sorted((c, c + n * 0.045))
    back = ("-" if n > 0 else "+") + plane.upper()
    for k, q in enumerate(cuts[1:-1]):
        box = (lo, hi, q - 0.03, q + 0.03) if plane == "x" else (q - 0.03, q + 0.03, lo, hi)
        out.append((L._mbox(f"winframe_{tag}m{k}", *box, v0, v1, drop=(back, "-Z", "+Z")), "darksteel"))
    out.append((_sill(L, f"winsill_house_{tag}", plane, c, n, cuts[0], cuts[-1], v0), "paint1"))
    return out


def _windows(L, tag_prefix, plane, c, n, a, b, v0, v1, tag):
    out = [(L._pane(f"{tag_prefix}_{tag}", plane, c, n, a, b, v0, v1), "glass"),
           (L._frame_ring(f"winframe_{tag_prefix}{tag}", plane, c, n, a, b, v0, v1, w=0.06, d=0.045), "darksteel")]
    return out


def _sill(L, name, plane, c, n, a, b, z):
    lo, hi = sorted((c - n * 0.01, c + n * 0.09))
    if plane == "x":
        return L._mbox(name, lo, hi, a - 0.10, b + 0.10, z - 0.10, z - 0.055)
    return L._mbox(name, a - 0.10, b + 0.10, lo, hi, z - 0.10, z - 0.055)


def _house(L, B):
    hx0, hx1, hw, hz0, _hz1 = B["house"]
    out = [(_prism(L, "house", [(-hw, hz0), (hw, hz0), (hw, EAVE_Z), (0.0, _gable(0.0)), (-hw, EAVE_Z)], hx0, hx1), "hood")]
    out.append((L._mbox("houseskirt", hx0 - 0.04, hx1 + 0.04, -hw - 0.04, hw + 0.04, hz0 - 0.13, hz0 + 0.015), "paint1"))
    for k, (x, y) in enumerate(((hx0, -hw), (hx1, -hw), (hx1, hw), (hx0, hw))):
        sx, sy = (-1 if x == hx0 else 1), (-1 if y < 0 else 1)
        xs, ys = sorted((x + sx * 0.025, x - sx * 0.09)), sorted((y + sy * 0.025, y - sy * 0.09))
        out.append((L._mbox(f"corner_{k}", xs[0], xs[1], ys[0], ys[1], hz0 + 0.01, EAVE_Z + 0.0, drop=("-Z",)), "paint1"))
    # roof: two sheets, one closed prism each side of the ridge
    ox0, ox1, oy = hx0 - ROOF_OVER, hx1 + ROOF_OVER, hw + ROOF_OVER
    t = ROOF_T / math.cos(math.radians(ROOF_DEG))
    out.append((_prism(L, "houseroof", [(-oy, _gable(oy)), (0.0, _gable(0.0)), (oy, _gable(oy)), (oy, _gable(oy) + t),
                                        (0.0, _gable(0.0) + t), (-oy, _gable(oy) + t)], ox0, ox1), "sheet"))
    a = math.radians(ROOF_DEG)
    for s, tag in ((-1.0, "n"), (1.0, "p")):
        for k in range(10):
            x = ox0 + 0.33 + k * (ox1 - ox0 - 0.66) / 9.0
            out.append((_seam(L, f"roofseam_{tag}{k}", (x, s * 0.12, _gable(0.12) + t - 0.004), (x, s * oy, _gable(oy) + t - 0.004),
                              up=(0.0, s * math.sin(a), math.cos(a))), "sheet"))
    # rake boards: one chevron at each end, so no notch opens at the peak
    h, ye = 0.105 / math.cos(a), oy + 0.02
    z = lambda y: _gable(y) + t / 2.0 - 0.03
    for ex, e in ((ox0, -1.0), (ox1, 1.0)):
        x = ex + e * 0.02
        out.append((_prism(L, f"rakeboard_{'f' if e < 0 else 'b'}", [
            (-ye, z(ye) - h), (0.0, z(0.0) - h), (ye, z(ye) - h), (ye, z(ye) + h), (0.0, z(0.0) + h), (-ye, z(ye) + h)],
            x - 0.0225, x + 0.0225), "paint1"))
    # the ridge cap: a closed chevron over the ends of the seams and over the peaks of the rake boards
    zw, z0 = _gable(CAP_W) + t, _gable(0.0) + t
    out.append((_prism(L, "ridgecap", [(-CAP_W, zw - 0.01), (0.0, z0 - 0.01), (CAP_W, zw - 0.01), (CAP_W, zw + CAP_UP), (0.0, z0 + CAP_UP),
                                       (-CAP_W, zw + CAP_UP)], ox0 - 0.046, ox1 + 0.046), "paint1"))
    # ridge vent
    zr = _gable(0.0) + t
    out.append((L._mcyl("roofvent_0", (0.9, 0.0, zr - 0.05), (0.9, 0.0, zr + 0.26), 0.15, 10, "none"), "galv"))
    out.append((L._mcyl("roofvent_1", (0.9, 0.0, zr + 0.26), (0.9, 0.0, zr + 0.34), 0.23, 10, "both"), "galv"))
    # windows: one band per side at one height, the widest one on the wall that looks down the line
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        out += _band(L, "y", s * hw, s, (2.30, 3.16, 4.02), 6.25, 7.20, tag)
        out.append((L._frame_ring(f"signframe_{tag}", "y", s * hw, s, -1.20, 0.55, 6.35, 6.35 + L.sign_layout_m()["H"], w=0.05,
                                  d=0.04), "darksteel"))
    out += _band(L, "x", hx0, -1.0, (-1.05, -0.35, 0.35, 1.05), 6.25, 7.20, "mx")
    out += _band(L, "x", hx1, 1.0, (-1.00, 0.0, 1.00), 6.25, 7.20, "px")
    return out


def _shed(L, box, bh, zf, zb, front, wins, stove):
    """The operator hut: walls, corner boards, sills, windows and a lean-to roof that falls away from the riders. front = the
    riders' side (-1 = y0, 1 = y1), zf / zb = the wall tops at the front and the back. Returns (parts, height of the walls at y)."""
    x0, x1, y0, y1 = box
    yf, yb = (y0, y1) if front < 0 else (y1, y0)
    sl = (zb - zf) / (yb - yf)
    top = lambda y: zf + (y - yf) * sl
    out = [(_prism(L, "hut", [(y0, bh), (y1, bh), (y1, top(y1)), (y0, top(y0))], x0, x1), "hutclad")]
    L._drop_bottom(out[0][0])
    for k, (x, y) in enumerate(((x0, y0), (x1, y0), (x1, y1), (x0, y1))):
        sx, sy = (-1 if x == x0 else 1), (-1 if y == y0 else 1)
        xs, ys = sorted((x + sx * 0.03, x - sx * 0.10)), sorted((y + sy * 0.03, y - sy * 0.10))
        out.append((L._mbox(f"hutcorner_{k}", xs[0], xs[1], ys[0], ys[1], bh, top(y) + 0.02, drop=("-Z", "+Z")), "paint1"))
    for k, (a, b, c, d) in enumerate(((x0 + 0.10, x1 - 0.10, y0 - 0.03, y0 + 0.02), (x0 + 0.10, x1 - 0.10, y1 - 0.02, y1 + 0.03),
                                      (x0 - 0.03, x0 + 0.02, y0 + 0.10, y1 - 0.10))):
        out.append((L._mbox(f"hutsill_{k}", a, b, c, d, bh, bh + 0.17, drop=("-Z",)), "paint1"))
    for tag, plane, c, n, a, b, v0, v1 in wins:
        out += _windows(L, "hutwin", plane, c, n, a, b, v0, v1, tag)
        out.append((_sill(L, f"winsill_{tag}", plane, c, n, a, b, v0), "paint1"))
    ox0, ox1 = x0 - HUT_OVER, x1 + HUT_OVER
    oy0, oy1 = y0 - (0.32 if front < 0 else HUT_OVER), y1 + (HUT_OVER if front < 0 else 0.32)
    t = 0.08
    out.append((_prism(L, "hutroof", [(oy0, top(oy0)), (oy1, top(oy1)), (oy1, top(oy1) + t), (oy0, top(oy0) + t)], ox0, ox1),
                "sheet"))
    for k in range(5):
        x = ox0 + 0.12 + k * (ox1 - ox0 - 0.24) / 4.0
        out.append((_seam(L, f"roofseam_h{k}", (x, oy0, top(oy0) + t - 0.004), (x, oy1, top(oy1) + t - 0.004),
                          up=(0.0, -sl, 1.0)), "sheet"))
    for s, x in (("a", ox0 - 0.015), ("b", ox1 + 0.015)):
        out.append((_beam(L, f"rakeboard_h{s}", (x, oy0 - 0.01, top(oy0) + 0.02), (x, oy1 + 0.01, top(oy1) + 0.02), 0.04, 0.16),
                    "paint1"))
    of = oy0 if front < 0 else oy1
    a, b = sorted((of + front * 0.03, of - front * 0.01))
    out.append((L._mbox("rakeboard_hf", ox0, ox1, a, b, top(of) - 0.06, top(of) + t - 0.005), "paint1"))
    px, py = stove
    out.append((L._mcyl("stovepipe", (px, py, top(py) - 0.05), (px, py, top(py) + 0.95), 0.07, 8, "none"), "galv"))
    out.append((L._mcyl("stovecap", (px, py, top(py) + 0.98), (px, py, top(py) + 1.04), 0.13, 8, "both"), "galv"))
    out.append((L._mcyl("stovepipe_neck", (px, py, top(py) + 0.92), (px, py, top(py) + 0.99), 0.05, 6, "none"), "galv"))
    return out, top


def _hut(L, B):
    x0, x1, y0, y1 = B["hut"]
    wins = [(tag, plane, c, n, a, b, 1.10, 2.05) for tag, plane, c, n, a, b in (
        ("my", "y", y0, -1.0, -1.88, -0.52), ("mx", "x", x0, -1.0, 4.58, 5.72), ("py", "y", y1, 1.0, -1.88, -0.52))]
    return _shed(L, B["hut"], B["hutbase"][4], HUT_FRONT_Z, HUT_BACK_Z, -1.0, wins, (-1.70, 5.55))[0]


def _top(L):
    """The parts of the top station: the booth of the base hut, its mast, the fins of the column and the edge of the bay."""
    T = L.M_TOP
    cz = T["crest_z"]
    x0, x1, y0, y1 = T["hut"]
    h0 = cz + T["slab"]
    xm, ym = (x0 + x1) / 2.0, (y0 + y1) / 2.0
    wins = [("py", "y", y1, 1.0, x0 + 0.20, x1 - 0.20, h0 + 0.90, h0 + 1.75), ("mx", "x", x0, -1.0, y0 + 0.20, y1 - 0.20, h0 + 0.90, h0 + 1.75),
            ("my", "y", y0, -1.0, x0 + 0.20, x1 - 0.20, h0 + 0.90, h0 + 1.75)]
    out, top = _shed(L, T["hut"], h0, TOP_FRONT_Z, TOP_BACK_Z, 1.0, wins, (xm + 0.35, y0 + 0.22))
    # the anemometer mast keeps its height, its foot and its guys follow the lean-to
    zr = h0 + T["hut_h"] + 0.08
    out.append((L._mcyl("wxmast", (xm, ym, top(ym) + 0.05), (xm, ym, zr + 3.00), 0.03, 6, "top"), "galv"))
    for k, (gx, gy) in enumerate(((x0 - 0.05, y0 - 0.05), (x1 + 0.05, y0 - 0.05), (x1 + 0.05, y1 + 0.05), (x0 - 0.05, y1 + 0.05))):
        out.append((L._mcyl(f"guy_{k}", (xm, ym, zr + 2.40), (gx, gy, top(gy) + 0.075), 0.006, 3, "none"), "galv"))
    # fins between the column and its base plate
    cw, cd = T["column"]
    z0, t = cz + 0.035, 0.015
    k = 0
    for axis, half, offs in (("x", cw / 2.0, (-0.27, 0.27)), ("y", cd / 2.0, (-0.30, 0.30))):
        for s in (-1.0, 1.0):
            for o in offs:
                P = [(half - 0.02, z0), (half + 0.14, z0), (half + 0.14, z0 + 0.05), (half - 0.02, z0 + 0.38)]
                v = [(s * q, o + e * t, z) if axis == "x" else (o + e * t, s * q, z) for e in (-1, 1) for q, z in P]
                out.append((_poly(L, f"colfin_{k}", v, [(0, 1, 2, 3), (4, 5, 6, 7), (2, 3, 7, 6), (1, 2, 6, 5)]), "paint1"))
                k += 1
    # the bay is a board deck: edge beams and corner posts on its three free sides
    bx0, bx1, by0, by1 = T["bay"]
    for tag, a, b, c, d in (("f", bx0 - 0.05, bx0 + 0.05, by0 + 0.05, by1 - 0.01), ("b", bx1 - 0.05, bx1 + 0.05, by0 + 0.05, by1 - 0.01),
                            ("n", bx0 - 0.05, bx1 + 0.05, by0 - 0.05, by0 + 0.05)):
        zb = max(cz - 0.20, 0.06 + L.sign_layout_m()["H"] + 0.015) if tag == "f" else cz - 0.20      # clear of the sign
        out.append((L._mbox(f"baybeam_{tag}", a, b, c, d, zb, cz - 0.012), "deckwood"))
    for k, (x, y) in enumerate(((bx0, by0), (bx1, by0))):
        out.append((L._mbox(f"baypost_{k}", x - 0.07, x + 0.07, y - 0.07, y + 0.07, 0.0, cz - 0.19, drop=("-Z", "+Z")), "deckwood"))
    return out


def _deck(L, B):
    x0, x1, y0, y1, z = B["deck"]
    ph = B["pad_h"]
    out = [(L._mbox("loaddeck", x0, x1, y0, y1, z - 0.07, z), "deckwood"),
           (L._mbox("deckcore", x0 + 0.40, x1 - 0.02, y0 + 0.40, y1 - 0.40, ph, z - 0.06, drop=("-Z", "+Z")), "rubber")]
    ra, rb, rw = x1 + 0.004, B["ramp_x"], 0.045            # clear of the deck and of the edge beams: no shared corners
    out.append((_poly(L, "loadramp", [(ra, y0 + rw, ph), (rb, y0 + rw, ph), (ra, y0 + rw, z - 0.002), (ra, y1 - rw, ph),
                                      (rb, y1 - rw, ph), (ra, y1 - rw, z - 0.002)],
                      [(0, 1, 2), (3, 4, 5), (1, 2, 5, 4), (0, 2, 5, 3)]), "deckwood"))
    for tag, a, b, c, d in (("n", x0 - 0.02, x1, y0 - 0.05, y0 + 0.05), ("p", x0 - 0.02, x1, y1 - 0.05, y1 + 0.05),
                            ("f", x0 - 0.05, x0 + 0.05, y0 + 0.05, y1 - 0.05)):
        out.append((L._mbox(f"deckbeam_{tag}", a, b, c, d, z - 0.25, z - 0.012), "deckwood"))
    for tag, y in (("n", y0 + 0.02), ("p", y1 - 0.02), ("m", (y0 + y1) / 2.0)):
        for k, x in enumerate((x0 + 0.06, 0.2, x1 - 0.08) if tag != "m" else (x0 + 0.06,)):
            out.append((L._mbox(f"deckpost_{tag}{k}", x - 0.06, x + 0.06, y - 0.06, y + 0.06, ph, z - 0.20,
                                drop=("-Z", "+Z")), "deckwood"))
    for tag, y in (("n", y0), ("p", y1)):
        a, b = (x1, y, z - 0.07), (B["ramp_x"] - 0.05, y, ph + 0.05)
        out.append((_beam(L, f"rampbeam_{tag}", a, b, 0.10, 0.16), "deckwood"))
    return out


def _fittings(L, B):
    out = []
    for k, z in enumerate((0.95, 1.10)):
        out.append((L._mcyl(f"conduit_{k}", (-2.36, -3.30, z), (B["front_x"] + 0.25, -3.32, z), 0.03, 6, "none"), "galv"))
    lx = B["ladder_x"]
    for s, y in (("a", 1.52), ("b", 1.98)):
        out.append((L._mcyl(f"ladderstrut_{s}", (lx, y, 3.10), (B["rail_x"][1] + 0.03, 1.22 + (0.10 if s == "b" else 0.0), 4.72),
                            0.022, 5, "none"), "galv"))
    return out


def _cabinets(L, B):
    """Doors, handles and labels on the pad cabinet, a label on the panel in the house wall, a plate on each front leg."""
    ph, out = B["pad_h"], []
    for s, y, tag in ((1.0, -3.00, "p"), (-1.0, -3.50, "n")):
        back = "-Y" if s > 0 else "+Y"

        def plate(name, x0, x1, z0, z1, a, b):
            lo, hi = sorted((y + s * a, y + s * b))
            return L._mbox(f"{name}_{tag}", x0, x1, lo, hi, ph + z0, ph + z1, drop=(back,))
        out += [(plate("cabinetdoor", -2.35, -1.55, 0.08, 1.33, -0.002, 0.018), "elecgray"),
                (plate("cabinethandle", -1.66, -1.62, 0.62, 0.86, 0.016, 0.050), "darksteel"),
                (plate("cabinetlabel", -2.09, -1.87, 0.92, 1.12, 0.016, 0.024), "safety_yellow")]
    hw = B["house"][2]
    out.append((L._mbox("hatchlabel", 1.60, 1.78, -hw - 0.012, -hw + 0.005, 6.62, 6.78, drop=("+Y",)), "safety_yellow"))
    for side, s in (("n", -1.0), ("p", 1.0)):
        x, y = B["front_x"] - B["leg_r"], s * B["leg_y"]
        out.append((L._mbox(f"makerplate_{side}", x - 0.012, x + 0.05, y - 0.13, y + 0.13, 2.05, 2.23, drop=("+X",)), "galv"))
    return out


def _machine_key(name, key):
    """The material of a machine part that does not wear the paint of the frame."""
    if name.startswith("sheave_hold_") and key == "paint1":
        return "zinc"
    if name.startswith("sheave_bull") or name.startswith("spoke_") and key == "galv":
        return "wheelpaint"
    if name.startswith(("cabinet", "hatch_")):
        return "elecgray"
    if name == "liftiebay":
        return "deckwood"
    return key


def _seat_chevrons(o, face):
    """Lay a hazard plate on the end of a beam: close to the face and inside its rounded edges."""
    m = o.matrix_world
    inv = m.inverted()
    for v in o.data.vertices:
        p = m @ v.co
        p.x = math.copysign(face + 0.35 * (abs(p.x) - face), p.x)
        p.y *= 0.103 / 0.125
        v.co = inv @ p


def rebuild(L, parts, kind="drive"):
    """Swap the parts of build_base_m / build_top_m for the parts of this look. Returns [(obj, material key)] (names stay
    unique)."""
    import bpy
    bpy.context.view_layer.update()
    out = []
    if kind != "drive":
        for o, k in parts:
            if o.name == "hut" or o.name.startswith(TOP_DROP):
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            if o.name.startswith("chev_deck"):
                _seat_chevrons(o, L.M_TOP["deck_r"])
            out.append((o, _machine_key(o.name, k)))
        return out + _top(L) + _liner(L, kind)
    B = L.m_base()
    for o, k in parts:
        n = o.name
        gone = n in DROP_EXACT or (n.startswith(DROP) and not n.startswith("ladder_main"))
        gone = gone or n.startswith(("flange_leg", "leg_")) or "_bolt" in n and "leg" in n
        if gone and "gusset" not in n:
            bpy.data.objects.remove(o, do_unlink=True)
            continue
        if n == "exhausthat":                  # the cap sits on the pipe's mouth
            m = o.matrix_world
            x = max((m @ v.co).x for v in o.data.vertices)
            o.data.transform(m.inverted() @ Matrix.Translation((EXHAUST_END + 0.02 - x, 0.0, 0.0)) @ m)
        out.append((o, _machine_key(n, k)))
    out += _legs(L, B) + _house(L, B) + _hut(L, B) + _deck(L, B) + _fittings(L, B) + _cabinets(L, B) + _liner(L, kind)
    return out
