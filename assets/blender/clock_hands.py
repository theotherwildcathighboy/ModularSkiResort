"""
clock_hands: clock hands that follow the game clock. One module for both clocks of the pack: the Grand Lodge
tower (recipes/l5_swanky_bottom.clock_tower, four dials) and the tram base station tower (tram_station.landmark_tower,
four dials).

Engine path (decompile 1.7.0f1, no code of ours runs per frame):
- BoneType.TimeRotation (26, Game.Prefabs/BoneType.cs:31). ObjectInterpolateSystem.UpdateTransformDataJob (Burst, parallel, near-camera
  objects only, ObjectInterpolateSystem.cs:263-268) poses the bone in AnimateStaticBone (:1022-1040): angle = timeOfDay x m_Speed,
  rotation = rest x quaternion.RotateY(angle), i.e. about the bone's own local Y. timeOfDay is the day fraction of the rendered frame,
  0 = midnight (RenderingSystem.cs:231, TimeSystem.cs:104-107; the UI clock is hour = 24 x the same fraction, TimeSystem.cs:187-194).
  m_Speed is authored in turns and becomes radians at prefab load (BoneTypeUtils.cs:45-52, MeshSystem.cs:479-480), so it is turns
  per game day: the hour hand 2, the minute hand 24. The hand stands still while its building has no power (RequireElectricity, :1024;
  an instant reset without power draws a random angle, :1029).
- Unity is left-handed: a positive turn about an axis is clockwise seen from the axis tip (quaternion.RotateY(+a) turns +z toward
  +x, seen from above). Every hand bone here points OUT of its dial (toward the viewer), so the positive m_Speed runs the hands
  clockwise as seen from the front on every face. Vanilla's TrainStation01ClockPointers01 Mesh points its bones INTO the dial
  (rest -90 deg about X) and authors -24 / -2: the same clock.
- The rest pose (bind) is 12:00 = midnight: both hands point up.

Authoring (Blender, Z up): each dial gets two flat hand parts `clockhand_<dial><k>h` (hour) and `...m` (minute), a few mm proud of
the dial face, pointing up at rest. They are islands of their own (one bone per vertex). The rig is inferred from the FINAL mesh of
each level (export_level): every build step between the parts and the export turns about Z only (lodge apply_yaw,
cs2_asset.orient_for_net), so rest "up" stays +Z and the pivot is recovered from the hand geometry (`tail` = how far a hand reaches
behind its pivot, the same for both hands of a style). Bones: Root (up, roll 0, identity rest in the game; the import surgery
sets it to identity as on every skinned asset, PIPELINE "Skinned (procedural-bone) assets"), then per dial ClockHour<k> and
ClockMinute<k>, head at the pivot, pointing along the dial's outward normal (a NON-identity rest in the game, as vanilla's).

MODE ("paint" = the shipped look, every output byte-identical; "bones" = 3D hands + skinned FBX). The generators set it from
--clock-hands before any part or painter runs. The painters (cs2_bldg.paint_clock, tram_station.paint_clock_dial) leave the hands
out in "bones" mode: the dial keeps its face, ticks, ring and hub.
"""
import json
import math
import os

import numpy as np

MODE = "paint"
MODES = ("paint", "bones")

HOUR_REV_PER_DAY = 2.0          # TimeRotation m_Speed (turns per game day)
MINUTE_REV_PER_DAY = 24.0
BONE_TYPE_TIME_ROTATION = 26    # Game.Prefabs.BoneType.TimeRotation (BoneType.cs:31, 1.7.0f1)
ROOT = "Root"
HOUR_BONE, MINUTE_BONE = "ClockHour", "ClockMinute"
PART_PREFIX = "clockhand_"
BONE_LEN = 0.25
SAMPLE_TIMES = ((3, 0), (10, 10), (16, 45))
PAINTED_TIME = (10, 10)         # the time both painters drew (paint_clock "K convention", tram contract 5.6)
SEGS = 3                        # capsule end segments
LIFT = {"h": 0.006, "m": 0.012}  # m proud of the dial face: the hour hand 6 mm, the minute hand 12 mm (it runs over the hour hand)


def bones_on():
    return MODE == "bones"


def set_mode(mode):
    global MODE
    if mode not in MODES:
        raise ValueError(f"clock hands mode {mode!r} not in {MODES}")
    MODE = mode
    _RIG.clear()
    TAILS.clear()


# --------------------------------------------------------------------------------------
# The time rule (the C# twin: mod/SkiResortMod/Systems/ClockHandRules.cs)
# --------------------------------------------------------------------------------------

