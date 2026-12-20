"""
lod_preview.py - the LOD review sheet of exported asset folders: LOD0 / LOD1 / LOD2 side by side, close up and at the distance
where each level takes over, with the triangle counts on the image. It reads finished folders (LOD FBXs + maps, sharers resolved
through settings.json sharedAssets), so every generator that exports a chain gets the same sheet.

    blender --background --factory-startup --python-exit-code 1 --python lod_preview.py -- \
        --dirs <asset dir> [<asset dir> ...] --out <png dir> [--night] [--samples 16] [--json <summary.json>]

One PNG per asset, `<out>/<Name>_lods.png`, top to bottom:
    title     name, tris per level and the share of LOD0, the switch distances.
    close     every level from the same three-quarter camera, framed on LOD0 (noon, the shipped maps, default recolor tints).
    around    every level from yaw 0 (the prefab front), 90, 180 (the back), 270 and a high camera (r251: a LOD that kept only
              the front sheets of single-sided skis looked right from the one close camera and lost every item from behind).
              --no-around skips it.
    switch    for each k >= 1, LOD(k-1) | LODk rendered at d_k, the distance where LODk takes over: a 1080-line frame at the rig's
              45 deg vertical fov (the engine's 540 / tan(fov / 2) pixel scale), cropped to the object and enlarged with
              nearest-neighbor pixels so the real on-screen size stays readable (the label gives the height in screen pixels).
    night     (--night, buildings with a `_Win` sub-mesh) the close row at dusk: `_Win` faces glow warm where a level ships them.
              Approximation: the game draws an interior atlas there, the sheet draws flat warm light.
Every material draws single-sided (backface culling), as the game does: a sheet seen from behind does not show here either.
d_k = cs2_preview.lod_switch_table (RequiredBatchesSystem: a level switches when the coarser mesh's mean triangle is about one
pixel), at LOD quality Medium zoomed out (lodFactor 652); at ground zoom every distance halves.
"""

import argparse
import json
import math
import os
import sys

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset    # noqa: E402
import cs2_preview as P   # noqa: E402
import cs2_validate       # noqa: E402
import lift_tower   # noqa: E402

CLOSE_RES = (560, 460)
AROUND_RES = (300, 250)
AROUND_VIEWS = (("YAW 0 FRONT", (0.0, -1.0, 0.58)), ("YAW 90", (1.0, 0.0, 0.58)), ("YAW 180 BACK", (0.0, 1.0, 0.58)),
                ("YAW 270", (-1.0, 0.0, 0.58)), ("HIGH", (0.6, -0.8, 2.2)))    # toward the camera; 0.58 = 30 deg down
FAR_RES = (1920, 1080)            # the engine's pixel scale assumes 1080 lines (540 / tan(fov / 2))
FAR_PANEL_H = 300
FAR_PANEL_MIN_W = 340
VIEW_DIR = (1.0, -1.2, 0.45)
FAR_BG = (0.62, 0.70, 0.80, 1.0)  # flat sky behind the transparent far frames
WIN_DAY = (0.04, 0.05, 0.06)
NO_MAPS = (0.55, 0.55, 0.55)      # a level whose maps are not in reach (a family-sheet sharer built alone): flat gray, labeled
WIN_NIGHT = (1.0, 0.72, 0.42)
TEXT = (0.08, 0.08, 0.08, 1.0)
CELL = 3                          # 5x7 font cell in px


# ---------------------------------------------------------------------------------------------------------------------
# Labels (the 5x7 bitmap font of ski_icons_sheet; arrays here are TOP-DOWN until written)
# ---------------------------------------------------------------------------------------------------------------------

def _font():
    import ski_icons_sheet
    return ski_icons_sheet.FONT


