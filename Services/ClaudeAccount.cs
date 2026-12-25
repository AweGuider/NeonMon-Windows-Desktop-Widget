using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NeonMon.Services;

// Tells Claude sign-ins apart without keeping who they are: a one-way hash of the account id, never the id or the
// email. tools/neonmon-statusline.js computes the same value.
internal static class ClaudeAccount
{
    public static string? Current()
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json");
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("oauthAccount", out var account) && account.ValueKind == JsonValueKind.Object
                && QuotaJson.ReadString(account, "accountUuid") is { Length: > 0 } id ? Hash(id) : null;
        }
        catch
        {
            return null;
        }
    }

    internal static string Hash(string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("neonmon:" + id)))[..16].ToLowerInvariant();
}
