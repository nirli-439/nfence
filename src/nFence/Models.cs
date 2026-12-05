using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NFence;

public class FenceModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "New Fence";
    public double X { get; set; } = 100;
    public double Y { get; set; } = 100;
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 220;
    public bool RolledUp { get; set; }
    /// <summary>Portal fences mirror an existing folder; storage fences own a folder under the storage root.</summary>
    public bool Portal { get; set; }
    public string FolderPath { get; set; } = "";
    public string Color { get; set; } = "#1E1E1E";
    public double Opacity { get; set; } = 0.55;
    public bool Blur { get; set; } = true;
    public int IconSize { get; set; } = 48;
    public string SortBy { get; set; } = "Name";
    public bool Locked { get; set; }
    /// <summary>Resize the fence to its icons whenever its contents change.</summary>
    public bool AutoFit { get; set; }
    /// <summary>Auto-sort rules: ".pdf", "png", "invoice*", "[folders]".</summary>
    public List<string> Rules { get; set; } = new();

    public bool Matches(string fileName, bool isDir)
    {
        foreach (var raw in Rules)
        {
            var r = raw.Trim();
            if (r.Length == 0) continue;
            if (r.Equals("[folders]", StringComparison.OrdinalIgnoreCase)) { if (isDir) return true; continue; }
            if (isDir) continue;
            if (r.Contains('*') || r.Contains('?'))
            {
                var rx = "^" + Regex.Escape(r).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                if (Regex.IsMatch(fileName, rx, RegexOptions.IgnoreCase)) return true;
                continue;
            }
            var ext = r.StartsWith('.') ? r : "." + r;
            if (Path.GetExtension(fileName).Equals(ext, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

public class AppSettings
{
    public List<FenceModel> Fences { get; set; } = new();
    public bool QuickHide { get; set; } = true;
    public bool AutoSort { get; set; }
    public double Grid { get; set; } = 10;
    public bool Initialized { get; set; }
}

public static class SettingsStore
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nFence");
    private static string FilePath => Path.Combine(Dir, "settings.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch
        {
            try { File.Copy(FilePath, FilePath + ".corrupt", true); } catch { }
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, true);
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "error.log"), $"[{DateTime.Now:u}] {ex}\r\n\r\n");
        }
        catch { }
    }
}

public static class PathUtil
{
    public static string Sanitize(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "Fence" : s;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public static string Unique(string path)
    {
        if (!Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        bool isDir = Directory.Exists(path);
        var name = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        var ext = isDir ? "" : Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!Exists(p)) return p;
        }
    }

    public static bool SameDir(string? a, string? b) =>
        a != null && b != null &&
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
