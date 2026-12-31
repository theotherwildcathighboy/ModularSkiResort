// Page helpers for driving the game through tools/testbridge from the gameface MCP. Paste the file into game_eval once per
// UI view (they vanish on a view reload. Check `typeof __st`). game_eval times out at 15 s, so keep one call under about 13 s.
// Facts behind the coordinates: tools/testbridge/ref/calling.md. br.mjs puts this file into the page by itself when it is missing or older.
window.__st=(ops) => engine.call("skitest.cmd", JSON.stringify(ops)).then(() => new Promise(r => { const t0 = Date.now(); const poll = () => engine.call("skitest.cmd", JSON.stringify({ op: "seqStatus" })).then(s => { const j = JSON.parse(s); if (j.done || Date.now() - t0 > 13000) r(s); else setTimeout(poll, 100); }); poll(); }));
window.__cmd=(o) => engine.call("skitest.cmd", JSON.stringify(o));

// r48 trigger guard. A trigger call to the mod with a missing or wrong-typed argument kills the game (r45: focusLift with one of its two
// Entity arguments, UI.log "V8 fatal error: Empty MaybeLocal"): the mod's TriggerBinding reads each argument in native code, where no
// C# try / catch reaches. The guard wraps engine.trigger in this page: a call to a trigger in the table with the wrong count or a value
// that does not fit its type throws here and never reaches the game. Vanilla triggers pass unchecked; an unlisted skiResort trigger passes
// and counts in __trigGuard.unknown (no binding reads it, so it cannot crash). A value binding's
// subscribe / unsubscribe passes without a warning and counts in __trigGuard.bindings. __trigGuard: armed, refused, unknown, bindings, last.
// The table comes from the C# registrations: node tools/testbridge/trigger-table.mjs --write after a trigger change (--check in CI).
// BEGIN TRIGGER TABLE (generated: node tools/testbridge/trigger-table.mjs --write; --check in CI and preflight TRIGGERS)
window.__TRIG_TABLE = {
  "skiResort.addAreaGuns": ["Entity"],
  "skiResort.armMergeOverlay": ["bool"],
  "skiResort.avalancheMorning": ["Entity","int"],
  "skiResort.busRoute": ["Entity","Entity"],
  "skiResort.busUnits": ["Entity","bool"],
  "skiResort.closeRecordNews": ["Entity","int"],
  "skiResort.convertCard": ["bool"],
  "skiResort.convertKeep": [],
  "skiResort.convertRun": [],
  "skiResort.convertUndo": [],
  "skiResort.deleteCatTrack": ["Entity"],
  "skiResort.deleteLift": ["Entity","Entity"],
  "skiResort.deleteTrail": ["Entity"],
  "skiResort.dumpHub": [],
  "skiResort.editLift": ["Entity","Entity"],
  "skiResort.editParkFeatures": ["Entity"],
  "skiResort.editTrail": ["Entity"],
  "skiResort.focusBuilding": ["Entity"],
  "skiResort.focusLift": ["Entity","Entity"],
  "skiResort.focusRun": ["Entity"],
  "skiResort.followSkier": ["Entity"],
  "skiResort.gladeSetLevel": ["int"],
  "skiResort.gladeSetTreeLine": ["bool"],
  "skiResort.gladeToggle": [],
  "skiResort.hideHint": ["Entity","string","int"],
  "skiResort.hoverRun": ["Entity"],
  "skiResort.joinLooseEnd": ["Entity"],
  "skiResort.launch": ["string"],
  "skiResort.liftLineToggle": [],
  "skiResort.liftMidStation": ["string"],
  "skiResort.makeLodge": ["Entity"],
  "skiResort.newsSeen": [],
  "skiResort.openLift": ["Entity","Entity"],
  "skiResort.openTrail": ["Entity"],
  "skiResort.operationsNoticeClose": [],
  "skiResort.operationsUnits": ["Entity","bool"],
  "skiResort.parkAutoLine": ["Entity"],
  "skiResort.parkClear": ["Entity"],
  "skiResort.placeSign": ["string"],
  "skiResort.quickLiftsAct": ["string","int"],
  "skiResort.quickRunsSet": ["string","int"],
  "skiResort.quickRunsToggle": [],
  "skiResort.rename": ["Entity","string"],
  "skiResort.ridersOpen": ["Entity"],
  "skiResort.selectResort": ["Entity"],
  "skiResort.selectRider": ["Entity"],
  "skiResort.selectSkier": ["Entity"],
  "skiResort.setAreaLesson": ["Entity","int"],
  "skiResort.setAreaPassEarly": ["Entity","int"],
  "skiResort.setAreaPassMonths": ["Entity","int"],
  "skiResort.setAreaPassRise": ["Entity","int"],
  "skiResort.setAreaSeason": ["Entity","int"],
  "skiResort.setAreaTicket": ["Entity","int"],
  "skiResort.setAreaUseDefault": ["Entity","int"],
  "skiResort.setDrawRun": ["string","int"],
  "skiResort.setHubOpen": ["bool"],
  "skiResort.setLiftClosed": ["Entity","bool"],
  "skiResort.setLiftSummer": ["Entity","bool"],
  "skiResort.setPassPrice": ["int"],
  "skiResort.setPisteMap": ["bool"],
  "skiResort.setRunGroomed": ["Entity","bool"],
  "skiResort.setRunGunSpacing": ["Entity","int"],
  "skiResort.setRunLightSpacing": ["Entity","int"],
  "skiResort.setSlopeOverlay": ["bool"],
  "skiResort.setTicketPrice": ["int"],
  "skiResort.setTrailClosed": ["Entity","bool"],
  "skiResort.setTrailGround": ["Entity","int"],
  "skiResort.setTrailGuns": ["Entity","bool"],
  "skiResort.setTrailLights": ["Entity","bool"],
  "skiResort.setTrailPark": ["Entity","bool"],
  "skiResort.setTrailSigns": ["Entity","bool"],
  "skiResort.showHint": ["Entity","string"],
  "skiResort.snowLoad": ["Entity","int"],
  "skiResort.snowOrderMove": ["Entity","int"],
  "skiResort.stopLodge": ["Entity"],
  "skiResort.syncCard": ["Entity","bool"],
  "skiResort.syncInclude": ["Entity","bool"],
  "skiResort.syncKeep": ["Entity"],
  "skiResort.syncRun": ["Entity"],
  "skiResort.toggleHub": [],
  "skiResort.trailMapArea": ["int"],
  "skiResort.trailMapAreaLift": ["Entity","int"],
  "skiResort.trailMapAreaName": ["int","string"],
  "skiResort.trailMapAreaPoster": ["int","bool"],
  "skiResort.trailMapAreaReset": [],
  "skiResort.trailMapAreaTurn": ["int","bool"],
  "skiResort.trailMapExport": ["int","bool"],
  "skiResort.trailMapOpen": ["bool"],
  "skiResort.trailMapPanoFailed": [],
  "skiResort.trailMapReliefFailed": [],
  "skiResort.trailMapStyle": ["int"],
  "skiResort.trailMapView": ["int"],
  "skiResort.uiError": ["string"],
  "skiResort.uiHello": ["int","string"],
  "skiResort.uiLayout": ["string"],
  "skiResort.undoTrail": ["Entity"],
  "skiResortDev.planLifts": ["string"],
  "skiResortDev.probePlaceStation": ["string"],
  "skiResortDev.quickRuns": ["string"],
  "skiResortDev.trail": ["string"],
};
// END TRIGGER TABLE
// BEGIN TRIGGER GUARD
window.__trigCheck=(name, args) => {
  const types = (window.__TRIG_TABLE || {})[name];
  if (!types) return null;
  if (args.length !== types.length) return "trigger " + name + " takes " + types.length + " argument(s) (" + types.join(", ") + "), got " + args.length + ": refused, a short or long trigger call can kill the game (r45)";
  for (let i = 0; i < types.length; i++) {
    const t = types[i], v = args[i];
    let ok;
    switch (t) {
      case "Entity": ok = v !== null && typeof v === "object" && Number.isInteger(v.index) && Number.isInteger(v.version); break;
      case "int": case "uint": case "long": case "ulong": case "short": case "byte": ok = Number.isInteger(v); break;
      case "float": case "double": ok = typeof v === "number" && isFinite(v); break;
      case "bool": ok = typeof v === "boolean"; break;
      case "string": ok = typeof v === "string"; break;
      default: ok = v !== null && v !== undefined;
    }
    if (!ok) return "trigger " + name + " argument " + (i + 1) + " must be " + (t === "Entity" ? "an Entity {index, version}" : "a " + t) + ", got " + (v === null ? "null" : Array.isArray(v) ? "an array" : typeof v) + ": refused";
  }
  return null;
};
(() => {
  window.__trigGuard = window.__trigGuard || { armed: false, refused: 0, unknown: 0, bindings: 0, last: null };
  if (typeof engine === "undefined" || !engine || typeof engine.trigger !== "function") return;
  if (engine.trigger.__guard) { window.__trigGuard.armed = true; return; }
  const raw = engine.trigger;
  const guard = function (name, ...args) {
    const err = window.__trigCheck(name, args);
    if (err) { window.__trigGuard.refused++; window.__trigGuard.last = err; console.error("[trigger guard] " + err); throw new Error(err); }
    if (typeof name === "string" && /^skiResort(Dev)?\./.test(name) && !((window.__TRIG_TABLE || {})[name])) {
      // r58: "<group>.<binding>.subscribe" / ".unsubscribe" are the game's own value-binding calls (index.js bindValue / bindMap), not
      // mod triggers: they pass without a warning and count in __trigGuard.bindings. A listed name is still checked above.
      if (/^skiResort(Dev)?\.[^.]+\.(subscribe|unsubscribe)$/.test(name)) window.__trigGuard.bindings = (window.__trigGuard.bindings || 0) + 1;
      else { window.__trigGuard.unknown++; console.warn("[trigger guard] not in the table: " + name); }
    }
    return raw.apply(engine, [name, ...args]);
  };
  guard.__guard = true;
  engine.__rawTrigger = raw;
  try { engine.trigger = guard; } catch (e) { /* a read-only engine.trigger: __trig still checks */ }
  window.__trigGuard.armed = engine.trigger === guard;
})();
window.__trig=(name, ...args) => { const err = window.__trigCheck(name, args); if (err) { window.__trigGuard.refused++; window.__trigGuard.last = err; throw new Error(err); } return (engine.__rawTrigger || engine.trigger).apply(engine, [name, ...args]); };
// END TRIGGER GUARD

