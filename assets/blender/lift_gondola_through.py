"""
The run-through form of the gondola stations (lift_terminal_detach.py --gondola --look shell --seam --through, both ends).

Two stations back to back are a mid station: the cabins of one lift roll on into the other. The back wall has an open bay for
each lane, as wide as the portals. The operator room stands clear of the lane, the stair to the machinery deck folds
against the side wall. The detach rails, their tires and an island with railings run on under the roof to the lot's edge.
A station that stands alone shows the same as an open end: rail ends, rolled-up gates, safety railings.
"""
import math

BAYS = (-6.0, -4.65, -1.5, 0.0, 1.5, 4.65, 6.0)      # back mullions: an opening lies between 1.5 and 4.65
OPEN = (1.55, 4.60)         # |y| of an opening between its two mullions
ROOM_Y0 = 4.60              # the operator room and the stairwell start here
STAIR_W = 0.70              # one flight; two side by side fill the 1.4 m between the lane and the wall
BEAMS = (-2.00, -0.90, 0.90)        # the generator's fourth beam would cross the stairwell
WELL_BEAM = 3.20            # this one ends at the stairwell
END = 0.06                  # railings and lamps end this far inside the lot's edge. Slab, island and rails run up to it
ISLAND_Y = 1.45
PITCH = 1.60                # hangers and tires of the rail in the passage (1.5 m long at the base, 5.5 m at the top)
GONE = ("wall_back", "stonebase_back", "coping_back", "transom_b0")
_saved = {}


def install(D):
    uninstall(D)
    names = ("GD_BACK_BAYS", "GD_OPR_Y0", "GD_SIDE_MIRROR", "gd_hall_layout", "gd_stair_layout", "build_gd_stair", "build_gd_deck",
             "gd_cabin_placements", "gd_subobjects")
    _saved.update({n: getattr(D, n) for n in names})
    D.GD_BACK_BAYS, D.GD_OPR_Y0 = BAYS, ROOM_Y0
    D.GD_SIDE_MIRROR = _saved["GD_SIDE_MIRROR"] + ("dkbeam_w", "post_dkw_", "rail_dkw_", "post_st", "rail_st")
    D.gd_hall_layout = lambda p: _layout(_saved["gd_hall_layout"](p), p, D)
    D.gd_stair_layout = lambda p: stair_layout(D, p)
    D.build_gd_stair = lambda p: stair(D, p)
    D.build_gd_deck = lambda p: deck(D, p)
    D.gd_cabin_placements = lambda p, **k: _saved["gd_cabin_placements"](p, **k) + passage_poses(p)
    D.gd_subobjects = lambda p: [_row(D, p, r) for r in _saved["gd_subobjects"](p)]


def uninstall(D):
    for n, v in _saved.items():
        setattr(D, n, v)
    _saved.clear()


def _in_opening(plane, rect, D):
    return plane[0] == "x" and plane[2] > 0 and OPEN[0] < abs(rect[0] + rect[1]) / 2 < OPEN[1] and rect[3] <= D.GD_TRANSOMS[1] + 1e-6


def _layout(L, p, D):
    """The hall without the back panes of the two openings."""
    return {**L, "panes": [q for q in L["panes"] if not _in_opening(q[2], q[3], D)],
            "gls_panes": [q for q in L["gls_panes"] if not _in_opening(q[1], q[2], D)]}


def _row(D, p, r):
    """The light at the operator's door moves off the lane with the wall that carries it."""
    if r[0].startswith("WallLight") and abs(abs(r[1][1]) - 4.55) < 1e-6:
        return (r[0], (r[1][0], math.copysign(4.81, r[1][1]), r[1][2])) + tuple(r[2:])
    return r


def passage_poses(p, step=0.25):
    """Cabin poses from the wheel straight on, 1.2 m past the seam. Both lanes keep their outboard side in the other station."""
    out = []
    for s in (-1.0, 1.0):
        x = p.x_wheel + step
        while x < seam_x() + 1.2:
            out.append((f"through {'+' if s > 0 else '-'}Y x {x:+.2f}", (x, s * p.lane_y), (0.0, s), (s, 0.0)))
            x += step
    return out


def seam_x():
    import lift_gondola_shell
    return lift_gondola_shell.SEAM_X


# -- the machinery deck and its stair, written for the -Y side like the generator's own ----------------------------------

