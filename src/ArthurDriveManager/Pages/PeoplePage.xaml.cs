using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class PeoplePage : PageBase
{
    public PeoplePage(AppServices services) : base(services)
    {
        InitializeComponent();
    }

    private PersonInfo? Selected => Items.SelectedItem as PersonInfo;

    public override async Task RefreshAsync()
    {
        var list = await LatestAsync(() => Admin.PeopleAsync());
        if (list is null) return;
        var selected = Selected?.Email;
        Items.ItemsSource = list.People;
        if (selected is not null) Items.SelectedItem = list.People.FirstOrDefault(person => person.Email == selected);
        ShowDetail();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDetail();

    private void ShowDetail()
    {
        if (Selected is not { } person)
        {
            DetailCard.Visibility = Visibility.Collapsed;
            return;
        }
        DetailCard.Visibility = Visibility.Visible;
        DetailTitle.Text = person.Disabled ? $"{person.Who}（已停用）" : person.Who;
        DisableButton.Visibility = person.Owner ? Visibility.Collapsed : Visibility.Visible;
        DisableButton.Content = person.Disabled ? "啟用帳號" : "停用帳號";
        DisableButton.Style = (Style)FindResource(person.Disabled ? "BaseButton" : "DangerButton");
        SignOutAllButton.IsEnabled = person.Sessions.Count > 0;
        ResetIdentityButton.IsEnabled = person.IdentityBound;
        OwnerNote.Visibility = person.Owner ? Visibility.Visible : Visibility.Collapsed;
        ShareList.ItemsSource = person.Shares;
        NoShares.Visibility = !person.Owner && person.Shares.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SessionList.ItemsSource = person.Sessions;
        NoSessions.Visibility = person.Sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnToggleDisabled(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Owner: false } person) return;
        if (!person.Disabled
            && !Ui.ConfirmDanger(
                this,
                $"停用 {person.Email}？\n\n對方會立刻從所有裝置登出、之後不能登入。分享會留著，重新啟用就恢復。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.SetPersonDisabledAsync(person.Email, !person.Disabled))) await RefreshAsync();
    }

    private async void OnSignOutAll(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } person) return;
        if (!Ui.Confirm(this, $"把 {person.Email} 從所有裝置登出？\n\n對方要重新用 Google 登入；有分享的話還是進得來，要擋住請改用「停用帳號」。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.SignOutEverywhereAsync(person.Email))) await RefreshAsync();
    }

    private async void OnResetIdentity(object sender, RoutedEventArgs e)
    {
        if (Selected is not { IdentityBound: true } person) return;
        if (!Ui.ConfirmDanger(
                this,
                $"重設 {person.Email} 的 Google 帳號？\n\n阿舍雲記得這個地址第一次登入時是哪一個 Google 帳號，換了帳號就登入不了" +
                "（同一個地址可能換了人：帳號刪除後被別人重建、公司網域換手）。重設之後，下一個用這個地址登入的帳號會繼承這個人的分享。" +
                "\n\n先跟本人確認過再重設。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.ResetIdentityAsync(person.Email))) await RefreshAsync();
    }

    private async void OnSignOutOne(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int id }) return;
        if (await RunAsync(() => Admin.SignOutAsync(id))) await RefreshAsync();
    }
}
