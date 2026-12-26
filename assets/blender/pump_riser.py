"""
pump_riser.py - SkiPumpRiserA, the pipe riser a bought pump adds to the front of the snowmaking pump house.

    blender --background --factory-startup --python-exit-code 1 --python assets/blender/pump_riser.py -- --out <folder>

WHAT. A 0.35 m steel pipe comes out of the ground, passes a gate valve with an orange hand wheel, bends and enters the wall
at 1.40 m. A pressure gauge faces the road above the wheel. A conduit runs up the wall to the bay lamp. The lamp is the
vanilla WallLight03, a sub-object of the riser prefab (LAMP_ROW). It is not modeled here (vanilla props first).
Code places one riser per bought pump. The prop is never saved.

WHY MODELED. The vanilla dump has no single valve riser: WaterPipe* are twin 0.25 m pipes in a steel frame without a wheel
(docs/research/1.2/R267.md, dump search).

AXES. +X = away from the wall (toward the road), origin on the wall line at grade (recipes/operations.py PUMP_ANCHORS).
PIPE_X and PIPE_Z are the recipe's own numbers. The two riser flanges enclose the building's blind flanges.

COLOR. Pipe, flanges and valve = paint, recolor slot 1 (gray default). Bare galvanized steel draws as a dark mirror on a round
pipe. Hand wheel = safety plastic, slot 2 (orange default, like the hydrants). Gauge dial = slot 3 (light default).

BUDGET. LOD0 cap 400 tris (+5 % = 420), 512 x 512 texture set (snow_props.TEX_FLOOR), LODs by tools/lod-policy.json.
"""

import argparse
import math
import os
import sys

import bpy
import mathutils

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import bldg_recipes  # noqa: E402
import cs2_asset     # noqa: E402
import snow_props as SP  # noqa: E402

NAME = "SkiPumpRiserA"
ATLAS = 512
CAP = 420
SEG = 8                       # pipe segments (0.35 m pipe, seen from the city camera)
BEND_DEG = (45.0,)            # joints of the pipe bend between its two ends
WHEEL_SEG = 10
#: --look built (preview): rounder pipe, bend and hand wheel. Its cap is a proposal, not a decision
BUILT = {"SEG": 12, "BEND_DEG": (30.0, 60.0), "WHEEL_SEG": 16, "CAP": 640}
PIPE_R = 0.175
FLANGE_R = 0.275
BEND_R = 0.28
VALVE_Z = 0.72                # hand wheel height
WHEEL_R = 0.23
LAMP_Z = 1.78                 # wall plate of the lamp (part of the vanilla mesh)
#: vanilla lamp on the riser prefab, game local (x, y, z), facing +z
LAMP_ROW = ("WallLight03", "7dc1256672985f840a2e4884a5c4f31a", (0.0, LAMP_Z, 0.0), (0.0, 0.0, 0.0, 1.0), 0)
#: recolor defaults (sRGB) of the prefab
TINT = {"R": (0.58, 0.61, 0.63), "G": (0.85, 0.25, 0.10), "B": (1.0, 1.0, 1.0)}
#: parts each far level drops (cs2_asset.finish_with_lods)
LOD_DELETE = (("Conduit", "GaugeStem", "Spoke"),
              ("Conduit", "Gauge", "Spoke", "Bonnet"))


def recipe_numbers():
    """(PIPE_X, PIPE_Z) of the pump house recipe: one source for the building and the prop."""
    rec = bldg_recipes.get_recipe("pumphouse")
    g = rec.builder.__globals__
    return float(g["PIPE_X"]), float(g["PIPE_Z"])


def _pipe_run(name, rings, caps_out):
    """One closed-section pipe through `rings` = [(center, axis u, axis v, radius)]: quads between neighbors, faces out."""
    verts, faces = [], []
    for c, u, v, r in rings:
        for j in range(SEG):
            a = 2.0 * math.pi * (j + 0.5) / SEG
            verts.append(c + u * (r * math.cos(a)) + v * (r * math.sin(a)))
    for i in range(len(rings) - 1):
        ci = (rings[i][0] + rings[i + 1][0]) * 0.5
        axis = rings[i + 1][0] - rings[i][0]
        for j in range(SEG):
            j2 = (j + 1) % SEG
            idx = [i * SEG + j, (i + 1) * SEG + j, (i + 1) * SEG + j2, i * SEG + j2]
            ctr = sum((verts[k] for k in idx), mathutils.Vector()) / 4.0
            if axis.length < 1e-6:                       # a flange face: along the pipe, away from the thicker side
                want = caps_out[i]
            else:
                want = ctr - ci
            faces.append((idx, want))
    return SP._mk(name, verts, faces)


