# Translating Modular Ski Resort

`en-US.json` lists every text the mod registers: each key and its English string. Version 1.0 ships English only. The game
does not load other languages from this folder yet. That comes in a later patch, so we keep a translation sent now until then.

## How to translate

1. Copy `en-US.json` to `<locale-id>.json`, using the game's locale id (`de-DE`, `fr-FR`, `es-ES`, `ja-JP`, ...).
2. Keep every key exactly as it is. Translate only the value on the right of each key.
3. Keep placeholders such as `{N}`, `{NAME}` or `{PCT}` unchanged. You may move them to fit your grammar.
   Keep icon tags such as `<icon:green>` or `<mark:open>` unchanged too. You may move an `<icon:...>` tag, but keep a `<mark:...>`
   tag at the start of its sentence.
4. Keep numbers and units (`km`, `m`, `%`) as they are, unless your language writes them differently. Keep key names such as
   `Ctrl+Shift+G`.
5. Translate every value. Do not delete keys.
6. Chirps (`SkiResort.Chirp[...]:0`, `:1`, ...) are variants: the game picks one at random. Keep `{LINK_1}` (the lift, ski
   area or citizen the chirp links to). You may write more or fewer variants than English (at least two, numbered from 0
   with no gap). Then copy `en-US.indexCounts.json` to `<locale-id>.indexCounts.json` and set each count to your number of
   variants.

The file is plain UTF-8 JSON, one key per line. Any text editor works.

## Regenerating the template

`en-US.json` and `en-US.indexCounts.json` are generated from the English dictionaries in the mod source. Never edit them
by hand:

    node tools/export-locale.js           write locale/en-US.json and locale/en-US.indexCounts.json
    node tools/export-locale.js --check   exit 1 when a file is out of date

The check runs in CI and in `tools/preflight.ps1`, so a change to an English text fails the build until you
regenerate the file and commit it.
