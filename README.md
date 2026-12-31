# MoreCrew

Play **Don't Panic! It is Just Turbulence** with more than two people. Friend lobbies hold up to 8 players (adjustable from 2 to 16), and several people can share the Pilot or Tower role.

**[Download the latest version](https://github.com/EphraimSonnenberg/MoreCrew/releases/latest)**

> **For the best experience, everyone should install the mod.** Only the host needs it, and friends can join with the normal game, but these only work for players who have it:
>
> - Pilots get the same puzzles, so you can split them up.
> - When one pilot solves a puzzle, it's done for the other pilots too.
> - Pilots in the same seat don't block each other's view or push each other.

## Install

1. Download `MoreCrew-with-BepInEx.zip` from the link above.
2. In Steam, right-click the game → **Manage** → **Browse local files**.
3. Extract everything in the zip into that folder, so `winhttp.dll` sits next to the game's `.exe`.
4. **Linux / Steam Deck only:** right-click the game → **Properties** → **Launch Options**, and enter:
   ```
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```
5. Start the game. The first launch takes about a minute longer and needs internet, because the mod loader sets itself up.

Already using BepInEx 6 (IL2CPP)? Get `MoreCrew.zip` instead and extract it into the game folder.

## Play

Invite friends from the game's menu as usual. Once two people are in, more can keep joining until you start the flight.

- **Roles:** any number of people can pick the same role, but at least one Pilot and one Tower are always needed.
- **Puzzles:** pilots with the mod get the same set of puzzles, so split them up. When one pilot solves a puzzle, it's done for all of them.
- **Mistakes** count for the whole crew.
- **Voice chat** works as usual: everyone hears everyone.
- **Leaving:** the rest of you keep playing. If the last pilot or the last tower player leaves mid-flight, you go back to the menu.
- **Joining mid-flight** isn't possible. The lobby closes when you take off and reopens in the menu.

With exactly two players, flights play like the normal game. Random matchmaking always stays at two players.

## Friends without the mod

They can join, pick a shared role and fly, but they miss out on the things listed at the top. The host can't change that, because it happens inside their own game:

- As pilots, they get their own random puzzles. A puzzle someone else solves counts for the crew, but isn't finished on their screen.
- Pilots in the same seat may block their view or push them.

If you can't get everyone to install it, start with the pilots. Tower players miss the least.

If a friend has version 1.0.0, ask them to update.

## Settings

After the first launch, edit `BepInEx/config/ephraimsonnenberg.morecrew.cfg` in the game folder.

| Setting | Default | What it does |
|---|---|---|
| `MaxPlayers` | `8` | Largest lobby you can host (2–16). Only the host's value matters. |
| `HideOverlappingBodies` | `true` | Hides a crewmate's body while they're in the same spot as you. |

## Known limits

- You can't see a crewmate's half-finished puzzle, and the codes or symbols on theirs may differ from yours. When talking to the tower, say whose puzzle it is.
- Each pilot has their own hijacker, blackout and missile warning. For missiles, only one pilot's result decides the flight.
- Scores from flights with three or more players aren't sent to the online leaderboards.
- Version 1.1.0 was tested in the real game with simulated extra players, not yet with a full lobby of real people. Please [report problems](https://github.com/EphraimSonnenberg/MoreCrew/issues) and attach `BepInEx/LogOutput.log`.
- Game updates can break mods. If the game misbehaves after an update, check here for a new version.

## Uninstall

Delete `winhttp.dll` from the game folder to turn off all mods. To remove everything, also delete `BepInEx`, `dotnet`, `doorstop_config.ini` and `.doorstop_version`.

## Build from source

You need the .NET SDK and a copy of the game that has been started once with BepInEx.

```
dotnet build -c Release -p:GameDir="path/to/the/game/folder"
```

## Credits

Uses [BepInEx](https://github.com/BepInEx/BepInEx), [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) and [Harmony](https://github.com/pardeike/Harmony). This is an unofficial fan mod, not made or endorsed by the game's developers. It contains no game files.
