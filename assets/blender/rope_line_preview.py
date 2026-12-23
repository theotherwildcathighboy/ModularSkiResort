"""
rope_line_preview.py - preview frames of the drawn rope line (rope_line.py), beside the safety net and the closure rope.

    cd assets/blender
    blender --background --factory-startup --python-exit-code 1 --python rope_line_preview.py -- --out <dir> [--only near,curve]

lay_line() places tiles as the game does: a drawn line is split into edges of at most 16 m, an edge runs straight in height from
node to node, round(length / 4 m) whole tiles are stretched to the edge, and every node gets a post. Posts and pennants stay plumb on a
slope (seen on the safety net in the game). Units are meters, Blender z up.
"""

import argparse
import math
import os
import sys
import tempfile

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cs2_asset             # noqa: E402
import cs2_preview           # noqa: E402
import rope_line as R        # noqa: E402
import safety_fence as F     # noqa: E402
import safety_fence_b as B   # noqa: E402
import trail_signs as T      # noqa: E402

MAX_EDGE_M = 16.0            # CursorAimSystem.FenceMaxEdgeM
TEST_EDGE_M = 9.0            # the tile test line has more nodes: more joints with a post
Vec = mathutils.Vector


# --------------------------------------------------------------------------------------
# Laying a line
# --------------------------------------------------------------------------------------

def straight(length, heading_deg=0.0, start=(0.0, 0.0)):
    """(length, f(s) -> ((x, y), (dx, dy)))"""
    c, s = math.cos(math.radians(heading_deg)), math.sin(math.radians(heading_deg))
    return length, lambda q: ((start[0] + c * q, start[1] + s * q), (c, s))


def arc(radius, sweep_deg, heading_deg=0.0, start=(0.0, 0.0)):
    """Left turn of `radius` (negative: right turn) through sweep_deg."""
    h0 = math.radians(heading_deg)

    def at(q):
        h = h0 + q / radius
        return ((start[0] + radius * (math.sin(h) - math.sin(h0)), start[1] - radius * (math.cos(h) - math.cos(h0))),
                (math.cos(h), math.sin(h)))
    return abs(radius) * math.radians(sweep_deg), at


def nodes_of(length, max_edge=MAX_EDGE_M):
    n = max(1, int(math.ceil(length / max_edge - 1e-6)))
    return [length * k / n for k in range(n + 1)]


def lay_edge(tile, name, path, s0, s1, height, tiles):
    """One edge: `tiles` copies of the net-oriented tile, stretched to [s0, s1], straight in height between its nodes."""
    src = F._prefab_co(tile)
    za, zb = height(*path(s0)[0]), height(*path(s1)[0])
    out = []
    for i in range(tiles):
        f = (i + (src[:, 2] + R.TILE / 2) / R.TILE) / tiles
        co = np.empty_like(src)
        for k, (t, (lat, up, _z)) in enumerate(zip(f, src)):
            (x, y), (dx, dy) = path(s0 + t * (s1 - s0))
            co[k] = (x - dy * lat, y + dx * lat, za + t * (zb - za) + up)
        me = tile.data.copy()
        me.vertices.foreach_set("co", co.ravel())
        me.update()
        o = bpy.data.objects.new(f"{name}_{i}", me)
        bpy.context.collection.objects.link(o)
        out.append(o)
    return out


def place(src, name, xy, heading, z):
    """A plumb copy of a net-oriented mesh (travel = -y) at xy, turned to `heading` (dx, dy)."""
    o = bpy.data.objects.new(name, src.data.copy())
    bpy.context.collection.objects.link(o)
    o.matrix_world = (
        mathutils.Matrix.Translation((xy[0], xy[1], z))
        @ mathutils.Matrix.Rotation(math.atan2(heading[1], heading[0]) + math.pi / 2, 4, "Z"))
    return o


def lay_line(tile, post, name, length, path, height, max_edge=MAX_EDGE_M):
    """Tiles + node posts of a whole drawn line. Returns (tile objects, post objects)."""
    ns = nodes_of(length, max_edge)
    tiles, posts = [], []
    for k in range(len(ns) - 1):
        count = max(1, R.tile_count(ns[k + 1] - ns[k]))
        tiles += lay_edge(tile, f"{name}_e{k}", path, ns[k], ns[k + 1], height, count)
    for k, s in enumerate(ns):
        xy, d = path(s)
        posts.append(place(post, f"{name}_n{k}", xy, d, height(*xy)))
    return tiles, posts


