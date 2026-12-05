using System.Net;
using System.Text;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class ShareGroupTests
{
    private sealed class OneReply(string json) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public string? Path { get; private set; }
        public HttpMethod? Method { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Path = request.RequestUri!.PathAndQuery;
            Method = request.Method;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private const string Shares = """
        {"shares":[],"web_url":"https://x/","groups":[
          {"id":7,"space":"s7","path":"劇本/群組事件紀錄","name":"群組事件紀錄","kind":"dir","role":"editor",
           "url":"https://x/#space=s7","created_at":"2026-12-05T01:00:00Z","active":true,"members_text":"小艾、bob",
           "members":[
             {"id":1,"group_id":7,"path":"劇本/群組事件紀錄","name":"群組事件紀錄","kind":"dir","email":"amy@gmail.com","role":"editor",
              "created_at":"2026-12-05T01:00:00Z","active":true,"disabled_at":null,"disabled_reason":null,"disabled_reason_text":null,
              "url":"https://x/#space=s7","person_name":"小艾"},
             {"id":2,"group_id":7,"path":"劇本/群組事件紀錄","name":"群組事件紀錄","kind":"dir","email":"bob@gmail.com","role":"editor",
              "created_at":"2026-12-05T02:00:00Z","active":true,"disabled_at":null,"disabled_reason":null,"disabled_reason_text":null,
              "url":"https://x/#space=s7","person_name":"bob@gmail.com"}]}]}
        """;

    [TestMethod]
    public async Task One_share_per_item_and_role_with_its_members()
    {
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), new OneReply(Shares));
        var list = await client.SharesAsync();
        var group = list.Groups!.Single();
        Assert.AreEqual("小艾、bob", group.MembersText);
        Assert.AreEqual("https://x/#space=s7", group.Url, "Everyone in the share uses the same address.");
        Assert.AreEqual("使用中", group.StatusText);
        Assert.AreEqual("小艾（amy@gmail.com）\nbob@gmail.com", group.MembersDetail);
        Assert.AreEqual("小艾", group.Members[0].Who);
        Assert.AreEqual("bob@gmail.com", group.Members[1].Who, "No name: show the email.");
    }

    [TestMethod]
    public async Task Setting_a_name_sends_null_to_clear_it()
    {
        var handler = new OneReply("""{"email":"a@b.c","display_name":null,"label":"a@b.c"}""");
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        await client.SetPersonNameAsync("a@b.c", null);
        Assert.AreEqual(HttpMethod.Patch, handler.Method);
        Assert.AreEqual("/admin/v1/people/a%40b.c", handler.Path);
        StringAssert.Contains(handler.Body, "\"display_name\":null");
    }

    [TestMethod]
    public void Names_show_everywhere_with_the_email_as_fallback()
    {
        Assert.AreEqual("小艾（網頁）", Display.Actor("web:amy@gmail.com", "小艾"));
        Assert.AreEqual("amy@gmail.com（網頁）", Display.Actor("web:amy@gmail.com"));
        Assert.AreEqual("小艾（經由連結 #3）", Display.Actor("link:3:amy@gmail.com", "小艾"));
        Assert.AreEqual("分享：bob、小艾", Display.SharingBadge(2, 0, 0, ["bob", "小艾"]));
        var person = new PersonInfo("amy@gmail.com", "Amy G", false, false, null, [], [], DisplayName: "小艾", Label: "小艾");
        Assert.AreEqual("小艾", person.NameText);
        var google = new PersonInfo("bob@gmail.com", "Bob", false, false, null, [], [], Label: "Bob");
        Assert.AreEqual("Bob", google.NameText);
        var none = new PersonInfo("cat@gmail.com", null, true, false, null, [], []);
        Assert.AreEqual("cat@gmail.com（擁有者）", none.Who);
        var visitor = new LinkVisitor("amy@gmail.com", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 2, "小艾");
        StringAssert.StartsWith(visitor.Text, "小艾（amy@gmail.com）：2 次");
    }

    [TestMethod]
    public void Members_text_sorts_like_other_text()
    {
        var order = new ListOrder(item => ((ShareGroupInfo)item!).MembersText, descending: false);
        ShareGroupInfo Group(string members) => new(1, "p", "p", "dir", "viewer", null, DateTimeOffset.UnixEpoch, true, members, []);
        var sorted = order.Sort([Group("cat、bob"), Group("amy"), Group("bob")]);
        Assert.AreEqual("amy", sorted[0].MembersText);
        Assert.AreEqual("bob", sorted[1].MembersText);
    }

    [TestMethod]
    public async Task Batch_preview_lists_every_kind_of_outcome()
    {
        var handler = new OneReply("""
            {"added":["b1@gmail.com"],"moved":[{"email":"cat@gmail.com","from_role":"viewer","to_role":"editor"}],
             "invalid":["nope"],"duplicates":["b1@gmail.com"],"already":["amy@gmail.com"],"group_id":7,"url":"https://x/#space=s7"}
            """);
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);
        var result = await client.AddSharesAsync("p", "b1@gmail.com, nope", "editor", dryRun: true);
        Assert.AreEqual("/admin/v1/shares/batch", handler.Path);
        StringAssert.Contains(handler.Body, "\"dry_run\":true");
        Assert.IsTrue(result.HasChanges);
        var text = result.Summary;
        StringAssert.Contains(text, "會加入（1）：\n・b1@gmail.com");
        StringAssert.Contains(text, "cat@gmail.com：從檢視改成編輯");
        StringAssert.Contains(text, "格式不對，不加（1）：\n・nope");
        StringAssert.Contains(text, "重複寫了，略過（1）");
        StringAssert.Contains(text, "已經在這一筆裡，略過（1）：\n・amy@gmail.com");
        var nothing = result with { Added = [], Moved = [] };
        Assert.IsFalse(nothing.HasChanges);
    }
}
