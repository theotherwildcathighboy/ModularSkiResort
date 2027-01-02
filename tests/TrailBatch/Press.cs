// The trail tool's left button, the picked trail and build on release (TrailPressRules, NoticeTime). Cases TB-PR1..TB-PR11:
// - TB-PR1 a press edits a handle or starts a stroke; TB-PR2 the bar's acts and the short ways work on the picked trail only, on another they pick it
// - TB-PR3 a click picks, unpicks, or says a trail needs a length; it never builds; TB-PR11 a still press on a trail is a click
// - TB-PR4 a released stroke is built once or dropped with its reason, never kept and never tried twice
// - TB-PR5 a felled tree does not stand up on a trail that lies there now
// - TB-PR6 the tool's sources: one shape for the price and the build, undo by serial, trees and ground on the undo step; TB-PR7 the Ground option
// - TB-PR8 the game's bulldozer: only a click that starts and ends on one trail deletes it; TB-PR9 a notice stays for seconds, not for frames
// - TB-PR10 the Delete key: the drawn trail that waits for Create, else the picked one

using System;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void BulldozeClicks()
        {
            const string D = "TB-PR8";
            const long none = 0, a = 5, b = 6;
            // each step: the trail under the cursor, pressed this frame, held, moved px
            bool Run(params (long Hover, bool Pressed, bool Held, float Px)[] steps)
            {
                var click = new TrailBulldozeClick();
                bool deleted = false;
                foreach (var s in steps)
                    deleted |= click.Step(s.Hover, s.Pressed, s.Held, s.Px);
                return deleted;
            }
            Check(Run((a, true, true, 0f), (a, false, true, 2f), (a, false, false, 2f)), D, "a click on a trail deletes it");
            Check(Run((a, true, false, 0f)), D, "so does a click within one frame");
            Check(!Run((a, false, false, 0f), (a, false, false, 0f)), D, "a trail under the cursor without a click stays");
            Check(!Run((none, true, true, 0f), (a, false, true, 90f), (a, false, false, 90f)), D, "a drag over trees that ends on a trail");
            Check(!Run((none, true, true, 0f), (a, false, true, 1f), (a, false, false, 1f)), D, "a tree was hit, and the trail shows under it");
            Check(!Run((a, true, true, 0f), (a, false, true, 20f), (a, false, false, 0f)), D, "a drag on one trail, back to its start");
            Check(!Run((a, true, true, 0f), (b, false, true, 3f), (b, false, false, 3f)), D, "down on one trail, up on another");
            Check(!Run((a, true, true, 0f), (none, false, true, 1f), (a, false, true, 1f), (a, false, false, 1f)), D, "the trail was lost for a moment");
            Check(!Run((none, true, false, 0f), (a, false, false, 0f)), D, "a press on nothing that comes up over a trail");
        }

        private static void NoticeTests()
        {
            const string D = "TB-PR9";
            foreach (int fps in new[] { 20, 60, 144, 300 })
            {
                int frames = 0;
                while (NoticeTime.Shows(100f + frames / (float)fps, 100f, NoticeTime.ShortS))
                    frames++;
                Check(Math.Abs(frames / (float)fps - NoticeTime.ShortS) <= 1f / fps + 0.001f, D, $"a refusal stays {NoticeTime.ShortS} s at {fps} fps ({frames} frames)");
            }
            Check(!NoticeTime.Shows(0f, float.NegativeInfinity, NoticeTime.LongS), D, "nothing was said yet");
            string[] files = { "TrailSystem.cs", "TrailSystem.TrackEarth.cs", "TrailTooltipSystem.cs", "TrailTooltipSystem.Park.cs", "QuickRunsToolSystem.cs",
                               "QuickRunsToolSystem.Build.cs", "QuickRunsToolSystem.Worker.cs", "ResortLiftBuildSystem.cs" };
            Check(files.All(f => !CtSrc(f).Contains("NoticeFrames")), D, "no notice counts frames");
            Check(CtSrc("TrailStrokeToolSystem.Park.cs").Contains("ToolNotice(\"REFUSE_MONEY\", live.Price)"), D, "a park feature the city cannot pay names its price");
        }

        private static void DeleteKeyTests()
        {
            const string D = "TB-PR10";
            bool[] bits = { false, true };
            foreach (bool typing in bits) foreach (bool idle in bits) foreach (bool park in bits) foreach (bool picked in bits) foreach (bool waits in bits)
            {
                TrailDeleteAct act = TrailPressRules.DeleteKey(typing, idle, park, picked, waits);
                TrailDeleteAct want = typing || !idle || park ? TrailDeleteAct.None : waits ? TrailDeleteAct.CancelPending : picked ? TrailDeleteAct.DeletePicked : TrailDeleteAct.None;
                Check(act == want, D, $"typing {typing}, idle {idle}, park {park}, picked {picked}, waits {waits}: {want}");
            }
            string tool = CtSrc("TrailStrokeToolSystem.cs");
            int z = tool.IndexOf("keyboard.zKey.wasPressedThisFrame", StringComparison.Ordinal), last = tool.IndexOf("float2 last = m_Cursor;", StringComparison.Ordinal);
            Check(z > 0 && last > z && !tool.Substring(z, last - z).Contains("overWorld"), D, "Ctrl+Z and Delete also work with the mouse over the hub");
            Check(tool.Contains("bool typing = InputManager.instance.hasInputFieldFocus || !SkiWorldPickSystem.ToolInputOpen();"), D, "but not in a text field or behind a menu");

            const string C = "TB-PR11";
            foreach (TrailPressOn on in (TrailPressOn[])Enum.GetValues(typeof(TrailPressOn)))
            {
                bool trail = on != TrailPressOn.Ground;
                Check(TrailPressRules.IsClick(on, 6f, 2f, 9) == trail, C, $"a slow press on {on} that slips 6 px is {(trail ? "a click" : "a stroke")}");
                Check(TrailPressRules.IsClick(on, 6f, 0.2f, 9) && TrailPressRules.IsClick(on, 0f, 9f, 1), C, $"a tap and a still press on {on} are clicks");
                Check(!TrailPressRules.IsClick(on, 7f, 0.1f, 2), C, $"a drag from {on} is a stroke");
                Check(!TrailPressRules.IsClick(on, 0f, 2f, 9, true) && TrailPressRules.IsClick(on, 0f, 0.2f, 9, true), C, $"a still mouse on {on} while the camera moves draws a stroke");
            }
            Check(CtSrc("TrailStrokeToolSystem.Direct.cs").Contains("m_Raw.Count, m_PressPanned)"), C, "the tool tells whether the camera moved");
        }

        private static void PressTests()
        {
            BulldozeClicks();
            NoticeTests();
            DeleteKeyTests();
            var all = (TrailPressOn[])Enum.GetValues(typeof(TrailPressOn));
            var ops = (TrailOp[])Enum.GetValues(typeof(TrailOp));
            bool[] bits = { false, true };

            const string P = "TB-PR1";
            foreach (TrailPressOn on in all)
            {
                TrailPressAct want = on == TrailPressOn.PickedNode ? TrailPressAct.MoveNode : on == TrailPressOn.PickedEdge ? TrailPressAct.MoveEdge : TrailPressAct.Stroke;
                Check(TrailPressRules.Press(on, TrailOp.None, false, false) == want, P, $"a plain press on {on}: {want}");
            }

            const string O = "TB-PR2";
            foreach (TrailPressOn on in all) foreach (TrailOp op in ops) foreach (bool shift in bits) foreach (bool alt in bits)
            {
                TrailPressAct act = TrailPressRules.Press(on, op, shift, alt);
                bool other = on == TrailPressOn.Trail || on == TrailPressOn.Bowl;
                bool edit = act != TrailPressAct.None && act != TrailPressAct.Stroke && act != TrailPressAct.Pick;
                Check(!edit || TrailPressRules.OnPicked(on), O, $"{act} only on the picked trail (on {on}, act {op}, shift {shift}, alt {alt})");
                if (other && (op != TrailOp.None || shift || alt))
                    Check(act == TrailPressAct.Pick, O, $"an edit on another trail picks it ({on}: {act})");
                if (op != TrailOp.None)
                    Check(act != TrailPressAct.Stroke, O, $"a waiting act never starts a stroke ({on}, {op})");
                if (shift)
                    Check(act != TrailPressAct.Stroke, O, $"Shift never starts a stroke ({on})");
            }
            Check(TrailPressRules.Press(TrailPressOn.PickedBody, TrailOp.Split, false, false) == TrailPressAct.SplitHere &&
                  TrailPressRules.Press(TrailPressOn.PickedNode, TrailOp.Cut, false, false) == TrailPressAct.CutHere &&
                  TrailPressRules.Press(TrailPressOn.PickedEdge, TrailOp.Point, false, false) == TrailPressAct.AddPoint, O, "each act of the bar, also on a handle");
            Check(TrailPressRules.Press(TrailPressOn.PickedEnd, TrailOp.None, true, false) == TrailPressAct.SplitOrJoin &&
                  TrailPressRules.Press(TrailPressOn.PickedEnd, TrailOp.None, false, true) == TrailPressAct.MoveNode &&
                  TrailPressRules.Press(TrailPressOn.PickedBody, TrailOp.None, false, true) == TrailPressAct.AddPoint, O, "the short ways as before");

            const string C = "TB-PR3";
            foreach (bool picked in bits)
            {
                Check(TrailPressRules.Click(TrailPressOn.Trail, picked) == TrailClickAct.Pick && TrailPressRules.Click(TrailPressOn.Bowl, picked) == TrailClickAct.Pick, C, "a click on a trail picks it");
                Check(TrailPressRules.Click(TrailPressOn.Ground, picked) == (picked ? TrailClickAct.Unpick : TrailClickAct.TooShort), C, "a click on the ground lets go, or says why nothing was built");
            }
            Check(all.Where(TrailPressRules.OnPicked).All(on => TrailPressRules.Click(on, true) == TrailClickAct.None), C, "a click on the picked trail keeps it");

            const string N = "TB-PR4";
            Check(TrailPressRules.Next(true, false, "REFUSE_MONEY") == DirectBuild.Wait && TrailPressRules.Next(true, true, null) == DirectBuild.Wait, N, "nothing happens while a create is out");
            Check(TrailPressRules.Next(false, true, "REFUSE_LAND") == DirectBuild.Drop && TrailPressRules.Next(false, false, "REFUSE_MONEY") == DirectBuild.Drop, N, "a refused stroke goes at once");
            Check(TrailPressRules.Next(false, true, null) == DirectBuild.Wait && TrailPressRules.Next(false, false, null) == DirectBuild.Build, N, "a cat track waits for its grade, a trail does not");

            const string T = "TB-PR5";
            var ring = new[] { new float2(0f, 0f), new float2(20f, 0f), new float2(20f, 100f), new float2(0f, 100f) };
            var rings = new[] { null, ring };
            float4[] boxes = TrailTreeRules.Boxes(rings);
            Check(TrailTreeRules.Taken(new float2(10f, 50f), rings, boxes) && !TrailTreeRules.Taken(new float2(30f, 50f), rings, boxes) &&
                  !TrailTreeRules.Taken(new float2(10f, 120f), rings, boxes), T, "inside a trail that stands: no tree; beside it: the tree is back");
            Check(!TrailTreeRules.Taken(float2.zero, new float2[][] { null }, TrailTreeRules.Boxes(new float2[][] { null })), T, "a bowl has no ring and takes no tree away");

            const string S = "TB-PR6";
            string tool = CtSrc("TrailStrokeToolSystem.cs"), direct = CtSrc("TrailStrokeToolSystem.Direct.cs"), sys = CtSrc("TrailSystem.cs");
            Check(tool.Split(new[] { "= StrokeShape()" }, StringSplitOptions.None).Length == 3 && tool.Split(new[] { "TrailEditRules.SnapRaw(" }, StringSplitOptions.None).Length == 2, S,
                  "the readout and the release use one shape: the price shown is the price charged");
            Check(tool.Contains("m_OpenSerial = m_Trails.UndoSerial;") && tool.Contains("RequestUndo(source, m_OpenSerial, true)") && sys.Contains("UndoTop <= floor") && direct.Contains("UndoTopByTool > m_OpenSerial"), S,
                  "a right click undoes only what the tool built since it opened");
            Check(CtSrc("TrailSystem.TrackEarth.cs").Contains("step.Ground.Add(new GroundPatch { Rect = plans[k].Rect, Pre = plans[k].Pre, After = plans[k].After })"), S, "the undo of a cat track has its ground");
            Check(sys.Contains("StandTreesUp(step.Felled)") && new[] { "TrailSystem.Edit.cs", "TrailSystem.Joins.cs", "TrailSystem.TrackEarth.cs" }.All(f => CtSrc(f).Contains("source, step)")), S,
                  "the undo of a create, an edit and a join has its trees");
            Check(CtSrc("TrailSystem.Edit.cs").Contains("Take(e, true)") && CtSrc("TrailSystem.Joins.cs").Contains("Take(e, true)"), S, "and its snow");
            Check(direct.Contains("on && HasPending"), S, "strokes that wait for Create are never built by the check");
            GroundTests();
        }

        private static void GroundTests()
        {
            const string G = "TB-PR7";
            TrailShape wide = CtLine(0, 0, 300, 0, 60f), mid = CtLine(0, 0, 300, 0, 18f), thin = CtLine(0, 0, 300, 0, 4f);
            Check(CatTrackModeRules.RoadWidth(wide, false) == GradeParams.MaxTopWidthM && math.abs(CatTrackModeRules.RoadWidth(mid, false) - 18f) < 0.5f &&
                  CatTrackModeRules.RoadWidth(thin, false) == GradeParams.MinTopWidthM, G, "a road keeps the trail's mean width in the road's range");
            Check(CatTrackModeRules.RoadWidth(wide, true) == GradeParams.NarrowMaxTopWidthM && CatTrackModeRules.RoadWidth(thin, true) == GradeParams.MinTopWidthM, G, "dig only is a narrow road");
            const int snow = TrailRules.FlagSnowmaking, lit = TrailRules.FlagLights, both = snow | lit;
            Check(TrailRules.OffRoadBits(both, 0) == 0 && TrailRules.OffRoadBits(both, SkiRunFees.PaidSnowmaking) == snow &&
                  TrailRules.OffRoadBits(both, SkiRunFees.PaidLights) == lit && TrailRules.OffRoadBits(lit, SkiRunFees.PaidSnowmaking) == 0, G,
                  "back from a road: guns and lights stay only when the trail paid for them");
            string src = CtSrc("TrailSystem.Ground.cs"), earth = CtSrc("TrailSystem.TrackEarth.cs");
            int write = src.IndexOf("WriteRoad(e, drawn", StringComparison.Ordinal), pay = src.IndexOf("TryPay(charge", StringComparison.Ordinal);
            Check(write > 0 && src.IndexOf("CanPay(CityMoney, charge)", StringComparison.Ordinal) < write && pay > write &&
                  src.IndexOf("RefuseRoad(e, why, line, source);", StringComparison.Ordinal) < pay, G, "a road that cannot be graded is not paid");
            Check(src.Contains("Take(e, true)") && src.Contains("KeepOwnTrees(e, step.Felled)") && src.Contains("PushUndo(step)") && earth.Contains("WriteRoad("), G,
                  "one undo step with the snow, the trees and the ground");
        }
    }
}
