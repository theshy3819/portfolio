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
    public static string Install(string directory, string profileId, string bridgeExecutable, Storage storage)
    {
        if (!Storage.ValidId(profileId) || !Directory.Exists(directory)) throw new ArgumentException("Claude 설정 폴더를 확인해주세요.");
        if (!File.Exists(bridgeExecutable)) throw new FileNotFoundException("연결 프로그램을 찾지 못했습니다.");
        string path = Path.Combine(directory, "settings.json");
        string original = File.Exists(path) ? File.ReadAllText(path) : "{}";
        var root = JsonNode.Parse(original) as JsonObject ?? throw new InvalidDataException("Claude 설정이 올바른 JSON 객체가 아닙니다.");
        string? previous = root["statusLine"]?["command"]?.GetValue<string>();
        string command = $"\"{bridgeExecutable}\" --profile {profileId} --config-dir \"{Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)}\"";
        if (previous == command) return "이미 연결되어 있습니다.";
        string backup = path + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
        if (File.Exists(path)) File.Copy(path, backup, false);
        string wrapperPath = Path.Combine(storage.Root, "previous-" + profileId + ".json");
        if (!string.IsNullOrWhiteSpace(previous) && !previous.Contains("UsageMonitor.Bridge", StringComparison.OrdinalIgnoreCase))
            Storage.AtomicWrite(wrapperPath, JsonSerializer.Serialize(new { command = previous }, JsonData.Options));
        if (root["statusLine"] is not JsonObject status) { status = new JsonObject(); root["statusLine"] = status; }
        status["type"] = "command";
        status["command"] = command;
        Storage.AtomicWrite(path, root.ToJsonString(JsonData.Options));
        return File.Exists(backup) ? "연결 완료. 기존 설정 백업: " + backup : "연결 완료.";
    }
}
