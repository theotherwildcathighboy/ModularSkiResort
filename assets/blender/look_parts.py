"""Removal of released parts for a second look (lodge.py --look built).

The looks drop the released windows by name. The panes of a door can end like a window: "win_uentry_ug0" is the glass of the
entrance, "win_ugf00_ug00" the first light of window ug0. A pane that goes while its door stays leaves a hole, and one looks
through the building. So each removed pane must be a light of a removed window frame, else the build stops.
"""
import re

FRAME = ("reveal_", "head_", "sill_")


def lost_glass(gone):
    """The removed panes that are no light of a removed frame. `gone`: names of all removed parts."""
    frames = {re.sub(r"^[a-z]+_", "", n) for n in gone if n.startswith(FRAME)}
    out = []
    for n in gone:
        if n.startswith("win_"):
            tag = n.split("_", 2)[-1]
            if not any(tag.startswith(f) and tag[len(f):].isdigit() for f in frames):
                out.append(n)
    return out


def drop(parts, goes):
    """parts without those whose name `goes` accepts. Their objects are deleted."""
    import bpy
    gone = [(o, m) for o, m in parts if goes(o.name)]
    lost = lost_glass([o.name for o, _ in gone])
    if lost:
        raise RuntimeError(f"the look removes the glass of doors that stay: {lost[:8]}")
    names = {o.name for o, _ in gone}
    kept = [(o, m) for o, m in parts if o.name not in names]
    for o, _ in gone:
        bpy.data.objects.remove(o, do_unlink=True)
    return kept
