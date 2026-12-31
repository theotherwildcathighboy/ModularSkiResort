# preflight.ps1 - repo-wide prefab pre-flight for the Modular Ski Resort pack.
#
# Extends validate_prefab.ps1 (which stays the single-file tool) to the whole install:
#   1. VALIDATE  - the four single-file checks (type-table forward refs, redeclarations,
#                  shell-mangle shapes, brace balance) over every prefab we own.
#   2. RESOLVE   - every $fstrref:"CID:..." must exist as some .cid under ImportedData, or be a listed vanilla asset
#                  CID ($VanillaAssetCids: the still rope meshes' cable geometry and surface).
#   3. VANILLA   - every $fstrref:"UnityGUID:..." / "UnityObjectsMap:..." is listed and
#                  checked against the known-GUID whitelist (unknown = WARN, not failure).
#   4. CIDFILES  - every owned .cid is exactly 32 lowercase hex, no BOM, no newline.
#   5. BOM       - no UTF-8 BOM on owned .Prefab files.
#   6. DUPCID    - no cid value held by two .cid files anywhere under ImportedData (F7 fixer).
#   7. NAMES     - every prefab name of mod/SkiResortMod/Systems/SkiCatalog.cs (the lines between
#                  // NAMES-BEGIN and // NAMES-END) is the root name of exactly one owned prefab whose
#                  root $type is the catalog's PrefabID type. A hub build item carries an icon
#                  (Catalog Phase A, 2026-10-11, docs/research/art/assets-2026-10/catalog-a/phase-a-contract.md
#                  R12, extensibility.md F9 / row 24). Catalog Phase B (code-round-2/round-2-contract.md 1.1, D5,
#                  D14): a line ending ", pending" is a designed name not imported yet. Absent = OK (pending).
#                  Present = WARN until its ", pending" is dropped and its row set Expected (the rows work either way).
#   8. LANES     - every owned NetLaneGeometryPrefab's m_Meshes[].m_Mesh is curve-capable: a known vanilla cable-lane
#                  mesh GUID, or a CID whose mesh prefab carries CurveProperties. No other prefab may reference the superseded August lanes
#                  (SkiLiftHaulRope / SkiLiftHaulRopeB). See DECISIONS 243 and the
#                  PIPELINE.md section 6 lift-line invariant. Bug class: a rigid rope rod ~90 degrees across the line.
#   9. IDIOMS    - PIPELINE.md section 6 rules a file check can catch: HOSTED (no PillarObject on SkiLiftTerminalTower*),
#                  SPAWN (no plain spawn marker on a ServiceUpgrade child), WEATHER (no WeatherObject on a spawnable),
#                  NETNULL (no null m_Lane / m_Piece / m_Section), PROP (no gameplay components on scenery props), KEEP (SkiLiftTowerFG2 present), ARRLEN ($rlength /
#                  $plength match the real array counts). Also in LANES: rope-lane m_Hanging <= its type's ceiling ($RopeSagCeiling, else 0.01).
#  10. SHIPPED   - every (name, type, CID) of tools/shipped-prefabs.json (tools/freeze-shipped.ps1) is still an owned prefab
#                  with that CID (FAIL otherwise). An owned non-RenderPrefab not in the list WARNs until re-frozen.
#  11b. MOVERLIGHT - the prop our code moves (GroomerRules.PrefabName) lights only through purpose 71 EffectSource, carries an
#                  EffectSource row for it to follow, and its far surfaces carry the emissive map (SkiGroomerA).
#                  Its owned light effects are owner-culled (m_DisableDistanceCulling false), so no pool outlives the mesh.
#  13. STUBNET   - every station stub marker net is wider than the widest lift line and has no lanes.
#  14. POWERFLOW - every owned lift line (PowerLinePrefab, not a MarkerNet) carries ElectricityConnection Voltage High (1),
#                  Direction Both (3), Capacity == the vanilla Low-voltage Line's 800000 (DECISIONS 369 / R-1).
#  12d. ALIGN    - tools/check-lift-align.js: carriers pose by LiftMoverMath.CarrierDrop (rope point, not grip top).
#                  Each loop lift type's piece, towers and stations reference one own haul-rope lane (vanilla LV mesh, its type's sag).
#                  LADDER: the tower placeholders' member tops unique by >= 0.1 m, twin E within the line's elevation range, twin
#                  anchors = the support member's, the twins imported together.
#  12b3. ARCHSWAP - tools/check-archetype-swap.js: no released prefab's mesh rows point to meshes that need archetype components
#                  (MeshColor, Stack, Skeleton, Momentum, PlaybackLayer, Emissive, Animated) its meshes did not need at a release
#                  tag; old saves never get them (T256 F1). Bones on Ski prefabs are covered by BoneRetrofitSystem. Needs the tags.
#  12c1b. TRIGGERS - tools/testbridge/trigger-table.mjs --check: the bridge's trigger guard table (helpers.js) matches the mod's
#                  TriggerBinding registrations (a short trigger call killed the game in r45).
#  12c2. SPARERULE - tools/check-spare-rule.js: every `new T(` / `T.New(` of a spare-rule type (10 types) carries `// SPARE-OK: <reason>`.#  12c3. STATIONLANES - tools/check-station-lanes.js: no walk lane in a station's ObjectSubLanes, no walk-path sub-net in its ObjectSubNets
#                  (PEDLANES-RESEARCH option A: island lanes switch the road-front fallback off; releases onto them vanish).
#  12e. GAMESURFACE - tools/game-surface-check.js: the code, prefabs and vanilla references against tools/game-surface.lock.
#                  It also checks the lock against the decompile of its game version, when that tree is beside the repo (patch readiness).
#  12e2. LAYOUTGUARD - tools/layout-guard-gen.js --check: mod/SkiResortMod/Systems/GameLayoutTable.cs (the Burst-held vanilla structs the
#                  layout guard sizes at load) matches tools/game-surface.lock. After a lock --write, run the script.
#  15. LODGEPARK - every lodge tier and the Welcome Sign carry Game.Prefabs.Park (tools/check-lodge-park.ps1).
#                  The stats query requires Game.Buildings.Park.
#  16. VERSION   - ModVersion in PublishConfiguration.xml is MAJOR.MINOR.PATCH and the csproj derives AssemblyVersion / FileVersion from it.
#
# Ownership = directories named Ski* under ImportedData, Ski* prefabs inside the
# Editor library folder (c030ee3ff256df91), plus legacy FixedGripChairLift (reported).
# Exit code: number of FAILURES (warnings don't fail).

param(
    [string]$ImportedData = (Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II\ImportedData")
)

$ErrorActionPreference = "Stop"
# Native stderr under Windows PowerShell 5.1: with "Stop", a node check that writes to stderr (console.error) under 2>&1 raises a
# terminating NativeCommandError and aborts preflight before the summary. Every node check runs through Invoke-Node: "Continue" for the
# call, every line as text. $LASTEXITCODE is global, so the caller still reads the exit code of the check.
function Invoke-Node {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & node @args 2>&1 | ForEach-Object { "$_" } } finally { $ErrorActionPreference = $prev }
}
# Player world: ImportedData is parked (an empty folder, or none), so the prefab checks read the repo's
# gamedata-mirror\ImportedData, the backup of the same files (sync-gamedata.ps1). The result is the same in both worlds; the NOTE line
# says which one was read. An explicit -ImportedData <path> is always honored as given.
$MirrorRoot = Join-Path (Split-Path -Parent $PSScriptRoot) "gamedata-mirror\ImportedData"
$liveHasSki = (Test-Path -LiteralPath $ImportedData) -and [bool](Get-ChildItem -LiteralPath $ImportedData -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "Ski*" } | Select-Object -First 1)
if (-not $liveHasSki -and -not $PSBoundParameters.ContainsKey("ImportedData") -and (Test-Path -LiteralPath $MirrorRoot)) {
    $ImportedData = $MirrorRoot
    Write-Output "NOTE  ImportedData is parked (Player world): every prefab check below reads gamedata-mirror\ImportedData of this checkout"
}
if (-not (Test-Path $ImportedData)) { Write-Output "FATAL: ImportedData not found: $ImportedData"; exit 1 }

