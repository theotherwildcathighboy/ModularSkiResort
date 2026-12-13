"""
win_probe.py - WinProbe<Keyword>A: the r165 lit-window probe (2026-12-13). A dev probe, never shipped (no `Ski` prefix).

Question: which interior atlas tile does a lit `_Win` room show for each room id 0-24 (the id the importer reads from the
pane UV cell, int(v*5)*5 + int(u*5), Colossal.AssetPipeline 1.6.2f1 Window.cs:52-71), per atlas keyword in the mesh
file name (SettingsImporter.cs:295-307)? The shader is compiled, so the map is measured: import this probe under several
keyword names, show it in game at night with every room lit, and read each pane against the atlas PNGs on disk.
Answer (r165 field): the tile is RoomIndex % 16 (the importer's room order), NOT the id; see cs2_winmap.py.

Geometry (authoring frame: meters, Z up, origin = ground center; game frame = (-x, z, -y), PIPELINE rule T):
  main mesh  a 16 x 16 x 16 m box (four walls + roof), light gray, with a black label under every pane: the pane's room id.
             The labels are drawn MIRRORED in u because the game negates FBX x on import: they read normally in game.
             Each wall also carries a big facade letter (A = -Y, B = +X, C = +Y, D = -X in the authoring frame).
  _Win       25 square panes (2.2 m, pitch 3.0 m) per wall, 5 columns x 5 rows. Pane (col, row) = room id row * 5 + col,
             row 0 at the bottom, col 0 at the viewer's left in Blender (the viewer's RIGHT in game: x is mirrored). Each pane
             is mapped into its own 5 x 5 UV cell with an inset, so every pane is its own room (distinct ids never merge).
             The same 25 ids repeat on all four walls (>= 12 m apart): a facing check.
  No LODs (settings.json {}), the importer then uses LOD0 at every distance.

    blender --background --factory-startup --python-exit-code 1 --python win_probe.py -- --out <scratch dir> \
        [--keywords Default,CommercialHigh,ResidentialHigh,ResidentialLow]

Writes <out>/WinProbe<KW>A/ per keyword ("Default" -> WinProbeA: no keyword in the name, the importer's fallback atlas).
Never point --out at assets/import: the probe must never reach ImportedData's mirror, a preflight or a package.
"""
import argparse
import os
import sys

import bmesh
import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cs2_asset as CA  # noqa: E402

WALL = 16.0           # m, wall width and height
PANE = 2.2            # m, pane side
PITCH = 3.0           # m, pane pitch
X0 = (WALL - (4 * PITCH + PANE)) / 2.0   # 0.9 m from the wall edge to the first pane
Z0 = 1.0              # m, bottom of row 0
OUT_OFF = 0.03        # m, panes stand this far in front of the wall
TEX = 1024            # px, one wall = the whole texture (64 px/m)
INSET = 0.10          # fraction of a UV cell: pane island inset (the first vertex stays inside its cell)
KEYWORDS = ("Default", "CommercialHigh", "ResidentialHigh", "ResidentialLow")

# 5 x 7 bitmap glyphs, rows top to bottom
FONT = {
    "0": ["01110", "10001", "10011", "10101", "11001", "10001", "01110"],
    "1": ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
    "2": ["01110", "10001", "00001", "00010", "00100", "01000", "11111"],
    "3": ["11110", "00001", "00001", "01110", "00001", "00001", "11110"],
    "4": ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
    "5": ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
    "6": ["00110", "01000", "10000", "11110", "10001", "10001", "01110"],
    "7": ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
    "8": ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
    "9": ["01110", "10001", "10001", "01111", "00001", "00010", "01100"],
    "A": ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
    "B": ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
    "C": ["01110", "10001", "10000", "10000", "10000", "10001", "01110"],
    "D": ["11100", "10010", "10001", "10001", "10001", "10010", "11100"],
}
FACADES = (("A", (0.0, -1.0)), ("B", (1.0, 0.0)), ("C", (0.0, 1.0)), ("D", (-1.0, 0.0)))


def args_():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--keywords", default=",".join(KEYWORDS))
    return ap.parse_args(a)


def asset_name(kw):
    return "WinProbeA" if kw == "Default" else f"WinProbe{kw}A"


