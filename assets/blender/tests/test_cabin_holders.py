"""
test_cabin_holders - r137: the gondola 8D's door holders and the gear in them (lift_cabin.py --holders v1).

    blender --background --factory-startup --python-exit-code 1 --python tests\\test_cabin_holders.py [-- --measure]

It builds nothing but skier_gear's carry pair and board (LOD0) at lift_cabin.holder_gear's poses, in a few seconds. Frames: the
raw prefab frame of lift_cabin (x lateral with the doors on -x = GD_OUTBOARD -Y, y up from the cabin underside, z travel);
u = the outboard-positive lateral (-x). The game negates FBX x on import: RiderGearRules mirrors these poses, and LiftBatch
GR137-POSE pins its numbers to the game-frame poses this test prints with --measure.

What it proves (one PASS line, exit 1 on the first failure):
H1 envelope: every seat's pair (pocket i % 4 of holder i // 4) lies inside HOLDER_ENV "gear", the holder boxes (G_HOLD) inside
   HOLDER_ENV "holders". The pairs' reach + 5 mm is the envelope's outboard edge, and that edge is carriers.json gd8 /
   lift_cabin.CARRIERS bounds_lat_m outboard. The tips stay under the roof top (GD_ENV "roof" h1).
H2 towers: every H1 vertex lies inside the union of tram_tower.CARRIER_GD in both pin frames (S6's frames: dz = h - rope point,
   dz = h - hang). The CARRIER_GD rows "holders" / "gear" are HOLDER_ENV's (dz h0 - 4.50 .. h1 - 4.42), lift_tower.GD_CARRIER
   == tram_tower.CARRIER_GD, and lift_tower.GD_HANGER_COL's body column reaches the gear.
H3 stations: the GD_ENV rows "holders" / "gear" are HOLDER_ENV's, and every H1 vertex lies inside the union of GD_ENV. The portal
   rule (lift_terminal_detach.gd_portal_margin) holds at both pins with gd_env_clear, and RAISES when every row keeps GD_CLEAR
   (so GD_CLEAR_GEAR is load-bearing). G2: every row clears the platform edge across by its clearance, or rides
   GD_DECK_CLEAR_M or more over the deck.
H4 aisle: every seat's board (holder_gear "aisle" at HOLD_SEATS) stands over the floor (G_GLS floor_z), inside the cabin's body
   row less a 5 cm wall, and 5 cm or more off every rider of the two rows (a 0.40 x 0.26 x 0.62 m torso on 0.30 x 0.22 x 0.85 m
   legs at each seat, the preview stand-ins).
H5 no two gear pieces intersect (BVH): the eight pairs in their pockets, and the eight boards in the aisle.
H6 the exported 8D body (H6_BODY: assets/import/cabins/G/SkiGondolaCabin8E, LOD0/1/2; a NOTE when it is not exported
   in this checkout): every vertex inside tram_tower.CARRIER_GD in both pin frames and inside GD_ENV, its outboard reach (the
   holders) inside HOLDER_ENV "holders".
"""

import math
import os
import sys
import types

import bpy
import bmesh
import mathutils
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
BLENDER_DIR = os.path.dirname(HERE)
REPO = os.path.dirname(os.path.dirname(BLENDER_DIR))
sys.path.insert(0, BLENDER_DIR)
#: H6: the 8D body the game draws (letter folder, mesh name): E (--holders v2, the boxes in the body paint; same geometry as D)
H6_BODY = ("G", "SkiGondolaCabin8E")

import lift_cabin as LC  # noqa: E402
import lift_tower as LT  # noqa: E402
import tram_tower as TT  # noqa: E402
import lift_terminal_detach as LTD  # noqa: E402
import cs2_validate  # noqa: E402

