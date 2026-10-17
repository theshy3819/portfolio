using System.Text.Json;

namespace UsageMonitor.Core;

public static class Parsers
{
    public static UsageSnapshot ClaudeUsage(JsonElement root, string profileId, string? account, DateTimeOffset? now = null)
    {
        var windows = new List<UsageWindow>();
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Claude 사용량 응답을 읽을 수 없습니다.");
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name != "five_hour" && !property.Name.StartsWith("seven_day", StringComparison.Ordinal)) continue;
            if (property.Value.ValueKind != JsonValueKind.Object || property.Value.Number("utilization") is not { } used) continue;
            string label = property.Name switch { "five_hour" => "5시간", "seven_day" => "주간", _ => "주간 · " + System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(property.Name[10..].Replace('_', ' ')) };
            DateTimeOffset? reset = DateTimeOffset.TryParse(property.Value.Text("resets_at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var timestamp) ? timestamp : null;
            windows.Add(new(property.Name, label, used, reset));
        }
        return new(profileId, "claude-usage", account, now ?? DateTimeOffset.UtcNow, windows);
    }
    public static UsageSnapshot Codex(JsonElement root, string profileId, string? account, DateTimeOffset? now = null)
    {
        var windows = new List<UsageWindow>();
        if (root.Get("rateLimitsByLimitId") is { ValueKind: JsonValueKind.Object } map && map.EnumerateObject().Any())
        {
            foreach (var prop in map.EnumerateObject()) AddCodex(prop.Value, prop.Name, windows);
        }
        else if (root.Get("rateLimits") is { ValueKind: JsonValueKind.Object } limits) AddCodex(limits, limits.Text("limitId") ?? "codex", windows);
        return new(profileId, "codex-app-server", account, now ?? DateTimeOffset.UtcNow, windows);
    }
    private static void AddCodex(JsonElement limits, string id, List<UsageWindow> windows)
    {
        foreach (string key in new[] { "primary", "secondary" })
        {
            if (limits.Get(key) is not { ValueKind: JsonValueKind.Object } window || window.Number("usedPercent") is not { } used) continue;
            double? duration = window.Number("windowDurationMins");
            string label = duration switch { 300 => "5시간", 10080 => "주간", null => key == "primary" ? "기본 한도" : "추가 한도", _ => duration % 60 == 0 ? $"{duration / 60:0}시간" : $"{duration:0}분" };
            if (id != "codex") label = (limits.Text("limitName") ?? id) + " · " + label;
            windows.Add(new(id + ":" + key, label, used, window.Epoch("resetsAt")));
        }
    }
}
