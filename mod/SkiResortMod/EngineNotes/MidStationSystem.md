# MidStationSystem and MidStationSnapSystem: a gondola with a mid station

Engine citations are the 1.7.0f1 decompile. The rules are `MidStationRules`. LiftBatch MS-1 to MS-10 tests them (`LIFTBATCH_ONLY=mid`).

## The pair

A mid station is the top station of a lower gondola and the base station of an upper gondola, front to front. They stay two lifts: two base
stations, two lines, two services, two bills. Of the pair only the player's choice for the summer is saved. `MidStationSystem` finds the pairs again from the places of the
stations, at each census build and every 32 frames.

| | Limit |
|---|---|
| gap between the lot fronts | -1 to 4 m |
| offset across the line | 2 m |
| turn away from straight | 5 degrees |
| step in height | 1.5 m |

A snapped pair has a gap of 5 cm and no offset, turn or step. The limits are for stations that a player set by hand. Those are never moved. A
station is in one pair at most. Of two candidates it takes the nearer one.

So these cases need no code of their own:

- One half is deleted or moved. The other one is a normal gondola.
- One half is closed or held by a storm. It stops alone.

## The snap

The object tool snaps to roads, nets and shorelines, not to another building's front. `MidStationSnapSystem` runs at PostTool and rewrites the
tool's definitions of this frame, as `StationJoinSystem` does for the stub. The order is load-bearing: MidStationSnap, StationJoin,
`CourseSplitSystem`.

- The station's own definition has no `OwnerDefinition` (`ObjectToolBaseSystem.UpdateObject` :1117). It gets the mate's place.
- Its nets and surfaces have one (`CreateSubNet` :1597, `UpdateSubAreas` :2012). They are carried along as a rigid body.
- A net that does not hang on the mesh keeps its height over the ground. The game took that height from the ground at the old place.
- The old stub of a moved station has a delete definition without an owner. It stays as it is.
- The tool makes definitions only when something changed. In between the preview stands, and so does the answer (`Snapped`).

The preview, the validation and the building read the definitions. So the check for overlaps runs at the snapped place, and the game builds what
it shows. The tool's own point stays at the cursor.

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

The two lifts stay two loops. A guest changes in the line, never in a cabin.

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

## Developer test: cabins that run through

`ChairPinSystem.Seam.cs` and `MidSeamRules`. The switch is off in every release and after every load. Only the test bridge sets it (op `midseam`).

- The turn at the lower top and the turn at the upper base become two straight runs to the seam between the stations.
- A cabin jumps at the seam from its way up to its way down. In the same frame a cabin of the other loop jumps the other way.
- Both loops get the same seconds between cabins. Each speed changes by at most 10 %, else the cabins turn as before.
- While one of the two lifts stands, the cabins of both turn as before. The change moves every cabin of the two lifts once.
- Guests still get off and on at the stations.
