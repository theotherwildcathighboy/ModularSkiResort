# Modular Ski Resort — Paradox Mods front page (draft)

*This is the listing's front page: a scan-in-30-seconds summary. The depth (numbers, every setting, troubleshooting, how it was made) lives on the docs site; the front page links to it. Every claim is traced to its source in release/LISTING-NOTES-2026-10-22.md. Sizing and structure follow docs/research/release-preview-2026-10-22.md section 4.*

*Four tokens must be replaced before the PUBLIC flip and checked by `node tools/sync-listing.js --check --public`, docs/RELEASE-CHECKLIST.md section 7: `{{DOCS_URL}}` (the GitHub Pages address, no trailing slash) and `{{GITHUB_URL}}` (the repository address), which exist only once the repository is public, and `{{FORUM_URL}}` / `{{DISCORD_URL}}` (the Paradox forum and Discord bug-report threads; if only one is used, delete the other's clause). The two thread tokens also stand in PublishConfiguration.xml (`ForumLink`, `ExternalLink Type="discord"`) and in docs-site `guides/troubleshooting.mdx` (Bug Reports). The text between the last two horizontal rules below is exactly what goes into LongDescription in `mod/SkiResortMod/Properties/PublishConfiguration.xml` (edit this file only, then run `node tools/sync-listing.js` to copy it; no angle brackets, ampersands or backticks inside the text, the file is XML and the page takes a small markdown subset).*

---

**Short description** (200 characters is the longest on any live listing, 24 sit exactly at 200, none above: an observed cap, not a documented one; ours is 194):

Ski resorts: lifts and trails that fit your terrain, skiers on the snow, lodges, ski school and patrol, avalanches, a trail map, resort economics, and merging your own buildings into the resort.

---

**Long description** (4982 characters as XML text since 1.1.0; the 40 most subscribed code mods in the local cache have a median of 3,800, quartiles 2,200 to 5,900; asset packs 500 to 1,000):

---

[Trailer](https://youtu.be/NJvzaxwGfa4) | [Features](https://youtu.be/mkysRTD0zmQ)

**Build a ski resort in Cities: Skylines II.**

Draw lifts up your mountain and trails down it. Your citizens and tourists line up, ride the chairs, ski the trails you drew and stop for lunch on the lodge decks. The resort draws tourists to your city. No mods required, but Anarchy and Move It are highly recommended, along with Write Everywhere.

## Highlights
- **Let's finally go skiing!** Cims now ski or snowboard down the trails based on their abilities, ride the chairlifts, gondolas and trams, and take lessons at the ski school. Families ski together, and everyone eats lunch on the decks of your lodges.
- **Trails drawn with a brush.** Drag a trail down the slope, set its width, snap it to a lift or another trail. Each trail gets its rating, a number and its signs, and keeps its own snow: made snow, grooming, ice and bare spots.
- **Terrain parks and bowls.** Kickers, rails, boxes and a halfpipe on any groomed trail, and open bowls painted with a brush.
- **Mountain hazards.** Avalanche danger, slides that bury trails and roads, snow sheds, storm stops on the lifts. After closing, the ski patrol sweeps the open trails.
- **A trail map.** A flat plan or a painted panorama of your mountain, saved as a picture or a poster.
- **Four lifts, one tool.** Fixed-grip triple chairlift, detachable quad chairlift, gondola and aerial tram. The tool plans numbered towers over your terrain, and you can move them.
- **Night on the mountain.** Floodlights at dusk, groomers on the trails at night, lit lodge windows. A lit trail keeps the resort open into the evening.
- **Resort Planner.** Outline a mountainside and get a plan of linked trails, cat tracks and lifts.
- **Seasons.** Snow melts in spring, trails close, and chairlifts and gondolas stop. The aerial tram keeps running for summer sightseeing. Northern and Southern Hemisphere maps both work.
- **Lodges, Ski School, Ski Patrol and the ski bus.** Five lodges, a school, two patrol buildings, a Ski Bus Stop and a Ski Bus Station. The bus picks people up in a neighborhood far from the hill, drives them to your lodge and brings them home again. The Ski Bus Station has four bays and a departure board, and people who drive can park nearby and take the bus. A landmark, signature or recreation building near the trails can join the resort as a lodge.
- **One hub.** Build, run and watch the resort from one window: attraction, trails, lifts, guests, finances and history, with every problem, its cause and what fixing it is worth. Today has a snow report.
- **A resort economy.** Tickets, season passes, lessons and lodge spend against running costs. The resort tourism bonus raises the whole city's Tourist Appeal, as an airport does.

## Updating from 1.0
The first load of an older save offers to turn its painted runs into trails and bowls, with a preview. It writes a backup save first.

## Requirements
Cities: Skylines II 1.7 (tested on 1.7.0f1). No DLC or other mod required.

## Getting started
Open the Ski Resort hub (button at the top left). Its Start card lists the steps to a first resort.

## Good to know
- Lifts are built on the game's power-line network, so the game shows some power-line details for them. Like a real lift, each base station needs low-voltage power.
- Some lodges, the patrol buildings, the Ski School and some top stations keep the slope they stand on. Build them into the hillside with the terrain tools or Move It.
- Two lifts of the same type cannot cross.
- Before uninstalling, use "Delete all ski resort content" in the mod's Options, then save the city. A save made without the mod loses its trails and their names.
- Resorts cost money all year and earn in winter. Welcome to ski resort economics!

## Guides and details
- [Docs site](https://theotherwildcathighboy.github.io/ModularSkiResort): guides, every number, settings and troubleshooting.
- Start with the [Resort Quickstart](https://theotherwildcathighboy.github.io/ModularSkiResort/quickstart/) and the [Lifts guide](https://theotherwildcathighboy.github.io/ModularSkiResort/guides/lifts/).
- Bug reports: the [Paradox forum thread](https://forum.paradoxplaza.com/forum/threads/modular-ski-resort.1949673/) or the [Discord thread](https://discord.com/channels/263634513861541888/1570379334672326736). Paste the text from the Copy diagnostics button in the mod's Options.
- [Source code on GitHub](https://github.com/theotherwildcathighboy/ModularSkiResort)

## Credits
- Modular Golf Course Pack by joergeske: the modular recreation idea this mod grew from.
- Meapy's Tourism Overhaul: studied for how tourism and attractions work. Not required. Works alongside this mod.
- Logo and in-game icon by [Lexa](https://lexakeenen.com/).
- All assets (chairs, lodges, patrol huts) are based on [real places](https://theotherwildcathighboy.github.io/ModularSkiResort/credits/#asset-inspirations).
- Built with Claude (Anthropic) for decompilation, prefab work and asset generation. Direction and many, many hours of testing by the author.
- [Full credits and licenses](https://theotherwildcathighboy.github.io/ModularSkiResort/credits/).

---

*Kept off the front page on purpose (all in the docs site; see docs/research/release-preview-2026-10-22.md section 5 for the move list): the per-lift slope and span limits, the economy numbers (ticket 100, pass 6 day tickets, lessons 30 percent, off-season half staff, income booked as public transportation fees), the attraction formula, the lift tool keys, cat track grading, glades, piste map, powder days, since 1.0.2 also the getting-started steps (the hub's Start card has them), the Resort Planner default, the grading and unit Options and the Ski School terrain tip, the long Honest-notes list (stations sit on the slope, wind and chair sway, all chairs show one number, canyon and cliff lines), Yenyang's Recolor, Scene Explorer, Write Everywhere and the "ideas, not promises" line.*

