# Slider.tsx: stops, input, the C# echo and the Gameface layout

The slider sets the ticket price, the season pass, a run's snow gun and light spacing, and the tree density.

## Stops

The values are a list of stops in screen order, left to right, evenly spaced on the track. A list can be uneven in value (the spacing
ladder) or run from high to low (spacing: Off, 200 m ... 20 m), so the right end always means "more". The track position math is
`hubRules.sliderPos` / `sliderStopAt`, with oracles in test-hub-rules.

## Input

The player drags the thumb, or clicks the track and the thumb jumps there (a way in without a drag). The slider takes no keyboard input,
because the arrow keys move the game camera. It takes no wheel input, because the wheel scrolls the Runs view, and a wheel step on a run
would re-emit it.

## Writes and the echo

`onCommit` fires once, on release, and only when the stop changed. `onShown` gets the value that the slider shows: each stop while
dragging, then the asked value, then the value of C#. So a text line can show the value and its effect live without a trigger. An
example is the demand next to the price.

After a commit the slider shows the asked value until one of these events (`hubRules.pendingHolds`):

- C# sends the asked value back.
- C# sends any other value, because it clamped or refused the asked value.
- `PENDING_ECHO_MS` passes with no answer. A paused game echoes in up to 5 s, so a fixed 3 s hold would let the
thumb snap back. The price stepper behaves the same way.

## Look and layout

`heat` draws a demand-colored track (the price and the pass) in place of the accent fill. Gameface does not draw `<input type=range>`.
The thumb and the fill sit by percent inside a fixed box, so a value change never moves the layout. The track box is read once at mouse
down: a size read lags one drawn frame, but the row does not move during a drag.
