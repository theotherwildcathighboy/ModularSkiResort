# Import asset tree

Export/import staging for CS2 Editor assets, organized `<category>/<generation letter>/<AssetName>/`.

- **towers/** — line + terminal towers. SHARED across lift types: fixed grip, and the future
  detachable and gondola tiers reuse these. The aerial tram gets its own category
  (`tramtowers/`), now built. `legacy/` holds pre-J iterations (FG2/FG3/FG4) whose numbering
  predates the generation-letter convention.
- **stations/`<lift type>`/** — terminal buildings, by lift type then letter: `fixedgrip/`,
  `detachable/A` and `gondola/A` (`lift_terminal_detach.py`, the gondola one = draft 1 of
  2026-10-11, pre-verdict), and `tram/A` (`tram_station.py`).
- **T-bar** (`lift_tbar.py` builds the models, `lift_tbar_finish.py` exports them): `stations/tbar/A/SkiTBar{Base,Top}A` with their
  own 1024 maps, `towers/P/SkiTBarTower{41,44,48,41Hold,44Hold}A` on the maps of `SkiLiftTowerFG8P`, `chairs/O/SkiTBar{Hanger,Stick}A` on the
  maps of `SkiLiftChair6O`. For an import, `tools/r341/import-folder.js --write` lays the nine folders side by side with flat placeholders. The
  rows in `tools/surface-shares.json` then point the surfaces at the shipped maps.
- **chairs/** — carriers. Chair1–5 are in `legacy/` (pre-letter numbering). J = swan-neck Chair6.
  `M/` holds the fixed-grip triple (`SkiLiftChair6M`) and the detachable quad (`SkiLiftChairDQ4M`).
  The gondola and tram cabins are in the `cabins/` sibling.
- **cables/legacy/** — obsolete modeled-rope-era assets (the drawn line's anchored lanes
  replaced them). Kept for history.
- **props/** — piste-edge decoration. The vanilla per-vertex border spawner places it
  automatically on our run surfaces (DECISIONS 71/73, spec in
  `docs/research/art/snowmaking-props-spec.md`). The set: snow guns (tower / lance / carriage),
  hydrant + standpipe clutter, marker poles, hoses, B-net, trail signs, parked groomer.
  These are plain StaticObjectPrefabs — no utility or net components. The origin sits at
  ground level on the machine's own footprint center. The per-instance offset and yaw come
  from the prefab's SubObject transform, NOT from baked mesh offsets.

- **lodges/** — resort lodges from `assets/blender/lodge.py` (recipe engine on the
  `cs2_bldg.py` kit, recipes in `bldg_recipes.py` + `recipes/`). `A/` = the legacy
  `base_lodge.py` A-frame. `B/` = the 2026-10 lodge ladder: L1 `SkiLodgeAFrameCommercialLowB`
  (prefab SkiAFrameDayLodge), L2 `SkiLodgeHutCommercialLowB` (SkiLodgeHut), L3
  `SkiLodgeChaletCommercialLowB` (SkiLodgeMid), L4 `SkiLodgeSwankyTopCommercialLowB`
  (SkiLodgeSummit), L5 `SkiLodgeSwankyBottomCommercialLowB` (SkiLodgeGrand). Mesh names and
  prefab names differ on purpose. The prefab names are the code catalog's
  (`SkiCatalog.Names`). The `_Win` interior keyword (`CommercialLow`) is part of the asset
  name on purpose (the importer matches the FILE name).
- **buildings/** — non-lodge resort buildings from the same engine, letter `A`:
  `SkiSchoolCommercialLowA` (SkiSchool), `SkiPatrolHutCommercialLowA` (SkiPatrolHut),
  `SkiPatrolHQCommercialLowA` (SkiPatrolHQ). All use the `CommercialLow` keyword (civic-sign
  D11. The kit contract's `Office` for patrol was not built).
- **buildings/K/** — `SkiLodgeSwankyBottomCommercialHighK` (SkiLodgeGrand since 1.1, r21 looks): the T Grand Lodge with the
  CommercialHigh `_Win` shop windows (T304) and the painted porte-cochere roof. Built by `lodge.py --recipe L5 --letter K
  --glass win ... --texpass v1`. It is imported ALONE, with 64 px placeholders for the four LOD0 maps it shares with the
  shipped T sheet and its own 2048 MaskMap. `tools/surface-retarget.js --spec tools/surface-shares.json` then points its
  surface at `SkiSchoolT` (PIPELINE section 5). Never import it with a sheet owner.
- **buildings/A/SkiGroomingShedIndustrialA**, **buildings/A/SkiPumpHouseIndustrialA** (r267: `lodge.py --recipe shed` and
  `--recipe pumphouse` with `--glass win`): lit `_Win` rooms at every LOD, with the Industrial atlas (workshops, no cold tile).
  Each is imported ALONE, with 64 px placeholders for the four LOD0 maps. The retarget rows in `tools/surface-shares.json`
  then point their surfaces at `SkiSchoolT`, as for `buildings/K/`. They have no Emissive map: the rooms are the only light.
  **props/A/SkiPumpRiserA** (`pump_riser.py`) has its own 512 maps.
- **signs/** — `SkiWelcomeSignA` from `assets/blender/welcome_sign.py`: the mesh for
  SkiResortGate's `m_Meshes` (R14). No `_Win`. Its Write Everywhere layout lives in
  `assets/we/` (data only, optional). `B/` = the shared sign sets (`SkiSignSet{Gate,Grand,Hut,
  PatrolHQ,PatrolHut,School}B`, one 2048 sheet at 300 px/m, `cs2_signset.py`).
- **fences/** - `A/SkiSafetyNetA` (the first orange safety-net fence: the 4 m lane-mesh tile that the
  vanilla curve shader repeats along a drawn fence. It rendered opaque in field test 3) and
  `A/SkiNetPostA` (its end post, still in use), from `assets/blender/safety_fence.py` (+
  `safety_fence_stage.py`, the staged prefab JSON under `assets/staging/prefabs/fences/`). Design:
  `docs/research/art/assets-2026-10/design/safety-fence.md`. `B/SkiSafetyNetB` from
  `assets/blender/safety_fence_b.py` is the see-through net that replaces SkiSafetyNetA as the
  SkiSafetyFence lane mesh (vanilla chain-link cutout recipe, a V-robust column atlas). Research:
  `docs/research/fence-cutout-2026-10-29.md`.
- **cabins/** - `A/SkiGondolaCabin8A` and `A/SkiTramCabinA` (`lift_cabin.py`): the gondola and
  tram carriers.
- **tramtowers/** - `A/SkiTramTower{30,45,60}A` (`tram_tower.py`): the aerial tram's lattice
  towers, a separate category from the shared `towers/`. `C/SkiTramTower{30,45,60}D` (`tram_saddle.py --export --letter D`, the
  tower-lean round) sit BESIDE C and share its maps (no PNG of their own).
- **Sibling exports (towers, 2026-11-04):** the lean round's headed DQ / GD meshes `SkiLiftTower<key>T`
  (`lift_head.py --export --letter T`) sit beside their atlas donor in `towers/Q` or `towers/R` (as the A twins do).
  The folder letter is the donor's, and the name letter is the round's.
- **numtiles/** - `A/SkiNumTile{T1,T2,T3}{Blank,N0..N9}A` (`number_tiles.py`, T123): the tower number tiles that the code
  mod hangs on every line tower. Per class, the BlankA owns the texture set and the digits share it (import all 33 in ONE
  action). `A.manifest.json` sits beside the letter folder. Import note: docs/research/lifts/tower-numbers-build-2026-10-20.md §5.2.
- **surfaces/** - `A/SkiRunGroomedA`, `A/SkiRunSnowmakingA` (`ski_surface.py`): run-surface
  textures plus hand-made SurfacePrefab staging. See `surfaces/A/README.md`.
- **junction/** - `B/` (`junction_signs.py`, T324): the junction sign gantries `SkiSignGantry{18,24}B`, blades
  `SkiSignBlade{09,16,20}{L,R,C}B`, plates `SkiSignPlate{Circle,Square,Diamond,Double,Lift}B`, the lift-base boards
  `SkiLiftBoardB` / `SkiLiftBoardPlainB` with the lamps `SkiLiftBoardLamp{Open,Closed}B`, and `SkiTrailMapBoardB`. Code-placed
  props, never saved. Object prefab names and the code contract: `assets/blender/junction_signs.manifest.json`; WE layouts in
  `assets/we/junction/`. Import plan: docs/research/1.1/T324-IMPORT.md.
- **vehicles/** - `A/SkiGroomerA` (`groomer.py`): the snow groomer that the code mod drives on cat tracks. It is a
  StaticObjectPrefab with a purpose 71 light (docs/PIPELINE.md section 6, "Lights on a prop our code moves").
  `B/SkiBusDecalA`: the ski coach livery decal.

Nothing from the 2026-10 round is imported yet (STATE section 1). Current generation per category:

- chairs **M**
- stations **A** (detachable, gondola, tram) and **M** (fixedgrip)
- towers **O**
- tramtowers **A**
- cabins **A**
- lodges **B**
- buildings **A**
- signs **A** (welcome sign) and **B** (sign sets)
- props **A** (snow guns, floodlights, hydrant boxes, the red beacon) and **B** (dressing kit)
- probes **B** (import-behavior probes, not shipped)
- fences **B** (net) and **A** (end post)
- surfaces **A**
- vehicles **A** (groomer) and **B** (coach decal)
- junction **B** (junction signs, T324)

Generator `--out` paths must target the letter folder, e.g. `--out ../import/towers/N`.
Never reuse a generation letter. The Editor mints a new mesh CID per import, and hand-made
prefabs repoint by CID (see docs/PIPELINE.md).

Superseded exports (the pre-pass copies of the 2026-10-11 to 2026-10-13 round) live under
`assets/archive/2026-10-11-13/import/` (moved from `assets/import/archive/`, index in
`docs/research/art/assets-2026-10/archive/INDEX.md`, git-ignored, never imported).
`archive/superseded-rev2-2026-10-11` stays here because `assets/blender/tests/test_tram_station_determinism.py`
(T4) reads it. The generators' manifest scans skip any folder named `archive`.
