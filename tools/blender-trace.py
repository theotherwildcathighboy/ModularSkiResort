# Runs one Blender test and records every path it reads or probes, for tools/blender-inputs.js (run-blender-tests.ps1 -Trace).
# The test runs as __main__ with its own __file__ and an unchanged sys.argv. The trace goes to $env:SRM_BTRACE_OUT, one JSON per line.
# Only this process is traced: a generator the test starts as a child Blender process is not.
import atexit
import json
import ntpath
import os
import runpy
import sys

TARGET = os.environ["SRM_BTRACE_TARGET"]
OUT = os.environ["SRM_BTRACE_OUT"]
_reads, _writes, _dirs = set(), set(), set()


def _norm(p):
    try:
        if isinstance(p, int):
            return None
        p = os.fsdecode(p)
        return ntpath.abspath(p) if p else None
    except Exception:
        return None


def _hook(event, args):
    if event == "open":
        p = _norm(args[0])
        if p is None:
            return
        mode = args[1] if len(args) > 1 else "r"
        flags = args[2] if len(args) > 2 else 0
        writing = (isinstance(mode, str) and any(c in mode for c in "wax+")) or (mode is None and isinstance(flags, int) and flags & (os.O_WRONLY | os.O_RDWR | os.O_CREAT))
        (_writes if writing else _reads).add(p)
    elif event in ("os.listdir", "os.scandir"):
        p = _norm(args[0]) if args and args[0] is not None else _norm(".")
        if p:
            _dirs.add(p)
    elif event in ("os.mkdir", "os.rename", "os.replace", "shutil.copyfile", "shutil.copytree"):
        p = _norm(args[-1] if event != "os.mkdir" else args[0])
        if p:
            _writes.add(p)


def _probe(fn):
    def wrapped(path, *a, **k):
        p = _norm(path)
        if p:
            _reads.add(p)
        return fn(path, *a, **k)
    return wrapped


for _name in ("exists", "isfile", "isdir", "lexists", "getsize", "getmtime"):
    setattr(ntpath, _name, _probe(getattr(ntpath, _name)))
os.stat = _probe(os.stat)


def _wrap_bpy_images():
    import bpy

    class _Images:
        def __init__(self, real):
            object.__setattr__(self, "_real", real)

        def load(self, filepath, *a, **k):
            p = _norm(bpy.path.abspath(filepath))
            if p:
                _reads.add(p)
            return self._real.load(filepath, *a, **k)

        def __getattr__(self, n):
            return getattr(self._real, n)

        def __iter__(self):
            return iter(self._real)

        def __len__(self):
            return len(self._real)

        def __getitem__(self, k):
            return self._real[k]

        def __contains__(self, k):
            return k in self._real

        def __bool__(self):
            return bool(len(self._real))

    class _Data:
        def __init__(self, real):
            object.__setattr__(self, "_real", real)

        def __getattr__(self, n):
            v = getattr(self._real, n)
            return _Images(v) if n == "images" else v

        def __setattr__(self, n, v):
            setattr(self._real, n, v)

    bpy.data = _Data(bpy.data)


def _dump():
    with open(OUT, "a", encoding="utf-8") as fh:
        fh.write(json.dumps({"test": ntpath.splitext(ntpath.basename(TARGET))[0], "reads": sorted(_reads - _writes),
                             "dirs": sorted(_dirs - _writes), "writes": sorted(_writes)}) + "\n")


atexit.register(_dump)
_wrap_bpy_images()
sys.addaudithook(_hook)
runpy.run_path(TARGET, run_name="__main__")
