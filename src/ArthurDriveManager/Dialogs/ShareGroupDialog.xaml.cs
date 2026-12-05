using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

/// <summary>一筆分享的成員：名字、信箱、狀態、建立時間；加人、移除人（移除最後一個人＝收回整筆）。</summary>
public partial class ShareGroupDialog : Window
{
    private readonly AdminClient _admin;
    private ShareGroupInfo _group;

    private ShareGroupDialog(AdminClient admin, ShareGroupInfo group)
    {
        InitializeComponent();
        _admin = admin;
        _group = group;
        GridSorting.Enable(Members, "share-members", nameof(ShareInfo.Who), tieBreakMember: nameof(ShareInfo.Email));
        Show(group);
    }

    public static void Show(DependencyObject owner, AdminClient admin, ShareGroupInfo group)
    {
        var dialog = new ShareGroupDialog(admin, group) { Owner = Window.GetWindow(owner) };
        dialog.ShowDialog();
    }

    private void Show(ShareGroupInfo group)
    {
        _group = group;
        Heading.Text = $"{group.PathText}（{group.RoleText}）";
        Members.ItemsSource = group.Members;
        FooterText.Text = $"{group.Members.Count} 人：{group.MembersText}";
        UpdateButtons();
    }

    private ShareInfo? Selected => Members.SelectedItem as ShareInfo;

    private void UpdateButtons() => RemoveButton.IsEnabled = Selected is not null;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    /// <summary>重新向服務要這一筆；整筆收回了就回 null。</summary>
    private async Task<ShareGroupInfo?> ReloadAsync()
    {
        var list = await _admin.SharesAsync();
        return (list.Groups ?? []).FirstOrDefault(g => g.Id == _group.Id && g.Path == _group.Path && g.Role == _group.Role);
    }

    private async void OnAddPerson(object sender, RoutedEventArgs e)
    {
        var emails = InputDialog.Ask(
            this, $"加人：{_group.PathText}", "對方的 Google 帳號（Gmail）",
            hint: $"加進這一筆（{_group.RoleText}），共用同一條網址。{ShareBatch.FormatHint}。" +
                  "已經有這個項目另一種權限的人，會改成這一種（送出前會列出來給你確認）。",
            okText: "下一步");
        if (emails is null) return;
        if (await ShareBatch.RunAsync(this, _admin, _group.Path, emails, _group.Role) is null) return;
        ShareGroupInfo? reloaded = null;
        if (!await Ui.RunAsync(this, async () => reloaded = await ReloadAsync())) return;
        if (reloaded is not null) Show(reloaded);
    }

    private async void OnRemovePerson(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } member) return;
        var last = _group.Members.Count == 1;
        var question = last
            ? $"{member.Who} 是這一筆最後一個人：移除等於收回整筆分享（{_group.PathText}）。\n\n對方下一個動作就會被拒絕。"
            : $"把 {member.Who}（{member.Email}）從這一筆移除？\n\n只有他會被收回，其他人照舊。";
        if (!Ui.ConfirmDanger(this, question)) return;
        ShareGroupInfo? reloaded = null;
        if (!await Ui.RunAsync(this, async () =>
            {
                await _admin.RemoveShareAsync(member.Id);
                reloaded = await ReloadAsync();
            })) return;
        if (reloaded is null)
        {
            Close();
            return;
        }
        Show(reloaded);
    }
}
