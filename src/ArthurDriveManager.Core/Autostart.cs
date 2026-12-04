using Microsoft.Win32;

namespace ArthurDriveManager.Core;

/// <summary>登入 Windows 時自動執行的清單（目前使用者的 Run 機碼）。抽成介面是為了測試不碰真的登錄。</summary>
public interface IRunKey
{
    string? Get(string name);
    void Set(string name, string value);
    void Delete(string name);
}

public sealed class RegistryRunKey : IRunKey
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? Get(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(name) as string;
    }

    public void Set(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>
/// 隨 Windows 登入啟動阿舍雲管理（縮在右下角，不開視窗）。
/// 用目前使用者的 Run 機碼，不用工作排程器、不裝成系統服務：不需要系統管理員，安裝檔寫的也是同一個值。
/// </summary>
public sealed class Autostart
{
    public const string ValueName = "ArthurDriveManager";
    public const string BackgroundArgument = "--background";

    private readonly IRunKey _key;
    private readonly string _executable;

    public Autostart(IRunKey key, string executable)
    {
        _key = key;
        _executable = Path.GetFullPath(executable);
    }

    /// <summary>寫進 Run 機碼的命令；安裝檔（installer.iss）寫的格式要跟這個一樣。</summary>
    public string Command => $"\"{_executable}\" {BackgroundArgument}";

    /// <summary>登入時會啟動的是不是這一份阿舍雲管理。</summary>
    public bool IsEnabled => ExecutableOf(_key.Get(ValueName)) is { } path && SamePath(path, _executable);

    /// <summary>登入時會啟動另一個位置的阿舍雲管理（例如開發中的版本與裝好的版本）時，那個位置。</summary>
    public string? OtherLocation =>
        ExecutableOf(_key.Get(ValueName)) is { } path && !SamePath(path, _executable) ? path : null;

    public void SetEnabled(bool enabled)
    {
        if (enabled) _key.Set(ValueName, Command);
        else _key.Delete(ValueName);
    }

    /// <summary>命令的第一段（執行檔）：有引號就取引號裡的，沒有就取第一個空白之前的。</summary>
    internal static string? ExecutableOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = command.Trim();
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }
        var space = text.IndexOf(' ');
        return space < 0 ? text : text[..space];
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
