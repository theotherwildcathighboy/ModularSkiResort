# TBarTrackSystem: the white track of a T-bar

The riders of a T-bar slide on the ground, so the up lane needs snow. The game draws no snow on a lift line. `TBarTrackSystem` draws one mesh
per line. `TBarTrackRules.cs` holds the layout.

## The layout

- The track lies 0.55 to 2.65 m from the line's axis. The tower's pier reaches 0.48 m, so the two never touch.
- It starts 1 m before the load point. The bar lets go 4.5 m before the top wheel. After that point the track goes on for 3 m and gets wider.
- The rows are 1 m apart. At 2 m the terrain comes through at a bend of the ground.
- The snow lies 0.05 m over the ground at the edge and 0.10 m in the middle (`TBarRules.TrackLift`). A skirt closes every edge.
- Two grooves of packed snow lie under the riders. The other columns show groomed snow. Both materials are those of the trail ribbons.

## When it shows

- The track takes the highest shown share of the trails that start at the top station (`TrailRibbonSystem.ShowOf`).
  So it is never whiter than its trails, it thins out with them in a thaw, and it is gone in summer.
- A top station without a trail has no track. The lift carries no skiers there.
- A row on a trail that draws its own snow is left out. Two sheets at almost the same height flicker.
- The option "Snow on trails" hides the track too.

## The height for the riders

`LiftOf` gives the lift of the track to the reach bake (`ChairPinSystem.TBar.cs`). The feet of the riders then stand on the track.
The bake reads it again after some seconds, so a track that melts takes the riders down with it.

## Cost

One line is built at a time: layout, one Burst height job, and the upload one frame later. A line of 450 m has about 4,500 vertices.
Each line is checked again every 300 frames. The job makes a stamp of the heights, and the same stamp uploads nothing.