// r48 deny-name check before a photo (ref/filming.md "Names in a photo"). __riderNames(): the rider names the hub's Lifts view shows.
// __denyCheck(extra = []): sends them and every visible text leaf of the page to the bridge's denyNames op, which compares each word with
// the local deny list (%LOCALAPPDATA%\SkiTestBridge\deny-names.txt, untracked) plus `extra`. The reply: pass, riders, flaggedRiders,
// flaggedTexts, denyWords, why. No deny list and no extra: pass is false. Shoot only on pass: true.
window.__riderNames=() => [...document.querySelectorAll('[class*="sr-riderSlot_"]')].map(s => { const n = s.querySelector('[class*="sr-rowName_"]'); return n ? (n.textContent || "").trim() : ""; }).filter(Boolean);
window.__denyCheck=async (extra = []) => {
  const texts = new Set();
  document.querySelectorAll("*").forEach(e => { if (e.children.length === 0) { const t = (e.textContent || "").trim(); if (t && e.getBoundingClientRect().width > 0) texts.add(t.slice(0, 200)); } });
  return JSON.parse(await __cmd({ op: "denyNames", names: __riderNames(), texts: [...texts].slice(0, 4000), extra }));
};
window.__find=(t) => { const out=[]; document.querySelectorAll('*').forEach(e => { if (e.children.length===0 && e.textContent.trim()===t) { const r=e.getBoundingClientRect(); out.push([Math.round(r.left+r.width/2),Math.round(r.top+r.height/2)]); } }); return out; };
window.__all=(minx=0,miny=0)=>{const leaf=[]; document.querySelectorAll('*').forEach(e=>{ if(e.children.length===0){const t=e.textContent.trim(); if(t){const r=e.getBoundingClientRect(); if(r.width>0&&r.left>=minx&&r.top>=miny) leaf.push(t.slice(0,90)+'@'+Math.round(r.left+r.width/2)+','+Math.round(r.top+r.height/2));}}}); return leaf.join(' | ');};
window.__tips=()=>{const leaf=[]; document.querySelectorAll('*').forEach(e=>{ if(e.children.length===0){const t=e.textContent.trim(); if(t){const r=e.getBoundingClientRect(); if(r.width>0&&r.left<2800&&r.top<2050&&r.top>90) leaf.push(t.slice(0,200));}}}); return leaf.join(' | ');};
window.__clk=(x,y,extra=[])=>__st({op:"seq",steps:[{op:"move",x,y},{op:"click",after:20,allowUI:true},...extra]});
// Build strip only (tabs, picker chips, tiles: inside the hub footer div[class*="buildFooter"]). Because of this, a lift or run named or typed
// "Tram" in the hub lists never wins over the chip. Same signature. It returns undefined when the strip does not show the label.
// Helpers that click by label return "nf <label>" when the label is not on screen. They do not throw on undefined.
window.__inBuild=(e)=>{for(let p=e;p;p=p.parentElement){const c=(p.getAttribute&&p.getAttribute("class"))||""; if(c.indexOf("buildFooter")>=0) return true;} return false;};
window.__tile=(t,minY=1000)=>{const out=[]; document.querySelectorAll("*").forEach(e=>{ if(e.children.length===0&&e.textContent.trim()===t&&__inBuild(e)){const r=e.getBoundingClientRect(); const c=[Math.round(r.left+r.width/2),Math.round(r.top+r.height/2)]; if(r.width>0&&c[1]>minY) out.push(c);} }); return out[0];};
window.__findBuild=(t)=>{const out=[]; document.querySelectorAll("*").forEach(e=>{ if(e.children.length===0&&e.textContent.trim()===t&&__inBuild(e)){const r=e.getBoundingClientRect(); if(r.width>0) out.push([Math.round(r.left+r.width/2),Math.round(r.top+r.height/2)]);} }); return out;};
window.__dlg=()=>{const t=[...document.querySelectorAll('*')].filter(e=>e.children.length===0&&e.textContent.trim()&&e.getBoundingClientRect().width>0).map(e=>{const r=e.getBoundingClientRect(); return [e.textContent.trim(),r.left,r.top];}).filter(x=>x[1]>1000&&x[1]<2800&&x[2]>500&&x[2]<1700).map(x=>x[0].slice(0,220)); return t.join(" | ");};
window.__hub=()=>__all(2800,100).split(" | ").filter(x=>/@\d+,(1[0-9]{2}|2[0-9]{2}|3[0-9]{2}|4[0-9]{2})$/.test(x)&&!/Fixed-grip@|Detachable@|Tram@|Chairs stopped|Section missing|Unfinished@|No power@3631|Closed@3648|Running@3638,489/.test(x)).map(x=>x.split("@")[0]).join(" | ");
window.__bar=()=>__all(0,2060).split(" | ").map(x=>x.split("@")[0]).filter(x=>/^[A-Z][a-z]+ \d{4}$|^-?\d+°C$|^(Spring|Summer|Autumn|Winter)$/.test(x)).join(" ");
window.__relBtn=()=>{let f=null; document.querySelectorAll('img').forEach(i=>{if(/Relocate\.svg/.test(i.getAttribute('src')||"")){const r=i.getBoundingClientRect(); if(r.width>0) f=[Math.round(r.left+r.width/2),Math.round(r.top+r.height/2)];}}); return f;};
window.__scrollTo=async(el)=>{let p=el.parentElement; while(p&&!(p.scrollHeight>p.clientHeight+20)) p=p.parentElement; if(!p) return "noscroll"; const r=el.getBoundingClientRect(), pr=p.getBoundingClientRect(); p.scrollTop+=r.top-pr.top-400; await new Promise(res=>setTimeout(res,200)); return "st "+p.scrollTop;};

