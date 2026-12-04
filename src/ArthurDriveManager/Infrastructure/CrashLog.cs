using System.IO;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 沒有被任何地方接住的錯誤，記到設定資料夾的 logs\manager.log（跟服務的 host.log 放在一起）。
/// 沒有這個的話，阿舍雲管理遇到沒預期到的錯誤會直接消失，什麼都沒留下，也不知道從哪裡查起。
/// 超過 1 MB 時把舊的改名成 manager.log.old，只留這兩份。
/// </summary>
internal static class CrashLog
{
    public const string FileName = "manager.log";
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();

    /// <summary>記一筆，回傳紀錄檔的位置（給對話框顯示）。寫不進去也不丟錯誤：這裡本來就是在處理錯誤。</summary>
    public static string Write(string logsPath, string where, Exception error)
    {
        var path = Path.Combine(logsPath, FileName);
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(logsPath);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {where}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return path;
    }
}
