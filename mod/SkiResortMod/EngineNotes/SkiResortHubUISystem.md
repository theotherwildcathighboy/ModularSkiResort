# SkiResortHubUISystem: bindings, triggers, selection rules, launch and camera behavior of the hub's C# side

The C# side of the Ski Resort hub: every binding and trigger of the "skiResort" group. The TS side is
mod/SkiResortUI/src/bindings.ts, the single source of truth for names and shapes. mod/SkiResortUI/tools/check-bundle.js matches
this file's binding/trigger literals and every `writer.TypeBegin("SkiResortMod.<X>")` block against it (rules R1, R2). The build
items are the `SkiCatalog.cs` BUILD-ITEMS table, which gate R16 reads. This file also covers these topics:

- the selected resort
- rename through the vanilla `NameSystem`
- the build launches
- the camera fly-to for runs, lifts and buildings
- the glade-tool controls
- auto-open on Welcome Sign selection
- the `uiHello` handshake
- what the piste-map overlay (`SkiPisteMapSystem`) reads

This system does not compute the per-area numbers. `SkiResortStatsSystem` owns them. This system only writes its rows (resorts /
resortLive / runs / runLive / lifts / problems / city) to the UI.

## Bindings

The value bindings are `hubOpen`, `contract`, `buildStamp`, `showHubButton`, `build`, `glade`, `resorts`, `resortLive`,
`selectedResort`, `runs`, `runLive`, `lifts`, `problems`, `city`, `pisteMap`, `follow` and `history`. The triggers are listed in
bindings.ts. The slow rows (resorts, runs, lifts) and the live rows (resortLive, runLive) are separate arrays. A snow, guest or
money change then re-sends only the small live arrays. `problems` is built in C# (`HubProblems.Build`). `pisteMap` (on at every
load) and `follow` (a counter, +1 per rule-7 switch) are ValueBindings that do not drive Demand. `hoverRun` is a field write, with
no queue, because mouse traffic must not fill `QueueCapacity`. The next OnUpdate validates it against the catalog and counts it. The
hub logs only its first valid call and first refused call per load.

## History binding

`history` is a `RawValueBinding` without Demand (only the History view subscribes it). It has one `HistoryArea` row per live ski
area, in the stats `resorts` order. Not linked is excluded: it has no sign and no history. Each row holds `sign`, `firstMonthKey`
(`SkiMoneyRules.MonthKey`: year x 12 + month 0..11) and 15 parallel arrays of the same length n. Index i = month firstMonthKey + i,
oldest → newest.

The hub builds the rows from the sign's `DynamicBuffer<SkiResortHistoryMonth>`, densified here. A Gap marker covers its key .. the
next element's key - 1. The hub sends every month of a Gap with flags GAP, flows 0, unknowns -1. The ledger's month in progress
comes last, with flags CURRENT (128, binding only, never stored) | PARTIAL when the ledger counts it since load. Months between the
last stored one and the month in progress are GAP.

The month in progress takes its values from these sources:

- Guests: the ledger's This (booked so far).
- `SkiDaySystem`'s `ArrivedThisMonth`.
- Its eight money terms = the ResortLive row's Net rows (`ResortLiveStats.NetTerms`). These are booked so far. Buildings / wages =
  the rate x the share of the month simulated. So its net is the Finances tile's `netMonth`.
- The ledger's This supplies the money terms only when that row has no terms yet (-1, the counter was not armed at the last rebuild).
- Attraction and snow %: the ResortLive point values now.

snowPct -1 = unknown (the stored 255).

The hub pushes `history` only while it is observed. It pushes only when one of these conditions holds:

- `SkiResortHistorySystem.Revision` moved (a stored month).
- The area set moved (stats `ResortsRevision`).
- `ProgressRevision` moved AND `HistoryProgressPushS` (5 s wall clock) passed since the last push.

The hub re-sends once on (re)subscribe. The payload is ~ 15 numbers x months x areas (5 years x 5 areas ~ 4,500 numbers).

## Binding mechanics

The system registers all bindings with `AddBinding`, never `AddUpdateBinding`. `AddUpdateBinding` would re-send a raw binding every
frame (UISystemBase.cs:48-58). These `Colossal.UI.Binding` facts come from the decompile of the installed 1.6.2f1 DLL.
`IJsonWriter` has Write(bool/int/uint/long/ulong/float/double/string). The constructor is
`ValueBinding<T>(group, name, initial, IWriter<T> writer = null, EqualityComparer<T> comparer = null)`.

- `ValueBinding<T>.Update` pushes only when its comparer reports a change (ValueBinding.cs:37-44) and only while JS observes it
  (`TriggerUpdate` checks `active`, :46-53). A subscribe pushes the current value at once (`OnSubscribe`, :24-35).
  hubOpen/contract/buildStamp/showHubButton are bool/int/string (ValueWriters.cs:14-36). `glade` is a struct implementing
  `IJsonWritable` + `IEquatable` (scalar fields, no boxing). `selectedResort` is `ValueBinding<Entity>` (precedent
  UpgradeMenuUISystem.cs:130, SelectedInfoUISystem.cs:146). `city` is `ValueBinding<CityStats>` with our writer and comparer
  (`CityStatsWriter` / `CityStatsComparer`). So the dedup and the TypeBegin name do not depend on how `SkiResortStatsSystem`
  declares the struct.
- `RawValueBinding` re-sends the whole payload on every `Update()` while observed, with no dedup (RawValueBinding.cs:47-56), and on
  subscribe (:22-33). The hub pushes the six arrays resorts / resortLive / runs / runLive / lifts / problems only when their own
  revision of `SkiResortStatsSystem` moved (content-hash gated by the stats system). It re-sends them once on (re)subscribe. It
  pushes `build` when a signature of every field it sends changed. A push whose row count changed writes `Hub [push] <name> rows=...`
  through that array's `LogWindow`(10 s). `problems` follows simulation state, e.g. a factor flipping around 100 % in a brownout.
  The system flushes folds on the next `PushArray`, in `OnGamePreload` and in `OnDestroy`.
- `observerCount` / `active` are public (EventBindingBase.cs:14-16). Only panel-mounted components subscribe every binding except
  hubOpen / contract / showHubButton / buildStamp (bindings.ts header). So "observed" = "the panel is open". This system sets
  `SkiRunCatalogSystem.Demand` and `SkiResortStatsSystem.Demand` every frame to "any of build, resorts, resortLive, runs, runLive,
  lifts, problems, city observed" (pisteMap and follow do not demand). So nothing is computed for the panel while it is closed (the
  catalog's rating service runs anyway).
- Rows are typed objects written token by token (TypeBegin / PropertyName / Write, JsonWriter.cs: one native call per token, no JSON
  string). Every TypeBegin name is "SkiResortMod.<TS interface>" (the UI ignores `__Type`). The system writes an Entity as {index,
  version} (UnityWriters.cs:17-25), and `TriggerBinding<Entity>` reads that shape back (UnityReaders.cs:19-27). Numbers go through
  `Fin()`. `Fin()` sends a non-finite float or double as 0 and counts it (one WARN per load), because one NaN must not break the
  UI's JSON.
- **One shape per TypeBegin name (engine fact, in game, R3 DECISIONS 578).** Objects written under the same TypeBegin name must carry
  the same properties in the same order. R3 first wrote the Run tile's eight step fields (`naturalPrice` ... `lightsMonthlyPerHa`) on
  the Run BuildItem only. The game process exited the frame the hub opened. It left no log line, no crash report and no WER entry.
  The bisect ran over 8 launches: drawRun alone was fine, and the conditional fields alone killed it. Fix: every BuildItem writes every field,
  with -1 where it does not apply. The UI tests `>= 0`. Never put a PropertyName inside a condition in a TypeBegin writer.
- The system writes every number of the stats structs through the `Fin` overloads (int / float / double). It casts enum-like fields
  (kind, state, band, season) to int. So the C# file compiles whatever numeric type the stats structs pick.
- The binding catches a trigger exception and logs it to the vanilla UI log, not ours (TriggerBinding.cs:21-31, :58-69, :87-99). So
  every trigger body here has its own try/catch and "!!!" line.

## Triggers

Every trigger body follows these rules:

- It has a try/catch.
- It checks Enabled. A `UISystemBase` is disabled outside its gameMode at `OnGamePreload` (UISystemBase.cs:60-64), but its bindings
  stay attached until `OnDestroy` (:29-37). So triggers still arrive.
- It checks that any entity argument exists. A Null argument is allowed only for `selectResort` and the `top` of `focusLift` and
  `editLift`.
- It QUEUES the request. OnUpdate (main thread, UIUpdate) applies the request and writes one log line per trigger.

Exceptions to the one log line per trigger: `uiError` logs once per distinct message. `uiLayout` logs only when the string changed.
C# never gates a trigger on the UI's contract: a bundle of another contract still launches tools.

## Selected resort

`m_SelectedResort` is not saved. It holds a live Ski Area Welcome Sign, or `Entity.Null` = the "Not linked" view. These rules apply,
each with one "Hub [select]" line:

1. Load: Null. At the first stats rebuild of the load with >= 1 sign: the first sign in stable order.
2. World selection change (one field compare per frame). The mapping runs BEFORE the auto-open early return. The mapping is:
   - Our sign → it.
   - An entity whose Owner is our sign → the owner. Example: the lodge, because vanilla ServiceUpgrade buildings carry Owner = the
     sign.
   - Our station → the resort of the first census row touching it (resolved from that row's base station, else its top station). A
     station on no row → the resort of its own position (`SkiResortStatsSystem.TryResolveResort`: one rule).
   - Anything else → unchanged, no line.

   The line names what was selected.

   Known limit: clicking the sign that is already selected in the world does not switch the hub back to it after the player used
   ‹ ›. `DefaultToolSystem.SelectTempEntity` writes `ToolSystem.selected` only when the hit entity or index differs
   (Game.Tools/DefaultToolSystem.cs:1176-1189, same in 1.6.2). toggleSelected comes from the cancel action (:903). So the per-frame
   compare sees no change. To detect the re-click, the hub would need the tool's Apply action. `ToolBaseSystem.applyAction` is
   protected (ToolBaseSystem.cs:188) and `InputManager.toolActionCollection` is internal (InputManager.cs:536). Neither is reachable
   without reflection. The "Tool"/"Apply" ProxyAction names are asset data, unverified. Workaround: click elsewhere first, or use ‹ ›.
3. `selectResort(e)`: a live sign, or Null (refused while the Not linked row is empty). An accepted switch from the UI also moves
   the camera (see Switcher below).
4. A sign that was not in the previous resort rows → selected ("new sign": covers signs placed from the hub).
5. The selected sign is no longer live → the first remaining sign, else Null.
6. Null selected and the Not linked row is empty → the first sign (stays Null with no sign).
7. The hub follows what you build. The trigger events, in a live ski area other than the shown one, are:
   - a run that newly bound
   - a station newly placed
   - a lift that newly closed
   - a lodge, school, patrol hut or bus depot newly placed (`NoticeBuildings`, not one whose area changed with a sign)

   The hub then switches to that area, through `HubRules.FollowCheck`'s guards:
   - only while the hub is open
   - never in a pass where rule 1/4/5/6 already switched
   - not within `FollowQuietAfterUserS` (2 s) of the player's own switch (rules 2 and 3 stamp it)
   - at most one follow per `FollowMinIntervalS` (2 s)

   Each pass has one candidate, the most deliberate act first (a lift closed, then a station or a building placed, then a run bound). The follow
   writes one "Hub [follow]" line instead of the "Hub [select]" line. It bumps the `follow` binding (the UI's "Now showing ..."
   notice). It never moves the camera and never ends a lodge on the cursor. A suppressed follow writes nothing (the bind / lift
   notice of the pass names the event). The hub counts a suppressed follow per reason (DUMP `hub v3:`). The hub sees builds made
   while it was closed at its next open (one follow).

Switching resort in the hub never selects anything in the world. Rules 1, 4, 5, 6 run only when `ResortsRevision` moved. Rule 7's
candidates run only when `LiftsRevision`, `RunsRevision` or `TopLinksRevision` moved (event-driven, never per frame). With no candidate, rule 7 is two
field writes.

## Bind notices

Bind notices are log only, and the UI shows nothing. Two notices exist:

- `NoticeBinds` (on `RunsRevision`): a run that newly bound to a sign other than the selected one.
- `NoticeLiftCloses` (on `LiftsRevision`): the same for a lift that closed. Its stats row became Running or Static (complete) and
  was not complete under the same (entity, top) key at the previous rows. This is the census's "Closed" event (LiftCensus.cs header,
  Events) seen through the stats rows. It applies in a resort other than the one shown, the Not linked view included both ways.

Without these notices, a gap redrawn from the hub while it showed another ski area closed the lift in its own area silently. Both
fire when the stats rebuild, i.e. while the panel is open (or at its next open).

## Rename

`rename(e, text)`: e must be our live sign, run or station. A lift row whose id is a line edge has no station, so the trigger refuses
it with a line. C# trims the text and cuts it to 64 UTF-16 units (the vanilla name field's own maxLength: installed 1.6.2f1
index.js@1009013). It never splits a surrogate pair. It then calls `NameSystem.SetCustomName`, the call the vanilla title field
makes, so both places show one name. An empty or whitespace text removes the name. See Game.UI/NameSystem.cs:214-241 (same in
1.6.2): `m_Names` is written at once, and CustomName + BatchesUpdated go through the EndFrameBarrier. The name is saved (:549-575).
A rename raises no tag, and `NameSystem` has no rename counter (:162). So the hub makes the next stats rebuild happen at once:
`SkiResortStatsSystem.RequestRebuild("hub rename")`. For a run, it also asks the catalog to rebuild
(`SkiRunCatalogSystem.RequestRebuild`, because its names come from `NameSystem`). Next frame both run in UIUpdate add order
(catalog → stats), so the stats rows read the renamed catalog row. Two refinements apply. Each is logged in the rename line:

