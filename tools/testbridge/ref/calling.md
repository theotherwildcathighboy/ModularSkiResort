# Calling the bridge

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: the page call, sequences, the trigger guard, helpers, limits.

## Keep tests fast

Do not work in the order screenshot, move, screenshot. One `game_eval` should run a whole test:

1. **Aim with world coordinates**, not by looking at pixels. A `move` takes `wx` / `wz` and projects them on the frame it runs.
2. **Batch.** A `seq` runs camera, moves, clicks, keys and checks in one call, frame-accurately.
3. **Wait on results.** `waitFor` watches an ECS query, so there are no guessed delays and no polling calls.
4. **Check data.** `hover` says what the tool hit. `dump` reads components. The hub bindings and DOM give the UI text.
5. **Screenshot only for what data cannot say**, at the end of a sequence (Alt+F1).

## Trigger guard (r48)

A mod trigger called with a missing or wrong-typed argument kills the game. r45: `engine.trigger("skiResort.focusLift", <one entity>)`
ended the process with UI.log "V8 fatal error: Empty MaybeLocal" (exit 0x80000003). focusLift is `TriggerBinding<Entity, Entity>`.
Colossal.UI.Binding's `TriggerBinding<T1, T2>.Callback` reads each argument with a native cohtml call (`JsonReader.Read*` ->
`cohtmlNative.Read*(binder)`, decompiled with ilspycmd at 1.7.0f1). Its try / catch sees managed exceptions only, so the mod cannot
catch this in C#.

`helpers.js` therefore wraps `engine.trigger` in the page when it is injected. A call to a trigger in its table with the wrong
argument count, or a value that does not fit the C# type (Entity = `{index, version}` integers, int, float, bool, string), throws in
the page with a clear message and never reaches the game. Vanilla triggers pass unchecked. A `skiResort.*` name that is not in the
table passes and counts in `__trigGuard.unknown` (no binding reads it). `__trigGuard` holds `armed`, `refused`, `unknown` and
`last`. `__trig(name, ...args)` is the same check as a plain call. Inject `helpers.js` before the first trigger of a session.

The table is generated from the C# registrations (`new TriggerBinding<...>(Group, "name", ...)` in mod/SkiResortMod):

```powershell
node tools/testbridge/trigger-table.mjs --write       # after a trigger is added, removed or retyped
node tools/testbridge/trigger-table.mjs --check       # CI and preflight TRIGGERS: exit 1 when the table is stale
node tools/testbridge/trigger-table.mjs --self-test   # the guard against fake triggers, and a planted stale table
```

The UI bundle's own trigger calls match the C# arity by check-bundle rule R1, so the guard does not refuse them.

## Sequence steps

Input steps wait `after` frames afterward (default 2).

| Step | Arguments |
|---|---|
| `move` | `x`, `y` (client pixels, origin top left) or `wx`, `wz`, optional `wy`. `frames` spreads it over frames, for a drag |
| `down`, `up` | `button`: `left` (default), `right`, `middle` |
| `click` | `button`, `hold` frames (default 3) |
| `key` | `keys` such as `"ctrl+shift+l"`, `"enter"`, `"alt+f1"`. `hold` frames (default 3) |
| `keydown`, `keyup` | `key` |
| `wheel` | `delta` (120 is one notch) |
| `wait` | `frames` |
| `camera` | same as the op |
| `settle` | waits for the camera to hold still. `timeout` frames (default 600) |
| `waitFor` | a `dump` query plus `min` (default 1). After `timeout` frames (default 1200), the sequence fails |
| `hover`, `status`, `dump` | adds the reading to `results` |
| `glide` | `x`, `y` or `wx`, `wz`, optional `wy`; `seconds` (default 1), `ease` (default `inOut`). The cursor travels there in real time, eased. A world target is projected again on every frame |
| `campath` | same as the op. The sequence goes on when the move ends. `after` frames (default 0). The reply (frames, seconds, fps, `maxFrameMs`, `hitches` = frames over 25 ms) goes to `results` |
| `ui` | same as the op |
| `sim`, `time`, `money`, `climate`, `tool`, `unlock`, `milestone`, `demand`, `errors`, `pm`, `wind`, `fps`, `overlay`, `terrain` | same as the ops. The reply goes to `results` |

