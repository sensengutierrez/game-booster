## Game Booster v0.12.0

**How to update:** press **Update** in the app (one admin prompt), or run `GameBooster-Setup-v0.12.0.exe` below.

### Idle screen works while a game is open
- **Fixed: the screen never dimmed with a game running.** Games and auto-play tools can send "fake" mouse and keyboard signals that Windows counts as someone using the PC, so the idle timer kept resetting. Game Booster now counts only your real mouse, touchpad and keyboard. With MIR4 (even 3 windows) grinding on auto, the screen dims after the time you picked.
- **The "After" time applies right away.** Next to it you'll see a live counter, for example "No input: 1:24 / 3:00".
- A fake signal from a game no longer wakes the screen either. Only you moving the mouse or pressing a key does.

### New clock animations (Settings > Idle screen > Clock animation)
- **Drift** (default): moves slowly, a little each minute.
- **Bounce**: glides across the screen and bounces off the edges with a squishy jump.
- **Breathe**: slowly grows and shrinks, glowing brighter and softer.
- **Float**: floats up and down and sways.
- **Drop**: each new minute falls in from the top and bounces.

Press **Try it** to preview.
