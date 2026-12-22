# Editor and release

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: Editor imports, packaging the .cok.

## Editor import

Launch with `--startEditor`. The first port 9444 reply comes before the Editor is ready, so wait for "Workspace" in the UI. `helpers.js` has `__rows` and `__enter` for the file browser. The controls:

- Toolbar icon: opens the importer. Click it by its image, not by a coordinate: the `button` whose `img` src matches
  `AssetImport.svg` (at 1660,1912, 112 x 112 in December 2026; the old 1647,1968 misses). In the Gameface UI,
  `document.body.innerText` is undefined, so wait for that button instead of the "Workspace" text.
- The playset can only switch at the main menu. For an ASSET-world import, start in game mode with
  `start-game.ps1 -Playset 'SRM Test Asset Base'`, quit, then start with `-Editor`. A `-Playset` together with `-Editor` is refused.
- Project root button (3300,134).
- Assets folder button (3300,220).
- Back arrow (2947,217).
- `Select Directory`: find it with `__find`.
- Import (3370,1992).

Set Project root to the letter folder. Set Assets folder to the asset folder itself, so the file list shows only that asset. Never point at a letter folder that holds other assets. Result: `ImportedData\c030ee3ff256df91\<Name>\`, log `Logs\AssetPipeline.log`.

## Packaging the release .cok

The op `package` replaces the hand selection of 189 prefabs in the Editor's package panel (docs/RELEASE-CHECKLIST.md section 7, step 2a).
It fills the game's own `DependencyCollector` with the prefabs of `tools/shipped-prefabs.json` and calls the same
`PackageHelper.CreatePackage` as the panel's Create Package button (decompile 1.6.4f1 `Game.UI.Editor/PackagePanelSystem.cs:216-222`,
`PackageHelper.cs:25-121`). It never uploads: no Editor upload, no Paradox Mods call. The upload stays the owner's `dotnet publish`.

- **Render audit** (slot 15, 2026-12-08): the game's collector skips the Geometry and Surfaces of a `RenderPrefab` subclass (`NetPiecePrefab`:
  private base fields are invisible to its `GetFields`). The op checks every RenderPrefab of the closure, adds each mesh / surface the closure
  lacks as an extra root, and replies `renderPrefabs`, `renderRefs`, `renderRefsAdded` (+ sample) and `renderRefsUnresolved`. A real run is
  refused while `renderRefsUnresolved` is not empty. A reference into the game's own database (vanilla: the still rope meshes' cable
  geometry and the Powerline Cables surface) ships with the game and is never added; the reply counts it as `renderRefsVanilla` (+ sample)
  (slot 15b: without this rule the audit pulled three vanilla assets into the closure). Then run `node tools/check-cok.js` on the result: RENDER must be 0.
- **Dry** (the default, any game mode) writes nothing. It resolves each list entry by its frozen content id in the user database
  (ImportedData), then by name, and replies with `found`, `missing`, `cidMismatch` (resolved by name only), the closure the package
  would hold (`assets`, `mb` of the source files, `byType`, `byDatabase`, the 10 biggest), `extraPrefabsInClosure` (prefabs pulled in
  as dependencies that are not on the list), `modDependencies` and `dlcDependencies` (both must be empty) and the user prefabs left out.
- **Real** (`dry: false`) needs the Editor (`--startEditor`). It refuses when anything is missing, a content id differs, or the closure has a
  mod or DLC dependency. It replies at once with `started`. The resave and the virtual-texturing conversion then block frames for a while:
  poll `{op: "package", status: true}` until `state` is `done` (`path`, `mb`) or `failed` (`error`, and `Logs\Editor.log`).
  The bridge log also gets a `package: done` line.
- `name` names the package and the `.cok` (the release uses `ModularSkiResort`). The op hands it to the game's private
  `PackageHelper.BuildPackage`, which uses it only for the staging folder, the backup folder and `AssetDatabase.packages.AddAsset`
  (`PackageHelper.cs:80, 83, 109`). Nothing is renamed on disk afterward. Without `name`, the op calls the public `CreatePackage`, and the
  package takes the main asset's name as in the Editor (`main`, default the first list entry, `PackageHelper.cs:38`). The output is
  `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.packages\<name>.cok`, next to the game's `.<name>_Backup` folder
  (a copy of the source files, `PackageHelper.cs:83-85`).
- **Hub Card icons (1.0.2).** No prefab references the `<Name>Card.png` assets, so the closure would drop them. The op resolves every
  `gamedata-mirror/ImportedData/SkiResortIcons/*Card.png.cid` to its `ImageAsset` in the user database (optional `icons`: another folder)
  and adds it as an extra root. The reply has `iconsWanted`, `iconsFound` (in the closure) and `iconsMissing`; a real run is refused when
  one is missing or none was found. `tools/check-cok.js` (ICON lines) checks the finished .cok.
- Each call blocks the game for minutes: a dry run took about 3 to 4 minutes in the Editor (2026-11-12). The CDP call of `game_eval` then times
  out after 15 s, so keep the promise on `window` (`engine.call(...).then(r => window.__pk = r)`) and read `window.__pk` when the game
  responds again.
- Quit the game, then move the `.cok` into `mod/SkiResortMod/Package/` before the next start: a `.cok` left in `.packages` loads as a
  local package beside ImportedData (same content ids). Then follow `mod/SkiResortMod/Package/README.md`.

```js
engine.call("skitest.cmd", JSON.stringify({ op: "package", list: "<repo>\\tools\\shipped-prefabs.json", name: "ModularSkiResort" })).then(r => window.__pk = r)
engine.call("skitest.cmd", JSON.stringify({ op: "package", list: "<repo>\\tools\\shipped-prefabs.json", name: "ModularSkiResort", dry: false })).then(r => window.__pk = r)
engine.call("skitest.cmd", JSON.stringify({ op: "package", status: true }))
```
