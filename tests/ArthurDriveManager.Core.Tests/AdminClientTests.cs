using System.Net;
using System.Text;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class AdminClientTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Reply { get; set; } =
            _ => Json(HttpStatusCode.OK, "{}");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request, body));
            return Reply(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [TestMethod]
    public async Task The_endpoint_is_looked_up_on_every_call()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, """{"service":"arthur-drive","version":"0.1.0","state":"running","pid":7}""") };
        var endpoint = new AdminEndpoint(50001, "token-one");
        using var client = new AdminClient(() => endpoint, handler);

        await client.PingAsync();
        endpoint = new AdminEndpoint(50002, "token-two"); // 服務重新啟動，換了埠號與權杖
        var ping = await client.PingAsync();

        var second = handler.Requests[1].Request;
        Assert.AreEqual(50002, second.RequestUri!.Port, "The client kept using the old port after a restart.");
        Assert.AreEqual("Bearer token-two", second.Headers.Authorization!.ToString());
        Assert.IsFalse(second.Headers.Contains("Origin"), "The admin entrance rejects requests that carry an Origin.");
        Assert.AreEqual(7, ping.Pid);
    }

    [TestMethod]
    public async Task Not_running_is_its_own_error()
    {
        using var client = new AdminClient(() => null, new FakeHandler());

        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.PingAsync());

        Assert.AreEqual("not_running", error.Code);
        Assert.IsTrue(error.Unreachable);
    }

    [TestMethod]
    public async Task Service_errors_keep_the_code_and_message()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.Conflict, """{"error":"exists","message":"已經有同名的檔案"}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.MkdirAsync("a"));

        Assert.AreEqual(409, error.Status);
        Assert.AreEqual("exists", error.Code);
        Assert.AreEqual("已經有同名的檔案", error.Message);
    }

    [TestMethod]
    public async Task Non_json_errors_still_say_something()
    {
        var handler = new FakeHandler { Reply = _ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>") } };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.OverviewAsync());

        Assert.AreEqual(502, error.Status);
        Assert.IsTrue(error.Message.Contains("502"), error.Message);
    }

    [TestMethod]
    public async Task A_connection_failure_is_unreachable()
    {
        var handler = new FakeHandler { Reply = _ => throw new HttpRequestException("refused") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.OverviewAsync());

        Assert.AreEqual("unreachable", error.Code);
        Assert.IsNull(error.Status);
    }

    [TestMethod]
    public async Task Requests_use_the_service_field_names()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.Created, """{"link":{"id":1,"code":"c","path":"a","name":"a","kind":"dir","created_at":"2026-12-04T01:00:00.000Z","expires_at":null,"expired":false,"active":true,"disabled_at":null,"disabled_reason":null,"disabled_reason_text":null,"last_opened_at":null,"url":null}}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        await client.AddLinkAsync("相片/2026", null);
        await client.PatchSettingsAsync(new Dictionary<string, object?> { ["quota_gb"] = 600, ["web_url"] = null });

        Assert.AreEqual("""{"path":"相片/2026","expires_days":null,"role":"viewer","quota_bytes":null,"access":"public"}""", Decode(handler.Requests[0].Body));
        Assert.AreEqual("""{"quota_gb":600,"web_url":null}""", handler.Requests[1].Body);
        Assert.AreEqual(HttpMethod.Patch, handler.Requests[1].Request.Method);
    }

    [TestMethod]
    public async Task Settings_for_the_archive_limit_and_the_minimum_app_version()
    {
        var handler = new FakeHandler
        {
            Reply = request => request.Method == HttpMethod.Get
                ? Json(HttpStatusCode.OK, """{"values":{"archive_limit_gb":2,"min_app_version":null,"quota_gb":500},"limits":{"archive_limit_gb":{"min":1,"max":100,"default":2,"label":"網頁打包下載的上限（GB，壓縮前）"}},"restart_settings":[]}""")
                : Json(HttpStatusCode.OK, """{"changed":["archive_limit_gb","min_app_version"],"restart_required":[],"notes":[]}"""),
        };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var settings = await client.SettingsAsync();
        Assert.AreEqual(2, settings.Values["archive_limit_gb"].GetInt32());
        Assert.AreEqual("", Inputs.TextOf(settings.Values["min_app_version"]), "沒設最低版本＝空的輸入框");
        var limit = settings.Limits["archive_limit_gb"];
        Assert.AreEqual((1, 100, 2, "網頁打包下載的上限（GB，壓縮前）"), (limit.Min, limit.Max, limit.Default, limit.Label));

        var change = await client.PatchSettingsAsync(new Dictionary<string, object?> { ["archive_limit_gb"] = 5, ["min_app_version"] = "1.1.0" });
        await client.PatchSettingsAsync(new Dictionary<string, object?> { ["min_app_version"] = null });

        Assert.AreEqual("""{"archive_limit_gb":5,"min_app_version":"1.1.0"}""", handler.Requests[1].Body);
        Assert.AreEqual("""{"min_app_version":null}""", handler.Requests[2].Body, "清空＝不限制，送 null");
        CollectionAssert.AreEqual(new[] { "archive_limit_gb", "min_app_version" }, change.Changed);
    }

    [TestMethod]
    public async Task Paths_and_names_are_escaped_one_segment_at_a_time()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, """{"app":{"name":"a b","root":"apps/a b","key_hint":"ak_1","created_at":"2026-12-04T01:00:00.000Z","enabled":true}}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        await client.FilesAsync("相片/a&b #1");
        await client.SetAppEnabledAsync("a/b?", false);
        await client.EventsAsync(limit: 50, before: 99, action: "rejected");

        Assert.AreEqual("/admin/v1/files?path=%E7%9B%B8%E7%89%87%2Fa%26b%20%231", handler.Requests[0].Request.RequestUri!.PathAndQuery);
        Assert.AreEqual("/admin/v1/apps/a%2Fb%3F/disable", handler.Requests[1].Request.RequestUri!.AbsolutePath);
        Assert.AreEqual("?limit=50&before=99&action=rejected", handler.Requests[2].Request.RequestUri!.Query);
        Assert.AreEqual("a%20b/%23c", AdminClient.PathSegments("a b/#c"));
    }

    [TestMethod]
    public async Task Editable_link_sends_role_and_folder_quota()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, """{"link":{"id":3,"code":"c","path":"收件匣","name":"收件匣","kind":"dir","created_at":"2026-12-04T01:00:00.000Z","expires_at":null,"expired":false,"active":true,"disabled_at":null,"disabled_reason":null,"disabled_reason_text":null,"last_opened_at":null,"url":"https://x/#link=c","role":"editor","quota_bytes":1073741824,"used_bytes":1572864}}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var link = (await client.AddLinkAsync("收件匣", null, "editor", 1073741824L)).Link;
        await client.SetLinkPermissionAsync(3, "viewer", 1073741824L);

        Assert.IsTrue(link.Editable);
        Assert.AreEqual("編輯（1.5 MB / 1.0 GB）", link.PermissionText);
        StringAssert.Contains(handler.Requests[0].Body!, "\"role\":\"editor\"");
        StringAssert.Contains(handler.Requests[0].Body!, "\"quota_bytes\":1073741824");
        Assert.AreEqual("/admin/v1/links/3", handler.Requests[1].Request.RequestUri!.AbsolutePath);
        StringAssert.Contains(handler.Requests[1].Body!, "\"quota_bytes\":null", "檢視的連結不送上限");
    }

    [TestMethod]
    public async Task New_program_folder_is_checked_before_creating()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, """{"root":"apps/diary","items":3,"overlaps":[{"name":"photos","root":"apps"}]}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var check = await client.CheckAppRootAsync("diary", null);
        var custom = await client.CheckAppRootAsync("diary", "");

        Assert.AreEqual("?name=diary", handler.Requests[0].Request.RequestUri!.Query, "用建議的資料夾時不送 root");
        Assert.AreEqual("?name=diary&root=", handler.Requests[1].Request.RequestUri!.Query, "整個雲端硬碟要送空字串");
        StringAssert.Contains(check.Warning, "已經有 3 個項目");
        StringAssert.Contains(check.Warning, "photos（/apps）");
        Assert.AreEqual("", new AppRootCheck("apps/x", 0, new()).Warning, "沒什麼要注意的就不問");
        Assert.AreEqual(3, custom.Items);
    }

    [TestMethod]
    public async Task App_can_be_allowed_on_the_public_entrance()
    {
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, """{"app":{"name":"diary","root":"apps/diary","key_hint":"ad_1234","created_at":"2026-12-04T01:00:00.000Z","enabled":true,"public":true,"public_at":"2026-12-04T02:00:00.000Z"}}""") };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var changed = await client.SetAppPublicAsync("diary", true, 10L << 30);
        await client.SetAppPublicAsync("diary", false);
        await client.SetAppPublicAsync("diary", true);

        Assert.IsTrue(changed.App.Public);
        Assert.AreEqual("允許", changed.App.PublicText);
        Assert.AreEqual("/admin/v1/apps/diary/public-on", handler.Requests[0].Request.RequestUri!.AbsolutePath);
        Assert.AreEqual("""{"quota_bytes":10737418240}""", handler.Requests[0].Body);
        Assert.AreEqual("/admin/v1/apps/diary/public-off", handler.Requests[1].Request.RequestUri!.AbsolutePath);
        Assert.IsNull(handler.Requests[2].Body, "之前設過上限的，不用再送一次");
    }

    [TestMethod]
    public async Task Files_say_whether_they_should_be_opened_directly()
    {
        const string json = """
            {"type":"dir","path":"","local_path":"D:\\cloud","shares":0,"links":0,"entries":[
              {"name":"工具.exe","type":"file","mtime":null,"size":1,"shares":0,"links":0,"risky":true},
              {"name":"相片.jpg","type":"file","mtime":null,"size":1,"shares":0,"links":0,"risky":false},
              {"name":"舊版服務沒說.txt","type":"file","mtime":null,"size":1,"shares":0,"links":0},
              {"name":"資料夾.exe","type":"dir","mtime":null,"size":null,"shares":0,"links":0,"risky":false}]}
            """;
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, json) });

        var listing = await client.FilesAsync("");

        CollectionAssert.AreEqual(new[] { true, false, true, false }, listing.Entries!.Select(entry => entry.ShowInsteadOfOpen).ToArray());
    }

    [TestMethod]
    public async Task Overview_reads_the_service_json()
    {
        // 照服務 /admin/v1/overview 的實際欄位寫的樣本（含服務多給、畫面用不到的欄位）。
        const string json = """
        {
          "service": "arthur-drive", "version": "0.1.0", "protocol": 1, "state": "running", "setup_problem": null,
          "pid": 1234, "started_at": "2026-12-04T01:00:00.000Z", "home": "C:\\Users\\me\\AppData\\Local\\ArthurDrive",
          "data_root": "D:\\cloud", "ports": {"admin": 50123, "private": 57421, "public": 57422},
          "awake": {"windows": [{"start": "09:00", "end": "24:00"}], "keep_awake_until": null, "skip_until": null,
                    "hold": true, "reasons": ["window", "transfer"], "current_window_end": "2026-12-04T16:00:00.000Z",
                    "next_wake": "2026-12-05T01:00:00.000Z", "managed": true, "wake_supported": true, "transfers": 1},
          "public": {"enabled": false, "google_client_id": true, "owner_email": "me@example.com", "web_url": null},
          "recent_events": [{"id": 9, "at": "2026-12-04T02:00:00.123Z", "actor": "app:diary", "action": "upload",
                             "path": "apps/diary/a.txt", "detail": {"size": 10, "state": "created"}}],
          "last_checks": null,
          "counts": {"apps": 2, "apps_enabled": 1, "shares": 3, "shares_disabled": 1, "links": 0, "people": 2},
          "usage": {"used": 1048576, "reserved": 0, "quota": 536870912000, "quota_gb": 500, "over_quota": false,
                    "scanned_at": null, "disk_free": 1099511627776, "min_free": 21474836480, "trash_count": 4, "trash_size": 2048},
          "maintenance": {"purged": 0}
        }
        """;
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, json) };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var overview = await client.OverviewAsync();

        Assert.AreEqual(57421, overview.Ports.Private);
        Assert.AreEqual("09:00–24:00", overview.Awake.Windows[0].Text);
        Assert.AreEqual("撐住不睡（在清醒時段內、有傳輸在進行或剛傳完）", overview.Awake.HoldText);
        Assert.AreEqual(true, overview.Awake.WakeSupported);
        Assert.AreEqual("1.0 MB / 500 GB", overview.Usage!.Text);
        Assert.AreEqual(4, overview.Usage.TrashCount);
        Assert.AreEqual("程式 diary", overview.RecentEvents[0].ActorText);
        Assert.AreEqual("大小：10 bytes，結果：新檔案", overview.RecentEvents[0].DetailText);
        Assert.AreEqual(3, overview.Counts.Shares);
        Assert.IsNull(overview.LastChecks);
    }

    [TestMethod]
    public async Task Setup_required_overview_has_no_usage()
    {
        const string json = """
        {"service": "arthur-drive", "version": "0.1.0", "protocol": 1, "state": "setup_required", "setup_problem": null,
         "pid": 1, "started_at": null, "home": "h", "data_root": null, "ports": {"admin": 1, "private": null, "public": null},
         "awake": {"windows": [], "keep_awake_until": null, "skip_until": null, "hold": false, "reasons": [],
                   "current_window_end": null, "next_wake": null, "managed": false},
         "public": {"enabled": false, "google_client_id": false, "owner_email": null, "web_url": null},
         "recent_events": [], "last_checks": null, "counts": {"apps": 0, "apps_enabled": 0}}
        """;
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, json) };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var overview = await client.OverviewAsync();

        Assert.IsNull(overview.Usage);
        Assert.IsNull(overview.Counts.Shares);
        Assert.IsNull(overview.Awake.WakeSupported);
        Assert.AreEqual("放手，電腦照平常的設定睡眠", overview.Awake.HoldText);
        Assert.IsNull(overview.RestoreCandidates, "舊版服務沒有這個欄位時是 null");
    }

    [TestMethod]
    public async Task Wiped_database_lists_backups_and_restores_by_name()
    {
        const string json = """
        {"service": "arthur-drive", "version": "0.1.0", "protocol": 1, "state": "setup_required", "setup_problem": null,
         "pid": 1, "started_at": null, "home": "h", "data_root": null, "ports": {"admin": 1, "private": null, "public": null},
         "awake": {"windows": [], "keep_awake_until": null, "skip_until": null, "hold": false, "reasons": [],
                   "current_window_end": null, "next_wake": null, "managed": false},
         "public": {"enabled": false, "google_client_id": false, "owner_email": null, "web_url": null},
         "recent_events": [], "last_checks": null, "counts": {"apps": 0, "apps_enabled": 0},
         "restore_candidates": [{"name": "latest.db", "taken_at": "2026-12-04T04:40:47.000Z", "data_root": "I:\\ArthurDrive",
                                 "apps": 2, "shares": 1, "links": 0}]}
        """;
        var replies = new Queue<string>([json, """{"state": "running", "data_root": "I:\\ArthurDrive", "ports": {"admin": 1, "private": 2, "public": 3}}"""]);
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, replies.Dequeue()) };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var overview = await client.OverviewAsync();
        var backup = overview.RestoreCandidates!.Single();
        var result = await client.RestoreAsync(backup.Name);

        Assert.AreEqual(@"I:\ArthurDrive", backup.DataRoot);
        Assert.AreEqual(2, backup.Apps);
        Assert.AreEqual("running", result.State);
        var (request, body) = handler.Requests[1];
        Assert.AreEqual(HttpMethod.Post, request.Method);
        Assert.AreEqual("/admin/v1/restore", request.RequestUri!.AbsolutePath);
        Assert.AreEqual("""{"name":"latest.db"}""", body);
    }

    [TestMethod]
    public async Task Files_people_and_trash_read_the_service_json()
    {
        var replies = new Queue<string>(
        [
            """{"type":"dir","path":"相片","local_path":"D:\\cloud\\相片","shares":1,"links":0,"entries":[{"name":"2026","type":"dir","mtime":"2026-12-04T01:00:00.000Z","shares":0,"links":1},{"name":"a.jpg","type":"file","size":2048,"mtime":"2026-12-04T01:00:00.000Z","shares":0,"links":0}]}""",
            """{"people":[{"email":"me@example.com","name":null,"owner":true,"disabled":false,"last_login_at":null,"shares":[],"sessions":[{"id":3,"email":"me@example.com","created_at":"2026-12-04T01:00:00.000Z","last_used_at":"2026-12-04T01:00:00.000Z","client":"Mozilla/5.0 (Windows NT 10.0) Chrome/131.0 Safari/537.36"}]}]}""",
            """{"items":[{"id":"trash:20261204-abc","source":"trash","source_name":"垃圾桶","original_path":"相片/a.jpg","name":"a.jpg","kind":"file","size":2048,"deleted_at":"2026-12-04T01:00:00.000Z","deleted_by":"web:friend@gmail.com","reason":"overwrite","restorable":true,"problem":null}],"retention_days":30,"trash_folder":"D:\\cloud\\.arthur-drive\\trash","trash_count":1,"trash_size":2048}""",
        ]);
        var handler = new FakeHandler { Reply = _ => Json(HttpStatusCode.OK, replies.Dequeue()) };
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        var folder = await client.FilesAsync("相片");
        var people = await client.PeopleAsync();
        var trash = await client.DeletedAsync();

        Assert.AreEqual(2, folder.Entries!.Count);
        Assert.IsTrue(folder.Entries[0].IsDir);
        Assert.AreEqual("公開 1", folder.Entries[0].SharingText, "舊版的服務只給連結總數：當成公開的");
        Assert.AreEqual("2.0 KB", folder.Entries[1].SizeText);
        Assert.AreEqual("me@example.com（擁有者）", people.People[0].Who);
        Assert.AreEqual("Chrome（Windows）", people.People[0].Sessions[0].ClientText);
        Assert.AreEqual("被新版本蓋掉", trash.Items[0].ReasonText);
        Assert.AreEqual("friend@gmail.com（網頁）", trash.Items[0].WhoText);
    }

    private static string? Decode(string? json) =>
        json is null ? null : System.Text.RegularExpressions.Regex.Unescape(json);
}