- A SIGN renamed to "" gets a fresh auto-name (`SkiRunBindTriggerSystem.PickSignName`: the smallest "Ski area N" no other live
  sign's custom name uses). The hub writes it as the custom name instead of removing the name. Removing the name left the vanilla
  panel on the vanilla default. At the same time, the hub showed a fallback label that could equal another sign's name (RENAME_TIP's
  "an empty name restores the default" still holds). For runs and stations, "" removes the name.
- A STATION shared by two or more lift rows is labeled "<name> → <top label>", and the rename field starts from that label. Before
  storing, the hub drops a trailing " → <top label>" of one of its rows (`StripSharedBaseSuffix`). Otherwise an in-place edit would
  store the label and the suffix compounded. The UI still sends the edited text.

## Launching

The items are `SkiCatalog.BuildItems` (strip order: sign, the five lodge tiers, school, two patrol huts, each lift type's base /
top / line, the four runs). Every per-item array is sized `SkiCatalog.BuildItems.Count`. `ItemRunKind` fixes each run item's
RunKind, never read from a prefab. Each item has six optional numbers. The hub reads them once at arm time (`ReadItemValues`).
Prefab data does not change in a session. The six numbers are:

- pricePerHa (`SkiRunFees.PerHaFee`)
- cost
- costPerKm (the lift type row's `LinePerKm`)
- monthly (`SkiMoneyRules` lift rates)
- monthlyPerKm (`SkiMoneyRules` lift rates)
- monthlyPerHa (`SkiRunUpkeepSystem.CostPerHaMonth`)

`price` is the run's base fee (`SkiRunFees.BaseFee`), -1 for every other item. Values by kind: Line = the type row's `LinePerKm` /
`FixedPerMonth` / `PerKmPerMonth`. Station / Sign / Lodge / School / Patrol = `PlaceableObjectData.m_ConstructionCost`. A found
prefab whose cost differs from its row's informational mirror (`StationDef` / `LodgeDef` / `SchoolDef` / `PatrolDef` /
`SignDef.BuildCost`) writes one WARN per item per load ("Hub [items] drift: ... - the prefab wins").

- Hint: a line item carries HINT[LiftNoPair] when `HubRules.LiftNoPair` holds over the shown area's rows of that lift type
  (`LiftStats.TypeIndex`). The hub reuses one scratch list per type, so a recompute allocates nothing. It recomputes only when the
  stats `LiftsRevision` or the shown area changed.
- Sent: the hub offers an item this load when both of these are true:
  - Its prefab name is Expected or its prefab is FOUND.
  - It is not a Shuttle lift type's item, or `TramShuttleSystem` is registered (`World.GetExistingSystemManaged` at `ResolveItems`
    time, i.e. arm and catalog re-resolution).

  `build` writes the sent items only, in table order. An Expected item that is MISSING is still sent, locked by REASON[Missing]. A
  pending item that is found is sent. Expected changes log severity only. The catalog writes the [pending-found] WARN. The launch
  refusal of a found unsent item says "moves as a Shuttle and TramShuttleSystem is not registered". The DUMP's build line marks such
  an item "NOT SENT (no tram mover)".
- `ResolveItems` resolves each pair through `SkiPrefabCatalogSystem.TryGetPrefab` (per load, revalidated each frame).
  `RefreshLocks` re-resolves the items when the catalog's Generation moves (a "Hub [items]" WARN, at most
  `Tuning.CatalogItemLinesMax` per load). Station tests ask the catalog (`IsStation`). The DUMP has a "PrefabCatalog: ..." line
  (`Describe()`) after the build line.
- Upgrade items: every item whose row `IsUpgrade` (lodge tiers, school, patrol huts) is a top-level building (no
  `ServiceUpgradeData`, see tests/BuildingBatch P1). The hub places it like a station after the hub's soft checks (below).
