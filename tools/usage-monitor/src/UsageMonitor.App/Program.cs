using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UsageMonitor.Core;

namespace UsageMonitor.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--cleanup-legacy") >= 0) { LegacyCleanup.Run(new Storage()); return; }
        if (Array.IndexOf(args, "--verify-close") >= 0)
        {
            var testApp = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var testStorage = new Storage(Path.Combine(Path.GetTempPath(), "UsageMonitor-close-" + Guid.NewGuid().ToString("N")));
            var testWindow = new MainWindow(testStorage, true) { ShowInTaskbar = false, Left = -10000, Top = -10000 };
            testApp.Dispatcher.BeginInvoke(new Action(testWindow.Close));
            testApp.Run(testWindow);
            return;
        }
        int preview = Array.IndexOf(args, "--render-preview");
        if (preview >= 0 && preview + 1 < args.Length)
        {
            // Render our own view offscreen for layout QA; never captures the user's desktop.
            var previewApp = new Application();
            var temp = Path.Combine(Path.GetTempPath(), "UsageMonitor-preview-" + Guid.NewGuid().ToString("N"));
            var view = new MainWindow(new Storage(temp), true, true);
            var surface = (FrameworkElement)view.Content;
            if (surface is System.Windows.Controls.Panel panel) panel.Background = view.Background;
            surface.Measure(new Size(view.Width, view.Height));
            surface.Arrange(new Rect(0, 0, view.Width, view.Height));
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)view.Width, (int)view.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(args[preview + 1])) encoder.Save(file);
            previewApp.Shutdown();
            return;
        }
        using var mutex = new Mutex(true, @"Local\UsageMonitor.Manual.1", out bool first);
        if (!first)
        {
            MessageBox.Show("사용량 창이 이미 열려 있습니다. 작업 표시줄에서 확인해주세요.", "모아 사용량");
            return;
        }
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (_, e) =>
            {
                MessageBox.Show("작업을 완료하지 못했습니다. 연결 설정과 네트워크를 확인해주세요.", "Usage Monitor");
                e.Handled = true;
            };
            var storage = new Storage();
            LegacyCleanup.Run(storage);
            var window = new MainWindow(storage, Array.IndexOf(args, "--demo") >= 0);
            app.Run(window);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show("설정을 읽을 수 없습니다. %LOCALAPPDATA%\\UsageMonitor\\config.json을 확인해주세요.", "Usage Monitor");
        }
    }
}
