using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class TrashPage : PageBase
{
    private TrashReport? _report;

    public TrashPage(AppServices services) : base(services)
    {
        InitializeComponent();
        UpdateButtons();
    }

    private TrashItem? Selected => Items.SelectedItem as TrashItem;

    public override async Task RefreshAsync()
    {
        var report = await LatestAsync(() => Admin.TrashAsync());
        if (report is null) return;
        _report = report;
        var selected = Selected?.Id;
        Items.ItemsSource = report.Items;
        if (selected is not null) Items.SelectedItem = report.Items.FirstOrDefault(item => item.Id == selected);
        Subtitle.Text =
            $"在阿舍雲管理、網頁、程式裡刪掉或被新版本蓋掉的項目，保留 {report.RetentionDays} 天後自動清除（天數在「設定」改）。" +
            "直接用檔案總管刪的在 Windows 的資源回收筒，不在這裡。";
        FooterText.Text = report.Items.Count == 0
            ? "垃圾桶是空的"
            : $"{report.Items.Count} 項、{Formatting.Bytes(report.Items.Sum(item => item.Size))}（算在阿舍雲的用量裡）";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        RestoreButton.IsEnabled = PurgeButton.IsEnabled = Selected is not null;
        EmptyButton.IsEnabled = _report is { Items.Count: > 0 };
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        string? restoredTo = null;
        var done = await RunAsync(async () =>
        {
            try
            {
                await Admin.RestoreAsync(item.Id, null);
                restoredTo = item.OriginalPath;
            }
            catch (AdminException ex) when (ex.Code == "exists")
            {
                // 原本的位置已經有同名的東西（例如被蓋掉的舊版本）：問要放到哪裡。
                var to = InputDialog.Ask(
                    this, "原本的位置已經有東西", $"{item.PathText} 已經有同名的項目。要救回到哪裡？",
                    Inputs.RestoreName(item.OriginalPath, item.Kind == "dir"),
                    hint: "雲端資料夾裡的位置；所在的資料夾要已經存在。", okText: "救回");
                if (to is null) return;
                var target = Inputs.CloudPath(to);
                await Admin.RestoreAsync(item.Id, target);
                restoredTo = target;
            }
        });
        if (!done) return;
        await RefreshAsync();
        if (restoredTo is not null) FooterText.Text = $"已救回到 /{restoredTo}";
    }

    private async void OnPurge(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        if (!Ui.ConfirmDanger(this, $"永久刪除 {item.PathText}（{item.SizeText}）？\n\n刪了就救不回來。")) return;
        if (await RunAsync(() => Admin.PurgeAsync(item.Id))) await RefreshAsync();
    }

    private async void OnEmpty(object sender, RoutedEventArgs e)
    {
        if (_report is not { Items.Count: > 0 } report) return;
        var size = Formatting.Bytes(report.Items.Sum(item => item.Size));
        if (!Ui.ConfirmDanger(this, $"清空垃圾桶？\n\n全部 {report.Items.Count} 項（{size}）都會永久刪除，救不回來。")) return;
        if (await RunAsync(() => Admin.EmptyTrashAsync())) await RefreshAsync();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        if (Directory.Exists(_report.Folder)) Ui.OpenFolder(_report.Folder);
        else Ui.ShowInfo(this, $"垃圾桶的資料夾還不存在：{_report.Folder}");
    }
}
