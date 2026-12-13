namespace GameBooster.Core;

/// <summary>Windows' own on/off switch for startup apps (the same one Task Manager uses).</summary>
public static class StartupRules
{
    /// <summary>StartupApproved value: first byte even = on, odd = off. No value = on.</summary>
    public static bool IsEnabled(byte[]? approved) => approved is null || approved.Length == 0 || (approved[0] & 1) == 0;

    /// <summary>12-byte value: 02 (on) or 03 (off), then 3 zero bytes, then the time it was changed.</summary>
    public static byte[] Make(bool enabled, DateTime nowUtc)
    {
        var b = new byte[12];
        b[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(nowUtc.ToFileTimeUtc()).CopyTo(b, 4);
        return b;
    }

    /// <summary>The program path from a Run value like "\"C:\\x\\app.exe\" --min".</summary>
    public static string? ExeOf(string command)
    {
        var c = command.Trim();
        if (c.StartsWith('"')) { var e = c.IndexOf('"', 1); return e > 1 ? c[1..e] : null; }
        var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? c[..(i + 4)] : c.Split(' ')[0];
    }
}
