# r21: renders the slide look previews that tests/TrailBatch/AvaLookPreview.cs exports (OBJ + textures + JSON camera targets).
# A preview, not the game's renderer: Cycles, one sun and a plain sky color, HDRP Lit read as a Principled surface (base color,
# normal map, roughness = 1 - smoothness). The ribbon casts no shadow (as the game's ribbon); the curb, the debris pile and the
# terrain do. The trail surfaces' normal maps run at RIBBON_NORMAL of their strength: without mip maps their grooves alias into
# hard lines at these distances.
#
#   blender --background --factory-startup --python-exit-code 1 --python tests/TrailBatch/avalook_render.py --
#       --dir <export dir> --out <png dir> --scene short --tag after [--views plan,wide,crown,track,deposit,toe,far,slide,top,end]
#       [--lights day,dusk] [--size 1280x720] [--samples 48] [--lod1]
#
# Unity (x, y, z) maps to Blender (x, -z, y), the OBJ importer's -Z forward / Y up.

import json
import math
import os
import sys

import bpy
from mathutils import Vector


def arg(name, default=None):
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if name in argv:
        i = argv.index(name)
        return argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True
    return default


DIR = arg("--dir")
OUT = arg("--out")
SCENE = arg("--scene", "short")
TAG = arg("--tag", "after")
VIEWS = arg("--views", "plan,wide,crown,track,deposit,toe,far").split(",")
LIGHTS = arg("--lights", "day,dusk").split(",")
SIZE = [int(v) for v in arg("--size", "1280x720").split("x")]
SAMPLES = int(arg("--samples", "48"))
LOD1 = bool(arg("--lod1", False))

RIBBON_NORMAL = 0.2
# material name -> (albedo, normal, roughness, casts a shadow)
SLIDE = ("tex-scour-albedo.png", "tex-scour-normal.png", 0.55) if TAG != "before" else ("tex-debris-albedo.png", "tex-debris-normal.png", 0.85)
MATERIALS = {
    "ribbon_groomed": ("tex-corduroy-albedo.png", "tex-corduroy-normal.png", 0.75, False),
    "ribbon_packed": ("tex-packed-albedo.png", "tex-packed-normal.png", 0.80, False),
    "ribbon_icy": ("tex-icy-albedo.png", "tex-flat-normal.png", 0.30, False),
    "ribbon_slide": SLIDE + (False,),
    "curb_slab_groomed": ("tex-corduroy-albedo.png", "tex-corduroy-normal.png", 0.75, True),
    "curb_slab_packed": ("tex-packed-albedo.png", "tex-packed-normal.png", 0.80, True),
    "curb_slab_natural": ("tex-natural-albedo.png", "tex-natural-normal.png", 0.70, True),
    "curb_bed": ("tex-scour-albedo.png", "tex-scour-normal.png", 0.55, False),
    "curb_face": ("tex-icy-albedo.png", "tex-flat-normal.png", 0.30, True),
    "pile_blocks": ("tex-blocks-albedo.png", "tex-blocks-normal.png", 0.85, True),
    "pile_blocks_dirty": ("tex-blocks-dirty-albedo.png", "tex-blocks-normal.png", 0.85, True),
}


def to_blender(p):
    return Vector((p[0], -p[2], p[1]))


def principled(name):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None) or nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return m, nt, bsdf


