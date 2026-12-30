// fake-game.mjs: a stand-in for the running game, for test-bridge-scripts.mjs. It answers on a Gameface-like debug port (GET /json/list and one
// WebSocket with Runtime.evaluate, no packages), runs the page expressions in a vm context with an `engine` and a tiny `document`, and lets a
// game clock run at any rate. Replies come from fixtures/soak-replies.json (recorded) and from the shapes in bindings.ts.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import vm from 'node:vm';

const FRAMES_PER_HOUR = 262144 / 24;

// The ops of the real bridge, from its two dispatches (general, and the ski mod's): a script that calls an op the bridge lacks fails here too.
export const opsOf = (file) => [...fs.readFileSync(new URL(file, import.meta.url), 'utf8').matchAll(/^\s*case "(\w+)": .*(?:return|SetCamera)/gm)].map((x) => x[1]);
const REAL_OPS = new Set(['./TestBridgeSystem.cs', './Ski/TestBridgeSystem.Ski.cs'].flatMap(opsOf));

/** Ground to build on, for __place and __net: a camera that looks down, a tool with a preview, and the test's own rule for what is allowed.
 *  refuse(x, z, yaw) returns the game's words or null. The cursor's scale: `zoom` meters are half the screen height. */
export class BuildWorld {
    constructor(refuse = () => null) {
        this.refuse = refuse; this.rows = []; this.clicks = []; this.seq = { done: true, results: [] };
        this.cam = { x: 0, z: 0, zoom: 100 }; this.at = null; this.yaw = 0; this.tool = null; this.elevation = 0; this.net = []; this.next = 100;
        this.known = ['Depot', 'Road']; this.panel = null; this.blind = false; this.noCanApply = false;
    }
    client(x, z) { const k = 1080 / this.cam.zoom; return [Math.round(1920 + (x - this.cam.x) * k), Math.round(1080 - (z - this.cam.z) * k)]; }
    why() { return this.tool && this.at ? this.refuse(this.at[0], this.at[1], this.yaw) : null; }
    tips() { return this.tool && this.at ? [this.tool, this.why() ?? 'Place'] : []; }
    turned() { const h = this.yaw * Math.PI / 360; return { m_Position: { x: this.at[0], y: 0, z: this.at[1] }, m_Rotation: { value: { x: 0, y: Math.sin(h), z: 0, w: Math.cos(h) } } }; }
    hover() {
        const h = { mouseOverUI: this.panel !== null && this.at !== null && this.client(...this.at)[0] > this.panel, cursor: this.at ? this.client(...this.at) : [0, 0], prefab: this.tool, hit: this.at ? { position: [this.at[0], 0, this.at[1]] } : undefined };
        return this.noCanApply ? h : { ...h, canApply: !this.why() };
    }
    step(s) {
        if (s.op === 'camera') this.cam = { x: s.wx, z: s.wz, zoom: s.zoom };
        else if (s.op === 'move' && s.wx !== undefined) {
            const [x, y] = this.client(s.wx, s.wz);
            if (x < 115 || x > 3725 || y < 65 || y > 2095) throw new Error('world point is off screen or in the edge-scroll band');
            this.at = [s.wx, s.wz]; this.x = x;
        } else if (s.op === 'move') { if (this.right) this.yaw = (this.yaw + (s.x - this.x) * 0.72 + 360) % 360; this.x = s.x; }
        else if (s.op === 'down') this.right = true;
        else if (s.op === 'up') this.right = false;
        else if (s.op === 'hover') this.seq.results.push({ hover: this.hover() });
        else if (s.op === 'click') {
            if (this.hover().mouseOverUI) throw new Error('the UI is under the cursor at a world target');
            this.clicks.push([...this.at, this.elevation]);
            if (this.why() || this.blind) return;
            if (this.tool === 'Road') { this.net.push(this.at); if (this.net.length > 1) this.rows.push({ entity: `${this.next++}:1`, prefab: this.tool, comp: 'Edge' }); }
            else this.rows.push({ entity: `${this.next++}:1`, prefab: this.tool, comp: 'Transform', Transform: this.turned() });
        } else if (s.op === 'key' && s.keys === 'esc') this.net = [];
    }
    op(q) {
        if (q.op === 'seq') {
            this.seq = { done: true, results: [] };
            for (const s of q.steps) { try { this.step(s); } catch (e) { this.seq.error = e.message; break; } }
            return { ok: true };
        }
        if (q.op === 'seqStatus') return { ...this.seq, ok: true };
        if (q.op === 'pointer') return { ok: true, held: !!this.held };
        if (q.op === 'hover') return { ...this.hover(), ok: true };
        if (q.op === 'project') { const c = this.client(q.wx, q.wz); return { ok: true, client: c, inFront: true, safe: true }; }
        if (q.op === 'tool') {
            if (q.prefab && !this.known.includes(q.prefab)) return { ok: false, error: `no prefab '${q.prefab}'` };
            this.tool = q.prefab ?? null; this.at = null; return { ok: true };
        }
        if (q.op === 'dump') {
            if (!this.known.includes(q.prefab)) return { ok: false, error: `no prefab '${q.prefab}'` };
            const rows = q.all.includes('Game.Tools.Temp') ? (this.at ? [{ entity: '1:1', prefab: this.tool, Transform: this.turned() }] : []) : this.rows.filter((r) => r.prefab === q.prefab && q.all[0].endsWith(r.comp));
            return { ok: true, count: rows.length, rows };
        }
        return undefined;
    }
}

