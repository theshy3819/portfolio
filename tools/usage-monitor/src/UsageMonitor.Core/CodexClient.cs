using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;

namespace UsageMonitor.Core;

public sealed class CodexClient : IAsyncDisposable
{
    private Process? process;
    private int sequence;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> pending = new();
    private readonly SemaphoreSlim writeLock = new(1);
    public event Action<JsonElement>? RateLimitsUpdated;

    public static string? FindExecutable()
    {
        var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex");
        var vendor = Path.Combine(npm, "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
        if (File.Exists(vendor)) return vendor;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string path = Path.Combine(dir, "codex.exe");
            if (File.Exists(path)) return path;
        }
        var alternative = Path.Combine(npm, "vendor", "x86_64-pc-windows-msvc", "codex", "codex.exe");
        return File.Exists(alternative) ? alternative : null;
    }

    public async Task StartAsync(CancellationToken token)
    {
        string executable = FindExecutable() ?? throw new FileNotFoundException("Codex CLI 설치를 찾지 못했습니다.");
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        info.ArgumentList.Add("app-server");
        info.ArgumentList.Add("--stdio");
        process = Process.Start(info) ?? throw new IOException("Codex를 시작할 수 없습니다.");
        _ = ReadLoopAsync(process);
        _ = process.StandardError.ReadToEndAsync(); // Drain diagnostics; never log auth material.
        await RequestAsync("initialize", new { clientInfo = new { name = "usage_monitor", title = "Usage Monitor", version = "1.0.0" } }, token);
        await SendAsync(new { method = "initialized", @params = new { } }, token);
    }
    public async Task<JsonElement> RequestAsync(string method, object? parameters, CancellationToken token)
    {
        int id = Interlocked.Increment(ref sequence);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try
        {
            await SendAsync(new { id, method, @params = parameters ?? new { } }, token);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
        }
        finally { pending.TryRemove(id, out _); }
    }
    private async Task SendAsync(object message, CancellationToken token)
    {
        await writeLock.WaitAsync(token);
        try
        {
            if (process is null || process.HasExited) throw new IOException("Codex 연결이 종료됐습니다.");
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token);
            await process.StandardInput.FlushAsync(token);
        }
        finally { writeLock.Release(); }
    }
    private async Task ReadLoopAsync(Process proc)
    {
        try
        {
            while (await proc.StandardOutput.ReadLineAsync() is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.Get("id") is { ValueKind: JsonValueKind.Number } id && id.TryGetInt32(out int n) && pending.TryRemove(n, out var completion))
                {
                    if (root.Get("error") is not null) completion.TrySetException(new IOException("Codex가 조회를 거절했습니다. 로그인과 네트워크를 확인하세요."));
                    else completion.TrySetResult(root.Get("result")?.Clone() ?? default);
                }
                else if (root.Text("method") == "account/rateLimits/updated" && root.Get("params") is { } p)
                    RateLimitsUpdated?.Invoke(p.Clone());
                else if (root.Get("id") is { } requestId && root.Text("method") is not null)
                    await SendAsync(new { id = requestId.Clone(), error = new { code = -32601, message = "Read-only usage client" } }, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) { }
        finally
        {
            foreach (var item in pending.Values) item.TrySetException(new IOException("Codex 연결이 종료됐습니다."));
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (process is { } p)
        {
            if (!p.HasExited)
            {
                p.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await p.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { if (!p.HasExited) p.Kill(true); }
            }
            p.Dispose();
            process = null;
        }
    }
}
