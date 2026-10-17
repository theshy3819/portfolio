using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using UsageMonitor.Core;

namespace UsageMonitor.App;

// Opt-in diagnostic run: independent state, real read-only Codex query, no tray icon.
internal static class PerformanceProbe
{
    public static void Run(string reportPath)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string stateRoot = Path.Combine(Path.GetTempPath(), "UsageMonitor-performance-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(new Storage(stateRoot), false, diagnostic: true);
        window.ShowActivated = false;
        window.Show();
        var samples = new List<Sample>();
        using var process = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        double initialCpu = 0;
        double initialTime = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            double seconds = clock.Elapsed.TotalSeconds;
            if (seconds < 10) return; // Exclude startup, JIT, and the initial quota read.
            if (samples.Count == 0) { initialCpu = process.TotalProcessorTime.TotalSeconds; initialTime = seconds; }
            process.Refresh();
            bool visible = seconds < 25;
            if (!visible && window.IsVisible) window.Hide();
            samples.Add(new Sample(seconds, visible ? "visible" : "tray-hidden", process.WorkingSet64 / 1048576.0,
                process.PrivateMemorySize64 / 1048576.0, process.TotalProcessorTime.TotalSeconds));
            if (seconds < 40) return;
            timer.Stop();
            var summary = samples.GroupBy(sample => sample.Mode).Select(group =>
            {
                var first = group.First(); var last = group.Last();
                double interval = Math.Max(0.001, last.ElapsedSeconds - first.ElapsedSeconds);
                return new
                {
                    mode = group.Key,
                    durationSeconds = Math.Round(interval, 2),
                    averageWorkingSetMiB = Math.Round(group.Average(sample => sample.WorkingSetMiB), 1),
                    lastWorkingSetMiB = Math.Round(last.WorkingSetMiB, 1),
                    lastPrivateMiB = Math.Round(last.PrivateMiB, 1),
                    averageTotalCpuPercent = Math.Round(100 * (last.CpuSeconds - first.CpuSeconds) / interval / Environment.ProcessorCount, 3)
                };
            });
            var report = new
            {
                logicalCores = Environment.ProcessorCount,
                note = "Startup excluded. One real read-only Codex query occurs at startup; helper exits after the read. Independent empty profile cache; no browser connection.",
                averageTotalCpuPercent = Math.Round(100 * (process.TotalProcessorTime.TotalSeconds - initialCpu) / (seconds - initialTime) / Environment.ProcessorCount, 3),
                summary,
                codexReadSucceeded = new Storage(stateRoot).Read("codex") is { Windows.Count: > 0 },
                samples
            };
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonData.Options));
            window.Quit();
        };
        timer.Start();
        app.Run();
    }
    private sealed record Sample(double ElapsedSeconds, string Mode, double WorkingSetMiB, double PrivateMiB, double CpuSeconds);
}
