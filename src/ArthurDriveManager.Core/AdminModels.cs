using System.Text.Json;

namespace ArthurDriveManager.Core;

// 管理入口（/admin/v1）回傳的資料。欄位名稱照服務的 JSON（snake_case，見 AdminClient.Json）。
// 後面接的唯讀屬性（…Text）是給畫面顯示的，序列化時用不到。

public sealed record Ping(string Service, string Version, string State, int Pid);

public sealed record Ports(int? Admin, int? Private, int? Public);

public sealed record TimeWindow(string Start, string End)
{
    public string Text => $"{Start}–{End}";
}

public sealed record AwakeReport(
    List<TimeWindow> Windows,
    DateTimeOffset? KeepAwakeUntil,
    DateTimeOffset? SkipUntil,
    bool Hold,
    List<string> Reasons,
    DateTimeOffset? CurrentWindowEnd,
    DateTimeOffset? NextWake,
    bool Managed,
    bool? WakeSupported,
    int? Transfers)
{
    public string HoldText => Hold
        ? $"撐住不睡（{string.Join("、", Reasons.Select(Display.AwakeReason))}）"
        : "放手，電腦照平常的設定睡眠";
}

public sealed record UsageReport(
    long Used,
    long Reserved,
    long Quota,
    int QuotaGb,
    bool OverQuota,
    DateTimeOffset? ScannedAt,
    long DiskFree,
    long MinFree,
    int? TrashCount,
    long? TrashSize)
{
    public double Fraction => Quota <= 0 ? 0 : Math.Min(1.0, (double)Used / Quota);
    public string Text => $"{Formatting.Bytes(Used)} / {QuotaGb} GB";
}

public sealed record PublicInfo(bool Enabled, bool GoogleClientId, string? OwnerEmail, string? WebUrl);

public sealed record EventItem(
    long Id, DateTimeOffset At, string Actor, string Action, string? Path, Dictionary<string, JsonElement>? Detail,
    string? ActorName = null)
{
    public string AtText => Formatting.LocalTime(At);
    /// <summary>操作者：有信箱的（網頁、不公開連結）顯示那個人的名字，信箱在提示文字（Actor）裡。</summary>
    public string ActorText => Display.Actor(Actor, ActorName, AppOs);
    public string ActionText => Display.EventAction(Action);

    /// <summary>從阿舍雲端硬碟 App 來的：App 的系統（沒寫就是空字串）；不是 App 是 null。</summary>
    public string? AppOs =>
        Detail is not null && Detail.TryGetValue("via", out var via) && via.ValueKind == JsonValueKind.String && via.GetString() == "app"
            ? Detail.TryGetValue("app_os", out var os) && os.ValueKind == JsonValueKind.String ? os.GetString() ?? "" : ""
            : null;
    public string DetailText => Display.EventDetail(Detail);
    public bool FromExplorer => Actor == "explorer";

    /// <summary>
    /// 這一筆旁邊要不要給「救回」：刪除（經過阿舍雲或在檔案總管），以及蓋掉了舊版本的上傳。
    /// 找不找得到對應的項目由服務判斷，找不到時會說明原因。
    /// </summary>
    public bool CanRestore => Action switch
    {
        "delete" => true,
        "delete_many" => FromExplorer,
        "upload" => Detail is not null && Detail.TryGetValue("trash_id", out var id) && id.ValueKind == JsonValueKind.String,
        _ => false,
    };
}

public sealed record CheckItem(string Name, bool? Ok, string Detail, string? Fix)
{
    public string Mark => Ok switch { true => "✓", false => "✗", null => "!" };
}

public sealed record CheckResult(DateTimeOffset CheckedAt, List<CheckItem> Items)
{
    /// <summary>「1 項要處理，2 項要留意」或「5 項全部通過」。總覽與檢查頁用同一個說法。</summary>
    public string Verdict
    {
        get
        {
            var failed = Items.Count(item => item.Ok == false);
            var notes = Items.Count(item => item.Ok is null);
            if (failed == 0 && notes == 0) return $"{Items.Count} 項全部通過";
            var parts = new List<string>();
            if (failed > 0) parts.Add($"{failed} 項要處理");
            if (notes > 0) parts.Add($"{notes} 項要留意");
            return string.Join("，", parts);
        }
    }
}

