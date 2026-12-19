using GameBooster.Core;
using Xunit;

public class CoreTests
{
    const long MB = 1024 * 1024;
    static ProcessClassifier C() => new(new[] { "Discord" }, new[] { "valorant.exe" }, selfPid: 999);
    static ProcInfo P(string name, int pid = 1000, int session = 1, long mb = 200, bool window = false, string? path = null)
        => new(pid, name, session, mb * MB, window, path);

    [Theory]
    [InlineData("explorer")] [InlineData("svchost.exe")] [InlineData("MsMpEng")] [InlineData("vgc")] [InlineData("steam")] [InlineData("csrss")]
    public void Protected_names_are_never_touched(string name) =>
        Assert.Equal(ProcessCategory.Protected, C().Classify(P(name)));

    [Fact] public void Session0_services_are_protected() => Assert.Equal(ProcessCategory.Protected, C().Classify(P("someservice", session: 0)));
    [Fact] public void Self_is_protected() => Assert.Equal(ProcessCategory.Protected, C().Classify(P("whatever", pid: 999)));
    [Fact] public void Windows_folder_apps_are_protected() => Assert.Equal(ProcessCategory.Protected, C().Classify(P("notepad", path: @"C:\Windows\System32\notepad.exe")));
    [Fact] public void Whitelist_is_case_insensitive() => Assert.Equal(ProcessCategory.Whitelisted, C().Classify(P("discord.exe")));
    [Fact] public void Game_is_detected() => Assert.Equal(ProcessCategory.Game, C().Classify(P("VALORANT")));
    [Fact] public void Window_app_can_freeze() => Assert.Equal(ProcessCategory.CanFreeze, C().Classify(P("chrome", window: true, path: @"C:\Program Files\Google\chrome.exe")));
    [Fact] public void Background_app_safe_to_freeze() => Assert.Equal(ProcessCategory.SafeToFreeze, C().Classify(P("updater")));

    [Fact]
    public void Medium_freezes_nothing()
    {
        var procs = new[] { P("chrome", mb: 900, window: true), P("updater") };
        Assert.Empty(BoostPlan.For(BoostProfile.Medium).FreezeTargets(procs, C()));
    }

    [Fact]
    public void High_freezes_only_freezable_big_apps_biggest_first()
    {
        var procs = new[]
        {
            P("updater", pid: 10, mb: 100), P("chrome", pid: 11, mb: 900, window: true),
            P("tiny", pid: 12, mb: 5), P("explorer", pid: 13, mb: 500), P("discord", pid: 14, mb: 400),
            P("valorant", pid: 15, mb: 3000),
        };
        var t = BoostPlan.For(BoostProfile.High).FreezeTargets(procs, C()).Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "chrome", "updater" }, t);
    }

    [Fact]
    public void Health_score_bounds()
    {
        Assert.Equal(100, HealthAnalyzer.Score(30, 10));
        Assert.Equal(0, HealthAnalyzer.Score(100, 100));
        Assert.InRange(HealthAnalyzer.Score(85, 50), 40, 60);
    }

    [Fact]
    public void Health_advises_on_heavy_apps()
    {
        var r = HealthAnalyzer.Analyze(90, 20, 4L * 1024 * MB, new[] { P("chrome", mb: 1200, window: true) }, C());
        Assert.Contains(r.Advice, a => a.Contains("chrome"));
        Assert.Contains(r.Advice, a => a.Contains("4 GB"));
    }

    [Fact]
    public void JsonStore_roundtrip_and_bad_file()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var s = new AppSettings();
        s.Games.Add(new GameEntry { Name = "Valo", ExePath = @"C:\Riot\VALORANT.exe", Profile = BoostProfile.Medium });
        JsonStore.Save(path, s);
        var back = JsonStore.Load<AppSettings>(path);
        Assert.Equal("VALORANT", back.Games[0].ProcessName.ToUpperInvariant());
        Assert.Equal(BoostProfile.Medium, back.Games[0].Profile);
        File.WriteAllText(path, "{not json");
        Assert.Empty(JsonStore.Load<AppSettings>(path).Games);
    }
}

