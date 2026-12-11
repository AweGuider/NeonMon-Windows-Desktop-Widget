using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using NeonMon.Models;

namespace NeonMon.Services;

// Reads the Focus board file that an outside tool writes, and keeps NeonMon's own manual moves beside it.
// The board file is never written here, so whatever produces it stays the only source of the tasks.
internal static class FocusBoardStore
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon");

    internal static string BoardPath => Path.Combine(Folder, "focus-board.json");

    internal static string OverridesPath => Path.Combine(Folder, "focus-overrides.json");

    // Null when the file is missing or cannot be read; the pulse then says how to feed it.
    internal static FocusBoard? Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var board = JsonSerializer.Deserialize<FocusBoard>(File.ReadAllText(path), JsonOptions);
            if (board is null)
            {
                return null;
            }

            board.Cards = [.. board.Cards.Where(card => card.Id.Length > 0 && card.Title.Length > 0)];
            return board;
        }
        catch
        {
            return null;
        }
    }

    internal static FocusOverrides ReadOverrides(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<FocusOverrides>(File.ReadAllText(path), JsonOptions) ?? new() : new();
        }
        catch
        {
            return new();
        }
    }

    internal static bool SaveOverrides(FocusOverrides overrides, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(overrides, JsonOptions));
            File.Move(temporaryPath, path, true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Runs the owner's refresh command without a window. Returns false when it could not start or did not end in time.
    internal static async Task<bool> RunRefreshAsync(string command, TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c {command}")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (process is null)
            {
                return false;
            }

            using var cancel = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(cancel.Token);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}

// Raises Changed once a burst of writes to the board file settles. Event-driven, so nothing runs while the file rests.
internal sealed class FocusBoardWatcher : IDisposable
{
    private readonly FileSystemWatcher? _watcher;
    private readonly System.Threading.Timer _settle;

    public FocusBoardWatcher(string path)
    {
        _settle = new System.Threading.Timer(_ => Changed?.Invoke());
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };
            _watcher.Changed += (_, _) => Settle();
            _watcher.Created += (_, _) => Settle();
            _watcher.Renamed += (_, _) => Settle();
            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            _watcher = null;
        }
    }

    // Raised on a worker thread.
    public event Action? Changed;

    private void Settle() => _settle.Change(300, Timeout.Infinite);

    public void Dispose()
    {
        _watcher?.Dispose();
        _settle.Dispose();
    }
}
