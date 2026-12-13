namespace GameBooster.Core;

/// <summary>What to do after a repair, in plain steps.</summary>
public sealed record Advice(string Title, IReadOnlyList<string> Steps, Level Level, bool Restart = false, string? Next = null);

/// <summary>Reads the result of a repair and says what comes next.</summary>
public static class RepairAdvice
{
    public static Advice ForSfc(string output, int exitCode)
    {
        var o = output.ToLowerInvariant();
        if (o.Contains("did not find any integrity violations"))
            return new(L.P("Walang sira. Wala ka nang kailangang gawin.", "Nothing broken. Nothing else to do."), Array.Empty<string>(), Level.Good);
        if (o.Contains("successfully repaired"))
            return new(L.P("Naayos ang mga sirang file. I-restart ang PC.", "Broken files were fixed. Restart the PC."),
                new[]
                {
                    L.P("I-save ang ginagawa mo, tapos pindutin ang Restart now.", "Save your work, then press Restart now."),
                    L.P("Pagkatapos mag-restart, patakbuhin ulit ang SFC para siguradong malinis na.", "After the restart, run SFC once more to be sure it's clean."),
                }, Level.Warn, Restart: true);
        if (o.Contains("unable to fix") || o.Contains("could not fix"))
            return new(L.P("May sirang file na hindi naayos. Patakbuhin ang DISM.", "Some broken files couldn't be fixed. Run DISM."),
                new[]
                {
                    L.P("Siguraduhing may internet.", "Make sure you're online."),
                    L.P("Pindutin ang Run DISM (10 hanggang 30 minuto).", "Press Run DISM (10 to 30 minutes)."),
                    L.P("Pagkatapos, patakbuhin ulit ang SFC, tapos i-restart ang PC.", "Then run SFC again and restart the PC."),
                }, Level.Bad, Next: "dism");
        if (o.Contains("repair pending") || o.Contains("pending"))
            return new(L.P("May naka-pending na ayos ng Windows. I-restart muna.", "Windows has a repair waiting. Restart first."),
                new[] { L.P("I-restart ang PC, tapos patakbuhin ulit ang SFC.", "Restart the PC, then run SFC again.") }, Level.Warn, Restart: true);
        if (o.Contains("could not perform"))
            return new(L.P("Hindi natuloy ang SFC.", "SFC couldn't run."),
                new[] { L.P("I-restart ang PC at subukan ulit.", "Restart the PC and try again."), L.P("Kung ayaw pa rin, patakbuhin muna ang DISM.", "If it still fails, run DISM first.") }, Level.Warn, Restart: true, Next: "dism");
        return exitCode == 0
            ? new(L.P("Tapos ang SFC.", "SFC finished."), new[] { L.P("Basahin ang log sa itaas. Kung may binanggit na sira, i-restart ang PC.", "Read the log above. If it mentions anything broken, restart the PC.") }, Level.Info)
            : new(L.P("May error ang SFC.", "SFC reported an error."), new[] { L.P("I-restart ang PC at patakbuhin ang DISM, tapos SFC ulit.", "Restart the PC, run DISM, then SFC again.") }, Level.Bad, Restart: true, Next: "dism");
    }

    public static Advice ForDism(string output, int exitCode)
    {
        var o = output.ToLowerInvariant();
        if (exitCode == 0 && (o.Contains("completed successfully") || o.Contains("no component store corruption")))
            return new(L.P("Maayos na ang Windows image. Patakbuhin ulit ang SFC.", "The Windows image is good now. Run SFC again."),
                new[]
                {
                    L.P("Pindutin ang Run SFC again.", "Press Run SFC again."),
                    L.P("Kapag tapos na, i-restart ang PC.", "When it's done, restart the PC."),
                }, Level.Warn, Next: "sfc");
        return new(L.P("Hindi natapos ang DISM.", "DISM didn't finish."),
            new[]
            {
                L.P("Siguraduhing may internet at hindi naka-pause ang Windows Update.", "Make sure you're online and Windows Update isn't paused."),
                L.P("I-restart ang PC at subukan ulit.", "Restart the PC and try again."),
            }, Level.Bad, Restart: true);
    }

