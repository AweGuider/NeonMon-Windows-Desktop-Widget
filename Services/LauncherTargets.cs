using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NeonMon.Services;

// A launcher target is either a full path (file, folder, shortcut, UNC share, shell: folder) or a link with a scheme.
// Nothing here takes arguments or commands: targets are only ever handed to the Windows shell to open.
internal static class LauncherTargets
{
    public static bool TryNormalize(string? text, out string target)
    {
        target = text?.Trim().Trim('"').Trim() ?? "";
        if (target.Length == 0 || target.Any(char.IsControl))
        {
            return false;
        }

        if (IsShellFolder(target) || IsLink(target, out _))
        {
            return true;
        }

        try
        {
            return Path.IsPathFullyQualified(target);
        }
        catch
        {
            return false;
        }
    }

    // Files, folders and shortcuts dragged from Explorer, or a link dragged from a browser's address bar.
    public static List<string> FromData(IDataObject? data)
    {
        if (data is null)
        {
            return [];
        }

        if (data.GetData(DataFormats.FileDrop) is string[] files)
        {
            return [.. files.Select(file => TryNormalize(file, out var target) ? target : null).OfType<string>()];
        }

        foreach (var format in new[] { "UniformResourceLocatorW", DataFormats.UnicodeText, DataFormats.Text })
        {
            var text = data.GetData(format) switch
            {
                string value => value,
                MemoryStream stream => System.Text.Encoding.Unicode.GetString(stream.ToArray()).TrimEnd('\0'),
                _ => null
            };
            if (TryNormalize(text?.Split('\n', 2)[0], out var target))
            {
                return [target];
            }
        }

        return [];
    }

    public static bool IsLink(string target, out string scheme)
    {
        scheme = "";
        if (IsShellFolder(target) || !Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.IsFile || uri.IsUnc
            || uri.Scheme.Length < 2)
        {
            return false;
        }

        scheme = uri.Scheme;
        return true;
    }

    public static bool IsWebLink(string target) => IsLink(target, out var scheme) && scheme is "http" or "https";

    private static bool IsShellFolder(string target) => target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

    public static string DefaultName(string target)
    {
        if (IsShellFolder(target))
        {
            return target[6..];
        }

        if (IsLink(target, out var scheme))
        {
            if (scheme is "http" or "https" && Uri.TryCreate(target, UriKind.Absolute, out var uri))
            {
                return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
            }

            return scheme;
        }

        var trimmed = target.TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name))
        {
            return trimmed;
        }

        return Path.GetExtension(name).ToLowerInvariant() is ".lnk" or ".exe" or ".url" ? Path.GetFileNameWithoutExtension(name) : name;
    }

    // Blocking: a path on an offline share can take seconds, so this only runs off the UI thread.
    public static bool IsAvailable(string target)
    {
        if (IsShellFolder(target))
        {
            return true;
        }

        if (IsLink(target, out var scheme))
        {
            if (scheme is "http" or "https")
            {
                return true;
            }

            using var key = Registry.ClassesRoot.OpenSubKey(scheme);
            return key is not null;
        }

        return File.Exists(target) || Directory.Exists(target);
    }

    // Blocking shell work; call it on an STA thread. Returns null when Windows has no icon to give.
    public static Bitmap? ResolveIcon(string target, int pixels)
    {
        if (IsLink(target, out var scheme))
        {
            return HandlerExecutable(scheme) is { } handler ? ShellIcon(handler, pixels) : null;
        }

        return ShellIcon(target, pixels);
    }

    public static void Open(string target)
    {
        var start = new ProcessStartInfo(target) { UseShellExecute = true };
        if (!IsLink(target, out _) && !IsShellFolder(target) && File.Exists(target) && Path.GetDirectoryName(target) is { } folder)
        {
            start.WorkingDirectory = folder;
        }

        using var process = Process.Start(start);
    }

    public static bool ShowInExplorer(string target)
    {
        if (SHParseDisplayName(target, nint.Zero, out var item, 0, out _) != 0 || item == nint.Zero)
        {
            return false;
        }

        try
        {
            return SHOpenFolderAndSelectItems(item, 0, null, 0) == 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }

    private static string? HandlerExecutable(string scheme)
    {
        const int isProtocol = 0x1000;
        const int executable = 2;
        uint length = 1024;
        var buffer = new char[length];
        return AssocQueryString(isProtocol, executable, scheme, null, buffer, ref length) == 0
            ? new string(buffer, 0, (int)Math.Max(0, length - 1))
            : null;
    }

    private static Bitmap? ShellIcon(string target, int pixels)
    {
        var index = SystemIconIndex(target);
        if (index < 0)
        {
            return null;
        }

        const int large = 0;
        const int extraLarge = 2;
        const int jumbo = 4;
        if (pixels <= 32)
        {
            return ListIcon(large, index);
        }

        // Above 48 px the 48 px list would be stretched and blurry. Apps without a large icon come back from the
        // 256 px list as their small icon in a corner, so those fall back to the 48 px one.
        if (pixels > 48 && ListIcon(jumbo, index) is { } big)
        {
            if (ContentSize(big) > 64)
            {
                return big;
            }

            big.Dispose();
        }

        return ListIcon(extraLarge, index);
    }

    private static int ContentSize(Bitmap bitmap)
    {
        var area = new Rectangle(Point.Empty, bitmap.Size);
        var data = bitmap.LockBits(area, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[data.Stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                {
                    if (bytes[y * data.Stride + x * 4 + 3] != 0)
                    {
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
                }
            }

            return right < 0 ? 0 : Math.Max(right - left, bottom - top) + 1;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static Bitmap? ListIcon(int listKind, int index)
    {
        var listGuid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        if (SHGetImageList(listKind, ref listGuid, out var list) != 0 || list == nint.Zero)
        {
            return null;
        }

        try
        {
            const int transparent = 1;
            var handle = ImageList_GetIcon(list, index, transparent);
            if (handle == nint.Zero)
            {
                return null;
            }

            try
            {
                using var icon = Icon.FromHandle(handle);
                return icon.ToBitmap();
            }
            finally
            {
                DestroyIcon(handle);
            }
        }
        finally
        {
            Marshal.Release(list);
        }
    }

    // Missing targets still get their type's icon (a folder, a text file) so the tile keeps its look.
    private static int SystemIconIndex(string target)
    {
        const uint sysIconIndex = 0x4000;
        const uint usePidl = 0x8;
        const uint useAttributes = 0x10;
        var info = new ShFileInfo();
        if (SHParseDisplayName(target, nint.Zero, out var item, 0, out _) == 0 && item != nint.Zero)
        {
            try
            {
                if (SHGetFileInfo(item, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), sysIconIndex | usePidl) != nint.Zero)
                {
                    return info.Icon;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(item);
            }
        }

        const uint normal = 0x80;
        const uint directory = 0x10;
        var attributes = Path.HasExtension(target) ? normal : directory;
        return SHGetFileInfo(target, attributes, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), sysIconIndex | useAttributes) != nint.Zero
            ? info.Icon
            : -1;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public nint IconHandle;
        public int Icon;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, nint bindContext, out nint item, uint attributesIn, out uint attributesOut);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(nint item, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int list, ref Guid interfaceId, out nint imageList);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(nint folder, uint count, nint[]? items, uint flags);

    [DllImport("comctl32.dll")]
    private static extern nint ImageList_GetIcon(nint imageList, int index, int flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int kind, string association, string? extra, char[] output, ref uint length);
}
