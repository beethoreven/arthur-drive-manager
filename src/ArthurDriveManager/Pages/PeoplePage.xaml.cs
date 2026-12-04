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

    private async void OnSignOutOne(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int id }) return;
        if (await RunAsync(() => Admin.SignOutAsync(id))) await RefreshAsync();
    }
}
