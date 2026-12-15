# Modular Ski Resort: Paradox Mods front page, 1.1 draft (not live)

*Draft for the 1.1 publish. The live listing stays release/DESCRIPTION.md (1.0.5) until then: at the publish, this text replaces the
Short and Long description sections there, and `node tools/sync-listing.js` copies it into PublishConfiguration.xml. Same rules as
DESCRIPTION.md: no angle brackets, ampersands or backticks in the text; the page takes a small markdown subset. Every claim is from
release/CHANGELOG.md 1.1.0 or carried over from the 1.0.5 page.*

*Open before the publish:*
- *Change log box: the Paradox Mods box takes 5,000 characters, the 1.1.0 entry in release/CHANGELOG.md has about 24,000. The short box text at the end of this file is the draft for it. node tools/sync-listing.js refuses the full entry.*
- *Unverified, carried from the 1.0.5 page: "Northern and Southern Hemisphere maps both work". A search of the mod code and the docs site finds no hemisphere handling, so no 1.1 evidence backs it. Test a Southern Hemisphere map once or drop the sentence.*
- *Unverified until the uninstall round: "A save made without the mod loses its trails and their names" (a trail is an entity with no prefab).*
- *Videos: the two links are the 1.0 trailer and features video. The 1.1 videos come at the publish (DECISIONS 865, item 651).*
- *Check in game: does bulldozing a Welcome Sign still delete its trails with a warning first (the 1.0 line said runs)? Can a cat track
  (now built as a trail) pass under a lift that is already built?*
- *Requirements line: re-check the game version at the publish.*

---

**Short description** (194 characters; the live one is 178, the longest seen on a live listing is 200):

Ski resorts: lifts and trails that fit your terrain, skiers on the snow, lodges, ski school and patrol, avalanches, a trail map, resort economics, and merging your own buildings into the resort.

---

**Long description** (4979 characters; the live one is 4741):

---

[Trailer](https://youtu.be/NJvzaxwGfa4) | [Features](https://youtu.be/mkysRTD0zmQ)

**Build a ski resort in Cities: Skylines II.**

Draw lifts up your mountain and trails down it. Your citizens and tourists line up, ride the chairs, ski the trails you drew and stop for lunch on the lodge decks. The resort draws tourists to your city. No mods required, but Anarchy and Move It are highly recommended, along with Write Everywhere.

## Highlights
- **Skiers on the snow.** Guests ride the chairs, cabins and trams and ski from trail to trail back to a lift. Each has an ability from beginner to expert, one in four rides a snowboard, and families ride and ski together. Residents get better with lessons at the ski school. Skiers dress for winter.
- **Trails drawn with a brush.** Drag a trail down the slope, set its width, snap it to a lift or another trail. Each trail gets its rating, a number and its signs, and keeps its own snow: made snow, grooming, ice and bare spots.
- **Four lifts, one tool.** Fixed-grip triple chairlift, detachable quad chairlift, gondola and aerial tram. The tool plans numbered towers over your terrain, and you can move them.
- **Terrain parks and bowls.** Kickers, rails, boxes and a halfpipe on any groomed trail, and open bowls painted with a brush.
- **A trail map.** A flat plan or a painted panorama of your mountain, saved as a picture or a poster.
- **Mountain hazards.** Avalanche danger, slides that bury trails and roads, snow sheds, storm stops on the lifts. After closing, the ski patrol sweeps the open trails.
- **Night on the mountain.** Floodlights at dusk, groomers on the trails at night, lit lodge windows.
- **Resort Planner.** Outline a mountainside and get a plan of linked trails, cat tracks and lifts.
- **Seasons.** Snow melts in spring, trails close, and chairlifts and gondolas stop. The aerial tram keeps running for summer sightseeing. Northern and Southern Hemisphere maps both work.
- **Lodges, Ski School, Ski Patrol and a Ski Bus Depot.** Five lodges, a school, two patrol buildings, and a coach stop in town for a hill too far away. A landmark, signature or recreation building near the trails can join the resort as a lodge.
- **One hub.** Build, run and watch the resort from one window: attraction, trails, lifts, guests, finances and history, with every problem, its cause and what fixing it is worth. Today has a snow report.
- **A resort economy.** Tickets, season passes, lessons and lodge spend against running costs. The resort tourism bonus raises the whole city's Tourist Appeal, as an airport does.

## Updating from 1.0
The first load of an older save offers to turn its painted runs into trails and bowls, with a preview, and writes a backup save first.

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

*Dropped from the 1.0.5 page: "Guests ski (counted, not shown, yet)" and the Good-to-know line "Skiers are counted, not visually
simulated" (1.1 shows them); the 2 m snow base and 3 ft opening numbers (trails keep their own snow now: docs site); the Transformer and
high-voltage detail; the Welcome Sign and cat-track-under-lift lines until checked (see Open). Kept off on purpose, as for 1.0: every
number, the attraction formula, tool keys, cat track grading, glades, options.*

---

**Change log box, 1.1.0 (draft for the Paradox Mods ChangeLog field, limit 5,000 characters)**

*The box text is the short form of the 1.1.0 entry in release/CHANGELOG.md. tools/sync-listing.js copies the whole newest entry and refuses more than 5,000 characters, so at the publish either paste this text into PublishConfiguration.xml by hand, or teach the script a short box section. The text below has no angle brackets, ampersands or backticks.*

---

**Skiers:**
- Skiers line up at the lifts, ride the chairs, cabins and trams, and ski from trail to trail back to a lift.
- Each skier has an ability from beginner to expert. Experts ski fast, beginners slowly. Residents learn at the ski school.
- Skiers dress for winter, eat lunch on the lodge decks and walk to the lift with their skis on the shoulder.
- Gondola cabins carry skis in door holders.

**Trails:**
- Draw a trail with a brush stroke. Each trail has a rating, a number, signs and its own snow.
- Trails join where they meet. A Connect button joins loose ends, and skiers change trails at every join.
- Terrain parks with kickers, rails, boxes and a halfpipe. Bowls painted with a brush.
- A trail map as a flat plan or a painted panorama, saved as a picture or a poster.
- Natural trails show the game's own snow.

**Mountain:**
- Avalanche danger, slides that bury trails and roads, snow sheds and storm stops on the lifts.
- After closing, the ski patrol sweeps the open trails. Ski patrol calls in staff from home when it needs them.
- Floodlights at dusk and groomers at night.

**Seasons and snow:**
- The Today page has a snow report with a snow stake: depth, new snow, season snowfall and temperature.
- Trails open with the first deep snow and close one at a time in spring. In summer only the aerial tram runs.

**Lifts and looks:**
- Fixed-grip chairs ride 15 m apart, like a real lift. A power cut holds the lift, and riders get off after one hour.
- Clock hands on the Grand Lodge tower and the tram base follow the game clock.
- New or refined models: gondola cabin, gondola top station, chairlift top terminal, Grand Lodge, Ski School, snow gun lance, tram stations.

**Hub:**
- People in line at each lift, a list of the day's events, and a problem row for every loose trail end.
- The header says Open, Limited, Closed for the night or Closed for the season.

**Older saves:**
- The first load of an older save offers to turn its painted runs into trails and bowls, with a preview. The game writes a backup save first.

**Before you uninstall:**
- Use Delete all ski resort content in the mod's Options, then save the city. A save made without the mod loses its trails and their names.
