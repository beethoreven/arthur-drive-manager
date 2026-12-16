using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class LinksPage : PageBase
{
    public LinksPage(AppServices services) : base(services)
    {
        InitializeComponent();
        GridSorting.Enable(Items, "links", tieBreakMember: nameof(LinkInfo.Path));
        RowMenu.Attach(Items, CopyButton, null, ToggleButton, ExpiryButton, PermissionButton, VisitorsButton, null, RemoveButton);
        UpdateButtons();
    }

    private LinkInfo? Selected => Items.SelectedItem as LinkInfo;

    public override async Task RefreshAsync()
    {
        var list = await LatestAsync(() => Admin.LinksAsync());
        if (list is null) return;
        var selected = Selected?.Id;
        Items.ItemsSource = list.Links;
        if (selected is not null) Items.SelectedItem = list.Links.FirstOrDefault(link => link.Id == selected);
        NoWebBar.Visibility = list.WebUrl is null ? Visibility.Visible : Visibility.Collapsed;
        var active = list.Links.Count(link => link.Active);
        var downgraded = list.Links.Count(link => link.Downgraded);
        FooterText.Text = list.Links.Count == 0
            ? "還沒有連結。可以在這裡新增，或在「檔案」頁對某個項目按「建立連結…」。"
            : $"{active} 條可以用" + (list.Links.Count > active ? $"、{list.Links.Count - active} 條已停用或到期" : "")
              + (downgraded > 0
                  ? $"。{downgraded} 條原本可以編輯的公開連結在升級時降成只能檢視（公開的連結不用登入，只能檢視）；要讓別人放東西進來，按「改權限…」改成不公開"
                  : "");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var link = Selected;
        CopyButton.IsEnabled = link is { Active: true, Url: not null };
        // 隨機碼加密後只有這台電腦的這個 Windows 使用者解得開：在別台電腦還原了備份時連結照樣能用，但顯示不出網址。
        CopyButton.ToolTip = link is { CodeLost: true }
            ? "這條連結的網址在這台電腦上解不開（例如從別台電腦還原了備份）。連結照樣能用；要再傳給別人就重新建立一條。"
            : null;
        ToolTipService.SetShowOnDisabled(CopyButton, true);
        ToggleButton.IsEnabled = ExpiryButton.IsEnabled = PermissionButton.IsEnabled = RemoveButton.IsEnabled = link is not null;
        VisitorsButton.IsEnabled = link is { SignedIn: true };
        // 停用（你按的，或項目不見了、被換掉而自動停用）才有「啟用」；只是到期的要改期限。
        ToggleButton.Content = link?.DisabledReason is not null ? "啟用…" : "停用";
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var answer = LinkDialog.AskNew(this, "");
        if (answer is null) return;
        LinkResult? result = null;
        if (!await RunAsync(async () =>
                result = await Admin.AddLinkAsync(answer.Path, answer.Days, answer.Role, answer.QuotaBytes, answer.Access))) return;
        await RefreshAsync();
        Sharing.OfferLinkCopy(this, result!.Link);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Url: { } url } link) return;
        Ui.Copy(this, url);
        FooterText.Text = $"已複製 {link.PathText} 的連結";
    }

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } link) return;
        var enable = link.DisabledReason is not null;
        var question = !enable
            ? $"停用 {link.PathText} 的連結？\n\n拿著這個網址的人下一次打開就會被拒絕。之後可以再啟用。"
            : link.DisabledReason == "manual"
                ? null
                : $"重新啟用 {link.PathText} 的連結？\n\n停用的原因：{link.DisabledReasonText ?? link.DisabledReason}。\n\n" +
                  "啟用之後會指到那個位置上「現在」的項目，可能是後來放進去、同名的另一個東西：" +
                  "先在檔案頁確認它就是你要公開的，再按確定。";
        // 項目不見了、被換掉而停用的，重新啟用可能公開到別的東西：這種的預設按鈕是取消。
        if (question is not null && !(enable ? Ui.ConfirmDanger(this, question) : Ui.Confirm(this, question))) return;
        LinkResult? result = null;
        if (!await RunAsync(async () => result = await Admin.SetLinkEnabledAsync(link.Id, enable))) return;
        await RefreshAsync();
        if (enable && result!.Link.Expired) Ui.ShowInfo(this, "已經啟用，但這條連結已經到期：按「改期限…」延長之後才打得開。");
    }

    private async void OnExpiry(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } link) return;
        var answer = LinkDialog.AskExpiry(this, link.Path);
        if (answer is null) return;
        if (await RunAsync(() => Admin.SetLinkExpiryAsync(link.Id, answer.Days))) await RefreshAsync();
    }

    private async void OnPermission(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } link) return;
        var answer = LinkDialog.AskPermission(this, link);
        if (answer is null) return;
        if (await RunAsync(() => Admin.SetLinkPermissionAsync(link.Id, answer.Role, answer.QuotaBytes, answer.Access))) await RefreshAsync();
    }

    private async void OnVisitors(object sender, RoutedEventArgs e)
    {
        if (Selected is not { SignedIn: true } link) return;
        LinkVisitors? visitors = null;
        if (!await RunAsync(async () => visitors = await Admin.LinkVisitorsAsync(link.Id))) return;
        var lines = visitors!.Visitors.Select(visitor => "・" + visitor.Text).ToList();
        Ui.ShowInfo(this, lines.Count == 0
            ? $"{link.PathText} 的不公開連結：最近 90 天沒有人打開過。"
            : $"{link.PathText} 的不公開連結，最近 90 天打開過的人：\n\n" + string.Join("\n", lines.Take(30))
              + (lines.Count > 30 ? $"\n…還有 {lines.Count - 30} 個（完整的在「紀錄」頁，篩選「#{link.Id}」）" : ""));
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } link) return;
        if (!Ui.ConfirmDanger(this, $"刪除 {link.PathText} 的連結？\n\n網址會永久失效；之後要再公開，得建立新的連結（網址也會不同）。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.RemoveLinkAsync(link.Id))) await RefreshAsync();
    }
}
