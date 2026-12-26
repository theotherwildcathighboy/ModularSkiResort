"""
The shell look of the gondola stations (lift_terminal_detach.py --gondola --look shell, both ends).

The glazed hall stays: portals, cabin path, plinth, entries, platforms, operator room, lot. Its shallow roof on deep eaves
is replaced by the body of the detachable stations (lift_detach_shell):
- the dark ribbed skin over a round shoulder, its foot straight above a painted band
- the band runs around the hall over the glass and carries the lift sign; its underside has light boards and the eave lights
- a light frame at both ends with glazing up to the crown; the back end leans to the rope side

Seam form (--seam): two stations back to back, lot edge on lot edge, are the halves of one long hall (a mid station). Both
halves get the same ridge height, and the shell runs straight on to the lot's edge. The end there is flat and has nothing in
front of it: it vanishes between two halves, and a half that stands alone is still closed.

The crown circle is the generator's own (arch), so the roof ladder and the wind mast follow it. All contracts of the
generator run on the result.
"""
import math

import lift_detach_shell as S

EAVE = 0.40                 # half width of the skin past the wall
RISE = 1.90                 # crown above z_top
HEAD_DROP = 1.75            # glass head below z_top; the band starts there
SHOULDER_R = 0.90
SHOULDER_SEGS = 5
SEGS = 22                   # of the whole section: the crown is shallow, so 12 on it stay within 1 cm of the curve
BAND_IN = 0.03              # the band stands this far inside the skin's foot
EDGE_H = 0.14               # dark lower edge of the band
SIGN_DROP = 1.12            # sign center below z_top
FRAME_X = 0.15              # the front frame's plane in front of the nose
FRAME_W = 0.35
HOOD = 0.40                 # depth of the light hood behind the front frame
BACK_OUT, BACK_IN = 0.35, 0.50      # the back frame: past the back wall at the band, inside it at the crown
LEAN_FROM = 0.56            # the lean starts this far below z_top, at the top of the band
MULLIONS = (-4.5, -3.0, -1.5, 0.0, 1.5, 3.0, 4.5)
LOD0_TARGET = {"base": 12600, "top": 9900}

LOD1_GONE = ("batten_", "skinrib_", "ledgeback_")
LOD2_GONE = ("belt_", "eavesof_", "stepback_", "awning_", "awningrod_", "doorpost_", "doorhead_", "comm", "wx", "lfoot_")
DENSITY = {"batten_": 0.4, "skinrib_": 0.35, "belt_": 0.5, "endframe_": 0.6, "endglass_": 0.4, "endmull_": 0.4, "hood_": 0.7,
           "band_": 0.9, "bandfoot_": 0.6, "ledgeback_": 0.2, "stonebase_": 1.9}
ROLES = {"skin": "paint_metal", "bronze": "paint_metal", "trim": "paint_metal", "soffitwood": "timber"}

FLATTEN = dict(prefixes=("eavesof_",), radius_m=0.25, dark=0.15, light=0.20)       # the texture is coarse here: plain boards
WEATHER_STEPS = (0.20, 0.30, 0.40)

HALL = "dark"                # set by install: the frame of the glass hall. light = the paint of the end frames
SEAM = False                # set by install
SEAM_TOP_CAP = 10500        # the top half's roof is 5 m longer than the top station's
SEAM_X = 16.0               # the lot's edge
SEAM_Z_TOP = 7.60           # both halves: the top's own height. The base keeps 2.0 m over its machine deck

_saved = {}