/** The same ground with stops and the route tool, for __line. A stop is found only within half a meter of its pole; a click counts only when the
 *  path search of the preview is over (`slow` reads later), as in the game. */
export class LineWorld extends BuildWorld {
    constructor(refuse) {
        super(refuse); this.known = ['Bus Line', 'BusStop']; this.points = []; this.lines = []; this.slow = 2; this.wait = 0; this.vehicles = null; this.noTime = 1; this.drop = 0;
    }
    stand(x, z) { const entity = `${this.next++}:1`; this.rows.push({ entity, prefab: 'BusStop', comp: 'Transform', Transform: { m_Position: { x, y: 0, z }, m_Rotation: { value: { x: 0, y: 0, z: 0, w: 1 } } } }); return entity; }
    stopAt(x, z, m) { return this.rows.find((r) => r.prefab === 'BusStop' && Math.hypot(r.Transform.m_Position.x - x, r.Transform.m_Position.z - z) <= m); }
    under() { return this.at ? this.stopAt(...this.at, this.pole ?? 0.5) : null; }
    step(s) {
        if (this.tool !== 'Bus Line' || s.op !== 'click') { if (s.op === 'move') this.wait = this.slow; return super.step(s); }
        this.clicks.push([...this.at]);
        const stop = this.under()?.entity;
        if (this.drop > 0) { this.drop--; return; }
        if (!stop || this.why() || this.wait > 0) return;
        if (this.points.length >= 2 && this.points[0] === stop) { this.lines.push({ entity: `${this.next++}:1`, stops: this.points }); this.points = []; } else this.points.push(stop);
        this.wait = this.slow;
    }
    op(q) {
        if (q.op === 'line' && q.action === 'plan') {
            const stops = q.stops.map((p) => { const r = this.stopAt(p[0], p[1], q.reach); return r ? { wanted: String(p), entity: r.entity, x: r.Transform.m_Position.x, z: r.Transform.m_Position.z } : { wanted: String(p), entity: null, x: p[0], z: p[1] }; });
            return { ok: true, linePrefab: 'Bus Line', stopPrefab: this.noStops ? null : 'BusStop', stops, lines: this.lines.map((l) => l.entity) };
        }
        if (q.op === 'line' && q.action === 'tool') {
            const stop = this.under()?.entity ?? null;
            return { ok: true, state: this.points.length ? 'Create' : 'Default', tooltip: this.points.length >= 2 && stop === this.points[0] ? 'CompleteRoute' : 'AddWaypoint', canApply: !this.why(), pathReady: this.wait-- <= 0, points: this.points.length + 1, last: this.at ? { x: this.at[0], z: this.at[1], stop } : null };
        }
        if (q.op === 'transit') {
            const line = this.lines.find((l) => l.entity === q.line);
            if (!line) return { ok: false, error: `no line '${q.line}'` };
            if (q.action === 'set') { if (this.noTime-- > 0) return { ok: false, error: 'Bus 1 has no travel time yet (no path)' }; this.vehicles = Math.min(9, q.vehicles); return { ok: true, warnings: q.vehicles > 9 ? ['the game allows 1 to 9'] : [] }; }
            return { ok: true, lines: [{ line: 'Bus 1', stopCount: line.stops.length, target: this.vehicles ?? 3, max: 9 }], text: ['Bus 1: 0 of 3 vehicles'] };
        }
        return super.op(q);
    }
}

