# SnowcatNight, SnowcatRoute and SkiGroomerSystem.Shed: the snowcats of the grooming sheds

All `Snowcat*.cs` files are pure. `tests/TrailBatch/SnowcatDrives.cs` runs the drives (TB-SR, TB-SN), and `SnowcatClear.cs` runs them among
things (TB-SC). `SkiGroomerSystem.Shed.cs` shows
them in the game. `SnowcatWindow` holds the hours (ResortBatch GM-14).

## What the player sees

- One snowcat for each bought groomer. By day it stands on the apron before its own bay, with a lit lamp above the door in the evening.
- 30 game minutes after the last chair it drives out: half an hour after sunset, or 22:30 with night skiing. It grooms its trails one after another. It is
  back by 8:00.
- While a guest still skis in its ski area it stays in, until 2 h 6 min after the last chair at most. Its drives are made after the wait,
  for the time that is left. A guest who skis later does not send it home.
- A trail without a way over the snow keeps the machine of `SkiGroomerSystem.cs`, which appears on it. Cat tracks keep theirs too, except
  on a night when a snowcat of a shed drives over them.
- During the grace of an older city, the snowcats only stand at their shed. The trails have their machines as before.

## From the plan to a drive

`GroomCapacityRules.Tours` gives the stops and `Drive` gives the ways between them. `SnowcatNight.Draw` turns one tour into one route:

1. Straight out of the bay for 9 m, so the tail passes the neighbor's nose.
2. The ways, 3 m right of the middle. So two machines pass each other.
3. The lanes of each trail (`AddWork`): up on the right half, down on the left half. Each turn is then half the trail wide.
4. Home to a line 20 m or more before its bay. It then backs into its bay, nose to the road.

Each turn between two lanes comes from `SnowcatTurnPlan`. It tries curves with a radius of 3.4 m, and turns on the spot, as a machine on
tracks can do. The fastest turn that touches nothing wins.

A vehicle follows that line by pure pursuit (`SnowcatTrace`): it steers to a point 8 m ahead, and its bend has a limit. So nothing jumps or
spins, whatever the line does. `SnowcatRoute` then gives each point a speed and a time.

Two or more machines on one trail take one stretch after another. Lanes side by side do not work: their turns touch.

## Obstacles

The machine is 8.92 x 5.3 m with its blade. It keeps 0.6 m of air to everything solid. Four steps make that true:

1. `SnowcatSpace` holds all boxes in a grid. `SnowcatThing` makes the boxes of one prop: a mast is its foot, a high gantry its two legs. A
   thing that begins 3.4 m above the snow is driven under. A thing lower than 0.35 m is driven over. A tree is its trunk and the inner crown.
2. `SnowcatLane` reads a trail in rows 4 m apart. Each row knows which offsets are taken. The line of a lane swings around them at 1 in 8.
   It stays aside when the next thing comes within about 120 m. So guns along an edge give one smooth line and not a wave.
3. Off the trails `SnowcatSpace.Way` searches the way over squares of 2 m, within 24 m of the straight line.
4. `SnowcatMend` looks over the finished route with the real outline. Where something still touches, it searches a new piece of way.

More rules:

- A halfpipe is two walls beside a flat of 6 m. The machine drives along the flat. A lane beside the pipe is used where it fits.
- A lift that runs along the trail is taken space too. A lift that crosses is driven under.
- In a row without room the machine goes 0.45 m closer to the things, and up to 1 m over the trail's edge. When that is not enough, it takes
  the middle. The row counts as narrow, and the log names the number of such trails.
- A closure rope is only its two poles. The machine drives through the rope.
- A snow shed is not an obstacle: the way goes under or over its roof.
- On 40 random nights with 200,000 things (1,040 km) nothing is touched where the trail has room. With only the buildings known, as before,
  the same nights touch things for 33 km.

## Speed and time

The clock is the render clock: a game hour is 182 s. The window is 2,730 s long for a sunset at 16:30, and 1,729 s
with night skiing. It always ends at 8:00.

- Each machine drives as slowly as the window allows: from 3.3 m/s to 6.4 m/s (23 km/h, the top speed of a real one).
- When that is not enough, it drives fewer lanes, then only the middle part of each trail, then fewer trails.
- On 60 random resorts (291 machines) no trail was left out.

This is the picture only. The snow model grooms by the plan, not by where a machine is.

## Two machines in one place

`Start` sets the departures one after another. Each machine tries departures 12 s apart until it meets nobody all night. When no departure is free,
it drives up to 15 % faster. When that fails too, it waits on its way. The machines of a shed are planned to come home 30 s apart. On the
60 random resorts none meet.

## A load in the night

A drive is a function of the city and the clock. So nothing is saved. The input order and the entity numbers do not matter (TB-SN6).

- After a load in the window no snowcat shows until the night is made. It then appears where it belongs.
- The plan waits for the trails' ratings. The closing time waits for the first pass of the ski day. The snow waits for its first pass.
  These need a running clock. A city that stays paused after a load at night shows no snowcats until it runs.
- A few inputs may differ from the evening: a trail that got snow, or a closing that changed. Then the drives differ a little.

Things that change in the night do not change the drives. A gun, a sign or a rope that comes after the plan is not avoided before the next
evening. A load makes the plan again with what stands then.

A shed that is placed in the night, and a groomer that is bought then, go out from the next night on. A changed plan too. A moved or removed
shed loses its drives at once.

## Cost

- The drives are an iterator (`Steps`). The system runs it for 0.35 ms a frame at most. The largest step takes under 0.25 ms in the host.
  A night without things takes under 40 ms, and one among 9,000 things up to 200 ms. That is up to 600 frames.
- The search for things takes one 512 m square in two frames: the buildings, then the rest. It waits for the jobs that write the search tree.
- The `[night]` line in the log gives the real numbers: frames, total and the worst frame.
- A machine writes its pose by distance, as the others do. A parked one only every 900 passes.

## Not solved

- The parked machines have their work lights on at night. The light belongs to the prefab, so it is on for all or for none.
- A shed at a street: the snowcat drives over the street to the snow. The traffic does not see it.
