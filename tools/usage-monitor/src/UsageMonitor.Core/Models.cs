using System.Text.Json;
using System.Text.Json.Serialization;

namespace UsageMonitor.Core;

public sealed record UsageWindow(string Key, string Label, double UsedPercent,
    DateTimeOffset? ResetsAt = null, string? ResetText = null)
{
    [JsonIgnore] public double RemainingPercent => Math.Clamp(100 - UsedPercent, 0, 100);
    public bool Expired(DateTimeOffset now) => ResetsAt is { } reset && reset <= now;
}

public sealed record UsageSnapshot(string ProfileId, string Source, string? Account,
    DateTimeOffset ObservedAt, List<UsageWindow> Windows,
    double? ContextRemainingPercent = null, string? SessionId = null);

public sealed record Profile(string Id, string Label, string Kind, string? ConfigDirectory = null);

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public bool AlwaysOnTop { get; set; }
    public bool Notifications { get; set; } = true;
    public string BrowserPairingKey { get; set; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    public List<Profile> Profiles { get; set; } = [
        new("claude-web", "Claude 웹 · 앱", "browser"),
        new("claude-cli", "Claude CLI", "claude", Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")),
        new("codex", "Codex CLI", "codex")
    ];
}

public static class JsonData
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.Strict
    };

    public static JsonElement? Get(this JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : null;
    public static string? Text(this JsonElement element, string key) => element.Get(key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    public static double? Number(this JsonElement element, string key) => element.Get(key) is { } v && v.TryNumber(out var n) ? n : null;
    private static bool TryNumber(this JsonElement value, out double number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) && double.IsFinite(number);
    }
    public static DateTimeOffset? Epoch(this JsonElement element, string key)
    {
        var n = element.Number(key);
        if (n is null || n < 0 || n > 253402300799) return null;
        return DateTimeOffset.FromUnixTimeSeconds((long)n.Value);
    }
}
