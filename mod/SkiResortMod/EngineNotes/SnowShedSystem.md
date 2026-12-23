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

At a joint the wing wall of the ground portal holds the end of the earth wedge. It reaches 0.8 to 1.1 m into the deck piece, in the plane of
that piece's inner wall. The portal stands 1 cm toward the wall, so the two faces do not flicker.

Road, track, double track and path make no difference: the shed never reads what runs under it.

## Known gaps

- The wedge and the wing wall end 2 m under the shed line. Near a joint the ground can lie up to 4 m under it, so up to 2 m of air shows
  under the wedge. A lower height limit in code is no way out: it also turns old sheds in cuttings into tunnel pieces.
- A sharp bend (60 degrees or more) leaves a hole on the wall side, on both pieces.
