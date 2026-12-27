// Finds lines that the game's UI breaks: an element of ours with text beside other nodes that is no flex row. A browser draws such a
// line in one piece, so the layout check does not see it; the game stacks its parts over the rows below.
// Use: node tools/testbridge/br.mjs js @tools/testbridge/split-lines.js, then js "__split()" on each open hub page. "none" = good.
window.__split = function () {
  const out = new Set();
  for (const e of document.querySelectorAll("div")) {
    if (!/sr-/.test(e.className + (e.parentElement ? e.parentElement.className : ""))) continue;
    const kids = [...e.childNodes].filter((n) => (n.nodeType === 3 ? n.textContent.trim() !== "" : n.nodeType === 1));
    if (kids.length < 2 || !kids.some((n) => n.nodeType === 3)) continue;
    const c = getComputedStyle(e);
    if (!(c.display === "flex" && /^row/.test(c.flexDirection))) out.add(`${e.className.slice(0, 40)} [${c.display} ${c.flexDirection}] ${e.textContent.slice(0, 60)}`);
  }
  return [...out].join("\n") || "none";
};
1;
