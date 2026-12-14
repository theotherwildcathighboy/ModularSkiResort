# iconText.tsx: the three icon layouts and the Gameface text quirks they work around

## Scope

Icons appear only in structured lines (the receipt's missing lines, counts), in defining marks and in lists of run ratings. Prose stays
words.

## Three layouts, by risk

- Line (IconText `line`, `MissingLine`, the legend rows): one flex row that never wraps, made of text boxes and fixed-size `<img>` items.
  It uses only proven Gameface primitives, because the hub's rows already mix `<img>` and text boxes.
- Hanging mark (`<mark:NAME>` at the start of the text or of a sentence): a flex row of [icon | text box that wraps]. It uses no inline
  layout.
- Paragraph with icons (`<icon:NAME>` inside a wrapping sentence): `<p cohinline>`, the vanilla FormattedText path (installed
  `index.js@647337`). It is unproven inside a cs2/ui Tooltip portal, so hubIcons.ts `iconMode()` switches it off there. The sentence then
  shows its word form.

## Spaces

- Glue rule: a tag and the next word or punctuation sit in one nowrap span, so an icon never starts a line alone.
- Space rescue (inline layout only, `hubRules.iconInlinePieces`): Gameface drops the leading ASCII space of a text run that follows an
  inline element. That space is rendered as U+00A0 inside a glue run, or it moves to the end of the glue run before it. The strings in
  the locale stay ASCII.
- Number and unit (`hubRules.unitNbsp`): the shown text has U+00A0 between a number and its unit ("376 m"), in every mode.

## Fallback and tooltip use

The word form is the fallback for an unknown NAME (reported once), an image that fails to load, iconMode "words" and every
`renderString` use. IconText carries `renderString` (the word form) and `propsAreEqual`, so it may be a `<LocText>` argument
(check-bundle R19). It also carries `iconKeySource`, so the tooltip key (iconKey.tsx, added by parts.tsx `Tip`) finds it in a tooltip
body.
