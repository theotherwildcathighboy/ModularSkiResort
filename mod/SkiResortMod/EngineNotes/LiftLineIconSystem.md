# LiftLineIconSystem and LiftPowerCueSystem: no vanilla electricity cue on a lift

Engine citations are `Game.X/File.cs:line` in tools/decompile/1.6.0f1.

## Rule

A lift shows no vanilla electricity icon except two on its base station, never both:
- no supply, neither a wire on the low-voltage stub nor a road that carries electricity (`StationLvRule.Supply`): "low voltage not connected",
- a supply, and the lift stands for lack of power: the game's own no-electricity or building-bottleneck warning ("The no-power warning" below).

LiftServedRule reads the consumer's flags, never the icon. Our own "Lift line needed" icon (`SkiLiftLineNeeded`)
replaces the vanilla "high voltage not connected" icon on the same attach points. The placement
infoview is closed for every lift line and station tool (SkiPlacementInfoviewSystem.md). Pure rules: `LiftLineIconRule`
(tests/LiftBatch LI-1..LI-4, LI-9..LI-12).

Why: lifts are built on the power-line net class (the lift line is a `PowerLinePrefab`, a station has a `Transformer`). So vanilla
treats them as high-voltage lines and transformers. It shows the player power-grid messages that make no sense for a ski lift.

## Inventory of the vanilla electricity cues on a lift

