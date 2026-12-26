"""
The built look of the detachable quad stations (lift_terminal_detach.py --look built, both ends).

The rope, the wheel, the chair path, the deck, the lot, the sign panels and all heights of the shell stay. The look changes
the parts that made the station read as a blank box on two cubes:
- Legs: tapered steel box legs that widen upward to a haunched head beam, with stiffeners, on a low chamfered footing. The
  crash pad covers the lower part only.
- Shell: panel battens between the windows, a light lip along the lower edge, and a hoop around each roof end.
- Windows: a group of three on each side of the sign, and three in the wall at the back end.
- End glazing: five mullions.
- Huts: the planks, the green doors and the corner boards of the fixed-grip stations.

install(D) sets the tables of lift_terminal_detach (D). rebuild(D, parts, p) swaps the parts of build_station. All contracts
of the generator run on the result.
"""
import math

FOOT_H = 0.62               # footing top; the deck is at 0.30
FOOT_CHAMFER = 0.10
LEG_BOTTOM = (0.62, 0.46)   # half sizes along the line and across it
LEG_TOP = (0.98, 0.62)
PAD_H = 1.05                # the crash pad above the footing
PAD_GAP = 0.07
HEAD_X = 0.62               # head beam half width along the line
WIN_OFFSETS = (2.45, 4.05, 5.65)        # pane centers from the sign's center
MULLIONS = (-3.15, -1.60, 0.0, 1.60, 3.15)
BATTEN_W, BATTEN_T = 0.07, 0.022
LIP_H, LIP_T = 0.11, 0.030
HOOP_W, HOOP_H = 0.34, 0.09
CORNER_OUT, CORNER_W = 0.006, 0.11       # corner boards of the huts: how far they stand off the wall, and their width
BACK_WIN = (1.70, 0.95)     # the panes in the back wall
BACK_WIN_Y = (-2.35, 0.0, 2.35)

LOD0_TARGET = {"base": 11000, "top": 9500}      # the generator's caps (12,000 and 10,000) stay
LOD1_GONE = ("batten_", "legfin_", "hutcorner_", "backframe_", "backwin_")
LOD2_GONE = ("lip_", "archtrim_")
DENSITY = {"batten_": 0.4, "lip_": 0.5, "archtrim_": 0.7, "legfin_": 0.5, "hutcorner_": 0.6, "backframe_": 0.6, "backwin_": 0.4}

ROLES = {"hutclad": "timber", "hutdoor": "paint_metal", "trim": "paint_metal"}       # cs2_weather role of each new key

_saved = {}


def install(D):
    """Set the tables that the builders and the contracts read. Every call starts from the generator's own values."""
    names = ("PLINTH", "LOD1_DELETE", "LOD2_DELETE", "DENSITY_WEIGHTS", "MATERIALS", "DETAIL_LOD0_TARGET")
    if not _saved:
        _saved.update({n: getattr(D, n) for n in names})
    D.PLINTH = (2.40, 2.20, FOOT_H)
    D.DETAIL_LOD0_TARGET = LOD0_TARGET
    D.LOD1_DELETE = _saved["LOD1_DELETE"] + LOD1_GONE
    D.LOD2_DELETE = _saved["LOD2_DELETE"] + LOD1_GONE + LOD2_GONE
    D.DENSITY_WEIGHTS = {**_saved["DENSITY_WEIGHTS"], **DENSITY}
    import lift_terminal as L
    MS = D._MS
    D.MATERIALS = {
        **_saved["MATERIALS"],
        "hutclad": MS(**L.TP1_HUTCLAD, tint=(1.15, 0.98, 0.80)),
        "hutdoor": MS(albedo=D._lin((0.10, 0.32, 0.26)), metal=0.0, rough=0.55),
        "trim": MS(albedo=D._lin((0.80, 0.79, 0.75)), metal=0.0, rough=0.50),
    }


def uninstall(D):
    for n, v in _saved.items():
        setattr(D, n, v)


def window_offsets():
    return tuple(-o for o in reversed(WIN_OFFSETS)) + WIN_OFFSETS