public sealed record Counts(int Apps, int AppsEnabled, int? Shares, int? SharesDisabled, int? Links, int? People);

public sealed record Overview(
    string Service,
    string Version,
    int Protocol,
    string State,
    string? SetupProblem,
    int Pid,
    DateTimeOffset? StartedAt,
    string Home,
    string? DataRoot,
    Ports Ports,
    AwakeReport Awake,
    PublicInfo Public,
    List<EventItem> RecentEvents,
    CheckResult? LastChecks,
    Counts Counts,
    UsageReport? Usage,
    List<BackupCandidate>? RestoreCandidates = null);

/// <summary>資料庫被清空時可以拿來還原的備份（服務列的，新的在前）。</summary>
public sealed record BackupCandidate(string Name, DateTimeOffset TakenAt, string DataRoot, int Apps, int Shares, int Links);

/// <summary>
/// setup 與從備份還原的回應。從備份還原時多帶：SessionsCleared（所有人都要重新登入）、
/// ActiveShares／ActiveLinks（還原後開著的分享與連結；備份之後才收回的，在備份裡還開著）。
/// </summary>
public sealed record SetupResult(
    string State, string? DataRoot, Ports Ports,
    bool SessionsCleared = false, int? ActiveShares = null, int? ActiveLinks = null,
    List<string>? ActivePeople = null, List<string>? ActiveApps = null)
{
    /// <summary>名單最多列幾個，其餘只說還有幾個。</summary>
    private const int NamesShown = 10;

    /// <summary>從備份還原之後要給擁有者看的提示；不是還原的回應（或舊版服務）就是 null。
    /// 還能用的人員與程式金鑰也列出來（舊版服務沒有這兩欄，就只顯示前一段）：從較舊的每日備份還原時，之後才停用的人、
    /// 停用或換掉的金鑰會回到備份時的樣子（使用者 2026-12-18 決定只提醒、不自動停用）。</summary>
    public string? RestoreNotice
    {
        get
        {
            if (!SessionsCleared) return null;
            var text = "已從備份還原。所有人都要重新登入。備份之後才收回的分享"
                       + $"（{ActiveShares ?? 0} 筆）和連結（{ActiveLinks ?? 0} 條）在備份裡還開著，請到分享、連結頁確認。";
            if (ActivePeople is null && ActiveApps is null) return text;
            return text
                   + "\n\n目前可以用的人員：" + Names(ActivePeople)
                   + "\n目前可以用的程式金鑰：" + Names(ActiveApps)
                   + "\n\n備份之後才停用的人、停用或換掉的程式金鑰，在這份備份裡還是可以用的。不該用的，請到人員、程式頁停用。";
        }
    }

    private static string Names(List<string>? names) => names switch
    {
        null or [] => "（沒有）",
        { Count: <= NamesShown } => string.Join("、", names),
        _ => string.Join("、", names.Take(NamesShown)) + $"……共 {names.Count} 個",
    };
}

// ---------------------------------------------------------------- 設定

public sealed record SettingLimit(int Min, int Max, int Default, string Label);

public sealed record SettingsReport(
    Dictionary<string, JsonElement> Values,
    Dictionary<string, SettingLimit> Limits,
    List<string> RestartSettings);

public sealed record SettingsChange(List<string> Changed, List<string> RestartRequired, List<string> Notes);

// ---------------------------------------------------------------- 程式

public sealed record AppInfo(
    string Name,
    string Root,
    string KeyHint,
    DateTimeOffset CreatedAt,
    bool Enabled,
    DateTimeOffset? DisabledAt,
    DateTimeOffset? LastSeenAt,
    string? LastClient,
    bool Public = false,
    DateTimeOffset? PublicAt = null,
    long? QuotaBytes = null,
    long? UsedBytes = null)
{
    public string StatusText => Enabled ? "使用中" : "已停用";
    /// <summary>能不能從網際網路（公開入口）連；不允許的只能走私人入口（Tailscale）。</summary>
    public string PublicText => Public ? "允許" : "不允許";
    /// <summary>允許從網際網路連、卻沒有空間上限：這個規定之前就允許的程式，照常能用，但應該設一個。</summary>
    public bool NeedsQuota => Public && QuotaBytes is null;
    /// <summary>「空間」欄：用了多少／上限。</summary>
    public string QuotaText => QuotaBytes is { } quota
        ? $"{Formatting.Bytes(UsedBytes ?? 0)} / {Formatting.Bytes(quota)}"
        : NeedsQuota ? "沒有上限，請設定" : "不設上限";
    /// <summary>照上限排序用：不設上限排在最大。</summary>
    public long QuotaSortKey => QuotaBytes ?? long.MaxValue;
    public string RootText => "/" + Root;
    public string LastSeenText => Formatting.LocalTime(LastSeenAt, "還沒連線過");
    public string KeyText => $"{KeyHint}…";
}

