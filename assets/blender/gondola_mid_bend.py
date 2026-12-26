"""
gondola_mid_bend.py - the bend between the two halls of an angled gondola mid station (SkiGondolaMidBend).

The passage at the open back of the stations (lift_gondola_shell, lift_gondola_through), swept TURN degrees around P. One straight
module of a third of the bend is built and baked in the stations' own frame, then set three times and bent. One model turns left
and right. Origin on the center line in the middle of the bend at ground level, P at RADIUS behind it, local +z away from P.
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import cs2_asset  # noqa: E402
import cs2_bake  # noqa: E402
import cs2_compose  # noqa: E402
import cs2_preview  # noqa: E402
import cs2_uv  # noqa: E402
import cs2_validate  # noqa: E402
import far_shell  # noqa: E402
import lift_gondola_shell as G  # noqa: E402
import lift_gondola_through as T  # noqa: E402
import lift_terminal  # noqa: E402
import lift_terminal_detach as D  # noqa: E402
from carrier_split import manifest_args  # noqa: E402

NAME = "SkiGondolaMidBend"
TURN = 30.0                     # degrees
RADIUS = 12.10                  # m from P to the center line
MODULES, STEPS = 3, 2           # steps of 5 degrees: 1.8 cm off the true curve at the center line
CAP = 6000
ATLAS = 1024
SKIRT = -1.50                   # the slab's edge goes down this far, for a slope
RAIL_END = 0.16                 # the halls' railings stop this far before the lot's edge, these do too
OUTER_RAIL = 4.65
COL_Y, COL = 6.05, 0.10         # columns under the eave: center, half width
RIB = (0.045, 0.035)
RIGID = ("post_", "railhang_", "tire", "lamp_", "col_")       # stay straight, turned as a whole
LOD1_GONE = ("skinrib_", "batten_", "railhang_", "tire", "rail_pm_1", "rail_pn_1", "rail_pp_1")
LOD2_GONE = LOD1_GONE + ("belt_", "post_", "rail_", "lamp_", "detrail_")
DENSITY = {"roof_shell": 1.2, "soffit": 0.8, "eavesof_": 0.8}               # all of it is close to the camera
LOD_TOL = {1: 0.03, 2: far_shell.CURVE_TOL}

CEILING = ((0.0, 3.0, 4.5, 6.0), (0.74, 0.74, 0.82, 0.93))    # (m from the center line, factor): the shade on the halls' eave at the joint

L = RADIUS * math.radians(TURN) / MODULES
CUTS = [L * (i / STEPS - 0.5) for i in range(STEPS + 1)]


def install():
    """The stations' tables, with the module as the length of the roof."""
    D.LOOK, D.TEXPASS, D.GD_IDENTITY, D.LIVERY, D.THROUGH = "shell", "v1", None, "off", True
    G.install(D, "top", True, "light")
    T.install(D)
    D.density_for = lambda p: DENSITY
    D.roof_extent = lambda p: (CUTS[0], CUTS[-1])
    D.ROOF_SLICE_M = L / STEPS
    return D.params_for("top", True, D.load_carrier("gd8", None))


# --------------------------------------------------------------------------------------------------------------------------
# The straight module: x along the way, y across, on the stations' section
# --------------------------------------------------------------------------------------------------------------------------

def run(name, key, quads):
    """Faces along the module, cut at each step: [((y, z), (y, z), normal (ny, nz))]."""
    mb = D._MB()
    for x0, x1 in zip(CUTS, CUTS[1:]):
        for (ya, za), (yb, zb), (ny, nz) in quads:
            mb.f([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], (0.0, ny, nz))
    return mb.obj(name), key


def bar(y0, y1, z0, z1, drop=()):
    """The four long faces of a bar, for `run`."""
    out = [("-Y", ((y0, z0), (y0, z1), (-1, 0))), ("+Y", ((y1, z0), (y1, z1), (1, 0))),
           ("-Z", ((y0, z0), (y1, z0), (0, -1))), ("+Z", ((y0, z1), (y1, z1), (0, 1)))]
    return [q for d, q in out if d not in drop]


