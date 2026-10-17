using System.Text.Json;
using System.Text.Json.Nodes;

namespace UsageMonitor.Core;

public static class ClaudeSetup
{
    public static string? ReadAccount(string configDirectory)
    {
        string defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        var paths = string.Equals(Path.GetFullPath(configDirectory).TrimEnd(Path.DirectorySeparatorChar), defaultDir, StringComparison.OrdinalIgnoreCase)
            ? new[] { Path.Combine(configDirectory, ".claude.json"), Path.Combine(configDirectory, "..", ".claude.json") }
            : new[] { Path.Combine(configDirectory, ".claude.json") };
        foreach (string path in paths)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.Get("oauthAccount")?.Text("emailAddress") is { Length: > 0 } email) return email;
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        return null;
    }
    public static bool RemoveLegacyHook(string directory, string profileId, Storage storage)
    {
        if (!Storage.ValidId(profileId) || !Directory.Exists(directory)) return false;
        string path = Path.Combine(directory, "settings.json");
        if (!File.Exists(path)) return false;
        string original = File.ReadAllText(path);
        var root = JsonNode.Parse(original) as JsonObject ?? throw new InvalidDataException("Claude 설정이 올바른 JSON 객체가 아닙니다.");
        string? previous = root["statusLine"]?["command"]?.GetValue<string>();
        if (previous is null || !previous.Contains("UsageMonitor.Bridge", StringComparison.OrdinalIgnoreCase)) return false;
        string backup = path + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
        File.Copy(path, backup, false);
        string wrapperPath = Path.Combine(storage.Root, "previous-" + profileId + ".json");
        string? originalCommand = null;
        if (File.Exists(wrapperPath))
        {
            using var saved = JsonDocument.Parse(File.ReadAllText(wrapperPath));
            originalCommand = saved.RootElement.Text("command");
        }
        if (!string.IsNullOrWhiteSpace(originalCommand) && !originalCommand.Contains("UsageMonitor.Bridge", StringComparison.OrdinalIgnoreCase))
            root["statusLine"]!["command"] = originalCommand;
        else root.Remove("statusLine");
        Storage.AtomicWrite(path, root.ToJsonString(JsonData.Options));
        return true;
    }
}
