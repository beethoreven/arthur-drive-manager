using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;
using ArthurDriveManager.Pages;

namespace ArthurDriveManager;

public partial class MainWindow : Window
{
    private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));
    private static readonly Brush Amber = new SolidColorBrush(Color.FromRgb(0xC1, 0x8B, 0x00));
    private static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly Brush Gray = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));

    private readonly AppServices _services;
    private readonly List<NavEntry> _entries;
    private readonly Dictionary<string, PageBase> _pages = new();
    private HostState? _lastState;
    private SetupPage? _setup;

    public MainWindow(AppServices services)
    {
        InitializeComponent();
        _services = services;
        services.Navigate = Navigate;
        _entries =
        [
            new("overview", "\uE80F", "總覽", () => new OverviewPage(services)),
            new("files", "\uF12B", "檔案", () => new FilesPage(services)),
            new("shares", "\uE72D", "分享", () => new SharesPage(services)),
            new("people", "\uE716", "人員", () => new PeoplePage(services)),
            new("links", "\uE71B", "連結", () => new LinksPage(services)),
            new("apps", "\uE943", "程式", () => new AppsPage(services)),
            new("awake", "\uE823", "清醒時段", () => new AwakePage(services)),
            new("trash", "\uE74D", "垃圾桶", () => new TrashPage(services)),
            new("backup", "\uEA35", "備份", () => new BackupPage(services)),
            new("events", "\uE81C", "紀錄", () => new EventsPage(services)),
            new("settings", "\uE713", "設定", () => new SettingsPage(services)),
            new("checks", "\uE9D9", "檢查", () => new ChecksPage(services)),
        ];
        NavList.ItemsSource = _entries;
        VersionText.Text = $"阿舍雲管理 {services.Version}";
        // 服務狀態可能在任何執行緒上變動：一律排回 UI 執行緒，而且用 BeginInvoke（不等），
        // 停止服務的流程在背景執行緒上等行程結束，這裡同步等 UI 的話兩邊會互等。
        services.Host.StatusChanged += (_, _) => Dispatcher.BeginInvoke(UpdateHostStatus);
        NavList.SelectedIndex = 0;
        UpdateHostStatus();
    }

    public sealed record NavEntry(string Key, string Glyph, string Title, Func<PageBase> Create);

    public IReadOnlyList<NavEntry> Entries => _entries;

    /// <summary>從右下角叫出來：顯示、拿到焦點，順便更新目前這一頁（縮著的時候資料可能變了）。</summary>
    public void Reveal()
    {
        var wasVisible = IsVisible;
        if (!wasVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!wasVisible) _ = RefreshCurrentAsync();
    }

    public void Navigate(string key)
    {
        var entry = _entries.FirstOrDefault(item => item.Key == key);
        if (entry is not null) NavList.SelectedItem = entry;
    }

    private async void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not NavEntry entry) return;
        if (!_pages.TryGetValue(entry.Key, out var page))
        {
            page = entry.Create();
            _pages[entry.Key] = page;
        }
        PageHost.Content = page;
        await RefreshCurrentAsync();
    }

    public PageBase? CurrentPage => PageHost.Content as PageBase;

    public async Task RefreshCurrentAsync()
    {
        if (PageHost.Content is not PageBase page || _services.Host.Status.State != HostState.Running) return;
        PageErrorBar.Visibility = Visibility.Collapsed;
        try
        {
            await page.RefreshAsync();
        }
        catch (AdminException ex)
        {
            PageErrorText.Text = ex.Message;
            PageErrorBar.Visibility = Visibility.Visible;
        }
    }

    private async void OnRetryPage(object sender, RoutedEventArgs e) => await RefreshCurrentAsync();

    /// <summary>頁面自己發的請求（不是經過 RefreshCurrentAsync 的）失敗時，用同一條錯誤列顯示；「重試」照樣重新整理這一頁。</summary>
    public void ShowPageError(string message)
    {
        PageErrorText.Text = message;
        PageErrorBar.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------ 服務狀態

    private void UpdateHostStatus()
    {
        var status = _services.Host.Status;
        StatusText.Text = $"服務：{status.Text}";
        StatusDot.Fill = status.State switch
        {
            HostState.Running => status.ServiceState == "running" ? Green : Amber,
            HostState.Starting or HostState.Restarting or HostState.Stopping => Amber,
            HostState.Failed or HostState.AlreadyRunning => Red,
            _ => Gray,
        };
        var running = status.State == HostState.Running;
        StartButton.Visibility = status.State is HostState.Stopped or HostState.Failed or HostState.Restarting
            ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = status.State == HostState.Restarting ? "立刻啟動" : "啟動";
        RestartButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = status.State is HostState.Running or HostState.Starting or HostState.Restarting
            ? Visibility.Visible : Visibility.Collapsed;

        OfflinePanel.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        NavList.IsEnabled = running && _setup is null;
        if (!running) ShowOffline(status);

        var becameRunning = running && _lastState != HostState.Running;
        _lastState = status.State;
        if (running && _setup is not null && status.ServiceState != "setup_required")
        {
            // 資料夾設好了（或設好了但開不起來）：服務設定完會再印一次狀態行。
            OnSetupDone();
            return;
        }
        if (!becameRunning) return;
        if (status.ServiceState == "setup_required")
        {
            ShowSetup();
        }
        else
        {
            _ = RefreshCurrentAsync();
        }
    }

    private void ShowOffline(HostStatus status)
    {
        OfflineTitle.Text = status.State switch
        {
            HostState.Starting => "阿舍雲服務啟動中…",
            HostState.Stopping => "正在停止阿舍雲服務…",
            HostState.Restarting => "阿舍雲服務意外結束，等一下會自動重新啟動",
            HostState.Failed => "阿舍雲服務沒辦法啟動",
            HostState.AlreadyRunning => "另一個阿舍雲服務已經在執行",
            _ => "阿舍雲服務已停止",
        };
        OfflineMessage.Text = status.Message ?? status.State switch
        {
            HostState.Starting => "裝好之後第一次啟動時，防毒軟體會先檢查一遍，可能要等一兩分鐘。",
            HostState.Stopping => "服務正在收尾，最多等 45 秒。",
            HostState.Stopped => "雲端現在不在線上。",
            _ => "",
        };
        OfflineMessage.Visibility = string.IsNullOrEmpty(OfflineMessage.Text) ? Visibility.Collapsed : Visibility.Visible;
        OfflineHint.Text = status.State switch
        {
            HostState.Stopped or HostState.Failed or HostState.Restarting =>
                "雲端不在線上的期間，你的程式會先把檔案存在那台裝置的佇列裡，網頁會顯示「現在不在線上」。",
            HostState.AlreadyRunning =>
                "同一個設定資料夾只能有一個服務。改由阿舍雲管理執行，服務當掉時才會自動重新啟動，阿舍雲管理結束時也會一起停止。",
            _ => "",
        };
        OfflineHint.Visibility = string.IsNullOrEmpty(OfflineHint.Text) ? Visibility.Collapsed : Visibility.Visible;
        OfflineStart.Visibility = status.State is HostState.Stopped or HostState.Failed or HostState.Restarting
            ? Visibility.Visible : Visibility.Collapsed;
        OfflineStart.Content = status.State == HostState.Restarting ? "立刻啟動" : "啟動服務";
        OfflineTakeOver.Visibility = status.State == HostState.AlreadyRunning ? Visibility.Visible : Visibility.Collapsed;
        var showErrors = status.RecentErrors.Count > 0 && status.State is HostState.Failed or HostState.Restarting or HostState.Stopped;
        OfflineErrors.Visibility = showErrors ? Visibility.Visible : Visibility.Collapsed;
        OfflineErrorText.Text = string.Join(Environment.NewLine, status.RecentErrors);
    }

    private void ShowSetup()
    {
        _setup ??= new SetupPage(_services, OnSetupDone);
        NavList.IsEnabled = false;
        PageHost.Content = _setup;
        _ = RefreshCurrentAsync();
    }

    private void OnSetupDone()
    {
        // 設定頁按完與服務印出新狀態，兩邊都會呼叫這裡；只做一次。
        if (_setup is null) return;
        _setup = null;
        NavList.IsEnabled = true;
        NavList.SelectedIndex = -1;
        Navigate("overview");
    }

    private void OnStart(object sender, RoutedEventArgs e) => _services.Host.Start();

    private async void OnRestart(object sender, RoutedEventArgs e) => await _services.Host.RestartAsync();

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (!Ui.Confirm(this, "停止阿舍雲服務？\n\n停止期間雲端不在線上：程式會先排隊，網頁顯示不在線上。按左下角的「啟動」可以再開起來。")) return;
        await _services.Host.StopAsync();
    }

    private async void OnTakeOver(object sender, RoutedEventArgs e)
    {
        var failure = await _services.Host.TakeOverAsync();
        if (failure is not null) Ui.ShowError(this, failure);
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        if (System.IO.Directory.Exists(_services.Home.LogsPath)) Ui.OpenFolder(_services.Home.LogsPath);
        else Ui.ShowInfo(this, $"還沒有紀錄資料夾：{_services.Home.LogsPath}");
    }

    // ------------------------------------------------------------ 關視窗

    /// <summary>App 結束時設成 true；之前按關閉只是縮到右下角。</summary>
    public bool AllowClose { get; set; }

    public event EventHandler? HiddenToTray;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
        }
        base.OnClosing(e);
    }
}
