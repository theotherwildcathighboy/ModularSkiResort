# SkiMergeSystem: a city building used as a lodge (the code says merge)

A player can merge a building the mod did not make into a ski area as one of our lodge tiers. The building can be a park, a landmark, a residential, commercial, mixed or office signature, or a decor building. The building keeps its prefab, its renters, its own jobs and its own tourism. The
tier adds its score, skier room, staff and attraction share. The pure rules are in `MergeRules` (tests/BuildingBatch
MI/MK/MS/MF/MJ/MA/MT/MD/MO). Research and the P0 probe: docs/research/merge-asset-into-resort-2026-11-02.md,
merge-asset-p0-2026-11-02.md (local docs).

## Add alongside, never strip
Vanilla cannot give back what we remove:
- An `AttractivenessProvider` that came with the prefab is added only at creation (Attraction.cs:22-34).
- A `WorkProvider` is added only by its initialize system.
- Renters are added only by the property market.

So the merge adds, and unmerge removes only what the merge added (`SkiMergedLodge.FlagAddedProvider`). The attractiveness system never
drops a merged building's provider. It keeps the provider when the building is switched off. It keeps the provider when the building is
in no area (`m_MergedTier` checks in ScoreAreas and the orphan step).

## Identity
`LodgeIdentity.Resolve(catalogRow, tagged, tier, lodges)` uses our prefab's catalog row first, whatever a tag says. Otherwise it uses the
tier that the tag names. MI1-MI4 prove our own lodges resolve exactly as `SkiCatalog.LodgeByPrefab`. The call sites that need the tier of
any lodge (attraction walk, stats ladder, mountain jobs) go through it or through `SkiResortAttractivenessSystem.MergedView.Tier`. These
sites stay prefab-only on purpose:
- the guest counter, tickets and lodge spend (a merged building is not a guest destination in v1)
- lodge numbering (it keeps its own name)
- parking (it takes no arrivals)
- off-season staffing of its own WorkProvider (never touched)

Gate LODGEID (`tools/check-lodge-identity.js`, CI and preflight) counts every prefab-keyed lodge lookup (`IsLodge`, `LodgeDefs`,
`LodgePrefabSet`) per file with its reason. A new lookup fails until someone routes or reviews it.

## Counting (SkiResortAttractivenessSystem.Merged.cs)
- `CollectMerged` runs after the park walk. Every top-level tagged building that is not ours and still qualifies joins the top-level list
  as a lodge. `Classify` re-reads the qualification each recompute. A building that no longer qualifies is listed `AssetMissing` and
  counted for nothing.
- `LinkTopLevel` links it to the nearest sign within the tether, like our lodges. But it roots no supply chain, is never the carrier and
  needs no road (no `AddSupplyInputs`).
- `PlaceMerged` runs after the runs and lifts of the same recompute. The building counts only within `SkiDayRules.SlopesideMaxM` of a run
  outline or a lift station (base, and top when known) of its own area. The check repeats every recompute and is never sticky. Its tier
  weight folds into the area efficiency on the carrier's staffing like a mountain lodge (`FoldLodgeEfficiency`, moved after `PlaceMerged`).
- Recompute triggers: the merge actions (`RequestMergedRecompute`, also while paused) and the watcher's `m_MergedEvents` (a merged
  building Updated or Deleted: moved, relocated, bulldozed).

## Attraction write
Tourism sums a² (TourismSystem.cs:95-107), so the write is round(sqrt(V² + P²)). V = the building's own vanilla value. P = the area's attraction when this building carries it (`slot.DrawLodge`), else 0.
Vanilla AttractionSystem writes every provider on its update slice (frame slice 16 of 16: once per 256 frames). It writes 0 without
AttractionData (AttractionSystem.cs:79-121).
- On the tick of the building's own slice, the job reads V from the provider (vanilla wrote it this frame) into the runtime
  `SkiMergedVanillaAttraction` (never saved). Then it writes the combine.
- On other ticks, it writes the combine of the cached V.
- A merged building that is not counted gets the share 0, so its provider is V again at once. It can be switched off, too far, without an area or burned down.
- Vanilla never writes a ruin, because its query leaves `Destroyed` out. TourismSystem still counts it. The provider of a ruin holds our own value, so V is not read there.
  A ruin keeps the V read before the fire. After a load that V is not known, and the ruin gets 0.
