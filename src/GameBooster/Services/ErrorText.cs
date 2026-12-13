using System.IO;
using System.Security;
using GameBooster.Core;

namespace GameBooster.Services;

/// <summary>Turns an error into why it happened and what to do, in plain words.</summary>
public static class ErrorText
{
    public static string Explain(Exception ex, string what)
    {
        const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021), DirNotEmpty = unchecked((int)0x80070091);
        return ex switch
        {
            UnauthorizedAccessException or SecurityException when !Admin.IsAdmin() =>
                L.P($"{what}: kailangan ng permiso. Pindutin ang Run as Admin sa taas, tapos subukan ulit.", $"{what}: needs permission. Press Run as Admin at the top, then try again."),
            UnauthorizedAccessException or SecurityException =>
                L.P($"{what}: protektado ito ng Windows (TrustedInstaller), kaya hindi mabubura kahit admin. Hayaan na lang; hindi ito nakakaapekto sa bilis.",
                    $"{what}: Windows protects it (TrustedInstaller), so even admin can't delete it. Leave it; it doesn't slow anything down."),
            IOException io when io.HResult is SharingViolation or LockViolation =>
                L.P($"{what}: ginagamit pa ng isang app. Isara ang app na iyon (o i-restart ang PC), tapos subukan ulit bago buksan ang ibang apps.",
                    $"{what}: another app is still using it. Close that app (or restart the PC), then try again before opening other apps."),
            IOException io when io.HResult == DirNotEmpty =>
                L.P($"{what}: may bagong file na naisulat habang binubura. Subukan ulit.", $"{what}: a new file appeared while deleting. Try again."),
            PathTooLongException =>
                L.P($"{what}: sobrang haba ng path. Buksan ang folder at burahin nang manu-mano.", $"{what}: the path is too long. Open the folder and delete it by hand."),
            _ => $"{what}: {ex.Message}",
        };
    }
}
