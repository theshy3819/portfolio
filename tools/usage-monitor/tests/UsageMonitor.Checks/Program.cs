using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using UsageMonitor.Core;

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); passed++; Console.WriteLine("PASS: " + name); }
var now = DateTimeOffset.UtcNow;
var claude = Parsers.Claude("""{"rate_limits":{"five_hour":{"used_percentage":28,"resets_at":2000000000},"seven_day":{"used_percentage":61}},"context_window":{"remaining_percentage":73},"session_id":"sample"}""", "claude-cli", "cli@example.com", now);
Check(claude.Windows[0].RemainingPercent == 72 && claude.Windows[1].RemainingPercent == 39, "Claude percentages");
Check(claude.ContextRemainingPercent == 73 && claude.Account == "cli@example.com", "Context is separate from account quota");
Check(Parsers.Claude("{}", "claude-cli", null).Windows.Count == 0, "Missing quota is unknown, never zero");
Check(Parsers.Claude("""{"context_window":{"remaining_percentage":null},"rate_limits":null}""", "claude-cli", null).ContextRemainingPercent is null, "Null first-response values");
using var data = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":50}},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":15,"windowDurationMins":300},"secondary":{"usedPercent":40,"windowDurationMins":10080}},"spark":{"limitName":"Spark","primary":{"usedPercent":30,"windowDurationMins":15}}}}""");
var codex = Parsers.Codex(data.RootElement, "codex", "c@example.com", now);
Check(codex.Windows.Count == 3 && codex.Windows[0].RemainingPercent == 85, "Codex map preferred, no double count");
Check(codex.Windows[0].Label == "5시간" && codex.Windows[2].Label == "Spark · 15분", "Use server durations, no fixed assumption");
Check(new UsageWindow("w", "limit", 20, now.AddSeconds(-1)).Expired(now), "Expired quota is pending refresh");
var tracker = new ThresholdTracker();
UsageSnapshot At(double used, DateTimeOffset? reset = null) => new("a", "claude-statusline", "a@example.com", now, [new("5h", "5시간", used, reset)]);
Check(tracker.Observe(At(70), now).Count == 0 && tracker.Observe(At(81), now).Count == 1 && tracker.Observe(At(81), now).Count == 0, "20% crossing, no repeated alert");
Check(tracker.Observe(At(91), now).Count == 1 && tracker.Observe(At(95), now).Count == 0, "10% crossing once");
Check(tracker.Observe(At(95, now.AddHours(1)), now).Count == 0, "Reset changes clear alert baseline");
Check(!Storage.ValidId("../secret") && !Storage.ValidId("a/b") && Storage.ValidId("claude-web-2"), "Reject path traversal profile IDs");
var temp = Path.Combine(Path.GetTempPath(), "usage-monitor-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    var storage = new Storage(temp);
    var settings = storage.LoadSettings();
    storage.Save(claude);
    Check(storage.Read("claude-cli")?.Account == "cli@example.com", "Atomic snapshot round trip");
    File.WriteAllText(storage.SnapshotPath("claude-cli"), "incomplete");
    Check(storage.Read("claude-cli") is null, "Corrupt cache is unknown");
    var config = Path.Combine(temp, "claude"); Directory.CreateDirectory(config);
    var bridge = Path.Combine(temp, "UsageMonitor.Bridge.exe"); File.WriteAllText(bridge, "test fixture");
    string original = """{"model":"sonnet","statusLine":{"type":"command","command":"echo old","padding":1}}""";
    File.WriteAllText(Path.Combine(config, "settings.json"), original);
    ClaudeSetup.Install(config, "claude-cli", bridge, storage);
    using var updated = JsonDocument.Parse(File.ReadAllText(Path.Combine(config, "settings.json")));
    Check(updated.RootElement.Text("model") == "sonnet" && updated.RootElement.Get("statusLine")?.Number("padding") == 1, "Installer preserves unrelated settings");
    Check(Directory.GetFiles(config, "settings.json.backup-*").Length == 1 && File.ReadAllText(Directory.GetFiles(config, "settings.json.backup-*")[0]) == original, "Exact reversible settings backup");
    ClaudeSetup.Install(config, "claude-cli", bridge, storage);
    Check(Directory.GetFiles(config, "settings.json.backup-*").Length == 1, "Idempotent installation");
    using var server = new BrowserReceiver(storage, () => settings, 0);
    using var stop = new CancellationTokenSource();
    var serving = server.RunAsync(stop.Token);
    using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.ListeningPort}"), Timeout = TimeSpan.FromSeconds(6) };
    var web = new UsageSnapshot("claude-web", "claude-browser", "웹 계정 · 개인 Pro 🟢", now, [new("five_hour", "5시간", 37, null, "2시간 후 초기화")]);
    string payload = JsonSerializer.Serialize(web, JsonData.Options);
    var denied = await http.PostAsync("/v1/browser/usage", new StringContent(payload, Encoding.UTF8, "application/json"));
    Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Local receiver requires pairing secret");
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.BrowserPairingKey);
    var accepted = await http.PostAsync("/v1/browser/usage", new StringContent(payload, Encoding.UTF8, "application/json"));
    Check(accepted.IsSuccessStatusCode && storage.Read("claude-web")?.Account == web.Account, "Authenticated Korean UTF-8 browser feed");
    http.DefaultRequestHeaders.Add("Origin", "https://evil.example");
    var crossOrigin = await http.PostAsync("/v1/browser/usage", new StringContent(payload, Encoding.UTF8, "application/json"));
    Check(crossOrigin.StatusCode == HttpStatusCode.Forbidden, "Reject web origins even with pairing token");
    http.DefaultRequestHeaders.Remove("Origin");
    var bad = await http.PostAsync("/v1/browser/usage", new StringContent(payload.Replace("claude-web", "codex"), Encoding.UTF8, "application/json"));
    Check(bad.StatusCode == HttpStatusCode.BadRequest, "Browser cannot overwrite CLI profile");
    var older = web with { ObservedAt = now.AddMinutes(-2), Windows = [new("five_hour", "5시간", 99)] };
    await http.PostAsync("/v1/browser/usage", new StringContent(JsonSerializer.Serialize(older, JsonData.Options), Encoding.UTF8, "application/json"));
    Check(storage.Read("claude-web")!.Windows[0].UsedPercent == 37, "Out-of-order snapshots do not replace newer values");
    stop.Cancel(); server.Dispose(); await serving;
}
finally { Directory.Delete(temp, true); }
Console.WriteLine($"{passed} checks passed");

if (args.Contains("--live-codex"))
{
    await using var client = new CodexClient();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await client.StartAsync(timeout.Token);
    var account = await client.RequestAsync("account/read", new { refreshToken = false }, timeout.Token);
    var limits = await client.RequestAsync("account/rateLimits/read", null, timeout.Token);
    var snapshot = Parsers.Codex(limits, "codex", account.Get("account")?.Text("email"));
    Storage.Validate(snapshot);
    Console.WriteLine("LIVE: " + JsonSerializer.Serialize(new { windows = snapshot.Windows, source = snapshot.Source, hasAccount = snapshot.Account is not null }, JsonData.Options));
}
