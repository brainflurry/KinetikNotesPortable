# Kinetik Notes Portable: what is different

Kinetik Notes Portable is a modified version of Kinetik Notes 3.0.0
(<https://github.com/WastedDesigner/KinetikNotes>, GPL-3.0-or-later,
© 2026 Akila Sella Hennedige). The modifications were made in December 2026
and are released under the same licence. The first commit in this repository
is the unmodified 3.0.0 source; every later commit is a change.

## What it does differently

| | Kinetik Notes 3.0.0 | Kinetik Notes Portable |
|---|---|---|
| Settings, layout, error log | `%APPDATA%\KinetikNotes` | `Data` folder beside the exe |
| Notes folder | An absolute path, picked on first run; falls back to `Documents\Kinetik Notes` | Kept exactly as typed: relative, absolute, or with `%VARIABLES%`. Default `Notes`, beside the exe |
| Registry | Reads `HKCU\Software\KinetikNotes` once (2.x import); writes the `Run` key for Start with Windows | Never touched. Both features are removed |
| Layout file | One per notes folder, named from its absolute path | One per configured folder **per computer**, named from the folder as typed |
| Notes folder can't be reached | Folder picker; the pick overwrites the setting | Stops and asks: Retry, Choose another folder, Quit |
| Exe and names | `KinetikNotes.exe` | `KinetikNotesPortable.exe`; runs side by side with the original |
| New note file names | The note's title | A pattern set in Settings. Default: date, time and computer name |
| Hotkeys | Fixed: Ctrl+Alt+N, Ctrl+Alt+Space, Ctrl+Alt+L | Configurable in Settings |

## The app folder

```
KinetikNotesPortable.exe
Data\
    settings.json
    layout-<folder>-<COMPUTER>.json
    error.log            (only if something went wrong)
Notes\                   (unless you set another folder)
```

The app works out where it is from its own exe every time it starts, so the
folder can be moved, renamed, put on another drive or kept in a synced folder.
It needs to be somewhere it can write to.

## The notes folder

Set it in Settings, or in `Data\settings.json` as `Folder`. Three forms work:

| You type | It points to |
|---|---|
| `Notes` or `.\Notes` | `Notes` inside the app folder |
| `..\..\Documents\Notes` | Two levels up from the app folder, then `Documents\Notes` |
| `C:\folder1\folder2\Notes` or `\\server\share\notes` | Exactly that |
| `%OneDriveConsumer%\Documents\Notes` | The variable is filled in on each computer |

The setting is always saved exactly as typed, never as the full path it
points to. A folder that doesn't exist yet is made. If it can't be reached
(a missing drive, a variable this computer doesn't have, a synced folder that
isn't there yet), the app says so and waits; it never switches to another
folder by itself.

## Layout is per computer

Where each note sits, whether it is shown, rolled or pinned, its group and its
N° number are kept in one layout file for each computer. Two computers running
the same synced copy never write the same layout file. Moving the app folder
on one computer keeps every position. The first run on a different computer
starts with notes at their default positions.

## Names of new notes

New notes are named from a pattern set in Settings under New notes. It is
stored as `NoteName` in `Data\settings.json`. The default is
`$Y-$M-$D_$H$N$S_%COMPUTERNAME%`, which gives names like
`2026-12-14_140925_IT-18688-DIR.md`.

| Token | Becomes |
|---|---|
| `$Y` | Year, 4 digits |
| `$M` | Month |
| `$D` | Day |
| `$H` | Hour, 00-23 |
| `$N` | Minute |
| `$S` | Second |
| `$T` | The note's title |
| `%COMPUTERNAME%`, `%USERNAME%` | Any other `%VARIABLE%` from the environment. An unknown one is left out |

`$T` on its own gives the original behaviour: the file is named after the
note's title. If the name is already taken, ` 2`, ` 3` and so on is added.
Existing notes are never renamed.

## Hotkeys

The four global hotkeys are set in Settings under Keys, and stored in
`Data\settings.json` as `NewNoteKeys`, `ShowHideKeys`, `QuickNoteKeys` and
`LibraryKeys`.

- Make a new note: Ctrl+Alt+M
- Show or hide the notes: Ctrl+Alt+N
- Quick note: Ctrl+Alt+Space
- Library: Ctrl+Alt+L

Make a new note opens a new note straight on the desktop, ready to type in.
Quick note opens a small capture window with colour, pin and reminder options.

Click a key box and press the combination. Backspace or Delete puts the
default back, and Esc cancels. Untick the box to turn that hotkey off. A
combination needs Ctrl, Alt or Win, except the function keys F1-F24, which
can be used alone. If another program already uses a combination, the tray
icon's tooltip says so.

## Themes

The five original themes are unchanged. Runner cool is the one addition: it
is the same as Runner dark, with the yellow accent replaced by blue (#2A5DA1)
and white text on the blue blocks. Choose it in Settings under Look.

## Starting with Windows

There is no "Start with Windows" setting, because that needs something written
outside the app folder. Start the exe from whatever already runs at sign-in.

## Requirements

Windows 10 or 11 (64-bit) with the .NET 10 Desktop Runtime (x64) installed.
The exe does not carry the runtime with it.

## Settings from the original

Nothing is imported from `%APPDATA%\KinetikNotes`. To use notes you already
have, set the notes folder to where they are.
