// cdp.mjs: the one client for the Gameface debug port (Chrome DevTools Protocol, Runtime.evaluate). bridge-call.mjs (one call per process),
// br.mjs (many calls on one connection) and soak-save.mjs (a run of hours) share it. Node 22+ (global fetch and WebSocket), no packages.
//
// Gameface does not await a promise for Runtime.evaluate (ref/calling.md "Practical limits"), so an async expression is parked on a window
// slot and polled until it settles. The first polls come fast (POLL_MS): most ops answer within a frame or two, and a fixed 150 ms wait
// was most of the cost of a call.
import fs from 'node:fs';
import crypto from 'node:crypto';
import vm from 'node:vm';

const POLL_MS = [8, 12, 20, 30, 50, 80, 120];   // then every 150 ms
const POLL_REST_MS = 150;
const EVAL_TIMEOUT_MS = 15000;

export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const compiles = (code) => { try { new vm.Script(code); return true; } catch { return false; } };

/** Any script as one expression with the value of its last statement: an expression, one with a semicolon or a comment behind it, or several
 *  statements (`await` and `return` allowed). Throws with the line when it is no JavaScript. */
export function pageExpression(source) {
    const text = source.replace(/^\uFEFF/, '');
    if (!text.trim()) throw new Error('the script is empty');
    const whole = (t) => `(${t}\n)`, body = (t) => `(async () => {\n${t}\n})()`;
    // Two brackets, or "a)+(b" would pass
    const isValue = (t) => compiles(`async () => ${whole(t)}`) && compiles(`async () => [${t}\n]`);
    if (isValue(text)) return whole(text);
    try { new vm.Script(`(async () => {${text}\n})`, { filename: 'script' }); } catch (e) {
        throw new Error(`the script does not compile: ${e.message} (line ${/^script:(\d+)/.exec(e.stack)?.[1] ?? '?'})`);
    }
    // The last cut where the part before is whole statements and the part behind is an expression: that one is the value
    let end = text.replace(/[\s;]+$/, '');
    for (let i = end.length - 1; i >= -1; i--) {
        if (i >= 0 && !';}\n'.includes(end[i])) continue;
        const head = end.slice(0, i + 1), tail = end.slice(i + 1);
        if (!tail.trim()) continue;
        if (compiles(`(async () => {${head} @@\n})`)) continue;                                    // the cut is inside a comment
        if (!tail.replace(/\/\*[^]*?\*\/|\/\/[^\n]*/g, '').trim()) { end = head.replace(/[\s;]+$/, ''); i = end.length; continue; }
        if (/^\s*(function|class|async\s+function)\b/.test(tail)) continue;
        if (i >= 0 && end[i] !== ';' && /^\s*([-+*/%.,([`?:&|<>=^]|in\b|instanceof\b)/.test(tail)) continue;   // the statement goes on in the next line
        if (compiles(`(async () => {${head}\n})`) && isValue(tail)) return body(`${head}\nreturn ${whole(tail)};`);
    }
    return body(text);
}

/** The debug port does not answer at all (no game, or still starting), as opposed to a call that failed. */
export class PortError extends Error { }

/** Connects to the page. retries: tries again that many times, 5 s apart (a stall or a load keeps the port silent for seconds). */
export async function connect({ host = process.env.GAMEFACE_HOST || 'localhost', port = process.env.GAMEFACE_PORT || '9444', retries = 0,
    retryMs = 5000, onRetry = null } = {}) {
    let list;
    for (let attempt = 0; ; attempt++) {
        try {
            const res = await fetch(`http://${host}:${port}/json/list`, { signal: AbortSignal.timeout(5000) });
            list = await res.json();
            break;
        } catch (e) {
            if (attempt >= retries) throw new PortError(`game debug port ${host}:${port} does not answer: ${e.message}` + (retries ? ` (after ${retries} retries)` : ''));
            if (onRetry) onRetry(attempt + 1, e);
            await sleep(retryMs);
        }
    }
    // Build the socket URL ourselves: Gameface returns webSocketDebuggerUrl relative to the request path (the gameface MCP, src/cdp.ts).
    const page = (Array.isArray(list) ? list : []).find((t) => t && t.type === 'page' && t.id != null);
    if (!page) throw new PortError(`no page target at ${host}:${port}`);
    const ws = new WebSocket(`ws://${host}:${port}/devtools/page/${page.id}`);
    await new Promise((resolve, reject) => {
        const timer = setTimeout(() => { try { ws.close(); } catch { /* closing */ } reject(new PortError('the debug socket did not open in 10 s')); }, 10000);
        ws.onopen = () => { clearTimeout(timer); resolve(); };
        ws.onerror = () => { clearTimeout(timer); reject(new PortError('WebSocket error')); };
    });
    return new Page(ws);
}

export class Page {
    constructor(ws) {
        this.ws = ws;
        this.next = 1;
        this.pending = new Map();
        this.closed = false;
        ws.onmessage = (m) => {
            const msg = JSON.parse(typeof m.data === 'string' ? m.data : Buffer.from(m.data).toString('utf8'));
            const p = msg.id && this.pending.get(msg.id);
            if (p) { this.pending.delete(msg.id); clearTimeout(p.timer); p.done(msg); }
        };
        ws.onerror = () => { };
        ws.onclose = () => {
            this.closed = true;
            for (const p of this.pending.values()) { clearTimeout(p.timer); p.reject(new PortError('the debug socket closed')); }
            this.pending.clear();
        };
    }

    close() { try { this.ws.close(); } catch { /* closing */ } }

    /** One synchronous expression, its value back. */
    evaluate(expression) {
        return new Promise((resolve, reject) => {
            if (this.closed) return reject(new PortError('the debug socket closed'));
            const id = this.next++;
            const timer = setTimeout(() => { this.pending.delete(id); reject(new Error('Runtime.evaluate timed out')); }, EVAL_TIMEOUT_MS);
            this.pending.set(id, {
                timer, reject, done: (msg) => {
                    if (msg.error) return reject(new Error(msg.error.message || JSON.stringify(msg.error)));
                    const r = msg.result || {};
                    if (r.exceptionDetails) return reject(new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text || 'exception'));
                    resolve(r.result ? r.result.value : undefined);
                },
            });
            this.ws.send(JSON.stringify({ id, method: 'Runtime.evaluate', params: { expression, returnByValue: true } }));
        });
    }

    /** Parks the expression's settled value on a window slot and polls it. The value comes back as a string (JSON for non-strings). */
    async awaitExpression(expression, timeoutMs = 60000) {
        const slot = `__bc${Date.now()}${Math.floor(Math.random() * 1e6)}`;
        await this.evaluate(`(() => { window.${slot} = { done: false }; Promise.resolve().then(() => (${expression})).then(` +
            `v => { window.${slot} = { done: true, v: typeof v === 'string' ? v : JSON.stringify(v) }; }, ` +
            `e => { window.${slot} = { done: true, err: String(e && e.stack || e) }; }); return 1; })()`);
        const t0 = Date.now();
        for (let i = 0; Date.now() - t0 < timeoutMs; i++) {
            await sleep(POLL_MS[i] ?? POLL_REST_MS);
            let s;
            // The port does not answer while a load runs: one poll that times out is not the call's end, the timeout is.
            try { s = await this.evaluate(`JSON.stringify(window.${slot} === undefined ? { lost: true } : window.${slot})`); }
            catch (e) { if (/timed out/.test(e.message)) continue; throw e; }
            const st = JSON.parse(s);
            if (st.lost) throw new Error('the page reloaded while waiting (window slot gone)');
            if (st.done) {
                await this.evaluate(`delete window.${slot}`);
                if (st.err) throw new Error(st.err);
                return st.v;
            }
        }
        throw new Error(`no result within ${timeoutMs / 1000} s`);
    }

    /** One bridge op; the reply as the bridge sent it (a JSON string). */
    opText(json, timeoutMs) { return this.awaitExpression(`engine.call("skitest.cmd", ${JSON.stringify(json)})`, timeoutMs); }

    /** One bridge op, the reply parsed. {ok:false} is returned, not thrown. */
    async op(request, timeoutMs) { return JSON.parse(await this.opText(JSON.stringify(request), timeoutMs)); }

    /** One page script (pageExpression: a value, a promise or statements), its value parsed when it is JSON. */
    async js(expression, timeoutMs) {
        const v = await this.awaitExpression(pageExpression(expression), timeoutMs);
        try { return JSON.parse(v); } catch { return v; }
    }

    /** Puts a helper file into the page when it is not there or another version of it is (a changed file reaches a running page, a page
     *  reload gets it back). Returns whether it was injected. */
    async ensure(file) {
        const text = fs.readFileSync(file, 'utf8');
        const key = file.replace(/^.*[\\/]/, '');
        const rev = crypto.createHash('sha1').update(text).digest('hex').slice(0, 10);
        const has = await this.evaluate(`(window.__helperRev || {})[${JSON.stringify(key)}] || ''`);
        if (has === rev) return false;
        await this.evaluate(text + `\n;(window.__helperRev = window.__helperRev || {})[${JSON.stringify(key)}] = ${JSON.stringify(rev)}; 1`);
        return true;
    }
}