- An unmerge (`Strip`) writes V back in the same step (`DropShare`).

The system writes nothing until V is known, so the saved value stands after a load. Only the simulation tick reads V (`m_SimTick`). A
paused recompute's write would read back our own last value and grow it. P0 measured: 185 read, 210 written, no flicker over 1,215 UI
frames. Vanilla was back to 185 within 256 frames after the writes stopped.

## Jobs, ski days, parking, stats
- MountainJobs `SignJobsOf`: a merged building in its area carries `MergeRules.CarriedJobs` (tier jobs less its own WorkplaceData) to the
  area's carrier. The value is halved off season like our lodges. It is 0 while switched off.
- SkiDay: `LodgeInfo.Merged` -> `NoRoadNeeded` 1 (holds skiers, never a claim target) and `LeisureTagged` true (no guest destination,
  so it needs no LeisureProvider).
- Parking: `IsRoadLodge` false (no arrivals, no car-space row).
- Stats: a merged building in an area joins its sign's lodge list (counts, the ladder through `LodgeIdentity`). Its own staff, upkeep
  and tourism stay the city's (skipped in the jobs and building cost sums). The area's building cost adds its monthly merge fee.
- Tourism share (P2.5): the area's share adds only the part the area wrote, while the provider exists. This part is
  `MergeRules.ShareTerm(P)` = P^2 / 10^4 (P from `SkiResortAttractivenessSystem.TryGetMergedShare`, this recompute's write). Its own V^2
  stays the city's. Since a^2 = V^2 + P^2 within rounding (MA4), the share is P^2 / sum(a^2) (MA6, MA7). The "provider exists" test reads
  the AttractivenessProvider component, not `m_ProviderOf`. WalkProviders fills that map before CollectLodges adds the merged buildings,
  so the first build never counted them. The hub showed "-" (field test 2026-11-06, fixed in d7e91e9).

## Money
- Merge: `MergeRules.MergeFee` once, at once, through `PlayerMoney.Subtract`. The system refuses the merge when the city cannot pay
  (unlimited money reads 2e9). `MergeRules.TierForLot` picks the tier from the lot, so there is no tier change by the player. Unmerge
  refunds nothing. A tag of an older version keeps the tier the player chose, while the lot still fits it.
- Monthly: `MergeRules.MonthlyFee` per billed building (`MergeRules.Billed`: counted and switched on). The fee accrues per elapsed
  frame, every 1,024 frames like SkiRunUpkeepSystem, with a fractional carry. There is no ledger line: like our lodges' upkeep, it is a
  city cost. `Merge [fee]` logs the rate on each change and every 64th debit. It logs "billing stops" when no building is billed any
  more. Field test 2026-11-06: rate 4000, debited 15 for 1024 frames of a 262,144-frame month.

## Copies and asset changes
- Serial guard (every pass): if two buildings have one serial (a copy that kept the component), the guard untags the later entity. Move
  It 0.5.16 has no clone (P0). The guard stays for any other copier.
- A lot that no longer fits the tier (a prefab swap) lowers the tier to the best one below that fits (`BestAllowed`, `FlagTierLowered`).
- Without the mod the game drops the tag at load ("Not serializable type", P0) and the building is plain vanilla.
- Delete all (Options): every merged building is unmerged. The buildings stay.

## Overlay (P2.6, contract 36; SkiMergeOverlaySystem)
- The control that arms the overlay is the tile "Use as lodge" of the Lodges family (a tool tile). It fires `armMergeOverlay`. While the
  overlay is armed, the build status line shows the green / blue / gray legend with its counts. `mergeOverlay` {armed, allowed, tooSmall,
  hotels} drives the tile and the legend.
- Disarm: the tile, Escape, a right click in the world (r31), a merge, a load, no Welcome Sign (`MergeRules.NextArmed`).
  The overlay is no tool. The default tool runs and owns the right button (its cancel action, DefaultToolSystem.cs:743, 1.7.0f1). So the
  system reads the mouse. The press must start over the world (`InputManager.controlOverWorld`). The release must come within
  `MergeRules.RightClickPixels` (6 px, as TrailStrokeToolSystem). A right drag turns the camera and keeps the overlay.
- Tint: `MergeRules.TintOf` over the card's own classification (`ReadFacts`, `Classify`, `TierForLot`):
  - green = a tier fits.
  - gray = the kind qualifies but no tier fits.
  - blue = a hotel that belongs to a ski area by its walk (`SkiHotelSystem`, below), wherever it stands.
  - nothing for a wrong kind, a transient state, or an already merged building (the Buildings view lists those).

  Near = within `SkiDayRules.SlopesideMaxM` of a lift station or run outline of the area the building joins (the nearest sign within the
  tether). `SlopesideIndex` holds that geometry with its areas. The attractiveness system publishes it at the start of `PlaceMerged`
  (`PublishSlopeside`, revision only on a real change) and counts with it. The card, the merge and the overlay ask `WouldCountSlopeside`.
  So a building at the trails of another ski area is refused. It would pay the fee and never count.
- Drawing: four projected `OverlayRenderSystem.Buffer.DrawLine` segments per lot (`BuildingUtils.CalculateCorners`,
  BuildingUtils.cs:72-86). GetBuffer + deps.Complete run on the main thread (OverlayRenderSystem.cs:603-634). The system is anchored
  before OverlayRenderSystem at Rendering. The system writes no game component. Rejected: vanilla `Highlighted`
  (Game.Tools/Highlighted.cs, read by BatchInstanceSystem.cs:425). It gives one color and needs a structural change per building, add
  and remove.
- The system builds the list in four cases:
  - when the mode arms
  - when the slopeside revision moves
  - when the building count changes (polled every 60 frames)
  - after an unmerge (`MergeRules.OverlayRebuild`)
  - after a move (609, r70): `BuildingMoved()` sets a changed-version filter on Transform on the list query, reads `IsEmpty` and
    resets the filter, all in one call. The system has no second query with these components. GetEntityQuery returns the existing query
    for an identical description. A second query would be the same object, and its filter would hide every building (r76). While armed, each
    frame asks it. It compares chunk versions with this system's last update and scans no entity. This is the vanilla idiom
    (TerrainMaterialSystem.cs:1767-1769, 1.7.0f1). A hit makes the move pending. `MergeRules.MoveRebuildDue` rebuilds once
    `MoveRebuildFrames` (30) have passed since the last build. So a drag rebuilds twice a second at most. Log reason "moved".
    Known cost: a filtered IsEmpty completes the jobs that write Transform (SyncFilterTypes), as vanilla's filtered query does.
    A system could take Transform read-write on building chunks with no real move. That shows as a "moved" build every 30 frames
    while the overlay is armed and nothing moves (unverified: none seen).

  - after a hotel joined, left or changed its ski area (`SkiHotelSystem.BelongRevision`, at most every 120 frames). Rooms and guests do not count:
    they change every few seconds, and the list walks every building of the city

  A frame only draws the cached corners. The system writes one `Merge [cost] overlay (reason)` line (ms, scanned, near, green, gray) when it arms
  and when a count changed. The line is a WARN over 20 ms, once per arming.
- Disarms (`MergeRules.NextArmed`) happen on these events:
  - the chip again
  - Escape, read from the keyboard (the default tool's cancel action is the right mouse button, DefaultToolSystem.cs:741). A gamepad's B
    button disarms the same way.
  - a merge (`SkiMergeSystem.Merge`)
  - a load
  - a city with no Welcome Sign

  Each logs `Merge [overlay] armed` / `disarmed (reason)`.
- A click is vanilla selection. The building card follows the selection. Tests: BuildingBatch MO1-MO19 (MO18-MO19: the move rebuild, 609).

## Hub: the building card
`buildingCard` (always observed, RawValueBinding) is the card beside the game's panel. `ResortCardRules` (tests/BindingBatch ResortCardTests)
turns facts into lines. A line is {slot, fact, a, b, c}. The slot is Does, Now, Costs or Better. The fact is a `CardFact`, with the
numbers a, b and c. The hub holds the words. The kinds:
- Hotel: a hotel that belongs by its walk. It is shown always.
- UsedAsLodge: a merged building. It is shown always. The button is `stopLodge (entity)` and takes a second click.
- CanBeLodge: the offer, with the button `makeLodge (entity)`. It is shown while the hub is open or the outlines are on. With the hub closed,
  only a signature shows it, or a building that draws tourists on 16 cells or more (`OfferUnasked`).
- CannotBeLodge: the one reason. It is shown only while the outlines are on.
- Own: a building of the mod, with its build item in `item`. It is shown always, also without a ski area. The title is the asset's name, the Does line
  is the hint of its build tile, a lodge's is its size. A closed, switched-off or destroyed one shows that state and no work.

Where the numbers of an own building come from. Each read is a value that another system already holds:
- Lodge: seats from `SkiDayLunchShareSystem.TryGetSeat`, car spaces from the parking census (road lodges only), the ski area's jobs from
  `MountainJobsSystem.CarriedBy`.
- School: `ResortLive.LessonsThisMonth` of its ski area.
- Patrol: `SkiHazardSystem.PatrolUse`, the area that `PatrolCoverageRules.Assign` gave this building, of 24 ha or 12 ha. Trails missed are the
  trails of the ski area with a start zone and no cover. Nothing is shown with the hazards off.
- Grooming shed and pump house: `SkiOperationsSystem.TryArea`, one sum for all sheds or pump houses of the ski area.
- Upkeep: the catalog's number at the city's service budget, as the game counts it. The game's panel adds the wages, so the line says "without
  wages". City modifiers and district policies are left out.
- Depot: `SkiDaySystem.CityBusLodges`, the city's road lodges with a passenger line. No line at all
  shows only after two looks at the stops (`SkiDepotRules.NoLinePasses`), as the hub's row does.

`MergeCore` refuses a building out of reach too, so a trigger that skips the card (bridge, dev) cannot bill a merge that never counts.
`SkiMergeSystem.CanUse` is the one test. The card of a used building asks it too. Stop names the price of starting again (`Restart`) only when
the click would work. Else it says that the building cannot be used again (`NoRestart`). The rule is
`MergeRules.FirstMergeTooFar` over `WouldCountSlopeside` (the test of the overlay, the card and the count). It applies only when some area has
geometry. Log: `Merge [refused] ... Refused (too far: more than N m from every trail and lift station)`. BuildingBatch MO20-MO22.
`TryPreviewLodge` gives the attraction before and after for the offer.

## Hotels on foot (SkiHotelSystem, HotelWalkRules)
A hotel is a building with a `LodgingProvider` company among its renters. It belongs to the ski area whose road lodge has the shortest walk.
The limit is `SkiDayRules.WalkMaxM` (900 m). Nothing is saved and nothing is paid.
- The walk is a Dijkstra search over net nodes and edges from all road lodges at once, bounded at 900 m. A piece is open when it has a
  `PedestrianLane`. A door is the point of the building's road edge (`Building.m_RoadEdge`, `m_CurvePosition`), plus the way from the building to
  it. The side of the street and the wait at a crossing are left out. The first label that reaches a node names its lodge, so a hotel between two
  areas gets the nearer one.
- One Burst `IJob` does all of it. It starts at most every 64 frames, and only while somebody reads the result (`Watch()`: the open Buildings view, a
  selected building, the outlines, the stats). The main thread collects the lodges and schedules.
- The search runs again only when the key hash moves: the order version of the net edges, the lodges' doors or the hotels' doors. Otherwise the job only
  counts rooms and guests.
- A merged hotel belongs to the area of its tag, whatever its walk.
- A lodge that the player switched off has no hotels. One that the season closed (`OffSeasonStaffSystem.IsClosedByResort`) keeps them.
- The card waits for the first rows of a load (`Pending`), so a hotel near the trails does not show the offer first.
- Rented = the parties that rent a room (the hotel company's `Renter` rows), rooms = rented + `LodgingProvider.m_FreeRooms`. Two hotel companies
  in one building are one hotel. Skiing = guests whose `CurrentBuilding` is a road lodge, or who are in the mod's custody.
