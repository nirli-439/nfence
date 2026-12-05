using System;
using System.Collections.Generic;
using System.IO;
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