def stair_layout(D, p):
    """Two flights side by side against the side wall: up to a landing at the back wall, then back to the deck."""
    X, wi, xbw = p.x_wheel, p.w_half - D.WALL_T, p.x_back - D.WALL_T
    x0, x1 = X + D.GD_STAIR_X[0], X + D.GD_STAIR_X[1]
    z0, zt, n = D.DECK_H, D.GD_DECK_Z, D.GD_RISERS
    zl = round((z0 + zt) / 2.0, 4)
    going = (x1 - x0) / (n - 1)
    return {"x0": x0, "x1": x1, "xbw": xbw, "y_wall": -wi, "ya": -wi + STAIR_W, "yb": -ROOM_Y0, "z0": z0, "zl": zl, "zt": zt, "n": n,
            "rise1": (zl - z0) / n, "going1": going, "rise2": (zt - zl) / n, "going2": going, "folded": True}


def _rail(D, name, path, h, posts):
    """A light railing: posts at `posts` (indices into path), a top and a knee rail along the path."""
    out = []
    for k, i in enumerate(posts):
        x, y, z = path[i]
        out.append((D._cyl_pts(f"post_{name}_{k}", (x, y, z), (x, y, z + h), 0.026, 4, caps="none"), "galv"))
    for j, dz in enumerate((h, h * 0.5)):
        last = len(path) - 2
        for k, (a, b) in enumerate(zip(path, path[1:])):
            caps = "both" if last == 0 else "bottom" if k == 0 else "top" if k == last else "none"
            out.append((D._cyl_pts(f"rail_{name}_{j}{k}", (a[0], a[1], a[2] + dz), (b[0], b[1], b[2] + dz), 0.028, 4, caps=caps), "galv"))
    return out


def stair(D, p):
    import cs2_kit
    S = stair_layout(D, p)
    x0, x1, xbw, yw, ya, yb = (S[k] for k in ("x0", "x1", "xbw", "y_wall", "ya", "yb"))
    z0, zl, zt, n, g, r1, r2 = (S[k] for k in ("z0", "zl", "zt", "n", "going1", "rise1", "rise2"))
    out = []
    for k in range(1, n):
        z = z0 + k * r1
        out.append((D._box(f"stread_1_{k:02d}", x0 + (k - 1) * g - 0.02, x0 + k * g, yw + 0.05, ya - 0.05, z - 0.04, z, drop=("+Y", "-Y")), "galv"))
        z = zl + k * r2
        out.append((D._box(f"stread_2_{k:02d}", x1 - k * g, x1 - (k - 1) * g + 0.02, ya + 0.05, yb - 0.05, z - 0.04, z,
                           drop=("+Y", "-Y")), "galv"))
    L = math.hypot(x1 - x0, zl - z0) + 0.10
    a = math.atan2(zl - z0, x1 - x0)
    for f, (za, zb, sgn, ys) in enumerate(((z0, zl, -1.0, (yw + 0.025, ya - 0.025)), (zl, zt, 1.0, (ya + 0.025, yb - 0.025))), start=1):
        for j, y in enumerate(ys):
            out.append((cs2_kit.add_box(f"stringer_{f}{j}", (L, 0.05, 0.25), ((x0 + x1) / 2, y, (za + zb) / 2 + r1 / 2 - 0.10),
                                        rot=(0.0, sgn * a, 0.0)), "galv"))
    out += D._m(cs2_kit.grating("stl", xbw - x1, yb - yw, t=0.06, loc=((x1 + xbw) / 2, (yw + yb) / 2, zl - 0.03)), "galv")
    out.append((cs2_kit.add_cyl("stpost", 0.05, zl - 0.06 - D.GD_FLOOR_Z, (x1 + 0.06, yb - 0.06, (zl - 0.06 + D.GD_FLOOR_Z) / 2),
                                segments=6, caps="top"), "galv"))
    out += _rail(D, "st1", [(x0 + 0.15, ya, z0 + 0.15), (x1, ya, zl)], 1.0, (0, 1))
    out += _rail(D, "st2", [(xbw - 0.05, yb - 0.03, zl), (x1, yb - 0.03, zl), (x0 + 0.10, yb - 0.03, zt)], 1.0, (0, 1))
    return out