// World reads.
window.__bld=()=>__cmd({op:"dump",all:["Game.Buildings.Building","Game.Objects.Transform"],none:["Game.Common.Deleted","Game.Tools.Temp"],show:["Game.Objects.Transform"],limit:20000}).then(s=>JSON.parse(s).rows.filter(r=>/^Ski/.test(r.prefab)).map(r=>({id:r.entity,p:r.prefab,x:+r.Transform.m_Position.x.toFixed(1),y:+r.Transform.m_Position.y.toFixed(1),z:+r.Transform.m_Position.z.toFixed(1),qy:r.Transform.m_Rotation.value.y,qw:r.Transform.m_Rotation.value.w})));
window.__nodes=()=>__cmd({op:"dump",all:["Game.Net.Node"],none:["Game.Common.Deleted","Game.Tools.Temp"],show:["Game.Net.Node"],limit:9000}).then(s=>JSON.parse(s).rows.filter(r=>/^Ski/.test(r.prefab)).map(r=>({id:r.entity,p:r.prefab,x:+r.Node.m_Position.x.toFixed(1),y:+r.Node.m_Position.y.toFixed(1),z:+r.Node.m_Position.z.toFixed(1)})));
window.__subs=async(id)=>{const c=JSON.parse(await __cmd({op:"entity",id,only:["Game.Net.SubNet"]})).components["Game.Net.SubNet"].elements; const out=[]; for(const e of c){const r=JSON.parse(await __cmd({op:"entity",id:e.m_SubNet,only:["Game.Net.Node","Game.Net.Curve","Game.Net.Edge"]})); const k=r.components; const cu=k["Game.Net.Curve"]; const no=k["Game.Net.Node"]; out.push(r.prefab+" "+e.m_SubNet+" "+(cu&&cu.m_Bezier?[cu.m_Bezier.a,cu.m_Bezier.d].map(p=>[p.x,p.y,p.z].map(v=>Math.round(v*10)/10)).join(">"):"")+(no&&no.m_Position?" node "+[no.m_Position.x,no.m_Position.y,no.m_Position.z].map(v=>Math.round(v*10)/10):""));} return out.join("\n");};
window.__runs=async()=>JSON.parse(await __cmd({op:"dump",all:["Game.Areas.Area"],none:["Game.Common.Deleted","Game.Tools.Temp"],limit:20000})).rows.filter(r=>/^SkiRun/.test(r.prefab)).map(r=>r.entity+" "+r.prefab);

