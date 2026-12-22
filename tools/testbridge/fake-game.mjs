// fake-game.mjs: a stand-in for the running game, for test-bridge-scripts.mjs. It answers on a Gameface-like debug port (GET /json/list and one
// WebSocket with Runtime.evaluate, no packages), runs the page expressions in a vm context with an `engine` and a tiny `document`, and lets a
// game clock run at any rate. Replies come from fixtures/soak-replies.json (recorded) and from the shapes in bindings.ts.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import vm from 'node:vm';

const FRAMES_PER_HOUR = 262144 / 24;

// The ops of the real bridge, from its dispatch: a script that calls an op the bridge lacks fails here too.
const REAL_OPS = new Set([...fs.readFileSync(new URL('./TestBridgeSystem.cs', import.meta.url), 'utf8').matchAll(/^\s*case "(\w+)":/gm)].map((x) => x[1]));

export class FakeGame {
    /** hoursPerSecond: game hours per real second at speed 8. opMs: how long an op takes to answer (a frame or two in the game). */
    constructor(fx, { hoursPerSecond = 20, startHours, opMs = 16 } = {}) {
        this.fx = fx; this.rate = hoursPerSecond; this.opMs = opMs;
        this.hours = startHours; this.speed = 0; this.at = Date.now(); this.frame = 22000000;
        this.popup = null; this.frozen = false; this.mute = false;
        this.errors = Array.from({ length: 3 }, (_, i) => ({ serial: i + 1, time: '00:00:00.000', level: 'Error', log: 'FindIt', message: `old ${i}`, stack: '' }));
        this.serial = 3; this.ops = []; this.subs = {}; this.triggers = []; this.meter = { frames: 100, ms: 90, all: 2400 };
        this.hooks = [];       // [{ at: game hours, run }]
        this.hasMeter = true;
        this.sockets = new Set();
    }

    tick() {
        const now = Date.now(), dt = (now - this.at) / 1000; this.at = now;
        if (this.speed > 0 && !this.popup && !this.frozen) {
            let h = this.hours + dt * this.rate * this.speed / 8;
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
            case 'status': return ok({ ...fx.status, errorSerial: this.serial, focused: true, sim: { speed: this.popup ? 0 : this.speed, frameIndex: this.frame }, time: { dateTime: this.dateTime() } });
            case 'sim': if (this.popup) return ok({ speed: 0, held: true, frameIndex: this.frame }); this.speed = q.speed; return ok({ speed: this.speed, frameIndex: this.frame });
            case 'time': this.hours += q.minutes / 60; return ok({ dateTime: this.dateTime() });
            case 'autosave': return ok({ enabled: q.on });
            case 'errors': return ok({ serial: this.serial, errors: this.errors });
            case 'rider': return q.action === 'day' ? ok({ lifts: fx.lifts.map((l, i) => ({ base: `${l.entity.index}:${l.entity.version}`, service: 'Open', line: i, carriers: 2, onTheWay: 0, skiing: 0, loadKnown: true, areaClosed: false })) }) : ok(fx.rider);
            case 'perf':
                if (q.action === 'mod') return this.hasMeter ? ok({ frames: this.meter.frames, modSumMs: this.meter.ms, modMaxMs: 5, frameSumMs: this.meter.all, worstFrameMs: 90, hitches: 0 }) : { ok: false, error: "unknown perf action 'mod'" };
                return q.action === 'read' ? ok(fx.perf) : ok({ started: q.label });
            default: return { ok: false, error: `unknown op '${q.op}'` };
        }
    }
    raise(log, message, stack = '') { this.errors.push({ serial: ++this.serial, time: '00:00:01.000', level: 'Error', log, message, stack }); }

    /** The hub's rows by month: closed with no snow in November, open in the winter, closed again in April. */
    value(name) {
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
            document: { body: {}, addEventListener() { }, elementFromPoint: () => null, querySelectorAll: () => (game.popup ? [button(game.popup)] : []) } };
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
