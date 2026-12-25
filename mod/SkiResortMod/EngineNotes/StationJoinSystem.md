# StationJoinSystem: a station on steep ground joins the end of a line

Engine citations are the 1.7.0f1 decompile. The rule is `StationJoinRules`, pure, tested by LiftBatch SJ-1 to SJ-5.

## What went wrong

A station carries a short net of its own, the stub (`SkiLiftMarker`). When the station is placed at the end of a line, the game must merge the
stub's node with the line's end node. `CourseSplitSystem.MergePositions` (:2325-2356) does that only when `IsUnder` and `IsOver` (:2160-2229)
are both false, so only when the two height bands touch.

| Band | From |
|---|---|
| stub | the station's height + `NetGeometryData.m_DefaultHeightRange` of the stub's net prefab (6 to 20 m) |
| line | the end node's height + `NetCompositionData.m_HeightRange` of the end node's composition |

The stub belongs to a building. So the game does not move it to make them meet.

The game puts a station at the height of the ground under its front edge (`ObjectToolSystem.CalculateHeight`). A top station faces uphill.
So on a slope it stands over the line's end. The rise is 32 m x slope for a detachable and 24 m x slope for a fixed grip. The line's band ends 8.5 to 11.5 m
over its node, and the stub's band starts at 6 m. A rise of 2.5 m (fixed grip), 3.5 m (detachable) or 5.5 m (gondola) was enough to part them.

A base station faces downhill and stands under the line's end by the same measures. The stub's band ends at 20 m, and the line's band starts at
11.75 m (tram) or about 4 m (the others). So a tram base parted from the line on a slope over 34 %, a detachable or gondola base over 50 %.

Without the merge the preview keeps the line's end node with its tower. The tower stands in the station's lot, and the validation says
"Overlapping items".

## The fix

The stub's band is wider while `CourseSplitSystem` reads it. Its lower limit is "top of the line's band minus the rise minus 3.5 m".
Its upper limit is "bottom of the line's band minus the rise plus 3.5 m". The rise is negative for a station under the line's end. The band never gets narrower
than the prefab's own 6 to 20 m, and only one of its two limits moves.

| Lift | Most over or under the end (slope 65 %) | Lowest limit | Highest limit |
|---|---|---|---|
| fixed grip | 15.6 m | -10.6 m | 23.1 m |
| detachable | 20.8 m | -14.8 m | 28.1 m |
| gondola | 20.8 m | -12.8 m | 28.3 m |
| tram | 15.6 m | 6 m (unchanged) | 30.85 m |

Past that rise nothing changes, and the game refuses as before.

## Why it is changed for one frame only

- `NetGeometryData` is a serializable component of a prefab entity. A value that stands between frames could get into a save.
- A wider band also joins other nets that the stub passes over: another line, a high-voltage line. So the band is widened only when the stub
  lies on a loose end of a line of the station's own lift type. "On" means within 1 m of either node of the stub, with the line ahead of it.
- The prefab file keeps its band: the game cuts the ground to the lower limit plus the piece's height offset.

Order in PostTool: `StationJoinSystem`, `CourseSplitSystem`, `StationJoinRestoreSystem`. `EntityManager.SetComponentData` waits for the jobs that
read the component, so the game's split jobs are done before the value goes back. That wait happens only in frames in which the band was widened.
A load, the start of a load, a stop and the end of the system also put it back.

## After the join

The merged node keeps the height of the line's end. So the 3 m stub edge climbs or falls by the whole rise. The rope does
not follow it: the game hangs the line's rope on the station's own anchors (`LaneSystem.FindAnchor`, by prefab, not by distance). No system of ours
takes a rope or rider height from that node. They read the station's transform, the rope lanes, or the node's place on the map.

## What stays

- A station on a slope over 65 % does not join.
- While the band is widened, another line that crosses the same 3 m of stub can still join it. The same is true for a high-voltage line.
- A station that is moved keeps its stub (`CreationDefinition.m_Original`), so it is not looked at.
