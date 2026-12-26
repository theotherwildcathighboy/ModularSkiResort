"""look_parts.lost_glass: glass that goes while its frame or door stays.

blender --background --factory-startup --python-exit-code 1 --python tests/test_look_parts.py
"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from look_parts import lost_glass  # noqa: E402

WINDOW = ["win_ugf00_ug00", "win_ugf00_ug01", "reveal_ug0", "jamb_ug0", "head_ug0", "sill_ug0", "mull_ug0"]
assert lost_glass(WINDOW) == []
assert lost_glass(WINDOW + ["win_uentry_ug0"]) == ["win_uentry_ug0"], "the pane of a door"
assert lost_glass(["win_ugf00_ug00"]) == ["win_ugf00_ug00"], "a pane without its frame"
assert lost_glass(["win_bS0f_bS0f0", "reveal_bS0f"]) == []
print("PASS test_look_parts")