| Cue | Source | Status |
|---|---|---|
| Electricity infoview opened by the lift line tool | InfoviewInitializeSystem.cs:410-415 (`PowerLineData`) | removed: SkiPlacementInfoviewSystem closes it |
| Electricity infoview opened by every station tool | InfoviewInitializeSystem.cs:290 (`Transformer`) | removed: same system, every `SkiCatalog.Stations` row |
| "High voltage not connected" icon on a station (target: its stub node) and on a loose lift end | ConnectionWarningSystem.cs:2367, :2376-2401 (`UpdateConnectionWarnings`, `UpdateNodeConnectionWarnings` :1974-2010) | replaced: LiftLineIconSystem removes it in the same frame and shows `SkiLiftLineNeeded` |
| "Low voltage not connected" icon on the base station | ConnectionWarningSystem.cs:2366 | kept while the station has no supply. With a wire or a road that carries electricity it is a vanilla false positive: this system and StationLvIconSystem remove it |
| Transformer bottleneck, not enough production, bottleneck icons on a station | ElectricityStatusSystem.cs:131-134 (`BuildingNotificationJob`) | removed: LiftPowerCueSystem |
| Bottleneck icon on a lift line edge | ElectricityStatusSystem.cs:66 (`NetEdgeNotificationJob`) | removed: LiftPowerCueSystem |
| No electricity, building bottleneck icons on a base or top station | DispatchElectricitySystem.cs:141-142 | top: removed. Base: removed unless NoPowerCue shows it (LiftPowerCueSystem. The flags stay, the hub reads them) |
| Transformer section in a station's info panel | TransformerSection.cs:82 (`Game.Buildings.Transformer`) | engine limit, accepted: hiding it needs a UI override of a vanilla section or removing `Transformer`, which the power path (PowerBridgeSystem) needs |
| Asset menu properties: transformer capacity / input / output on a station, power line capacity on a lift line | PrefabUISystem.cs:863-955, binders at :1598-1601 | engine limit, accepted: the binders read `TransformerData` and the net's voltage layers, both load-bearing for power |
| Electricity infoview drawing lift lines as high-voltage lines (when the player opens it) | the Electricity infomodes color power lanes by flow | engine limit, accepted. A mod-owned "Lifts" view is the way out (docs/research/lifts/lifts-infoview-feasibility-2026-11-02.md) |
| Electricity hover tooltip on a lift line or station (only inside that view, default tool) | RaycastElectricityTooltipSystem.cs:168, :172-247 | engine limit, accepted: it is a vanilla system for every power line |
| XP popup naming "Power line" for a drawn lift line | NetXPSystem.cs:76-110, :203 and MilestoneUISystem.cs:359-368 | engine limit, accepted: the only lever is `PlaceableNetData.m_XPReward` = 0, which removes the lift's XP |
| Lift line upkeep billed to the Electricity service | CityServiceBudgetSystem.cs:566-582 (the line's `ServiceObjectData`, the vanilla HV line's Electricity service) | open, not changed: moving it is a money change to the line prefabs (`GetUpkeepCost` = round(length / 8) x the pieces' upkeep). Not measured in game |

## LiftLineIconSystem: the same-frame override

ConnectionWarningSystem queues its icon commands in an `IconCommandBuffer`. IconCommandSystem plays every buffer back at
ModificationEnd (SystemOrder.cs:261, :271). Playback sorts the commands by owner, then null prefab first, then buffer index
(`Command.CompareTo`, IconCommandBuffer.cs:43-47). It skips a command when a LATER command for the same owner has the same prefab,
the same SecondaryLocation flag and the same target (IconCommandSystem.cs:106-160). Buffer indexes count up per
`CreateCommandBuffer` call in a frame (IconCommandSystem.cs:727-731). So a system that runs after ConnectionWarningSystem in the same
phase, and creates its buffer then, gets a higher index. Its `Remove(station, hvIcon, stubNode)` makes vanilla's `Add` for that frame
a no-op. The vanilla icon never reaches the screen.

Registration (Mod.cs): `UpdateAfter<LiftLineIconSystem, ConnectionWarningSystem>(ModificationEnd)`. The game emits an anchored system
right after its anchor (UpdateSystem.cs:382-455), so it runs before IconCommandSystem (:271). A plain UpdateAt would sort after
IconCommandSystem, and the icon would show for one frame each time.

When it runs:
- On the frames when ConnectionWarningSystem runs. Its own update query covers Updated nodes / service upgrades / spawn and takeoff
  locations or a RoadConnectionUpdated event (ConnectionWarningSystem.cs:2675-2693), plus `UpdateCollectSystem.mapTilesUpdated`
  (:2721-2722).
- Once after each Game load (a full pass: icons stored in a save).
- Every `PollFrames` (64) frames, as a check that removes a vanilla icon any pass missed.

A tile purchase also gets the full pass over loose lift ends. Vanilla then judges every node
inside the new tile, Updated or not (CollectOwnersJob2, :142, scheduled at :2747-2752). The Updated-node query alone left those
ends showing the vanilla icon until the next poll (pre-release review 2026-11-06, finding 2). A new game starts with ConnectionWarningSystem's whole-map pass (:2710-2720), but a new city
has no lift.

What it judges:
- Every station (a `SkiCatalog.Stations` prefab). Its lift stub nodes are its sub-net nodes of the marker net or of any
  high-voltage connection net. The check is `StationNeedsLine(stubs, lift edges at them not owned by the station)`.
- Every lift node outside a station (Owner-less node of a lift line prefab). The check is `LooseEndNeedsLine(lift edges)`: the node needs a line when it has exactly one lift edge
  (a tower node has two).

A line drawn first and its station placed later share a node. The line's loose end gets our icon with the node as owner. When the station
comes, the merge (`ApplyNetSystem.UpdateComponent`, 1.7.0f1 :399-400) keeps the node entity and writes the stub's `PrefabRef` and an `Owner` on
it. The loose-end query leaves out owned nodes, and the station pass handles only icons whose owner is the station. So every poll also looks at
all nodes with icons. It removes our icon from a node that is owned or no lift line node (`LiftLineIconRule.StaleOnNode`). Old saves lose such an
icon at the first poll. `SkiLodgeNotConnected` has no such case: its owner is the lodge building, whose prefab and owner never change.

Icon commands: `Add(owner, SkiLiftLineNeeded, IconPriority.Warning)` (the vanilla HV icon's priority, :2385-2393) while needed, and
`Remove` when not. The HV removes run for every sub-net node of a station and also without a target.

## The icon prefab (LiftLineIconAsset, IconTextureCodec)

LiftLineIconAsset makes two prefabs, one `Spec` each: `SkiLiftLineNeeded` and `SkiLodgeNotConnected` (LodgeSupplySystem.md). The
facts below hold for both.

The code makes a `NotificationIconPrefab` (`PrefabSystem.AddPrefab`) and registers it in `OnGamePreload`.
So a saved icon finds its prefab when the save's prefab list is resolved. A new icon prefab entity is Created. That reruns
NotificationIconPrefabSystem (icon indexes, NotificationIconPrefabSystem.cs:50-95) and drops the render system's texture array
(`DisplayDataUpdated`, NotificationIconRenderSystem.cs:105-117). So the game draws a late registration.

Texture contract: NotificationIconRenderSystem builds ONE `Texture2DArray` sized to the largest icon, in the format of the last icon
it reads. It copies every icon into the array with `Graphics.CopyTexture` (NotificationIconRenderSystem.cs:207-245). An icon of another size, mip
count or format would break that copy for every icon. So the system reads the vanilla icons' shape at runtime (all of them must agree, else
it registers nothing). It resamples the PNG (alpha-weighted box), mip-chains it and block-encodes it to that shape (BC7 mode 6 or DXT5,
or raw RGBA32 / ARGB32). With any other format, the system does not register the icon and writes a "!!!" line. The vanilla icon stays (it is then the only cue).

Files:
- `Icons/SkiLiftLineNeeded.png` (512 px, rendered from the SVG).
- `Icons/SkiLiftLineNeeded.svg` (the info panel's icon via `UIObject.m_Icon` = `coui://ui-mods/SkiResortMod-icons/SkiLiftLineNeeded.svg`).
  `coui://ui-mods/` maps every UI module's folder (ModManager.cs:468-479).

Locale: `Notifications.TITLE[SkiLiftLineNeeded]` (TempNotificationTooltipSystem.cs:175 uses this scheme) and
`Notifications.DESCRIPTION[SkiLiftLineNeeded]`.

## LiftPowerCueSystem

DispatchElectricitySystem (offset 126) and ElectricityStatusSystem (offset 127) run once every 128 simulation frames in
GameSimulation (DispatchElectricitySystem.cs:222-230, ElectricityStatusSystem.cs:195-203, SystemOrder.cs:444, :448). The interval
gate is `updateIndex & (interval - 1) == offset` with `SimulationSystem.frameIndex` (UpdateSystem.cs:241, SimulationSystem.cs:279-286).
LiftPowerCueSystem is `UpdateAfter<_, ElectricityStatusSystem>(GameSimulation)`. It runs every simulation frame and acts only when
`frameIndex & 127` is 126 or 127 (plus once after a load). It queues Removes in a buffer created after both vanilla buffers. This is the same
same-frame override. DispatchElectricitySystem writes only on a flag change (SetWarning, :144-157), so a Remove on its frames is
enough. The net and building bottleneck icons may be one prefab: then the status pass (offset 127) leaves a shown bottleneck warning alone.

### The no-power warning (R362)

The base's consumer warnings were removed in every state before 1.2. A station with no wire has no power either, so
it showed two icons for one fault. The side effect was that a wired lift in a city short of power stood still with no icon at all.
`LiftLineIconRule.NoPowerCue` now decides once per dispatch pass and per base station. The warning shows while all of these hold:
- the census row is Complete and neither station is destroyed (a ruin has its own icon),
- the station has a supply (`StationLvStubProbe.TrySupply`, read only while the lift reads NoPower),
- `LiftCensusSystem.ReadLiftPower` reads NoPower: the lift stands, and the hub says the same,
- the player has not closed the lift at either station (`SkiLiftService`),
- the lift is not closed with its ski area, and that state is known (`LiftCharge.Closed`: the off-season or no open trail). A tram that carries
  sightseers in summer is not closed,
- a fresh wire had `FreshWirePasses` (5) passes. The game's warning is on before the wire comes and needs a flow cycle and a dispatch to clear.
  A lift that was powered once, or had its supply at the load, skips this.

It stays at night: a lift without power does not start in the morning. The flag names the icon (no electricity or bottleneck). The game removes
its icon at the first good dispatch, but the lift stands until `PowerBackHoldFrames` are over. So the pass adds the icon again until the lift runs.
The power is the prefetch copy, so the icon follows the game's flag one dispatch late (128 frames, 2 s at 1x).
After a load the icon can be missing for the first passes, until the charge snapshot knows the lift's season state.

Which edges. The stations come from `LiftCensusSystem.StationArrays`. The lift edges come from the census scope:
- `LiftCensusSystem.CopyLiftEdges`: every lift-line edge of the last build. Station stubs of a lift-line prefab are in it.
- The marker stubs in the SubNet buffers of the census stations (`PerfScaleRules.CueEdgeScope`).

Each edge must pass the filter of the city walk: Edge, ElectricityNodeConnection, not Temp, a lift line or marker prefab.
Read-only lookups test it. The city walk (ElectricityStatusSystem's own edge query, roads included) runs only in these cases
(`PerfScaleRules.PowerCueWalksCity`):
- the first pass after a load,
- while the census is not current (not armed, not built, a build pending: the StationArrays rule),
- every 32nd status pass (4096 frames), as an audit of the scope.

The audit compares walk and scope. The first audit of a load logs `LiftPowerCue [scope]: census scope N = city walk N`.
A difference logs a WARN, and the pass walks the city for the rest of the load. The audit exists for a marker edge outside every
station (another mod). The audit skips an edge that is gone or carries `Deleted` (`PerfScaleRules.CueAuditDifference`). The walk
query has no `Deleted` filter. The census builds at once in Modification4B when the player bulldozes a section or a station. So in
that frame the walk holds those edges, and the scope does not. Without the skip, a WARN would turn the walk on for the rest of the load.
Test host: BindingBatch "perf cue scope".

## Logs and DUMP

LiftLineIconSystem:
- "created".
- The prefab registration result, once: "LiftIcon [prefab]: registered ..." with the vanilla texture shape, or "!!!" with the reason why not.
- ARMED per Game load (or "!!! ... NOT ARMED").
- One `LiftIcon [show|clear]` line per owner whose state changes, capped at `LogLinesMax` (64) per load.
- "!!!" once on a throw (then off until the next load).
- DUMP: passes, polls, HV removes queued, HV icons a poll found (should stay 0: a non-zero count means a pass missed one), shown, cleared, owners judged, needing a line.

LiftPowerCueSystem:
- "created".
- ARMED per Game load.
- "!!!" once on a throw.
- DUMP: no-power icons shown at the last dispatch, passes, removes queued, edge passes from the census scope vs city walks.
- `LiftPowerCue [scope]` once per load at the first audit (scope vs walk), a WARN on a miss.
