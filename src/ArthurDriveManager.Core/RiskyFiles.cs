namespace ArthurDriveManager.Core;

/// <summary>
/// 打開就會執行、或檔案總管會自己去讀的檔案類型（跟服務的 rules.BLOCKED_FOR_OTHERS_EXTENSIONS 同一份清單）。
/// 雲端資料夾裡的檔案可能是別人放的，這幾種在檔案頁按「開啟」時改成在檔案總管裡顯示，不直接打開。
/// </summary>
public static class RiskyFiles
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "url", "lnk", "library-ms", "searchconnector-ms", "scf", "website", "appref-ms", "settingcontent-ms",
        "theme", "themepack", "desktopthemepackfile", "diagcab", "appinstaller", "application",
        "exe", "com", "bat", "cmd", "scr", "pif", "cpl", "msi", "msp", "mst", "msc", "hta", "js", "jse", "vbs",
        "vbe", "wsf", "wsh", "ps1", "psm1", "reg", "inf", "jar", "dll", "sys", "gadget", "xll",
    };

    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "autorun.inf", "folder.htt",
    };

    public static bool IsRisky(string name)
    {
        var fileName = Path.GetFileName(name);
        if (Names.Contains(fileName)) return true;
        var dot = fileName.LastIndexOf('.');
        return dot >= 0 && Extensions.Contains(fileName[(dot + 1)..]);
    }
}
