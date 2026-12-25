using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ArthurDriveManager.Core;

/// <summary>管理入口的位址：埠號與這次啟動的權杖。服務每次啟動都不一樣。</summary>
public sealed record AdminEndpoint(int Port, string Token)
{
    // record 預設的 ToString 會把權杖印出來；位址會進紀錄與錯誤訊息，權杖不能跟著出去。
    public override string ToString() => $"127.0.0.1:{Port}";
}

/// <summary>管理入口回報的錯誤，或連不上管理入口。</summary>
public sealed class AdminException : Exception
{
    public AdminException(int? status, string code, string message, Exception? inner = null, string? suggestedName = null)
        : base(message, inner)
    {
        Status = status;
        Code = code;
        SuggestedName = suggestedName;
    }

    /// <summary>救回時原位置已經有同名的項目（exists）：服務建議的新名稱，例如「報告 (救回).docx」。</summary>
    public string? SuggestedName { get; }

    /// <summary>HTTP 狀態碼；根本沒拿到回應（服務沒在執行、連不上、逾時）時是 null。</summary>
    public int? Status { get; }

    /// <summary>服務給的錯誤代碼（例如 exists、quota_exceeded），或 not_running、unreachable、timeout、bad_response。</summary>
    public string Code { get; }

    public bool Unreachable => Status is null;
}

