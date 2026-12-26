# TBarTrackSystem: the white track of a T-bar

The riders of a T-bar slide on the ground, so the up lane needs snow. The game draws no snow on a lift line. `TBarTrackSystem` draws one mesh
per line. `TBarTrackRules.cs` holds the layout.

## The layout

- The track lies 0.55 to 2.65 m from the line's axis. The tower's pier reaches 0.48 m, so the two never touch.
- It starts 1 m before the load point. The bar lets go 4.5 m before the top wheel. After that point the track goes on for 3 m and gets wider.
- The rows are 1 m apart. At 2 m the terrain comes through at a bend of the ground.
- The snow lies 0.05 m over the ground at the edge and 0.10 m in the middle (`TBarRules.TrackLift`). A skirt closes every edge.
- At the outline the skirt is a shoulder. It runs out into the ground over 0.5 m, on the side of the towers over 0.25 m. The outline also
  wavers inward, by 0.35 m and 0.25 m at most. So the edge is no ruled line, and the mesh stays opaque.
- Two grooves of packed snow lie under the riders. The other columns show groomed snow. Both materials are copies of those of the trail
  ribbons, about 10 % darker and a touch more blue (`TBarTrackRules.Tint`). All lines share one pair, so this costs nothing per frame.

## When it shows

- The track takes the highest shown share of the trails that start at the top station (`TrailRibbonSystem.ShowOf`).
  So it is never whiter than its trails, it thins out with them in a thaw, and it is gone in summer.
- A top station without a trail has no track. The lift carries no skiers there.
- A cell where a trail draws its own snow is left out. Two sheets at almost the same height flicker. The test uses the middle of each cell,
  so the sheets can overlap by half a cell at most. The answer comes from the outline of the ribbon itself (`TrailRibbonSystem.TrySheet`).
- A ribbon also stops at the steep bank of a station. The track does not know this edge, so a small gap is possible there.
- The option "Snow on trails" hides the track too.

## The height for the riders

`LiftsOf` gives the reach bake (`ChairPinSystem.TBar.cs`) one height per row of the track:

- On a trail that draws its snow, the height of the ribbon's mesh at the rope (`SkierRibbonRules.MeshLift`).
- On the track, the track's own lift. In a gap of a thaw, 0.

Between two rows the height changes evenly. `LiftStampOf` moves with these heights, only after the mesh shows them.
The mover compares the stamp at each frame and bakes the line at once when it moved, also while the game is paused.

## Cost

One line is built at a time: layout, one Burst height job, and the upload one frame later. A line of 450 m has about 7,000 vertices.

- The vertices depend on the path only. The triangles depend on the cells that show. Both are laid again only when one of these changes.
- A new version of the loops, the trails or the snow makes the system read the path, the trails and the cells again. The same answer lays nothing.
- Every 300 frames only the height job runs for a line. It makes a stamp of the heights, and the same stamp uploads nothing.
- The lists of the layout and the arrays of the job are used again for each build.
