# LodgeWalkSystem: the Grand Lodge's guest area gets a walk toward the street

- A Pedestrian Access Location joins a guest area on one side and the sidewalk on the other. Each search reaches 10 m
  (Game.Routes/WaypointConnectionSystem.cs, 1.7.0f1 decompile).
- The Grand's front markers sit at z 39.2. Its front area ended at z 34 in 1.0 (5.2 m, linked) and ends at z 24.2 in 1.1.0 (15 m, not linked).
- All guest spots of a lodge link to its areas. With no linked marker the areas join nothing, and a request to the lodge finds no route.
- Measured (path probe, 40 residents 1-3 km away, no cost limit): 1.1.0 shape 0 routes, 1.0 shape 40, 1.1.0 shape with the walk 40.
- Placed lodges keep their saved areas, so a prefab change alone repairs new lodges only.
- An area change re-links only the markers that were linked to its old lanes. Unlinked markers need their own Updated tag.
- Slot: Modification1. Updated is cleared at the frame end.
- One-time without a saved field: a repaired area has 8 nodes and no longer matches the 1.1.0 shape.
