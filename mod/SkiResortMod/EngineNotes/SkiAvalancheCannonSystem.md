# SkiAvalancheCannonSystem: the cannons that stand, and their gas

- **How it finds them.** By prefab (`SkiPrefabCatalogSystem.CannonPrefabSet`) among the buildings with `CityServiceUpkeep`. So the cannon's prefab needs
  the `CityServiceBuilding` component. Without it the building stands and does nothing. The prefab catalog
  writes one warning about that.
- **Its ski area.** The nearest Welcome Sign gives the hub's row and the season of the count. It has no owner link to the sign. The trail decides
  whose upkeep pays the gas.
- **Its place.** The pose of a building is written by no job of the move systems. So the lookup needs no wait.
- **No update.** `Read` runs with each update of the hazards (256 frames), with the hub's building rows and while the coverage colors show.
- **The money.** A shot takes the gas from the city's money and books it as trail upkeep of the ski area. This is the way of the patrol's blast.
- **What is saved.** `SkiAvalancheCannon` on the building: the season and its shots. It is written at the first shot.
- **Switched off.** The game's own switch of the building. The cannon then covers nothing, and the morning row speaks of its trails again.
