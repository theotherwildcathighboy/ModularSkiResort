# TrailStrokeToolSystem.Direct: press, pick and build on release

The rules are `TrailPressRules` (pure, TrailBatch TB-PR1 to TB-PR6). `TrailStrokeToolSystem.Direct.cs` is the partial of
`TrailStrokeToolSystem` that asks them.

## Build on release

A released stroke still passes through the pending trail. `UpdateDirect` runs later in the same tool update and calls `CreatePending`, so there
is one path that prices, checks and builds. A cat track waits until its full solve is done (`TrackPieceGrade.Quick` and not `Checking`). It
shows as the pending tint meanwhile, and the full solve starts without the debounce.

- **Refused.** The stroke is dropped at once and the notice at the cursor says why. Nothing was charged. With several strokes only the
  refused one goes. No stroke is tried twice.
- **Price.** The readout and the release use one shape (`StrokeShape`, with both snaps). The first readout is computed on the first frame that has a
  shape. So a price stands at the cursor before the button comes up. A cat track is charged for its graded center line, whose plan area
  can differ a little from the drawn one.
- **Cancel.** Esc or a right click while the button is down drops the stroke.
- **Close.** A tool change, a mode change or a close with a cat track still in its solve calls `BuildReleasedNow`. The stroke was let go, so it is
  built, or the notice says why not. A stroke whose button is still down is dropped.
- **Off.** The dock's check "Build on release" (`BuildOnRelease`, on at start, kept for the session) brings back the pending trail with Create and Cancel.
  Then several strokes make one trail. The check cannot go on while strokes wait, because that click would build and charge them all.
- **What is lost with it on.** Strokes join only by drawing on from the end of a built trail (a chain, two trails). The loose ends a new trail pulls to itself are
  not shown before the build. One undo takes the trail and its joins back.

## Pick

A press and release on one spot (6 pixels, 0.3 s) is a click. It picks the trail under it. A hub row's Edit picks too (`PickTrail`). Only
the picked trail shows handles. All other trails react to the cursor with their name and rating only, so a stroke can start on or beside any of them.

- The dock shows the bar of the picked trail in place of the Mode chips: Split, Cut, Add point, Trees and Delete. The first three wait for one press on the
  trail (`TrailOp`). The old gestures (Shift, Alt) stay as short ways on the picked trail. On another trail they pick it.
- A click on the ground lets go. With nothing picked it says that a trail needs a length.
- Split at any place sets a control node there first (`TrailSystem.RequestSplitAt`).
- A new trail is not picked. The next stroke would else start on its handles.

## Right click and Esc

A right click takes one step back. The order is the stroke or drag in hand, the waiting act, a pending step, and a built step. The built step
must be younger than the opening of the tool. An older trail
is never touched. `TrailSystem` counts its steps (`UndoSerial`), and `RequestUndo` takes the serial at the opening as its floor. Ctrl+Z has no floor.

The Cancel action of `ToolBaseSystem` is on only while there is something to drop, and until Esc is up again. So Esc drops that first, and the next Esc
closes the tool. The same action carries the right button. Whether a camera drag with the right button works while it is on is not proven in the game.

## What an undo gives back

- The money, the points, the name, the signs and the snow of the trail. The snapshot of an edit and a join holds the snow (`Take(e, true)`).
- The trees the step felled (EngineNotes/TrailSystem.Trees.md).
- The ground of a cat track (EngineNotes/TrailSystem.TrackEarth.md).
