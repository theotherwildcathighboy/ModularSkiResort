// The trail tool joins a trail drawn in several strokes (TrailStrokeJoinRules.cs, TrailPending.AddStroke) and snaps a stroke end
// onto a trail its corridor touches (TrailEditRules.TouchReachM, SnapRaw, Ahead, JoinLooseEnd). Cases TB-SJ1..TB-SJ12.

using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void StrokeJoinTests()
        {
            StrokeJoinWidths();
            StrokeJoinOverlapAndTurn();
            StrokeJoinReach();
            StrokeJoinOtherWays();
            StrokeSnapTouch();
            StrokeSnapBend();
            StrokeSnapAhead();
            LooseEndJoin();
        }

        /// <summary>The joins a finished stroke makes with the pending pieces (the dev trigger's path: TrailStrokeJoinRules.Find on its ends).</summary>
        private static bool AddJoined(TrailPending p, TrailShape stroke, out StrokeJoin atStart, out StrokeJoin atEnd)
        {
            TrailStrokeJoinRules.EndOf(stroke, true, out float2 sp, out float2 so, out float sw);
            atStart = TrailStrokeJoinRules.Find(sp, so, sw, p.Pieces, -1);
            TrailStrokeJoinRules.EndOf(stroke, false, out float2 ep, out float2 eo, out float ew);
            atEnd = TrailStrokeJoinRules.Find(ep, eo, ew, p.Pieces, atStart.Piece);
            return p.AddStroke(stroke, atStart, atEnd, out int _);
        }

        private static float MaxGap(TrailShape s)
        {
            float g = 0f;
            for (int i = 1; i < s.Count; i++)
                g = math.max(g, math.distance(s.Pos[i - 1], s.Pos[i]));
            return g;
        }

        private static float MaxTurnDeg(TrailShape s)
        {
            float worst = 0f;
            for (int i = 1; i < s.Count - 1; i++)
            {
                float2 a = s.Pos[i] - s.Pos[i - 1], b = s.Pos[i + 1] - s.Pos[i];
                if (math.lengthsq(a) < 1e-6f || math.lengthsq(b) < 1e-6f)
                    continue;
                worst = math.max(worst, math.degrees(math.acos(math.clamp(math.dot(math.normalize(a), math.normalize(b)), -1f, 1f))));
            }
            return worst;
        }

        // TB-SJ1, TB-SJ2: two strokes, 30 m then 60 m wide, a 20 m gap between them: one corridor, no gap, a width ramp; undo restores the first
        private static void StrokeJoinWidths()
        {
            var p = new TrailPending();
            TrailShape first = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            TrailShape second = TrailRules.Line(new float2(0f, 320f), new float2(0f, 620f), 60f);
            p.AddStroke(first);
            bool added = AddJoined(p, second, out StrokeJoin js, out StrokeJoin je);
            Check(added && js.Joined && js.Piece == 0 && js.AtPieceEnd && !je.Joined, "TB-SJ1a",
                  $"the second stroke's start joins the first's end ({js.Piece}, end {js.AtPieceEnd}, {js.DistanceM:F1} m)");
            TrailShape j = p[0];
            Check(p.Count == 1 && j != null, "TB-SJ1b", $"one pending trail, not two ({p.Count} piece(s))");
            if (j == null)
                return;
            float len = TrailRules.LengthM(j);
            Check(MaxGap(j) <= TrailRules.PointStepM * 1.6f && Near(len, 620f, 6f), "TB-SJ1c",
                  $"no gap: points at most {MaxGap(j):F1} m apart, {len:F0} m from the first stroke's start to the second's end");
            Check(math.all(j.Pos[0] == first.Pos[0]) && math.all(j.Pos[j.Count - 1] == second.Pos[second.Count - 1]), "TB-SJ1d",
                  "the trail starts where the first stroke starts and ends where the second ends");
            bool monotone = true, ramp = false;
            for (int i = 1; i < j.Count; i++)
            {
                monotone &= j.Width[i] >= j.Width[i - 1] - 1e-3f;
                ramp |= j.Width[i] > 35f && j.Width[i] < 55f;
            }
            Check(j.Width[0] == 30f && j.Width[j.Count - 1] == 60f && monotone && ramp, "TB-SJ1e",
                  $"the width ramps 30 -> 60 m over the joint (monotone {monotone}, a point in between {ramp})");
            float rampFrom = float.MaxValue, rampTo = 0f;
            float[] arc = TrailRules.Arc(j.Pos);
            for (int i = 0; i < j.Count; i++)
                if (j.Width[i] > 30.5f && j.Width[i] < 59.5f)
                {
                    rampFrom = math.min(rampFrom, arc[i]);
                    rampTo = math.max(rampTo, arc[i]);
                }
            Check(rampTo - rampFrom <= 2f * TrailStrokeJoinRules.BlendMaxM + 30f, "TB-SJ1f",
                  $"a short transition: the width changes over {rampTo - rampFrom:F0} m");
            int kept = 0;
            for (int i = 0; i < first.Count && TrailRules.Arc(first.Pos)[i] < 300f - TrailStrokeJoinRules.BlendMaxM - 1f; i++)
                kept += math.all(j.Pos[i] == first.Pos[i]) && j.Width[i] == first.Width[i] && j.Flags[i] == first.Flags[i] ? 1 : 0;
            Check(kept >= first.Count - 6, "TB-SJ1g", $"the first stroke outside the transition stays as drawn ({kept} of {first.Count} points)");
            Check(MaxTurnDeg(j) < 5f, "TB-SJ1h", $"a straight line stays straight across the joint (worst turn {MaxTurnDeg(j):F1} deg)");
            Check(p.Undo() && p.Count == 1 && SameShape(p[0], first), "TB-SJ2a", "Ctrl+Z takes the second stroke back: the first stroke as drawn");
            Check(!p.Undo(), "TB-SJ2b", "no step left: the next Ctrl+Z discards the first stroke (the tool)");
        }

        // TB-SJ3: a stroke restarted inside the last stretch overlaps nothing; TB-SJ4: a stroke that turns back is a new piece
        private static void StrokeJoinOverlapAndTurn()
        {
            var p = new TrailPending();
            TrailShape first = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            p.AddStroke(first);
            TrailShape again = TrailRules.Line(new float2(4f, 275f), new float2(4f, 575f), 30f);
            AddJoined(p, again, out StrokeJoin js, out StrokeJoin _);
            TrailShape j = p[0];
            bool forward = true;
            for (int i = 1; i < j.Count; i++)
                forward &= j.Pos[i].y > j.Pos[i - 1].y;
            Check(js.Joined && p.Count == 1 && forward && Near(TrailRules.LengthM(j), 575f, 8f), "TB-SJ3",
                  $"a stroke started 25 m inside the first one's end continues it without a doubled stretch ({TrailRules.LengthM(j):F0} m, " +
                  $"always forward {forward})");
            var q = new TrailPending();
            q.AddStroke(first);
            TrailShape back = TrailRules.Line(new float2(10f, 305f), new float2(60f, 40f), 30f);
            AddJoined(q, back, out StrokeJoin jb, out StrokeJoin _);
            Check(!jb.Joined && q.Count == 2, "TB-SJ4", "a stroke from the end back up along the trail is a new piece, not a hairpin");
        }

        // TB-SJ5: the join reach is the corridors touching: both half widths + 25 m; 1 m beyond does not join
        private static void StrokeJoinReach()
        {
            TrailShape first = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            var pieces = new List<TrailShape> { first };
            float reach = TrailEditRules.TouchReachM(30f, 60f);
            float2 dir = new float2(0f, -1f);   // out of a stroke heading +y, at its start
            StrokeJoin inReach = TrailStrokeJoinRules.Find(new float2(0f, 300f + reach - 0.5f), dir, 60f, pieces, -1);
            StrokeJoin beyond = TrailStrokeJoinRules.Find(new float2(0f, 300f + reach + 1f), dir, 60f, pieces, -1);
            Check(Near(reach, 70f, 1e-4f) && inReach.Joined && !beyond.Joined, "TB-SJ5a",
                  $"a start {reach - 0.5f:F1} m past the end joins, {reach + 1f:F1} m does not (reach {reach:F1} m = 15 + 30 + 25)");
            StrokeJoin side = TrailStrokeJoinRules.Find(new float2(reach + 1f, 300f), dir, 60f, pieces, -1);
            Check(!side.Joined, "TB-SJ5b", "1 m beyond the reach beside the end does not join either");
        }

        // TB-SJ6..TB-SJ8: a part drawn the other way joins; a stroke between two pieces makes them one; a click changes nothing
        private static void StrokeJoinOtherWays()
        {
            TrailShape top = TrailRules.Line(new float2(0f, 0f), new float2(0f, 300f), 30f);
            var p = new TrailPending();
            p.AddStroke(top);
            TrailShape upward = TrailRules.Line(new float2(0f, 610f), new float2(0f, 310f), 30f);   // drawn from the bottom up to the end
            AddJoined(p, upward, out StrokeJoin _, out StrokeJoin je);
            TrailShape j = p[0];
            Check(je.Joined && je.AtPieceEnd && p.Count == 1 && math.all(j.Pos[0] == top.Pos[0]) && Near(j.Pos[j.Count - 1].y, 610f, 1e-3f),
                  "TB-SJ6a", "a lower part drawn uphill to the end joins: one trail in the first stroke's direction");
            var q = new TrailPending();
            q.AddStroke(top);
            TrailShape above = TrailRules.Line(new float2(0f, -10f), new float2(0f, -300f), 30f);   // drawn from the start up the hill
            AddJoined(q, above, out StrokeJoin ja, out StrokeJoin _);
            TrailShape k = q[0];
            Check(ja.Joined && !ja.AtPieceEnd && q.Count == 1 && Near(k.Pos[0].y, -300f, 1e-3f) && math.all(k.Pos[k.Count - 1] == top.Pos[top.Count - 1]),
                  "TB-SJ6b", "an upper part drawn up from the start joins: the trail now starts at its top");
            var r = new TrailPending();
            TrailShape lower = TrailRules.Line(new float2(0f, 400f), new float2(0f, 700f), 50f);
            r.AddStroke(top);
            r.AddStroke(lower);
            TrailShape between = TrailRules.Line(new float2(0f, 310f), new float2(0f, 390f), 40f);
            AddJoined(r, between, out StrokeJoin bs, out StrokeJoin be);
            Check(bs.Joined && be.Joined && r.Count == 1 && Near(TrailRules.LengthM(r[0]), 700f, 6f) && MaxGap(r[0]) <= TrailRules.PointStepM * 1.6f,
                  "TB-SJ7a", $"a stroke between two pieces joins both into one trail ({r.Count} piece(s), {TrailRules.LengthM(r[0]):F0} m)");
            Check(r.Undo() && r.Count == 2 && SameShape(r[0], top) && SameShape(r[1], lower), "TB-SJ7b", "Ctrl+Z gives both pieces back");
            int rev = r.Revision;
            Check(!r.AddStroke(null, StrokeJoin.None, StrokeJoin.None, out int _) && r.Count == 2 && r.Revision == rev, "TB-SJ8",
                  "a click (no shape) joins nothing and changes nothing");
        }

        // TB-SJ9: P7 a stroke end snaps onto a trail its corridor touches (both half widths + 25 m); 1 m beyond does not
        private static void StrokeSnapTouch()
        {
            var none = new List<float2>();
            var host = new List<TrailShape> { TrailRules.Line(new float2(-200f, 100f), new float2(200f, 100f), 30f) };
            float reach = TrailEditRules.TouchReachM(30f, 20f);
            SnapPoint inReach = TrailEditRules.SnapStart(new float2(50f, 100f + reach - 0.5f), none, host, -1, 20f);
            SnapPoint beyond = TrailEditRules.SnapStart(new float2(50f, 100f + reach + 1f), none, host, -1, 20f);
            Check(Near(reach, 50f, 1e-4f) && inReach.Kind == SnapKind.TrailSpine && Near(inReach.Pos.y, 100f, 1e-3f) && !beyond.Snapped, "TB-SJ9a",
                  $"a 20 m stroke start {reach - 0.5f:F1} m from a 30 m trail's spine joins it, {reach + 1f:F1} m does not ({inReach.Kind}, {beyond.Kind})");
            SnapPoint endIn = TrailEditRules.SnapEnd(new float2(-60f, 100f - reach + 0.5f), none, host, -1, 20f);
            SnapPoint endOut = TrailEditRules.SnapEnd(new float2(-60f, 100f - reach - 1f), none, host, -1, 20f);
            Check(endIn.Kind == SnapKind.TrailSpine && !endOut.Snapped, "TB-SJ9b", "the same reach holds for a stroke's end (a merge)");
            SnapPoint noWidth = TrailEditRules.SnapStart(new float2(50f, 125f), none, host, -1);
            Check(!noWidth.Snapped, "TB-SJ9c", "a snap with no width of its own keeps half the width + 4 m (the planner, the dev trigger)");
        }

        // TB-SJ10: the snapped end bends the stroke's last stretch onto the trail: no hook, no gap
        private static void StrokeSnapBend()
        {
            var host = new List<TrailShape> { TrailRules.Line(new float2(-400f, 0f), new float2(400f, 0f), 30f) };
            var raw = new List<float3>();
            for (float y = 300f; y >= 60f; y -= 4f)
                raw.Add(new float3(0f, y, 20f));   // a stroke down the hill that stops 60 m above a cat track
            for (float x = 4f; x <= 120f; x += 4f)
                raw.Add(new float3(x, 60f, 20f));   // then runs beside it, 60 m off the spine, for 120 m
            float2 last = raw[raw.Count - 1].xy;
            SnapPoint end = TrailEditRules.SnapEnd(last, new List<float2>(), host, -1, 20f);
            Check(!end.Snapped, "TB-SJ10a", "60 m beside a 30 m track is beyond the reach of a 20 m stroke (50 m)");
            for (int i = 0; i < raw.Count; i++)
                if (raw[i].y < 61f)
                    raw[i] = new float3(raw[i].x, 30f, 20f);   // the same stroke 30 m off the spine: within reach
            end = TrailEditRules.SnapEnd(raw[raw.Count - 1].xy, new List<float2>(), host, -1, 20f);
            List<float3> snapped = TrailEditRules.SnapRaw(raw, SnapPoint.None(float2.zero), end);
            TrailShape s = TrailRules.Smooth(snapped);
            TrailEditRules.PinEnds(s, SnapPoint.None(float2.zero), end);
            float bend = TrailEditRules.BendLengthM(30f, 0f);
            Check(end.Kind == SnapKind.TrailSpine && math.all(s.Pos[s.Count - 1] == end.Pos) && MaxGap(s) <= TrailRules.PointStepM * 1.6f, "TB-SJ10b",
                  $"the end lies on the track's spine, no gap ({MaxGap(s):F1} m)");
            float worst = 0f;
            float[] arc = TrailRules.Arc(s.Pos);
            float total = arc[s.Count - 1];
            for (int i = 1; i < s.Count - 1; i++)
            {
                if (total - arc[i] > 100f)
                    continue;   // the stroke's own corner lies farther back
                float2 a = s.Pos[i] - s.Pos[i - 1], b = s.Pos[i + 1] - s.Pos[i];
                worst = math.max(worst, math.degrees(math.acos(math.clamp(math.dot(math.normalize(a), math.normalize(b)), -1f, 1f))));
            }
            Check(worst < 25f, "TB-SJ10c", $"the last stretch bends onto the track with no hook (worst turn {worst:F1} deg per point)");
            Check(bend == 0f && Near(TrailEditRules.BendLengthM(30f, 1000f), 90f, 1e-4f) && Near(TrailEditRules.BendLengthM(2f, 1000f), 10f, 1e-4f),
                  "TB-SJ10d", "the bend runs three times the gap, at least 10 m, at most 45 % of the stroke");
        }

        // TB-SJ11: a snap beyond the old reach holds only ahead of or beside the end: a stroke that crossed a track is not pulled back
        private static void StrokeSnapAhead()
        {
            var host = new List<TrailShape> { TrailRules.Line(new float2(-400f, 0f), new float2(400f, 0f), 30f) };
            float2 down = new float2(0f, -1f);
            SnapPoint before = TrailEditRules.SnapEnd(new float2(0f, 30f), new List<float2>(), host, -1, 20f);
            SnapPoint past = TrailEditRules.SnapEnd(new float2(0f, -30f), new List<float2>(), host, -1, 20f);
            Check(before.Snapped && TrailEditRules.Ahead(before, new float2(0f, 30f), down).Snapped, "TB-SJ11a",
                  "an end 30 m short of the track keeps its snap (the track lies ahead)");
            Check(past.Snapped && !TrailEditRules.Ahead(past, new float2(0f, -30f), down).Snapped, "TB-SJ11b",
                  "an end 30 m past a track it crossed loses the snap (no fold back over the track)");
            SnapPoint close = TrailEditRules.SnapEnd(new float2(0f, -15f), new List<float2>(), host, -1, 20f);
            Check(TrailEditRules.Ahead(close, new float2(0f, -15f), down).Snapped, "TB-SJ11c",
                  "within the old reach (half width + 4 m) the snap holds either way");
            SnapPoint beside = TrailEditRules.SnapEnd(new float2(0f, 30f), new List<float2>(), host, -1, 20f);
            Check(TrailEditRules.Ahead(beside, new float2(0f, 30f), new float2(1f, 0f)).Snapped, "TB-SJ11d",
                  "an end running beside the track keeps its snap");
        }

        // TB-SJ12: a loose end of a built or converted trail joins a trail its corridor touches (TrailEditRules.JoinLooseEnd)
        private static void LooseEndJoin()
        {
            TrailShape track = TrailRules.Line(new float2(-400f, 0f), new float2(400f, 0f), 12f);
            float reach = TrailEditRules.TouchReachM(12f, 44f);
            var trails = new List<TrailShape> { track };
            TrailShape lws = TrailRules.Line(new float2(0f, -(reach - 0.5f)), new float2(0f, -600f), 44f);
            TrailShape j = TrailEditRules.JoinLooseEnd(lws, true, trails, -1, out SnapPoint hostSnap);
            Check(j != null && hostSnap.Kind == SnapKind.TrailSpine && TrailRules.DistanceToSpine(track, j.Pos[0], out float _, out float _) < 0.01f,
                  "TB-SJ12a", $"a start {reach - 0.5f:F1} m below a cat track's spine joins it (reach {reach:F1} m)");
            trails.Add(j);
            var junctions = new List<TrailJunction>();
            TrailEditRules.FindJunctions(trails, junctions);
            Check(junctions.Exists(x => x.Kind == JunctionKind.Split && x.From == 1 && x.To == 0), "TB-SJ12b", "the joined start is a branch (Split)");
            float bend = TrailEditRules.BendLengthM(reach - 0.5f, TrailRules.LengthM(lws));
            float[] arc = TrailRules.Arc(lws.Pos);
            bool kept = true;
            for (int i = 0; i < lws.Count; i++)
                if (arc[i] > bend + 1f)
                    kept &= System.Array.IndexOf(j.Pos, lws.Pos[i]) >= 0;
            Check(kept && MaxGap(j) <= TrailRules.PointStepM * 1.6f && math.all(j.Pos[j.Count - 1] == lws.Pos[lws.Count - 1]), "TB-SJ12c",
                  $"past the {bend:F0} m bend the trail is unchanged, no gap; the far end stays");
            TrailShape far = TrailRules.Line(new float2(0f, -(reach + 1f)), new float2(0f, -600f), 44f);
            Check(TrailEditRules.JoinLooseEnd(far, true, new List<TrailShape> { track }, -1, out SnapPoint _) == null, "TB-SJ12d",
                  "1 m beyond the reach the start stays loose");
            TrailShape held = TrailRules.Line(new float2(0f, 0f), new float2(0f, -600f), 44f);
            Check(TrailEditRules.JoinLooseEnd(held, true, new List<TrailShape> { track }, -1, out SnapPoint _) == null, "TB-SJ12e",
                  "an end already on the track is held and not moved");
        }
    }
}