def hand_angles(hour, minute):
    """(hour hand, minute hand) in degrees clockwise from 12 on a 12-hour face: 30 per hour + 0.5 per minute, 6 per minute."""
    return ((30.0 * (hour % 12) + 0.5 * minute) % 360.0, (6.0 * minute) % 360.0)


def engine_angles(time_of_day):
    """What the engine draws (ObjectInterpolateSystem.cs:1025): timeOfDay x turns per day, in degrees."""
    return ((time_of_day * HOUR_REV_PER_DAY * 360.0) % 360.0, (time_of_day * MINUTE_REV_PER_DAY * 360.0) % 360.0)


# --------------------------------------------------------------------------------------
# Hand shapes (the painters' hands, in meters, outline in (right, up) with the pivot at the origin)
# --------------------------------------------------------------------------------------

def style_lodge(d):
    """paint_clock (cs2_bldg): capsules from the center, hour 0.24 d long r 0.025 d, minute 0.36 d r 0.018 d (d = dial diameter)."""
    return {"h": ("capsule", 0.24 * d, 0.025 * d), "m": ("capsule", 0.36 * d, 0.018 * d)}


def style_tram():
    """paint_clock_dial (tram_station): tapered bars from 0.12 m behind the center, hour 0.55 m half-width 0.08, minute 0.82 m
    half-width 0.065, the tip at 65 % of the width."""
    return {"h": ("taper", 0.55, 0.08), "m": ("taper", 0.82, 0.065)}


def outline(shape):
    """(points [(right, up)], tail) of a hand at rest (pointing up), counter-clockwise seen from the front."""
    kind, length, half = shape
    if kind == "capsule":
        pts = []
        for k in range(SEGS + 1):                       # the tip end: right -> over the top -> left
            a = math.pi * k / SEGS
            pts.append((half * math.cos(a), length + half * math.sin(a)))
        for k in range(SEGS + 1):                       # the tail end: left -> under -> right
            a = math.pi + math.pi * k / SEGS
            pts.append((half * math.cos(a), half * math.sin(a)))
        return pts, -min(v for _u, v in pts)          # the lowest outline point (an odd SEGS misses -half)
    if kind == "taper":
        tail, tip = 0.12, 0.65 * half
        return [(half, -tail), (half, 0.0), (tip, length), (-tip, length), (-half, 0.0), (-half, -tail)], tail
    raise ValueError(f"hand shape {kind!r}")


def hand_tris(style):
    """Triangles of one dial's two hands (flat fans)."""
    return sum(len(outline(s)[0]) - 2 for s in style.values())


TAILS = {}          # part name -> tail (m), filled by hand_geometry, read by the rig inference


def hand_geometry(name, k, center, normal, style, face_off=0.0):
    """The two hands of dial `k` at rest: [(part name, [points], outward normal, bone stem)]. center = the dial center ON its face
    (Blender), normal = the outward unit normal (horizontal), face_off = extra offset of the face plane along the normal.
    The points are mathutils-free tuples; the caller wraps them in its kit's part type. Records each part's tail in TAILS."""
    nx, ny, nz = normal
    if abs(nz) > 1e-9 or abs(math.hypot(nx, ny) - 1.0) > 1e-6:
        raise ValueError(f"{name}{k}: a dial normal must be horizontal and unit, got {normal}")
    up = (0.0, 0.0, 1.0)
    right = (up[1] * nz - up[2] * ny, up[2] * nx - up[0] * nz, up[0] * ny - up[1] * nx)    # up x n = the viewer's right
    out = []
    for which, stem in (("h", HOUR_BONE), ("m", MINUTE_BONE)):
        pts2, tail = outline(style[which])
        lift = face_off + LIFT[which]
        pts = [tuple(center[i] + right[i] * u + up[i] * v + normal[i] * lift for i in range(3)) for u, v in pts2]
        part = f"{PART_PREFIX}{name}{k}{which}"
        TAILS[part] = tail
        out.append((part, pts, tuple(normal), f"{stem}{k}"))
    return out


# --------------------------------------------------------------------------------------
# The rig, inferred from a final mesh
# --------------------------------------------------------------------------------------

def _part_faces(obj, table):
    me = obj.data
    attr = me.attributes.get("part")
    if attr is None:
        raise RuntimeError(f"{obj.name}: no 'part' face attribute (the clock rig needs the part tags on every level)")
    idx = np.zeros(len(me.polygons), dtype=np.int32)
    attr.data.foreach_get("value", idx)
    return [table[q - 1] if 0 < q <= len(table) else "" for q in idx]


