using System.Runtime.InteropServices;
using GameBooster.Core;
using Microsoft.Win32;

namespace GameBooster.Services;

public enum FeedbackKind { Bug, Suggestion, Rating }

/// <summary>Builds a GitHub "new issue" link with the report and basic PC info filled in.</summary>
public static class Feedback
{
    public static string CpuName()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "?";
        }
        catch
        {
            return "?";
        }
    }

    public static string Body(FeedbackKind kind, int stars, string text)
    {
        var mem = SystemMonitor.GetMemory();
        var starText = stars > 0 ? new string('★', stars) + new string('☆', 5 - stars) + $" ({stars}/5)" : "walang rating";
        return
            $"**Uri:** {Title(kind)}\n" +
            $"**Rating:** {starText}\n\n" +
            $"{(string.IsNullOrWhiteSpace(text) ? "(walang detalye)" : text.Trim())}\n\n" +
            "---\n" +
            $"- Game Booster v{Updater.Current}\n" +
            $"- {RuntimeInformation.OSDescription}\n" +
            $"- CPU: {CpuName()} ({Environment.ProcessorCount} threads)\n" +
            $"- RAM: {mem.TotalBytes / 1073741824.0:0.0} GB, {mem.UsedPercent:0}% gamit\n" +
            $"- Admin: {(Admin.IsAdmin() ? "oo" : "hindi")}";
    }

    public static string Title(FeedbackKind kind) => kind switch
    {
        FeedbackKind.Bug => "Bug",
        FeedbackKind.Suggestion => "Suggestion",
        _ => "Rating",
    };

    public static string IssueUrl(FeedbackKind kind, int stars, string text)
    {
        var firstLine = text.Split('\n').FirstOrDefault()?.Trim() ?? "";
        if (firstLine.Length > 60) firstLine = firstLine[..60] + "...";
        var title = $"[{Title(kind)}] {(firstLine.Length > 0 ? firstLine : $"{stars}/5")}";
        var label = kind switch { FeedbackKind.Bug => "bug", FeedbackKind.Suggestion => "enhancement", _ => "feedback" };
        return $"{Updater.RepoUrl}/issues/new?labels={label}&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(Body(kind, stars, text))}";
    }
}
