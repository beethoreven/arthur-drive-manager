using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>
/// 分享：同一個項目、同一個權限是一筆（一行、一條網址），對象可以有好幾個人。
/// 成員在「看細節…」裡加、移除；每個人仍然個別收回。
/// </summary>
public partial class SharesPage : PageBase
{
    public SharesPage(AppServices services) : base(services)
    {
        InitializeComponent();
        GridSorting.Enable(Items, "shares", tieBreakMember: "Path");
        RowMenu.Attach(Items, DetailButton, CopyButton, null, RoleButton, QuotaButton, ReapplyButton, null, RemoveButton);
        UpdateButtons();
    }

    private ShareGroupInfo? Selected => Items.SelectedItem as ShareGroupInfo;

    private static string KeyOf(ShareGroupInfo group) => $"{group.Id}|{group.Path}|{group.Role}";

    public override async Task RefreshAsync()
    {
        var list = await LatestAsync(() => Admin.SharesAsync());
        if (list is null) return;
        var selected = Selected is { } current ? KeyOf(current) : null;
        var groups = list.Groups ?? [];
        Items.ItemsSource = groups;
        if (selected is not null) Items.SelectedItem = groups.FirstOrDefault(group => KeyOf(group) == selected);
        NoWebBar.Visibility = list.WebUrl is null ? Visibility.Visible : Visibility.Collapsed;
        var active = groups.Count(group => group.Active);
        var inactive = groups.Count - active;
        FooterText.Text = groups.Count == 0
            ? "還沒有分享。可以在這裡新增，或在「檔案」頁對某個項目按「分享…」。"
            : $"{active} 筆使用中" + (inactive > 0 ? $"、{inactive} 筆已停用" : "") + $"，共 {list.Shares.Count} 人次";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var group = Selected;
        CopyButton.IsEnabled = group?.Url is not null;
        DetailButton.IsEnabled = RoleButton.IsEnabled = RemoveButton.IsEnabled = group is not null;
        RoleButton.Content = group?.Role == "editor" ? "改成檢視" : "改成編輯";
        ReapplyButton.IsEnabled = group is { Active: false };
        // 上限照組記：只有可以編輯、有組編號的才能設。
        QuotaButton.IsEnabled = group is { CanEdit: true, Id: not null };
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var answer = ShareDialog.Ask(this, Admin, "");
        if (answer is null) return;
        var result = await ShareBatch.RunAsync(this, Admin, answer.Path, answer.Email, answer.Role);
        if (result is null) return;
        await RunAsync(RefreshAsync);
        Sharing.OfferCopy(
            this, result.Url,
            $"已經加進 /{answer.Path}（{Display.Role(answer.Role)}）這一筆分享。同一個項目、同一個權限的人共用這一條網址。",
            "對方打開這個網址、用自己的 Google 帳號登入：");
    }

    private async void OnDetail(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } group) return;
        ShareGroupDialog.Show(this, Admin, group);
        await RunAsync(RefreshAsync);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Url: { } url } group) return;
        Ui.Copy(this, url);
        FooterText.Text = $"已複製 {group.PathText}（{group.RoleText}）的網址：{group.MembersText} 都用這一條";
    }

    private async void OnRole(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } group) return;
        var role = group.Role == "editor" ? "viewer" : "editor";
        if (role == "editor"
            && !Ui.Confirm(this, $"讓 {group.MembersText} 可以編輯 {group.PathText}？\n\n編輯可以上傳新檔、覆蓋、刪除（被蓋掉或刪掉的進垃圾桶）。"))
        {
            return;
        }
        // 一個人一列：每個成員移到另一個權限的那一筆（已經有那一筆的話，併進去、共用它的網址）。
        if (await RunAsync(async () =>
            {
                foreach (var member in group.Members) await Admin.SetShareRoleAsync(member.Id, role);
            }))
        {
            await RefreshAsync();
            FooterText.Text = "權限改了之後網址會換成那個權限的那一筆：要重新複製給對方。";
        }
    }

    private async void OnQuota(object sender, RoutedEventArgs e)
    {
        if (Selected is not { CanEdit: true, Id: { } groupId } group) return;
        if (!ShareQuotaDialog.Ask(this, group, out var quota)) return;
        if (quota == group.QuotaBytes) return;
        if (await RunAsync(() => Admin.SetShareQuotaAsync(groupId, quota)))
        {
            await RefreshAsync();
            FooterText.Text = quota is { } bytes
                ? $"{group.PathText} 最多放 {Formatting.Bytes(bytes)}（{group.MembersText} 共用）"
                : $"{group.PathText} 不設上限";
        }
    }

    private async void OnReapply(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Active: false, Members.Count: > 0 } group) return;
        var first = group.Members[0];
        var reason = first.DisabledReasonText ?? first.DisabledReason ?? "不明";
        if (!Ui.Confirm(
                this,
                $"把這筆分享重新套用到 {group.PathText} 現在的項目上？\n\n停用的原因：{reason}。\n" +
                $"重新套用之前，先確認那個位置上現在的東西，就是你要開給 {group.MembersText} 的。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.ReapplyShareAsync(first.Id))) await RefreshAsync();
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } group) return;
        if (!Ui.ConfirmDanger(this, $"收回 {group.PathText}（{group.RoleText}）整筆分享？\n\n{group.MembersText} 下一個動作就會被拒絕。\n只要收回其中一個人，請用「看細節…」。"))
        {
            return;
        }
        if (await RunAsync(async () =>
            {
                foreach (var member in group.Members) await Admin.RemoveShareAsync(member.Id);
            }))
        {
            await RefreshAsync();
        }
    }
}
