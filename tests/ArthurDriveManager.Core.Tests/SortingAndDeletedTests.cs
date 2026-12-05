using System.Net;
using System.Text;
using System.Text.Json;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class SortingTests
{
    private static FileEntry File(string name, long? size = null, string? mtime = null) =>
        new(name, "file", mtime is null ? null : DateTimeOffset.Parse(mtime), size, 0, 0);

    private static FileEntry Folder(string name) => new(name, "dir", null, null, 0, 0, "資料夾");

    private static ListOrder FilesBy(string member, bool descending) => new(
        item => typeof(FileEntry).GetProperty(member)!.GetValue(item),
        descending,
        item => item is FileEntry { IsDir: true } ? 0 : 1,
        item => (item as FileEntry)?.Name);

    private static readonly FileEntry[] Entries =
    [
        File("file10.txt", 5, "2026-12-01T00:00:00Z"), Folder("dirB"), File("a.txt", 1, "2026-12-02T00:00:00Z"),
        File("B.txt", 1, "2026-12-02T00:00:00Z"), Folder("dirA"), File("file2.txt", 9, "2026-12-03T00:00:00Z"),
        File("file1.txt", 9, "2026-11-30T00:00:00Z"),
    ];

    private static string Names(IEnumerable<FileEntry> items) => string.Join(",", items.Select(item => item.Name));

    [TestMethod]
    public void Names_sort_folders_first_with_numbers_by_value_like_the_web_page()
    {
        Assert.AreEqual("dirA,dirB,a.txt,B.txt,file1.txt,file2.txt,file10.txt", Names(FilesBy("Name", false).Sort(Entries)));
        Assert.AreEqual("dirB,dirA,file10.txt,file2.txt,file1.txt,B.txt,a.txt", Names(FilesBy("Name", true).Sort(Entries)),
            "Folders stay first when the order is reversed.");
    }

    [TestMethod]
    public void Size_and_time_sort_by_value_and_ties_keep_names_a_to_z()
    {
        Assert.AreEqual("dirA,dirB,file1.txt,file2.txt,file10.txt,a.txt,B.txt", Names(FilesBy("Size", true).Sort(Entries)));
        Assert.AreEqual("dirA,dirB,file2.txt,a.txt,B.txt,file10.txt,file1.txt", Names(FilesBy("Mtime", true).Sort(Entries)));
    }

    [TestMethod]
    public void Empty_values_go_last_in_both_directions()
    {
        var apps = new[]
        {
            new AppInfo("never", "apps/a", "k", DateTimeOffset.UnixEpoch, true, null, null, null),
            new AppInfo("old", "apps/b", "k", DateTimeOffset.UnixEpoch, true, null, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), null),
            new AppInfo("new", "apps/c", "k", DateTimeOffset.UnixEpoch, true, null, DateTimeOffset.Parse("2026-12-01T00:00:00Z"), null),
        };
        var ascending = new ListOrder(item => ((AppInfo)item!).LastSeenAt, false).Sort(apps);
        var descending = new ListOrder(item => ((AppInfo)item!).LastSeenAt, true).Sort(apps);
        Assert.AreEqual("old,new,never", string.Join(",", ascending.Select(a => a.Name)));
        Assert.AreEqual("new,old,never", string.Join(",", descending.Select(a => a.Name)), "「還沒連線過」 stays at the bottom.");
    }

    [TestMethod]
    public void Natural_order_ignores_case_and_width_and_compares_numbers_by_value()
    {
        Assert.IsTrue(NaturalOrder.Compare("檔案2", "檔案10") < 0);
        Assert.AreEqual(0, NaturalOrder.Compare("ABC", "abc"));
        Assert.AreEqual(0, NaturalOrder.Compare("ＡＢＣ", "abc"), "Full-width letters equal half-width.");
        Assert.IsTrue(NaturalOrder.Compare("a", "a1") < 0);
        Assert.IsTrue(NaturalOrder.Compare("v007", "v8") < 0, "Leading zeros don't change the value.");
    }
}

