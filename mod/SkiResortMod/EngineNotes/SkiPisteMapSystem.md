# SkiPisteMapSystem: how the piste-map overlay is cached, drawn and kept job-safe

The overlay draws the run outlines of the shown ski area on the ground, draped on the terrain, in their difficulty colors. Every outline
is a solid line. The run under the mouse in the run list of the hub is drawn twice as wide and fully opaque.

## Reads

- `SkiResortHubUISystem.PisteMapVisible`, `ShownSign` and `HoveredRun`.
- `SkiGladeToolSystem.IsActive` (the tree tool draws its own outlines on the same edges, so the piste map yields).
- `SkiRunCatalogSystem` rows (Gate, Kind, Band). Its Revision hash includes the band, so a rating recolors within a frame.
- The `Game.Areas.Node` buffer of each run.

The system makes no ECS write.

## Cache

The system cuts outlines once into a managed stage of straight segments (`PisteMapRules.SolidRing`, natural runs
`PisteMapRules.DashRing`) and copies them into a persistent `NativeArray`. It rebuilds the cache only in these cases:
- The overlay becomes visible.
- The shown area changes.
- The catalog Revision moves.
- Every `BackstopS` while drawn (a pure move of a run keeps the catalog hash).

A build reads the Node buffers with `EntityManager.TryGetBuffer`, which completes the jobs that write Node. This is a sync point on a
build only, never per frame. The cache holds at most `MaxSegments` segments (32768 since r2b-m: 4096 cut 89 of 245 planner runs). A run cut short is counted and warned once per load. A
hover never rebuilds the cache: it maps `HoveredRun` to a slot, one job parameter.

## Draw

One `[BurstCompile]` IJob per frame runs over the segment array (the `SkiRunDrawFeedbackSystem.StripDrawJob` precedent). The system
schedules it on the dependencies of `OverlayRenderSystem.GetBuffer` (OverlayRenderSystem.cs:603-634) and registers it with
`AddBufferWriter` (:636-639). `OverlayRenderSystem.OnUpdate` completes every writer, then uploads and clears the lists (:738-741, :781,
:790). Each segment: `Buffer.DrawLine(outline, fill, outlineWidth, StyleFlags.Projected, Line3.Segment, width, roundness (1, 1))`
(:207-211, Projected drapes on the terrain, :99-104). Width = `BaseWidthM` x the line scale (x `HoverWidthFactor` for the hovered
run). Since r50 the line scale is per segment (see "Line width (r50, game 1.7)"). Colors are the band colors of the hub (hub.module.scss `.band*`), sRGB / 255:
`OverlayRenderSystem` converts with `Color.linear`. The job reads no ECS data, so `base.Dependency` is neither an input nor assigned.

## Safety (the StripDrawJob rules)

- `m_Segments` is written only in Build, after `CompleteDraw()`.
- Every job depends on the previous overlay writers, ours included. So completing `m_DrawHandle` completes all of ours. `OnGamePreload`,
  `OnGameLoadingComplete`, `OnStopRunning` and `OnDestroy` complete it, and `OnDestroy` disposes `m_Segments` after it.
- `IJobExtensions.EarlyJobInit<PisteDrawJob>()` runs once in `OnCreate` (try/caught), so the first schedule does not pay the
  reflection-data cost. The system reports the first draw of the process apart (JIT) and keeps it out of the draw peak, as RunFeedback
  does.

## Phase

Rendering, `UpdateBefore<SkiPisteMapSystem, Game.Rendering.OverlayRenderSystem>` (Mod.cs, load-bearing: the job must be registered
before `OverlayRenderSystem` completes and clears the lists in the same frame). Rendering runs paused included. The system reads the
state of the hub, which the hub writes at UIUpdate earlier in the same MainLoop frame (SystemOrder.cs:67-68).

## Cost

Hidden = two bool reads and a return. Drawn and unchanged = a few compares, one camera zoom read, GetBuffer + one Schedule +
AddBufferWriter (expected < 0.05 ms, unverified, logged). A change = one cache build (expected 0.05-0.5 ms, logged).

## Logs

- `SkiPisteMapSystem created`.
- The ARMED line once per load.
- The first outline build of a load.
- One WARN per load each for the segment cap, a build over `SlowBuildWarnMs` and a draw over `SlowDrawWarnMs`.
- The first draw of the process.
- `PisteMap [cost]` after `CostLogAfterDraws` draws of a load.
- A one-shot `!!!` that switches the overlay off until the next load (the hub keeps working).

No line per frame, hover, toggle (the hub writes it) or later build (counted, in the dump).

`ToolHidesMap`: the map hides while the glade tool or the Quick runs tool is open, or the cat track tool is in Delete mode. The Quick
runs preview draws runs in the own palette of the map (`PisteFill / PisteOutline / PisteOutlineWidth`), which are internal for that
reason.

## Line width (r50, game 1.7)

