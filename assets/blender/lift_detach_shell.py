"""
The shell look of the detachable quad stations (lift_terminal_detach.py --look shell, both ends).

One curved body in place of a barrel roof on a box:
- Section: the painted band stands vertical behind the sign, then a dark ribbed skin starts tangent to it and rolls over a
  round shoulder to the crown. There is no eave, so there are no gutters.
- Ends: glazing in a light frame, on a plane that leans toward the rope side at both ends. At the nose its foot stands back
  from the band and leaves a platform. The frame does not pass the nose plane: the climbing room of the nose ladder is there.
- Underside: light boards between steel edge rails along the chair slot, a dark lower edge around the body.

The legs and the huts are those of lift_detach_built. The rope, the wheel, the chair path, the deck, the lot, the sign, the
windows, the crown and the cable bracket stay. All contracts of the generator run on the result.
"""
import math

import lift_detach_built as A

CHORD_HALF = 4.53           # the skin laps the band (4.50) by 3 cm
SKIN_Z = 2.05               # skin foot above the soffit
SKIN_N = 2.2                # exponent of the superellipse (2 = ellipse, more = rounder shoulder)
BAND_TOP = 0.04             # the band ends this far below the skin foot, behind the lap
NOSE_Z = 1.27               # top of the painted nose band above the soffit
NOSE_BACK = 0.95            # the glass foot at the nose stands back this far
NOSE_OUT = 0.13             # the frame at the crown stands this far in front of the nose plane
BACK_OUT, BACK_IN = 0.08, 0.74      # the back frame: past the back plane at the skin foot, inside it at the crown
FRAME_W = 0.30              # frame width in the end plane
GLASS_IN = 0.10
BELT = (4.56, 0.115, 0.005)         # outer |y|, belt from / to below the skin foot
RIB_W, RIB_H = 0.045, 0.035
SOFFIT_TINT = (1.55, 1.62, 2.20)          # light wood; a tint that clips the red channel turns the boards yellow
MULLIONS = (-2.90, -1.45, 0.0, 1.45, 2.90)
RAIL = (0.08, 0.075)        # edge rails under the soffit: width (the rods of the hanging boards are 11 cm inside), depth

LOD0_TARGET = {"base": 11600, "top": 10100}
LOD1_GONE = ("batten_", "legfin_", "hutcorner_", "skinrib_", "undrail_", "endpost_")
LOD2_GONE = ("belt_",)
DENSITY = {"batten_": 0.4, "skinrib_": 0.35, "belt_": 0.5, "endframe_": 0.7, "legfin_": 0.5, "hutcorner_": 0.6, "undrail_": 0.4,
           "endpost_": 0.4, "ledge_": 0.4, "bandfoot_": 0.6, "hood_": 0.8}
ROLES = {**A.ROLES, "skin": "paint_metal", "bronze": "paint_metal", "soffitwood": "timber"}
CONTACTS = ((("chev_",), ("bandfoot_",)),)

_saved = {}


def install(D):
    """Set the tables that the builders and the contracts read. Every call starts from the generator's own values."""
    A.install(D)
    names = ("roof_extent", "D1_CONTACTS", "DQ_WEATHER")
    if not _saved:
        _saved.update({n: getattr(D, n) for n in names})
    D.roof_extent = lambda p: extent(p)
    D.D1_CONTACTS = _saved["D1_CONTACTS"] + CONTACTS
    D.DQ_WEATHER = {**_saved["DQ_WEATHER"], "overrides": _saved["DQ_WEATHER"]["overrides"] + tuple(
        (q, {"scale": 0.35}) for q in ("endframe_", "endmull_", "belt_", "hood_"))}
    D.DETAIL_LOD0_TARGET = LOD0_TARGET
    D.LOD1_DELETE = A._saved["LOD1_DELETE"] + LOD1_GONE
    D.LOD2_DELETE = A._saved["LOD2_DELETE"] + LOD1_GONE + LOD2_GONE
    D.DENSITY_WEIGHTS = {**A._saved["DENSITY_WEIGHTS"], **DENSITY}
    MS = D._MS
    D.MATERIALS = {
        **D.MATERIALS,
        "skin": MS(albedo=D._lin((0.17, 0.19, 0.21)), metal=0.0, rough=0.60),
        "soffitwood": MS(texture_set="Planks021", metres_per_tile=1.54, tint=SOFFIT_TINT, metal=0.0, rough=0.60),
        "bronze": MS(albedo=D._lin((0.23, 0.20, 0.17)), metal=0.0, rough=0.50),
    }