def deck(D, p):
    import cs2_kit
    X, wi, xbw = p.x_wheel, p.w_half - D.WALL_T, p.x_back - D.WALL_T
    S = stair_layout(D, p)
    dx0, xs, yb, z = X + D.GD_DECK_X0, S["x0"], S["yb"], D.GD_DECK_Z
    out = D._m(cs2_kit.grating("dka", xs - dx0, 2.0 * wi, t=0.06, loc=((dx0 + xs) / 2, 0.0, z - 0.03)), "galv")
    g = cs2_kit.grating("dkb", xbw - xs, wi - yb, t=0.06, loc=((xs + xbw) / 2, (wi + yb) / 2, z - 0.03))
    for o, _q in g:
        if o.name.endswith("_lip"):
            D._drop_dir(o, "-X")
    out += D._m(g, "galv")
    for k, bx in enumerate(BEAMS):
        out.append((D._box(f"dkbeam_{k}", X + bx - 0.10, X + bx + 0.10, -wi, wi, D.GD_BEAM_Z0, z - 0.06, drop=("+Y", "-Y")), "galv"))
    out.append((D._box("dkbeam_w", X + WELL_BEAM - 0.10, X + WELL_BEAM + 0.10, yb, wi, D.GD_BEAM_Z0, z - 0.06, drop=("+Y",)), "galv"))
    front = [(dx0 + 0.05, -wi + 0.05 + (2 * wi - 0.10) * i / 7, z) for i in range(8)]
    out += _rail(D, "dkf", front, 1.10, range(8))
    out.append((D._box("kick_dkf_0", dx0 + 0.04, dx0 + 0.05, -wi + 0.05, wi - 0.05, z, z + 0.10, drop=("+Y", "-Y", "-Z")), "galv"))
    out += _rail(D, "dks", [(xs + 0.45, yb + 0.05, z), ((xs + xbw) / 2, yb + 0.05, z), (xbw - 0.05, yb + 0.05, z)], 1.10, (0, 1, 2))
    out += _rail(D, "dkw", [(xs - 0.05, S["y_wall"] + 0.05, z), (xs - 0.05, S["ya"] - 0.03, z)], 1.10, (1,))
    return out


# -- the back wall and the passage ---------------------------------------------------------------------------------------

def _runs(wi, gap=None):
    """[(y0, y1)] of the wall between the openings; `gap` (y0, y1) is cut out for the operator room's door."""
    out = []
    for a, b in ((-wi, -OPEN[1]), (-OPEN[0], OPEN[0]), (OPEN[1], wi)):
        if gap and a < gap[0] and gap[1] < b:
            out += [(a, gap[0]), (gap[1], b)]
        else:
            out.append((a, b))
    return out


def _boxes(D, name, boxes, key):
    mb = D._MB()
    for x0, x1, y0, y1, z0, z1, drop in boxes:
        D._mb_box(mb, x0, x1, y0, y1, z0, z1, drop=drop)
    return mb.obj(name), key


def _ends(y0, y1, lim):
    return (("-Y",) if y0 <= -lim + 1e-6 else ()) + (("+Y",) if y1 >= lim - 1e-6 else ())


def rebuild(D, parts, p):
    """Open the back wall and furnish the passage. Runs on the finished shell."""
    import bpy
    keep = []
    for o, k in parts:
        if o.name.startswith(GONE):
            bpy.data.objects.remove(o, do_unlink=True)
        else:
            if o.name == "wheelrope":
                _bare_rope(o, p)
            keep.append((o, k))
    return keep + _wall(D, p) + _passage(D, p)


def _bare_rope(o, p):
    """The rope on the bullwheel without the side that lies in the groove."""
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(o.data)
    kill = []
    for f in bm.faces:
        c = f.calc_center_median()
        r = math.hypot(c.x, c.y)
        if (f.normal.x * c.x + f.normal.y * c.y) / r < -0.3:
            kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context="FACES")
    bm.to_mesh(o.data)
    bm.free()


def _wall(D, p):
    L = D.gd_hall_layout(p)
    xb, wt, W2, wi = p.x_back, D.WALL_T, p.w_half, L["wi"]
    bd = L.get("back_door")
    gap = None if bd is None else (bd["y"] - D.GD_BACK_DOOR["post"][1], bd["y"] + D.GD_BACK_DOOR["post"][1])
    h, sill, zt = D.STONE_H, D.GD_SILL, D.GD_TRANSOMS[0]
    return [
        _boxes(D, "wall_back", [(xb - wt, xb, a, b, 0.0, h, _ends(a, b, wi) + ("-Z", "+Z", "+X")) for a, b in _runs(wi)], "concrete"),
        _boxes(D, "stonebase_back", [(xb, xb + D.STONE_T, a if a > -wi else -W2, b if b < wi else W2, 0.0, h, ("-X", "-Z"))
                                     for a, b in _runs(wi)], "stone"),
        _boxes(D, "coping_back", [(xb - wt - 0.02, xb + 0.10, max(a, 0.02 - wi), min(b, wi - 0.02), h, sill, _ends(a, b, wi) + ("-Z",))
                                  for a, b in _runs(wi, gap)], "concrete"),
        _boxes(D, "transom_b0", [(xb - 0.10, xb + 0.06, a, b, zt - 0.04, zt + 0.04, ("+Y", "-Y")) for a, b in _runs(wi)], "trim")]


