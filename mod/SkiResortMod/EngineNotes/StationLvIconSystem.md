# StationLvIconSystem: how the stale "low voltage not connected" icon is removed from a lift station with a supply

The reason a wired station shows the icon at all, with its decompile citations, is in the `StationLvRule.cs` header. A station at a
road shows it too. Vanilla takes the road's layers as connected, but leaves the low-voltage layer out (ConnectionWarningSystem.cs:1897-1901,
the mask 0xFFFFFFE5). This note covers
how the system removes it. Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## The poll

Every PollFrames sim frames (Game mode), the system checks each of our stations that carries the icon (the icon prefab comes from
`ElectricityParameterData`, ConnectionWarningSystem.cs:2366). For a station with a supply (`StationLvRule.Supply`), it
queues `IconCommandBuffer.Remove(station, icon prefab, the icon's own Target)` through `IconCommandSystem`. `ConnectionWarningSystem`
itself issues the same command (:2390), and the remove matches on prefab + target (IconCommandSystem.cs:157). Nothing else is written.

A station without a supply keeps one icon and loses the others (`StationLvRule.IconsKept`). Vanilla adds one icon per LV target, which
stacks two identical icons over a lift.

## Why a poll

Vanilla adds the icon again only when it evaluates the station again (`CollectOwnersJob` :63-140). It does so when the station or a sub-net
is Updated, or when its road connection changed. The next poll then removes it again. `LiftLineIconSystem` removes it on
the same frame, also while the city is paused. The poll stays for icons that come from a save or from any other path.

## Stations from the census (r248)

The poll takes its stations from `LiftCensusSystem.StationArrays(requireSubNet: true)` and skips a station without an IconElement
buffer (the icon query's own filter, through a read-only BufferLookup). Before r248 it walked every building with icons and a sub-net
every 64 frames (`ToEntityArray` + a PrefabRef copy). While the census is not current (not armed, not built this load, a build
pending), StationArrays reads the icon query instead, as before. A lift with no supply still shows one icon.

## No icon, no supply read

Most stations carry no such icon, and then there is nothing to remove. The poll leaves such a station before it reads the supply.
That read goes through the EntityManager and can wait for the game's Building jobs. In a city with 1.57 M entities the poll was one of
our three most expensive systems per frame.

## Phase

GameSimulation. The phase is not load-bearing, because `IconCommandSystem` consumes the commands at ModificationEnd
(SystemOrder.cs:271).
