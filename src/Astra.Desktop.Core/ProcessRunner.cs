using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Astra.Desktop.Core;

internal static class ProcessRunner
{
    /// <summary>Is a process with this pid alive (also true for one owned by another user).</summary>
    public static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true;
        }
    }

    /// <summary>Runs a command with a 5 s limit; stdout, or null when it fails or cannot run.</summary>
    public static async Task<string?> RunAsync(string command, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(command) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            return p.ExitCode == 0 ? await stdout : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts the server detached, its stdout and stderr appended to <paramref name="logFile"/>. The redirect is a file the child
    /// writes itself, not a pipe the desktop holds: a pipe would break the server's console writes the moment the desktop exits.
    /// On Unix the shell's <c>exec</c> keeps the server's pid the child's pid. Windows starts the server directly with the log's
    /// handle as its stdout/stderr — never through cmd.exe, which some machines have set to run as administrator
    /// (AppCompatFlags RUNASADMIN), so starting it from this unelevated app failed with "the requested operation requires elevation".
    /// </summary>
    public static Process StartDetached(string binary, string[] args, string logFile)
    {
        if (OperatingSystem.IsWindows())
        {
            using var log = OpenForAppend(logFile);
            var direct = new ProcessStartInfo(binary)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputHandle = log,
                StandardErrorHandle = log,
            };
            foreach (var a in args) direct.ArgumentList.Add(a);
            return Process.Start(direct) ?? throw new InvalidOperationException($"failed to launch {binary}");
        }
        var psi = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true, FileName = "/bin/sh" };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("exec \"$0\" \"$@\" >> \"$ASTRA_LOG_FILE\" 2>&1");
        psi.ArgumentList.Add(binary);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["ASTRA_LOG_FILE"] = logFile;
        return Process.Start(psi) ?? throw new InvalidOperationException($"failed to launch {binary}");
    }

    // FileMode.Append only seeks inside .NET: a child given that handle writes from the start of the file, over what is there. With append access
    // and nothing else Windows puts every write at the end, also while the server's own logger writes to the same file.
    [SupportedOSPlatform("windows")]
    private static SafeFileHandle OpenForAppend(string path)
    {
        const uint appendAndSynchronize = 0x0004 | 0x00100000, shareReadWrite = 0x1 | 0x2, openAlways = 4, normal = 0x80;
        var handle = CreateFile(path, appendAndSynchronize, shareReadWrite, IntPtr.Zero, openAlways, normal, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new IOException($"cannot open {path}: {Marshal.GetPInvokeErrorMessage(error)}");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
