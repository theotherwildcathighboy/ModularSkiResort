# saves-by-release

This folder keeps one test city save per published release. You test the NEXT release on it
(docs/research/release-update-constraints-2026-10-18.md section 3 rule 10, section 4 items 8 and 10).
Git ignores everything in this folder except this README (`.gitignore`, T74). Saves are large binaries
that live on this machine only. Back the folder up with the rest of the machine.

## What to keep, per release

- The save. Copy it from `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Saves\<id>\`
  (the `.cok` and its `.cid`). Rename it `<mod version>_pdx<PDX version>_<yyyy-mm-dd>_<what>.cok`, e.g.
  `1.0.0_pdx1_2026-11-02_testresort.cok`.
- A line in the table below with these items: mod version, PDX version number (Paradox Mods counts 1, 2, 3 ...), game
  version, the layout line of release/CHANGELOG.md, and what the city holds.

The save must exercise every persisted thing:

- a Welcome Sign with bound runs (SkiRunBinding)
- glade trees on a run (SkiRunTreeMember)
- sold season passes (SkiSeasonPass): play through a pass sale, in season
- at least two closed months of history plus a month in progress (SkiResortHistoryMonth, SkiResortMonthInProgress)
- snow guns and lights on a run (SkiRunPropMember, SkiRunPropSettings)
- a cat track with snowmaking (SkiTrackSnow)
- runs with names from the hub (SkiRunName)
- two or more lodges, so they carry numbers (SkiLodgeNumber), and one merged lodge (SkiMergedLodge)
- one of every lift type with chairs moving, a hosted tram
- a lodge of each tier, a painted run of each surface, one run and one lift built by the Resort Planner
- the ski bus depot with a working route
- a grooming shed with more than one snowcat (SkiGroomingShed) and a pump house with more than one pump (SkiPumpHouse)
- a trail moved in the snowmaking order (SkiSnowOrder)
- the small settings (SkiSetting, one row per key): a ski area with its own lesson price, its own season months and a trail map in another
  style than Classic; the city itself holds its last season without the operations buildings
- a ski area with a lift that ran for some hours (SkiSeasonMonth)
- a city that had its season without the two buildings, its notice closed (SkiSetting): load a save of 1.1 for it

Every row of `mod/SkiResortMod/Systems/SaveLayouts.cs` must appear in the save: a new persisted type means a new item here.

Make it in a NEW city on that release, with the PUBLISHED build (subscribed from Paradox Mods, dev copy parked), not a
dev build. Use no older saves. After the copy, set the file read-only: a save loaded and saved again on a newer build is
no longer a save of that release.

## Use

Before publishing release N+1, load the save of release N and run
docs/research/field/old-save-checklist.md (local docs) end to end. Record the result in the changelog line
"Save compatible with previous".

The machine part is one command, with the game at the main menu (the dev setup, or the pack overlay for Ash Flat: see its row):
`powershell -NoProfile -ExecutionPolicy Bypass -File tools\loadcheck.ps1 -Resave`. It loads a copy of the newest save here (never the
file itself), prints PASS / FAIL for the log scan, the entity census, one month of billing and the save-and-reload round trip, and
keeps a census baseline beside the save as `<save name>.census.json` (git-ignored like the save). Its first run writes the baseline;
later runs compare against it. The steps it cannot check stay manual (marked in the checklist).

## Saves

| File | Mod | PDX | Game | Layout versions | Holds |
|---|---|---|---|---|---|
| `1.0.0_pdx1_2026-11-14_light.cok` | 1.0.0 | 1 | 1.6.4f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1 | Mountain Village, playset "Ski Light" (Placemaker the only other mod). Town of about 1,000, power and water placed by hand (water short). Welcome Sign, 6 runs, fixed chair (planner), detachable and gondola, A-frame and 2 huts (one merged), 4 cat tracks, bus depot, ski school. Saved Aug 2027 after a full winter. All 12 persisted types present. Gaps: no tram, not every lodge tier, one surface only. |
| `1.0.0_pdx1_2026-11-14_modded.cok` | 1.0.0 | 1 | 1.6.4f1 | (same) | Lakeland, playset "Standard Mod Set" (204 mods). Placemaker town, gas power, groundwater. Welcome Sign, 5 runs (1 green, 2 blue, 2 black), gondola up from the lake (ground-cable power) and a detachable, summit hut with cat track, A-frame (merged), school, bus depot, glade level 8 on a black run (164 trees). Saved Jan 2027, resort open. All 12 persisted types present. Gaps: no tram, no planner run, not every lodge tier, one surface only; the hub shows staff and lift-geometry warnings. |
| `1.0.0_pdx1_2026-11-14_ashflat.cok` | 1.0.0 | 1 | 1.6.4f1 | (same) | Ash Flat, the owner's test city, built on the published 1.0.0. **Dev-ID save (T198):** it carries the prefab IDs of the ImportedData copies, so it needs the pack overlay: the published pack (subscription 167215 enabled in the playset) with the candidate build laid over it, and ImportedData present. In the dev setup (no subscription) only the stations and lift lines resolve, through ImportedData: the mod sees 0 runs and 0 Welcome Signs, and the log shows 30 unknown prefab IDs. With ImportedData parked it also sees 0 lifts. Welcome Sign, 93 bound runs (34 groomed, 14 natural, 45 cat tracks with snowmaking), every lift type (54 sections, 16 stations, 2 trams), every lodge tier (A-frame, Chalet, Summit, Grand, Hut), Ski Patrol HQ and 2 huts, ski school, bus depot with its coach, 6,533 glade trees, 9,131 season passes. Census: 11 persisted types. Gaps: one closed month of history only. |
| `1.0.1_pdx2_2026-11-16_ashflat.cok` | 1.0.1 | 2 | 1.6.4f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2 | **Pack-id save, made on the published 1.0.1 pack alone (Player world, no overlay, ImportedData parked).** The 1.0.0 Ash Flat dev-ID save above, migrated: loaded with the bridge op `prefabalias` (160 ids added, 29 already present, 0 missing), run one in-game month at speed 8 by `tools/resave-baseline.ps1`, saved as "SRM Baseline 1.0.1 ashflat" (Jan 2026 in the city, money about -1.7 M: the month's costs), so it carries pack prefab ids only and needs no overlay and no ImportedData. Census (`.census.json`): 1 Welcome Sign, 5 lodges, 16 stations, 54 lift sections, 518 carriers, 4 trams, 48 painted runs, 45 cat tracks, 93 bound runs, 6,533 glade trees, 8,371 season passes; all 13 persisted types incl. SkiTrackPack. The original dev-ID file stays untouched (read-only, sha256 unchanged). |
| `1.0.2_pdx3_2026-11-18_ashflat.cok` | 1.0.2 | 3 | 1.6.4f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1 | **Pack-id save on the published 1.0.2 pack alone** (Player world, no overlay, ImportedData parked, playset "Standard Mod Set", play account). The 1.0.1 Ash Flat baseline above, loaded with no alias, run one in-game month at speed 8 by `tools/resave-baseline.ps1` (loadcheck a-d PASS, census equal to the 1.0.1 baseline), saved as "SRM Baseline 1.0.2 ashflat" (Jan 11 2026 in the city, money about -3.4 M). Census (`.census.json`, 60 counts, build 1.0.0+37bc5945): as 1.0.1, plus SkiRulesStamp 1 (all 14 persisted types), 3 history months, 7,691 season passes, 40 groomers out (night). |
| `1.0.3_pdx4_2026-11-19_ashflat.cok` | 1.0.3 | 4 | 1.6.4f1 | (same as 1.0.2) | **Pack-id save on the published 1.0.3 pack alone** (Player world, no overlay, ImportedData parked, playset "Standard Mod Set"). The 1.0.2 Ash Flat baseline above, loaded on pack 4 and saved by hand as "SRM Baseline 1.0.3 ashflat" after a short run (Jan 11 2026 in the city, money about -3.3 M; inside the 1.0.3 stepped pass sale, first hourly run 207 passes at 1,100). Proof in a fresh game session: `loadcheck.ps1 -Resave` a-d PASS (docs/research/field/2026-11-19/loadcheck-baseline-1.0.3/). Census (`.census.json`, 60 counts, build 1.0.3+deb68628): as 1.0.2, except SkiSeasonPass 7,691 -> 13,220 (the 1.0.3 hourly sale writes a standing, bought or declined, on every rated household) and SkiRulesStamp 1 -> 3. |
| `1.0.5_pdx6_2026-12-03_corwen.cok` | 1.0.5 | 6 | 1.7.0f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1 | **Pack-id save on the published 1.0.5 pack alone** (Player world, no overlay, ImportedData parked, playset "MSR Base Test", game 1.7.0f1). Corwen (near-vanilla town; Ash Flat does not load on MSR Base Test). Re-saved by `tools/resave-baseline.ps1` from `1.0.3_pdx4_2026-11-19_corwendec` (game save bridger4relcorwendec) after one in-game month at speed 8 (2027-01-12 to 2028-01-01, loadcheck a PASS, c PASS +833,306), saved as "SRM Baseline 1.0.5 corwen". The reload stalled on the late missing-content dialog (tool issue, the 4 Corwen-playset mods it lists are not ski content), answered Yes by hand; reloaded census vs the pre-save census: 62 counts, 0 diffs. Holds: 1 Welcome Sign, 5 lodges, 10 stations, 41 lift sections, 510 chairs and cabins, 2 trams, 7 painted runs, 4 cat tracks, 9,571 season passes (new season), 4 groomers out; SkiRunTreeMember 0 (no glades) and SkiSeasonPassArea 0. Census: 1.0.5_pdx6_2026-12-03_corwen.census.json (62 counts, build 1.0.5+ac979a5b). |
| `1.0.5_pdx6_2026-12-03_fixture-torture.cok` | 1.0.5 | 6 | 1.7.0f1 | (same as 1.0.5 corwen) | **Test fixture, not a release baseline** (a `_fixture-` name is never the default of loadcheck, nightly or resave-baseline: pass it with `-Save`). Torture city: the 1.0.5 Corwen baseline plus a second Welcome Sign and hand-drawn runs on the south face: a Y-shaped natural run with a glade, a run off a cliff (steepest 185 %), a wide groomed run with guns (aspect about 2), a groomed blob, a lit groomed run, two 6 m wide runs, a cat track with snowmaking guns, and the surfaces Natural, Groomed, CatTrack, Snowmaking and Night. The cliff run and one narrow run are unpaid runs (paid 0, restored flag): their SkiRunBinding was removed, the load restored them for free, and the city was saved again after one month (2028-01-02). 21 bound runs, 89 glade trees. SkiSeasonPassArea 0, as in the Corwen baseline. Rings: docs/research/1.1/fixtures/torture-1.0.5.rings (local docs). |
| `1.0.5_pdx6_2026-12-03_fixture-stress.cok` | 1.0.5 | 6 | 1.7.0f1 | (same as 1.0.5 corwen) | **Test fixture, not a release baseline.** Stress resort for rider and perf tests: the 1.0.5 Corwen baseline (5 lifts) plus 6 Resort Planner lifts and their runs on the south face and the south-east mountain (two more Welcome Signs), game save `bridge-stress-r0b`. 11 lifts, 81 lift sections, 1,162 chairs and cabins, 74 bound runs (36 cat tracks), 3 Welcome Signs; one base station without a line (a Planner lift refused for top overlap). Holds 3,000 seat-op riders: 2 min at 8x (61,789 frames), 2,999 still seated, 1 citizen removed by the game, 0 gaps, 0 errors. |
| `1.1.0_pdx7_2026-12-16_corwen.cok` | 1.1.0 | 7 | 1.7.0f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1 | **Pack-id save on the published 1.1.0 pack alone** (`167215_7`, DLL 1.1.0+cb3d233c; Player world, no overlay, ImportedData parked, playset "MSR Base Test"). The 1.0.5 Corwen baseline above, re-saved by `tools/resave-baseline.ps1` after one in-game month at speed 8 (loadcheck a-d PASS, c +3,027,839, census equal to the 1.0.5 baseline except the new 1.1 types), saved as "SRM Baseline 1.1.0 corwen" (2028-01-02 in the city, money about 11.0 M). Proof in a fresh game session: `loadcheck.ps1 -NoMonth` a + b PASS, 78 counts equal. Holds: as 1.0.5 Corwen (1 Welcome Sign, 5 lodges, 10 stations, 41 lift sections, 396 chairs and cabins, 2 trams, 7 painted runs, 4 cat tracks), 8,548 season passes, 14 history months, 399 custody vehicles, 227 SkiAbility. Gaps: the 1.1 trail types (SkiTrail, TrailPoint, TrailSnow, TrailHazard, TrailNumber, TrailFeature), SkiLiftService, SkiCoverageRow and SkiConverted have 0 entities (the city has no 1.1 trails; the census lists them as info); SkiRunTreeMember and SkiSeasonPassArea 0 as before. Census: 1.1.0_pdx7_2026-12-16_corwen.census.json (78 counts, build 1.1.0+cb3d233c). |

A `_fixture-<name>` save is a hostile or load-heavy city for tests. It is read-only like the baselines.
| `1.1.1_pdx8_2026-12-22_corwen.cok` | 1.1.1 | 8 | 1.7.0f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1 | Re-saved on the pack alone from `1.1.0_pdx7_2026-12-16_corwen` (Player world, no overlay). Loadcheck a to d PASS with one in-game month, in a game session started after the download. Holds: as 1.1.0 Corwen (1 Welcome Sign, 5 lodges, 10 stations, 41 lift sections, 398 carriers, 7 painted runs, 4 cat tracks), 7,866 season passes, 15 history months, and the new types SkiLiftNumber (10) and SkiSeasonOpened (1). Gaps: no 1.1 trails, as before. Census: 1.1.1_pdx8_2026-12-22_corwen.census.json. |
| `1.1.2_pdx9_2026-12-22_corwen.cok` | 1.1.2 | 9 | 1.7.0f1 | Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1 | Re-saved on the pack alone from `1.1.1_pdx8_2026-12-22_corwen` (Player world, no overlay). The same city one month later: no 1.1 trails, a season running. Census: 1.1.2_pdx9_2026-12-22_corwen.census.json. |

The light and modded saves were checked with `loadcheck.ps1 -NoLoad -WriteBaseline -NoMonth` (Bridge mode, Standard Mod Set): log
scan PASS, census baseline written. Ash Flat has a census baseline from its first `loadcheck.ps1` run (2026-11-14, mod build
1.0.0+813b5335). Load it only with the pack overlay and ImportedData present (dev-mode without `-ParkImported`), never in the dev setup alone.
