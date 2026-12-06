using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArthurDriveManager.Core;

/// <summary>
/// 畫面上輸入框的整理。只做「寫法」的整理（去空白、換掉全形符號、拆成清單），
/// 值合不合規則（時段、範圍、電子郵件）一律交給服務判斷：規則只寫在服務那一個地方。
/// </summary>
public static partial class Inputs
{
    /// <summary>清醒時段的輸入框 → 送給服務的清單。一行一段，也可以用逗號或頓號隔開；「–」「～」都當成「-」。</summary>
    public static List<string> ScheduleWindows(string text)
    {
        var windows = new List<string>();
        foreach (var part in Separators().Split(text))
        {
            var window = part.Trim()
                .Replace('–', '-').Replace('—', '-').Replace('～', '-').Replace('~', '-').Replace('－', '-')
                .Replace('：', ':').Replace(" ", "");
            if (window.Length > 0) windows.Add(window);
        }
        return windows;
    }

    public static string ScheduleText(IEnumerable<TimeWindow> windows) =>
        string.Join(Environment.NewLine, windows.Select(window => $"{window.Start}-{window.End}"));

    /// <summary>網頁來源的輸入框 → 清單（一行一個，或用逗號、空白隔開）。</summary>
    public static List<string> Lines(string text) =>
        Words().Split(text).Where(item => item.Length > 0).Distinct().ToList();

    /// <summary>服務回傳的設定值 → 輸入框裡的文字（沒設＝空白、清單＝一行一個、開關＝true／false）。</summary>
    public static string TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Array => string.Join(Environment.NewLine, value.EnumerateArray().Select(TextOf)),
        _ => "",
    };

    /// <summary>
    /// 數字的輸入框 → 整數。全形數字、中間的空白、千分位的逗號都可以；不是整數回傳 null。
    /// 範圍不在這裡檢查（由服務檢查）。
    /// </summary>
    public static int? Integer(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is >= '０' and <= '９') builder.Append((char)('0' + (ch - '０')));
            else if (ch is '－' or '−') builder.Append('-');
            else if (!char.IsWhiteSpace(ch) && ch is not (',' or '，')) builder.Append(ch);
        }
        return int.TryParse(builder.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    /// <summary>
    /// 紀錄頁「誰」的輸入框 → 服務的身分代碼（服務要完全相符）。
    /// 有 @ 的是網頁帳號、#5 是連結 5、其他當成程式名稱；也認得畫面上顯示的「阿舍雲管理」「系統」「未登入」。
    /// </summary>
    public static string? EventActor(string text)
    {
        var value = text.Trim();
        if (value.Length == 0) return null;
        if (value is "阿舍雲管理" or "admin") return "admin";
        if (value is "系統" or "system") return "system";
        if (value is "備份" or "backup") return "backup";
        if (value is "未登入" or "未登入的請求" or "anonymous") return "anonymous";
        if (value is "檔案總管" or "在檔案總管" or "explorer") return "explorer";
        if (value is "從外面來的" or "外面" or "outside") return "outside";
        if (value.StartsWith("app:", StringComparison.Ordinal) || value.StartsWith("web:", StringComparison.Ordinal)
            || value.StartsWith("link:", StringComparison.Ordinal)) return value;
        if (value.Contains('@')) return "web:" + value.ToLowerInvariant();
        if (value.StartsWith('#') && value.Length > 1) return "link:" + value[1..];
        return "app:" + value;
    }

    /// <summary>雲端資料夾裡的位置：統一用「/」、去掉頭尾的斜線。</summary>
    public static string CloudPath(string text) =>
        string.Join("/", text.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static string JoinPath(string folder, string name) =>
        folder.Length == 0 ? name : $"{folder}/{name}";

    public static string ParentPath(string path)
    {
        var index = path.LastIndexOf('/');
        return index < 0 ? "" : path[..index];
    }

    public static string NameOf(string path)
    {
        var index = path.LastIndexOf('/');
        return index < 0 ? path : path[(index + 1)..];
    }

    /// <summary>救回時原本的位置被占了，建議的新位置：「報告.pdf」→「報告 (救回).pdf」；資料夾直接加在名稱後面。</summary>
    public static string RestoreName(string originalPath, bool isDir)
    {
        var folder = ParentPath(originalPath);
        var name = NameOf(originalPath);
        var extension = isDir ? "" : Path.GetExtension(name);
        // 「.gitignore」這種只有副檔名的，當成沒有副檔名。
        if (extension.Length == name.Length) extension = "";
        return JoinPath(folder, $"{name[..^extension.Length]} (救回){extension}");
    }

    [GeneratedRegex(@"[\r\n,，、;；]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"[\s,，、;；]+")]
    private static partial Regex Words();
}
