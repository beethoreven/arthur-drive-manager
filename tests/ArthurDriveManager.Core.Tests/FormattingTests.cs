using System.Text.RegularExpressions;
using System.Text.Json;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class FormattingTests
{
    // 這些期望值是用服務的 rules.format_bytes 算出來的：兩邊顯示的大小要逐字相同。
    [TestMethod]
    [DataRow(0L, "0 bytes")]
    [DataRow(1L, "1 bytes")]
    [DataRow(1023L, "1023 bytes")]
    [DataRow(1024L, "1.0 KB")]
    [DataRow(1280L, "1.2 KB")]
    [DataRow(1331L, "1.3 KB")]
    [DataRow(1536L, "1.5 KB")]
    [DataRow(10239L, "10.0 KB")]
    [DataRow(102348L, "99.9 KB")]
    [DataRow(102400L, "100 KB")]
    [DataRow(1048063L, "1023 KB")]
    [DataRow(1048575L, "1024 KB")]
    [DataRow(1048576L, "1.0 MB")]
    [DataRow(1310720L, "1.2 MB")]
    [DataRow(104805171L, "99.9 MB")]
    [DataRow(5368709120L, "5.0 GB")]
    [DataRow(107374182400L, "100 GB")]
    [DataRow(536870912000L, "500 GB")]
    [DataRow(1099511627776L, "1.0 TB")]
    [DataRow(1649267441664L, "1.5 TB")]
    [DataRow(1125899906842624L, "1024 TB")]
    public void Bytes_match_the_service(long count, string expected)
    {
        Assert.AreEqual(expected, Formatting.Bytes(count));
    }

    [TestMethod]
    public void Local_time_names_nearby_days()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var now = new DateTime(2026, 12, 4, 10, 0, 0);

        Assert.AreEqual("今天 09:30", Formatting.LocalTime(At("2026-12-04T01:30:00Z"), "", now, zone));
        Assert.AreEqual("昨天 23:59", Formatting.LocalTime(At("2026-12-03T15:59:00Z"), "", now, zone));
        Assert.AreEqual("明天 00:00", Formatting.LocalTime(At("2026-12-04T16:00:00Z"), "", now, zone));
        Assert.AreEqual("11/20 08:05", Formatting.LocalTime(At("2026-11-20T00:05:00Z"), "", now, zone));
        Assert.AreEqual("2025/12/31 08:00", Formatting.LocalTime(At("2025-12-31T00:00:00Z"), "", now, zone));
        Assert.AreEqual("還沒登入過", Formatting.LocalTime(null, "還沒登入過", now, zone));
    }

    private static DateTimeOffset At(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);
}

[TestClass]
public sealed class DisplayTests
{
    [TestMethod]
    [DataRow("admin", "阿舍雲管理")]
    [DataRow("system", "系統")]
    [DataRow("anonymous", "未登入的請求")]
    [DataRow("web:friend@gmail.com", "friend@gmail.com（網頁）")]
    [DataRow("link:12", "連結 #12")]
    [DataRow("link:12:visitor@gmail.com", "visitor@gmail.com（經由連結 #12）")]
    [DataRow("explorer", "你（在檔案總管）")]
    [DataRow("app:diary", "程式 diary")]
    [DataRow("something-new", "something-new")]
    public void Actors(string actor, string expected)
    {
        Assert.AreEqual(expected, Display.Actor(actor));
    }

    [TestMethod]
    [DataRow("web:friend@gmail.com", "Android", "friend@gmail.com（App・Android）")]
    [DataRow("web:friend@gmail.com", "", "friend@gmail.com（App）")]
    [DataRow("link:12:visitor@gmail.com", "macOS", "visitor@gmail.com（經由連結 #12）（App・macOS）")]
    public void Actors_from_the_app(string actor, string appOs, string expected)
    {
        Assert.AreEqual(expected, Display.Actor(actor, null, appOs));
    }