def boxes(name, key, rows):
    mb = D._MB()
    for x0, x1, y0, y1, z0, z1, drop in rows:
        D._mb_box(mb, x0, x1, y0, y1, z0, z1, drop=drop)
    return mb.obj(name), key


def ribs(pts, zc):
    """One seam on each step, on the first painted seam of its slice, over the skin's own points."""
    out = []
    sl, n = D.roof_slices(CUTS[0], CUTS[-1])

    def off(q, d):
        ln = math.hypot(q[0], q[1] - zc)
        return q[0] + q[0] / ln * d, q[1] + (q[1] - zc) / ln * d
    for k, (x0, x1) in enumerate(sl):
        x = x0 + 0.5 * (x1 - x0) / n
        mb = D._MB()
        for a, b in zip(pts, pts[1:]):
            m = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2 - zc)
            for s in (-1.0, 1.0):
                mb.f([(x + s * RIB[0] / 2, *off(a, -0.004)), (x + s * RIB[0] / 2, *off(b, -0.004)), (x, *off(b, RIB[1])),
                      (x, *off(a, RIB[1]))], (s * 3.0, *m))
        out.append((mb.obj(f"skinrib_{k}"), "skin"))
    return out


def module(p):
    B = G.Body(D, p)
    pts, zc = B.section(G.SEGS), B.cz - 3.0
    W, W2, zh = p.chord_half - G.BAND_IN, p.w_half, p.z_top - G.HEAD_DROP
    ze, zt = zh + G.EDGE_H, B.foot - 0.04
    z, zd = D.GD_FLOOR_Z, D.DECK_H
    out = [(o, "skin") for o, _k in D.roof_shell_slices(pts, zc, CUTS[0], CUTS[-1], D.ROOF_T)] + ribs(pts, zc)
    for s, tag in ((1.0, "p"), (-1.0, "n")):
        out.append(run(f"band_{tag}", "accent3", [((s * W, ze), (s * W, zt), (s, 0))]))
        out.append(run(f"bandfoot_{tag}", "bronze", [((s * W, zh), (s * W, ze), (s, 0))]))
        y0, y1 = sorted((s * (W - 0.004), s * (p.chord_half + 0.03)))
        out.append(run(f"belt_{tag}", "trim", bar(y0, y1, B.foot - 0.115, B.foot - 0.005, ("-Y" if s > 0 else "+Y",))))
        y0, y1 = sorted((s * (W - 0.004), s * (W + 0.02)))
        out.append((D._box(f"batten_{tag}", -0.03, 0.03, y0, y1, ze, zt - 0.07, drop=("-Y" if s > 0 else "+Y",)), "accent3"))
    out.append(run("eavesof_b", "soffitwood", [((-W, zh), (0.0, zh), (0, -1)), ((0.0, zh), (W, zh), (0, -1))]))
    out.append(boxes("lamp_pass", "lamp", [(x - 0.40, x + 0.40, y - 0.05, y + 0.05, zh - 0.05, zh - 0.001, ("+Z",))
                                           for x in (-L / 4, L / 4) for y in (-0.65, 0.65)]))
    out.append(boxes("lamp_eave", "lamp", [(x - 0.40, x + 0.40, y - 0.05, y + 0.05, zh - 0.05, zh - 0.001, ("+Z",))
                                           for x in (0.0,) for y in (-W + 0.16, W - 0.16)]))
    # the slab with its skirt, the island with the yellow edge
    I, w = T.ISLAND_Y, D.GD_STRIPE_W
    out.append(run("apron", "concrete", [((-W2, z), (-I, z), (0, 1)), ((I, z), (W2, z), (0, 1))]))
    out.append(run("skirt", "concrete", [((-W2, SKIRT), (-W2, z), (-1, 0)), ((W2, SKIRT), (W2, z), (1, 0))]))
    for e, x, d in ((0, CUTS[0], -1.0), (1, CUTS[-1], 1.0)):
        out.append((D._quad(f"skirt_e{e}", [(x, -W2, SKIRT), (x, W2, SKIRT), (x, W2, z), (x, -W2, z)], (d, 0.0, 0.0)), "concrete"))
    out.append(run("platf_m", "concrete", [((-I + w, zd), (I - w, zd), (0, 1))]))
    out.append(run("pstripe_m", "stripe", [q for s in (-1, 1) for q in bar(*sorted((s * I, s * (I - w))), z, zd,
                                                                           ("-Z", "+Y" if s < 0 else "-Y"))]))
    # railings: a pair on the island, one outside each lane; posts in the module's middle, end posts at the bend's ends
    for tag, y, zb, h in (("pm", -(I - 0.18), zd, 1.05), ("pm", I - 0.18, zd, 1.05), ("pn", -OUTER_RAIL, z, 1.10),
                          ("pp", OUTER_RAIL, z, 1.10)):
        side = "n" if y < 0 else "p"
        for j, dz in enumerate((h, h / 2)):
            r = 0.028 * math.sqrt(0.5)
            out.append(run(f"rail_{tag}_{j}{side}", "galv", bar(y - r, y + r, zb + dz - r, zb + dz + r)))
        for nm, x in (("e0", CUTS[0]), ("m", 0.0), ("e1", CUTS[-1])):
            out.append((D._cyl_pts(f"post_{nm}_{tag}{side}", (x, y, zb), (x, y, zb + h), 0.026, 4, caps="none"), "galv"))
    # the detach rail with its hangers and tires
    R = D.detach_rail(p)
    for s, tag in ((-1.0, "n"), (1.0, "p")):
        rr, yt, x = s * R["rr"], s * R["yt"], -L / 4
        out.append(run(f"detrail_{tag}", "galv", bar(rr - R["half"], rr + R["half"], R["z0"], R["z1"])))
        out.append(boxes(f"railhang_{tag}", "galv", [(L / 4 - 0.03, L / 4 + 0.03, rr - 0.03, rr + 0.03, R["z1"], zh, ("+Z", "-Z"))]))
        import cs2_kit
        out.append((cs2_kit.add_cyl(f"tire_{tag}", 0.20, 0.12, (x, yt, R["zt"]), rot=(math.pi / 2, 0.0, 0.0), segments=8), "rubber"))
        out.append((D._box(f"tirebank_{tag}", x - 0.36, x + 0.36, yt - 0.11, yt + 0.11, R["zt"] + 0.25, zh, drop=("+Z",)), "darksteel"))
    for tag, y in (("n", -COL_Y), ("p", COL_Y)):
        out.append((D._box(f"col_{tag}", -COL, COL, y - COL, y + COL, z, zh, drop=("+Z", "-Z")), "trim"))
    return out


