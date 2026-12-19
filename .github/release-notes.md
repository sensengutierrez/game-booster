## Game Booster v0.13.0

**How to update:** press **Update** in the app (one admin prompt), or run `GameBooster-Setup-v0.13.0.exe` below.

### New: Record tab (screen recorder + live)
- **Light:** the screen is copied by the graphics chip and turned into video by its own H.264 encoder (Intel Quick Sync on most laptops, NVIDIA NVENC or AMD AMF on others). The CPU stays with the game. Game Booster tests your PC once and picks the lightest method that works. The CPU encoder is only a last resort.
- **Clear:** records at your screen's full size and a high bitrate (12 Mbps at 30 fps, 18 Mbps at 60 fps), so text and effects stay sharp. "Light (720p)" is there for smaller files.
- **Sound:** PC sound (the game, music), plus your microphone if you want.
- **Saves safely:** it records to a crash-proof file first. When you stop, it turns that into a normal **.mp4** in `Videos\Game Booster`. If the PC crashes mid-recording, the video up to that point is kept.
- **Live to TikTok** (or YouTube, Facebook, any RTMP): paste the Server URL and Stream Key from TikTok LIVE Producer. TikTok only gives these to accounts with LIVE access. You can choose **Record + Live** to stream and save at the same time. If the internet drops, the recording keeps going.
- **Ctrl+Shift+R** starts or stops recording, even inside a game. You can also start it from the tray menu.
- A small "● REC" timer shows in the corner. It's hidden from the video itself, and so is the Idle screen dimming.
- The stream key is stored encrypted for your Windows account.
- The engine is FFmpeg (free, open source). The first recording downloads it once, about 130 MB, from the FFmpeg-Builds project. It's checked against that project's SHA-256 list before use.