def install(D, kind, seam=False, hall="dark"):
    """Set the tables that the builders and the contracts read. Every call starts from the generator's own values."""
    global SEAM, HALL
    SEAM, HALL = seam, hall
    names = ("LOD1_DELETE", "LOD2_DELETE", "GD_TEXPASS_DENSITY", "MATERIALS", "GD_EAVE", "GD_ROOF_RISE", "GD_HEAD_DROP",
             "BEVEL_EXCLUDE", "GD_SIDE_SIGN_Z", "GD_BACK_SIGN_Z", "GD_LOD0_TARGET_PASS", "roof_extent", "GD_WEATHER", "GD_Z_TOP", "GD_TOP_CAP")
    if not _saved:
        _saved.update({n: getattr(D, n) for n in names})
    D.GD_Z_TOP = {k: SEAM_Z_TOP for k in _saved["GD_Z_TOP"]} if seam else _saved["GD_Z_TOP"]
    D.LOD1_DELETE = _saved["LOD1_DELETE"] + LOD1_GONE
    D.LOD2_DELETE = _saved["LOD2_DELETE"] + LOD1_GONE + LOD2_GONE
    D.GD_TEXPASS_DENSITY = {**_saved["GD_TEXPASS_DENSITY"], **DENSITY}
    D.BEVEL_EXCLUDE = _saved["BEVEL_EXCLUDE"] + ("stonebase_",)       # its walls meet flush at the corners: rounded edges leave a groove
    D.GD_EAVE, D.GD_ROOF_RISE, D.GD_HEAD_DROP = EAVE, RISE, HEAD_DROP
    D.GD_SIDE_SIGN_Z = D.GD_BACK_SIGN_Z = round(D.GD_Z_TOP[kind] - SIGN_DROP, 4)
    D.GD_LOD0_TARGET_PASS = {**LOD0_TARGET, "top": SEAM_TOP_CAP} if seam else LOD0_TARGET
    D.GD_TOP_CAP = SEAM_TOP_CAP if seam else _saved["GD_TOP_CAP"]
    D.roof_extent = extent
    calm = tuple((q, {"scale": 0.35}) for q in ("endframe_", "endmull_", "belt_", "hood_"))
    calm += (("eavesof_", {"rust": 0.0, "scale": 0.35}), ("band_", {"rust": 0.0, "edge": 0.0}))
    D.GD_WEATHER = {**_saved["GD_WEATHER"], "overrides": tuple(_saved["GD_WEATHER"]["overrides"]) + calm}
    MS = D._MS
    D.MATERIALS = {
        **_saved["MATERIALS"],
        "skin": MS(albedo=D._lin((0.17, 0.19, 0.21)), metal=0.0, rough=0.60),
        "bronze": MS(albedo=D._lin((0.23, 0.20, 0.17)), metal=0.0, rough=0.50),
        "trim": MS(albedo=D._lin((0.66, 0.67, 0.67)), metal=0.0, rough=0.50),
        "soffitwood": MS(texture_set="Planks021", metres_per_tile=1.54, tint=S.SOFFIT_TINT, metal=0.0, rough=0.60),
    }


def relief(D):
    """Relief that this look changes: blocks of 0.40 m with joints wide enough for the texture."""
    return {"stonebase_": D(seams_m=0.40, seam_axes="both", seam_width_m=0.035, seam_depth_m=0.012)}


def uninstall(D):
    for n, v in _saved.items():
        setattr(D, n, v)


class Body:
    """The section: the crown circle, a round shoulder on each side, straight above the band. Insets are parallel curves."""

    def __init__(self, D, p):
        self.segs = SEGS
        self.a = p.chord_half
        _pts, self.R, self.zc = D.arch(p)
        self.r = SHOULDER_R
        self.cy = self.a - self.r
        self.cz = self.zc + math.sqrt((self.R - self.r) ** 2 - self.cy ** 2)
        self.foot = self.cz
        self.t = math.atan2(self.cy, self.cz - self.zc)       # angle where the shoulder meets the crown circle

    def section(self, segs, inset=0.0):
        """[(y, z)] from -y over the crown to +y in `segs` (even) segments, the shoulders included."""
        half = []
        r, R = self.r - inset, self.R - inset
        for i in range(SHOULDER_SEGS):
            b = math.pi / 2 - (math.pi / 2 - self.t) * i / SHOULDER_SEGS
            half.append((self.cy + r * math.sin(b), self.cz + r * math.cos(b)))
        n = segs // 2 - SHOULDER_SEGS
        for i in range(n):
            b = self.t * (n - i) / n
            half.append((R * math.sin(b), self.zc + R * math.cos(b)))
        return [(-y, z) for y, z in half] + [(0.0, self.zc + R)] + half[::-1]

    def z_at(self, y, inset=0.0):
        y = abs(y)
        r, R = self.r - inset, self.R - inset
        if y <= R * math.sin(self.t):
            return self.zc + math.sqrt(R * R - y * y)
        return self.cz + math.sqrt(max(r * r - (y - self.cy) ** 2, 0.0))

    def y_at(self, z, inset=0.0):
        r, R = self.r - inset, self.R - inset
        if z >= self.zc + R * math.cos(self.t):
            return math.sqrt(max(R * R - (z - self.zc) ** 2, 0.0))
        return self.cy + math.sqrt(max(r * r - (z - self.cz) ** 2, 0.0))


def x_front(p, _z=0.0):
    return p.x_nose - FRAME_X


def x_back(p, z):
    """The back end: upright along the band (the sign stands on it), then leaning in to the crown."""
    if SEAM:
        return SEAM_X
    z0 = p.z_top - LEAN_FROM
    return p.x_back + BACK_OUT - (BACK_OUT + BACK_IN) * max(z - z0, 0.0) / (p.z_crown - z0)


def extent(p):
    return round(p.x_nose - FRAME_X + HOOD, 3), SEAM_X if SEAM else round(p.x_back - BACK_IN - 0.06, 3)


