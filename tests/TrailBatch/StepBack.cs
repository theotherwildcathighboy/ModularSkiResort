// The trail tool's right click, Snapping check and new cat track options (r255). Cases TB-RC1..TB-RC7:
// - TB-RC1 the act of a right click in every state: at most one step, an older trail is never touched
// - TB-RC2 what counts as a click: 6 px, or a short tap while the left hand draws
// - TB-RC3 strokes joined into one piece come back one at a time, more of them than the built trails' undo depth
// - TB-RC4 a partly built graded create takes the steps: no step back may discard the rest at once
// - TB-RC5 a cat track end takes either station, the nearest of both; a trail end keeps its own role
// - TB-RC6 a new cat track's snowmaking plans guns (one width of the wheel, the Ski way), costs no more to build, and none without the flag
// - TB-RC7 the tool's sources: one delete request (the Delete key, the picked trail), every snap goes through SnapFor, Create's joins follow Snapping

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void StepBackTests()
        {
            RightClickActs();
            StrokesComeBackOneByOne();
            CatTrackStations();
            CatTrackGuns();
            StepBackSources();
        }

        private static void RightClickActs()
        {
            const string W = "TB-RC1";
            bool[] bits = { false, true };
            foreach (bool shift in bits) foreach (bool pend in bits) foreach (bool built in bits) foreach (bool bowl in bits) foreach (bool can in bits)
            foreach (bool busy in bits) foreach (bool made in bits) foreach (bool picked in bits) foreach (bool undo in bits)
            {
                Check(TrailRightClick.Decide(true, false, busy, made, shift, pend, built, picked, bowl, can, undo) == RightClickAct.DropStroke, W, "while drawing: the stroke only");
                Check(TrailRightClick.Decide(false, true, busy, made, shift, pend, built, picked, bowl, can, undo) == RightClickAct.DropDrag, W, "while dragging: the drag only");
                RightClickAct idle = TrailRightClick.Decide(false, false, busy, made, shift, pend, built, picked, bowl, can, undo);
                RightClickAct back = can ? RightClickAct.StepBack : undo ? RightClickAct.UndoBuilt : RightClickAct.None;
                RightClickAct want = busy ? made ? back : RightClickAct.None
                    : shift ? pend ? RightClickAct.CutPending : !built ? RightClickAct.None : !picked ? RightClickAct.PickBuilt : bowl ? RightClickAct.RefuseBowlCut : RightClickAct.CutBuilt
                    : back;
                Check(idle == want, W, $"idle: {idle}, want {want} (busy {busy}, made {made}, shift {shift}, piece {pend}, built {built}, picked {picked}, bowl {bowl}, steps {can}, undo {undo})");
            }
            Check(TrailRightClick.IsClick(6f, 5f, false) && !TrailRightClick.IsClick(7f, 0.05f, false), "TB-RC2", "idle: 6 px, at any time");
            Check(TrailRightClick.IsClick(80f, 0.2f, true) && !TrailRightClick.IsClick(80f, 0.5f, true), "TB-RC2", "with a stroke in hand: a short tap counts, a camera drag does not");
        }

        private static void StrokesComeBackOneByOne()
        {
            const string W = "TB-RC3";
            int n = TrailRules.UndoDepth * 2 + 3;
            var p = new TrailPending();
            for (int i = 0; i < n; i++)
            {
                TrailShape s = TrailRules.Line(new float2(0f, i * 200f), new float2(0f, i * 200f + 190f), 30f);
                StrokeJoin j = StrokeJoin.None;
                if (i > 0)
                {
                    TrailStrokeJoinRules.EndOf(s, true, out float2 at, out float2 dir, out float w);
                    j = TrailStrokeJoinRules.Find(at, dir, w, p.Pieces, -1);
                }
                p.AddStroke(s, j, StrokeJoin.None, out _);
            }
            Check(p.Count == 1 && p.UndoDepth == n - 1, W, $"{n} strokes make one piece ({p.Count}) with {n - 1} steps ({p.UndoDepth})");
            float last = TrailRules.LengthM(p[0]);
            bool each = true;
            while (p.Undo())
            {
                float len = TrailRules.LengthM(p[0]);
                each &= last - len > 150f && last - len < 250f;
                last = len;
            }
            Check(each && p.Count == 1 && last < 200f && !p.StepsLost, W, $"every step took one stroke; the first one is left ({last:F0} m)");

            p = new TrailPending();
            for (int i = 0; i < 3; i++)
                p.AddStroke(TrailRules.Line(new float2(i * 300f, 0f), new float2(i * 300f, 200f), 20f));
            p.RemoveBuilt(new[] { p[0] });
            Check(p.Count == 2 && p.StepsLost && !p.Undo(), "TB-RC4", "two strokes left without steps: the tool may not discard them on a step back");
            p.AddStroke(TrailRules.Line(new float2(900f, 0f), new float2(900f, 200f), 20f));
            Check(p.Undo() && p.Count == 2 && p.StepsLost, "TB-RC4", "a new stroke has its own step, the older ones stay kept");
            p.Clear();
            Check(!p.StepsLost && p.AddStroke(Straight(200f)) && !p.StepsLost, "TB-RC4", "Cancel starts clean");
        }

        private static void CatTrackStations()
        {
            const string W = "TB-RC5";
            var tops = new[] { new float2(0f, 0f) };
            var bottoms = new[] { new float2(30f, 0f) };
            float2 nearBottom = new float2(22f, 0f), nearTop = new float2(8f, 0f);
            SnapPoint s = TrailEditRules.SnapStart(nearBottom, tops, null, -1, 20f, null, bottoms);
            Check(s.Kind == SnapKind.LiftBottom && s.OnLift && s.Pos.Equals(bottoms[0]), W, $"a cat track starts at the bottom station ({s.Kind})");
            Check(TrailEditRules.SnapStart(nearTop, tops, null, -1, 20f, null, bottoms).Kind == SnapKind.LiftTop, W, "or at the top station when that is nearer");
            SnapPoint e = TrailEditRules.SnapEnd(nearTop, bottoms, null, -1, 20f, null, tops);
            Check(e.Kind == SnapKind.LiftTop && e.Pos.Equals(tops[0]), W, $"a cat track ends at the top station ({e.Kind})");
            Check(TrailEditRules.SnapStart(nearBottom, tops, null, -1).Kind == SnapKind.LiftTop && TrailEditRules.SnapEnd(nearTop, bottoms, null, -1).Kind == SnapKind.LiftBottom,
                  W, "a trail keeps its roles: down from a top, down to a bottom");
            Check(!TrailEditRules.SnapStart(new float2(30f, 5f), tops, null, -1).Snapped, W, "a trail never starts at a bottom station");
            Check(TrailEditRules.Held(bottoms[0], true, tops, bottoms, null, -1, null, true).Snapped && !TrailEditRules.Held(bottoms[0], true, tops, bottoms, null, -1).Snapped,
                  W, "a cat track's start is held at a bottom station, a trail's is not");
            var at = new TrailEndTargets { LiftTops = tops, LiftBottoms = bottoms };
            const byte Cat = TrailRules.TrailCatTrack, Trail = TrailRules.TrailGroomed;
            Check(TrailEndRules.Snap(true, nearBottom, 20f, -1, Cat, at).Kind == SnapKind.LiftBottom && TrailEndRules.Snap(false, nearTop, 20f, -1, Cat, at).Kind == SnapKind.LiftTop &&
                  TrailEndRules.Snap(true, nearBottom, 20f, -1, Trail, at).Kind == SnapKind.LiftTop && TrailEndRules.Snap(false, nearTop, 20f, -1, Trail, at).Kind == SnapKind.LiftBottom,
                  W, "the shared end rule gives the same snaps by kind");
            Check(TrailEndRules.OnHost(true, bottoms[0], -1, Cat, at) && !TrailEndRules.OnHost(true, bottoms[0], -1, Trail, at), W, "and the same held ends");
        }

        private static void CatTrackGuns()
        {
            const string W = "TB-RC6";
            foreach (float width in new[] { GradeParams.NarrowTopWidthM, 20f, 32f })
            {
                TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 600f), width);
                var heights = new float[s.Count];
                for (int i = 0; i < heights.Length; i++)
                    heights[i] = 1000f - 0.1f * s.Pos[i].y;
                var props = new List<PlacedProp>();
                TrailPropRules.Plan(s, heights, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay | TrailRules.FlagSnowmaking, 0, 0, 100, null, null, props);
                int guns = props.Count;
                TrailPropRules.Plan(s, heights, TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, 0, 0, 100, null, null, props);
                Check(guns >= 5 && props.Count == 0, W, $"a 600 m track {width:F0} m wide plans {guns} guns with the check on, {props.Count} with it off");
            }
            Check(TrailRules.Fee(TrailRules.TrailCatTrack, TrailRules.FlagTwoWay | TrailRules.FlagSnowmaking, 12000f) ==
                  TrailRules.Fee(TrailRules.TrailCatTrack, TrailRules.FlagTwoWay, 12000f), W, "snowmaking adds nothing to a cat track's build fee");
        }

        private static void StepBackSources()
        {
            const string W = "TB-RC7";
            string[] files = { "TrailStrokeToolSystem.cs", "TrailStrokeToolSystem.Pending.cs", "TrailStrokeToolSystem.Area.cs", "TrailStrokeToolSystem.Grade.cs" };
            string tool = CtSrc("TrailStrokeToolSystem.cs"), pend = CtSrc("TrailStrokeToolSystem.Pending.cs");
            Check(files.Skip(1).Append("TrailStrokeToolSystem.Direct.cs").All(f => !CtSrc(f).Contains("RequestDelete")), W, "a stroke, a click and the bowl brush never request a delete");
            string[] deletes = tool.Split(new[] { "RequestDelete(" }, StringSplitOptions.None);
            int key = deletes[0].LastIndexOf("keyboard.deleteKey.wasPressedThisFrame", StringComparison.Ordinal);
            string rule = key >= 0 ? deletes[0].Substring(key) : "";   // TB-PR10 tests the rule itself
            Check(deletes.Length == 2 && rule.Split(';').Length == 2 && rule.Contains("TrailPressRules.DeleteKey(typing, m_Mode == Mode.Idle, ParkMode, Picked != Entity.Null,") &&
                  rule.TrimEnd().EndsWith("if (act == TrailDeleteAct.DeletePicked)\n                    m_Trails.") && deletes[1].StartsWith("Picked, "), W,
                  "the tool requests one delete: of the picked trail, by the Delete key, while nothing is drawn");
            Check(tool.Split(new[] { "TrailEndRules.Snap(" }, StringSplitOptions.None).Length == 2 && !pend.Contains("TrailEndRules.Snap("), W,
                  "one place snaps a start or an end (SnapFor, behind the Snapping check)");
            Check(!new[] { tool, pend }.Any(s => s.Contains("TrailEditRules.SnapStart(") || s.Contains("TrailEditRules.SnapEnd(") || s.Contains("TrailEditRules.Held(")), W,
                  "the tool asks the shared end rule (TrailEndRules) which station takes which end");
            Check(pend.Contains("m_PendingJoins = Snapping ? m_Trails.JoinsOnto(") && pend.Contains("m_PendingJoinsSnap == Snapping"), W,
                  "no loose end joins on Create with Snapping off, and the cached joins follow the check");
            Check(pend.Contains("m_Trails.CatTrackFlags = PieceFlags(0);") && CtSrc("TrailSystem.TrackEarth.cs").Contains("Flags = CatTrackFlags"), W,
                  "a graded create builds with the dock's flags");
        }
    }
}
