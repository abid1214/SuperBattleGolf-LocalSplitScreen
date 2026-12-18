# Local Split Screen for Super Battle Golf

Play Super Battle Golf with 2-4 people on one PC. Player 1 presses **F8**, picks the number of players, and the mod:

1. turns your game window into one tile of the screen,
2. starts an extra game window for each other player and tiles those too,
3. hosts a local game that the other windows join automatically.

Everyone plays the normal game: full menus, HUD, items, all courses and modes. Each window only listens to its own player's controller.

## Requirements

- **r2modman** with **BepInExPack** (installed from r2modman's *Online* tab, see *Install*).
- **One controller per extra player.** Player 1 can use the keyboard and mouse. Xbox-style (XInput) controllers work best; see *Controllers* below.
- Enough PC power for several copies of the game. On laptops and integrated graphics, two players is the comfortable limit; see *Performance* below for three or four.

## Install

1. Download `abid1214-LocalSplitScreen-<version>.zip` from the [latest release](https://github.com/abid1214/SuperBattleGolf-LocalSplitScreen/releases/latest). Don't unzip it.
2. In r2modman, pick **Super Battle Golf** and select (or create) a profile.
3. **Online** tab: install **BepInExPack**. (Importing a zip doesn't install it for you.)
4. **Settings → Import local mod**: choose the zip you downloaded, then confirm.
5. Click **Start modded**. The game should open as normal.

To update, import the newer zip the same way.

## Playing

1. In the main menu, press **F8**.
2. Choose the number of players and the layout, and check which controller each player has (use `<` `>` to swap).
3. Click **Start split-screen**. Your window shrinks to its tile and the other windows open one after another; each loads to a "Waiting..." screen, then joins your game on its own.
4. Play as usual: start a match from the match-setup board in the driving range.
5. To finish, press **F8 → Stop split-screen**, or just quit the game: the other windows close with yours.

Tips:

- Keep the mouse inside player 1's window. The other windows ignore the keyboard and mouse.
- First start of each extra window can take a while (it's a full copy of the game).
- If a window crashes or you close it, it restarts and rejoins (up to 3 times).

## Controllers

- **Xbox and other XInput controllers** (most PC pads, and PlayStation pads run through DS4Windows): recommended. The mod reads them directly, because the game's own controller input stops when its window isn't focused, and every window except player 1's is unfocused.
- **PlayStation and Switch controllers** connected directly: the mod passes them to the game natively. They should work, but this path is less tested. If one doesn't respond in a player's window, use DS4Windows (or Steam Input) so it shows up as an Xbox-style controller.
- Controllers are matched to players by their XInput slot (the light on an Xbox controller). If wireless controllers reconnect in a different order, they can swap windows; stop and restart split-screen to reassign.
- Player 1 can use the keyboard and mouse plus, optionally, a controller.

## What's shared and what isn't

All windows run on your Steam account, so to protect your save:

- Only **player 1** saves anything: settings, controls, credits, purchases, achievements and stats.
- Players 2-4 **don't earn credits or achievements** and can't buy cosmetics. They can use every cosmetic you own, and each one's outfit is remembered separately (stored in the r2modman profile under `BepInEx/config/SbgSplitScreen/`). The first time, they start from your outfit in a different skin colour. (In team matches each team only has two shades, so teammates can share one; name tags tell them apart.)
- Players 2-4 use your controls and sensitivity settings; changes they make in the settings menu last until their window closes.
- **Voice chat is off** during split-screen (one microphone, everyone in the room).
- By default **only player 1's window makes sound**, so effects and music aren't doubled. You can change this.
- Online friends **can't join** a split-screen game. Split-screen hosts a local game only; stop it to play online again.

## Settings

In r2modman: **Config editor → com.splitscreen.superbattlegolf**.

| Setting | Default | What it does |
|---|---|---|
| General → MenuKey | F8 | Opens the panel |
| General → Players | 2 | Starting player count in the panel |
| General → AutoStart | false | Start split-screen automatically the first time the main menu appears after launch |
| General → AutoHost | true | Host a local game as soon as split-screen starts |
| Layout → TwoPlayerLayout | SideBySide | `SideBySide` (two tall views) or `TopBottom` (two wide views) |
| Layout → ThreePlayerLayout | WideTop | `WideTop` (player 1 on the top half) or `Grid` (2x2, one black quarter) |
| Layout → Monitor | 0 | 0 = the monitor the game is on; 1, 2... = a specific monitor |
| Layout → CoverTaskbar | true | Use the whole monitor, including the taskbar area |
| Layout → AlwaysOnTop | true | Keep game windows above other windows during a session |
| Layout → AspectFovCorrection | 0.5 | Field-of-view fix for very tall/wide tiles (0 = game default) |
| Input → Player1UsesKeyboardMouse | true | Player 1 plays with keyboard and mouse |
| Input → Player1AlsoGetsController | false | Also give player 1 a controller when there are enough |
| Guests → NameFormat | `{name} (P{n})` | Names of players 2-4 |
| Guests → Audio | Muted | `Muted`, `SoundEffects` (windows 2-4 also play effects, so they're heard more than once, but no music) or `Everything` |
| Guests → Graphics | Low | Graphics in windows 2-4: `Lowest`, `Low` or `SameAsPlayer1` (see *Performance*) |
| Guests → RelaunchIfClosed | true | Restart a guest window that closes or crashes |
| Performance → GuestFrameRate | Full | `Full` = windows 2-4 run at the display's refresh rate; `Half` = a steady 30 fps on a 60 Hz screen |
| Performance → GuestWorkerThreads | 0 | Unity worker threads for each of windows 2-4 (0 = automatic share) |
| Performance → Player1WorkerThreads | 0 | Unity worker threads for player 1's window during split-screen (0 = half the processor's threads) |
| Performance → ShowFrameRate | false | Show each window's frame rate in its top-right corner |
| Network → Port | 7787 | Local port the windows use (only reachable from this PC) |

## Performance

Every window is a full copy of the game, and they all share one processor and one graphics chip. The mod already:

- tells Windows that every split-screen window is a game in use (Windows normally slows down unfocused windows),
- shares the processor's threads out between the windows (player 1 keeps half), instead of every copy of the game trying to use all of them,
- lightens players 2-4's graphics (`Guests → Graphics`). `Low` lowers textures, shadows and grass and turns off reflections, anti-aliasing, headlight lighting and ambient particles. `Lowest` also renders at 75% resolution, keeps grass close by and drops decals, which includes the ring that marks where lightning will strike (the warning sparks still show).

The F8 panel shows each window's frame rate while split-screen runs; each window also writes a summary of every minute of play to its log. If players 2-4 still stutter:

1. Plug the laptop in, and set Windows' power mode to **Best performance** (Settings → System → Power & battery).
2. Stop split-screen, and in the F8 panel set their frame rate to **Steady 30 fps** (half your screen's refresh rate): a locked 30 looks smoother than a frame rate that keeps jumping between 30 and 60. (Loading screens still run at full speed.)
3. Set their graphics to **Lowest**.
4. Lower player 1's own graphics settings. All windows share one graphics chip, so player 1's quality costs the others too.

Changes to these settings apply the next time the windows start (stop and start split-screen). Edits made in r2modman's config editor while the game is open are picked up when you switch back to the game, open the F8 panel or start split-screen.

## Troubleshooting

- **Nothing happens on F8**: check that the mod is enabled in r2modman and that you used *Start modded*. The BepInEx log (`<profile>\BepInEx\LogOutput.log`) should say "Super Battle Golf Split Screen ... loaded".
- **Extra windows open but stay vanilla (no "Player 2" screen)**: they must be started by player 1's window. Starting the game twice yourself doesn't work.
- **A player's controller does nothing**: open F8 and check the assignment. For PlayStation/Switch pads, see *Controllers* above.
- **The other windows close straight away or never join**: open F8 to see each window's status, then check the logs below.
- **Logs for extra windows**: `%USERPROFILE%\AppData\LocalLow\Brimstone\Super Battle Golf\Player-splitscreen-P2.log` (P3, P4...; a crashed window's log is kept as `...-P2-crash1.log`), plus `LogOutput.log.1`, `.2`... in the profile's `BepInEx` folder.

## Source code and building

The source is on GitHub: https://github.com/abid1214/SuperBattleGolf-LocalSplitScreen. Please report problems there (*Issues*), with the logs listed under *Troubleshooting*.

To build it yourself you need the .NET SDK and the game installed. The project compiles against the game's own DLLs in its install folder; none of the game's files are in the repository.

```powershell
.\build.ps1                                                  # build, and package into .\dist
.\build.ps1 -GameDir "D:\Steam\steamapps\common\Super Battle Golf"  # if the game is installed elsewhere
```

## Made with AI

This mod's code and documentation were written by Claude Opus 5.5 (Anthropic), using Claude Code, under the author's direction. The DLL records this too, in its `AI_Assisted_Creation` and `AI_Model_Vendor` assembly metadata.

## License

[MIT](https://github.com/abid1214/SuperBattleGolf-LocalSplitScreen/blob/main/LICENSE)
