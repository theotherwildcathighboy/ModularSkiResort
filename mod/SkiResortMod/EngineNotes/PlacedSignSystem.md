# PlacedSignSystem: hand-placed trail signs (P14, r114)

The player places our existing sign props through the vanilla object tool. The kinds are the trail markers, the caution cross, the slow
banner, the merge diamond and the 12 m rope line. The hub's Safety family has a Signs tile. Its dock picks the kind
(SkiResortHubUISystem.Signs.cs, contract 100). The kinds, costs and ids are `PlacedSignRules`.

## Why the vanilla object tool (route a)

Decompile 1.7.0f1:

- `ObjectToolSystem.TrySetPrefab` takes any `ObjectPrefab` (Game.Tools/ObjectToolSystem.cs:3191-3212). `ToolSystem.ActivatePrefabTool`
  gives the prefab to the first tool that takes it (ToolSystem.cs:263-277). Our sign prefabs are bare `StaticObjectPrefab`s, so they place
  as they are. There is no new .Prefab file, no clone and no new name. `tools/shipped-prefabs.json` stays as it is.
- Without `PlaceableObjectData`, a placed object costs nothing (GenerateObjectsSystem.cs:1002-1004 reads the Temp cost from it). It also
  gets no ground height (ObjectToolSystem.cs:1661-1665: `CalculateHeight` returns). Vanilla's `PlaceableObject` component adds exactly
  that data (Game.Prefabs/PlaceableObject.cs: default cost 1000, `Initialize` sets `PlacementFlags.OnGround`).
- So at every Game-mode load, `PlacedSignSystem` writes `PlaceableObjectData { m_ConstructionCost, OnGround }` onto each sign prefab
  ENTITY that has none. The game makes prefab data again at every boot and never saves it. CursorAimSystem (fence NetGeometryData) is the
  precedent for a prefab data write at load.
- `ApplyObjectsSystem` keeps the preview entity as the placed object (ApplyObjectsSystem.cs:698-715: Create only removes Temp). It tags
  `Recent` when the cost is above 0, so a bulldoze refunds the sign like any prop.
- The placed sign is an ordinary static object. It is in the search tree (click, bulldoze, Move It), and vanilla saves it by its prefab
  name.

## The European disc's color

`SkiTrailSignDisc` is ONE prefab. Its class color is a color variation (TrailSignRules.EuDiscColors). The 1.7 object tool has its own
color pick: `ObjectToolSystem.colorVariationNumber` (1-based, 0 = random). The vanilla ToolUISystem binds it (ToolUISystem.cs:331-336), so
the vanilla tool options can also change it. The prefab setter sets it to 0 (ObjectToolSystem.cs:2505-2520). So the hub sets it right
after `ActivatePrefabTool`.

In Game mode vanilla does NOT pass that pick to the placed object. ObjectToolBaseSystem.cs:1197-1200 copies it into the object
definition only when `m_EditorMode`. So the definition carries 0, and GenerateObjectsSystem.TryGetMeshColorVariation (:1460-1472) adds
no `MeshColorVariation`. MeshColorSystem then paints a row from the saved PseudoRandomSeed (:541-549): a color, not the chosen one.
The bridge's `discByColor` shows such discs under the key -1.

So PlacedSignSystem.StampPreviewColors stamps the pick as `MeshColorVariation` on the tool's new preview of the disc. That is a Temp
with TempFlags.Create and no original. It stamps every frame the preview is Created or Updated: GenerateObjectsSystem drops the
component when it reuses a Temp (:1203-1210). The rule is `PlacedSignRules.StampColor` (TrailBatch PS-9).

`MeshColorSystem.TryGetSelectedColor` (:862-875, used at :546-549) paints the variation whose `m_SourceIndex` is number - 1. That
index is the ColorProperties row (ColorProperties.cs:202, :219). ApplyObjectsSystem keeps the preview as the placed object.
`MeshColorVariation` is ISerializable, so a load paints the same color. A vanilla move copies the component from the original
(GenerateObjectsSystem.cs:1467-1470). A disc placed without the stamp keeps its seed row: its chosen color is not stored.

## Save and load

- With the mod, the signs load as placed (prefab by name). Nothing of ours is in the save, and no SaveLayouts change.
- Without the mod, the prefabs are missing. Each placed sign becomes the vanilla "Unknown prefab ID" placeholder (the missing-object
  stand-in), like every other mod object (release-update-constraints, mechanism 3). Nothing is lost. With the mod back, they return.
- Old 1.0.x saves hold none of these objects, so they load as before.

## Interplay with the automatic signs

- The obstacle job of TrailSignSystem (TrailSignSystem.Plan.cs AddObject) reads the static search tree. It skips LivePath, flat (< 0.4 m)
  and overhead objects. A prop becomes ObstacleKind.Prop, and a marker keeps SmallClearM (0.5 m) from its footprint.
- Every sign kind is 0.4 m tall or more (junction_signs.manifest: caution 2.1 m, slow 1.36 m, merge 2.42 m, rope 1.85 m, the markers
  more). So each one counts as an obstacle.
- `Revision` counts changes to hand-placed signs: `Updated` or `Deleted`, `Static`, not `Temp`, not `LivePath`, and a `PrefabRef` of ours.
  TrailSignSystem hashes it (InputHash). Its next settled check then plans again around the new sign. By then the search tree holds it.
- A trail's Signs Off and the "Trail signs" option remove only the LivePath entities of TrailSignSystem. Hand-placed signs stay.
- No sign prefab has a Write Everywhere layout. So a hand-placed marker shows its symbol only, with no trail name.

## Log lines

There is one ARMED line per load (the prefabs made placeable, and any missing one). There is at most one `[placed]` line per 2 s of real
time. A one-shot "!!!" line turns the system off until the next load. The hub writes one `Hub [sign]` line per placeSign.

## Phase and the automatic signs

The system runs at Modification4B (Mod.cs), before TrailSignSystem, and in Game mode only. The automatic signs stand from the same
prefabs' archetype (TrailSignSystem) and never read `PlaceableObjectData`, so the load-time write changes only what the object tool does.
A save gains nothing from the write but the placed objects themselves (PrefabRef by prefab name).