/** The New Game screen: the bindings by name, and what menu.newGame does with an argument as the game reads it (a wrong map id starts nothing). */
export class MenuWorld {
    constructor() {
        const map = (id, displayName, o = {}) => ({ id, displayName, thumbnail: 'x'.repeat(500), theme: 'European', temperatureRange: { min: -5.4, max: 35.36 }, cloudiness: 0.16, precipitation: 0.037, latitude: 38.75, area: 205521900,
            buildableLand: 108997900, surfaceWaterAvailability: 0, groundWaterAvailability: 28967250, resources: { fertile: 24115130, forest: 304563900, oil: 18076480, ore: 19057320, fish: 7566505 },
            connections: { road: true, train: true, air: true, ship: true, electricity: true, water: false }, contentPrerequisites: null, locked: false, startingYear: -1, ...o });
        this.maps = [map('a1', 'River Valley'), map('b2', 'River Bend', { theme: 'North American' }), map('c3', 'Shut', { locked: true, contentPrerequisites: ['SomeSet'] })];
        this.activeScreen = 0; this.availableMapFilters = [0, 1]; this.selectedMapFilter = 0; this.gameModes = [{ id: 'NormalMode' }, { id: 'EasyMode' }]; this.showTutorials = true;
        this.defaultGameOptions = { leftHandTraffic: false, naturalDisasters: true, unlockAll: false, unlimitedMoney: true, unlockMapTiles: false };
    }
    start(game, a) {
        for (const k of ['mapId', 'cityName', 'theme', 'options', 'gameMode']) if (a[k] === undefined) return;
        const m = this.maps.find((x) => x.id === a.mapId);
        if (m) { game.city = a; this.mapName = m.displayName; this.gameOptions = { ...a.options, usedMods: ['Some Mod'] }; }
    }
}

export class FakeGame {
    /** hoursPerSecond: game hours per real second at speed 8. opMs: how long an op takes to answer (a frame or two in the game).
     *  holdHours: the clock waits there, so a script that is slow to pause still ends at the hour it asked for. */
    constructor(fx, { hoursPerSecond = 20, startHours, opMs = 16, holdHours = Infinity } = {}) {
        this.fx = fx; this.rate = hoursPerSecond; this.opMs = opMs; this.holdHours = holdHours;
        this.hours = startHours; this.speed = 0; this.at = Date.now(); this.frame = 22000000;
        this.popup = null; this.frozen = false; this.mute = false;
        this.errors = Array.from({ length: 3 }, (_, i) => ({ serial: i + 1, time: '00:00:00.000', level: 'Error', log: 'FindIt', message: `old ${i}`, stack: '' }));
        this.serial = 3; this.ops = []; this.subs = {}; this.triggers = []; this.meter = { frames: 100, ms: 90, all: 2400 };
        this.hooks = [];       // [{ at: game hours, run }]
        this.hasMeter = true;
        this.sockets = new Set();
    }

    tick() {
        // A stalled test machine must not skip game hours: one answer moves the clock by 0.35 s at most
        const now = Date.now(), dt = Math.min((now - this.at) / 1000, 0.35); this.at = now;
        if (this.speed > 0 && !this.popup && !this.frozen) {
            let h = Math.min(this.hours + dt * this.rate * this.speed / 8, Math.max(this.hours, this.holdHours));
            const hook = this.hooks.find((x) => !x.done && x.at <= h);
            if (hook) { h = Math.max(this.hours, hook.at); hook.done = true; }
            this.frame += Math.round((h - this.hours) * FRAMES_PER_HOUR);
            this.hours = h;
            const n = Math.max(1, Math.round(dt * 40));
            this.meter.frames += n; this.meter.ms += n * 0.9; this.meter.all += n * 24;
            if (hook) hook.run(this);
        }
    }
    dateTime() {
        const total = Math.floor(this.hours * 60 + 1e-6), h = Math.floor(total / 60), m = Math.floor(h / 24), p = (n) => String(n).padStart(2, '0');
        return `${Math.floor(m / 12)}-01-${p((m % 12) + 1)} ${p(h % 24)}:${p(total % 60)}`;   // the month as a day of January, as the game writes it
    }
    month() { return (Math.floor(this.hours / 24) % 12) + 1; }