public class AutoBoostAndMoveTests
{
    [Fact]
    public void AutoBoost_ignores_short_spike_and_waits_cooldown()
    {
        var p = new GameBooster.Core.AutoBoostPolicy();
        var t = new DateTime(2026, 1, 1, 10, 0, 0);
        long free = 2L * 1024 * 1024 * 1024;
        Assert.Null(p.Check(90, free, 10, t));
        Assert.Null(p.Check(50, free, 10, t.AddSeconds(2)));   // spike over
        Assert.Null(p.Check(90, free, 10, t.AddSeconds(4)));
        Assert.Null(p.Check(90, free, 10, t.AddSeconds(6)));
        Assert.NotNull(p.Check(90, free, 10, t.AddSeconds(8))); // 3 in a row
        for (int i = 1; i <= 10; i++) Assert.Null(p.Check(95, free, 10, t.AddSeconds(8 + 2 * i))); // cooldown
        Assert.NotNull(p.Check(95, free, 10, t.AddMinutes(6)));
    }

    [Fact]
    public void AutoBoost_low_free_ram_counts_even_below_percent()
    {
        var p = new GameBooster.Core.AutoBoostPolicy();
        var t = DateTime.Now;
        long low = 300L * 1024 * 1024;
        p.Check(70, low, 0, t); p.Check(70, low, 0, t.AddSeconds(2));
        Assert.NotNull(p.Check(70, low, 0, t.AddSeconds(4)));
    }