# Known vanilla references (docs/PIPELINE.md + docs/research/{vanilla-reuse,golfpack-dissection,trails-surfaces-glades}.md)
$KnownVanilla = @{
    "5d88ac45a40b30341a79535930e3b735" = "High-voltage Cable Lane"
    "37c8abdb015384f4e8b7ce9b5b2b6c9b" = "Low-voltage wire lane"
    "463c051da8a824c4a8f2f830a5011a3e" = "High-voltage Cable Lane Mesh (T01 2026-10-16; SkiTramTrackRope since DECISIONS 573 h; dump-verified)"
    "bbb9724d6daa32241821c52b428c196c" = "Low-voltage Cable Lane Mesh (T01 2026-10-16: SkiTramHaulRope; the FG / DQ / GD haul ropes since DECISIONS 573 h; dump-verified)"
    "59a83de6faed898459bde98b0256b452" = "PowerLinePole01 Marker (MarkerObjectPrefab; the vanilla Low-voltage Marker's node sub-object; T19 2026-10-16 on SkiLiftMarkerLV; dump-verified)"
    "60c0e17c40a5f1b41bf9d2032670b81d" = "Landscaping>Surfaces UI category"
    "5930db6811522d34495a9e16c4fd4c18" = "Landscaping service"
    "a5749eadf2820a247afc6747989ed959" = "Parks&Rec toolbar menu"
    "8ba97fa363a0af1479f01031029da963" = "LargeSportsParks UI category"
    "5c1f656a5ea20284197a71e4997b4187" = "Parks&Rec service"
    "a1b9ab64e2f648a4da17231062c1e066" = "shared RenderedArea material"
    "0f7db8761506813468a9bb7b91f145be" = "WaterVaporFactorySmall VisualEffectAsset (UnityObjectsMap; T46 2026-10-17: SkiSnowGunPlume's VFX graph; read from the installed 1.6.2 resources.assets UnityObjectsMap, the a1b9ab64 material resolving in the same table as the check; dump-verified: vanilla WaterVaporFactorySmallVFX carries a VFX component with a redacted UnityObjectsMap ref)"
    "a534d6be94fb0cb4eb683f62412d0b1a" = "Electricity service (vanilla HV Line ServiceObject)"
    "c92b9810143a9ba4ca5e004fc709d92f" = "vanilla HV Line unlock milestone 1"
    "9af2c85bf8f3400438a82523ed61b8a4" = "vanilla HV Line unlock milestone 2"
    # Relabeled 2026-10-03 (Round M1, hub-u2-spec.md 6.1 b/h). SkiChairliftHV no longer references it
    # (its m_UndergroundPrefab is null since M1). The two station markers still do. Likely, not verified (the dump carries
    # no GUIDs): it is the m_UndergroundPrefab of the vanilla Low-voltage Line and Marker.
    # Relabel, never drop: an unlisted vanilla ref turns into a WARN (section 3 below).
    "9cbf401c04ad63b44a36c0dc0db26e67" = "Low-voltage Ground Cable (m_UndergroundPrefab of the vanilla LV line; used by SkiLiftMarker/LV)"
    "3e47e765f44f210409edf4e6229fd0df" = "Grass Surface 01 unlock requirement (verified: vanilla Grass 01 ships same ref)"
    "ec48568022d46c1448c6620d95f993c1" = "ParkSign placeholder (vanilla CityPark01/02/04 host it; resolves ParkSign01-03). Relabelled 2026-10-13: SkiResortGate no longer references it (S1 sign surgery replaced its ParkSign row, build/s1-finish.md); no owned prefab does. Kept, never dropped"
    "3880b17eed0efbd448e640f6353a7f7b" = "PowerLinePole8m01 mesh (LV service pole, an m_Meshes row on the 4 base stations, 1.0.4; dump-verified: PowerLinePole8m01.Prefab m_Meshes[0])"
    "12633b57802d4a84a8e8c08bbef9091d" = "ElectricalBox02 mesh (LV service box, an m_Meshes row on the 4 base stations, 1.0.4; dump-verified: ElectricalBox02.Prefab m_Meshes[0])"
    "4010d5851d69dbb418c62e6bd4d19759" = "PowerLinePole01 placeholder (verified: Low-voltage Line NetSubObjects m_Object + PowerLinePole8m01 SpawnableObject back-ref; resolves PowerLinePole 8/13/18m)"
    # Vanilla sub-object placeholders of the shipped manifests' rows (fine-detail step 3d, 2026-10-12: every
    # sub_objects / detail1 / detail row GUID of assets/import/**/*.manifest.json, archive excluded). Each is the
    # placeholder GUID its variants' m_Placeholders back-reference in the vanilla dump (%TEMP%\pltar\dump.zip).
    # They are dump-verified by cs2_liftdress.SUBOBJ and / or assets/blender/subobj_bounds.json (lodge.verified_guids).
    "b99325ff4ff4dfd459734d8f765c2597" = "ACVentWallRandom01 placeholder (inferred: variants ACVentWall01/ACVentWall02/ACVentWall03/ACVentWall04 back-ref it; dump-verified subobj_bounds.json)"
    "fb4247f7a6f75b1478d9dd01ac88ce86" = "BarrelRandom01 placeholder (inferred: variants Barrel01/Barrel02/Barrel03 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    # Orange safety-net fence (S1, build/safety-fence.md 4.3): the vanilla UI group and category its staged
    # NetFencePrefab references (read from the installed 1.6.2 resources.assets PrefabsMap, design/safety-fence.md).
    "05564431524791c48846dbd183fd232d" = "UIObject group Landscaping > Pathways (vanilla; the fence's toolbar home until 1.1, r25 moved it to the hub only; no owned prefab holds it)"
    "71df37e0fc45ade46a64fba0eedd7c54" = "UIObjectOverrideGroup Fences category (vanilla; no menu, Find It-side only; r25 dropped the component from the fence)"
    "dbc2499e4450e9749a7ee25125c907bf" = "FlagPole01 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "fa676f526a9a7234897c82f0e27f87f9" = "FlagPole02 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "3a7712ef866489b4db3fa543f5f86e74" = "SportParkFlag01 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "99f8212c93f8f5548b69dea85c85e4c2" = "SportParkTrainingCone02 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "fc5ffc8fb618e0045974f880b5ebd72d" = "CampgroundBench02 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "dc9890337b0b891448ae01040562a0c7" = "ElectricalBox01 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "adb8f5879fe0ae64b886341f8dedd97d" = "ElectricalBox02 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "4f10c06b0f1853547bc9d77c0dfe518b" = "CampgroundFireplace01 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "98c77a4f2885dd541a7a3700edefa21e" = "CampgroundFireplace02 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "a95fff86c89ea3146a5730a81b7ecfba" = "CampgroundFireplace03 (S1 GUID harvest 2026-10-13: resources.assets PrefabsMap, field/2026-10-13/guid-harvest.json)"
    "024ff26a34d89b241b55fd5ea12c5dcc" = "ChairCommercialRandom01 placeholder (inferred: variants ChairCommercial01/ChairCommercial02/ChairCommercial03/ChairCommercial04 back-ref it; dump-verified subobj_bounds.json)"
    "63c46490ab59afd4dae01ee442f1e462" = "DeckChairRandom01 placeholder (inferred: variants DeckChair01/DeckChair02/DeckChair03 back-ref it; dump-verified subobj_bounds.json)"
    "68c87b3894d5ed74d8180dd43c12da30" = "FenceResidentialPieceLowRandom01 placeholder (inferred: variants FenceResidentialPieceLow01/FenceResidentialPieceLow02 back-ref it; dump-verified subobj_bounds.json)"
    "ed041afbdfcc3db4188ce264b34304a2" = "FenceResidentialPieceLowShortRandom01 placeholder (inferred: variants FenceResidentialPieceLowShort01/FenceResidentialPieceLowShort02 back-ref it; dump-verified subobj_bounds.json)"
    "0d01c98e6f7cd9b44ac31084b6ba7ccd" = "FirewoodPileRandom01 placeholder (inferred: variants FirewoodPile01 back-ref it; dump-verified subobj_bounds.json)"
    "c1d98e3e6f5e1204cb071deaf0f74020" = "FirewoodShelterRandom01 placeholder (inferred: variants FirewoodShelter01/FirewoodShelter03 back-ref it; dump-verified subobj_bounds.json)"
    # The Ski Bus Station (tools/make-bus-station-prefab.js): the lanes, lines and paving of the vanilla BusStation02, whose prefab in the
    # dump holds these ids, and four vanilla props by name (tools/vanilla-guid-map.py).
    "54aa39404a85cc74cbe22cea747b59c6" = "Invisible Car Path 1xOneway (the bays)"
    "81c9e0309f4803a4a954aff614f9e944" = "Invisible Road Path 1xOneway (the two side lanes)"
    "934ebd9cc66c40041bc631f0c53821d0" = "Invisible Pedestrian Path (under the red walk)"
    "cd18afa90fdd2ed499af3dabde90708e" = "Pavement Surface 01 (the asphalt)"
    "752b04030e2f29443a1261255f8d10af" = "EU Highway Edge Line (net lane, painted)"
    "f6371fe8d0d4cf94e99e80e301a2783b" = "EU Car Lane Line (net lane, dashed)"
    "49a2ca7d18677ae4189c3c28781aa560" = "RoadArrow Forward placeholder (EU and NA arrow)"
    "6759a2660b0752d40bab880c0fc20f83" = "StreetlightSingle02"
    "c64a43bf7cd87ff4088882a2b2044ec1" = "GroundLightShortRange01"
    "f707ce3af416cb64ea63afcd977c197d" = "GreenBushCity01"
    "8df0703be09426948b5bc3262d86bc04" = "GardenBenchRandom01 placeholder (inferred: variants GardenBench01/GardenBench02/GardenBench03/GardenBench04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "ba47f549eb430ac46a7c1b4cca509594" = "GardenLightRandom01 placeholder (inferred: variants GardenLight01/GardenLight02/GardenLight03 back-ref it; dump-verified subobj_bounds.json)"
    "0bbcb0620e01694448cb78385580351b" = "GasHeaterRandom01 placeholder (inferred: variants GasHeater01/GasHeater02 back-ref it; dump-verified subobj_bounds.json)"
    "3f3008bdf841128428290d4f3678baa7" = "RockRandom01 placeholder (inferred: variants Rock01/Rock06 back-ref it; dump-verified 2026-10-31, meshes about 1 m wide; SkiBusDepot planter rows)"
    "1a4c93c0bf4c1fa438702f35ad299923" = "Bus01 effect (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "4664992baaa28e2419b6651edd4430e8" = "Bus01 effect (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "da77916829a8fdf448723d1eafce10e7" = "Bus01 effect (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "f6114f04a78845643b41b1c44e6efbc4" = "Bus01 effect (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "6d596175b01c2c04d9c174ecd6b96610" = "Bus01 passenger activity (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "8c4ba2f38d2c91344b8dbd24be370996" = "Bus01 passenger activity (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "3fdbb39d2f9bdb543a0c3fdb5450d0a6" = "Bus01 mesh variant (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "692403ec8d6db1b43834cddde8a87f68" = "Bus01 mesh variant (dump-verified 2026-10-31: SkiCoachBus keeps vanilla Bus01's own refs)"
    "c987b53e24a01e744b4a00ee5b1f8a08" = "LightpoleParkRandom01 placeholder (inferred: variants LightpolePark01/LightpolePark02/LightpolePark03/LightpolePark04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "b7e2343fd7ff9f642b77084a04738e43" = "ParasolRandom01 placeholder (inferred: variants Parasol01/Parasol02/Parasol03 back-ref it; dump-verified subobj_bounds.json)"
    "3f8dafc1558bce24597bd8ca898947fa" = "ParkInfosignRandom01 placeholder (inferred: variants ParkInfosign01/ParkInfosign02/ParkInfosign03 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "8d8722db083c3564291e3778cceeb1ae" = "PotRandom01 placeholder (inferred: variants FlowerPot01/FlowerPot02/PlantPot01/PlantPot02 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "b0ea4a4915b28f14a826bb809e02db7a" = "RoofLightRandom01 placeholder (inferred: variants RoofLight01/RoofLight02/RoofLight03/RoofLight04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "dc8abeea43367b24ba2668784a309e56" = "SafetyConeRandom01 placeholder (inferred: variants SafetyCone01/SafetyCone02/SafetyCone03/SafetyCone04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "a4fdfd0ffe3c5fa4bb7cc6522ef81d01" = "SnowmanRandom01 placeholder (inferred: variants Snowman01/Snowman02/Snowman03 back-ref it; dump-verified subobj_bounds.json)"
    "fc058a3d03b337e4794c432a84170316" = "TableSetCommercialRandom01 placeholder (inferred: variants TableSetCommercial01/TableSetCommercial02/TableSetCommercial03/TableSetCommercial04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "41e3c9ba6e1d6b948a6b1bc3499a5397" = "TrashbinRandom01 placeholder (inferred: variants Trashbin01/Trashbin02/Trashbin03/Trashbin04 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "f7955fd41c1617847b4a4138acabcbcb" = "TreeWildRandom01 placeholder (inferred: variants BirchTree01/EU_AlderTree01/NA_HickoryTree01/OakTree01 back-ref it; dump-verified subobj_bounds.json)"
    "96d63256a8b9f4942b1949c7067e6613" = "WallLightRandom01 placeholder (inferred: variants WallLight01/WallLight02/WallLight03/WallLight04 back-ref it; dump-verified subobj_bounds.json)"
    "cfc12fde01d9da24b86ddedd657eaae1" = "WallLightShortRangeRandom01 placeholder (inferred: variants WallLightShortRange01/WallLightShortRange02/WallLightShortRange03 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    "6b6861547d4e1964aa977434af734126" = "WarningLightRandom01 placeholder (inferred: variants WarningLight01/WarningLight02 back-ref it; dump-verified cs2_liftdress.SUBOBJ + subobj_bounds.json)"
    # Fittings v1 (docs/research/art/fittings-2026-10-17.md): roof vents / kitchen exhausts as rows on the lodges at the next import.
    "e334c9885e132684488e4fa21e06d975" = "ACVentRoofRandom01 placeholder (plumbing vents; dump-verified subobj_bounds.json)"
    "57d3607bc6f3c79408a27d4990e38565" = "CommercialACVentRoofRandom01 placeholder (kitchen exhausts; variants CommercialACVentRoof01-06; dump-verified subobj_bounds.json)"
    # Vanilla SPECIFIC variants (T101 round 3, DECISIONS 324, surgery Y 2026-10-19): one named variant per row instead of a Random
    # placeholder. GUIDs from the installed resources.assets PrefabsMap (tools/vanilla-guid-map.py), bounds in assets/blender/subobj_bounds.json.
    "e73db1817f8e60543897e8c94e92d2ae" = "ACMachineRoof01 (heat pump; SkiSchool back wall at grade; PrefabsMap 2026-10-19)"
    "2ea04b52c3797114cb8e4c281a6c91c3" = "ACMachineRoof02 (rooftop unit; SkiSchool flat front roof; PrefabsMap 2026-10-19)"
    "4a2cdf33f0f230547ace4b40393f8a64" = "ACMachineRoof03 (rooftop unit; SkiSchool flat front roof; PrefabsMap 2026-10-19)"
    "7dc1256672985f840a2e4884a5c4f31a" = "WallLight03 (gooseneck sign lamp; SkiSchool; PrefabsMap 2026-10-19)"
    "1ad78f47f5ed32b4a85ae101abc6d7ae" = "ACVentRoof03 (capped pipe vent; patrol hut / HQ, A-frame, hut lodge; PrefabsMap 2026-10-19)"
    "03b1510ce391829409b4f09a7bffaa49" = "GardenLight03 (deck light; A-frame, hut lodge; PrefabsMap 2026-10-19)"
    "9941294ce11529c42a120ac622d61cbd" = "RoofLight03 (downlight; SkiLodgeGrand porte-cochere; PrefabsMap 2026-10-19)"
    "b916e77fd42bccf448ed1020e15673e4" = "EU_Chimney05 (chimney pot; SkiLodgeSummit, SkiLodgeGrand stacks; PrefabsMap 2026-10-19)"
    "64dc87161400b8b4eab7ef0b1f75fda2" = "WallLight04 (carriage lantern; registered by cs2_fittings VARIANT_GUIDS, placed on no prefab yet; PrefabsMap 2026-10-19)"
    # Grooming shed and pump house: names in the vanilla dump (StaticObjectPrefab, SurfacePrefab), ids in the installed
    # resources.assets PrefabsMap (tools/vanilla-guid-map.py).
    "86b686af97567b84b96323b024c2cd5d" = "DoorMatRandom01 placeholder (door mat; SkiGroomingShed; PrefabsMap 2026-12-22)"
    "48b8ca7e3ecc45f44a8d29ab38b57564" = "Tank01 (fuel tank; SkiGroomingShed; PrefabsMap 2026-12-22)"
    "d957573e1af71534aa71c21216d6d9e8" = "CableReel01 (cable reel; SkiGroomingShed, SkiPumpHouse; PrefabsMap 2026-12-22)"
    "152761541f7b0cc49bf30b1e30456653" = "PalletRandom01 placeholder (pallets; SkiGroomingShed, SkiPumpHouse; PrefabsMap 2026-12-22)"
    "9574f89a9bf1fb84b8fac93b71e987e5" = "Concrete Surface 01 (vanilla area prefab, the apron and the door path; SkiGroomingShed, SkiPumpHouse; PrefabsMap 2026-12-22)"
    "0a71340a230caac4cb6d3abf91b6096a" = "Park Stone Surface 01 (vanilla area prefab, the strip along the wall; SkiPumpHouse; drawn in game 2026-12-22)"
    "eeb63c82b3bf6bf498d181decb2c6d08" = "LightpolePark03 (green gooseneck park lamp, one fixed variant; SkiGroomingShed, SkiPumpHouse; PrefabsMap 2026-12-22)"
    # T51 step 1 (docs/research/field/2026-10-15/build/T51-markers-step1.md): the two vanilla rows on the A-frame's apron.
    # Both come from the vanilla dump (%TEMP%\pltar\00_BaseGame\...\WaterTower01 Viewing Deck.Prefab: ObjectSubAreas row 0 and the
    # ObjectSubObjects row at (0, 0, 15.5)) and name2guid.json. Each is used by hundreds of vanilla prefabs (Hangaround Area: 1963 files).
    "eb0c6cfabb61428468ef54336829d021" = "Hangaround Area (vanilla area prefab, HangaroundArea + NavigationArea Pedestrian; T51 2026-10-16: SkiAFrameDayLodge ObjectSubAreas row; dump-verified WaterTower01 Viewing Deck)"
    "c30226ded1fc8d64abee5d0bd2554bc4" = "Pedestrian Spawn Location (vanilla MarkerObjectPrefab, SpawnLocation ConnectionType Pedestrian; T51 step 2 2026-10-19: SkiSchool x4 door markers - a TOP-LEVEL building only, never a ServiceUpgrade child (Route P, 141/143; the SPAWN gate above checks that); asset-markers-spawners.md section a)"
    "d69b0d6310cb4f5469934fd93238e54b" = "Pedestrian Access Location (vanilla MarkerObjectPrefab, TakeoffLocation types 2/2; T51 2026-10-16: SkiAFrameDayLodge x4 ObjectSubObjects rows; dump-verified Game.Prefabs.MarkerObjectPrefab + WaterTower01 Viewing Deck)"
}

# The all-zeros CID is the engine's null-asset sentinel (vanilla HV Cables Piece ships it
# as m_GeometryAsset) - never a broken reference.
$NullCid = "00000000000000000000000000000000"
# Vanilla ASSET CIDs an owned prefab may reference (they live in the game's own databases, not ImportedData). The still rope
# meshes (rope sag round) are the vanilla HV / LV cable lane mesh prefabs with swaying off: same geometry, same
# surface. Values read from the vanilla prefab dump (%TEMP%\pltar\dump.zip: "High-voltage Cable Lane Mesh",
# "Low-voltage Cable Lane Mesh"). Field-verified 2026-11-03: the ropes draw. Add one only from the dump.
$VanillaAssetCids = @{
    "fca90cab9a5b6a1f8aa088fe38f1dcb3" = "High-voltage Cable Lane Mesh geometry (SkiRopeStillHVA Mesh)"
    "5d53b43c3c4f017f458bd94a1ab1275d" = "Low-voltage Cable Lane Mesh geometry (SkiRopeStillLVA Mesh)"
    "106cc56e9f15a135bb6ea7b99d675c2d" = "Powerline Cables surface (both still rope meshes; DECISIONS 269)"
}
$vanillaCidSeen = @{}

# ---- collect owned files -------------------------------------------------------------
$ownedPrefabs = New-Object System.Collections.Generic.List[object]
$ownedCids    = New-Object System.Collections.Generic.List[object]

Get-ChildItem $ImportedData -Directory | Where-Object { $_.Name -like "Ski*" -or $_.Name -eq "FixedGripChairLift" } | ForEach-Object {
    $ownedPrefabs.AddRange(@(Get-ChildItem $_.FullName -Recurse -Filter *.Prefab -File))
    $ownedCids.AddRange(@(Get-ChildItem $_.FullName -Recurse -Filter *.cid -File))
}
$lib = Join-Path $ImportedData "c030ee3ff256df91"
if (Test-Path $lib) {
    Get-ChildItem $lib -Recurse -File | Where-Object { $_.Name -like "Ski*" } | ForEach-Object {
        if ($_.Extension -eq ".Prefab") { $ownedPrefabs.Add($_) }
        if ($_.Extension -eq ".cid")    { $ownedCids.Add($_) }
    }
    Get-ChildItem $lib -Directory | Where-Object { $_.Name -like "Ski*" } | ForEach-Object {
        $ownedPrefabs.AddRange(@(Get-ChildItem $_.FullName -Recurse -Filter *.Prefab -File))
        $ownedCids.AddRange(@(Get-ChildItem $_.FullName -Recurse -Filter *.cid -File))
    }
}
$ownedPrefabs = @($ownedPrefabs | Sort-Object FullName -Unique)
$ownedCids    = @($ownedCids    | Sort-Object FullName -Unique)

# All resolvable CIDs anywhere in the install (vanilla refs never point here, but ours must)
$failures = 0
$warnings = 0
$rows = New-Object System.Collections.Generic.List[string]

# A cid value held by two files is two assets with one GUID. The asset database resolves the reference to
# whichever it indexes (F7 fixer: a bulk copy of ski_icons.py output once could duplicate the launcher's cid).
$allCidValues = @{}
Get-ChildItem $ImportedData -Recurse -Filter *.cid -File | ForEach-Object {
    try { $v = ([IO.File]::ReadAllText($_.FullName)).Trim().ToLower() } catch { return }
    if ($v.Length -eq 32) {
        if ($allCidValues.ContainsKey($v) -and $allCidValues[$v] -ne $_.FullName) {
            $first = $allCidValues[$v].Substring($ImportedData.Length + 1)
            $rows.Add("FAIL  DUPCID    $v : $first and $($_.FullName.Substring($ImportedData.Length + 1))"); $failures++
        }
        else { $allCidValues[$v] = $_.FullName }
    }
}

# ---- 1. validator checks per prefab --------------------------------------------------
function Test-PrefabFile([string]$path) {
    $lines = Get-Content $path
    $declared = @{}
    $errs = New-Object System.Collections.Generic.List[string]
    $braces = 0
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $braces += ([regex]::Matches($line, '{')).Count - ([regex]::Matches($line, '}')).Count
        if ($line.Length -gt 400 -or $line -match '&n |\\n"') { $errs.Add("line $($i+1): suspicious line (len $($line.Length)) - possible shell-mangle") }
        if ($line -match '"\$type":\s*"(\d+)\|([^"]+)"') {
            $idx = [int]$Matches[1]; $name = $Matches[2]
            if ($declared.ContainsKey($idx) -and $declared[$idx] -ne $name) { $errs.Add("line $($i+1): type id $idx redeclared as '$name' (was '$($declared[$idx])')") }
            $declared[$idx] = $name
        }
        elseif ($line -match '"\$type":\s*(\d+)\s*,?\s*$') {
            $idx = [int]$Matches[1]
            if (-not $declared.ContainsKey($idx)) { $errs.Add("line $($i+1): forward/undeclared type reference $idx") }
        }
    }
    if ($braces -ne 0) { $errs.Add("unbalanced braces (delta $braces)") }
    return , $errs
}

$refRe = [regex]'\$fstrref:"(CID|UnityGUID|UnityObjectsMap):([0-9a-fA-F]{32})"'
$vanillaSeen = @{}

foreach ($p in $ownedPrefabs) {
    $rel = $p.FullName.Substring($ImportedData.Length + 1)

    $errs = Test-PrefabFile $p.FullName
    foreach ($e in $errs) { $rows.Add("FAIL  VALIDATE  $rel : $e"); $failures++ }

    $bytes = [IO.File]::ReadAllBytes($p.FullName)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $rows.Add("FAIL  BOM       $rel : UTF-8 BOM present"); $failures++
    }

    $text = [Text.Encoding]::UTF8.GetString($bytes)
    foreach ($m in $refRe.Matches($text)) {
        $kind = $m.Groups[1].Value; $val = $m.Groups[2].Value.ToLower()
        if ($kind -eq "CID") {
            if ($VanillaAssetCids.ContainsKey($val)) {
                if (-not $vanillaCidSeen.ContainsKey($val)) { $vanillaCidSeen[$val] = New-Object System.Collections.Generic.List[string] }
                $vanillaCidSeen[$val].Add($rel)
            }
            elseif (-not $allCidValues.ContainsKey($val) -and $val -ne $NullCid) { $rows.Add("FAIL  RESOLVE   $rel : unresolved CID $val"); $failures++ }
        }
        else {
            if (-not $vanillaSeen.ContainsKey($val)) { $vanillaSeen[$val] = New-Object System.Collections.Generic.List[string] }
            $vanillaSeen[$val].Add($rel)
        }
    }
}

# ---- 3. vanilla ref listing ----------------------------------------------------------
foreach ($k in ($vanillaSeen.Keys | Sort-Object)) {
    $where = ($vanillaSeen[$k] | Sort-Object -Unique) -join ", "
    if ($KnownVanilla.ContainsKey($k)) {
        $rows.Add("OK    VANILLA   $k ($($KnownVanilla[$k]))  <- $where")
    } else {
        $rows.Add("WARN  VANILLA   $k UNLISTED vanilla ref - verify in dump  <- $where"); $warnings++
    }
}

# ---- 4. cid file hygiene -------------------------------------------------------------
foreach ($c in $ownedCids) {
    $rel = $c.FullName.Substring($ImportedData.Length + 1)
    $bytes = [IO.File]::ReadAllBytes($c.FullName)
    $ok = $true
    if ($bytes.Length -ne 32) { $rows.Add("FAIL  CIDFILE   $rel : length $($bytes.Length) (want exactly 32 bytes)"); $failures++; $ok = $false }
    if ($ok) {
        $s = [Text.Encoding]::ASCII.GetString($bytes)
        if ($s -cnotmatch '^[0-9a-f]{32}$') { $rows.Add("FAIL  CIDFILE   $rel : not 32 lowercase hex"); $failures++ }
    }
}

# ---- 7. NAMES: the prefab catalog's names against the owned prefabs ----------------------
# Catalog Phase A (phase-a-contract.md R12; extensibility.md F9, row 24). A prefab's save identity is its PrefabID =
# root $type + name (PrefabSystem.cs:827-865 Serialize, :878-892 the load lookup; tools/decompile/1.6.0f1), so a
# catalog name must be the root "name" of exactly ONE owned prefab, with the catalog's type. Lines between the
# markers must each match the NAMES format exactly; the regex is tests/LiftBatch CatalogTests CT-8's, and it is
# matched case-sensitively here too ([regex]::Match, like CT-8; PowerShell's -match would not be).
# Root identity per owned prefab (both layouts above): the first 4-space-indented "name" and the first
# "$type": "0|Game.Prefabs.X, Game". Library render prefabs are named "X Mesh" and never collide.
# Catalog Phase B (round-2-contract.md 1.1, D5): the grammar gains an optional trailing ", pending" (group 4). A pending
# name with no owned prefab is "OK NAMES ... pending (not imported yet)"; an owned one runs the same type / icon checks
# (a wrong type still FAILs: the type is half the save identity) and then WARNs "pending name exists" so the import
# commit flips it (drop ", pending" and set the row's Expected = true in SkiCatalog.cs; LiftBatch CT-13 pins the pair).
$catalog = Join-Path $PSScriptRoot "..\mod\SkiResortMod\Systems\SkiCatalog.cs"
if (-not (Test-Path -LiteralPath $catalog)) {
    $rows.Add("FAIL  NAMES     SkiCatalog.cs not found: $catalog"); $failures++
}
else {
    $catLines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $catalog).ProviderPath)
    $begin = -1; $end = -1; $nBegin = 0; $nEnd = 0
    for ($i = 0; $i -lt $catLines.Count; $i++) {
        $t = $catLines[$i].Trim()
        if ($t -ceq "// NAMES-BEGIN") { $begin = $i; $nBegin++ }
        elseif ($t -ceq "// NAMES-END") { $end = $i; $nEnd++ }
    }
    $catNames = New-Object System.Collections.Generic.List[object]
    if ($nBegin -ne 1 -or $nEnd -ne 1 -or $begin -gt $end) {
        $rows.Add("FAIL  NAMES     SkiCatalog.cs: $nBegin NAMES-BEGIN / $nEnd NAMES-END marker(s), want one each in that order (format drift)"); $failures++
    }
    else {
        $lineRe = [regex]'^\s*public const string \w+\s*=\s*"([^"]+)";\s*//\s*(\w+Prefab)(?:,\s*item\s+(\w+))?(?:,\s*(pending))?\s*$'
        for ($i = $begin + 1; $i -lt $end; $i++) {
            $m = $lineRe.Match($catLines[$i])
            if (-not $m.Success) {
                $rows.Add("FAIL  NAMES     SkiCatalog.cs line $($i + 1) does not match the NAMES format (format drift): $($catLines[$i].Trim())"); $failures++
                continue
            }
            $item = ""
            if ($m.Groups[3].Success) { $item = $m.Groups[3].Value }
            $catNames.Add([pscustomobject]@{ Name = $m.Groups[1].Value; Type = $m.Groups[2].Value; Item = $item; Pending = $m.Groups[4].Success })
        }
        if ($catNames.Count -eq 0) { $rows.Add("FAIL  NAMES     SkiCatalog.cs: 0 names between the markers (format drift)"); $failures++ }
    }

    $idRoot = (Resolve-Path -LiteralPath $ImportedData).ProviderPath.TrimEnd('\')
    $rootNameRe = [regex]'(?m)^ {4}"name":\s*"([^"]+)"'
    $rootTypeRe = [regex]'"\$type":\s*"0\|Game\.Prefabs\.(\w+), Game"'
    $iconRe = [regex]'"m_Icon":\s*"(?:assetdb://|Media/)'   # an imported icon, or a vanilla Media/ one (the safety net fence keeps the vanilla fence icon)
    $roots = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
    foreach ($p in $ownedPrefabs) {
        $text = [IO.File]::ReadAllText($p.FullName)
        $nm = $rootNameRe.Match($text)
        if (-not $nm.Success) { continue }
        $tm = $rootTypeRe.Match($text)
        $type = "?"
        if ($tm.Success) { $type = $tm.Groups[1].Value }
        $rel = $p.FullName
        if ($rel.StartsWith($idRoot + "\", [StringComparison]::OrdinalIgnoreCase)) { $rel = $rel.Substring($idRoot.Length + 1) }
        $key = $nm.Groups[1].Value
        if (-not $roots.ContainsKey($key)) { $roots[$key] = New-Object System.Collections.Generic.List[object] }
        $roots[$key].Add([pscustomobject]@{ Rel = $rel; Type = $type; Icon = $iconRe.IsMatch($text); UI = $text.Contains("|Game.Prefabs.UIObject, Game") })
    }

    foreach ($n in $catNames) {
        $label = "$($n.Name) ($($n.Type))"
        if (-not $roots.ContainsKey($n.Name)) {
            if ($n.Pending) { $rows.Add("OK    NAMES     $label pending (not imported yet)"); continue }
            $rows.Add("FAIL  NAMES     ${label}: no owned prefab named '$($n.Name)'"); $failures++
            continue
        }
        $found = $roots[$n.Name]
        if ($found.Count -gt 1) {
            $rows.Add("WARN  NAMES     ${label}: $($found.Count) owned prefabs carry this root name (ambiguous identity): $((($found | ForEach-Object { $_.Rel }) -join ', '))"); $warnings++
        }
        $hit = $null
        foreach ($f in $found) { if ($f.Type -ceq $n.Type) { $hit = $f; break } }
        if ($null -eq $hit) {
            $rows.Add("FAIL  NAMES     ${label}: root type $((($found | ForEach-Object { $_.Type }) -join ', ')) != the catalog's $($n.Type) (the PrefabID type is half the save identity) <- $((($found | ForEach-Object { $_.Rel }) -join ', '))"); $failures++
            continue
        }
        # A hub-only item (no UIObject: no vanilla menu, the snow sheds) carries its hub Card instead: SkiResortIcons\<Name>Card.png + .cid
        $card = Join-Path $idRoot ("SkiResortIcons\" + $n.Name + "Card.png")
        if ($n.Item -ne "" -and -not $hit.Icon -and -not $hit.UI -and (Test-Path -LiteralPath $card) -and (Test-Path -LiteralPath ($card + ".cid"))) {
            $rows.Add("OK    NAMES     $label, item $($n.Item): hub only (no UIObject), Card SkiResortIcons\$($n.Name)Card.png <- $($hit.Rel)")
            continue
        }
        if ($n.Item -ne "" -and -not $hit.Icon) {
            $rows.Add("FAIL  NAMES     ${label}, item $($n.Item): no `"m_Icon`": `"assetdb://...`" in $($hit.Rel) (a build tile without an icon)"); $failures++
            continue
        }
        if ($n.Pending) {
            $rows.Add("WARN  NAMES     ${label}: pending name exists - drop `", pending`" and set Expected = true in SkiCatalog.cs <- $($hit.Rel)"); $warnings++
            continue
        }
        $rows.Add("OK    NAMES     $label <- $($hit.Rel)")
    }
}

# ---- 8. LANES: every rope/wire lane's mesh must be able to bend (PIPELINE.md section 6) ------
# A lift-line lane is bent into the lane curve by its mesh's CurveProperties (HangingSwaying / SubFlow). The
# August 2026 custom chain (SkiLiftHaulRope / SkiLiftHaulRopeB -> "SkiLiftCable64 Mesh") has none, so a lane that
# meshes with it draws as a rigid 64 m rod ~90 degrees across the line; the S1 round copied HaulRopeB for the DQ,
# gondola and tram lanes and shipped exactly that. The rule, per owned NetLaneGeometryPrefab, for each
# m_Meshes[].m_Mesh: a UnityGUID must be a known vanilla CABLE-LANE MESH ($CableLaneMeshes below, dump-verified to
# carry CurveProperties); a CID must resolve to a mesh prefab under ImportedData whose components include
# CurveProperties. A lane that fails is a FAIL, unless it is one of the retained-but-superseded August lanes
# ($SupersededLanes), which are then only legal while NO other owned prefab (outside the superseded chain
# $SupersededChain) references them by CID. Add a new vanilla lane mesh GUID to $CableLaneMeshes only after
# checking the dump for CurveProperties on it.
$CableLaneMeshes = @{
    "463c051da8a824c4a8f2f830a5011a3e" = "High-voltage Cable Lane Mesh (CurveProperties HangingSwaying+SubFlow; dump-verified, DECISIONS 243)"
    "bbb9724d6daa32241821c52b428c196c" = "Low-voltage Cable Lane Mesh (CurveProperties; dump-verified, DECISIONS 243)"
}
$SupersededLanes = @("SkiLiftHaulRope", "SkiLiftHaulRopeB")
# Rope sag ceilings per own rope lane (m_Hanging = mid-span sag / span). Docs research rope-sag-2026-11-03: real ropes sag
# 0.02-0.10, the tram's long spans most. Any other rope lane: 0.01.
$RopeSagCeiling = @{ "SkiFixedGripHaulRope" = 0.02; "SkiDetachableHaulRope" = 0.025; "SkiGondolaHaulRope" = 0.025;
                     "SkiTramTrackRope" = 0.04; "SkiTramHaulRope" = 0.04 }
$SupersededChain = @("FixedGripChairLift", "SkiLiftSection", "SkiLiftPiece", "SkiLiftHaulRope", "SkiLiftHaulRopeB")
$laneMeshRe = [regex]'"m_Mesh":\s*(?:\$fstrref:"(CID|UnityGUID|UnityObjectsMap):([0-9a-fA-F]{32})"|null)'
$laneNameRe = [regex]'(?m)^ {4}"name":\s*"([^"]+)"'
$supersededCids = @{}
$laneCount = 0
foreach ($p in $ownedPrefabs) {
    $text = [IO.File]::ReadAllText($p.FullName)
    if ($text -notmatch '"\$type":\s*"0\|Game\.Prefabs\.NetLaneGeometryPrefab, Game"') { continue }
    $laneCount++
    $rel = $p.FullName.Substring($ImportedData.Length + 1)
    $nm = $laneNameRe.Match($text)
    $laneName = $p.BaseName
    if ($nm.Success) { $laneName = $nm.Groups[1].Value }
    $meshRefs = $laneMeshRe.Matches($text)
    $why = New-Object System.Collections.Generic.List[string]
    if ($meshRefs.Count -eq 0) { $why.Add("no m_Meshes[].m_Mesh found") }
    foreach ($m in $meshRefs) {
        if (-not $m.Groups[1].Success) { $why.Add("m_Mesh is null (no mesh at all)"); continue }
        $kind = $m.Groups[1].Value; $val = $m.Groups[2].Value.ToLower()
        if ($kind -eq "UnityGUID") {
            if (-not $CableLaneMeshes.ContainsKey($val)) { $why.Add("UnityGUID mesh $val is not a known vanilla cable-lane mesh (tag it in `$CableLaneMeshes only after the dump shows CurveProperties on it)") }
        }
        elseif ($kind -eq "CID") {
            if (-not $allCidValues.ContainsKey($val)) { $why.Add("mesh CID $val does not resolve") ; continue }
            $meshPath = $allCidValues[$val]
            if ($meshPath.EndsWith(".cid")) { $meshPath = $meshPath.Substring(0, $meshPath.Length - 4) }
            if (-not (Test-Path -LiteralPath $meshPath)) { $why.Add("mesh CID $val has no prefab file beside its .cid"); continue }
            if ([IO.File]::ReadAllText($meshPath) -notmatch 'Game\.Prefabs\.CurveProperties') {
                $why.Add("mesh CID $val ($([IO.Path]::GetFileName($meshPath))) has no CurveProperties - it draws as a rigid rod")
            }
        }
        else { $why.Add("m_Mesh uses $kind (unsupported for a lane mesh)") }
    }
    if ($why.Count -eq 0) {
        # Rope sag per lift type (PIPELINE constants table, the catalog's Envelope.LaneHanging, LiftBatch CT-12). Each own rope
        # lane may sag at most its type's value. Any other rope lane may sag at most 0.01 (the superseded HaulRopeB 0.03 sagged like a power
        # line). Rope classes = utility type 64 (HV) and 8 (LV). The fence lane (16) is exempt.
        $um = [regex]::Match($text, '"m_UtilityType":\s*(\d+)'); $hm = [regex]::Match($text, '"m_Hanging":\s*([0-9.]+)')
        $sagCap = if ($RopeSagCeiling.ContainsKey($laneName)) { $RopeSagCeiling[$laneName] } else { 0.01 }
        if ($um.Success -and $hm.Success -and (@("64", "8") -contains $um.Groups[1].Value) -and [double]::Parse($hm.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) -gt $sagCap) {
            $rows.Add("FAIL  LANES     ${rel}: rope lane m_Hanging $($hm.Groups[1].Value) > $sagCap (the per-type rope sag ceiling, PIPELINE constants table)"); $failures++
        }
        else { $rows.Add("OK    LANES     $laneName : curve-capable mesh <- $rel") }
        continue
    }
    if ($SupersededLanes -contains $laneName) {
        $cidFile = $p.FullName + ".cid"
        if (Test-Path -LiteralPath $cidFile) { $supersededCids[([IO.File]::ReadAllText($cidFile).Trim().ToLower())] = $laneName }
        $rows.Add("OK    LANES     $laneName : SUPERSEDED August lane, retained (legal only while nothing outside the superseded chain references it) <- $rel")
        continue
    }
    foreach ($w in $why) { $rows.Add("FAIL  LANES     ${rel}: $w"); $failures++ }
}
if ($supersededCids.Count -gt 0) {
    foreach ($p in $ownedPrefabs) {
        $text = [IO.File]::ReadAllText($p.FullName)
        $nm = $laneNameRe.Match($text)
        $nameHere = $p.BaseName
        if ($nm.Success) { $nameHere = $nm.Groups[1].Value }
        if ($SupersededChain -contains $nameHere) { continue }
        foreach ($k in $supersededCids.Keys) {
            if ($text.ToLower().Contains("cid:$k")) {
                $rows.Add("FAIL  LANES     $($p.FullName.Substring($ImportedData.Length + 1)): references the SUPERSEDED lane $($supersededCids[$k]) (CID $k) - use the vanilla HV lane UnityGUID:5d88ac45a40b30341a79535930e3b735 or a lane whose mesh carries CurveProperties"); $failures++
            }
        }
    }
}
if ($laneCount -eq 0) { $rows.Add("WARN  LANES     no owned NetLaneGeometryPrefab found (check the ownership filter)"); $warnings++ }

# ---- 9. IDIOMS: PIPELINE.md section 6 rules that a file check can catch (lessons that became gates) -------
# Each row names the DECISIONS entry that paid for the rule; the idiom text lives in docs/PIPELINE.md section 6.
#   HOSTED   hosted terminal towers (SkiLiftTerminalTower*) never carry PillarObject (entry 8 / PIPELINE section 6): the
#            flag chain is an else-if and PillarData preempts the UtilityObject branch that grants IgnoreSecondaryCollision.
#   SPAWN    a ServiceUpgrade child never references the plain Pedestrian / Restricted Spawn Location markers (entries
#            141 / 143 / 248): the engine pairs the lodge's plain mask-0 markers with the sign's and the sign reads
#            "No pedestrian access". Use Pedestrian Access Location (d69b0d63...) + Hangaround Area (eb0c6cfa...).
#   WEATHER  WeatherObject never rides a SpawnableObject / placeholder-group member (entry 76 trap 1): CheckRequirements
#            returns false and deletes the prop in every season.
#   NETNULL  net prefabs: m_Lane / m_Piece / m_Section (and a NetSubObjects m_Object) are never null - NetInitializeSystem
#            dereferences them unguarded and the game hard-crashes (SPEC 8.3, the Editor "Duplicate" trap).
#   KEEP     owned prefabs nothing references but that the engine reaches through a back-reference must stay: the
#            SkiLiftTowerFG2 object prefab in the Editor library is the 8 m tower family member (entry 173, "the FG2 trap");
#            deleting it leaves RESOLVE green and buries the towers 4 m.
#   PROP     scenery props (SkiSnowGun*, SkiPisteFloodlight*, SkiHydrantBox*, SkiBeacon*) carry none of the gameplay/network
#            components (prop-integration-plan.md section 4: UtilityObject, PillarObject, ObjectSubLanes/Nets, UI/service/economy ...).
#   ARRLEN   Odin arrays: "$rlength" / "$plength" equals the real element count of "$rcontent" / "$pcontent"
#            (T51 / entry 248: validate_prefab.ps1 never checked it). Hand-made prefabs only - the Editor's own
#            RenderPrefab "Mesh" files are skipped (they are not strict JSON and are never hand-edited).
Add-Type -AssemblyName System.Web.Extensions
$jsonSer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$jsonSer.MaxJsonLength = [int]::MaxValue; $jsonSer.RecursionLimit = 4000
$script:arrBad = New-Object System.Collections.Generic.List[string]
function Test-OdinArrays($node, [string]$where) {
    if ($node -is [System.Collections.IDictionary]) {
        foreach ($pair in @(@('$rlength', '$rcontent'), @('$plength', '$pcontent'))) {
            if ($node.ContainsKey($pair[0])) {
                $content = $node[$pair[1]]
                $actual = -1
                if ($null -ne $content) { $actual = @($content).Count }
                if ($actual -ne [int]$node[$pair[0]]) { $script:arrBad.Add("$where : $($pair[0]) = $($node[$pair[0]]) but $($pair[1]) holds $actual") }
            }
        }
        foreach ($k in @($node.Keys)) { Test-OdinArrays $node[$k] "$where/$k" }
    }
    elseif (($node -is [System.Collections.IList]) -and -not ($node -is [string])) {
        $i = 0; foreach ($e in $node) { Test-OdinArrays $e "$where[$i]" ; $i++ }
    }
}
$spawnGuids = @("c30226ded1fc8d64abee5d0bd2554bc4", "aecdab70637b3bb40ab53772984876e1")
$idiomRows = 0
$arrSkipped = 0
foreach ($p in $ownedPrefabs) {
    $rel = $p.FullName.Substring($ImportedData.Length + 1)
    $text = [IO.File]::ReadAllText($p.FullName)
    $isRender = $text -match '"\$type":\s*"0\|Game\.Prefabs\.RenderPrefab'
    $nm = [regex]::Match($text, '(?m)^ {4}"name":\s*"([^"]+)"')
    $rootName = $p.BaseName
    if ($nm.Success) { $rootName = $nm.Groups[1].Value }

    if (($rootName -like "SkiLiftTerminalTower*") -and ($text -match 'Game\.Prefabs\.PillarObject')) {
        $rows.Add("FAIL  HOSTED    ${rel}: a hosted terminal tower carries PillarObject (UtilityObject + StandingObject ONLY)"); $failures++
    }
    # PROP: scenery props (snow guns, floodlights, hydrants, beacons) carry NONE of the gameplay / network components.
    # Reason (prop-integration-plan.md section 4): a decorative prop on a run border must never plant lanes, bill, place or light.
    if (($rootName -match '^Ski(SnowGun|PisteFloodlight|HydrantBox|Beacon)') -and ($text -match '"\$type":\s*"0\|Game\.Prefabs\.StaticObjectPrefab, Game"')) {
        $forbidden = [regex]::Matches($text, 'Game\.Prefabs\.(UtilityObject|PillarObject|ObjectSubLanes|ObjectSubNets|PlaceableObject|UIObject|Unlockable|ServiceObject|CityServiceBuilding|ServiceUpkeepItem|Workplace|ServiceConsumption|Attraction|LeisureProvider|ServiceCoverage|BuildingTerraformOverride|StreetLightObject|WeatherObject|PlaceholderObject)\b') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        if ($forbidden) { $rows.Add("FAIL  PROP       ${rel}: scenery prop carries $($forbidden -join ', ') (prop-integration-plan.md section 4; PIPELINE section 6)"); $failures++ }
        # T46 (snow-gun-plume-2026-10-17.md section 3): OUR EffectPrefab (Disaster + a lease) gates a prop VFX,
        # never a vanilla Operational-gated VFX. On a prop, that one is always on. The only per-instance switch for
        # Operational (Game.Buildings.Extension) is a Burst crash class on props (BuildingLotRenderSystem).
        $opVfx = [regex]::Matches($text, 'UnityGUID:(9c2a3524858d71648877eb2e25375199|1c3a42b06b7d07a478704b8ad0ad7a4e|99d95c6abfdb5114180ed7f75837c364|30b9f1f56fc96274bb7c0c76ca80df30|cd4b962b7ecd94a4a860b6686b251ba2|02a8e7da8dbccc04fb2dc98d62260cc2)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        if ($opVfx) { $rows.Add("FAIL  PROP       ${rel}: scenery prop references a vanilla Operational-gated VFX ($($opVfx -join ', ')): always on, use SkiSnowGunPlume (PIPELINE section 6 Plumes)"); $failures++ }
    }
    if ($text -match 'Game\.Prefabs\.ServiceUpgrade, Game') {
        foreach ($g in $spawnGuids) {
            if ($text.ToLower().Contains($g)) { $rows.Add("FAIL  SPAWN     ${rel}: a ServiceUpgrade child references the plain spawn marker $g (entries 141/143/248: 'No pedestrian access'); use Pedestrian Access Location + Hangaround Area"); $failures++ }
        }
    }
    if (($text -match 'Game\.Prefabs\.WeatherObject') -and ($text -match 'Game\.Prefabs\.(SpawnableObject|PlaceholderObject)')) {
        $rows.Add("FAIL  WEATHER   ${rel}: WeatherObject on a spawnable / placeholder-group member (entry 76: the prop is deleted in every season)"); $failures++
    }
    foreach ($m in [regex]::Matches($text, '"(m_Lane|m_Piece|m_Section)":\s*null')) {
        $rows.Add("FAIL  NETNULL   ${rel}: $($m.Groups[1].Value) is null (NetInitializeSystem dereferences it unguarded: hard crash, SPEC 8.3)"); $failures++
    }
    if (($text -match 'Game\.Prefabs\.NetSubObjects') -and ($text -match '"m_Object":\s*null')) {
        $rows.Add("FAIL  NETNULL   ${rel}: a NetSubObjects row has m_Object null (hard crash, SPEC 8.3)"); $failures++
    }
    if (-not $isRender) {
        $idiomRows++
        $parsed = $null
        # Odin writes a UnityEngine.AnimationCurve (an EffectSource curve, copied from vanilla EU_Snowplow01 onto SkiGroomerA) in a non-JSON shape.
        # It writes an unnamed Keyframe[] member after "$type", and two bare wrap-mode numbers before the closing brace. Name both so the file
        # parses and ARRLEN still counts the keyframes. A "$type" followed by ", {" never occurs in strict JSON, so nothing else matches.
        $jsonText = $text -replace '\$fstrref:("[^"]*")', '$1'
        $jsonText = [regex]::Replace($jsonText, '("\$type":\s*(?:"[^"]*"|\d+)),(\s*)\{(?=\s*"\$id")', '$1,$2"$$keys": {')
        $jsonText = [regex]::Replace($jsonText, '\}(\s*),(\s*)(-?\d+),(\s*)(-?\d+)(\s*)\}', '}$1,$2"$$preWrap": $3,$4"$$postWrap": $5$6}')
        try { $parsed = $jsonSer.DeserializeObject($jsonText) }
        catch {
            # Odin writes a UnityEngine.Color as bare numbers after its "$type" line (not strict JSON). The script skips and counts those few files.
            # Any other parse failure is a real malformed prefab.
            if ($text -match '"\$type":\s*"\d+\|UnityEngine\.Color,') { $arrSkipped++ }
            else { $rows.Add("FAIL  ARRLEN     ${rel}: does not parse as JSON once `$fstrref is quoted ($($_.Exception.Message.Split([char]10)[0]))"); $failures++ }
        }
        if ($null -ne $parsed) {
            $script:arrBad.Clear()
            Test-OdinArrays $parsed ""
            foreach ($b in $script:arrBad) { $rows.Add("FAIL  ARRLEN     ${rel}: $b"); $failures++ }
        }
    }
}
if ($lib -and (Test-Path $lib)) {
    $fg2 = @(Get-ChildItem (Join-Path $lib "SkiLiftTowerFG2") -Filter "SkiLiftTowerFG2_*.Prefab" -File -ErrorAction SilentlyContinue)
    if ($fg2.Count -eq 0) { $rows.Add("FAIL  KEEP       c030ee3ff256df91\SkiLiftTowerFG2\SkiLiftTowerFG2_*.Prefab is missing (the 8 m FG tower family member; entry 173 'the FG2 trap')"); $failures++ }
    else { $rows.Add("OK    KEEP      SkiLiftTowerFG2 object prefab present") }
    # CARRIERCOLOR: every carrier body / grip mesh in catalog/carriers.json carries ColorProperties on LOD0. The grip round
    # (590) and B2 (592 m) imported new carrier letters without it. Every chair, cabin and tram rendered flat white in the owner's test.
    $carriersPath = Join-Path $PSScriptRoot "..\catalog\carriers.json"
    if (Test-Path $carriersPath) {
        $cc = Get-Content $carriersPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $ccMeshes = @()
        foreach ($p in $cc.carriers.PSObject.Properties) { if ($p.Value.split) { $ccMeshes += $p.Value.split.body_mesh; $ccMeshes += $p.Value.split.grip_mesh } }
        $ccBad = @()
        foreach ($m in $ccMeshes) {
            $f = @(Get-ChildItem (Join-Path $lib $m) -Filter "$m Mesh_*.Prefab" -File -ErrorAction SilentlyContinue)
            if ($f.Count -ne 1 -or -not (Select-String -Path $f[0].FullName -SimpleMatch "Game.Prefabs.ColorProperties" -Quiet)) { $ccBad += $m }
        }
        if ($ccBad.Count -gt 0) { $rows.Add("FAIL  CARRIERCOLOR LOD0 without ColorProperties (renders white): $($ccBad -join ', ')"); $failures++ }
        else { $rows.Add("OK    CARRIERCOLOR $($ccMeshes.Count) carrier body / grip LOD0 mesh(es) carry ColorProperties") }
    }
    # SHEDTILING (r24 art pass 3, PIPELINE "Turn net texture tiling off"): with the game's net texture tiling on, the snow shed's
    # grass and concrete smear along every edge. Each SkiSnowShed piece mesh carries NetPieceTiling m_DisableTextureTiling: true.
    $shedPieces = @(Get-ChildItem $lib -Directory -Filter "SkiSnowShed*Piece?" -ErrorAction SilentlyContinue)
    $stBad = @()
    foreach ($d in $shedPieces) {
        $f = @(Get-ChildItem $d.FullName -Filter "$($d.Name) Mesh_*.Prefab" -File -ErrorAction SilentlyContinue)
        if ($f.Count -ne 1 -or -not (Select-String -Path $f[0].FullName -Pattern '"m_DisableTextureTiling":\s*true' -Quiet)) { $stBad += $d.Name }
    }
    if ($stBad.Count -gt 0) { $rows.Add("FAIL  SHEDTILING piece mesh(es) without NetPieceTiling m_DisableTextureTiling true (texture smears along the edge): $($stBad -join ', ')"); $failures++ }
    elseif ($shedPieces.Count -gt 0) { $rows.Add("OK    SHEDTILING $($shedPieces.Count) snow shed piece mesh(es) turn the net texture tiling off") }
}
$rows.Add("OK    IDIOMS    $idiomRows hand-made prefab(s) scanned (HOSTED, SPAWN, WEATHER, NETNULL, PROP, ARRLEN; $arrSkipped skipped by ARRLEN: Odin Color literals)")

# ---- 10. SHIPPED: the frozen shipped-prefab list -------------------------------------------------------
# tools/shipped-prefabs.json (written by tools/freeze-shipped.ps1 from gamedata-mirror; its header has the rules) lists every
# owned non-RenderPrefab as (name, type, cid). A save names a prefab by (type, name, hash) and our other prefabs by CID
# (Game.Prefabs/PrefabID.cs:45-52; constraints doc section 0 mechanisms 1-4), so for every listed entry the live install
# must still hold an owned prefab with that root name and type whose .Prefab.cid is unchanged: else FAIL (section 3 rule 1:
# never rename / retype / re-CID; rule 4: never delete). An owned prefab NOT in the list is a WARN until the list is
# regenerated (tools/sync-gamedata.ps1, then tools/freeze-shipped.ps1). Release day: tools/freeze-shipped.ps1 -Release x.y.z.
$shippedPath = Join-Path $PSScriptRoot "shipped-prefabs.json"
if (-not (Test-Path -LiteralPath $shippedPath)) {
    $rows.Add("FAIL  SHIPPED   tools/shipped-prefabs.json is missing (run tools/freeze-shipped.ps1)"); $failures++
}
else {
    $shipped = Get-Content -LiteralPath $shippedPath -Raw | ConvertFrom-Json
    $shIdRoot = (Resolve-Path -LiteralPath $ImportedData).ProviderPath.TrimEnd('\')
    $shNameRe = [regex]'(?m)^ {4}"name":\s*"([^"]+)"'
    $shTypeRe = [regex]'"\$type":\s*"0\|Game\.Prefabs\.(\w+), Game"'
    $live = @{}
    foreach ($p in $ownedPrefabs) {
        $text = [IO.File]::ReadAllText($p.FullName)
        $tm = $shTypeRe.Match($text); $nm = $shNameRe.Match($text)
        if (-not $tm.Success -or -not $nm.Success -or $tm.Groups[1].Value -ceq "RenderPrefab") { continue }
        $cid = ""
        if (Test-Path -LiteralPath ($p.FullName + ".cid")) { $cid = ([IO.File]::ReadAllText($p.FullName + ".cid")).Trim().ToLower() }
        $k = "$($tm.Groups[1].Value):$($nm.Groups[1].Value)"
        if (-not $live.ContainsKey($k)) { $live[$k] = New-Object System.Collections.Generic.List[object] }
        $live[$k].Add([pscustomobject]@{ Cid = $cid; Rel = $p.FullName.Substring($shIdRoot.Length + 1) })
    }
    $frozen = @{}
    $shOk = 0
    foreach ($e in $shipped.prefabs) {
        $k = "$($e.type):$($e.name)"; $frozen[$k] = $true
        if (-not $live.ContainsKey($k)) {
            $rows.Add("FAIL  SHIPPED   $k (cid $($e.cid), was $($e.file)) is gone: a shipped prefab was renamed, retyped or deleted (constraints section 3 rules 1 / 4; ObsoleteIdentifiers if unavoidable)"); $failures++
            continue
        }
        if (-not ($live[$k] | Where-Object { $_.Cid -eq $e.cid })) {
            $rows.Add("FAIL  SHIPPED   ${k}: .Prefab.cid $((($live[$k] | ForEach-Object { $_.Cid }) -join ', ')) != the frozen $($e.cid) (rule 1 / row 7a: keep the old file's CID) <- $((($live[$k] | ForEach-Object { $_.Rel }) -join ', '))"); $failures++
            continue
        }
        $shOk++
    }
    # the prefabs of a type that only developer builds offer wait for their release (gate tools/check-unreleased.js)
    $unreleasedList = Get-Content -LiteralPath (Join-Path $PSScriptRoot "unreleased-prefabs.json") -Raw | ConvertFrom-Json
    $unreleased = @($unreleasedList.prefixes) + @($unreleasedList.objects)
    $waiting = 0
    foreach ($k in ($live.Keys | Sort-Object)) {
        $rootName = $k.Substring($k.IndexOf(':') + 1)
        if (@($unreleased | Where-Object { $rootName.StartsWith($_, [StringComparison]::Ordinal) }).Count -gt 0) { $waiting++; continue }
        if (-not $frozen.ContainsKey($k)) {
            $rows.Add("WARN  SHIPPED   $k not in tools/shipped-prefabs.json <- $((($live[$k] | ForEach-Object { $_.Rel }) -join ', ')) (new prefab: tools/sync-gamedata.ps1, then tools/freeze-shipped.ps1)"); $warnings++
        }
    }
    $relState = if ($shipped.released) { "released $($shipped.released)" } else { "provisional, not released" }
    if ($waiting -gt 0) { $rows.Add("OK    SHIPPED   $waiting unreleased prefab(s) ($($unreleased -join ', ')) are not frozen yet") }
    $rows.Add("OK    SHIPPED   $shOk of $(@($shipped.prefabs).Count) frozen prefab(s) present with their CID ($relState; list of $($shipped.generated))")

    # A building or vehicle can be selected, and its panel shows Assets.NAME[prefab]: without a string the player reads the raw key.
    $localeText = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "..\mod\SkiResortMod\LocaleEN.cs"))
    $selectable = @($shipped.prefabs | Where-Object { $_.type -ceq "BuildingPrefab" -or $_.type -ceq "CarPrefab" })
    $unnamed = @($selectable | Where-Object { -not $localeText.Contains("Assets.NAME[$($_.name)]") })
    foreach ($e in $unnamed) { $rows.Add("FAIL  SHIPPED   $($e.type):$($e.name) has no Assets.NAME row in LocaleEN.cs: its panel would show the raw key"); $failures++ }
    if ($unnamed.Count -eq 0) { $rows.Add("OK    SHIPPED   $($selectable.Count) selectable prefab(s) have a name in LocaleEN.cs") }
}

# ---- 11. EMISSIVE: no BuildingActive (72) light on an owned mesh prefab ------------
# EmissiveProperties.Purpose 72 = BuildingActive: ObjectInterpolateSystem.cs:1194-1198 drives it to 0 unless the entity
# is a Building with BuildingOption.Inactive clear - dark on every ServiceUpgrade child and on stations. The engine's own
# importer gives an emissive map 34 = DecorativeLight @ 5 (AssetImportPipeline.cs:2259), which only needs electricity.
# 71 = EffectSource (the beacon lens, driven by the effect) is allowed.
# BRIGHTNESS: 33 / 34 have NO day / night gate on a static object (ObjectInterpolateSystem.cs:1089-1096; the night
# factor reaches only colossal_BuildingState, the `_Win` path, BatchDataSystem.cs:643-699 + :2644-2648), so a building mesh
# glows by day at its intensity. Vanilla DecorativeLight meshes (dump scan 2026-10-20, field/2026-10-20/lights-round-2.md):
# 44 of 64 at 0.05, 54 of 64 within 0.02-0.5; >= 1 only on colored accents (parking, airport, carousel) and garage signs (5,
# the importer's default). A 33 / 34 light above 1 on a mesh a BuildingPrefab points at WARNs.
# Only mesh prefabs a hand-made prefab points at today: superseded letters stay on disk (never delete, rule 4) and are not judged.
$emRefd = @{}
$emBldg = @{}
foreach ($p in $ownedPrefabs) {
    if ($p.Name -match ' Mesh_[0-9a-f]+\.Prefab$') { continue }
    try { $t0 = [IO.File]::ReadAllText($p.FullName) } catch { continue }
    $isBldg = $t0 -match '^\s*\{\s*"\$id": \d+,\s*"\$type": "\d+\|Game\.Prefabs\.BuildingPrefab,'
    foreach ($m in [regex]::Matches($t0, '"m_Mesh": \$fstrref:"CID:([0-9a-f]{32})"')) {
        $emRefd[$m.Groups[1].Value] = $true
        if ($isBldg) { $emBldg[$m.Groups[1].Value] = $true }
    }
}
$emBright = 0
$emOk = 0
foreach ($p in $ownedPrefabs) {
    if ($p.Name -notmatch ' Mesh_[0-9a-f]+\.Prefab$') { continue }
    $cidFile = $p.FullName + ".cid"
    if (-not (Test-Path $cidFile)) { continue }
    try { $cidVal = ([IO.File]::ReadAllText($cidFile)).Trim().ToLower() } catch { continue }
    if (-not $emRefd.ContainsKey($cidVal)) { continue }
    try { $txt = [IO.File]::ReadAllText($p.FullName) } catch { continue }
    if ($txt -notmatch '"purpose": ') { continue }
    $bad = [regex]::Matches($txt, '"purpose": (\d+)') | Where-Object { $_.Groups[1].Value -eq '72' }
    $hot = @()
    if ($emBldg.ContainsKey($cidVal)) {
        foreach ($lm in [regex]::Matches($txt, '"purpose": (\d+),.*?"intensity": ([-0-9.eE]+)', 'Singleline')) {
            $pv = $lm.Groups[1].Value; $iv = [double]::Parse($lm.Groups[2].Value, [Globalization.CultureInfo]::InvariantCulture)
            if (($pv -eq '33' -or $pv -eq '34') -and $iv -gt 1) { $hot += "$pv @ $iv" }
        }
    }
    if ($bad.Count -gt 0) {
        $rows.Add("WARN  EMISSIVE  $($p.Name): EmissiveProperties purpose 72 (BuildingActive) never lights a ServiceUpgrade child or a station - use 34 (DecorativeLight) at a vanilla building intensity (0.05-0.5), DECISIONS 336 / T119"); $warnings++
    } elseif ($hot.Count -gt 0) {
        $rows.Add("WARN  EMISSIVE  $($p.Name): building mesh light $($hot -join ', ') - 33 / 34 glow by day too (no night gate on a static object); vanilla building lights run 0.02-0.5 (0.05 typical), the importer's 5 is for small signs; ours 0.1 (T119)"); $warnings++
    } else { $emOk++; if ($emBldg.ContainsKey($cidVal)) { $emBright++ } }
}
$rows.Add("OK    EMISSIVE  $emOk owned mesh prefab(s) with an emissive block, none on purpose 72; $emBright building mesh(es) at <= 1")

# ---- 11c. AREADRAWN: the ground areas of our buildings are prefabs the game loads at runtime ---------------------
# An id in the PrefabsMap is not enough: Gravel Surface and Pavement Pathway Surface are in it and load as null (nothing drawn).
# Add an id only after the area drew in game. The bridge op "prefabs match=<name>" lists what is loaded.
$DrawnAreas = @{
    "eb0c6cfabb61428468ef54336829d021" = "Hangaround Area"
    "9574f89a9bf1fb84b8fac93b71e987e5" = "Concrete Surface 01"
    "0a71340a230caac4cb6d3abf91b6096a" = "Park Stone Surface 01"
    "cd18afa90fdd2ed499af3dabde90708e" = "Pavement Surface 01"
}
$areaRows = 0; $areaBad = 0
foreach ($p in $ownedPrefabs) {
    foreach ($m in [regex]::Matches([IO.File]::ReadAllText($p.FullName), '"m_AreaPrefab": \$fstrref:"UnityGUID:([0-9a-f]{32})"')) {
        $areaRows++
        if (-not $DrawnAreas.ContainsKey($m.Groups[1].Value)) {
            $rows.Add("FAIL  AREADRAWN $($p.Name): area prefab $($m.Groups[1].Value) was never seen drawn in game (see DrawnAreas)"); $failures++; $areaBad++
        }
    }
}
if ($areaRows -eq 0) { $rows.Add("FAIL  AREADRAWN no m_AreaPrefab row found (format drift: the lodges carry some)"); $failures++ }
elseif ($areaBad -eq 0) { $rows.Add("OK    AREADRAWN $areaRows area row(s), all seen drawn in game") }

# ---- 11b. MOVERLIGHT: a prop our code moves lights only through purpose 71 (SkiGroomerA) ------------------------
# The groomer is a StaticObjectPrefab spawned without Static, Car or TransformFrame (EngineNotes/SkiGroomerSystem.md), so the vehicle
# light purposes are forced to 0 (ObjectInterpolateSystem.cs:1097-1180) and 33 / 34 have no night gate (:1089-1096): the importer's
# default 34 @ 5 glows day and night. The only night-only mesh light is 71 EffectSource, which follows the object's FIRST enabled
# effect (:1181-1193), so the object prefab must carry an EffectSource row. The far levels keep the light only if their surfaces carry
# the emissive map (shared through settings.json; ManagedBatchSystem.cs:943-946 lends them LOD0's light row). The moving props are
# the names the code spawns: GroomerRules.PrefabName. docs/research/groomer-lights-2026-11-01.md section 11.
# FAIL: any mesh light purpose other than 71 on the prop's LOD chain; a 71 light with no EffectSource row; a LOD surface without
# _EmissiveColorMap while LOD0 has one. WARN: the named prop is not imported (the code then runs its stand-in).
$mlRules = Join-Path $PSScriptRoot "..\mod\SkiResortMod\Systems\GroomerRules.cs"
$mlNames = @()
if (Test-Path -LiteralPath $mlRules) {
    $mlNames = @([regex]::Matches([IO.File]::ReadAllText($mlRules), 'public const string PrefabName = "([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
}
if ($mlNames.Count -eq 0) { $rows.Add("FAIL  MOVERLIGHT no PrefabName in mod/SkiResortMod/Systems/GroomerRules.cs (the gate reads the moving prop's name there)"); $failures++ }
$mlByCid = @{}
foreach ($p in $ownedPrefabs) {
    $c = "$($p.FullName).cid"
    if (Test-Path -LiteralPath $c) { $mlByCid[([IO.File]::ReadAllText($c)).Trim().ToLower()] = $p.FullName }
}
foreach ($mn in $mlNames) {
    $obj = $null
    foreach ($p in $ownedPrefabs) {
        $t = [IO.File]::ReadAllText($p.FullName)
        if (($t -match '^\{\s*"\$id":\s*0,\s*"\$type":\s*"0\|Game\.Prefabs\.StaticObjectPrefab,') -and ([regex]::Match($t, '(?m)^    "name":\s*"([^"]+)"').Groups[1].Value -ceq $mn)) { $obj = $t; break }
    }
    if ($null -eq $obj) { $rows.Add("WARN  MOVERLIGHT StaticObjectPrefab $mn not found: the code runs its stand-in"); $warnings++; continue }
    $mm = [regex]::Match($obj, '"m_Mesh":\s*\$fstrref:"CID:([0-9a-f]{32})"')
    $lod0 = if ($mm.Success) { $mlByCid[$mm.Groups[1].Value] } else { $null }
    if (-not $lod0) { $rows.Add("FAIL  MOVERLIGHT ${mn}: its m_Meshes[0] does not resolve to an owned mesh prefab"); $failures++; continue }
    $lod0Text = [IO.File]::ReadAllText($lod0)
    $chain = @($lod0)
    $lm = [regex]::Match($lod0Text, '(?s)"m_LodMeshes":\s*\{.*?"\$rcontent":\s*\[(.*?)\]')
    if ($lm.Success) { foreach ($c in [regex]::Matches($lm.Groups[1].Value, 'CID:([0-9a-f]{32})')) { if ($mlByCid[$c.Groups[1].Value]) { $chain += $mlByCid[$c.Groups[1].Value] } } }
    $bad = @(); $has71 = $false; $surfMiss = @(); $lod0Emissive = $false
    for ($i = 0; $i -lt $chain.Count; $i++) {
        $mt = [IO.File]::ReadAllText($chain[$i])
        foreach ($pm in [regex]::Matches($mt, '"purpose":\s*(\d+)')) {
            if ($pm.Groups[1].Value -eq '71') { $has71 = $true } else { $bad += "LOD$i purpose $($pm.Groups[1].Value)" }
        }
        foreach ($sc in [regex]::Matches(([regex]::Match($mt, '(?s)"m_SurfaceAssets":\s*\{.*?"\$rcontent":\s*\[(.*?)\]').Groups[1].Value), 'CID:([0-9a-f]{32})')) {
            $sf = $allCidValues[$sc.Groups[1].Value]
            if (-not $sf) { continue }   # RESOLVE reports a dangling surface
            $surf = $sf -replace '\.cid$', ''
            $hasMap = (Test-Path -LiteralPath $surf) -and ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($surf)).Contains("_EmissiveColorMap"))
            if ($i -eq 0) { $lod0Emissive = $lod0Emissive -or $hasMap } elseif (-not $hasMap) { $surfMiss += "LOD$i" }
        }
    }
    $effects = [regex]::Matches($obj, '"m_Effect":\s*\$fstrref:"(CID|UnityGUID):[0-9a-f]{32}"').Count
    # Its lights must end with the mesh, as vanilla vehicle lights do. An owned LightEffect with m_DisableDistanceCulling true has
    # m_OwnerCulling false (EffectPrefab.cs:43). So EffectControlSystem.cs:215-231, :299-353 never disable it when the prop leaves
    # NearCamera. Its pool stays lit past the culled machine (the groomer's floods showed at 7.9 km, groomer-lights-2026-11-01.md section 8).
    $farLights = @()
    foreach ($em in [regex]::Matches($obj, '"m_Effect":\s*\$fstrref:"CID:([0-9a-f]{32})"')) {
        $ef = $mlByCid[$em.Groups[1].Value]
        if (-not $ef) { continue }
        $et = [IO.File]::ReadAllText($ef)
        if (($et -match 'Game\.Prefabs\.Effects\.LightEffect,') -and ($et -match '"m_DisableDistanceCulling":\s*true')) {
            $farLights += [regex]::Match($et, '(?m)^    "name":\s*"([^"]+)"').Groups[1].Value
        }
    }
    $rel0 = $lod0.Substring($ImportedData.Length + 1)
    if ($farLights.Count -gt 0) {
        $rows.Add("FAIL  MOVERLIGHT ${mn}: light effect(s) $(($farLights | Sort-Object -Unique) -join ', ') set m_DisableDistanceCulling true, so the light is not owner-culled and its pool outlives the culled mesh; point the row at an owned copy with false (SkiGroomerFloodSource)"); $failures++
    } elseif ($bad.Count -gt 0) {
        $rows.Add("FAIL  MOVERLIGHT ${mn}: mesh light $($bad -join ', ') on $rel0 chain - a moving prop has no Car / TransformFrame: 33 / 34 glow day and night, vehicle purposes stay 0; use 71 EffectSource (groomer-lights section 11)"); $failures++
    } elseif ($has71 -and $effects -eq 0) {
        $rows.Add("FAIL  MOVERLIGHT ${mn}: purpose 71 follows the first enabled effect, and the object prefab carries no EffectSource row: dark at night"); $failures++
    } elseif ($lod0Emissive -and $surfMiss.Count -gt 0) {
        $rows.Add("FAIL  MOVERLIGHT ${mn}: $($surfMiss -join ', ') surface without _EmissiveColorMap: the far levels go dark (share the map in settings.json and reimport under a new letter)"); $failures++
    } else {
        $rows.Add("OK    MOVERLIGHT ${mn}: $($chain.Count) LOD mesh(es), lights $(if ($has71) { '71 only' } else { 'none' }), $effects effect row(s), owned lights owner-culled, far surfaces $(if ($lod0Emissive) { 'carry the emissive map' } else { 'n/a' })")
    }
}

# ---- 12. USENGLISH: US spelling in every player-facing text --------------------------------
# tools/check-us-english.js (word list inside) scans the locale sources, the hub's locale tuples, the mod's log calls and the
# docs-site prose, and the comments of every source file and the prose of docs/; any British spelling is a FAIL. Its --self-test proves the word list still catches its fixtures.
$usJs = Join-Path $PSScriptRoot "check-us-english.js"
$usOut = @(Invoke-Node $usJs)
$usExit = $LASTEXITCODE
$usSelf = @(Invoke-Node $usJs --self-test)
$usSelfExit = $LASTEXITCODE
if ($usExit -ne 0) {
    foreach ($l in $usOut) { if ("$l" -match '^\S+:\d+: ') { $rows.Add("FAIL  USENGLISH $l"); $failures++ } }
    if (-not ($usOut | Where-Object { "$_" -match '^\S+:\d+: ' })) { $rows.Add("FAIL  USENGLISH check-us-english.js exit $usExit : $($usOut -join ' ')"); $failures++ }
} elseif ($usSelfExit -ne 0) {
    $rows.Add("FAIL  USENGLISH check-us-english.js --self-test: $($usSelf -join ' ')"); $failures++
} else {
    $rows.Add("OK    USENGLISH $(($usOut | Select-Object -Last 1)) | $(($usSelf | Select-Object -Last 1))")
}

# ---- 12a. STATSHASH: every hub stats row field feeds its change hash ---------------------------------
$shOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-stats-hash.js"))
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  STATSHASH $($shOut -join ' ')"); $failures++ } else { $rows.Add("OK    STATSHASH $(($shOut | Select-Object -Last 1))") }

# ---- 12a2. COMMENTHIST: history comments only ratchet down (comment pass C5) --------------------------------------------------
# tools/check-comment-history.js counts the history comment lines and the header length per tracked .cs / .ts / .js / .ps1 / .py file
# and fails when a file is above tools/comment-history-baseline.json, or on a {Name} in a plain piece of a C# log call.
$chJs = Join-Path $PSScriptRoot "check-comment-history.js"
$chOut = @(Invoke-Node $chJs)
$chExit = $LASTEXITCODE
$chSelf = @(Invoke-Node $chJs --self-test)
$chSelfExit = $LASTEXITCODE
if ($chExit -ne 0) {
    foreach ($l in $chOut) { if ("$l" -match '^FAIL ') { $rows.Add("FAIL  COMMENTHIST $l"); $failures++ } }
    if (-not ($chOut | Where-Object { "$_" -match '^FAIL ' })) { $rows.Add("FAIL  COMMENTHIST check-comment-history.js exit $chExit : $($chOut -join ' ')"); $failures++ }
} elseif ($chSelfExit -ne 0) {
    $rows.Add("FAIL  COMMENTHIST check-comment-history.js --self-test: $($chSelf -join ' ')"); $failures++
} else {
    $rows.Add("OK    COMMENTHIST $(($chOut | Select-Object -Last 1)) | $(($chSelf | Select-Object -Last 1))")
}

# ---- 12b. USERPATHS: no absolute C:\Users paths in tracked or new files (release blocker 2026-10-22) -----
# Generators (cs2_bldg.py, welcome_sign.py, lodge.py, cs2_review.write_pack) still write absolute paths into new manifests:
# this gate stops them reaching a commit. Use repo-relative paths or %USERPROFILE% / %TEMP% placeholders.
$upOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-no-user-paths.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $upOut) { if ("$l" -match '^\S+:\d+: ') { $rows.Add("FAIL  USERPATHS $l"); $failures++ } }
    if (-not ($upOut | Where-Object { "$_" -match '^\S+:\d+: ' })) { $rows.Add("FAIL  USERPATHS $($upOut -join ' ')"); $failures++ }
} else {
    $rows.Add("OK    USERPATHS $(($upOut | Select-Object -Last 1))")
}

# ---- 12b2. MANIFESTARGS: every generator manifest records the arguments that built it -----------------------
# The shipped fixed-grip stations O were built with --thin-rope / --no-hosted-tower and no manifest said so. Manifests from before
# the gate are on tools/manifest-args-baseline.json, which only shrinks (check-manifest-args.js --shrink).
$maOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-manifest-args.js"))
$maSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-manifest-args.js") --self-test)
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  MANIFESTARGS self-test $($maSelf -join ' ')"); $failures++ }
elseif (($maOut | Select-Object -Last 1) -notmatch 'PASS$') {
    foreach ($l in ($maOut | Select-Object -SkipLast 1)) { $rows.Add("FAIL  MANIFESTARGS $l"); $failures++ }
    if ($maOut.Count -le 1) { $rows.Add("FAIL  MANIFESTARGS $($maOut -join ' ')"); $failures++ }
} else {
    $rows.Add("OK    MANIFESTARGS $(($maOut | Select-Object -Last 1)) | $(($maSelf | Select-Object -Last 1))")
}

# ---- 12b3. ARCHSWAP: a released prefab's mesh swap must not need archetype components old saves never get (T256 F1) ---
# P1: the fixed-grip stations' new meshes had bones, but a loaded entity keeps the archetype of its save (no Skeleton, wheels
# stood). Mesh components that add archetype components: ColorProperties, StackProperties, ProceduralAnimationProperties,
# EmissiveProperties, an animated CharacterProperties (ObjectGeometryPrefab.cs:88-179). Bones on Ski prefabs: BoneRetrofitSystem.
$asSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-archetype-swap.js") --self-test)
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  ARCHSWAP self-test $($asSelf -join ' ')"); $failures++ }
$asOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-archetype-swap.js") --root $ImportedData)
if ($LASTEXITCODE -ne 0) {
    foreach ($l in ($asOut | Where-Object { "$_" -like "FAIL*" })) { $rows.Add("FAIL  ARCHSWAP $($l -replace '^FAIL\s+', '')"); $failures++ }
    if (-not ($asOut | Where-Object { "$_" -like "FAIL*" })) { $rows.Add("FAIL  ARCHSWAP $($asOut -join ' ')"); $failures++ }
} else {
    $rows.Add("OK    ARCHSWAP $(($asOut | Select-Object -Last 1)) | $(($asSelf | Select-Object -Last 1))")
}

# ---- 12c. LATEDELETE: no Deleted tag from a phase after ModificationSystem (native crash, field test 2026-10-31) -----
# The reach part (UIPHASEDEL) follows calls into other classes: a hub request that deletes through a PostTool system's method fails too.
# NAMEPHASE (same script): a NameSystem.SetCustomName / RandomizeName reached from a system outside UIUpdate fails (EndFrameBarrier).
$ldOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-ui-phase-deletes.js"))
$ldCode = $LASTEXITCODE
$ldSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-ui-phase-deletes.js") --self-test)
if ($ldCode -ne 0 -or $LASTEXITCODE -ne 0) {
    foreach ($l in ($ldOut + $ldSelf)) { if ($l -match "FAIL|reach:|direct:|namephase:") { $rows.Add("FAIL  LATEDELETE $l"); $failures++ } }
} else {
    $rows.Add("OK    LATEDELETE $(($ldOut | Select-Object -Last 1)) | $(($ldSelf | Select-Object -Last 1))")
}

# ---- 12c0. BARRIERPHASE: no command buffer from a game barrier that is closed in the system's phase (the third field hit of this pitfall) -----
# EndFrameBarrier throws from the start of MainLoop until after ModificationSystem; ModificationBarrierN is open only in ModificationN.
$bpSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-barrier-phase.js") --self-test)
$bpSelfOk = ($LASTEXITCODE -eq 0)
$bpOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-barrier-phase.js"))
if ($LASTEXITCODE -ne 0 -or -not $bpSelfOk) {
    $bpFails = @(($bpOut + $bpSelf) | Where-Object { "$_" -match 'FAIL|closed in' })
    if ($bpFails.Count -eq 0) { $bpFails = @("non-zero exit: $($bpOut + $bpSelf -join ' ')") }
    foreach ($l in $bpFails) { $rows.Add("FAIL  BARRIERPHASE $l"); $failures++ }
} else {
    $rows.Add("OK    BARRIERPHASE $(($bpOut | Select-Object -Last 1)) | $(($bpSelf | Select-Object -Last 1))")
}

# ---- 12c0b. FIRSTSYNC: a system takes every component type in OnCreate, never for the first time in an update -----
# The first take of a type in an update completes every job of every type the system uses (SystemState.AddReaderWriter): 191 ms once per game.
$fsSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-first-sync.js") --self-test)
$fsSelfOk = ($LASTEXITCODE -eq 0)
$fsOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-first-sync.js"))
if ($LASTEXITCODE -ne 0 -or -not $fsSelfOk) {
    $fsFails = @(($fsOut + $fsSelf) | Where-Object { "$_" -match 'FAIL|first taken' })
    if ($fsFails.Count -eq 0) { $fsFails = @("non-zero exit: $($fsOut + $fsSelf -join ' ')") }
    foreach ($l in $fsFails) { $rows.Add("FAIL  FIRSTSYNC $l"); $failures++ }
} else {
    $rows.Add("OK    FIRSTSYNC $(($fsOut | Select-Object -Last 1)) | $(($fsSelf | Select-Object -Last 1))")
}

# ---- 12c1. CUSTODY: no creature delete outside the custody core / heal (1.1 L1, PIPELINE "custody") -----
$cuOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-custody.js"))
$cuCode = $LASTEXITCODE
$cuSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-custody.js") --self-test)
if ($cuCode -ne 0 -or $LASTEXITCODE -ne 0) {
    foreach ($l in ($cuOut + $cuSelf)) { $rows.Add("FAIL  CUSTODY $l"); $failures++ }
} else {
    $rows.Add("OK    CUSTODY $(($cuOut | Select-Object -Last 1)) | $(($cuSelf | Select-Object -Last 1))")
}

# ---- 12c1. WRITERGUARD: every raw hub binding writer is guarded, no cut object after a writer failure (R15) -----
$wgOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-hub-writers.js"))
$wgCode = $LASTEXITCODE
$wgSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-hub-writers.js") --self-test)
if ($wgCode -ne 0 -or $LASTEXITCODE -ne 0) {
    foreach ($l in ($wgOut + $wgSelf)) { $rows.Add("FAIL  WRITERGUARD $l"); $failures++ }
} else {
    $rows.Add("OK    WRITERGUARD $(($wgOut | Select-Object -Last 1)) | $(($wgSelf | Select-Object -Last 1))")
}

# ---- 12c1a. TRAILDEL: trails are deleted with the Deleted tag, never DestroyEntity (NameSystem names; 1.1 T2a, T1-SPIKES 2.2) -----
$tdSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-trail-deletes.js") --self-test)
$tdSelfOk = ($LASTEXITCODE -eq 0)
$tdOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-trail-deletes.js"))
if ($LASTEXITCODE -ne 0 -or -not $tdSelfOk) {
    $tdFails = @(($tdOut + $tdSelf) | Where-Object { "$_" -match 'FAIL' })
    if ($tdFails.Count -eq 0) { $tdFails = @("non-zero exit: $($tdOut + $tdSelf -join ' ')") }
    foreach ($l in $tdFails) { $rows.Add("FAIL  TRAILDEL $l"); $failures++ }
} else {
    $rows.Add("OK    TRAILDEL $(($tdOut | Select-Object -Last 1)) | $(($tdSelf | Select-Object -Last 1))")
}

# ---- 12c1a2. ERRORLATCH: a once-per-load "!!!" line goes through ErrorLatch, never a hand-rolled bool latch (cleanup E4) -----
$elSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-error-latch.js") --self-test)
$elSelfOk = ($LASTEXITCODE -eq 0)
$elOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-error-latch.js"))
if ($LASTEXITCODE -ne 0 -or -not $elSelfOk) {
    $elFails = @(($elOut + $elSelf) | Where-Object { "$_" -match 'FAIL|LATCH' })
    if ($elFails.Count -eq 0) { $elFails = @("non-zero exit: $($elOut + $elSelf -join ' ')") }
    foreach ($l in $elFails) { $rows.Add("FAIL  ERRORLATCH $l"); $failures++ }
} else {
    $rows.Add("OK    ERRORLATCH $(($elOut | Select-Object -Last 1)) | $(($elSelf | Select-Object -Last 1))")
}

# ---- 12c1b. TRAILTERRAIN: the trail tool never writes the terrain; no terrain tool / terraforming / brush type in Trail*.cs -----
$ttSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-trail-terrain.js") --self-test)
$ttSelfOk = ($LASTEXITCODE -eq 0)
$ttOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-trail-terrain.js"))
if ($LASTEXITCODE -ne 0 -or -not $ttSelfOk) {
    $ttFails = @(($ttOut + $ttSelf) | Where-Object { "$_" -match 'FAIL|in:' })
    if ($ttFails.Count -eq 0) { $ttFails = @("non-zero exit: $($ttOut + $ttSelf -join ' ')") }
    foreach ($l in $ttFails) { $rows.Add("FAIL  TRAILTERRAIN $l"); $failures++ }
} else {
    $rows.Add("OK    TRAILTERRAIN $(($ttOut | Select-Object -Last 1)) | $(($ttSelf | Select-Object -Last 1))")
}

# ---- 12c2. PREFABID: a name-only PrefabID misses Editor-saved pack prefabs (r6-visuals, in game 2026-12-02; PIPELINE.md section 6) -----
# Rule CLONE (wave 1 round 5): a code clone strips ObsoleteIdentifiers and takes a name no shipped or mirror prefab has.
$piSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-prefab-id.js") --self-test)
$piSelfOk = ($LASTEXITCODE -eq 0)
$piOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-prefab-id.js"))
if ($LASTEXITCODE -ne 0 -or -not $piSelfOk) {
    foreach ($l in ($piOut + $piSelf)) { $rows.Add("FAIL  PREFABID $l"); $failures++ }
} else {
    $rows.Add("OK    PREFABID $(($piOut | Select-Object -Last 1)) | $(($piSelf | Select-Object -Last 1))")
}

# ---- 12c. TOOLTIPUNITS: a ProgressTooltip only with a unit the game formats (raw "<percentage>" in the planner scan) ------
$tuOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-tooltip-units.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $tuOut) { $rows.Add("FAIL  TOOLTIPUNITS $l"); $failures++ }
} else {
    $rows.Add("OK    TOOLTIPUNITS $(($tuOut | Select-Object -Last 1))")
}

# ---- 12c. RUNPROPS: the run prop placer's text rules (consumers on the tag, sliders look only, table = prefabs) ------
$rpOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-run-props.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $rpOut) { $rows.Add("FAIL  RUNPROPS $l"); $failures++ }
} else {
    $rows.Add("OK    RUNPROPS $(($rpOut | Select-Object -Last 1))")
}

# ---- 12d. TILECULL: a digit tile never vanishes before the plate it is printed on (test slot 11 FAIL 2; tools/check-tile-cull.js) ----
$tcSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-tile-cull.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $tcSelf) { $rows.Add("FAIL  TILECULL self-test: $l"); $failures++ } }
$tcOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-tile-cull.js") --root $ImportedData)
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $tcOut) { $rows.Add("FAIL  TILECULL $l"); $failures++ }
} else {
    $rows.Add("OK    TILECULL $(($tcOut | Select-Object -Last 1))")
}

