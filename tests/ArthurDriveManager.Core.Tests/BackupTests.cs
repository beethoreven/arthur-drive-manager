using System.Net;
using System.Text;
using System.Text.Json;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

/// <summary>備份頁：服務的 /admin/v1/backup 回應讀得懂、送出的欄位名稱對、「現在」那一格的文字。</summary>
[TestClass]
public sealed class BackupTests
{
    private const string Running = """
        {"enabled": true, "folder": "F:\\ArthurDrive 備份", "interval_hours": 6, "interval_limits": [1, 168, 1],
         "files_dir": "雲端資料夾", "database_dir": "資料庫備份", "same_drive": false, "running": true,
         "progress": {"checked": 1200, "copied": 3, "bytes": 2048}, "dirty": false,
         "next_at": "2026-12-06T10:00:00Z",
         "last": {"started_at": "2026-12-06T03:00:00Z", "finished_at": "2026-12-06T03:01:00Z", "folder": "F:\\ArthurDrive 備份",
                  "checked": 10, "copied": 2, "bytes": 1536, "failed": [{"path": "鎖住.xlsx", "error": "檔案正被其他程式使用"}],
                  "failed_count": 3, "error": null}}
        """;

    private static BackupStatus Parse(string json) => JsonSerializer.Deserialize<BackupStatus>(json, AdminClient.Json)!;

    [TestMethod]
    public void Status_reads_the_service_reply()
    {
        var status = Parse(Running);

        Assert.IsTrue(status.Enabled && status.Running);
        Assert.AreEqual(@"F:\ArthurDrive 備份", status.Folder);
        Assert.AreEqual(6, status.IntervalHours);
        Assert.AreEqual(168, status.IntervalMax);
        Assert.AreEqual(1200, status.Progress!.Checked);
        Assert.AreEqual(3, status.Last!.FailedCount);
        Assert.AreEqual("鎖住.xlsx", status.Last.Failed[0].Path);
    }

    [TestMethod]
    public void Running_shows_progress()
    {
        var (state, lines) = Parse(Running).Describe();

        Assert.AreEqual("備份中…", state);
        StringAssert.Contains(lines[0], "已檢查 1,200 個檔案，複製 3 個");
        Assert.IsTrue(lines.Any(line => line.Contains("3 個複製失敗")), string.Join("\n", lines));
    }

    [TestMethod]
    public void Off_says_how_to_turn_it_on()
    {
        var status = Parse(Running) with { Enabled = false, Running = false, Last = null };

        var (state, lines) = status.Describe();

        Assert.AreEqual("備份沒有開啟", state);
        Assert.IsFalse(lines.Any(line => line.StartsWith("備份位置")), "沒開啟時不寫備份位置");
        Assert.AreEqual("上一輪：還沒備份過", lines[^1]);
    }

    [TestMethod]
    public void Idle_tells_whether_changes_are_waiting()
    {
        var idle = Parse(Running) with { Running = false, Progress = null };

        Assert.AreEqual("沒有改過的檔案要備份", idle.Describe().State);
        Assert.AreEqual("有改過的檔案，等下一輪備份", (idle with { Dirty = true }).Describe().State);
        Assert.IsTrue(idle.Describe().Lines.Any(line => line.StartsWith("下一輪：")));
    }

    [TestMethod]
    public void Round_summary()
    {
        var last = Parse(Running).Last!;

        StringAssert.Contains(last.SummaryText, "檢查了 10 個檔案，複製 2 個（1.5 KB），3 個複製失敗");
        StringAssert.Contains((last with { Copied = 0, FailedCount = 0 }).SummaryText, "都已經備份過");
        StringAssert.Contains((last with { Error = "找不到備份位置" }).SummaryText, "沒有完成。找不到備份位置");
    }

    [TestMethod]
    public async Task Saving_sends_the_service_field_names()
    {
        string? body = null;
        var handler = new RecordingHandler(request =>
        {
            body = request.Content!.ReadAsStringAsync().Result;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Running, Encoding.UTF8, "application/json") };
        });
        using var client = new AdminClient(() => new AdminEndpoint(1, "t"), handler);

        await client.PutBackupAsync(true, @"F:\備份", 12);

        using var sent = JsonDocument.Parse(body!);
        Assert.IsTrue(sent.RootElement.GetProperty("enabled").GetBoolean());
        Assert.AreEqual(@"F:\備份", sent.RootElement.GetProperty("folder").GetString());
        Assert.AreEqual(12, sent.RootElement.GetProperty("interval_hours").GetInt32());
    }

    [TestMethod]
    public void Backup_events_read_as_words()
    {
        Assert.AreEqual("備份", Display.Actor("backup"));
        Assert.AreEqual("backup", Inputs.EventActor("備份"));
        Assert.AreEqual("備份雲端資料夾", Display.KnownActions["folder_backup"]);
        Assert.AreEqual("改備份設定", Display.KnownActions["backup_settings"]);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request));
    }
}
