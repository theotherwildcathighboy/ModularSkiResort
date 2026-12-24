// The live:// spike's UI half (wave 4, Ski/TestBridgeSystem.LiveMap.cs). Evaluate in the game UI after `livemap {action: "on"}`:
//   node tools/testbridge/cdp-eval.mjs --page gameui --await --file tools/testbridge/live-map-img.js
// It adds (or reloads) one fixed 520 x 520 rem <img src="live://skiresorttrailmap/SkiResortTrailMap"> at the screen's top center, waits up
// to 3 s for it, and returns what Gameface reports. The URL needs a path: Gameface lowercases the host and vanilla reads the image name from
// the path (wave-5 game slot, WAVE5-MERGE 3.7). Gameface rejects calc() with mixed units, so a full-width flex row centers the image. Set window.__liveMapSrc first to try another URL (a "?v=2" suffix after a refill), or
// window.__liveMapRemove = true to take the image away. Dev only: nothing in the mod's bundle refers to this file.
(async () => {
  const id = "sr-live-map-spike";
  const rowId = id + "-row";
  let img = document.getElementById(id);
  if (window.__liveMapRemove) {
    window.__liveMapRemove = false;
    const row = document.getElementById(rowId);
    if (row) row.remove();
    else if (img) img.remove();
    return { removed: !!img };
  }
  const src = window.__liveMapSrc || "live://skiresorttrailmap/SkiResortTrailMap";
  if (!img) {
    const row = document.createElement("div");
    row.id = rowId;
    row.style.position = "fixed";
    row.style.left = "0";
    row.style.top = "80rem";
    row.style.width = "100%";
    row.style.display = "flex";
    row.style.flexDirection = "row";
    row.style.justifyContent = "center";
    row.style.pointerEvents = "none";
    row.style.zIndex = "100000";
    img = document.createElement("img");
    img.id = id;
    img.style.width = "520rem";
    img.style.height = "520rem";
    img.style.border = "2rem solid rgba(214, 48, 40, 1)";
    row.appendChild(img);
    document.body.appendChild(row);
  }
  const done = new Promise((resolve) => {
    const t = setTimeout(() => resolve("timeout"), 3000);
    img.onload = () => { clearTimeout(t); resolve("load"); };
    img.onerror = () => { clearTimeout(t); resolve("error"); };
  });
  img.src = "";
  img.src = src;
  const event = await done;
  return { event, src: img.src, complete: img.complete, naturalWidth: img.naturalWidth, naturalHeight: img.naturalHeight };
})()