[TestClass]
public sealed class DeletedAndLinkModelTests
{
    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class OneReply(HttpResponseMessage reply) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public string? Path { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Path = request.RequestUri!.PathAndQuery;
            return reply;
        }
    }

    [TestMethod]
    public async Task Deleted_items_from_both_sources_are_read()
    {
        const string json = """
            {"items":[
              {"id":"recycle:$IAB12.txt","source":"recycle","source_name":"Windows 資源回收筒","original_path":"a/b.txt","name":"b.txt",
               "kind":"file","size":3,"deleted_at":"2026-12-05T01:00:00Z","deleted_by":"explorer","reason":"explorer","restorable":true,"problem":null},
              {"id":"trash:abc","source":"trash","source_name":"阿舍雲垃圾桶","original_path":"c","name":"c",
               "kind":null,"size":0,"deleted_at":"2026-12-04T01:00:00Z","deleted_by":"admin","reason":"delete","restorable":false,"problem":"內容不完整"}],
             "retention_days":0,"trash_folder":"X:\\data\\.arthur-drive\\trash","trash_count":1,"trash_size":0}
            """;
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), new OneReply(Json(HttpStatusCode.OK, json)));
        var report = await client.DeletedAsync();
        var (recycled, trashed) = (report.Items[0], report.Items[1]);
        Assert.AreEqual("你（在檔案總管）", recycled.WhoText);
        Assert.AreEqual("在檔案總管刪除", recycled.ReasonText);
        Assert.IsFalse(recycled.InTrash);
        Assert.AreEqual("", recycled.StatusText);
        Assert.IsTrue(trashed.InTrash);
        Assert.AreEqual("內容不完整", trashed.StatusText);
        Assert.AreEqual(0, report.RetentionDays);
    }

    [TestMethod]
    public async Task Restore_conflict_carries_the_suggested_name()
    {
        var reply = Json(HttpStatusCode.Conflict,
            """{"error":"exists","message":"原本的位置已經有同名的","suggested_name":"a (救回).txt","suggested_path":"a (救回).txt"}""");
        var handler = new OneReply(reply);
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        var error = await Assert.ThrowsExactlyAsync<AdminException>(() => client.RestoreDeletedAsync("trash:x", rename: false));
        Assert.AreEqual("exists", error.Code);
        Assert.AreEqual("a (救回).txt", error.SuggestedName);
        Assert.AreEqual("/admin/v1/deleted/restore", handler.Path);
        StringAssert.Contains(handler.Body, "\"rename\":false");
    }

    [TestMethod]
    public async Task New_links_send_public_or_signed_in()
    {
        var handler = new OneReply(Json(HttpStatusCode.Created,
            """{"link":{"id":1,"code":"c","path":"a","name":"a","kind":"dir","created_at":"2026-12-05T00:00:00Z","expires_at":null,"expired":false,"active":true,"disabled_at":null,"disabled_reason":null,"disabled_reason_text":null,"last_opened_at":null,"url":null,"role":"editor","quota_bytes":1073741824,"used_bytes":0,"code_lost":false,"access":"signed_in","downgraded":false}}"""));
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        var link = (await client.AddLinkAsync("a", 30, "editor", 1L << 30, "signed_in")).Link;
        StringAssert.Contains(handler.Body, "\"access\":\"signed_in\"");
        Assert.IsTrue(link.SignedIn);
        Assert.AreEqual("不公開（要登入）", link.AccessText);
    }

    [TestMethod]
    public void A_downgraded_link_says_so()
    {
        var link = new LinkInfo(1, "c", "收件匣", "收件匣", "dir", DateTimeOffset.UnixEpoch, null, false, true, null, null, null, null, null,
            Downgraded: true);
        Assert.AreEqual("檢視（升級時從編輯降成檢視）", link.PermissionText);
        Assert.AreEqual("公開（不用登入）", link.AccessText);
    }

    [TestMethod]
    public void Only_deletes_and_overwrites_offer_a_restore()
    {
        EventItem Item(string action, string actor = "admin", string? detail = null) => new(
            1, DateTimeOffset.UnixEpoch, actor, action, "a",
            detail is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(detail));
        Assert.IsTrue(Item("delete").CanRestore);
        Assert.IsTrue(Item("delete", "explorer").CanRestore);
        Assert.IsTrue(Item("upload", detail: """{"trash_id":"abc","state":"replaced"}""").CanRestore);
        Assert.IsFalse(Item("upload", detail: """{"trash_id":null,"state":"created"}""").CanRestore);
        Assert.IsFalse(Item("rename", "explorer").CanRestore);
        Assert.AreEqual("新增", Item("add", "explorer").ActionText);
    }

    [TestMethod]
    public void File_entries_show_the_type_name_and_three_kinds_of_sharing()
    {
        var entry = new FileEntry("報告.pdf", "file", null, 10, 1, 3, "PDF 文件", PublicLinks: 1, SignedInLinks: 2);
        Assert.AreEqual("PDF 文件", entry.TypeText);
        Assert.AreEqual("公開 1・不公開 2・分享 1", entry.SharingText);
        var old = new FileEntry("x", "file", null, 1, 0, 2);
        Assert.AreEqual("檔案", old.TypeText, "Older services don't send a type name.");
        Assert.AreEqual("公開 2", old.SharingText, "Older services only send the total, which were all public.");
    }
}