def _ring(xc, hx, hy, z, c=0.0):
    if not c:
        return [(xc - hx, -hy, z), (xc + hx, -hy, z), (xc + hx, hy, z), (xc - hx, hy, z)]
    return [(xc - hx + c, -hy, z), (xc + hx - c, -hy, z), (xc + hx, -hy + c, z), (xc + hx, hy - c, z),
            (xc + hx - c, hy, z), (xc - hx + c, hy, z), (xc - hx, hy - c, z), (xc - hx, -hy + c, z)]


def _loft(D, name, xc, rings, cap=False, floor=None):
    """Quads between horizontal rings, facing outward. `cap` closes the last ring, `floor` = an outer ring for a rim face."""
    mb = D._MB()
    for a, b in zip(rings, rings[1:]):
        n = len(a)
        for i in range(n):
            j = (i + 1) % n
            mid = ((a[i][0] + a[j][0]) / 2 - xc, (a[i][1] + a[j][1]) / 2, 0.0)
            flat = abs(a[i][2] - b[i][2]) < 1e-6
            mb.f([a[i], a[j], b[j], b[i]], (0.0, 0.0, 1.0) if flat else mid)
    if cap:
        mb.f(list(rings[-1]), (0.0, 0.0, 1.0))
    return mb.obj(name)


def _legs(D, p):
    zt = D.z_ped_top(p)
    out = []
    for tag, xc in (("f", p.ped_f), ("r", p.ped_r)):
        hx, hy = D.PLINTH[0] / 2, D.PLINTH[1] / 2
        c = FOOT_CHAMFER
        out.append((_loft(D, f"plinth_{tag}", xc, [_ring(xc, hx, hy, 0.0), _ring(xc, hx, hy, FOOT_H - c),
                                                   _ring(xc, hx - c, hy - c, FOOT_H)], cap=True), "concrete"))
        z0 = FOOT_H + 0.05
        bx, by = LEG_BOTTOM
        out.append((D._box(f"flange_{tag}", xc - bx - 0.20, xc + bx + 0.20, -by - 0.20, by + 0.20, FOOT_H - 0.005, z0,
                           drop=("-Z",)), "galv"))
        k = 0
        for sx in (-1, 1):
            for sy in (-1, 0, 1):
                import cs2_kit
                out.append((cs2_kit.add_cyl(f"bolt_leg{tag}_{k}", 0.035, 0.06, (xc + sx * (bx + 0.12), sy * 0.42, z0 + 0.03),
                                            segments=6, caps="top"), "galv"))
                k += 1
        tx, ty = LEG_TOP
        out.append((_loft(D, f"ped_{tag}", xc, [_ring(xc, bx, by, z0), _ring(xc, tx, ty, zt)], cap=True), "accent3"))
        # the foam pad: a sleeve around the lower leg, open to the leg only by its top ring
        f = (PAD_H + FOOT_H - z0) / (zt - z0)
        sx, sy = bx + (tx - bx) * f, by + (ty - by) * f
        g = PAD_GAP + 0.03
        z1 = FOOT_H + PAD_H
        out.append((_loft(D, f"pad_{tag}", xc, [_ring(xc, sx + g, sy + g, FOOT_H), _ring(xc, sx + g, sy + g, z1 - 0.05),
                                                _ring(xc, sx + g - 0.05, sy + g - 0.05, z1), _ring(xc, sx - 0.01, sy - 0.01, z1)]),
                    "pad2"))
        # stiffeners on the four free faces of the leg, from the pad to the head beam
        for i, s in enumerate((-1.0, 1.0)):
            mb = D._MB()
            za, zb = z1 + 0.06, zt
            fa, fb = (za - z0) / (zt - z0), 1.0
            ya, yb = by + (ty - by) * fa, ty
            for dx in (-0.025, 0.025):
                mb.f([(xc + dx, s * (ya - 0.02), za), (xc + dx, s * (ya + 0.04), za), (xc + dx, s * 1.05, zb),
                      (xc + dx, s * (yb - 0.02), zb)], (dx, 0.0, 0.0))
            mb.f([(xc - 0.025, s * (ya + 0.04), za), (xc + 0.025, s * (ya + 0.04), za), (xc + 0.025, s * 1.05, zb),
                  (xc - 0.025, s * 1.05, zb)], (0.0, s, 0.0))
            out.append((mb.obj(f"legfin_{tag}{i}"), "accent3"))
        # the head beam: deep over the leg, tapered to its ends
        mb = D._MB()
        prof = [(-1.8, zt + 0.22), (-1.05, zt), (1.05, zt), (1.8, zt + 0.22), (1.8, zt + 0.5), (-1.8, zt + 0.5)]
        cx, cz = 0.0, zt + 0.3
        for i in range(6):
            (y0, a0), (y1, a1) = prof[i], prof[(i + 1) % 6]
            mb.f([(xc - HEAD_X, y0, a0), (xc + HEAD_X, y0, a0), (xc + HEAD_X, y1, a1), (xc - HEAD_X, y1, a1)],
                 (0.0, (y0 + y1) / 2 - cx if abs(a0 - a1) > 0.1 else 0.0, (a0 + a1) / 2 - cz))
        for s in (-1.0, 1.0):
            mb.f([(xc + s * HEAD_X, y, z) for y, z in prof], (s, 0.0, 0.0))
        out.append((mb.obj(f"crosshead_{tag}"), "galv"))
    out.append((D._box("spine_main", p.x_nose + 0.6, p.x_wheel - 1.6, -0.3, 0.3, zt + 0.012, zt + 0.6), "galv"))
    return out


