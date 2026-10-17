using System.Text.Json;

namespace UsageMonitor.Core;

public static class Parsers
{
    public static UsageSnapshot Claude(string json, string profileId, string? account, DateTimeOffset? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var windows = new List<UsageWindow>();
        if (root.Get("rate_limits") is { ValueKind: JsonValueKind.Object } limits)
            foreach (var prop in limits.EnumerateObject())
                if (prop.Value.Number("used_percentage") is { } used)
                    windows.Add(new UsageWindow(prop.Name, prop.Name switch { "five_hour" => "5시간", "seven_day" => "주간", "spend_limit" => "지출 한도", _ => prop.Name }, used, prop.Value.Epoch("resets_at")));
        return new(profileId, "claude-statusline", account, now ?? DateTimeOffset.UtcNow, windows,
            root.Get("context_window")?.Number("remaining_percentage"), root.Text("session_id"));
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

public sealed class ThresholdTracker
{
    private readonly Dictionary<string, (DateTimeOffset? Reset, int Level)> levels = [];
    public List<string> Observe(UsageSnapshot snapshot, DateTimeOffset now)
    {
        var alerts = new List<string>();
        if (now - snapshot.ObservedAt > TimeSpan.FromMinutes(5)) return alerts;
        foreach (var window in snapshot.Windows.Where(w => !w.Expired(now)))
        {
            var key = snapshot.ProfileId + "/" + snapshot.Account + "/" + window.Key;
            int level = window.RemainingPercent <= 10 ? 2 : window.RemainingPercent <= 20 ? 1 : 0;
            if (levels.TryGetValue(key, out var previous) && previous.Reset == window.ResetsAt && level > previous.Level)
                alerts.Add($"{window.Label} 잔여 {window.RemainingPercent:0}%");
            levels[key] = (window.ResetsAt, level);
        }
        return alerts;
    }
}
