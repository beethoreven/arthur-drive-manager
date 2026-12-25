using System.Text.Json;

namespace ArthurDriveManager.Core;

/// <summary>把服務用的代碼（身分、動作、權限、原因）換成畫面上看得懂的中文。認不得的代碼原樣顯示。</summary>
public static class Display
{
    private static readonly Dictionary<string, string> Actions = new()
    {
        ["upload"] = "上傳",
        ["upload_folder"] = "上傳資料夾",
        ["delete"] = "刪除",
        ["mkdir"] = "建資料夾",
        ["rename"] = "改名",
        ["move"] = "移動",
        ["restore"] = "救回",
        ["purge"] = "永久刪除",
        ["empty_trash"] = "清空垃圾桶",
        ["setup"] = "設定雲端資料夾",
        ["restore_backup"] = "從備份還原",
        ["add"] = "新增",
        ["modify"] = "修改",
        ["add_many"] = "新增很多個項目",
        ["delete_many"] = "刪除很多個項目",
        ["explorer_missed"] = "這段期間的改動沒有記到",
        ["first_login"] = "第一次登入",
        ["link_downgraded"] = "升級時連結降成檢視",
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
        ["app_quota"] = "改程式的空間上限",
        ["app_remove"] = "刪除程式",
        ["share_add"] = "分享",
        ["share_role"] = "改分享的權限",
        ["share_remove"] = "收回分享",
        ["share_reapply"] = "重新套用分享",
        ["share_disabled"] = "分享自動停用",
        ["share_followed"] = "分享跟著改名",
        ["share_quota"] = "改分享的空間上限",
        ["share_kept_closed"] = "救回時不恢復分享",
        ["link_add"] = "建立連結",
        ["link_disable"] = "停用連結",
        ["link_expiry"] = "改連結的到期日",
        ["link_permission"] = "改連結的權限",
        ["link_remove"] = "刪除連結",
        ["link_reapply"] = "重新啟用連結",
        ["link_disabled"] = "連結自動停用",
        ["link_followed"] = "連結跟著改名",
        ["link_kept_closed"] = "救回時不恢復連結",
        ["link_open"] = "打開連結",
        ["login"] = "登入網頁",
        ["rejected"] = "被拒絕",
        ["preview"] = "預覽",
        ["download"] = "下載",
        ["download_batch"] = "批次下載",
        ["download_archive"] = "打包下載",
        ["person_disable"] = "停用帳號",
        ["person_enable"] = "啟用帳號",
        ["sessions_revoke"] = "登出所有裝置",
        ["session_revoke"] = "登出一個裝置",
        ["logout_all"] = "自己登出所有裝置",
        ["identity_reset"] = "重設 Google 帳號",
        ["person_name"] = "改人員的名字",
        ["folder_backup"] = "備份雲端資料夾",
        ["backup_settings"] = "改備份設定",
    };

    private static readonly Dictionary<string, string> DetailNames = new()
    {
        ["size"] = "大小",
        ["reason"] = "原因",
        ["email"] = "帳號",
        ["role"] = "權限",
        ["to"] = "移到",
        ["from"] = "原本在",
        ["kind"] = "類型",
        ["state"] = "結果",
        ["app"] = "程式",
        ["root"] = "根資料夾",
        ["until"] = "到",
        ["attempted"] = "想做",
        ["client"] = "用戶端",
        ["count"] = "數量",
        ["last_at"] = "最後一次",
        ["removed"] = "刪掉",
        ["suppressed"] = "同一分鐘內另外略過",
        ["expires_at"] = "到期",
        ["id"] = "編號",
        ["windows"] = "時段",
        ["data_root"] = "雲端資料夾",
        ["origin"] = "來源",
        ["host"] = "Host",
        ["trash_id"] = "垃圾桶編號",
        ["since"] = "從",
        ["approximate"] = "時間是大概的",
        ["source"] = "從哪裡",
        ["items"] = "含裡面的項目",
        ["link"] = "經由連結",
        ["error"] = "錯誤",
        ["quota_bytes"] = "資料夾上限",
        ["access"] = "種類",
        ["backup"] = "備份",
        ["folder"] = "備份位置",
        ["copied"] = "複製",
        ["bytes"] = "複製的大小",
        ["failed"] = "失敗",
        ["enabled"] = "開啟",
        ["interval_hours"] = "週期（小時）",
        ["group_id"] = "分享編號",
        ["sessions"] = "登出的裝置數",
        ["from_role"] = "原本的權限",
        ["name"] = "名字",
        ["entrance"] = "入口",
        ["tailnet_user"] = "Tailscale 帳號",
    };

