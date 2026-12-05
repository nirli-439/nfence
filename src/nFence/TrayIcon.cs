using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace NFence;

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly App app;

    public TrayIcon(App app)
    {
        this.app = app;
        icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "nFence",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        icon.ContextMenuStrip.Opening += (_, e) => { Build(); e.Cancel = false; };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) app.ToggleFences(); };
        Build();
    }

    private static Icon LoadIcon()
    {
        try
        {
            using var s = typeof(TrayIcon).Assembly.GetManifestResourceStream("nfence.ico");
            if (s != null) return new Icon(s, SystemInformation.SmallIconSize);
        }
        catch { }
        return SystemIcons.Application;
    }

    public void ShowBalloon(string title, string text) => icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

    private static ToolStripMenuItem Item(string text, Action onClick, bool? check = null)
    {
        var mi = new ToolStripMenuItem(text);
        if (check.HasValue) mi.Checked = check.Value;
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private void Build()
    {
        var m = icon.ContextMenuStrip!;
        m.Items.Clear();
        var header = new ToolStripMenuItem("nFence") { Enabled = false };
        header.Font = new Font(header.Font, System.Drawing.FontStyle.Bold);
        m.Items.Add(header);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("New fence", () => app.CreateFence("New Fence")));
        m.Items.Add(Item("New folder portal…", app.CreatePortal));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item(app.FencesHidden ? "Show fences\tCtrl+Alt+H" : "Hide fences\tCtrl+Alt+H", app.ToggleFences));
        m.Items.Add(Item("Sort desktop now", app.SortDesktopNow));
        m.Items.Add(Item("Auto-sort new desktop items", app.ToggleAutoSort, app.Settings.AutoSort));
        m.Items.Add(Item("Double-click desktop to hide fences", app.ToggleQuickHide, app.Settings.QuickHide));
        m.Items.Add(Item("Start with Windows", app.ToggleStartup, App.StartsWithWindows));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Open storage folder", () => Process.Start(new ProcessStartInfo(app.StorageRoot) { UseShellExecute = true })));
        m.Items.Add(Item("Get updates", () => Process.Start(new ProcessStartInfo("https://github.com/nirli-439/nfence/releases/latest") { UseShellExecute = true })));
        m.Items.Add(Item("Exit", app.Quit));
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