    [TestMethod]
    public void App_marker_is_read_from_the_event_detail_and_hidden_from_the_detail_text()
    {
        var detail = new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["via"] = System.Text.Json.JsonDocument.Parse("\"app\"").RootElement,
            ["app_os"] = System.Text.Json.JsonDocument.Parse("\"Windows\"").RootElement,
        };
        var item = new EventItem(1, DateTimeOffset.UnixEpoch, "web:a@b.c", "login", null, detail, "阿明");
        Assert.AreEqual("阿明（App・Windows）", item.ActorText);
        Assert.AreEqual("", item.DetailText);
        Assert.IsNull(new EventItem(2, DateTimeOffset.UnixEpoch, "web:a@b.c", "login", null, null).AppOs);
    }

    [TestMethod]
    public void Every_event_the_service_writes_has_a_name()
    {
        string[] actions =
        [
            "upload", "delete", "mkdir", "rename", "move", "restore", "purge", "empty_trash",
            "share_add", "share_role", "share_remove", "share_reapply", "share_disabled",
            "link_add", "link_disable", "link_expiry", "link_remove", "link_reapply", "link_disabled", "link_open",
            "setup", "settings", "schedule", "keep_awake", "sleep_now", "awake_clear",
            "app_add", "app_enable", "app_disable", "app_rotate_key", "app_remove",
            "person_disable", "person_enable", "sessions_revoke", "session_revoke",
            "login", "rejected", "preview", "download",
            "restore_backup", "add", "modify", "add_many", "delete_many", "explorer_missed", "first_login",
            "link_downgraded", "link_permission", "identity_reset",
            "app_public_on", "app_public_off", "person_name", "folder_backup", "backup_settings",
            "upload_folder", "download_batch", "download_archive", "share_quota", "logout_all",
            "share_kept_closed", "link_kept_closed",
        ];
        foreach (var action in actions)
        {
            Assert.AreNotEqual(action, Display.EventAction(action), $"No display name for event action {action}.");
        }
        Assert.AreEqual("future_action", Display.EventAction("future_action"), "Unknown actions should show as they are.");
    }

    /// <summary>
    /// 直接讀服務的原始碼（要設 ARTHUR_DRIVE_LIVE_HOST_DIR），找出每一個 events.record 寫的動作代碼與細節名稱，
    /// 確認這裡都認得：服務加了新的動作，這個測試就會失敗，不會等使用者在紀錄頁看到英文代碼才發現。
    /// 用 f-string 組出來的代碼（app_{action} 這類）照它們的組法展開。
    /// </summary>
    [TestMethod]
    public void Every_event_in_the_service_source_has_a_name()
    {
        var hostDir = Environment.GetEnvironmentVariable("ARTHUR_DRIVE_LIVE_HOST_DIR");
        if (string.IsNullOrEmpty(hostDir))
        {
            Assert.Inconclusive("Set ARTHUR_DRIVE_LIVE_HOST_DIR to the host source folder to run this test.");
            return;
        }
        var source = string.Join("\n", Directory.GetFiles(Path.Combine(hostDir, "src", "arthur_drive_host"), "*.py", SearchOption.AllDirectories)
            .Select(File.ReadAllText));

        var actions = new SortedSet<string>(StringComparer.Ordinal);
        var call = new Regex(@"\.record(?:_repeat)?\(\s*[^,()]+,\s*""([a-z_]+)""", RegexOptions.Singleline);
        foreach (Match match in call.Matches(source)) actions.Add(match.Groups[1].Value);
        var batch = Regex.Match(source, @"BATCH_ACTIONS\s*=\s*\{([^}]*)\}");
        Assert.IsTrue(batch.Success, "BATCH_ACTIONS not found in the host source.");
        foreach (Match match in Regex.Matches(batch.Groups[1].Value, @":\s*""([a-z_]+)""")) actions.Add(match.Groups[1].Value);
        foreach (Match match in Regex.Matches(source, @"Change\(""([a-z_]+)""|_bundle\([^,]+,\s*""([a-z_]+)""|action = ""([a-z_]+)"" if [^\n]+ else ""([a-z_]+)"""))
        {
            foreach (Group group in match.Groups.Values.Skip(1).Where(g => g.Success)) actions.Add(group.Value);
        }
        // f-string 組出來的：照 access.py 的 table（links、shares）與 api_admin.py 的 action 展開。
        foreach (var table in new[] { "link", "share" })
        foreach (var suffix in new[] { "disabled", "reapply", "kept_closed" }) actions.Add($"{table}_{suffix}");
        foreach (var action in new[] { "enable", "disable" })
        {
            actions.Add($"app_{action}");
            actions.Add($"person_{action}");
        }
        Assert.IsTrue(actions.Count > 40, $"Only {actions.Count} actions were found: the patterns no longer match the host source.");
        var unknown = actions.Where(a => Display.EventAction(a) == a).ToList();
        Assert.AreEqual(0, unknown.Count, "No display name for: " + string.Join(", ", unknown));

        var details = new SortedSet<string>(StringComparer.Ordinal);
        var detailCall = new Regex(@"\.(?:record|record_repeat|update_detail)\(((?:[^()]|\([^()]*\))*)\)", RegexOptions.Singleline);
        foreach (Match match in detailCall.Matches(source))
        {
            foreach (Match keyword in Regex.Matches(match.Groups[1].Value, @"(?<![\w.=])([a-z_]+)=(?!=)")) details.Add(keyword.Groups[1].Value);
        }
        details.ExceptWith(["via", "app_os"]); // 從 App 來的標記，顯示在「誰」那一欄
        var unnamed = details.Where(d => Display.EventDetail(new Dictionary<string, JsonElement> { [d] = JsonSerializer.SerializeToElement(1) })
            .StartsWith(d + "：", StringComparison.Ordinal)).ToList();
        Assert.AreEqual(0, unnamed.Count, "No display name for detail: " + string.Join(", ", unnamed));
    }

    [TestMethod]
    public void Event_details_are_readable()
    {
        var detail = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            """{"reason": "no_access", "attempted": "write", "size": 1536, "role": "editor", "kind": "dir", "nothing": null, "suppressed": 4}""")!;

        var text = Display.EventDetail(detail);

        Assert.AreEqual("原因：沒有權限，想做：上傳，大小：1.5 KB，權限：編輯，類型：資料夾，同一分鐘內另外略過：4", text);
    }

    [TestMethod]
    [DataRow("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36", "Chrome（Android）")]
    [DataRow("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1", "Safari（iPhone）")]
    [DataRow("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge（Windows）")]
    [DataRow("Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:133.0) Gecko/20100101 Firefox/133.0", "Firefox（Mac）")]
    [DataRow(null, "不明")]
    public void Browsers(string? userAgent, string expected)
    {
        Assert.AreEqual(expected, Display.Client(userAgent));
    }

    [TestMethod]
    public void Sharing_badge()
    {
        Assert.AreEqual("", Display.SharingBadge(0, 0));
        Assert.AreEqual("分享 2", Display.SharingBadge(2, 0));
        Assert.AreEqual("公開 3・分享 1", Display.SharingBadge(1, 3));
        Assert.AreEqual("公開 1・不公開 2・分享 1", Display.SharingBadge(1, 1, 2), "三層：公開、不公開、隱私（分享）");
    }

    [TestMethod]
    public void Check_verdict_separates_problems_from_notes()
    {
        static CheckResult Result(params bool?[] oks) =>
            new(DateTimeOffset.UnixEpoch, oks.Select((ok, i) => new CheckItem($"item {i}", ok, "", null)).ToList());

        Assert.AreEqual("1 項要處理，1 項要留意", Result(true, false, null, true).Verdict);
        Assert.AreEqual("2 項要處理", Result(false, false, true).Verdict);
        Assert.AreEqual("1 項要留意", Result(true, null).Verdict, "A note alone is not something to fix.");
        Assert.AreEqual("3 項全部通過", Result(true, true, true).Verdict);
    }
}