def _coords(obj):
    me = obj.data
    buf = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", buf)
    return buf.reshape(-1, 3)


def hand_islands(obj, table):
    """{hand part: (vertex indices, area-weighted normal sum)} of the clock hand parts in a final mesh."""
    me = obj.data
    names = _part_faces(obj, table)
    out = {}
    for p, nm in zip(me.polygons, names):
        if not nm.startswith(PART_PREFIX):
            continue
        vs, ns = out.setdefault(nm, (set(), np.zeros(3)))
        vs.update(p.vertices)
        ns += np.array(p.normal) * p.area
    return {k: (np.array(sorted(v[0]), dtype=np.int64), v[1]) for k, v in out.items()}


def infer_rig(obj, table, tol=0.002):
    """[(bone, head, axis)] per hand from the final LOD0: axis = the outward dial normal, head = the pivot. Raises when a dial's two
    hands disagree on the pivot by more than `tol` m or a hand does not point up (rest = 12:00)."""
    co = _coords(obj)
    isl = hand_islands(obj, table)
    if not isl:
        raise RuntimeError(f"{obj.name}: --clock-hands bones but no {PART_PREFIX}* part in the mesh")
    dials = {}
    for part, (vi, nsum) in isl.items():
        dials.setdefault(part[:-1], {})[part[-1]] = (part, vi, nsum)
    rig = []
    for dial in sorted(dials):
        pair = dials[dial]
        if sorted(pair) != ["h", "m"]:
            raise RuntimeError(f"{dial}: hands {sorted(pair)}, want h + m")
        nsum = pair["h"][2] + pair["m"][2]
        n = nsum / np.linalg.norm(nsum)
        if abs(n[2]) > 1e-3:
            raise RuntimeError(f"{dial}: dial normal {n.round(4).tolist()} is not horizontal (did a step tilt the mesh?)")
        up = np.array([0.0, 0.0, 1.0])
        right = np.cross(up, n)
        piv = {}
        for which in ("h", "m"):
            part, vi, _ns = pair[which]
            P = co[vi]
            if part not in TAILS:
                raise RuntimeError(f"{part}: no recorded tail (hand_geometry did not build it in this process)")
            u = P @ right
            v = P[:, 2]
            w = P @ n
            if (v.max() - v.min()) < 2.0 * (u.max() - u.min()):
                raise RuntimeError(f"{part}: the hand does not point up at rest (12:00)")
            piv[which] = np.array([0.5 * (u.max() + u.min()), v.min() + TAILS[part], w.min()])
        d = np.abs(piv["h"][:2] - piv["m"][:2]).max()
        if d > tol:
            raise RuntimeError(f"{dial}: hour and minute pivots differ by {d * 1000:.1f} mm")
        pu, pv, pw = piv["h"][0], piv["h"][1], min(piv["h"][2], piv["m"][2])
        head = right * pu + up * pv + n * pw
        k = dial[len(PART_PREFIX):]
        for which, stem in (("h", HOUR_BONE), ("m", MINUTE_BONE)):
            rig.append((f"{stem}{_dial_index(k)}", pair[which][0], tuple(head.tolist()), tuple(n.tolist())))
    names = [r[0] for r in rig]
    if len(set(names)) != len(names):
        raise RuntimeError(f"clock rig: duplicate bones {names}")
    return rig


def _dial_index(k):
    """The trailing dial number of `<name><k>` ("ct0" -> 0)."""
    digits = ""
    for ch in reversed(k):
        if not ch.isdigit():
            break
        digits = ch + digits
    if not digits:
        raise RuntimeError(f"clock dial {k!r} has no index")
    return int(digits)


def build_armature(name, rig):
    """Root up / roll 0 at the origin, every hand bone a child of Root, head at its pivot, pointing along its dial's normal."""
    import bpy
    import mathutils
    arm_data = bpy.data.armatures.new(name)
    arm = bpy.data.objects.new(name, arm_data)
    bpy.context.collection.objects.link(arm)
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    rb = arm_data.edit_bones.new(ROOT)
    rb.head, rb.tail, rb.roll = (0.0, 0.0, 0.0), (0.0, 0.0, BONE_LEN), 0.0
    for bone, _part, head, axis in rig:
        eb = arm_data.edit_bones.new(bone)
        eb.head = head
        eb.tail = tuple(h + a * BONE_LEN for h, a in zip(head, axis))
        eb.roll = 0.0
        eb.parent = rb
        eb.use_connect = False
        eb.use_deform = True
    bpy.ops.object.mode_set(mode="OBJECT")
    for bone, _part, head, axis in rig:
        y = arm_data.bones[bone].matrix_local.to_3x3() @ mathutils.Vector((0.0, 1.0, 0.0))
        if y.dot(mathutils.Vector(axis)) < 1.0 - 1e-6:
            raise RuntimeError(f"{bone}: rest Y {tuple(y)} is not the dial normal {axis}")
    return arm


