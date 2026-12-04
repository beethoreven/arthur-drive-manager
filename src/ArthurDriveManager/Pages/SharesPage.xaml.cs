using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class SharesPage : PageBase
{
    public SharesPage(AppServices services) : base(services)
    {
        InitializeComponent();
        UpdateButtons();
    }

    private ShareInfo? Selected => Items.SelectedItem as ShareInfo;

    public override async Task RefreshAsync()
    {
        var list = await LatestAsync(() => Admin.SharesAsync());
        if (list is null) return;
        var selected = Selected?.Id;
        Items.ItemsSource = list.Shares;
        if (selected is not null) Items.SelectedItem = list.Shares.FirstOrDefault(share => share.Id == selected);
        NoWebBar.Visibility = list.WebUrl is null ? Visibility.Visible : Visibility.Collapsed;
        var active = list.Shares.Count(share => share.Active);
        var inactive = list.Shares.Count - active;
        FooterText.Text = list.Shares.Count == 0
            ? "還沒有分享。可以在這裡新增，或在「檔案」頁對某個項目按「分享…」。"
            : $"{active} 筆使用中" + (inactive > 0 ? $"、{inactive} 筆已停用" : "");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var share = Selected;
        CopyButton.IsEnabled = share?.Url is not null;
        RoleButton.IsEnabled = RemoveButton.IsEnabled = share is not null;
        RoleButton.Content = share?.Role == "editor" ? "改成檢視" : "改成編輯";
        ReapplyButton.IsEnabled = share is { Active: false };
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var answer = ShareDialog.Ask(this, "");
        if (answer is null) return;
        ShareResult? result = null;
        if (!await RunAsync(async () => result = await Admin.AddShareAsync(answer.Path, answer.Email, answer.Role))) return;
        await RefreshAsync();
        Sharing.OfferCopy(
            this, result!.Share.Url,
            $"已經把 /{answer.Path} 開給 {answer.Email}（{Display.Role(answer.Role)}）。",
            "對方打開這個網址、用自己的 Google 帳號登入：");
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Url: { } url } share) return;
        Ui.Copy(this, url);
        FooterText.Text = $"已複製給 {share.Email} 的網址";
    }

    private async void OnRole(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } share) return;
        var role = share.Role == "editor" ? "viewer" : "editor";
        if (role == "editor"
            && !Ui.Confirm(this, $"讓 {share.Email} 可以編輯 {share.PathText}？\n\n編輯可以上傳新檔、覆蓋、刪除（被蓋掉或刪掉的進垃圾桶）。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.SetShareRoleAsync(share.Id, role))) await RefreshAsync();
    }

    private async void OnReapply(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Active: false } share) return;
        var reason = share.DisabledReasonText ?? share.DisabledReason ?? "不明";
        if (!Ui.Confirm(
                this,
                $"把這筆分享重新套用到 {share.PathText} 現在的項目上？\n\n停用的原因：{reason}。\n" +
                $"重新套用之前，先確認那個位置上現在的東西，就是你要開給 {share.Email} 的。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.ReapplyShareAsync(share.Id))) await RefreshAsync();
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } share) return;
        if (!Ui.ConfirmDanger(this, $"收回 {share.Email} 對 {share.PathText} 的分享？\n\n對方下一個動作就會被拒絕。")) return;
        if (await RunAsync(() => Admin.RemoveShareAsync(share.Id))) await RefreshAsync();
    }
}
