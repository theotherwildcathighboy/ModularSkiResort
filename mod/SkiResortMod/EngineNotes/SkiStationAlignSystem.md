# SkiStationAlignSystem: how the station alignment aid picks subject and partner, draws guides and logs placements

Citations are Game.dll 1.6.0f1. The aid is a read-only guide + readout + an "aligned" state at 0.5 m / 0.5 deg. The math is the pure
`StationAlign`. The readout tooltip is `SkiLiftTooltipSystem`, which reads this system's state.

## Why it is read-only

Snapping is not possible inside the vanilla object tool. Its rotation is a private struct in a private NativeReference
(ObjectToolSystem.cs:54-63, :2275) with no public setter. Its only alignment snap is ExistingGeometry onto a net node (from :1025,
the line-first mechanism). This system never writes to a tool, a station or a definition.

## Subject

The aid picks the subject only while Settings > Lifts > LiftBuildAids is on. The first match wins:

1. The vanilla object tool is the active tool (ToolSystem.activeTool, ToolSystem.cs:84). It has a station prefab (ObjectToolSystem.prefab,
   :2396) in Create mode (actualMode, :2323, Mode enum :35-44), or in Move mode (the vanilla relocate). Subject = the Temp station entity
   (the snapped preview) and its Transform [likely: Temp station previews carry Transform every frame]. Placing with no preview yet
   (cursor off terrain) = no subject. Items 2 and 3 are NOT consulted while placing.
2. Else `LiftCensusSystem.LastMovedStation` if it moved within MovedWindowS of wall-clock time (Move It nudges, connected or not. The
   reconnect state exists only with a line attached, LiftReconnectSystem's "foreign edge" rule). The system publishes it as
   SubjectIsMoved (only this subject's rows reach the mouse under a non-default tool, StationAlign header READOUT PLACE).
3. Else ToolSystem.selected (ToolSystem.cs:101) when it is a station.

## Partner

If the subject (a real station) is a terminal of a census row with both stations, the partner is the opposite station of that row. An
example is an already connected top station nudged with Move It. The same holds for a Move-mode preview through the station it relocates,
`Temp.m_Original`. Otherwise the aid would measure the relocated top station of a complete lift against nothing, or against an unrelated free base.
The reason: the free-station rule below skips stations on a Complete row, its own base included.

Else the partner is a station of the OPPOSITE prefab kind that meets all of these conditions:
- It is not the subject nor its Temp.m_Original.
- It is on no Complete census row.
- It carries no line. A subject that has a loose line end itself can also pair with a station that carries a line (a lift with a gap).
- It is within PartnerRadiusM (planning constant, unverified).
- `StationAlign.CanPair` accepts the two poses (see below).
- It has along > 0 seen from the candidate.

The pick is the pure `StationAlign.PartnerPick`. A candidate on the line side of the subject (`StationAlign.PartnerAhead`) wins over one
behind it. Then the smallest bearing error wins, then the nearest. The aid keeps the pick unless another candidate is better by SwitchMarginDeg
for SwitchFrames consecutive frames. The aid measures partners from LIVE Transforms (the census station list may lag a moving station by
up to `LiftCensusSystem.CoalesceFrames`).

`CanPair` refuses two stations that cannot be the ends of one lift:
- The stub tips are nearer than MinPairM.
- The top station is more than TopLowerTolM lower than the base station.
- The tips are nearer than StackedM and one of the two stations faces away.

The last rule is for a mid station made of two lifts. The upper base station then stands behind the lower top station, front to front. The
tips of two gondolas are 64 m apart there. Without the rule, the tooltip told the player to turn a base station that stood correctly.
A turned station of a lift shorter than StackedM gets no red guide. Its chevrons still show the direction of its line.

`UnfitNear` is true when the aid refused a station within the radius. If there is no partner either, the tooltip shows nothing.

When no candidate has along > 0, the partner is the nearest one within PartnerRadiusM that faces away. The shown one keeps its place until
another is `StationAlign.AwaySwitchM` nearer. Without this rule, a base turned the wrong way looked like a broken guide.

The partner must be a station of the subject's lift type (`StationDef.LiftTypeIndex` through `LiftCensusSystem.TryGetStationDef`). The aid
does not use a row partner of another type (a mixed row), and it never picks a free candidate of another type. Every stub tip is the
station row's own (`StationAlign.StubTip(pos, rot, StationDef.StubTipLocalZ)`: -16 on the detachable / gondola stations) for the subject,
partner, candidates and log lines. SkiLiftTooltipSystem's readout reads SubjectTip / PartnerTip from here.

## Draw

Rendering phase, anchored before OverlayRenderSystem. OverlayRenderSystem consumes and clears the overlay lists later in the same phase
(OverlayRenderSystem.cs:781, :790, registration in Mod.cs). The aid draws these lines:
- The partner's axis DASHED from its stub tip to max(along + PartnerAxisExtraM, PartnerAxisMinM).
- The subject's axis SOLID SubjectAxisM, with an arrow head. A station that is being placed or moved shows it with no partner too.
- A perpendicular tick from the subject tip to its foot on the partner's axis.

When the partner faces away, its axis is an arrow of PartnerAxisMinM, and a thin dashed line joins the two stub tips.

Color: red when either station faces away (`StationAlign.WrongWay`). Amber already means "nearly aligned". Otherwise neutral, amber when within NearOffsetM and NearYawDeg (and in front), green when aligned. Lines are Projected (draped,
OverlayRenderSystem.StyleFlags.Projected = 2, :99-104). Buffer use is the main-thread pattern of SkiGladeToolSystem:
GetBuffer(out deps), then deps.Complete() before writing (GetBuffer :603-634, DrawLine :207, DrawDashedLine :218).

## Logs (while the aid is on)

- One line per station Created: `Align: placed SkiTopStationBuilding 119398:67 612 m from base 119459:77 - offset 0.2 m right, yaw 0.1
  deg (aligned)` (capped at PlacementLinesPerFrame per frame + one summary line).
- One line per move episode. The pure `StationMoveEpisodes` (StationAlign.cs) keeps one episode per station and closes it after
  `StationMoveEpisodes.QuietSeconds` of wall clock without a move of that station. Otherwise, a station whose height re-settles after placement
  would log a line per pause. Example: `Align: moved and settled - moved 18 time(s) over 3.7 s; now ...` (final numbers,
  measured when the episode closes. A station removed meanwhile reads "(gone)").
- Created tags are visible at Rendering: they live until Cleanup (PrepareCleanUpSystem is the last MainLoop system, SystemOrder.cs:50,
  after RenderingSystem :68). Frame counts are UnityEngine.Time.frameCount (advances while paused). The log verdict uses
  `StationAlign.Classify`.

## House rules

- "created" line.
- One `Align: ARMED` line per load with every constant.
- Game mode only.
- m_Armed / m_Disabled per load.
- One-shot `!!!` catch that disables the aid until the next load.
- No per-frame managed allocation: queries are probed with IsEmptyIgnoreFilter, chunk arrays are Allocator.Temp, strings are built only
  for log lines.
