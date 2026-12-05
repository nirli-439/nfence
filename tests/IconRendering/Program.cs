using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NFence;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        string folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "icon-test-" + Guid.NewGuid()));
        Directory.CreateDirectory(folder);
        object shell = null;
        object shortcut = null;
        try
        {
            // A tall, opaque PNG frame inside an ICO catches forced-square extraction.
            var pixels = new byte[24 * 48 * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i + 1] = 180; pixels[i + 3] = 255; }
            var bitmap = BitmapSource.Create(24, 48, 96, 96, PixelFormats.Bgra32, null, pixels, 24 * 4);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var payload = new MemoryStream();
            png.Save(payload);
            string icon = Path.Combine(folder, "tall.ico");
            using (var writer = new BinaryWriter(File.Create(icon)))
            {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
                writer.Write((byte)24); writer.Write((byte)48); writer.Write((byte)0); writer.Write((byte)0);
                writer.Write((ushort)1); writer.Write((ushort)32); writer.Write((uint)payload.Length); writer.Write((uint)22);
                writer.Write(payload.ToArray());
            }
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            string linkPath = Path.Combine(folder, "Tall icon.lnk");
            shortcut = ((dynamic)shell).CreateShortcut(linkPath);
            ((dynamic)shortcut).TargetPath = Environment.ProcessPath;
            ((dynamic)shortcut).IconLocation = icon + ",0";
            ((dynamic)shortcut).Save();
            foreach (int size in new[] { 32, 48, 64 })
            foreach (string path in new[] { icon, linkPath })
            {
                ShellIcons.Clear();
                var source = ShellIcons.Get(new FileInfo(path), false, Path.GetExtension(path), size) as BitmapSource;
                if (source == null || Math.Abs((double)source.PixelWidth / source.PixelHeight - 0.5) > 0.001)
                    throw new Exception($"Icon proportions changed for {path} at {size}px.");
                if (!source.IsFrozen) throw new Exception("Icon must be independent of the closed source stream.");
            }
            Console.WriteLine("PASS: tall ICO and shortcut icons preserve proportions at 32, 48, and 64px.");
        }
        finally
        {
            if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null) Marshal.FinalReleaseComObject(shell);
            // Only delete the unique directory created above by this test.
            if (!folder.StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected test cleanup directory.");
            Directory.Delete(folder, true);
        }
    }
}
