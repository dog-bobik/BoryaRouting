using System.IO;
using Microsoft.Win32;

namespace TrafikRuler.Core;

internal static class HappIntegration
{
    internal static bool IsTunnelLoop(string imagePath, AdapterInfo target)
    {
        if (!string.Equals(target.Name, "happ-tun", StringComparison.OrdinalIgnoreCase))
            return false;
        return IsHappCore(imagePath);
    }

    internal static bool IsHappCore(string imagePath)
    {
        string normalized = imagePath.Replace('/', '\\');
        string file = Path.GetFileName(normalized);
        if (!file.Equals("xray.exe", StringComparison.OrdinalIgnoreCase)
            && !file.Equals("sing-box.exe", StringComparison.OrdinalIgnoreCase)
            && !file.Equals("happd.exe", StringComparison.OrdinalIgnoreCase))
            return false;
        return normalized.Contains(@"\FlyFrogLLC\Happ\", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasEnabledSystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            return key?.GetValue("ProxyEnable") is int enabled && enabled != 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }
}