# ---- 12d. LODCOVER: every live mesh carries the LOD chain its tri band asks for (tools/lod-policy.json) ----------------------------
# Reads the mirror (not the game's ImportedData: the mirror is what ships). FAIL = a mesh without the chain that is not in the
# policy's pending list, a LOD1 over half, a LOD2 over 0.32 x LOD0, a level above the one before. WARN = pending imports (one row).
$lcSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-lod-cover.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $lcSelf) { $rows.Add("FAIL  LODCOVER self-test: $l"); $failures++ } }
$lcOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-lod-cover.js") --root $MirrorRoot)
$lcLast = "$($lcOut | Select-Object -Last 1)"
if ($LASTEXITCODE -ne 0) {
    foreach ($l in @($lcOut | Where-Object { "$_" -match '^FAIL' -or "$_" -notmatch '^(WARN|OK) ' })) { $rows.Add("FAIL  LODCOVER $l"); $failures++ }
} elseif ($lcLast -match ' - WARN$') {
    $rows.Add("WARN  LODCOVER $lcLast (node tools/check-lod-cover.js for the list)"); $warnings++
} else {
    $rows.Add("OK    LODCOVER $lcLast")
}

# ---- 12d. SURFSHARE: surfaces that draw another asset's textures still do (r21 looks; tools/surface-shares.json) -------------------
# The mirror holds no .Surface bytes, so this reads the binary files where they live: the game's ImportedData (ASSET world) or the
# parked copy (%USERPROFILE%\Documents\CS2-mods-aside\ImportedData, PLAYER world). A re-import drops the patch: surface-retarget.js --spec.
$ssLib = @((Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II\ImportedData\c030ee3ff256df91"),
           (Join-Path $env:USERPROFILE "Documents\CS2-mods-aside\ImportedData\c030ee3ff256df91")) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($ssLib) {
    $ssOut = @(Invoke-Node (Join-Path $PSScriptRoot "surface-retarget.js") --spec (Join-Path $PSScriptRoot "surface-shares.json") --dir $ssLib --check)
    if ($LASTEXITCODE -ne 0) {
        foreach ($l in @($ssOut | Where-Object { "$_" -match '^FAIL|failing' })) { $rows.Add("FAIL  SURFSHARE $l"); $failures++ }
    } else {
        $rows.Add("OK    SURFSHARE $(($ssOut | Select-Object -Last 1)) ($(@($ssOut | Where-Object { "$_" -match '^skip' }).Count) skipped)")
    }
} else {
    $rows.Add("OK    SURFSHARE no ImportedData library on this machine (nothing to check)")
}

# ---- 12d. ALIGN: lift alignment gates (rope-point pin, one haul-rope lane per lift type; lift-alignment-2026-11-02 G2 / G3) ------
$alOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-lift-align.js") --root $ImportedData)
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $alOut) { $rows.Add("FAIL  ALIGN    $l"); $failures++ }
} else {
    $rows.Add("OK    ALIGN    $(($alOut | Select-Object -Last 1))")
}