def assign(obj, table, rig):
    """Vertex groups: each hand island 1.0 on its bone, everything else 1.0 on Root. Returns {bone: vertex count}."""
    names = _part_faces(obj, table)
    part_bone = {part: bone for bone, part, _h, _a in rig}
    bones = [ROOT] + [r[0] for r in rig]
    vb = np.zeros(len(obj.data.vertices), dtype=np.int32)
    seen = {}
    for p, nm in zip(obj.data.polygons, names):
        b = bones.index(part_bone[nm]) if nm in part_bone else 0
        for v in p.vertices:
            if seen.get(v, b) != b:
                raise RuntimeError(f"{obj.name}: vertex {v} is shared by a hand and another part (a hand must be its own island)")
            seen[v] = b
            vb[v] = b
    for vg in list(obj.vertex_groups):
        obj.vertex_groups.remove(vg)
    out = {}
    for i, b in enumerate(bones):
        vg = obj.vertex_groups.new(name=b)
        idx = np.nonzero(vb == i)[0].tolist()
        if idx:
            vg.add(idx, 1.0, "REPLACE")
        out[b] = len(idx)
    return out


PARK_M = 50.0      # how far the hands step out of their dials during the atlas bake (lodge AO_DISTANCE_M is 2 m)


class parked:
    """Context manager around an atlas bake ("bones" mode; a no-op in "paint" mode). The baked AO must not draw the rest-pose hands
    onto the dial: a hand 6 mm proud occludes the face under it, and that dark 12:00 silhouette would stay on the texture while the
    3D hands turn. Each hand island steps PARK_M out along its dial normal for the bake (out of the AO reach, and the hands
    themselves bake unoccluded, as on a real clock), then every vertex goes back to its exact float32 position."""

    def __init__(self, obj):
        self.obj = obj
        self.saved = None

    def __enter__(self):
        import cs2_asset
        if not bones_on():
            return self
        me = self.obj.data
        table = json.loads(me[cs2_asset.PART_TABLE_PROP]) if cs2_asset.PART_TABLE_PROP in me else None
        if table is None:
            raise RuntimeError(f"{self.obj.name}: no part table, the clock hands cannot step out for the bake")
        isl = hand_islands(self.obj, table)
        if not isl:
            raise RuntimeError(f"{self.obj.name}: --clock-hands bones but no {PART_PREFIX}* part to park for the bake")
        buf = np.empty(len(me.vertices) * 3, dtype=np.float32)
        me.vertices.foreach_get("co", buf)
        self.saved = buf.copy()
        co = buf.reshape(-1, 3)
        for _part, (vi, nsum) in isl.items():
            n = nsum / np.linalg.norm(nsum)
            co[vi] += (n * PARK_M).astype(np.float32)
        me.vertices.foreach_set("co", co.reshape(-1))
        me.update()
        print(f"[clock] bake: {len(isl)} hands parked {PARK_M:.0f} m out of their dials (no AO ghost)")
        return self

    def __exit__(self, *exc):
        if self.saved is None:
            return False
        me = self.obj.data
        if len(me.vertices) * 3 != len(self.saved):
            raise RuntimeError(f"{self.obj.name}: the bake changed the vertex count, the clock hands cannot go back")
        me.vertices.foreach_set("co", self.saved)
        me.update()
        return False


_RIG = {}


