using System.IO;
using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>服務第一次啟動、還沒有雲端資料夾的時候：選一個資料夾。程式裡不寫死任何位置，只給一個建議。</summary>
public partial class SetupPage : PageBase
{
    private readonly Action _onDone;
    private BackupCandidate? _backup;

    public SetupPage(AppServices services, Action onDone) : base(services)
    {
        InitializeComponent();
        _onDone = onDone;
        FolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ArthurDrive");
    }

    public override async Task RefreshAsync()
    {
        // 可能在別的地方（例如服務附的管理指令）已經設好了：那就直接往下。
        var overview = await LatestAsync(() => Admin.OverviewAsync());
        if (overview is null) return;
        if (overview.State != "setup_required")
        {
            _onDone();
            return;
        }
        _backup = overview.RestoreCandidates is { Count: > 0 } list ? list[0] : null;
        RestoreCard.Visibility = _backup is null ? Visibility.Collapsed : Visibility.Visible;
        if (_backup is not null)
        {
            RestoreText.Text =
                $"{Formatting.LocalTime(_backup.TakenAt)} 的備份：雲端資料夾 {_backup.DataRoot}，" +
                $"{_backup.Apps} 個程式、{_backup.Shares} 個分享、{_backup.Links} 個連結。";
            FolderBox.Text = _backup.DataRoot;
        }
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_backup is null) return;
        StatusText.Text = "還原中…";
        SetupResult? restored = null;
        var done = await RunAsync(async () => restored = await Admin.RestoreAsync(_backup.Name));
        StatusText.Text = "";
        if (!done) return;
        if (restored?.RestoreNotice is { } notice) Ui.ShowInfo(this, notice);
        _onDone();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "選擇雲端資料夾" };
        var current = FolderBox.Text.Trim();
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) FolderBox.Text = dialog.FolderName;
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim();
        if (folder.Length == 0 || !Path.IsPathFullyQualified(folder))
        {
            Ui.ShowError(this, "請填完整的資料夾位置，例如 D:\\ArthurDrive");
            return;
        }
        // 資料庫被清空後按了「開始」而不是「還原」，備份裡的程式、分享、連結就不會回來（備份本身會留著）。
        if (_backup is not null && !Ui.ConfirmDanger(this,
                "有一份備份可以還原（上面那一張卡片）。不還原、從頭開始的話，程式、分享、連結都要重新設定。\n\n確定不還原，從頭開始？"))
            return;
        StatusText.Text = "設定中…";
        var done = await RunAsync(() => Admin.SetupAsync(folder));
        StatusText.Text = "";
        if (done) _onDone();
    }
}