Rectangles in the area tool: the vanilla right-angle snap can pull the closing click off the first corner, so the area stays open and nothing is built (`Area.m_Flags` without `Complete`, a fifth node 0.5 m from the first). Draw test areas slightly off square.

Two guards fail a sequence instead of letting it click on blindly:

- **A new game error stops it**, since an error dialog would swallow the input. Pass `stopOnError: false` on the `seq` when a known
  error is expected, then read `errors`.
- **A press aimed at a world point fails if UI is under the cursor.** Pass `allowUI: true` on the `click` or `down` to allow it.

## Helpers after a load (T327)

Page helpers (`window.__...`) live in the UI page. A load that reloads the page drops them: the wave-5 slot found `__doze` undefined after a
`LoadRo`. By design `load-save.ps1` injected only `helpers.js`; `build-helpers.js` (`__doze`, `__net`, `__place`, `__hubB`, `__track`) and
the other files are separate. Since T327 `load-save.ps1` injects `helpers.js` plus `-Extra` (default `build-helpers.js`, `power-helpers.js`,
`planner-helpers.js`; `pm-helpers.js` only on request, it subscribes to Placemaker events) before the load and again after it. A slot that
loads another way (`__dload` by hand, `sheet.mjs`, `loadcheck.ps1`) re-injects itself:
`node tools/testbridge/bridge-call.mjs --inject tools/testbridge/build-helpers.js --force` (`--force` evaluates even when `window.__st` exists).

## The split-line scan

`split-lines.js` gives `__split()`: every line of the open hub page that the game breaks because its cell holds text beside other nodes and is
no flex row. A browser draws such a line in one piece, so the layout check does not see it. Run it once on each hub page.

The same file gives `__squeezed()`: every box of the hub that the game draws narrower than its own width. A browser does not show that fault.

## The inline-text probe

`__probeTip(ms = 2000)` (helpers.js) is the round 622 tooltip probe as one call. Hover the row with a real `move`, then await it while the
tooltip shows. It returns the body text (U+00A0 as "⍽", icons as "[file]"), `leadHits` (a run after an inline element that starts
with an ASCII space), `glued` (a word touching an icon), `lines` (what starts each drawn line of a cohinline paragraph), `unitSplits`
(a number and its unit with an ASCII space), `keyRows` (scrollWidth / clientWidth of each icon key row), `inViewport`, the font sizes
and the mutation count over `ms`. `ok` is true when all of these are clean.

`game_eval` returns `{}` for a promise. So start the probe with `__probeTip().then(x => window.__p = x)`, return, and read
`window.__p` in a later call. Wait at least 40 frames after the `move`. A probe that starts while the balloon still settles can count one
mutation; run it again on the same open tooltip. Gameface rejects `:scope` in a selector, so the probe filters `children` instead.

## Practical limits, all measured

- **No bridge or `game_eval` call before READY** (see Wait for ready).
- **The pause menu's exit is two steps** (1.6.4f1): "Exit", then "Exit To Desktop" in the dialog (`__exitToDesktop`).
- **`game_eval` times out after 15 seconds.** Longer work keeps running in the page, but its result is lost. So start the work,
  return, and poll. Loading a small city took about 3 s.
- **DOM rects are client pixels here** (3840 x 2160 at `devicePixelRatio` 1), so `getBoundingClientRect()` gives the click point for a
  real `move`. `innerText` is empty in this UI. Read `textContent` of leaf elements.
- **Hub rows move as the hub's contents change.** Read the rect in the same call as the click. Do not reuse an old rect.
- **Esc goes one level.** It steps back in a tool, cancels a dialog, and opens the pause menu when nothing is left. Bulldozing a
  building shows a Yes / No dialog, and Esc answers No.
- **The selection panel stays closed while a toolbar menu is open.** The `tool` op with no prefab leaves the asset menu showing. A click on a building then opens nothing, and `__relBtn` finds nothing. Press Esc once first.
- **`comp` with `updated` runs too late to matter.** Commands run in UIUpdate, after the Modification phases. `PrepareCleanUpSystem` removes the tag at the end of that frame, so no Modification system sees it (`SystemOrder.cs:50-54`). For this reason, `offgrid` runs in Modification1.
- **Rotate a placement by right-dragging.** Do these steps:
  1. `down` right.
  2. `move` 250 pixels in x (half a turn, `ObjectToolSystem.cs:3554`).
  3. `up`.
  4. `move` back.
  5. `click`.
