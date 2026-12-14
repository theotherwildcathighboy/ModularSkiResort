# RunLabelRules: how the run-name labels fade, color, fit and scale

`RunLabelRules` is the pure part of `SkiRunLabelSystem`. It holds the zoom fade, the band colors, the text clean-up and the size and
distance rules of the run-name labels. Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## Fade

`FadeAlpha` is 0 below ZoomHideBelowM and above ZoomHideAboveM. It is also 0 for a zoom that is not a positive finite number. Between
those limits it ramps linearly. It reads the same camera zoom as the piste map (`IGameCameraController.zoom`, `PisteMapRules.WidthScale`).
`AlphaStep` quantizes the fade to AlphaSteps (0 = hidden). The system rewrites vertex alpha only when the step moves. `NamesShown`
follows the vanilla district panel's name toggle (the DistrictVisibilityMode of the city district row). Only Marker hides the names.

## Color

`BandRgb` gives the piste-map fill colors of `SkiPisteMapSystem.s_Fill` by catalog `RunRow.Band` (-2 cannot be rated, up to 4 double
black). In European grading it uses the class of the band and the crux grade (`DisplayUnits.EuClassOf`).

`VertexByte` is the band color as the overlay text material reads it. That material takes vertex colors as LINEAR values. Measured: the
European red 214,48,40 drew as a salmon 236,120,110. That is exactly the sRGB encoding of those bytes read as linear. So the label hands
the material the linear form of the sRGB color, and the name draws in the piste map's own color.

## Text

`CleanText` removes TextMeshPro mark-up characters ('<', '>') and control characters. So a run named "<b>x" cannot become mark-up.

## Placement and fit

`AcrossAt` finds the clear width across the run at its label (`ChordAt`, perpendicular to the text). It also finds the spot halfway
between the two sides, so the name sits in the middle of the trail. A label with no direction faces the camera. It may turn any way on
screen. So its width is twice the distance to the nearer side, the least over AcrossDirections directions.

`FitLabel` gives the label's scale: the zoom scale, capped to the run's extent along the text (`FitScale`) and to the width across. The
text height plus a GapFraction gap on each side must fit between the inner edges of the piste map's outline (StrokeInsideM). Under
MinFitFraction of the zoom scale the label hides, because the trail is too narrow on screen for its name. Otherwise, names on narrow
trails in wide views smear into the outlines. A hidden label needs FitHysteresis more room to show again. So it does not blink while the
camera moves at the limit.

`Place` and `FitLabel(profile)` handle bends. The text is a straight bar up to some 100 m long. So the room at its middle is not enough on
a bending trail, where the name would run over its dashed outline. `AcrossProfile` samples the room on both sides of the text's center
line along its whole length. The fit keeps every covered sample clear. A spot off the run would put the name on its outline. Such a spot
moves to the run's deepest point (`DeepestPoint`). A sound ring with no spot on it hides the name.

## Scale against vanilla

`NameScaleK` is the run name's factor on vanilla's label scale (`AreaUtils.CalculateLabelScale`). Game 1.6 used `sqrt(d x 0.001)`. Game
1.7 uses `(0.03 + min(d, 2100) x 0.001222) x saturate((6500 - d) / 500)` (Game.Areas/AreaUtils.cs:127-132). A name keeps its size on
screen out to 2100 m and fades out from 6000 m to 6500 m. The factor matches the 1.6 name size at MidZoomM (VanillaLabelScale,
OldLabelScale). `PlanNameScaleK` does the same for the planner's labels.

`PlayerNameScale` is the player's district name scale (`Game.City.DistrictVisibilitySetting.m_NameScale` of the city district type). The
district panel's slider sets it. It multiplies both factors, as vanilla multiplies the district names (AreaBufferSystem.cs:543). It is
clamped to the panel's 0.5..2 (`DistrictVisibilitySection.OnSetNameScale`). Anything that is not a positive number gives 1.
