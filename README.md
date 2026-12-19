# Game Booster (Windows)

Para sa lumang PC/laptop: nililinis ang RAM, nifi-freeze ang mabibigat na apps habang naglalaro, at nire-restore lahat pagkatapos.

## Paano gamitin
1. I-download ang `GameBooster-Setup-vX.Y.Z.exe` at i-run ito (Windows 10 o 11, 64-bit). Mag-i-install ito sa `C:\Program Files\Game Booster` (hihingi ng admin), may shortcut sa Desktop at Start menu, at makikita sa Settings > Apps para ma-uninstall. Pwede pa ring gamitin ang `.zip` (portable, walang install).
2. Kung lumabas ang "Windows protected your PC": pindutin ang **More info**, tapos **Run anyway**. Lumalabas ito dahil bago at hindi pa naka-sign ang app.
3. Pindutin ang **Run as Admin** sa taas para gumana rin ang standby RAM clean at ang pag-pause ng Windows Update habang naglalaro.

## Download at update
- Pindutin ang **Update** sa app, o kunin ang pinakabagong `GameBooster-Setup-vX.Y.Z.exe` sa [Releases](https://github.com/sensengutierrez/game-booster/releases) at i-run ulit (papalitan nito ang luma, naiiwan ang settings).
- Kusang nagche-check ng update ang app pagbukas. Kapag may bago, lalabas ang **I-update** sa taas.

## Mga tab
- **Boost**: piliin ang Medium o High, tapos **BOOST NA!**. **Restore lahat** para ibalik ang lahat.
- **Analyzer**: health score, payo, at top 40 apps ayon sa RAM. Pwedeng i-freeze, i-resume, o i-whitelist ang isang app.
- **Games**: **+ Add Game** (piliin ang .exe), itakda ang profile, tapos **Boost & Play**. Kapag isinara mo ang laro, kusang mare-restore ang lahat.
- **Record**: magaan na screen recorder (graphics chip ang encoder) na nagse-save ng malinaw na .mp4 sa `Videos\Game Booster`, may tunog ng PC at mic. Pwede ring mag-live sa TikTok gamit ang Server URL at Stream Key, o Record + Live nang sabay. **Ctrl+Shift+R** para mag-start o mag-stop. Ida-download ang FFmpeg engine sa unang record (isang beses lang).
- **Settings**: Whitelist, Dark/Light mode, wallpaper at kuryente effect, update, at Feedback/Rating (mapupunta sa GitHub Issues).
- **Side panel (kaliwa)**: shortcut ng mga laro (may orange na tuldok, naka-Boost & Play) at ng kahit anong app. Pindutin ang **+** para magdagdag, right-click para tanggalin, at **☰** para palakihin.

## Tray
Kapag pinindot ang minimize o X, mapupunta ang app sa tray, malapit sa orasan, at tuloy pa rin ito. I-click ang icon para buksan. I-right-click para sa Turbo Panel, Boost, Restore at Exit. Pwedeng i-off sa Settings.

## Edge panel
Manipis na handle sa gilid ng screen. I-hover o i-click para lumabas ang mga app. **+** para magdagdag, **✏** para i-edit (pangalan, kulay, ayos, ⚡ boost bago buksan, tanggalin). I-drag ang handle para ilipat. Sa Settings o sa tray menu, piliin kung Kanan, Kaliwa o Ibaba (landscape). May animation at tunog pagbukas ng app; puwedeng i-off.

## Auto Boost
Kapag ilang segundo nang mataas ang RAM (85% pataas o kulang sa 700 MB ang libre) o ang CPU, kusang nagre-refresh o nagbo-boost. May 5 minutong pahinga bago ulit. Settings > Auto Boost.

## Ilipat (C: papunta sa ibang drive)
Tab na **Ilipat**: piliin ang folder ng laro o app at ang drive. Kinokopya ito, sinusuri, tapos may link na naiiwan sa dating lugar (directory junction), kaya parehong path pa rin ang nakikita ng Windows at ng laro. May **Ibalik** para ibalik sa C:. Isara muna ang laro at launcher.

## Wika
Filipino o English: Settings > Wika / Language, o sa tray menu > Settings.

## Turbo Panel
Pindutin ang **Ctrl+Shift+G** (o ang **Turbo Panel** button) para lumabas ang overlay sa kanan: CPU at GPU gauge, oras, battery, internet speed, Medium/High/Normal, shortcut ng apps, Linis RAM, Freeze top at Restore. Gumagana ito sa ibabaw ng laro kapag naka-Windowed o Borderless, hindi sa Exclusive Fullscreen.

## Wallpaper
May 4 na sariling wallpaper na gawa para sa app (Neon Storm, Turbine Core, Circuit Horizon, Nebula Drift). Pwede ka ring pumili ng sarili mong pictures gamit ang **Wallpaper** button sa taas (halimbawa: screenshots ng laro mo), at baguhin ang linaw ng panels sa Settings. Kinokopya ang sarili mong pictures sa `%LOCALAPPDATA%\GameBooster\wallpapers` at hindi kasama sa app o sa repo. Kusang humihinto ang wallpaper at effects habang naglalaro.

## Medium vs High
| | Medium | High |
|---|---|---|
| Linis ng RAM ng background apps | Oo | Oo |
| Linis ng standby RAM (admin) | Oo | Oo |
| I-freeze ang non-whitelist apps (30 MB pataas) | Hindi | Oo |
| High Performance power plan | Hindi | Oo |
| Pause ng Windows Update, Search, Delivery Optimization (admin) | Hindi | Oo |
| Priority ng laro | Above Normal | High |

## Kaligtasan
- Hindi kailanman ginagalaw ang Windows processes, services, antivirus, drivers, anti-cheat (Vanguard, EAC, BattlEye), game launchers (Steam, Epic, Riot) at mouse/headset tools.
- Freeze (pause) lang, walang pinapatay na app, kaya walang nawawalang data.
- Naka-save sa `%LOCALAPPDATA%\GameBooster\frozen.json` ang lahat ng binago. Kahit mag-crash o mawalan ng kuryente, ire-restore ito sa susunod na bukas ng app.

## Release (para sa developer)
Palitan ang `<Version>` sa `src/GameBooster/GameBooster.csproj` (at ang `.github/release-notes.md`), tapos i-push sa `main`. Gagawin ng GitHub Actions ang exe at ang Release na `vX.Y.Z`.

## Build (para sa developer)
```
dotnet test tests/GameBooster.Tests
dotnet publish src/GameBooster -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
```

## Iba pang apps
Nakalista sa `store/apps.json`: TanawPC (PC at Android), TigoMeNote, Linis Cleaner, VideokeTana at Generic Bluetooth. Lumalabas ito sa Settings ng app, may picture at Download button na kumukuha ng pinakabagong release. Para magdagdag ng app, magdagdag ng entry sa `store/apps.json` (hindi na kailangang i-update ang app).