# ---- 12c. JOBREAD: no main-thread access to components the city's jobs write (big-city pass 2026-11-01) --------
$jrOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-main-thread-jobs.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $jrOut) { $rows.Add("FAIL  JOBREAD $l"); $failures++ }
} else {
    $rows.Add("OK    JOBREAD $(($jrOut | Select-Object -Last 1))")
}

# ---- 12c. SIMSYNC: no new main-thread wait in a GameSimulation system's update code (30-150 ms spikes on a 4-core huge city) ----
$ssOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-sim-sync.js"))
$ssCode = $LASTEXITCODE
$ssSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-sim-sync.js") --self-test)
$ssSelfCode = $LASTEXITCODE
if ($ssCode -ne 0 -or $ssSelfCode -ne 0) {
    $ssFails = 0
    foreach ($l in ($ssOut + $ssSelf)) { if ("$l" -like "*FAIL*") { $rows.Add("FAIL  SIMSYNC $($l -replace '^(self-test )?FAIL:?\s+', '')"); $failures++; $ssFails++ } }
    # A crash (a node exception) prints no FAIL line: the gate still fails
    if ($ssFails -eq 0) { $rows.Add("FAIL  SIMSYNC check-sim-sync.js exited $ssCode (self-test $ssSelfCode) with no FAIL line: $(($ssOut + $ssSelf | Select-Object -Last 1))"); $failures++ }
} else {
    $rows.Add("OK    SIMSYNC $(($ssOut | Select-Object -Last 1)) | $(($ssSelf | Select-Object -Last 1))")
}

