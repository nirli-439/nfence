using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace NFence;

public partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int HotkeyId = 0x4E46;

    public AppSettings Settings { get; private set; } = new();
    public List<FenceWindow> Fences { get; } = new();
    public bool FencesHidden { get; private set; }

    public static string DesktopPath => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public string StorageRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "nFence Storage");

    private Mutex? mutex;
    private bool ownsMutex;
    private EventWaitHandle? stopEvent;
    private RegisteredWaitHandle? stopWait;
    private readonly List<(EventWaitHandle Signal, RegisteredWaitHandle Wait)> commandWaits = new();
    private DispatcherTimer? saveTimer;
    private TrayIcon? tray;
    private DesktopHook? hook;
    private AutoSorter? sorter;
    private HwndSource? messageWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            if (Installation.HandleLaunch(e.Args)) { Shutdown(); return; }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Couldn't install nFence:\n{ex.Message}", "nFence", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        mutex = new Mutex(true, @"Local\nFence.SingleInstance", out bool created);
        ownsMutex = created;
        if (!created)
        {
            try { using var signal = EventWaitHandle.OpenExisting(Installation.CommandEvent("show")); signal.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }

        stopEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Installation.StopEvent);
        stopWait = ThreadPool.RegisterWaitForSingleObject(stopEvent, (_, _) => Dispatcher.BeginInvoke(Quit), null, Timeout.Infinite, false);

        DispatcherUnhandledException += (_, ex) =>
        {
            SettingsStore.Log(ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => { if (ex.ExceptionObject is Exception x) SettingsStore.Log(x); };

        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        saveTimer.Tick += (_, _) => SaveNow();

        Settings = SettingsStore.Load();
        Directory.CreateDirectory(StorageRoot);

        bool firstRun = !Settings.Initialized;
        if (firstRun) CreateDefaultFences();
        Settings.Initialized = true;

        foreach (var f in Settings.Fences.ToList()) ShowFence(f);

        tray = new TrayIcon(this);
        hook = new DesktopHook();
        hook.DesktopDoubleClick += () => { if (Settings.QuickHide) ToggleFences(); };
        sorter = new AutoSorter(this) { Enabled = Settings.AutoSort };
        RegisterHotkey();
        SaveNow();

        foreach (string command in Installation.Commands)
        {
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Installation.CommandEvent(command));
            var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.BeginInvoke(() => RunCommand(command)), null, Timeout.Infinite, false);
            commandWaits.Add((signal, wait));
            if (e.Args.Contains("--" + command)) RunCommand(command);
        }

        if (firstRun)
            tray.ShowBalloon("nFence is running",
                "Drag desktop items into a fence. Click a title to roll it up, double-click the desktop to hide all fences. Right-click the tray icon for more.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ownsMutex) SaveNow();
        stopWait?.Unregister(null);
        stopEvent?.Dispose();
        foreach (var command in commandWaits) { command.Wait.Unregister(null); command.Signal.Dispose(); }
        hook?.Dispose();
        sorter?.Dispose();
        tray?.Dispose();
        if (messageWindow != null)
        {
            Native.UnregisterHotKey(messageWindow.Handle, HotkeyId);
            messageWindow.Dispose();
        }
        if (ownsMutex) mutex?.ReleaseMutex();
        mutex?.Dispose();
        base.OnExit(e);
    }

    public void Quit()
    {
        foreach (var f in Fences.ToList()) f.Close();
        Shutdown();
    }

    private void RunCommand(string command)
    {
        if (command == "toggle") ToggleFences();
        else if (command == "new-fence") CreateFence("New Fence");
        else if (command == "show" && FencesHidden) ToggleFences();
    }

    // ---------------------------------------------------------------- persistence

    public void RequestSave()
    {
        if (saveTimer == null) return;
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void SaveNow()
    {
        saveTimer?.Stop();
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { SettingsStore.Log(ex); }
    }

    // ---------------------------------------------------------------- fences

    private FenceWindow ShowFence(FenceModel model)
    {
        var w = new FenceWindow(model, this);
        Fences.Add(w);
        w.Closed += (_, _) => Fences.Remove(w);
        if (!FencesHidden) w.Show();
        return w;
    }

    private string CreateStorageFolder(string title)
    {
        var path = PathUtil.Unique(Path.Combine(StorageRoot, PathUtil.Sanitize(title)));
        Directory.CreateDirectory(path);
        return path;
    }

    private void CreateDefaultFences()
    {
        var wa = SystemParameters.WorkArea;
        var defaults = new (string Title, string Color, string[] Rules)[]
        {
            ("Apps", "#0E4C6E", new[] { ".lnk", ".url", ".exe", ".appref-ms" }),
            ("Documents", "#1E1E1E", new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".csv", ".md", ".rtf" }),
            ("Media", "#4A2650", new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".mp4", ".mov", ".mkv", ".mp3", ".wav" }),
        };
        double w = 340, h = 200, gap = 16;
        for (int i = 0; i < defaults.Length; i++)
        {
            var d = defaults[i];
            Settings.Fences.Add(new FenceModel
            {
                Title = d.Title,
                Color = d.Color,
                Rules = d.Rules.ToList(),
                FolderPath = CreateStorageFolder(d.Title),
                X = Math.Round(wa.Right - w - 24),
                Y = Math.Round(wa.Top + 24 + i * (h + gap)),
                Width = w,
                Height = h,
            });
        }
    }

    public FenceWindow CreateFence(string title, bool portal = false, string? folder = null, FenceWindow? nearWindow = null)
    {
        if (FencesHidden) ToggleFences();
        var wa = SystemParameters.WorkArea;
        int n = Fences.Count;
        var model = new FenceModel
        {
            Title = title,
            Portal = portal,
            FolderPath = portal ? folder! : CreateStorageFolder(title),
            X = nearWindow != null ? nearWindow.Left + 30 : wa.Left + 160 + (n % 8) * 30,
            Y = nearWindow != null ? nearWindow.Top + 30 : wa.Top + 80 + (n % 8) * 30,
        };
        Settings.Fences.Add(model);
        var w = ShowFence(model);
        RequestSave();
        if (!portal) w.Dispatcher.BeginInvoke(w.BeginRename, DispatcherPriority.ApplicationIdle);
        return w;
    }

    public void CreatePortal()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose a folder to show as a portal fence",
            UseDescriptionForTitle = true,
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        var name = Path.GetFileName(dlg.SelectedPath.TrimEnd('\\'));
        CreateFence(string.IsNullOrEmpty(name) ? dlg.SelectedPath : name, portal: true, folder: dlg.SelectedPath);
    }

    public void DeleteFence(FenceWindow w)
    {
        var m = w.Model;
        if (!m.Portal)
        {
            bool hasItems = Directory.Exists(m.FolderPath) && Directory.EnumerateFileSystemEntries(m.FolderPath).Any();
            var msg = hasItems
                ? $"Delete the fence \"{m.Title}\"?\n\nIts items will be moved back to your desktop."
                : $"Delete the fence \"{m.Title}\"?";
            if (MessageBox.Show(msg, "nFence", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (hasItems)
                TransferInto(Directory.GetFileSystemEntries(m.FolderPath), DesktopPath, copy: false);
            try
            {
                if (Directory.Exists(m.FolderPath) && !Directory.EnumerateFileSystemEntries(m.FolderPath).Any())
                    Directory.Delete(m.FolderPath);
            }
            catch (Exception ex) { SettingsStore.Log(ex); }
        }
        Settings.Fences.Remove(m);
        w.Close();
        RequestSave();
    }

    /// <summary>Moves (or copies) files/folders into a directory with shell UI for progress, conflicts and elevation.</summary>
    public static void TransferInto(string[] sources, string destDir, bool copy)
    {
        foreach (var raw in sources)
        {
            var src = raw.TrimEnd('\\');
            if (string.IsNullOrEmpty(Path.GetFileName(src))) continue; // drive roots
            bool isDir = Directory.Exists(src);
            if (!isDir && !File.Exists(src)) continue;
            if (!copy && PathUtil.SameDir(Path.GetDirectoryName(src), destDir)) continue;
            if (isDir && (destDir + "\\").StartsWith(src + "\\", StringComparison.OrdinalIgnoreCase)) continue; // into itself

            var dest = PathUtil.Unique(Path.Combine(destDir, Path.GetFileName(src)));
            try
            {
                if (isDir)
                {
                    if (copy) FileSystem.CopyDirectory(src, dest, UIOption.OnlyErrorDialogs);
                    else FileSystem.MoveDirectory(src, dest, UIOption.OnlyErrorDialogs);
                }
                else
                {
                    if (copy) FileSystem.CopyFile(src, dest, UIOption.OnlyErrorDialogs);
                    else FileSystem.MoveFile(src, dest, UIOption.OnlyErrorDialogs);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                SettingsStore.Log(ex);
                MessageBox.Show($"Couldn't move \"{Path.GetFileName(src)}\":\n{ex.Message}", "nFence",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    // ---------------------------------------------------------------- quick hide

    public void ToggleFences()
    {
        FencesHidden = !FencesHidden;
        var duration = TimeSpan.FromMilliseconds(180);
        foreach (var w in Fences)
        {
            if (FencesHidden)
            {
                var anim = new DoubleAnimation(0, duration);
                var win = w;
                anim.Completed += (_, _) => { if (FencesHidden) win.Hide(); };
                w.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            else
            {
                w.Opacity = 0;
                w.Show();
                w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration));
            }
        }
    }

    private void RegisterHotkey()
    {
        var p = new HwndSourceParameters("nFence.Messages") { ParentWindow = Native.HWND_MESSAGE, Width = 0, Height = 0, WindowStyle = 0 };
        messageWindow = new HwndSource(p);
        messageWindow.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId) { ToggleFences(); handled = true; }
            return IntPtr.Zero;
        });
        Native.RegisterHotKey(messageWindow.Handle, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x48 /* H */);
    }

    // ---------------------------------------------------------------- tray toggles

    public void ToggleQuickHide()
    {
        Settings.QuickHide = !Settings.QuickHide;
        RequestSave();
    }

    public void ToggleAutoSort()
    {
        Settings.AutoSort = !Settings.AutoSort;
        if (sorter != null) sorter.Enabled = Settings.AutoSort;
        RequestSave();
        if (Settings.AutoSort && !Settings.Fences.Any(f => f.Rules.Count > 0))
            MessageBox.Show("No fence has auto-sort rules yet. Open a fence's menu → Auto-sort rules… to add some.", "nFence");
    }

    public void SortDesktopNow()
    {
        if (!Settings.Fences.Any(f => f.Rules.Count > 0))
        {
            MessageBox.Show("No fence has auto-sort rules yet. Open a fence's menu → Auto-sort rules… to add some.", "nFence");
            return;
        }
        if (MessageBox.Show("Move desktop items into fences according to each fence's auto-sort rules?",
                "nFence", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        int moved = sorter?.SortAll() ?? 0;
        foreach (var f in Fences) f.ScheduleRefresh();
        tray?.ShowBalloon("Desktop sorted", moved == 1 ? "1 item was moved into a fence." : $"{moved} items were moved into fences.");
    }

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("nFence") is string;
        }
    }

    public void ToggleStartup()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (StartsWithWindows) key.DeleteValue("nFence", false);
        else key.SetValue("nFence", $"\"{Environment.ProcessPath}\"");
    }
}
