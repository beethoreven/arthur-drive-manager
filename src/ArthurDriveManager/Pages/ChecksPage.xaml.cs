using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class ChecksPage : PageBase
{
    private CheckResult? _result;
    private bool _checking;

    public ChecksPage(AppServices services) : base(services)
    {
        InitializeComponent();
        CopyButton.IsEnabled = false;
    }

    internal bool IsChecking => _checking;

    public override async Task RefreshAsync()
    {
        // 打開這一頁時先顯示服務記著的上一次結果，從來沒檢查過才自動檢查一次。
        // 檢查要執行 tailscale 指令、從這台連一次公開入口，要好幾秒，所以不是每次打開都重跑。
        if (_checking) return;
        var overview = await LatestAsync(() => Admin.OverviewAsync());
        if (overview is null || _checking) return;
        if (overview.LastChecks is not null) Show(overview.LastChecks);
        else await CheckAsync();
    }

    private async Task CheckAsync()
    {
        if (_checking) return;
        _checking = true;
        CheckButton.IsEnabled = false;
        ShowSummary();
        try
        {
            Show(await Admin.ChecksAsync());
        }
        finally
        {
            _checking = false;
            CheckButton.IsEnabled = true;
            ShowSummary();
        }
    }

    private void Show(CheckResult result)
    {
        _result = result;
        Items.ItemsSource = result.Items;
        CopyButton.IsEnabled = true;
        ShowSummary();
    }

    private void ShowSummary()
    {
        if (_checking)
        {
            CheckedText.Text = "檢查中…（會連一次 Tailscale 與公開入口，可能要等十幾秒）";
            return;
        }
        if (_result is null)
        {
            CheckedText.Text = "";
            return;
        }
        CheckedText.Text = $"{Formatting.LocalTime(_result.CheckedAt)} 檢查：{_result.Verdict}";
    }

    private async void OnCheck(object sender, RoutedEventArgs e) => await RunAsync(CheckAsync);

    private void OnCopyFix(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string fix }) Ui.Copy(this, fix);
    }

    private void OnCopyAll(object sender, RoutedEventArgs e)
    {
        if (_result is null) return;
        var text = new StringBuilder();
        text.AppendLine($"阿舍雲的檢查（{Formatting.LocalTime(_result.CheckedAt)}，阿舍雲管理 {Services.Version}）");
        foreach (var item in _result.Items)
        {
            text.AppendLine($"{item.Mark} {item.Name}：{item.Detail}");
            if (item.Fix is not null && item.Ok != true) text.AppendLine($"    → {item.Fix}");
        }
        Ui.Copy(this, text.ToString());
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(Services.Home.LogsPath)) Ui.OpenFolder(Services.Home.LogsPath);
        else Ui.ShowInfo(this, $"還沒有紀錄資料夾：{Services.Home.LogsPath}");
    }
}
