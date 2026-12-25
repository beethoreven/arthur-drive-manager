using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

/// <summary>
/// 接真的服務：用服務原始碼資料夾的 .venv 開一個服務（臨時的設定資料夾與雲端資料夾、系統挑的埠號、不管電源），
/// 經過看顧者啟動、經過管理入口把每一種資料都讀一次，最後請它停下來。
/// 確認畫面用的資料模型跟服務實際回的 JSON 對得上，看顧者對真的行程也照預期運作。
/// 要設 ARTHUR_DRIVE_LIVE_HOST_DIR（服務的原始碼資料夾）才會跑。
/// </summary>
[TestClass]
public sealed class LiveHostTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    [TestMethod]
    public async Task Every_admin_call_works_against_the_real_service()
    {
        var hostDir = Environment.GetEnvironmentVariable("ARTHUR_DRIVE_LIVE_HOST_DIR");
        if (string.IsNullOrEmpty(hostDir))
        {
            Assert.Inconclusive("Set ARTHUR_DRIVE_LIVE_HOST_DIR to the host source folder to run this test.");
            return;
        }
        // 不用 Path.GetTempPath()：它可能是 8.3 短檔名的寫法，服務會把位置換成完整的寫法，比對時對不上。
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", $"arthur-drive-live-{Guid.NewGuid():N}");
        var home = Path.Combine(root, "home");
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(root);
        var python = Path.Combine(hostDir, ".venv", "Scripts", "python.exe");
        var launcher = new ProcessHostLauncher(
            () => new HostCommand(
                python,
                ["-X", "utf8", "-m", "arthur_drive_host", "--home", home, "serve", "--port", "0", "--public-port", "0", "--no-power-management"],
                hostDir),
            new Dictionary<string, string?> { ["ARTHUR_DRIVE_HOST_HOME"] = null });
        var manager = new HostServiceManager(launcher);
        using var client = new AdminClient(() => manager.Endpoint, version: "test");
        try
        {
            // Step 1: 看顧者啟動服務，從輸出讀到管理入口
            manager.Start();
            await UntilAsync(() => manager.Status.State is HostState.Running or HostState.Failed, "The service did not start.");
            Assert.AreEqual(HostState.Running, manager.Status.State, string.Join("\n", manager.Status.RecentErrors));
            Assert.AreEqual("setup_required", manager.Status.ServiceState);
            var runtime = RuntimeFile.TryRead(new HostHome(home).RuntimePath);
            Assert.AreEqual(manager.Endpoint, runtime?.Endpoint, "runtime.json does not hold the token the manager gave the service.");

            // Step 2: 第一次設定
            var before = await client.OverviewAsync();
            Assert.AreEqual("setup_required", before.State);
            Assert.IsNull(before.Usage);
            var setup = await client.SetupAsync(data);
            Assert.AreEqual("running", setup.State);
            Assert.IsNotNull(setup.Ports.Private);
            await UntilAsync(() => manager.Status.ServiceState == "running", "The service did not announce its new state after setup.");

            // Step 3: 程式與金鑰
            var app = await client.AddAppAsync("diary", null);
            Assert.IsTrue(app.Key?.Length > 20, "No key came back for a new app.");
            Assert.AreEqual("apps/diary", app.App.Root);
            var rotated = await client.RotateKeyAsync("diary");
            Assert.AreNotEqual(app.Key, rotated.Key);
            Assert.IsFalse(rotated.App.Public, "A new app should not be allowed on the public entrance.");
            var noLimit = await Assert.ThrowsExactlyAsync<AdminException>(() => client.SetAppPublicAsync("diary", true));
            Assert.AreEqual(400, noLimit.Status, "允許從網際網路連的一定要有空間上限");
            Assert.AreEqual(0L, (await client.AppSpaceAsync("diary")).UsedBytes);
            var allowed = (await client.SetAppPublicAsync("diary", true, 1L << 30)).App;
            Assert.IsTrue(allowed.Public);
            Assert.AreEqual(1L << 30, allowed.QuotaBytes);
            Assert.AreEqual(2L << 30, (await client.SetAppQuotaAsync("diary", 2L << 30)).App.QuotaBytes);
            Assert.AreEqual("已停用", (await client.SetAppEnabledAsync("diary", false)).App.StatusText);
            Assert.AreEqual(1, (await client.AppsAsync()).Apps.Count);

            // Step 4: 檔案（含拖放上傳、同名、覆蓋）
            await client.MkdirAsync("相片/2026");
            var local = Path.Combine(root, "a.txt");
            await File.WriteAllTextAsync(local, "first");
            var created = await client.UploadAsync("相片/2026/a.txt", local, overwrite: false);
            Assert.AreEqual("created", created.State);
            var exists = await Assert.ThrowsExactlyAsync<AdminException>(() => client.UploadAsync("相片/2026/a.txt", local, overwrite: false));
            Assert.AreEqual("exists", exists.Code);
            await File.WriteAllTextAsync(local, "second version");
            long reported = 0;
            var replaced = await client.UploadAsync("相片/2026/a.txt", local, overwrite: true, new Progress<long>(sent => reported = sent));
            Assert.AreEqual("replaced", replaced.State);
            Assert.AreEqual(14, replaced.Size);
            var folder = await client.FilesAsync("相片/2026");
            Assert.AreEqual("a.txt", folder.Entries!.Single().Name);
            Assert.IsFalse(folder.Entries!.Single().ShowInsteadOfOpen);
            Assert.IsTrue(
                string.Equals(Path.Combine(data, "相片", "2026"), folder.LocalPath, StringComparison.OrdinalIgnoreCase), folder.LocalPath);
            var file = await client.FilesAsync("相片/2026/a.txt");
            Assert.AreEqual("file", file.Type);
            Assert.IsNull(file.Entries);
            await client.RenameAsync("相片/2026/a.txt", "b.txt");
            await client.MkdirAsync("文件");
            await client.MoveAsync("相片/2026/b.txt", "文件");
            Assert.AreEqual("b.txt", (await client.FilesAsync("文件")).Entries!.Single().Name);

            // Step 5: 分享、人員、連結
            await client.PatchSettingsAsync(new Dictionary<string, object?>
            {
                ["owner_email"] = "me@example.com",
                ["web_url"] = "https://someone.github.io/",
            });
            var share = (await client.AddShareAsync("相片", "friend@example.com", "viewer")).Share;
            var second = (await client.AddShareAsync("相片", "other@example.com", "viewer")).Share;
            Assert.AreEqual(share.GroupId, second.GroupId, "同一個項目、同一個權限是同一筆");
            Assert.AreEqual(share.Url, second.Url);
            var address = await client.ItemAddressAsync("相片");
            Assert.AreEqual($"https://someone.github.io/#item={address.Item}", address.Url, "檔案頁「複製網址」");
            Assert.AreEqual(address.Url, share.Url, "分享的網址就是那個項目的網址");
            Assert.AreEqual(address.Item, (await client.ItemAddressAsync("相片")).Item, "同一個項目同一個代號");
            Assert.AreNotEqual(address.Item, (await client.ItemAddressAsync("文件/b.txt")).Item);
            await client.SetPersonNameAsync("other@example.com", "另一位");
            var grouped = (await client.SharesAsync()).Groups!.Single();
            Assert.AreEqual("friend@example.com、另一位", grouped.MembersText);
            var preview = await client.AddSharesAsync("相片", "x1@example.com,\n x2@example.com, bad, friend@example.com", "viewer", dryRun: true);
            CollectionAssert.AreEqual(new[] { "x1@example.com", "x2@example.com" }, preview.Added);
            CollectionAssert.AreEqual(new[] { "friend@example.com" }, preview.Already);
            CollectionAssert.AreEqual(new[] { "bad" }, preview.Invalid);
            var added = await client.AddSharesAsync("相片", "x1@example.com, x2@example.com", "viewer", dryRun: false);
            Assert.AreEqual(share.Url, added.Url, "加進同一筆、同一條網址");
            foreach (var extra in (await client.SharesAsync()).Shares.Where(s => s.Email.StartsWith("x", StringComparison.Ordinal)))
            {
                await client.RemoveShareAsync(extra.Id);
            }
            await client.RemoveShareAsync(second.Id);
            Assert.AreEqual("檢視", share.RoleText);
            Assert.AreEqual("編輯", (await client.SetShareRoleAsync(share.Id, "editor")).Share.RoleText);
            var shares = await client.SharesAsync();
            Assert.AreEqual("https://someone.github.io/", shares.WebUrl);
            var people = await client.PeopleAsync();
            CollectionAssert.AreEqual(
                new[] { "me@example.com", "friend@example.com", "other@example.com" }, people.People.Select(p => p.Email).ToArray());
            Assert.AreEqual("另一位", people.People[2].NameText);
            Assert.AreEqual("1 筆分享", people.People[1].StatusText);
            await client.SetPersonDisabledAsync("friend@example.com", true);
            Assert.IsTrue((await client.PeopleAsync()).People[1].Disabled);
            var link = (await client.AddLinkAsync("文件/b.txt", 7)).Link;
            Assert.IsTrue(link.Url!.StartsWith("https://someone.github.io/#link=", StringComparison.Ordinal), link.Url);
            Assert.IsNotNull(link.ExpiresAt);
            Assert.IsNull((await client.SetLinkExpiryAsync(link.Id, null)).Link.ExpiresAt);
            Assert.AreEqual("已停用", (await client.SetLinkEnabledAsync(link.Id, false)).Link.StatusText);
            var publicEditor = await Assert.ThrowsExactlyAsync<AdminException>(
                () => client.AddLinkAsync("文件", null, "editor", 20L * 1024 * 1024));
            Assert.AreEqual(400, publicEditor.Status, "公開的連結不能編輯");
            var inbox = (await client.AddLinkAsync("文件", null, "editor", 20L * 1024 * 1024, "signed_in")).Link;
            Assert.IsTrue(inbox.Editable && inbox.SignedIn && inbox.QuotaBytes == 20L * 1024 * 1024 && inbox.UsedBytes > 0, inbox.PermissionText);
            Assert.AreEqual(0, (await client.LinkVisitorsAsync(inbox.Id)).Visitors.Count);
            var toPublic = (await client.SetLinkPermissionAsync(inbox.Id, "viewer", null, "public")).Link;
            Assert.AreEqual("檢視", toPublic.PermissionText);
            Assert.IsFalse(toPublic.SignedIn);
            await client.RemoveLinkAsync(inbox.Id);
            Assert.AreEqual(1, (await client.LinksAsync()).Links.Count);
            var listed = await client.FilesAsync("");
            Assert.AreEqual(1, listed.Entries!.Single(entry => entry.Name == "相片").Shares);

            // Step 6: 刪除與垃圾桶
            var deleted = await client.DeleteAsync("文件/b.txt");
            var trash = await client.DeletedAsync();
            Assert.AreEqual(2, trash.Items.Count, "Expected the overwritten version and the deleted file in the trash.");
            Assert.AreEqual(0, trash.RetentionDays, "垃圾桶預設不自動清");
            Assert.IsTrue(trash.Items.Any(item => item.Id == "trash:" + deleted.TrashId));
            var deleteEvent = (await client.EventsAsync(action: "delete")).Events.First();
            var restoredFromLog = await client.RestoreEventAsync(deleteEvent.Id, rename: false);
            Assert.AreEqual("文件/b.txt", restoredFromLog.Path);
            deleted = await client.DeleteAsync("文件/b.txt");
            CollectionAssert.AreEquivalent(new[] { "被新版本蓋掉", "刪除" }, trash.Items.Select(item => item.ReasonText).ToArray());
            await client.RestoreDeletedAsync("trash:" + deleted.TrashId, rename: false);
            Assert.AreEqual(1, (await client.DeletedAsync()).Items.Count);
            await client.EmptyTrashAsync();
            Assert.AreEqual(0, (await client.DeletedAsync()).Items.Count);

            // Step 7: 設定、清醒時段、用量、紀錄、檢查
            var settings = await client.SettingsAsync();
            Assert.AreEqual(500, settings.Values["quota_gb"].GetInt32());
            Assert.AreEqual(100, settings.Limits["quota_gb"].Min);
            Assert.AreEqual(1000, settings.Limits["quota_gb"].Max);
            var change = await client.PatchSettingsAsync(new Dictionary<string, object?> { ["quota_gb"] = 600 });
            CollectionAssert.AreEqual(new[] { "quota_gb" }, change.Changed);
            var badQuota = await Assert.ThrowsExactlyAsync<AdminException>(
                () => client.PatchSettingsAsync(new Dictionary<string, object?> { ["quota_gb"] = 5000 }));
            Assert.AreEqual(400, badQuota.Status);
            var awake = await client.PutScheduleAsync(Inputs.ScheduleWindows("08:00 – 23:30"));
            Assert.AreEqual("08:00–23:30", awake.Windows.Single().Text);
            Assert.IsTrue(awake.Managed, "The awake manager did not start with the storage.");
            await client.KeepAwakeUntilAsync("02:00");
            await client.ClearAwakeAsync();
            var backupOff = await client.BackupAsync();
            Assert.IsFalse(backupOff.Enabled, "備份預設關閉");
            var noFolder = await Assert.ThrowsExactlyAsync<AdminException>(() => client.PutBackupAsync(true, null, 1));
            Assert.AreEqual(400, noFolder.Status, "打開備份一定要有備份位置");
            var backupFolder = Path.Combine(root, "backup");
            var backupOn = await client.PutBackupAsync(true, backupFolder, 2);
            Assert.IsTrue(backupOn.Enabled && Directory.Exists(backupFolder));
            await client.RunBackupAsync();
            var filesDir = Path.Combine(backupFolder, backupOn.FilesDir);
            bool AnyCopied() => Directory.Exists(filesDir) && Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories).Any();
            for (var waited = 0; waited < 100 && !AnyCopied(); waited++) await Task.Delay(100);
            Assert.IsTrue(AnyCopied(), "立即備份沒有把雲端資料夾的檔案複製過去");
            var usage = await client.RescanAsync();
            Assert.AreEqual(600, usage.QuotaGb);
            Assert.IsNotNull(usage.ScannedAt);
            var events = await client.EventsAsync(limit: 100);
            Assert.IsTrue(events.Events.Any(item => item.Action == "upload" && item.ActorText == "阿舍雲管理"));
            Assert.IsTrue(events.Events.All(item => item.ActionText.Length > 0 && item.AtText.Length > 0));
            var shareEvents = await client.EventsAsync(action: "share_add");
            Assert.AreEqual(4, shareEvents.Events.Count, "每加一個人記一筆（兩個單獨加的、一批兩個）");
            var checks = await client.ChecksAsync();
            Assert.IsTrue(checks.Items.Count >= 3);
            Assert.IsTrue(checks.Items.All(item => item.Mark.Length == 1 && item.Name.Length > 0));

            var overview = await client.OverviewAsync();
            Assert.AreEqual("running", overview.State);
            Assert.AreEqual(1, overview.Counts.Shares);
            Assert.IsNotNull(overview.LastChecks, "The overview does not remember the last checks.");
            Assert.IsTrue(string.Equals(Path.GetFullPath(data), overview.DataRoot, StringComparison.OrdinalIgnoreCase), overview.DataRoot);
        }
        finally
        {
            // Step 8: 請服務停下來（不是強制結束），它收尾時會刪掉 runtime.json
            await manager.StopAsync();
            Assert.AreEqual(HostState.Stopped, manager.Status.State);
            Assert.IsNull(manager.Status.Message, manager.Status.Message);
            Assert.IsFalse(File.Exists(new HostHome(home).RuntimePath), "The service did not clean up runtime.json: it was probably killed.");
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task UntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail(message);
            await Task.Delay(100);
        }
    }
}
