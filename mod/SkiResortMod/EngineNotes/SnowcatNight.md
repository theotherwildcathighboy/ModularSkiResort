# SnowcatNight, SnowcatRoute and SkiGroomerSystem.Shed: the snowcats of the grooming sheds

`SnowcatNight` and `SnowcatRoute` are pure. `tests/TrailBatch/SnowcatDrives.cs` runs them (TB-SR, TB-SN). `SkiGroomerSystem.Shed.cs` shows
them in the game. `SnowcatWindow` holds the hours (ResortBatch GM-14).

## What the player sees

- One snowcat for each bought groomer. By day it stands on the apron before its own bay, with a lit lamp above the door in the evening.
- 30 game minutes after the last chair it drives out: 17:00, or 21:30 with night skiing. It grooms its trails one after another. It is
  back by 8:00.
- A trail without a way over the snow keeps the machine of `SkiGroomerSystem.cs`, which appears on it. Cat tracks keep theirs too, except
  on a night when a snowcat of a shed drives over them.
- During the grace of an older city, the snowcats only stand at their shed. The trails have their machines as before.

## From the plan to a drive

`GroomCapacityRules.Tours` gives the stops and `Drive` gives the ways between them. `SnowcatNight.Draw` turns one tour into one route:

1. Straight out of the bay for 9 m, so the tail passes the neighbor's nose.
2. The ways, 3 m right of the middle. So two machines pass each other.
3. The lanes of each trail (`AddWork`): up on the right half, down on the left half. Each turn is then half the trail wide.
4. Home to a line 20 m or more before its bay. The turn there is a Dubins curve (two bends and a straight, or three bends). It then backs
   into its bay, nose to the road.

A vehicle follows that line by pure pursuit (`SnowcatTrace`): it steers to a point 8 m ahead, and its bend has a limit. So nothing jumps or
spins, whatever the line does. `SnowcatRoute` then gives each point a speed and a time.

Two or more machines on one trail take one stretch after another. Lanes side by side do not work: their turns touch.

## Obstacles

- Buildings, stations and towers of 5 m or more come from the static search tree (`SkiCarrierSystem.StandingBoxes`), as boxes in plan.
- On a trail each 8 m cell knows which offsets are taken. The machine takes the free offset nearest to its lane.
- Off the trails the way goes around the corners of the boxes that are in it (`Join`).
- A lift that runs along the trail is taken space too. A lift that crosses is driven under.
- With no free way at all it drives straight on.
- Trees, signs, snow guns and park features are not avoided.

## Speed and time

The clock is the render clock: a game hour is 182 s. The window is 2,730 s long, or 1,911 s with night skiing.

- Each machine drives as slowly as the window allows: from 3.3 m/s to 6.4 m/s (23 km/h, the top speed of a real one).
- When that is not enough, it drives fewer lanes, then only the middle part of each trail, then fewer trails.
- On 60 random resorts (291 machines) no trail was left out.

This is the picture only. The snow model grooms by the plan, not by where a machine is.

## Two machines in one place

`Start` sets the departures one after another. Each machine tries starts 12 s apart until it meets nobody all night. When no start is free,
it drives up to 15 % faster. When that fails too, it waits on its way. The machines of a shed are planned to come home 30 s apart. On the
60 random resorts none meet.

## A load in the night

A drive is a function of the city and the clock. So nothing is saved. The input order and the entity numbers do not matter (TB-SN6).

- After a load in the window no snowcat shows until the night is made. It then appears where it belongs.
- The plan waits for the trails' ratings, the closing time waits for the first pass of the ski day, and the snow waits for its first pass.
  These need a running clock. A city that stays paused after a load at night shows no snowcats until it runs.
- A few inputs may differ from the evening: a trail that got snow, or a closing that changed. Then the drives differ a little.

A shed that is placed in the night, and a groomer that is bought then, start with the next night. A changed plan too. A moved or removed
shed loses its drives at once.

## Cost

- The drives are an iterator (`Steps`). The system runs it for 0.35 ms a frame at most. The largest step takes under 0.1 ms in the host,
  and a whole night under 15 ms.
- The search for buildings takes one 512 m square a frame. It waits for the jobs that write the search tree.
- The `[night]` line in the log gives the real numbers: frames, total and the worst frame.
- A machine writes its pose by distance, as the others do. A parked one only every 900 passes.

## Not solved

- The parked machines have their work lights on at night. The light belongs to the prefab, so it is on for all or for none.
- A shed at a street: the snowcat drives over the street to the snow. The traffic does not see it.