// The hub. The helpers find tiles by label. Draw run polygons slightly off square (ref/calling.md: right-angle snap).
window.__run=async(tile,pts,after=20)=>{const r0=__tile("Runs",1000); if(r0) await __clk(r0[0],r0[1]); const p=__tile(tile); if(!p) return "nf "+tile; await __clk(p[0],p[1]); const steps=[]; for(const [x,z] of pts){steps.push({op:"move",wx:x,wz:z,frames:3},{op:"wait",frames:8},{op:"click",after:8});} steps.push({op:"move",wx:pts[0][0],wz:pts[0][1],frames:3},{op:"wait",frames:15}); const r=JSON.parse(await __st({op:"seq",steps})); const tip=__tips().split(" | ").filter(t=>!/Anarchy|Snapping|Megalopolis/.test(t)).join(" | "); const r2=JSON.parse(await __st({op:"seq",steps:[{op:"click",after:after},{op:"key",keys:"esc",after:12}]})); return (r.error||r2.error||"ok")+" :: "+tip+" tool "+JSON.parse(await __cmd({op:"hover"})).tool;};
window.__liftTile=(type,tile)=>async()=>{const t=__tile("Lifts",1000); if(t) await __clk(t[0],t[1]); const a=__tile(type); if(!a) return "nf "+type; await __clk(a[0],a[1]); const b=__tile(tile); if(!b) return "nf "+tile; await __clk(b[0],b[1]);};
// Places an object at a wanted yaw (degrees): the tool remembers the last rotation, right drag turns it 0.72 degrees per pixel.
window.__placeYaw=async(openTile,x,z,want)=>{ await openTile(); await __st({op:"seq",steps:[{op:"move",wx:x,wz:z,frames:3},{op:"wait",frames:15}]}); const hv=JSON.parse(await __cmd({op:"hover"})); if(hv.mouseOverUI) return "UI at target "+hv.cursor; const prefab=hv.prefab; const d=JSON.parse(await __cmd({op:"dump",all:["Game.Objects.Transform","Game.Tools.Temp"],show:["Game.Objects.Transform"],limit:50})); const row=d.rows.find(r=>r.prefab===prefab); let px=0,cur=null; if(row){const q=row.Transform.m_Rotation.value; cur=2*Math.atan2(q.y,q.w)*180/Math.PI; let dl=want-cur; while(dl>180)dl-=360; while(dl<-180)dl+=360; px=Math.round(dl/0.72);} const [cx,cy]=hv.cursor; const steps=[]; if(Math.abs(px)>0){steps.push({op:"down",button:"right"},{op:"move",x:cx+px,y:cy,frames:8},{op:"up",button:"right"},{op:"move",wx:x,wz:z,frames:3},{op:"wait",frames:10});} steps.push({op:"hover"},{op:"click",after:12},{op:"key",keys:"esc",after:10}); const r=JSON.parse(await __st({op:"seq",steps})); return prefab+" cur "+(cur===null?"?":cur.toFixed(1))+" px "+px+" "+(r.error||"ok");};
window.__line=async(type,a,b,enter=true)=>{const nf=await (__liftTile(type,"Lift line"))(); if(nf) return nf; const r=JSON.parse(await __st({op:"seq",steps:[{op:"move",wx:a[0],wy:a[1],wz:a[2]},{op:"wait",frames:12},{op:"click",after:12},{op:"move",wx:b[0],wy:b[1],wz:b[2],frames:4},{op:"wait",frames:12},{op:"hover"},{op:"click",after:40}]})); const tip=__tips().split(" | ").slice(1).join(" | "); if(r.error) return r.error+" :: "+tip; if(!enter) return tip; const r2=JSON.parse(await __st({op:"seq",steps:[{op:"key",keys:"enter",after:30},{op:"sim",speed:1},{op:"wait",frames:120},{op:"sim",speed:0},{op:"key",keys:"esc",after:12},{op:"errors"}]})); return (r2.error||"built")+" :: "+tip;};
window.__placeB=async(name,x,z,idx=0)=>{const b=__tile("Buildings"); if(b) await __clk(b[0],b[1]); const ps=__findBuild(name).filter(p=>p[1]>1000); const p=ps[idx]; if(!p) return "nf "+name; await __clk(p[0],p[1]); const r=JSON.parse(await __st({op:"seq",steps:[{op:"move",wx:x,wz:z,frames:2},{op:"wait",frames:15},{op:"hover"}]})); if(r.error) return name+" "+r.error; const h=r.results[0].hover; const tip=__tips().split(" | ").slice(-3).join(" | "); if(h.mouseOverUI) return name+" UI"; const r2=JSON.parse(await __st({op:"seq",steps:[{op:"click",after:12},{op:"key",keys:"esc",after:10}]})); return name+" "+h.prefab+" "+(r2.error||"ok")+" :: "+tip;};
// Select the building first (a click on it). The Relocate button moves with the panel's height.
window.__relocate=async(x,z)=>{const b=__relBtn(); if(!b) return "no Relocate button"; const r=JSON.parse(await __st({op:"seq",steps:[{op:"move",x:b[0],y:b[1]},{op:"click",after:20,allowUI:true},{op:"move",wx:x,wz:z,frames:3},{op:"wait",frames:15},{op:"hover"},{op:"click",after:20},{op:"key",keys:"esc",after:12}]})); return r.error||JSON.stringify(r.results.map(x=>x.hover&&[x.hover.tool,x.hover.prefab,x.hover.mouseOverUI]));};

// The pause menu. Save names without a dash (the key op knows letters, digits and named keys).
window.__save=async(name)=>{await __st({op:"seq",steps:[{op:"key",keys:"esc",after:25}]}); let s=__find("Save Game"); if(!s.length) return "no pause"; await __clk(s[0][0],s[0][1],[{op:"wait",frames:25}]); const ns=__find("New Save"); if(ns.length) await __clk(ns[0][0],ns[0][1]); return __saveFromPanel(name);};
window.__saveFromPanel=async(name)=>{const tg=JSON.parse(await __cmd({op:"saveTarget",name:"Local"})); try{return await __saveLocal(name);} finally{await __cmd({op:"saveTarget",name:tg.previous});}};
window.__saveLocal=async(name)=>{const inp=[...document.querySelectorAll('input')].filter(e=>{const r=e.getBoundingClientRect();return r.top<2050&&r.top>100})[0]; const r=inp.getBoundingClientRect(); const steps=[{op:"move",x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2)},{op:"click",after:8,allowUI:true},{op:"key",keys:"ctrl+a",after:4}]; for(const c of name) steps.push({op:"key",keys:c,after:2}); steps.push({op:"wait",frames:10}); await __st({op:"seq",steps}); if(inp.value!==name) return "name mismatch "+inp.value; const sv=__find("Save").filter(p=>p[0]>2500); await __clk(sv[0][0],sv[0][1],[{op:"wait",frames:90}]); const rs=__find("Resume Game"); if(rs.length) await __clk(rs[0][0],rs[0][1]); return "saved "+name+" resume "+rs.length;};
window.__load=async(name)=>{for(let i=0;i<4&&!__find("Load Game").length;i++){await __st({op:"seq",steps:[{op:"key",keys:"esc",after:30}]}); await new Promise(r=>setTimeout(r,300));} const l=__find("Load Game"); if(!l.length) return "nf Load Game"; await __clk(l[0][0],l[0][1],[{op:"wait",frames:40}]); await new Promise(r=>setTimeout(r,500)); const el=[...document.querySelectorAll('*')].find(e=>e.children.length===0&&e.textContent.trim()===name); if(!el) return "no save "+name; await __scrollTo(el); const q=el.getBoundingClientRect(); if(q.top<100||q.bottom>2050) return "save off screen "+name; await __clk(Math.round(q.left+q.width/2),Math.round(q.top+q.height/2),[{op:"wait",frames:20}]); await new Promise(r=>setTimeout(r,500)); const b=__find("Load Game").filter(p=>p[0]>2000); if(!b.length) return "nf Load Game (dialog)"; try{await __cmd({op:"loadcheck",action:"loadMark"});}catch(e){} await __clk(b[0][0],b[0][1],[{op:"wait",frames:30}]); await new Promise(r=>setTimeout(r,1800)); const y=__find("Yes"); if(y.length) await __clk(y[0][0],y[0][1]); return "loading "+name+" yes "+y.length;};
window.__optOpen=async()=>{for(let i=0;i<4&&!__find("Options").length;i++){await __st({op:"seq",steps:[{op:"key",keys:"esc",after:30}]}); await new Promise(r=>setTimeout(r,300));} let s=__find("Options"); if(!s.length) throw new Error("no pause menu"); await __clk(s[0][0],s[0][1],[{op:"wait",frames:25}]); await new Promise(r=>setTimeout(r,400)); const m=__find("Modular Ski Resort").filter(p=>p[0]<800)[0]; if(!m) return "nf Modular Ski Resort"; await __clk(m[0],m[1],[{op:"wait",frames:25}]); await new Promise(r=>setTimeout(r,300));};
window.__optClose=async()=>{await __st({op:"seq",steps:[{op:"key",keys:"esc",after:20}]}); const rs=__find("Resume Game"); if(rs.length) await __clk(rs[0][0],rs[0][1]); await new Promise(r=>setTimeout(r,150));};
window.__optToggle=async(t)=>{const el=[...document.querySelectorAll('*')].find(e=>e.children.length===0&&e.textContent.trim()===t&&e.getBoundingClientRect().left<2700); if(!el) return "nf "+t; await __scrollTo(el); const r=el.getBoundingClientRect(); await __clk(Math.round(r.left+r.width/2),Math.round(r.top+r.height/2),[{op:"wait",frames:10}]); return "toggled "+t;};