# --------------------------------------------------------------------------------------
# Scene
# --------------------------------------------------------------------------------------

def ground_fn(grade=0.0, bumps=0.0, across=0.0):
    """Hill side: `grade` along +x, `across` along +y, and uneven ground of about +-1.4 x bumps."""
    def h(x, y):
        z = grade * x + across * y
        if bumps:
            z += bumps * (np.sin(x / 5.3 + 0.7) * np.cos(y / 7.1 + 0.4) + 0.4 * np.sin(x / 2.1 + 1.0) * np.sin(y / 2.6 + 0.3))
        return z
    return h


def pbr(name, asset_dir, size, tint=(1.0, 1.0, 1.0)):
    """The shipped maps on a single-sided material: BaseColor x tint, alpha, gloss and normal."""
    mat = B._preview_material(name, asset_dir, size, tint, tint, "r")
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    img = bpy.data.images.load(os.path.join(asset_dir, f"{name}_Normal.png"), check_existing=True)
    img.colorspace_settings.name = "Non-Color"
    tex, nm = nt.nodes.new("ShaderNodeTexImage"), nt.nodes.new("ShaderNodeNormalMap")
    tex.image = img
    nm.uv_map = "UVMap"
    nt.links.new(tex.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def ground_material(kind):
    mat = bpy.data.materials.new(f"Ground_{kind}")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 0.9
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    stops, scale, bump = {
        "snow": (((0.76, 0.79, 0.84), (0.86, 0.88, 0.91)), 0.5, 0.05),
        "grass": (((0.050, 0.075, 0.022), (0.135, 0.165, 0.060)), 1.3, 0.12)}[kind]
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = scale
    noise.inputs["Detail"].default_value = 12.0
    noise.inputs["Roughness"].default_value = 0.68
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position, ramp.color_ramp.elements[1].position = 0.32, 0.68
    for e, c in zip(ramp.color_ramp.elements, stops):
        e.color = (*c, 1.0)
    bn = nt.nodes.new("ShaderNodeBump")
    bn.inputs["Distance"].default_value = bump
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    nt.links.new(noise.outputs["Fac" if "Fac" in noise.outputs else 0], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(noise.outputs[0], bn.inputs["Height"])
    nt.links.new(bn.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def make_ground(h, kind, x0, x1, y0, y1, step):
    xs, ys = np.arange(x0, x1 + step / 2, step), np.arange(y0, y1 + step / 2, step)
    X, Y = np.meshgrid(xs, ys, indexing="ij")
    Z = h(X, Y) + 0.0 * X
    n, m = X.shape
    idx = np.arange(n * m).reshape(n, m)
    faces = np.stack([idx[:-1, :-1], idx[1:, :-1], idx[1:, 1:], idx[:-1, 1:]], -1).reshape(-1, 4)
    me = bpy.data.meshes.new("Ground")
    me.from_pydata(np.stack([X, Y, Z], -1).reshape(-1, 3).tolist(), [], faces.tolist())
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    o = bpy.data.objects.new("Ground", me)
    bpy.context.collection.objects.link(o)
    me.materials.append(ground_material(kind))
    return o


def figure(xy, z, yaw=0.0):
    """A 1.75 m stand-in person (legs, jacket, helmet) as a scale cue."""
    def mat(name, rgb):
        return bpy.data.materials.get(name) or B._flat_material(name, rgb, 0.6)
    parts = (((0.0, 0.10), 0.075, 0.0, 0.86, "FigPants", (0.02, 0.02, 0.03)), ((0.0, -0.10), 0.075, 0.0, 0.86, "FigPants", (0, 0, 0)),
             ((0.0, 0.0), 0.20, 0.80, 1.48, "FigJacket", (0.02, 0.10, 0.28)))
    for (dx, dy), r, a, b, mn, rgb in parts:
        c, s = math.cos(yaw), math.sin(yaw)
        bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=r, depth=b - a,
                                            location=(xy[0] + c * dx - s * dy, xy[1] + s * dx + c * dy, z + (a + b) / 2))
        bpy.context.active_object.data.materials.append(mat(mn, rgb))
    bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=12, radius=0.135, location=(xy[0], xy[1], z + 1.615))
    bpy.ops.object.shade_smooth()
    bpy.context.active_object.data.materials.append(mat("FigHelmet", (0.55, 0.56, 0.60)))


def label(text, xy, z, size=0.5):
    cu = bpy.data.curves.new("Label", "FONT")
    cu.body, cu.size, cu.align_x = text, size, "CENTER"
    o = bpy.data.objects.new("Label", cu)
    bpy.context.collection.objects.link(o)
    o.location, o.rotation_euler = (xy[0], xy[1], z + 0.08), (math.radians(35.0), 0.0, 0.0)
    cu.materials.append(bpy.data.materials.get("LabelInk") or B._flat_material("LabelInk", (0.02, 0.02, 0.02), 0.8))


def shoot(path, eye, target, res=(1600, 900), sun=(38.0, (-0.5, -0.8)), samples=64, fov=cs2_preview.VERTICAL_FOV_DEG):
    sc = bpy.context.scene
    cd = bpy.data.cameras.new("Cam")
    cd.sensor_fit, cd.sensor_height = "VERTICAL", 24.0
    cd.lens = 12.0 / math.tan(math.radians(fov) / 2.0)
    cd.clip_start, cd.clip_end = 0.05, 5000.0
    cam = bpy.data.objects.new("Cam", cd)
    sc.collection.objects.link(cam)
    cam.location = Vec(eye)
    cam.rotation_euler = (Vec(target) - Vec(eye)).to_track_quat("-Z", "Y").to_euler()
    sc.camera = cam
    F._sky(sun[0], F._sky_rotation_for(sun[1]))
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    jpg = path.lower().endswith(".jpg")
    sc.render.image_settings.file_format = "JPEG" if jpg else "PNG"
    sc.render.image_settings.color_mode = "RGB"
    if jpg:
        sc.render.image_settings.quality = 92
    sc.view_settings.view_transform, sc.view_settings.look = "AgX", "None"
    for eng in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
        try:
            sc.render.engine = eng
            break
        except TypeError:
            continue
    sc.view_settings.exposure = 0.5
    sc.eevee.taa_render_samples = samples
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print(f"[rope_preview] {os.path.basename(path)}")


# --------------------------------------------------------------------------------------
# Kit: the meshes and materials of the three families
# --------------------------------------------------------------------------------------

class Kit:
    def __init__(self, work):
        self.dirs = {}
        maps = R.paint_maps()
        for n in (R.NAME, R.POST_NAME):
            self._maps(work, n, maps, R.ATLAS)
        self._maps(work, B.NAME, B.paint_maps(), B.ATLAS)
        self._maps(work, F.POST_NAME, F.paint_post_maps(), F.A_POST)
        self.work = work

    def _maps(self, work, name, maps, size):
        d = self.dirs[name] = os.path.join(work, name)
        os.makedirs(d, exist_ok=True)
        F.write_maps(d, name, maps, size)

    def fresh(self):
        """Empty scene with the meshes built anew and hidden."""
        F.clear_scene()
        for c in (bpy.data.curves, bpy.data.meshes, bpy.data.materials):
            for i in list(c):
                c.remove(i)
        self.rope = [R.build_tile(0), R.build_tile(1)]
        self.post = R.build_post()
        self.net, self.net_post = B.build_tile(0), F.build_post()
        self.closure = T.build_asset("SkiClosureRope12")
        cname = T.mesh_name("SkiClosureRope12")
        if cname not in self.dirs:
            d = self.dirs[cname] = os.path.join(self.work, cname)
            os.makedirs(d, exist_ok=True)
            T.write_maps("SkiClosureRope12", self.closure[1], d)
        self.closure = self.closure[0]
        self.src = self.rope + [self.post, self.net, self.net_post, self.closure]
        tint = B._lin(B.TINT_SRGB)
        self.mats = {"rope": pbr(R.NAME, self.dirs[R.NAME], R.ATLAS), "post": pbr(R.POST_NAME, self.dirs[R.POST_NAME], R.ATLAS),
                     "net": pbr(B.NAME, self.dirs[B.NAME], B.ATLAS, tint), "net_post": pbr(F.POST_NAME, self.dirs[F.POST_NAME], F.A_POST, tint),
                     "closure": pbr(cname, self.dirs[cname], T.A)}
        for o in self.src:
            o.hide_render = True

    def _dress(self, objs, mat):
        for o in objs:
            o.data.materials.clear()
            o.data.materials.append(self.mats[mat])

    def rope_line(self, length, path, h, lod=0, name="rope", max_edge=MAX_EDGE_M):
        t, p = lay_line(self.rope[lod], self.post, name, length, path, h, max_edge=max_edge)
        self._dress(t, "rope")
        self._dress(p, "post")
        return t, p

    def net_line(self, length, path, h):
        t, p = lay_line(self.net, self.net_post, "net", length, path, h)
        self._dress(t, "net")
        self._dress(p, "net_post")

    def closure_at(self, xy, h, heading_deg=0.0):
        o = bpy.data.objects.new("closure", self.closure.data.copy())
        bpy.context.collection.objects.link(o)
        c, s = math.cos(math.radians(heading_deg)), math.sin(math.radians(heading_deg))
        za, zb = h(xy[0] - 6 * c, xy[1] - 6 * s), h(xy[0] + 6 * c, xy[1] + 6 * s)
        o.matrix_world = (mathutils.Matrix.Translation((xy[0], xy[1], (za + zb) / 2))
                          @ mathutils.Matrix.Rotation(math.radians(heading_deg), 4, "Z")
                          @ mathutils.Matrix.Rotation(-math.atan2(zb - za, 12.0), 4, "Y"))
        self._dress([o], "closure")


# --------------------------------------------------------------------------------------
# Frames
# --------------------------------------------------------------------------------------

def frame_near(k, out):
    for kind in ("snow", "grass"):
        k.fresh()
        h = ground_fn(0.06, 0.05)
        make_ground(h, kind, -40, 60, -20, 70, 0.4)
        k.rope_line(32.0, straight(32.0, 0.0, (-16.0, 0.0))[1], h)
        figure((2.6, 1.3), h(2.6, 1.3))
        shoot(os.path.join(out, f"near-{'winter' if kind == 'snow' else 'summer'}.jpg"), (-1.6, -4.0, h(-1.6, -4.0) + 1.7),
              (1.6, 0.0, h(1.6, 0) + 0.80))


def frame_joint(k, out):
    k.fresh()
    h = ground_fn(0.10)
    make_ground(h, "snow", -20, 40, -10, 50, 0.5)
    k.rope_line(24.0, straight(24.0, 0.0, (-12.0, 0.0))[1], h)
    shoot(os.path.join(out, "joint-close.jpg"), (-0.75, -1.15, 1.60), (0.12, 0.0, 1.0), res=(1200, 900))


def frame_slope(k, out):
    for kind in ("snow", "grass"):
        k.fresh()
        h = ground_fn(0.32, 0.45, 0.06)
        make_ground(h, kind, -70, 110, -45, 130, 0.6)
        k.rope_line(60.0, straight(60.0, 0.0, (-30.0, 0.0))[1], h)
        for x, y in ((-12.0, 3.0), (10.0, 2.0), (14.0, -3.5)):
            figure((x, y), h(x, y))
        shoot(os.path.join(out, f"slope60-{'winter' if kind == 'snow' else 'summer'}.jpg"), (-37.0, -9.0, h(-37.0, -9.0) + 4.5),
              (-8.0, 0.0, h(-8.0, 0.0) + 0.5), res=(1920, 1080))


def frame_curve(k, out):
    k.fresh()
    h = ground_fn(0.14, 0.25, 0.08)
    make_ground(h, "snow", -50, 60, -40, 70, 0.4)
    L, p = arc(14.0, 150.0, -60.0, (-6.0, -6.0))
    k.rope_line(L, p, h)
    figure((4.0, 3.0), h(4.0, 3.0))
    shoot(os.path.join(out, "curve-winter.jpg"), (-2.0, -25.0, h(-2, -25) + 10.0), (5.5, -1.0, h(5.5, -1.0)), res=(1920, 1000))


def frame_compare(k, out):
    for kind in ("snow", "grass"):
        k.fresh()
        h = ground_fn(0.0, 0.0)
        make_ground(h, kind, -60, 60, -20, 90, 1.0)
        k.net_line(12.0, straight(12.0, 0.0, (-19.5, 0.0))[1], h)
        k.rope_line(12.0, straight(12.0, 0.0, (-6.0, 0.0))[1], h)
        k.closure_at((13.5, 0.0), h)
        for x, t in ((-13.5, "safety net"), (0.0, "drawn rope line"), (13.5, "closure rope (automatic)")):
            label(t, (x, -1.7), 0.0, 0.8)
        figure((-6.75, 0.6), 0.0)
        figure((6.75, 0.6), 0.0)
        shoot(os.path.join(out, f"compare-{'winter' if kind == 'snow' else 'summer'}.jpg"), (0.0, -34.0, 8.0), (0.0, 0.0, 0.2),
              res=(2400, 620), fov=17.0)


def frame_edges(k, out):
    """Short edges and a sharp corner: 10 m (2 x 5.0), 6 m (2 x 3.0) and 3 m (1 x 3.0), 75 deg turn, on a 45 % slope."""
    k.fresh()
    h = ground_fn(0.45)
    make_ground(h, "snow", -40, 60, -30, 70, 1.0)
    k.rope_line(10.0, straight(10.0, 0.0, (-10.0, 0.0))[1], h, name="e10")
    k.rope_line(6.0, straight(6.0, 75.0, (0.0, 0.0))[1], h, name="e6")
    c, s = 6.0 * math.cos(math.radians(75.0)), 6.0 * math.sin(math.radians(75.0))
    k.rope_line(3.0, straight(3.0, 0.0, (c, s))[1], h, name="e3")
    figure((-3.0, 2.0), h(-3.0, 2.0))
    shoot(os.path.join(out, "edges-corner-45pct.jpg"), (9.5, -12.0, h(9.5, -12.0) + 5.0), (-1.0, 1.5, h(-1.0, 1.5) + 0.5))


def frame_far(k, out):
    for dist, lod, kind in ((60.0, 1, "snow"), (120.0, 1, "snow"), (250.0, 1, "snow"), (120.0, 1, "grass")):
        k.fresh()
        h = ground_fn(0.0, 0.0, 0.12)
        make_ground(h, kind, -400, 400, -250, 700, 5.0)
        k.net_line(48.0, straight(48.0, 0.0, (-52.0, 0.0))[1], h)
        k.rope_line(48.0, straight(48.0, 0.0, (4.0, 0.0))[1], h, lod=lod)
        for x in (-26.0, 28.0):
            figure((x, 2.0), h(x, 2.0))
        e = math.radians(35.0)
        shoot(os.path.join(out, f"far-{int(dist)}m{'' if kind == 'snow' else '-summer'}.jpg"), (4.0 if dist < 100 else 0.0, -dist * math.cos(e), dist * math.sin(e)),
              (4.0 if dist < 100 else 0.0, 0.0, 0.5), res=(1920, 1080))


def frame_lod(k, out):
    """LOD0 (front line) and LOD1 (back line) at the switch distance, 45 deg view."""
    k.fresh()
    h = ground_fn(0.0, 0.0)
    make_ground(h, "snow", -100, 100, -80, 200, 2.0)
    k.rope_line(32.0, straight(32.0, 0.0, (-16.0, 0.0))[1], h, lod=0, name="l0")
    k.rope_line(32.0, straight(32.0, 0.0, (-16.0, 6.0))[1], h, lod=1, name="l1")
    label("LOD0", (-19.0, 0.0), 0.0, 1.2)
    label("LOD1", (-18.5, 6.0), 0.0, 1.2)
    shoot(os.path.join(out, "lod-switch-51m.jpg"), (-1.5, -46.0, 22.0), (-1.5, 3.0, 0.5), res=(1920, 700), fov=17.0)


def tile_test_line():
    """10 tiles on uneven ground: 40.9 m in five edges (max TEST_EDGE_M) of two tiles each, in a bend."""
    h = ground_fn(0.10, 0.45, 0.05)
    L, p = arc(60.0, math.degrees(40.9 / 60.0), -18.0, (-20.0, 0.0))
    return h, L, p


def frame_tiles(k, out):
    k.fresh()
    h, L, p = tile_test_line()
    make_ground(h, "snow", -60, 60, -40, 80, 0.4)
    tiles, _posts = k.rope_line(L, p, h, max_edge=TEST_EDGE_M)
    assert len(tiles) == 10, len(tiles)
    shoot(os.path.join(out, "tiles10.jpg"), (0.0, -24.0, h(0.0, -24.0) + 6.0), (0.0, -2.0, h(0.0, -2.0) + 0.3), res=(2400, 800), fov=35.0)


FRAMES = {"near": frame_near, "joint": frame_joint, "slope": frame_slope, "curve": frame_curve, "edges": frame_edges, "compare": frame_compare,
          "far": frame_far, "lod": frame_lod, "tiles": frame_tiles}


def main(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="rope_line_preview.py")
    ap.add_argument("--out", required=True)
    ap.add_argument("--only", default=",".join(FRAMES), help="comma list of " + ", ".join(FRAMES))
    a = ap.parse_args(argv)
    out = os.path.abspath(a.out)
    os.makedirs(out, exist_ok=True)
    F.clear_scene()
    k = Kit(tempfile.mkdtemp(prefix="rope_preview_"))
    for f in a.only.split(","):
        FRAMES[f](k, out)


if __name__ == "__main__":
    main()
