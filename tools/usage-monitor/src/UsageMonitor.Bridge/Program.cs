using System.Diagnostics;
using System.Text;
using System.Text.Json;
using UsageMonitor.Core;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
string? Option(string key) { int i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
string profile = Option("--profile") ?? "claude-cli";
string directory = Option("--config-dir") ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
if (args.Contains("--install"))
{
    var storage = new Storage();
    string executable = Environment.ProcessPath ?? throw new IOException("실행 파일을 찾을 수 없습니다.");
    Console.WriteLine(ClaudeSetup.Install(directory, profile, executable, storage));
    return 0;
}
string input = await Console.In.ReadToEndAsync();
if (input.Length > 2_000_000 || !Storage.ValidId(profile)) return 1;
try
{
    var storage = new Storage();
    var snapshot = Parsers.Claude(input, profile, ClaudeSetup.ReadAccount(directory));
    storage.Save(snapshot);
    string previousFile = Path.Combine(storage.Root, "previous-" + profile + ".json");
    if (File.Exists(previousFile))
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(previousFile));
        string? command = doc.RootElement.Text("command");
        if (!string.IsNullOrWhiteSpace(command) && !command.Contains("UsageMonitor.Bridge", StringComparison.OrdinalIgnoreCase))
        {
            using var proc = new Process { StartInfo = new("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) } };
            proc.StartInfo.ArgumentList.Add("/d"); proc.StartInfo.ArgumentList.Add("/s"); proc.StartInfo.ArgumentList.Add("/c"); proc.StartInfo.ArgumentList.Add(command);
            proc.Start();
            var output = proc.StandardOutput.ReadToEndAsync();
            _ = proc.StandardError.ReadToEndAsync();
            await proc.StandardInput.WriteAsync(input);
            proc.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await proc.WaitForExitAsync(timeout.Token); Console.Write(await output); }
            catch (OperationCanceledException) { proc.Kill(true); }
            return 0;
        }
    }
    Console.WriteLine(snapshot.Windows.Count > 0
        ? string.Join(" · ", snapshot.Windows.Select(w => $"{w.Label} {w.RemainingPercent:0}% 남음"))
        : snapshot.ContextRemainingPercent is { } context ? $"컨텍스트 {context:0}% 남음" : "사용량 응답 대기");
    return 0;
}
catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or ArgumentException or System.ComponentModel.Win32Exception)
{
    // A statusline helper must not break a Claude session or print its input.
    Console.WriteLine("사용량 연결 대기");
    return 0;
}