// Pictures. __aim puts a world point at a client pixel (the camera pivot lands off center at low tilt). It can return "noconv" near terrain, and the shot is often still fine.
// Moving vehicles: aim at InterpolatedTransform (__it), not Transform, which runs ahead of what is drawn. Pause with {op:"sim",speed:0} first. Daylight: add=Math.round(((0.52-t.normalizedTime+1)%1)*1440), {op:"time",minutes:add}, then run the sim briefly.
window.__aim=async(x,y,z,zoom,tilt,yaw,tx=1920,ty=1080)=>{const prj=async(a,b,c)=>JSON.parse(await __cmd({op:"project",wx:a,wy:b,wz:c})).client; let px=x,pz=z; const rad=yaw*Math.PI/180; const fx=Math.sin(rad),fz=Math.cos(rad),rx=Math.cos(rad),rz=-Math.sin(rad); for(let i=0;i<6;i++){ await __st({op:"seq",steps:[{op:"camera",wx:px,wy:y,wz:pz,zoom,tilt,yaw},{op:"wait",frames:45}]}); const a=await prj(x,y,z); const b=await prj(x+rx,y,z+rz); const d=await prj(x+fx,y,z+fz); const ex=tx-a[0],ey=ty-a[1]; if(Math.abs(ex)<50&&Math.abs(ey)<50) return a; const m=[b[0]-a[0],d[0]-a[0],b[1]-a[1],d[1]-a[1]]; const det=m[0]*m[3]-m[1]*m[2]; const ur=(ex*m[3]-m[1]*ey)/det, uf=(m[0]*ey-m[2]*ex)/det; px-=ur*rx+uf*fx; pz-=ur*rz+uf*fz;} return "noconv";};
window.__it=async(e)=>{const k=JSON.parse(await __cmd({op:"entity",id:e,only:["Game.Rendering.InterpolatedTransform"]})).components["Game.Rendering.InterpolatedTransform"]; return {p:k.m_Position,q:k.m_Rotation.value};};
window.__coach=async()=>{const d=JSON.parse(await __cmd({op:"dump",all:["Game.Vehicles.PublicTransport","Game.Common.Owner"],show:["Game.Vehicles.Odometer"],limit:600})); return d.rows.filter(r=>r.prefab==="SkiCoachBus").map(r=>({e:r.entity,odo:r.Odometer?Math.round(r.Odometer.m_Distance):null}));};
window.__shot=async(name,yaw,zoom=24,tilt=22)=>{const c=(await __coach())[0]; const t=await __it(c.e); const a=await __aim(t.p.x,t.p.y+1.5,t.p.z,zoom,tilt,yaw); await __cmd({op:"photo",name}); return {p:t.p,a,odo:c.odo};};

// The Editor's file browser (ref/release.md, "Editor import").
window.__rows=()=>__all(2900,250).split(" | ").filter(x=>{const y=+x.split(",").pop(); return y<1880}).map(x=>x.split("@")[0]);
window.__enter=async(n)=>{const f=__find(n).filter(p=>p[0]>2920&&p[1]>250&&p[1]<1880)[0]; if(!f) return false; await __clk(f[0],f[1],[{op:"wait",frames:15}]); await new Promise(r=>setTimeout(r,350)); return true;};