# ---- 12c. MODSTRUCT: no new EntityManager structural change in a Modification-phase system's update code (each completes every job in flight) ----
$msOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-mod-struct.js"))
$msCode = $LASTEXITCODE
$msSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-mod-struct.js") --self-test)
$msSelfCode = $LASTEXITCODE
if ($msCode -ne 0 -or $msSelfCode -ne 0) {
    $msFails = 0
    foreach ($l in ($msOut + $msSelf)) { if ("$l" -like "*FAIL*") { $rows.Add("FAIL  MODSTRUCT $($l -replace '^(self-test )?FAIL:?\s+', '')"); $failures++; $msFails++ } }
    # A crash (a node exception) prints no FAIL line: the gate still fails
    if ($msFails -eq 0) { $rows.Add("FAIL  MODSTRUCT check-mod-struct.js exited $msCode (self-test $msSelfCode) with no FAIL line: $(($msOut + $msSelf | Select-Object -Last 1))"); $failures++ }
} else {
    $rows.Add("OK    MODSTRUCT $(($msOut | Select-Object -Last 1)) | $(($msSelf | Select-Object -Last 1))")
}

# ---- 12c. SHAREDQUERY: no persistent filter on a query whose component set another query of the class shares (r74 609: "0 building(s) scanned") ----
$sqOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-shared-query.js"))
$sqCode = $LASTEXITCODE
$sqSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-shared-query.js") --self-test)
if ($sqCode -ne 0 -or $LASTEXITCODE -ne 0) {
    foreach ($l in ($sqOut + $sqSelf)) { if ("$l" -like "FAIL*") { $rows.Add("FAIL  SHAREDQUERY $($l -replace '^FAIL\s+', '')"); $failures++ } }
} else {
    $rows.Add("OK    SHAREDQUERY $(($sqOut | Select-Object -Last 1)) | $(($sqSelf | Select-Object -Last 1))")
}

