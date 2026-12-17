using System.IO;
using System.Windows;
using System.Windows.Threading;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class BackupPage : PageBase
{
    /// <summary>備份正在跑的時候，多久向服務要一次進度。只在這一頁開著、而且有備份在跑時才要。</summary>
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(3);

    private BackupStatus? _status;
    private (bool Enabled, string Folder, string Interval) _loaded = (false, "", "");
    private readonly DispatcherTimer _progressTimer;

    public BackupPage(AppServices services) : base(services)
    {
        InitializeComponent();
        _progressTimer = new DispatcherTimer { Interval = ProgressInterval };
        _progressTimer.Tick += async (_, _) => await RefreshQuietlyAsync();
        // 關視窗只是收到右下角（Hide），頁面沒有卸載、Unloaded 不會來：看不到時就停，
        // 不然備份中收起來會一直每 3 秒問到備份結束。叫出來時主視窗會重新整理這一頁，備份還在跑就再開始。
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) _progressTimer.Stop();
        };
    }

    public override async Task RefreshAsync()
    {
        var status = await LatestAsync(() => Admin.BackupAsync());
        if (status is not null) Show(status, resetForm: false);
    }

    /// <summary>計時器與「立即備份」之後的重新整理：不是主視窗叫的，失敗要自己接住。
    /// 不接的話，備份中服務掛掉時，每 3 秒就是一次沒人接的例外（寫當掉紀錄、跳意外錯誤）。</summary>
    private async Task RefreshQuietlyAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (AdminException ex)
        {
            _progressTimer.Stop();
            (Window.GetWindow(this) as MainWindow)?.ShowPageError(ex.Message);
        }
    }

    private void Show(BackupStatus status, bool resetForm)
    {
        _status = status;
        var (state, lines) = status.Describe();
        StateText.Text = state;
        DetailText.Text = string.Join("\n", lines);
        RunButton.IsEnabled = status.Enabled && !status.Running;
        OpenButton.IsEnabled = !string.IsNullOrEmpty(status.Folder);
        IntervalHint.Text = $"小時看一次有沒有改過的檔案（{status.IntervalMin}–{status.IntervalMax}）";
        FolderHint.Text =
            $"選一個資料夾（例如另一顆硬碟上的 F:\\ArthurDrive 備份）；不存在的話儲存時會建立。裡面會有「{status.FilesDir}」與「{status.DatabaseDir}」兩個資料夾。"
            + (status.SameDrive ? "\n⚠ 備份位置跟雲端資料夾在同一個磁碟上：硬碟壞掉時兩份會一起不見，建議換到另一顆硬碟。" : "");

        // 表單裡有還沒儲存的修改時不蓋掉（例如視窗從右下角叫出來時會重新整理）。
        var loaded = (status.Enabled, status.Folder ?? "", status.IntervalHours.ToString());
        if (resetForm || CurrentForm() == _loaded)
        {
            EnabledBox.IsChecked = loaded.Item1;
            FolderBox.Text = loaded.Item2;
            IntervalBox.Text = loaded.Item3;
        }
        _loaded = loaded;

        var failed = status.Last?.Failed ?? [];
        FailedCard.Visibility = failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (failed.Count > 0)
        {
            var more = status.Last!.FailedCount - failed.Count;
            FailedText.Text = string.Join("\n", failed.Select(item => $"{item.Path}：{item.Error}"))
                              + (more > 0 ? $"\n……另外還有 {more:N0} 個" : "");
        }

        if (status.Running && IsLoaded && IsVisible) _progressTimer.Start();
        else _progressTimer.Stop();
    }

    private (bool, string, string) CurrentForm() =>
        (EnabledBox.IsChecked == true, FolderBox.Text.Trim(), IntervalBox.Text.Trim());

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var enabled = EnabledBox.IsChecked == true;
        var folder = FolderBox.Text.Trim();
        if (!int.TryParse(IntervalBox.Text.Trim(), out var hours))
        {
            Ui.ShowError(this, "週期請填整數（小時），例如 1");
            return;
        }
        if (enabled && folder.Length == 0)
        {
            Ui.ShowError(this, "開啟備份要先選備份位置");
            return;
        }
        BackupStatus? status = null;
        if (await RunAsync(async () => status = await Admin.PutBackupAsync(enabled, folder, hours)))
        {
            Show(status!, resetForm: true);
            if (status!.Enabled && status.SameDrive)
                Ui.ShowInfo(this, "已儲存。提醒：備份位置跟雲端資料夾在同一個磁碟上，硬碟壞掉時兩份會一起不見。");
        }
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        if (_status is not null) Show(_status, resetForm: true);
    }

    private async void OnRunNow(object sender, RoutedEventArgs e)
    {
        BackupStatus? status = null;
        if (await RunAsync(async () => status = await Admin.RunBackupAsync()))
        {
            // 服務收到後在背景開始：稍等一下再看，畫面才會顯示「備份中」。
            Show(status!, resetForm: false);
            await Task.Delay(500);
            await RefreshQuietlyAsync();
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var folder = _status?.Folder;
        if (string.IsNullOrEmpty(folder)) return;
        if (Directory.Exists(folder)) Ui.OpenFolder(folder);
        else Ui.ShowError(this, $"找不到備份位置：{folder}（外接硬碟沒接上？）");
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "選擇備份位置" };
        var current = FolderBox.Text.Trim();
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _progressTimer.Stop();
}
