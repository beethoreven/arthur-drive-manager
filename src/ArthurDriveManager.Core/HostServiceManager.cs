using System.Diagnostics;
using System.Security.Cryptography;

namespace ArthurDriveManager.Core;

public enum HostState
{
    Stopped,
    Starting,
    Running,
    /// <summary>服務意外結束，等一下會自動重新啟動。</summary>
    Restarting,
    Stopping,
    /// <summary>同一個設定資料夾已經有另一個服務在跑（例如從命令列開的）。</summary>
    AlreadyRunning,
    /// <summary>啟動不起來，或連續當掉太多次：不再自動重試，等你按「啟動」。</summary>
    Failed,
}

/// <summary>看顧者眼中的服務狀態（某一刻的快照）。</summary>
public sealed record HostStatus(
    HostState State,
    string? ServiceState,
    AdminEndpoint? Endpoint,
    int? Pid,
    string? Message,
    IReadOnlyList<string> RecentErrors,
    DateTimeOffset? RestartAt)
{
    public string Text => State switch
    {
        HostState.Stopped => "已停止",
        HostState.Starting => "啟動中",
        HostState.Running => ServiceState switch
        {
            "setup_required" => "執行中（還沒選雲端資料夾）",
            "problem" => "執行中，但有問題",
            _ => "執行中",
        },
        HostState.Restarting => "重新啟動中",
        HostState.Stopping => "停止中",
        HostState.AlreadyRunning => "另一個服務已經在執行",
        HostState.Failed => "沒辦法啟動",
        _ => State.ToString(),
    };
}

public sealed class HostServiceOptions
{
    /// <summary>
    /// 從啟動到印出管理入口埠號最多等多久。不能用「本機程式應該幾秒就好」來定：
    /// 裝好後第一次啟動，防毒會先掃過打包進來的上百個檔案，實測過同類的打包程式第一次要將近 80 秒，之後不到 2 秒。
    /// </summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(180);

    public int MaxStartupAttempts { get; init; } = 2;

    /// <summary>意外結束後第 n 次重新啟動前等多久；用完還是當掉就停下來（Failed）。</summary>
    public IReadOnlyList<TimeSpan> RestartDelays { get; init; } =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    /// <summary>穩定跑超過這麼久之後才當掉，就從頭算重試次數。</summary>
    public TimeSpan StableRun { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan ShutdownRequestTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>請服務停下來之後等多久才強制結束。服務收尾時最多等維護工作 30 秒（可能正在掃用量），所以要比 30 秒長。</summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(45);

    public TimeSpan KillTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>保留服務最後印的幾行錯誤輸出，啟動失敗時給你看。</summary>
    public int ErrorLines { get; init; } = 40;
}

/// <summary>
/// 啟動並看顧阿舍雲服務：每次啟動產生新的權杖、從服務的輸出讀管理入口的埠號、意外結束就隔一段時間重新啟動、
/// 停止時先請服務自己收尾，等不到才強制結束。
///
/// 所有來自行程的回呼都先確認是不是「目前這一次」啟動的：舊行程的結束通知可能很晚才到，
/// 不比對的話會把新行程已經設好的狀態蓋掉（例如服務重新啟動後，舊行程的結束通知把新行程的埠號清掉）。
/// StatusChanged 可能在任何執行緒上觸發，而且不帶內容：收到後自己讀 Status（拿到的一定是最新的）。
/// </summary>
public sealed class HostServiceManager
{
    private const string AdminPortPrefix = "ARTHUR_DRIVE_ADMIN_PORT=";
    private const string StatePrefix = "ARTHUR_DRIVE_STATE=";

    private readonly IHostLauncher _launcher;
    private readonly HostServiceOptions _options;
    private readonly Func<AdminEndpoint, TimeSpan, Task> _requestShutdown;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string> _newToken;
    private readonly Func<RuntimeFile?> _readRuntime;
    private readonly Func<int, TimeSpan, Task<bool>> _waitForPid;

    private readonly object _gate = new();
    private readonly Queue<string> _errors = new();
    private Run? _run;
    private HostState _state = HostState.Stopped;
    private string? _message;
    private int _generation;
    private int _crashes;
    private int _timeouts;
    private CancellationTokenSource? _pendingRestart;
    private DateTimeOffset? _restartAt;
    private bool _changed;
    private bool _takingOver;