def _passage(D, p):
    import cs2_kit
    from lift_gondola_shell import HEAD_DROP
    xb, X, W2 = p.x_back, p.x_wheel, p.w_half
    xs, xl, xe = xb + D.STONE_T, seam_x(), seam_x() - END
    z, zd, zc = D.GD_FLOOR_Z, D.DECK_H, p.z_top - HEAD_DROP
    R = D.detach_rail(p)
    n = max(1, round((xe - xs) / PITCH))
    xm = [xs + (xe - xs) * (i + 0.5) / n for i in range(n)]
    out = []
    # the slab: level with the hall's floor, its edges down to the ground
    slab = [(xb - D.WALL_T, xs, s0, s1, 0.0, z, ("+X", "-X", "+Y", "-Y", "-Z")) for s0, s1 in ((-OPEN[1], -OPEN[0]), (OPEN[0], OPEN[1]))]
    slab.append((xs, xl, -W2, W2, 0.0, z, ("-X", "-Z")))
    out.append(_boxes(D, "apron_b", slab, "concrete"))
    # the island between the lanes with the yellow edge of the platforms
    w = D.GD_STRIPE_W
    out.append(_boxes(D, "platf_m", [(xs, xl - w, -ISLAND_Y + w, ISLAND_Y - w, z, zd, ("+X", "-X", "+Y", "-Y", "-Z"))], "concrete"))
    out.append(_boxes(D, "pstripe_m", [(xs, xl, -ISLAND_Y, -ISLAND_Y + w, z, zd, ("-X", "+Y", "-Z")),
                                       (xs, xl, ISLAND_Y - w, ISLAND_Y, z, zd, ("-X", "-Y", "-Z")),
                                       (xl - w, xl, -ISLAND_Y + w, ISLAND_Y - w, z, zd, ("-X", "+Y", "-Y", "-Z"))]
                      + [(xl - 0.24, xl, a, b, z, z + 0.012, ("-Z",)) for a, b in ((-OPEN[1], -OPEN[0]), (OPEN[0], OPEN[1]))], "stripe"))
    yi, yo, xr = ISLAND_Y - 0.18, OPEN[1] + 0.05, xe - 0.10
    out += _rail(D, "pm", [(xs + 0.05, -yi, zd), (xr - 0.08, -yi, zd), (xr - 0.08, yi, zd), (xs + 0.05, yi, zd)], 1.05, (0, 1, 2, 3))
    for s, tag in ((-1.0, "n"), (1.0, "p")):
        side = [(xs + 0.05, s * yo, z)] + ([((xs + xr) / 2, s * yo, z)] if n > 1 else []) + [(xr, s * yo, z)]
        out += _rail(D, f"p{tag}", side, 1.10, range(len(side)))
        rr, hw = s * R["rr"], R["half"]
        out.append((D._box(f"detrail_b{tag}", X, seam_x(), rr - hw, rr + hw, R["z0"], R["z1"]), "galv"))
        out.append(_boxes(D, f"railhang_b{tag}", [(x + 0.27, x + 0.33, rr - 0.03, rr + 0.03, R["z1"], zc, ("+Z", "-Z"))
                                                  for x in xm], "galv"))
        yt = s * R["yt"]
        out.append((cs2_kit.add_cyl(f"tyre_b{tag}", 0.20, 0.12, (xm[0], yt, R["zt"]), rot=(math.pi / 2, 0.0, 0.0), segments=6), "rubber"))
        out.append((D._box(f"tyrebank_b{tag}", xm[0] - 0.4, xm[0] + 0.4, yt - 0.11, yt + 0.11, R["zt"] + 0.25, zc, drop=("+Z",)),
                    "darksteel"))
        # the rolled-up gate over the opening, its last slats hanging out
        y0, y1 = sorted((s * (OPEN[0] - 0.05), s * (OPEN[1] + 0.05)))
        out.append(_boxes(D, f"gatebox_{tag}", [(xb + 0.06, xb + 0.42, y0, y1, 5.52, zc, ("-X", "+Z")),
                                                (xb + 0.10, xb + 0.14, y0 + 0.05, y1 - 0.05, 5.42, 5.52, ("+Z", "+Y", "-Y"))], "galv"))
    out.append(_boxes(D, "lamp_pass", [(xb + 0.7, xe - 0.4, y - 0.07, y + 0.07, zc - 0.05, zc - 0.001, ("+Z",)) for y in (-0.65, 0.65)], "lamp"))
    return out
