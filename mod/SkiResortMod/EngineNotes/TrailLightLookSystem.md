# TrailLightLookSystem: how the look of our mast and groomer lights reaches the renderer

`TrailLightLookSystem` writes the look of our run masts' and groomers' lights at every load onto our own prefabs. It changes no game
file and no prefab JSON, and nothing is saved. When the lights are on is decided elsewhere (`SkiDarkSignalSystem`,
`SkiNightLightSystem`). Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## What is written

- **SkiPisteFloodSource** (the masts' spot effect): its managed LightEffect gets the soft cone and the wash range (`TrailLightRules`:
  `m_InnerSpotPercentage`, `m_LightDimmer`, `m_Range`). Vanilla's LightCullingSystem rebuilds every light's render data from these
  managed fields each frame (Game.Effects/LightCullingSystem.cs:417-495, GetRenderDataFromLigthEffet).
- **The three mast prefabs** (SkiPisteFloodlight, Low and Tall; the stations' floods use the Low one): the Effect buffer rows of that spot
  get the fan (`TrailLightRules.SpotRotation` of `SpotYawDeg`: the side lamps turn up and down the trail) and `WashIntensity`.
- **The groomer** (`GroomerRules.PrefabName`): its SkiGroomerFloodSource rows get `GroomerRules.FrontLightIntensity` (the row ahead of the
  machine's middle, +z) and `RearLightIntensity` (the row behind it). The result is a strong work light ahead and a small one behind, not
  an hourglass.

## How a placed light picks up the Effect rows

The Effect rows are what EffectTransformSystem reads for an effect's local rotation and intensity when it places or re-places the effect
(Game.Rendering/EffectTransformSystem.cs:150, :167). The light color is scaled by `m_Intensity` (LightCullingSystem.cs:106). A placed mast
re-reads the rows on its next EffectsUpdated: `SkiNightLightSystem` stamps every run prop and station flood on its first pass after a
load. The writes are absolute (the same values at every load), so a second load changes nothing.
