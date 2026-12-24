// newcity.mjs: `br.mjs newcity` lists the maps of the New Game screen and starts a city as a new player does (ref/start.md, "A new city").
// It uses the screen's own bindings and trigger (menu.maps, menu.newGame), so it needs no click and no newer bridge.
import { execFile } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));

/** The five switches of the New Game screen: our word, the game's key. All are sent, because the screen starts with the player's last choice. */
const OPTIONS = { money: 'unlimitedMoney', unlockall: 'unlockAll', tiles: 'unlockMapTiles', disasters: 'naturalDisasters', lefthand: 'leftHandTraffic' };
const PLAYER = { money: false, unlockall: false, tiles: false, disasters: true, lefthand: false };
const WORDS = new Set([...Object.keys(OPTIONS), 'map', 'name', 'mode', 'theme', 'tutorials', 'autosave', 'custom', 'dry']);

/** What the page sends back: only the fields used here, because the binding also carries pictures. */
const READ = `(async () => {
  const g = (n) => __dbinding("menu", n);
  const maps = (await g("maps")) || [];
  return { screen: await __dbinding("game", "activeScreen"), filters: await g("availableMapFilters"), filter: await g("selectedMapFilter"),
    modes: ((await g("gameModes")) || []).map(m => m.id), defaults: await g("defaultGameOptions"), tutorials: await g("showTutorials"),
    maps: maps.map(m => ({ id: m.id, name: m.displayName, theme: m.theme, temp: m.temperatureRange, cloud: m.cloudiness, rain: m.precipitation, lat: m.latitude,
      area: m.area, land: m.buildableLand, groundWater: m.groundWaterAvailability, surfaceWater: m.surfaceWaterAvailability, resources: m.resources,
      connections: m.connections, needs: m.contentPrerequisites, locked: m.locked, year: m.startingYear })) };
})()`;

export function parseNewCity(words, toRequest) {
    const { op, ...a } = toRequest(['newcity', ...words]);
    for (const k of Object.keys(a)) if (!WORDS.has(k)) throw new Error(`newcity: unknown word "${k}" (${[...WORDS].join(', ')})`);
    for (const k of [...Object.keys(OPTIONS), 'tutorials', 'autosave', 'custom', 'dry']) if (a[k] !== undefined && typeof a[k] !== 'boolean') throw new Error(`newcity: ${k}=${a[k]}: true or false`);
    if (a.map === undefined && Object.keys(a).some((k) => k !== 'custom')) throw new Error('newcity: map="<name>" is missing. Without any word it lists the maps');
    return a;
}

const n1 = (x) => (typeof x === 'number' ? Math.round(x * 10) / 10 : '?');
const M = (x) => (typeof x === 'number' ? Math.round(x / 1e6) : '?');

/** One map in two lines, amounts in millions of the game's units, over the whole map. */
export function mapLines(m) {
    const c = m.connections ?? {}, r = m.resources ?? {}, has = Object.keys(c).filter((k) => k !== '__Type' && c[k]), not = Object.keys(c).filter((k) => k !== '__Type' && !c[k]);
    return [`${m.name} | ${m.theme} | latitude ${n1(m.lat)} | ${n1(m.temp?.min)} to ${n1(m.temp?.max)} C | cloud ${Math.round(100 * m.cloud)} %, rain ${Math.round(100 * m.rain)} % | buildable ${m.area ? Math.round(100 * m.land / m.area) : '?'} %` +
            (m.locked ? ' | LOCKED' : '') + (m.needs?.length ? ` | needs ${m.needs.join(', ')}` : ''),
        `    ground water ${M(m.groundWater)}, fertile ${M(r.fertile)}, forest ${M(r.forest)}, oil ${M(r.oil)}, ore ${M(r.ore)}, fish ${M(r.fish)} | outside: ${has.join(', ') || 'none'}${not.length ? `; not: ${not.join(', ')}` : ''}`];
}

/** The map a word means: its id, its whole name, or the only name that contains it. */
export function findMap(maps, word) {
    const w = String(word).toLowerCase();
    const hits = [maps.filter((m) => m.id === word), maps.filter((m) => m.name.toLowerCase() === w), maps.filter((m) => m.name.toLowerCase().includes(w))].find((x) => x.length) ?? [];
    if (hits.length === 1) return hits[0];
    throw new Error(`newcity: ${hits.length ? `"${word}" fits several maps: ${hits.map((m) => m.name).join(', ')}` : `no map "${word}". There are: ${maps.map((m) => m.name).join(', ')}`}`);
}