public sealed record AppList(List<AppInfo> Apps);

public sealed record AppWithKey(AppInfo App, string? Key);

/// <summary>程式的空間：上限（null 是不設上限），與它的資料夾現在用了多少（加上從那裡刪掉、還在垃圾桶的）。</summary>
public sealed record AppSpace(long? QuotaBytes, long UsedBytes);

public sealed record AppRootOverlap(string Name, string Root);

/// <summary>新增程式之前看根資料夾：裡面已經有幾個項目、跟哪些程式的根資料夾重疊。</summary>
public sealed record AppRootCheck(string Root, int Items, List<AppRootOverlap> Overlaps)
{
    /// <summary>要先問過才建立的原因；沒有就是空的。</summary>
    public string Warning
    {
        get
        {
            var reasons = new List<string>();
            if (Items > 0)
                reasons.Add($"/{Root} 裡已經有 {Items} 個項目（例如刪掉的程式留下的檔案）：新的程式全部讀得到、改得到。");
            if (Overlaps.Count > 0)
                reasons.Add("跟這些程式的資料夾重疊，彼此讀得到、改得到對方的檔案：" +
                            string.Join("、", Overlaps.Select(o => $"{o.Name}（/{o.Root}）")) + "。");
            return string.Join("\n\n", reasons);
        }
    }
}

// ---------------------------------------------------------------- 檔案

public sealed record FileEntry(
    string Name,
    string Type,
    DateTimeOffset? Mtime,
    long? Size,
    int Shares,
    int Links,
    string? TypeName = null,
    int PublicLinks = 0,
    int SignedInLinks = 0,
    List<string>? ShareNames = null,
    bool? Risky = null)
{
    public bool IsDir => Type == "dir";
    /// <summary>
    /// 按「開啟」時不直接打開，改成在檔案總管裡顯示。雲端資料夾裡的檔案可能是別人放的：打開就會執行、是捷徑、或看起來
    /// 可以跟別的東西一模一樣的，由你自己決定要不要打開。哪些算是由服務判斷（跟它擋別人上傳的是同一份清單，這裡
    /// 不另外寫一份）；服務沒說的話當作是。
    /// </summary>
    public bool ShowInsteadOfOpen => !IsDir && Risky != false;
    /// <summary>檔案總管「類型」欄的那個字（服務算好的，例如「PDF 文件」）。舊版的服務沒給時自己猜一個。</summary>
    public string TypeText => TypeName ?? (IsDir ? "資料夾" : "檔案");
    public string SizeText => IsDir ? "" : Formatting.Bytes(Size ?? 0);
    public string MtimeText => Formatting.LocalTime(Mtime);
    /// <summary>
    /// Segoe MDL2 Assets 的圖示：橫的資料夾（F12B）、摺角的文件（E7C3）。
    /// 不用 E8B7：它在 Windows 10 是直立的資料夾，看起來像手機。
    /// </summary>
    public string Glyph => IsDir ? "\uF12B" : "\uE7C3";
    // 舊版的服務只給連結的總數（沒有分公開、不公開）：當成公開的。
    public string SharingText =>
        Display.SharingBadge(Shares, PublicLinks + SignedInLinks == 0 ? Links : PublicLinks, SignedInLinks, ShareNames);
}

public sealed record FolderListing(
    string Type,
    string Path,
    string LocalPath,
    int Shares,
    int Links,
    List<FileEntry>? Entries,
    long? Size,
    DateTimeOffset? Mtime);

