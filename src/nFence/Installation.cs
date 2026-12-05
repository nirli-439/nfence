using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace NFence;

/// <summary>Per-user installation; never requires administrator privileges.</summary>
internal static class Installation
{
    internal const string StopEvent = @"Local\nFence.Stop";
    internal static readonly string[] Commands = { "show", "toggle", "new-fence" };
    internal static string CommandEvent(string command) => @"Local\nFence." + command;
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\nFence";
    internal static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nFence");
    internal static string ExecutablePath => Path.Combine(DirectoryPath, "nFence.exe");
    private static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "nFence.lnk");

    internal static bool HandleLaunch(string[] args)
    {
        if (args.Contains("--quit"))
        {
            try { using var signal = EventWaitHandle.OpenExisting(StopEvent); signal.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            return true;
        }
        foreach (string command in Commands)
        {
            if (!args.Contains("--" + command)) continue;
            try
            {
                using var signal = EventWaitHandle.OpenExisting(CommandEvent(command));
                signal.Set();
                return true;
            }
            catch (WaitHandleCannotBeOpenedException) { }
        }
        if (args.Contains("--portable")) return false;
        string source = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate nFence.exe.");
        if (string.Equals(source, ExecutablePath, StringComparison.OrdinalIgnoreCase)) return false;
        // Installation requires the self-contained single-file release, not a development apphost.
        if (File.Exists(Path.ChangeExtension(source, ".dll")))
        {
            if (args.Contains("--install")) throw new InvalidOperationException("Publish a self-contained single-file build before installing.");
            return false;
        }

        bool fresh = !File.Exists(ExecutablePath);
        if (!fresh)
        {
            // Signal directly: older releases do not understand --quit and would launch instead.
            try { using var signal = EventWaitHandle.OpenExisting(StopEvent); signal.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
        }
        Directory.CreateDirectory(DirectoryPath);
        // A running copy needs time to save its layout and release the executable.
        for (int attempt = 0; ; attempt++)
        {
            try { File.Copy(source, ExecutablePath, true); break; }
            catch (IOException) when (attempt < 40) { Thread.Sleep(250); }
        }
        using (var existingRegistration = Registry.CurrentUser.OpenSubKey(UninstallKey))
            Register(fresh || existingRegistration == null);
        var launch = new ProcessStartInfo(ExecutablePath) { UseShellExecute = true, WorkingDirectory = DirectoryPath };
        foreach (string command in Commands)
            if (args.Contains("--" + command)) launch.ArgumentList.Add("--" + command);
        Process.Start(launch);
        return true;
    }

    internal static void Register(bool enableStartup)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        object? link = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);
            dynamic shortcuts = shell;
            link = shortcuts.CreateShortcut(ShortcutPath);
            dynamic shortcut = link;
            shortcut.TargetPath = ExecutablePath;
            shortcut.Arguments = "--show";
            shortcut.WorkingDirectory = DirectoryPath;
            shortcut.IconLocation = ExecutablePath + ",0";
            shortcut.Description = "nFence desktop organizer";
            shortcut.Save();
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
        if (enableStartup)
        {
            using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            run.SetValue("nFence", $"\"{ExecutablePath}\"");
        }
        string script = Path.Combine(DirectoryPath, "Uninstall.ps1");
        File.WriteAllText(script, """
            $ErrorActionPreference = 'Stop'
            $installRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'Programs\nFence'))
            if ([IO.Path]::GetFullPath($PSScriptRoot) -ne $installRoot) { throw 'Unexpected uninstall directory.' }
            $exe = Join-Path $installRoot 'nFence.exe'
            if (Test-Path -LiteralPath $exe) { & $exe --quit }
            for ($i = 0; $i -lt 40; $i++) {
                $running = Get-Process nFence -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
                if (-not $running) { break }
                Start-Sleep -Milliseconds 250
            }
            if ($running) { throw 'nFence did not exit. Close it and try again.' }
            Remove-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name nFence -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nFence' -ErrorAction SilentlyContinue
            $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'nFence.lnk'
            Remove-Item -LiteralPath $shortcut -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $installRoot -Recurse -Force
            # Layout settings and nFence Storage belong to the user and are preserved.
            """);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "nFence");
        key.SetValue("DisplayVersion", typeof(App).Assembly.GetName().Version!.ToString(3));
        key.SetValue("Publisher", "nirli-439");
        key.SetValue("DisplayIcon", ExecutablePath);
        key.SetValue("InstallLocation", DirectoryPath);
        key.SetValue("URLInfoAbout", "https://github.com/nirli-439/nfence");
        key.SetValue("UninstallString", $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{script}\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }
}
