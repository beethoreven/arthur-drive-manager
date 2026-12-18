using System.Net;
using System.Text;
using System.Text.Json;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

/// <summary>救回時一起恢復分享與連結、從備份還原的提示、分享的空間上限。</summary>
[TestClass]
public sealed class AccessAndQuotaTests
{
    private sealed class Replies(params (HttpStatusCode Status, string Json)[] replies) : HttpMessageHandler
    {
        private int _next;
        public List<string> Bodies { get; } = [];
        public List<string> Paths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            Paths.Add(request.RequestUri!.PathAndQuery);
            var (status, json) = replies[Math.Min(_next++, replies.Length - 1)];
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private const string Restored = """{"path":"劇本","source":"trash","renamed":false}""";

    [TestMethod]
    public async Task Restoring_asks_first_then_sends_the_choice()
    {
        var handler = new Replies(
            (HttpStatusCode.Conflict, """{"error":"access_will_return","message":"救回後，原本在這裡的2 筆分享會一起恢復。要一起恢復嗎？","shares":2,"links":0}"""),
            (HttpStatusCode.OK, Restored));
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.RestoreDeletedAsync("trash:abc", rename: false));
        Assert.AreEqual("access_will_return", error.Code);
        StringAssert.Contains(error.Message, "要一起恢復嗎");
        StringAssert.Contains(handler.Bodies[0], "\"restore_access\":null", "First try: no choice yet, the service asks.");

        await client.RestoreDeletedAsync("trash:abc", rename: true, restoreAccess: false);
        StringAssert.Contains(handler.Bodies[1], "\"restore_access\":false");
        StringAssert.Contains(handler.Bodies[1], "\"rename\":true", "Both answers go in the same request.");
    }

    [TestMethod]
    public async Task Restoring_from_the_log_carries_the_choice_too()
    {
        var handler = new Replies((HttpStatusCode.OK, Restored));
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        await client.RestoreEventAsync(42, rename: false, restoreAccess: true);
        Assert.AreEqual("/admin/v1/events/42/restore", handler.Paths[0]);
        StringAssert.Contains(handler.Bodies[0], "\"restore_access\":true");
    }

    [TestMethod]
    public void Restoring_a_backup_tells_everyone_must_sign_in_again()
    {
        var restored = JsonSerializer.Deserialize<SetupResult>(
            """{"state":"ready","data_root":"D:/A","ports":{"private":1,"public":2},"sessions_cleared":true,"active_shares":3,"active_links":1}""",
            AdminClient.Json)!;
        Assert.AreEqual(
            "已從備份還原。所有人都要重新登入。備份之後才收回的分享（3 筆）和連結（1 條）在備份裡還開著，請到分享、連結頁確認。",
            restored.RestoreNotice);
        var setup = JsonSerializer.Deserialize<SetupResult>("""{"state":"ready","data_root":"D:/A","ports":{"private":1,"public":2}}""", AdminClient.Json)!;
        Assert.IsNull(setup.RestoreNotice, "Setup (or an older service) has no notice.");
    }

    [TestMethod]
    public void Restoring_a_backup_lists_the_people_and_keys_that_still_work()
    {
        var restored = JsonSerializer.Deserialize<SetupResult>(
            """{"state":"running","data_root":"D:/A","ports":{"private":1,"public":2},"sessions_cleared":true,"active_shares":0,"active_links":0,"active_people":["a@gmail.com","b@gmail.com"],"active_apps":[]}""",
            AdminClient.Json)!;
        StringAssert.Contains(restored.RestoreNotice, "目前可以用的人員：a@gmail.com、b@gmail.com");
        StringAssert.Contains(restored.RestoreNotice, "目前可以用的程式金鑰：（沒有）");
        var many = restored with { ActiveApps = Enumerable.Range(1, 12).Select(i => $"app{i}").ToList() };
        StringAssert.Contains(many.RestoreNotice, "app10……共 12 個");
    }

    private static ShareGroupInfo Group(string role, long? quota, long? used) => new(
        7, "劇本", "劇本", "dir", role, null, DateTimeOffset.UnixEpoch, true, "小艾", [], quota, used);

    [TestMethod]
    public void Quota_column_only_for_editable_shares_and_no_limit_by_default()
    {
        Assert.AreEqual("", Group("viewer", null, null).QuotaText);
        Assert.AreEqual("不設上限", Group("editor", null, null).QuotaText);
        Assert.AreEqual($"{Formatting.Bytes(512L << 20)} / {Formatting.Bytes(1L << 30)}", Group("editor", 1L << 30, 512L << 20).QuotaText);
        Assert.IsTrue(Group("editor", null, null).QuotaSortKey > Group("editor", 1L << 40, 0).QuotaSortKey, "No limit sorts as the largest.");
    }

    [TestMethod]
    public async Task Share_list_reads_quota_and_setting_it_can_send_null()
    {
        const string list = """
            {"shares":[],"web_url":null,"groups":[{"id":7,"path":"劇本","name":"劇本","kind":"dir","role":"editor","url":null,
              "created_at":"2026-12-05T01:00:00Z","active":true,"members_text":"小艾","members":[],"quota_bytes":1073741824,"used_bytes":5}]}
            """;
        var handler = new Replies((HttpStatusCode.OK, list), (HttpStatusCode.OK, """{"group_id":7,"quota_bytes":null}"""));
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        var group = (await client.SharesAsync()).Groups!.Single();
        Assert.AreEqual(1073741824L, group.QuotaBytes);
        Assert.AreEqual(5L, group.UsedBytes);
        await client.SetShareQuotaAsync(7, null);
        Assert.AreEqual("/admin/v1/share-groups/7/quota", handler.Paths[1]);
        StringAssert.Contains(handler.Bodies[1], "\"quota_bytes\":null", "No limit is sent as null, not left out.");
    }

    [TestMethod]
    public void Quota_input_in_gb_within_the_link_range()
    {
        Assert.AreEqual(1L << 30, QuotaInput.ParseGb(" 1 "));
        Assert.AreEqual((long)Math.Round(0.5 * (1L << 30)), QuotaInput.ParseGb("0.5"));
        Assert.IsNull(QuotaInput.ParseGb("0.001"));
        Assert.IsNull(QuotaInput.ParseGb("1001"));
        Assert.IsNull(QuotaInput.ParseGb("abc"));
        Assert.AreEqual("1.5", QuotaInput.FormatGb(3L << 29));
    }
}
