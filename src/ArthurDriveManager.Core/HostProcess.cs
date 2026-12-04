using System.Diagnostics;
using System.Text;

namespace ArthurDriveManager.Core;

/// <summary>要怎麼啟動服務：執行檔、參數（一個一個給，不自己拼引號）、工作資料夾。</summary>
public sealed record HostCommand(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory);

public sealed class HostNotFoundException : Exception
{
    public HostNotFoundException(string message) : base(message) { }
}

public static class HostLocator
{
    /// <summary>安裝資料夾裡，打包好的服務放在這裡（安裝檔照這個位置放）。</summary>
    public static readonly string BundledRelativePath = Path.Combine("host", "arthur-drive-host.exe");

    /// <summary>
    /// 找服務的執行檔。設定資料夾一律用 --home 明講：阿舍雲管理讀 runtime.json 的位置跟服務寫的位置才一定相同，
    /// 不受這台電腦上有沒有設 ARTHUR_DRIVE_HOST_HOME 影響。
    /// devHostDirectory 是開發用的（服務的原始碼資料夾，用它的 .venv 執行），只有 Debug 版會給。
    /// </summary>
    public static HostCommand Resolve(string baseDirectory, string home, string? devHostDirectory, Func<string, bool> fileExists)
    {
        string[] serve = ["--home", home, "serve"];
        var bundled = Path.Combine(baseDirectory, BundledRelativePath);
        if (fileExists(bundled))
        {
            return new HostCommand(bundled, serve, Path.GetDirectoryName(bundled)!);
        }
        if (devHostDirectory is not null)
        {
            var python = Path.Combine(devHostDirectory, ".venv", "Scripts", "python.exe");
            if (!fileExists(python))
            {
                throw new HostNotFoundException($"開發用的服務資料夾裡沒有 Python 虛擬環境：{python}");
            }
            return new HostCommand(python, ["-X", "utf8", "-m", "arthur_drive_host", .. serve], devHostDirectory);
        }
        throw new HostNotFoundException(
            $"找不到阿舍雲服務的執行檔（{bundled}）。請重新執行阿舍雲管理的安裝檔。");
    }
}

/// <summary>服務行程回報給看顧者的三件事。可能在任何執行緒上被呼叫。</summary>
public sealed record HostCallbacks(Action<string> Output, Action<string> Error, Action<int> Exited);

public interface IHostProcess
{
    int Id { get; }
    bool HasExited { get; }
    void Kill();
}

public interface IHostLauncher
{
    /// <summary>啟動服務。token 用環境變數交給服務（不放在命令列：命令列別的程式看得到）。</summary>
    IHostProcess Launch(string token, HostCallbacks callbacks);
}

/// <summary>真的開一個行程。</summary>
public sealed class ProcessHostLauncher : IHostLauncher
{
    private readonly Func<HostCommand> _command;
    private readonly IReadOnlyDictionary<string, string?> _environment;

    /// <param name="command">每次啟動時才找一次執行檔（安裝或更新後位置可能不同）。</param>
    /// <param name="environment">額外給服務的環境變數；值是 null 代表從繼承來的環境裡拿掉。</param>
    public ProcessHostLauncher(Func<HostCommand> command, IReadOnlyDictionary<string, string?>? environment = null)
    {
        _command = command;
        _environment = environment ?? new Dictionary<string, string?>();
    }

    public IHostProcess Launch(string token, HostCallbacks callbacks)
    {
        var command = _command();
        var info = new ProcessStartInfo
        {
            FileName = command.FileName,
            WorkingDirectory = command.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // 服務的輸出一律是 UTF-8（打包時開了 UTF-8 模式，開發時用 -X utf8），不照系統的字碼頁讀。
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in command.Arguments)
        {
            info.ArgumentList.Add(argument);
        }
        foreach (var (name, value) in _environment)
        {
            if (value is null) info.Environment.Remove(name);
            else info.Environment[name] = value;
        }
        info.Environment["ARTHUR_DRIVE_ADMIN_TOKEN"] = token;

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null) callbacks.Output(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) callbacks.Error(e.Data);
        };
        process.Exited += (_, _) =>
        {
            // Exited 可能比最後幾行輸出先到；不帶參數的 WaitForExit 會等兩個輸出都讀完，
            // 看顧者收到「結束了」的時候，服務最後印的錯誤訊息一定已經進來了。
            try
            {
                process.WaitForExit();
            }
            catch (InvalidOperationException)
            {
            }
            int code;
            try
            {
                code = process.ExitCode;
            }
            catch (InvalidOperationException)
            {
                code = -1;
            }
            callbacks.Exited(code);
        };

        process.Start();
        ProcessJobObject.Assign(process);
        // 標準輸入接一條管線但不寫東西：服務不讀它，只是不讓它接到阿舍雲管理自己的主控台。
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new RunningProcess(process);
    }

    private sealed class RunningProcess : IHostProcess
    {
        private readonly Process _process;

        public RunningProcess(Process process) => _process = process;

        public int Id => _process.Id;

        public bool HasExited
        {
            get
            {
                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public void Kill()
        {
            try
            {
                if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // 已經結束了
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // 正在結束中，或系統拒絕；Job Object 在阿舍雲管理結束時仍會收掉它
            }
        }
    }
}