# --------------------------------------------------------------------------------------------------------------------------
# Finish and bend
# --------------------------------------------------------------------------------------------------------------------------

def shade_ceiling(base, mesh, table):
    """The halls' walls shade their eave, and the bend is baked without halls: its ceiling takes the same tone (linear BaseColor)."""
    size = base.shape[0]
    parts = cs2_compose.part_indices(mesh)
    f = np.ones((size, size), np.float32)
    for poly, sl, mask, X, Y, q, P, _ppm in cs2_compose.iter_face_rasters(mesh, size, cs2_uv.UNIQUE_LAYER, 1.0):
        if not table[int(parts[poly.index]) - 1].startswith("eavesof_"):
            continue
        qm, Pm, Mt = cs2_compose._affine_uv_to_world(q, P)
        x = np.abs(Pm[0] + (X - qm[0]) * Mt[0, 0] + (Y - qm[1]) * Mt[1, 0])
        f[sl] = np.where(mask, np.interp(x, *CEILING), f[sl])
    base[..., 0:3] *= f[..., None]


def bake(t, table, sources, p, folder, name, atlas, ao):
    """The stations' texture pass without their signs and labels."""
    inner = lift_terminal.make_post_compose(t, [])
    specs = D.specs_for(p)
    LD = D._LD()

    def paint(base, nrm, msk, ctl, occ, mesh, A):
        with D._lt_override(detail_specs=specs):
            base, nrm, msk, ctl = inner(base, nrm, msk, ctl, occ, mesh, A)
        D.draw_roof_seams(base, nrm, msk, mesh, table, p)
        if D.flatten_spec(p):
            D.flatten_boards(base, mesh, table, p)
        shade_ceiling(base, mesh, table)
        D.ctl_8bit_exclusive(ctl)
        return base, nrm, msk, ctl
    hook = D.SteppedWeather(paint, lambda s: D.gd_weather_spec(name, s), G.WEATHER_STEPS,
                            mat_roles=LD.lift_mat_roles(t.data, D.gd_mat_roles()), detail_specs=specs(), reserved=[],
                            compose_contact=False)
    share = LD.share_identical(t, table, ("roof_shell",), detail_specs=specs(), cap_m2=0.0, reserved=[], uv_layer=D.SEED_LAYER)
    cs2_bake.bake_unique(t, folder, name, atlas, sources, reserved=[], margin_px=max(2, round(D.PACK_MARGIN_PX * atlas / 2048)),
                         ao_samples=ao, post_compose=hook, emissive=D.has_emissive_map(table), src_uv=D.SEED_LAYER, share=share)