# ---- 12c. XFREE: every native buffer of the picture export is freed and counted (r9 export hitch: the canvas leaked 42 MB per export) ---
$xfOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-export-frees.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $xfOut) { $rows.Add("FAIL  XFREE   $l"); $failures++ }
} else {
    $rows.Add("OK    XFREE   $(($xfOut | Select-Object -Last 1))")
}

# ---- 12c. LODGEID: every prefab-keyed lodge lookup is reviewed for merged buildings (merge asset P1, EngineNotes/SkiMergeSystem.md) ---
$liOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-lodge-identity.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $liOut) { $rows.Add("FAIL  LODGEID $l"); $failures++ }
} else {
    $rows.Add("OK    LODGEID $(($liOut | Select-Object -Last 1))")
}

# ---- 12c2. SPARERULE: no `new T(...)` of a spare-rule type over an existing value (layout review P3, R1 1.0.6) -------------------
$srOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-spare-rule.js"))
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $srOut) { $rows.Add("FAIL  SPARERULE $l"); $failures++ }
} else {
    $rows.Add("OK    SPARERULE $(($srOut | Select-Object -Last 1))")
}

# ---- 12c2b. CODEMADE: the code-made prefab names (saved by name) are still made by the source (layout freeze review F3) --------
# tools/shipped-prefabs.json "codeMade" pins SkiSkierCarrierA, SkiLiftLineNeeded, SkiLodgeNotConnected and the 18 chirp / account prefabs; the gate scans the
# source for them. A pinned name the source no longer makes = FAIL; a made name that is not pinned yet = WARN (tools/freeze-shipped.ps1 adds it).
$cmSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-code-made.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $cmSelf) { $rows.Add("FAIL  CODEMADE self-test: $l"); $failures++ } }
$cmOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-code-made.js"))
$cmCode = $LASTEXITCODE
if ($cmCode -eq 1) {
    foreach ($l in $cmOut) { if ("$l" -notlike "check-code-made:*") { $rows.Add("FAIL  CODEMADE $l"); $failures++ } }
} elseif ($cmCode -eq 2) {
    foreach ($l in $cmOut) { if ("$l" -notlike "check-code-made:*") { $rows.Add("WARN  CODEMADE $l"); $warnings++ } }
} else {
    $rows.Add("OK    CODEMADE $(($cmOut | Select-Object -Last 1))")
}

