// Reads and writes a prefab's text for scripts that move parts between prefabs (all rights reserved, see LICENSE).
// open: type numbers become names ("@Full.Type"), so a block can go into another file. close: numbers the types and ids again, in the order of
// their first use, as the game needs it. components / setComponents: the component list as a map from the class name to its text.
// require('./prefab-text')(die) gives the functions; die(message) must not return.
'use strict';
const fs = require('fs');

module.exports = (die) => {
  function open(file) {
    const raw = fs.readFileSync(file, 'utf8');
    if (raw.charCodeAt(0) === 0xfeff) die(file + ' has a BOM');
    const names = {};
    for (const m of raw.matchAll(/"\$type": "(\d+)\|([^"]+)"/g)) names[m[1]] = m[2];
    const text = raw.replace(/\r\n/g, '\n').replace(/"\$type": (?:"\d+\|([^"]+)"|(\d+))/g, (m, full, n) => {
      if (!full && !names[n]) die(`${file}: type ${n} is not declared`);
      return `"$type": "@${full || names[n]}"`;
    });
    return { file, text, crlf: raw.includes('\r\n') };
  }
  function close(p) {
    const types = new Map();
    let id = 0;
    const text = p.text.replace(/"\$id": \d+/g, () => `"$id": ${id++}`).replace(/"\$type": "@([^"]+)"/g, (m, name) => {
      if (types.has(name)) return `"$type": ${types.get(name)}`;
      types.set(name, types.size);
      return `"$type": "${types.get(name)}|${name}"`;
    });
    if (/\$iref/.test(text)) die(p.file + ' has inner references, the ids may not be numbered again');
    return p.crlf ? text.replace(/\n/g, '\r\n') : text;
  }
  // the list ends before the field that follows it: m_GeometryAsset in a mesh prefab, m_Meshes in an object prefab
  const HEAD = /("components": \{\n[^\n]*\n[^\n]*\n\s+"\$rlength": )(\d+)(,\n\s+"\$rcontent": \[)\n?([\s\S]*?)\n?(        \]\n    \},\n    "(?:m_GeometryAsset|m_Meshes)")/;
  function components(p) {
    const m = p.text.match(HEAD);
    if (!m) die(p.file + ': no component list');
    const list = m[4].trim() ? m[4].split(/,\n(?=            \{\n)/) : [];
    if (list.length !== Number(m[2])) die(`${p.file}: ${list.length} components, $rlength ${m[2]}`);
    const map = new Map();
    for (const c of list) map.set(c.match(/"\$type": "@Game\.Prefabs\.(\w+), Game"/)[1], c);
    return map;
  }
  const setComponents = (p, map) => { p.text = p.text.replace(HEAD, (_m, a, _n, b, _c, z) => `${a}${map.size}${b}\n${[...map.values()].map((c, i) => c + (i < map.size - 1 ? ',\n' : '\n')).join('')}${z}`); };
  const num = (t, re, what) => { const m = t.match(re); if (!m) die('no ' + what); return Number(m[1]); };
  const bound = (p, side, axis) => num(p.text, new RegExp(`"m_Bounds": \\{[\\s\\S]*?"${side}": \\{[\\s\\S]*?"${axis}": (-?[\\d.eE+-]+)`), 'bounds in ' + p.file);
  return { open, close, components, setComponents, num, bound };
};
