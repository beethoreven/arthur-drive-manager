using System.Security.Cryptography;
using System.Text;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 同一個設定資料夾只開一個阿舍雲管理。第二次打開時（例如從開始功能表又點一次）通知已經在執行的那一個把視窗叫出來，自己結束。
/// 安裝檔更新或解除安裝前用 --exit 請已經在執行的那一個收尾結束（檔案才換得掉、刪得掉）。
/// 名稱裡帶著設定資料夾的雜湊：開發用的設定資料夾跟正式的互不干擾。
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>請正在執行的阿舍雲管理結束；安裝檔（installer.iss）用的是同一個參數。</summary>
    public const string ExitArgument = "--exit";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private readonly EventWaitHandle _exit;
    private readonly RegisteredWaitHandle _showWait;
    private readonly RegisteredWaitHandle _exitWait;

    private SingleInstance(Mutex mutex, EventWaitHandle show, EventWaitHandle exit, RegisteredWaitHandle showWait, RegisteredWaitHandle exitWait)
    {
        _mutex = mutex;
        _show = show;
        _exit = exit;
        _showWait = showWait;
        _exitWait = exitWait;
    }

    /// <summary>拿到就是第一個；已經有一個在執行時回傳 null。onShow、onExit 在背景執行緒上被呼叫。</summary>
    public static SingleInstance? TryAcquire(string key, Action onShow, Action onExit)
    {
        var name = NameFor(key);
        var mutex = new Mutex(initiallyOwned: true, $@"Local\{name}", out var created);
        if (!created)
        {
            mutex.Dispose();
            return null;
        }
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}-show");
        var exit = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}-exit");
        var showWait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => onShow(), null, Timeout.Infinite, executeOnlyOnce: false);
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: true);
        return new SingleInstance(mutex, show, exit, showWait, exitWait);
    }

    /// <summary>
    /// 請已經在執行的阿舍雲管理收尾結束（它會先停掉服務），等到它真的結束。
    /// 回傳 true：沒有在執行，或已經結束了；false：等了 timeout 還沒結束。
    /// </summary>
    public static bool RequestExit(string key, TimeSpan timeout)
    {
        var name = NameFor(key);
        Mutex mutex;
        try
        {
            mutex = Mutex.OpenExisting($@"Local\{name}");
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return true;
        }
        using (mutex)
        {
            try
            {
                using var exit = EventWaitHandle.OpenExisting($@"Local\{name}-exit");
                exit.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // 剛好正在結束
            }
            try
            {
                // 拿得到這個 mutex，就表示原本那一個已經放掉它（結束了）。
                if (!mutex.WaitOne(timeout)) return false;
                mutex.ReleaseMutex();
                return true;
            }
            catch (AbandonedMutexException)
            {
                // 結束時沒有放掉（行程結束時由系統收掉）：一樣是已經結束了
                return true;
            }
        }
    }

    public static void SignalExisting(string key)
    {
        try
        {
            using var show = EventWaitHandle.OpenExisting($@"Local\{NameFor(key)}-show");
            show.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // 另一個剛好正在結束
        }
    }

    /// <summary>安裝檔（installer.iss 的 ManagerRunning）用同一個算法看有沒有在執行，改這裡要一起改。</summary>
    private static string NameFor(string key) =>
        "ArthurDriveManager-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())))[..16];

    public void Dispose()
    {
        _showWait.Unregister(null);
        _exitWait.Unregister(null);
        _show.Dispose();
        _exit.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 不是在建立它的執行緒上結束：行程結束時系統會收掉
        }
        _mutex.Dispose();
    }
}
