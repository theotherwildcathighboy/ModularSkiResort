# Credits & Attribution

- **Modular Golf Course Pack** by joergeske (Paradox Mods ID 144768) — the modular-recreation
  concept that inspired this project's architecture. Credit only; not required.
- **Lexa** ([lexakeenen.com](https://lexakeenen.com/)) — designed the mod's logo and in-game icon.
- **Meapy — CS2-TourismOverhaul** — studied for how tourism and attractions work and for
  compatibility. Credit only; not required. The mod detects it by assembly name to show a hub
  notice and changes nothing in it.
- **Yenyang — Recolor** — the asset color convention (channel masks, light-albedo regions)
  follows the standard their mod established; its painter can paint line towers, which the game's own color tool cannot select (optional).
- **krzychu124 — Scene Explorer** — indispensable for live ECS debugging during development.
- **CitiesSkylinesModding community** — agents-plugins toolchain and documentation.
- Reference photography: Arapahoe Basin's original Pallavicini lift (Yan double) — this
  mod's fixed-grip hardware is a nostalgia tribute.
- **Lift Blog (liftblog.com, Peter Landsman)** — the lift-engineering reference behind the lift
  family: tower, terminal and tram designs were studied against its photo essays (notably the
  Peak 2 Peak Gondola and the Jackson Hole Aerial Tram pages). Photos were used as reference only;
  nothing from the site is redistributed.
- Built with Claude (Anthropic) doing the heavy lifting on decompilation, prefab surgery,
  and procedural asset generation.
- **tomkpunkt — ParkManager** (Paradox Mods 161179, GPL-3.0) — studied 2026-09-30 as a research
  reference for programmatic net/object creation, ordered cleanup and Gameface UI patterns; no code
  copied, no runtime dependency.
- **ParkingLotTool** (GPL) — studied as a research reference; re-derived from the game's own systems,
  no code copied, no runtime dependency.
- **klyte45 — Write Everywhere** (Paradox Mods 92908) — optional enhancement: if installed, the Welcome
  Sign shows the ski area's name through a layout file we ship (`K45_WE/`), and the lodge and school
  name boards become writable through the same folder; nothing of Write Everywhere is included and
  the mod never requires it.
- **Lettering** — the sign sets (lodge, school, patrol and gate boards) carry text rasterized at build
  time from typefaces installed on the build machine (Bookman Old Style Bold for the resort-identity
  boards, Franklin Gothic Demi Cond for the utility boards). Only the rendered textures ship; no font
  file is needed for them. The lift boards are lettered with Blender's built-in font.
- **Poster lettering** — Patrick Hand by Patrick Wagesreiter, SIL Open Font License 1.1, from
  github.com/google/fonts. The trail map picture uses it for the road names and the subtitle; the font
  file and its license text (`Fonts/OFL.txt`) ship unchanged with the mod.
- **Lift sounds**, from Freesound: "Chair lift at base of Mount Sima" by SoundsLikeYukon
  (https://freesound.org/s/819799/, CC0 1.0), "Ski resort-platter lift arrival area.wav" by schafferdavid
  (https://freesound.org/s/419318/, CC0 1.0) and "Cable Car Tower Pass.wav" by digifishmusic
  (https://freesound.org/s/38643/, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)). All cut and leveled.
  Their own licenses apply (`Sounds/ATTRIBUTION.txt`), not the license of the mod.

## Asset inspirations

Each asset follows a real lift or building (reference only; nothing is copied):
A-frame lodge, Arapahoe Basin (Colorado); fixed-grip chairlift, the Pallavicini lift at Arapahoe Basin;
detachable quad, the Collins lift at Alta (Utah); gondola, loosely the Aspen gondola; aerial tram,
the Jackson Hole Aerial Tram (Wyoming); Grand lodge, the Peak 7 lodge at Breckenridge (Colorado);
chalet, a peak lodge at Courchevel (France); Ski School, the kids' ski school at Palisades Tahoe
(California); small patrol hut, the Lady Morgan patrol shack at Deer Valley (Utah); large patrol
hut, the patrol building at Song Mountain (New York). Source: docs-site credits page.

## Third-party 3D models (CC BY 4.0)

The following models (each Creative Commons Attribution 4.0, https://creativecommons.org/licenses/by/4.0/)
were visual references for the lifts. No geometry or texture from them ships; every mesh is built by
the generators in `assets/blender/`.

- **"Chair Lift" by Kagelok** — https://sketchfab.com/3d-models/chair-lift-afd305cdd4cb450f80b59f24b4b3e236 —
  reference for the chair, grip, tower sheave trains and terminal proportions.
- **"Ski gongola and lift station detailed drafts" by Wilin_Amaurea** —
  https://sketchfab.com/3d-models/ski-gongola-and-lift-station-detailed-drafts-a8fabd3e955643a2a9e9f09bd46635db —
  reference for the gondola cabin, hanger, carriage and station layout.
- Tiling materials: CC0 sets from ambientCG (https://ambientcg.com) and Poly Haven (https://polyhaven.com), no
  attribution required. The Poly Haven photo scans on the buildings: `weathered_plank_siding` by Dimitrios Savva;
  `grey_roof_tiles_02` by Rob Tuytel; `weathered_brown_planks` by Dimitrios Savva (photography)
  and Rico Cilliers (processing); `wood_planks_grey` by Rob Tuytel; `roof_slates_02` by Rob Tuytel;
  `rustic_stone_wall` by Dimitrios Savva; `stone_wall` by Charlotte Baglioni (photography) and Dario Barresi
  (processing). Download links and checksums: assets/texture-sources.json.

## Trailer music

- **"Berlin Dream" by housefrau.me** (Unminus) — https://www.unminus.com — the Unminus License (free for commercial and
  non-commercial use, no credit required). Credited here as a courtesy. Used in the release trailer, cut to length. The music
  is not part of the mod. Credit line for a video description: "Music: Berlin Dream by housefrau.me (Unminus)".
