using System.Text.Json;
using System.Text.Json.Serialization;
using NeonMon.Models;

namespace NeonMon.Services;

internal static class NotesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static readonly string NotesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon", "notes.json");

    // A file that cannot be read is moved aside rather than overwritten by the next save, so notes are never lost to a parse error.
    public static NotesData Load()
    {
        try
        {
            if (!File.Exists(NotesPath))
            {
                return new NotesData();
            }

            return JsonSerializer.Deserialize<NotesData>(File.ReadAllText(NotesPath), JsonOptions) ?? new NotesData();
        }
        catch
        {
            try
            {
                File.Move(NotesPath, NotesPath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}", false);
            }
            catch
            {
            }

            return new NotesData();
        }
    }

    public static bool Save(NotesData data) => Save(data, NotesPath);

    internal static bool Save(NotesData data, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(data, JsonOptions));
            File.Move(temporaryPath, path, true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static NotesData? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<NotesData>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