    private static readonly Dictionary<string, string> Reasons = new()
    {
        ["no_credentials"] = "沒登入",
        ["session_invalid"] = "登入已失效",
        ["link_invalid"] = "連結無效或已停用",
        ["ticket_invalid"] = "下載連結已失效",
        ["account_disabled"] = "帳號已停用",
        ["no_access"] = "沒有權限",
        ["item_not_found"] = "網址找不到項目或沒有權限",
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
        ["login_required"] = "沒登入（不公開的連結）",
        ["not_running"] = "服務沒在跑（關機或服務停了）",
        ["overflow"] = "一次改動太多，監看來不及記",
        ["error"] = "監看出錯",
        ["identity_changed"] = "Google 帳號換了人",
        ["blocked_type"] = "不能上傳的檔案類型",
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

    public static string LinkAccess(string? access) => access == "signed_in" ? "不公開（要登入）" : "公開（不用登入）";

    /// <summary>
    /// name：服務附上的那個人顯示的名字（有信箱的操作者才有）；沒有就顯示信箱。
    /// appOs：這一筆是從阿舍雲端硬碟 App 來的（活動紀錄的 via=app），值是 App 的系統（Android、Windows、macOS）。
    /// </summary>
    public static string Actor(string actor, string? name = null, string? appOs = null)
    {
        var text = ActorBase(actor, name);
        if (appOs is null) return text;
        var app = appOs.Length == 0 ? "App" : $"App・{appOs}";
        return text.EndsWith("（網頁）", StringComparison.Ordinal) ? text[..^4] + $"（{app}）" : text + $"（{app}）";
    }

    private static string ActorBase(string actor, string? name)
    {
        if (actor == "admin") return "阿舍雲管理";
        if (actor == "system") return "系統";
        if (actor == "backup") return "備份";
        if (actor == "anonymous") return "未登入的請求";
        // 能直接動雲端資料夾的只有這台電腦上的你。
        if (actor == "explorer") return "你（在檔案總管）";
        if (actor.StartsWith("web:", StringComparison.Ordinal)) return $"{(string.IsNullOrEmpty(name) ? actor[4..] : name)}（網頁）";
        if (actor.StartsWith("link:", StringComparison.Ordinal))
        {
            // link:<編號> 是公開連結（不用登入）；link:<編號>:<信箱> 是登入後經由不公開連結的人。
            var rest = actor[5..];
            var colon = rest.IndexOf(':');
            var who = string.IsNullOrEmpty(name) ? rest[(colon + 1)..] : name;
            return colon < 0 ? $"連結 #{rest}" : $"{who}（經由連結 #{rest[..colon]}）";
        }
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

    /// <summary>檔案頁的分享狀態：隱私（分享給指定的人）、公開連結、不公開連結各幾個。都沒有就是空的（只有你）。</summary>
    /// <param name="names">分享給的人（顯示的名字）；有的話寫名字，不寫幾筆。</param>
    public static string SharingBadge(int shares, int publicLinks, int signedInLinks = 0, IReadOnlyList<string>? names = null)
    {
        var parts = new List<string>();
        if (publicLinks > 0) parts.Add($"公開 {publicLinks}");
        if (signedInLinks > 0) parts.Add($"不公開 {signedInLinks}");
        if (names is { Count: > 0 }) parts.Add($"分享：{string.Join("、", names)}");
        else if (shares > 0) parts.Add($"分享 {shares}");
        return string.Join("・", parts);
    }

    public static string EventDetail(IReadOnlyDictionary<string, JsonElement>? detail)
    {
        if (detail is null || detail.Count == 0) return "";
        var parts = new List<string>();
        foreach (var (key, value) in detail)
        {
            // 從 App 來的標記已經顯示在「誰」那一欄。
            if (value.ValueKind == JsonValueKind.Null || key is "via" or "app_os") continue;
            var name = DetailNames.TryGetValue(key, out var label) ? label : key;
            parts.Add($"{name}：{DetailValue(key, value)}");
        }
        return string.Join("，", parts);
    }

    private static string DetailValue(string key, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number when key is "size" or "quota_bytes" && value.TryGetInt64(out var size):
                return Formatting.Bytes(size);
            case JsonValueKind.Number when key is "link" or "group_id":
                return $"#{value.GetRawText()}";

            case JsonValueKind.String:
                var text = value.GetString() ?? "";
                return key switch
                {
                    "reason" => Reasons.TryGetValue(text, out var reason) ? reason : text,
                    "role" or "from_role" => Role(text),
                    "entrance" => text == "public" ? "公開入口" : text == "private" ? "私人入口" : text,
                    "state" => States.TryGetValue(text, out var state) ? state : text,
                    "kind" => text == "dir" ? "資料夾" : text == "file" ? "檔案" : text,
                    "attempted" => text switch
                    {
                        "read" => "讀取", "write" => "上傳", "delete" => "刪除", "manage" => "整理", "login" => "登入", _ => text,
                    },
                    "until" or "expires_at" or "since" or "last_at" when DateTimeOffset.TryParse(text, out var moment) => Formatting.LocalTime(moment),
                    "source" => text switch { "recycle" => "Windows 資源回收筒", "trash" => "阿舍雲垃圾桶", _ => text },
                    "access" => LinkAccess(text),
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
