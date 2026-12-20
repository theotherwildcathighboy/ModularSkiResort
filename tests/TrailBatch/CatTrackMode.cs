// TB-CT: the trail tool's Cat track mode (r247: the cat track tool folded into the trail tool, DESIGN option A).
//   CT1 one width over every piece (TrailPending.OneWidth, no history step) within the settings' range
//   CT2 the grade path runs through the spine points
//   CT3 Create grades the pieces in join order (a branch after the piece it meets)
//   CT4 a hard corner of the stroke is kept (PointCorner), a gentle bend is smoothed
//   CT5 a stale solve is canceled: a new revision, Cancel, a close, a mode switch, a load all drop the book
//   CT6 several pieces: one book entry each, one worker job at a time, Create needs every piece fully solved
//   CT7 rate on release: a held stroke up to TrailRules.RateLiveMaxM rates live, a longer one only on release, exactly once
//   CT8 source rules: the overlay through the r246 queue, one tree rule, every grade planned before the first write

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
                  pending.Contains("PendingLive = Readout(preview ?? m_Pending[focus], preview == null);"), W,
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
            Check(!grade.Contains("TrackBed") && !CtSrc("TrailStrokeToolSystem.cs").Contains("TrackBed"), W, "the tool never names TrackBed (the door is TrailSystem.TrackEarth.cs)");
        }
    }
}
