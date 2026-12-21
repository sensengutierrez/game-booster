## Game Booster v0.13.1

**How to update:** press **Update** in the app, or run `GameBooster-Setup-v0.13.1.exe` below.

- **Fixed: the idle clock showed up while you were playing.** Since v0.12.0 the idle screen ignored "fake" input, so it would kick in while games grind on auto. But your phone remote (TanawPC) also sends fake input. So when you played from your phone, Game Booster thought nobody was there. Now input counts as real when TanawPC or a remote-desktop app (AnyDesk, TeamViewer, Parsec, RustDesk, Sunshine, Remote Desktop) is running. There's a switch for this in Settings > Idle screen.
- **Also fixed:** a game running as admin hides its keyboard and mouse input from Game Booster when Game Booster isn't running as admin. In that case Windows' own idle timer is used too, so the screen doesn't dim while you play.
- The tray menu (Settings) now has an **Idle screen clock** on/off switch, next to **Idle screen**.