    op(q) {
        this.ops.push(q); this.tick();
        const fx = this.fx, ok = (o) => ({ ...o, ok: true });
        if (!REAL_OPS.has(q.op)) return { ok: false, error: `unknown op '${q.op}'` };
        switch (q.op) {
            case 'status': return ok({ ...fx.status, ...(this.menu ? { gameMode: this.city ? 'Game' : 'MainMenu', money: 1000000 } : {}), errorSerial: this.serial, focused: true, sim: { speed: this.popup ? 0 : this.speed, frameIndex: this.frame }, time: { dateTime: this.dateTime() } });
            case 'sim': if (this.popup) return ok({ speed: 0, held: true, frameIndex: this.frame }); this.speed = q.speed; return ok({ speed: this.speed, frameIndex: this.frame });
            case 'time': this.hours += q.minutes / 60; return ok({ dateTime: this.dateTime() });
            case 'autosave': return ok({ enabled: q.on });
            case 'city': return ok({ money: { balance: 5 }, text: ['2029-01 05:00: money 5, -3 a month', '  in 1: TaxResidential 1'] });
            case 'errors': return ok({ serial: this.serial, errors: this.errors });
            case 'rider': return q.action === 'day' ? ok({ lifts: fx.lifts.map((l, i) => ({ base: `${l.entity.index}:${l.entity.version}`, service: 'Open', line: i, carriers: 2, onTheWay: 0, skiing: 0, loadKnown: true, areaClosed: false })) }) : ok(fx.rider);
            case 'perf':
                if (q.action === 'mod') return this.hasMeter ? ok({ frames: this.meter.frames, modSumMs: this.meter.ms, modMaxMs: 5, frameSumMs: this.meter.all, worstFrameMs: 90, hitches: 0 }) : { ok: false, error: "unknown perf action 'mod'" };
                return q.action === 'read' ? ok(fx.perf) : ok({ started: q.label });
            default: return this.world?.op(q) ?? { ok: false, error: `unknown op '${q.op}'` };
        }
    }
    raise(log, message, stack = '') { this.errors.push({ serial: ++this.serial, time: '00:00:01.000', level: 'Error', log, message, stack }); }

    /** The hub's rows by month: closed with no snow in November, open in the winter, closed again in April. */
    value(name) {
        if (name === 'tool.elevation' && this.world) return this.world.elevation;
        if (/^(menu|game)\./.test(name)) return this.menu?.[name.replace(/^\w+\./, '')];
        const fx = this.fx, m = this.month(), winter = m === 12 || m <= 3;
        const live = fx.resortLive.map((l, i) => (i ? l : { ...l, status: winter ? 3 : 1, runsOpen: winter ? 9 : 0, runsPartly: winter ? 2 : 0, runsClosed: winter ? 1 : 0, seasonHint: winter ? 1 : 4, jobsFilled: winter ? 40 : 17 }));
        switch (name) {
            case 'buildStamp': return 'fake build';
            case 'resorts': return fx.resorts;
            case 'resortLive': return live;
            case 'runs': return fx.runs;
            case 'runLive': return fx.runs.map((r) => ({ entity: r.entity, openState: winter ? 2 : 0, snowDepthCm: winter ? 80.4 : 3, hazard: 0 }));
            case 'lifts': return fx.lifts;
            case 'liftRiders': return { ready: true, sign: this.shown ?? { index: 0, version: 0 }, lifts: this.shown ? fx.lifts.map((l) => ({ entity: l.entity, chair: 4, line: 1, service: winter ? 0 : 2, closedWhy: winter ? 0 : 2 })) : [] };
            case 'problems': return fx.problems;
            case 'buildings': return [{ sign: fx.resorts[0].sign, kind: 0, item: 'lodgeMid', state: 0 }];
            case 'city': return fx.city;
            default: return undefined;
        }
    }

