using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

/// <summary>假的時鐘與計時：時間只在測試呼叫 Advance 時前進，到期的等待在 Advance 裡直接完成。</summary>
internal sealed class FakeTime
{
    private readonly List<Timer> _timers = new();

    public DateTimeOffset Now { get; private set; } = new(2026, 12, 4, 1, 0, 0, TimeSpan.Zero);

    public int Pending
    {
        get
        {
            lock (_timers)
            {
                return _timers.Count(timer => !timer.Done.Task.IsCompleted);
            }
        }
    }

    public Task Delay(TimeSpan duration, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled(ct);
        var timer = new Timer(Now + duration);
        lock (_timers)
        {
            _timers.Add(timer);
        }
        ct.Register(() => timer.Done.TrySetCanceled(ct));
        return timer.Done.Task;
    }

    public void Advance(TimeSpan by)
    {
        List<Timer> due;
        lock (_timers)
        {
            Now += by;
            due = _timers.Where(timer => timer.Due <= Now).ToList();
            _timers.RemoveAll(timer => timer.Due <= Now);
        }
        foreach (var timer in due) timer.Done.TrySetResult();
    }

    private sealed class Timer
    {
        public Timer(DateTimeOffset due) => Due = due;

        public DateTimeOffset Due { get; }

        // 不設 RunContinuationsAsynchronously：等待的人在 Advance 裡就接著跑完，測試不用另外等。
        public TaskCompletionSource Done { get; } = new();
    }
}

internal sealed class FakeProcess : IHostProcess
{
    public FakeProcess(int id, string token, HostCallbacks callbacks)
    {
        Id = id;
        Token = token;
        Callbacks = callbacks;
    }

    public int Id { get; }
    public string Token { get; }
    public HostCallbacks Callbacks { get; }
    public bool HasExited { get; private set; }
    public int Kills { get; private set; }

    /// <summary>false：Kill 之後行程還是不結束（模擬卡住）。</summary>
    public bool ExitOnKill { get; set; } = true;

    public void Kill()
    {
        Kills++;
        if (ExitOnKill) Exit(-1);
    }

    public void Ready(int port = 50123, string state = "running")
    {
        Callbacks.Output($"ARTHUR_DRIVE_ADMIN_PORT={port}");
        Callbacks.Output($"ARTHUR_DRIVE_STATE={state}");
    }

    public void Exit(int code)
    {
        if (HasExited) return;
        HasExited = true;
        Callbacks.Exited(code);
    }
}

internal sealed class FakeLauncher : IHostLauncher
{
    private readonly List<FakeProcess> _launched = new();

    public Exception? Throw { get; set; }

    public IReadOnlyList<FakeProcess> Launched
    {
        get
        {
            lock (_launched)
            {
                return _launched.ToList();
            }
        }
    }

    public FakeProcess Last => Launched[^1];

    public IHostProcess Launch(string token, HostCallbacks callbacks)
    {
        if (Throw is not null) throw Throw;
        lock (_launched)
        {
            var process = new FakeProcess(1000 + _launched.Count, token, callbacks);
            _launched.Add(process);
            return process;
        }
    }
}

internal static class Wait
{
    /// <summary>非同步的接續可能在別的執行緒上跑完；最多等兩秒。</summary>
    public static void Until(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail(message);
            Thread.Sleep(5);
        }
    }
}