    /// <summary>Device Manager error codes, in plain words.</summary>
    public static (string what, string fix) DriverCode(int code) => code switch
    {
        1 or 18 => (L.P("Hindi naka-setup nang tama ang driver", "Driver isn't set up right"), L.P("I-reinstall ang driver: Uninstall device, tapos i-restart.", "Reinstall the driver: Uninstall device, then restart.")),
        3 => (L.P("Sira ang driver o kulang sa memory", "Driver is corrupt or out of memory"), L.P("I-uninstall ang device at i-restart para ma-install ulit.", "Uninstall the device and restart to reinstall it.")),
        10 => (L.P("Ayaw mag-start ng device", "Device can't start"), L.P("I-update ang driver mula sa Windows Update o sa HP Support Assistant.", "Update the driver from Windows Update or HP Support Assistant.")),
        12 => (L.P("Kulang ang resources ng device", "Not enough free resources"), L.P("I-restart. Kung ganoon pa rin, i-update ang BIOS at drivers.", "Restart. If it stays, update the BIOS and drivers.")),
        14 => (L.P("Kailangang i-restart ang PC", "PC needs a restart"), L.P("I-restart ang PC.", "Restart the PC.")),
        19 => (L.P("Sira ang setting ng device sa registry", "Device settings in the registry are broken"), L.P("I-uninstall ang device at i-restart.", "Uninstall the device and restart.")),
        21 or 47 => (L.P("Tinatanggal o hindi pa handa ang device", "Device is being removed or isn't ready"), L.P("I-restart ang PC.", "Restart the PC.")),
        22 => (L.P("Naka-disable ang device", "Device is disabled"), L.P("Sa Device Manager: right-click, Enable device.", "In Device Manager: right-click, Enable device.")),
        24 => (L.P("Hindi nakikita ang device o kulang ang driver", "Device not present or driver missing"), L.P("I-check ang koneksyon at i-update ang driver.", "Check the connection and update the driver.")),
        28 => (L.P("Walang naka-install na driver", "No driver installed"), L.P("I-install ang driver: Windows Update > Optional updates, o HP Support Assistant.", "Install the driver: Windows Update > Optional updates, or HP Support Assistant.")),
        31 => (L.P("Hindi gumagana nang maayos ang device", "Device isn't working properly"), L.P("I-update o i-reinstall ang driver.", "Update or reinstall the driver.")),
        32 => (L.P("Naka-disable ang driver service", "Driver service is disabled"), L.P("I-reinstall ang driver.", "Reinstall the driver.")),
        37 or 39 or 41 => (L.P("Sira o nawawala ang driver", "Driver is corrupt or missing"), L.P("I-uninstall ang device (i-check ang Delete the driver), tapos i-restart para ma-install ulit.", "Uninstall the device (tick Delete the driver), then restart to reinstall.")),
        43 => (L.P("Pinahinto ng Windows dahil nag-error ang device", "Windows stopped it because it reported a problem"), L.P("I-restart. Kung GPU ito, i-update ang graphics driver.", "Restart. If it's the GPU, update the graphics driver.")),
        45 => (L.P("Hindi nakakabit ang device ngayon", "Device isn't connected right now"), L.P("Normal ito kung tinanggal mo ang device.", "Normal if you unplugged it.")),
        48 or 52 => (L.P("Naka-block o hindi verified ang driver", "Driver is blocked or not signed"), L.P("Kumuha ng bagong driver mula sa gumawa ng device.", "Get a newer driver from the device maker.")),
        _ => (L.P($"May problema (code {code})", $"Has a problem (code {code})"), L.P("I-update o i-reinstall ang driver.", "Update or reinstall the driver.")),
    };

    /// <summary>A Discord-style shortcut whose target moved to a newer "app-x.y.z" folder.</summary>
    public static string? NewerVersionedTarget(string missingTarget, IEnumerable<string> siblingDirs)
    {
        var m = System.Text.RegularExpressions.Regex.Match(missingTarget, @"^(?<base>.+\\)app-[\d.]+\\(?<rest>.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        Version? best = null; string? bestDir = null;
        foreach (var d in siblingDirs)
        {
            var name = d[(d.TrimEnd('\\').LastIndexOf('\\') + 1)..].TrimEnd('\\');
            if (!name.StartsWith("app-", StringComparison.OrdinalIgnoreCase) || !Version.TryParse(name[4..], out var v)) continue;
            if (best is null || v > best) { best = v; bestDir = d.TrimEnd('\\'); }
        }
        return bestDir is null ? null : bestDir + "\\" + m.Groups["rest"].Value;
    }
}
