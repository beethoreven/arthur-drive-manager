using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>
/// 刪掉的東西：阿舍雲的垃圾桶與 Windows 資源回收筒（原本在雲端資料夾裡的）合成一份清單、同一個「救回」。
/// 救不回來時服務會說明原因，這裡照實顯示。
/// </summary>
public partial class TrashPage : PageBase
{
    private DeletedReport? _report;

    public TrashPage(AppServices services) : base(services)
    {
        InitializeComponent();
        GridSorting.Enable(Items, "deleted", nameof(DeletedItem.DeletedAt), ListSortDirection.Descending,
            tieBreakMember: nameof(DeletedItem.OriginalPath));
        UpdateButtons();
    }

    private DeletedItem? Selected => Items.SelectedItem as DeletedItem;

    public override async Task RefreshAsync()
    {
        var report = await LatestAsync(() => Admin.DeletedAsync());
        if (report is null) return;
        _report = report;
        var selected = Selected?.Id;
        Items.ItemsSource = report.Items;
        if (selected is not null) Items.SelectedItem = report.Items.FirstOrDefault(item => item.Id == selected);
        var keep = report.RetentionDays > 0
            ? $"阿舍雲垃圾桶裡的保留 {report.RetentionDays} 天後自動清除"
            : "阿舍雲垃圾桶不會自動清，要你自己清";
        Subtitle.Text =
            "不管從哪裡刪的都在這裡：經過阿舍雲刪掉或被新版本蓋掉的（阿舍雲垃圾桶），以及在檔案總管刪掉的" +
            $"（Windows 資源回收筒裡、原本在雲端資料夾的）。{keep}（天數在「設定」改）。";
        var recycled = report.Items.Count(item => !item.InTrash);
        FooterText.Text = report.Items.Count == 0
            ? "沒有刪掉的東西"
            : $"阿舍雲垃圾桶 {report.TrashCount} 項、{Formatting.Bytes(report.TrashSize)}（算在阿舍雲的用量裡）；" +
              $"資源回收筒 {recycled} 項（不算在用量裡，救回來才算）";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        RestoreButton.IsEnabled = Selected is not null;
        PurgeButton.IsEnabled = Selected is { InTrash: true };
        EmptyButton.IsEnabled = _report is { TrashCount: > 0 };
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FilesPage.FindParent<DataGridRow>(source) is not null) OnRestore(sender, e);
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        if (!item.Restorable)
        {
            Ui.ShowError(this, $"{item.PathText} 救不回來：{item.Problem}");
            return;
        }
        var result = await Restoring.RunAsync(this, rename => Admin.RestoreDeletedAsync(item.Id, rename));
        if (result is null) return;
        await RunAsync(RefreshAsync);
        FooterText.Text = $"已救回到 /{result.Path}";
    }

    private async void OnPurge(object sender, RoutedEventArgs e)
    {
        if (Selected is not { InTrash: true } item) return;
        if (!Ui.ConfirmDanger(this, $"永久刪除 {item.PathText}（{item.SizeText}）？\n\n刪了就救不回來。")) return;
        var trashId = item.Id[(item.Id.IndexOf(':') + 1)..];
        if (await RunAsync(() => Admin.PurgeAsync(trashId))) await RefreshAsync();
    }

    private async void OnEmpty(object sender, RoutedEventArgs e)
    {
        if (_report is not { TrashCount: > 0 } report) return;
        var size = Formatting.Bytes(report.TrashSize);
        if (!Ui.ConfirmDanger(this, $"清空阿舍雲垃圾桶？\n\n全部 {report.TrashCount} 項（{size}）都會永久刪除，救不回來。" +
                                    "\n\nWindows 資源回收筒裡的不受影響。")) return;
        if (await RunAsync(() => Admin.EmptyTrashAsync())) await RefreshAsync();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        if (Directory.Exists(_report.TrashFolder)) Ui.OpenFolder(_report.TrashFolder);
        else Ui.ShowInfo(this, $"垃圾桶的資料夾還不存在：{_report.TrashFolder}");
    }
}

/// <summary>救回的共同流程（「刪掉的東西」頁與紀錄頁）：原位置有同名的就問要不要改名救回，救不回來就說明原因。</summary>
internal static class Restoring
{
    public static async Task<RestoreResult?> RunAsync(FrameworkElement owner, Func<bool, Task<RestoreResult>> restore)
    {
        RestoreResult? result = null;
        var wasEnabled = owner.IsEnabled;
        owner.IsEnabled = false;
        try
        {
            try
            {
                result = await restore(false);
            }
            catch (AdminException ex) when (ex.Code == "exists")
            {
                var name = ex.SuggestedName is null ? "" : $"「{ex.SuggestedName}」";
                owner.IsEnabled = wasEnabled;
                if (!Ui.Confirm(owner, $"{ex.Message}\n\n按「確定」用新名稱{name}救回，原本那個不動；按「取消」不救回。")) return null;
                owner.IsEnabled = false;
                result = await restore(true);
            }
        }
        catch (AdminException ex) when (ex.Code == "gone")
        {
            Ui.ShowError(owner, $"救不回來：{ex.Message}");
        }
        catch (AdminException ex)
        {
            Ui.ShowError(owner, ex.Message);
        }
        finally
        {
            owner.IsEnabled = wasEnabled;
        }
        return result;
    }
}
