# StationJoinSystem: a station on steep ground joins the end of a line

Engine citations are the 1.7.0f1 decompile. The rule is `StationJoinRules`, pure, tested by LiftBatch SJ-1 to SJ-7.
`tests/LiftBatch/StationJoinTable.cs` states the result for every station, angle, slope, side and drawn direction. A change of a rule changes a cell there.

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

`StationJoinSystem` joins the two by name (next sections). `CoursePosFlags.DisableMerge` on both ends of the stub's course turns off the game's own
search for nets to join (`CourseSplitSystem` :252). The game sets the same flags for the nets of buildings that grow. Every course of a station's
stub gets them, joined or not. No height band plays a part.

The limit is a slope of 65 % between the line's end and the station's front (`MaxSlope`).

| Lift | Most over or under the end |
|---|---|
| fixed grip, tram | 15.6 m |
| detachable, gondola | 20.8 m |
| T-bar | 10.4 m |

The top of a T-bar stands on a short level pad (`StationAlign.LevelPlane`). On even slopes of 10 to 28 % it is 0.2 to 1 m over the line's end.

## No join past the reach

The game's own join reached 8 to 11 m, more for the gondola and the tram. Seen in game: a T-bar top moved 14 m away had a green preview. After the
click its stub ran from its tip back to the old line end, and that end had no station as its owner. The icons said that both need a lift line. After
the station and the line were deleted, the end stayed as a node without a span. Its tower blocked the next line.

With the flags a station out of reach stands free, and the old line end gets its tower back. When that tower stands in the station's lot, the
preview is red.

Older versions could save such a node. `SkiStubCleanupSystem` deletes a lift net node without an owner, on which no net ends, once after each load.

- A net that only passes the node does not hold it. The game lists such a net in `ConnectedEdge` too, as a connection on its middle.
- A map maker can place a lone tower in the Editor. `NativeSystem` gives everything of the map the tag `Native` in a new game, and the
  sweep leaves out what has it.
- The stub for low voltage is not swept, because no lift line stands on it.

## No power past the reach

The game can also tie a net's end to another net that it does not join (`GenerateEdgesSystem.FindNodeConnections` :1841-1912). Power passes there
(`ElectricityEdgeGraphSystem.CreateEdgeMiddleNodeConnections` :86-99). A stub and a line's end would be near enough up to 11 m, 15.5 m for the tram.
A station that left its line does not get such a tie, in either direction:

- The end needs `LocalConnect`. When its stub goes, the end becomes a node of the line's net (`FindNodePrefab` :1691). That net is no marker, so it
  has no `KeepOpen`, and the end loses `LocalConnect` (`GenerateNodesSystem` :1528-1540). `ApplyNetSystem` (:402) takes it from the standing node.
- The stub's own nodes keep `LocalConnect`. But they belong to a building with a front access only. `ReferencesSystem.ValidateConnection` refuses
  a tie that leaves such a building at its back, and the stub does.

One case was left. A line drawn as new can end 8 to 11 m in front of a standing stub, past the snap, and point at it. That end got the tie, and the
station stood there without a line. So `LiftLineToolSystem.SetTypeLayers` sets `LocalConnectData.m_Layers` of the lift line prefabs to none.
`FindNodeConnections` (:1861) then skips the ends of lift lines. The two stubs of a station keep their layers. Read in the decompile, not seen in game.

## After the join

The merged node keeps the height of the line's end. So the 3 m stub edge climbs or falls by the whole rise. The rope does
not follow it: the game hangs the line's rope on the station's own anchors (`LaneSystem.FindAnchor`, by prefab, not by distance). No system of ours
takes a rope or rider height from that node. They read the station's transform, the rope lanes, or the node's place on the map.

## A stub that carries an old offset

A move does not keep the stub. The game marks the old one `Delete` (`CreationDefinition.m_Original`) and makes a new course with the marker
prefab and no original (`ObjectToolBaseSystem.cs:1835-1859, 1921-2000`, then `CreateSubNet` :1597). It takes the old node heights relative to the
station. A top that had joined 17.8 m over an end then came with its outer node 17.8 m too low, also on level ground.