// Round 624: the inline-text probe of round 622 (field/2026-11-09/icons2-pass B) as one call. Hover the row first (a real `move`), then
// `await __probeTip()` while the tooltip shows. It reads the open hub tooltip (the visible element that holds a [class*="sr-tipLines"]),
// watches it for `ms` (MutationObserver: subtree, childList, characterData, attributes) and returns one object:
//   text      the body text, U+00A0 shown as "⍽", an icon as "[file]"     leadHits  text runs after an inline element that start with U+0020
//   glued     a word touching an inline element with no space ("andone", "one[green]")
//   lines     per drawn line of each cohinline paragraph: its top (px) and what starts it at the paragraph's left edge: "[icon]", a glue
//             run's text, or "text" (Gameface has no createRange: text-led lines are seen only as a line whose left edge no element holds)
//   unitSplits  a number and its unit with an ASCII space between them ("600 m"; hubRules UNIT_WORDS)
//   keyRows   each icon key row: scrollWidth / clientWidth (over > 1 px = it passes the balloon), its text
//   inViewport, fontPx (body and key), mutations, ok (no leadHits, no glued, no unitSplits, no key row over, inside, 0 mutations)
window.__probeTip=async(ms=2000)=>{
  const vis=(e)=>{const r=e.getBoundingClientRect(); return r.width>0&&r.height>0;};
  const bodies=[...document.querySelectorAll('[class*="sr-tipLines"]')].filter(vis);
  if(!bodies.length) return {ok:false,error:"no hub tooltip open"};
  let root=bodies[0]; while(root.parentElement&&root.parentElement!==document.body&&!/balloon|tooltip/i.test(root.getAttribute("class")||"")) root=root.parentElement;
  const NB=String.fromCharCode(160), show=(s)=>s.split(NB).join("⍽");
  const name=(img)=>"["+((img.getAttribute("src")||"").split("/").pop().replace(/\.svg.*$/i,""))+"]";
  const textOf=(n)=>{let s=""; const w=(x)=>{for(const c of x.childNodes){ if(c.nodeType===3) s+=c.nodeValue; else if(c.nodeType===1){ if(c.tagName==="IMG") s+=name(c); else w(c);} }}; w(n); return s;};
  const units=["km²","km","cm","m²","m/s","m","ha","%","ft","mi","in","°C","°F","°"];
  const unitRe=new RegExp("\\d[ ]+(?:"+units.map(u=>u.replace(/[/\\^$*+?.()|[\]{}]/g,"\\$&")).join("|")+")(?![A-Za-z0-9²])");
  const out={text:show(textOf(root)).replace(/\s+/g," ").trim(),leadHits:[],glued:[],lines:[],unitSplits:[],keyRows:[],mutations:0};
  // leadHits + glued: walk every child list; a text node right after an element (img or glue span) inside a paragraph.
  for(const para of root.querySelectorAll('[class*="sr-iconPara"]')){
    const kids=[...para.childNodes];
    for(let i=0;i<kids.length;i++){
      const a=kids[i-1], b=kids[i]; if(!a) continue;
      const at=a.nodeType===3?a.nodeValue:textOf(a), bt=b.nodeType===3?b.nodeValue:textOf(b);
      if(a.nodeType===1&&b.nodeType===3&&/^ /.test(bt)) out.leadHits.push(show(bt.slice(0,30)));
      if(/[A-Za-z0-9\]]$/.test(at)&&/^[A-Za-z0-9\[]/.test(bt)&&(a.nodeType===1||b.nodeType===1)) out.glued.push(show(at.slice(-12)+"|"+bt.slice(0,12)));
    }
    for(const g of para.querySelectorAll('[class*="sr-iconGlue"]')){
      const ks=[...g.childNodes]; for(let i=1;i<ks.length;i++){ if(ks[i].nodeType===3&&ks[i-1].nodeType===1&&/^ /.test(ks[i].nodeValue)) out.leadHits.push(show(ks[i].nodeValue.slice(0,30))); }
    }
    const pr=para.getBoundingClientRect(), tops=new Map();
    for(const el of para.querySelectorAll('img,[class*="sr-iconGlue"]')){ for(const r of el.getClientRects()){ const y=Math.round(r.top); const k=[...tops.keys()].find(t=>Math.abs(t-y)<r.height/2)??y; if(!tops.has(k)) tops.set(k,[]); tops.get(k).push({dx:Math.round(r.left-pr.left),t:el.tagName==="IMG"?name(el):show(textOf(el)).slice(0,24)}); } }
    const lh=parseFloat(getComputedStyle(para).lineHeight)||parseFloat(getComputedStyle(para).fontSize)*1.3, n=Math.max(1,Math.round(pr.height/lh));
    for(let i=0;i<n;i++){ const y=pr.top+i*lh; const k=[...tops.keys()].find(t=>t>=y-lh/2&&t<y+lh/2); const first=k===undefined?null:tops.get(k).filter(x=>x.dx<=1)[0]; out.lines.push({top:Math.round(y),starts:first?first.t:"text"}); }
  }
  // Number and unit: the joined text of each element's own text nodes.
  for(const el of [root,...root.querySelectorAll("*")]){ let s=""; for(const c of el.childNodes) if(c.nodeType===3) s+=c.nodeValue; if(unitRe.test(s)) out.unitSplits.push(show(s.trim().slice(0,60))); }
  const key=root.querySelector('[class*="sr-iconKey"]');
  if(key){ for(const row of Array.from(key.children).filter(c=>/sr-iconLine/.test(c.className))) out.keyRows.push({sw:row.scrollWidth,cw:row.clientWidth,over:row.scrollWidth-row.clientWidth,text:show(textOf(row)).trim()}); }
  const rr=root.getBoundingClientRect();
  out.rect=[Math.round(rr.left),Math.round(rr.top),Math.round(rr.right),Math.round(rr.bottom)];
  out.inViewport=rr.left>=0&&rr.top>=0&&rr.right<=innerWidth&&rr.bottom<=innerHeight;
  out.fontPx={body:parseFloat(getComputedStyle(bodies[0]).fontSize),key:key?parseFloat(getComputedStyle(key).fontSize):null};
  const mo=new MutationObserver((l)=>{out.mutations+=l.length;}); mo.observe(root,{subtree:true,childList:true,characterData:true,attributes:true});
  await new Promise(r=>setTimeout(r,ms)); mo.disconnect();
  out.ok=!out.leadHits.length&&!out.glued.length&&!out.unitSplits.length&&!out.keyRows.some(k=>k.over>1)&&out.inViewport&&out.mutations===0;
  return out;
};