def build(pipe_x, pipe_z):
    V = mathutils.Vector
    X, Y, Z = V((1, 0, 0)), V((0, 1, 0)), V((0, 0, 1))
    parts = []
    # ---- the run: ground, flange over the blind flange, gate valve body, bend, wall --------------------------------
    def vert(z, r):
        return (V((pipe_x, 0.0, z)), X, Y, r)
    rings, caps = [], {}

    def add(ring, face=None):
        if face is not None:
            caps[len(rings) - 1] = face
        rings.append(ring)
    add(vert(0.0, PIPE_R))
    add(vert(0.12, PIPE_R))
    add(vert(0.12, FLANGE_R), -Z)
    add(vert(0.25, FLANGE_R))
    add(vert(0.25, PIPE_R), Z)
    add(vert(VALVE_Z - 0.15, PIPE_R))                    # valve body with crisp shoulders
    add(vert(VALVE_Z - 0.15, 0.235), -Z)
    add(vert(VALVE_Z + 0.15, 0.235))
    add(vert(VALVE_Z + 0.15, PIPE_R), Z)
    add(vert(pipe_z - BEND_R, PIPE_R))
    cx, cz = pipe_x - BEND_R, pipe_z - BEND_R
    half = math.radians(45.0 / (len(BEND_DEG) + 1))
    for deg in BEND_DEG:
        a = math.radians(deg)
        c = V((cx + BEND_R * math.cos(a), 0.0, cz + BEND_R * math.sin(a)))
        add((c, X * math.cos(a) + Z * math.sin(a), Y, PIPE_R / math.cos(half) * 0.97))
    add((V((cx, 0.0, pipe_z)), Z, Y, PIPE_R))
    add((V((0.09, 0.0, pipe_z)), Z, Y, PIPE_R))
    add((V((0.09, 0.0, pipe_z)), Z, Y, FLANGE_R), X)
    add((V((0.0, 0.0, pipe_z)), Z, Y, FLANGE_R))
    parts.append((_pipe_run("Riser", rings, caps), SP.Z_LIVERY))
    # ---- bonnet, stem and hand wheel, facing the road ------------------------------------------------------------
    x0 = pipe_x + 0.21
    wx = pipe_x + 0.42
    parts.append((SP.add_lathe("Bonnet", [(x0, 0.11), (wx - 0.10, 0.065), (wx - 0.10, 0.0)], ["out", "+x"],
                               mathutils.Matrix.Translation((0.0, 0.0, VALVE_Z)), segments=6), SP.Z_LIVERY))
    parts.append((SP.add_bar("Stem", (wx - 0.10, 0, VALVE_Z), (wx + 0.03, 0, VALVE_Z), 0.035, 0.035), SP.Z_GALV))
    wheel = SP.add_torus("Wheel", (0, 0, 0), WHEEL_R, 0.026, segments=WHEEL_SEG, sides=3)
    wheel.data.transform(mathutils.Matrix.Translation((wx, 0.0, VALVE_Z)) @ mathutils.Matrix.Rotation(math.pi / 2, 4, "Y"))
    parts.append((wheel, SP.Z_PLASTIC))
    for k, a in enumerate((math.radians(45), math.radians(135))):
        d = V((0.0, math.cos(a), math.sin(a))) * (WHEEL_R - 0.01)
        c = V((wx, 0.0, VALVE_Z))
        parts.append((SP.add_bar(f"Spoke{k}", tuple(c - d), tuple(c + d), 0.034, 0.018, up=(1, 0, 0)), SP.Z_PLASTIC))
    hub = SP.add_disc("WheelHub", wx + 0.032, 0.05, 1, mathutils.Matrix.Translation((0, 0, VALVE_Z)), segments=6)
    parts.append((hub, SP.Z_PLASTIC))
    # ---- pressure gauge on the pipe above the wheel, clear of the lamp -------------------------------------------
    gx, gz = pipe_x + PIPE_R + 0.075, VALVE_Z + 0.36
    parts.append((SP.add_bar("GaugeStem", (pipe_x + PIPE_R - 0.03, 0, gz), (gx, 0, gz), 0.035, 0.035), SP.Z_GALV))
    m = mathutils.Matrix.Translation((gx, 0.0, gz))
    parts.append((SP.add_lathe("GaugeCase", [(-0.025, 0.0), (-0.025, 0.085), (0.035, 0.085)], ["-x", "out"], m, segments=8),
                  SP.Z_RUBBER))
    parts.append((SP.add_disc("GaugeDial", 0.030, 0.078, 1, m, segments=8), SP.Z_ACCENT))
    # ---- conduit up the wall to the lamp -------------------------------------------------------------------------------
    parts.append((SP.add_bar("Conduit", (0.017, 0.0, pipe_z + FLANGE_R - 0.02), (0.017, 0.0, LAMP_Z + 0.02), 0.03, 0.03,
                             up=(1, 0, 0)), SP.Z_GALV))
    return parts


