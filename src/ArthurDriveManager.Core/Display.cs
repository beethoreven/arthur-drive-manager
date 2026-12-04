using System.Text.Json;

namespace ArthurDriveManager.Core;

/// <summary>把服務用的代碼（身分、動作、權限、原因）換成畫面上看得懂的中文。認不得的代碼原樣顯示。</summary>
public static class Display
{
    private static readonly Dictionary<string, string> Actions = new()
    {
        ["upload"] = "上傳",
        ["delete"] = "刪除",
        ["mkdir"] = "建資料夾",
        ["rename"] = "改名",
        ["move"] = "移動",
        ["restore"] = "從垃圾桶救回",
        ["purge"] = "永久刪除",
        ["empty_trash"] = "清空垃圾桶",
        ["setup"] = "設定雲端資料夾",
        ["restore"] = "從備份還原",
        ["settings"] = "改設定",
        ["schedule"] = "改清醒時段",
        ["keep_awake"] = "保持清醒",
        ["sleep_now"] = "現在可以睡了",
        ["awake_clear"] = "取消手動的清醒設定",
        ["app_add"] = "新增程式",
        ["app_enable"] = "啟用程式",
        ["app_disable"] = "停用程式",
        ["app_rotate_key"] = "換金鑰",
        ["app_public_on"] = "允許程式從網際網路連",
        ["app_public_off"] = "不允許程式從網際網路連",
        ["app_remove"] = "刪除程式",
        ["share_add"] = "分享",
        ["share_role"] = "改分享的權限",
        ["share_remove"] = "收回分享",
        ["share_reapply"] = "重新套用分享",
        ["share_disabled"] = "分享自動停用",
        ["link_add"] = "建立公開連結",
        ["link_disable"] = "停用公開連結",
        ["link_expiry"] = "改公開連結的到期日",
        ["link_permission"] = "改公開連結的權限",
        ["link_remove"] = "刪除公開連結",
        ["link_reapply"] = "重新啟用公開連結",
        ["link_disabled"] = "公開連結自動停用",
        ["link_open"] = "打開公開連結",
        ["login"] = "登入網頁",
        ["rejected"] = "被拒絕",
        ["preview"] = "預覽",
        ["download"] = "下載",
        ["person_disable"] = "停用帳號",
        ["person_enable"] = "啟用帳號",
        ["sessions_revoke"] = "登出所有裝置",
        ["session_revoke"] = "登出一個裝置",
    };

    private static readonly Dictionary<string, string> DetailNames = new()
    {
        ["size"] = "大小",
        ["reason"] = "原因",
        ["email"] = "帳號",
        ["role"] = "權限",
        ["to"] = "移到",
        ["kind"] = "類型",
        ["state"] = "結果",
        ["app"] = "程式",
        ["root"] = "根資料夾",
        ["until"] = "到",
        ["attempted"] = "想做",
        ["client"] = "用戶端",
        ["count"] = "數量",
        ["removed"] = "刪掉",
        ["suppressed"] = "同一分鐘內另外略過",
        ["expires_at"] = "到期",
        ["id"] = "編號",
        ["windows"] = "時段",
        ["data_root"] = "雲端資料夾",
        ["origin"] = "來源",
        ["host"] = "Host",
        ["trash_id"] = "垃圾桶編號",
    };

    private static readonly Dictionary<string, string> Reasons = new()
    {
        ["no_credentials"] = "沒登入",
        ["session_invalid"] = "登入已失效",
        ["link_invalid"] = "連結無效或已停用",
        ["ticket_invalid"] = "下載連結已失效",
        ["account_disabled"] = "帳號已停用",
        ["no_access"] = "沒有權限",
        ["forbidden"] = "不允許",
        ["bad_request"] = "請求不對",
        ["bad_credential"] = "Google 的登入憑證無效",
        ["origin"] = "沒登記的網頁來源",
        ["admin_token"] = "管理入口的權杖不對",
        ["admin_host"] = "管理入口的 Host 不對",
        ["admin_browser"] = "瀏覽器裡的網頁打管理入口",
        ["missing"] = "項目不見了",
        ["replaced"] = "換成了另一個項目",
        ["deleted"] = "經過阿舍雲刪除",
    };

