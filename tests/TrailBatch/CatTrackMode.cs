// TB-CT: the trail tool's Cat track mode (the cat track grade drawn with strokes, built on Create).
//   CT1 one width (OneWidth, no history step). CT2 the grade path follows the spine. CT3 join order. CT4 hard corners kept
//   CT5 a stale solve is canceled. CT6 several pieces, one job at a time, Create needs every piece fully solved
//   CT7 rate on release: up to TrailRules.RateLiveMaxM live, longer only on release, exactly once
//   CT8 source rules: the draw job's queue, one tree rule, every grade planned before the first write, the trail on the graded line
//   CT9 a create keeps every piece it did not build, the refused one focused. CT10 a new world (trails, terrain epoch) re-solves
//   CT11 the Ctrl + wheel width reaches the pieces once the wheel rests. CT12 the Cat track readout keeps five lines
//   CT13 Trail <-> Cat track keeps the pending pieces and steps. CT14 the fee prices the graded line; one steepest value, no skiers line

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void CatTrackModeTests()
        {
            CtOneWidth();
            CtPath();
            CtJoinOrder();
            CtCorners();
            CtBook();
            CtRateOnRelease();
            CtSource();
            CtAfterCreate();
            CtWorld();
            CtWheel();
            CtTooltipCap();
            CtModeSwitch();
            CtPriced();
        }

        private static void CtPriced()
        {
            const string W = "TB-CT14";
            var p = new GradeParams { TopWidthM = 20f };
            // a switchback piece: the graded path rounds the corner, so its line is not the spine
            var raw = new List<float3>();
            for (float x = 0f; x <= 120f; x += 2f)
                raw.Add(new float3(x, 0f, 20f));
            for (float x = 118f; x >= 0f; x -= 2f)
                raw.Add(new float3(x, 40f - x / 3f, 20f));
            TrailShape s = CatTrackModeRules.SmoothCornered(raw);
            GradePath path = GradePath.Build(CatTrackModeRules.PathPoints(s), p.SampleStepM);
            var e = new TrackPieceGrade { Shape = s, Params = p };
            Check(CatTrackModeRules.PricedShape(s, e) == s && CatTrackModeRules.BuiltShape(e) == null, W, "before the quick solve the piece is priced as drawn");
            e.Path = path;
            TrailShape built = CatTrackModeRules.PricedShape(s, e);
            TrailShape want = TrailEditRules.FromLine(path.Xz, 20f);
            Check(built != s && built.Count == want.Count && built.Pos[want.Count / 2].Equals(want.Pos[want.Count / 2]), W, "a solved piece is priced on FromLine of its graded line");
            Check(ReferenceEquals(CatTrackModeRules.BuiltShape(e), built), W, "the built shape is kept: the price and the create use one object");
            Check(CatTrackModeRules.PricedShape(CtLine(0, 0, 10, 0, 20f), e) != built && CatTrackModeRules.PricedShape(s, null) == s, W,
                  "another piece, or no solve: the piece as drawn");
            var pieces = new List<TrailShape> { s };
            TrailPending.Blocker(pieces, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, long.MaxValue, null, i => CatTrackModeRules.PricedShape(pieces[i], e), out int fee);
            TrailPending.Blocker(pieces, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, long.MaxValue, out int spineFee);
            int wantFee = TrailRules.Fee(TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, TrailRules.AreaM2(want));
            Check(fee == wantFee, W, $"the dock fee is the fee of the built shape: {fee} vs {wantFee} (the spine: {spineFee})");
            string block = TrailPending.Blocker(pieces, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, wantFee - 1, null,
                                                i => CatTrackModeRules.PricedShape(pieces[i], e), out _);
            Check(block == "REFUSE_MONEY", W, "money just under the built fee blocks Create at the dock, not in the apply");
            // the tool: the dock, the readout and Create all price the same shape
            string grade = CtSrc("TrailStrokeToolSystem.Grade.cs"), pend = CtSrc("TrailStrokeToolSystem.Pending.cs");
            Check(grade.Contains("TrailShape built = CatTrackModeRules.BuiltShape(e) ?? m_Pending[i];") && !grade.Contains("TrailEditRules.FromLine("), W,
                  "Create builds the cached built shape");
            const string call = "m_Trails.MajorRoads(), m_Trails.Land(), PricedFn, out int fee, ";
            Check(CtCount(pend, call + "m_LandVerdicts, PieceFlagsFn)") == 1 && CtCount(pend, call + "out m_RefusedPieces, m_LandVerdicts, PieceFlagsFn)") == 1 && pend.Contains("preview != null ? preview : PricedPiece(i);"), W,
                  "the dock block, the Create check and the readout total use the priced shapes");
            int cp = pend.IndexOf("internal string CreatePending(", StringComparison.Ordinal);
            Check(cp > 0 && pend.IndexOf("UpdateGrade();", cp, StringComparison.Ordinal) < pend.IndexOf("PricedFn, out int fee", cp, StringComparison.Ordinal) &&
                  pend.IndexOf("UpdateGrade();", cp, StringComparison.Ordinal) > cp, W, "Create syncs the book before it prices");
            // the readout: one steepest value in Cat track mode, no skiers line on a cat track (Ski way included: same kind)
            Check(!TrailRules.ReadoutSkiers(null, TrailRules.TrailCatTrack) && TrailRules.ReadoutSkiers(null, TrailRules.TrailGroomed) &&
                  !TrailRules.ReadoutSkiers("REFUSE_SHORT", TrailRules.TrailGroomed), W, "the skiers line: trails that price, never a cat track");
            string tip = CtSrc("TrailTooltipSystem.cs");
            int rate = tip.IndexOf("if (!PlanShows(dragging || drawing))", StringComparison.Ordinal);
            Check(rate > 0 && rate < tip.IndexOf("AddMouseTooltip(m_Rating);", StringComparison.Ordinal) && tip.Contains("GradeLines(dragging || drawing, readout ? live.Refusal : null, readout ? live : null);") &&
                  tip.Contains("TrailRules.ReadoutSkiers(live.Refusal, live.Kind)"), W, "the rating stays off while the plan line shows; the plan follows the same rule");
        }

        private static int CtCount(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        private static void CtModeSwitch()
        {
            const string W = "TB-CT13";
            // a trail switchback (out along +x, back along a row 30 m up) and a straight piece, both drawn in Trail mode at 14 m
            var raw = new List<float3>();
            for (float x = 0f; x <= 120f; x += 2f)
                raw.Add(new float3(x, 0f, 14f));
            for (float z = 2f; z <= 30f; z += 2f)
                raw.Add(new float3(120f, z, 14f));
            for (float x = 118f; x >= 0f; x -= 2f)
                raw.Add(new float3(x, 30f, 14f));
            TrailShape zig = TrailRules.Smooth(raw);
            var pend = new TrailPending();
            pend.AddStroke(zig);
            pend.AddStroke(CtLine(0, 200, 200, 200, 14f));
            int depth = pend.UndoDepth, rev = pend.Revision;
            // Trail -> Cat track: one width, the corners marked, nothing moved, the undo steps kept and converted
            int changed = pend.Retype(x => CatTrackModeRules.ToCatTrack(x, 20f));
            bool widths = true, moved = false;
            for (int i = 0; i < pend.Count; i++)
                for (int k = 0; k < pend[i].Count; k++)
                    widths &= pend[i].Width[k] == 20f;
            for (int k = 0; k < zig.Count; k++)
                moved |= !pend[0].Pos[k].Equals(zig.Pos[k]);
            int corners = 0;
            for (int k = 0; k < pend[0].Count; k++)
                corners += (pend[0].Flags[k] & TrailRules.PointCorner) != 0 ? 1 : 0;
            int straightCorners = 0;
            for (int k = 0; k < pend[1].Count; k++)
                straightCorners += (pend[1].Flags[k] & TrailRules.PointCorner) != 0 ? 1 : 0;
            Check(changed == 2 && widths && !moved, W, $"into Cat track: every piece at the one width, no point moved ({changed} changed)");
            Check(corners >= 1 && straightCorners == 0, W, $"the switchback's hard corners are marked ({corners}), a straight piece has none");
            Check(pend.Count == 2 && pend.UndoDepth == depth && pend.Revision == rev + 1, W, "the pieces and the undo steps stay, one revision, no new step");
            Check(ReferenceEquals(CatTrackModeRules.ToCatTrack(pend[0], 20f), pend[0]), W, "a cat track piece is left as it is");
            Check(pend.Undo() && pend.Count == 1 && pend[0].Width[0] == 20f, W, "an undo step from Trail mode comes back at the cat track width");
            // the tool: Trail <-> Cat track keeps the pending trail; Bowl and Park still drop it
            string grade = CtSrc("TrailStrokeToolSystem.Grade.cs"), area = CtSrc("TrailStrokeToolSystem.Area.cs"), park = CtSrc("TrailStrokeToolSystem.Park.cs");
            int set = grade.IndexOf("private void SetCatTrackMode(bool on, string source)", StringComparison.Ordinal);
            int setEnd = set < 0 ? -1 : grade.IndexOf("internal string SetSkiWay(", set, StringComparison.Ordinal);
            string body = set > 0 && setEnd > set ? grade.Substring(set, setEnd - set) : "";
            Check(body.Contains("Closed(true);") && !body.Contains("Closed();") && body.Contains("GradeBookClear();") && !body.Contains("GradeClosed();") &&
                  body.Contains("m_Pending.Retype(s => CatTrackModeRules.ToCatTrack(s, CatPieceWidthM))"), W,
                  "the mode switch keeps the pieces, cancels the solves and converts the pieces into Cat track");
            int areaSet = area.IndexOf("private void SetAreaMode(", StringComparison.Ordinal);
            Check(areaSet > 0 && area.IndexOf("Closed();", areaSet, StringComparison.Ordinal) > areaSet && park.Contains("            Closed();"), W,
                  "Bowl and Park still drop the pending trail");
        }

        private static void CtAfterCreate()
        {
            const string W = "TB-CT9";
            TrailPending Three()
            {
                var t = new TrailPending();
                t.AddStroke(CtLine(0, 0, 200, 0, 20f));
                t.AddStroke(CtLine(0, 100, 200, 100, 20f));
                t.AddStroke(CtLine(0, 200, 200, 200, 20f));
                return t;
            }
            // a refusal before the first write (piece B, join index 0): every piece stays, the same objects, B in focus, the undo steps kept
            TrailPending pend = Three();
            TrailShape a = pend[0], b = pend[1], c = pend[2];
            var sent = new List<TrailShape> { b, a, c };   // the join order Create sent
            int depth = pend.UndoDepth, rev = pend.Revision;
            bool done = CatTrackModeRules.AfterCreate(pend, sent, new CatTracksResult { Built = 0, Failed = 0 }, out int focus);
            Check(!done && pend.Count == 3 && ReferenceEquals(pend[0], a) && ReferenceEquals(pend[1], b) && ReferenceEquals(pend[2], c), W,
                  $"a refusal keeps every piece ({pend.Count} of 3)");
            Check(focus == 1 && pend.UndoDepth == depth && pend.Revision == rev, W, $"the refused piece is focused ({focus}), the undo steps stay");
            // a refusal of the whole request (the money, the heightmap gate): every piece stays, the focus on the first
            pend = Three();
            Check(!CatTrackModeRules.AfterCreate(pend, new List<TrailShape> { pend[0], pend[1], pend[2] }, new CatTracksResult { Built = 0, Failed = -1 }, out focus) &&
                  pend.Count == 3 && focus == 0, W, "a refusal of the whole create keeps every piece");
            // a failed write of join index 2 after two written pieces: the two built leave, the third stays in focus, the undo steps go
            pend = Three();
            a = pend[0]; b = pend[1]; c = pend[2];
            rev = pend.Revision;
            done = CatTrackModeRules.AfterCreate(pend, new List<TrailShape> { b, c, a }, new CatTracksResult { Built = 2, Failed = 2 }, out focus);
            Check(!done && pend.Count == 1 && ReferenceEquals(pend[0], a) && focus == 0, W, $"a partial write keeps pieces k..n ({pend.Count} kept)");
            Check(pend.UndoDepth == 0 && pend.Revision == rev + 1, W, "the undo steps go (an older step holds a built piece), one revision");
            // every piece built: nothing pending
            pend = Three();
            Check(CatTrackModeRules.AfterCreate(pend, new List<TrailShape> { pend[2], pend[1], pend[0] }, new CatTracksResult { Built = 3, Failed = -1 }, out focus) &&
                  pend.Count == 0, W, "a full create leaves nothing pending");
            // a piece edited before the report is a new object: it stays even when its old object was built
            pend = Three();
            TrailShape old = pend[1];
            pend.Apply(1, CtLine(0, 100, 220, 120, 20f));
            CatTrackModeRules.AfterCreate(pend, new List<TrailShape> { pend[0], old }, new CatTracksResult { Built = 2, Failed = -1 }, out focus);
            Check(pend.Count == 2 && !ReferenceEquals(pend[0], old), W, "an edited piece is never removed as built");
            // the tool keeps the pieces until the report, and TrailSystem reports on every path
            string grade = CtSrc("TrailStrokeToolSystem.Grade.cs"), earth = CtSrc("TrailSystem.TrackEarth.cs");
            int from = grade.IndexOf("private string CreateCatTracks(", StringComparison.Ordinal), to = grade.IndexOf("private void CatCreateReported(", StringComparison.Ordinal);
            Check(from > 0 && to > from && !grade.Substring(from, to - from).Contains("DropPending()"), W, "Create drops nothing before TrailSystem reports");
            Check(grade.Contains("CatTrackModeRules.AfterCreate(m_Pending, sent, r, out int focus)"), W, "the report goes through AfterCreate");
            int apply = earth.IndexOf("private void ApplyCatTracks(", StringComparison.Ordinal), firstReturn = earth.IndexOf("return;", apply, StringComparison.Ordinal);
            int report = earth.IndexOf("LastCatTracks = new CatTracksResult { Seq = seq, Built = 0, Failed = -1 };", apply, StringComparison.Ordinal);
            Check(apply > 0 && report > apply && report < firstReturn, W, "ApplyCatTracks reports before its first return");
            // in flight, no pending edit: a piece edited (or re-widened) before the report would stay pending though built, and a second
            // Create would build it twice
            string tool = CtSrc("TrailStrokeToolSystem.cs");
            int input = tool.IndexOf("private void UpdateInput()", StringComparison.Ordinal), undo = tool.IndexOf("keyboard.zKey.wasPressedThisFrame", input, StringComparison.Ordinal);
            int freeze = tool.IndexOf("if (CatCreateInFlight)", input, StringComparison.Ordinal);
            Check(input > 0 && freeze > input && freeze < undo, W, "the tool takes no input edit while a create is in flight (before Ctrl+Z and the clicks)");
            string pendSrc = CtSrc("TrailStrokeToolSystem.Pending.cs");
            int cp = pendSrc.IndexOf("internal string CreatePending(", StringComparison.Ordinal);
            int cpBusy = pendSrc.IndexOf("if (CatCreateInFlight)", cp, StringComparison.Ordinal), cpTrail = pendSrc.IndexOf("RequestCreate(", cp, StringComparison.Ordinal);
            Check(cp > 0 && cpBusy > cp && cpBusy < pendSrc.IndexOf("if (CatTrackMode)", cp, StringComparison.Ordinal) && cpBusy < cpTrail, W,
                  "a Create in any mode waits for the report (a switch to Trail keeps the sent pieces)");
            int upd = grade.IndexOf("private void UpdateGrade()", StringComparison.Ordinal);
            Check(upd > 0 && grade.IndexOf("if (!CatTrackMode || CatCreateInFlight)", upd, StringComparison.Ordinal) < grade.IndexOf("m_Pending.OneWidth(", upd, StringComparison.Ordinal) &&
                  grade.IndexOf("if (!CatTrackMode || CatCreateInFlight)", upd, StringComparison.Ordinal) > grade.IndexOf("CatCreateReported();", upd, StringComparison.Ordinal), W,
                  "no width change while a create is in flight (the report first)");
        }

        private static void CtWorld()
        {
            const string W = "TB-CT10";
            var p = new GradeParams();
            var pend = new TrailPending();
            pend.AddStroke(CtLine(0, 0, 200, 0, 20f));
            var book = new TrackSolveBook();
            long w1 = CatTrackModeRules.WorldStamp(5, 7);
            book.Sync(pend.Pieces, p, w1);
            book[0].Quick = true;
            Check(!book.Sync(pend.Pieces, p, w1) && book[0].Quick, W, "the same world keeps the solve");
            Check(book.Sync(pend.Pieces, p, CatTrackModeRules.WorldStamp(6, 7)) && !book[0].Quick, W, "a trail built or changed re-solves the piece");
            book[0].Quick = true;
            Check(book.Sync(pend.Pieces, p, CatTrackModeRules.WorldStamp(6, 8)) && !book[0].Quick, W, "a terrain epoch re-solves the piece");
            book[0].Quick = true;
            Check(book.Sync(pend.Pieces, p, CatTrackModeRules.WorldStamp(6, 8, 1)) && !book[0].Quick, W, "a bought map tile re-solves the piece");
            Check(CatTrackModeRules.WorldStamp(6, 8, 0) == CatTrackModeRules.WorldStamp(6, 8), W, "the stamp without the city limits is unchanged");
            Check(CatTrackModeRules.WorldStamp(1, 0) != CatTrackModeRules.WorldStamp(0, 1) && CatTrackModeRules.WorldStamp(0, -1) != CatTrackModeRules.WorldStamp(-1, 0),
                  W, "the version and the epoch never alias");
            Check(CtSrc("TrailStrokeToolSystem.Grade.cs").Contains("m_Book.Sync(m_Pending.Pieces, p, world)"), W, "the tool keys the book on the world stamp");
        }

        private static void CtWheel()
        {
            const string W = "TB-CT11";
            var wheel = new WheelWidth();
            wheel.Reset(20f);
            int applied = 0;
            for (int spin = 0; spin < 6; spin++)
            {
                wheel.Spin(1.1f);
                for (int t = 0; t < WheelWidth.RestFrames - 1; t++)
                    applied += wheel.Tick() ? 1 : 0;
            }
            Check(applied == 0 && wheel.Applied == 20f && wheel.Shown > 30f, W, $"a spinning wheel moves the brush only (brush {wheel.Shown:F1}, pieces {wheel.Applied:F1})");
            for (int t = 0; t < 3 * WheelWidth.RestFrames; t++)
                applied += wheel.Tick() ? 1 : 0;
            Check(applied == 1 && wheel.Applied == wheel.Shown && wheel.Shown == GradeParams.MaxTopWidthM, W,
                  $"the pieces take the width once, after the rest ({applied} change(s), {wheel.Applied:F1} m)");
            wheel.Spin(1.5f);   // at the top already: the rest passes, nothing changes
            for (int t = 0; t < 2 * WheelWidth.RestFrames; t++)
                applied += wheel.Tick() ? 1 : 0;
            Check(applied == 1, W, "a tick at the clamp changes nothing");
            Check(CtSrc("TrailStrokeToolSystem.Grade.cs").Contains("m_Pending.OneWidth(CatPieceWidthM)"), W, "the pieces take the rested width, not the brush");
            string g = CtSrc("TrailStrokeToolSystem.Grade.cs");
            int mode = g.IndexOf("private void SetCatTrackMode(", StringComparison.Ordinal), reset = g.IndexOf("m_Wheel.Reset(option);", mode, StringComparison.Ordinal);
            Check(mode > 0 && reset > g.IndexOf("if (option != m_WheelOption)", mode, StringComparison.Ordinal) && g.IndexOf("if (option != m_WheelOption)", mode, StringComparison.Ordinal) > mode &&
                  CtSrc("TrailStrokeToolSystem.cs").Contains("m_WheelOption = float.NaN;"), W,
                  "a Ctrl + wheel width stays across Trail <-> Cat track; a load or a new Options width resets it");

            // Dig only: its own wheel, 8-12 m from 10, the same steps and rest; neither profile's width moves the other's
            WheelWidth std = new WheelWidth(), dig = new WheelWidth(GradeParams.NarrowMinTopWidthM, GradeParams.NarrowMaxTopWidthM, GradeParams.NarrowTopWidthM);
            void Rest()
            {
                for (int t = 0; t < WheelWidth.RestFrames; t++)
                {
                    std.Tick();
                    dig.Tick();
                }
            }
            Check(std.Applied == 20f && dig.Applied == 10f, W, "the starts: 20 m, Dig only 10 m");
            dig.Spin(1.12f);
            Check(dig.Shown == 10f * 1.12f && dig.Applied == 10f, W, "Dig only: the brush first");
            std.Spin(1.12f);   // the check switched off before the rest: both spins land, each on its own profile
            Rest();
            Check(dig.Applied == 10f * 1.12f && std.Applied == 20f * 1.12f, W, $"each profile keeps its own width ({std.Applied:F1} and {dig.Applied:F1} m)");
            dig.Spin(9f);
            Rest();
            float top = dig.Applied;
            dig.Spin(0.01f);
            Rest();
            Check(top == GradeParams.NarrowMaxTopWidthM && dig.Applied == GradeParams.NarrowMinTopWidthM && std.Applied == 20f * 1.12f, W, "Dig only stays within 8-12 m");
            Check(g.Contains("CatWidthM => WheelNow.Shown;") && g.Contains("CatPieceWidthM => WheelNow.Applied;") && g.Contains("GradeParams.SkiWay(p, CatPieceWidthM)") &&
                  !g.Contains("SkiWay ? GradeParams.NarrowTopWidthM"), W, "the brush, the pieces and the solve read the same wheel");
        }

        private static void CtTooltipCap()
        {
            const string W = "TB-CT12";
            var l = new List<string> { "rating", "plan", "status", "size", "fee", "skiers", "!refused" };
            TooltipFlipRules.WarningsFirst(l, x => x.StartsWith("!"));
            TooltipFlipRules.Cap(l, TooltipFlipRules.MaxLines);
            var shortList = new List<string> { "a", "b" };
            TooltipFlipRules.Cap(shortList, TooltipFlipRules.MaxLines);
            TooltipFlipRules.Cap<string>(null, 5);
            Check(string.Join(",", l) == "!refused,rating,plan,status,size" && shortList.Count == 2, W, $"five lines, the warning first: {string.Join(",", l)}");
            string tip = CtSrc("TrailTooltipSystem.cs");
            Check(tip.Contains("            TooltipFlipRules.Cap(m_Lines, TooltipFlipRules.MaxLines, w => w is IntTooltip);") && tip.Contains("gradeAt = m_Lines.Count;"), W,
                  "the Cat track readout is capped, the grade lines right after the rating");
        }

        private static TrailShape CtLine(float x0, float z0, float x1, float z1, float w) => TrailRules.Line(new float2(x0, z0), new float2(x1, z1), w);

        private static void CtOneWidth()
        {
            const string W = "TB-CT1";
            var pend = new TrailPending();
            pend.AddStroke(CtLine(0, 0, 200, 0, 20f));
            pend.AddStroke(CtLine(0, 100, 200, 100, 14f));
            int rev = pend.Revision, depth = pend.UndoDepth;
            TrailShape before = pend[0];
            Check(pend.OneWidth(20f), W, "a piece at another width is replaced");
            Check(pend.Revision == rev + 1 && pend.UndoDepth == depth, W, $"one revision, no history step: rev {pend.Revision - rev}, depth {pend.UndoDepth} vs {depth}");
            Check(ReferenceEquals(pend[0], before), W, "a piece already at the width stays the same object (its solve is kept)");
            bool all = true;
            for (int i = 0; i < pend.Count; i++)
                for (int k = 0; k < pend[i].Count; k++)
                    all &= pend[i].Width[k] == 20f;
            Check(all, W, "every point of every piece at the one width");
            Check(!pend.OneWidth(20f) && pend.Revision == rev + 1, W, "the same width again changes nothing");
            Check(CatTrackModeRules.ClampWidth(4f) == GradeParams.MinTopWidthM && CatTrackModeRules.ClampWidth(99f) == GradeParams.MaxTopWidthM &&
                  CatTrackModeRules.ClampWidth(float.NaN) == GradeParams.DefaultTopWidthM && CatTrackModeRules.ClampWidth(17f) == 17f, W,
                  $"the width range {GradeParams.MinTopWidthM}-{GradeParams.MaxTopWidthM} m, NaN = the default");
        }

        private static void CtPath()
        {
            const string W = "TB-CT2";
            TrailShape s = CtLine(0, 0, 300, 40, 20f);
            List<float2> pts = CatTrackModeRules.PathPoints(s);
            Check(pts.Count == s.Count && pts[0].Equals(s.Pos[0]) && pts[pts.Count - 1].Equals(s.Pos[s.Count - 1]), W, "the path points are the spine points");
            GradePath path = GradePath.Build(pts, new GradeParams().SampleStepM);
            float len = 0f;
            for (int i = 1; i < s.Count; i++)
                len += math.distance(s.Pos[i - 1], s.Pos[i]);
            Check(path != null && math.abs(path.LengthM - len) < 1f, W, $"the grade path is as long as the spine: {path?.LengthM:F1} vs {len:F1} m");
            Check(CatTrackModeRules.PathPoints(null).Count == 0, W, "no shape, no points");
        }

        private static void CtJoinOrder()
        {
            const string W = "TB-CT3";
            TrailShape a = CtLine(0, 0, 400, 0, 20f);
            TrailShape branch = CtLine(200, 150, 200, 5, 20f);   // ends on a's corridor
            TrailShape free = CtLine(0, 600, 300, 600, 20f);
            Check(string.Join(",", CatTrackModeRules.JoinOrder(new[] { branch, a, free })) == "1,0,2", W,
                  "the branch (drawn first) is graded after the piece it meets: " + string.Join(",", CatTrackModeRules.JoinOrder(new[] { branch, a, free })));
            Check(string.Join(",", CatTrackModeRules.JoinOrder(new[] { a, branch, free })) == "0,1,2", W, "already in join order: kept");
            TrailShape b = CtLine(400, 0, 800, 0, 20f);   // a and b meet end to end: a mutual touch
            Check(string.Join(",", CatTrackModeRules.JoinOrder(new[] { a, b })) == "0,1" && string.Join(",", CatTrackModeRules.JoinOrder(new[] { b, a })) == "0,1", W,
                  "a mutual touch: the lower index first");
            int[] chain = CatTrackModeRules.JoinOrder(new[] { CtLine(300, 80, 205, 80, 20f), branch, a });   // c meets branch's middle, branch meets a
            Check(string.Join(",", chain) == "2,1,0", W, "a chain is graded from its root: " + string.Join(",", chain));
            Check(CatTrackModeRules.JoinOrder(new TrailShape[0]).Length == 0, W, "no pieces, no order");
        }

        private static List<float3> CtRaw(params float2[] corners)
        {
            var raw = new List<float3>();
            for (int c = 1; c < corners.Length; c++)
            {
                float2 a = corners[c - 1], b = corners[c];
                float len = math.distance(a, b);
                for (float d = c == 1 ? 0f : 0.7f; d <= len + 1e-3f; d += 0.7f)
                {
                    float2 p = math.lerp(a, b, d / len);
                    TrailRules.AddRaw(raw, p.x, p.y, 20f);
                }
            }
            return raw;
        }

        private static void CtCorners()
        {
            const string W = "TB-CT4";
            TrailShape hair = CatTrackModeRules.SmoothCornered(CtRaw(new float2(0, 0), new float2(150, 0), new float2(10, 40)));   // a switchback
            int corner = -1;
            for (int k = 0; hair != null && k < hair.Count; k++)
                if ((hair.Flags[k] & TrailRules.PointCorner) != 0)
                    corner = k;
            Check(corner > 0 && math.distance(hair.Pos[corner], new float2(150, 0)) < 3f && (hair.Flags[corner] & TrailRules.PointControl) != 0, W,
                  corner < 0 ? "the switchback lost its corner" : $"the corner node sits {math.distance(hair.Pos[corner], new float2(150, 0)):F1} m off the drawn corner");
            TrailShape bend = CatTrackModeRules.SmoothCornered(CtRaw(new float2(0, 0), new float2(150, 0), new float2(300, 30)));   // 11 degrees
            bool none = bend != null;
            for (int k = 0; bend != null && k < bend.Count; k++)
                none &= (bend.Flags[k] & TrailRules.PointCorner) == 0;
            Check(none, W, "a gentle bend has no hard corner (the trail's smoothing)");
            Check(CatTrackModeRules.SmoothCornered(CtRaw(new float2(0, 0), new float2(1, 0))) == null, W, "a click makes no shape");
        }

        private static void CtBook()
        {
            const string W = "TB-CT5";
            var p = new GradeParams();
            var pend = new TrailPending();
            pend.AddStroke(CtLine(0, 0, 200, 0, 20f));
            pend.AddStroke(CtLine(0, 100, 200, 100, 20f));
            var book = new TrackSolveBook();
            Check(book.Sync(pend.Pieces, p) && book.Count == 2, "TB-CT6", "one entry per pending piece, new = a quick solve due");
            Check(!book.Sync(pend.Pieces, p), "TB-CT6", "the same pieces and params: no new solve");
            foreach (TrackPieceGrade e in book.Entries)
            {
                e.Quick = true;
                e.Checking = true;
                e.DueTicks = 10;
            }
            TrackPieceGrade first = book.NextDue(100);
            var cancel = new GradeCancel();
            book.Launch(first, cancel);
            Check(first == book[0] && book.NextDue(100) == null, "TB-CT6", "one worker job at a time");
            // a new revision replaces the piece in flight: its job is canceled and its result dropped
            pend.Apply(0, CtLine(0, 0, 220, 10, 20f));
            Check(book.Sync(pend.Pieces, p) && book.Canceled == 1 && book.InFlight == null && cancel.Requested, W, "a new revision cancels the stale job");
            Check(!book.Take(first, false) && book.Dropped == 1, W, "the stale result is dropped, never applied");
            Check(ReferenceEquals(book[1].Shape, pend[1]) && book[1].Quick, W, "the untouched piece keeps its solve");
            // a param change (the Ski way) re-solves every piece
            Check(book.Sync(pend.Pieces, GradeParams.SkiWay(new GradeParams())) && !book[1].Quick, W, "new params: every piece solves again");
            // Create, Cancel, a close, a mode switch and a load all go through DropPending -> GradeClosed -> TrackSolveBook.Clear
            book[0].Quick = book[0].Checking = true;
            var c2 = new GradeCancel();
            book.Launch(book[0], c2);
            book.Clear();
            Check(book.Count == 0 && c2.Requested && book.Canceled == 2, W, "Clear cancels the job in flight and drops every entry");
            // Create needs every piece fully solved and feasible
            var g = new TrackPieceGrade { Quick = true, Checking = true };
            Check(!g.Ok, "TB-CT6", "a piece still checking is not ready");
        }

        private static void CtRateOnRelease()
        {
            const string W = "TB-CT7";
            float max = TrailRules.RateLiveMaxM;
            Check(max >= 900f && max <= 1100f, W, $"the threshold is about 1 km: {max}");
            Check(TrailRules.RatesLive(max - 1f) && TrailRules.RatesLive(max) && !TrailRules.RatesLive(max + 1f), W,
                  "up to the threshold rates live, over it does not");
            // a held stroke that has stood still long enough: below the threshold the ring rater runs, above it never while held
            int frames = TrailRules.RingSettleFrames;
            Check(TrailRules.RingDue(true, true, frames, max - 1f), W, "a held stroke under the threshold is rated live");
            Check(!TrailRules.RingDue(true, true, frames * 100, max + 1f), W, "a held stroke over the threshold is not rated while held");
            // the walk: hold a 1.5 km stroke for 600 frames, release it, keep the pending readout 600 more frames
            int heldRatings = 0, releaseRatings = 0;
            bool estimate = true;
            for (int f = 0; f < 600; f++)
                if (TrailRules.RingDue(estimate, true, f, 1500f))
                {
                    heldRatings++;
                    estimate = false;
                }
            // the release: the pending readout is computed once on the new revision with the ring rater (Readout(shape, preview == null))
            estimate = true;
            bool revisionChanged = true;
            for (int f = 0; f < 600; f++)
            {
                if (revisionChanged)
                {
                    releaseRatings++;   // rate = true: the one rating
                    estimate = false;
                    revisionChanged = false;
                }
                else if (TrailRules.RingDue(estimate, true, f, 1500f))
                    releaseRatings++;
            }
            Check(heldRatings == 0 && releaseRatings == 1, W, $"a long stroke: {heldRatings} rating(s) while held, {releaseRatings} on release (want 0 and 1)");
            string tool = CtSrc("TrailStrokeToolSystem.cs"), pending = CtSrc("TrailStrokeToolSystem.Pending.cs"), tip = CtSrc("TrailTooltipSystem.Grade.cs");
            Check(tool.Contains("live.RateOnRelease = !rate && !TrailRules.RatesLive(live.Profile.LengthM);") &&
                  pending.Contains("PendingLive = Readout(preview ?? m_Pending[focus], flags, preview == null);"), W,
                  "the readout marks a long estimate, the release rates the pending piece once");
            Check(tip.Contains("\"RATED_ON_RELEASE\""), W, "the tooltip says the long stroke is rated on release");
        }

        private static string CtSrc(string name)
        {
            string f = FindUp(Path.Combine("mod", "SkiResortMod", "Systems", name));
            return f == null ? "" : File.ReadAllText(f).Replace("\r\n", "\n");
        }

        private static void CtSource()
        {
            const string W = "TB-CT8";
            string grade = CtSrc("TrailStrokeToolSystem.Grade.cs"), earth = CtSrc("TrailSystem.TrackEarth.cs"), bed = CtSrc("TrackBed.cs");
            Check(grade.Length > 0 && earth.Length > 0 && bed.Length > 0, W, "a Cat track mode source is missing");
            Check(grade.Contains("private void DrawGrade(TrailOverlayQueue buffer,") && !grade.Contains("GetBuffer(") && !grade.Contains("OverlayRenderSystem.Buffer"), W,
                  "the grade overlay goes through the r246 job queue, never the buffer on the main thread");
            string dir = Path.GetDirectoryName(FindUp(Path.Combine("mod", "SkiResortMod", "Systems", "TrackBed.cs")));
            foreach (string f in Directory.GetFiles(dir, "*.cs"))
                Check(!File.ReadAllText(f).Contains("ClearTrees("), W, Path.GetFileName(f) + " fells trees its own way (one tree rule: TrailSystem.FellTreesIn)");
            // ApplyCatTracks: every refusal and every plan before the first write; the writes in join order; one NoteChanged
            int refuse = earth.IndexOf("TrailRules.Refusal(", StringComparison.Ordinal), plan = earth.IndexOf(".PlanOn(", StringComparison.Ordinal),
                write = earth.IndexOf(".Write(map, ", StringComparison.Ordinal), create = earth.IndexOf("Create(t.Shape, TrailRules.TrailCatTrack", StringComparison.Ordinal);
            Check(refuse > 0 && plan > refuse && write > plan && create > write, W,
                  $"ApplyCatTracks refuses and plans every piece before the first write, and builds after the writes ({refuse} < {plan} < {write} < {create})");
            Check(grade.Contains("CatTrackModeRules.JoinOrder(m_Pending.Pieces)"), W, "Create hands the pieces over in join order");
            Check(grade.Contains("CatTrackModeRules.BuiltShape(e)") && CtSrc("CatTrackModeRules.cs").Contains("TrailEditRules.FromLine(e.Path.Xz, w)"), W,
                  "the built trail follows the graded center line (DESIGN 3.A.3)");
            Check(!grade.Contains("TrackBed") && !CtSrc("TrailStrokeToolSystem.cs").Contains("TrackBed"), W, "the tool never names TrackBed (the door is TrailSystem.TrackEarth.cs)");
        }
    }
}