Game 1.7 scales the district and map tile borders with the camera distance. `AreaBorderRenderSystem.DrawEdge` (Game.Rendering/AreaBorderRenderSystem.cs:641-656
at 1.7.0f1) draws a border `m_BorderLineWidth` (solid, 2.4 m) or `m_BorderDashedLineWidth` (dashed, 1.6 m) wide. It multiplies the width by
`CalculateZoomScale` (:659-666): `m_LineScaleCurve.Evaluate(distance from the camera to the middle of the edge)`. The curve is
`EaseInOut(0 m, 0.5, 4000 m, 6)`, and its end keys clamp it. The values come from the `AreaOutlineSettingsData` singleton of the rendering settings
prefab (Game.Prefabs/AreaOutlineSettings.cs). `AreaUtils.HasZoomScaledBorder` (Game.Areas/AreaUtils.cs:499-506) limits this to District,
OverlayDistrict and MapTile. Game 1.6.4 drew the border `m_SnapDistance` x 0.3 wide at every distance. Game 1.7 also drapes district borders
(`StyleFlags.Projected`, :494-497), as the map always did.

The map now uses the same rule. `VanillaOutline` reads the singleton, as AreaBorderRenderSystem does (:845-857). Without the singleton it
uses `PisteMapRules.FallbackCurve`, a copy of the default curve. The job holds the curve (`AnimationCurve1`: 31 samples, linear between
them) and the camera position. It sizes each segment by the distance to its middle: `PisteMapRules.LineScale` = curve x border width x
`TrailBorderFactor` (1) / `OutlineBaseWidthM` (3). So a run outline is one solid district border wide at every distance:

| camera distance (m) | 250 | 500 | 1000 | 2000 | 4000 | 6000 |
|---|---|---|---|---|---|---|
| vanilla 1.7 district border, solid (m) | 1.35 | 1.77 | 3.26 | 7.80 | 14.40 | 14.40 |
| vanilla 1.7 district border, dashed (m) | 0.90 | 1.18 | 2.18 | 5.20 | 9.60 | 9.60 |
| run outline before r50 (m, by camera zoom) | 3.00 | 3.00 | 4.00 | 8.00 | 16.00 | 18.00 |
| run outline from r50 (m) | 1.35 | 1.77 | 3.26 | 7.80 | 14.40 | 14.40 |
| cat track edge before / from r50 (m) | 0.80 / 0.36 | 0.80 / 0.47 | 1.07 / 0.87 | 2.00 / 2.00 | 2.00 / 2.00 | 2.00 / 2.00 |

The colors, the natural runs' dashes, the black runs' white edge (the same fraction of the width) and the hover factor are unchanged. Natural
runs keep the solid width (vanilla's dashed border is 2/3 of the solid one). The dump line gives the line scale at the pivot and the run outline
width there. The second ARMED line names the curve source and the line scale at the distances above.

The surface rim of 1.7 (`m_OutlineWidth` 0.5 m, `m_OutlineHeightFalloff` 16 m) is not a line. `AreaBufferSystem` writes it into the area
material's `_AreaParameters` for District and OverlayDistrict only (Game.Rendering/AreaBufferSystem.cs:900-927 at 1.7.0f1). The area fill
shader draws it, and the shader is not in the decompile. Our runs are Surface areas and our cat tracks are Space areas, so the rim never
applies to them.

## Cat tracks (T165, post-release round 1)
A cat track is a 10-20 m strip. Its ring at `BaseWidthM` x the zoom scale (up to 18 m per edge). It read as one fat band in the green of the
green runs. After a planner build of 44 tracks the owner saw "huge green lines". A row with `Features.IsCatTrack` now draws both edges at
`CatTrackWidthM` (0.8 m) in `CatTrackLine` (the Resort Planner preview's cat-track color, one constant for both). It also stops growing at
`CatTrackMaxScale` (2.5, per segment `MaxScale`). Runs keep `PisteMapRules.MaxWidthScale`. The hover still doubles the width. r50: the same
numbers on the line scale. A cat track edge is 0.8 / 3 of a run outline, and it stops at 2 m from about 2100 m.

## Solid lines, off season, and runs waiting for conversion

Every outline is a solid line. Dashed natural runs read as floating bits cut by the trees. The map draws only while the hub is open with
its Piste map toggle on. The tree tool and the Quick runs tool must be off.

Off season (the shown area is closed for the summer) the outlines draw faint (`PisteMapRules.SeasonAlpha`). The trails stay findable for
building, without a winter map over green slopes. The hovered run is twice as wide.

The line widths follow vanilla's zoom-scaled district border (`VanillaOutline`, `PisteMapRules.LineScale`). Each segment gets its width
by its distance to the camera. So a trail outline is as wide as a 1.7 district border next to it.

A 1.0 run can wait for the conversion and have a plan (`TrailConvertSystem`, a corridor or a network). Such a run draws as the trails it
becomes. It draws their outline rings (`RunSourceRules.TrailRing`) in its band color, the 1.1 look. Otherwise its polygon would draw under
the preview's corridor lines as a band-colored ring. The preview's green would lie on top, which reads as wide neon-green outlines at
night. The conversion preview leaves those runs to the map (`TrailConvertOverlaySystem`, `DrawsPlanOf`). Bowls, lost runs and unplanned old runs keep their
polygon.
