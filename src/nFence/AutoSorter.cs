using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace NFence;

/// <summary>Moves desktop items into fences whose rules match them.</summary>
public sealed class AutoSorter : IDisposable
{
    private static readonly HashSet<string> TempExts = new(StringComparer.OrdinalIgnoreCase)
        { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload" };

    private readonly App app;
    private readonly DispatcherTimer timer;
    private readonly Dictionary<string, int> pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? watcher;

    public AutoSorter(App app)
    {
        this.app = app;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => ProcessPending();
    }

    public bool Enabled
    {
        get => watcher != null;
        set
        {
            watcher?.Dispose();
            watcher = null;
            if (!value) return;
            try
            {
                watcher = new FileSystemWatcher(App.DesktopPath)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    IncludeSubdirectories = false,
                };
                watcher.Created += (_, e) => Enqueue(e.FullPath);
                watcher.Renamed += (_, e) => Enqueue(e.FullPath);
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { SettingsStore.Log(ex); watcher = null; }
        }
    }

    private void Enqueue(string path) => app.Dispatcher.BeginInvoke(() =>
    {
        pending[path] = 0;
        timer.Stop();
        timer.Start();
    });

    private void ProcessPending()
    {
        timer.Stop();
        foreach (var path in pending.Keys.ToList())
        {
            var result = TrySort(path);
            if (result == false && pending[path] < 40) pending[path]++; // file still being written: retry
            else pending.Remove(path);
        }
        if (pending.Count > 0) timer.Start();
    }

    /// <summary>Sorts everything currently on the desktop. Returns the number of items moved.</summary>
    public int SortAll()
    {
        int moved = 0;
        try
        {
            foreach (var p in Directory.EnumerateFileSystemEntries(App.DesktopPath))
                if (TrySort(p) == true && !PathUtil.Exists(p)) moved++;
        }
        catch (Exception ex) { SettingsStore.Log(ex); }
        return moved;
    }

    /// <returns>true = handled (moved or not applicable), false = busy, try later.</returns>
    private bool TrySort(string path)
    {
        try
        {
            bool isDir = Directory.Exists(path);
            if (!isDir && !File.Exists(path)) return true;
            var name = Path.GetFileName(path);
            var attrs = File.GetAttributes(path);
            if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || TempExts.Contains(Path.GetExtension(name))) return true;

            var fence = app.Settings.Fences.FirstOrDefault(f => f.Rules.Count > 0 && f.Matches(name, isDir) && Directory.Exists(f.FolderPath));
            if (fence == null) return true;

            var dest = PathUtil.Unique(Path.Combine(fence.FolderPath, name));
            if (isDir)
            {
                Directory.Move(path, dest);
            }
            else
            {
                try { using var _ = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { return false; }
                File.Move(path, dest);
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (Exception ex) { SettingsStore.Log(ex); return true; }
    }

    public void Dispose()
    {
        timer.Stop();
        watcher?.Dispose();
    }
}
