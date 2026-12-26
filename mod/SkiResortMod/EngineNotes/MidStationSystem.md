# MidStationSystem and MidStationSnapSystem: a gondola with a mid station

Engine citations are the 1.7.0f1 decompile. The rules are `MidStationRules`. LiftBatch MS-1 to MS-17 tests them (`LIFTBATCH_ONLY=mid`).

## The pair

A mid station is the top station of a lower gondola and the base station of an upper gondola, front to front. They stay two lifts: two base
stations, two lines, two services, two bills. Only two answers of the pair are saved, on the lower base station. One is the player's choice for the summer. The other one is whether its cabins may run through. `MidStationSystem` finds the pairs again from the places of the
stations, at each census build and every 32 frames.

| | Limit |
|---|---|
| gap between the lot fronts | -1 to 4 m |
| offset across the line | 2 m |
| turn away from straight | 5 degrees |
| step in height | 1.5 m |

A snapped pair has a gap of 5 cm and no offset, turn or step. The limits are for stations that a player set by hand. Those are never moved. A
station is in one pair at most. Of two candidates it takes the nearer one.

## At an angle

The upper lift goes straight on, or leaves 30 degrees to the left or right as seen riding up (`MidBend`). `Pair.Bend` is read from the places
at each search, never saved.

- Both fronts turn around one point, 12.10 m beside the center line (`PivotSideM`). It lies 10 cm outside the corners of the two lots. So the inner corners are
  5 cm apart, as at a straight pair. Both lanes run in arcs around it (radius 9.1 and 15.1 m). The station centers are 37.2 m apart.
- `MatePose` turns the held station around that point. A base looks down its hill and a top looks up, so the side changes its sign with the role. Left stays left,
  whichever half stands. The standing half never moves.
- The limits are tighter than those of a straight pair: 1.5 m off the exact place, 5 degrees, 1.5 m in height.

**The choice.** The hub's row sets `MidStationSnapSystem.Bend`. So does the game's own turn of the held station: every 30 degrees while it is snapped is one step
(Straight, Right, Left). One right click of the game is 45 degrees and one step. A half that is moved starts with the angle it has. The choice goes back
to Straight when no gondola station is on the tool. The hub hides the row while a loose line end is in reach: the station joins that end, and an angle
would do nothing (`OffersAngle`). At an angle the straight place is in reach of the cursor too, so a step does not end the snap.

**The piece between the halves** (`MidStationSystem.Bend.cs`) is the prefab `SkiGondolaMidBend`: one live prop per pair at an angle, never saved. It stands only when
the halves are within 0.5 m, 2 degrees and 0.25 m in height of the exact place. Its origin is on the center line in the middle of the turn. Its +z looks away from the
turning point. It carries the game's `Lot`, and its prefab gets `BuildingTerraformData` by code. Without that the game levels nothing under an object that is no
building (`BuildingUtils.CalculateLotInfo`).

Its color and its snow follow the upper base station. A color that the player gave the station is copied at the next pass (`CustomMeshColor`). The mod adds the
game's `Surface` to the piece, and `SkiRoofSnowSystem` copies the station's values after each of its passes. Its lamps are purpose 34: the stations' 72
(`BuildingActive`) stays dark on an object that is no building (`ObjectInterpolateSystem.AnimateStaticLight`).

The piece needs its lot: on a hill, the ground between the two halves stands above the floor. Every job of the game that takes a `Lot` was read
for a prop that is no building. They ask for building data first and go on without it. The one that levels has a way for plain objects
(`TerrainSystem.cs:897`, pillars use it).

The ground under it. The first two rows were measured in the game on a hill, before and after. The last one is from the decompile:

| What happens | The ground |
|---|---|
| one half is deleted or moved | the prop goes, `TerrainSystem` draws the area again without the lot, the ground is exactly as before |
| a save is loaded | the prop is made again in the first pass, on exactly the same ground |
| a save is loaded without the mod | the raw hill. The saved heightmap never holds a lot (`TerrainSystem.Serialize`), and the prop is not saved |

## What needs no code

These cases need no code of their own:

- One half is deleted or moved. The other one is a normal gondola.
- One half is closed or held by a storm. It stops alone.

## The snap

The object tool snaps to roads, nets and shorelines, not to another building's front. `MidStationSnapSystem` runs at PostTool and rewrites the
tool's definitions of this frame, as `StationJoinSystem` does for the stub. The order is load-bearing: MidStationSnap, StationJoin,
`CourseSplitSystem`.

- The station's own definition has no `OwnerDefinition` (`ObjectToolBaseSystem.UpdateObject` :1117). It gets the mate's place.
- Its nets and surfaces have one (`CreateSubNet` :1597, `UpdateSubAreas` :2012). They are carried along as a rigid body.
- **The owner's place must be equal to the last bit.** `FindOwnersSystem.cs:83` finds the owner of a part by `Equals` on position and rotation.
  A place that is off by a rounding leaves the part without an owner. The preview hides that. When it is built, `SubNetReferencesSystem.cs:64` reads
  the net list of no entity, and the game crashes (0xC0000005). So `MidStationRules.Carry` returns the station's new place itself for its old one.
