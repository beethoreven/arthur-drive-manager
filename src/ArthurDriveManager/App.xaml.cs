using System.IO;
using System.Reflection;
using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager;

public partial class App : Application
{
    private SingleInstance? _instance;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private AppServices? _services;
    private bool _exiting;
    private bool _toldAboutTray;
    private HostState? _lastState;
    private DateTime _lastErrorNotice = DateTime.MinValue;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WheelForwarding.Register();
        var background = e.Args.Contains(Autostart.BackgroundArgument, StringComparer.OrdinalIgnoreCase);
        var home = new HostHome(DevelopmentOverride.Get("ARTHUR_DRIVE_MANAGER_DEV_HOME") ?? HostHome.DefaultPath());

        if (e.Args.Contains(SingleInstance.ExitArgument, StringComparer.OrdinalIgnoreCase))
        {
            // 安裝檔更新或解除安裝前呼叫：請正在執行的那一個停掉服務、結束，等它真的結束（服務收尾最多約 45 秒）。
            // 結束代碼 0：沒有在執行或已經結束；1：等太久還沒結束（安裝檔會再請 Windows 關掉用到檔案的程式）。
            Shutdown(SingleInstance.RequestExit(home.Path, TimeSpan.FromSeconds(90)) ? 0 : 1);
            return;
        }

        WatchUnhandledErrors(home);
        _instance = SingleInstance.TryAcquire(
            home.Path,
            onShow: () => Dispatcher.BeginInvoke(ShowWindow),
            onExit: () => Dispatcher.BeginInvoke(() => _ = ExitAsync()));
        if (_instance is null)
        {
            // 已經有一個在執行：請它把視窗叫出來（隨登入啟動的那一次例外，什麼都不用做）。
            if (!background) SingleInstance.SignalExisting(home.Path);
            Shutdown();
            return;
        }

        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0";
        var devHostDir = DevelopmentOverride.Get("ARTHUR_DRIVE_HOST_DEV_DIR");
        var launcher = new ProcessHostLauncher(
            () => HostLocator.Resolve(AppContext.BaseDirectory, home.Path, devHostDir, File.Exists),
            // 設定資料夾已經用 --home 明講，不讓這台電腦上可能設著的環境變數混進來。
            new Dictionary<string, string?> { ["ARTHUR_DRIVE_HOST_HOME"] = null });
        var host = new HostServiceManager(launcher, readRuntime: () => RuntimeFile.TryRead(home.RuntimePath));
        var admin = new AdminClient(() => host.Endpoint, version: version);
        _services = new AppServices(host, admin, home, new Autostart(new RegistryRunKey(), Environment.ProcessPath!), version);

        _window = new MainWindow(_services);
        _window.HiddenToTray += OnHiddenToTray;
        _tray = new TrayIcon(ShowWindow, () => _ = ExitAsync());
        host.StatusChanged += (_, _) => Dispatcher.BeginInvoke(OnHostStatusChanged);
        SessionEnding += OnSessionEnding;

        host.Start();
        if (!background) ShowWindow();
#if DEBUG
        var shots = Array.IndexOf(e.Args, "--screenshots");
        if (shots >= 0 && shots + 1 < e.Args.Length)
        {
            _ = Screenshots.RunAsync(_window, _services, e.Args[shots + 1], () => ExitAsync());
        }
#endif
    }

    /// <summary>
    /// 各頁呼叫服務時預期得到的錯誤（服務拒絕、連不上、檔案打不開）都在 Ui.RunAsync 之類的地方接住、說明了；
    /// 這裡接的是沒預期到的：記進 logs\manager.log。畫面執行緒上的錯誤當成「剛才那個動作沒完成」，
    /// 阿舍雲管理繼續執行，雲端（服務）照常在線上，不要因為一個按鈕出錯就把整個雲端停掉。
    /// </summary>
    private void WatchUnhandledErrors(HostHome home)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            var log = CrashLog.Write(home.LogsPath, "畫面執行緒", args.Exception);
            args.Handled = true;
            // 同一個錯誤可能連續發生（例如每次重畫都出錯）：對話框 30 秒內只跳一次，其餘只記紀錄。
            if (DateTime.UtcNow - _lastErrorNotice < TimeSpan.FromSeconds(30)) return;
            _lastErrorNotice = DateTime.UtcNow;
            MessageBox.Show(
                $"阿舍雲管理遇到沒有預期的錯誤，剛才的動作可能沒有完成。雲端照常在線上。\n\n{args.Exception.Message}\n\n詳細內容記在：\n{log}",
                "阿舍雲管理", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write(home.LogsPath, "背景工作", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // 背景執行緒上的錯誤沒辦法接住，阿舍雲管理會結束（服務跟著結束）：至少留下原因。
            if (args.ExceptionObject is Exception ex) CrashLog.Write(home.LogsPath, "背景執行緒（阿舍雲管理因此結束）", ex);
        };
    }

    private void ShowWindow()
    {
        if (_exiting || _window is null) return;
        _window.Reveal();
    }

    private void OnHostStatusChanged()
    {
        if (_services is null || _tray is null || _exiting) return;
        var status = _services.Host.Status;
        _tray.Update(status);
        var previous = _lastState;
        _lastState = status.State;
        if (previous == status.State || _window?.IsVisible == true) return;
        // 視窗沒開的時候，服務出問題要讓你知道（不然縮在右下角看不到）。
        if (status.State == HostState.Failed)
        {
            _tray.Notify("阿舍雲服務沒辦法啟動", status.Message ?? "打開阿舍雲管理看原因", warning: true);
        }
        else if (status.State == HostState.AlreadyRunning)
        {
            _tray.Notify("另一個阿舍雲服務已經在執行", "打開阿舍雲管理，可以改由它來執行", warning: true);
        }
    }

    private void OnHiddenToTray(object? sender, EventArgs e)
    {
        if (_toldAboutTray || _tray is null) return;
        _toldAboutTray = true;
        _tray.Notify("阿舍雲管理還在執行", "雲端照常在線上。要停止雲端，請在右下角的圖示上按右鍵選「結束」。");
    }

    /// <summary>從右下角選「結束」：先請服務收尾（最多約 45 秒），再結束。</summary>
    private async Task ExitAsync()
    {
        if (_exiting || _services is null) return;
        _exiting = true;
        _tray?.SetExiting();
        _window?.Hide();
        await _services.Host.StopAsync();
        Cleanup();
        Shutdown();
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        // 登出或關機：Windows 不會等太久，只給服務幾秒收尾；來不及的話 Job Object 會在阿舍雲管理結束時收掉它。
        if (_services is null) return;
        _exiting = true;
        try
        {
            _services.Host.StopAsync(TimeSpan.FromSeconds(3)).Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }
        Cleanup();
    }

    private void Cleanup()
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
            _window = null;
        }
        _tray?.Dispose();
        _tray = null;
        _services?.Admin.Dispose();
        _instance?.Dispose();
        _instance = null;
    }
}
