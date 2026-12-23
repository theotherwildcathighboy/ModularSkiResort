# SkierClear: how skiers pass the things on a run

Files: `SkierClear.cs` (one skier, Burst), `SkierClearBake.cs` (one run, on a worker), `SkierClearSystem.cs` (finds the things),
`SkiCarrierSystem.Clear.cs` (hands the result to the move job). Gate: `tests/TrailBatch` TB-KC1 to TB-KC7.

## The idea

The place of a skier is a pure function of its arc on the run: its lane plus its S-turns. That stays so. A run has a short list of
sections. A section is a stretch with something in the way, and it names the free gaps beside the things. A skier takes the gap that the
middle of its own turns lies in. Its line there is `Track + Q + K * own`. `own` is its natural offset, `Q` moves its turns, and `K` makes
them smaller when the gap is narrow. No choice is stored and nothing is saved.

- **Ramps.** Before and after a section the line eases over with a quintic curve: 6 m of run for each meter aside, 25 to 90 m. Offset,
  speed and acceleration have no step. Two close sections share the room between them.
- **Spread.** Near a thing the lines close up in order. They are never put on one line. In a gap that is too narrow for its turns, a skier
  uses 72 % of the gap.
- **The edge.** A moved line bends softly at the usable width and never goes more than 1 m past it. The natural line never reaches that.
- **The run's end.** The shift fades with the lane over the last 40 m. Things that stand there can be touched.
- **A fork** cuts the end of a path. The gap choice does not read the end, so a fork moves nobody aside.

## Halfpipes

A halfpipe is two walls beside its flat. Its gaps are measured from its axis (a cubic fitted to it). So the way through follows a pipe
that is not parallel to the run. A skier whose turns lie between the middle lines of the walls goes in at the top. It stays on
the flat and comes out at the bottom. A skier farther out passes beside it, when at least 1.2 m are free there. A pipe on a run of about 42 m takes everybody.

- What stands within 50 m of a pipe follows it (`Lead`). The pipe decides the gap there, so a skier does not cross the run twice.
- A long row beside a pipe is parted. The skiers leave the pipe close together and go apart inside the same gap.
- A thing right behind the pipe parts the skiers to both sides, when both sides are near.

## Chains

Things less than 30 m after each other form a chain. `LeadAt` is how far a skier can move over between two of them. A skier for whom that
is not enough stays near its last way. The bake also makes a gap narrower when the way to the next gap is too short. So the move
begins before the first thing. Things less than 14 m apart are one row when a common gap of 1.8 m is left.

## The things

`SkierClearSystem` works after a change only: a run, a park feature, a sign, or an object that the player placed or removed. In any case it
reads again once a game hour. Each frame it schedules one 512 m square of the Burst job of the snowcats (`SkiGroomerSystem.ThingsJob`). A
worker makes the sections of all runs and compares them with the old ones. Only changed runs go to the carriers.

- A tree is its trunk (0.4 m). Snowcats keep clear of the whole crown, skiers do not.
- The rope between two closure poles is one box. It costs nothing in a frame.
- Own props are never saved and lie in no search tree. The park and sign systems name them.
- With an error, or when the layout guard switches the snowcat system off, the skiers ski their plain lines.

## When the things change

A skier beside a new jump must not snap aside. `TakeClear` compares the old and the new shift of each skier on that run, and stores the rest
as an ease (`EaseM`, `EaseSlope`, `EaseS`). It runs out over 45 m. After a load or an edit of the run, `KeepPlace` gives the same ease from
the place where the skier stands. So a loaded skier goes on from its saved place, although its line is another one.

## Cost

The host measures 0.27 us for the two poses and the ribbon offset of a skier without things. On runs full of things it is about 0.2 us more
(TB-KC1 fails at 0.5). A run without things costs one compare. The main thread does a few compares in a frame.

## For riding the features later

The list of `ParkFeatureSystem.StandingFeatures` has the kind, the size and the pose of each feature. The sections have the arc and the
sideways place. A skier who rides a feature needs a gap that leads onto it: one more `ClearGap` with a track, as the flat of a pipe has.