def _skin(D, p, B):
    xa, xb = extent(p)
    pts, zc, t = B.section(SEGS), B.cz - 3.0, D.ROOF_T
    out = [(o, "skin") for o, _k in D.roof_shell_slices(pts, zc, xa, xb, t)]
    for tag, x0, plane in (("nose", xa, x_front), ("back", xb, x_back)):
        if SEAM and tag == "back":
            continue
        mb = D._MB()
        for (y0, z0), (y1, z1) in zip(pts, pts[1:]):
            mb.f([(x0, y0, z0), (plane(p, z0), y0, z0), (plane(p, z1), y1, z1), (x0, y1, z1)],
                 (0.0, (y0 + y1) / 2, (z0 + z1) / 2 - zc))
        for (y, z), s in ((pts[0], -1.0), (pts[-1], 1.0)):
            mb.f([(x0, y, z), (plane(p, z), y, z), (plane(p, z - t), y, z - t), (x0, y, z - t)], (0.0, s, 0.0))
        out.append((mb.obj(f"hood_{tag}"), "trim"))
    return out + S.ribs(D, xa, xb, pts, zc)


def _band(D, p, B):
    """The painted band around both sides and the back, its dark lower edge, the belt, the boards and lights under it."""
    out = []
    L = D.gd_hall_layout(p)
    zh, zt = p.z_top - HEAD_DROP, B.foot - 0.04
    W = p.chord_half - BAND_IN
    xf = x_front(p)
    ze = zh + EDGE_H
    for nm, key, za, zb in (("band", "accent3", ze, zt), ("bandfoot", "bronze", zh, ze)):
        for s, tag in ((1.0, "p"), (-1.0, "n")):
            mb = D._MB()
            mb.f([(xf, s * W, za), (x_back(p, za), s * W, za), (x_back(p, zb), s * W, zb), (xf, s * W, zb)], (0.0, s, 0.0))
            out.append((mb.obj(f"{nm}_{tag}"), key))
        mb = D._MB()
        if SEAM and nm == "band":
            zb = B.foot                     # no belt there: the band itself closes up to the frame
        for y0, y1 in ((-W, 0.0), (0.0, W)):
            mb.f([(x_back(p, za), y0, za), (x_back(p, za), y1, za), (x_back(p, zb), y1, zb), (x_back(p, zb), y0, zb)],
                 (1.0, 0.0, 0.0))
        out.append((mb.obj(f"{nm}_back"), key))
    yi, xe = p.w_half - 0.02, x_back(p, zh)
    xs = L["outriggers_x"]
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        y0, y1 = sorted((s * yi, s * W))
        out.append((D._quad(f"eavesof_{tag}", [(xf, y0, zh), (xe, y0, zh), (xe, y1, zh), (xf, y1, zh)], (0.0, 0.0, -1.0)),
                    "soffitwood"))
        mb = D._MB()
        ya, yb = sorted((s * (p.w_half + 0.16), s * (p.w_half + 0.26)))
        for a, b in zip(xs, xs[1:]):
            if b - a - 0.4 >= 0.5:
                D._mb_box(mb, a + 0.2, b - 0.2, ya, yb, zh - 0.05, zh - 0.001, drop=("+Z",))
        out.append((mb.obj(f"lamp_eave{tag}"), "lamp"))
    out.append((D._quad("eavesof_b", [(p.x_back - 0.02, -yi, zh), (xe, -yi, zh), (xe, yi, zh), (p.x_back - 0.02, yi, zh)],
                        (0.0, 0.0, -1.0)), "soffitwood"))
    # joints on the band, clear of the sign
    a, b, _k = L["bays"][L["sign_bay"]]
    xm, half = (a + b) / 2, D.sign_layout(D.plate_digits(p))["W"] / 2 + 0.25
    js = [xm + s * (half + 2.4 * k) for k in range(12) for s in (-1.0, 1.0)]
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        y0, y1 = sorted((s * (W - 0.004), s * (W + 0.02)))
        for k, x in enumerate(x for x in sorted(js) if xf + 0.7 < x < x_back(p, zh) - 0.3):
            out.append((D._box(f"batten_{tag}{k}", x - 0.03, x + 0.03, y0, y1, ze, zt - 0.07,
                               drop=("-Y" if s > 0 else "+Y",)), "accent3"))
    # the belt under the skin's foot
    zb0, zb1 = B.foot - 0.115, B.foot - 0.005
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        y0, y1 = sorted((s * (W - 0.004), s * (p.chord_half + 0.03)))
        out.append((D._box(f"belt_{tag}", xf + 0.02, x_back(p, zb0) + (0.0 if SEAM else 0.05), y0, y1, zb0, zb1,
                           drop=("-Y" if s > 0 else "+Y",)), "trim"))
    if SEAM:
        return out
    out.append((D._box("belt_back", x_back(p, zb1) - 0.004, x_back(p, zb0) + 0.05, -W, W, zb0, zb1,
                       drop=("-X", "+Y", "-Y")), "trim"))
    return out


