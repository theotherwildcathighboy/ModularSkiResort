# TrailLightRules: why the run masts' light pools look hard, how the soft look and the wash fix it, and what it costs in lights

`TrailLightRules` holds the spot look of our run masts and the ground illuminance model. The host gates (tests/TrailBatch TB-Y6, TB-L)
and the CPU preview read that model. `TrailLightLookSystem` writes the look at a load. Engine citations are `File.cs:line` against the
Game.dll decompile baseline 1.7.0f1.

## The authored spot and its hard pool

Our run masts (SkiPisteFloodlight / Low / Tall, tools/shipped-prefabs.json) carry three SkiPisteFloodSource spots each. The spots hang
8, 12 or 16 m up, pitched PitchDeg below the horizon and aimed into the trail (`MastAimRules`). The prefab JSON keeps the authored
values. There, the spot's inner cone is 75 % of its 110 degree cone. So the light is flat over most of the cone and drops at its rim.

On bright snow that draws a flat white half oval with a hard rim. Its brightest spot is about 5 m from the mast and over-exposed. In game
this shows as hard-edged opaque white ovals ("fried eggs") lined up along the run and spilling into the forest.

## The soft look

The look keeps the cone, the range, the color and the dimmer. It narrows only the inner cone (SoftInnerPct). The range window is the
far guard: a 30 m range ends the pool near the far wall of a 30 m trail. The dimmer stays because a dimmer over 1 is not proven in HDRP.

With the narrow inner cone, the light falls off from the axis to the rim with no flat top. The brightest spot moves to about 10 m from
the mast, into the trail. It is about a third of the authored peak. `TrailLightLookSystem` writes the look onto our own effect prefab at a
load. Vanilla's `LightCullingSystem` reads these managed fields every frame (Game.Effects/LightCullingSystem.cs:417-495).

## The wash

Masts far apart on one wall, with three parallel spots each, light round pools with dark snow between ("polka dots" at night). So masts
stand every `TrailPropRules.MastSpacingM` (40 m) on alternating walls, and each mast fans its three spots. The middle spot points
straight across the trail. The outer two turn FanYawDeg up and down the trail. The side lamps sit 0.65 m left and right of the middle.
So the left lamp turns left.

The wash look reaches WashRangeM, and each spot burns at WashIntensity. That value is the prefab Effect `m_Intensity`, a plain
multiplier on the light color (LightCullingSystem.cs:106). `TrailLightLookSystem` writes the fan and the intensity into the Effect
buffers of the three mast prefabs at a load. The stations' SkiPisteFloodlightLow is one of them.

`Wash()` is the ground light of a straight lit trail under a mast layout. TrailBatch TB-L gates it (overlapping pools, no new hot spot)
and draws the before and after preview.

## Light count

Three spots a mast make 75 lights per km of lit trail. `LightCullingSystem` sorts every light by distance and keeps the nearest
maxLightCount (2048 by default, RenderingSystem.cs:125). So a far slope drops its lights first.
