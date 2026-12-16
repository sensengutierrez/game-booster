## Game Booster v0.10.1

**New: a real installer.** Download `GameBooster-Setup-v0.10.1.exe` below and run it. No admin needed.
- It adds **Game Booster to the Start menu** and makes a **Desktop shortcut**.
- It shows up in **Settings > Apps > Installed apps**, so you can uninstall it like any other app. Your settings are kept.
- If you used the zip before, install with Setup, then delete the old extracted folder. Setup closes the running copy first.
- Press **Update** in the app later and the installed copy updates in place.
- The portable `.zip` is still here if you prefer it.

### Tray icon no longer goes missing
- **Windows 11 hid our tray icon** under the "^" arrow next to the clock. Game Booster now sets its own icon to always show, the same as the switch in Settings > Personalization > Taskbar > Other system tray icons. This happens once, so you can still hide it yourself later.
- **Started with Windows**, the tray icon now appears right away. Before, it only appeared after the 45-second startup wait. Click it to open the app at once.
- **Errors from the tray menu no longer close the app.** Game Booster shows the error and keeps running.
- **Every error is saved to `%LocalAppData%\GameBooster\crash.log`.** If the app ever closes by itself, it tells you why the next time you open it.