[TestClass]
public sealed class InputsTests
{
    [TestMethod]
    public void Schedule_text_accepts_common_ways_of_writing_it()
    {
        CollectionAssert.AreEqual(
            new[] { "09:00-24:00", "01:00-02:30", "03:00-04:00", "05:00-06:00" },
            Inputs.ScheduleWindows("09:00 – 24:00\r\n01：00～02:30、03:00-04:00, 05:00 - 06:00\n\n"));
        Assert.AreEqual(0, Inputs.ScheduleWindows("  \n ").Count, "Blank text should mean no windows.");
    }

    [TestMethod]
    public void Schedule_round_trip()
    {
        var text = Inputs.ScheduleText([new TimeWindow("09:00", "24:00"), new TimeWindow("01:00", "02:00")]);
        CollectionAssert.AreEqual(new[] { "09:00-24:00", "01:00-02:00" }, Inputs.ScheduleWindows(text));
    }

    [TestMethod]
    public void Lines_split_on_any_separator()
    {
        CollectionAssert.AreEqual(
            new[] { "https://a.github.io", "http://localhost:8000" },
            Inputs.Lines("https://a.github.io\n http://localhost:8000, https://a.github.io"));
    }

    [TestMethod]
    public void Cloud_paths()
    {
        Assert.AreEqual("相片/2026", Inputs.CloudPath(@"\相片\\2026\ "));
        Assert.AreEqual("", Inputs.CloudPath("/"));
        Assert.AreEqual("a/b", Inputs.JoinPath("a", "b"));
        Assert.AreEqual("b", Inputs.JoinPath("", "b"));
        Assert.AreEqual("a", Inputs.ParentPath("a/b"));
        Assert.AreEqual("", Inputs.ParentPath("b"));
        Assert.AreEqual("b", Inputs.NameOf("a/b"));
    }