def uninstall(D):
    for n, v in _saved.items():
        setattr(D, n, v)
    A.uninstall(D)


def window_offsets():
    return A.window_offsets()


def z_skin(p):
    return p.z_soffit + SKIN_Z


def section(p, segs, inset=0.0):
    """[(y, z)] of the skin from -y over the crown to +y, `inset` toward the inside."""
    a, b, z0 = CHORD_HALF - inset, p.z_crown - z_skin(p) - inset, z_skin(p)
    e = 2.0 / SKIN_N
    out = []
    for i in range(segs + 1):
        t = math.pi * i / segs
        c, s = math.cos(t), max(math.sin(t), 0.0)
        out.append((-math.copysign(abs(c) ** e, c) * a, z0 + b * s ** e))
    out[0], out[-1], out[segs // 2] = (-a, z0), (a, z0), (0.0, z0 + b)
    return out


def skin_z_at(p, y, inset=0.0):
    a, b = CHORD_HALF - inset, p.z_crown - z_skin(p) - inset
    return z_skin(p) + b * max(1.0 - (abs(y) / a) ** SKIN_N, 0.0) ** (1.0 / SKIN_N)


def skin_y_at(p, z, inset=0.0):
    a, b = CHORD_HALF - inset, p.z_crown - z_skin(p) - inset
    return a * max(1.0 - (max(z - z_skin(p), 0.0) / b) ** SKIN_N, 0.0) ** (1.0 / SKIN_N)


def x_nose_plane(p, z):
    z0, z1 = p.z_soffit + NOSE_Z, p.z_crown
    return p.x_nose + NOSE_BACK - (NOSE_BACK + NOSE_OUT) * (z - z0) / (z1 - z0)


def x_back_plane(p, z):
    z0, z1 = z_skin(p) - 0.12, p.z_crown
    return p.x_back + BACK_OUT - (BACK_OUT + BACK_IN) * (z - z0) / (z1 - z0)


def extent(p):
    """(xa, xb) of the straight part of the skin; the end hoods reach from it to the leaning planes."""
    return round(x_nose_plane(p, z_skin(p) - 0.12) + 0.06, 3), round(p.x_back - BACK_IN - 0.05, 3)


def ribs(D, xa, xb, pts, zc):
    """skinrib_<k>: thin seams with a three-sided profile, two on each slice of the skin, each on one of the painted seams. They
    use the skin's own points `pts`: with fewer points a seam dips toward the skin between them and looks wavy."""
    out = []
    sl, n = D.roof_slices(xa, xb)
    xs = [x0 + (j + 0.5) * (x1 - x0) / n for x0, x1 in sl for j in sorted({0, n // 2})][1:]   # painted at (j + 0.5) / n; no seam beside the front frame

    def off(q, d):
        ln = math.hypot(q[0], q[1] - zc)
        return q[0] + q[0] / ln * d, q[1] + (q[1] - zc) / ln * d
    for k, x in enumerate(sorted(xs)):
        mb = D._MB()
        for a, b in zip(pts, pts[1:]):
            n = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2 - zc)
            for s in (-1.0, 1.0):
                mb.f([(x + s * RIB_W / 2, *off(a, -0.004)), (x + s * RIB_W / 2, *off(b, -0.004)), (x, *off(b, RIB_H)),
                      (x, *off(a, RIB_H))], (s * 3.0, *n))
        out.append((mb.obj(f"skinrib_{k}"), "skin"))
    return out


def _skin(D, p):
    xa, xb = extent(p)
    pts = section(p, D.ROOF_SEGS)
    zc = z_skin(p) - 1.5
    out = [(o, "skin") for o, _k in D.roof_shell_slices(pts, zc, xa, xb, D.ROOF_T)]
    # hoods: the skin's two ends, in the frame's color, out to the leaning planes
    for tag, x0, plane in (("nose", xa, x_nose_plane), ("back", xb, x_back_plane)):
        mb = D._MB()
        for (y0, z0), (y1, z1) in zip(pts, pts[1:]):
            mb.f([(x0, y0, z0), (plane(p, z0), y0, z0), (plane(p, z1), y1, z1), (x0, y1, z1)],
                 (0.0, (y0 + y1) / 2, (z0 + z1) / 2 - zc))
        for (y, z), s in ((pts[0], -1.0), (pts[-1], 1.0)):
            mb.f([(x0, y, z), (plane(p, z), y, z), (plane(p, z - D.ROOF_T), y, z - D.ROOF_T), (x0, y, z - D.ROOF_T)],
                 (0.0, s, 0.0))
        out.append((mb.obj(f"hood_{tag}"), "paint1"))
    out += ribs(D, xa, xb, pts, zc)
    # the inside of the shoulder, which is seen through the chair slots
    ip = [q for q in section(p, D.ROOF_SEGS, D.ROOF_T)]
    mb = D._MB()
    for (y0, z0), (y1, z1) in zip(ip, ip[1:]):
        if max(z0, z1) <= p.z_top + 0.6:
            mb.f([(xa, y0, z0), (xb, y0, z0), (xb, y1, z1), (xa, y1, z1)], (0.0, -(y0 + y1) / 2, zc - (z0 + z1) / 2))
    out.append((mb.obj("rooflining"), "darksteel"))
    return out


def _bands(D, p):
    """The painted band around the body and its dark lower edge (the fillet), as one ring with mitered corners."""
    o0, i0 = D.band_profile(p)
    W, xn, xb = p.w_half, p.x_nose, p.x_back
    yi, yo = p.lane_y - p.slot_half, p.lane_y + p.slot_half
    z_side, z_nose = z_skin(p) - BAND_TOP, p.z_soffit + NOSE_Z
    out = []
    # split under the notch height: flat face above (painted), fillet below (dark)
    foot_o, foot_i = o0[2:], i0[2:]

    def ring(kind, key, side, nose, back):
        outer_s, inner_s = side
        for s, tag in ((1.0, "p"), (-1.0, "n")):
            pair = D._sweep(f"band_{tag}", lambda t, d, z, s=s: (t, s * (W - d), z), (0.0, -s, 0.0), (1.0, 0.0, 0.0),
                            lambda d: xn + d, lambda d: xb - d, outer_s, inner_s)
            out.extend(rename(pair, kind, tag, key))
        pair = D._sweep("band_back", lambda t, d, z: (xb - d, t, z), (-1.0, 0.0, 0.0), (0.0, 1.0, 0.0),
                        lambda d: -W + d, lambda d: W - d, *back)
        out.extend(rename(pair, kind, "back", key))
        f = lambda t, d, z: (xn + d, t, z)  # noqa: E731
        for tag, t0, t1, caps in (("nose_c", lambda d: -yi, lambda d: yi, (True, True)),
                                  ("nose_p", lambda d: yo, lambda d: W - d, (True, False)),
                                  ("nose_n", lambda d: -W + d, lambda d: -yo, (False, True))):
            pair = D._sweep(f"band_{tag}", f, (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), t0, t1, *nose, caps=caps, cap_from=0)
            out.extend(rename(pair, kind, tag, key))

    def rename(pair, kind, tag, key):
        import bpy
        o, lin = pair
        if kind == "band":
            return [(o, key), (lin, key)]
        o.name = f"bandfoot_{tag}"
        bpy.data.objects.remove(lin, do_unlink=True)
        return [(o, key)]

    def cols(z):
        return [(0.0, z), (0.0, p.notch_top), o0[2]], [(D.BAND_T, z), (D.BAND_T, p.notch_top), i0[2]]
    # The sides stay below the nose band's top as far as the ring goes; the part above it is cut on the leaning plane
    low = cols(z_nose)
    ring("band", "accent3", low, low, cols(z_side))
    ring("foot", "bronze", (foot_o, foot_i), (foot_o, foot_i), (foot_o, foot_i))
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        y0, y1 = sorted((s * yi, s * yo))
        out.append((D._box(f"band_nose_l{tag}", xn, xn + D.BAND_T, y0, y1, p.notch_top, z_nose, drop=("+Y", "-Y", "+Z")),
                    "accent3"))
        # the side above the nose band's top, with its front edge on the leaning plane
        x0, x1 = x_nose_plane(p, z_nose), x_nose_plane(p, z_side)
        mb = D._MB()
        for d, k in ((0.0, s), (D.BAND_T, -s)):
            y = s * (W - d)
            mb.f([(x0, y, z_nose), (xb - d, y, z_nose), (xb - d, y, z_side), (x1, y, z_side)], (0.0, k, 0.0))
        mb.f([(x0, s * W, z_nose), (x1, s * W, z_side), (x1, s * (W - D.BAND_T), z_side), (x0, s * (W - D.BAND_T), z_nose)],
             (-1.0, 0.0, 0.0))
        out.append((mb.obj(f"band_up{tag}"), "accent3"))
    # the platform behind the nose band
    xg = x_nose_plane(p, z_nose) + GLASS_IN
    out.append((D._quad("ledge_nose", [(xn, -W, z_nose), (xg, -W, z_nose), (xg, W, z_nose), (xn, W, z_nose)],
                        (0.0, 0.0, 1.0)), "galv"))
    # the post that carries the cable bracket in front of the glass
    zb = p.z_top - 0.30
    out.append((D._box("endpost_comm", xn + 0.053, xn + 0.17, -0.09, 0.09, z_nose, zb + 0.25, drop=("-Z",)), "paint1"))
    out.append((D._box("endpost_arm", xn + 0.17, x_nose_plane(p, zb) + GLASS_IN + 0.02, -0.05, 0.05, zb - 0.05, zb + 0.05,
                       drop=("+X", "-X")), "paint1"))
    # panel joints on the band, outside the windows and across the back
    zj0, zj1 = p.z_soffit + D.FILLET_R + 0.02, z_skin(p) - BELT[1]
    xm = (xn + xb) / 2
    half = max(window_offsets()) + D.WIN_W / 2 + 0.25
    xs = [xm - half, xm + half]
    for a, b in ((xn, xm - half), (xm + half, xb)):
        n = max(1, int(round((b - a) / 2.3)))
        xs += [a + (b - a) * k / n for k in range(1, n)]
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        ya, yb = sorted((s * (W - 0.004), s * (W + 0.02)))
        for k, x in enumerate(sorted(x for x in xs if x > xn + 1.2)):
            out.append((D._box(f"batten_{tag}{k}", x - 0.03, x + 0.03, ya, yb, zj0, zj1, drop=("-Y" if s > 0 else "+Y",)),
                        "accent3"))
    for k, y in enumerate((-2.9, -1.45, 0.0, 1.45, 2.9)):
        out.append((D._box(f"batten_b{k}", xb - 0.004, xb + 0.02, y - 0.03, y + 0.03, zj0, zj1, drop=("-X",)), "accent3"))
    # the light belt under the skin's foot, along the sides and around the back
    y1, lo, hi = BELT
    za, zb = z_skin(p) - lo, z_skin(p) - hi
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        ya, yb = sorted((s * (W - 0.004), s * y1))
        out.append((D._box(f"belt_{tag}", x_nose_plane(p, za) - 0.02, xb + y1 - W, ya, yb, za, zb,
                           drop=("-Y" if s > 0 else "+Y",)), "paint1"))
    out.append((D._box("belt_back", xb - 0.004, xb + y1 - W, -W, W, za, zb, drop=("-X", "+Y", "-Y")), "paint1"))
    return out


class Body:
    """The section of a station's shell, for the parts that both kinds of station share."""

    def __init__(self, D, p):
        self.segs = D.ROOF_SEGS
        self.foot = z_skin(p)
        self.section = lambda segs, inset=0.0: section(p, segs, inset)
        self.z_at = lambda y, inset=0.0: skin_z_at(p, y, inset)
        self.y_at = lambda z, inset=0.0: skin_y_at(p, z, inset)


def end_wall(D, p, body, tag, s, plane, z_foot, y_foot, mullions=MULLIONS, transom=1.25, frame="paint1"):
    """One glazed end on a leaning plane: the glass, the frame ring, the mullions and a transom."""
    segs = body.segs                        # the hood's own, so the two edges meet

    def at(y, z, off=0.0):
        return (plane(p, z) - s * off, y, z)

    def ring(inset, zf):
        ring_ = body.section(segs, inset)
        yb = y_foot - inset if y_foot else ring_[-1][0]
        if z_foot < body.foot - 0.2:
            return [(-yb, zf)] + ring_ + [(yb, zf)]
        return ring_
    out_r, in_r = ring(0.0, z_foot), ring(FRAME_W, z_foot + 0.22)
    if len(in_r) == segs + 1:               # the back: the frame's foot rises with its lower rail
        in_r = [(y, max(z, z_foot + 0.22)) for y, z in in_r]
    n = (s, 0.0, 0.05)
    mb = D._MB()
    for a, b, c, d in zip(out_r, out_r[1:], in_r[1:], in_r):
        mb.f([at(*a), at(*b), at(*c), at(*d)], n)
        mb.f([at(*d), at(*c), at(*c, GLASS_IN), at(*d, GLASS_IN)], (0.0, -(c[0] + d[0]) / 2, body.foot - (c[1] + d[1]) / 2))
    a, b, c, d = out_r[0], out_r[-1], in_r[-1], in_r[0]
    mb.f([at(*a), at(*b), at(*c), at(*d)], n)
    mb.f([at(*d), at(*c), at(*c, GLASS_IN), at(*d, GLASS_IN)], (0.0, 0.0, 1.0))
    out = [(mb.obj(f"endframe_{tag}"), frame)]
    mb = D._MB()
    zc = body.foot + 0.4
    for a, b in zip(in_r, in_r[1:] + in_r[:1]):
        mb.f([at(0.0, zc, GLASS_IN), at(*a, GLASS_IN), at(*b, GLASS_IN)], n)
        if tag == "nose" and min(a[1], b[1]) < zc:
            mb.f([at(0.0, zc, GLASS_IN + 0.02), at(*a, GLASS_IN + 0.02), at(*b, GLASS_IN + 0.02)], (-s, 0.0, 0.0))
    out.append((mb.obj(f"endglass_{tag}"), "glass"))

    def bar(name, y0, y1, z0a, z1a, z0b, z1b):
        """A bar in the end plane between two (y range, z range) ends, 0.05 proud of the glass."""
        mb = D._MB()
        if abs(y1 - y0) < 0.2:              # a post
            f = [(y0, z0a), (y1, z0a), (y1, z1a), (y0, z1a)]
            sides = (((y0, z0a), (y0, z1a), (0, -1, 0)), ((y1, z0a), (y1, z1a), (0, 1, 0)))
        else:                               # a rail
            f = [(y0, z0a), (y1, z0b), (y1, z1b), (y0, z1a)]
            sides = (((y0, z0a), (y1, z0b), (0, 0, -1)), ((y0, z1a), (y1, z1b), (0, 0, 1)))
        mb.f([at(*q, GLASS_IN - 0.05) for q in f], n)
        for a, b, d in sides:
            mb.f([at(*a, GLASS_IN - 0.05), at(*b, GLASS_IN - 0.05), at(*b, GLASS_IN), at(*a, GLASS_IN)], d)
        return mb.obj(name), frame
    zl = z_foot + 0.20
    for k, y in enumerate(mullions):
        out.append(bar(f"endmull_{tag}_{k}", y - 0.045, y + 0.045, zl, body.z_at(abs(y) + 0.045, FRAME_W) + 0.04, 0, 0))
    zt = body.foot + transom
    yt = body.y_at(zt + 0.05, FRAME_W) + 0.04
    out.append(bar(f"endmull_{tag}_t", -yt, yt, zt - 0.045, zt + 0.045, zt - 0.045, zt + 0.045))
    return out


def _under(D, p):
    """Steel edge rails along the chair slot and around the turn, on the soffit boards."""
    zs, xw = p.z_soffit, p.x_wheel
    w, h = RAIL
    hi, ho = p.lane_y - p.slot_half, p.lane_y + p.slot_half
    x0 = p.x_nose + D.FILLET_R
    out = []
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        for nm, a, b in (("i", hi - w, hi), ("o", ho, ho + w)):
            y0, y1 = sorted((s * a, s * b))
            out.append((D._box(f"undrail_{nm}{tag}", x0, xw, y0, y1, zs - h, zs, drop=("+Z",)), "galv"))
    n = 12
    for nm, r0, r1 in (("i", hi - w, hi), ("o", ho, ho + w)):
        mb = D._MB()
        for i in range(n):
            a0, a1 = (math.radians(-90 + 180 * k / n) for k in (i, i + 1))
            c = [(math.cos(a), math.sin(a)) for a in (a0, a1)]
            q = lambda r, k, z: (xw + r * c[k][0], r * c[k][1], z)  # noqa: E731
            m = (c[0][0] + c[1][0], c[0][1] + c[1][1])
            mb.f([q(r0, 0, zs - h), q(r1, 0, zs - h), q(r1, 1, zs - h), q(r0, 1, zs - h)], (0.0, 0.0, -1.0))
            mb.f([q(r1, 0, zs - h), q(r1, 1, zs - h), q(r1, 1, zs), q(r1, 0, zs)], (*m, 0.0))
            mb.f([q(r0, 0, zs - h), q(r0, 1, zs - h), q(r0, 1, zs), q(r0, 0, zs)], (-m[0], -m[1], 0.0))
        out.append((mb.obj(f"undrail_{nm}u"), "galv"))
    return out


GONE = ("roof_", "rooflining", "band_", "bandlining_", "endglass_", "endmull_", "gutter_", "downspout_", "ceil_canopy",
        "plinth_", "ped_", "pad_", "crosshead_", "spine_", "flange_ped", "bolt_ped", "gusset_ped")


def rebuild(D, parts, p):
    """Turn the parts of build_station into the shell look."""
    import bpy
    bpy.context.view_layer.update()
    keep = []
    for o, k in parts:
        if o.name.startswith(GONE):
            bpy.data.objects.remove(o, do_unlink=True)
            continue
        if o.name in ("cab_walls", "engroom_walls"):
            k = "hutclad"
        elif o.name in ("door_cab_leaf", "door_eng_leaf"):
            k = "hutdoor"
        elif o.name.startswith("cabmull_"):
            k = "darksteel"
        elif o.name.startswith("soffit_") and k == "cedar":
            k = "soffitwood"
        elif o.name in ("lstand_nz2", "lstand_nz3"):        # the ladder's upper ties reach the leaning frame
            xf = x_nose_plane(p, p.z_top - 0.30) + GLASS_IN
            for v in o.data.vertices:
                if abs((o.matrix_world @ v.co).x - p.x_nose) < 1e-4:
                    v.co.x += xf - p.x_nose
        keep.append((o, k))
    y = skin_y_at(p, p.z_top, D.ROOF_T) - 0.01
    xa, xb = extent(p)
    ceil = D._quad("ceil_canopy", [(xa, -y, p.z_top), (xb, -y, p.z_top), (xb, y, p.z_top), (xa, y, p.z_top)], (0, 0, -1))
    return (keep + [(ceil, "darksteel")] + A._legs(D, p) + A._corners(D, keep) + _skin(D, p) + _bands(D, p)
            + end_wall(D, p, Body(D, p), "nose", -1.0, x_nose_plane, p.z_soffit + NOSE_Z, p.w_half)
            + end_wall(D, p, Body(D, p), "back", 1.0, x_back_plane, z_skin(p), None) + _under(D, p))