def _shell(D, p):
    out = []
    zc = D.sign_z_centre(p)
    z0, z1 = p.z_soffit + D.FILLET_R + 0.02, p.z_top - 0.16
    xm = (p.x_nose + p.x_back) / 2.0
    W = p.w_half
    offs = window_offsets()
    # battens stand in the middle of the gaps between two panes, beside the sign, and on an even pitch past the last pane
    half = D.WIN_W / 2 + (WIN_OFFSETS[1] - WIN_OFFSETS[0] - D.WIN_W) / 2
    xs = [o + s * half for o in offs for s in (-1.0, 1.0)]
    end_n, end_p = xm + min(xs), xm + max(xs)
    marks = sorted({round(xm + x, 3) for x in xs})
    for a, b in ((p.x_nose, end_n), (end_p, p.x_back)):
        n = max(1, int(round((b - a) / 1.7)))
        marks += [a + (b - a) * k / n for k in range(1, n)]
    for s, tag in ((-1.0, "n"), (1.0, "p")):
        for k, x in enumerate(sorted(marks)):
            y0, y1 = sorted((s * (W - 0.004), s * (W + BATTEN_T)))
            out.append((D._box(f"batten_{tag}{k}", x - BATTEN_W / 2, x + BATTEN_W / 2, y0, y1, z0 + LIP_H, z1,
                               drop=("-Y" if s > 0 else "+Y",)), "accent3"))
        y0, y1 = sorted((s * (W - 0.004), s * (W + LIP_T)))
        out.append((D._box(f"lip_{tag}", p.x_nose - LIP_T, p.x_back + LIP_T, y0, y1, z0, z0 + LIP_H,
                           drop=("-Y" if s > 0 else "+Y",)), "trim"))
    xb = p.x_back
    out.append((D._box("lip_back", xb - 0.004, xb + LIP_T, -W, W, z0, z0 + LIP_H, drop=("-X", "+Y", "-Y")), "trim"))
    # the back wall: battens between its three panes
    for k, y in enumerate((-3.52, -1.175, 1.175, 3.52)):
        out.append((D._box(f"batten_b{k}", xb - 0.004, xb + BATTEN_T, y - BATTEN_W / 2, y + BATTEN_W / 2, z0 + LIP_H, z1,
                           drop=("-X",)), "accent3"))
    for k, y in enumerate(BACK_WIN_Y):
        inner = D._round_rect(y, zc, BACK_WIN[0], BACK_WIN[1], D.WIN_R, D.WIN_CORNER_SEGS)
        outer = D._round_rect(y, zc, BACK_WIN[0] + 2 * D.WIN_FRAME, BACK_WIN[1] + 2 * D.WIN_FRAME, D.WIN_R + D.WIN_FRAME,
                              D.WIN_CORNER_SEGS)
        mb = D._MB()
        mb.f([(xb + 0.015, a, b) for a, b in inner], (1.0, 0.0, 0.0))
        out.append((mb.obj(f"backwin_{k}"), "glass"))
        mb = D._MB()
        m = len(inner)
        for i in range(m):
            j = (i + 1) % m
            mb.f([(xb + 0.020, *inner[i]), (xb + 0.020, *outer[i]), (xb + 0.020, *outer[j]), (xb + 0.020, *inner[j])],
                 (1.0, 0.0, 0.0))
        out.append((mb.obj(f"backframe_{k}"), "darksteel"))
    # a hoop around each roof end: top, inner side and the two faces
    pts, _R, zcen = D.arch(p)
    pts = pts[::2]
    for tag, xo, s in (("nose", p.x_nose - D.ROOF_END, -1.0), ("back", p.x_back + D.ROOF_END, 1.0)):
        xa, xb2 = sorted((xo + s * 0.02, xo - s * HOOP_W))
        mb = D._MB()

        def at(q, r):
            y, z = q
            n = math.hypot(y, z - zcen)
            return y + y / n * r, z + (z - zcen) / n * r
        for q0, q1 in zip(pts, pts[1:]):
            (ya, za), (yb, zb) = at(q0, HOOP_H), at(q1, HOOP_H)
            (yc, zc0), (yd, zd) = at(q0, -0.16), at(q1, -0.16)
            up = (0.0, (ya + yb) / 2, (za + zb) / 2 - zcen)
            mb.f([(xa, ya, za), (xb2, ya, za), (xb2, yb, zb), (xa, yb, zb)], up)
            for x, d in ((xa, -1.0), (xb2, 1.0)):
                mb.f([(x, ya, za), (x, yb, zb), (x, yd, zd), (x, yc, zc0)], (d, 0.0, 0.0))
        for q, sy in ((pts[0], -1.0), (pts[-1], 1.0)):
            (ya, za), (yc, zc0) = at(q, HOOP_H), at(q, -0.16)
            mb.f([(xa, ya, za), (xb2, ya, za), (xb2, yc, zc0), (xa, yc, zc0)], (0.0, 0.0, -1.0))
        out.append((mb.obj(f"archtrim_{tag}"), "accent3"))
    return out