def textured(name, albedo, normal, rough):
    m, nt, bsdf = principled(name)
    bsdf.inputs["Roughness"].default_value = rough
    a = nt.nodes.new("ShaderNodeTexImage")
    a.image = bpy.data.images.load(os.path.join(DIR, albedo), check_existing=True)
    nt.links.new(a.outputs["Color"], bsdf.inputs["Base Color"])
    n = nt.nodes.new("ShaderNodeTexImage")
    n.image = bpy.data.images.load(os.path.join(DIR, normal), check_existing=True)
    n.image.colorspace_settings.name = "Non-Color"
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nm.inputs["Strength"].default_value = 1.0 if name.startswith("pile") else RIBBON_NORMAL
    nt.links.new(n.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def snow_ground():
    m, nt, bsdf = principled("terrain")
    bsdf.inputs["Base Color"].default_value = (0.80, 0.85, 0.93, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.7
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 1.6
    noise.inputs["Detail"].default_value = 4.0
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.08
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def load(path):
    if os.path.getsize(path) == 0:   # a scene without a slide (the "before" of a bowl)
        return []
    before = set(bpy.data.objects)
    bpy.ops.wm.obj_import(filepath=path, forward_axis="NEGATIVE_Z", up_axis="Y")
    return [o for o in bpy.data.objects if o not in before]


def setup_cycles():
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.samples = SAMPLES
    sc.cycles.use_denoising = True
    try:
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for kind in ("OPTIX", "CUDA"):
            try:
                prefs.compute_device_type = kind
                prefs.get_devices()
                if any(d.type == kind for d in prefs.devices):
                    for d in prefs.devices:
                        d.use = d.type == kind
                    sc.cycles.device = "GPU"
                    print("avalook: cycles on", kind)
                    break
            except Exception as ex:  # no such backend on this machine
                print("avalook: no", kind, ex)
    except Exception as ex:
        print("avalook: cycles on the CPU:", ex)
    sc.render.resolution_x, sc.render.resolution_y = SIZE
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = "PNG"
    sc.view_settings.exposure = -0.45
    try:
        sc.view_settings.look = "AgX - Medium High Contrast"
    except Exception as ex:
        print("avalook: default look:", ex)


def set_light(sun, world, kind, down):
    side = Vector((-down.y, down.x, 0.0))
    if kind == "day":
        # 11:00: the sun 32 degrees up, from the side and a little from below the slide (cross light)
        horiz = (side * 1.0 + down * 0.25).normalized()
        elev, power, color, sky, sky_power = 32.0, 5.5, (1.0, 0.97, 0.92), (0.42, 0.60, 0.95), 0.6
    else:
        # dusk: 9 degrees up, warm, from the other side, grazing the slope; the sky dim and blue
        horiz = (side * -0.95 + down * 0.45).normalized()
        elev, power, color, sky, sky_power = 9.0, 4.0, (1.0, 0.58, 0.32), (0.20, 0.27, 0.50), 0.6
    e = math.radians(elev)
    to_sun = (horiz * math.cos(e) + Vector((0, 0, math.sin(e)))).normalized()
    sun.rotation_euler = (-to_sun).to_track_quat("-Z", "Y").to_euler()
    sun.data.energy = power
    sun.data.color = color
    sun.data.angle = math.radians(1.0)
    nt = world.node_tree
    bg = next((n for n in nt.nodes if n.type == "BACKGROUND"), None)
    if bg is None:
        bg = nt.nodes.new("ShaderNodeBackground")
        out = next((n for n in nt.nodes if n.type == "OUTPUT_WORLD"), None) or nt.nodes.new("ShaderNodeOutputWorld")
        nt.links.new(bg.outputs["Background"], out.inputs["Surface"])
    bg.inputs["Color"].default_value = sky + (1.0,)
    bg.inputs["Strength"].default_value = sky_power


def aim(cam, target, eye):
    cam.location = eye
    cam.rotation_euler = (target - eye).to_track_quat("-Z", "Y").to_euler()


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    setup_cycles()
    with open(os.path.join(DIR, f"{SCENE}-{TAG}.json"), "r", encoding="utf-8") as f:
        meta = json.load(f)
    objs = load(os.path.join(DIR, f"{SCENE}-terrain.obj")) + load(os.path.join(DIR, f"{SCENE}-{TAG}.obj"))
    if LOD1:
        for o in list(objs):
            if o.name.startswith("pile_"):
                objs.remove(o)
                bpy.data.objects.remove(o)
        objs += load(os.path.join(DIR, f"{SCENE}-{TAG}-pile-lod1.obj"))
    made = {}
    for o in objs:
        key = o.name.split(".")[0]
        if key == "terrain":
            mat = made.setdefault(key, snow_ground())
        else:
            albedo, normal, rough, shadow = MATERIALS[key]
            mat = made.get(key) or made.setdefault(key, textured(key, albedo, normal, rough))
            o.visible_shadow = shadow
        o.data.materials.clear()
        o.data.materials.append(mat)
        for p in o.data.polygons:
            p.use_smooth = True
    world = bpy.data.worlds.new("sky")
    world.use_nodes = True
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    cam.data.clip_end = 5000.0

    d = meta["down"]
    down = Vector((d[0], -d[1], 0.0)).normalized()
    side = Vector((-down.y, down.x, 0.0))
    up = Vector((0, 0, 1))
    pt = {k: to_blender(meta[k]) for k in ("crown", "start", "track", "deposit", "toe", "middle")}
    length = (pt["toe"] - pt["crown"]).length
    half = meta["halfWidth"]

    def orbit(target, dist, elev, yaw):
        # the camera stands downhill of the target (yaw 0), turned toward the side by yaw, elev degrees above the horizon
        a, e = math.radians(yaw), math.radians(elev)
        horiz = down * math.cos(a) + side * math.sin(a)
        return target + dist * (horiz * math.cos(e) + up * math.sin(e))

    views = {
        "wide": (pt["middle"], max(75.0, 1.3 * length + 1.4 * half), 36.0, 24.0, 35.0),
        "crown": (pt["start"], 34.0 + 0.8 * half, 20.0, 28.0, 35.0),
        "track": (pt["track"], 42.0, 28.0, 35.0, 35.0),
        "deposit": (pt["deposit"], 30.0 + 0.9 * half, 24.0, -32.0, 35.0),
        "toe": (pt["toe"] - down * 6.0, 24.0, 14.0, 22.0, 35.0),
        "far": (pt["middle"], max(230.0, 1.9 * length), 30.0, 50.0, 35.0),
        "slide": (pt["middle"], 1.75 * length, 14.0, 24.0, 35.0),
        "top": (pt["crown"] + down * 10.0, 50.0 + 1.1 * half, 18.0, 24.0, 35.0),
        "end": (pt["toe"] - down * 30.0, 90.0 + 1.2 * half, 24.0, 30.0, 35.0),
    }
    os.makedirs(OUT, exist_ok=True)
    for light in LIGHTS:
        set_light(sun, world, light, down)
        for v in VIEWS:
            if v == "plan":
                cam.data.type = "ORTHO"
                cam.data.ortho_scale = length + 60.0
                eye = pt["middle"] + up * 600.0
                cam.location = eye
                # straight down, downhill toward the bottom of the picture
                cam.rotation_euler = (-up).to_track_quat("-Z", "Y").to_euler()
                cam.rotation_euler.rotate_axis("Z", math.atan2(down.x, -down.y) + math.pi)
                sc.render.resolution_x, sc.render.resolution_y = SIZE[1], SIZE[1] if length < 150 else int(SIZE[1] * 1.6)
                if length >= 150:
                    cam.data.ortho_scale = (length + 60.0) / 1.6
                    cam.data.sensor_fit = "HORIZONTAL"
            else:
                target, dist, elev, yaw, lens = views[v]
                cam.data.type = "PERSP"
                cam.data.lens = lens
                aim(cam, target, orbit(target, dist, elev, yaw))
                sc.render.resolution_x, sc.render.resolution_y = SIZE
            name = f"{SCENE}-{TAG}{'-lod1' if LOD1 else ''}-{v}-{light}.png"
            sc.render.filepath = os.path.join(OUT, name)
            bpy.ops.render.render(write_still=True)
            print("avalook: wrote", name)


main()
