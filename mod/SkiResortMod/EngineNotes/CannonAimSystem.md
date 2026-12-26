# CannonAimSystem: the cannon in the hand points down the slope

- **Why.** The model's front (local +Z) must point downhill. Turned uphill, its mouth goes into the hill and its foundations float.
- **How.** The object tool makes new definitions when the cursor moves. This system runs in `PostTool`, after `ToolOutputBarrier` wrote them. It turns the
  definition and all of its parts (`MidStationSnapSystem.Place`). The tool's own rotation is private and stays as it is.
- **The fall line.** The steepest descent over 12 m of terrain at the center of the lot. Under 2 degrees the ground has no direction, and the
  player's turn stands.
- **The height.** The game samples a building's height at the front edge of its lot (`ObjectToolSystem.CalculateHeight`: every building with
  `PlaceableObject` counts as road side). A turn moves this edge, so the height moves by the difference of the two samples.
- **The player's own turn.** It counts while the tool's road side snap is off. This is the one snap button that the game shows for such a building.
- **The ground.** Good from 15 to 42 degrees. Below, a warning: the concrete foot stands out of the snow. Above, a refusal: the pipe lies in the snow.
  Turned more than 45 degrees off the fall line gives a warning.
- **What overlaps.** The mouth reaches 1.95 m over the front edge of the lot. The game cuts a building's collision box to its lot
  (`BuildingInitializeSystem.InitializeLotSize`), so nothing under the mouth refuses the cannon. A trail is a surface area, and the game checks no
  building against those (`Game.Objects.ValidationHelpers.AreaIterator`). Trees give way.