def bent(t, table, name, gone=(), tol=None, tiles=STEPS):
    """The bend from the baked module (net frame: x across, -y along). `tol`: a coarser roof. Returns a new object."""
    src = t.copy()
    src.data = t.data.copy()
    bpy.context.scene.collection.objects.link(src)
    M = far_shell.Mesh(src, table)
    M.drop(*gone) if gone else None
    if tol:
        far_shell.roof(M, tol, tiles)
    M.write()
    half = math.radians(TURN / 2)
    obs = []
    for k in range(MODULES):
        o = src.copy()
        o.data = src.data.copy()
        bpy.context.scene.collection.objects.link(o)
        first, last = k == 0, k == MODULES - 1
        M = far_shell.Mesh(o, table)
        M.drop("col_n" if k != MODULES // 2 else "col_none", *([] if first else ["post_e0", "skirt_e0"]),
               *([] if last else ["post_e1", "skirt_e1"]))
        parts = {}
        for f in M.bm.faces:
            parts.setdefault(M.name(f), set()).update(f.verts)
        turn = math.radians(TURN) * ((k + 0.5) / MODULES - 0.5)
        seen = set()
        for n, vs in parts.items():
            if n.startswith(RIGID) and seen & vs:
                raise RuntimeError(f"{n} shares vertices with another part")
            vs = vs - seen
            seen |= vs
            groups = [vs]
            if n.startswith("lamp_"):                                  # one part, a few boxes: each turns by itself
                groups = [{v for v in vs if (v.co.y > 0) == a and (v.co.x > 0) == b} for a in (0, 1) for b in (0, 1)]
            for g in filter(None, groups):
                mid = sum((v.co for v in g), Vector()) / len(g)
                for v in g:
                    r, s = RADIUS + v.co.x, -v.co.y
                    if n.startswith(RIGID):
                        a, rm = -mid.y / RADIUS + turn, RADIUS + mid.x
                        lim = half - RAIL_END / rm
                        a = max(-lim, min(lim, a)) if n.startswith("post_") else a
                        if not n.startswith(("post_", "col_")):
                            rm *= math.cos(math.radians(TURN) / MODULES / STEPS / 2)      # on the chord, like the rails
                        ds, dr = s + mid.y, v.co.x - mid.x
                        x = -(rm + dr) * math.sin(a) - ds * math.cos(a)
                        y = RADIUS - (rm + dr) * math.cos(a) + ds * math.sin(a)
                    else:
                        a = s / RADIUS + turn
                        if n.startswith("rail_"):
                            lim = half - RAIL_END / r
                            a = max(-lim, min(lim, a))
                        x, y = -r * math.sin(a), RADIUS - r * math.cos(a)
                    v.co.x, v.co.y = x, y
        M.write()
        obs.append(o)
    bpy.data.objects.remove(src, do_unlink=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in obs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=0.0008)
    bpy.ops.mesh.mark_sharp(clear=True)
    bpy.ops.object.mode_set(mode="OBJECT")
    o.name = o.data.name = name
    cs2_asset.shade_by_angle(o, D.SHADE_ANGLE)
    return o


