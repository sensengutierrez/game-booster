namespace GameBooster.Core;

/// <summary>Filipino (default) or English text. Code uses P(); fixed window text uses T() through the map.</summary>
public static class L
{
    public static bool En { get; set; }

    public static string P(string fil, string en) => En ? en : fil;

    /// <summary>English for a fixed Filipino/Taglish UI text; the text itself when there is none.</summary>
    public static string T(string fil) => En && Map.TryGetValue(fil, out var en) ? en : fil;

    public static readonly Dictionary<string, string> Map = new()
    {
        ["Add app"] = "Add app",
        ["Alisin ang wallpaper"] = "Remove wallpaper",
        ["Ang X ay papunta sa tray (tuloy pa rin ang booster at Ctrl+Shift+G)"] = "The X button hides to the tray (the booster and Ctrl+Shift+G keep working)",
        ["Boost animation (i-off sa sobrang lumang PC)"] = "Boost animation (turn off on very old PCs)",
        ["BOOST NA!"] = "BOOST NOW!",
        ["Buksan ang Game Booster"] = "Open Game Booster",
        ["Ctrl+Shift+G o Esc para isara"] = "Ctrl+Shift+G or Esc to close",
        ["Darating sa Phase 2"] = "Coming in Phase 2",
        ["Feedback, suggestion at rating"] = "Feedback, suggestions and rating",
        ["Gawa natin (i-click para i-on o i-off)"] = "Made by us (click to turn on or off)",
        ["Hindi kailanman i-freeze ang mga app na ito (halimbawa: discord, spotify)."] = "Never freeze these apps (for example: discord, spotify).",
        ["Huwag galawin (naka-lock)"] = "Never touch (locked)",
        ["I-freeze"] = "Freeze",
        ["I-freeze ang app na pinakamalakas kumain ng RAM"] = "Freeze the app using the most RAM",
        ["I-freeze ang apps"] = "Freezes apps",
        ["I-hide sa tray kapag na-minimize"] = "Hide to the tray when minimized",
        ["I-refresh"] = "Refresh",
        ["I-resume"] = "Resume",
        ["I-unfreeze lahat"] = "Unfreeze all",
        ["I-unfreeze lahat ng apps, ibalik ang power plan at services"] = "Unfreeze all apps, restore the power plan and services",
        ["I-update"] = "Update",
        ["Iba pang apps natin"] = "Our other apps",
        ["Idagdag"] = "Add",
        ["Idagdag sa Whitelist"] = "Add to Whitelist",
        ["Ipaalam kung may bug o gustong idagdag. Mapupunta ito sa Issues ng GitHub repo para makita sa susunod na update."] = "Report a bug or suggest a feature. It goes to the GitHub repo's Issues so it can make the next update.",
        ["Ipadala sa GitHub"] = "Send to GitHub",
        ["Itsura"] = "Appearance",
        ["Kailangan ng admin para malinis ang standby RAM at ma-pause ang Windows Update habang naglalaro."] = "Admin is needed to clear standby RAM and pause Windows Update while you play.",
        ["Kopyahin"] = "Copy",
        ["Kuryente effect sa likod"] = "Lightning effect in the background",
        ["Kusang mag-check pagbukas ng app"] = "Check automatically when the app opens",
        ["Ligtas, mabilis"] = "Safe, quick",
        ["Linaw ng panels"] = "Panel opacity",
        ["Linis RAM"] = "Clean RAM",
        ["Linisin ang RAM ng background apps"] = "Clean the RAM of background apps",
        ["Mag-check ng update"] = "Check for updates",
        ["Magdagdag ng app sa side panel"] = "Add an app to the side panel",
        ["Malapit na"] = "Coming soon",
        ["Palakihin o paliitin ang side panel"] = "Expand or shrink the side panel",
        ["Palitan ang wallpaper"] = "Change the wallpaper",
        ["Piliin ang .exe ng laro. Bawat laro ay may sariling profile."] = "Pick the game's .exe. Each game has its own profile.",
        ["Piliin ang profile"] = "Choose a profile",
        ["Pindutin ang I-refresh."] = "Press Refresh.",
        ["Pumili ng pictures"] = "Pick pictures",
        ["Pumili sa mga gawa natin o sa sarili mong pictures (halimbawa: screenshots ng laro mo). Papalit-palit ang mga ito na may mabagal na zoom. Kusang humihinto ang wallpaper at effects habang naglalaro para hindi makabagal."] = "Choose from ours or your own pictures (for example: your game screenshots). They rotate with a slow zoom. The wallpaper and effects pause while you play so they don't slow you down.",
        ["RAM ginagamit"] = "RAM in use",
        ["Rating lang"] = "Rating only",
        ["Restore lahat"] = "Restore all",
        ["Resulta"] = "Result",
        ["Tanggalin"] = "Remove",
        ["Tanggalin ang napili"] = "Remove selected",
        ["Tapos na, Restore"] = "Done, Restore",
        ["Tema"] = "Theme",
        ["Wala pang boost ngayong session."] = "No boost yet this session.",
        ["Wala pang laro. Pindutin ang + Add Game."] = "No games yet. Press + Add Game.",
        ["Wallpaper at effects"] = "Wallpaper and effects",
        ["Wika / Language"] = "Language / Wika",
        ["Edge panel (sa gilid ng screen)"] = "Edge panel (on the screen edge)",
        ["Ipakita ang edge panel"] = "Show the edge panel",
        ["Lugar:"] = "Position:",
        ["Kanan"] = "Right",
        ["Kaliwa"] = "Left",
        ["Ibaba (pahiga)"] = "Bottom (landscape)",
        ["Tunog kapag nagbubukas ng app"] = "Sound when opening apps",
        ["Animation kapag nagbubukas ng app"] = "Animation when opening apps",
        ["Kusang bumukas pag-start ng Windows (sa tray)"] = "Start with Windows (in the tray)",
        ["Ang mga app sa edge panel ay pareho sa side panel. I-click ang + para magdagdag at ✏ para i-edit."] = "The edge panel shows the same apps as the side panel. Click + to add and ✏ to edit.",
    };
}
