# SnowShedSystem: what closes a snow shed

Engine citations are the 1.7.0f1 decompile. The rule is `SnowShedRules.EndAt`, pure, tested by ResortBatch SH-3, SH-4 and SH-11.

## Two pieces

| Piece | Drawn where | Uphill side |
|---|---|---|
| ground piece | everywhere else | earth wedge, 2 m into the ground |
| deck piece | both sides 4 m or more above the terrain | vertical wall and a concrete trough under the road |

The net section chooses the piece per edge (`NetCompositionHelpers.GetElevationFlags`). A node counts as high only when both its sides are.
So at a joint of the two pieces the node itself is lower than 4 m on at least one side.

Our nets have no merge layers. The game then ends every edge at every node by itself and joins nothing (`GeometrySystem`, `m_MergeLayers ==
Layer.None`). The two pieces may differ in width, and each keeps its own at a joint.

The system reads the piece from the edge's composition (`NetCompositionPiece`), never from the height. A pack without the deck piece or
without the deck portals keeps the ground portals everywhere.

## What stands at an end

| End or joint | Portal |
|---|---|
| ground end, tunnel mouth, one high side only | ground portal |
| deck end, also a shed that starts in the middle of a bridge | deck portal |
| ground piece to deck piece | both, back to back |
| deck to deck, same width, wall on the same side | none |
| deck to deck, other width or other wall side | a deck portal on each |
| three or more edges | none |

At a joint the wing wall of the ground portal holds the end of the earth wedge. It reaches 0.8 to 1.1 m into the deck piece. Its top is made to
stand 0.3 m over the roof, which is right at an open end and wrong inside the next shed. So `SnowShedLineRules.JointPose` tilts the portal
about the valley beam by 1 to 2 degrees until the wing's top lies 2 cm under the next roof. It also moves the portal toward the wall by about
0.2 m, so the wing's road face lies inside the next shed's wall. At a bend the portal stands on the plane that halves the bend. The deck portal
keeps its direction and goes down by at most 0.1 m. ResortBatch SH-14 measures the wing against the next shed.

## The height of a new shed

The net tool gives a point "terrain plus the height of the tool". A shed node that snaps to a road's node takes the road's height. Between two
road nodes it snaps in plan only. `CourseSplitSystem` then cuts the drawing into one course per edge.

`SnowShedCourseSystem` rewrites these courses after `ToolReadyBarrier` at PostTool. The preview and the built shed both come from them.

- **Host:** a road, track or path that runs along the shed (under 35 degrees) and lies under its line. Tunnels do not count.
- **Several levels:** the one nearest to the height the player set. A road that crosses under the shed does not count.
- **Whole edge:** the curve goes through the host's height at one and two thirds. An edge that would still leave the host by more than 15 cm is
  cut at the host's node. When that node is closer than 8 m to the end, the cut is 8 m from the end.
- **Unchanged:** a shed with no host, and the height of a standing node. An edge between two standing nodes follows the host in one piece.
- **Same node, same bits:** `GenerateNodesSystem` joins two courses only at an equal position. The height of a node is found once per place.
- **From a standing node:** the game stores no elevation under 4 m. A course that starts at such a node gets the height of the terrain there
  (`FreeHeight`, `CourseSplitSystem.InitializeCoursePos`). `GenerateEdgesSystem` then puts the node's own height into the first point only,
  and the rest of the curve bulges. So the pass reads the place of the standing node, or of the edge that is split, before it fits the curve.
- **Elevation:** computed again as `CourseSplitSystem.CalculateElevation` does. It chooses the ground or the deck piece.
- **Terrain changes:** the shed net has `FlattenTerrain` and no owner. `GenerateEdgesSystem` and `GroundHeightSystem` never lay such a net on
  the terrain again. An edge or a node without elevation stays where it is.

The tool's pointer never hits a road or a bridge, because the shed's net layers hold the shed bit alone. Over a bridge it gives the ground
behind the deck. At elevation 0 the shed goes up to the deck only when that ground point lies under the deck.

## Bends

Our edges end square, so a bend left an open wedge on its outside: 3.5 m at 12 degrees on the 16 m shed. `SnowShedMiterSystem` runs directly
after `GeometrySystem`. It moves the end corners of both edges onto the plane that halves the bend (`SnowShedLineRules.Miter`, SH-13). Mesh,
frames, collision and roof snow follow `EdgeGeometry`. Nodes and curves stay.

- Only at a node with exactly two shed edges. On the ground and on a deck alike, also with two widths or a ground and a deck piece.
- `EdgeGeometry` is never saved. The game computes it for all edges at a load (`GeometrySystem.OnGameLoaded`), and so does this system. Old
  sheds close their bends too.
- The first pass of a load can run before the forge. So this system knows a shed by its prefab name.
- Over 120 degrees the ends stay square.

Clearing `StrictNodes` changes nothing: `GeometrySystem` does not read it. A merge layer of our own would close the bend with node pieces. It
needs new meshes and changes every joint, crossing and end that stands.

## What a shed costs

The game prices a net per 8 m, at least one unit (`NetUtils.GetConstructionCost`). The number comes from the net pieces
(`PlaceableNetPieceData`), summed into the composition by `NetCompositionSystem`. Our pack's pieces have none. `ForgePrice` sets the class's
`CostPer8M` on them at every load. It corrects the compositions that exist by then, too. A load does not destroy them (`ClearSystem`
leaves `NetCompositionData` out), and the first load makes some before the forge. The prefab object of the piece gets a `PlaceableNetPiece` with
the same price. In a game mode with `PlaceableNetPieceGlobalMode` the next load puts the default data back from there. Without it the game logs
"Prefab data not found" for each piece.

- The total at the cursor, the check for enough money, the payment and the refund (`Recent`) are the game's.
- A standing shed is never billed. A longer or replaced one pays the difference (`NetUtils.GetUpgradeCost`).
- No upkeep: the game takes at least 1 per edge once a net has any (`GetUpkeepCost`), also for the sheds of old saves.

## Known gaps

- The wedge and the wing wall end 2 m under the shed line. Near a joint the ground can lie up to 4 m under it, so up to 2 m of air shows
  under the wedge. A lower height limit in code is no way out: it also turns old sheds in cuttings into tunnel pieces.
- A bend over 120 degrees, and a node with three or more sheds, stays open.
- On short edges a corner moves by at most 60 % of the half edge, so a sharp bend between two short edges stays partly open.