MEASURE = "--measure" in (sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
OUT = -1.0                      # the raw frame's outboard sign (GD_OUTBOARD -Y = raw -x)
MARGIN = 0.005                  # HOLDER_ENV = the measured extents + this
PG = np.array([[0.0, 1.0, 0.0], [0.0, 0.0, 1.0], [1.0, 0.0, 0.0]])    # skier_gear authoring -> the gear's mesh frame
TOL = 1e-6


def check(ok, what, detail=""):
    if not ok:
        print(f"FAIL test_cabin_holders: {what} {detail}")
        sys.exit(1)
    print(f"  ok  {what} {detail}")


def gear_defs():
    """skier_gear.py runs main() at import: load its definitions only."""
    src = open(os.path.join(BLENDER_DIR, "skier_gear.py"), encoding="utf-8").read()
    src = src[:src.rstrip().rfind("\nmain()")]
    g = {"__name__": "skier_gear_defs", "__file__": os.path.join(BLENDER_DIR, "skier_gear.py")}
    exec(compile(src, g["__file__"], "exec"), g)
    return g


def seat_xz(i):
    """Seat i of the code's cabin floor (SkiCustodyRules.SeatOffset, the game frame) in the raw frame: x negated."""
    S = LC.HOLD_SEATS
    return -(i % 4 - 1.5) * S["col"], (i // 4 - 0.5) * S["row"]


def place(ob, pos, R):
    M3 = R @ PG
    ob.matrix_world = mathutils.Matrix(((*M3[0], pos[0]), (*M3[1], pos[1]), (*M3[2], pos[2]), (0.0, 0.0, 0.0, 1.0)))
    bpy.context.view_layer.update()
    return np.array([(ob.matrix_world @ v.co)[:] for v in ob.data.vertices])


def bvh_of(ob):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.transform(ob.matrix_world)
    t = BVHTree.FromBMesh(bm)
    bm.free()
    return t


def ext(W):
    """(u, h, t) extents of raw-frame vertices: u outboard-positive, h over the underside, |travel|."""
    u = OUT * W[:, 0]
    return (float(u.min()), float(u.max())), (float(W[:, 1].min()), float(W[:, 1].max())), float(np.abs(W[:, 2]).max())


def outside_union(P, boxes):
    """Distance of each lane-frame point (travel, dy, dz) outside the union of carrier boxes (test_gondola_tram_seams)."""
    best = np.full(len(P), np.inf)
    for _bn, bx, dy, dz, _al in boxes:
        lo = np.array([bx[0], dy[0], dz[0]])
        hi = np.array([bx[1], dy[1], dz[1]])
        best = np.minimum(best, np.linalg.norm(np.maximum(0.0, np.maximum(lo - P, P - hi)), axis=1))
    return best


def outside_env(W, env):
    """Distance of each raw-frame vertex outside the union of GD_ENV rows (label, travel, width, h0, h1, center)."""
    u, h, t = OUT * W[:, 0], W[:, 1], np.abs(W[:, 2])
    best = np.full(len(W), np.inf)
    for _lab, tr, la, h0, h1, dy in env:
        du = np.maximum(0.0, np.abs(u - dy) - la / 2.0)
        dh = np.maximum(0.0, np.maximum(h0 - h, h - h1))
        dt = np.maximum(0.0, t - tr / 2.0)
        best = np.minimum(best, np.sqrt(du * du + dh * dh + dt * dt))
    return best


def box_dist(P, lo, hi):
    return np.linalg.norm(np.maximum(0.0, np.maximum(lo - P, P - hi)), axis=1)


def game_pose(pos, R):
    """The raw-frame pose mirrored to the game frame (x negated): (pos, quaternion x y z w)."""
    M = np.diag([-1.0, 1.0, 1.0])
    q = mathutils.Matrix((M @ R @ M).tolist()).to_quaternion()
    return [round(-float(pos[0]), 5), round(float(pos[1]), 5), round(float(pos[2]), 5)], \
        [round(q.x, 5), round(q.y, 5), round(q.z, 5), round(q.w, 5)]


def main():
    SG = gear_defs()
    H, E = LC.G_HOLD, LC.HOLDER_ENV
    seats = LC.HOLD_SEATS["seats"]
    color = SG["WORN_PALETTE"][0]
    pairs, boards = [], []
    for i in range(seats):
        ob = SG["build_skis_carry"](color, lod=0, name=f"pair{i}")
        pos, R = LC.holder_gear("skis", holder=i // 4, pocket=i % 4, outboard=OUT)
        pairs.append((i, ob, place(ob, pos, R), pos, R))
        x, _z = seat_xz(i)
        ob = SG["build_board"](color, lod=0, name=f"board{i}")
        pos, R = LC.holder_gear("aisle", seat=(x, 0.0, 0.0), row=i // 4, outboard=OUT)
        boards.append((i, ob, place(ob, pos, R), pos, R))

    if MEASURE:
        for i, _ob, W, pos, R in pairs:
            gp, gq = game_pose(pos, R)
            print(f"[measure] pair game seat {i}: u {ext(W)[0]}, h {ext(W)[1]}, |t| {ext(W)[2]:.4f}; game pos {gp} rot {gq}")
        for i, _ob, W, pos, R in boards:
            gp, gq = game_pose(pos, R)
            print(f"[measure] board game seat {i}: u {ext(W)[0]}, h {ext(W)[1]}, |t| {ext(W)[2]:.4f}; game pos {gp} rot {gq}")

    # H1 the envelope
    Wp = np.vstack([w for _i, _o, w, _p, _r in pairs])
    (u0, u1), (h0, h1), t = ext(Wp)
    g = E["gear"]
    check(g["u"][0] <= u0 and u1 <= g["u"][1] and g["h"][0] <= h0 and h1 <= g["h"][1] and t <= g["t"],
          "H1 every pocket's pair inside HOLDER_ENV gear",
          f"(u {u0:.4f}..{u1:.4f}, h {h0:.4f}..{h1:.4f}, |t| {t:.4f} in {g})")
    fit = [(g["u"][0], u0 - MARGIN), (g["u"][1], u1 + MARGIN), (g["h"][0], h0 - MARGIN), (g["h"][1], h1 + MARGIN),
           (g["t"], t + MARGIN)]
    check(all(abs(a - b) <= 0.0015 for a, b in fit), "H1 every side of the gear envelope = the pairs' extent + 5 mm (1.5 mm)",
          f"({[(a, round(b, 4)) for a, b in fit]})")
    cat = LC.CARRIERS["gd8"]["bounds_lat_m"]
    import json
    with open(os.path.join(REPO, "catalog", "carriers.json"), encoding="utf-8") as f:
        gd8 = json.load(f)["carriers"]["gd8"]
    check(abs(cat[1] - g["u"][1]) < TOL and abs(gd8["bounds_lat_m"][1] - g["u"][1]) < TOL,
          "H1 bounds_lat_m outboard = HOLDER_ENV gear reach", f"(lift_cabin {cat}, carriers.json {gd8['bounds_lat_m']})")
    hb = E["holders"]
    zc = H["z_center"]
    hz = max(abs(zc[0]), abs(zc[1])) + H["width"] / 2.0 + max(H["rim"], H["foot"][2])
    hu1 = H["u_front"] + H["rim"]
    hh0, hh1 = H["y_bottom"] - H["foot"][0], LC.holder_plate_top() + H["void"]
    fit = [(hb["u"][1], hu1 + MARGIN), (hb["h"][0], hh0 - MARGIN), (hb["h"][1], hh1 + MARGIN), (hb["t"], hz + MARGIN)]
    check(hb["u"][0] <= H["u_bottom"] - 0.05 and all(abs(a - b) <= 0.0015 for a, b in fit),
          "H1 the holder boxes = HOLDER_ENV holders (+ 5 mm, 1.5 mm)",
          f"(u ..{hu1:.4f}, h {hh0:.4f}..{hh1:.4f}, |t| {hz:.4f} in {hb})")
    roof = next(r for r in LTD.GD_ENV if r[0] == "roof")
    check(h1 < roof[4], "H1 the tips under the roof top", f"(tips h {h1:.4f} < roof {roof[4]})")

    # H2 the towers
    worst = {}
    for tag, ref in (("rope-point", LC.G["rope"]), ("grip-top", LC.G["hang"])):
        P = np.stack([Wp[:, 2], OUT * Wp[:, 0], Wp[:, 1] - ref], axis=1)
        worst[tag] = float(outside_union(P, TT.CARRIER_GD).max())
    check(max(worst.values()) <= 1e-4, "H2 every pair vertex inside tram_tower.CARRIER_GD, both pin frames", f"({worst})")
    rows = {r[0]: r for r in TT.CARRIER_GD}
    for name in ("holders", "gear"):
        r, e = rows.get(name), E[name]
        want = ((-e["t"], e["t"]), e["u"], (round(e["h"][0] - LC.G["hang"], 3), round(e["h"][1] - LC.G["rope"], 3)))
        check(r is not None and all(abs(a - b) < TOL for x, y in zip(r[1:4], want) for a, b in zip(x, y)),
              f"H2 CARRIER_GD {name} = HOLDER_ENV", f"({r and r[1:4]} vs {want})")
    check(tuple(LT.GD_CARRIER) == tuple(TT.CARRIER_GD), "H2 lift_tower.GD_CARRIER == tram_tower.CARRIER_GD")
    col = LT.GD_HANGER_COL[1]
    check(col["half"] >= g["u"][1] and col["z0"] <= min(r[3][0] for r in TT.CARRIER_GD if r[0] in ("holders", "gear"))
          and col["z1"] >= max(r[3][1] for r in TT.CARRIER_GD if r[0] in ("holders", "gear")),
          "H2 lift_tower.GD_HANGER_COL body column holds the holders and the gear (C18)", f"({col})")

    # H3 the stations
    env = {r[0]: r for r in LTD.GD_ENV}
    for name in ("holders", "gear"):
        r, e = env.get(name), E[name]
        want = (2.0 * e["t"], e["u"][1] - e["u"][0], e["h"][0], e["h"][1], (e["u"][0] + e["u"][1]) / 2.0)
        check(r is not None and all(abs(a - b) < TOL for a, b in zip(r[1:], want)), f"H3 GD_ENV {name} = HOLDER_ENV",
              f"({r} vs {want})")
    d = float(outside_env(Wp, LTD.GD_ENV).max())
    check(d <= 1e-4, "H3 every pair vertex inside GD_ENV", f"(worst {d:.5f} m outside)")
    carrier = LTD.load_carrier("gd8", os.path.join(REPO, "catalog", "carriers.json"))
    for kind in ("base", "top"):
        p = LTD.params_for(kind, True, carrier)
        m, lab, dz = LTD.gd_portal_margin(p)
        check(m > 0.0, f"H3 G1 portal holds on the {kind} (GD_CLEAR, holder / gear rows GD_CLEAR_GEAR {LTD.GD_CLEAR_GEAR})",
              f"(margin {m:.3f} m, tightest {lab} at pin +{dz})")
    saved = LTD.GD_GEAR_ROWS
    try:
        LTD.GD_GEAR_ROWS = ()
        try:
            LTD.gd_portal_margin(LTD.params_for("base", True, carrier))
            raised = False
        except LTD.ContractError as ex:
            raised = "gear" in str(ex) or "holders" in str(ex)
        check(raised, "H3 negative: GD_CLEAR on the holder / gear rows fails the portal (the named rule bites)")
    finally:
        LTD.GD_GEAR_ROWS = saved
    p = LTD.params_for("base", True, carrier)
    under = p.z_rope - p.hang
    for lab, _tr, la, rh0, _rh1, dy in LTD.GD_ENV:
        gap = LTD.GD_PLAT_IN - (p.lane_y + dy + la / 2.0)
        above = under + rh0 - LTD.DECK_H
        check(gap >= LTD.gd_env_clear(lab) - TOL or above >= LTD.GD_DECK_CLEAR_M - TOL,
              f"H3 G2 platform: row {lab}", f"(across {gap:.3f} m, over the deck {above:.3f} m)")

    # H4 the aisle boards
    floor = LC.G_GLS["floor_z"]
    body = env["body"]
    riders = []
    for i in range(seats):
        x, z = seat_xz(i)
        riders.append((np.array([x - 0.20, 0.85, z - 0.13]), np.array([x + 0.20, 1.47, z + 0.13])))
        riders.append((np.array([x - 0.15, 0.0, z - 0.11]), np.array([x + 0.15, 0.85, z + 0.11])))
    for i, _ob, W, _pos, _R in boards:
        u = OUT * W[:, 0]
        check(float(W[:, 1].min()) >= floor - TOL, f"H4 board {i} over the floor", f"(lowest {W[:, 1].min():.4f} >= {floor})")
        inside = (u.min() >= body[5] - body[2] / 2.0 + 0.05 and u.max() <= body[5] + body[2] / 2.0 - 0.05
                  and np.abs(W[:, 2]).max() <= body[1] / 2.0 - 0.05)
        check(bool(inside), f"H4 board {i} inside the cabin less a 5 cm wall",
              f"(u {u.min():.3f}..{u.max():.3f}, |t| {np.abs(W[:, 2]).max():.3f})")
        gap = min(float(box_dist(W, lo, hi).min()) for lo, hi in riders)
        check(gap >= 0.05, f"H4 board {i} 5 cm or more off the riders", f"({gap:.3f} m)")

    # H5 no two pieces meet
    for group, name in ((pairs, "pairs"), (boards, "boards")):
        trees = [(i, bvh_of(ob)) for i, ob, _w, _p, _r in group]
        hits = [(a, b) for k, (a, ta) in enumerate(trees) for b, tb in trees[k + 1:] if ta.overlap(tb)]
        check(not hits, f"H5 no two {name} intersect", f"({hits})")

    # H6 the exported body
    h6 = "not exported here (NOTE)"
    letter, body = H6_BODY
    d8 = os.path.join(REPO, "assets", "import", "cabins", letter, body)
    if os.path.isfile(os.path.join(d8, f"{body}.fbx")):
        reach = []
        for lod in ("", "_LOD1", "_LOD2"):
            objs = cs2_validate.import_fbx_temp(os.path.join(d8, f"{body}{lod}.fbx"))
            try:
                V = np.vstack([np.array([v.co[:] for v in o.data.vertices]) for o in objs if o.type == "MESH"]) / 100.0
            finally:
                cs2_validate.remove_objects(objs)
            out = {}
            for tag, ref in (("rope-point", LC.G["rope"]), ("grip-top", LC.G["hang"])):
                P = np.stack([V[:, 2], OUT * V[:, 0], V[:, 1] - ref], axis=1)
                out[tag] = round(float(outside_union(P, TT.CARRIER_GD).max()), 6)
            de = float(outside_env(V, LTD.GD_ENV).max())
            ub = float((OUT * V[:, 0]).max())
            reach.append(round(ub, 4))
            check(max(out.values()) <= 1e-4 and de <= 1e-4 and ub <= hb["u"][1] + 1e-6,
                  f"H6 {body}{lod or '_LOD0'} ({len(V)} verts) inside CARRIER_GD (both pin frames), GD_ENV, "
                  "the holders' reach", f"(outside {out}, GD_ENV {de:.5f}, outboard {ub:.4f} <= {hb['u'][1]})")
        h6 = f"exported 8D LOD0/1/2 inside (outboard {reach})"
    print(f"PASS test_cabin_holders: H1 pairs u {u0:.3f}..{u1:.3f} h {h0:.3f}..{h1:.3f} |t| {t:.3f} inside HOLDER_ENV, "
          f"bounds_lat_m {cat}; H2 CARRIER_GD both pin frames; H3 GD_ENV, G1 portals (GD_CLEAR_GEAR {LTD.GD_CLEAR_GEAR}, "
          f"negative raises), G2 platforms; H4 {seats} aisle boards on the floor, inside, >= 5 cm off the riders; "
          f"H5 no overlaps; H6 {h6}")


main()