- `StationJoinSystem` puts both ends of every marker course of a station to their places in the prefab, at the station's height. It does so near a
  loose end or not. All station prefabs have their stub rows at y 0 (LiftBatch EI-48). The net is `StrictNodes` and `StraightEdges`, so the game makes the curve from these two points.
- While a station moves, its old stub still hangs on the line's end. That edge does not count for "loose end", because the game deletes it.
- A station that lost its line keeps the offset until a new line starts there. `GenerateNodesSystem` takes a standing node's own height, not the
  height of the course. So `LiftLineToolSystem.LevelStub` puts the standing stub back to its place when the station is picked. It does so only when
  nothing else hangs on the stub's nodes.

## The tip on the line's end

The object tool of the game snaps either node of the stub onto the line's end. With the INNER node there, the game joins that node, and the tip stands
free 3 m further along the line. See "Only the tip snaps". With the TIP there, the game joined the inner node too, and left the tip as a node of its own at the same place. The
stub had no length, and the game said "Invalid shape".

`CourseSplitSystem.CheckNodeGeometry` (:587) lets the end reach back along the stub. The reach is half the width of the line's net: 3 m, 4.1 m (gondola) or
7.5 m (tram). It measures from 99 % of the stub, along the ground. The stub is 3 m long, so the reach covers all of it. `MergePositions`
then gives the end to the start of the course, which comes first. The tip gets nothing, because the game never merges the two ends of a course. On a slope over about 14 % the stub is just
long enough for the narrow lines. There the tip joins. The gondola and the tram fail on every slope. The height bands play no part in it.

`StationJoinSystem.Join` writes the line's end into the tip's `CoursePos.m_Entity` and sets `DisableMerge` on both ends. Then
`CourseSplitSystem` finds no overlaps for this course (:252) and passes it on. The inner node of a snapped station keeps its own place.

## Only the tip snaps

A station that joined by its inner node was wrong, also when the game accepted it. The station stood 3 m into the line. Its stub lay on top of the
line's first span, with a free node past the end. The game accepted a T-bar base at one place and refused it 0.5 m away.

The snap comes from `SubNet.m_Snapping` of the station's prefab entity: one flag per end of a net row. `ObjectInitializeSystem` (:125-140) sets it for
every free end. `ObjectToolSystem.SnapJob` (:1107-1135) reads it, and also turns the station by the row's direction. At the inner node that direction
is wrong: the station turns away from the line. `StationSnapSystem` clears the flag of the inner node on the prefab of the station on the tool.
`SubNet` of a prefab is not saved, and the game makes it anew at each start.

The snapped station now stands 3 m farther from the line than with the inner node. On a slope of 43 % its height differs by 1.3 m from before.

A station can also stand near an end without a snap: with the snap option off, or while it moves. The game never snaps a moved station to its own
line (`m_IgnoreOwner`, :586). So a loose end joins by name within 3.5 m of the tip along the station's axis and 1 m to the side (`Reaches`). The building stays where the
player holds it.
The tip goes to the end, and the inner node goes behind it (`JoinedInner`). The stub then runs from 3 to 6.5 m and never lies on the line.
The end must stay the stub node nearest to the tip's own place, because `PickStubNode` picks the nearest one once the line is gone.

The line's end itself does not move, so the reach counts from there and not from the last move. Past it the
station leaves the line. A station from an older save can hold an end that lies farther ahead. That end still joins while the move does not put
it farther ahead (`Reaches`, `heldAheadM`). The inner node then stays 3 m behind the tip, as in the standing stub.

A move in a version before 1.2 also took the owner away from the end (see "A small move along the line"). The stub still has its owner. So the
station that holds an end is read from the stub that ends there (`HolderOf`), and a small move gives the end its owner back. An end more than 1 m
to the side or behind the tip leaves the station when the station moves.

The inner node of an old stub can be nearer to the tip than the line's end. And an end without an owner is not in the station's `SubNet` list.
The lift tool then took such a station for free. `PickStubNode` takes a node with a line first. The
end itself is no loose end for the lift tool while a stub ends there (`IsLooseEnd`). `StationMoveNodeSystem` keeps the owner only within the same reach.