    [TestMethod]
    [DataRow("", null)]
    [DataRow("  ", null)]
    [DataRow("阿舍雲管理", "admin")]
    [DataRow("系統", "system")]
    [DataRow("未登入", "anonymous")]
    [DataRow("檔案總管", "explorer")]
    [DataRow("從外面來的", "outside")]
    [DataRow("Friend@Gmail.com", "web:friend@gmail.com")]
    [DataRow("#5", "link:5")]
    [DataRow("diary", "app:diary")]
    [DataRow("app:diary", "app:diary")]
    [DataRow("web:a@b.c", "web:a@b.c")]
    public void Event_actor_from_what_people_type(string text, string? expected)
    {
        Assert.AreEqual(expected, Inputs.EventActor(text));
    }

    [TestMethod]
    public void Known_actions_cover_the_display_names()
    {
        Assert.AreEqual("上傳", Display.KnownActions["upload"]);
        Assert.IsTrue(Display.KnownActions.Count > 30, "The event filter would miss actions.");
    }

    [TestMethod]
    [DataRow("500", 500)]
    [DataRow(" 1,000 ", 1000)]
    [DataRow("５００", 500)]
    [DataRow("－5", -5)]
    [DataRow("1 024", 1024)]
    [DataRow("", null)]
    [DataRow("5e2", null)]
    [DataRow("12.5", null)]
    [DataRow("abc", null)]
    [DataRow("99999999999", null)]
    public void Integer_from_what_people_type(string text, int? expected)
    {
        Assert.AreEqual(expected, Inputs.Integer(text));
    }

    [TestMethod]
    public void Setting_values_become_box_text()
    {
        using var json = System.Text.Json.JsonDocument.Parse(
            """{"text":"a","none":null,"number":500,"on":true,"off":false,"list":["https://a.github.io","http://localhost:8000"]}""");
        var values = json.RootElement;

        Assert.AreEqual("a", Inputs.TextOf(values.GetProperty("text")));
        Assert.AreEqual("", Inputs.TextOf(values.GetProperty("none")), "A setting that is not set shows as an empty box.");
        Assert.AreEqual("500", Inputs.TextOf(values.GetProperty("number")));
        Assert.AreEqual("true", Inputs.TextOf(values.GetProperty("on")));
        Assert.AreEqual("false", Inputs.TextOf(values.GetProperty("off")));
        CollectionAssert.AreEqual(
            new[] { "https://a.github.io", "http://localhost:8000" }, Inputs.Lines(Inputs.TextOf(values.GetProperty("list"))),
            "A list should come back unchanged after a round trip through the box.");
    }

    [TestMethod]
    [DataRow("文件/報告.pdf", false, "文件/報告 (救回).pdf")]
    [DataRow("報告.tar.gz", false, "報告.tar (救回).gz")]
    [DataRow("相片/2026", true, "相片/2026 (救回)")]
    [DataRow("v1.2", true, "v1.2 (救回)")]
    [DataRow(".gitignore", false, ".gitignore (救回)")]
    [DataRow("README", false, "README (救回)")]
    public void Restore_name_when_the_original_spot_is_taken(string original, bool isDir, string expected)
    {
        Assert.AreEqual(expected, Inputs.RestoreName(original, isDir));
    }
}
