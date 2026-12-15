## Game Booster v0.10.0

**How to install:** press **Update** at the top of the app. New here? Download `GameBooster-v0.10.0-win-x64.zip` below, Extract All, and open `GameBooster.exe`.

### Windows Security while gaming (Settings, on by default, needs Run as administrator)
While you're boosted, Windows Security uses less CPU so the game doesn't stutter:
- **Real-time protection stays ON.** Nothing is turned off.
- Defender scans are capped at **10% CPU** and run at low priority.
- **Scheduled Defender scan, Defender cache maintenance, the compatibility appraiser and scheduled defrag** wait until you're done.
- **High** profile also pauses **telemetry (DiagTrack)** and **Windows Error Reporting**, on top of Windows Update, Search and Delivery Optimization.
- **Everything goes back exactly as it was** when you press Restore or the game ends (also after a crash: it's restored next time the app opens).

Optional, off by default: **let Defender skip the game folder while playing**. It's lighter but less safe, so it asks first, and the exclusion is removed on Restore.

### Game Booster itself uses less CPU
- Checks RAM/CPU every 5 seconds instead of 2 when it's minimized, in the tray, or a game is running.
- Runs at below-normal priority while you play, so the game always comes first.
