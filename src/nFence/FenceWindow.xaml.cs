using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;

namespace NFence;

public partial class FenceWindow : Window
{
    public const double TitleHeight = 30;
    public const double CornerRadius = 12;
    private static double RolledHeight => TitleHeight + 2;
    private static readonly uint TaskbarCreatedMsg = Native.RegisterWindowMessage("TaskbarCreated");

    public static readonly (string Name, string Hex)[] Palette =
    {
        ("Charcoal", "#1E1E1E"), ("Slate", "#2B3A4A"), ("Ocean", "#0E4C6E"), ("Teal", "#0F5E5A"),
        ("Forest", "#1E4D2B"), ("Plum", "#4A2650"), ("Wine", "#5C1F2A"), ("Amber", "#7A5312"),
        ("Frost", "#F2F2F2"),
    };

    public FenceModel Model { get; }
    private readonly App app;
    private IntPtr hwnd;
    private FileSystemWatcher? watcher;
    private readonly DispatcherTimer refreshTimer, collapseTimer, clickTimer;
    private string currentPath;
    private bool hoverExpanded, titleDown, menuOpen, renaming;
    private Point titleDownPt, listDownPt;
    private FenceItem? listDownItem;
    private int itemCount;
    private bool resizing;
    private const int WM_SIZING = 0x0214, WM_EXITSIZEMOVE = 0x0232;

