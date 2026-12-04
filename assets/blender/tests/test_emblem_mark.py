"""T316: the designer's mark (lexa_mark, logo variant 01 without text) replaces the old resort glyph (ski_launcher_glyph.cand_c,
peak + snowflake) behind --emblem mark on the stations, boards, cabins and tower plates.

    blender --background --factory-startup --python-exit-code 1 --python tests/test_emblem_mark.py

E1 lexa_mark.square_alpha: a px x px stamp, the ink centered, its longer side = GLYPH_INK_FRAC x px (the old glyph's extent
   on its 256 canvas, cand_c x 26..230), nothing outside the square.
E2 lexa_mark.box_cov: the stamp lands in its meters square of a label at any pu / pv (anisotropic texels): ink inside the
   square only, centered, and square in METERS.
E3 flag off = shipped: lift_terminal_detach.emblem_alpha, lift_cabin.glyph_alpha and cs2_liftdress._emblem_cov with EMBLEM
   "glyph" equal the old cand_c renders bit for bit.
E4 flag on: the three switch to the mark; an unknown EMBLEM raises.
E5 names: the cabin takes a new letter under the mark (SkiGondolaCabin8C / SkiTramCabinC), the grip / carriage keep theirs;
   --emblem mark is a --split option; the station / tower parsers accept --emblem and default to "glyph".
E6 the owner's verdict (2026-12-04): the tram tower plates take the mark through tram_saddle (mesh F on the maps of E, a
   tram_tower.py --letter E --emblem mark bake); the chair tower plates keep the old glyph (lift_tower has no --emblem: the
   mark blurs at 48 px); the ski bus panel paints the mark MARK_MARK_H_M (0.40 m) tall and still passes check_strip.
No build, no bake: seconds.
"""
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

import lexa_mark as LM  # noqa: E402
import ski_launcher_glyph as slg  # noqa: E402

N_CHECKS = [0]


def check(cond, msg):
    N_CHECKS[0] += 1
    if not cond:
        raise AssertionError(msg)


def ink_box(a, thr=0.5):
    idx = np.argwhere(a > thr)
    return idx.min(0), idx.max(0)


def e1_square():
    for px in (40, 96, 392):
        a = LM.square_alpha(px)
        check(a.shape == (px, px), f"E1 shape {a.shape} at {px}")
        check(float(a.min()) >= 0.0 and float(a.max()) <= 1.0, f"E1 range at {px}")
        lo, hi = ink_box(a, 0.02)
        ext = (hi - lo + 1).max()
        check(abs(ext - LM.GLYPH_INK_FRAC * px) <= 2.0 + 0.02 * px, f"E1 ink extent {ext} vs {LM.GLYPH_INK_FRAC * px:.1f} at {px}")
        c = (lo + hi) / 2.0
        check(np.all(np.abs(c - (px - 1) / 2.0) <= 1.5), f"E1 ink center {c} at {px}")
    return "E1 square_alpha: 40 / 96 / 392 px, ink at 0.80, centered"


def e2_box():
    for pu, pv in ((400.0, 400.0), (400.0, 300.0), (250.0, 450.0)):
        x0, y0, S, w, h = 0.10, 0.05, 0.30, int(0.6 * pu), int(0.4 * pv)
        c = LM.box_cov(x0, y0, S, w, h, pu, pv)
        check(c.shape == (h, w), f"E2 shape {c.shape}")
        idx = np.argwhere(c > 0.02)
        lo, hi = idx.min(0), idx.max(0)
        # rows bottom-up (y up), cols = x; back to meters
        ys = ((lo[0]) / pv, (hi[0] + 1) / pv)
        xs = ((lo[1]) / pu, (hi[1] + 1) / pu)
        check(xs[0] >= x0 - 1.0 / pu and xs[1] <= x0 + S + 1.0 / pu, f"E2 ink x {xs} outside [{x0}, {x0 + S}] at {pu}/{pv}")
        check(ys[0] >= y0 - 1.0 / pv and ys[1] <= y0 + S + 1.0 / pv, f"E2 ink y {ys} outside [{y0}, {y0 + S}] at {pu}/{pv}")
        wm, hm = xs[1] - xs[0], ys[1] - ys[0]
        asp = LM.ink_aspect()
        check(abs(wm / hm - asp) <= 0.08 * asp, f"E2 aspect in meters {wm / hm:.3f} vs ink {asp:.3f} at {pu}/{pv}")
        check(abs(max(wm, hm) - LM.GLYPH_INK_FRAC * S) <= 3.0 / min(pu, pv), f"E2 size {max(wm, hm):.4f} m at {pu}/{pv}")
    return "E2 box_cov: in its square, square in meters at 3 texel aspects"