- Locks, precedence top to bottom, reason byte → locale key:
  - 3 Missing (an Expected item's prefab MISSING)
  - 1 Locked (progression)
  - 2 NoSign (an upgrade item, no live sign)
  - 4 AlreadyBuilt (a ForbidMultiple row, today only the school, and a live building of that prefab already linked to the shown
    sign: `TopLevelConflict`)

  Reason 5 is retired (there is no limit on lodges of any tier). The hub does not reuse it. The Not linked view (no shown sign)
  applies only 3 / 1 / 2. The push signature multiplies the reason by 8. `TopLevelUpgradeLaunchAllowed` re-checks NoSign and
  AlreadyBuilt at launch time (the shown sign, else the one nearest the camera). It refuses with one Info line and `LastTriggerText`.
- Locked first: `ToolSystem.ActivatePrefabTool` itself does not check it (ToolSystem.cs:263-277, same in 1.6.2), but both vanilla
  callers do (ToolbarUISystem.cs:922-932, 1.6.2 :983, and UpgradeMenuUISystem.cs:379-390). The check is
  `EntityManager.HasEnabledComponent<Locked>(prefab entity)` (`Colossal.Entities.EntitiesExtensions`, where Locked is
  `IEnableableComponent`, Game.Prefabs/Locked.cs). Our prefabs are off the toolbar (`UIObject.m_Group = null`).
  `ActivatePrefabTool` ignores groups (:263-278). `UIObject` still writes `UIObjectData` with a Null group (UIObject.cs:67-84), and
  the icon is the prefab's own `m_Icon`. So launching is unaffected.
- Sign, stations, lift, runs: the hub calls `ActivatePrefabTool(prefab)`. The first tool whose `TrySetPrefab` takes the prefab
  becomes active:
  - ObjectToolSystem.cs:2987-3016, 1.6.2 :3046-3075: a non-upgrade ObjectPrefab → Create
  - AreaToolSystem.cs:3013-3021, 1.6.2 :3024
  - NetToolSystem.cs:5557-5569, 1.6.2 :5685

  Another mod may insert a tool ahead of vanilla (ToolBaseSystem.cs:315). So the log names the tool that actually took the prefab
  (toolID, ToolBaseSystem.cs:142) and its mode.
- "Active" (the item's tool is the active tool): `activeTool.GetPrefab()` is the item's prefab (`ObjectToolSystem.GetPrefab`
  returns it in Create/Brush/Stamp/Line/Curve, ObjectToolSystem.cs:2836-2847, 1.6.2 :2848-2859). The lift tool lights its type's
  line tile. Clicking an active item sets `activeTool = DefaultToolSystem` (the vanilla way, UpgradeMenuUISystem.cs:264-271).
- Upgrade-kind rows: the hub calls `ActivatePrefabTool` like for a station (no Upgrade mode, no 5 km circle), after the hub's soft
  checks. `TopLevelUpgradeLaunchAllowed` makes these checks: a sign exists, and the shown sign has no linked building of a
  ForbidMultiple row yet (`TopLevelConflict` over `SkiResortAttractivenessSystem.CopyTopLevelLinks`). The launch line names the sign
  nearest the camera and its distance. World selection and the Not linked view read `CopyTopLevelLinks` / `TryGetTopLevelLink`.

## Focus (fly, never select)

This is the `DebugSystemSearch.FocusEntity` recipe (Game.Debug/DebugSystemSearch.cs:625-645, 1.6.2 :646-666) minus its selection. It
runs on the orbit camera (`CameraUpdateSystem.orbitCameraController` / `activeCameraController`). Game/OrbitCameraController.cs is
identical in 1.6.2.

- `focusRun` / `focusBuilding` follow the entity: `followedEntity = e` (:47-71). The orbit camera tracks
  `SelectedInfoUISystem.TryGetPosition(e)` (:245-267, :286-300): an area at `Geometry.m_CenterPosition`
  (SelectedInfoUISystem.cs:623-628), a building at its Transform (:601-610). Zoom for runs: length(Extents(`Geometry.m_Bounds.xz`))
  x `FocusZoomFactor`. Zoom for buildings: the same over the bounds `TryGetPosition` returns (SelectedInfoUISystem.cs:578-651,
  public static), at least `FocusBuildingMinZoomM`.
- `focusLift(entity, top)`: a lift is a station pair, not one entity, so the camera flies to a point: `followedEntity = Null`,
  pivot = the point (:75-85). With no followed entity, `UpdateCamera` re-clamps the pivot onto the terrain + 10 m every frame
  (:234-244, `kPivotVerticalOffset` :23). The point is the census row's `GapAt` when it has a gap (clicking a lift with a gap flies
  to the gap). Otherwise it is the row's `FocusCenter` with zoom `FocusRadius` x `FocusZoomFactor` (at least `FocusLiftMinZoomM`).
- `focusLift(node, Null)` comes from the LiftBend problem row (code 30). If no row matches (id, top) and top is Null, the hub looks
  for a row whose sharpest bent tower stands on that node (`LiftCensusSystem.TryGetRowOfBendNode`). The camera flies to that row's
  `BendAt` at `FocusGapZoomM` (one `Hub [focus] lift bend` line).
- `editLift(entity, top)` (contract 94, the lift row's Edit): `LiftLineToolSystem.TryActivate("hub edit", type)`, the same entry as
  the lift-line tile, with the census row's lift type (any type for an untyped or mixed row). When the tool opens, the camera flies
  as `focusLift(entity, top)`. The tool starts in PickBase, whose first click on a section of that type is the section redo. One
  `Hub [editLift]` line plus the `[focus]` line. A second Edit while the tool is on closes it through `liftLineToggle` (UI side).
- `setTrailClosed(trail, closed)` (contract 94, the trail's Closed check): `TrailSystem.RequestClosed`, a features request of
  `FlagClosed` only (`TrailSystem.SetFeatures`: KeepKind, no fee change because `Fee` ignores `FlagClosed`, one undo step). The bit lives in the saved `SkiTrail.m_Flags`. An
  unchanged bit is refused as "already".
- The orbit's `m_ZoomRange` clamps the zoom (:25). Rotation x = `FocusPitchDeg` (DebugSystemSearch.cs:634). Any camera input
  releases the camera back to the gameplay controller (`EventCameraMove` → `SelectedInfoUISystem.StopFollowing`,
  SelectedInfoUISystem.cs:311, :316-341).

### Yaw

The hub keeps the heading from the camera the player is using. It reads the heading from the ACTIVE controller before
`TryMatchPosition`, not from the orbit camera. The vanilla recipe writes `rotation = (45, orbit.rotation.y, 0)` after
`TryMatchPosition` (DebugSystemSearch.cs:634, 1.6.2 :655). But `OrbitCameraController.rotation`'s getter returns its anchor's
eulerAngles (OrbitCameraController.cs:114-119), while `TryMatchPosition` writes only `m_Rotation` and the pivot (:206-221). The
anchor turns only inside `UpdateCamera` (:256/:260/:270). `UpdateCamera` runs only on the active controller (CameraUpdateSystem.cs:496,
1.6.2 :500). With the gameplay camera active, the orbit's getter returns a stale heading, and the camera would swing to it. The stale
heading is the last orbit follow, or identity on first use. The identity case is inferred from `Awake` :154 creating the anchor. The
decompile does not state it. Every `IGameCameraController.rotation` is (pitch, yaw, 0) in degrees: CameraController.cs:140-150,
OrbitCameraController.cs:114-124, CinematicCameraController.cs:84-94 (all identical in 1.6.2).

### Switcher

‹ › flies the camera. The fly belongs to the request, never to the state. Only `ApplySelectResort` calls `FocusAfterSwitch`, after an
accepted switch whose source is "ui". The arrows are `selectResort`'s only sender (HubHeader.tsx `go()`), and the dev tab has no
SelectResort kind. `Select()` itself, world selection (rule 2), the event rules 1/4/5/6 (`ReconcileResorts`) and the binding pushes
never move the camera. `FocusAfterSwitch` works like this:

- Not linked (Null): the camera stays. The view has no sign, its items can lie anywhere, and each of its rows flies on click.
- Already on the sign (`HubCameraRules.AlreadyOn`: the active controller's pivot within `KeepZoomFraction` x zoom of the sign's
  `TryGetPosition` point, and zoom <= `KeepMaxZoomM`) → the camera stays.
- Else → the focusBuilding path (`ApplyFocusBuilding`, the header pin's path: zoom max(radius x 2.5, `FocusBuildingMinZoomM`),
  heading kept, no selection).

The hub writes one "Hub [focus]" line per switch. The line holds the target, the pivot's distance, the zoom and the verdict (fly /
already on / Not linked: camera not moved). A fly that fails writes `ApplyFocusBuilding`'s WARN instead. Rapid clicking flies once per accepted click,
because each click is a request. A glide takes <= 0.5 s (OrbitCameraController.cs:262-266). The trigger's name and argument are
unchanged, and the UI never reads the camera.

## Auto-open

When `ToolSystem.selected` (ToolSystem.cs:101-111) changes to a live Ski Area Welcome Sign and the setting `OpenHubOnSignSelect` is
on, the hub sets `hubOpen = true` once for that selection change. The hub never forces itself closed. One field compare per frame.

## Handshake

The always-mounted `HubRoot` fires `uiHello(contract, bundleStamp)` once per UI load. The system writes one line per call: "UI hub
connected: contract N (DLL contract M), stamp ...". It writes "!!!" in two cases:

- On a contract mismatch. The panel then shows the mismatch line, the Trees foldout and the Build strip (building still works), and
  hides the statistics.
- On a stamp mismatch, unless the bundle stamp starts with "ui-" (a UI-only npm build: an info line).

The DLL's stamp is `SkiResortMod.BuildStamp.Value`, generated into obj/ by the csproj target `SkiBuildStamp` ("no-ui" when built
without the UI).

## Phase (Mod.cs)

UpdateAt UIUpdate, registered after `SkiRunCatalogSystem` and `SkiResortStatsSystem` (add order, UpdateSystem.cs:158-161). Each
frame runs catalog → stats → hub, so the revisions this system reads are this frame's. It runs every frame, paused included
(UIUpdateSystem.cs:17-20, SystemOrder.cs:67). gameMode => Game. The system calls `base.OnUpdate()` (UISystemBase.cs:39-46), although
it registers no update binding.

## Piste map

This system only exposes what `SkiPisteMapSystem` reads every frame:

- `PisteMapVisible`: true when all of these hold:
  - armed
  - not disabled
  - the UI answered uiHello with this DLL's contract (`HubContract`)
  - the hub is open
  - the toggle is on
- `ShownSign` (= the selected resort)
- `HoveredRun` (validated)

The toggle is session-only (on at every load, `setPisteMap` / the dev tab's `TogglePisteMap`, one "Hub [piste]" line each).
`m_UiContractOk` is not reset by a load: the UI module outlives a city load.

## House contract

The house contract has these parts:

- A "created" line.
- One "Hub: ARMED" line per load, listing every constant and the item costs.
- A one-shot "!!!" catch. It closes the hub and pushes contract = `ContractAbsent` (0), so the UI shows its "not connected" notice
  instead of launchers that silently do nothing (`OnGamePreload` pushes `HubContract` back). It refuses every trigger until the next
  load. The system logs each refusal, but a hoverRun only once per load, then counts it.

There is no per-frame managed allocation or string formatting. Per frame, the system does only these things:
- a few field reads
- ValueBinding updates on structs, bools and an Entity
- revision compares
- rule 7's pass flag
- a launch-state watch while a hub-launched lodge is on the cursor

The system builds strings only on events.

The system logs one line for each of these events:
- a trigger (hoverRun is counted instead)
- a hub open/close
- a launch
- a selected-resort change
- a follow

The dev tab and the DUMP count array pushes. The system logs a push only when an array's row count changed. A content refresh (snow,
guests, scores) can move a live revision twice a second while the panel is open. A line per such push would be a flood. The ARMED
line names expected / pending / not-offered items. Launches name the item id ("Hub [launch] lodgeMid -> ...", "!!! Hub upgrade launch
(school): ..."). The DUMP's build line marks not-sent items, and its tool line reads "upgrade launch: ...". `BuildItemIds` (the dev
tab's launch buttons) lists all ids.

## DUMP

The DUMP comes from the dev tab or the hub's `dumpHub` trigger, at event time only. It lists these parts in order:

1. This system's state.
2. The stats system's state.
3. The piste map's state.
4. The census.
5. The infoview.
6. Citizen presence.
7. Station power.
8. `LodgeRoadSystem.AppendDump` (`AppendLodgeRoads`). The DUMP resolves it with `GetExistingSystemManaged` at DUMP time, like
   `m_PisteMap`. A guard makes a throw land in the DUMP text and never close the hub.
9. The catalog.

## Near HubContract

Bump the contract number here and in bindings.ts (`HUB_CONTRACT`) together whenever a binding, trigger, field or meaning changes.
Appended fields and bindings by contract:

- 220: LiftRow appends `below` (Entity: the row of the lift that ends at this lift's base station, front to front. Null = none). The Lifts view
  shows the two together, with "Mid station" between them. It also appends `sights` (a gondola that runs for sightseers off-season).
  And `summer`: the lower lift of a pair, 1 = open in summer, 0 = closed, -1 = any other lift. New trigger `setLiftSummer` (the lower lift, open).
  `POWER_CAUSE` appends `LowerLift` = 4: a fed upper base without power.
- 5: `CityStats.tripPlanner` and `tripPlannerBlocksSkiDays`.
- 6: the 25-row `SkiCatalog` build table, PROBLEM 23-25, LiftRow type / seats / speedMps, the ResortLive lodge-ladder fields.
- 7: ResortLive `passesSoldSeason`, `passIncomeSeason`, `passHoldersThisMonth`, `passHoldersLastMonth` and CityStats
  `bookTicketsAsFees` and `passShare`.
- 8: ResortLive `lessonsThisMonth`, `lessonsLastMonth`, `lessonIncomeMonth`, `passesPreSeason`, `passIncomePreSeason`,
  `cityIncomeEst`.
- 9: `CityStats.month` (the calendar month 0..11 the guest ledger counts).
- 10: the `history` binding (one `HistoryArea` row per live ski area, parallel monthly series oldest → newest with the month in
  progress last).
- 11: `netMonth` / `netEstimated` change meaning: all income booked this month incl. passes sold and lessons - all costs, the same
  as History's months. ResortLive appends `passIncomeMonth`, `passIncomePreMonth`, `lodgeIncomeMonth`, `liftChargedMonth`,
  `runCostMonth`, `buildingsSoFar`, `wagesSoFar`, `monthShare`.
- 12: the `liftLine` value binding (`HubLiftLineState`) and the `liftLineToggle` trigger (`LiftLineToolSystem` on / off).
- 13: RunLive appends `snowDepthCm` and `gunWhy` (the run tooltip says why a run is open or closed and why its snow guns run or not).
- 14: the `grade` value binding (`HubLiftLineState` reused: available / active / state) and the `gradeToggle` trigger
  (`CatTrackGradeToolSystem` on / off).
- 15: HistoryArea appends `snowDepthCm` (the run snow depth at each month's roll, whole cm, -1 unknown, T142 B7b, history element v2).
- 16: the `grade` binding and the `gradeToggle` trigger are REMOVED (2026-10-24). The Cat track tile opens the cat track tool
  (`CatTrackGradeToolSystem`, which grades and builds the run in one action) through ApplyLaunch. The tile lights while the tool is
  active (ActiveItemIndex), the same pattern as the lift-line tiles. There is no area-tool fallback, because every cat track is
  tool-built. RunLive.openState loses Unsuitable (3). A rated cat track is always Green (SkiRunRatingRules.CatTrackBand), so it
  reads Closed / Partly / Open.
- 17: the `quickRuns` value binding (`QuickRunsState`, with `QuickRunsCluster` rows) and the triggers `quickRunsToggle` and
  `quickRunsSet(key, value)` (the experimental Quick runs tool, QuickRunsToolSystem.md).
- 18: QuickRunsState appends `treesCost` (what Plant will cost: the ready tree preview's Temp m_Cost per planted tree times
  `plant`, 0 without a ready preview). The hub's tree counts line shows it, so a planting is never charged unannounced. Also in 18:
  the `deleteCatTrack` trigger (Entity, the cat track row's trash, DECISIONS 423b). The hub queues it and applies it in OnUpdate
  through CatTrackGradeToolSystem.DeleteTrack.
- 19: the `catTrackDeleteMode` value and the `setCatTrackDeleteMode(bool)` trigger.
  - `catTrackDeleteMode` is a bool: the cat track tool is open AND in Delete mode. The hub pushes it in OnUpdate, so closing the
    tool or picking another shows it off.
  - `setCatTrackDeleteMode(bool)` is the Runs tab's Delete cat tracks chip: on opens the tool if needed, then its Delete mode (field
    test 2026-10-26b). The hub queues the trigger and applies it in OnUpdate.
- 20: QuickRunsState appends `rejects` (int[8]: the scan's reject histogram in the player's buckets, QuickRunsRules.RejectBuckets).
  The values are zeros unless the scan has a result. The Quick runs part shows the top three as "N lines dropped: ...".
- 21: QuickRunsState appends `sitePercent` (int, the region's mean terrain grade in whole percent, -1 unknown). It also appends
  `siteTier` (int, QuickRunsRules.SiteTier: 0 unknown, 1 Gentle, 2 Steep, 3 Very steep, 4 Beyond). See DECISIONS 443. The Resort Planner part draws
  one plain line (hubText QUICK_SITE_TEXT) under the region line and beside the mix line.
- 22: Resort Planner v2 (A7): QuickRunsState appends `pods` / `lifts` rows and `plan` (QuickRunsPlan). `quickRunsSet` gains `lifts`,
  `home`, `pod`, `lift`. The integration branch carries this bump from the A7 merge, so its gates stay green. Re-bump if main takes
  22 first.
- 53 (1.0.2, r2/hub-fixes). Corwen playtest fixes T230, T231, T236 to T239, T241. All changes append.
  `MergeCardState` gains `affordMask` (bit t = the city can pay `charge[t]` now, `SkiMergeSystem.CityMoney`). The tier fee shows in the
  warning color and the Merge button is off while the chosen tier is not payable.
  The merge card now shows beside the game's panel only while the hub is open, the merge overlay is armed, or the building is merged
  (`MergeCardMayShow`). Before, it showed for any mergeable building once a sign existed.
  `SEASON_HINT.ClosedForSummer` = 7. `HubRules.Season` returns it, instead of `TooWarm`, when the area is off-season
  (`OffSeasonStaffSystem.IsOffSeason`: no run open for 12 game hours, whatever the staff setting says). Never while `openSeason` is
  true (108). It is not in `SEASON_HINT_WARN`.
  The status slot shows its word, not the snow numbers.
  `ResortLive` gains `lodgesOffSeason` (our lodges the resort closed, `OffSeasonStaffSystem.IsClosedByResort`: the Inactive policy with
  `CloseMarker`) and `schoolOffSeason` (the same for the ski school). `HubProblemInput` gains `OffSeason` and `LodgesClosedByResort`.
  While the area is off-season, those lodges are no `LodgesAllOff` or `LodgesSomeOff` row. A lodge the player switched off still is.
  The Overview says "Lodges closed for the off-season: N" as a plain line. The school row says "Closed: off-season". A merged building is
  never closed by the resort, so its "Deactivated" state is unchanged.
  Ticket price text, one truth: full demand up to 40, plus the best lodge's tolerance (chalet 20, summit and grand 40). The price applies to
  residents and tourists alike. Only a season pass holder skips it. The reach of the Welcome Sign is a straight line from the sign. The
  merge reach (`SlopesideMaxM`) is measured from the runs and lifts, not the sign.
- 54 (r2/hub-views, T240, 1.0.2): the new trigger `setTicketPrice` (int). The Money view has a price stepper (– / +) on its price line.
  C# snaps the price to the Options slider (0 to `TicketPriceMax` 500, step 5, `SkiMoneyRules.SnapTicketPrice`). It writes `LiftTicketPrice` and calls
  `ApplyAndSave`, so the Options page and the options file show the same value. One price applies to every ski area. The stats read the
  setting at each pass, so `city.ticketPrice` follows. The UI shows the asked price at once. It falls back to the binding after 3 s if C#
  does not answer. A "Full demand up to" row under it shows `priceFullWith(priceTolerance)`. No field changed.
- 52 (r2/hub-ui had 50. The r2 merge renumbered it after r2/tourism 50 and r2/sync 51.) The snow report (T200, SkiSnowReportSystem). The design is in docs/research/post-release-round2/T200-snow-report.md.
  `ResortLive` gains `snowReport` (`SnowReport`). `known` is false without a run outline. `baseM` and `summitM` are the lowest and highest
  outline node of the bound runs, cat tracks excluded. `tempKnown`, `baseTempC` and `summitTempC` are the temperatures now.
  `baseDepthCm` and `summitDepthCm` come from the newest snow-map snapshot (-1 means none). `baseNew24Cm`, `summitNew24Cm`,
  `baseSeasonCm` and `summitSeasonCm` come from the climate (-1 means unknown). `seasonFirstMonth` is 1 to 12.
  The Not linked row writes `SnowReport.Unknown`. The new value binding `snowCard` (`SnowCardState` {shown, report}) is always observed,
  like `busCard`. It draws the card beside the game's panel for a selected Welcome Sign (`SkiCatalog.IsSign`). It needs no stats Demand.
  The card is a Summit and Base board (layout A, DECISIONS 668). The status tooltip lists the same report last. Nothing is saved:
  the date gives the snowfall again after a load.
- 48 (1.0.1, T211 / T212): `ResortLive` appends `bandsWhenOpen` (int, `SkiResortScore.Result.BandsWhenOpen`, -1 without a score).
  It holds the `varietyBands` bits plus 8 for a cat track, over the member runs that count while open. `VARIETY_BAND.CatTrack` = 8.
  A bit in `bandsWhenOpen` that `varietyBands` lacks means: such runs exist, and none is open. The receipt then says "open green run".
  PROBLEM 25 (SchoolNoGreenRun) `detail` 1 means: the school's run (a green piste or a cat track) exists, and none is open.
- 49 (1.0.1, T220 follow-up, bridge pass r1d): `RUN_GUN_WHY.Held` = 6. While the injection runs, a cat track's `gunWhy` reads its
  made-snow model (`HubRules.TrackGunWhyOf`). The values:
  - Making: the guns cover some of it by the air now and build.
  - DepthReached: the pack is at the gun stop depth.
  - Held: no gun share, and the protection spell holds the made snow. Never sent since T222 (round 2: no hold). The enum value stays for the contract.
  - TooWarm: no gun share and no hold.
  The day-mean rule (`CatTrackGunsCanRun`) said "too warm" while the guns built and "making" after they stopped. With the
  injection off, the day-mean rule stays.
- 50 (1.0.2, T226 / T225, DECISIONS 666, 668): `CityStats` appends `tourismBonusPct`, `tourismBonusSumPct` (floats, percent),
  `tourismBonusCapPct` (the Options cap, 0 = off) and `touristsDayMean` (-1 until 3 game hours are sampled). `ResortLive` appends the
  area's bonus part (`bonusPct`, `bonusSizePct`, `bonusLiftLines`, `bonusTierPoints`, `bonusOpenSharePct`, -1 without a score) and its
  merged hotels (`hotelGuests`, `hotelRented`, `hotelRooms`, -1 without one). Source: `ResortTourismBonusSystem`, `HotelRentersOf`.
  The Guests view's "Tourists drawn" estimate row is gone (the `estKnown` / `estTourists` fields stay on the wire, unused by the UI).
- 51 (1.0.2, T229, r2/sync): the `sync` binding (`SyncState`: ready, areas, open, sign, rows, running, done, failed, total) and the
  triggers `syncCard`, `syncInclude`, `syncKeep` and `syncRun`. Number 50 is r2/tourism's. See EngineNotes/SkiSyncSystem.md.
- 55 (1.0.2, T249, r2/sim). PROBLEM 20 (SkiDaysCannotReach) `detail` is the dominant
  failure cause, `REACH_CAUSE` (C# `SkiDayRules.ReachCause`). Values: 1 no route, 2 stuck on the way, 3 never left home, 4 out of time,
  0 no clear cause.
  The tip names that cause (StatusBlock `reachTip`). No field was added. The meaning of `detail` on row 20 is new. See EngineNotes/SkiDayRules.md, "Reach causes".
- 56 (1.0.2, r3/sliders, DECISIONS 677): `CityStats` appends `passPrice`, the Options `SeasonPassPrice` in money (20..3,000, step
  20). The contract adds the `setPassPrice(int)` trigger for the Money view's season pass slider. C# `ApplyPassPrice` clamps it with
  `ClampPassPrice` and saves the options file. The ticket price and the pass slider commit on release only.
- 57 (1.0.3, R3-B, r4/dest-pass): `CityStats` appends `seasonFirstMonth`, the ski season's first calendar month 1..12
  (`SkiClimateCalendar.SeasonFirstMonth`). For a December winter it is July. 0 means not known. The Money view's pass sale line
  (hubRules.saleWindow) names its months from it. No trigger was added.
- 58 (1.0.3, T258, r4/dest-pass): `ResortLive` appends `priceTurnedThisMonth` / `priceTurnedLastMonth` after `passHoldersLastMonth`.
  They count the people of game-sent tourist parties that walked away at the ticket price. -1 means unknown. The counts are ledger
  Entry fields, not the saved month, so they restart at a load. The Guests view's "Turned away by price" row shows them. No trigger
  was added.
- 59 (1.0.4, T266 / T267, r5/polish): `ResortLive` appends `passesSoldMonth` after `schoolOffSeason`. It is the ledger's count of passes sold
  this month (-1 unknown). It is the count behind the Net's pass row (`passIncomeMonth`). That money also holds destination day fees.
  The meaning of `priceTolerance` changes. It now comes from `SkiDaySystem.TryPriceToleranceOf`. The ski days and the destination pass
  use that value: the area's best passing lodge. A closed lodge no longer zeroes it in the off-season. It is -1 (unknown) before the area's
  first ski-day pass after a load, and with ski days off. Before, it came from the score (active lodges only, 0 without a result).
  The Finances demand word shows "–" while it is -1. The destination line shows "–" for its share. No trigger was added.
- 60 (1.0.4, T253, r4/slope-overlay): the `slopeOverlay` value binding (bool, `SkiSlopeOverlaySystem.IsOn`) and the
  `setSlopeOverlay(on)` trigger for the Runs tab's Slope colors chip. The trigger goes through `RequestKind.SetSlopeOverlay` to
  `SkiSlopeOverlaySystem.RequestSet`, which saves `ShowSlopeOverlay` like the toggle key (unbound by default). Panel binding, no Demand.
  See EngineNotes/SkiSlopeOverlaySystem.md.
- 61 (1.0.4, T268, r5/open-rule): `RunLive` appends `snowGap` after `gunWhy` (0 none, 1 bottom, 2 partway: `RunSnowRules.Gap`,
  set only while the top-to-bottom rule holds a measured run under fully open). It is in `HashRunLive`. The run tooltip shows the gap
  line and the Closed line drops "opens at 60 %" while it binds.
- 65 (1.1 wave-1 merge, DECISIONS 722): `LiftRiderCount` appends `skiing` after `way`. It counts the skiers who left the lift at the
  top and ski down a run on a ski carrier now (SkiRiderSystem.DayCounts). The count is memory only. A skier already on a run when a
  save loads counts from its next lap. `way` keeps only the hidden skiers. The Lifts view draws a "Skiing" row under "Riding".
  Contract 64 is L3's `liftRiders` binding (SkiResortHubUISystem.Riders.cs header).
- 71 (1.1 T317, top transfer): `LiftRiderCount` appends `topEnd` after `shared` (`LiftTopEnd`, `SkiCarrierSystem.TopEndOf`).
  0 is unknown (no top, or the skiers are off). 1 means an open run starts at the top. 2 means no run starts there, but another
  lift's base is in transfer reach, and the skiers glide to its line. 3 means neither. The "Skiing" row's tooltip names a top that leads nowhere. (T7 also bumps 70 -> 71 on r8/t7: the
  merge takes the higher number plus one.)
- 72 (1.1 wave-3 merge): T317's 71 and T7's 71 (r8/t7) together. T7 appends `RunRow.signsOff` (the player turned the trail's signs
  off) and the trigger `setTrailSigns(Entity, boolean)`. No other change.
- 73 (1.1 wave 4, R1 + R2 of the trail map terrain research): `TrailMapState` appends `spots` before `more`.
  A `TrailMapSpot` has x and y in map units, m in whole meters and a kind (0 summit, 1 base, 2 lift top).
  C# sends at most `TrailMapRules.SpotCap` spots, and `PickSpots` keeps them apart. The `shade` string keeps its shape.
  Its meaning changes: one base-36 character per cell, the tone step x 3 + the elevation band (`TrailMapRules.Shade`).
  trailMapRules.ts `shadeFill` draws each code, and the most common code is the background.
  test-hub-rules T-map.3 reads the decode constants out of TrailMapRules.cs.
- 74 (1.1 T328, R3 + R4 of the trail map terrain research): `TrailMapState` appends `relief` after `shade`, and the trigger
  `trailMapReliefFailed()` is new. `relief` is the live:// URL of the shaded relief texture (`TrailMapLiveImage.Url`).
  It is "" while the texture of the shown box is not ready, and after a failure. `TrailMapReliefSystem.UrlFor` gives the URL
  only when the texture holds the same box as the map. The UI draws the image under the SVG and skips the shade cells. The image
  fails on onError, or when it does not load in `RELIEF_LOAD_MS`. Then the UI fires the trigger and draws the cells. C# switches
  the relief off for this load and writes one log line.
- 75 (1.1 T337, trail map polish): `TrailMapState` appends `reliefMinX`, `reliefMinZ`, `reliefSizeM` and `reliefLayers` after
  `relief`. The meaning of `relief` changes: it is the URL while the relief is on (`TrailMapReliefSystem.Url`), "" only after a
  failure. The three box fields give the box the texture holds (size 0 before the first build: the UI draws plain paper, no cells).
  The UI places the image by that box, so the old image stays in its true place while a new box builds (no cells flash).
  `reliefLayers` says what the texture draws for the legend: 1 forest (`TrailMapReliefSystem.LayerForest`), 2 water.
- 82 (1.1 T351b, the lunch break in the hub): `LodgeSeatRow` appends three fields after `perMonth`. `lunchLink`: a lift station of
  the lodge's ski area is within reach (`SkiRiderSystem.LunchLinked`). `lunches`: lunches started there today, memory only
  (`LunchesToday`). `lunchOn`: the Options switch (`LunchSwitchOn`). `SkiDayArea` appends `lunches`, `busiestLodge`, `busiestLodgeLunches`, `busiestLodgePeak` (the most
  skiers eating there at once) and `busiestLodgeMin` (the minute that was first reached) after `levelsGained`. `SkiDayTotals` appends `lunches`.
  The ledger tally is `SkiResortDaySystem.NoteLunch`, called by `SkiRiderSystem.SeatLunch` (fields only, no log line, memory only: nothing saved).
  The seat rows rebuild on `SkiRiderSystem.LunchViewRevision` and the switch. Every path writes every field.
- 83 (1.1 T353a, base area, summit above the peak, secondary peaks, lowest-point mark): no field is added. `TrailMapState.baseM` now
  means the base area, not the lowest trail point. The base area is `TrailMapRules.BaseArea`: the lowest lift bottom of the cluster
  where most lifts start. Road lodges and the Welcome Sign add to a cluster's score. The hub's vertical drop is unchanged.
  `TrailMapSpot.kind` takes `Low` 3 (the lowest trail point, only when it lies 100 ft or more below the base). `TrailMapPanoSpot.kind`
  takes `Peak` 2 (a secondary peak, `TrailMapRules.SecondaryPeaks`, at most 2) and `Low` 3. Both show their height alone. Every path
  writes every field.
- 84 (1.1 T352d, roads on the trail map, after 83 of T353a): `TrailMapPanoLine.kind` takes two new values. Kind 2 is a named road
  (`PanoramaPasses.LineRoad`). Its `name` is the road's name (`NameSystem.GetRenderedLabelName` of the edge's aggregate, read on the
  main thread when a build finishes). Its `band` is the road kind (`PanoramaRoads.Kind*`: 1 major, 2 highway, 3 access road). Kind 3
  is a painted building near the resort (`LineBox`): four corners, no name, band 0. Both carry `Entity.Null`. The fields do not
  change. Every path writes every field.
- 85 (1.1 T353b, places on the trail map): `TrailMapState` appends four fields. `places` holds the Plan's place rows. `panoPlaces`
  holds the place rows of the shown panorama (empty without one). `lotSpaces` is the area's lot and garage spaces. `streetSpaces` is
  its street spaces. A row is `TrailMapPlace` {x, y, facts, spaces, members, kind, rank}, in map units, sorted by rank
  (`PanoramaPlaces.MergeRows`). `facts` uses the `TRAIL_MAP_FACT` bits. The places are our lodges, school, patrol huts and depot.
  The census lot groups of 10 or more spaces are places too. So are the vanilla hotels, clinics, restrooms and stops of the places scan.
  The map signature now holds the grading scheme and the unit setting. A switch with the map open rebuilds the map. Every path
  writes every field.
- Problem code 39 `DepotNoLine` had no contract step. Nothing sends it any more, and the number stays taken.
- 129 (out of time): problem code 38 `SkiDaysOutOfTime`. Many guests of the last day ran out of time on the way, by any way to travel (`SkiDayRules.ManyTooLate`).
  Its `subject` is the sign. It stands for row 20 when that row has the cause 4 (out of time). No field was added.
- 128 (budgets): `ResortLive` ends with `budgets`, 16 parts of 1,000 (`SkiBudgetRules.Shares`). The first 8 are residents by budget (0.7 to 1.4), the last 8 are tourists.
  The demand words, the full prices and the track colors are the average over them. An empty array means not known, and the hub shows the plain curves.
- 127 (room without parking): `ResortLive` has `skiDaysRoom` after `passTicket`. It is the capacity at once without the parking term
  (`SkiDayAreaView.Room`), -1 unknown. The state (Full or Room) reads it, because full lots hold back only guests who drive.
- 175 (regrade): `DrawRun` ends with `regradeTo` (the band the picked trail can be regraded to, 0 no offer), `regrade` (`RegradeStage`),
  `regradeEarth`, `regradeDepth`, `regradeCost` and `regradeWhy`. `pickedRefund` and a trail row's `refund` = what its delete gives back. `setDrawRun "regrade"` writes 1 = show the plan, 2 = build it, 0 = back.
- 176 (delete a lift): the trigger `deleteLift` (lift, top): the whole line and its stations (`SkiLiftDeleteSystem`).
- 177 (ski bus): the binding `busStops` (`BusStopRow`, one row per Ski Bus Stop with known data) and the trigger `busUnits` (stop, buy).
- 184 (short cards): `BusStopRow` gains `dayTrips`, `nowMin`, `homeName`, `trips` (`BusTrip`, one row per bus of the board, `SkiBusTripRules`) and `spots` (`BusSpot`, where the buses are). `BusChoice` gains `name`, `BuildingRow` gains `street`, the street address of a Ski Bus Stop without a name of the player's.
  `BuildingCardState` ends with `bus`, the same row as `busStops` has, so the card facts 41 to 60 are gone and their numbers stay free. The lodge card has the facts `SeatSplit` (62), `SeatPeak` (63) and `NoLunchLink` (64, no lift station near a lodge without a road). `ResortLive` gains the parts of the attraction after `terrainSum` (`HubRules.AttractionParts`): whole points that add up to `attraction`.
- 183 (stars everywhere): `ResortStarsArea` ends with `uses` (`StarUse`: `STAR_PART`, the open `STAR_NEED` it helps with its numbers, and how many lifts or trails are too short to count. The rule is `ResortStarRules.UseOf`). `STAR_NEED.Lit` (19) is no need of a star: it stands for the lit trails that night skiing asks for. New: the card fact `StarNeed` (61), the specialty `ByBus` (9) and the season goals `BusGuests`, `Groomed` and `Avalanches` (20 to 22).
- 182 (ski bus in a traffic jam): `BusStopRow` gains `stuck` and `slowHome`. New: the card facts `BusStuck` and `BusSlowHome`, and the reason `BUS_WHY_NOT.Traffic`, the only one with which the next bus still shows (tomorrow's). `PROBLEM.BusTraffic` (46) is one row per area, for a stop without a bus today or with all its buses stuck (`SkiBusCardRules.HeldUp`). `detail` 0 = no bus today, else the number of stuck buses.
- 181 (drop-off card): `BusStopRow` gains `dropOff` and `fromStops`. New: the card facts `BusNextHome` and `BusFromStops`, and the reason `BUS_WHY_NOT.NoStop`.
- 180 (park and ride): `BusStopRow` gains `cars`, `spaces` and `station`. New card facts: `BusCars`, `BusSpaces`, `NeedsBusParking` and `BusOneTrip`.
- 179 (ski bus board): `BusStopRow` gains `free`, the free seats on the next bus, and the card fact `BusFree` shows it.
- 178 (ski bus routes): `BusStopRow` gains `home`, `kept`, `routeStops`, `rideMin` and `choices` (`BusChoice`). New: the trigger `busRoute` (stop, home:
  Null = its own buses), and the card facts `BusShared` and `BusRouteStops`.
  The numbers and the buy come from the bus system through `SkiBusDesk` (`SkiBusCard`): a number below 0 is not known and has no line.
  `CARD_FACT` 41 to 49, `BUS_WHY_NOT`, `BUS_DAY`, problem codes 43 to 45. `RIDER_STATE.Bus`, `SKIER_PLACE.Stop` and `doing` 17 to 20 of the
  skier card. `WalkM` of the rider plan is named in the build tile and while placing.
- 174 (Keep to): `DrawRun` ends with `target`, the hardest band a new trail may get (`TrailStrokeToolSystem.TargetBand`: 0 any, 1 Green,
  2 Blue, 3 Black). `setDrawRun "target"` writes it. It is kept for the session and never saved.
- 173 (trail rating): `RunRow` has `easier` after `steepestPct`. The band is easier than the ground of the steepest pitch
  (`RatingBandRules.Easier`). A band that is kept from an old run and a cat track never set it.
- 172 (snowmaking order): `snowOrderMove` takes a step in place of up / down: -1 one place earlier, 1 one place later, 0 to the front
  (`SnowCapacityRules.Move`).
- 171 (skier of a record): `RecordRow` ends with `subject` and `skier`. `subject` is the lift, the trail or the place, and for `Vertical` the citizen. It is Null when that is gone.
  `skier` is always a vanilla `Name`, an empty `CustomName` for the other kinds. The trigger `selectSkier` (citizen) selects a citizen and starts the game's follow camera.
  The camera goes to the citizen's body or to the building it is in. A citizen who is gone, dead or without a position is refused.
- 169 (snow of an avalanche): `RecordRow` has `volume`, the snow in m³ (`AvalancheLookRules.VolumeM3`). It is 0 for the other kinds and for a row from before
  the volumes. The kinds 14 to 17 are new: trees lost, costliest avalanche, largest one by a blast and biggest close call.
- 168 (snow load): the binding `snowLoads`: one row per trail with a high snow load (`SkiHazardSystem.Loads`), with what its slide reaches. `names` has the first 3 buildings. The
  trigger `snowLoad` (trail, `LoadHold`) orders the blast or keeps the trail closed. A held trail sends `hazardUntilMin` -2.
- 167 (records): new binding `records`, rows of `{ sign, kind, month, value, extra, before, name }`, one per kind of record and ski area. `sign` is Null for the avalanches
  outside the ski areas. News kind 10 `Record`: `key` is the season times 32 plus the record kind, `count` the value, `total` the `extra`. The trigger `closeRecordNews` (sign, key) removes its row.
  `name` comes from the hub's lift and trail rows, only outside the ski areas from the game's label. The kind `NoInjury` has no row while avalanches cannot injure people.
  With more than 12 days a year, a month is no day. The busiest day then has no record, and the rides come from the day ledger only.
- 166 (mid station at an angle): `liftLine` has `midStation`: "left", "straight" or "right", or "" for no offer. The offer needs a gondola
  station on the game's tool and a station in the city that could be its other half. It is "" too while a loose line end is in reach. The trigger `liftMidStation` sets it (`MidStationSnapSystem.Bend`).
- 165 (Smooth rolls): `DrawRun.smoothRolls` after `evenSlope`, and the `setDrawRun` key "smoothRolls". It is the option `CatTrackSmoothRolls`. Each of the
  two checks turns the other off.
- 163 (climbs on foot): `runs` rows have `climbM` after `undo`: the height skiers climb on foot on a trail or cat track (`TrackClimbRules`), whole meters, 0 = none.
- 161 (what fills a month): a month of `resortStars` has `fullBy` (`SkiDayLimit`): what set the room when the area was full last. `full` counts
  daylight only (`DaylightRules.FullWeight`).
- 160 (avalanche cannons): `buildings` rows have `idle` (`CannonIdle`): why a cannon fires for no trail. `units` of a cannon is the number of trails it
  fires for. The building card has two more facts (39, 40).
- 159 (trails without cat tracks, what comes after the build): `resorts` rows have `catTracks` (of `runs`), and `rated` and the bands
  leave them out. `resortLive` has `catTracksOpen`, `catTracksPartly` and `catTracksClosed` (of the three run counts). Each text that
  counts trails shows runs minus cat tracks (hubRules.ts `trailsOf`, `trailsBySnow`). The rules still read the run counts. A plan sheet row
  has `need` (`SHEET_NEED`) and `station`: what the base station of a built lift lacks.
- 158 (news seen): trigger `newsSeen`, the News page shows. `SetOpen(false)` ends `fresh` only after it, so a closed hub without a look at the page
  keeps the entries new.
- 157 (news): binding `news`, the entries of `SkiNewsSystem` (saved, `SkiNews` on the city), the newest first. `kind` = `SkiNewsKind`, `fresh` =
  new for the player, `month` and `key` as saved. Guests and money of a season are not in it: the hub
  reads them from `history`, so they equal the season page.
- 156 (hints for today): `hiddenHints` rows have `until` (month key, -1 = the next day) and `counts` (-1 = none), one number per id. `hideHint` is
  (sign, id, count). The hub shows a hint again when it counts more than at the click. The ids `p33` and `p34` are put aside for the ski day only.
- 155 (what the stars need): `resortStars` rows have `waits` and `months`. With `waits` old runs wait for their conversion, so there are no needs.
  `months` holds the newest months with guests, at most four, as `{ month, guests, open, full, good }`. `STAR_NEED` has more kinds, one of them for
  each trail color. `seasonGoals` rows have `from`: the month from which the goals of a coming season count.
- 154 (season goals and specialties): new binding `seasonGoals`, one row `{ sign, season, goals, last, crowdDue }` per ski area with goals. `goals` and `last` are rows of
  `SeasonGoalRow` `{ kind, goal, now, holds, reached, atEnd }`. `kind` is `SeasonGoalKind`. `last` is the season before, empty in the first one.
  `ResortStarsArea.specialties` = what the area is known for (`Specialty`, at most two).
- 153 (plans to pick from): `quickRuns.choices` lists up to three plans, smallest first. An entry has size, picked, lifts, trails, count by band,
  euGreen, price, skiers, tooDear and waits (lifts whose towers need fitting by hand). Its `map` holds 8 SVG path texts (`PLAN_MAP`). It is empty without a preview. `choiceEdited` says that the player
  switched lifts or trails since the pick. `density` is gone, and `quickRunsSet` takes
  `plan` in its place. The money moves without a tool revision, so `ChoicesShort` is part of the push test.
- 152 (gondola with a mid station): `LiftRow` has three new fields at its end. `below` is the lift whose top station feeds this base. `sights` = runs for
  sightseers in summer. `summer` = 1 open, 0 closed, -1 any other lift. `POWER_CAUSE` has `LowerLift` = 4. New trigger
  `setLiftSummer(lift, open)`.
- 151 (trail tool, build on release): `drawRun` has new fields at its end. `direct` is the check Build on release. `picked`, `pickedName` and `pickedKind`
  are the trail the player clicked, and `op` is the act that waits for a press on it. `setDrawRun` has the new keys `direct`, `op` and `deletePicked`.
  One kind of trail with options: the key `ground` (`TrailGround`) replaces `catTrack` and `skiWay`, and `parkPicking` is gone. The triggers
  `setTrailGround(trail, ground)` and `undoTrail(trail)` are new. `RunRow` ends with `roadCost`, `digCost` (what a graded road costs now, -1 = it is
  one or cannot be) and `undo` (the last undo step is this trail's). `joinRefused.ground` says that the reason is a trail that was not graded.
- 150 (resort stars): new binding `resortStars`, one row `{ sign, stars, needs }` per ski area with a score. `needs` is what the next star needs, rows of
  `StarNeed` `{ kind, now, goal, months, monthsNeeded, done }`, none at five stars. `kind` is `StarNeedKind`. `ResortLive` has `bonusStars` after
  `bonusTierPoints`: the stars that count now (`ResortStarRules.Holding`). `bonusPct` includes them, `tourismBonusSumPct` does not.
  `SeasonWatchMonth` ends with `rides`. `SeasonReportArea.card` = the season whose card waits (`SeasonReportRules.CardSeason`), -1 = none.
  `ResortLive.ticketWaits` = the automatic ticket starts there with the next season.
  `CityStats.ticketAuto` = the Options `LiftTicketAutomatic`. While it is on, `ticketPrice` is not in use and `areaTicket` has the price.
  `setTicketPrice` turns the switch off, and on with a price below 0.
- 149 (avalanche morning): new binding `avalancheMornings`, one row per ski area whose trails wait for the morning control, or whose dangerous
  trails no patrol covers (`SkiHazardSystem.Mornings`). `quiet` rows are for trails that will close later that day. It is always observed, because the launcher shows a mark. New trigger
  `avalancheMorning(sign, choice)`. `SKI_DAY_EVENT` has `AvalancheBlast` (25).
- 148 (hotels and the building card): new binding `buildingCard` { kind, building, area, item, action, payable, lines }, always observed. Its lines are { slot, fact, a, b, c }. SkiMergeSystem.md, "Hub: the building card", has the rules.
  New panel binding `hotels`: rows of { sign, building, name, rented, rooms, people, skiing }. `mergeOverlay` has `hotels` after `tooSmall`.
  New triggers: `makeLodge (Entity)` and `stopLodge (Entity)`. Gone: the bindings `mergeCard`, `mergedLodges`, `busCard` and `staffCard`, the triggers
  `mergeBuilding` and `unmergeBuilding`. The bus card could not show, because no guest went to a stop at that time. The staff card is a line of the building card. `ResortLive.hotel*` count every hotel of the area.
- 147 (one lift tile): `toolFacts` has `perHour`, the skiers per hour of the drawn lift (`LiftPitchRules.RatedPerHour` at the design pitch), -1 = none.
  `cost` of a lift is now an estimate with the stations its open ends take (`LiftActRules.Cost`). The numbers are there from the first end on:
  the line to the cursor is a real plan (LiftLineToolSystem.Live.cs). `NoLift` names the lift item, not the base station.
- 146 (opening guide): new binding `guide` (`{ steps, lift }`, `OpeningGuideSystem`). `steps` is true until the city's first skier boards. `lift` is the base
  station of that ride for one day. `KeyHints` ends with `hub`, the key of the hub, and the hub's button observes the binding for its tooltip.
- 145 (painted mountain): two new bindings. `mountain` is `{ state, sign, url, lifts: [{ entity, top, pts }], lodges }`, sent when a picture is done or
  another area is shown. `pts` holds x, y (1/10,000 of the picture) and 1 for seen, for each station and tower from the base up. `mountainMoves` has
  one bool per lift of `mountain`, read from the hold of its loop or its tram's state. C# paints only while the UI observes `mountain`.
- 144 (several drawn trails): `toolFacts` ends with `pieces`, the drawn trails that wait for Create. `cost` is for all of them, the other facts are
  the focus piece's. 0 while a stroke is being drawn and for a lift line. The refused pieces are red on the map (`TrailPending.Blocker`, `refused`).
- 143 (build card): `toolFacts` has new fields at its end. `band`, `gradePct` and `about` are the rating of the cursor readout (`Live.Band`,
  `Live.Grade`, `Live.Estimate`). `built` counts each Create, and the panel plays one sound when it rises. `ground`, `grades` and `bands`
  are the side view (`TrailSideRules`, at most 48 parts). The tool makes it once per readout and keeps the arrays while they are equal.
- 142 (motion): new binding `hubMotion` (bool), the option `HubAnimations`. The panel adds one class while it is true, and every transition and keyframe
  of the hub stands under that class. The game has no such option (Game.Settings, index.css and index.js of 1.7.0f1).
- 141 (small card): the binding `toolFacts` is one object `{ lengthM, heightM, towers, cost, why }` for what the trail tool or the lift tool has
  drawn (-1 = not known). `why` is a `TrailRules` refusal key, `NO_SIGN` or a `LiftLineInput` plan key. It has the numbers of the two
  cursor readouts, which hide while the mouse is over the panel.
- 140 (hidden hints): the binding `hiddenHints` has one row `{ sign, ids }` per ski area with a hint the player hid on the Overview. New triggers:
  `hideHint` (sign, id) and `showHint` (sign, id). The entries are in the hidden setting `HiddenHubHints` (`HiddenHintRules`).
- 139 (lifts without power): `SeasonReportArea` has `noPower` after `findings`, rows of `SeasonFinding` with the kind LiftNoPower (5).
- 138 (skier card): new binding `skierCard`, always observed like `busCard`, for a selected citizen on a ski day (`SkierCardRules`). `worldPick` ends with `top` and has
  the kind Lift (2). New triggers: `openTrail` (trail) and `openLift` (base station, top station). Both take the world pick's way: the ski area, the hub, the row.
- 137 (pumps before the purchase): each area of `operations` ends with `gunless`, `gunlessClosed`, `gunsSome`, `gunsHa`, `feedHa`, `feedC` and
  `feedOff`. `drawRun` ends with `gunTrails`, `drawn`, `gunsHa` (-1 = not known), `feedHa`, `feedC` and `feedOff`.
- 136 (snow guns for all): each area of `operations` has `gunsCost` and `canBuyGuns`. `gunsCost` is what snow guns on the trails of `gunless` cost (0 = paid before), -1 without an offer. New trigger:
  `addAreaGuns` (sign). `drawRun.guns` is now what the tool builds with: the player's switch, else the pump house of each trail's ski area.
- 135 (closed lift): `LiftRow` ends with `costRunning`, `costClosed` and `billedClosed`. The two costs are a month while the lift runs and
  while the player has it closed (-1 = not complete). `billedClosed`: it is billed as closed by the player now.
- 134 (season report): the binding `seasonReport`, one row per ski area with a month on record (`SkiResortHubUISystem.Season.cs`).
  It has the season to name first, its result, the findings of the last season that is over, and the watched lift hours. It is sent
  again when the history, its month in progress (at most every `HistoryProgressPushS`) or the area set moves.
- 133 (T-bar): `ResortLive` has `parkLiftValue` after `parksCounted`: 4 while a T-bar serves a counted terrain park, else 0. It is not in
  `parkValue`. Every path writes it. `build` can hold the ids `baseStationTbar`, `topStationTbar` and `liftTbar` (developer builds only).
- 132 (automatic pass price): `CityStats.passPrice` 0 = automatic (`SkiPassPlanRules.DefaultEarly`, mirrored as `defaultEarly` in hubRules.ts), and
  `setPassPrice` takes the 0. `ResortLive.planOwnEarly` comes after `planOwn`:
  the next plan's early price is the area's own. False while only the rise or the months are. `passNow` 0 in a sale month
  = an automatic price that waits for the area's score.
- 131 (end of the season): `ResortLive` has `seasonOver` after `seasonMapClose`: the player's months are over by the coming morning
  (`SkiSeasonSystem.IsOverByMorning`), so from noon of the last day on. Always false with the map's months. Every path writes it.
- 130 (season months of a ski area): `ResortLive` has `seasonOpen`, `seasonClose` and `seasonOwn` after `openSeason`: the opening and the last
  month in force. `seasonMapOpen` and `seasonMapClose` are the map's own. The months are 0 to 11, and -1 = the climate has no ski season.
  `seasonOwn` = the player's own months. New trigger `setAreaSeason(sign, months)`: opening month | last month << 4. The map's own two months
  make the area automatic again. Every path writes all five fields. `operations$` keeps its shape, but `needed`, `notice`, `startMonth`,
  `open` and `gunSeason` are those of the shown ski area. `startMonth` is the month its free season ends in.
- 126 (worth of a day, pass limit): `ResortLive` has `dayWorthPct`, `passLimit`, `passesInForce`, `passLimitBy` and `passTicket` after `openSeason`. `dayWorthPct` is
  `AreaPrice.Worth` x 100 (100 to 300), -1 before the first score of the area. The hub's words and slider colors read it, so they follow
  the area's own curve. `passLimit` is the most season passes the area sells this season, -1 = no limit known. `passesInForce` is
  how many households hold one of its passes this season, -1 before the first sale run. `passLimitBy` says what sets the limit
  (`SkiDayLimit`: 1 trails, 2 lodges, 4 lifts, 0 unknown). `passTicket` is `AreaPrice.PassTicket`, -1 unknown. Every path writes all five.
- 125 (art style of the trail map): `TrailMapState` has `panoStyle` after `panoEdited` (`PanoramaStyle`: 0 Classic, 1 Alpine, 2
  Watercolor), new trigger `trailMapStyle(int)`. The number is saved per ski area (`SkiSetting.MapStyle` on the Welcome Sign). The map's pen now also
  shows for a ski area painted as one mountain, because the style row is there.
- 124 (lesson demand): `ResortLive` has `lessonDefault` after `areaLesson`: the lesson price without an own one, and demand is judged
  against it. 0 = no lessons, -1 unknown. Every path writes it.
- 123 (lesson price of a ski area): `ResortLive` has `areaLesson` and `lessonOwn` after `ticketOwn`. `areaLesson` is what a lesson costs
  there, in money: 0 = no lessons (tickets off, or the Options share is 0), -1 unknown. `lessonOwn` = the area's own price. New trigger
  `setAreaLesson(sign, price)`, and `setAreaUseDefault` takes part 3. Every path writes both fields.
- 122 (map slide line): event kind 24 (MapSlide) in `skiDay`: `count` buildings destroyed, `total` damaged, `subject` and `name` the district or street.
- 120 (Even slope): `DrawRun.evenSlope` after `skiWay`, and the `setDrawRun` key "evenSlope". It is the option `CatTrackGradeConstant`, which the
  options page hides. The check writes and saves it.
- 118 (legend of the avalanche areas): new binding `avalancheLegend` (`AvalancheLegendState`): `shown`, `computing` and the three area
  colors `small`, `large`, `veryLarge` as "#rrggbb" from `AvalancheZoneColors`. Always observed, like `busCard`. It changes only when the
  view opens or closes and when the first scan ends. Every path writes every field.
- 117 (why a lift is closed): `LiftRiderCount` has `opensMin` after `closedWhy`: the clock minute (0..1439) avalanche control lets the
  lift open. It is -1 when the lift does not wait, the time is not known, or its trails are closed by then (`DaylightRules.ControlAtLift`). `SkiRiderSystem.OpensMinuteOf` reads the frame that the graph
  pass published (`SetTopOpensAt`). The rider signature holds the reason and the minute.
- 116 (snowfall now, danger cause): `SnowReport` appends `baseSnowNow` and `summitSnowNow` (`SnowNow`): -1 unknown, 0 none, 1 light,
  2 steady, 3 heavy. `ResortLive` has `dangerCause` after `dangerLevel` (`DangerCause`): 0 none, 1 new snow, 2 warm spell. It is the
  larger danger term of the trail that sets the level. Every path writes every field. Rules: `SnowReportRules.SnowNowOf` and
  `AvalancheRules.CauseOf`.
- 115 (grooming demand): each area of `operations` appends two fields. `guestLossPct` is what missed grooming costs in guests now, in
  percent (0 = none, or not judged). `costing` has the open trails it comes from, the dearest first. A building that the resort closed off-season has the state
  Closed, not Off. Every path writes both fields. Rules: `GroomDemandRules`.
- 114 (sunset): `ResortLive` appends `dark` (the trails without lights are closed for the dark now), `unlitOpenMin` and `unlitCloseMin` (their
  hours today, -1 = no daylight today). `LIFT_CLOSED_WHY` takes `Dark` 8: the lift reads as one closed for the night. Every path writes all
  three. Rules: EngineNotes/DaylightRules.md.
- 113 (operations): new binding `operations` (`OperationsRowRules.State`): the season rule and its notice, and the prices. Per ski area it has
  what the grooming sheds and pump houses do, and the snowmaking order. `BuildingRow` appends `units`. Its new kinds are 5 (grooming shed)
  and 6 (pump house), and `monthly` is their upkeep with the bought units. `RunLive` gets `gunPct`, `gunPlace`, `groomWhy` and `groomPct` after
  `gunWhy`. `gunWhy` has three new values (7 to 9). New triggers: `operationsUnits`, `snowOrderMove`, `operationsNoticeClose`. Every path
  writes every field.
- 112 (rated capacity): `ResortRow` appends `ratedPerHour`, the sum of every complete lift, open or closed. The trail map and the poster show
  it. `capacityPerHour` stays the sum of the lifts that run. The Overview and the Lifts view show it in one shared line (`CapacityLine`). Its
  tooltip has the rated sum.
- 111 (trail map areas): the names of the painted view are part of the picture. New in `TrailMapState`: `panoNames` (their click boxes),
  `panoMask`, `panoBusy`, `panoArea`, `panoWanted`, `panoAreas`, `panoCanEdit`, `panoEdited` and `exportList`. New in
  `TrailMapLift`: `area` and `areaTop`. New triggers: `trailMapArea`, `trailMapAreaName`, `trailMapAreaPoster`, `trailMapAreaTurn`,
  `trailMapAreaLift` and `trailMapAreaReset`. Gone: `panoBack`, `panoLines`, `panoSpots`, `panoPlaces` and the Back view.
- 110 (Connect refused): `joinRefused` {trail, partly, why, shortM}: why Connect left a trail's or cat track's end as it was (`TrailSystem.JoinRefusal`).
  `why` is the key after `GradeMsg.Prefix`, "" = none. It goes with the next edit of any trail. The picked trail's rows show it.
- 109 (base areas): `TrailMapState` appends `bases`, the shown area's bases (`SkiBaseAreaSystem`). A row is `TrailMapBase` {entity, name,
  lines}. `entity` is the building the name flies to (a lodge, else a lift bottom). `lines` is the outline in map units, one flat x, y list
  per arc, not clamped to the map. The map's base height does not come from it. Every path writes it.
- 108 (open season): `ResortLive` appends `openSeason`: the calendar's open season runs (`SkiSeasonSystem.IsOpen` of the area).
  With no open trail the hub then says "waiting for snow", never "summer" or "off-season". False on the Not linked row. Every path
  writes it.
- 108 (r257 lodge jobs): `BuildingRow` appends `jobs`, `staff` and `carried`. `jobs` is the building's workplaces now
  (WorkProvider.m_MaxWorkers), -1 without any. `staff` is the people who work there at the last staff poll (OffSeasonStaffSystem.StaffOf,
  every 256 frames, so the hub waits for no hiring job). `carried` is the part of `jobs` that the lodge carries for its ski area
  (MountainJobsSystem.CarriedBy). The new `staffCard` binding has the same three numbers for the selected lodge. It shows only while
  the lodge carries jobs. Every path writes every field.
- 108 (r255): `DrawRun` appends `trackGuns` (snowmaking on new cat tracks) and `snap` (the trail tool's snapping). Both start on.
  `setDrawRun` takes `"trackGuns"` and `"snap"`. Every path writes both.
- 107 (r247 cat track mode): the cat track tool is now the trail tool's Cat track mode. `DrawRun` appends `catTrack` (the mode is on)
  and `skiWay` (its Dig only check). `setDrawRun` takes `"catTrack"` (the Mode row) and `"skiWay"` (the mode's check). The
  `catTrackDeleteMode` and `catTrackSkiWay` values and the `setCatTrackDeleteMode` / `setCatTrackSkiWay` triggers are REMOVED.
  `KeyHints` loses `catTrack`, `catDelete` and `skiWay` (the keys are gone). The Cat track tile is retired (IsRetiredRunItem).
  `deleteCatTrack` stays: SkiCatTrackDeleteSystem deletes a trail cat track or an old area cat track.
- 106 (night hours): `ResortLive` appends `outOfHours`. It is true while the area is outside its lift hours. The rule is the lifts' own
  (LiftHoursRules.OutOfHours). The close is 22:00 while a night run counts, else sunset. The trail rows read "Closed for the night" by it.
  The lifts do not decide it. It is false without a score result. Every path writes it.
- 105 (park wait): `RunRow` appends `parkWait`, `parkWaitNowCm` and `parkWaitNeedCm`. They say why a built park feature does not stand
  (ParkFeatureSystem.WaitOfTrail). `parkWait` is 0 none, 1 snow guns off, 2 snow. `parkWaitNowCm` is the snow under the waiting feature
  (-1 not read). `parkWaitNeedCm` is the trail's open depth. Every path writes every field.
- 104 (loose trail ends): `RunRow` appends `joinTop` and `joinBottom`: the trails the row's loose top / bottom stops short of
  (TrailSystem.LooseEndsOf, rule TrailJoinRules.LooseEnds), Entity.Null when none. New trigger `joinLooseEnd` (trail): the row's Join
  loose end (TrailSystem.RequestJoinLooseEnds, free, one undo step). A cat track's row carries them too. Its Connect grades the end stretch
  again (EngineNotes/TrailSystem.TrackEarth.md). Problem code 37 `TrailLooseEnd`: one row per area, `count` its
  loose ends, `subject` the first trail, `subjectTop` the trail beside it, `detail` 0 top / 1 bottom. An end that skiers pass as it is does
  not count (SkiLinkRules.Passes). The row's click goes to the next such trail. Every path writes every field.
- 103 (season lodge base): `ResortLive` appends `lodgeSeason`: the season of the lodge base (SkiResortScore.LodgeSeason).
  0 is full and 1 is summer with a lift running. 2 is spring, 3 is the fall, 4 is summer with no lift running, 5 is a winter
  with no counted run. Seasons 2-5 draw OffSeasonLodgeShare of the winter base. The receipt label names the season. -1 is
  unknown. Every path writes it.
- 102 (r152 season hold): `ResortLive` appends `liftsHeld`: of `liftsCounted`, the lifts held for the season while every trail is
  closed (SkiResortScore Result.LiftsHeld, SkiResortScore.LiftAdds). They add nothing to the score. The receipt's Lifts row names them
  ("Not counted: N off-season"). -1 unknown. Every path writes it.
- 101 (people in line): `LiftRiderCount` loses `waitS`. The hub names the people in line (`line`). `SkiDayArea` renames `waitLift`, `waitS` and `waitMinute` to `lineLift`, `lineN` and `lineMinute`: the longest line of the day in people, -1 for none. Problem code 36 `detail` is the people in line.
- 100 (r114 signs): the value binding `signTool` {active, kinds, costs} (SignToolState) and the trigger `placeSign(id)`. Kinds are the sign
  kinds offered now. Costs are their object tool costs. Active is the kind that the vanilla object tool places now. placeSign arms a kind.
  The active kind again, or "", stops it. See SkiResortHubUISystem.Signs.cs and PlacedSignSystem.md. Every path writes every field.
- 99 (r113 pending trail): `DrawRun` appends `pending` and `pendingBlock`. `pending`: a drawn trail waits for Create.
  `pendingBlock`: why Create is off (a TrailRules refusal key, "REFUSE_MONEY", or "" when it may go). `setDrawRun` gains the keys
  "create" and "cancel" (the value is ignored): the dock's Create and Cancel cells. Every path writes every field.
- 98 (r112 picking): the value binding `worldPick` {seq, kind, entity} (WorldPick, kind 1 = a trail).
  A plain world click on a trail (SkiWorldPickSystem) switches the shown area, opens the hub and moves seq.
  HubRoot (always mounted) turns a new seq into the Trails view with that trail picked (hubState.ts applyWorldPick). The camera stays.
  `HoveredRun` also gives the world hover (the trail under the cursor while the piste map draws) after a hub row hover.
- 97: SkiDayEvent.extra (PatrolSweep: patrol staff called in from home for tonight's sweep). It feeds the sweep line's tooltip.
- 96: LiftRiderCount.feed (LIFT_FEED, SkiCarrierSystem.FeedOf: why a lift gets no riders). The Lifts row says so.
- 95 (r30 buildings, DECISIONS 821): the raw value binding `buildings` for the Buildings view (the 4th of seven tiles). A row is
  `BuildingRow` {sign, building, kind, item, number, name, state, tier, merge, monthly}. `BuildingRowRules.cs` holds the rules and the
  writer. `SkiResortHubUISystem.Buildings.cs` builds the rows. Own rows come from `SkiResortAttractivenessSystem.CopyTopLevelLinks`
  (lodges, school, patrol huts and HQs, depots, Not linked included). Merged rows come from the `mergedLodges` rows (`RefreshMergedRows`).
  `kind` and `state` are `BUILDING_KIND` and `BUILDING_STATE` (gate R17). The rows rebuild when the snapshot generation, the lodge
  numbers or the merged rows move, and every 60 frames for the states. Every field is written on every row. Nothing is saved. The UI joins
  `lodgeSeats` and `lodgeParking` by entity for a lodge's fold. The Guests view keeps only the totals of those two bindings.
  The Attraction view lost its Merged buildings fold. `mergedLodges` stays registered, but no view reads it now.
- 94: triggers editLift (lift, top: the lift tool on that lift + focusLift) and setTrailClosed (trail, closed: FlagClosed). RunRow.closed (the player closed the trail). TrailMapTrail.openState reads Closed for a player-closed trail.
- 93: the build dock. DrawRun.signs / parkPicking / parkTrail / parkTrailName, setDrawRun keys "signs" and "park" (the Park mode's map pick), binding keyHints (KeyHints: the player's own keys).
- 92: HubSkiDayState.CutOff (8) and ResortLive.cutOffRoad (the street that cuts the area off), SkiDayEvent.total and event kinds 18..20 (RoadDebris, RoadClear, PatrolSweep).
- 91: TrailMapState.panoBack (the last Panorama build found a back side), TRAIL_MAP_VIEW.Back (the back side view).
- 90: terrain parks. ResortLive.parkValue / parksCounted, RunRow.park / parkSize / parkFeatures / parkStanding / parkUpkeep, TrailMapTrail.park (0 none, 1-3 size), DrawRun.park / parkPick, triggers setTrailPark / editParkFeatures / parkAutoLine / parkClear.
- 89: ResortLive.runsClosed / liftsClosed (closures in the Trails and Lifts tiles). runsClosed also counts the open unlit trails while they are dark and the lift hours go on.
- 88: mountain hazards in the hub. ResortLive.hazardsOn / dangerLevel / patrolCoveragePct, RunLive.hazard / hazardUntilMin / hazardLevel, LiftRiderCount.closedWhy, SkiDayEvent.count and event kinds 10..15, PROBLEM.HazardClosed / HazardDebris.
- 87: RunRow.number (the saved trail number shown before the name, 0 = none or Options "Trail numbers" off). TrailMapTrail.number and TrailMapPanoLine.number (the saved number, always). TrailMapState.numbersOn (Options switch).
- 86: LodgeParkingRow.areaSpaces (the area's car spaces, each counted once).
- 81: TrailMapState.exportState / exportFile / exportFail, trigger trailMapExport.
- 79: TrailMapState.panoAzDeg (the panorama compass).
- 76 (1.1 T342, H-A day ledger): two raw value bindings, no trigger. `skiDay` (`SkiDayState` {ready, areas}) is the day ledger of
  every area. `SkiResortDaySystem` keeps it in memory only and never saves it. The day rolls at 05:00. `sinceLoad` marks a day
  that started before the load. `SkiDayArea` counts: sign, sinceLoad, skiers, skiersCapped, levels[4], noLevel[4], missingLevel,
  boarders, residents, tourists, rides, verticalM, lessons, levelsGained. Its lift and snow fields: busiestLift,
  busiestRides, lineLift, lineN, lineMinute, lastBoardMinute, groomed, groomable, openTrails, newSnowCm,
  yesterday (`SkiDayTotals`), events and moreEvents.
  `SkiDayEvent` fields: kind, minute, subject, name. The list is newest first, at most 3. The value -1 means not known yet.
  The hub pushes `skiDay` when the ledger's revision changed, at most once a second.
  `residentSkiers` (`ResidentSkiersState`) holds the city's resident skier facts. A non-Burst job over Citizen + SkiAbility
  makes them. The job runs only while the binding is observed: at the first observe, at a season change and once an in-game hour.
  `RiderRow` appends `level` (the tier, -1 not a resident) and `flags` (`RIDER_FLAG`: 1 board, 2 local) after `state`.
  `SKI_DAY_EVENT` is in the R17 enum pairs (`SkiDayEventKind`). The UI ignores all of it until H-B / H-C.
- 80 (lodge seats): the raw value binding `lodgeSeats`. A row is `LodgeSeatRow` {sign, lodge, item, number, name, road, seats, inside,
  skiers, fullest, fullestMin, sinceLoad, perMonth}. There is one row per active own lodge of every area, road and roadless.
  A merged building has no row.
  `SkiResortHubUISystem.Seats.cs` builds it from the attraction snapshot and `SkiDayLunchShareSystem.TryGetSeat`. The numbers are vanilla's:
  `LeisureUtils.TryGetProviderCapacity` (seats), the `LocationVisitor` length after the lunch trim (inside), `ParkVisitorCounter` through the
  district panel's formula (perMonth). The lunch job reads them (read-only lookups, no sync point). `fullest` and `fullestMin` are memory only
  and roll with the day ledger at 05:00 (`SeatRules.SeatDay`). The value -1 means not known. Panel binding, no Demand. Nothing is saved.
- 77 (1.1 hub life, Welcome Sign fold): `ResortLive` appends `signPanel` (`SignPanel`) after `winterEnd`. It holds the Welcome
  Sign building only, not the area: efficiencyPct, jobs, filled, eduJobs[5], eduFilled[5], upkeepMonth, wagesMonth and factors.
  `SkiResortStatsSystem.SignPanelOf` makes it with the formulas of the game's own panel sections (EfficiencySection,
  EmployeesSection). `HubRules.SignFactorRows` gives the factor rows (`SignFactorRow` {factor, pct, result}), sorted like the game.
  Every path writes every field. The value -1 means not known (not linked). Nothing is saved.
  `ResortLive` also appends `terrainSum` after `signPanel`: the score's S before the square root (`SkiResortScore.Result.S`). The
  Terrain fold shows it in its diminishing-returns line, so the UI computes nothing. -1 without a result.
- 69 (1.1 S1b, run graph): `RunLive` appends `runEnd` after `snowGap`. `SkiCarrierSystem.EndOf` gives it (`RunEnd`).
  0 is unknown. 1 means the run's end leads back to a lift. 2 means it leads nowhere, and skiers who finish it go home.
  The run tooltip of a served run names such a dead end.
- 68 (1.1 T5 third round): `ConvertState` appends `refused` (the bulldozer was refused on an old run in the last seconds).
- 67 (1.1 T5 fix round): `ConvertState` appends `undone` (the last choice was Undo conversion) and `trailsLost` (a notice count).
  Both are unreleased with 66. The lock rule asks for a bump on any shape change.
- 66 (1.1 T5, old-run conversion): the `convert` raw value binding and the triggers `convertCard` (bool), `convertRun`, `convertKeep`,
  `convertUndo`. `ConvertState` fields: phase, open, runs, done, total, corridors, networks, bowls, lost, trails, refund, bandsKept,
  featuresDropped, backupFailed, backupName, rows and more. Contract 67 adds undone and trailsLost. Contract 68 adds refused.
  `ConvertRow` fields: name, what, refund, band, shapeBand.
  A panel binding without Demand. PushConvert runs every update: it opens the hub once at a load that found old runs, converted ones
  waiting, or lost trails. Closing the hub closes the card. `convertCard(false)` also dismisses the trails-lost notice.
  `convertKeep` and `convertUndo` only set a flag. TrailConvertSystem applies it in PostTool, because a Deleted tag from UIUpdate never
  reaches the area search tree (gate UIPHASEDEL). TrailConvertSystem decides everything (SkiResortHubUISystem.Convert.cs header).
- 42: the runs-first plans (Resort Planner round, task R2-b). `QuickRunsState` loses `mix`, `liftsKnob` and `home`. `QuickRunsLift` loses
  `wantedKey` and gains `flagged`, `waits`, `overLimitTowers`. `QuickRunsPlan` loses `pods` and gains `trackKm`. `QuickRunsState` gains `tracks`
  and `QuickRunsPod` gains `tracks`. `runs`, `enabled`, `count` and `variety` count pistes only. `QuickRunsSheetRow` gains `flagged`, `waits`,
  `overLimitTowers`, `overLimitTower`, `overLimitAlongM`, `overLimitBendDeg` and `overLimitCapDeg`. See "Runs-first plans (contract 42)" below.
- 41: the plan sheet's lifts (Resort Planner round, task R1-d). `QuickRunsState` appends `sheet` (`QuickRunsSheet`: rows, running,
  index, total, stopping, toBuild, unbuilt, built, cost, notice, with `QuickRunsSheetRow` rows). The trigger `quickLiftsAct(action, key)`
  is new (QuickLiftsAction: buildAll, build, stop, clear). See "Plan sheet lifts (contract 41)" below.
- 40: the receipt's missing lines (icon scheme). `ResortLive` appends `varietyBands` (int: bits 1 green, 2 blue, 4 black or harder of
  `SkiResortScore.Result.VarietyBands`, the counted Rated runs) and `verticalShortM` (float: `HubRules.VerticalShortM`, meters to the full
  vertical bonus). Both are -1 without a score (no Result, Not linked). The Variety row's "Missing:" line and flag name the cleared bits.
  The UI never recomputes the variety rule (D10).
- 39: merge warning (SkiMergeSystem.md, Hub section). `MergeCardState` and `MergeOverlayState` append `geometry` and `reachM`.
  `geometry` is true when some ski area has a run outline or a lift station (`TryGetSlopesideBounds`). `reachM` is `SlopesideMaxM` in
  meters, for the warning text. With no geometry nothing is Near. The card shows the warning and turns Merge off. The Buildings tab
  chip shows the warning instead of 0 / 0.
- 37: merge discoverability (SkiMergeSystem.md, Hub section): `MergeCardState` appends `near` (bool: within SlopesideMaxM of a
  run outline or lift station of the area it joins, `WouldCountSlopeside`). So the card says before a merge whether the building would count. The
  Buildings tab's Mergeable buildings toggle (BuildStrip, under the building tiles) fires the same `armMergeOverlay` and reads
  `mergeOverlay` through OkFooter.
- 36: merge overlay (SkiMergeSystem.md, Overlay section): the `mergeOverlay` value binding (`MergeOverlayState` {armed, allowed,
  tooSmall}, the Merged buildings fold's chip and its tooltip counts) and the trigger `armMergeOverlay(on)`.
- 35: merge asset (SkiMergeSystem.md, Hub section). It adds these items:
  - the `mergeCard` value binding (`MergeCardState`, the card beside the game's selected-info panel)
  - the `mergedLodges` binding (`MergedLodgeRow`, the Overview's Merged buildings fold)
  - the triggers `mergeBuilding(building, tier)` and `unmergeBuilding(building)`

  This entry was contract 32 on the merge-asset branch. It was renumbered when main reached 34.
- 34: `CityStats.bookTicketsAsFees` removed (always fees, the UI never read it, DECISIONS 607).
- 33: run types R3 (DECISIONS 578). `drawRun` {active, groomed, gunSpacingM, lightSpacingM}: the Run tile's option row, active while
  the Run tile's tool is open. The trigger `setDrawRun`(key, value) has the keys "groomed" (re-activates the area tool on the natural
  or groomed prefab), "guns" and "lights". SkiRunBindTriggerSystem seeds the sliders onto a run drawn groomed before its bind
  charge. The Run tile (`runGroomed`) draws every piste. `runNatural`, `runSnowmaking`, `runNight` are no longer sent. The Run
  tile's BuildItem carries its step prices (`naturalPrice`/`PerHa`, `guns*`, `lights*`). RunRow `paidSteps` (RUN_PAID bits).
  ResortLive's run costs by feature: `costGroomingMonth`, `costSnowmakingMonth`, `costLightsMonth`, `costCatTracksMonth` and
  `haNatural`, `haGroomed`, `haSnowmaking`, `haLit`, `haCatTracks` (replacing the per-kind groomed / snowmaking / night fields).
- 32: `runReplaced` {seq, from, to}: the last run re-emitted under a new entity (SkiRunReemitSystem, the Groomed toggle,
  DECISIONS 577). seq counts replacements this load, 0 = none. HubPanel moves a focused run row from `from` to `to`. C# moves the world
  selection (`ToolSystem.selected`, SelectedInfoUISystem.cs:456-462 is the same plain write), the hover request and the bind-notice
  sign map itself (`RunReplaced`). Trigger `setRunGroomed`(run, groomed) queues the re-emit. The UI control comes with run types R3.
- 31: LodgeParkingRow `name`: the lodge's custom name from the game's NameSystem (`TryGetCustomName`, NameSystem.cs:209-212).
  `LodgeNumberRule.DisplayName` cleans it: one line, at most 64 UTF-16 units (the game's own rename field length), and a cut name
  ends in an ellipsis. "" = none. The UI shows it instead of the tier word and number. It passes it as a plain string argument
  (check-bundle R19), in the `lodgeNameLabel` class that the layout test allows to cut. A rename has no event: the game's rename
  (TitleSection.cs:48-52) only writes NameSystem's dictionary. So `PollLodgeNames` reads each row's entry every frame while the Guests
  view observes `lodgeParking`. That is one dictionary read per row, and an unchanged name is the same string reference. It logs
  `Hub [lodge-name]` on a change.
- 30: LodgeParkingRow `number` (LodgeNumberSystem.ShownNumberOf: the lodge's persisted number among its area's lodges of its tier,
  0 while it is the only one). The rows also rebuild when LodgeNumberSystem.Revision moves.
- 29: new binding `lodgeParking` (LodgeParkingRow: sign, lodge, item, carSpaces): per live sign, its active road lodges
  (`SkiLodgeParkingSystem.IsRoadLodge`) with their last census, -1 before the first. The hub rebuilds it when the snapshot
  generation or the census revision moves. It is a panel binding without Demand, read only by the Guests view (one row per lodge
  under the folds, a click flies to it).
- 28: RunRow `gunSpacingM`, `lightSpacingM`. Triggers `setRunGunSpacing`, `setRunLightSpacing` (Entity, int). The Runs view's prop
  rows act on the focused run.
- 27: BusCardState `routeM` becomes `distanceM`, the straight line the bill counts. A coach's own PathInformation
  reads 0 once it drives, and a loaded coach never ran a probe.
- 26: new binding `busCard` (BusCardState), not a panel binding: the Ski Bus card beside the game's selected-info panel, shown while
  a coach or depot is selected. That selection also turns on Demand, for the ski area's name. The card is its own component at the
  "Game" hook. The reason: a section inside the game's panel needs `moduleRegistry.extend` and an internal `game-ui/` path, which the
  gate bans.
- 25: ResortLive appends `busChargedMonth`, `depots`, `busGuestsMonth`, `busBillMonth`. PROBLEM 28-29 (`DepotNoHillLodge`,
  `DepotNoRoad`). No row uses 28 now, and the number stays taken. Build item `busDepot`, kind `depot`.
- 23: Resort Planner v2 (R3 fix round): QuickRunsState appends `canPlanAround` (bool, the census knows a lift station: gates the
  Region step's "click a lift station" hint). `plan.mountainMix` is [flat, green, blue, black + double black, 0]
  (QuickRunsPlanRules.MixPercents, same numbers as the tooltip). `plan.siteBenchHa` is a float (one decimal). A lift row's `on` means
  the lift AND its pod are on. Unshipped, like 22: renumber at the main merge.

## Plan sheet lifts (contract 41)
The Resort Planner's plan sheet (ResortPlanSheet, StationPlaceToolSystem.md) reaches the hub in two parts.

**The `sheet` field.** `WriteQuickRuns` writes it at the end of the state, inside the same function (rule R2). It does not depend on the
preview. The rows come from `ResortLiftBuildSystem.Sheet`, so they stay after the run build and with the planner closed.
- `rows` (QuickRunsSheetRow) have these fields:
  - key (the row key as a signed int), name ("P1"), typeKey (catalog id).
  - lengthM (horizontal chord of the two spots), riseM, cost (the estimate, clamped to int).
  - on, state (SheetLiftState name), step, reasonKey.
  - `step` is "building" for the lift in flight, "queued" for a key waiting in the queue, else "".
  - `reasonKey` is "" or `SkiResort.Tooltip.QUICK_LIFT_WHY[group]`. The group comes from `ResortPlanSheet.ReasonGroup`. A waiting row carries its
    own group (PLAN_TRAIN ..., BUILD_REFUSED, WAIT: `ResortPlanSheet.WaitingKey`), never GAME.
  - `total` is the run's total and a Stop does not shrink it (R1-f). `index` is `ResortPlanSheet.QueueIndexOf`.
- `running`, `index`, `total`, `stopping`: the queue. `index` and `total` give "Building lift N / M" and are 0 when idle. `stopping`
  is true after Stop while a lift is still in flight.
- `toBuild` (on and not built), `unbuilt`, `built`, `cost` (the estimate of the `toBuild` lifts): the lifts total.
- `notice`: a locale key for the latest refused lift call, "" when none. It ends after 420 frames.

**The push.** `PushQuickRuns` also compares the sheet's `Revision`, the queue's `QueueRevision` and whether a notice stands. Any change
pushes the binding. The queue revision moves with every start, step, end, stop and notice, because none of those change a sheet row.

**The trigger `quickLiftsAct(action, key)`.** The hub queues it like every trigger. `ApplyQuickLiftsAct` calls
`ResortLiftBuildSystem.HubAct`, which calls the queue's entry points (`BuildAll`, `BuildOne`, `Stop`, `ClearSheet`). They only queue keys
or empty the sheet, so they are safe in the hub's update (no command buffer). A call the queue cannot take gets a notice and a log line
`ResortLifts [hub]`, and the hub adds `Hub [quickLifts]`:
- Not armed or disabled: notice Off.
- `plannerBusy` (the planner has a phase other than Region, or plants trees): notice RunsBusy. Reason: a lift build takes the tool from the
  planner and drops the preview. Applies to buildAll, build and clear.
- buildAll with no lift on and unbuilt: Nothing. buildAll or build when every such lift is queued: Queued. build of an unknown or built row: Nothing.
- clear while the queue runs: Busy.
- stop is never refused (idle is a log line).

The DUMP gains a `planSheet:` line (rows, revision, queue state, lifts to build and their estimate).

## Safety net fence tile (no contract change)
The Runs tab's sixth tile is `safetyFence` (SkiCatalog item kind Fence, prefab SkiSafetyFence, PrefabID type NetFencePrefab,
CatalogKind.Fence). Both enums are append-only. It launches through the generic path: ApplyLaunch -> ToolSystem.ActivatePrefabTool
(the net tool, drawn like a path). ActiveItemIndex reads tool.GetPrefab(), like every non-lift tile. The hub sends no cost or upkeep
(the prefab has no PlaceableObject cost): line 1 is the name alone. Its tile icon is the prefab's own vanilla
Media/Game/Icons/Fences path (tools/preflight.ps1 accepts Media/ as well as assetdb://).

The rope line (`ropeLine`, prefab SkiRopeLine) is the second item of kind Fence. Both draw as ONE tile in the Safety family.
The tile stands for the running fence, else the last one started, else the safety net (`hubRules.fenceTileId`). The dock's Type row
switches between them. While its prefab is not loaded, C# does not send `ropeLine`: the tile stands for the net alone and has no Type row.

## Snow shed tiles (r24, no contract change)
Three tiles `snowShed08` / `snowShed16` / `snowShed24` after `safetyFence` (SkiCatalog item kind Shed = 9, prefabs SkiSnowShed08 /
16 / 24, PrefabID type FencePrefab (Game.Prefabs.FencePrefab, not NetFencePrefab: TypeShed), CatalogKind.Shed = 12). They sit on
the Buildings tab in the services family (kind "shed", their own tile group after the school and patrol group). The hub is their
only menu: the prefabs carry no UIObject, so there is no vanilla menu entry and no prefab icon. Each tile shows its Card,
SkiResortIcons/<Name>Card.png (preflight NAMES accepts that for an item whose prefab has no UIObject). They launch through the
generic path like the fence (ApplyLaunch -> ActivatePrefabTool: NetToolSystem takes any NetPrefab). The hub sends no cost: line 1
is the name alone. Delete All counts their edges and nodes with the fence's (DeleteAllRules.IsFenceCount).

## Quick runs (contract 17)
`SkiResortHubUISystem.QuickRuns.cs`. `quickRuns` is a `RawValueBinding` written by `WriteQuickRuns` (TypeBegin
"SkiResortMod.QuickRunsState", rule R2). It is a panel binding with no Demand. `PushPanelData` updates it only while observed, and
only when the tool's `HubRevision`, its availability or its activity moved (or on a resubscribe). The hub writes counts, totals and
clusters as 0 / empty unless the tool shows a preview. `quickRunsToggle` follows the glade toggle (Deactivate when active, else
TryActivate, which owns the gating and logs a refusal with its reason key). `quickRunsSet` calls `QuickRunsToolSystem.HubSet`, which
ignores a call while the tool is closed and clamps every value. Each call writes one `Hub [quickRuns]` log line. The DUMP gains one
`quickRuns:` line. `plant` is the whole slope's shortfall (TreeToPlant). buildDone / buildTotal and planting / treesDone /
treesTotal carry the staged build's and planting's progress (totals 0 when none is in flight, and Undo trees reuses treesDone /
treesTotal with planting false). The `stop` key ends either one at its next boundary. `treesCost` (contract 18) is the planting cost
the counts line shows before Plant.

### Resort Planner v2 fields (task A7; the contract number is bumped by the parent at the merge to main)
Contract 42 removed `liftsKnob` and `home`. While a Resort preview shows (`QuickRunsToolSystem.Plan` non-null), it also appends:
- `pods` (QuickRunsPod: id, key, letter, classKey, runs, enabledRuns, tracks, count[5], skiers, fee, on, liftId, homeKey)
- `planLifts` (QuickRunsLift: id, key, origin, ordinal, typeKey, pod, lengthM, riseM, cost, serves, startsNearTop, homeKey, flagged, waits,
  overLimitTowers, on)
- `plan` (QuickRunsPlan: liftsProposed, liftsPinned, runKm, trackKm, runKmPerKm2, deadEnds, mountainMix[5], sitePods, siteGreenHome,
  siteBenchHa)

All are empty / zero otherwise, so the tool closed or a Region step writes the old fields plus those empty ones. They
sit in the same function as the state's other fields (rule R2 only follows one function per TypeBegin). `key` is the plan's uint
FNV key written as a signed int (JSON numbers must fit `quickRunsSet`'s int). Class and verdict texts go as locale keys
(QUICK_CLASS[*], QUICK_VERDICT[*]). The hub has them in SENT_KEYS. The lift type goes as the catalog id for `LIFT_TYPE`. The pod
rows come from `QuickRunsToolSystem.PodRows` (pure `QuickRunsPlanRules.PodRows`, cached per `HubRevision`). The new `quickRunsSet`
keys are (the tool still accepts `mix`, `lifts`, `home` and `shuffle` and ignores them since R2-a, the hub does not send them):

- `pod` (value = the plan key; a toggle, refused while scanning or without a preview)
- `lift` (value = the plan key; a toggle, refused while scanning or without a preview)

The site verdict keeps `sitePercent` / `siteTier` (contract 21). The detail numbers (sitePods, siteGreenHome, siteBenchHa) come from
`ResortPlan.Site` (A6 fills them; zero pods = no detail line).

## Runs-first plans (contract 42)
Task R2-b changed what `WriteQuickRuns` writes for the runs-first planner. Every row object still writes every field in every branch.

- `QuickRunsShown.Of(tool)` (same file) counts again. `QuickTotals` counts a cat track as a green run, because a cat track rates Green by rule.
  `QuickRunsShown` splits the published runs into pistes and cat tracks (`RunFeatures.FromKind(kind).IsCatTrack`), in total and per group, and
  sums the cat track km. The tooltip system uses the same class (`QuickRunsTooltipSystem.Shown`, cached per hub revision and result).
- State: `runs`, `enabled`, `count[5]` and `variety` are pistes only. `tracks` is the enabled cat tracks. `fee` and `skiers` still come from the totals and
  include the tracks. `target` is all zeros with runs-first. The hub then prints the counts without a target.
- Pod rows: `runs` and `enabledRuns` are pistes. `count` is enabled pistes by band. `tracks` is all cat tracks of the group.
- Lift rows: `flagged` is `PlanLift.BuildsFlagged`. `waits` is `HandFit` without `BuildsFlagged`. `overLimitTowers` is `PlanLift.OverLimitTowers`.
- Sheet rows: `flagged` and `waits` come from the plan of the same key (`t.Result.Resort`, `FindPlanLift`), because the sheet does not hold them.
  They are false once the tool drops the plan. The over-limit fields come from `ResortPlanSheet.Row`. They are the count and the tower counted
  from the base (-1 with none). They also give the distance along the line, the bend and the limit of its sheave train. The row state stays Built.
- The hub reads `PLAN_TRAINS` through the existing `ReasonGroup` path. The lift engine already groups it. Only the locale key was missing.

## Unbound pistes (contract 43)
`unbound` is `QuickRunsToolSystem.UnboundPistes` while a preview shows, else 0. It is the N of QUICK_WARN[NoSignSome] ("N of M runs",
M = `enabled`). The warnings array holds keys only, so the number needs its own field.

## Run grading (contract 44)
`gradeScheme` (int, `GradeScheme`: 0 North American, 1 European) is the run grading the player sees (T162, post-release round 1).
OnUpdate pushes `DisplayState.Refresh` every frame. That call only compares values. It reads the theme prefab only when Options > Run
grading or the city theme entity changes. Auto follows `CityConfigurationSystem.defaultTheme`: the ThemePrefab name "European" gives
European, any other name gives North American. The scheme changes names, markers, icons and colors only. Bands, run kinds and saved data
stay the same. The hub maps names, markers and icons through src/hub/units.ts. The C# overlays read DisplayState.Scheme.

## Ski way chip (contract 45, T194, removed in 107)
Contract 107 removed the chip. The Ski way is now the shape Dig only of the trail tool.

The `catTrackSkiWay` value binding (bool) and the `setCatTrackSkiWay(on)` trigger: the Runs tab's Ski way chip beside Delete cat tracks.
The value is `CatTrackGradeToolSystem.SkiWay` (the tool's profile, open or not). It stays on until it is switched off or the next load. On:
`SetSkiWay(true)`, then the tool opens out of Delete mode. Off: `SetSkiWay(false)`, the tool stays as it is. Panel binding, no Demand.

## Unit choices (contract 46)
`displayUnits` (int) holds the resolved unit and slope choices as bits (`DisplayUnits.PackUnits`, bindings.ts `UNITS`). Bit 1: lengths,
heights, areas, earthwork and line speed in imperial units. Bit 2: snow depth in inches. Bits 4 and 8: the temperature unit (0 °C, 1 °F,
2 K). Bit 16: slopes in whole percent grade. OnUpdate pushes `DisplayState.Packed` every frame. The binding sends a value only when it
changes. Each Option has Auto, and C# resolves Auto from the game's settings (`InterfaceSettings.unitSystem` and `temperatureUnit`).
The hub gives vanilla's number formatter a copy of the localization with the chosen unit settings (parts.tsx `unitLoc`). Vanilla's own
panels keep the game's settings. The C# tooltips use vanilla's units while the choice equals the game's setting. Otherwise they use the
`SkiResort.Unit.*` keys (DisplayText), and a vanilla number line shows as text (`UnitTooltipLine`).

## European classes (contract 47, T162 rev. 2)
A European class follows the band. The Green band splits on the crux grade (`gradePct`, C# `SlopeResult.RatingGrade`): green piste
under 15 %, blue from there. The color of a spot of ground uses 15, 25, 40 and 60 %. The code is `DisplayUnits.EuClassOf` and units.ts
`euClassOf`, and tests pin both. Only the Green band splits. Red, black and route are the Blue, Black and DoubleBlack bands. Scoring, economy and saves stay on
`SlopeBand`. `euGreen` (int) on ResortRow, QuickRunsState and QuickRunsPod counts the Green-band runs that show European green. The
other Green-band runs show blue (units.ts `euCounts`). With no grade, the hub shows two discs (`euGreenBlue`, icon eugreenblue.svg). The
world then draws blue, the hardest color of the band. No text ranks a European green against a blue (test-hub-rules T60.18).
