using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UsageMonitor.Core;

// A small loopback-only receiver. No HTTP.sys reservation or admin privileges needed.
public sealed class BrowserReceiver : IDisposable
{
    public const int Port = 43187;
    private readonly TcpListener listener;
    public int ListeningPort => ((IPEndPoint)listener.LocalEndpoint).Port;
    private readonly Storage storage;
    private readonly Func<AppSettings> settings;
    public event Action? Updated;
    public BrowserReceiver(Storage storage, Func<AppSettings> settings, int port = Port)
    { this.storage = storage; this.settings = settings; listener = new(IPAddress.Loopback, port); }
    public async Task RunAsync(CancellationToken token)
    {
        listener.Start();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(token);
                _ = HandleAsync(client, token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException && token.IsCancellationRequested) { }
        finally { listener.Stop(); }
    }
    private async Task HandleAsync(TcpClient client, CancellationToken stopping)
    {
        using (client)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var token = deadline.Token;
            try
            {
                var stream = client.GetStream();
                var headerBytes = new List<byte>();
                byte[] one = new byte[1];
                while (true)
                {
                    if (await stream.ReadAsync(one.AsMemory(), token) == 0) return;
                    headerBytes.Add(one[0]);
                    if (headerBytes.Count > 16384) return;
                    int n = headerBytes.Count;
                    if (n >= 4 && headerBytes[n - 4] == 13 && headerBytes[n - 3] == 10 && headerBytes[n - 2] == 13 && headerBytes[n - 1] == 10) break;
                }
                string[] lines = Encoding.ASCII.GetString(headerBytes.ToArray()).Split("\r\n", StringSplitOptions.None);
                string first = lines[0];
                if (first.Length > 2048) return;
                var request = first.Split(' ');
                if (request.Length != 3) return;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines.Skip(1).Where(line => line.Length > 0))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) return;
                }
                byte[] content = [];
                if (headers.TryGetValue("Content-Length", out string? rawLength))
                {
                    if (!int.TryParse(rawLength, out int bodyLength) || bodyLength < 0 || bodyLength > 32768) return;
                    content = new byte[bodyLength];
                    // Drain bounded request bodies even on rejection to avoid TCP reset dropping the response.
                    await stream.ReadExactlyAsync(content.AsMemory(), token);
                }
                headers.TryGetValue("Origin", out var origin);
                string? allowedOrigin = origin is not null && Regex.IsMatch(origin, "^chrome-extension://[a-p]{32}$") ? origin : null;
                async Task Reply(int status, string message)
                {
                    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { message }));
                    string cors = allowedOrigin is null ? "" : $"Access-Control-Allow-Origin: {allowedOrigin}\r\nVary: Origin\r\nAccess-Control-Allow-Methods: POST, GET, OPTIONS\r\nAccess-Control-Allow-Headers: Authorization, Content-Type\r\nAccess-Control-Allow-Private-Network: true\r\n";
                    string head = $"HTTP/1.1 {status} Response\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n{cors}\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head), token);
                    await stream.WriteAsync(body, token);
                }
                if (!headers.TryGetValue("Host", out var host) || host != $"127.0.0.1:{ListeningPort}" || (origin is not null && allowedOrigin is null) || headers.ContainsKey("Transfer-Encoding")) { await Reply(403, "Forbidden"); return; }
                if (request[0] == "OPTIONS" && allowedOrigin is not null) { await Reply(200, "OK"); return; }
                if (request[0] == "GET" && request[1] == "/health") { await Reply(200, "UsageMonitor 1.0"); return; }
                if (request[0] != "POST" || request[1] != "/v1/browser/usage") { await Reply(404, "Not found"); return; }
                string expected = "Bearer " + settings().BrowserPairingKey;
                if (!headers.TryGetValue("Authorization", out var auth) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(auth), Encoding.UTF8.GetBytes(expected))) { await Reply(401, "Pairing required"); return; }
                if (!headers.TryGetValue("Content-Type", out var type) || !type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) || content.Length < 2) { await Reply(400, "Invalid body"); return; }
                var incoming = JsonSerializer.Deserialize<UsageSnapshot>(content, JsonData.Options);
                if (incoming is null || incoming.Source != "claude-browser" || !settings().Profiles.Any(p => p.Id == incoming.ProfileId && p.Kind == "browser")) { await Reply(400, "Unknown browser profile"); return; }
                Storage.Validate(incoming);
                var old = storage.Read(incoming.ProfileId);
                if (old is null || incoming.ObservedAt >= old.ObservedAt) storage.Save(incoming);
                Updated?.Invoke();
                await Reply(200, "사용량이 연결됐습니다.");
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or ArgumentException or InvalidDataException or SocketException) { }
        }
    }
    public void Dispose() => listener.Stop();
}
