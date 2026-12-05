using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NFence;

public class FenceItem
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public string FullName { get; init; } = "";
    public string Ext { get; init; } = "";
    public bool IsDir { get; init; }
    public DateTime Modified { get; init; }
    public ImageSource? Icon { get; init; }
    public double IconSize { get; init; }
    public double TileWidth { get; init; }

    public bool HidesExtension => Ext is ".lnk" or ".url" or ".appref-ms";

    public static FenceItem From(FileSystemInfo fsi, int iconSize)
    {
        bool dir = fsi is DirectoryInfo;
        string ext = dir ? "" : fsi.Extension.ToLowerInvariant();
        string name = !dir && ext is ".lnk" or ".url" or ".appref-ms"
            ? System.IO.Path.GetFileNameWithoutExtension(fsi.Name)
            : fsi.Name;
        return new FenceItem
        {
            Path = fsi.FullName,
            Name = name,
            FullName = fsi.Name,
            Ext = ext,
            IsDir = dir,
            Modified = fsi.LastWriteTime,
            Icon = ShellIcons.Get(fsi, dir, ext, iconSize),
            IconSize = iconSize,
            TileWidth = Math.Max(78, iconSize + 34),
        };
    }
}

public static class ShellIcons
{
    private static readonly Dictionary<string, ImageSource> Cache = new();
    private static readonly Dictionary<int, IntPtr> ImageLists = new();
    private static readonly HashSet<string> PerFileIcon = new() { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".cpl", ".msc", ".scr", "" };
    private static readonly HashSet<string> ImageExts = new() { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    public static void Clear() => Cache.Clear();

    public static ImageSource? Get(FileSystemInfo fsi, bool isDir, string ext, int size)
    {
        if (!isDir && ImageExts.Contains(ext) && fsi is FileInfo fi && fi.Length < 40_000_000)
        {
            var thumb = Thumbnail(fsi.FullName, size);
            if (thumb != null) return thumb;
        }

        int list = size <= 32 ? 0 : size <= 48 ? 2 : 4; // SHIL_LARGE / SHIL_EXTRALARGE / SHIL_JUMBO
        string key = list + "|" + (isDir || PerFileIcon.Contains(ext) ? fsi.FullName : ext);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        // Same path Explorer uses: resolves shortcuts without a plain target (advertised/MSI, Store,
        // Squirrel) and never returns the placeholder the system image list gives while an icon is pending.
        var shellIcon = (ext == ".ico" ? FromIconFile(fsi.FullName, size) : null)
            ?? (ext == ".lnk" ? FromShortcut(fsi.FullName, size) : null) ?? FromShellItem(fsi.FullName, size);
        if (shellIcon != null) { Cache[key] = shellIcon; return shellIcon; }

        var info = new Native.SHFILEINFO();
        if (Native.SHGetFileInfo(fsi.FullName, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf(info), Native.SHGFI_SYSICONINDEX) == IntPtr.Zero)
            return null;

        if (!ImageLists.TryGetValue(list, out var himl))
        {
            var iid = Native.IID_IImageList;
            if (Native.SHGetImageList(list, ref iid, out himl) != 0) return null;
            ImageLists[list] = himl;
        }

        IntPtr hIcon = Native.ImageList_GetIcon(himl, info.iIcon, 0x1 /*ILD_TRANSPARENT*/);
        if (hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            Cache[key] = src;
            return src;
        }
        finally { Native.DestroyIcon(hIcon); }
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr h, int size, out BITMAP bmp);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr h);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private static ImageSource? FromShellItem(string path, int size)
    {
        IntPtr hbm = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0 || factory == null) return null;
            int px = (int)Math.Round(size * Math.Max(1, GetDpiForSystem() / 96.0));
            const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;
            int hr = factory.GetImage(new NativeSize { cx = px, cy = px }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbm);
            Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bmp) == 0 || bmp.bmBits == IntPtr.Zero || bmp.bmBitsPixel != 32) return null;
            int h = Math.Abs(bmp.bmHeight);
            BitmapSource src = BitmapSource.Create(bmp.bmWidth, h, 96, 96, PixelFormats.Pbgra32, null, bmp.bmBits, bmp.bmWidthBytes * h, bmp.bmWidthBytes);
            if (bmp.bmHeight > 0) src = new TransformedBitmap(src, new ScaleTransform(1, -1)); // bottom-up DIB
            src.Freeze();
            return src;
        }
        catch { return null; }
        finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int cch, IntPtr pfd, uint flags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int cch, out int index);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid clsid);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, int mode);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr h);

    // Decode custom icon files at their original dimensions. Extracting with cx == cy
    // can squash a rectangular icon before the Image control's Uniform scaling sees it.
    private static ImageSource? FromIconFile(string path, int size)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            double pixels = size * Math.Max(1, GetDpiForSystem() / 96.0);
            BitmapFrame? best = null;
            foreach (var frame in decoder.Frames)
            {
                int extent = Math.Max(frame.PixelWidth, frame.PixelHeight);
                int previous = best == null ? 0 : Math.Max(best.PixelWidth, best.PixelHeight);
                if (best == null || (previous < pixels ? extent > previous : extent >= pixels && extent < previous)
                    || (extent == previous && frame.Format.BitsPerPixel > best.Format.BitsPerPixel)) best = frame;
            }
            best?.Freeze();
            return best;
        }
        catch { return null; }
    }

    /// <summary>A shortcut's own icon (custom icon location, else its target's icon), read directly from the .lnk.</summary>
    private static ImageSource? FromShortcut(string lnk, int size)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(lnk, 0);
            var sl = (IShellLinkW)link;
            var sb = new System.Text.StringBuilder(1024);
            sl.GetIconLocation(sb, sb.Capacity, out int index);
            var iconPath = Environment.ExpandEnvironmentVariables(sb.ToString());
            if (iconPath.Length > 0 && File.Exists(iconPath))
            {
                if (index == 0 && Path.GetExtension(iconPath).Equals(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    var original = FromIconFile(iconPath, size);
                    if (original != null) return original;
                }
                int px = (int)Math.Round(size * Math.Max(1, GetDpiForSystem() / 96.0));
                var icons = new IntPtr[1];
                if (PrivateExtractIcons(iconPath, index, px, px, icons, null, 1, 0) == 1 && icons[0] != IntPtr.Zero)
                {
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally { DestroyIcon(icons[0]); }
                }
            }
            sb.Clear();
            sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var target = Environment.ExpandEnvironmentVariables(sb.ToString());
            if (target.Length > 0 && (File.Exists(target) || Directory.Exists(target)))
                return FromShellItem(target, size);
            return null;
        }
        catch { return null; }
        finally { if (link != null) Marshal.ReleaseComObject(link); }
    }

    private static ImageSource? Thumbnail(string path, int size)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelWidth = size * 2;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }
}