def _corners(D, parts):
    out = []
    for o, _k in parts:
        if not o.name.endswith("_walls"):
            continue
        v = [o.matrix_world @ q.co for q in o.data.vertices]
        lo, hi = [min(q[i] for q in v) for i in range(3)], [max(q[i] for q in v) for i in range(3)]
        # almost flush: wall props hang 1 cm off these walls
        for k, (i, j) in enumerate(((0, 0), (0, 1), (1, 0), (1, 1))):
            x0, x1 = ((lo[0] - CORNER_OUT, lo[0] + CORNER_W), (hi[0] - CORNER_W, hi[0] + CORNER_OUT))[i]
            y0, y1 = ((lo[1] - CORNER_OUT, lo[1] + CORNER_W), (hi[1] - CORNER_W, hi[1] + CORNER_OUT))[j]
            out.append((D._box(f"hutcorner_{o.name[:3]}{k}", x0, x1, y0, y1, lo[2], hi[2], drop=("+Z", "-Z")), "darksteel"))
    return out


def rebuild(D, parts, p):
    """Turn the parts of build_station into the built look."""
    import bpy
    bpy.context.view_layer.update()
    gone = ("plinth_", "ped_", "pad_", "crosshead_", "spine_", "flange_ped", "bolt_ped", "gusset_ped")
    keep = []
    for o, k in parts:
        if o.name.startswith(gone):
            bpy.data.objects.remove(o, do_unlink=True)
            continue
        if o.name in ("cab_walls", "engroom_walls"):
            k = "hutclad"
        elif o.name in ("door_cab_leaf", "door_eng_leaf"):
            k = "hutdoor"
        elif o.name.startswith("cabmull_"):
            k = "darksteel"
        keep.append((o, k))
    return keep + _legs(D, p) + _shell(D, p) + _corners(D, keep)