## Only a loose end snaps

`SnapJob` takes every net node in a box of 16 m each way around the tip (`NetIterator` :566-715). It asks only for a shared layer. A new
station near a line could snap to a tower inside the line. It could also snap to an end that has its station, or to a power line. A move was worse. The tool leaves out
the nodes of the station that moves, so the next tower of its own line was the nearest one. Seen in game: a T-bar top moved by 1 m stood 12 m down
the line. Its tip was on the first tower.

`StationSnapSystem` runs before `ObjectToolSystem` in ToolUpdate. It scores the nodes as the tool does, with the same cursor hit, the same turn and
`ToolUtils.CalculateSnapPriority`. The tip's flag stays on only when the winner is a loose end of the station's lift type, or when there is no
node. Otherwise the flag goes off, and the station stands at the cursor.

- The nodes of the moved station count here, although the tool leaves them out. So near its own line end the station moves freely, and the join by
  name takes the end within its reach. It can still snap to the loose end of another line when that one is nearer.
- The turn comes from the tool's last control point (`GetControlPoints`). `SnapJob` writes the snapped turn back to the tool (:1361-1366).
- The flag has the right value in the same frame. The tool snaps again only when the cursor moves, so a late value would stay on the screen.
- The station placer (`StationPlaceToolSystem`) has no snap job.

Old stations that joined by the inner node keep their join. A move puts their stub right.

## The first tower

The game's edge search around the free stub node also renews the first two spans of the line (`GenerateNodesSystem.cs:347-433`). So
`NodeReductionSystem` can merge them into one, and the first tower goes. Two conditions: the spans bend less than 1.8 degrees, and together they
are not longer than the longest span of the type. This does not depend on the stub node that joins. Seen in
game with a T-bar base: spans of 12.5 and 10 m became one, and 8 line towers became 7.

`LiftTowerKeepSystem` adds `Game.Net.Fixed` (index 0) to the preview nodes of standing lift line towers, before `NodeReductionSystem` runs. Its
query leaves out nodes with `Fixed` (:1001). Only our own line prefabs count (`LiftLineTypes`). Roads, power lines and pipes merge as before.

- Nothing is saved. `ApplyNetSystem` copies named components to the standing node, and `Fixed` is not one of them (:397-418). A node with
  `TempFlags.Replace` would become the standing node with all its components, so it gets no mark.
- Other readers use `Fixed` of the edge, or of the standing net. The preview edges get none.
- The lift tool does not count on the merge. It deletes towers with a `Delete` definition per span and builds the gap from fresh nodes. The loose
  end of the old line keeps its tower, as the plan shows it. Before, the game could merge that one away too.
- `LiftRespaceSystem` makes no net definitions, so it has no preview nodes.

Read in the decompile, not yet seen in game.

## A small move along the line

A station moved a few meters can join the same end again. The game said "Overlapping items". Two causes, both in `GenerateNodesSystem`:

- The old stub is deleted by a definition without a prefab. The end node gets one entry from it and one from the new stub, and the last one
  counts (`CollectUpdatesJob` :1069). When that is the old stub, the end becomes a plain line end with its tower, in the station's lot.
- The end node belongs to the station that moves. So the game takes the owner from the preview node (:1370-1378). Then the validation tests
  the line's end against the building of its own station. The apply would also take the standing node out of the station.

`StationJoinSystem.NameOldStub` writes the stub's prefab into that delete definition. It does so only when the new stub joins the end that the
old one holds. A station that leaves its line must not get this. The end would keep the stub's prefab and stand without a tower.

`StationMoveNodeSystem` gives the preview node the preview station as its owner, right after `FindOwnersSystem2` in Modification2B. That is the state
of a first placement. `ApplyNetSystem` (:143-176) then maps the owner back to the standing station, so the node and the station's `SubNet` list stay as
they are. An old stub, a deleted station or an end out of `Reaches` gives nothing. The preview node is made anew in each preview pass, because the game looks for the old one
without an owner. Read in the decompile, not yet seen in game.

## What stays

- A station on a slope over 65 % does not join.
