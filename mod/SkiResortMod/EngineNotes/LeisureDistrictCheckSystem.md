# LeisureDistrictCheckSystem: the park district "do no harm" check (B5)

Decompile baseline `Game.dll` 1.7.0f1 (`tools/decompile/1.7.0f1`). Pure rule: `DistrictCoverRule.cs` (tests/ResortBatch DC1-DC3).

## Gating: presence, never ownership
- The Park District tool is DLC content (`LeisureDistrictPrefab`, `DlcRequirement`, `Dlc.ParkAdventures`).
- The mechanics are base game: the `LeisureDistrict` component, its economy and entry fee, `AreaVisitor` and `CurrentOverlayDistrict`.
- `IsDlcOwned` is read only by `DlcRequirement`, radio, glossary, about and debug.
  So the game code runs whenever a `LeisureDistrict` entity exists (OPPORTUNITIES section 2).
- The check reads no ownership. It runs one `EntityQuery` on `LeisureDistrict` (not Deleted, not Temp) every 256 sim frames.
- With zero districts it makes one count call per interval and changes nothing else.
- We never create a `LeisureDistrictPrefab`. That would hand out paid content to players who do not own it.

## What the game charges
- A citizen on a district visit has an enabled `AreaVisitor`. `LeisureSystem.InitLeisureDistrictVisitor` (:1506-1523) sets it.
- The enter event books the entry fee. `AreaVisitorEventSystem.OnLeisureEnter` (:569-598) moves `m_EntryFee` from the household to the city.
  It also enqueues a `FeeEvent` on `PlayerResource.Leisure`.
- The leave event disables `AreaVisitor` (:210-211).
- Our ski-day claim writes `Leisure.m_TargetAgent` and `TripNeeded`. It never starts a district visit.
  So it has no `AreaVisitor` and pays no district fee.
- Unverified (the owner has the DLC, so a bridge test can settle it): `GetLeisureDistrict` (:999-1014) first looks at the PROVIDER's `CurrentOverlayDistrict`.
  An event whose provider is a lodge inside a district could charge the fee without a visit.
  The first bridge step reads this: the Leisure fee line must grow only for guests who came through the district (B5-REPORT).

## The rule
`DistrictCoverRule.Covered(districtInCity, onLeisureArrival, hasCitizen, citizenOnDistrictVisit)`.
- The leisure scan arrival carries the counted citizen (`GuestArrival.Citizen`).
- `SkiLiftTicketSystem` sets `TicketRequest.Covered`. The job then returns at once for that request.
- A covered guest gets no ticket, no pass sale, no lesson and no lodge spend. The ledger gets nothing.
- The ledger's Free column means "tickets off or closed". So a covered guest is not counted there.
  The gap between guests and tickets is the covered guests. The hub note and the DUMP line show it.
- A meeting-scan party carries no citizen. It pays as before.

## What it counts
- Our buildings: Welcome Sign, lodge, lift station, depot, school, patrol. Each one counts when its `CurrentOverlayDistrict.m_District` has `LeisureDistrict`.
- The lodge test is prefab-only on purpose (a merged building is not a guest destination in v1). It is a reviewed site in `tools/check-lodge-identity.js`.
- The number is `CityStats.ParkDistrictBuildings` (hub contract 63). The Finances view shows one note under the ticket row above 0.
- Logs: ARMED, one first-scan line, and one line per change. A change is the district count crossing 0 or our count inside moving. At most 8 per load.
- Logs: `Tickets [park district] first` once per load, at the first covered guest. DUMP line: `park district check:`.