/// <summary>
/// 呼叫服務的管理入口（/admin/v1）。
/// 位址每次呼叫時才問一次（建構時給的是函式，不是值）：服務重新啟動後埠號與權杖都會換，
/// 先存起來的話，之後的呼叫會一直打到已經沒人在聽的舊埠號。
/// </summary>
public sealed class AdminClient : IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>重新計算用量、檢查（會實際從外面連一次公開入口）、第一次設定，可能要很久。</summary>
    public static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(10);

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private const int UploadChunk = 1 << 20;

    private readonly Func<AdminEndpoint?> _endpoint;
    private readonly HttpClient _http;
    private readonly string _userAgent;

    public AdminClient(Func<AdminEndpoint?> endpoint, HttpMessageHandler? handler = null, string version = "0")
    {
        _endpoint = endpoint;
        // 逾時由每次呼叫自己決定（見 SendAsync），HttpClient 本身不設。
        _http = new HttpClient(handler ?? CreateHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _userAgent = $"arthur-drive-manager/{version}";
    }

    private static SocketsHttpHandler CreateHandler() => new()
    {
        // 系統的代理伺服器設定不一定會略過 127.0.0.1；管理入口只在這台電腦上，不經過代理。
        UseProxy = false,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        // 比服務那邊閒置連線的逾時（60 秒）短，免得拿到一條對方已經關掉的連線。
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20),
    };

    public void Dispose() => _http.Dispose();

    // ------------------------------------------------------------ 服務

    public Task<Ping> PingAsync(TimeSpan? timeout = null, CancellationToken ct = default) =>
        SendAsync<Ping>(HttpMethod.Get, "/admin/v1/ping", timeout: timeout, ct: ct);

    public Task ShutdownAsync(TimeSpan? timeout = null, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/admin/v1/shutdown", timeout: timeout, ct: ct);

    public Task<Overview> OverviewAsync(CancellationToken ct = default) =>
        SendAsync<Overview>(HttpMethod.Get, "/admin/v1/overview", ct: ct);

    public Task<SetupResult> SetupAsync(string dataRoot, CancellationToken ct = default) =>
        SendAsync<SetupResult>(HttpMethod.Post, "/admin/v1/setup", new { data_root = dataRoot, create = true }, LongTimeout, ct);

    /// <summary>資料庫被清空時，從服務列出的備份還原。</summary>
    public Task<SetupResult> RestoreAsync(string name, CancellationToken ct = default) =>
        SendAsync<SetupResult>(HttpMethod.Post, "/admin/v1/restore", new { name }, LongTimeout, ct);

    // ------------------------------------------------------------ 設定

    public Task<SettingsReport> SettingsAsync(CancellationToken ct = default) =>
        SendAsync<SettingsReport>(HttpMethod.Get, "/admin/v1/settings", ct: ct);

    /// <summary>改設定。值可以是整數、字串、true/false、字串清單，或 null（清掉）。有一項不合就一項都不改。</summary>
    public Task<SettingsChange> PatchSettingsAsync(IReadOnlyDictionary<string, object?> changes, CancellationToken ct = default) =>
        SendAsync<SettingsChange>(HttpMethod.Patch, "/admin/v1/settings", changes, ct: ct);

    // ------------------------------------------------------------ 程式與金鑰

    public Task<AppList> AppsAsync(CancellationToken ct = default) =>
        SendAsync<AppList>(HttpMethod.Get, "/admin/v1/apps", ct: ct);

    public Task<AppRootCheck> CheckAppRootAsync(string name, string? root, CancellationToken ct = default) =>
        SendAsync<AppRootCheck>(HttpMethod.Get, "/admin/v1/apps/check" + Query(("name", name), ("root", root)), ct: ct);

    public Task<AppWithKey> AddAppAsync(string name, string? root, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(HttpMethod.Post, "/admin/v1/apps", new { name, root }, ct: ct);

    /// <summary>
    /// 允許或不允許程式從網際網路連。允許時一定要有空間上限：還沒設過的要一起給 quotaBytes，設過的給 null 就沿用。
    /// </summary>
    public Task<AppWithKey> SetAppPublicAsync(string name, bool allowed, long? quotaBytes = null, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(
            HttpMethod.Post, $"/admin/v1/apps/{Segment(name)}/{(allowed ? "public-on" : "public-off")}",
            allowed && quotaBytes is not null ? new { quota_bytes = quotaBytes } : null, ct: ct);

    /// <summary>設上限之前先看：程式現在的空間上限，與它的資料夾用了多少。</summary>
    public Task<AppSpace> AppSpaceAsync(string name, CancellationToken ct = default) =>
        SendAsync<AppSpace>(HttpMethod.Get, $"/admin/v1/apps/{Segment(name)}/quota", ct: ct);

    /// <summary>設程式的空間上限；null 是不設上限（允許從網際網路連的不能不設，服務會拒絕）。</summary>
    public Task<AppWithKey> SetAppQuotaAsync(string name, long? quotaBytes, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(HttpMethod.Put, $"/admin/v1/apps/{Segment(name)}/quota", new { quota_bytes = quotaBytes }, ct: ct);

    public Task<AppWithKey> SetAppEnabledAsync(string name, bool enabled, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(HttpMethod.Post, $"/admin/v1/apps/{Segment(name)}/{(enabled ? "enable" : "disable")}", ct: ct);

    public Task<AppWithKey> RotateKeyAsync(string name, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(HttpMethod.Post, $"/admin/v1/apps/{Segment(name)}/rotate-key", ct: ct);

    public Task<AppWithKey> RemoveAppAsync(string name, CancellationToken ct = default) =>
        SendAsync<AppWithKey>(HttpMethod.Delete, $"/admin/v1/apps/{Segment(name)}", ct: ct);

    // ------------------------------------------------------------ 清醒時段

    public Task<AwakeReport> AwakeAsync(CancellationToken ct = default) =>
        SendAsync<AwakeReport>(HttpMethod.Get, "/admin/v1/awake", ct: ct);

    /// <summary>換掉全部時段，例如 ["09:00-24:00"]；空清單代表沒有時段（不自動叫醒電腦）。</summary>
    public Task<AwakeReport> PutScheduleAsync(IReadOnlyList<string> windows, CancellationToken ct = default) =>
        SendAsync<AwakeReport>(HttpMethod.Put, "/admin/v1/schedule", new { windows }, ct: ct);

    public Task<AwakeReport> KeepAwakeUntilAsync(string time, CancellationToken ct = default) =>
        SendAsync<AwakeReport>(HttpMethod.Post, "/admin/v1/awake", new { action = "until", time }, ct: ct);

    public Task<AwakeReport> SleepNowAsync(CancellationToken ct = default) =>
        SendAsync<AwakeReport>(HttpMethod.Post, "/admin/v1/awake", new { action = "sleep_now" }, ct: ct);

    public Task<AwakeReport> ClearAwakeAsync(CancellationToken ct = default) =>
        SendAsync<AwakeReport>(HttpMethod.Post, "/admin/v1/awake", new { action = "clear" }, ct: ct);

    // ------------------------------------------------------------ 雲端資料夾的備份

    public Task<BackupStatus> BackupAsync(CancellationToken ct = default) =>
        SendAsync<BackupStatus>(HttpMethod.Get, "/admin/v1/backup", ct: ct);

    /// <summary>改備份設定。打開時一定要有備份位置（folder）；服務會在位置不存在時建立它（上一層要在）。</summary>
    public Task<BackupStatus> PutBackupAsync(bool enabled, string? folder, int intervalHours, CancellationToken ct = default) =>
        SendAsync<BackupStatus>(HttpMethod.Put, "/admin/v1/backup",
            new { enabled, folder = folder ?? "", intervalHours }, ct: ct);

    public Task<BackupStatus> RunBackupAsync(CancellationToken ct = default) =>
        SendAsync<BackupStatus>(HttpMethod.Post, "/admin/v1/backup/run", ct: ct);

    // ------------------------------------------------------------ 檔案

    public Task<FolderListing> FilesAsync(string path, CancellationToken ct = default) =>
        SendAsync<FolderListing>(HttpMethod.Get, "/admin/v1/files" + Query(("path", path)), ct: ct);

    public Task<JsonElement> MkdirAsync(string path, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/admin/v1/files/mkdir", new { path }, ct: ct);

    public Task<JsonElement> RenameAsync(string path, string name, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/admin/v1/files/rename", new { path, name }, ct: ct);

    public Task<JsonElement> MoveAsync(string path, string to, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/admin/v1/files/move", new { path, to }, ct: ct);

    public Task<DeleteResult> DeleteAsync(string path, CancellationToken ct = default) =>
        SendAsync<DeleteResult>(HttpMethod.Post, "/admin/v1/files/delete", new { path }, ct: ct);

    /// <summary>
    /// 把這台電腦上的檔案經過服務放進雲端資料夾（分享、垃圾桶、用量才會跟著動）。
    /// overwrite=false 時位置上已經有檔案就被拒絕（代碼 exists）。逾時只看「多久沒有進度」，不限總時間。
    /// </summary>
    public async Task<UploadResult> UploadAsync(
        string path, string localFile, bool overwrite, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        var endpoint = RequireEndpoint();
        await using var source = new FileStream(
            localFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, UploadChunk, useAsync: true);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(DefaultTimeout);
        using var request = NewRequest(HttpMethod.Put, endpoint, "/admin/v1/content/" + PathSegments(path));
        request.Content = new UploadContent(source, source.Length, sent =>
        {
            stall.CancelAfter(DefaultTimeout);
            progress?.Report(sent);
        });
        if (overwrite) request.Headers.Add("X-Arthur-Overwrite", "1");
        return await SendCoreAsync<UploadResult>(request, stall, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------ 分享、人員、連結

    public Task<ShareList> SharesAsync(CancellationToken ct = default) =>
        SendAsync<ShareList>(HttpMethod.Get, "/admin/v1/shares", ct: ct);

    public Task<ShareResult> AddShareAsync(string path, string email, string role, CancellationToken ct = default) =>
        SendAsync<ShareResult>(HttpMethod.Post, "/admin/v1/shares", new { path, email, role }, ct: ct);

    /// <summary>
    /// 一次把好幾個人加進「這個項目、這個權限」那一筆。emails 用半形逗號分隔。dryRun 時只算會怎樣、不寫入；
    /// 正式送出時服務全部檢查過才在一個交易裡寫入。
    /// </summary>
    public Task<ShareBatchResult> AddSharesAsync(string path, string emails, string role, bool dryRun, CancellationToken ct = default) =>
        SendAsync<ShareBatchResult>(
            HttpMethod.Post, "/admin/v1/shares/batch", new { path, emails, role, dry_run = dryRun }, ct: ct);

    public Task<ShareResult> SetShareRoleAsync(int id, string role, CancellationToken ct = default) =>
        SendAsync<ShareResult>(HttpMethod.Patch, $"/admin/v1/shares/{id}", new { role }, ct: ct);

    public Task<ShareResult> ReapplyShareAsync(int id, CancellationToken ct = default) =>
        SendAsync<ShareResult>(HttpMethod.Post, $"/admin/v1/shares/{id}/reapply", ct: ct);

    public Task<ShareResult> RemoveShareAsync(int id, CancellationToken ct = default) =>
        SendAsync<ShareResult>(HttpMethod.Delete, $"/admin/v1/shares/{id}", ct: ct);

    public Task<PeopleList> PeopleAsync(CancellationToken ct = default) =>
        SendAsync<PeopleList>(HttpMethod.Get, "/admin/v1/people", ct: ct);

    public Task<JsonElement> SetPersonDisabledAsync(string email, bool disabled, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, $"/admin/v1/people/{Segment(email)}/{(disabled ? "disable" : "enable")}", ct: ct);

    /// <summary>改這個人的名字（擁有者自己設的；空的＝不設，改顯示 Google 給的名字或信箱）。</summary>
    public Task<JsonElement> SetPersonNameAsync(string email, string? name, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Patch, $"/admin/v1/people/{Segment(email)}", new { display_name = name }, ct: ct);

    public Task<JsonElement> SignOutEverywhereAsync(string email, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"/admin/v1/people/{Segment(email)}/sessions", ct: ct);

    /// <summary>忘掉這個地址第一次登入時記下的 Google 帳號（同一個人換了帳號時用），並登出它所有的裝置。</summary>
    public Task<JsonElement> ResetIdentityAsync(string email, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"/admin/v1/people/{Segment(email)}/identity", ct: ct);

    public Task<JsonElement> SignOutAsync(int sessionId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"/admin/v1/sessions/{sessionId}", ct: ct);

    /// <summary>
    /// 一個項目的網址（#item=&lt;代號&gt;）：誰複製都一樣，打開時照每個人自己的權限算，所以可以直接給任何看得到它的人。
    /// 項目改名或搬移（在檔案總管也一樣）之後網址照樣能用。
    /// </summary>
    public Task<ItemAddress> ItemAddressAsync(string path, CancellationToken ct = default) =>
        SendAsync<ItemAddress>(HttpMethod.Post, "/admin/v1/items", new { path }, ct: ct);

    public Task<LinkList> LinksAsync(CancellationToken ct = default) =>
        SendAsync<LinkList>(HttpMethod.Get, "/admin/v1/links", ct: ct);

    /// <summary>
    /// 建立連結。days 是幾天後到期；null 代表不會到期。access 是 public（公開，不用登入，一定只能檢視）或
    /// signed_in（不公開，拿到連結再用 Google 帳號登入）。role 是 viewer 或 editor；editor 只給不公開的資料夾，
    /// 而且一定要有 quotaBytes（資料夾的上限）。
    /// </summary>
    public Task<LinkResult> AddLinkAsync(
        string path, int? days, string role = "viewer", long? quotaBytes = null, string access = "public",
        CancellationToken ct = default) =>
        SendAsync<LinkResult>(
            HttpMethod.Post, "/admin/v1/links",
            new { path, expires_days = days, role, quota_bytes = role == "editor" ? quotaBytes : null, access }, ct: ct);

    /// <summary>一起改公開／不公開與權限（改成公開時權限要是檢視）。</summary>
    public Task<LinkResult> SetLinkPermissionAsync(
        int id, string role, long? quotaBytes, string? access = null, CancellationToken ct = default) =>
        SendAsync<LinkResult>(
            HttpMethod.Patch, $"/admin/v1/links/{id}",
            access is null
                ? new { role, quota_bytes = role == "editor" ? quotaBytes : null }
                : (object)new { role, quota_bytes = role == "editor" ? quotaBytes : null, access }, ct: ct);

    public Task<LinkVisitors> LinkVisitorsAsync(int id, CancellationToken ct = default) =>
        SendAsync<LinkVisitors>(HttpMethod.Get, $"/admin/v1/links/{id}/visitors", ct: ct);

    public Task<LinkResult> SetLinkEnabledAsync(int id, bool enabled, CancellationToken ct = default) =>
        SendAsync<LinkResult>(HttpMethod.Post, $"/admin/v1/links/{id}/{(enabled ? "enable" : "disable")}", ct: ct);

    public Task<LinkResult> SetLinkExpiryAsync(int id, int? days, CancellationToken ct = default) =>
        SendAsync<LinkResult>(HttpMethod.Patch, $"/admin/v1/links/{id}", new { expires_days = days }, ct: ct);

    /// <summary>一組可以編輯的分享的空間上限（照組設）；null 是不設上限。只能檢視的組設數字會被拒絕。</summary>
    public Task<JsonElement> SetShareQuotaAsync(int groupId, long? quotaBytes, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Put, $"/admin/v1/share-groups/{groupId}/quota", new { quota_bytes = quotaBytes }, ct: ct);

    public Task<JsonElement> RemoveLinkAsync(int id, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"/admin/v1/links/{id}", ct: ct);

    // ------------------------------------------------------------ 垃圾桶、用量、紀錄、檢查

    public Task<JsonElement> PurgeAsync(string trashId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"/admin/v1/trash/{Segment(trashId)}", ct: ct);

    public Task<JsonElement> EmptyTrashAsync(CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/admin/v1/trash/empty", timeout: LongTimeout, ct: ct);

    /// <summary>垃圾桶的清單（包括檔案總管刪掉時留下的複本），附救回需要的狀態。</summary>
    public Task<DeletedReport> DeletedAsync(CancellationToken ct = default) =>
        SendAsync<DeletedReport>(HttpMethod.Get, "/admin/v1/deleted", ct: ct);

    /// <summary>
    /// 救回一項。原位置已經有同名的項目時：rename=false 丟 exists（附建議的新名稱），true 就用那個名稱救回。
    /// 救回會讓分享或連結跟著恢復時，restoreAccess 沒給（null）丟 access_will_return（訊息是現成的問句）；
    /// true 一起恢復，false 那些分享與連結維持停用。
    /// </summary>
    public Task<RestoreResult> RestoreDeletedAsync(string id, bool rename, bool? restoreAccess = null, CancellationToken ct = default) =>
        SendAsync<RestoreResult>(HttpMethod.Post, "/admin/v1/deleted/restore",
            new { id, rename, restore_access = restoreAccess }, ct: ct);

    /// <summary>從活動紀錄的一筆刪除（或蓋掉舊版本的上傳）救回。找不到對應的項目時，服務會說明原因（代碼 gone）。restoreAccess 同上。</summary>
    public Task<RestoreResult> RestoreEventAsync(long eventId, bool rename, bool? restoreAccess = null, CancellationToken ct = default) =>
        SendAsync<RestoreResult>(HttpMethod.Post, $"/admin/v1/events/{eventId}/restore",
            new { rename, restore_access = restoreAccess }, ct: ct);

    public Task<UsageReport> RescanAsync(CancellationToken ct = default) =>
        SendAsync<UsageReport>(HttpMethod.Post, "/admin/v1/usage/rescan", timeout: LongTimeout, ct: ct);

    public Task<EventList> EventsAsync(
        int limit = 100, long? before = null, string? actor = null, string? action = null, string? text = null,
        CancellationToken ct = default) =>
        SendAsync<EventList>(
            HttpMethod.Get,
            "/admin/v1/events" + Query(
                ("limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("before", before?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("actor", actor),
                ("action", action),
                ("q", text)),
            ct: ct);

    public Task<CheckResult> ChecksAsync(CancellationToken ct = default) =>
        SendAsync<CheckResult>(HttpMethod.Get, "/admin/v1/checks", timeout: LongTimeout, ct: ct);

    // ------------------------------------------------------------ 共用

    /// <summary>網址路徑裡的一段（程式名稱、電子郵件、垃圾桶編號）。</summary>
    internal static string Segment(string text) => Uri.EscapeDataString(text);

    /// <summary>雲端資料夾裡的位置（a/b/c）→ 網址路徑，每一段各自編碼。</summary>
    internal static string PathSegments(string path) =>
        string.Join("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Segment));

    internal static string Query(params (string Name, string? Value)[] items)
    {
        var parts = items
            .Where(item => item.Value is not null)
            .Select(item => $"{item.Name}={Uri.EscapeDataString(item.Value!)}")
            .ToList();
        return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
    }

    private AdminEndpoint RequireEndpoint() =>
        _endpoint() ?? throw new AdminException(null, "not_running", "阿舍雲服務沒有在執行");

    private HttpRequestMessage NewRequest(HttpMethod method, AdminEndpoint endpoint, string pathAndQuery)
    {
        var request = new HttpRequestMessage(method, new Uri($"http://127.0.0.1:{endpoint.Port}{pathAndQuery}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
        request.Headers.UserAgent.ParseAdd(_userAgent);
        return request;
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method, string pathAndQuery, object? body = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var endpoint = RequireEndpoint();
        using var request = NewRequest(method, endpoint, pathAndQuery);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? DefaultTimeout);
        return await SendCoreAsync<T>(request, limit, ct).ConfigureAwait(false);
    }

    private async Task<T> SendCoreAsync<T>(HttpRequestMessage request, CancellationTokenSource limit, CancellationToken caller)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new AdminException(null, "timeout", "阿舍雲服務一直沒有回應");
        }
        catch (HttpRequestException ex)
        {
            throw new AdminException(null, "unreachable", $"連不到阿舍雲服務的管理入口：{ex.Message}", ex);
        }

        using (response)
        {
            string text;
            try
            {
                text = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            {
                throw new AdminException(null, "timeout", "阿舍雲服務一直沒有回應");
            }
            catch (HttpRequestException ex)
            {
                throw new AdminException(null, "unreachable", $"讀服務的回應時斷線了：{ex.Message}", ex);
            }

            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                throw ErrorFrom(status, text);
            }
            try
            {
                return JsonSerializer.Deserialize<T>(string.IsNullOrEmpty(text) ? "{}" : text, Json)
                    ?? throw new JsonException("null");
            }
            catch (JsonException ex)
            {
                throw new AdminException(status, "bad_response", "看不懂服務的回應（阿舍雲管理與服務的版本可能不一致）", ex);
            }
        }
    }

    internal static AdminException ErrorFrom(int status, string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("error", out var code) && code.ValueKind == JsonValueKind.String
                && root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                var suggested = root.TryGetProperty("suggested_name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString()
                    : null;
                return new AdminException(status, code.GetString()!, message.GetString()!, suggestedName: suggested);
            }
        }
        catch (JsonException)
        {
        }
        var reason = status == (int)HttpStatusCode.NotFound ? "（阿舍雲管理與服務的版本可能不一致）" : "";
        return new AdminException(status, "http_error", $"服務回應 HTTP {status}{reason}");
    }

    /// <summary>上傳的內容：一段一段讀檔案送出，每送出一段就回報進度（順便延後「沒有進度」的逾時）。</summary>
    private sealed class UploadContent : HttpContent
    {
        private readonly Stream _source;
        private readonly long _length;
        private readonly Action<long> _sent;

        public UploadContent(Stream source, long length, Action<long> sent)
        {
            _source = source;
            _length = length;
            _sent = sent;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            var buffer = new byte[UploadChunk];
            long total = 0;
            int read;
            while ((read = await _source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                total += read;
                _sent(total);
            }
            if (total != _length)
            {
                // 讀的途中檔案被改了：送出去的長度跟標頭說的不一樣，服務會拒絕；這裡先講清楚原因。
                throw new IOException("上傳途中檔案大小變了，請等檔案存好再拖一次");
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }
}