def draw_text(img, text, cx, cy, h_px, mirror=True):
    """Black glyphs centered at pixel (cx, cy) (y from the TOP), glyph height h_px. mirror: flipped left-right."""
    s = max(1, int(round(h_px / 7.0)))
    gw = 5 * s
    gap = s
    w = len(text) * gw + (len(text) - 1) * gap
    x = int(cx - w / 2)
    y0 = int(cy - 7 * s / 2)
    blk = np.zeros((7 * s, w), bool)
    for i, ch in enumerate(text):
        g = FONT[ch]
        for r in range(7):
            for c in range(5):
                if g[r][c] == "1":
                    blk[r * s:(r + 1) * s, i * (gw + gap) + c * s:i * (gw + gap) + (c + 1) * s] = True
    if mirror:
        blk = blk[:, ::-1]
    sub = img[y0:y0 + blk.shape[0], x:x + blk.shape[1], :3]
    sub[blk] = (0.02, 0.02, 0.02)


def build_textures(asset_dir, name):
    px_m = TEX / WALL
    base = np.zeros((TEX, TEX, 4), np.float32)
    base[..., :3] = 0.72
    base[..., 3] = 1.0
    for row in range(5):
        for col in range(5):
            # mirrored u (game frame): pane (col) sits at u = WALL - (X0 + col * PITCH + PANE) .. WALL - (X0 + col * PITCH)
            um1 = WALL - (X0 + col * PITCH)
            um0 = um1 - PANE
            z0 = Z0 + row * PITCH
            base[int(TEX - (z0 + PANE + 0.12) * px_m):int(TEX - (z0 - 0.12) * px_m),
                 int((um0 - 0.12) * px_m):int((um1 + 0.12) * px_m), :3] = 0.25
            draw_text(base, str(row * 5 + col), (um0 + um1) / 2 * px_m, TEX - (z0 - 0.42) * px_m, 0.50 * px_m)
    # facade letters: four 1.6 m glyph boxes in the top band (y 0 .. 0.8 m below the top edge) at u 2, 6, 10, 14 m; each
    # facade's top band UVs point at its own letter (uv_wall)
    for i, (letter, _) in enumerate(FACADES):
        draw_text(base, letter, (2.0 + 4.0 * i) * px_m, 0.40 * px_m, 0.6 * px_m)
    nrm = np.zeros((TEX, TEX, 4), np.float32)
    nrm[..., 0] = 0.5
    nrm[..., 1] = 0.5
    nrm[..., 2] = 1.0
    nrm[..., 3] = 1.0
    msk = np.zeros((TEX, TEX, 4), np.float32)
    msk[..., 3] = 0.25
    ctl = np.zeros((TEX, TEX, 4), np.float32)
    for m, arr, data in (("BaseColor", base, False), ("Normal", nrm, True), ("MaskMap", msk, True),
                         ("ControlMask", ctl, True)):
        CA._write_png(os.path.join(asset_dir, f"{name}_{m}.png"), f"{name}_{m}", arr, TEX, data)


def quad(bm, uvl, pts, uvs):
    vs = [bm.verts.new(p) for p in pts]
    f = bm.faces.new(vs)
    for loop, uv in zip(f.loops, uvs):
        loop[uvl].uv = uv
    return f