def export_level(obj, path):
    """The generators' export call for LOD0 and every LOD (cs2_asset.export_fbx in "paint" mode, byte-identical). In "bones" mode
    the first call (LOD0) infers the rig and builds the armature; every level is weighted and written with export_fbx_skinned."""
    import cs2_asset
    if not bones_on():
        return cs2_asset.export_fbx(obj, path)
    table = json.loads(obj.data[cs2_asset.PART_TABLE_PROP]) if cs2_asset.PART_TABLE_PROP in obj.data else _RIG.get("table")
    if table is None:
        raise RuntimeError(f"{obj.name}: no part table for the clock rig")
    if "arm" not in _RIG:
        rig = infer_rig(obj, table)
        _RIG.update(rig=rig, table=table, arm=build_armature(obj.name + "ClockRig", rig), levels={})
    w = assign(obj, table, _RIG["rig"])
    cs2_asset.check_skin_weights(obj, _RIG["arm"])
    _RIG["levels"][os.path.basename(path)] = w
    print(f"[clock] {os.path.basename(path)}: skinned, {sum(v for b, v in w.items() if b != ROOT)} hand vertices on "
          f"{sum(1 for b, v in w.items() if b != ROOT and v)} bones")
    return cs2_asset.export_fbx_skinned(obj, _RIG["arm"], path)


def mark_settings(asset_dir):
    """settings.json += "useProceduralAnimation": true as the last key ("bones" mode only; the key cs2_asset.write_settings writes)."""
    if not bones_on():
        return None
    p = os.path.join(asset_dir, "settings.json")
    with open(p, "r", encoding="utf-8") as fh:
        raw = fh.read()
    s = json.loads(raw)
    s.pop("useProceduralAnimation", None)
    s["useProceduralAnimation"] = True
    with open(p, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(s, fh, indent=2)
        if raw.endswith("\n"):
            fh.write("\n")
    return p


def game_frame(p):
    """Blender (m, Z up) -> game prefab frame (m): the export bake (x, y, z) -> (x, z, -y), then rule T x -> -x."""
    return (-p[0], p[2], -p[1])


def manifest_block():
    """The manifest's `clock_rig` block: what the import surgery and the code check need. None in "paint" mode."""
    if not bones_on() or "rig" not in _RIG:
        return None
    bones = []
    for bone, part, head, axis in _RIG["rig"]:
        bones.append({"name": bone, "part": part, "parent": ROOT,
                      "m_Type": BONE_TYPE_TIME_ROTATION,
                      "m_Speed": HOUR_REV_PER_DAY if bone.startswith(HOUR_BONE) else MINUTE_REV_PER_DAY,
                      "head_game_m": [round(c, 4) for c in game_frame(head)],
                      "axis_game": [round(c, 5) for c in game_frame(axis)],
                      "tail_m": round(TAILS[part], 4)})
    return {"mode": MODE, "root": ROOT, "bones": bones, "levels": _RIG.get("levels", {}),
            "rule": "angle = timeOfDay x m_Speed turns (TimeRotation, ObjectInterpolateSystem.cs:1022-1040); rest = 12:00; "
                    "bone +Y out of the dial, so +m_Speed is clockwise from the front",
            "surgery": "root bone rotation (0,0,0,1) scale (1,1,1); each Clock* bone m_Type 26, m_Speed 2 (hour) / 24 (minute), "
                       "m_Acceleration 0; keep the imported rotation / bindPose of the Clock* bones (non-identity, along the "
                       "dial normal)"}


# --------------------------------------------------------------------------------------
# Posing (previews and tests): the engine's turn, done on vertices
# --------------------------------------------------------------------------------------

def rotate_about(P, pivot, axis, deg_clockwise):
    """Turn points P (N, 3) about `axis` through `pivot` by deg CLOCKWISE seen from the axis tip (Blender is right-handed: that is a
    turn of -deg by the right-hand rule)."""
    a = np.asarray(axis, dtype=np.float64)
    a /= np.linalg.norm(a)
    phi = -math.radians(deg_clockwise)
    c, s = math.cos(phi), math.sin(phi)
    Q = np.asarray(P, dtype=np.float64) - np.asarray(pivot, dtype=np.float64)
    R = Q * c + np.cross(a, Q) * s + np.outer(Q @ a, a) * (1.0 - c)
    return R + np.asarray(pivot, dtype=np.float64)


def pose_mesh(obj, groups, hour, minute):
    """Turn the hand vertices of `obj` to hour:minute in place. groups = {bone: (vertex indices, head, axis)} (Blender frame of
    `obj`). Returns {bone: degrees}."""
    ah, am = hand_angles(hour, minute)
    co = _coords(obj)
    out = {}
    for bone, (vi, head, axis) in groups.items():
        deg = ah if bone.startswith(HOUR_BONE) else am
        co[vi] = rotate_about(co[vi], head, axis, deg)
        out[bone] = deg
    obj.data.vertices.foreach_set("co", co.reshape(-1).astype(np.float32))
    obj.data.update()
    return out