    private static readonly Dictionary<string, string> States = new()
    {
        ["created"] = "新檔案",
        ["replaced"] = "蓋掉舊版本",
        ["unchanged"] = "內容相同",
    };

    /// <summary>認得的動作代碼與中文名稱（紀錄頁的篩選用）。</summary>
    public static IReadOnlyDictionary<string, string> KnownActions => Actions;

    public static string Role(string? role) => role switch
    {
        "viewer" => "檢視",
        "editor" => "編輯",
        "owner" => "擁有者",
        _ => role ?? "",
    };

    public static string Actor(string actor)
    {
        if (actor == "admin") return "阿舍雲管理";
        if (actor == "system") return "系統";
        if (actor == "anonymous") return "未登入的請求";
        if (actor.StartsWith("web:", StringComparison.Ordinal)) return $"{actor[4..]}（網頁）";
        if (actor.StartsWith("link:", StringComparison.Ordinal)) return $"公開連結 #{actor[5..]}";
        if (actor.StartsWith("app:", StringComparison.Ordinal)) return $"程式 {actor[4..]}";
        return actor;
    }

    public static string EventAction(string action) => Actions.TryGetValue(action, out var text) ? text : action;

    public static string AwakeReason(string reason) => reason switch
    {
        "window" => "在清醒時段內",
        "manual" => "保持清醒",
        // 服務在傳完之後還會再撐一分鐘（下一個檔案常常緊接著來），所以不只說「傳輸中」。
        "transfer" => "有傳輸在進行或剛傳完",
        _ => reason,
    };

    public static string SharingBadge(int shares, int links)
    {
        var parts = new List<string>();
        if (shares > 0) parts.Add($"分享 {shares}");
        if (links > 0) parts.Add($"連結 {links}");
        return string.Join("・", parts);
    }

    public static string EventDetail(IReadOnlyDictionary<string, JsonElement>? detail)
    {
        if (detail is null || detail.Count == 0) return "";
        var parts = new List<string>();
        foreach (var (key, value) in detail)
        {
            if (value.ValueKind == JsonValueKind.Null) continue;
            var name = DetailNames.TryGetValue(key, out var label) ? label : key;
            parts.Add($"{name}：{DetailValue(key, value)}");
        }
        return string.Join("，", parts);
    }

    private static string DetailValue(string key, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number when key is "size" && value.TryGetInt64(out var size):
                return Formatting.Bytes(size);
            case JsonValueKind.String:
                var text = value.GetString() ?? "";
                return key switch
                {
                    "reason" => Reasons.TryGetValue(text, out var reason) ? reason : text,
                    "role" => Role(text),
                    "state" => States.TryGetValue(text, out var state) ? state : text,
                    "kind" => text == "dir" ? "資料夾" : text == "file" ? "檔案" : text,
                    "attempted" => text switch
                    {
                        "read" => "讀取", "write" => "上傳", "delete" => "刪除", "manage" => "整理", "login" => "登入", _ => text,
                    },
                    "until" or "expires_at" when DateTimeOffset.TryParse(text, out var moment) => Formatting.LocalTime(moment),
                    "client" => Client(text),
                    _ => text,
                };
            case JsonValueKind.True:
                return "是";
            case JsonValueKind.False:
                return "否";
            case JsonValueKind.Array:
                return string.Join("、", value.EnumerateArray().Select(item => DetailValue(key, item)));
            default:
                return value.GetRawText();
        }
    }

    /// <summary>瀏覽器的 User-Agent → 「Chrome（Android）」這種簡短的寫法。</summary>
    public static string Client(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return "不明";
        var ua = userAgent;
        var browser = ua.Contains("Edg/") ? "Edge"
            : ua.Contains("OPR/") ? "Opera"
            : ua.Contains("Firefox/") ? "Firefox"
            : ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome"
            : ua.Contains("Safari/") ? "Safari"
            : null;
        var os = ua.Contains("Android") ? "Android"
            : ua.Contains("iPhone") ? "iPhone"
            : ua.Contains("iPad") ? "iPad"
            : ua.Contains("Windows") ? "Windows"
            : ua.Contains("Mac OS X") ? "Mac"
            : ua.Contains("Linux") ? "Linux"
            : null;
        if (browser is null) return ua.Length > 40 ? ua[..40] + "…" : ua;
        return os is null ? browser : $"{browser}（{os}）";
    }
}
