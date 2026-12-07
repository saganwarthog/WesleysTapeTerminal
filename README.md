# Wesley's Tape Terminal

Replay Wesley Moons videotapes: `TAPES` lists unlocked videotapes, `TAPE <name>` spawns a copy to replay on the Galetry projector. Also works in chat as `/tapes` and `/tape <name>`.

Works with either tape name or moon name.

- A tape is listed once its moon is unlocked. Locked tapes show as `???`.
- The copy goes into a free inventory slot. With no free slot, nothing is spawned.
- The host needs the mod. So does every player who wants to use the commands.

## Config

`BepInEx/config/wesleystapeterminal.cfg`:

```
[General]
Enabled = true
ListOrder = Alphabetical   # or Table
ShowLocked = true
ScrapValue = 0             # value of a spawned copy, set by the host
```

`BepInEx/config/WesleysTapeTerminal.tapes.txt` is written on first use and can be edited:

```
Moon | Tape name (empty = same as moon) | Item to spawn
Crowd | Teach the disloyal | Teach the disloyal videotape
```

## Build

`build.ps1` builds the DLL and the Thunderstore zip into `dist/`. Set the game and profile paths in `WesleysTapeTerminal.csproj`.