def text_strip(lines, width, bg=(0.97, 0.97, 0.95, 1.0), cell=CELL):
    """A top-down (h, width, 4) strip with `lines` in the 5x7 font, left-aligned."""
    font = _font()
    lh = 9 * cell
    strip = np.empty((lh * len(lines) + cell * 2, width, 4), np.float32)
    strip[:] = bg
    for li, line in enumerate(lines):
        y0 = cell + li * lh
        x = cell * 2
        for ch in line:
            g = font.get(ch.upper(), font[" "])
            for ry, row in enumerate(g):
                for rx, bit in enumerate(row):
                    if bit == "1":
                        ya, xa = y0 + ry * cell, x + rx * cell
                        if xa + cell <= width:
                            strip[ya:ya + cell, xa:xa + cell] = TEXT
            x += 6 * cell
    return strip


def label_panel(top_down, text, cell=CELL):
    """Stack a one-line label over a top-down panel."""
    return np.concatenate([text_strip([text], top_down.shape[1], cell=cell), top_down], axis=0)


def vstack(rows, pad=6):
    w = max(r.shape[1] for r in rows)
    out = []
    for i, r in enumerate(rows):
        if r.shape[1] < w:
            r = np.concatenate([r, np.full((r.shape[0], w - r.shape[1], 4), (0.5, 0.5, 0.5, 1.0), np.float32)], axis=1)
        out.append(r)
        if i < len(rows) - 1:
            out.append(np.full((pad, w, 4), (0.5, 0.5, 0.5, 1.0), np.float32))
    return np.concatenate(out, axis=0)


def hstack(panels, pad=6):
    h = max(p.shape[0] for p in panels)
    out = []
    for i, p in enumerate(panels):
        if p.shape[0] < h:
            p = np.concatenate([p, np.full((h - p.shape[0], p.shape[1], 4), (0.5, 0.5, 0.5, 1.0), np.float32)], axis=0)
        out.append(p)
        if i < len(panels) - 1:
            out.append(np.full((h, pad, 4), (0.5, 0.5, 0.5, 1.0), np.float32))
    return np.concatenate(out, axis=1)


# ---------------------------------------------------------------------------------------------------------------------
# Asset folder reading
# ---------------------------------------------------------------------------------------------------------------------

def _settings(asset_dir):
    p = os.path.join(asset_dir, "settings.json")
    if not os.path.isfile(p):
        return {}
    with open(p, "r", encoding="utf-8-sig") as fh:
        return json.load(fh)


def map_prefix(asset_dir, name, level):
    """(dir, prefix) of the maps the importer gives level `level` (sharedAssets resolved, dedicated LOD sets honored)."""
    shared = _settings(asset_dir).get("sharedAssets") or {}
    key = f"{name}_BaseColor.png" if level == 0 else f"{name}_LOD{level}_BaseColor.png"
    if os.path.isfile(os.path.join(asset_dir, key)):
        return asset_dir, key[:-len("_BaseColor.png")]
    tgt = shared.get(key)
    if tgt:
        full = os.path.normpath(os.path.join(asset_dir, tgt))
        if os.path.isfile(full):
            return os.path.dirname(full), os.path.basename(full)[:-len("_BaseColor.png")]
    if level:
        return map_prefix(asset_dir, name, 0)
    return None, None                     # e.g. a family-sheet sharer built alone: the sheet owner's folder is not there


def read_levels(asset_dir):
    name = os.path.basename(os.path.normpath(asset_dir))
    levels = []
    k = 0
    while True:
        stem = name if k == 0 else f"{name}_LOD{k}"
        fbx = os.path.join(asset_dir, stem + ".fbx")
        if not os.path.isfile(fbx):
            break
        subs = sorted(f for f in os.listdir(asset_dir)
                      if f.startswith(stem + "_") and f.endswith(".fbx") and "_LOD" not in f[len(stem):])
        levels.append({"level": k, "fbx": fbx, "subs": [os.path.join(asset_dir, s) for s in subs]})
        k += 1
    if not levels:
        raise FileNotFoundError(f"{asset_dir}: no {name}.fbx")
    return name, levels