- **The object tool's raycast is offset by the object's height** (`ObjectToolSystem.cs:3190`), so `hover.hit` lands up to a few meters
  short of the target with the camera tilted, and the object lands there. Read the placed `Transform` for the true position.
- **A station buried or floating:** use Move It, Toolbox, "To Terrain Height", with no terrain edit. If the station sits past a crest, move it along its line first. A large Level brush cuts shelves. When terrain must change, brush 1 to 10 at 35 %, with the target from `engine.trigger("tool.setBrushHeight", worldY - seaLevel)`.
- **`pm` op, lighting:** "Time of Day" changes the sky, not the lamps. The lamps follow sim time (on by about 20:20). Snow gun plumes do not depend on the hour: they run when the calendar is in the gun season (normalized date 0.75 to 1.25), the run's pack is below 0.91 m and it is cold (measured 2026-11-10: 0 of 44 guns at date 0.474 with 102 cm, 37 of 44 at noon at date 0.868 after a melt). Lifts stop outside open hours. A lift with no power stops soon after it is built. To sample chair motion, pick a powered lift at sim day.
- **Close shots:** the camera keeps about 8.5 m above the terrain at any zoom, so a pivot near the ground needs tilt 40 to 60
  to stay on screen. Read `project` for the pivot at a few tilts. Keep the one nearest the screen center. The station roofs hide
  their loading areas from above.
- **Summer shots:** deep snow at 1.4 km and above does not melt in hours at 24 C. Ground below about 800 m goes bare in minutes at x8.
- Alt+F1 reaches the NVIDIA overlay. Files appear in `%USERPROFILE%\Videos\NVIDIA\Cities  Skylines II\` (two spaces), and
  `tools\jxr2png.ps1 -Path <file> -Auto -OutDir <dir>` converts a 4K shot in about 4 s.

This helper is worth defining at the start of a session. It survives until the UI view reloads:

```js
window.__st = (seq) => engine.call("skitest.cmd", JSON.stringify(seq)).then(() => new Promise(r => {
  const t0 = Date.now();
  const poll = () => engine.call("skitest.cmd", JSON.stringify({ op: "seqStatus" })).then(s => {
    const j = JSON.parse(s);
    if (j.done || Date.now() - t0 > 13000) r(s); else setTimeout(poll, 100);
  });
  poll();
}));
```

## Rules of use

- **Measuring without window focus (op `pointer`, 2026-11-20).** When the game window cannot be brought to the front, hold a
  game-side cursor with `pointer` instead of `move`. Frame times of an unfocused window can be throttled: compare A and B in the
  same run and the same state, never against numbers from a focused run.

- **Input needs focus.** Every input step checks that the game is the foreground window. If it is not, the step fails the sequence,
  so input cannot land in another app. First bring the game to the front from outside, with `tools/testbridge/focus-game.ps1` ([start.md](start.md)).
  Never use `open_application` from computer use: it starts a second game. The game loses focus whenever the Claude desktop app
  comes to the front. Check `status.focused`.
- **A dead corner can swallow clicks.** In a large playset (83 code mods, 2026-11-07), synthetic clicks in the top-right corner
  (x >= ~3200, y < ~350 at 3840 x 2160) never reached the UI. This includes vanilla buttons, so the cause is the environment, not our
  panel. There, dispatch `mousedown`, `mouseup` and `click` MouseEvents on the element through the UI eval instead (Gameface has no
  `Element.click`).
- **Left-hand traffic needs a new city** (a loaded save keeps its own setting). The New Game toggle persists in `UserState.coc`, so
  restore it afterward, with the game closed.
- **It takes the real mouse while a sequence runs.** Nobody else can use the PC during input steps. Reads never touch the mouse.
- Sequences release held buttons and keys when they end, fail or abort.
- To measure performance, use `perf`, never `dump`: `dump` builds a query and reflects on every call. For an A/B, use the same camera
  for both halves, run nothing else heavy, and alternate the halves so city drift averages out.
