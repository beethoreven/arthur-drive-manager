using ArthurDriveManager.Core;

namespace ArthurDriveManager.Infrastructure;

/// <summary>各頁共用的東西：看顧服務的元件、管理入口的用戶端、設定資料夾、隨登入啟動。</summary>
public sealed class AppServices
{
    public AppServices(HostServiceManager host, AdminClient admin, HostHome home, Autostart autostart, string version)
    {
        Host = host;
        Admin = admin;
        Home = home;
        Autostart = autostart;
        Version = version;
    }

    public HostServiceManager Host { get; }
    public AdminClient Admin { get; }
    public HostHome Home { get; }
    public Autostart Autostart { get; }
    public string Version { get; }

    /// <summary>切到某一頁（例如總覽的「調整時段」）。由主視窗設定。</summary>
    public Action<string>? Navigate { get; set; }
}

/// <summary>開發用的環境變數：只有 Debug 版讀得到。正式版不能讓環境變數決定要執行哪個程式。</summary>
internal static class DevelopmentOverride
{
    public static string? Get(string name)
    {
#if DEBUG
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
#else
        return null;
#endif
    }
}