def _import(path, rig):
    """Re-import an FBX of cs2_asset.export_fbx: raw cm, Y up -> meters, Z up (cs2_validate's exact inverse, not a guess)."""
    objs = cs2_validate.import_fbx_temp(path)
    meshes = [o for o in objs if o.type == "MESH"]
    for o in objs:
        if o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)
    if not meshes:
        raise RuntimeError(f"{path}: no mesh imported")
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    o = meshes[0]
    o.matrix_world = cs2_validate._import_matrix() @ o.matrix_world
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    rig.track(o)
    return o


def mesh_area(obj):
    return sum(p.area for p in obj.data.polygons)


# ---------------------------------------------------------------------------------------------------------------------
# Rendering
# ---------------------------------------------------------------------------------------------------------------------

LONG_RATIO = 6.0                  # a body this many times longer than its height and width: the close row frames one end


def _close_target(rig, body):
    """(object to frame, framed a part?): the body, or for a long thin body (a 30 m closure rope) a helper box over its first
    eighth along the long axis, so the close row is close enough to judge."""
    center, size = lift_tower.world_bounds(body)
    ax = max(range(3), key=lambda i: size[i])
    others = [size[i] for i in range(3) if i != ax]
    if size[ax] < LONG_RATIO * max(max(others), 0.5):
        return body, False
    lo = center - size / 2.0
    hi = center + size / 2.0
    hi[ax] = lo[ax] + size[ax] / 8.0
    me = bpy.data.meshes.new("lodprev_close")
    me.from_pydata([(x, y, z) for x in (lo.x, hi.x) for y in (lo.y, hi.y) for z in (lo.z, hi.z)], [], [])
    helper = bpy.data.objects.new("lodprev_close", me)
    bpy.context.scene.collection.objects.link(helper)
    helper.hide_render = True
    rig.track(helper)
    return helper, True


def _single_sided(objs):
    """Backface culling on every material of `objs`: the game draws single-sided, so must the sheet (r251)."""
    for o in objs:
        for m in o.data.materials:
            if m is not None:
                m.use_backface_culling = True


