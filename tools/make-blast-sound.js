#!/usr/bin/env node
/*
 * tools/make-blast-sound.js - computes the avalanche clips in mod/SkiResortMod/Sounds. blast.wav, blast-2.wav and blast-3.wav: a dull thump
 * far away in the snow, a soft crack, and the echoes of the slopes around it. rumble.wav: the slide itself, a deep roll with a soft hiss of
 * powder, as a loop without a seam. No recording goes in, and the same script gives the same clips. It prints the level and the spectrum of
 * every clip in the folder, to compare them with the lifts, and the bursts over 3 kHz (breaking glass has many, the rumble must have none).
 *
 * Usage: node tools/make-blast-sound.js [--list] [--rumble=A] [folder]     (--list: only print, write nothing; --rumble: another choice of RUMBLES)
 */
'use strict';
const fs = require('fs');
const path = require('path');

const RATE = 44100;
const PEAK = 0.8;   // the mod brings each one shot to this peak anyway (LiftSoundAsset)

// one row per clip. body: the pitch falls from the first to the second Hz. echoes: seconds after the hit, level, and the pitch above which it is dull
const CLIPS = [
    { name: 'blast', seed: 11, seconds: 2.9, body: [84, 47], crack: 0.16, echoes: [[0.52, 0.30, 330], [1.08, 0.17, 230], [1.83, 0.09, 170]] },
    { name: 'blast-2', seed: 23, seconds: 2.6, body: [76, 43], crack: 0.12, echoes: [[0.68, 0.26, 290], [1.42, 0.13, 190]] },
    { name: 'blast-3', seed: 37, seconds: 3.0, body: [90, 51], crack: 0.14, echoes: [[0.41, 0.24, 350], [0.97, 0.19, 240], [2.02, 0.08, 160]] },
];

// The rumble: longer than the longest slide sounds, so a slide never hears the same piece twice. The parts are bands of noise. level: against
// the others. swell: how much its loudness moves (0 = none), so many times in a second from the first to the second number
const RUMBLES = {
    A: {   // the deepest one: good on large speakers, thin on small ones
        seed: 403, seconds: 14, mean: 0.21, peak: 0.9,
        parts: [
            { hz: [30, 75], level: 1.0, swell: 0.30, times: [0.2, 1.5] },      // the ground
            { hz: [55, 170], level: 0.85, swell: 0.42, times: [1.5, 7] },      // the mass that rolls
            { hz: [150, 480], level: 0.34, swell: 0.35, times: [0.5, 5] },     // blocks of snow: small speakers play this and no 60 Hz
            { hz: [700, 3200], level: 0.075, swell: 0.22, times: [0.15, 1] },  // the powder
        ],
    },
    B: {   // more body for small speakers: masses of snow that tumble, each with its own swells, and a little less of the ground
        seed: 403, seconds: 14, mean: 0.21, peak: 0.9,
        parts: [
            { hz: [30, 75], level: 0.82, swell: 0.30, times: [0.2, 1.5] },
            { hz: [55, 170], level: 0.72, swell: 0.42, times: [1.5, 7] },
            { hz: [170, 420], level: 0.60, swell: 0.42, times: [0.4, 3] },
            { hz: [330, 900], level: 0.30, swell: 0.48, times: [0.3, 3.5] },
            { hz: [700, 3200], level: 0.075, swell: 0.22, times: [0.15, 1] },
        ],
    },
};

