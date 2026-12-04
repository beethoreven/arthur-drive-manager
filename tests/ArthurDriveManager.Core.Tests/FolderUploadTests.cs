using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ArthurDriveManager.Core.Tests;

/// <summary>
/// 從檔案總管拖進來、或選資料夾上傳：同名、合併資料夾、捷徑連結、空間、單一檔案失敗與整批停下。
/// 服務用記憶體裡的假雲端代替（只做上傳會用到的建資料夾、列出資料夾、放檔案）。
/// </summary>
[TestClass]
public sealed class FolderUploadTests
{
    private sealed class FakeCloud : HttpMessageHandler
    {
        public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase) { "" };
        public Dictionary<string, long> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Calls { get; } = new();

        /// <summary>放到這些位置時，服務回應的錯誤。</summary>
        public Dictionary<string, (int Status, string Code)> Refuse { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>放到這些位置時，連線直接斷掉（服務在讀內容之前拒絕、回應跟著連線不見）。</summary>
        public HashSet<string> Drop { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool Alive { get; set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/admin/v1/ping")
            {
                if (!Alive) throw new HttpRequestException("refused");
                return Json(HttpStatusCode.OK, new { service = "arthur-drive", version = "0.1.0", state = "running", pid = 7 });
            }
            if (request.Method == HttpMethod.Post && path == "/admin/v1/files/mkdir")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var folder = body.RootElement.GetProperty("path").GetString()!;
                Calls.Add("mkdir " + folder);
                if (Folders.Contains(folder) || Files.ContainsKey(folder)) return Error(409, "exists");
                Folders.Add(folder);
                return Json(HttpStatusCode.OK, new { path = folder });
            }
            if (request.Method == HttpMethod.Get && path == "/admin/v1/files")
            {
                var folder = Uri.UnescapeDataString(request.RequestUri.Query["?path=".Length..]);
                Calls.Add("list " + folder);
                var entries = Folders.Where(item => item.Length > 0 && Inputs.ParentPath(item) == folder)
                    .Select(item => new { name = Inputs.NameOf(item), type = "dir", mtime = (string?)null, size = (long?)null, shares = 0, links = 0 })
                    .Concat(Files.Where(item => Inputs.ParentPath(item.Key) == folder)
                        .Select(item => new { name = Inputs.NameOf(item.Key), type = "file", mtime = (string?)null, size = (long?)item.Value, shares = 0, links = 0 }))
                    .ToList();
                return Json(HttpStatusCode.OK, new { type = "dir", path = folder, local_path = @"C:\cloud", shares = 0, links = 0, entries });
            }
            if (request.Method == HttpMethod.Put && path.StartsWith("/admin/v1/content/", StringComparison.Ordinal))
            {
                var cloud = Uri.UnescapeDataString(path["/admin/v1/content/".Length..]);
                var overwrite = request.Headers.Contains("X-Arthur-Overwrite");
                var bytes = await request.Content!.ReadAsByteArrayAsync(ct);
                Calls.Add((overwrite ? "replace " : "put ") + cloud);
                if (Refuse.TryGetValue(cloud, out var refusal)) return Error(refusal.Status, refusal.Code);
                if (Drop.Contains(cloud)) throw new HttpRequestException("connection reset");
                if (!overwrite && Files.ContainsKey(cloud)) return Error(409, "exists");
                var created = !Files.ContainsKey(cloud);
                Files[cloud] = bytes.LongLength;
                return Json(created ? HttpStatusCode.Created : HttpStatusCode.OK,
                    new { path = cloud, size = bytes.LongLength, sha256 = "x", mtime = (string?)null, state = created ? "created" : "replaced" });
            }
            return Error(404, "no_route");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

        private static HttpResponseMessage Error(int status, string code) =>
            new((HttpStatusCode)status)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { error = code, message = $"refused: {code}" }), Encoding.UTF8, "application/json"),
            };
    }

    private string _local = "";
    private FakeCloud _cloud = null!;
    private AdminClient _admin = null!;

    [TestInitialize]
    public void Setup()
    {
        _local = Path.Combine(Path.GetTempPath(), $"arthur-drive-upload-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_local);
        _cloud = new FakeCloud();
        _admin = new AdminClient(() => new AdminEndpoint(1, "t"), _cloud);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _admin.Dispose();
        DeleteTree(_local);
    }

    /// <summary>
    /// 遇到捷徑連結只拆連結、不跟進去。不能用 SearchOption.AllDirectories 列舉：它會跟著 junction 走，
    /// 指回上層的連結會讓它一直繞到路徑太長。
    /// </summary>
    private static void DeleteTree(string folder)
    {
        foreach (var child in Directory.EnumerateDirectories(folder))
        {
            if (new DirectoryInfo(child).LinkTarget is not null) Directory.Delete(child);
            else DeleteTree(child);
        }
        Directory.Delete(folder, recursive: true);
    }

    private string LocalFile(string relative, int size)
    {
        var path = Path.Combine(_local, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private string LocalFolder(string relative) => Directory.CreateDirectory(Path.Combine(_local, relative)).FullName;

    private IReadOnlyDictionary<string, FileEntry> Listing(string folder) =>
        FolderUpload.ByName(_admin.FilesAsync(folder).GetAwaiter().GetResult().Entries ?? []);

    [TestMethod]
    public async Task Files_and_folders_land_inside_the_target_folder()
    {
        // Step 1: 本機有「旅行」資料夾（一個檔案、一個子資料夾），雲端有「相片」
        LocalFile(@"旅行\a.txt", 3);
        LocalFile(@"旅行\照片\b.jpg", 5);
        _cloud.Folders.Add("相片");
        var progress = new List<(int Index, int Total, string Path)>();
        var upload = new FolderUpload(_admin, overwrite: false)
        {
            Total = 2,
            Progress = (index, total, path, fraction) => { if (fraction == 0) progress.Add((index, total, path)); },
        };

        // Step 2: 上傳到「相片」
        await upload.RunAsync([Path.Combine(_local, "旅行")], "相片", Listing("相片"), CancellationToken.None);

        // Step 3: 資料夾先建好再放檔案，進度照順序數
        CollectionAssert.AreEqual(
            new[] { "list 相片", "mkdir 相片/旅行", "put 相片/旅行/a.txt", "mkdir 相片/旅行/照片", "put 相片/旅行/照片/b.jpg" },
            _cloud.Calls);
        Assert.AreEqual(2, upload.Uploaded);
        Assert.AreEqual(8, upload.Bytes);
        Assert.AreEqual(0, upload.Skipped.Count + upload.Failed.Count, string.Join("\n", upload.Skipped.Concat(upload.Failed)));
        CollectionAssert.AreEqual(new[] { (1, 2, "相片/旅行/a.txt"), (2, 2, "相片/旅行/照片/b.jpg") }, progress);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task An_existing_folder_is_merged_and_same_names_follow_the_overwrite_choice(bool overwrite)
    {
        // Step 1: 雲端已經有「旅行」資料夾，裡面有 a.txt
        _cloud.Folders.Add("旅行");
        _cloud.Files["旅行/a.txt"] = 1;
        LocalFile(@"旅行\a.txt", 3);
        LocalFile(@"旅行\new.txt", 4);
        var upload = new FolderUpload(_admin, overwrite) { Total = 2 };

        // Step 2: 把本機的「旅行」拖進雲端的最上層
        await upload.RunAsync([Path.Combine(_local, "旅行")], "", Listing(""), CancellationToken.None);

        // Step 3: 不重建資料夾（列出裡面有什麼），同名的檔案照選擇覆蓋或略過
        Assert.IsFalse(_cloud.Calls.Any(call => call.StartsWith("mkdir", StringComparison.Ordinal)), string.Join("\n", _cloud.Calls));
        Assert.IsTrue(_cloud.Calls.Contains("list 旅行"), "The existing folder was not looked at before uploading into it.");
        Assert.IsTrue(_cloud.Calls.Contains("put 旅行/new.txt"));
        if (overwrite)
        {
            Assert.IsTrue(_cloud.Calls.Contains("replace 旅行/a.txt"), string.Join("\n", _cloud.Calls));
            Assert.AreEqual(3, _cloud.Files["旅行/a.txt"]);
            Assert.AreEqual(2, upload.Uploaded);
        }
        else
        {
            Assert.IsFalse(_cloud.Calls.Any(call => call.EndsWith("旅行/a.txt", StringComparison.Ordinal)), "A same-name file was sent anyway.");
            CollectionAssert.AreEqual(new[] { "/旅行/a.txt（已經有同名的檔案）" }, upload.Skipped);
            Assert.AreEqual(1, upload.Uploaded);
        }
    }

    [TestMethod]
    public async Task A_name_taken_by_the_other_kind_is_skipped_and_still_counted()
    {
        // Step 1: 雲端的 x 是資料夾、y 是檔案；本機剛好相反（y 裡面有兩個檔案）
        _cloud.Folders.Add("x");
        _cloud.Files["y"] = 1;
        var x = LocalFile("x", 1);
        LocalFile(@"y\1.txt", 1);
        LocalFile(@"y\2.txt", 1);
        var z = LocalFile("z.txt", 1);
        var indexes = new List<int>();
        var upload = new FolderUpload(_admin, overwrite: true)
        {
            Total = 4,
            Progress = (index, _, _, fraction) => { if (fraction == 0) indexes.Add(index); },
        };

        // Step 2: 一起上傳（就算選了覆蓋，也不拿檔案蓋資料夾、不拿資料夾蓋檔案）
        await upload.RunAsync([x, Path.Combine(_local, "y"), z], "", Listing(""), CancellationToken.None);

        // Step 3: 兩個都略過；略過的檔案也算進進度，最後一個是第 4 個
        CollectionAssert.AreEqual(new[] { "/x（已經有同名的資料夾）", "/y（已經有同名的檔案）" }, upload.Skipped);
        CollectionAssert.AreEqual(new[] { 4 }, indexes);
        Assert.AreEqual(1, upload.Uploaded);
    }

    [TestMethod]
    public async Task Links_inside_folders_are_not_followed()
    {
        // Step 1: 資料夾裡有一個指回自己的 junction（不跟過去的話會無限繞圈）
        LocalFile(@"top\file.txt", 2);
        var top = Path.Combine(_local, "top");
        MakeJunction(Path.Combine(top, "loop"), top);

        // Step 2: 先算大小，再上傳
        var size = FolderUpload.Measure([top]);
        var upload = new FolderUpload(_admin, overwrite: false) { Total = size.Files };
        await upload.RunAsync([top], "", Listing(""), CancellationToken.None);

        // Step 3: 連結本身記成略過，裡面不算也不送
        Assert.AreEqual(new UploadSize(1, 2), size);
        CollectionAssert.AreEqual(new[] { "/top/loop（捷徑連結，不跟著進去）" }, upload.Skipped);
        Assert.AreEqual(1, upload.Uploaded);
        Assert.IsFalse(_cloud.Calls.Any(call => call.Contains("loop", StringComparison.Ordinal)), string.Join("\n", _cloud.Calls));
    }

    [TestMethod]
    public async Task A_refused_file_is_recorded_and_the_rest_continue()
    {
        var files = new[] { LocalFile("a.txt", 1), LocalFile("b.txt", 1), LocalFile("c.txt", 1) };
        _cloud.Refuse["b.txt"] = (400, "bad_name");
        var upload = new FolderUpload(_admin, overwrite: false) { Total = 3 };

        await upload.RunAsync(files, "", Listing(""), CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "/b.txt：refused: bad_name" }, upload.Failed);
        Assert.AreEqual(2, upload.Uploaded);
        Assert.IsTrue(_cloud.Files.ContainsKey("c.txt"), "The batch stopped at the refused file.");
    }

    [TestMethod]
    public async Task No_space_stops_the_whole_batch()
    {
        var files = new[] { LocalFile("a.txt", 1), LocalFile("b.txt", 1), LocalFile("c.txt", 1) };
        _cloud.Refuse["b.txt"] = (507, "quota_exceeded");
        var upload = new FolderUpload(_admin, overwrite: false) { Total = 3 };

        var error = await Assert.ThrowsExactlyAsync<AdminException>(
            () => upload.RunAsync(files, "", Listing(""), CancellationToken.None));

        Assert.AreEqual(507, error.Status);
        Assert.AreEqual(1, upload.Uploaded);
        Assert.IsFalse(_cloud.Calls.Contains("put c.txt"), "Files after a full disk should not be tried one by one.");
    }

    [TestMethod]
    public async Task A_dropped_upload_fails_only_that_file_while_the_service_still_answers()
    {
        var files = new[] { LocalFile("a.txt", 1), LocalFile("b.txt", 1), LocalFile("c.txt", 1) };
        _cloud.Drop.Add("b.txt");
        var upload = new FolderUpload(_admin, overwrite: false) { Total = 3 };

        await upload.RunAsync(files, "", Listing(""), CancellationToken.None);

        Assert.AreEqual(1, upload.Failed.Count, string.Join("\n", upload.Failed));
        StringAssert.StartsWith(upload.Failed[0], "/b.txt：");
        Assert.AreEqual(2, upload.Uploaded);
    }

    [TestMethod]
    public async Task A_dropped_upload_stops_the_batch_when_the_service_is_gone()
    {
        var files = new[] { LocalFile("a.txt", 1), LocalFile("b.txt", 1), LocalFile("c.txt", 1) };
        _cloud.Drop.Add("b.txt");
        _cloud.Alive = false;
        var upload = new FolderUpload(_admin, overwrite: false) { Total = 3 };

        var error = await Assert.ThrowsExactlyAsync<AdminException>(
            () => upload.RunAsync(files, "", Listing(""), CancellationToken.None));

        Assert.IsTrue(error.Unreachable);
        Assert.IsFalse(_cloud.Calls.Contains("put c.txt"));
    }

    [TestMethod]
    public void Space_is_checked_with_the_same_rules_as_the_service()
    {
        const long gb = 1024L * 1024 * 1024;
        var usage = new UsageReport(Used: 99 * gb, Reserved: 0, Quota: 100 * gb, QuotaGb: 100, OverQuota: false,
            ScannedAt: null, DiskFree: 500 * gb, MinFree: 20 * gb, TrashCount: 0, TrashSize: 0);

        Assert.IsNull(FolderUpload.SpaceProblem(usage, 1 * gb), "Exactly filling the quota is allowed, as on the service.");
        StringAssert.StartsWith(FolderUpload.SpaceProblem(usage, 1 * gb + 1), "空間不夠");
        StringAssert.StartsWith(FolderUpload.SpaceProblem(usage with { Reserved = 1 }, 1 * gb), "空間不夠",
            "Uploads in progress are counted too.");
        var tightDisk = usage with { Used = 0, DiskFree = 21 * gb };
        Assert.IsNull(FolderUpload.SpaceProblem(tightDisk, 1 * gb));
        StringAssert.StartsWith(FolderUpload.SpaceProblem(tightDisk, 1 * gb + 1), "硬碟的空間不夠");
        Assert.IsNull(FolderUpload.SpaceProblem(null, 1000 * gb), "Without a usage report, leave it to the service.");
    }

    [TestMethod]
    [DataRow(@"C:\a\b", @"C:\a", true)]
    [DataRow(@"C:\a", @"C:\a\", true)]
    [DataRow(@"c:\A\B", @"C:\a", true)]
    [DataRow(@"C:\ab", @"C:\a", false)]
    [DataRow(@"C:\a", @"C:\a\b", false)]
    public void Same_or_inside(string path, string folder, bool expected)
    {
        Assert.AreEqual(expected, FolderUpload.IsSameOrInside(path, folder));
    }

    private static void MakeJunction(string link, string target)
    {
        // junction 不需要系統管理員（symbolic link 才需要）；.NET 沒有建 junction 的 API，借用 mklink。
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || !Directory.Exists(link)) Assert.Inconclusive("Could not create a junction on this machine.");
    }
}