// Round 2: UI clicks by DOM events, from r1e (bridge-r1e/data/scripts/dom2.js). No OS input, so no window focus and no mouse: the
// game may sit behind other windows. Same technique as the "dead corner" fix in ref/calling.md: mouseenter, mouseover, mousedown, mouseup, click
// dispatched on the element (Gameface has no Element.click and no PointerEvent). tools/loadcheck.ps1 uses these three: __dload, __dsave,
// __dexit. The coordinate helpers above (__load, __save, __exitToDesktop) stay for tests that need real input.
// The pause menu opens from the Gear button of the top-right group ([class*=pause-menu-layout]). `pause-menu-toggle` is the ADVISOR button,
// not the pause menu: clicking it opens the wrong panel.
window.__dclkEl = (el) => { const r = el.getBoundingClientRect(); const o = { bubbles: true, cancelable: true, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2, button: 0 }; el.dispatchEvent(new MouseEvent("mouseenter", o)); el.dispatchEvent(new MouseEvent("mouseover", o)); el.dispatchEvent(new MouseEvent("mousedown", o)); el.dispatchEvent(new MouseEvent("mouseup", o)); el.dispatchEvent(new MouseEvent("click", o)); return true; };
window.__dclk = (x, y) => { const el = document.elementFromPoint(x, y); if (!el) return "no element"; __dclkEl(el); return el.tagName + " " + (el.getAttribute("class") || ""); };
window.__dfind = (t, minx = 0) => [...document.querySelectorAll("*")].filter(e => e.children.length === 0 && e.textContent.trim() === t && e.getBoundingClientRect().width > 0 && e.getBoundingClientRect().left >= minx);
window.__dtext = (t, minx = 0) => { const el = __dfind(t, minx)[0]; if (!el) return null; __dclkEl(el); return t; };
window.__sleep = (ms) => new Promise(r => setTimeout(r, ms));
// Opens the pause menu. A Steam dialog over the game can leave the pause screen active (game.activeScreen 10, GameScreenUISystem.cs:55 in 1.7.0f1)
// with nothing drawn: then the menu buttons never show. __dpauseRedraw leaves to the main screen (0) and enters the pause screen (10) again.
window.__dpauseShown = () => __dfind("Save Game").length > 0 || __dfind("Load Game").length > 0;
window.__dpauseRedraw = async () => {
  engine.trigger("game.setActiveScreen", 0); await __sleep(500);
  engine.trigger("game.setActiveScreen", 10); await __sleep(1200);
  return __dpauseShown() ? "blank pause menu redrawn (screen 0 then 10)" : "pause menu still blank after screen 0 then 10";
};
window.__dpause = async () => {
  if (__dpauseShown()) return "menu open";
  if ((await __dbinding("game", "activeScreen")) === 10) return await __dpauseRedraw();
  const el = [...document.querySelectorAll("[class*=pause-menu-layout] button")].find(b => b.innerHTML.includes("Gear.svg"));
  if (!el) return "no pause toggle";
  __dclkEl(el); await __sleep(1200);
  if (!__dpauseShown() && (await __dbinding("game", "activeScreen")) === 10) return "pause toggle | " + await __dpauseRedraw();
  return "pause toggle";
};
// The Load Game list is VIRTUALIZED (about 20 rows are in the DOM, the rest are created while the list scrolls): a save far down the list
// (sorted by date, newest first) is not found by a plain query (T205: the staged copies were listed all along; `no save <name>` came from
// looking only at the first rows). Scrolls the list from the top in steps of about two thirds of its height until the row shows.
window.__dfindSave = async (name) => {
  const rows = () => [...document.querySelectorAll("*")].find(e => e.children.length === 0 && e.textContent.trim() === name && e.getBoundingClientRect().width > 0);
  let el = rows(); if (el) return el;
  const sc = [...document.querySelectorAll("*")].filter(e => e.scrollHeight > e.clientHeight + 20 && e.clientHeight > 200).sort((a, b) => b.scrollHeight - a.scrollHeight)[0];
  if (!sc) return null;
  const step = Math.max(200, Math.floor(sc.clientHeight * 0.6));
  for (let pos = 0; pos <= sc.scrollHeight; pos += step) { sc.scrollTop = pos; await __sleep(350); el = rows(); if (el) return el; }
  return null;
};
// A visible leaf element whose text contains `sub` (lower case). Dialog wording from the game's Locale.cok (1.6.x, en-US):
// the missing-content warning is GameListScreen.SAVEGAME_MISSING_REQUIRED_CONTENT "The Savegame you are trying to load references the
// following missing content:", the discard dialog is Common.DIALOG_MESSAGE[ProgressLoss] "All unsaved progress will be lost. Are you sure ...".
window.__dhas = (sub) => [...document.querySelectorAll("*")].some(e => e.children.length === 0 && e.getBoundingClientRect().width > 0 && e.textContent.toLowerCase().includes(sub));
// Answers the missing-content warning with Yes when it shows. Replies 1 when it clicked, else 0.
window.__dmissing = () => (__dhas("missing content") && __dtext("Yes")) ? 1 : 0;
// One look for a load dialog that showed after __dload returned (the missing-content warning can follow the discard dialog's Yes).
// Replies "missing", "discard" or "". testbridge/wait-ready.ps1 -Load calls it until the load starts.
window.__danswerLoad = () => __dmissing() ? "missing" : (__dhas("unsaved progress") && __dtext("Yes")) ? "discard" : "";
// Opens Load Game, clicks the save, answers the missing-content warning (it comes on the row click or after Load Game, any number of times),
// the load dialog and the "unsaved progress" discard dialog. Replies "loading <name> yes <0|1> missing <n> | ...", or why not:
// "no save <name>" = the game does not list that file (T205: stage it with the game closed, see tools/loadcheck.ps1 -StageOnly),
// "stuck ..." = after 30 s the warning or dialog was still there (nothing was loaded).
// Polls every 300 ms and keeps answering dialogs until the bridge counts a new load (status.preloads): in a second load of a session the
// missing-content warning came AFTER the discard dialog's Yes, the helper had returned, and nothing loaded (T1). No new load
// within 60 s throws "LOAD DID NOT START". The reply means the load STARTED; whether the requested city is the one that loaded is checked
// after it by testbridge/wait-ready.ps1 -Load -Expect <name> (testbridge/load-save.ps1 does both).
window.__preloads = async () => { try { return JSON.parse(await __cmd({ op: "status" })).preloads; } catch (e) { return undefined; } };
window.__dload = async (name) => {
  const log = [];
  let missing = 0;
  log.push(await __dpause());
  log.push(__dtext("Load Game")); await __sleep(1500);
  const el = await __dfindSave(name);
  if (!el) return log.concat("no save " + name).join(" | ");
  await __scrollTo(el); await __sleep(300);
  __dclkEl(el); await __sleep(800);
  missing += __dmissing(); if (missing) await __sleep(800);
  const b = __dfind("Load Game", 2000);
  if (!b.length) return log.concat("no Load Game button in the panel" + (missing ? " (after the missing-content warning)" : "")).join(" | ");
  try { await __cmd({ op: "loadcheck", action: "loadMark" }); } catch (e) { }
  const before = await __preloads();   // undefined: a bridge from before the counter
  __dclkEl(b[0]);
  const t0 = Date.now();
  let quiet = Date.now(), discard = 0, started = false;
  while (!started && Date.now() - t0 < 60000) {
    await __sleep(300);
    if (before !== undefined && (await __preloads()) > before) { started = true; break; }
    if (__dhas("unsaved progress") && __dtext("Yes")) { discard = 1; quiet = Date.now(); continue; }
    if (__dmissing()) { missing++; log.push("missing-content warning answered Yes (" + missing + ")"); quiet = Date.now(); continue; }
    if (__dfind("Yes").length) { __dtext("Yes"); quiet = Date.now(); continue; }   // another Yes dialog: answer it like the single click did
    if (before === undefined && Date.now() - quiet > 5000) break;
  }
  if (!started && before !== undefined) throw new Error("LOAD DID NOT START: " + name + " after 60 s (discard " + discard + ", missing-content answered " + missing + "x) | " + log.join(" | "));
  return "loading " + name + " yes " + discard + " missing " + missing + " started " + (started ? 1 : "unknown") + " | " + log.join(" | ");
};
// A vanilla save from before some unlocks queues dozens of "New Signature Building Available" panels after the load (45 in Royston).
// Each one pauses the simulation (TimeUISystem forced pause) until its OK is pressed, and only the React onClick prop dismisses it (DOM mouse
// events and real clicks did nothing). Presses OK until none is left; replies the count. tools/loadcheck.ps1 calls it after every load.
// A milestone panel and the game's error dialog also pause it, and their buttons read Close and Continue: those two count only in the middle of
// the screen (the pause menu's list and the toolbars are outside it) and never inside our hub (its classes start with "sr-").
// __lastPopups keeps what was closed: [{button, text}]. Exit, Quit and Yes are never pressed.
window.__dpopupButton = () => {
  const w = window.innerWidth, h = window.innerHeight;
  for (const el of document.querySelectorAll("*")) {
    if (el.children.length) continue;
    const t = el.textContent.trim().toLowerCase();
    if (t !== "ok" && t !== "close" && t !== "continue") continue;
    const r = el.getBoundingClientRect(); if (!(r.width > 0)) continue;
    if (t !== "ok" && (r.left < w * 0.26 || r.left > w * 0.74 || r.top < h * 0.13 || r.top > h * 0.89 || el.closest('[class*="sr-"]'))) continue;
    const b = el.closest("button"); if (!b) continue;
    const k = Object.keys(b).find(x => x.startsWith("__reactProps")); if (!k || !b[k].onClick) continue;
    return { b, t, click: b[k].onClick };
  }
  return null;
};
window.__dclearPopups = async () => {
  let n = 0;
  window.__lastPopups = [];
  for (let i = 0; i < 200; i++) {
    const p = __dpopupButton(); if (!p) break;
    if (__lastPopups.length > 9 && __lastPopups.slice(-10).every(x => x.text === __lastPopups[__lastPopups.length - 1].text && x.button !== "ok")) break;   // the button closes nothing
    let box = p.b; for (let u = 0; u < 4 && box.parentElement && box.parentElement !== document.body; u++) box = box.parentElement;
    __lastPopups.push({ button: p.t, text: (box.textContent || "").trim().slice(0, 160) });
    p.click({ stopPropagation() {}, preventDefault() {}, target: p.b, currentTarget: p.b }); n++;
    await __sleep(450);
  }
  return "popups cleared: " + n;
};
window.__dsetInput = (inp, v) => { const d = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value"); if (d && d.set) d.set.call(inp, v); else inp.value = v; inp.dispatchEvent(new Event("input", { bubbles: true })); inp.dispatchEvent(new Event("change", { bubbles: true })); return inp.value; };
// The current value of a UI value binding ("menu", "lastSaveName"). undefined when the game does not answer in 2 s.
// One handler per binding id stays for the page lifetime (R15). The first version cleared its handler after each read and never sent
// ".unsubscribe", so C# kept pushing into a page with no handler: 1,000-1,500 "no handler" WARN lines per session, burying the real
// tail of a crashed Player.log. A raw ".unsubscribe" was not used on purpose: the game may count one observer per binding, and the
// page (a save panel, the hub) can watch the same binding. Each call still sends ".subscribe", so the game pushes the current value.
window.__dbindingH = window.__dbindingH || {};
window.__dbinding = (group, name) => new Promise(res => {
  const id = group + "." + name;
  let s = window.__dbindingH[id];
  if (!s) { s = window.__dbindingH[id] = { waiters: [] }; engine.on(id + ".update", v => { const w = s.waiters; s.waiters = []; for (const f of w) f(v); }); }
  let done = false;
  const finish = (v) => { if (done) return; done = true; const i = s.waiters.indexOf(finish); if (i >= 0) s.waiters.splice(i, 1); res(v); };
  s.waiters.push(finish);
  engine.trigger(id + ".subscribe");
  setTimeout(() => finish(undefined), 2000);
});
// Saves under a NEW name to the Local target (saveTarget is restored afterward). Replies "saved <name> resume <0|1> target <previous> | ...".
// The name goes to the game with the panel's own trigger (menu.saveGame), not through the text field: the panel keeps the name in React
// state, and a value set on the DOM input did not always reach it, so the save came out under the default (city) name.
// The trigger needs the open save panel (it holds the preview texture; without it the game throws, ref/saves.md), so the panel opens first.
// "saved" is replied only when the game's menu.lastSaveName reads the name (it updates after the file is written).
// Stops without clicking when an overwrite "Yes" shows (an existing name), same rule as __save.
window.__dsave = async (name) => {
  const log = [];
  log.push(await __dpause());
  if (!__dtext("Save Game")) return "no Save Game | " + log.join(" | ");
  await __sleep(1500);
  if (!__dfind("Save", 2000).length) return "the save panel did not open | " + log.join(" | ");
  const tg = JSON.parse(await __cmd({ op: "saveTarget", name: "Local" }));
  try {
    engine.trigger("menu.saveGame", name);
    let last;
    for (let t0 = Date.now(); Date.now() - t0 < 90000;) {
      await __sleep(1000);
      if (__dfind("Yes").length) {   // the name exists: answer No and close the menu, or the next load waits behind this window
        log.push("Yes shown (overwrite?) NOT clicked, " + (__dtext("No") ? "No clicked" : "no No button")); await __sleep(800); engine.trigger("game.setActiveScreen", 0);
        return "stopped " + log.join(" | ");
      }
      last = await __dbinding("menu", "lastSaveName");
      if (last === name) break;
    }
    if (last !== name) return "not saved: lastSaveName reads " + JSON.stringify(last) + " after 90 s | " + log.join(" | ");
    await __sleep(1000);
    const rs = engine.trigger("game.setActiveScreen", 0);
    return "saved " + name + " resume " + (rs ? 1 : 0) + " target " + tg.previous + " | " + log.join(" | ");
  } finally { await __cmd({ op: "saveTarget", name: tg.previous }); }
};
// Leaves the city for the main menu without saving: pause menu, "Exit", "Exit To Main Menu". Answers before the load screen comes.
window.__leaveCity = async () => {
  const log = [await __dpause()];
  if (!__dtext("Exit")) return "no Exit in the menu | " + log.join(" | ");
  await __sleep(1200);
  if (!(__dtext("Exit To Main Menu") || __dtext("Exit to Main Menu"))) return "no Exit To Main Menu | " + log.join(" | ");
  return log.concat("Exit", "Exit To Main Menu").join(" | ");
};
// Quit to the desktop. In a city: pause menu, "Exit", then "Exit To Desktop" in the dialog (1.6.4f1). At the main menu and in the
// Editor there is no such path (the main menu's "Exit" opens a question that stayed open), and with a blank UI there is no menu at all:
// those quit with app.exitApplication (GameManager.QuitGame), as does a menu path that misses a step. A timer armed first triggers it
// too when the game still runs after fallbackS seconds. The trigger waits 500 ms so this reply gets out.
window.__dexit = async (fallbackS = 20) => {
  const quit = () => engine.trigger("app.exitApplication");
  setTimeout(quit, fallbackS * 1000);
  const direct = (why) => { setTimeout(quit, 500); return "app.exitApplication (" + why + ")"; };
  let mode = "unknown";
  try { mode = JSON.parse(await Promise.race([__cmd({ op: "status" }), __sleep(3000).then(() => "{}")])).gameMode || "unknown"; } catch (e) { }
  if (mode !== "Game") return direct("mode " + mode);
  const log = [await __dpause()];
  if (!__dtext("Exit")) return direct("no Exit in the menu | " + log.join(" | "));
  await __sleep(1200);
  if (!(__dtext("Exit To Desktop") || __dtext("Exit to Desktop"))) return direct("no Exit To Desktop | " + log.join(" | "));
  return log.concat("Exit", "Exit To Desktop", "fallback in " + fallbackS + " s").join(" | ");
};
