using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace UsageMonitor.Core;

public sealed class ClaudeUsageClient
{
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };
    private readonly HttpClient client;
    private readonly Dictionary<string, DateTimeOffset> retryAfter = new(StringComparer.OrdinalIgnoreCase);
    public ClaudeUsageClient(HttpClient? client = null) => this.client = client ?? SharedClient;

    public async Task<UsageSnapshot> ReadAsync(Profile profile, CancellationToken token)
    {
        string directory = profile.ConfigDirectory ?? throw new InvalidDataException("Claude CLI 설정 폴더를 선택해주세요.");
        if (retryAfter.TryGetValue(directory, out var next) && next > DateTimeOffset.UtcNow)
            throw new IOException("Claude 조회 제한 대기 중입니다. 잠시 후 새로고침해주세요.");
        string path = Path.Combine(directory, ".credentials.json");
        if (!File.Exists(path)) throw new IOException("이 폴더에서 Claude CLI 로그인을 찾지 못했습니다. CLI에서 먼저 로그인해주세요.");
        if (new FileInfo(path).Length > 1_000_000) throw new InvalidDataException("Claude 로그인 파일 형식을 확인해주세요.");
        using var credentials = JsonDocument.Parse(await File.ReadAllTextAsync(path, token));
        string? accessToken = credentials.RootElement.Get("claudeAiOauth")?.Text("accessToken");
        if (string.IsNullOrWhiteSpace(accessToken)) throw new IOException("Claude 구독 계정의 CLI 로그인이 필요합니다.");
        // Use the CLI credential only for this fixed endpoint; never log, copy, or refresh it.
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        request.Headers.UserAgent.ParseAdd("UsageMonitor/2.0");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
            var when = response.Headers.RetryAfter?.Date ?? DateTimeOffset.UtcNow.Add(delay);
            retryAfter[directory] = when > DateTimeOffset.UtcNow ? when : DateTimeOffset.UtcNow.AddMinutes(1);
            throw new IOException("Claude 서버가 조회를 제한했습니다(429). 잠시 후 새로고침해주세요.");
        }
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IOException("Claude 로그인을 확인할 수 없습니다. CLI에서 로그인을 갱신한 뒤 다시 확인해주세요.");
        if (!response.IsSuccessStatusCode) throw new IOException($"Claude 사용량 조회 실패({(int)response.StatusCode}). 나중에 다시 확인해주세요.");
        using var data = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
        var snapshot = Parsers.ClaudeUsage(data.RootElement, profile.Id, ClaudeSetup.ReadAccount(directory));
        if (snapshot.Windows.Count == 0) throw new IOException("이 응답에 Claude 구독 한도 정보가 없습니다.");
        return snapshot;
    }
}
