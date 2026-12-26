#!/usr/bin/env node
// Gate LODGEID (merge asset P1, EngineNotes/SkiMergeSystem.md "Identity"): a merged building is a lodge that our prefab catalog does not
// know. Every prefab-keyed lodge lookup (IsLodge, LodgeDefs, LodgePrefabSet) is one of two kinds:
//   - A path that must also see merged buildings. It goes through LodgeIdentity.Resolve or the attractiveness system's merged views.
//   - A path that stays prefab-only on purpose.
// The reviewed sites are counted per file below. A new site fails until someone routes it or adds it here with its reason.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Systems');
const LOOKUP = /\.IsLodge\(|\.LodgeDefs\b|\.LodgePrefabSet\b/;
const REVIEWED = {
    'LodgeNumberSystem.cs': [2, 'numbering: a merged building keeps its own name'],
    'LodgeRoadSystem.cs': [1, 'road rules: a merged building needs no road'],
    'LodgeSupplySystem.cs': [1, 'supply chain: a merged building roots none'],
    'LeisureDistrictCheckSystem.cs': [1, 'park district count: prefab-only on purpose, a merged building is not a guest destination in v1'],
    'MountainJobsSystem.cs': [2, 'merged views are read before the catalog (SignJobsOf, SeasonalSignJobsOf)'],
    'OffSeasonStaffSystem.cs': [2, "off season: a merged building's own WorkProvider is never touched"],
    'PanoramaSystem.cs': [2, 'panorama: paint style of our own lodge / school / gate prefabs, and our own prefabs are always painted as houses (ReadTraits); a merged building paints as the vanilla building it is'],
    'PanoramaSystem.Places.cs': [1, 'places scan: skips our own prefabs (lodge, school, patrol, depot, sign, station sets); a merged building is scanned as the vanilla building it is'],
    'SkiBuildingLightsSystem.cs': [1, 'lit windows: prefab-only on purpose, a merged building keeps the vanilla lights of the vanilla building it is'],
    'SkiResortHubUISystem.Buildings.cs': [1, 'buildings rows (r30): merged buildings are skipped before the lookup (SkiMergedLodge) and come from the merged rows'],
    'SkiAreaRingOverlaySystem.cs': [1, 'parking ring while placing: the object tool places our own lodge prefabs; a merged building has no parking row'],
    'SkiBaseAreaSystem.cs': [1, 'base areas: a merged building has no catalog row and joins as BaseMemberKind.Hotel (IsMergedLodge); it links to a base, makes none and adds no score'],
    'SkiHotelSystem.cs': [1, 'hotels on foot: the walk starts at our own road lodges; a merged building is no guest destination, and a merged hotel is read from the merged views'],
    'SkiGuestCounterSystem.cs': [1, 'guests: a merged building is not a guest destination in v1'],
    'SkiHazardSystem.MapSlide.cs': [1, 'ground of a ski area for the map avalanches: the sets of our own prefabs, and the merged buildings join one by one from SkiMergedLodge'],
    'SkiLiftTicketSystem.cs': [1, 'lodge spend: not a guest destination in v1'],
    'SkiRoofSnowSystem.cs': [1, 'roof snow: our own prefabs only, a merged building keeps the roof snow of the vanilla building it is'],
    'SkiRiderSystem.Outings.cs': [1, 'outings (IsOutingLodge): prefab-only on purpose, a merged building is not a guest destination in v1 (as SkiGuestCounterSystem / SkiLiftTicketSystem)'],
    'SkiLodgeSpotDiag.cs': [1, "diagnostics of our lodges' spots"],
    'SkiResortAttractivenessSystem.cs': [5, 'the catalog walk; merged buildings join through MergedDefOf'],
    'SkiResortAttractivenessSystem.Merged.cs': [1, 'skips our own prefabs'],
    'SkiResortStatsSystem.cs': [3, 'the ladder goes through LodgeIdentity; merged rows are appended from the merged views'],
    'SkiRulesStampSystem.cs': [1, 'stamp census by kind: merged buildings are counted from SkiMergedLodge, apart from the catalog sets'],
};

function walk(dir) {
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
        e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith('.cs') ? [path.join(dir, e.name)] : []);
}

const files = walk(root);
const fails = [];
let sites = 0;
for (const file of files) {
    const rel = path.relative(root, file).replace(/\\/g, '/');
    if (rel === 'SkiPrefabCatalogSystem.cs')
        continue;   // the owner of the lookups
    const lines = [];
    fs.readFileSync(file, 'utf8').split(/\r?\n/).forEach((line, i) => {
        if (LOOKUP.test(line.replace(/\/\/.*$/, '')))
            lines.push(`${rel}:${i + 1}: ${line.trim()}`);
    });
    sites += lines.length;
    const want = REVIEWED[rel] ? REVIEWED[rel][0] : 0;
    if (lines.length > want) {
        fails.push(`${rel}: ${lines.length} prefab-keyed lodge lookups, ${want} reviewed. Route a new one through LodgeIdentity.Resolve ` +
            'or the merged views, or add it to REVIEWED in tools/check-lodge-identity.js with its reason:');
        fails.push(...lines.map((l) => '  ' + l));
    } else if (lines.length < want) {
        fails.push(`${rel}: ${lines.length} prefab-keyed lodge lookups, ${want} reviewed: lower the count in REVIEWED`);
    }
}
for (const f of fails)
    console.log(f);
if (fails.length > 0)
    process.exit(1);
console.log(`${files.length} system files, ${sites} prefab-keyed lodge lookups, all reviewed for merged buildings`);
