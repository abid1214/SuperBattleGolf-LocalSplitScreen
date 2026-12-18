# Changelog

## 1.1.0

Smoother windows for players 2-4:

- Every split-screen window now tells Windows it is a game in use, not background work. Windows normally slows down windows that aren't focused (on recent Intel laptops it moves them to the slower cores), which is every window but one.
- The processor's threads are shared out between the windows (player 1 keeps half), instead of every copy of the game trying to use all of them at once. Adjustable with `Performance → GuestWorkerThreads` and `Player1WorkerThreads`.
- The `Low` graphics preset for players 2-4 now also draws shadows and grass less far, uses less grass, and turns off headlight lighting, ambient particles (butterflies, leaves, spores) and the snow course's ambient occlusion. All windows share one graphics chip, so this helps every window, player 1's included.
- New `Lowest` preset: `Low`, plus 75% render resolution, grass only close by, and no decals (scorch marks, and the ring that marks where lightning will strike; the warning sparks still show).
- New frame-rate choice for players 2-4 (`Performance → GuestFrameRate`): `Full` (the display's refresh rate) or `Half` (30 fps on a 60 Hz screen, but steady). Their windows use vsync, with loading screens at the full rate, unless the game's own settings already set a lower FPS limit, which is then kept.
- The F8 panel shows each window's frame rate and lets you pick the graphics preset and frame rate for players 2-4. `Performance → ShowFrameRate` adds a counter in each window's corner.
- Each window writes a frame-rate summary of every minute of play to its log (loading screens left out).
- Edits made in r2modman's config editor while the game is open are now picked up (when you switch back to the game, open the F8 panel or start split-screen) instead of being overwritten by the next change made in the panel.

## 1.0.1

- Fixed player 1's window flickering in 3-player layouts and coming out bigger than its tile in the 2x2 grid (seen with Windows display scaling above 100%). Each window is now held on its tile, and Alt+Enter can't switch it to fullscreen during split-screen.
- The log now records where each window ended up, to help diagnose layout problems.

## 1.0.0

- First release: local split-screen for 2-4 players on one PC.