# ---- 12c4. ASSETPIN / COKDIFF: a new asset letter may not ship less than the shipped letter (tools/asset-pins.json) -------------
$apSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-asset-pins.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $apSelf) { $rows.Add("FAIL  ASSETPIN self-test: $l"); $failures++ } }
$apOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-asset-pins.js"))
if ($LASTEXITCODE -ne 0) {
    $apFails = @($apOut | Where-Object { "$_" -like "FAIL*" })
    if ($apFails.Count -eq 0) { $apFails = @($apOut | Select-Object -Last 1) }
    foreach ($l in $apFails) { $rows.Add("FAIL  ASSETPIN $l"); $failures++ }
} else {
    $rows.Add("OK    ASSETPIN $(($apOut | Select-Object -Last 1))")
}
$cdOut = @(Invoke-Node (Join-Path $PSScriptRoot "cok-diff.js") --self-test)
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $cdOut) { $rows.Add("FAIL  COKDIFF $l"); $failures++ }
} else {
    $rows.Add("OK    COKDIFF $(($cdOut | Select-Object -Last 1))")
}

# ---- 12c3. STATIONLANES: no walk lanes on lift stations (docs/research/1.1/PEDLANES-RESEARCH.md option A) -----------
$slSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-station-lanes.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $slSelf) { $rows.Add("FAIL  STATIONLANES self-test: $l"); $failures++ } }
$slOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-station-lanes.js") --imported $ImportedData)
if ($LASTEXITCODE -ne 0) {
    foreach ($l in $slOut) { $rows.Add("FAIL  STATIONLANES $l"); $failures++ }
} else {
    $rows.Add("OK    STATIONLANES $(($slOut | Select-Object -Last 1))")
}

# ---- 12e. GAMESURFACE: the mod's whole dependency on Game.dll against tools/game-surface.lock (patch readiness) ------
# Types, field layouts, enum numbers, vanilla anchors, prefab fields, vanilla references and the tested-version strings. With no
# decompile beside the repo it runs the code-against-lock half only. Patch-day steps: docs/PIPELINE.md section 7.
$gsSelf = @(Invoke-Node (Join-Path $PSScriptRoot "game-surface-check.js") --self-test)
if ($LASTEXITCODE -ne 0) { foreach ($l in $gsSelf) { $rows.Add("FAIL  GAMESURFACE self-test: $l"); $failures++ } }
$gsOut = @(Invoke-Node (Join-Path $PSScriptRoot "game-surface-check.js"))
if ($LASTEXITCODE -ne 0) {
    $gsFails = @($gsOut | Where-Object { "$_" -like "FAIL*" })
    if ($gsFails.Count -eq 0) { $gsFails = @($gsOut | Select-Object -Last 1) }
    foreach ($l in $gsFails) { $rows.Add("FAIL  GAMESURFACE $($l -replace '^FAIL\s+', '')"); $failures++ }
} else {
    $rows.Add("OK    GAMESURFACE $(($gsOut | Select-Object -Last 1))")
}

# ---- 12e2. LAYOUTGUARD: the layout guard's table matches the lock (1.0.5, game 1.7.0f1) -------------------------------------------
# GameLayoutGuardSystem compares each Burst-held vanilla struct's size as Burst baked it with the running game's and switches the owning
# systems off on a difference. Its list is generated from the lock; a stale list would leave a new Burst-held struct unguarded.
$lgOut = @(Invoke-Node (Join-Path $PSScriptRoot "layout-guard-gen.js") --check)
if ($LASTEXITCODE -ne 0) {
    $rows.Add("FAIL  LAYOUTGUARD $(($lgOut | Select-Object -Last 1) -replace '^FAIL\s+', '')"); $failures++
} else {
    $rows.Add("OK    LAYOUTGUARD $(($lgOut | Select-Object -Last 1) -replace '^PASS\s+', '')")
}

# ---- 12c. LOCALE: locale/en-US.json (the translation template) matches the English dictionaries -------------------------------
# tools/export-locale.js --check regenerates the file in memory from LocaleEN.cs and Settings/LocaleEN.cs and compares it with the
# one on disk; it also fails on a duplicate key, an unreadable value or a hub text that differs from hubText.ts.
$locOut = @(Invoke-Node (Join-Path $PSScriptRoot "export-locale.js") --check)
if ($LASTEXITCODE -ne 0) {
    $rows.Add("FAIL  LOCALE $(($locOut | Select-Object -Last 1))"); $failures++
} else {
    $rows.Add("OK    LOCALE $(($locOut | Select-Object -Last 1))")
}

# ---- 12c1. CHIRPS: the chirp text matches the chirp catalog and its rules ---------------------------------------------
# tools/check-chirps.js reads LocaleEN.Chirps.cs and SkiChirpRules.cs: each kind has exactly SkiChirpRules.Variants variants, each text has
# one {LINK_1}, no digit, no dash, at most 140 characters and no "run" noun; both accounts have a name. Its --self-test plants each fault.
$chOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-chirps.js"))
$chCode = $LASTEXITCODE
$chSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-chirps.js") --self-test)
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  CHIRPS self-test: $(($chSelf | Select-Object -Last 1))"); $failures++ }
elseif ($chCode -ne 0) { foreach ($l in $chOut) { $rows.Add("FAIL  CHIRPS $($l -replace '^FAIL\s+', '')") }; $failures++ }
else { $rows.Add("OK    CHIRPS $(($chOut | Select-Object -Last 1) -replace '^PASS\s+', '')") }

# ---- 12c1b. TRIGGERS: the test bridge's trigger guard table matches the mod's trigger registrations ----------------------------
# tools/testbridge/trigger-table.mjs --check reads every new TriggerBinding<...>(Group, "name", ...) in mod/SkiResortMod and compares the
# argument types with the table in tools/testbridge/helpers.js (the page guard that refuses a short trigger call: r45 killed the game).
$trJs = Join-Path $PSScriptRoot "testbridge\trigger-table.mjs"
$trOut = @(Invoke-Node $trJs --check)
$trCode = $LASTEXITCODE
$trSelf = @(Invoke-Node $trJs --self-test)
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  TRIGGERS self-test: $(($trSelf | Select-Object -Last 1))"); $failures++ }
elseif ($trCode -ne 0) { $rows.Add("FAIL  TRIGGERS $(($trOut | Select-Object -Last 1) -replace '^FAIL\s+', '')"); $failures++ }
else { $rows.Add("OK    TRIGGERS $(($trOut | Select-Object -Last 1) -replace '^PASS\s+', '')") }

