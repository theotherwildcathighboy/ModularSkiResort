// Parts of the third list that go in only with a yes: switch -> the objects of tools/r366/swaps-next.json (all rights reserved, see LICENSE).
"use strict";
const SWITCHES = {
    gondola: ["SkiGondolaBaseStationBuilding", "SkiGondolaTopStationBuilding"],
    pump: ["SkiPumpHouse"],
    riser: ["SkiPumpRiserA"],
    tram: ["SkiTramTopStationBuilding"],
};
// "--with a,b" -> ["a", "b"]; stops at an unknown name
function parse(text) {
    const on = (text || "").split(",").filter(Boolean);
    for (const s of on) if (!SWITCHES[s]) { console.error(`FAIL  --with ${s}: not one of ${Object.keys(SWITCHES).join(", ")}`); process.exit(1); }
    return on;
}
// the rows of a spec that go in: every object without a switch, and those whose switch is on
function objects(spec, on) {
    const off = new Set(Object.entries(SWITCHES).filter(([s]) => !on.includes(s)).flatMap(([, o]) => o));
    return spec.swaps.map((r) => r.object).filter((o) => !off.has(o));
}
module.exports = { SWITCHES, parse, objects };