    public HostServiceManager(
        IHostLauncher launcher,
        HostServiceOptions? options = null,
        Func<AdminEndpoint, TimeSpan, Task>? requestShutdown = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<DateTimeOffset>? now = null,
        Func<string>? newToken = null,
        Func<RuntimeFile?>? readRuntime = null,
        Func<int, TimeSpan, Task<bool>>? waitForPid = null)
    {
        _launcher = launcher;
        _options = options ?? new HostServiceOptions();
        _requestShutdown = requestShutdown ?? RequestShutdownAsync;
        _delay = delay ?? Task.Delay;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _newToken = newToken ?? NewToken;
        _readRuntime = readRuntime ?? (() => null);
        _waitForPid = waitForPid ?? WaitForPidAsync;
    }

    public event EventHandler? StatusChanged;

    public HostStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new HostStatus(
                    _state, _run?.ServiceState, EndpointOf(_run), _run?.Pid, _message, _errors.ToArray(), _restartAt);
            }
        }
    }

    /// <summary>管理入口現在的位址；服務沒在執行（或還沒啟動完成）時是 null。每次呼叫管理入口前都重新讀。</summary>
    public AdminEndpoint? Endpoint
    {
        get
        {
            lock (_gate)
            {
                return EndpointOf(_run);
            }
        }
    }

    private static AdminEndpoint? EndpointOf(Run? run) =>
        run is { Ready: true, StopRequested: false, AdminPort: { } port } ? new AdminEndpoint(port, run.Token) : null;

    // ------------------------------------------------------------ 啟動

    /// <summary>
    /// 啟動服務。已經在跑（或正在啟動、正在停止）時什麼都不做；在等自動重新啟動時立刻啟動。
    /// 你按的「啟動」從頭算重試次數。
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_run is not null || _takingOver) return;
            var waiting = _state == HostState.Restarting;
            CancelPendingRestartLocked();
            if (!waiting) _crashes = 0;
            _timeouts = 0;
        }
        Launch();
    }

    private void Launch()
    {
        Run run;
        lock (_gate)
        {
            if (_run is not null) return;
            run = new Run(++_generation, _newToken());
            _run = run;
            _state = HostState.Starting;
            if (_crashes > 0) _message = $"重新啟動中（第 {_crashes} 次）";
            else if (_timeouts == 0) _message = null;
            _errors.Clear();
            _changed = true;
        }
        RaiseIfChanged();

        IHostProcess process;
        try
        {
            process = _launcher.Launch(run.Token, new HostCallbacks(
                line => OnOutput(run, line),
                line => OnError(run, line),
                code => OnExited(run, code)));
        }
        catch (Exception ex)
        {
            run.Exit.TrySetResult(-1);
            lock (_gate)
            {
                if (ReferenceEquals(_run, run))
                {
                    _run = null;
                    _state = run.StopRequested ? HostState.Stopped : HostState.Failed;
                    _message = run.StopRequested ? null
                        : ex is HostNotFoundException ? ex.Message
                        : $"服務啟動失敗：{ex.Message}";
                    _changed = true;
                }
            }
            RaiseIfChanged();
            return;
        }

        bool stopNow;
        lock (_gate)
        {
            run.Process = process;
            run.Pid = SafePid(process);
            stopNow = run.StopRequested;
            _changed = true;
        }
        RaiseIfChanged();
        if (stopNow)
        {
            process.Kill();
            return;
        }
        _ = WatchStartupAsync(run);
    }

    private async Task WatchStartupAsync(Run run)
    {
        try
        {
            await _delay(_options.StartupTimeout, run.StartupTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        IHostProcess? process;
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run) || run.Ready || run.StopRequested) return;
            // 我們自己要結束它的：先換掉 _run，它的結束通知就不會被當成「意外結束」。
            _run = null;
            process = run.Process;
            _timeouts++;
            var seconds = (int)_options.StartupTimeout.TotalSeconds;
            if (_timeouts < _options.MaxStartupAttempts)
            {
                _message = $"服務 {seconds} 秒內沒有啟動完成，重試中（第 {_timeouts + 1} 次）";
            }
            else
            {
                _state = HostState.Failed;
                _message = $"服務 {seconds} 秒內沒有啟動完成，試了 {_timeouts} 次都一樣";
            }
            _changed = true;
        }
        process?.Kill();
        RaiseIfChanged();
        bool again;
        lock (_gate)
        {
            again = _state != HostState.Failed && _run is null && !_takingOver;
        }
        if (again) Launch();
    }

    // ------------------------------------------------------------ 行程的回呼

    private void OnOutput(Run run, string line)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run)) return;
            if (line.StartsWith(AdminPortPrefix, StringComparison.Ordinal))
            {
                if (int.TryParse(line.AsSpan(AdminPortPrefix.Length), out var port) && port > 0) run.AdminPort = port;
            }
            else if (line.StartsWith(StatePrefix, StringComparison.Ordinal))
            {
                run.ServiceState = line[StatePrefix.Length..].Trim();
                if (run.AdminPort is not null && !run.Ready)
                {
                    // 管理入口的埠號一定比狀態先印（服務那邊照這個順序），印出來時已經在聽了。
                    run.Ready = true;
                    run.ReadyAt = _now();
                    run.StartupTimeout.Cancel();
                    _timeouts = 0;
                    if (!run.StopRequested)
                    {
                        _state = HostState.Running;
                        _message = null;
                    }
                }
                _changed = true;
            }
        }
        RaiseIfChanged();
    }

    private void OnError(Run run, string line)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run)) return;
            _errors.Enqueue(line);
            while (_errors.Count > _options.ErrorLines) _errors.Dequeue();
        }
    }

    private void OnExited(Run run, int code)
    {
        run.Exit.TrySetResult(code);
        CancellationTokenSource? restart = null;
        TimeSpan delay = default;
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run)) return;
            _run = null;
            run.StartupTimeout.Cancel();
            _changed = true;
            if (run.StopRequested)
            {
                _state = HostState.Stopped;
                _message = null;
            }
            else if (code == 3)
            {
                _state = HostState.AlreadyRunning;
                _message = "同一個設定資料夾已經有另一個阿舍雲服務在執行（可能是從命令列開的）";
            }
            else if (code == 2)
            {
                _state = HostState.Failed;
                _message = "服務不認得啟動的參數：阿舍雲管理與服務的版本可能不一致，請重新安裝";
            }
            else if (code == 0)
            {
                _state = HostState.Stopped;
                _message = "服務自己停下來了（不是阿舍雲管理要它停的，例如在命令列執行了 stop）";
            }
            else
            {
                if (run.ReadyAt is { } readyAt && _now() - readyAt >= _options.StableRun) _crashes = 0;
                _crashes++;
                var reason = LastErrorLocked();
                if (_crashes > _options.RestartDelays.Count)
                {
                    _state = HostState.Failed;
                    _message = $"服務連續意外結束 {_crashes} 次，不再自動重新啟動" + (reason is null ? "" : $"：{reason}");
                }
                else
                {
                    delay = _options.RestartDelays[_crashes - 1];
                    restart = new CancellationTokenSource();
                    _pendingRestart = restart;
                    _restartAt = _now() + delay;
                    _state = HostState.Restarting;
                    _message = $"服務意外結束（結束代碼 {code}），{delay.TotalSeconds:0} 秒後重新啟動"
                        + (reason is null ? "" : $"：{reason}");
                }
            }
        }
        RaiseIfChanged();
        if (restart is not null) _ = RestartLaterAsync(delay, restart);
    }

    private async Task RestartLaterAsync(TimeSpan delay, CancellationTokenSource restart)
    {
        try
        {
            await _delay(delay, restart.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        lock (_gate)
        {
            if (!ReferenceEquals(_pendingRestart, restart)) return;
            _pendingRestart = null;
            _restartAt = null;
        }
        Launch();
    }

    /// <summary>Python 的錯誤最後一行通常最有用（例如 OSError: ...）；跳過空行。</summary>
    private string? LastErrorLocked() => _errors.LastOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim();

    // ------------------------------------------------------------ 停止

    /// <summary>
    /// 停止服務：先請它自己收尾（管理入口的 shutdown），等不到才強制結束整個行程樹。
    /// 還在啟動中的服務直接結束（沒有東西要收尾）。等自動重新啟動的話，取消那次重新啟動。
    /// </summary>
    public async Task StopAsync(TimeSpan? stopTimeout = null)
    {
        Run? run;
        AdminEndpoint? endpoint;
        lock (_gate)
        {
            CancelPendingRestartLocked();
            run = _run;
            if (run is null)
            {
                if (_state == HostState.Restarting)
                {
                    _state = HostState.Stopped;
                    _message = null;
                    _changed = true;
                }
                endpoint = null;
            }
            else
            {
                endpoint = EndpointOf(run);
                if (!run.StopRequested)
                {
                    run.StopRequested = true;
                    run.StartupTimeout.Cancel();
                    _state = HostState.Stopping;
                    _message = null;
                    _changed = true;
                }
            }
        }
        RaiseIfChanged();
        if (run is null) return;

        var process = run.Process;
        if (process is not null && !process.HasExited)
        {
            var asked = false;
            if (endpoint is not null)
            {
                try
                {
                    await _requestShutdown(endpoint, _options.ShutdownRequestTimeout).ConfigureAwait(false);
                    asked = true;
                }
                catch (Exception)
                {
                    // 管理入口沒回應：下面直接強制結束。
                }
            }
            if (!asked || !await WaitAsync(run.Exit.Task, stopTimeout ?? _options.StopTimeout).ConfigureAwait(false))
            {
                process.Kill();
            }
        }
        // 行程還沒開起來（Launch 正在進行）的話，Launch 開好之後看到 StopRequested 會自己結束它。
        await WaitAsync(run.Exit.Task, _options.KillTimeout).ConfigureAwait(false);

        lock (_gate)
        {
            if (ReferenceEquals(_run, run))
            {
                // 結束通知還沒到（或行程結束不了）：不再看顧它。
                _run = null;
                _state = HostState.Stopped;
                _message = run.Exit.Task.IsCompleted ? null : "服務沒有在時間內結束；阿舍雲管理結束時系統會一併收掉它";
                _changed = true;
            }
        }
        RaiseIfChanged();
    }

    public async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        Start();
    }

    /// <summary>
    /// 請「另一個已經在執行的服務」停下來，改由阿舍雲管理啟動。回傳 null 代表成功（已經開始啟動）；否則是失敗的原因。
    /// 只用 runtime.json 裡的管理入口請它停：不靠行程編號強制結束別人開的程式。
    /// </summary>
    public async Task<string?> TakeOverAsync()
    {
        lock (_gate)
        {
            if (_run is not null || _takingOver) return "阿舍雲管理已經在啟動自己的服務";
            _takingOver = true;
            _message = "正在請另一個服務停下來…";
            _changed = true;
        }
        RaiseIfChanged();
        string? failure = null;
        try
        {
            failure = await AskOtherToStopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        finally
        {
            lock (_gate)
            {
                _takingOver = false;
                if (failure is not null) _message = failure;
                _changed = true;
            }
            RaiseIfChanged();
        }
        if (failure is null) Start();
        return failure;
    }

    private async Task<string?> AskOtherToStopAsync()
    {
        var other = _readRuntime();
        if (other is null)
        {
            return "找不到另一個服務的管理入口（設定資料夾裡沒有 runtime.json）。它可能還在啟動中，或剛結束；稍後按「啟動」再試一次。";
        }
        try
        {
            await _requestShutdown(other.Endpoint, _options.ShutdownRequestTimeout).ConfigureAwait(false);
        }
        catch (AdminException ex)
        {
            return $"另一個服務沒有回應：{ex.Message}";
        }
        if (!await _waitForPid(other.Pid, _options.StopTimeout).ConfigureAwait(false))
        {
            return $"另一個服務（行程 {other.Pid}）沒有在 {(int)_options.StopTimeout.TotalSeconds} 秒內停下來";
        }
        return null;
    }

    // ------------------------------------------------------------ 共用

    private void CancelPendingRestartLocked()
    {
        _pendingRestart?.Cancel();
        _pendingRestart = null;
        _restartAt = null;
    }

    private void RaiseIfChanged()
    {
        bool raise;
        lock (_gate)
        {
            raise = _changed;
            _changed = false;
        }
        if (raise) StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> WaitAsync(Task task, TimeSpan timeout)
    {
        if (task.IsCompleted) return true;
        using var cancel = new CancellationTokenSource();
        var timer = _delay(timeout, cancel.Token);
        var winner = await Task.WhenAny(task, timer).ConfigureAwait(false);
        cancel.Cancel();
        return winner == task;
    }

    private static int? SafePid(IHostProcess process)
    {
        try
        {
            return process.Id;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private static async Task RequestShutdownAsync(AdminEndpoint endpoint, TimeSpan timeout)
    {
        using var client = new AdminClient(() => endpoint);
        await client.ShutdownAsync(timeout).ConfigureAwait(false);
    }

    private static async Task<bool> WaitForPidAsync(int pid, TimeSpan timeout)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return true; // 已經結束了
        }
        using (process)
        {
            using var limit = new CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    private sealed class Run
    {
        public Run(int generation, string token)
        {
            Generation = generation;
            Token = token;
        }

        public int Generation { get; }
        public string Token { get; }
        public IHostProcess? Process { get; set; }
        public int? Pid { get; set; }
        public int? AdminPort { get; set; }
        public string? ServiceState { get; set; }
        public bool Ready { get; set; }
        public DateTimeOffset? ReadyAt { get; set; }
        public bool StopRequested { get; set; }
        public CancellationTokenSource StartupTimeout { get; } = new();
        public TaskCompletionSource<int> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
