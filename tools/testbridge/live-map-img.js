// The live:// spike's UI half (wave 4, TestBridgeSystem.LiveMap.cs). Evaluate in the game UI after `livemap {action: "on"}`:
//   node tools/testbridge/cdp-eval.mjs --page gameui --await --file tools/testbridge/live-map-img.js
// It adds (or reloads) one fixed 520 x 520 rem <img src="live://SkiResortTrailMap"> at the screen's top center, waits up to 3 s for it, and
// returns what Gameface reports. Set window.__liveMapSrc first to try another URL (a "?v=2" suffix after a refill), or
// window.__liveMapRemove = true to take the image away. Dev only: nothing in the mod's bundle refers to this file.
(async () => {
  const id = "sr-live-map-spike";
  let img = document.getElementById(id);
  if (window.__liveMapRemove) {
    window.__liveMapRemove = false;
    if (img) img.remove();
    return { removed: !!img };
  }
  const src = window.__liveMapSrc || "live://SkiResortTrailMap";
  if (!img) {
    img = document.createElement("img");
    img.id = id;
    img.style.position = "fixed";
    img.style.left = "calc(50% - 260rem)";
    img.style.top = "80rem";
    img.style.width = "520rem";
    img.style.height = "520rem";
    img.style.zIndex = "100000";
    img.style.border = "2rem solid rgba(214, 48, 40, 1)";
    document.body.appendChild(img);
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
