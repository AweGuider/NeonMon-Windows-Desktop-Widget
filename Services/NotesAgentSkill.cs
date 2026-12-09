namespace NeonMon.Services;

// The read-only skill that lets Claude Code and Codex read the Notes pulse from any project. It exists in the user's
// skill folders only while the Notes setting is on; turning it off removes NeonMon's file and nothing else.
internal static class NotesAgentSkill
{
    private const string Name = "neonmon-notes";

    public static string? SourcePath()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "tools", "skills", Name, "SKILL.md");
        return File.Exists(path) ? path : null;
    }

    // Claude Code reads ~/.claude/skills; Codex and other Agent Skills tools read ~/.agents/skills.
    public static IReadOnlyList<string> Targets(string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return [Path.Combine(home, ".claude", "skills", Name, "SKILL.md"), Path.Combine(home, ".agents", "skills", Name, "SKILL.md")];
    }

    public static bool IsInstalled(string? home = null) => Targets(home).All(File.Exists);

    // The shipped file names %LOCALAPPDATA%; the installed copy names the real folder, because the Codex app's sandbox
    // points LOCALAPPDATA at its own package folder. Returns null on success, otherwise a sentence for the user.
    public static string? Install(string source, string? home = null, string? notesPath = null)
    {
        try
        {
            var text = File.ReadAllText(source).Replace(@"%LOCALAPPDATA%\NeonMon\notes.json", notesPath ?? NotesStore.NotesPath, StringComparison.Ordinal);
            var skill = new System.Text.UTF8Encoding(false).GetBytes(text);
            foreach (var target in Targets(home))
            {
                if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(skill))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, skill);
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Couldn't add the notes skill to your user folder.";
        }
    }

    public static string? Remove(string? home = null)
    {
        try
        {
            foreach (var target in Targets(home))
            {
                if (File.Exists(target))
                {
                    File.Delete(target);
                }

                var folder = Path.GetDirectoryName(target)!;
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Couldn't remove the notes skill from your user folder.";
        }
    }

    // After an update, an installed skill gets the new text so agents never follow an old file format.
    public static void Refresh()
    {
        if (IsInstalled() && SourcePath() is { } source)
        {
            Install(source);
        }
    }
}
