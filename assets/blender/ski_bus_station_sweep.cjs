// The swept path of a 12.32 m coach through the Ski Bus Station, street to bay to street, checked against the real parts.
//   node assets/blender/ski_bus_station_sweep.cjs <SkiBusStationA.report.json> <out: sweep.json>
// The report comes from ski_bus_station.py. Exit code 1 when a coach touches a part, needs too much steering or leaves the lot.
//
// Model: the front axle follows the line, the rear axle trails it (tractrix), 5 cm steps, forward only.
// Coach: the vanilla Bus01, 12.32 x 2.55 m without mirrors, wheelbase 5.9 m, overhangs 2.75 m and 3.67 m.
// Plan of this file: x = right to left seen from the street, y = depth from the front lot edge (the street is negative).
'use strict';
const fs = require('fs');
const L = 5.9, FO = 2.75, RO = 3.67, W = 2.55, HEIGHT = 3.36, HALF = 20, DEEP = 40;
const BAY1 = 13.4, PITCH = 7.2, BUS_X = -0.95, STOP = BUS_X - (FO + L + RO) / 2 + FO;
const IN_X = 17.2, OUT_X = 16.3, LANE = -6.5, CENTER = -8.0;
const MOST_STEER = 47, MOST_OVER = 0.6;
// Curve shapes, found by a random search for the largest clearances. One row per bay: in, out.
const SHAPE = [
  [[7.7439, 15.9556, 6.5293, 4.6176, 3.8644, 4.455, 5.0705, 0.628, 3.7061, 6.3043, 1.1153, -3.5344, 3.2792],
    [19.1023, 10.7824, 5.7945, 9.3551, 9.0973, 8.1021, 10.2147, 0.0264, 3.0054, 1.5048, 1.635, 6.8051, 1.6894]],
  [[6.707, 18.4883, 5.4928, 3.4497, 5.2283, 4.0341, 12.1777, 1.7592, 2.903, 3.7011, 5.0952, 3.3563, 1.9109],
    [19.8931, 11.4567, 9.8014, 7.1446, 9.7427, 5.0595, 11.1393, -0.2872, 3.6092, 2.1213, 1.6161, 6.6789, 1.6218]],
  [[6.7867, 21.6435, 5.986, 8.1836, 3.2301, 3.5278, 5.3082, 0.6821, 3.6474, 6.4169, 1.0698, -0.3912, 4.3117],
    [19.4211, 10.7092, 2.6535, 7.412, 9.4788, 3.9895, 10.7298, -0.1215, 3.5276, 3.4512, 1.3498, 6.4315, 2.1029]],
  [[7.3648, 22.384, 7.0719, 6.1339, 10.422, 2.796, 13.0184, 1.0677, 2.7595, 6.1956, 5.9443, 3.1088, 1.0938],
    [18.6394, 9.4169, 8.5202, 5.6682, 9.6206, 3.1586, 11.1719, -0.2347, 3.7033, 4.278, 1.0591, 7.6619, 3.3905]]];

const bez = (a, b, c, d, n) => Array.from({ length: n + 1 }, (_, i) => {
  const t = i / n, u = 1 - t, k = [u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t];
  return [0, 1].map(j => k[0] * a[j] + k[1] * b[j] + k[2] * c[j] + k[3] * d[j]);
});
function inLine(p, yb) {
  const [rx, ry, a, b, r1, h1, mx, my, mt, h2, h3, bx, h4] = p, y0 = LANE + ry, y1 = Math.max(y0, yb - r1);
  const d = [Math.cos(mt), Math.sin(mt)], M = [mx, yb + my];
  return [[IN_X - rx - 16, LANE], ...bez([IN_X - rx, LANE], [IN_X - rx + a, LANE], [IN_X, y0 - b], [IN_X, y0], 50),
    ...(y1 > y0 ? [[IN_X, y1]] : []),
    ...bez([IN_X, y1], [IN_X, y1 + h1], [M[0] - d[0] * h2, M[1] - d[1] * h2], M, 40).slice(1),
    ...bez(M, [M[0] + d[0] * h3, M[1] + d[1] * h3], [bx + h4, yb], [bx, yb], 40).slice(1), [STOP, yb]];
}
function outLine(q, yb) {
  const [rx, ry, a, b, r1, h1, mx, my, mt, h2, h3, bx, h4] = q, y0 = LANE + ry, y1 = Math.max(y0, yb - r1), X = -OUT_X;
  const d = [Math.cos(mt), Math.sin(mt)], M = [-mx, yb + my], B = [-bx, yb];
  return [[STOP, yb], ...bez(B, [B[0] - h4, yb], [M[0] - d[0] * h3, M[1] - d[1] * h3], M, 40),
    ...bez(M, [M[0] + d[0] * h2, M[1] + d[1] * h2], [X, y1 + h1], [X, y1], 40).slice(1), ...(y1 > y0 ? [[X, y0]] : []),
    ...bez([X, y0], [X, y0 - b], [X + rx - a, LANE], [X + rx, LANE], 50).slice(1), [X + rx + 16, LANE]];
}
function drive(P, h0) {
  const F = [P[0]];
  for (let i = 1; i < P.length; i++) {
    let a = F[F.length - 1], d = Math.hypot(P[i][0] - a[0], P[i][1] - a[1]);
    while (d >= 0.05) {
      const t = 0.05 / d;
      a = [a[0] + (P[i][0] - a[0]) * t, a[1] + (P[i][1] - a[1]) * t];
      F.push(a);
      d = Math.hypot(P[i][0] - a[0], P[i][1] - a[1]);
    }
  }
  let r = [F[0][0] - L * Math.cos(h0), F[0][1] - L * Math.sin(h0)], steer = 0;
  const out = F.map((f, i) => {
    const d = Math.hypot(f[0] - r[0], f[1] - r[1]), u = [(f[0] - r[0]) / d, (f[1] - r[1]) / d];
    r = [f[0] - L * u[0], f[1] - L * u[1]];
    if (i) {
      const m = [f[0] - F[i - 1][0], f[1] - F[i - 1][1]];
      steer = Math.max(steer, Math.abs(Math.atan2(u[0] * m[1] - u[1] * m[0], u[0] * m[0] + u[1] * m[1])));
    }
    const n = [-u[1], u[0]], c = (s, w) => [f[0] + u[0] * s + n[0] * w, f[1] + u[1] * s + n[1] * w];
    return { f, r, b: [c(FO, W / 2), c(FO, -W / 2), c(-L - RO, -W / 2), c(-L - RO, W / 2)] };
  });
  return { out, steer: steer * 180 / Math.PI };
}
// convex polygons: distance, negative = overlap (separating axis)
function gap(A, B) {
  let best = -1e9;
  for (const [P, Q] of [[A, B], [B, A]]) {
    const area = P.reduce((s, p, i) => s + p[0] * P[(i + 1) % P.length][1] - P[(i + 1) % P.length][0] * p[1], 0);
    P.forEach((p, i) => {
      const q = P[(i + 1) % P.length], e = [q[0] - p[0], q[1] - p[1]], l = Math.hypot(...e) * Math.sign(area);
      if (Math.abs(l) > 1e-6) best = Math.max(best, Math.min(...Q.map(c => ((c[0] - p[0]) * e[1] - (c[1] - p[1]) * e[0]) / l)));
    });
  }
  return best;
}

