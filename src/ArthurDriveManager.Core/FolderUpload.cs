namespace ArthurDriveManager.Core;

public sealed record UploadSize(int Files, long Bytes);

/// <summary>
/// 把這台電腦上的檔案與資料夾，經過管理入口上傳到雲端資料夾裡的某個資料夾。
/// 同名的檔案照 overwrite 覆蓋或略過；同名的資料夾合併；資料夾裡面的捷徑連結不跟進去（免得繞圈）。
/// 從 UI 執行緒呼叫：這裡刻意不用 ConfigureAwait(false)，進度回呼回到同一個執行緒。
/// </summary>
public sealed class FolderUpload
{
    private static readonly IReadOnlyDictionary<string, FileEntry> Nothing =
        new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);

    private readonly AdminClient _admin;
    private readonly bool _overwrite;
    private int _index;

    public FolderUpload(AdminClient admin, bool overwrite)
    {
        _admin = admin;
        _overwrite = overwrite;
    }

    /// <summary>總共幾個檔案（進度顯示用，見 Measure）。</summary>
    public int Total { get; init; }

    /// <summary>(第幾個, 總共, 雲端的位置, 這個檔案送了幾成)。</summary>
    public Action<int, int, string, double>? Progress { get; init; }

    public int Uploaded { get; private set; }
    public long Bytes { get; private set; }
    public List<string> Skipped { get; } = new();
    public List<string> Failed { get; } = new();

    /// <summary>
    /// 一個一個上傳。服務不在了、或空間不夠（507）就整批停下來，丟 AdminException；
    /// 取消丟 OperationCanceledException。單一項目的問題記在 Skipped、Failed，繼續下一個。
    /// </summary>
    public Task RunAsync(
        IEnumerable<string> localPaths, string cloudFolder, IReadOnlyDictionary<string, FileEntry> existing, CancellationToken ct) =>
        UploadEntriesAsync(localPaths, cloudFolder, existing, top: true, ct);

    private async Task UploadEntriesAsync(
        IEnumerable<string> localPaths, string cloudFolder, IReadOnlyDictionary<string, FileEntry> existing, bool top,
        CancellationToken ct)
    {
        foreach (var local in localPaths)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(local));
            var cloud = Inputs.JoinPath(cloudFolder, name);
            existing.TryGetValue(name, out var same);
            if (Directory.Exists(local))
            {
                if (!top && IsLink(local))
                {
                    Skipped.Add($"/{cloud}（捷徑連結，不跟著進去）");
                    continue;
                }
                if (same is { IsDir: false })
                {
                    Skip($"/{cloud}（已經有同名的檔案）", Measure([local]).Files);
                    continue;
                }
                IReadOnlyDictionary<string, FileEntry> inner;
                try
                {
                    if (same is null)
                    {
                        await _admin.MkdirAsync(cloud, ct);
                        inner = Nothing;
                    }
                    else
                    {
                        inner = ByName((await _admin.FilesAsync(cloud, ct)).Entries ?? []);
                    }
                }
                catch (AdminException ex) when (ex.Status is not null and not 507)
                {
                    Failed.Add($"/{cloud}：{ex.Message}");
                    _index += Measure([local]).Files;
                    continue;
                }
                string[] children;
                try
                {
                    children = Directory.GetFileSystemEntries(local);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Failed.Add($"/{cloud}：讀不到這個資料夾（{ex.Message}）");
                    continue;
                }
                Array.Sort(children, StringComparer.OrdinalIgnoreCase);
                await UploadEntriesAsync(children, cloud, inner, top: false, ct);
            }
            else if (File.Exists(local))
            {
                if (same is { IsDir: true })
                {
                    Skip($"/{cloud}（已經有同名的資料夾）", 1);
                }
                else if (same is not null && !_overwrite)
                {
                    Skip($"/{cloud}（已經有同名的檔案）", 1);
                }
                else
                {
                    await UploadFileAsync(local, cloud, overwrite: same is not null, ct);
                }
            }
            else
            {
                Failed.Add($"{local}：找不到（可能已經被移走）");
            }
        }
    }

    private void Skip(string reason, int files)
    {
        Skipped.Add(reason);
        _index += files;
    }

    private async Task UploadFileAsync(string local, string cloud, bool overwrite, CancellationToken ct)
    {
        var index = ++_index;
        long size;
        try
        {
            size = new FileInfo(local).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failed.Add($"/{cloud}：讀不到這個檔案（{ex.Message}）");
            return;
        }
        Progress?.Invoke(index, Total, cloud, 0);
        var progress = new Progress<long>(sent => Progress?.Invoke(index, Total, cloud, size == 0 ? 1 : (double)sent / size));
        try
        {
            var result = await _admin.UploadAsync(cloud, local, overwrite, progress, ct);
            Uploaded++;
            Bytes += result.Size;
        }
        catch (AdminException ex) when (ex.Status is not null and not 507)
        {
            // 這個檔案被拒絕（例如名稱不被接受、剛好有人放了同名的）：記下來，繼續下一個。
            Failed.Add($"/{cloud}：{ex.Message}");
        }
        catch (AdminException ex) when (ex.Unreachable && ex.Code != "not_running")
        {
            // 連線斷了。服務還在的話，多半是它在讀內容之前就拒絕、回應跟著連線一起不見了：只算這個檔案失敗。
            if (ct.IsCancellationRequested || !await AliveAsync()) throw;
            Failed.Add($"/{cloud}：服務中斷了這個檔案的上傳（可能是名稱不被接受，或空間剛好不夠）");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failed.Add($"/{cloud}：讀不到這個檔案（{ex.Message}）");
        }
    }

    private async Task<bool> AliveAsync()
    {
        try
        {
            await _admin.PingAsync(TimeSpan.FromSeconds(3));
            return true;
        }
        catch (AdminException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------ 上傳之前

    public static Dictionary<string, FileEntry> ByName(IEnumerable<FileEntry> entries)
    {
        var byName = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries) byName.TryAdd(entry.Name, entry);
        return byName;
    }

    /// <summary>要上傳的檔案數與總大小，照上傳時同樣的規則（資料夾裡的捷徑連結不算）。讀不到的略過。</summary>
    public static UploadSize Measure(IEnumerable<string> localPaths)
    {
        var files = 0;
        long bytes = 0;

        void Walk(string path, bool top)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    if (!top && IsLink(path)) return;
                    foreach (var child in Directory.EnumerateFileSystemEntries(path)) Walk(child, top: false);
                }
                else if (File.Exists(path))
                {
                    files++;
                    bytes += new FileInfo(path).Length;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (var path in localPaths) Walk(path, top: true);
        return new UploadSize(files, bytes);
    }

    /// <summary>
    /// 上傳之前先照服務的規則（rules.check_space）算一次空間夠不夠。服務在讀內容之前拒絕時，
    /// 用戶端有時只看得到連線中斷、讀不到原因，所以能事先知道的先講清楚。夠的話回 null。
    /// </summary>
    public static string? SpaceProblem(UsageReport? usage, long incoming)
    {
        if (usage is null) return null;
        var left = usage.Quota - usage.Used - usage.Reserved;
        if (incoming > left)
        {
            return $"空間不夠：這次要上傳 {Formatting.Bytes(incoming)}，阿舍雲的空間上限 {usage.QuotaGb} GB 只剩 " +
                   $"{Formatting.Bytes(Math.Max(0, left))}。到「設定」調高上限，或先清出空間（垃圾桶也算在用量裡）。";
        }
        if (usage.DiskFree - usage.Reserved - incoming < usage.MinFree)
        {
            return $"硬碟的空間不夠：這次要上傳 {Formatting.Bytes(incoming)}，硬碟剩 {Formatting.Bytes(usage.DiskFree)}，" +
                   $"至少要留 {Formatting.Bytes(usage.MinFree)}（可以在「設定」調整）。";
        }
        return null;
    }

    /// <summary>path 就是 folder，或在 folder 裡面（兩個都是完整路徑，不分大小寫）。</summary>
    public static bool IsSameOrInside(string path, string folder)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        folder = Path.TrimEndingDirectorySeparator(folder);
        return string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
               || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>捷徑連結（symbolic link、junction）。OneDrive 的雲端檔案也是 reparse point，但不是連結，照常上傳。</summary>
    private static bool IsLink(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (IOException)
        {
            return true;
        }
    }
}