    public FenceWindow(FenceModel model, App app)
    {
        InitializeComponent();
        Model = model;
        this.app = app;
        currentPath = model.FolderPath;

        refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        refreshTimer.Tick += (_, _) => { refreshTimer.Stop(); LoadItems(); };
        collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        collapseTimer.Tick += (_, _) =>
        {
            collapseTimer.Stop();
            if (hoverExpanded && !IsMouseOver && !menuOpen && !renaming) CollapseHover();
        };
        clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Native.GetDoubleClickTime()) };
        clickTimer.Tick += (_, _) => { clickTimer.Stop(); ToggleRollup(); };

        Left = model.X;
        Top = model.Y;
        Width = model.Width;
        Height = model.RolledUp ? RolledHeight : model.Height;

        UpdateTitle();
        ApplyAppearance();
        ApplyRolledState();

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => { EnsureFolder(); LoadItems(); StartWatcher(); };
        Closed += (_, _) => { watcher?.Dispose(); watcher = null; };
        LocationChanged += (_, _) => { if (!IsLoaded) return; Model.X = Left; Model.Y = Top; app.RequestSave(); };
        SizeChanged += OnSizeChanged;
        MouseEnter += OnMouseEnterFence;
        MouseLeave += OnMouseLeaveFence;

        TitleBar.MouseLeftButtonDown += TitleBar_MouseDown;
        TitleBar.MouseMove += TitleBar_MouseMove;
        TitleBar.MouseLeftButtonUp += TitleBar_MouseUp;
        TitleBar.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowMenu(BuildFenceMenu(), null); };
        MenuButton.Click += (_, _) => ShowMenu(BuildFenceMenu(), MenuButton);
        BackButton.Click += (_, _) => NavigateUp();
        FitButton.Click += (_, _) => FitToContent();
        CloseButton.Click += (_, _) => app.DeleteFence(this);
        TitleEdit.KeyDown += TitleEdit_KeyDown;
        TitleEdit.LostKeyboardFocus += (_, _) => { if (renaming) CommitRename(); };

        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        Drop += OnDrop;
        DragLeave += (_, _) => { if (hoverExpanded) collapseTimer.Start(); };

        ItemsList.PreviewMouseLeftButtonDown += List_PreviewMouseDown;
        ItemsList.PreviewMouseMove += List_PreviewMouseMove;
        ItemsList.MouseDoubleClick += List_DoubleClick;
        ItemsList.ContextMenuOpening += List_ContextMenuOpening;
        ItemsList.KeyDown += List_KeyDown;
        ItemsList.ContextMenu = new ContextMenu(); // placeholder so ContextMenuOpening fires
    }

    // ---------------------------------------------------------------- desktop attachment

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        ex = (ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        AttachToDesktop();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        Native.SetBlur(hwnd, Model.Blur);
        UpdateRegion();
    }

    /// <summary>Clips the window (and the blur behind it) to the same rounded shape as the border.</summary>
    private void UpdateRegion()
    {
        if (hwnd == IntPtr.Zero) return;
        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        int w = (int)Math.Ceiling(ActualWidth * m.M11), h = (int)Math.Ceiling(ActualHeight * m.M22);
        if (w <= 0 || h <= 0) return;
        int d = (int)Math.Round(CornerRadius * 2 * m.M11);
        var rgn = Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d);
        if (Native.SetWindowRgn(hwnd, rgn, true) == 0) Native.DeleteObject(rgn); // on success the system owns the region
    }

    /// <summary>
    /// Owning the fence by the desktop (Progman) keeps it visible on "Show desktop" (Win+D)
    /// and keeps it hidden from Alt+Tab. WM_WINDOWPOSCHANGING keeps it pinned to the bottom.
    /// </summary>
    private void AttachToDesktop()
    {
        if (hwnd == IntPtr.Zero) return;
        var progman = Native.FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
            Native.SetWindowLongPtr(hwnd, Native.GWLP_HWNDPARENT, progman);
        Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_WINDOWPOSCHANGING)
        {
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
            if ((wp.flags & Native.SWP_NOZORDER) == 0)
            {
                wp.hwndInsertAfter = Native.HWND_BOTTOM;
                Marshal.StructureToPtr(wp, lParam, false);
            }
        }
        else if (msg == WM_SIZING && !resizing)
        {
            resizing = true;
            ItemsList.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 10 };
            EmptyHint.Effect = ItemsList.Effect;
            SizeOverlay.Visibility = Visibility.Visible;
            UpdateSizeText();
        }
        else if (msg == WM_EXITSIZEMOVE && resizing)
        {
            resizing = false;
            ItemsList.Effect = null;
            EmptyHint.Effect = null;
            SizeOverlay.Visibility = Visibility.Collapsed;
        }
        else if (msg == TaskbarCreatedMsg)
        {
            // Explorer restarted: re-attach to the new desktop window.
            Dispatcher.BeginInvoke(AttachToDesktop);
        }
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------- appearance

    public void UpdateTitle() => TitleText.Text = currentPath != Model.FolderPath
        ? Model.Title + "  ›  " + System.IO.Path.GetFileName(currentPath)
        : Model.Title;

    public void ApplyAppearance()
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(Model.Color); }
        catch { c = Colors.Black; }
        byte a = (byte)Math.Clamp(Model.Opacity * 255, 3, 255); // alpha 0 would make the layered window click-through
        Root.Background = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        TitleBar.Background = Brushes.Transparent; // title blends into the fence: same tint and blur as the body

        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        bool light = lum > 0.6 && Model.Opacity >= 0.4;
        Brush fg = light ? new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)) : Brushes.White;
        TitleText.Foreground = fg;
        ItemsList.Foreground = fg;
        MenuButton.Foreground = fg;
        FitButton.Foreground = fg;
        CloseButton.Foreground = fg;
        BackButton.Foreground = fg;
        EmptyHint.Foreground = fg;
        Root.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x33, 255, 255, 255));
        if (hwnd != IntPtr.Zero) Native.SetBlur(hwnd, Model.Blur);
    }

    private void ApplyRolledState()
    {
        bool collapsed = Model.RolledUp && !hoverExpanded;
        ItemsList.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        EmptyHint.Visibility = !collapsed && itemCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResizeMode = collapsed ? ResizeMode.NoResize : ResizeMode.CanResize;
    }

    // ---------------------------------------------------------------- roll-up

    public void ToggleRollup()
    {
        if (Model.RolledUp)
        {
            Model.RolledUp = false;
            hoverExpanded = false;
            Height = Model.Height;
        }
        else
        {
            if (!hoverExpanded) Model.Height = ActualHeight;
            Model.RolledUp = true;
            hoverExpanded = false;
            Height = RolledHeight;
        }
        ApplyRolledState();
        app.RequestSave();
    }

    private void ExpandHover()
    {
        if (!Model.RolledUp || hoverExpanded) return;
        hoverExpanded = true;
        Height = Model.Height;
        ApplyRolledState();
    }

    private void CollapseHover()
    {
        if (!hoverExpanded) return;
        hoverExpanded = false;
        Height = RolledHeight;
        ApplyRolledState();
    }

    private void OnMouseEnterFence(object sender, MouseEventArgs e)
    {
        SetTitleButtonsVisible(true);
        collapseTimer.Stop();
        ExpandHover();
    }

    private void OnMouseLeaveFence(object sender, MouseEventArgs e)
    {
        if (!menuOpen) SetTitleButtonsVisible(false);
        if (hoverExpanded) collapseTimer.Start();
    }

    /// <summary>Live "width × height" readout (in screen pixels) shown while the fence is being resized.</summary>
    private void UpdateSizeText()
    {
        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        SizeText.Text = $"{Math.Round(ActualWidth * m.M11)} × {Math.Round(ActualHeight * m.M22)}";
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateRegion();
        if (resizing) UpdateSizeText();
        if (!IsLoaded) return;
        Model.Width = ActualWidth;
        if (!Model.RolledUp || hoverExpanded) Model.Height = ActualHeight;
        app.RequestSave();
    }

    // ---------------------------------------------------------------- title bar: drag = move, double-click = roll up / unroll

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (renaming) return;
        if (e.ClickCount >= 2)
        {
            ToggleRollup();
            e.Handled = true;
            return;
        }
        titleDown = true;
        titleDownPt = e.GetPosition(this);
        TitleBar.CaptureMouse();
        e.Handled = true;
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!titleDown || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - titleDownPt.X) < 4 && Math.Abs(p.Y - titleDownPt.Y) < 4) return;
        titleDown = false;
        TitleBar.ReleaseMouseCapture();
        if (Model.Locked) return;
        try { DragMove(); } catch (InvalidOperationException) { }
        SnapPosition();
    }

    private void TitleBar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!titleDown) return;
        titleDown = false;
        TitleBar.ReleaseMouseCapture();
    }

    private void SnapPosition()
    {
        const double threshold = 12, gap = 8;
        double x = Left, y = Top, w = ActualWidth, h = ActualHeight;
        bool sx = false, sy = false;

        foreach (var o in app.Fences.Where(f => f != this && f.IsVisible))
        {
            var r = new Rect(o.Left, o.Top, o.ActualWidth, o.ActualHeight);
            foreach (var cx in new[] { r.Left, r.Right + gap, r.Left - w - gap, r.Right - w })
                if (!sx && Math.Abs(x - cx) < threshold) { x = cx; sx = true; }
            foreach (var cy in new[] { r.Top, r.Bottom + gap, r.Top - h - gap, r.Bottom - h })
                if (!sy && Math.Abs(y - cy) < threshold) { y = cy; sy = true; }
        }

        double g = Math.Max(1, app.Settings.Grid);
        if (!sx) x = Math.Round(x / g) * g;
        if (!sy) y = Math.Round(y / g) * g;
        Left = x;
        Top = y;
    }

    // ---------------------------------------------------------------- inline rename of the fence

    public void BeginRename()
    {
        renaming = true;
        ExpandHover();
        TitleEdit.Text = Model.Title;
        TitleEdit.Visibility = Visibility.Visible;
        TitleText.Visibility = Visibility.Hidden;
        Activate();
        TitleEdit.Focus();
        TitleEdit.SelectAll();
    }

    private void TitleEdit_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitRename(); e.Handled = true; }
        else if (e.Key == Key.Escape) { EndRename(); e.Handled = true; }
    }

    private void CommitRename()
    {
        var title = TitleEdit.Text.Trim();
        EndRename();
        if (title.Length == 0 || title == Model.Title) return;
        Model.Title = title;

        if (!Model.Portal && Directory.Exists(Model.FolderPath))
        {
            // keep the storage folder's name in sync with the fence title
            var target = PathUtil.Unique(System.IO.Path.Combine(app.StorageRoot, PathUtil.Sanitize(title)));
            try
            {
                watcher?.Dispose(); watcher = null;
                Directory.Move(Model.FolderPath, target);
                if (currentPath.StartsWith(Model.FolderPath, StringComparison.OrdinalIgnoreCase))
                    currentPath = target + currentPath[Model.FolderPath.Length..];
                Model.FolderPath = target;
            }
            catch { /* folder busy: keep the old folder name */ }
            StartWatcher();
            LoadItems();
        }
        UpdateTitle();
        app.RequestSave();
    }

    private void EndRename()
    {
        renaming = false;
        TitleEdit.Visibility = Visibility.Collapsed;
        TitleText.Visibility = Visibility.Visible;
        if (hoverExpanded && !IsMouseOver) collapseTimer.Start();
    }

    // ---------------------------------------------------------------- items

    private void EnsureFolder()
    {
        if (!Model.Portal)
        {
            try { Directory.CreateDirectory(Model.FolderPath); } catch { }
        }
        if (!Directory.Exists(currentPath)) currentPath = Model.FolderPath;
    }

    public void ScheduleRefresh()
    {
        refreshTimer.Stop();
        refreshTimer.Start();
    }

    public void LoadItems()
    {
        var items = new List<FenceItem>();
        if (Directory.Exists(currentPath))
        {
            try
            {
                foreach (var fsi in new DirectoryInfo(currentPath).EnumerateFileSystemInfos())
                {
                    if ((fsi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    try { items.Add(FenceItem.From(fsi, Model.IconSize)); } catch { }
                }
            }
            catch (Exception ex) { SettingsStore.Log(ex); }
        }

        IEnumerable<FenceItem> sorted = Model.SortBy switch
        {
            "Type" => items.OrderBy(i => !i.IsDir).ThenBy(i => i.Ext).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            "Modified" => items.OrderBy(i => !i.IsDir).ThenByDescending(i => i.Modified),
            _ => items.OrderBy(i => !i.IsDir).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        var selected = ItemsList.SelectedItems.Cast<FenceItem>().Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = sorted.ToList();
        ItemsList.ItemsSource = list;
        foreach (var it in list.Where(i => selected.Contains(i.Path))) ItemsList.SelectedItems.Add(it);

        itemCount = list.Count;
        EmptyHint.Text = Directory.Exists(currentPath) ? "Drag files here" : "Folder not found";
        BackButton.Visibility = currentPath != Model.FolderPath ? Visibility.Visible : Visibility.Collapsed;
        UpdateTitle();
        ApplyRolledState();
        if (Model.AutoFit && IsLoaded) Dispatcher.BeginInvoke(FitToContent, DispatcherPriority.Loaded);
    }

    private void SetTitleButtonsVisible(bool visible)
    {
        double o = visible ? 1 : 0;
        MenuButton.Opacity = o;
        FitButton.Opacity = o;
        CloseButton.Opacity = o;
    }

    /// <summary>
    /// Resizes the fence so every icon is visible without scrolling: keeps the current number of
    /// columns, trims unused width, and grows or shrinks the height to the last row of icons.
    /// </summary>
    public void FitToContent()
    {
        if (Model.RolledUp && !hoverExpanded) return;
        ItemsList.UpdateLayout();

        double contentW = 0, contentH = 0;
        var first = ItemsList.Items.Count > 0 ? ItemsList.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement : null;
        if (first != null && VisualTreeHelper.GetParent(first) is Panel panel)
        {
            foreach (var fe in panel.Children.OfType<FrameworkElement>().Where(c => c.IsVisible))
            {
                var p = fe.TranslatePoint(new Point(0, 0), panel);
                contentW = Math.Max(contentW, p.X + fe.ActualWidth + fe.Margin.Right);
                contentH = Math.Max(contentH, p.Y + fe.ActualHeight + fe.Margin.Bottom);
            }
        }
        else contentH = 60; // empty fence: room for the "Drag files here" hint

        TitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double titleW = TitleText.DesiredSize.Width + TitleText.Margin.Left + TitleText.Margin.Right + 4;

        var pad = ItemsList.Padding;
        double border = Root.BorderThickness.Left + Root.BorderThickness.Right;
        double w = Math.Max(Math.Max(MinWidth, titleW), contentW + pad.Left + pad.Right + border + 2);
        double h = TitleHeight + contentH + pad.Top + pad.Bottom + Root.BorderThickness.Top + Root.BorderThickness.Bottom + 2;

        // never grow over the screen edge or into a neighbouring fence
        const double gap = 8;
        double maxH = SystemParameters.WorkArea.Bottom - Top - 4;
        double maxW = SystemParameters.WorkArea.Right - Left - 4;
        foreach (var o in app.Fences.Where(f => f != this && f.IsVisible))
        {
            bool overlapsX = o.Left < Left + Math.Max(w, ActualWidth) && o.Left + o.ActualWidth > Left;
            bool overlapsY = o.Top < Top + Math.Max(h, ActualHeight) && o.Top + o.ActualHeight > Top;
            if (overlapsX && o.Top >= Top + TitleHeight) maxH = Math.Min(maxH, o.Top - gap - Top);
            if (overlapsY && o.Left >= Left + 20) maxW = Math.Min(maxW, o.Left - gap - Left);
        }
        maxH = Math.Max(MinHeight, maxH);
        if (h > maxH) { h = maxH; w += 10; } // not enough room: keep scrolling, leave room for the scrollbar
        w = Math.Min(w, Math.Max(MinWidth, maxW));

        Width = Math.Round(w);
        Height = Math.Round(h);
    }

    private void StartWatcher()
    {
        watcher?.Dispose();
        watcher = null;
        if (!Directory.Exists(currentPath)) return;
        try
        {
            watcher = new FileSystemWatcher(currentPath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                InternalBufferSize = 32 * 1024,
            };
            FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(ScheduleRefresh);
            watcher.Created += h;
            watcher.Deleted += h;
            watcher.Changed += h;
            watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(ScheduleRefresh);
            watcher.Error += (_, _) => Dispatcher.BeginInvoke(() => { StartWatcher(); ScheduleRefresh(); });
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { SettingsStore.Log(ex); }
    }

    private void NavigateTo(string path)
    {
        currentPath = path;
        StartWatcher();
        LoadItems();
    }

    private void NavigateUp()
    {
        if (currentPath == Model.FolderPath) return;
        var parent = System.IO.Path.GetDirectoryName(currentPath);
        NavigateTo(parent != null && parent.StartsWith(Model.FolderPath, StringComparison.OrdinalIgnoreCase) ? parent : Model.FolderPath);
    }

    private List<FenceItem> SelectedItems() => ItemsList.SelectedItems.Cast<FenceItem>().ToList();

    private static T? FindAncestor<T>(object? src) where T : DependencyObject
    {
        var d = src as DependencyObject;
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void OpenItem(FenceItem item)
    {
        if (item.IsDir && Model.Portal)
        {
            NavigateTo(item.Path);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true, WorkingDirectory = currentPath });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "nFence", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource)?.DataContext is FenceItem item) OpenItem(item);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        var sel = SelectedItems();
        if (e.Key == Key.Enter && sel.Count > 0) { foreach (var i in sel) OpenItem(i); e.Handled = true; }
        else if (e.Key == Key.Delete && sel.Count > 0) { DeleteItems(sel); e.Handled = true; }
        else if (e.Key == Key.F2 && sel.Count == 1) { RenameItem(sel[0]); e.Handled = true; }
        else if (e.Key == Key.Back) { NavigateUp(); e.Handled = true; }
    }

    // ---------------------------------------------------------------- drag out

    private void List_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        listDownPt = e.GetPosition(ItemsList);
        listDownItem = FindAncestor<ListBoxItem>(e.OriginalSource)?.DataContext as FenceItem;
        if (listDownItem == null) ItemsList.SelectedItems.Clear();
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || listDownItem == null) return;
        var p = e.GetPosition(ItemsList);
        if (Math.Abs(p.X - listDownPt.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - listDownPt.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var sel = SelectedItems();
        if (!sel.Contains(listDownItem)) sel = new List<FenceItem> { listDownItem };
        listDownItem = null;

        var data = new DataObject(DataFormats.FileDrop, sel.Select(i => i.Path).ToArray());
        try
        {
            DragDrop.DoDragDrop(ItemsList, data, DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
        }
        catch (Exception ex) { SettingsStore.Log(ex); }
        ScheduleRefresh();
    }

    // ---------------------------------------------------------------- drop in

    private static DragDropEffects EffectFor(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return DragDropEffects.None;
        return (e.KeyStates & DragDropKeyStates.ControlKey) != 0 ? DragDropEffects.Copy : DragDropEffects.Move;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        collapseTimer.Stop();
        ExpandHover();
        e.Effects = EffectFor(e);
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = EffectFor(e);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        bool copy = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;

        // dropping on a folder tile moves into that folder
        string dest = currentPath;
        if (FindAncestor<ListBoxItem>(e.OriginalSource)?.DataContext is FenceItem target && target.IsDir && !files.Contains(target.Path, StringComparer.OrdinalIgnoreCase))
            dest = target.Path;

        e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        Dispatcher.BeginInvoke(() => // let the drag source return before possibly showing shell progress UI
        {
            App.TransferInto(files, dest, copy);
            ScheduleRefresh();
            if (hoverExpanded && !IsMouseOver) collapseTimer.Start();
        });
    }

    // ---------------------------------------------------------------- item operations

    private void RenameItem(FenceItem item)
    {
        var shown = item.HidesExtension ? item.Name : item.FullName;
        var name = Dialogs.Prompt("Rename", "New name:", shown);
        if (string.IsNullOrWhiteSpace(name) || name == shown) return;
        if (item.HidesExtension) name += item.Ext;
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show("That name contains characters that aren't allowed.", "nFence");
            return;
        }
        var dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(item.Path)!, name);
        try
        {
            if (item.IsDir) Directory.Move(item.Path, dest); else File.Move(item.Path, dest);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "nFence", MessageBoxButton.OK, MessageBoxImage.Warning); }
        ScheduleRefresh();
    }

    private void DeleteItems(List<FenceItem> items)
    {
        foreach (var i in items)
        {
            try
            {
                if (i.IsDir) FileSystem.DeleteDirectory(i.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else FileSystem.DeleteFile(i.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { SettingsStore.Log(ex); }
        }
        ScheduleRefresh();
    }

    private void MoveItemsToDesktop(List<FenceItem> items)
    {
        App.TransferInto(items.Select(i => i.Path).ToArray(), App.DesktopPath, copy: false);
        ScheduleRefresh();
    }

    // ---------------------------------------------------------------- menus

    private static MenuItem MI(string header, Action onClick, bool? isChecked = null, bool enabled = true)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        if (isChecked.HasValue) m.IsChecked = isChecked.Value;
        m.Click += (_, _) => onClick();
        return m;
    }

    private void ShowMenu(ContextMenu menu, UIElement? anchor)
    {
        menuOpen = true;
        collapseTimer.Stop();
        menu.PlacementTarget = anchor ?? this;
        menu.Placement = anchor != null ? PlacementMode.Bottom : PlacementMode.MousePoint;
        menu.Closed += (_, _) =>
        {
            menuOpen = false;
            if (!IsMouseOver)
            {
                SetTitleButtonsVisible(false);
                if (hoverExpanded) collapseTimer.Start();
            }
        };
        menu.IsOpen = true;
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var lbi = FindAncestor<ListBoxItem>(e.OriginalSource);
        if (lbi?.DataContext is FenceItem item)
        {
            if (!lbi.IsSelected)
            {
                ItemsList.SelectedItems.Clear();
                lbi.IsSelected = true;
            }
            ShowMenu(BuildItemMenu(SelectedItems().DefaultIfEmpty(item).ToList()!), null);
        }
        else
        {
            ShowMenu(BuildFenceMenu(), null);
        }
    }

    private ContextMenu BuildItemMenu(List<FenceItem> items)
    {
        var first = items[0];
        bool single = items.Count == 1;
        var m = new ContextMenu();
        m.Items.Add(MI(single ? "Open" : $"Open {items.Count} items", () => items.ForEach(OpenItem)));
        if (single && first.IsDir && Model.Portal)
            m.Items.Add(MI("Open in Explorer", () => Process.Start(new ProcessStartInfo(first.Path) { UseShellExecute = true })));
        m.Items.Add(MI("Show in Explorer", () => Process.Start("explorer.exe", $"/select,\"{first.Path}\"")));
        m.Items.Add(new Separator());
        m.Items.Add(MI("Rename", () => RenameItem(first), enabled: single));
        m.Items.Add(MI("Move to desktop", () => MoveItemsToDesktop(items)));
        m.Items.Add(MI("Delete", () => DeleteItems(items)));
        m.Items.Add(new Separator());
        m.Items.Add(MI("Properties", () => Native.ShowProperties(first.Path), enabled: single));
        return m;
    }

    private ContextMenu BuildFenceMenu()
    {
        var m = new ContextMenu();
        m.Items.Add(MI("New fence", () => app.CreateFence("New Fence", nearWindow: this)));
        m.Items.Add(MI("Rename fence", BeginRename));
        m.Items.Add(MI(Model.RolledUp ? "Unroll" : "Roll up", ToggleRollup));
        m.Items.Add(MI("Fit to icons", FitToContent, enabled: !Model.RolledUp || hoverExpanded));
        m.Items.Add(MI("Auto-fit to icons", () => { Model.AutoFit = !Model.AutoFit; if (Model.AutoFit) FitToContent(); app.RequestSave(); }, Model.AutoFit));
        m.Items.Add(new Separator());

        var color = new MenuItem { Header = "Color" };
        foreach (var (name, hex) in Palette)
        {
            var swatch = new Rectangle
            {
                Width = 14, Height = 14, RadiusX = 3, RadiusY = 3,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                Stroke = Brushes.Gray, StrokeThickness = 0.5,
            };
            var item = MI(name, () => { Model.Color = hex; ApplyAppearance(); app.RequestSave(); },
                Model.Color.Equals(hex, StringComparison.OrdinalIgnoreCase));
            item.Icon = swatch;
            color.Items.Add(item);
        }
        color.Items.Add(new Separator());
        color.Items.Add(MI("Custom…", () =>
        {
            var v = Dialogs.Prompt("Fence color", "Hex color (e.g. #335577):", Model.Color);
            if (v == null) return;
            try { ColorConverter.ConvertFromString(v); Model.Color = v.Trim(); ApplyAppearance(); app.RequestSave(); }
            catch { MessageBox.Show("Not a valid color.", "nFence"); }
        }));
        m.Items.Add(color);

        var opacity = new MenuItem { Header = "Background opacity" };
        foreach (var pct in new[] { 0, 15, 30, 45, 60, 75, 90 })
            opacity.Items.Add(MI(pct == 0 ? "Clear" : $"{pct}%",
                () => { Model.Opacity = pct / 100.0; ApplyAppearance(); app.RequestSave(); },
                Math.Abs(Model.Opacity * 100 - pct) < 1));
        m.Items.Add(opacity);
        m.Items.Add(MI("Blur background", () => { Model.Blur = !Model.Blur; ApplyAppearance(); app.RequestSave(); }, Model.Blur));

        var icons = new MenuItem { Header = "Icon size" };
        foreach (var (label, size) in new[] { ("Small", 32), ("Medium", 48), ("Large", 64) })
            icons.Items.Add(MI(label, () => { Model.IconSize = size; LoadItems(); app.RequestSave(); }, Model.IconSize == size));
        m.Items.Add(icons);

        var sort = new MenuItem { Header = "Sort by" };
        foreach (var (label, key) in new[] { ("Name", "Name"), ("Type", "Type"), ("Date modified", "Modified") })
            sort.Items.Add(MI(label, () => { Model.SortBy = key; LoadItems(); app.RequestSave(); }, Model.SortBy == key));
        m.Items.Add(sort);
        m.Items.Add(new Separator());

        m.Items.Add(MI(Model.Rules.Count > 0 ? $"Auto-sort rules ({Model.Rules.Count})…" : "Auto-sort rules…", EditRules));
        m.Items.Add(MI("Open folder in Explorer", () => Process.Start(new ProcessStartInfo(currentPath) { UseShellExecute = true })));
        m.Items.Add(MI("Lock position", () => { Model.Locked = !Model.Locked; app.RequestSave(); }, Model.Locked));
        m.Items.Add(new Separator());
        m.Items.Add(MI(Model.Portal ? "Remove portal" : "Delete fence…", () => app.DeleteFence(this)));
        return m;
    }

    private void EditRules()
    {
        var v = Dialogs.Prompt("Auto-sort rules",
            "New desktop items matching these rules are moved into this fence.\n" +
            "Comma separated: extensions (.pdf, png), wildcards (invoice*), or [folders].",
            string.Join(", ", Model.Rules));
        if (v == null) return;
        Model.Rules = v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        app.RequestSave();
    }
}