const [report, target] = process.argv.slice(2);
const solids = JSON.parse(fs.readFileSync(report, 'utf8')).solids.filter(s => s[1] < HEIGHT)
  .map(s => ({ name: s[0], q: s[3].map(([y, d]) => [-y, d]) }));
let bad = 0;
const WALK_FROM = -8.6, REST = SHAPE.map(([pi], k) => { const r = drive(inLine(pi, BAY1 + PITCH * k), 0).out; return r[r.length - 1]; });
const bays = SHAPE.map(([pi, po], k) => {
  const yb = BAY1 + PITCH * k, res = { yb };
  for (const [way, run] of [['in', drive(inLine(pi, yb), 0)], ['out', drive(outLine(po, yb), Math.PI)]]) {
    const step = run.out.filter((_, i) => i % 4 === 0).concat(run.out[run.out.length - 1]);
    let near = { g: 9 }, own = { g: 9 }, other = 9, side = 9, back = 9, low = 9;
    for (const s of step) {
      for (const p of s.b) {
        low = Math.min(low, p[1]);
        if (p[1] > 0) side = Math.min(side, HALF - Math.abs(p[0]));
        back = Math.min(back, DEEP - p[1]);
      }
      REST.forEach((r, j) => { if (j !== k) other = Math.min(other, gap(s.b, r.b)); });   // coaches that stand in the other bays
      for (const o of solids) {
        const g = gap(s.b, o.q), mine = o.name === (k ? `slab_p${k}` : 'slab_plaza');
        const t = mine ? own : near;
        if (g < t.g) { t.g = g; t.name = o.name; }
      }
    }
    const over = Math.max(0, CENTER - low), ok = own.g > 0.02 && near.g > 0.10 && other > 0.4 && side > 0.3 && back > 0.3 && run.steer < MOST_STEER && over < MOST_OVER;
    if (!ok) bad++;
    console.log(`bay ${k + 1} ${way.padEnd(3)} ${ok ? 'ok  ' : 'FAIL'} own curb ${own.g.toFixed(2)} m, next part ${near.g.toFixed(2)} m (${near.name}), standing coach ${other.toFixed(2)} m, ` +
      `lot side ${side.toFixed(2)} m, back ${back.toFixed(2)} m, steering ${run.steer.toFixed(1)} deg, over the center line ${over.toFixed(2)} m`);
    res[way] = run.out.filter((_, i) => i % 5 === 0);
  }
  return res;
});
REST.forEach((r, k) => console.log(`bay ${k + 1} at rest: bumper to walk ${(Math.min(...r.b.map(p => p[0])) - WALK_FROM).toFixed(2)} m, angle ${(Math.abs(Math.atan2(r.f[1] - r.r[1], r.r[0] - r.f[0])) * 180 / Math.PI).toFixed(2)} deg`));
if (target) fs.writeFileSync(target, JSON.stringify({ L, FO, RO, W, bays }));
console.log(bad ? `FAIL: ${bad} of 8 runs` : 'PASS: 8 of 8 runs, forward only');
process.exit(bad ? 1 : 0);