def _flat_material(rig, name, rgb, emit=0.0):
    mat = rig.track_data(bpy.data.materials, bpy.data.materials.new(name))
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (*rgb, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.15
    if emit:
        bsdf.inputs["Emission Color"].default_value = (*rgb, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit
    return mat


def _show_only(objs, all_objs):
    for o in all_objs:
        o.hide_render = o not in objs


def _render_top_down(rig, path, transparent=False):
    P._render(rig, path, engine="EEVEE", transparent=transparent)
    img = P._load_rgba(path)
    os.remove(path)
    return img[::-1].copy()


def _crop_alpha(img, pad=10):
    ys, xs = np.nonzero(img[..., 3] > 0.02)
    if ys.size == 0:
        return img[:8, :8], 0
    y0, y1 = max(ys.min() - pad, 0), min(ys.max() + pad + 1, img.shape[0])
    x0, x1 = max(xs.min() - pad, 0), min(xs.max() + pad + 1, img.shape[1])
    return img[y0:y1, x0:x1], int(ys.max() - ys.min() + 1)


def _over_bg(img):
    a = img[..., 3:4]
    out = img.copy()
    out[..., :3] = img[..., :3] * a + np.asarray(FAR_BG[:3], np.float32) * (1.0 - a)
    out[..., 3] = 1.0
    return out


def sheet(asset_dir, out_dir, night=False, samples=16, around=True):
    name, levels = read_levels(asset_dir)
    anchor = bpy.data.objects.new("lodprev_anchor", bpy.data.meshes.new("lodprev_anchor"))
    bpy.context.scene.collection.objects.link(anchor)
    rig = P._Rig(anchor, samples)
    try:
        bodies, subs, no_maps = [], [], []
        for lv in levels:
            o = _import(lv["fbx"], rig)
            o.name = f"{name}_prev_LOD{lv['level']}"
            mdir, mpre = map_prefix(asset_dir, name, lv["level"])
            if mdir is None:
                P._assign(o, _flat_material(rig, f"{o.name}_mat", NO_MAPS))
                no_maps.append(lv["level"])
            else:
                P._assign(o, P._pbr_material(rig, mdir, mpre, None, mat_name=f"{o.name}_mat"))
            bodies.append(o)
            ss = []
            for sp in lv["subs"]:
                s = _import(sp, rig)
                s.name = f"{o.name}_{os.path.basename(sp)[:-4].split('_')[-1]}"
                ss.append(s)
            subs.append(ss)
        all_objs = bodies + [s for ss in subs for s in ss]
        tris = [cs2_asset.tri_count(b) + sum(cs2_asset.tri_count(s) for s in ss) for b, ss in zip(bodies, subs)]
        body_tris = [cs2_asset.tri_count(b) for b in bodies]
        center, size = lift_tower.world_bounds(bodies[0])
        table = P.lod_switch_table(size, tris, area=mesh_area(bodies[0]))
        sc = rig.scene
        cam = P._make_camera(rig)
        P._make_world(rig, **P.NOON)
        ground = P._make_ground(rig)
        gscale = max(1.0, 3.0 * max(size) / P.GROUND_SIZE_M)
        ground.scale = (gscale, gscale, 1.0)
        ground.location = (center[0], center[1], 0.0)
        day_win = _flat_material(rig, "lodprev_win_day", WIN_DAY)
        for s in [s for ss in subs for s in ss]:
            P._assign(s, day_win)
        _single_sided(all_objs)
        tmp = os.path.join(out_dir, f"_{name}_tmp.png")

        # close row
        close = []
        sc.render.resolution_x, sc.render.resolution_y = CLOSE_RES
        target, part = _close_target(rig, bodies[0])
        P._frame(cam, target, VIEW_DIR, CLOSE_RES)
        for k, (b, ss) in enumerate(zip(bodies, subs)):
            _show_only([b, ground] + ss, all_objs + [ground])
            img = _render_top_down(rig, tmp)
            pct = "" if k == 0 else f" ({100.0 * tris[k] / tris[0]:.0f} %)"
            sub_t = f", {tris[k] - body_tris[k]} in windows" if ss else ""
            flat = "  FLAT, NO MAPS" if k in no_maps else ""
            close.append(label_panel(img, f"LOD{k}  {tris[k]} tris{pct}{sub_t}{flat}"))
        rows = [label_panel(hstack(close), "CLOSE, SAME CAMERA, NOON" + (", ONE END OF A LONG OBJECT" if part else ""), cell=2)]

        # around rows: every level from four yaws and a high camera, framed on LOD0 per view
        if around:
            sc.render.resolution_x, sc.render.resolution_y = AROUND_RES
            level_rows = []
            for k, (b, ss) in enumerate(zip(bodies, subs)):
                panels = []
                for label, vdir in AROUND_VIEWS:
                    P._frame(cam, bodies[0], vdir, AROUND_RES)
                    _show_only([b, ground] + ss, all_objs + [ground])
                    panels.append(label_panel(_render_top_down(rig, tmp), f"LOD{k}  {label}", cell=2))
                level_rows.append(hstack(panels))
            rows.append(label_panel(vstack(level_rows), "AROUND: EVERY LEVEL FROM 4 YAWS AND HIGH, SINGLE-SIDED AS IN GAME",
                                    cell=2))

        # switch row: LOD(k-1) | LODk at d_k
        far = []
        ground.hide_render = True
        sc.render.resolution_x, sc.render.resolution_y = FAR_RES
        for k in range(1, len(bodies)):
            d = table["switch"][k]
            P._aim(cam, center, VIEW_DIR, d)
            pair = []
            for j in (k - 1, k):
                _show_only([bodies[j]] + subs[j], all_objs + [ground])
                img = _render_top_down(rig, tmp, transparent=True)
                crop, px = _crop_alpha(img)
                crop = _over_bg(crop)
                up = max(1, int(round(FAR_PANEL_H / max(crop.shape[0], 1))))
                crop = np.repeat(np.repeat(crop, up, axis=0), up, axis=1)
                if crop.shape[1] < FAR_PANEL_MIN_W:
                    side = np.empty((crop.shape[0], FAR_PANEL_MIN_W - crop.shape[1], 4), np.float32)
                    side[:] = FAR_BG
                    half = side.shape[1] // 2
                    crop = np.concatenate([side[:, :half], crop, side[:, half:]], axis=1)
                head = text_strip([f"LOD{j}  {tris[j]} TRIS", f"AT {d:.0f} M: {px} PX TALL (X{up})"], crop.shape[1], cell=2)
                pair.append(np.concatenate([head, crop], axis=0))
            far.append(hstack(pair, pad=2))
        if far:
            rows.append(label_panel(hstack(far, pad=16), "WHERE EACH LEVEL TAKES OVER (1080P, 45 DEG FOV, LOD MEDIUM ZOOMED OUT)", cell=2))
        ground.hide_render = False

        # night row (buildings with window sub-meshes)
        if night and any(subs):
            for o in list(sc.objects):
                if o.type == "LIGHT" and o in rig.objects:
                    o.hide_render = True
            P._make_world(rig, **P.DUSK)
            glow = _flat_material(rig, "lodprev_win_night", WIN_NIGHT, emit=4.0)
            for s in [s for ss in subs for s in ss]:
                P._assign(s, glow)
            nightrow = []
            sc.render.resolution_x, sc.render.resolution_y = CLOSE_RES
            P._frame(cam, bodies[0], VIEW_DIR, CLOSE_RES)
            for k, (b, ss) in enumerate(zip(bodies, subs)):
                _show_only([b, ground] + ss, all_objs + [ground])
                img = _render_top_down(rig, tmp)
                nightrow.append(label_panel(img, f"LOD{k}  DUSK" + ("" if ss else "  NO WINDOW MESH")))
            rows.append(label_panel(hstack(nightrow), "DUSK, WINDOWS AS FLAT WARM LIGHT (THE GAME DRAWS ITS INTERIOR ATLAS)", cell=2))

        title = [f"{name}   " + "  /  ".join(f"LOD{k} {t}" for k, t in enumerate(tris)),
                 "SWITCH " + "  ".join(f"LOD{k} FROM {table['switch'][k]:.0f} M" for k in table["switch"])
                 + f"  CULL {table['cull']:.0f} M"]
        body = vstack(rows)
        img = vstack([text_strip(title, body.shape[1]), body])
        path = os.path.join(out_dir, f"{name}_lods.png")
        P._write_rgba(path, img[::-1].copy())
        print(f"[lod_preview] {name}: tris {tris} switch {[round(v) for v in table['switch'].values()]} m -> {path}")
        return {"name": name, "tris": tris, "body_tris": body_tris, "switch_m": [round(v, 1) for v in table["switch"].values()],
                "cull_m": round(table["cull"], 1), "png": path, "dir": os.path.abspath(asset_dir)}
    finally:
        rig.restore()
        for o in list(bpy.data.objects):
            if o.name.startswith(f"{name}_prev_") or o is anchor:
                bpy.data.objects.remove(o, do_unlink=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--dirs", nargs="+", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--night", action="store_true")
    ap.add_argument("--samples", type=int, default=16)
    ap.add_argument("--json", default=None)
    ap.add_argument("--no-around", action="store_true", help="skip the around rows (4 yaws + high per level)")
    a = ap.parse_args(argv)
    os.makedirs(a.out, exist_ok=True)
    rows = [sheet(os.path.abspath(d), os.path.abspath(a.out), night=a.night, samples=a.samples,
                  around=not a.no_around) for d in a.dirs]
    if a.json:
        old = []
        if os.path.isfile(a.json):
            with open(a.json, "r", encoding="utf-8") as fh:
                old = [r for r in json.load(fh) if r["name"] not in {x["name"] for x in rows}]
        with open(a.json, "w", encoding="utf-8") as fh:
            json.dump(old + rows, fh, indent=2)


if __name__ == "__main__":
    main()