def build_main(name):
    """Four walls (outward), a roof. Wall UV: u = position along the wall from the viewer's left (Blender view), mirrored
    (1 - u) so the game's x mirror shows the texture as drawn; v = height / WALL. The top 0.8 m strip of each wall maps to
    its own facade letter."""
    h = WALL / 2.0
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    for i, (letter, (nx, ny)) in enumerate(FACADES):
        # right axis for a viewer outside looking at the wall: right = up x n
        rx, ry = -ny, nx                # Blender: up (0, 0, 1) x n (nx, ny, 0) = (-ny, nx, 0)
        cx, cy = nx * h, ny * h

        def P(s, z):
            # s = 0 .. WALL from the viewer's left
            return (cx + rx * (s - h), cy + ry * (s - h), z)

        def U(s, z):
            return (1.0 - s / WALL, z / WALL)
        zt = WALL - 0.8
        quad(bm, uvl, [P(0, 0), P(WALL, 0), P(WALL, zt), P(0, zt)], [U(0, 0), U(WALL, 0), U(WALL, zt), U(0, zt)])
        # letter band: map the whole band to the letter's box (u 2 + 4i -+ 0.8 m)
        lu0, lu1 = (2.0 + 4.0 * i - 1.0) / WALL, (2.0 + 4.0 * i + 1.0) / WALL
        quad(bm, uvl, [P(0, zt), P(WALL, zt), P(WALL, WALL), P(0, WALL)],
             [(lu0, zt / WALL), (lu1, zt / WALL), (lu1, 1.0 - 0.001), (lu0, 1.0 - 0.001)])
    # roof (gray, UV in a label-free corner of the wall texture)
    quad(bm, uvl, [(-h, -h, WALL), (h, -h, WALL), (h, h, WALL), (-h, h, WALL)],
         [(0.40, 0.92), (0.45, 0.92), (0.45, 0.94), (0.40, 0.94)])
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def build_win(name):
    """25 panes per wall; pane (col, row) -> UV cell (col, row) with INSET; u grows to the viewer's right (cs2_submesh
    _pane_axes convention), v grows up."""
    h = WALL / 2.0
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    for letter, (nx, ny) in FACADES:
        rx, ry = -ny, nx
        cx, cy = nx * (h + OUT_OFF), ny * (h + OUT_OFF)
        for row in range(5):
            for col in range(5):
                s0 = X0 + col * PITCH
                z0 = Z0 + row * PITCH

                def P(s, z):
                    return (cx + rx * (s - h), cy + ry * (s - h), z)
                c0, r0 = col / 5.0 + INSET / 5.0, row / 5.0 + INSET / 5.0
                c1, r1 = (col + 1) / 5.0 - INSET / 5.0, (row + 1) / 5.0 - INSET / 5.0
                quad(bm, uvl, [P(s0, z0), P(s0 + PANE, z0), P(s0 + PANE, z0 + PANE), P(s0, z0 + PANE)],
                     [(c0, r0), (c1, r0), (c1, r1), (c0, r1)])
    me = bpy.data.meshes.new(name + "_Win")
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name + "_Win", me)
    bpy.context.collection.objects.link(ob)
    return ob


def win_ids(ob):
    """The importer's rule per polygon (first loop)."""
    lay = ob.data.uv_layers.active
    out = []
    for p in ob.data.polygons:
        u, v = lay.data[p.loop_start].uv
        out.append(int(min(max(v, 0), 0.999) * 5) * 5 + int(min(max(u, 0), 0.999) * 5))
    return out


def main():
    a = args_()
    out = os.path.abspath(a.out)
    if os.sep + os.path.join("assets", "import") in out:
        raise SystemExit("win_probe: never write the probe under assets/import")
    for kw in [k.strip() for k in a.keywords.split(",") if k.strip()]:
        if kw != "Default" and kw not in KEYWORDS:
            raise SystemExit(f"keyword {kw!r}: one of {KEYWORDS}")
        name = asset_name(kw)
        CA.validate_asset_name(name)
        bpy.ops.wm.read_factory_settings(use_empty=True)
        d = os.path.join(out, name)
        os.makedirs(d, exist_ok=True)
        build_textures(d, name)
        main_ob = build_main(name)
        win = build_win(name)
        ids = win_ids(win)
        expect = [r * 5 + c for _ in FACADES for r in range(5) for c in range(5)]
        if ids != expect:
            raise RuntimeError(f"{name}: pane ids {ids[:30]} != expected {expect[:30]}")
        CA.assign_material(main_ob, name, d)
        CA.export_fbx(main_ob, os.path.join(d, f"{name}.fbx"))
        win.name = f"{name}_Win"
        win.data.name = f"{name}_Win"
        CA.export_fbx(win, os.path.join(d, f"{name}_Win.fbx"))
        CA.write_settings(d, name)
        print(f"[win_probe] {name}: main {CA.tri_count(main_ob)} tris, _Win {CA.tri_count(win)} tris "
              f"({len(ids)} panes, ids 0-24 x {len(FACADES)} walls) -> {sorted(os.listdir(d))}")


if __name__ == "__main__":
    main()