- A net that does not hang on the mesh keeps its height over the ground. The game took that height from the ground at the old place.
- The old stub of a moved station has a delete definition without an owner. It stays as it is.
- The tool makes definitions only when something changed. In between the preview stands, and so does the answer (`Snapped`).

The preview, the validation and the building read the definitions. So the check for overlaps runs at the snapped place, and the game builds what
it shows. A choice in the hub makes the tool build its preview again (`Choose`), so a click with the mouse at rest builds the new angle too. The tool's own point stays at the cursor.

The mate takes the partner's height. The game puts a station at the ground under its front edge, and the two fronts share that edge.

There is no snap in these cases:

- The snap button for existing geometry is off.
- A loose end of a gondola line is in reach. The line wins.
- The front is taken.
- The front belongs to the other end of the moved station's own lift.

## The ground

Chair and gondola stations cut a level pad and never fill. An upper base cuts its lot and 12 m past it on the line side. On a steep hill that
leaves a bank that no rope can clear. `MidStationRules.BaseFits` plans a test line of 260 m up the station's axis with the lift tool's own planner. A
span in the first 90 m that is too low or too steep refuses the place. `StationFacingRefusalSystem` marks the preview red. The tooltip says why. On an even hill the limit is about 50 %. An upper base off the snap is not judged, like any other base station.

## The guests

The two lifts stay two loops. While the cabins run through (below), a guest who goes on keeps the seat. Else it changes in the line, by this table.
The same rules decide who goes on in both cases.

| Who | Where | Goes to | Code |
|---|---|---|---|
| skier going up, season open | off at the lower top | the upper line, as any top transfer | `SkiCarrierSystem.GatherTransfers` |
| sightseer going up, season closed | off at the lower top | the upper line, on foot | `SkiRiderSystem.RideOnUp` |
| rider coming down, on the way home or season closed | off at the upper base | the lower lift's top line | `OffAtBase`, `RideOnDown` |
| skier in the upper line whose day ends | upper base | the same | `StartLeaving` |
| skier whose run ends there at the end of its day | upper base | the same | `TakeIntoLineWalkHome` |
| skier in the upper line, upper lift closed, sent to the lower lift | upper base | the same, for another ride | `ToLowerBase` |

- A guest whose lodge is nearer to the mid station than to the valley goes home from there (`MidStationRules.GoesOnDown`).
- When the lower lift takes nobody down (storm, no power, ruin), the hidden way home stands in, as at every top.
- A family keeps the hidden way, up and down. That is the rule of the ride down.

**In 1.2 this is off** (`MidStationRules.SummerRides` = false). Every gondola stands in summer, and the hub shows no choice. Each new pair
is saved as closed in summer. The rest of this part describes the way with the switch on.

Off-season both halves run like a tram (`LiftCharge.Sights`) while the pair is open in summer and both lifts are complete and open
(`MidStationRules.RunsInSummer`). A lodge near the lift's own base station sends the sightseers, or the lower lift brings them. The lift is then
not closed, bills in full, and no closed trail blocks its top (`SkiRiderSystem.RunsForSights`). Any other gondola stands still in summer.

- **The choice** is `SkiSetting.SummerOpen` on the lower base station. A pair without the row gets it at the next pass. A pair that
  appeared in play gets 1. A pair that the first pass after a load finds gets 0: its save is from before the choice. The hub writes it with `setLiftSummer`.
- **The season turns.** The graph keeps the flag per lift (`m_GraphLiftShuttle`). `SkiCarrierSystem.SyncSights` compares it when the charge's snapshot
  or a pair changes (`SightsRevision`), else every 64 frames, and owes the open pass. So the top opens right after the snapshot.
- **After a load** the season is not known at once. Until then a pair that is open in summer counts as carrying sightseers. Else the graph would
  block its top, and the line of a saved summer day would leave.
- **The fare** is asked at the sale (`SkiLiftChargeSystem.TakesSightseers`): no ride is sold while nobody can board.

## The power

An upper base gets its power from the lower lift. That is one `ElectricityFlowEdge` in the electricity graph. It goes from the lower base's node
to a node of the upper base's low-voltage stub. It stands as long as the pair stands and the lower base has a supply: a wire, a road or a feed of its own.
A power line of the upper base's own does not end it. So a dead line, or one that only leads on to a consumer, cuts nothing.

No power counts twice. `ElectricityFlowJob` solves one flow over the whole graph, and a building draws through its one consumer edge
(`ElectricityBuildingConnection.m_ConsumerEdge`, read by `DispatchElectricitySystem`). Production and trade are read from their own edges. A second
way into the stub adds a path, not a demand.

A fed base counts as wired (`StationLvStubProbe`), so it has valves, and the game leaves it out of its road's demand. So that it does not lose a
road of its own, that road gets a second feed into the stub.