public sealed record UploadResult(string Path, long Size, string Sha256, DateTimeOffset? Mtime, string State);

public sealed record DeleteResult(string Path, string Kind, long Size, string TrashId);

// ---------------------------------------------------------------- 分享、人員、連結

public sealed record ShareInfo(
    int Id,
    string Path,
    string Name,
    string Kind,
    string Email,
    string Role,
    DateTimeOffset CreatedAt,
    bool Active,
    DateTimeOffset? DisabledAt,
    string? DisabledReason,
    string? DisabledReasonText,
    string? Url,
    int? GroupId = null,
    string? PersonName = null)
{
    /// <summary>顯示的名字：擁有者設的 > Google 登入時拿到的 > 信箱（服務算好的）。</summary>
    public string Who => string.IsNullOrEmpty(PersonName) ? Email : PersonName;
    public string RoleText => Display.Role(Role);
    public string StatusText => Active ? "使用中" : $"已停用：{DisabledReasonText ?? DisabledReason}";
    public string PathText => "/" + Path;
    public string CreatedText => Formatting.LocalTime(CreatedAt);
}

/// <summary>
/// 一筆分享：同一個項目、同一個權限，對象可以有好幾個人，共用一條網址（#space=s&lt;組的編號&gt;）。
/// 每個成員仍可以個別收回；移除最後一個人＝收回整筆。
/// </summary>
public sealed record ShareGroupInfo(
    int? Id,
    string Path,
    string Name,
    string Kind,
    string Role,
    string? Url,
    DateTimeOffset CreatedAt,
    bool Active,
    string MembersText,
    List<ShareInfo> Members,
    long? QuotaBytes = null,
    long? UsedBytes = null)
{
    public bool CanEdit => Role == "editor";

    /// <summary>「空間」欄：可以編輯的寫上限（有設時連用量），只能檢視的不寫。</summary>
    public string QuotaText => !CanEdit
        ? ""
        : QuotaBytes is { } quota
            ? $"{Formatting.Bytes(UsedBytes ?? 0)} / {Formatting.Bytes(quota)}"
            : "不設上限";

    /// <summary>照上限排序用：不設上限排在最大。</summary>
    public long QuotaSortKey => !CanEdit ? -1 : QuotaBytes ?? long.MaxValue;

    public string RoleText => Display.Role(Role);
    public string PathText => "/" + Path;
    public string CreatedText => Formatting.LocalTime(CreatedAt);
    public string StatusText
    {
        get
        {
            if (Active) return "使用中";
            var first = Members.FirstOrDefault();
            return first is null ? "已停用" : $"已停用：{first.DisabledReasonText ?? first.DisabledReason}";
        }
    }
    /// <summary>成員的名字與信箱（「對象」欄的提示文字）。</summary>
    public string MembersDetail => string.Join("\n", Members.Select(m => m.Who == m.Email ? m.Email : $"{m.Who}（{m.Email}）"));
}

public sealed record ShareList(List<ShareInfo> Shares, string? WebUrl, List<ShareGroupInfo>? Groups = null);

public sealed record ShareMove(string Email, string FromRole, string ToRole);

/// <summary>一次加好幾個人的結果（預覽或正式送出）：會加入／改權限／格式不對／重複／已經在這一筆裡。</summary>
public sealed record ShareBatchResult(
    List<string> Added,
    List<ShareMove> Moved,
    List<string> Invalid,
    List<string> Duplicates,
    List<string> Already,
    int? GroupId,
    string? Url)
{
    public bool HasChanges => Added.Count + Moved.Count > 0;

    /// <summary>送出前給人確認的說明（也用在送出後的報告）。</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Added.Count > 0) parts.Add($"會加入（{Added.Count}）：\n{Lines(Added)}");
            if (Moved.Count > 0)
            {
                parts.Add($"已經在這個項目的另一種權限裡，會改權限（{Moved.Count}）：\n" + Lines(
                    Moved.Select(m => $"{m.Email}：從{Display.Role(m.FromRole)}改成{Display.Role(m.ToRole)}").ToList()));
            }
            if (Invalid.Count > 0) parts.Add($"格式不對，不加（{Invalid.Count}）：\n{Lines(Invalid)}");
            if (Duplicates.Count > 0) parts.Add($"重複寫了，略過（{Duplicates.Count}）：\n{Lines(Duplicates)}");
            if (Already.Count > 0) parts.Add($"已經在這一筆裡，略過（{Already.Count}）：\n{Lines(Already)}");
            return string.Join("\n\n", parts);
        }
    }

    private static string Lines(IReadOnlyList<string> items) =>
        string.Join("\n", items.Take(15).Select(item => "・" + item)) + (items.Count > 15 ? $"\n…還有 {items.Count - 15} 個" : "");
}