    page() {
        const game = this, handlers = {};
        const engine = {
            on: (n, f) => { (handlers[n] ??= []).push(f); return { clear() { } }; },
            trigger: (n, ...a) => {
                game.triggers.push([n, ...a]);
                const m = /^(.+)\.(subscribe|unsubscribe)$/.exec(n);
                if (n === 'skiResort.selectResort') game.shown = a[0];
                if (n === 'menu.newGame') game.menu.start(game, a[0]);
                if (n === 'tool.elevationUp' || n === 'tool.elevationDown') game.world.elevation = Math.min(20, game.world.elevation + (n === 'tool.elevationUp' ? 5 : -5));
                if (!m) return;
                game.subs[m[1]] = (game.subs[m[1]] || 0) + (m[2] === 'subscribe' ? 1 : -1);
                const push = () => { const v = game.value(m[1].replace(/^skiResort\./, '')); if (v !== undefined) for (const f of handlers[m[1] + '.update'] || []) f(v); };
                if (m[2] === 'subscribe') setTimeout(push, 5);
            },
            call: (n, json) => new Promise((res) => setTimeout(() => res(JSON.stringify(game.op(JSON.parse(json)))), game.opMs)),
        };
        const button = (text) => {
            const b = { tagName: 'BUTTON', textContent: text, children: [], parentElement: null, closest: (s) => (s === 'button' ? b : null), getBoundingClientRect: () => ({ left: 1800, top: 1000, width: 200, height: 60 }), getAttribute: () => '' };
            b.__reactProps$x = { onClick: () => { game.tick(); game.popup = null; game.closed = (game.closed || 0) + 1; } };
            return b;
        };
        const ctx = { engine, setTimeout, clearTimeout, console, innerWidth: 3840, innerHeight: 2160, MouseEvent: class { }, Event: class { }, HTMLInputElement: class { },
            document: { body: {}, addEventListener() { }, elementFromPoint: () => null, querySelectorAll: () => (game.popup ? [button(game.popup)] : (game.world?.tips() ?? []).map(button)) } };
        ctx.window = ctx;
        return vm.createContext(ctx);
    }

    async listen() {
        this.ctx = this.page();
        this.server = http.createServer((req, res) => { if (this.mute) return; res.end(JSON.stringify([{ type: 'page', id: 1, webSocketDebuggerUrl: '/devtools/page/1' }])); });
        this.server.on('upgrade', (req, socket) => {
            const key = crypto.createHash('sha1').update(req.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
            socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${key}\r\n\r\n`);
            this.sockets.add(socket);
            let buf = Buffer.alloc(0), parts = [];
            socket.on('error', () => { });
            socket.on('close', () => this.sockets.delete(socket));
            socket.on('data', (d) => {
                buf = Buffer.concat([buf, d]);
                for (;;) {
                    if (buf.length < 2) return;
                    let len = buf[1] & 127, at = 2;
                    if (len === 126) { if (buf.length < 4) return; len = buf.readUInt16BE(2); at = 4; } else if (len === 127) { if (buf.length < 10) return; len = Number(buf.readBigUInt64BE(2)); at = 10; }
                    if (buf.length < at + 4 + len) return;
                    const mask = buf.subarray(at, at + 4), data = Buffer.from(buf.subarray(at + 4, at + 4 + len)), fin = buf[0] & 128, code = buf[0] & 15;
                    for (let i = 0; i < len; i++) data[i] ^= mask[i & 3];
                    buf = buf.subarray(at + 4 + len);
                    if (code === 8) { socket.end(); return; }
                    if (code > 2) continue;
                    parts.push(data);
                    if (fin) { const t = Buffer.concat(parts).toString('utf8'); parts = []; this.message(socket, t); }
                }
            });
        });
        await new Promise((r) => this.server.listen(0, '127.0.0.1', r));
        this.port = this.server.address().port;
        return this;
    }
    message(socket, text) {
        if (this.mute) return;
        const { id, params } = JSON.parse(text);
        let result;
        try { result = { result: { value: vm.runInContext(params.expression, this.ctx) } }; } catch (e) { result = { exceptionDetails: { text: String(e) } }; }
        const data = Buffer.from(JSON.stringify({ id, result })), head = data.length < 126 ? Buffer.from([129, data.length]) : data.length < 65536 ? Buffer.from([129, 126, data.length >> 8, data.length & 255]) : Buffer.alloc(10);
        if (head.length === 10) { head[0] = 129; head[1] = 127; head.writeBigUInt64BE(BigInt(data.length), 2); }
        socket.write(Buffer.concat([head, data]));
    }
    close() { for (const s of this.sockets) s.destroy(); this.server.closeAllConnections?.(); this.server.close(); }
}