# ---- 12c2. SYMBOLS: the docs-site symbol table matches the hub's icon table (round 622) ------------------------------------------
# tools/export-hub-symbols.js --check regenerates docs-site/src/data/hub-symbols.json and the icon copies in docs-site/public/icons/hub
# from mod/SkiResortUI/src/hub/hubIcons.ts + hubText.ts, and fails on a difference, an icon without a meaning or no page showing the table.
$symOut = @(Invoke-Node (Join-Path $PSScriptRoot "export-hub-symbols.js") --check)
if ($LASTEXITCODE -ne 0) {
    $rows.Add("FAIL  SYMBOLS $(($symOut | Select-Object -Last 1))"); $failures++
} else {
    $rows.Add("OK    SYMBOLS $(($symOut | Select-Object -Last 1))")
}

# ---- 12c2b. DEMAND: the demand-curve page matches the code constants (R3-D, 1.0.4) ------------------------------------------------
# docs-site/tools/demand-curves.js --check recomputes the five curves from SkiDayRules / SkiMoneyRules / SkiPassRules / SkiCatalog and fails
# when a committed SVG, a generated region of guides/how-demand-works.mdx, or a number in the older passes-and-lessons tables differs, or when
# a C# formula no longer has the shape the script computes. Its --self-test plants a constant, a tolerance and a formula fault.
$dcOut = @(Invoke-Node (Join-Path $PSScriptRoot "../docs-site/tools/demand-curves.js") --check)
$dcCode = $LASTEXITCODE
$dcSelf = @(Invoke-Node (Join-Path $PSScriptRoot "../docs-site/tools/demand-curves.js") --self-test)
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  DEMAND self-test: $(($dcSelf | Select-Object -Last 1))"); $failures++ }
elseif ($dcCode -ne 0) { foreach ($l in $dcOut) { $rows.Add("FAIL  DEMAND $l") }; $failures++ }
else { $rows.Add("OK    DEMAND $(($dcOut | Select-Object -Last 1))") }

# ---- 12c3. NOVANILLAART: no copy of game art in the repo (round 622) -----------------------------------------------------------
# The hub may reference an installed game icon by its Media/ path; a copy in the repo would be published with it. tools/check-no-vanilla-art.js
# compares every repo image with the installed UI Media folder (byte copies, and SVG paths copied into our own files). No game: SKIP.
$nvOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-no-vanilla-art.js"))
$nvSelf = @(Invoke-Node (Join-Path $PSScriptRoot "check-no-vanilla-art.js") --self-test)
$nvSelfCode = $LASTEXITCODE
if ($nvSelfCode -ne 0) { $rows.Add("FAIL  NOVANILLAART self-test: $(($nvSelf | Select-Object -Last 1))"); $failures++ }
elseif ("$($nvOut | Select-Object -Last 1)" -notmatch 'PASS|SKIP') { foreach ($l in $nvOut) { $rows.Add("FAIL  NOVANILLAART $l") }; $failures++ }
else { $rows.Add("OK    NOVANILLAART $(($nvOut | Select-Object -Last 1))") }

# ---- 12d. STE: ASD-STE100 ratchet on player text and docs ------------------------------------------------------
# tools/check-ste.js counts the hard structural STE findings per target (semicolon, long sentence, phrasal verb, synonym rotation...).
# A count above tools/ste-lint/baseline.json fails. A lower count passes. Lower the baseline with --write after a cleanup.
$steOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-ste.js"))
if ($LASTEXITCODE -ne 0) {
    $steFails = @($steOut | Where-Object { "$_" -match '^FAIL' })
    foreach ($l in $steFails) { $rows.Add("FAIL  STE $($l -replace '^FAIL\s+', '')"); $failures++ }
    if ($steFails.Count -eq 0) { $rows.Add("FAIL  STE $(($steOut | Select-Object -Last 1))"); $failures++ }
} else {
    $rows.Add("OK    STE $(($steOut | Select-Object -Last 1))")
}

# ---- 12e. EOL: line endings of the tracked .cs / .ts / .tsx files (r13 batch 5, PIPELINE "sed -i" rule) ----------------------
# tools/check-eol.js fails a file that mixes CRLF and LF, or whose style differs from the same path in main (a tool rewrote it: a merge
# then conflicts on every line). Fault fixture: mod/SkiResortUI/tools/test-gate-fixtures.js (EOL).
$eolOut = @(Invoke-Node (Join-Path $PSScriptRoot "check-eol.js"))
if ($LASTEXITCODE -ne 0) {
    $eolFails = @($eolOut | Where-Object { "$_" -match '^FAIL' })
    foreach ($l in $eolFails) { $rows.Add("FAIL  EOL $($l -replace '^FAIL\s+', '')"); $failures++ }
    if ($eolFails.Count -eq 0) { $rows.Add("FAIL  EOL $(($eolOut | Select-Object -Last 1))"); $failures++ }
} else {
    $rows.Add("OK    EOL $(($eolOut | Select-Object -Last 1))")
}

# ---- 13. STUBNET: station stub marker nets (research/art/station-stubs-2026-10-20.md) -----------
# A shared node takes the net prefab with the highest NetData.m_NodePriority (GenerateNodesSystem.cs:1690-1765, strict >),
# which is the composition width (NetInitializeSystem.cs:135): a stub marker no wider than a line hands its tip node to the
# line and the engine stands the line's pillar there. A stub piece with lanes draws them as floating rope pieces
# wherever the station has no anchor sub-lane of that same lane prefab (LaneSystem.cs:4049-4070 matches by prefab).
# FAIL: an owned MarkerNet power line whose width is <= the widest owned lift line, or whose pieces carry NetPieceLanes.
$snByCid = @{}
foreach ($p in $ownedPrefabs) {
    $c = "$($p.FullName).cid"
    if (Test-Path $c) { $snByCid[([IO.File]::ReadAllText($c)).Trim().ToLower()] = $p.FullName }
}
function Get-StubNetInfo([string]$netText) {
    $w = 0.0; $lanes = $false
    foreach ($sm in [regex]::Matches($netText, '"m_Section":\s*\$fstrref:"CID:([0-9a-f]{32})"')) {
        $sf = $snByCid[$sm.Groups[1].Value]; if (-not $sf) { continue }
        foreach ($pm in [regex]::Matches([IO.File]::ReadAllText($sf), '"m_Piece":\s*\$fstrref:"CID:([0-9a-f]{32})"')) {
            $pf = $snByCid[$pm.Groups[1].Value]; if (-not $pf) { continue }
            $pt = [IO.File]::ReadAllText($pf)
            $wm = [regex]::Match($pt, '(?m)^    "m_Width":\s*([0-9.]+)')
            if ($wm.Success) { $w += [double]$wm.Groups[1].Value }
            if ($pt -match 'Game\.Prefabs\.NetPieceLanes,') { $lanes = $true }
        }
    }
    return @{ Width = $w; Lanes = $lanes }
}
$snLines = @{}; $snMarkers = @{}
foreach ($p in $ownedPrefabs) {
    $t = [IO.File]::ReadAllText($p.FullName)
    if ($t -notmatch '^\{\s*"\$id":\s*0,\s*"\$type":\s*"0\|Game\.Prefabs\.PowerLinePrefab,') { continue }
    $nm = [regex]::Match($t, '(?m)^    "name":\s*"([^"]+)"').Groups[1].Value
    if ($t -match 'Game\.Prefabs\.MarkerNet,') { $snMarkers[$nm] = Get-StubNetInfo $t } else { $snLines[$nm] = Get-StubNetInfo $t }
}
$snMax = 0.0; $snMaxName = "-"
foreach ($k in $snLines.Keys) { if ($snLines[$k].Width -gt $snMax) { $snMax = $snLines[$k].Width; $snMaxName = $k } }
foreach ($k in ($snMarkers.Keys | Sort-Object)) {
    $m = $snMarkers[$k]
    if ($m.Width -le $snMax) { $rows.Add("FAIL  STUBNET   ${k}: width $($m.Width) <= $snMaxName $snMax - the stub tip node takes the line prefab and grows a pillar (T126; strict > in FindNodePrefab)"); $failures++ }
    elseif ($m.Lanes) { $rows.Add("FAIL  STUBNET   ${k}: its piece carries NetPieceLanes - unanchored stub lanes float beyond the station nose (T121)"); $failures++ }
    else { $rows.Add("OK    STUBNET   ${k}: width $($m.Width) > widest line $snMaxName $snMax, no lanes") }
}
if ($snMarkers.Count -eq 0) { $rows.Add("WARN  STUBNET   no owned MarkerNet power line found (check the ownership filter)"); $warnings++ }

# ---- 14. POWERFLOW: the lift lines' electricity connection (DECISIONS 369 / R-1) -------------------------------
# Lifts carry power up the mountain on purpose, at the vanilla Low-voltage Line's rating (dump 00_BaseGame/Game.Prefabs.PowerLinePrefab/
# Low-voltage Line: m_Voltage 0, m_Direction 3, m_Capacity 800000; the High-voltage Line is 4000000). Voltage stays High (1): High is
# what makes the lines snap to our station stubs (NetInitializeSystem.cs:2416-2425, layer PowerlineHigh). Capacity is the edge capacity
# of the city flow graph (ElectricityEdgeGraphSystem.cs:77-79; Simulation.Flow/Edge.cs:28-43), re-read from the prefab on every load
# (Serialization/ElectricityGraphSystem.cs:68-77,:99-121); a prefab with NO ElectricityConnection gets 400000 / Both (:70-71).
# Demand through a line is tiny (tram base 1213 W wanted, top stations 0, lodges 2500-3500), so the cap never binds. FAIL on any drift:
# a 4000000 here would make a lift a vanilla HV trunk, a 0 would cut the power-up-the-mountain feature, a missing component falls to 400000.
$pfWant = @{ Voltage = 1; Direction = 3; Capacity = 800000 }
$pfSeen = 0
foreach ($p in $ownedPrefabs) {
    $t = [IO.File]::ReadAllText($p.FullName)
    if ($t -notmatch '^\{\s*"\$id":\s*0,\s*"\$type":\s*"0\|Game\.Prefabs\.PowerLinePrefab,') { continue }
    if ($t -match 'Game\.Prefabs\.MarkerNet,') { continue }
    $nm = [regex]::Match($t, '(?m)^    "name":\s*"([^"]+)"').Groups[1].Value
    $m = [regex]::Match($t, '"\$type":\s*"\d+\|Game\.Prefabs\.ElectricityConnection, Game",\s*"name":\s*"ElectricityConnection",\s*"active":\s*true,\s*"m_Voltage":\s*(\d+),\s*"m_Direction":\s*(\d+),\s*"m_Capacity":\s*(\d+)')
    $pfSeen++
    if (-not $m.Success) { $rows.Add("FAIL  POWERFLOW  ${nm}: no ElectricityConnection block in the expected shape (a missing component loads as 400000 / Both, Serialization/ElectricityGraphSystem.cs:70-71)"); $failures++; continue }
    $v = [int]$m.Groups[1].Value; $d = [int]$m.Groups[2].Value; $c = [int]$m.Groups[3].Value
    if ($v -ne $pfWant.Voltage -or $d -ne $pfWant.Direction -or $c -ne $pfWant.Capacity) {
        $rows.Add("FAIL  POWERFLOW  ${nm}: Voltage $v / Direction $d / Capacity $c, want $($pfWant.Voltage) / $($pfWant.Direction) / $($pfWant.Capacity) (High snaps to our stubs; Both; the vanilla Low-voltage Line's 800000; DECISIONS 369)"); $failures++
    } else { $rows.Add("OK    POWERFLOW  ${nm}: High / Both / $c (the vanilla LV rating)") }
}
if ($pfSeen -eq 0) { $rows.Add("WARN  POWERFLOW  no owned lift line PowerLinePrefab found (check the ownership filter)"); $warnings++ }

# ---- 15. LODGEPARK: every lodge tier and the Welcome Sign carry Game.Prefabs.Park ----------------------------------------------
# SkiResortStatsSystem's building query requires Game.Buildings.Park, so a lodge or sign prefab without Park is never counted.
# tools/check-lodge-park.ps1 reads the names from SkiCatalog.cs and checks the mirror's prefab JSON; any FAIL line it prints is a FAIL.
$lpOut = @(& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "check-lodge-park.ps1") 2>&1)
if ($LASTEXITCODE -ne 0) {
    $lpFails = @($lpOut | Where-Object { "$_" -match '^FAIL' })
    foreach ($l in $lpFails) { $rows.Add("FAIL  LODGEPARK $l"); $failures++ }
    if ($lpFails.Count -eq 0) { $rows.Add("FAIL  LODGEPARK check-lodge-park.ps1 exit $LASTEXITCODE : $($lpOut -join ' ')"); $failures++ }
} else {
    $rows.Add("OK    LODGEPARK $(($lpOut | Select-Object -Last 1))")
}

# ---- 16. VERSION: one release number, ModVersion; the csproj derives AssemblyVersion / FileVersion = ModVersion + ".0" ----
# The same rule as the release-check gate "version" (which also reads the built DLL). The 1.0.0.0 pin is retired: saves resolve
# our types through the [FormerlySerializedAs] self-aliases (tests/SaveBatch SL-A), whatever the AssemblyVersion.
$verRoot = Split-Path -Parent $PSScriptRoot
$verCsproj = [IO.File]::ReadAllText((Join-Path $verRoot 'mod\SkiResortMod\SkiResortMod.csproj'))
$verPub = [IO.File]::ReadAllText((Join-Path $verRoot 'mod\SkiResortMod\Properties\PublishConfiguration.xml'))
$verDerived = $verCsproj.Contains('<AssemblyVersion>$(ModVersion).0</AssemblyVersion>') -and $verCsproj.Contains('<FileVersion>$(ModVersion).0</FileVersion>') -and $verCsproj.Contains('<Version>$(ModVersion)</Version>')
$verMod = [regex]::Match($verPub, '<ModVersion\s+Value="([^"]+)"').Groups[1].Value
if ($verMod -notmatch '^\d+\.\d+\.\d+$') { $rows.Add("FAIL  VERSION  ModVersion '$verMod' in PublishConfiguration.xml is not MAJOR.MINOR.PATCH (the csproj derives the DLL versions from it, T255)"); $failures++ }
elseif (-not $verDerived) { $rows.Add("FAIL  VERSION  SkiResortMod.csproj must derive Version / AssemblyVersion / FileVersion from `$(ModVersion) (T255): no hand-set version"); $failures++ }
else { $rows.Add("OK    VERSION  ModVersion $verMod -> AssemblyVersion / FileVersion $verMod.0 (derived)") }

# ---- 17. BLENDER: the suite's version pin and its git-ignored inputs ----------------------------------------------------
# A Blender update changes generator output (FBX bytes, bakes), so a mismatch with tools/blender-version.txt FAILs until the suite has run
# on the new version and the pin moves in the same commit. No Blender on the machine = a NOTE (the pin is not checked).
# The inputs line WARNs while a file the tests read (tools/blender-inputs.json) is missing or differs from its manifest sha1:
# those tests then SKIP or fail (tools/blender-inputs.js --fix copies them from the known sources).
$bpOut = @(Invoke-Node (Join-Path $PSScriptRoot "blender-tests.js") --version-check)
if ($LASTEXITCODE -eq 1) { $rows.Add("FAIL  BLENDERPIN $(($bpOut | Select-Object -Last 1))"); $failures++ }
elseif ($LASTEXITCODE -eq 0) { $rows.Add("OK    BLENDERPIN $(($bpOut | Select-Object -Last 1))") }
else { $rows.Add("NOTE  BLENDERPIN $(($bpOut | Select-Object -Last 1))") }
$biOut = @(Invoke-Node (Join-Path $PSScriptRoot "blender-inputs.js"))
$biLine = "$(($biOut | Select-Object -Last 1))"
if ($LASTEXITCODE -ne 0) { $rows.Add("FAIL  BLENDERINPUTS blender-inputs.js exit $LASTEXITCODE : $biLine"); $failures++ }
elseif ($biLine -match ' - WARN') { $rows.Add("WARN  BLENDERINPUTS $biLine"); $warnings++ }
else { $rows.Add("OK    BLENDERINPUTS $biLine") }

# ---- summary -------------------------------------------------------------------------
$rows | ForEach-Object { Write-Output $_ }
Write-Output ""
Write-Output ("preflight: {0} prefabs, {1} cid files checked | {2} FAIL, {3} WARN" -f $ownedPrefabs.Count, $ownedCids.Count, $failures, $warnings)
exit $failures
