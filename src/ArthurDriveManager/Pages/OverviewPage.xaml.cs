using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class OverviewPage : PageBase
{
    private string? _dataRoot;
    private bool _checking;

    public OverviewPage(AppServices services) : base(services)
    {
        InitializeComponent();
    }

    public override async Task RefreshAsync()
    {
        var overview = await LatestAsync(() => Admin.OverviewAsync());
        if (overview is null) return;
        Show(overview);
        // 從來沒檢查過（服務剛啟動）就自動檢查一次；之後只在你按「重新檢查」時才做。
        if (overview.LastChecks is null && !_checking)
        {
            _checking = true;
            ChecksText.Text = "檢查中…";
            try
            {
                ShowChecks(await Admin.ChecksAsync());
            }
            catch (AdminException ex)
            {
                ChecksText.Text = $"檢查失敗：{ex.Message}";
            }
            finally
            {
                _checking = false;
            }
        }
    }

    private void Show(Overview overview)
    {
        Subtitle.Text = $"阿舍雲服務 {overview.Version}（行程 {overview.Pid}）";

        ProblemBar.Visibility = overview.State == "problem" || overview.SetupProblem is not null ? Visibility.Visible : Visibility.Collapsed;
        ProblemText.Text = overview.State == "problem"
            ? $"只開了管理入口，雲端不在線上：{overview.SetupProblem}。到「設定」換資料夾或埠號，然後重新啟動服務。"
            : overview.SetupProblem ?? "";

        var usage = overview.Usage;
        QuotaBar.Visibility = usage?.OverQuota == true ? Visibility.Visible : Visibility.Collapsed;
        if (usage is null)
        {
            UsageText.Text = "—";
            UsageBar.Value = 0;
            UsageDetail.Text = "雲端資料夾還沒準備好";
        }
        else
        {
            UsageText.Text = usage.Text;
            UsageBar.Value = usage.Fraction;
            UsageBar.Foreground = (System.Windows.Media.Brush)FindResource(usage.OverQuota ? "DangerBrush" : "AccentBrush");
            var parts = new List<string>
            {
                $"垃圾桶 {usage.TrashCount ?? 0} 項、{Formatting.Bytes(usage.TrashSize ?? 0)}（含在用量裡）",
                $"硬碟剩 {Formatting.Bytes(usage.DiskFree)}",
                usage.ScannedAt is null ? "還沒整個重新計算過" : $"{Formatting.LocalTime(usage.ScannedAt)} 重新計算過",
            };
            UsageDetail.Text = string.Join("\n", parts);
        }

        var awake = overview.Awake;
        AwakeText.Text = awake.HoldText;
        var lines = new List<string>
        {
            awake.Windows.Count == 0 ? "沒有清醒時段（不會自動叫醒電腦）" : $"清醒時段：{string.Join("、", awake.Windows.Select(w => w.Text))}",
        };
        if (awake.CurrentWindowEnd is not null) lines.Add($"這一段到 {Formatting.LocalTime(awake.CurrentWindowEnd)}");
        if (awake.KeepAwakeUntil > DateTimeOffset.UtcNow) lines.Add($"保持清醒到 {Formatting.LocalTime(awake.KeepAwakeUntil)}");
        if (awake.SkipUntil > DateTimeOffset.UtcNow) lines.Add($"已按「現在可以睡了」，到 {Formatting.LocalTime(awake.SkipUntil)} 前不因時段撐住");
        lines.Add(awake.NextWake is null ? "不會自動叫醒電腦" : $"下一次叫醒電腦：{Formatting.LocalTime(awake.NextWake)}");
        if (awake.WakeSupported == false) lines.Add("⚠ 這台電腦不支援用計時器從睡眠叫醒：時段開始時電腦要本來就醒著");
        AwakeDetail.Text = string.Join("\n", lines);

        _dataRoot = overview.DataRoot;
        DataRootLink.Content = overview.DataRoot ?? "還沒設定";
        DataRootLink.IsEnabled = overview.DataRoot is not null;
        PrivateText.Text = overview.Ports.Private is { } privatePort ? $"127.0.0.1:{privatePort}（Tailscale 的 8443 轉到這裡）" : "沒有開";
        PublicText.Text = overview.Ports.Public is { } publicPort
            ? $"127.0.0.1:{publicPort}，{(overview.Public.Enabled ? "開啟中" : "關閉中（只回答「沒開放」）")}"
            : "沒有開";
        var missing = new List<string>();
        if (overview.Public.OwnerEmail is null) missing.Add("你的 Google 帳號");
        if (!overview.Public.GoogleClientId) missing.Add("Google 用戶端 ID");
        if (overview.Public.WebUrl is null) missing.Add("網頁網址");
        WebText.Text = missing.Count == 0 ? overview.Public.WebUrl! : $"還沒設定：{string.Join("、", missing)}";
        StartedText.Text = Formatting.LocalTime(overview.StartedAt, "—");
        var counts = overview.Counts;
        CountsText.Text = $"程式 {counts.Apps} 個（使用中 {counts.AppsEnabled}）・分享 {counts.Shares ?? 0} 筆"
            + (counts.SharesDisabled > 0 ? $"（另有 {counts.SharesDisabled} 筆已停用）" : "")
            + $"・公開連結 {counts.Links ?? 0} 條・人員 {counts.People ?? 0} 位";

        EventList.ItemsSource = overview.RecentEvents;
        NoEvents.Visibility = overview.RecentEvents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (overview.LastChecks is not null) ShowChecks(overview.LastChecks);
    }

    private void ShowChecks(CheckResult result)
    {
        // 只列出沒通過與要你注意的；全部通過就一句話。
        CheckList.ItemsSource = result.Items.Where(item => item.Ok != true).ToList();
        ChecksText.Text = $"{result.Verdict}（{Formatting.LocalTime(result.CheckedAt)} 檢查）";
    }

    private async void OnRescan(object sender, RoutedEventArgs e)
    {
        UsageDetail.Text = "重新計算中…（資料夾很大時要一點時間）";
        if (await RunAsync(() => Admin.RescanAsync())) await RefreshAsync();
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        if (_dataRoot is not null) Ui.OpenFolder(_dataRoot);
    }

    private void OnAwake(object sender, RoutedEventArgs e) => Services.Navigate?.Invoke("awake");

    private void OnChecks(object sender, RoutedEventArgs e) => Services.Navigate?.Invoke("checks");

    private void OnEvents(object sender, RoutedEventArgs e) => Services.Navigate?.Invoke("events");
}