def _front(D, p, B):
    """The front frame: an arch over the whole face, and glazing between the nose ring beam and the crown."""
    zh = p.z_top - HEAD_DROP
    xf, xg = x_front(p), p.x_nose - 0.05
    segs = SEGS
    outer = [(-B.a, zh)] + B.section(segs) + [(B.a, zh)]
    inner = [(-B.a + FRAME_W, zh)] + B.section(segs, FRAME_W) + [(B.a - FRAME_W, zh)]
    mb = D._MB()
    for a, b, c, d in zip(outer, outer[1:], inner[1:], inner):
        mb.f([(xf, *a), (xf, *b), (xf, *c), (xf, *d)], (-1.0, 0.0, 0.0))
        mb.f([(xf, *d), (xf, *c), (p.x_nose, *c), (p.x_nose, *d)],
             (0.0, -(c[0] + d[0]) / 2, B.foot - (c[1] + d[1]) / 2))
    for s in (-1.0, 1.0):
        y0, y1 = sorted((s * B.a, s * (B.a - FRAME_W)))
        mb.f([(xf, y0, zh), (xf, y1, zh), (p.x_nose, y1, zh), (p.x_nose, y0, zh)], (0.0, 0.0, -1.0))
        y0, y1 = sorted((s * B.a, s * (p.chord_half - BAND_IN)))
        mb.f([(xf, y0, zh), (xf, y1, zh), (xf, y1, B.foot), (xf, y0, B.foot)], (1.0, 0.0, 0.0))     # its back, past the band
    out = [(mb.obj("endframe_nose"), "trim")]
    z0 = p.z_top - 0.02
    y0 = B.y_at(z0, FRAME_W)
    top = [(-y0, z0)] + [q for q in B.section(segs, FRAME_W) if q[1] > z0 + 0.02] + [(y0, z0)]
    mb, mi = D._MB(), D._MB()
    for a, b in zip(top, top[1:]):
        mb.f([(xg, 0.0, z0), (xg, *a), (xg, *b)], (-1.0, 0.0, 0.0))
        mi.f([(xg + 0.02, 0.0, z0), (xg + 0.02, *a), (xg + 0.02, *b)], (1.0, 0.0, 0.0))
    out += [(mb.obj("endglass_nose"), "glass"), (mi.obj("ledgeback_nose"), "darksteel")]
    out.append((D._box("endmull_nose_s", xg - 0.042, xg, -y0, y0, z0, z0 + 0.10, drop=("+X", "+Y", "-Y")), "trim"))
    for k, y in enumerate(MULLIONS):
        out.append((D._box(f"endmull_nose_{k}", xg - 0.05, xg, y - 0.045, y + 0.045, z0 + 0.10,
                           B.z_at(abs(y) + 0.045, FRAME_W) + 0.03, drop=("+X", "-Z", "+Z")), "trim"))
    return out


GONE = ("roof_shell", "roof_rim", "rooflining", "gable_", "ringbeam_cheek", "outrig_", "snowguard_", "gutter_", "downspout_",
        "eavesof_", "lamp_eave", "signplate_p", "signplate_q", "signplate_b")


def _hall_frame(n):
    """True when this mullion or transom of the hall is light. The corner posts and the rope side stay dark."""
    return HALL == "light" and n.startswith(("mull_", "transom_")) and not n.startswith(("mull_cf", "mull_cb", "mull_f"))


def rebuild(D, parts, p):
    """Turn the parts of the gondola station into the shell look."""
    import bpy
    bpy.context.view_layer.update()
    B = Body(D, p)
    W = p.chord_half - BAND_IN
    keep = []
    for o, k in parts:
        n = o.name
        if n.startswith(GONE):
            bpy.data.objects.remove(o, do_unlink=True)
            continue
        if n in ("signband_p", "signband_q"):               # the side signs stand on the band
            s = 1.0 if n.endswith("p") else -1.0
            for v in o.data.vertices:
                v.co.y = s * (W + 0.012)
        elif n == "signband_b":
            for v in o.data.vertices:
                v.co.x = x_back(p, v.co.z) + 0.012
        elif n in ("ringbeam_p", "ringbeam_n"):             # its outer edge follows the old roof: down behind the band
            m = o.matrix_world
            for v in o.data.vertices:
                w = m @ v.co
                if abs(w.y) > p.w_half and w.z > B.foot - 0.04:
                    v.co = m.inverted() @ w.__class__((w.x, w.y, B.foot - 0.04))
        elif n.startswith("portalframe_") or _hall_frame(n):
            k = "trim"
        keep.append((o, k))
    return (keep + _skin(D, p, B) + _band(D, p, B) + _front(D, p, B)
            + S.end_wall(D, p, B, "back", 1.0, x_back, B.foot, None, MULLIONS, 0.85, "trim"))
