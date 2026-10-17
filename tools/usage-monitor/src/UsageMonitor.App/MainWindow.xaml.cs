using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UsageMonitor.Core;
using Forms = System.Windows.Forms;

namespace UsageMonitor.App;

public partial class MainWindow : Window
{
    private readonly Storage storage;
    private readonly AppSettings settings;
    private readonly bool demo;
    private readonly CancellationTokenSource stop = new();
    private readonly Forms.NotifyIcon tray;
    private readonly DispatcherTimer ticker;
    private readonly ThresholdTracker thresholds = new();
    private readonly Dictionary<string, string> errors = new();
    private readonly SemaphoreSlim refreshGate = new(1);
    private readonly BrowserReceiver receiver;
    private CodexClient? codex;
    private string? codexAccount;
    private bool quitting;
    private bool receiverAvailable = true;
    private DateTimeOffset lastQuery = DateTimeOffset.MinValue;
    private readonly DateTimeOffset demoTime = DateTimeOffset.UtcNow;

    public MainWindow(Storage storage, bool demo, bool renderOnly = false)
    {
        this.storage = storage;
        this.demo = demo;
        settings = storage.LoadSettings();
        InitializeComponent();
        Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 48));
        Topmost = settings.AlwaysOnTop;
        PinCheck.IsChecked = Topmost;
        NotifyCheck.IsChecked = settings.Notifications;
        Left = Math.Max(0, SystemParameters.WorkArea.Right - Width - 24);
        Top = Math.Max(0, SystemParameters.WorkArea.Bottom - Height - 24);
        tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Information, Visible = !renderOnly, Text = "Usage Monitor · 구독 사용량" };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("사용량 보기", null, (_, _) => Dispatcher.BeginInvoke(ShowWindow));
        menu.Items.Add("새로고침", null, (_, _) => Dispatcher.BeginInvoke(async () => await RefreshAsync()));
        menu.Items.Add("Windows 로그인 시 실행", null, (_, _) => Dispatcher.BeginInvoke(ToggleStartup));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("종료", null, (_, _) => Dispatcher.BeginInvoke(Quit));
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(ShowWindow); };
        Closing += OnClosing;
        receiver = new BrowserReceiver(storage, () => settings);
        receiver.Updated += () => Dispatcher.BeginInvoke(Render);
        if (!demo) _ = StartReceiverAsync();
        ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        ticker.Tick += async (_, _) =>
        {
            Render();
            if (!demo && DateTimeOffset.UtcNow - lastQuery > TimeSpan.FromSeconds(60)) await RefreshAsync();
        };
        if (!renderOnly) ticker.Start();
        Render();
        if (!demo) _ = RefreshAsync();
    }

    private async Task StartReceiverAsync()
    {
        try { await receiver.RunAsync(stop.Token); }
        catch (SocketException) { receiverAvailable = false; Dispatcher.Invoke(Render); }
    }
    private void ShowWindow() { Show(); WindowState = WindowState.Normal; Activate(); }
    private void OnClosing(object? sender, CancelEventArgs e) { if (!quitting) { e.Cancel = true; Hide(); } }
    private async void Quit()
    {
        if (quitting) return;
        quitting = true;
        ticker.Stop();
        stop.Cancel();
        receiver.Dispose();
        tray.Visible = false;
        tray.Dispose();
        if (codex is not null) await codex.DisposeAsync();
        Close();
        Application.Current.Shutdown();
    }
    private static Brush Color(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;
    private static TextBlock Text(string value, double size = 12, string color = "#85857F") => new() { Text = value, FontSize = size, Foreground = Color(color), TextWrapping = TextWrapping.Wrap };

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void CopyUsageClick(object sender, RoutedEventArgs e)
    {
        var summary = new StringBuilder("구독 사용량");
        var now = DateTimeOffset.UtcNow;
        foreach (var profile in settings.Profiles)
        {
            summary.AppendLine().AppendLine().AppendLine(profile.Label);
            var snapshot = Read(profile);
            if (snapshot is null || snapshot.Windows.Count == 0) { summary.Append("사용량 응답 대기"); continue; }
            foreach (var window in snapshot.Windows)
                summary.AppendLine(window.Expired(now) ? window.Label + ": 갱신 대기" : $"{window.Label}: {window.RemainingPercent:0.#}% 남음");
            summary.Append("마지막 확인: ").Append(snapshot.ObservedAt.ToLocalTime().ToString("MM/dd HH:mm"));
        }
        Clipboard.SetText(summary.ToString());
        Footer.Text = "현재 사용량을 복사했습니다.";
    }

    private UsageSnapshot? Read(Profile p)
    {
        if (!demo) return storage.Read(p.Id);
        return p.Kind switch
        {
            "browser" => new(p.Id, "claude-browser", "web@example.com · 데모", demoTime, [new("five_hour", "5시간", 28, demoTime.AddHours(2.2)), new("seven_day", "주간", 59, demoTime.AddDays(3.1))]),
            "claude" => new(p.Id, "claude-statusline", "cli@example.com · 데모", demoTime, [new("five_hour", "5시간", 82, demoTime.AddMinutes(54)), new("seven_day", "주간", 35, demoTime.AddDays(5))], 76),
            _ => new(p.Id, "codex-app-server", "codex@example.com · 데모", demoTime, [new("codex:primary", "5시간", 15, demoTime.AddHours(3.3)), new("codex:secondary", "주간", 37, demoTime.AddDays(4))])
        };
    }
    private void Render()
    {
        if (quitting) return;
        Cards.Children.Clear();
        var now = DateTimeOffset.UtcNow;
        foreach (var profile in settings.Profiles)
        {
            var snapshot = Read(profile);
            var border = new Border { BorderBrush = Color("#333330"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 19), Margin = new Thickness(0, 0, 6, 18) };
            var content = new StackPanel();
            border.Child = content;
            var title = Text(profile.Label, 15, "#DDDDD6"); title.FontWeight = FontWeights.SemiBold;
            content.Children.Add(title);
            var account = snapshot?.Account ?? (profile.Kind == "claude" ? ClaudeSetup.ReadAccount(profile.ConfigDirectory!) : null);
            var accountLabel = Text(account ?? (profile.Kind == "browser" ? "브라우저 계정 연결 대기" : "계정 확인 중"), 10);
            accountLabel.Margin = new Thickness(0, 4, 0, 0); content.Children.Add(accountLabel);
            bool stale = snapshot is not null && now - snapshot.ObservedAt > TimeSpan.FromMinutes(5);
            if (snapshot is not null && snapshot.Windows.Count > 0)
            {
                foreach (var window in snapshot.Windows)
                {
                    bool expired = window.Expired(now);
                    var row = new Grid { Margin = new Thickness(0, 15, 0, 6) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 180 });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    string percent = expired ? "갱신 대기" : $"{window.RemainingPercent:0.#}% 남음";
                    var value = Text(percent, 13, expired || stale ? "#85857F" : window.RemainingPercent <= 10 ? "#E39283" : window.RemainingPercent <= 20 ? "#D8BB7D" : "#DDDDD6");
                    value.FontWeight = FontWeights.SemiBold;
                    value.Margin = new Thickness(10, 0, 0, 0);
                    value.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(value, 2);
                    row.Children.Add(value);
                    var label = Text(window.Label == "5시간" ? "세션 한도" : window.Label, 13, "#BDBDB4");
                    label.VerticalAlignment = VerticalAlignment.Center;
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.ToolTip = window.Label;
                    label.Margin = new Thickness(0, 0, 10, 0);
                    row.Children.Add(label);
                    string resetText = window.ResetsAt is { } reset
                        ? expired ? "재설정 확인 중" : (reset - now).TotalSeconds < 60 ? "1분 이내 재설정" : Duration(reset - now) + " 후 재설정"
                        : window.ResetText ?? "";
                    var resetLabel = Text(resetText, 11);
                    resetLabel.TextWrapping = TextWrapping.NoWrap;
                    resetLabel.TextTrimming = TextTrimming.CharacterEllipsis;
                    resetLabel.VerticalAlignment = VerticalAlignment.Center;
                    resetLabel.ToolTip = window.ResetsAt is { } timestamp ? timestamp.ToLocalTime().ToString("MM/dd HH:mm") : window.ResetText;
                    Grid.SetColumn(resetLabel, 1); row.Children.Add(resetLabel);
                    content.Children.Add(row);
                    var track = new Grid { Height = 7, ClipToBounds = true };
                    track.Children.Add(new Border { Background = Color("#15203B"), BorderBrush = Color("#233052"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) });
                    var bar = new Border { Background = Color(expired || stale ? "#686863" : "#547DD1"), HorizontalAlignment = HorizontalAlignment.Left, Height = 7, CornerRadius = new CornerRadius(4) };
                    track.SizeChanged += (_, _) => bar.Width = expired ? 0 : track.ActualWidth * window.RemainingPercent / 100;
                    track.Children.Add(bar); content.Children.Add(track);
                }
                if (settings.Notifications && !demo)
                    foreach (var alert in thresholds.Observe(snapshot, now)) tray.ShowBalloonTip(5000, profile.Label, alert, Forms.ToolTipIcon.Warning);
            }
            else
            {
                string hint = profile.Kind switch { "browser" => "연결 설정에서 웹 계정을 연결해주세요.\n사용량 화면에서 읽은 값이 여기에 표시됩니다.", "claude" => "CLI 연결 후 Claude에서 첫 응답을 받으면\n사용량이 자동으로 표시됩니다.", _ => "Codex 구독 한도를 확인하고 있습니다." };
                if (snapshot is not null) hint = "이 응답에 구독 한도 정보가 없습니다.\n계정의 구독과 로그인 방식을 확인해주세요.";
                var help = Text(hint, 11); help.Margin = new Thickness(0, 15, 0, 2); content.Children.Add(help);
            }
            if (snapshot?.ContextRemainingPercent is { } context)
            {
                var contextRow = new DockPanel { Margin = new Thickness(0, 15, 0, 0) };
                var contextValue = Text($"{context:0}% 남음", 11, "#BDBDB4"); DockPanel.SetDock(contextValue, Dock.Right);
                contextRow.Children.Add(contextValue); contextRow.Children.Add(Text("이 대화의 컨텍스트", 11));
                content.Children.Add(contextRow);
            }
            if (snapshot is not null)
            {
                string age = Duration(now - snapshot.ObservedAt);
                var updated = Text((stale ? "이전 관측값 · " : "") + $"마지막 확인 {age} 전", 10, stale ? "#C9AD73" : "#777770");
                updated.Margin = new Thickness(0, 12, 0, 0); content.Children.Add(updated);
            }
            if (errors.TryGetValue(profile.Id, out var error)) { var info = Text(error, 10, "#C9AD73"); info.Margin = new Thickness(0, 8, 0, 0); content.Children.Add(info); }
            Cards.Children.Add(border);
        }
        Footer.Text = demo ? "데모 화면 · 표시된 수치는 예시입니다." : receiverAvailable ? "잔여 한도 기준 · 상단을 드래그해 이동 · 종료는 트레이 메뉴" : "웹 연결 포트 사용 중 · 다른 프로그램을 확인해주세요.";
    }
    private static string Duration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 60) return "방금";
        if (duration.TotalDays >= 1) return $"{(int)duration.TotalDays}일 {duration.Hours}시간";
        if (duration.TotalHours >= 1) return $"{(int)duration.TotalHours}시간 {duration.Minutes}분";
        return $"{Math.Max(1, (int)duration.TotalMinutes)}분";
    }

    private async Task RefreshAsync()
    {
        if (demo || quitting || !await refreshGate.WaitAsync(0)) return;
        lastQuery = DateTimeOffset.UtcNow;
        RefreshButton.IsEnabled = false;
        try
        {
            if (codex is null)
            {
                codex = new CodexClient();
                codex.RateLimitsUpdated += data =>
                {
                    try { storage.Save(Parsers.Codex(data, "codex", codexAccount)); Dispatcher.BeginInvoke(Render); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException) { }
                };
                await codex.StartAsync(stop.Token);
            }
            var account = await codex.RequestAsync("account/read", new { refreshToken = false }, stop.Token);
            codexAccount = account.Get("account")?.Text("email");
            var data = await codex.RequestAsync("account/rateLimits/read", null, stop.Token);
            storage.Save(Parsers.Codex(data, "codex", codexAccount));
            errors.Remove("codex");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            errors["codex"] = ex is TimeoutException ? "조회 시간이 초과됐습니다. 60초 뒤 다시 시도합니다." : ex.Message;
            if (codex is not null) { await codex.DisposeAsync(); codex = null; }
        }
        finally { refreshGate.Release(); if (!quitting) { RefreshButton.IsEnabled = true; Render(); } }
    }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void PinClick(object sender, RoutedEventArgs e) { settings.AlwaysOnTop = PinCheck.IsChecked == true; Topmost = settings.AlwaysOnTop; storage.SaveSettings(settings); }
    private void NotifyClick(object sender, RoutedEventArgs e) { settings.Notifications = NotifyCheck.IsChecked == true; storage.SaveSettings(settings); }
    private void HideClick(object sender, RoutedEventArgs e) => Hide();

    private void ToggleStartup()
    {
        const string keyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyName);
        if (key.GetValue("UsageMonitor") is null)
        {
            key.SetValue("UsageMonitor", $"\"{Environment.ProcessPath}\" --tray");
            MessageBox.Show(this, "다음 Windows 로그인부터 트레이에 자동으로 실행됩니다.", "자동 실행 켜짐");
        }
        else { key.DeleteValue("UsageMonitor", false); MessageBox.Show(this, "Windows 자동 실행을 껐습니다.", "자동 실행 꺼짐"); }
    }
    private void ConnectionsClick(object sender, RoutedEventArgs e)
    {
        var dialog = Dialog("계정 연결", 460, 540, out var panel);
        panel.Children.Add(Text("Claude CLI", 16, "#D8D8D1"));
        panel.Children.Add(Text("기존 로그인을 유지하고 상태줄에 사용량 수집기를 연결합니다.\n설정 파일을 백업하며, 기존 상태줄도 이어서 실행합니다.", 12));
        foreach (var profile in settings.Profiles.Where(p => p.Kind == "claude"))
        {
            var button = new Button { Content = profile.Label + " 연결", Margin = new Thickness(0, 12, 0, 0) };
            button.Click += (_, _) => ConnectClaude(profile); panel.Children.Add(button);
        }
        var heading = Text("Claude 웹 · 데스크톱 계정", 16, "#D8D8D1"); heading.Margin = new Thickness(0, 25, 0, 8); panel.Children.Add(heading);
        panel.Children.Add(Text("같은 계정으로 로그인한 Chrome/Edge에 동봉된 확장 프로그램을 연결합니다. 쿠키·인증 토큰은 읽지 않습니다.\n확장 설치 후 아래 연결 키와 프로필 ID를 입력하세요.", 12));
        var browserProfiles = string.Join("\n", settings.Profiles.Where(p => p.Kind == "browser").Select(p => p.Label + " → " + p.Id));
        var ids = Text(browserProfiles, 11, "#8FADEB"); ids.Margin = new Thickness(0, 12, 0, 8); panel.Children.Add(ids);
        var key = new TextBox { Text = settings.BrowserPairingKey, IsReadOnly = true, FontSize = 11, Padding = new Thickness(8), TextWrapping = TextWrapping.Wrap }; panel.Children.Add(key);
        var copy = new Button { Content = "연결 키 복사", Margin = new Thickness(0, 8, 0, 0) }; copy.Click += (_, _) => { Clipboard.SetText(settings.BrowserPairingKey); copy.Content = "복사됨"; }; panel.Children.Add(copy);
        var folder = new Button { Content = "확장 프로그램 폴더 열기", Margin = new Thickness(0, 8, 0, 0) }; folder.Click += (_, _) => Open(Path.Combine(AppContext.BaseDirectory, "browser-extension")); panel.Children.Add(folder);
        var web = new Button { Content = "Claude 사용량 화면 열기", Margin = new Thickness(0, 8, 0, 0) }; web.Click += (_, _) => Open("https://claude.ai/settings/usage"); panel.Children.Add(web);
        dialog.ShowDialog();
    }
    private void ConnectClaude(Profile profile)
    {
        try
        {
            string bridge = Path.Combine(AppContext.BaseDirectory, "bridge", "UsageMonitor.Bridge.exe");
            string message = ClaudeSetup.Install(profile.ConfigDirectory!, profile.Id, bridge, storage);
            MessageBox.Show(this, message + "\n\n실행 중인 Claude가 설정을 다시 읽은 뒤 첫 응답부터 표시됩니다. 필요하면 해당 CLI를 다시 여세요.", "CLI 연결");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        { MessageBox.Show(this, ex.Message, "연결을 완료하지 못했습니다."); }
    }
    private void AddProfileClick(object sender, RoutedEventArgs e)
    {
        var dialog = Dialog("계정 추가", 410, 360, out var panel);
        panel.Children.Add(Text("계정 이름", 12, "#D8D8D1"));
        var name = new TextBox { Text = "Claude 추가 Pro", Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 15) }; panel.Children.Add(name);
        panel.Children.Add(Text("연결 방식", 12, "#D8D8D1"));
        var kind = new ComboBox { Margin = new Thickness(0, 6, 0, 15), SelectedIndex = 0, ItemsSource = new[] { "웹 · 데스크톱 계정", "별도 Claude CLI 설정 폴더" } }; panel.Children.Add(kind);
        panel.Children.Add(Text("CLI는 해당 계정으로 이미 로그인한 설정 폴더를 선택합니다. 웹은 추가 후 연결 설정에서 프로필 ID를 확인하세요.", 11));
        var save = new Button { Content = "계정 추가", Margin = new Thickness(0, 18, 0, 0) };
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text.Length > 40) return;
            string? directory = null;
            if (kind.SelectedIndex == 1)
            {
                var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Claude 계정 설정 폴더 선택" };
                if (picker.ShowDialog(dialog) != true) return;
                directory = picker.FolderName;
                if (settings.Profiles.Any(p => p.ConfigDirectory is not null && string.Equals(Path.GetFullPath(p.ConfigDirectory).TrimEnd('\\'), Path.GetFullPath(directory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                { MessageBox.Show(dialog, "이미 등록된 CLI 설정 폴더입니다."); return; }
            }
            settings.Profiles.Add(new("claude-" + Guid.NewGuid().ToString("N")[..8], name.Text.Trim(), kind.SelectedIndex == 1 ? "claude" : "browser", directory));
            storage.SaveSettings(settings); dialog.Close(); Render();
        };
        panel.Children.Add(save); dialog.ShowDialog();
    }
    private Window Dialog(string title, double width, double height, out StackPanel panel)
    {
        panel = new StackPanel { Margin = new Thickness(24) };
        return new Window { Title = title, Width = width, Height = height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground, FontFamily = FontFamily, Resources = Resources, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ResizeMode = ResizeMode.CanResize };
    }
    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Win32Exception) { MessageBox.Show("경로를 열 수 없습니다: " + target); }
    }
}
