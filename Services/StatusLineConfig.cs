using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NeonMon.Services;

internal enum StatusLineState
{
    Unknown,
    NotSet,
    NeonMon,
    Other,
    Unreadable
}

internal sealed record StatusLineSetting(StatusLineState State, string? Command)
{
    public static StatusLineSetting Unknown { get; } = new(StatusLineState.Unknown, null);

    // Until the settings file has been read, the status line counts as connected so no hint flashes up.
    public bool Connected => State is StatusLineState.NeonMon or StatusLineState.Unknown;
}

// Reads and, only after the user confirms, writes the statusLine entry in a CLI's user settings. The file is
// backed up first, every other setting is kept, and a file NeonMon cannot parse as plain JSON is left alone.
internal sealed class StatusLineConfig(string name, string settingsPath, string scriptName, bool keepsBuiltInLine)
{
    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static StatusLineConfig Claude { get; } =
        new("Claude", Path.Combine(Profile, ".claude", "settings.json"), "neonmon-statusline.js", keepsBuiltInLine: false);

    public static StatusLineConfig Antigravity { get; } =
        new("Antigravity", Path.Combine(Profile, ".gemini", "antigravity-cli", "settings.json"), "neonmon-agy-statusline.js", keepsBuiltInLine: true);

    public static string BackupSuffix => ".neonmon-backup";

    public string Name => name;

    public string SettingsPath => settingsPath;

    // The command with this copy's script, or null when the script is missing.
    public string? Command()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "tools", scriptName);
        return File.Exists(script) ? $"node \"{script.Replace('\\', '/')}\"" : null;
    }

    public string ShortPath => "~" + settingsPath[Profile.Length..].Replace('\\', '/');

    public string CopyText(string command) =>
        $"\"statusLine\": {Entry(command).ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })}";

    public StatusLineConfig At(string path) => new(name, path, scriptName, keepsBuiltInLine);

    public JsonObject Entry(string command)
    {
        var entry = new JsonObject { ["type"] = "command", ["command"] = command };
        if (keepsBuiltInLine)
        {
            entry["stack_with_default"] = true;
        }

        return entry;
    }

    public StatusLineSetting Read(string? neonMonCommand)
    {
        if (!File.Exists(settingsPath))
        {
            return new StatusLineSetting(StatusLineState.NotSet, null);
        }

        try
        {
            if (JsonNode.Parse(File.ReadAllText(settingsPath)) is not JsonObject root)
            {
                return new StatusLineSetting(StatusLineState.Unreadable, null);
            }

            var command = root["statusLine"]?["command"]?.GetValue<string>();
            return command switch
            {
                null => new StatusLineSetting(StatusLineState.NotSet, null),
                _ when string.Equals(command.Trim(), neonMonCommand, StringComparison.OrdinalIgnoreCase) || RunsExistingScript(command)
                    => new StatusLineSetting(StatusLineState.NeonMon, command),
                _ => new StatusLineSetting(StatusLineState.Other, command)
            };
        }
        catch
        {
            return new StatusLineSetting(StatusLineState.Unreadable, null);
        }
    }

    // Another NeonMon copy's script, or one pasted by hand, works too as long as the file it names still exists.
    private bool RunsExistingScript(string command)
    {
        var match = System.Text.RegularExpressions.Regex.Match(command, $"\"([^\"]*{System.Text.RegularExpressions.Regex.Escape(scriptName)})\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success && File.Exists(match.Groups[1].Value);
    }

    // Returns null on success, otherwise a sentence for the user.
    public string? Connect(string command)
    {
        try
        {
            JsonObject root;
            if (File.Exists(settingsPath))
            {
                if (JsonNode.Parse(File.ReadAllText(settingsPath)) is not JsonObject existing)
                {
                    return $"{name}'s settings.json isn't plain JSON NeonMon can edit. Use Copy setting instead.";
                }

                root = existing;
                File.Copy(settingsPath, settingsPath + BackupSuffix, overwrite: true);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
                root = [];
            }

            root["statusLine"] = Entry(command);
            var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var temporary = settingsPath + ".neonmon-tmp";
            File.WriteAllText(temporary, json + Environment.NewLine, new UTF8Encoding(false));
            File.Move(temporary, settingsPath, overwrite: true);
            return null;
        }
        catch (JsonException)
        {
            return $"{name}'s settings.json isn't plain JSON NeonMon can edit. Use Copy setting instead.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't write {name}'s settings.json. Use Copy setting instead.";
        }
    }
}
