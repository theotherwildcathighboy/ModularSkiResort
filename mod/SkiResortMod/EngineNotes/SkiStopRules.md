# SkiStopRules, SkiRestSpots: a break at the side of a trail

Some skiers stop at the edge of a trail for a moment, alone or in a group, and ski on. Three files share the work:

- `SkiRestSpots` finds the places. It runs on the worker of `SkierClearSystem`, after a change on the runs.
- `SkiCarrierSystem.Rest.cs` decides on the main thread, once per trail and skier, who stops and where.
- `SkiStopRules` moves the skier inside `MoveJob`: line, speed, the turn of the skis and the body are functions of the arc.

## Places

A place is a stretch of the edge for up to 5 skiers, 2.2 m apart, one above the other. `SkiRestSpots.Of` accepts it when:

- the trail is at least 16 m wide there
- it is 130 m from the top, 170 m from the end and 140 m from the last place
- nothing stands within 1.6 m of the skiers, or within 0.8 m of the edge on the 32 m before and after them
- no road, path, track, waterway or snow shed lies within 7 m
- no other run lies closer than 4 m
- the skiers around it ski their plain lines (no `ClearSection` within 45 m), so a stop never sits at a jump, a halfpipe or a rail

The roads and tracks come from the net search tree through `ThingsJob` (`WantWays`). A new road alone does not start a new reading. The
hourly one finds it. The main thread adds the rules that change more often: 25 m from a lift station, no fork inside the ramps, no bowl.

## The way

The skier's offset eases to the edge over 32 to 90 m (`Share`, the same curve as the way past a thing). It brakes with 1.8 m/s2 and
creeps the last bit with 0.5 m/s, so the arc never stands still before the stop. Over the last 4.5 m the skis turn across the slope,
toward the middle of the trail. Over the last 1.2 m the body rises. A skier stands 0.4 m inside the edge, and the lines of the others
end 1.5 m inside it. So a stop takes no room from the trail. A skier whose own way over or back meets a `ClearSection` does not stop
(`WayFree`).

## The slots

The first who comes stands lowest, and each next one stops above the last. So nobody skis through the ones who stand (test TB-RS3).
Who starts first does not always come first, because each skier has its own turns. So a skier who joins a group has no slot yet and skis
its own line. 111 m before the place (`GateM`, before anybody eases over) `Give` works out when each skier of the group comes there. It
follows the skier's real line (`TimeTo`, right within 0.5 s in the test). Who comes earlier gets the lower slot. The next one comes at
least 1 s later. It brakes softer for that. Who cannot do that does not stop.

The time at the start of a trail is only a guess (`EtaS`, at most 8 s off in the test). It decides whether joining makes sense. At the
gate the real time counts: the group's time starts from it, and who comes too late for the group skis on.

`RestGroup.Count` counts anew every frame who is there or on the way. So a skier who takes a fork, is caught or is gone holds no place and
makes nobody wait. A cheer needs two who stand there.

## Who

- 25 of 100 skiers who start a trail with a free place open a group. 60 of 100 join a group on their way.
- A party stops as a whole in 35 of 100 cases. Its first member decides, and the others read the answer (`m_PartyRests`). A member
  who would come too late for the others does not join. A member who starts after the others opens no group. The group waits for its last member as long as the first one may stand (40 s).
- A group stands 14 to 22 s of movement, about 5 to 7 game minutes. Then the place is empty for 30 s.
- No break: a patroller at work, less than 20 game minutes before the end of the ski day, a trail that is closed or dark.
- When a trail closes or goes dark, `RestEvents` sends everybody on in the same frame. Who stands takes its stance first and goes after 2 s. Who fell gets up first.
- When the trail gets another shape under them, `KeepRest` leaves them where they are and sends them on in the same way.
- When only the places change (`RestsMoved`), a group at a place that stays goes on. A new place within 40 m of an old group stays empty until
  that group is gone.

Nothing is saved. A load puts every skier back on its line from where it stands (`KeepPlace`).

## The body

A skier shows `Male_Idle` or `Female_Idle` through the blend slot (`SkiPoseRules.Stand`). Both clips of a blend play at one clip time. So
the squat waits at frame 36, where it stands upright, and Idle plays only at weight 1, up to frame 62 and back. From frame 68 on a hand
comes up and would leave the pole. A boarder keeps its bent stance: its blend slot is in use, and in every other clip the feet stand
closer than the bindings.

## Falls

Now and then a skier falls at such a place and gets up again. Nobody is hurt, and nothing else in the city hears of it.

How often per trail:

- a trail below its level: 1 in 100
- a trail at its level: 1 in 25
- a harder trail: 1 in 8

A fall takes a free place for itself. So all rules above hold: no lift ramp, no halfpipe, no road, no line of others. A party stops
beside the one who fell and goes on with it.

The skier brakes with 5 m/s2 and goes down over the last 5 m. It ends with the skis across the slope and the hill on its left.
`Ground_SitDown` puts the left hand on the ground, and no clip can be mirrored. The body lies 38 deg toward the hill, the skis edge
15 deg. The clip gives only frames 0 to 19: from frame 20 on the feet leave the skis. It sits 2.6 to 4 s and gets up with the clip played
backward. The poles lie flat on the downhill side (`RiderGearRules.LyingPoles`).

A boarder never falls: in this clip its feet would stand between the bindings.

## Cheers

Half of the groups of two or more cheer in the last 4 s of their stop. A party always does when the one who fell is up. Both arms go up
with `Mood_Celebration`, frames 28 to 44, twice down and up, while the poles stand in the snow. The second clip of a blend changes only at
weight 0, so Idle fades first. The skiers of a group cheer one after another, because each leaves 0.7 s after the last.

The game has no clip that waves, and the arms cannot move alone. A cheer at the end of a trail would need a stop at the lift line, so there
is none. A boarder stands by and does not cheer.

## Traffic and cost

`SampleTraffic` leaves out the skiers who stand, so a break makes no trail crowded. In `MoveJob` a stop adds a few curve evaluations. On
the main thread a skier without a stop costs one compare a frame. `Give` runs once per skier with a stop.
