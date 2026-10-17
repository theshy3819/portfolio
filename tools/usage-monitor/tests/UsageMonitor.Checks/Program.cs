using System.Net;
using System.Text;
using System.Text.Json;
using UsageMonitor.Core;

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); passed++; Console.WriteLine("PASS: " + name); }
var now = DateTimeOffset.UtcNow;
const string payload = """{"five_hour":{"utilization":28,"resets_at":"2030-01-02T03:04:05Z"},"seven_day":{"utilization":61,"resets_at":null},"seven_day_fable":{"utilization":0},"seven_day_sonnet":null,"extra_usage":{"utilization":75}}""";
using var usage = JsonDocument.Parse(payload);
var claude = Parsers.ClaudeUsage(usage.RootElement, "claude-cli", "cli@example.com", now);
Check(claude.Windows[0].RemainingPercent == 72 && claude.Windows[1].RemainingPercent == 39, "Claude usage percentages");
Check(claude.Windows.Count == 3 && claude.Windows[2].Label == "주간 · Fable" && claude.Windows[2].RemainingPercent == 100, "Optional model limits and zero usage");
Check(claude.Windows[0].ResetsAt == DateTimeOffset.Parse("2030-01-02T03:04:05Z"), "Claude ISO reset timestamps");
Check(claude.ContextRemainingPercent is null && claude.Source == "claude-usage", "Account quota does not invent session context");
using var empty = JsonDocument.Parse("{}");
Check(Parsers.ClaudeUsage(empty.RootElement,"claude-cli",null).Windows.Count == 0, "Missing quota stays unknown");
using var data = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":50}},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":15,"windowDurationMins":300},"secondary":{"usedPercent":40,"windowDurationMins":10080}},"spark":{"limitName":"Spark","primary":{"usedPercent":30,"windowDurationMins":15}}}}""");
var codex = Parsers.Codex(data.RootElement,"codex","c@example.com",now);
Check(codex.Windows.Count == 3 && codex.Windows[0].RemainingPercent == 85,"Codex buckets are not double counted");
Check(codex.Windows[0].Label == "5시간" && codex.Windows[2].Label == "Spark · 15분","Codex uses server durations");
Check(new UsageWindow("w","limit",20,now.AddSeconds(-1)).Expired(now),"Expired windows require a fresh response");
Check(!Storage.ValidId("../secret") && !Storage.ValidId("a/b") && Storage.ValidId("claude-cli-2"),"Reject path traversal IDs");
var temp = Path.Combine(Path.GetTempPath(),"usage-monitor-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    var storage = new Storage(temp);
    var settings = storage.LoadSettings();
    Check(settings.Profiles.Count == 2 && settings.Version == 3,"Manual-only defaults");
    storage.Save(claude);
    Check(storage.Read("claude-cli")?.Account == "cli@example.com","Snapshot round trip");
    storage.Save(claude with { ObservedAt = now.AddMinutes(-2),Windows = [new("five_hour","5시간",99)] });
    Check(storage.Read("claude-cli")!.Windows[0].UsedPercent == 28,"Older snapshot cannot replace newer quota");
    File.WriteAllText(storage.SnapshotPath("claude-cli"),"incomplete");
    Check(storage.Read("claude-cli") is null,"Corrupt cache stays unknown");
    File.WriteAllText(storage.SettingsPath,"""{"version":1,"alwaysOnTop":true,"notifications":true,"browserPairingKey":"obsolete","profiles":[{"id":"claude-web","label":"old web","kind":"browser"},{"id":"custom-cli","label":"my CLI","kind":"claude","configDirectory":"C:/custom-claude"},{"id":"codex","label":"Codex CLI","kind":"codex"}]}""");
    var migrated = storage.LoadSettings();
    Check(migrated.Version == 3 && migrated.Profiles.Count == 2 && migrated.AlwaysOnTop && migrated.Profiles[0].ConfigDirectory == "C:/custom-claude","Migration preserves CLI profiles and pin setting");
    string serialized = File.ReadAllText(storage.SettingsPath);
    Check(!serialized.Contains("browserPairingKey",StringComparison.OrdinalIgnoreCase) && !serialized.Contains("notifications",StringComparison.OrdinalIgnoreCase),"Remove monitoring and browser settings");
    var directory = Path.Combine(temp,"claude"); Directory.CreateDirectory(directory);
    string settingsPath = Path.Combine(directory,"settings.json");
    string original = """{"model":"sonnet","theme":"dark","statusLine":{"type":"command","command":"C:/UsageMonitor.Bridge.exe --profile claude-cli"}}""";
    File.WriteAllText(settingsPath,original);
    Check(ClaudeSetup.RemoveLegacyHook(directory,"claude-cli",storage),"Remove owned CLI monitoring hook");
    using var cleaned = JsonDocument.Parse(File.ReadAllText(settingsPath));
    Check(cleaned.RootElement.Get("statusLine") is null && cleaned.RootElement.Text("model") == "sonnet" && cleaned.RootElement.Text("theme") == "dark","Hook removal preserves other Claude preferences");
    Check(Directory.GetFiles(directory,"settings.json.backup-*").Length == 1 && File.ReadAllText(Directory.GetFiles(directory,"settings.json.backup-*")[0]) == original,"Exact backup before hook removal");
    Check(!ClaudeSetup.RemoveLegacyHook(directory,"claude-cli",storage),"Cleanup is idempotent");
    File.WriteAllText(settingsPath,"""{"statusLine":{"command":"echo user-status"}}""");
    Check(!ClaudeSetup.RemoveLegacyHook(directory,"claude-cli",storage) && File.ReadAllText(settingsPath).Contains("echo user-status"),"Leave unrelated user statusline untouched");
    File.WriteAllText(settingsPath,original);
    Storage.AtomicWrite(Path.Combine(storage.Root,"previous-claude-cli.json"),"""{"command":"echo original-status"}""");
    ClaudeSetup.RemoveLegacyHook(directory,"claude-cli",storage);
    Check(File.ReadAllText(settingsPath).Contains("echo original-status"),"Restore previous user statusline");
    File.WriteAllText(Path.Combine(directory,".credentials.json"),"""{"claudeAiOauth":{"accessToken":"test-fixture-not-a-real-token"}}""");
    var profile = new Profile("test-cli","Test CLI","claude",directory);
    var handler = new FakeHandler(request =>
    {
        Check(request.Method == HttpMethod.Get && request.RequestUri!.ToString() == "https://api.anthropic.com/api/oauth/usage","Read-only fixed Anthropic endpoint");
        Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == "test-fixture-not-a-real-token","Read existing CLI credential without copying it");
        return new(HttpStatusCode.OK) {Content = new StringContent(payload,Encoding.UTF8,"application/json")};
    });
    using var http = new HttpClient(handler);
    var result = await new ClaudeUsageClient(http).ReadAsync(profile,CancellationToken.None);
    Check(result.Source == "claude-usage" && result.Windows[0].RemainingPercent == 72,"Manual Claude query parses live-shaped response");
    var limitedHandler = new FakeHandler(_ => new(HttpStatusCode.TooManyRequests));
    using var limitedHttp = new HttpClient(limitedHandler);
    var limited = new ClaudeUsageClient(limitedHttp);
    string? error = null;
    try { await limited.ReadAsync(profile,CancellationToken.None); } catch(IOException ex){error=ex.Message;}
    Check(error?.Contains("429") == true,"Display server query limit accurately");
    try { await limited.ReadAsync(profile,CancellationToken.None); } catch(IOException){ }
    Check(limitedHandler.Requests == 1,"429 cooldown does not repeatedly hit the server");
    Check(File.ReadAllText(Path.Combine(directory,".credentials.json")) == """{"claudeAiOauth":{"accessToken":"test-fixture-not-a-real-token"}}""","Usage query leaves the existing CLI credential unchanged");
}
finally { Directory.Delete(temp,true); }
Console.WriteLine($"{passed} checks passed");

if(args.Contains("--live-codex"))
{
    await using var client = new CodexClient();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await client.StartAsync(timeout.Token);
    var account = await client.RequestAsync("account/read",new{refreshToken=false},timeout.Token);
    var limits = await client.RequestAsync("account/rateLimits/read",null,timeout.Token);
    var snapshot = Parsers.Codex(limits,"codex",account.Get("account")?.Text("email"));
    Storage.Validate(snapshot);
    Console.WriteLine("LIVE CODEX: " + snapshot.Windows.Count + " quota windows read");
}

sealed class FakeHandler(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Requests { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    { Requests++; return Task.FromResult(respond(request)); }
}