public sealed record ShareResult(ShareInfo Share);

public sealed record SessionInfo(int Id, string Email, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, string? Client)
{
    public string ClientText => Display.Client(Client);
    public string LastUsedText => Formatting.LocalTime(LastUsedAt);
}

public sealed record PersonInfo(
    string Email,
    string? Name,
    bool Owner,
    bool Disabled,
    DateTimeOffset? LastLoginAt,
    List<ShareInfo> Shares,
    List<SessionInfo> Sessions,
    bool IdentityBound = false,
    string? DisplayName = null,
    string? Label = null)
{
    /// <summary>顯示的名字：擁有者設的 > Google 登入時拿到的 > 信箱。</summary>
    public string NameText => string.IsNullOrEmpty(Label) ? (string.IsNullOrEmpty(Name) ? Email : Name) : Label;
    public string Who => Owner ? $"{NameText}（擁有者）" : NameText;
    public string StatusText => Disabled ? "已停用" : Owner ? "全部檔案" : $"{Shares.Count(s => s.Active)} 筆分享";
    public string LastLoginText => Formatting.LocalTime(LastLoginAt, "還沒登入過");
    public string SessionsText => Sessions.Count == 0 ? "沒有" : $"{Sessions.Count} 個裝置";
    public int SessionCount => Sessions.Count;
}

public sealed record PeopleList(List<PersonInfo> People);

public sealed record LinkInfo(
    int Id,
    string? Code,
    string Path,
    string Name,
    string Kind,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool Expired,
    bool Active,
    DateTimeOffset? DisabledAt,
    string? DisabledReason,
    string? DisabledReasonText,
    DateTimeOffset? LastOpenedAt,
    string? Url,
    string Role = "viewer",
    long? QuotaBytes = null,
    long? UsedBytes = null,
    bool CodeLost = false,
    string Access = "public",
    bool Downgraded = false)
{
    public string PathText => "/" + Path;
    public bool Editable => Role == "editor";
    public bool SignedIn => Access == "signed_in";
    /// <summary>公開（不用登入）或不公開（要登入）。</summary>
    public string AccessText => Display.LinkAccess(Access);
    /// <summary>檢視，或「編輯（已用／上限）」：可以編輯的連結一定有資料夾的上限（而且一定是不公開）。</summary>
    public string PermissionText => Editable
        ? $"編輯（{Formatting.Bytes(UsedBytes ?? 0)} / {Formatting.Bytes(QuotaBytes ?? 0)}）"
        : Downgraded ? "檢視（升級時從編輯降成檢視）" : "檢視";
    public string ExpiresText => ExpiresAt is null ? "不會到期" : Formatting.LocalTime(ExpiresAt);
    public string LastOpenedText => Formatting.LocalTime(LastOpenedAt, "還沒被打開過");
    public string StatusText => Active ? "使用中"
        : Expired ? "已到期"
        : DisabledReason == "manual" ? "已停用" : $"已停用：{DisabledReasonText ?? DisabledReason}";
}

public sealed record LinkList(List<LinkInfo> Links, string? WebUrl);

public sealed record LinkResult(LinkInfo Link);

/// <summary>一個項目的網址（#item=&lt;代號&gt;）。沒設網頁的網址時 Url 是 null。</summary>
public sealed record ItemAddress(string Item, string? Url);

/// <summary>不公開的連結：誰（Google 帳號）打開過。只看還在活動紀錄裡的（90 天）。</summary>
public sealed record LinkVisitor(string Email, DateTimeOffset FirstAt, DateTimeOffset LastAt, int Count, string? Name = null)
{
    public string Who => string.IsNullOrEmpty(Name) || Name == Email ? Email : $"{Name}（{Email}）";
    public string Text => $"{Who}：{Count} 次，最後 {Formatting.LocalTime(LastAt)}（第一次 {Formatting.LocalTime(FirstAt)}）";
}

