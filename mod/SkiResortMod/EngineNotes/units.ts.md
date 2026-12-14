# units.ts: slopes, unit options and run grading in the hub

## Slopes

Slopes show as degrees with one decimal. Vanilla `Unit.Angle` drops a trailing ".0", so the hub formats them itself. The data stays in
grade / percent. It converts only where the hub shows it.

## Units

Each of the mod's unit Options has Auto, which means the game's setting. C# resolves the choice, and the hub reads it from the binding
`displayUnits` (UNITS bits, `unpackUnits`). The options are:

- Lengths and elevation: length, height, area, earthwork, line speed.
- Weather: temperature, snow depth.
- Slope: degrees or percent.

Lengths, heights, areas and temperatures still go through vanilla's formatter (`Unit.Length` / `Height` / `Area` / `Temperature`),
given the chosen unit system (`unitSettingsFor`, parts.tsx `unitLoc`). What vanilla has no format for (hectares, line speed, snow
depth) converts here, with a metric and an imperial locale entry each.

## Grading

The grading scheme picks North American or European names, markers and icons (`GRADE_SCHEME`, binding `gradeScheme`). It changes only
what the hub shows. A European variant of a text is the same key plus "@EU" (`EU_SUFFIX`) in LocaleEN.cs and in hubText.ts `EU_TEXT`, and
`schemeEntry` picks it. The European scheme has its own limits on the crux grade (`euClassOf`): green, blue, red, black piste, ski
route. Green and blue are one band (SlopeBand Green), so they score the same.