| | |
|---|---|
| from | a node of the lower base's stub while a wire or a feed ends there, else the node of its road |
| capacity | that of the stub's net |
| direction | forward only, so a power line at the upper base never feeds the valley through it |
| saved | by the game, as its own type. The mod knows its feeds after a load by the direction: the game's own edges into this node run both ways |
| gone with a node | `ElectricityGraphUtils.DeleteFlowNode` (`ElectricityGraphDeleteSystem`, Modification1) |
| gone by us | `Deleted` at Modification4B. `ElectricityGraphReferencesSystem` (ModificationEnd) takes it out of both nodes |

The stub has two nodes, and the game may list them in another order after a load. So every pass reads the feeds into all of them, keeps the right
ones and deletes doubles.

A chain of mid stations is fed from below, lift by lift. No power at the lower base means no power at the upper one, unless it has its own. The hub
then says that the lower lift feeds it (`LiftPowerCause.LowerLift`). `MidStationSystem.IsFed` says whether a base is fed: `StationLvStubProbe` counts it
as a wire. So the game's "not connected" icon goes and the ring is green. Before the first pass of a load it reads the saved feed. A change tags
the station `Updated`, so `PowerBridgeSystem` reads its supply again.

## Cabins that run through

`LiftLoopSeam` and `MidSeamRules` (no entities, MoverBench B-10 drives them), `ChairPinSystem.Seam.cs` (stations, holds, clock),
`SkiRiderSystem.Through.cs` (guests).

The two loops stay two loops. The seam is the plane between the two fronts. While it is open, a cabin of the lower loop jumps there from its way up to
its way down. In the same frame a cabin of the upper loop jumps the other way round. The eye sees two cabins that drive on.

- **Same beat.** Both loops get the same seconds between cabins. Each speed is at most 15 % off the type's, else the cabins turn. The speed is in
  `Loop.m_SpeedMps`. `m_NominalMps` is the speed without the short catch-up. Ride time and capacity in the hub, the lines and the sounds read it.
- **At an angle** the seam is the plane in the middle of the turn. Each loop runs straight to the front of its station and then half of the curve
  (`LiftLoopSeam.Bent`, a `Bezier4x3` per half). The curve is no arc segment: the wheels and the T-bars look for those. The way behind the wheel is longer, so
  `LiftLoopSampler.ArcAngle` has a second, flatter form from `FlatArcEase` on. A cabin keeps at least 5 % of its speed there.
- **One length.** A loop has two forms of the turn: around the wheel, and straight to the seam and back. Both have the same length. So a change
  of form moves no cabin outside the turn. Around the wheel the way is stretched (`ArcEase`): the cabins are slower there.
- **States.** Turning, Syncing (the upper loop runs 12 % faster or slower until both are in step), InStep, Open. The form changes only while no cabin of
  either loop is in the turn. After a load a pair starts in step.
- **Stops.** Two lifts that stop together (no power below) stop in one frame, keep the seam and start in one frame. When one has to stop alone,
  it runs on for a few seconds until the turn is clear, the seam closes, and then it stops. A station that is gone closes the seam at once.
- **A build** keeps every cabin and the state when nothing moved both loops. Else the cabins turn first and get in step again.
- **Three gondolas in a row.** A loop has room for one seam. The pair with the lowest lower base station gets it (`MidSeamRules.Order`), so a load changes nothing.

**Order in a frame.** The hold poll, `SeamStep`, the move pass. `SeamStep` swaps the guests (`CrossSeam`) and the number plates in the same
frame in which the cabins jump.

**Guests.** A guest decides at the station, where it would change: 14 m before the station's origin. The seam is 16 m in front of it. One who goes on is
marked `Through` and changes the cabin at the seam: same seat, or a free one when somebody has it. Everybody else gets off as at any station, and
the line boards the free seats. A seam that closes takes the mark away, and the guest gets off in the next pass. So does each pass that finds no open seam ahead of the cabin
(`DropMissedSeams`). A cabin that stood for long just behind the seam keeps its guests past the upper base (`ComesOverSeam`). After a load a guest in a
cabin gets off at the next station, as in any lift.

**What counts.** One boarding is one ride, counted at the lift where the guest got on. The second lift adds its height, and it counts in what that lift carried
(`SkiDayLift.Carried`, a lift's `SkiSeasonMonth.m_Rides`): "busiest lift" and "months without a rider" read that. The fare is paid at the
lodge on arrival, not at a lift, so nobody pays twice.

**Saves.** `SkiSetting.RideThrough` = 0 on the lower base station: the cabins turn. The first pass after a load writes it for a pair without a summer choice.
That pair is from a save from before mid stations. A pair that forms in play clears it. So two gondolas that stood together before look as they did, until one of
the two stations is built again.

**Errors.** `CrossSeam` and `SeamClosed` run inside the mover's pass. They never throw: an error stops the guests (`StopCustody`), not the lifts.
RideBatch tests the guests' side.

The test bridge's op `midseam` reads all this. Its `off` makes the cabins turn until the next load.
