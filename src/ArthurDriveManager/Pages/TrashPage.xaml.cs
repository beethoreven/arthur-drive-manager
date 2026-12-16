using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArthurDriveManager.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>
/// 垃圾桶：經過阿舍雲刪掉、被蓋掉的，以及在檔案總管刪掉時服務從資源回收筒複製的一份。
/// 救回、清空都只對阿舍雲的垃圾桶；救不回來時服務會說明原因，這裡照實顯示。
/// </summary>
public partial class TrashPage : PageBase
{
    private DeletedReport? _report;

    public TrashPage(AppServices services) : base(services)
    {
        InitializeComponent();
        GridSorting.Enable(Items, "deleted", nameof(DeletedItem.DeletedAt), ListSortDirection.Descending,
            tieBreakMember: nameof(DeletedItem.OriginalPath));
        RowMenu.Attach(Items, RestoreButton, null, PurgeButton);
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
            ? $"保留 {report.RetentionDays} 天後自動清除"
            : "不會自動清，要你自己清";
        Subtitle.Text =
            "經過阿舍雲刪掉或被新版本蓋掉的，以及在檔案總管刪掉時留下的複本（Windows 資源回收筒裡的那一份不動）。" +
            $"{keep}（天數在「設定」改）。";
        FooterText.Text = report.Items.Count == 0
            ? "垃圾桶是空的"
            : $"{report.TrashCount} 項、{Formatting.Bytes(report.TrashSize)}（算在阿舍雲的用量裡）";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        RestoreButton.IsEnabled = Selected is not null;
        PurgeButton.IsEnabled = Selected is not null;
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
        var result = await Restoring.RunAsync(this, (rename, access) => Admin.RestoreDeletedAsync(item.Id, rename, access));
        if (result is null) return;
        await RunAsync(RefreshAsync);
        FooterText.Text = $"已救回到 /{result.Path}";
    }

    private async void OnPurge(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        if (!Ui.ConfirmDanger(this, $"永久刪除 {item.PathText}（{item.SizeText}）？\n\n刪了就救不回來。")) return;
        var trashId = item.Id[(item.Id.IndexOf(':') + 1)..];
        if (await RunAsync(() => Admin.PurgeAsync(trashId))) await RefreshAsync();
    }

    private async void OnEmpty(object sender, RoutedEventArgs e)
    {
        if (_report is not { TrashCount: > 0 } report) return;
        var size = Formatting.Bytes(report.TrashSize);
        if (!Ui.ConfirmDanger(this, $"清空垃圾桶？\n\n全部 {report.TrashCount} 項（{size}）都會永久刪除，救不回來。" +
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

/// <summary>救回的共同流程（垃圾桶頁與紀錄頁）：原位置有同名的就問要不要改名救回，救不回來就說明原因。</summary>
internal static class Restoring
{
    /// <summary>
    /// 救回一項，路上服務要問的都問：同名（exists）問要不要用新名稱；會讓分享或連結一起恢復（access_will_return）
    /// 問要不要一起恢復。兩個都答了就一起送（rename 與 restore_access 可以同時帶）。
    /// </summary>
    public static async Task<RestoreResult?> RunAsync(FrameworkElement owner, Func<bool, bool?, Task<RestoreResult>> restore)
    {
        var wasEnabled = owner.IsEnabled;
        var rename = false;
        bool? restoreAccess = null;
        owner.IsEnabled = false;
        try
        {
            // 每個問題最多問一次：同一個問題又回來就當成錯誤，不要一直問。
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    return await restore(rename, restoreAccess);
                }
                catch (AdminException ex) when (ex.Code == "exists" && !rename)
                {
                    var name = ex.SuggestedName is null ? "" : $"「{ex.SuggestedName}」";
                    owner.IsEnabled = wasEnabled;
                    if (!Ui.Confirm(owner, $"{ex.Message}\n\n按「確定」用新名稱{name}救回，原本那個不動；按「取消」不救回。")) return null;
                    owner.IsEnabled = false;
                    rename = true;
                }
                catch (AdminException ex) when (ex.Code == "access_will_return" && restoreAccess is null)
                {
                    owner.IsEnabled = wasEnabled;
                    var answer = Ui.AskYesNoCancel(owner,
                        $"{ex.Message}\n\n按「是」：一起恢復。\n" +
                        "按「否」：不要恢復，那些分享和連結會維持停用，之後要用得到分享頁、連結頁重新開。\n" +
                        "按「取消」：不救回。");
                    if (answer == MessageBoxResult.Cancel) return null;
                    owner.IsEnabled = false;
                    restoreAccess = answer == MessageBoxResult.Yes;
                }
            }
            return null;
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
        return null;
    }
}