public sealed record LinkVisitors(List<LinkVisitor> Visitors);

// ---------------------------------------------------------------- 垃圾桶與紀錄

/// <summary>垃圾桶的一項（服務照樣帶 source，目前只有 trash）。</summary>
public sealed record DeletedItem(
    string Id,
    string Source,
    string SourceName,
    string OriginalPath,
    string Name,
    string? Kind,
    long Size,
    DateTimeOffset DeletedAt,
    string DeletedBy,
    string Reason,
    bool Restorable,
    string? Problem)
{
    public string PathText => "/" + OriginalPath;
    public string KindText => Kind switch { "dir" => "資料夾", "file" => "檔案", _ => "" };
    public string SizeText => Formatting.Bytes(Size);
    public string DeletedText => Formatting.LocalTime(DeletedAt);
    public string WhoText => Display.Actor(DeletedBy);
    public string ReasonText => Reason switch
    {
        "overwrite" => "被新版本蓋掉",
        "explorer" => "在檔案總管刪除",
        _ => "刪除",
    };
    public string StatusText => Restorable ? "" : Problem ?? "救不回來";
}

public sealed record DeletedReport(List<DeletedItem> Items, int RetentionDays, string TrashFolder, int TrashCount, long TrashSize);

public sealed record RestoreResult(string Path, string Source, bool Renamed = false);

public sealed record EventList(List<EventItem> Events);

// ---------------------------------------------------------------- 雲端資料夾的備份

public sealed record BackupProgress(int Checked, int Copied, long Bytes);

public sealed record BackupFailure(string Path, string Error);

public sealed record BackupRound(
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Folder,
    int Checked,
    int Copied,
    long Bytes,
    List<BackupFailure> Failed,
    int FailedCount,
    string? Error)
{
    public string SummaryText
    {
        get
        {
            var when = Formatting.LocalTime(FinishedAt ?? StartedAt);
            if (Error is not null) return $"{when}：沒有完成。{Error}";
            var text = Copied == 0
                ? $"{when}：檢查了 {Checked:N0} 個檔案，都已經備份過"
                : $"{when}：檢查了 {Checked:N0} 個檔案，複製 {Copied:N0} 個（{Formatting.Bytes(Bytes)}）";
            return FailedCount > 0 ? $"{text}，{FailedCount:N0} 個複製失敗（下一輪再試）" : text;
        }
    }
}

public sealed record BackupStatus(
    bool Enabled,
    string? Folder,
    int IntervalHours,
    List<int> IntervalLimits,
    string FilesDir,
    string DatabaseDir,
    bool SameDrive,
    bool Running,
    BackupProgress? Progress,
    bool Dirty,
    DateTimeOffset? NextAt,
    BackupRound? Last)
{
    public int IntervalMin => IntervalLimits.Count > 0 ? IntervalLimits[0] : 1;
    public int IntervalMax => IntervalLimits.Count > 1 ? IntervalLimits[1] : 168;

    /// <summary>備份頁「現在」那一格：一行狀態，加上幾行說明。</summary>
    public (string State, List<string> Lines) Describe()
    {
        var lines = new List<string>();
        string state;
        if (!Enabled)
        {
            state = "備份沒有開啟";
            lines.Add("在下面勾「開啟備份」、選好備份位置後儲存。");
        }
        else if (Running)
        {
            var progress = Progress;
            state = "備份中…";
            if (progress is not null)
                lines.Add($"已檢查 {progress.Checked:N0} 個檔案，複製 {progress.Copied:N0} 個（{Formatting.Bytes(progress.Bytes)}）");
        }
        else
        {
            state = Dirty ? "有改過的檔案，等下一輪備份" : "沒有改過的檔案要備份";
            if (NextAt is not null) lines.Add($"下一輪：{Formatting.LocalTime(NextAt)}");
        }
        if (Enabled) lines.Add($"備份位置：{Folder}");
        lines.Add(Last is null ? "上一輪：還沒備份過" : $"上一輪：{Last.SummaryText}");
        return (state, lines);
    }
}
