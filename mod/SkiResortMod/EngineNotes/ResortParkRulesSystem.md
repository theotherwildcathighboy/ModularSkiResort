# ResortParkRulesSystem: game 1.7.0f1 park rules put back to the 1.6.4 behavior

Citations are `File.cs:line` in the 1.7.0f1 decompile unless a 1.6.0f1 baseline is named.

Our resort buildings are Park prefabs. These are the sign, lodges, bus depot, school and patrol HQ / huts: every SkiCatalog building row
whose prefab has ParkData. Game 1.7.0 gave every Park three rules that 1.6.4 did not have (P1 to P3). P4 and P5 are two more fixes in the same pass.

## P1 maintenance
- ParkAISystem.cs:139-151 writes EfficiencyFactor.ParkMaintenance from the maintenance level. It raises the LowMaintenance icon (:152-159, :190-209).
- Our off-road buildings get no park maintenance service. The level falls to 0 and the factor to its floor (patrol, huts and lodges sat at 5 %).
- Fix: right after ParkAISystem, the level goes back to the full pool (Park.m_Maintenance, an existing saved field: no new data).
  The factor goes to 1. The LowMaintenance flag and icon are cleared.
- A full pool also means no maintenance request (GetMaintenancePriority :393-396 is <= 0). So no van drives to an off-road building.

## P2 visitor icons
- Park.cs GetArchetypeComponents adds VisitorNotifications. VisitLocationNotificationSystem raises "No visitors" (empty for 0.25 day) and
  "Too crowded" on it.
- Fix: the component is removed from our buildings (its icons first). That system's query (VisitorNotifications + LocationVisitor) skips them.
- RequiredComponentSystem.cs:2073 adds it back at every load, and a new building gets it from its archetype. The pass removes it again.

## P3 capacity
- Park.LateInitialize gives every Park prefab a VisitLocationData (default capacity 15, LeisureConfigPrefab.cs:36).
- It drives the "Too crowded" occupancy, the leisure pathfind capacity penalty and the 2x hard cap (CitizenPathfindSetup.cs:408-419).
  It also drives the stay's occupancy value (LeisureSystem.cs:756) and the city leisure capacity stats. 1.6.4 had no capacity.
- Fix: the data is removed from our prefab entities at every Game load. Without it, LeisureUtils.TryGetProviderCapacity is false.
  Occupancy then reads 0 / "none" (-1), the 1.6.4 shape. Prefab entities are not saved.
- Lodges get a real capacity: their lunch seats (LodgeDef.Seats = SkiCatalog.LunchSeatRatio x skiers a day: 100 / 55 / 200 / 135 / 300).
  It is set on the prefab entity at every Game load (Add or Set). LateInitialize runs once per prefab entity creation (Game.Prefabs init
  pass :163-190 in 1.7.0f1), so nothing overwrites it.
- SkiDaySystem keeps only the lunch share of our claimed skiers in a lodge's LocationVisitor buffer. So occupancy = (town visitors +
  lunch skiers) / seats. Sign, depot, school and patrol keep the removal (no capacity).

## P4 bus depot leisure
- SkiBusDepot carries a vanilla LeisureProvider (efficiency 10, CityIndoors). It is a clone leftover, never meant as a venue. Town
  leisure seekers could pick it.
- Fix: LeisureProviderData is removed from the depot prefab entities at every Game load. CitizenPathfindSetup.cs:305 rejects a target
  without it (NotLeisureProvider). LeisureSystem, AttractionSystem and LeisureUtils read it with HasComponent / TryGetComponent.
- The instance tag Game.Buildings.LeisureProvider (Prefabs/LeisureProvider.cs GetArchetypeComponents, saved as IEmptySerializable) is
  removed from placed depots by the pass. The leisure target query, city leisure statistics and leisure district updates then skip them.
- Nothing re-adds the tag at load: RequiredComponentSystem's re-add query m_LeisureQuery needs CompanyData.
- LocationVisitor stays. Park adds it too, and vanilla empties it as visitors leave.

## P5 running costs
- The ski school's workplaces are written the same way (SchoolDef.Jobs, r257). Its upkeep is the file's.
- The bus depot's upkeep is written the same way (DepotDef.Upkeep, 4,000 a month). The file holds 2,000. Its price is the file's 60,000.
- Each lodge prefab entity's money upkeep and workplaces are set to its SkiCatalog row (LodgeDef.Upkeep / Jobs) at every Game load.
  So a released save keeps its buildings and bills the catalog.
- Decompile 1.6.0f1: the budget and the upkeep payment read the prefab's ServiceUpkeepData buffer on every update
  (CityServiceBudgetSystem.cs:392-397, CityServiceUpkeepSystem.cs:140 and :268). BuildingInitializeSystem.cs:1166-1192 filled it from
  ServiceConsumption.m_Upkeep. The building panel and the build tooltip read the same buffer.
- OffSeasonStaffSystem takes a lodge's full staff from WorkplaceData.m_MaxWorkers on every poll. MountainJobs reads it for an off-road
  lodge. So placed lodges follow, and the game's tick lays the surplus off.
- A new lodge starts at the row (CityServiceWorkplaceInitializeSystem.cs:98-102).
- Another mod can write the same values in its own load step. Realistic Workplaces And Households sets the jobs of park buildings
  from the floor area. The load order of the mods decides which value is last.
- So the first pass after the load compares seats, jobs and upkeep again. It writes only a value that changed.
- The shipped prefab files keep their numbers (LodgeDef.PrefabUpkeep / PrefabJobs).
