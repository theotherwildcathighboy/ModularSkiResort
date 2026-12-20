# StationLvIconSystem: how the stale "low voltage not connected" icon is removed from a wired lift station

The reason a wired station shows the icon at all, with its decompile citations, is in the `StationLvRule.cs` header. This note covers
how the system removes it. Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## The poll

Every PollFrames sim frames (Game mode), the system checks each of our stations that carries the icon (the icon prefab comes from
`ElectricityParameterData`, ConnectionWarningSystem.cs:2366). For a station with a wire on its LV stub (`StationLvRule.Classify`), it
queues `IconCommandBuffer.Remove(station, icon prefab, the icon's own Target)` through `IconCommandSystem`. `ConnectionWarningSystem`
itself issues the same command (:2390), and the remove matches on prefab + target (IconCommandSystem.cs:157). Nothing else is written.

An unwired station keeps one icon and loses the others: vanilla adds one icon per LV target, which stacks two identical icons over a lift
(`StationLvRule.IconsKept`).

## Why a poll

Vanilla adds the icon again only when it evaluates the station again, that is, when the station or a sub-net is Updated
(`CollectOwnersJob` :63-140). The next poll then removes it again.

## Stations from the census (r248)

The poll takes its stations from `LiftCensusSystem.StationArrays(requireSubNet: true)` and skips a station without an IconElement
buffer (the icon query's own filter, through a read-only BufferLookup). Before r248 it walked every building with icons and a sub-net
every 64 frames (`ToEntityArray` + a PrefabRef copy). While the census is not current (not armed, not built this load, a build
pending), StationArrays reads the icon query instead, as before. A lift with no LV wire still shows one icon.

## Phase

GameSimulation. The phase is not load-bearing, because `IconCommandSystem` consumes the commands at ModificationEnd
(SystemOrder.cs:271).