def check(o, table, p):
    """The numbers the prefab side relies on: flush ends, free lanes, no vertex near the ground."""
    bad = []
    M = far_shell.Mesh(o, table)
    half = math.radians(TURN / 2)
    lo_r, hi_r = 99.0, 0.0
    for f in M.bm.faces:
        n = M.name(f)
        for v in f.verts:
            r, a = math.hypot(v.co.x, RADIUS - v.co.y), math.atan2(-v.co.x, RADIUS - v.co.y)
            lo_r, hi_r = min(lo_r, r), max(hi_r, r)
            if (abs(a) - half) * r > 1e-3:
                bad.append(f"{n} stands past the end face")
            if abs(v.co.z) <= 0.02:
                bad.append(f"{n} has a vertex near z 0")
        c = f.calc_center_median()
        r = math.hypot(c.x, RADIUS - c.y)
        zs = [v.co.z for v in f.verts]
        if (7.60 < r < 10.55 or 13.70 < r < 16.60) and max(zs) > 0.031 and min(zs) < 5.08 and c.z > 0.04 \
                and not n.startswith("skirt_e"):
            bad.append(f"{n} stands in a lane (r {r:.2f}, z {c.z:.2f})")
    M.bm.free()
    return sorted(set(bad)), (round(lo_r, 3), round(hi_r, 3))


def make(out_root, atlas=ATLAS, ao=64, args=None):
    lift_terminal.clear_scene()
    p = install()
    name = cs2_asset.validate_asset_name(NAME)
    folder = os.path.join(os.path.abspath(out_root), name)
    os.makedirs(folder, exist_ok=True)
    t, table, sources = D.assemble(module(p), True, p)
    t.name = t.data.name = "BendModule"
    cs2_asset.orient_for_net(t)
    bake(t, table, sources, p, folder, name, atlas, ao)
    obs = [bent(t, table, name)] + [bent(t, table, f"{name}_LOD{k}", gone, LOD_TOL[k], tiles)
                                    for k, gone, tiles in ((1, LOD1_GONE, STEPS), (2, LOD2_GONE, STEPS))]
    tris = [cs2_asset.tri_count(o) for o in obs]
    bad, radii = check(obs[0], table, p)
    print(f"[bend] tris {tris} (cap {CAP}), radii from P {radii}")
    for b in bad:
        print(f"[bend] FINDING {b}")
    if bad or tris[0] > CAP:
        raise RuntimeError(f"{name}: {len(bad)} findings, {tris[0]} tris")
    for o in obs:
        cs2_asset.export_fbx(o, os.path.join(folder, f"{o.name}.fbx"))
    cs2_asset.write_settings(folder, name, supplied_lods=(1, 2))
    lo, hi = (f([v.co[:] for v in obs[0].data.vertices], axis=0) for f in (np.min, np.max))
    for o in obs + [t]:
        o.name = o.data.name = o.name + "Src"
    found = cs2_validate.validate_asset_folder(folder, name, {"kind": "prop", "lod0_cap": CAP, "expected_lods": (1, 2), "hero": True})
    man = {"generator": "gondola_mid_bend.py", "args": args, "tris": tris, "atlas_px": atlas, "radii_from_P_m": radii,
           "turn_deg": TURN, "radius_m": RADIUS,
           "bounds_game_m": {"min": [round(float(v), 3) for v in (lo[0], lo[2], -hi[1])],
                             "max": [round(float(v), 3) for v in (hi[0], hi[2], -lo[1])]},
           "switch_m": cs2_preview.lod_switch_table(hi - lo, tris),
           "warnings": sorted({f[1] for f in found if f[0] == "WARN"})}
    cs2_validate.write_manifest(folder, name, man)
    print(f"[bend] PASS {name} {tris}, bounds {man['bounds_game_m']} -> {folder}")
    return folder


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--atlas", type=int, default=ATLAS)
    ap.add_argument("--ao-samples", type=int, default=64)
    a = ap.parse_args(argv)
    make(a.out, a.atlas, a.ao_samples, args=manifest_args(a, os.path.join(HERE, "..", "..")))


if __name__ == "__main__":
    main()