    [Theory]
    [InlineData(@"C:\Program Files", false)]
    [InlineData(@"C:\Program Files (x86)\", false)]
    [InlineData(@"C:\Windows\System32", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"C:\Users\Bench", false)]
    [InlineData(@"C:\Users\Bench\AppData\Local", false)]
    [InlineData(@"C:\Program Files\WindowsApps\Foo", false)]
    [InlineData(@"C:\Program Files\Common Files\X", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\MIR4", true)]
    [InlineData(@"C:\Games\MIR4", true)]
    [InlineData(@"C:\Users\Bench\AppData\Local\SomeGame", true)]
    public void MoveRules_blocks_system_folders(string path, bool ok)
    {
        var why = GameBooster.Core.MoveRules.WhyNot(path, @"C:\Windows", @"C:\Users\Bench");
        Assert.Equal(ok, why is null);
    }

    [Fact]
    public void MoveRules_target_keeps_the_path()
    {
        Assert.Equal(@"D:\GameBooster Moved\C\Games\MIR4", GameBooster.Core.MoveRules.TargetFor(@"C:\Games\MIR4\", @"D:\"));
        Assert.True(GameBooster.Core.MoveRules.IsInside(@"C:\Games\MIR4\bin\a.exe", @"C:\Games\MIR4"));
        Assert.False(GameBooster.Core.MoveRules.IsInside(@"C:\Games\MIR40\a.exe", @"C:\Games\MIR4"));
    }
}

public class FolderIdentityTests
{
    const string Win = @"C:\Windows", User = @"C:\Users\Bench";
    static GameBooster.Core.Identity Id(string p, bool dir = true) => GameBooster.Core.FolderIdentity.Identify(p, dir, Win, User);

    [Fact]
    public void Knows_system_and_safe_things()
    {
        Assert.Equal(GameBooster.Core.Safety.System, Id(@"C:\Windows\WinSxS").Safety);
        Assert.Equal(GameBooster.Core.Safety.System, Id(@"C:\pagefile.sys", false).Safety);
        Assert.Equal(GameBooster.Core.Safety.Safe, Id(@"C:\Users\Bench\AppData\Local\Temp").Safety);
        Assert.Equal(GameBooster.Core.Safety.Safe, Id(@"C:\Users\Bench\AppData\Local\Google\Chrome\User Data\Default\Cache").Safety);
        Assert.Equal(GameBooster.Core.Safety.Careful, Id(@"C:\Program Files (x86)\Steam\steamapps\common\MIR4").Safety);
        Assert.Equal(GameBooster.Core.Safety.Careful, Id(@"C:\Users\Bench\Downloads").Safety);
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp\x.tmp", false, false)]
    [InlineData(@"C:\Program Files\App", true, false)]
    [InlineData(@"C:\Users\Bench\Downloads", true, false)]
    [InlineData(@"C:\Users\Bench\AppData\Local", true, false)]
    [InlineData(@"C:\Users\Bench\AppData\Local\Temp", true, false)]
    [InlineData(@"C:\pagefile.sys", false, false)]
    [InlineData(@"C:\Users\Bench\Downloads\setup.exe", false, true)]
    [InlineData(@"C:\Users\Bench\Videos\clip.mp4", false, true)]
    [InlineData(@"C:\Games\OldGame", true, true)]
    public void Delete_only_where_safe(string path, bool dir, bool ok)
    {
        var id = Id(path, dir);
        Assert.Equal(ok, GameBooster.Core.FolderIdentity.CanDelete(path, id, Win, User));
    }
}

public class AppDiscoveryTests
{
    [Fact]
    public void Reads_steam_library_and_manifest()
    {
        var vdf = "\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n }\n \"1\"\n {\n  \"path\"\t\t\"D:\\\\SteamLibrary\"\n }\n}";
        Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" }, GameBooster.Core.AppDiscovery.VdfValues(vdf, "path"));
        var acf = "\"AppState\"\n{\n \"appid\"\t\t\"1623660\"\n \"name\"\t\t\"MIR4\"\n \"installdir\"\t\t\"MIR4\"\n}";
        Assert.Equal(("1623660", "MIR4", "MIR4"), GameBooster.Core.AppDiscovery.ParseAcf(acf));
    }

    [Fact]
    public void Picks_the_game_exe_not_the_helpers()
    {
        int S(string p, long b = 5_000_000) => GameBooster.Core.AppDiscovery.ExeScore(p, "MIR4", b);
        Assert.True(S("MIR4.exe") > S(@"MIR4\Binaries\Win64\MIR4-Win64-Shipping.exe", 90_000_000) - 30);
        Assert.True(S("MIR4.exe") > S("Launcher.exe"));
        Assert.True(S("unins000.exe") < 0);
        Assert.True(S(@"EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe") < 0);
        Assert.True(S("UE4PrereqSetup_x64.exe") < 0);
    }

    [Theory]
    [InlineData("\"C:\\Apps\\Foo\\foo.exe\",0", "C:\\Apps\\Foo\\foo.exe")]
    [InlineData("C:\\Apps\\Foo\\foo.exe", "C:\\Apps\\Foo\\foo.exe")]
    [InlineData("C:\\Apps\\Foo\\unins000.exe,0", null)]
    [InlineData("C:\\Apps\\Foo\\foo.ico", null)]
    public void Exe_from_display_icon(string icon, string? exe) => Assert.Equal(exe, GameBooster.Core.AppDiscovery.ExeFromIcon(icon));

    [Fact]
    public void Filters_noise() 
    {
        Assert.True(GameBooster.Core.AppDiscovery.IsNoise("Microsoft Visual C++ 2015-2022 Redistributable (x64)"));
        Assert.True(GameBooster.Core.AppDiscovery.IsNoise("Intel(R) Chipset Device Software"));
        Assert.False(GameBooster.Core.AppDiscovery.IsNoise("Google Chrome"));
        Assert.True(GameBooster.Core.AppDiscovery.IsSteamTool("Steamworks Common Redistributables"));
    }
}

public class InstallRootTests
{
    static readonly HashSet<string> Dirs = new(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Program Files (x86)\Steam\steamapps\common\MIR4\Engine",
        @"C:\Wemade\MIR4\Engine",
    };
    static string R(string p) => GameBooster.Core.AppDiscovery.InstallRoot(p, Dirs.Contains);

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\MIR4\MIR4\Binaries\Win64", @"C:\Program Files (x86)\Steam\steamapps\common\MIR4")]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\MIR4\MIR4", @"C:\Program Files (x86)\Steam\steamapps\common\MIR4")]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\MIR4", @"C:\Program Files (x86)\Steam\steamapps\common\MIR4")]
    [InlineData(@"C:\Wemade\MIR4\MIR4\Binaries\Win64", @"C:\Wemade\MIR4")]
    [InlineData(@"C:\Games\Foo\bin\x64", @"C:\Games\Foo")]
    [InlineData(@"C:\Program Files\App\bin", @"C:\Program Files\App")]
    [InlineData(@"C:\Program Files\bin", @"C:\Program Files\bin")]
    [InlineData(@"C:\Games\Foo", @"C:\Games\Foo")]
    [InlineData(@"C:\Wemade\Mir4Global\Mir4Launcher", @"C:\Wemade\Mir4Global")]
    [InlineData(@"C:\Wemade\Mir4Global", @"C:\Wemade\Mir4Global")]
    public void Finds_whole_game_folder(string from, string root) => Assert.Equal(root, R(from));
}

public class LeftoverTests
{
    [Fact]
    public void Names_skip_generic_words()
    {
        var n = GameBooster.Core.Leftovers.Names("Foo App 2.1.0", "FooApp");
        Assert.Contains("Foo App 2.1.0", n);
        Assert.Contains("FooApp", n);
        Assert.Contains("Foo App", n);
        Assert.Empty(GameBooster.Core.Leftovers.Names("Steam", "Common"));
    }

    [Fact]
    public void Candidates_cover_appdata_and_mark_saves()
    {
        var c = GameBooster.Core.Leftovers.Candidates("MIR4", "MIR4", "Wemade Co., Ltd.",
            @"C:\U\AppData\Roaming", @"C:\U\AppData\Local", @"C:\U\AppData\LocalLow", @"C:\ProgramData", @"C:\U\Documents", @"C:\U\Saved Games");
        Assert.Contains(c, x => x.Path == @"C:\U\AppData\Local\MIR4" && !x.IsSave);
        Assert.Contains(c, x => x.Path == @"C:\U\Documents\My Games\MIR4" && x.IsSave);
        Assert.Contains(c, x => x.Path.StartsWith(@"C:\U\AppData\LocalLow\Wemade"));
        Assert.DoesNotContain(c, x => x.Path == @"C:\U\AppData\Local");
    }
}

public class HealthRuleTests
{
    [Fact]
    public void Rules_grade_readings()
    {
        Assert.Equal(GameBooster.Core.Level.Bad, GameBooster.Core.HealthRules.DiskSpace("C:", 3L << 30, 110L << 30).Level);
        Assert.Equal(GameBooster.Core.Level.Good, GameBooster.Core.HealthRules.DiskSpace("C:", 40L << 30, 110L << 30).Level);
        Assert.Equal(GameBooster.Core.Level.Warn, GameBooster.Core.HealthRules.DiskSpace("C:", 14L << 30, 110L << 30).Level);
        Assert.Equal(GameBooster.Core.Level.Info, GameBooster.Core.HealthRules.Temperature(null).Level);
        Assert.Equal(GameBooster.Core.Level.Bad, GameBooster.Core.HealthRules.Temperature(95).Level);
        Assert.Equal(GameBooster.Core.Level.Warn, GameBooster.Core.HealthRules.BatteryWear(41000, 30000, 80).Level);
        Assert.Equal(GameBooster.Core.Level.Bad, GameBooster.Core.HealthRules.DiskHealth("SSD", "SSD", 2).Level);
        var s = GameBooster.Core.HealthRules.Score(new[] { GameBooster.Core.HealthRules.Uptime(TimeSpan.FromDays(10)) });
        Assert.Equal(93, s);
    }
}

public class RepairAdviceTests
{
    [Fact]
    public void Sfc_results_lead_to_the_right_next_step()
    {
        var ok = GameBooster.Core.RepairAdvice.ForSfc("Windows Resource Protection did not find any integrity violations.", 0);
        Assert.False(ok.Restart);
        var fixedIt = GameBooster.Core.RepairAdvice.ForSfc("Windows Resource Protection found corrupt files and successfully repaired them.", 0);
        Assert.True(fixedIt.Restart);
        var cant = GameBooster.Core.RepairAdvice.ForSfc("Windows Resource Protection found corrupt files but was unable to fix some of them.", 0);
        Assert.Equal("dism", cant.Next);
        var dism = GameBooster.Core.RepairAdvice.ForDism("The restore operation completed successfully.", 0);
        Assert.Equal("sfc", dism.Next);
    }

    [Fact]
    public void Finds_newer_discord_folder()
    {
        var t = GameBooster.Core.RepairAdvice.NewerVersionedTarget(@"C:\Users\A\AppData\Local\Discord\app-1.0.9100\Discord.exe",
            new[] { @"C:\Users\A\AppData\Local\Discord\app-1.0.9200", @"C:\Users\A\AppData\Local\Discord\packages", @"C:\Users\A\AppData\Local\Discord\app-1.0.9150" });
        Assert.Equal(@"C:\Users\A\AppData\Local\Discord\app-1.0.9200\Discord.exe", t);
        Assert.Null(GameBooster.Core.RepairAdvice.NewerVersionedTarget(@"C:\X\foo.exe", Array.Empty<string>()));
    }
}

public class StartupRuleTests
{
    [Fact]
    public void Reads_and_writes_task_manager_switch()
    {
        Assert.True(GameBooster.Core.StartupRules.IsEnabled(null));
        Assert.True(GameBooster.Core.StartupRules.IsEnabled(new byte[] { 2, 0, 0, 0 }));
        Assert.False(GameBooster.Core.StartupRules.IsEnabled(new byte[] { 3, 0, 0, 0 }));
        var off = GameBooster.Core.StartupRules.Make(false, DateTime.UtcNow);
        Assert.Equal(12, off.Length);
        Assert.False(GameBooster.Core.StartupRules.IsEnabled(off));
        Assert.True(GameBooster.Core.StartupRules.IsEnabled(GameBooster.Core.StartupRules.Make(true, DateTime.UtcNow)));
        Assert.Equal(@"C:\A B\app.exe", GameBooster.Core.StartupRules.ExeOf("\"C:\\A B\\app.exe\" --tray"));
        Assert.Equal(@"C:\x\y.exe", GameBooster.Core.StartupRules.ExeOf(@"C:\x\y.exe /min"));
    }

    [Fact]
    public void SecurityChangesCountAsSomethingToRestore()
    {
        Assert.True(new GameBooster.Core.FrozenState().IsEmpty);
        Assert.False(new GameBooster.Core.FrozenState { DefenderCpuLoad = 50 }.IsEmpty);
        Assert.False(new GameBooster.Core.FrozenState { DisabledTasks = { @"\Microsoft\Windows\Defrag\ScheduledDefrag" } }.IsEmpty);
        Assert.False(new GameBooster.Core.FrozenState { DefenderExclusions = { @"C:\Wemade\Mir4Global" } }.IsEmpty);
        Assert.All(GameBooster.Core.BoostPlan.TasksToPause, t => Assert.StartsWith(@"\Microsoft\Windows\", t));
        Assert.InRange(GameBooster.Core.BoostPlan.DefenderScanCpuDuringBoost, 5, 25);
    }

    [Fact]
    public void RecorderBuildsSafeCommandLines()
    {
        var qsv = GameBooster.Core.RecorderPlan.Find("qsv-gpu")!;
        var o = new GameBooster.Core.RecordOptions { Fps = 30, OutFile = @"C:\Users\Bench\Videos\Game Booster\a.mkv", AudioPipe = "gb1", MicName = "Mic (Realtek)" };
        var a = GameBooster.Core.RecorderPlan.BuildArgs(qsv, o);
        Assert.Contains("ddagrab=output_idx=0:framerate=30", a);
        Assert.Contains("h264_qsv", a);
        Assert.Contains("amix=inputs=2", a);
        Assert.Contains(@"\\.\pipe\gb1", a);
        Assert.Contains("-f matroska", a);
        Assert.Contains("-b:v 12000k", a);

        var live = GameBooster.Core.RecorderPlan.BuildArgs(GameBooster.Core.RecorderPlan.Find("x264")!, o with { Mode = GameBooster.Core.RecordMode.Both, MicName = null, AudioPipe = null, Light720 = true, RtmpUrl = "rtmp://push.tiktok.com/live/abc" });
        Assert.Contains("-f tee", live);
        Assert.Contains("[f=matroska]C:/Users/Bench/Videos/Game Booster/a.mkv|[f=flv:onfail=ignore", live);
        Assert.Contains("scale=-2:720", live);
        Assert.DoesNotContain("amix", live);
        Assert.DoesNotContain(GameBooster.Core.RecorderPlan.CandidatesFor(true), c => c.ZeroCopy);

        Assert.Equal("rtmp://a/live/KEY", GameBooster.Core.RecorderPlan.RtmpUrl("rtmp://a/live/ ", " KEY"));
        Assert.Equal(new[] { "Microphone Array (Realtek(R) Audio)" },
            GameBooster.Core.RecorderPlan.ParseDshowAudio("[in#0 @ 0001] \"Integrated Camera\" (video)\n[in#0 @ 0001] \"Microphone Array (Realtek(R) Audio)\" (audio)\n"));
        var (t, f) = GameBooster.Core.RecorderPlan.ParseProgress("frame=  900 fps= 30 q=-0.0 size=   12345KiB time=00:00:30.03 bitrate=3367.9kbits/s speed=   1x");
        Assert.Equal(30, f);
        Assert.Equal(30.03, t!.Value.TotalSeconds, 2);
    }
}