/** Numbers from 0 to 1, the same ones for the same seed (mulberry32). */
function randomOf(seed) {
    let a = seed >>> 0;
    return () => {
        a = (a + 0x6D2B79F5) >>> 0;
        let t = Math.imul(a ^ (a >>> 15), 1 | a);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
}

/** A low pass or high pass of the second order over the samples (the common audio filter formulas, Q 0.707). */
function filter(x, kind, hz) {
    const w = 2 * Math.PI * hz / RATE, c = Math.cos(w), alpha = Math.sin(w) / (2 * Math.SQRT1_2), a0 = 1 + alpha;
    const side = kind === 'low' ? (1 - c) / 2 : (1 + c) / 2, b0 = side / a0, b1 = (kind === 'low' ? 1 - c : -(1 + c)) / a0;
    const a1 = -2 * c / a0, a2 = (1 - alpha) / a0, y = new Float64Array(x.length);
    let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
    for (let i = 0; i < x.length; i++) {
        const v = b0 * x[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
        x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = v;
    }
    return y;
}

const noise = (n, random) => Float64Array.from({ length: n }, () => random() * 2 - 1);
const rise = (t, s) => t < s ? 0.5 - 0.5 * Math.cos(Math.PI * t / s) : 1;
const level = x => Math.sqrt(x.reduce((s, v) => s + v * v, 0) / x.length);

const highest = x => x.reduce((m, v) => Math.max(m, Math.abs(v)), 0);

function scaled(x, peak) {
    const top = highest(x);
    return x.map(v => v * peak / top);
}

/** The hit itself, about 0.3 s: the falling tone with a little of its overtones, the air it pushes, and the crack. */
function hit(clip, random) {
    const n = Math.round(0.5 * RATE), [from, to] = clip.body, out = new Float64Array(n);
    const air = scaled(filter(filter(noise(n, random), 'low', 130), 'high', 35), 1);
    const crack = scaled(filter(filter(noise(n, random), 'low', 1100), 'high', 260), 1);
    let turn = 0;
    for (let i = 0; i < n; i++) {
        const t = i / RATE;
        turn += (to + (from - to) * Math.exp(-t / 0.07)) / RATE;
        // the bend adds overtones: a small speaker gives no 50 Hz, and the ear still hears the thump by them
        const tone = Math.tanh(1.9 * Math.sin(2 * Math.PI * turn) + 0.35) * Math.exp(-t / 0.085);
        out[i] = rise(t, 0.007) * (0.72 * tone + 0.45 * air[i] * Math.exp(-t / 0.095)) + clip.crack * rise(t, 0.002) * crack[i] * Math.exp(-t / 0.028);
    }
    return filter(out, 'low', 900);
}

/** An echo is the hit from many places of a slope: some hundred copies spread over a short time, and duller. */
function addEcho(out, dry, [at, gain, dullHz], random) {
    const copies = 160, spreadS = 0.07 + 0.06 * at, wet = new Float64Array(dry.length + Math.ceil(spreadS * 3 * RATE));
    for (let k = 0; k < copies; k++) {
        const late = Math.round(-Math.log(1 - 0.94 * random()) * spreadS * RATE), sign = random() < 0.5 ? -1 : 1;
        for (let i = 0; i < dry.length; i++)
            if (late + i < wet.length)
                wet[late + i] += sign * dry[i];
    }
    const dull = scaled(filter(wet, 'low', dullHz), gain), first = Math.round(at * RATE);
    for (let i = 0; i < dull.length && first + i < out.length; i++)
        out[first + i] += dull[i];
}

function make(clip) {
    const random = randomOf(clip.seed), n = Math.round(clip.seconds * RATE), out = new Float64Array(n), dry = scaled(hit(clip, random), 1);
    out.set(dry);
    for (const echo of clip.echoes)
        addEcho(out, dry, echo, random);
    // the last echoes run together to a low murmur that dies away
    const murmur = scaled(filter(filter(noise(n, random), 'low', 110), 'high', 40), 0.16);
    for (let i = 0; i < n; i++) {
        const t = i / RATE;
        out[i] = (out[i] + murmur[i] * rise(t, 0.4) * Math.exp(-t / 0.9)) * rise(clip.seconds - t, 0.5);
    }
    return scaled(filter(out, 'high', 28), PEAK);
}

/** A filter for a loop: the samples run through it once before, so the end already knows the start. */
function filterLoop(x, kind, hz) {
    const twice = new Float64Array(2 * x.length);
    twice.set(x);
    twice.set(x, x.length);
    return filter(twice, kind, hz).slice(x.length);
}

/** A slow random curve around 0 with the mean size 1 that ends where it starts: waves that fit into the loop a whole number of times. */
function swell(n, seconds, [slow, fast], random) {
    const out = new Float64Array(n), first = Math.max(1, Math.round(slow * seconds)), last = Math.round(fast * seconds);
    for (let k = first; k <= last; k++) {
        const size = 1 / Math.sqrt(k), shift = random();
        for (let i = 0; i < n; i++)
            out[i] += size * Math.cos(2 * Math.PI * (k * i / n + shift));
    }
    const mean = level(out);
    return out.map(v => v / mean);
}

function makeRumble(clip) {
    const random = randomOf(clip.seed), n = Math.round(clip.seconds * RATE), out = new Float64Array(n);
    for (const part of clip.parts) {
        let band = noise(n, random);
        for (const [kind, hz] of [['high', part.hz[0]], ['low', part.hz[1]], ['high', part.hz[0]], ['low', part.hz[1]]])
            band = filterLoop(band, kind, hz);
        const mean = level(band), curve = swell(n, clip.seconds, part.times, random);
        for (let i = 0; i < n; i++)
            out[i] += part.level * band[i] / mean * Math.exp(part.swell * curve[i] - part.swell * part.swell);
    }
    // the bend rounds the few highest peaks, so the whole can be louder
    const mean = level(out), soft = out.map(v => Math.tanh(v / mean / 2.6)), gain = Math.min(clip.mean / level(soft), clip.peak / highest(soft));
    return soft.map(v => v * gain);
}

function wav(samples) {
    const b = Buffer.alloc(44 + samples.length * 2);
    b.write('RIFF', 0); b.writeUInt32LE(b.length - 8, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16);
    b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22); b.writeUInt32LE(RATE, 24); b.writeUInt32LE(RATE * 2, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34);
    b.write('data', 36); b.writeUInt32LE(samples.length * 2, 40);
    samples.forEach((v, i) => b.writeInt16LE(Math.round(Math.max(-1, Math.min(1, v)) * 32767), 44 + i * 2));
    return b;
}

/** Pieces of 5 ms that stand out of the 0.3 s around them by over 4 dB, in the band over 3 kHz: how many a second, and the largest in dB. */
function bursts(x) {
    const high = filter(filter(x, 'high', 3000), 'high', 3000), step = Math.round(0.005 * RATE), parts = [];
    for (let i = 0; i + step <= high.length; i += step)
        parts.push(20 * Math.log10(level(high.subarray(i, i + step)) + 1e-7));
    let count = 0, most = 0, inside = false;
    parts.forEach((v, i) => {
        const near = parts.slice(Math.max(0, i - 30), i + 31).sort((a, b) => a - b), over = v - near[near.length >> 1];
        most = Math.max(most, over);
        count += over > 4 && !inside ? 1 : 0;
        inside = over > (inside ? 2 : 4);
    });
    return `${(count * RATE / x.length).toFixed(1)}/s, ${most.toFixed(1)}`.padStart(12);
}

/** One line: seconds, peak, mean level and loudest 50 ms in dB, the share of the energy in five bands, and the bursts. Mono 16 bit at 44.1 kHz only. */
function describe(file) {
    const b = fs.readFileSync(file), data = b.indexOf('data', 12, 'latin1');
    if (b.readUInt16LE(22) !== 1 || b.readUInt16LE(34) !== 16 || b.readUInt32LE(24) !== RATE)
        return path.basename(file).padEnd(20) + 'another format';
    const x = Float64Array.from({ length: Math.floor((b.length - data - 8) / 2) }, (_, i) => b.readInt16LE(data + 8 + i * 2) / 32768);
    const db = v => (20 * Math.log10(v || 1e-9)).toFixed(1).padStart(6), step = Math.round(0.05 * RATE);
    let loud = 0;
    for (let i = 0; i + step <= x.length; i += step)
        loud = Math.max(loud, level(x.subarray(i, i + step)));
    const energy = y => y.reduce((s, v) => s + v * v, 0), edges = [40, 90, 250, 1000], all = energy(x);
    const steep = (y, hz) => filter(filter(y, 'low', hz), 'low', hz), below = edges.map(hz => energy(steep(x, hz)) / all);
    const share = [...below, 1].map((v, i) => Math.max(0, 100 * (v - (i ? below[i - 1] : 0))).toFixed(0).padStart(4) + ' %');
    return `${path.basename(file).padEnd(20)}${(x.length / RATE).toFixed(2)} s  peak ${db(highest(x))}  mean ${db(level(x))}  loudest ${db(loud)}  ${share.join(' ')}  ${bursts(x)}`;
}

const args = process.argv.slice(2), list = args.includes('--list'), choice = (args.find(a => a.startsWith('--rumble=')) || '--rumble=B').slice(9);
if (!RUMBLES[choice])
    throw new Error(`no rumble "${choice}", only ${Object.keys(RUMBLES).join(', ')}`);
const folder = args.find(a => !a.startsWith('--')) || path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Sounds');
if (!list) {
    for (const clip of CLIPS)
        fs.writeFileSync(path.join(folder, clip.name + '.wav'), wav(make(clip)));
    fs.writeFileSync(path.join(folder, 'rumble.wav'), wav(makeRumble(RUMBLES[choice])));
}
console.log('dB of full scale; energy under 40 Hz, 40-90, 90-250, 250-1000, over 1000 Hz; bursts over 3 kHz a second, and the largest in dB');
for (const f of fs.readdirSync(folder).filter(f => f.endsWith('.wav')).sort())
    console.log(describe(path.join(folder, f)));