def make(out_root, finish=True, args=None):
    """Build, bake, export: <out_root>/<NAME>/. `args` = the command line, for the manifest. Returns a stats dict."""
    SP.clear_scene()
    px, pz = recipe_numbers()
    parts = build(px, pz)
    # the origin is the wall line at grade: finish() may not move it (base_pivot drops the lowest vertex to z 0, it is there)
    obj = SP.finish(parts, NAME, ATLAS, base_pivot=False, smooth=True)
    cs2_asset.validate_asset_name(NAME)
    tris = SP.tri_count(obj)
    lo = [min(v.co[i] for v in obj.data.vertices) for i in range(3)]
    hi = [max(v.co[i] for v in obj.data.vertices) for i in range(3)]
    print(f"[riser] LOD0 {tris} tris (cap {CAP}), bounds {[round(v, 3) for v in lo]} .. {[round(v, 3) for v in hi]}")
    if tris > CAP:
        raise RuntimeError(f"{NAME}: {tris} tris over the {CAP} cap")
    if abs(lo[2]) > 1e-4:
        raise RuntimeError(f"{NAME}: lowest vertex at z {lo[2]:.4f}, the pipe must start at grade")
    d = os.path.join(os.path.abspath(out_root), NAME)
    SP.build_maps("riser", obj, NAME, d, ATLAS // 2, do_finish=finish, repack=finish, panel_seams=False)
    cs2_asset.export_fbx(obj, os.path.join(d, f"{NAME}.fbx"))
    lods = cs2_asset.finish_with_lods(obj, NAME, delete_prefixes=LOD_DELETE, label=f"[riser] {NAME}")
    lt = []
    for i, lod in enumerate(lods, 1):
        lt.append(SP.tri_count(lod))
        cs2_asset.export_fbx(lod, os.path.join(d, f"{NAME}_LOD{i}.fbx"))
        bpy.data.objects.remove(lod, do_unlink=True)
    cs2_asset.write_settings(d, NAME, supplied_lods=tuple(range(1, len(lods) + 1)))
    if args:                # letter A has no manifest; the import tools need one
        import cs2_validate
        cs2_validate.write_manifest(d, NAME, {"generator": "pump_riser.py", "args": args, "tris": dict(enumerate([tris] + lt))})
    print(f"[riser] PASS LOD0 {tris}, LODs {lt} -> {d}")
    return {"tris": tris, "lods": lt, "lo": lo, "hi": hi, "dir": d}


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--no-finish", action="store_true")
    ap.add_argument("--look", default="off", choices=("off", "built"), help="built = rounder pipe and wheel (BUILT)")
    ap.add_argument("--letter", default="A", help="last letter of the asset name")
    a = ap.parse_args(argv)
    if a.look == "built":
        globals().update(BUILT)
    globals()["NAME"] = NAME[:-1] + a.letter
    make(a.out, finish=not a.no_finish, args=vars(a) if a.letter != "A" else None)


if __name__ == "__main__":
    main()
