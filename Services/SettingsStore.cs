using System.Text.Json;
using System.Text.Json.Serialization;
using NeonMon.Models;

namespace NeonMon.Services;

internal sealed class SettingsStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon");

    private string SettingsPath => Path.Combine(_directory, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var settings = Read(File.ReadAllText(SettingsPath));
            if (settings.Launcher?.Normalize() == true && settings.Launcher.Entries.Count > 0)
            {
                BackUp(".pre-profiles");
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    internal static AppSettings Read(string json) => JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

    // Keeps the first copy only, so a later start never replaces the settings from before the change.
    private void BackUp(string suffix)
    {
        try
        {
            File.Copy(SettingsPath, SettingsPath + suffix, false);
        }
        catch
        {
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(_directory);
        var temporaryPath = SettingsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temporaryPath, SettingsPath, true);
    }

    public void Dispose()
    {
    }
}
