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
