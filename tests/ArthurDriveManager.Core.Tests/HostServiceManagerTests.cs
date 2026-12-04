using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class HostServiceManagerTests
{
    private FakeLauncher _launcher = null!;
    private FakeTime _time = null!;
    private List<AdminEndpoint> _shutdowns = null!;
    private Func<AdminEndpoint, Task> _onShutdown = null!;

    [TestInitialize]
    public void Setup()
    {
        _launcher = new FakeLauncher();
        _time = new FakeTime();
        _shutdowns = new List<AdminEndpoint>();
        // 預設：服務收到停止的要求就結束（結束代碼 0）。
        _onShutdown = _ =>
        {
            _launcher.Last.Exit(0);
            return Task.CompletedTask;
        };
    }

    private HostServiceManager Create(
        Func<RuntimeFile?>? readRuntime = null, Func<int, TimeSpan, Task<bool>>? waitForPid = null)
    {
        return new HostServiceManager(
            _launcher,
            requestShutdown: (endpoint, _) =>
            {
                _shutdowns.Add(endpoint);
                return _onShutdown(endpoint);
            },
            delay: _time.Delay,
            now: () => _time.Now,
            readRuntime: readRuntime,
            waitForPid: waitForPid);
    }

    [TestMethod]
    public void Start_reads_the_admin_port_and_gives_the_service_a_fresh_token()
    {
        var manager = Create();

        // Step 1: 啟動
        manager.Start();
        Assert.AreEqual(HostState.Starting, manager.Status.State, "Not starting after Start().");
        Assert.IsNull(manager.Endpoint, "An endpoint is known before the service reported its port.");

        // Step 2: 服務印出埠號與狀態
        var process = _launcher.Last;
        process.Ready(port: 50123, state: "setup_required");
        var status = manager.Status;
        Assert.AreEqual(HostState.Running, status.State, "Not running after the service reported its state.");
        Assert.AreEqual("setup_required", status.ServiceState);
        Assert.AreEqual(new AdminEndpoint(50123, process.Token), manager.Endpoint, "The endpoint does not use this launch's token.");
        Assert.IsTrue(process.Token.Length >= 32, "The admin token is too short for the service to accept.");
    }

    [TestMethod]
    public void Each_launch_gets_its_own_token()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Exit(1);
        _time.Advance(TimeSpan.FromSeconds(2));

        Wait.Until(() => _launcher.Launched.Count == 2, "The service was not restarted.");
        Assert.AreNotEqual(_launcher.Launched[0].Token, _launcher.Launched[1].Token, "A restart reused the old token.");
    }

    [TestMethod]
    public void A_later_state_line_updates_the_service_state()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Ready(state: "setup_required");
        var changes = 0;
        manager.StatusChanged += (_, _) => changes++;

        // 第一次設定完成後，服務再印一次狀態行
        _launcher.Last.Callbacks.Output("ARTHUR_DRIVE_STATE=running");
        Assert.AreEqual(HostState.Running, manager.Status.State);
        Assert.AreEqual("running", manager.Status.ServiceState, "The newer state line was ignored.");
        Assert.AreEqual(1, changes, "The new service state was not announced.");
    }

    [TestMethod]
    public void Ready_needs_the_port_before_the_state()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Callbacks.Output("ARTHUR_DRIVE_STATE=running");
        Assert.AreEqual(HostState.Starting, manager.Status.State, "Running without knowing the admin port.");
        Assert.IsNull(manager.Endpoint);
    }

    [TestMethod]
    public void A_late_exit_from_a_replaced_process_does_not_touch_the_new_one()
    {
        var manager = Create();
        manager.Start();
        var first = _launcher.Last;
        first.Ready(port: 50001);

        // 第一個行程當掉 → 重新啟動 → 第二個行程已經在跑
        first.Callbacks.Exited(1);
        _time.Advance(TimeSpan.FromSeconds(2));
        Wait.Until(() => _launcher.Launched.Count == 2, "The service was not restarted.");
        var second = _launcher.Last;
        second.Ready(port: 50002);
        Assert.AreEqual(HostState.Running, manager.Status.State);

        // 第一個行程的通知很晚才又到一次（輸出、錯誤、結束都一樣）
        first.Callbacks.Output("ARTHUR_DRIVE_ADMIN_PORT=50001");
        first.Callbacks.Error("Traceback from the old process");
        first.Callbacks.Exited(1);

        Assert.AreEqual(HostState.Running, manager.Status.State, "A late exit from the old process changed the state.");
        Assert.AreEqual(50002, manager.Endpoint?.Port, "A late line from the old process changed the endpoint.");
        Assert.AreEqual(0, manager.Status.RecentErrors.Count, "Errors from the old process were mixed into the new one's.");
    }

    [TestMethod]
    public void Crashes_restart_with_growing_delays_then_stop_trying()
    {
        var manager = Create();
        manager.Start();
        int[] expected = [2, 5, 15, 30, 60];

        for (var crash = 0; crash < expected.Length; crash++)
        {
            _launcher.Last.Callbacks.Error("OSError: something broke");
            _launcher.Last.Exit(1);
            var status = manager.Status;
            Assert.AreEqual(HostState.Restarting, status.State, $"Crash {crash + 1} did not schedule a restart.");
            Assert.AreEqual(_time.Now.AddSeconds(expected[crash]), status.RestartAt, $"Wrong delay after crash {crash + 1}.");
            Assert.IsTrue(status.Message!.Contains("OSError: something broke"), "The restart message does not say why.");

            _time.Advance(TimeSpan.FromSeconds(expected[crash] - 1));
            Assert.AreEqual(crash + 1, _launcher.Launched.Count, $"Restarted before the delay after crash {crash + 1}.");
            _time.Advance(TimeSpan.FromSeconds(1));
            Wait.Until(() => _launcher.Launched.Count == crash + 2, $"Not restarted after the delay after crash {crash + 1}.");
        }

        _launcher.Last.Callbacks.Error("OSError: still broken");
        _launcher.Last.Exit(1);
        var final = manager.Status;
        Assert.AreEqual(HostState.Failed, final.State, "Kept restarting after too many crashes.");
        Assert.IsTrue(final.Message!.Contains("still broken"), "The failure message does not include the last error.");
        Assert.AreEqual(0, _time.Pending, "A restart is still scheduled after giving up.");
    }

    [TestMethod]
    public void A_crash_after_a_stable_run_counts_from_the_start_again()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Exit(1);
        _time.Advance(TimeSpan.FromSeconds(2));
        Wait.Until(() => _launcher.Launched.Count == 2, "Not restarted after the first crash.");
        _launcher.Last.Exit(1);
        Assert.AreEqual(_time.Now.AddSeconds(5), manager.Status.RestartAt, "Precondition: the second crash waits 5 s.");
        _time.Advance(TimeSpan.FromSeconds(5));
        Wait.Until(() => _launcher.Launched.Count == 3, "Not restarted after the second crash.");

        _launcher.Last.Ready();
        _time.Advance(TimeSpan.FromMinutes(10));
        _launcher.Last.Exit(1);

        Assert.AreEqual(_time.Now.AddSeconds(2), manager.Status.RestartAt, "The crash count was not reset by a stable run.");
    }

    [TestMethod]
    public void Pressing_start_while_waiting_restarts_now()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Exit(1);
        Assert.AreEqual(HostState.Restarting, manager.Status.State);

        manager.Start();
        Assert.AreEqual(2, _launcher.Launched.Count, "Start() did not restart right away.");
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.AreEqual(2, _launcher.Launched.Count, "The cancelled restart still launched another process.");
    }

    [TestMethod]
    [DataRow(3, HostState.AlreadyRunning)]
    [DataRow(2, HostState.Failed)]
    [DataRow(0, HostState.Stopped)]
    public void Exit_codes_that_must_not_restart(int code, HostState expected)
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Exit(code);

        var status = manager.Status;
        Assert.AreEqual(expected, status.State);
        Assert.IsFalse(string.IsNullOrEmpty(status.Message), "No explanation for the user.");
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.AreEqual(1, _launcher.Launched.Count, $"Exit code {code} restarted the service.");
    }

    [TestMethod]
    public async Task Stop_asks_the_service_to_shut_down_first()
    {
        var manager = Create();
        manager.Start();
        var process = _launcher.Last;
        process.Ready(port: 50123);

        await manager.StopAsync();

        Assert.AreEqual(1, _shutdowns.Count, "The service was not asked to shut down.");
        Assert.AreEqual(new AdminEndpoint(50123, process.Token), _shutdowns[0]);
        Assert.AreEqual(0, process.Kills, "The service was killed although it shut down by itself.");
        Assert.AreEqual(HostState.Stopped, manager.Status.State);
        Assert.IsNull(manager.Status.Message, "A requested stop left a message as if something went wrong.");
        Assert.IsNull(manager.Endpoint);
    }

    [TestMethod]
    public async Task Stop_kills_when_the_service_does_not_answer()
    {
        var manager = Create();
        _onShutdown = _ => throw new AdminException(null, "timeout", "no answer");
        manager.Start();
        _launcher.Last.Ready();

        await manager.StopAsync();

        Assert.AreEqual(1, _launcher.Last.Kills, "The service was not killed after the shutdown request failed.");
        Assert.AreEqual(HostState.Stopped, manager.Status.State);
    }

    [TestMethod]
    public async Task Stop_kills_when_the_service_takes_too_long()
    {
        var manager = Create();
        _onShutdown = _ => Task.CompletedTask; // 答應了但一直不結束
        manager.Start();
        _launcher.Last.Ready();

        var stopping = manager.StopAsync();
        Assert.AreEqual(HostState.Stopping, manager.Status.State);
        Assert.IsNull(manager.Endpoint, "The endpoint is still handed out while stopping.");
        _time.Advance(TimeSpan.FromSeconds(44));
        Assert.AreEqual(0, _launcher.Last.Kills, "Killed before the stop timeout (the service may wait 30 s for maintenance).");
        _time.Advance(TimeSpan.FromSeconds(1));
        await stopping;

        Assert.AreEqual(1, _launcher.Last.Kills, "Not killed after the stop timeout.");
        Assert.AreEqual(HostState.Stopped, manager.Status.State);
    }

    [TestMethod]
    public async Task Stop_while_starting_kills_without_asking()
    {
        var manager = Create();
        manager.Start();

        await manager.StopAsync();

        Assert.AreEqual(0, _shutdowns.Count, "Asked a service that has no admin port yet.");
        Assert.AreEqual(1, _launcher.Last.Kills);
        Assert.AreEqual(HostState.Stopped, manager.Status.State);
    }

    [TestMethod]
    public async Task Stop_cancels_a_scheduled_restart()
    {
        var manager = Create();
        manager.Start();
        _launcher.Last.Exit(1);

        await manager.StopAsync();
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.AreEqual(HostState.Stopped, manager.Status.State);
        Assert.AreEqual(1, _launcher.Launched.Count, "The service came back after being stopped.");
    }

    [TestMethod]
    public async Task Stop_gives_up_on_a_process_that_will_not_die()
    {
        var manager = Create();
        _onShutdown = _ => Task.CompletedTask;
        manager.Start();
        _launcher.Last.Ready();
        _launcher.Last.ExitOnKill = false;

        var stopping = manager.StopAsync();
        _time.Advance(TimeSpan.FromSeconds(45));
        Wait.Until(() => _launcher.Last.Kills == 1 && _time.Pending == 1, "Not killed after the stop timeout.");
        _time.Advance(TimeSpan.FromSeconds(10));
        await stopping;

        var status = manager.Status;
        Assert.AreEqual(HostState.Stopped, status.State, "StopAsync never finished.");
        Assert.IsNotNull(status.Message, "No word about the process that did not exit.");
        manager.Start();
        Assert.AreEqual(2, _launcher.Launched.Count, "Cannot start again after a stuck stop.");
    }

    [TestMethod]
    public void Startup_timeout_retries_once_then_fails()
    {
        var manager = Create();
        manager.Start();
        var first = _launcher.Last;

        _time.Advance(TimeSpan.FromSeconds(179));
        Assert.AreEqual(0, first.Kills, "Gave up before 180 s (a first launch can take that long while scanned by antivirus).");
        _time.Advance(TimeSpan.FromSeconds(1));
        Wait.Until(() => _launcher.Launched.Count == 2, "No second attempt after the first timeout.");
        Assert.AreEqual(1, first.Kills, "The stuck process was not killed.");
        Assert.AreEqual(HostState.Starting, manager.Status.State);
        Wait.Until(() => _time.Pending == 1, "The second attempt has no startup timeout.");

        _time.Advance(TimeSpan.FromSeconds(180));
        Wait.Until(() => manager.Status.State == HostState.Failed, "Kept retrying after the second timeout.");
        Assert.AreEqual(2, _launcher.Launched.Count);
    }

    [TestMethod]
    public void A_missing_executable_fails_with_its_message()
    {
        var manager = Create();
        _launcher.Throw = new HostNotFoundException("找不到阿舍雲服務的執行檔");

        manager.Start();

        var status = manager.Status;
        Assert.AreEqual(HostState.Failed, status.State);
        Assert.AreEqual("找不到阿舍雲服務的執行檔", status.Message);
    }

    [TestMethod]
    public void Keeps_only_the_last_error_lines()
    {
        var manager = Create();
        manager.Start();
        for (var line = 1; line <= 50; line++) _launcher.Last.Callbacks.Error($"line {line}");

        var errors = manager.Status.RecentErrors;
        Assert.AreEqual(40, errors.Count);
        Assert.AreEqual("line 11", errors[0]);
        Assert.AreEqual("line 50", errors[^1]);
    }

    [TestMethod]
    public void Status_changes_are_announced()
    {
        var manager = Create();
        var seen = new List<HostState>();
        manager.StatusChanged += (_, _) => seen.Add(manager.Status.State);

        manager.Start();
        _launcher.Last.Ready();

        CollectionAssert.Contains(seen, HostState.Starting);
        Assert.AreEqual(HostState.Running, seen[^1]);
    }

    [TestMethod]
    public async Task Take_over_asks_the_other_service_to_stop_then_starts()
    {
        var other = new RuntimeFile(4321, "running", 50999, 57421, 57422, new string('a', 64));
        int? waitedFor = null;
        _onShutdown = _ => Task.CompletedTask;
        var manager = Create(readRuntime: () => other, waitForPid: (pid, _) =>
        {
            waitedFor = pid;
            return Task.FromResult(true);
        });
        manager.Start();
        _launcher.Last.Exit(3);
        Assert.AreEqual(HostState.AlreadyRunning, manager.Status.State);

        var failure = await manager.TakeOverAsync();

        Assert.IsNull(failure, $"Take-over failed: {failure}");
        Assert.AreEqual(other.Endpoint, _shutdowns.Single(), "The other service was not asked through its own admin port.");
        Assert.AreEqual(4321, waitedFor);
        Assert.AreEqual(2, _launcher.Launched.Count, "Our service was not started after the other one stopped.");
    }

    [TestMethod]
    public async Task Take_over_reports_why_it_could_not()
    {
        var manager = Create(readRuntime: () => null);
        manager.Start();
        _launcher.Last.Exit(3);

        var failure = await manager.TakeOverAsync();

        Assert.IsNotNull(failure);
        Assert.AreEqual(HostState.AlreadyRunning, manager.Status.State);
        Assert.AreEqual(failure, manager.Status.Message);
        Assert.AreEqual(1, _launcher.Launched.Count, "Started anyway although the other service is still there.");
    }

    [TestMethod]
    public async Task Take_over_does_not_start_while_the_other_service_is_still_alive()
    {
        var other = new RuntimeFile(4321, "running", 50999, null, null, new string('a', 64));
        _onShutdown = _ => Task.CompletedTask;
        var manager = Create(readRuntime: () => other, waitForPid: (_, _) => Task.FromResult(false));
        manager.Start();
        _launcher.Last.Exit(3);

        var failure = await manager.TakeOverAsync();

        Assert.IsNotNull(failure);
        Assert.IsTrue(failure.Contains("4321"), failure);
        Assert.AreEqual(1, _launcher.Launched.Count);
    }

    [TestMethod]
    public void Endpoint_text_never_shows_the_token()
    {
        var endpoint = new AdminEndpoint(50123, "secret-token-value");
        var status = new HostStatus(HostState.Running, "running", endpoint, 1, null, [], null);

        Assert.IsFalse(endpoint.ToString().Contains("secret"), endpoint.ToString());
        Assert.IsFalse(status.ToString().Contains("secret"), status.ToString());
        Assert.IsFalse(new RuntimeFile(1, null, 50123, null, null, "secret-token-value").ToString().Contains("secret"));
    }
}
