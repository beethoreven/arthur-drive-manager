using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArthurDriveManager.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class EventsPage : PageBase
{
    private const int PageSize = 100;

    private readonly ObservableCollection<EventItem> _items = new();
    private (string? Actor, string? Action, string? Text) _filter;
    private bool _more;

    public EventsPage(AppServices services) : base(services)
    {
        InitializeComponent();
        var actions = new List<KeyValuePair<string, string>> { new("", "全部") };
        actions.AddRange(Display.KnownActions.OrderBy(pair => pair.Value, StringComparer.CurrentCulture));
        ActionBox.ItemsSource = actions;
        ActionBox.SelectedIndex = 0;
        GridSorting.Enable(Items, "events", nameof(EventItem.Id), ListSortDirection.Descending);
        RowMenu.Attach(Items, RestoreButton);
        Items.ItemsSource = _items;
        RestoreButton.IsEnabled = false;
    }

    private EventItem? Selected => Items.SelectedItem as EventItem;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RestoreButton.IsEnabled = Selected is { CanRestore: true };

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (Selected is not { CanRestore: true } item) return;
        var result = await Restoring.RunAsync(this, (rename, access) => Admin.RestoreEventAsync(item.Id, rename, access));
        if (result is null) return;
        await RunAsync(RefreshAsync);
        FooterText.Text = $"已救回到 /{result.Path}";
    }

    private void OnExplorerOnly(object sender, RoutedEventArgs e)
    {
        ActorBox.Text = ExplorerOnly.IsChecked == true ? "檔案總管" : "";
        OnFilter(sender, e);
    }

    private void OnOutsideOnly(object sender, RoutedEventArgs e)
    {
        ActorBox.Text = OutsideOnly.IsChecked == true ? "從外面來的" : "";
        OnFilter(sender, e);
    }

    public override async Task RefreshAsync()
    {
        // 重新整理：從最新的開始重新載入（照目前的篩選）。
        var list = await LatestAsync(() => Admin.EventsAsync(PageSize, null, _filter.Actor, _filter.Action, _filter.Text));
        if (list is null) return;
        _items.Clear();
        Append(list.Events);
    }

    private void Append(IReadOnlyList<EventItem> events)
    {
        foreach (var item in events) _items.Add(item);
        _more = events.Count == PageSize;
        MoreButton.IsEnabled = _more;
        var filtered = _filter.Actor is not null || _filter.Action is not null || _filter.Text is not null;
        // 只載入了最近的一批時，點標題排序只排已經載入的這些：寫清楚，免得以為是全部紀錄的順序。
        FooterText.Text = _items.Count == 0
            ? filtered ? "沒有符合的紀錄" : "還沒有紀錄"
            : $"{_items.Count} 筆" + (_more ? "（還有更早的；點標題排序只排已經載入的這些）" : "") + (filtered ? "，已篩選" : "");
    }

    private async void OnMore(object sender, RoutedEventArgs e)
    {
        if (!_more || _items.Count == 0) return;
        var before = _items[^1].Id;
        EventList? list = null;
        if (await RunAsync(async () => list = await Admin.EventsAsync(PageSize, before, _filter.Actor, _filter.Action, _filter.Text)))
        {
            Append(list!.Events);
        }
    }

    private async void OnFilter(object sender, RoutedEventArgs e)
    {
        var action = ActionBox.SelectedValue as string;
        _filter = (Inputs.EventActor(ActorBox.Text), string.IsNullOrEmpty(action) ? null : action, NullIfBlank(QueryBox.Text));
        ExplorerOnly.IsChecked = _filter.Actor == "explorer";
        OutsideOnly.IsChecked = _filter.Actor == "outside";
        await RunAsync(RefreshAsync);
    }

    private async void OnClearFilter(object sender, RoutedEventArgs e)
    {
        ActorBox.Text = QueryBox.Text = "";
        ActionBox.SelectedIndex = 0;
        ExplorerOnly.IsChecked = OutsideOnly.IsChecked = false;
        _filter = (null, null, null);
        await RunAsync(RefreshAsync);
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnFilter(sender, e);
    }

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
