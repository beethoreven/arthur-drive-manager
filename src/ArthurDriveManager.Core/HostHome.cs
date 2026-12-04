using System.Text.Json;

namespace ArthurDriveManager.Core;

/// <summary>服務的設定資料夾（設定、資料庫、紀錄、runtime.json）。規則跟服務的 home.py 相同。</summary>
public sealed class HostHome
{
    public HostHome(string path) => Path = System.IO.Path.GetFullPath(path);

    public string Path { get; }

    public string RuntimePath => System.IO.Path.Combine(Path, "runtime.json");

    public string LogsPath => System.IO.Path.Combine(Path, "logs");

    /// <summary>%LocalAppData%\ArthurDrive：跟服務一樣先看 LOCALAPPDATA 環境變數。</summary>
    public static string DefaultPath()
    {
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(local))
        {
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }
        return System.IO.Path.Combine(local, "ArthurDrive");
    }
}

/// <summary>
/// 服務執行中寫的 runtime.json：管理入口的埠號與權杖。
/// 阿舍雲管理自己啟動的服務用不到它（埠號從服務的輸出讀、權杖是自己產生的）；
/// 只有「另一個服務已經在執行」時，用它請那個服務停下來。
/// </summary>
public sealed record RuntimeFile(int Pid, string? State, int AdminPort, int? PrivatePort, int? PublicPort, string Token)
{
    public AdminEndpoint Endpoint => new(AdminPort, Token);

    public override string ToString() => $"pid {Pid}, 127.0.0.1:{AdminPort}";

    public static RuntimeFile? TryRead(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var file = JsonSerializer.Deserialize<RuntimeFile>(stream, AdminClient.Json);
            return file is { AdminPort: > 0, Token.Length: > 0 } ? file : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
