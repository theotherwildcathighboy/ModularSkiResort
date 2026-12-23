# SnowShedTooltipSystem: the height line while a snow shed is drawn (r46)

Decompile-verified against Game.dll 1.7.0f1 (`tools/decompile/1.7.0f1`), except where a line says "unverified".

## Why it exists

A shed covers a road, track or path only within `SnowShedRules.BandDyM` (3 m) of its own height (the debris test,
`SnowShedRules.UnderShed`). The shed net is a FencePrefab placed OnGround, so it stands on the terrain. A shed drawn along a road
that the net tool raised or cut covers nothing there. Test slot 15b found it: road y 764.8, shed y 757.4. Nothing in the game said
so. The owner's decision (2026-12-09) keeps the height rule honest and states the fact while the shed is drawn.

## How

- **Surface.** The shed is drawn with the vanilla net tool (the hub's Hazards family opens it). That tool has no fact surface of
  ours, so the line is one `StringTooltip` in the mouse group, Warning color. It runs after `TempCostTooltipSystem` (Mod.cs, load
  bearing: `TooltipUISystem` clears the mouse group each frame, TooltipUISystem.cs:48-55). There is no hub change and no contract
  change.
- **What it reads.** Temp edges (Edge + Temp + PrefabRef + Curve, not Deleted) whose prefab carries the shed layer bit
  (`SnowShedSystem.IsShedPrefab`). The net tool creates them for the preview.
- **Hosts.** `Game.Net.SearchSystem`'s net search tree around the preview (+20 m). An edge counts when it is not Temp, Deleted or a
  shed. It must have a Composition. It must be a Road, a TrainTrack / TramTrack, or a PathwayComposition path. A tunnel (composition Tunnel
  flag) is left out, because it needs no shed. This is the debris test's own lookup (`SkiHazardSystem.ShedsOver`, in reverse).
- **Rule.** `SnowShedRules.HostOffset`: for each shed spine point (every 2 m), take the nearest host point in plan within the
  class half width. When its height differs by BandDyM or more, the point is "off". The off points can reach `OffShareMin` (a
  quarter) of the spine. Then the line names the most frequent host kind and the median height difference of its off points. A ramp
  or a crossing end stays under a quarter.
- **Text.** `SkiResort.ShedTooltip.ABOVE[Road|Track|Path]` / `BELOW[...]`, with `{HEIGHT}` from `DisplayText.Height` (m or ft by
  Options > Lengths and elevation). A fact, no how-to.
- **Cost.** A key over the Temp shed edges (entity, end points in cm, prefab) gates the work. The search and HostOffset run only when
  the preview changes. The text is rebuilt only when the key, the whole number or the units change. Each rebuild logs one
  `Shed [tooltip]` line.

## Gates

ResortBatch SH-10: HostOffset cases, the Mod.cs anchor, the six LocaleEN keys with {HEIGHT}, DisplayText.Height, the layer-bit lookup.

## Open

- A shed cannot follow the road onto its bridge: its earth wedge would hang in the air. It needs a deck piece (docs/research/1.2/R287.md).
  Until then the line only states the gap.
- The Replace mode (a flip) shows Temp shed edges too, so the line can show while a built shed is flipped. That is accepted, because
  it is the same fact.