/** The words and what the screen shows -> the trigger's argument, checked: a wrong map id only leaves an error in the game's log. */
export function planNewCity(a, screen) {
    const map = findMap(screen.maps, a.map);
    if (map.locked) throw new Error(`newcity: ${map.name} is locked${map.needs?.length ? ` (needs ${map.needs.join(', ')})` : ''}`);
    const mode = a.mode ?? 'NormalMode', theme = a.theme ?? map.theme;
    if (!screen.modes.includes(mode)) throw new Error(`newcity: no game mode "${mode}". There are: ${screen.modes.join(', ')}`);
    if (!screen.maps.some((m) => m.theme === theme) && !['European', 'North American'].includes(theme)) throw new Error(`newcity: no theme "${theme}": European or North American`);
    const options = Object.fromEntries(Object.entries(OPTIONS).map(([word, key]) => [key, a[word] ?? PLAYER[word]]));
    const changed = Object.keys(options).filter((k) => screen.defaults && screen.defaults[k] !== options[k]);
    return { map, tutorials: a.tutorials ?? false, args: { mapId: map.id, cityName: String(a.name ?? map.name), theme, options, gameMode: mode }, changed };
}

export function runWaitReady(since) {
    const file = path.join(here, 'wait-ready.ps1'), args = ['-Load', '-Since', since];
    const [exe, argv] = process.env.SRM_SOAK_PS_STUB ? [process.execPath, [process.env.SRM_SOAK_PS_STUB, 'wait-ready.ps1', ...args]]
        : ['powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', file, ...args]];
    return new Promise((resolve) => execFile(exe, argv, { encoding: 'utf8', windowsHide: true, maxBuffer: 1 << 24 }, (e, out) => resolve({ code: e ? e.code ?? 1 : 0, out: String(out).trim() })));
}
const localTime = (d) => new Date(d.getTime() - 60000 * d.getTimezoneOffset()).toISOString().slice(0, 23);

/** io: js(expression), op(request), again() = a new connection with the helpers in the page, waitReady(since), log(line). Returns the exit code. */
export async function newCity(a, io) {
    const status = await io.op({ op: 'status' });
    if (status.gameMode !== 'MainMenu') throw new Error(`newcity: the game is in mode ${status.gameMode}, not in the main menu. Its maps and the start belong to the main menu`);
    if (a.custom) await io.js('(engine.trigger("menu.selectMapFilter", 1), 1)');
    let screen;
    try { screen = await io.js(READ); } finally { if (a.custom) await io.js('(engine.trigger("menu.selectMapFilter", 0), 1)'); }
    if (!screen?.maps?.length) throw new Error('newcity: the game lists no maps (yet)');
    if (a.map === undefined) {
        io.log(`${screen.maps.length} maps. Amounts are millions over the whole map: the start tiles and what lies in them show only after the start`);
        for (const m of screen.maps) for (const l of mapLines(m)) io.log(l);
        io.log(`modes: ${screen.modes.join(', ')} | the New Game screen would start with ${JSON.stringify(screen.defaults)} | tutorials ${screen.tutorials}`);
        return 0;
    }
    const plan = planNewCity(a, screen);
    for (const l of mapLines(plan.map)) io.log(l);
    if (plan.changed.length) io.log(`the game keeps these for the next New Game screen: ${plan.changed.map((k) => `${k} ${screen.defaults[k]} -> ${plan.args.options[k]}`).join(', ')}`);
    if (screen.tutorials !== plan.tutorials) io.log(`the game's setting "tutorials" ${screen.tutorials} -> ${plan.tutorials}${plan.tutorials ? '' : ' (their introduction would hold back the milestones)'}`);
    io.log(`${a.dry ? 'dry: ' : ''}menu.newGame ${JSON.stringify(plan.args)}`);
    if (a.dry) return 0;

    const since = localTime(new Date());
    if (screen.tutorials !== plan.tutorials) await io.js(`(engine.trigger("menu.applyTutorialSettings", ${plan.tutorials}, false), 1)`);
    await io.js(`(engine.trigger("menu.newGame", ${JSON.stringify(plan.args)}, false), 1)`);
    const w = await io.waitReady(since);
    io.log(w.out.split(/\r?\n/)[0]);
    if (w.code !== 0) throw new Error(`newcity: the city did not start (wait-ready exit ${w.code}). A wrong argument leaves its error in the game's log: Player.log`);
    await io.again();
    if (!a.autosave) { const s = await io.op({ op: 'autosave', on: false }); io.log(s.enabled === false ? 'autosave off for this run of the game' : `autosave could NOT be turned off: ${s.error}`); }

    const now = await io.op({ op: 'status' }), got = await io.js('(async () => ({ options: await __dbinding("menu", "gameOptions"), map: await __dbinding("menu", "mapName") }))()');
    const wrong = [];
    if (now.gameMode !== 'Game') wrong.push(`mode ${now.gameMode}`);
    if (got.map !== plan.map.name) wrong.push(`map ${got.map}`);
    for (const k of ['unlockAll', 'unlimitedMoney', 'unlockMapTiles']) if (got.options?.[k] !== plan.args.options[k]) wrong.push(`${k} ${got.options?.[k]}`);
    if (wrong.length) throw new Error(`newcity: a city is loaded, but not the one asked for: ${wrong.join(', ')}`);
    io.log(`started: ${plan.args.cityName} on ${got.map}, money ${now.money}, mods the city knows: ${(got.options.usedMods ?? []).join(', ') || 'none'}`);
    const city = await io.op({ op: 'city' });
    for (const l of city.ok === false ? [`no overview (${city.error})`] : city.text) io.log(l);
    return 0;
}