def e3_e4_switch():
    import cs2_liftdress as LD
    import lift_cabin as LC
    import lift_terminal_detach as LTD
    old_ltd, old_lc, old_ld = LTD.EMBLEM, LC.EMBLEM, LD.EMBLEM
    try:
        LTD.EMBLEM = LC.EMBLEM = LD.EMBLEM = "glyph"
        for px in (64, 392):
            ref = np.asarray(slg.render_alpha(slg.cand_c(), px, ss=4), dtype=np.float32)
            check(np.array_equal(LTD.emblem_alpha(px), ref), f"E3 detach glyph != cand_c at {px}")
            ref_c = np.asarray(slg.render_alpha(slg.cand_c(), px, ss=LC.GLYPH_SS), dtype=np.float32)
            check(np.array_equal(LC.glyph_alpha(px), ref_c), f"E3 cabin glyph != cand_c at {px}")
        args = (0.05, 0.02, 0.28, 480, 140, 400.0, 400.0)
        ref_b = LD._sdf_cov(LD._glyph_prims(), *args)
        check(np.array_equal(LD._emblem_cov(*args), ref_b), "E3 board glyph != the cand_c board")
        LTD.EMBLEM = LC.EMBLEM = LD.EMBLEM = "mark"
        check(np.array_equal(LTD.emblem_alpha(392), LM.square_alpha(392, ss=4)), "E4 detach mark")
        check(np.array_equal(LC.glyph_alpha(96), LM.square_alpha(96, ss=LC.GLYPH_SS)), "E4 cabin mark")
        mb = LD._emblem_cov(*args)
        check(not np.array_equal(mb, ref_b) and float(mb.max()) > 0.9, "E4 board mark")
        for mod, call in ((LTD, lambda: LTD.emblem_alpha(17)), (LC, lambda: LC.glyph_alpha(17)),
                          (LD, lambda: LD._emblem_cov(*args))):
            mod.EMBLEM = "nope"
            try:
                call()
            except ValueError:
                pass
            else:
                raise AssertionError(f"E4 {mod.__name__}: EMBLEM 'nope' accepted")
            mod.EMBLEM = "glyph"
    finally:
        LTD.EMBLEM, LC.EMBLEM, LD.EMBLEM = old_ltd, old_lc, old_ld
    return "E3 off = cand_c bit for bit (detach sign, cabin logo, LIFT OPS board); E4 on = the mark, bad values raise"


def e5_names_args():
    import lift_cabin as LC
    import lift_terminal as LT
    import lift_terminal_detach as LTD
    import tram_station as TS
    check(LC.tram_split_names() == LC.SPLIT_NAMES["tram"], "E5 tram default names")
    check(LC.tram_split_names("v1", "mark") == ("SkiTramCabinC", "SkiTramCarriageC"), "E5 tram mark names")
    check(LC.EMBLEM_CABIN_NAMES["gondola"] == "SkiGondolaCabin8C", "E5 gondola mark name")
    a = LC.parse_args(["--kind", "gondola", "--split"])
    check(a.emblem == "glyph", "E5 cabin default emblem")
    try:
        LC.parse_args(["--kind", "gondola", "--emblem", "mark"])
    except SystemExit:
        pass
    else:
        raise AssertionError("E5 --emblem mark accepted without --split")
    check(LTD.parse_args([]).emblem == "glyph", "E5 detach default")
    check(LTD.parse_args(["--emblem", "mark"]).emblem == "mark", "E5 detach mark")
    check(LTD.parse_args(["--emblem", "mark"]).argv == ["--emblem", "mark"], "E5 detach records its argv")
    check(LT.build_parser().parse_args(["--out", "x"]).emblem == "glyph", "E5 fixed-grip default")
    check(TS.parse_args(["--role", "base"]).emblem == "glyph", "E5 tram station default")
    return "E5 cabin letters under the mark, --split only; every parser defaults to glyph"


def e6_verdict():
    import lift_tower as LTW
    import ski_bus_panel as BP
    import tram_saddle as TSD
    check(TSD.EMBLEM_LETTERS == {"glyph": ("D", "C"), "mark": ("F", "E")}, f"E6 tram saddle letters {TSD.EMBLEM_LETTERS}")
    check(TSD.parse([]).emblem == "glyph" and TSD.parse(["--emblem", "mark"]).emblem == "mark", "E6 tram_saddle --emblem")
    try:
        LTW.parse_args_v2(["--variant", "ET62", "--out", "x", "--emblem", "mark"])
    except SystemExit:
        pass
    else:
        raise AssertionError("E6 lift_tower accepts --emblem (the chair tower plates keep the old glyph)")
    old = BP.EMBLEM
    try:
        BP.EMBLEM = "mark"
        cov, lay = BP.paint_strip(BP.FACE)
        ink = BP.check_strip(cov, lay)
        check(lay["mark"]["height_m"] == BP.MARK_MARK_H_M == 0.40, f"E6 bus mark height {lay['mark']}")
        check(min(ink.values()) >= 0.05, f"E6 bus margins {ink}")
        BP.EMBLEM = "peaks"
        _c, lay_p = BP.paint_strip(BP.FACE)
        check(lay_p["mark"]["height_m"] == BP.MARK_H_M == 0.32, "E6 bus peaks unchanged")
    finally:
        BP.EMBLEM = old
    return "E6 verdict: tram plates via tram_saddle E / F, chair plates keep the glyph, the bus mark 0.40 m"


def main():
    lines = [e1_square(), e2_box(), e3_e4_switch(), e5_names_args(), e6_verdict()]
    for ln in lines:
        print("[test]", ln)
    print(f"PASS test_emblem_mark ({N_CHECKS[0]} checks)")


main()
