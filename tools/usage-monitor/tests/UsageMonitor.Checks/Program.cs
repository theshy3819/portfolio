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
Check(!Storage.ValidId("../secret") && !Storage.ValidId("a/b") && Storage.ValidId("claude-cli-2"), "Reject path traversal profile IDs");
var temp = Path.Combine(Path.GetTempPath(), "usage-monitor-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    var storage = new Storage(temp);
    var settings = storage.LoadSettings();
    Check(settings.Profiles.Count == 2 && settings.Profiles.All(p => p.Kind is "claude" or "codex"), "New installation has only CLI profiles");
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
    storage.Save(claude);
    storage.Save(claude with { ObservedAt = now.AddMinutes(-2), Windows = [new("five_hour", "5시간", 99)] });
    Check(storage.Read("claude-cli")!.Windows[0].UsedPercent == 28, "Out-of-order snapshots do not replace newer values");
    File.WriteAllText(storage.SettingsPath, """{"version":1,"alwaysOnTop":true,"notifications":false,"browserPairingKey":"obsolete","profiles":[{"id":"claude-web","label":"old web","kind":"browser"},{"id":"custom-cli","label":"my CLI","kind":"claude","configDirectory":"C:/custom-claude"},{"id":"codex","label":"Codex CLI","kind":"codex"}]}""");
    var migrated = storage.LoadSettings();
    Check(migrated.Version == 2 && migrated.Profiles.Count == 2 && migrated.Profiles.All(p => p.Kind is "claude" or "codex"), "Old browser profile is migrated out");
    Check(migrated.AlwaysOnTop && !migrated.Notifications && migrated.Profiles[0].ConfigDirectory == "C:/custom-claude", "Migration preserves CLI account and preferences");
    Check(!File.ReadAllText(storage.SettingsPath).Contains("browserPairingKey", StringComparison.OrdinalIgnoreCase), "Migration removes obsolete browser pairing key");
    bool rejected = false;
    try { Storage.Validate(claude with { Source = "claude-browser" }); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected, "Retired browser feed is rejected");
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
