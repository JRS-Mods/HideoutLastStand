# Translating Hideout Last Stand

The mod shows everything in the language the game is set to. If it has no file for that language, it uses English. Anyone can add a language: you need a text editor and the game, and nothing has to be built.

## The two files

Each language has two files, named with the game's own code for the language:

| What's in it | In the game folder | In this repository |
| --- | --- | --- |
| Everything you see in the game: the HUD, menus, settings, notices | `BepInEx\plugins\HideoutSiege\locales\<code>.json` | `locales/client/<code>.json` |
| Messages in your mail, and the names of what you build | `SPT_Runtime\user\mods\HideoutSiege.Server\locales\<code>.json` | `locales/server/<code>.json` |

The codes are the game's own:

| Code | Language | Code | Language | Code | Language |
| --- | --- | --- | --- | --- | --- |
| `ru` | Russian | `pl` | Polish | `po` | Portuguese |
| `ge` | German | `cz` | Czech | `tu` | Turkish |
| `fr` | French | `sk` | Slovak | `ro` | Romanian |
| `es` | Spanish | `hu` | Hungarian | `ch` | Chinese |
| `es-mx` | Spanish (Mexico) | `it` | Italian | `jp` | Japanese |
| | | | | `kr` | Korean |

## Starting

**Without the repository:** copy `en.json` in each of the two folders to `<code>.json` (for example `ru.json`), then translate it.

**With the repository:** run `python tools/locales/translate.py <code>` from the repository's root. It makes both files with every line, in English, ready to translate. If they're already there, it keeps what you've translated, adds any lines the mod has gained (in English) and takes out lines it no longer uses. Run it again for each new version.

## Translating

Each line looks like this:

```json
"gear.noRoom": "No room",
```

- Translate only the right-hand side. Leave the name on the left as it is.
- Keep every `{0}`, `{1}` and so on: the game puts a number or a name there. You can move them to wherever your language needs them, for example `"{1} из {0}"`.
- Keep the quotes and commas, and write `\"` for a quote mark inside a line. Save the file as UTF-8.
- Lines written in capitals in English (the big messages across the screen, the HUD) can be in capitals in yours too.
- Try to keep about the English length: the HUD and the buttons have only so much room.
- You can leave a line out, or leave it in English: it's shown in English.
- The names of items, traders and maps come from the game itself, so they're already in your language.

## Seeing it in the game

Set the game to your language (Settings, Game, Language). The mod reads your client file again within a second of you saving it, so you can keep the game running, change a line and see it change. The server file is read when the server starts, so restart the server to see those lines.

The BepInEx log (`BepInEx\LogOutput.log`) helps:

- `Language: ru (312 of 517 lines; the rest in English)` says your file was read.
- `Couldn't read locales\ru.json, so it's in English` means the file isn't valid JSON (often a missing quote or comma). The message says where.
- `"..." in locales\ru.json doesn't fit what goes in it: in English` means that line has a `{2}` (or another number) the English hasn't got. It's shown in English until it's fixed.

## What's left to do

`python tools/locales/check.py` checks every language's lines against the English and says how many each has translated. `python tools/locales/check.py <code>` also lists the lines still in English. A line that's the same in your language as in English (a name, a number) shows up there too; that's fine.

## Sending it in

Open a pull request with your two files in `locales/client/` and `locales/server/`, or post them on the mod's page. Say which version you translated, so new lines can be added for you later.
