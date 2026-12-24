using System.Diagnostics;

namespace Astra.Desktop.Platform;

/// <summary>Hands a file, a folder or an address to the OS (Electron <c>shell.openPath</c>).</summary>
internal static class OsOpen
{
    public static bool Open(string path)
    {
        try
        {
            var info = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true };
            if (OperatingSystem.IsMacOS()) info.FileName = "open";
            else if (OperatingSystem.IsWindows()) { info.FileName = "explorer.exe"; }
            else info.FileName = "xdg-open";
            info.ArgumentList.Add(path);
            using var process = Process.Start(info);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
